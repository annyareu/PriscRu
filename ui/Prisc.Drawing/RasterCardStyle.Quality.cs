using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Prisc.Drawing;

internal static partial class RasterCardStyle
{
    // Match existing per-channel display antialias only if the clicked reference itself contains
    // direction-sensitive chromatic letter edges. Paper/fill are local; no font, OCR or network.
    private sealed class EdgeProfile
    {
        private readonly Work z;private readonly SKColor target;private readonly double gain;
        private readonly bool noisy,lcd;private readonly int sign;private readonly double[] offset=new double[3];
        private readonly double f;
        private EdgeProfile(Work w,SKColor t,double g,bool loss,bool act,int direction){
            z=w;target=t;gain=g;noisy=loss;lcd=act;sign=direction;f=Y(z.Fill);
            double[] v={.299*(255-z.Fill.Red),.587*(255-z.Fill.Green),.114*(255-z.Fill.Blue)};double sum=v[0]+v[1]+v[2];
            double mean=sign*(v[2]-v[0])/(3*Math.Max(1,sum));
            for(int i=0;i<3;i++)offset[i]=sign*(i-1)/3d-mean;
        }
        internal static EdgeProfile Learn(Work z,SKColor target,Card reference,bool knownLossy)
        {
            double v=Y(target),f=Y(z.Fill);int[] targetInk=new int[256],sourceInk=new int[256];int n=0,nt=0,ns=0,flat=0,perturbed=0;
            double X=0,Yt=0,XX=0,YY=0,XY=0;
            double Q(SKColor c,double paper)=>Math.Clamp((Y(c)-paper)/Math.Max(1,255-paper),0,1);
            // Coloured controls and already-saturated targets cannot calibrate channel direction.
            bool calibrate=Math.Max(target.Red,Math.Max(target.Green,target.Blue))<220 && Math.Abs(target.Red-target.Blue)<40;
            if(calibrate)for(int y=reference.Box.Top+2;y<reference.Box.Bottom-2;y++){
                int k=y-reference.Box.Top;for(int x=reference.L[k]+2;x<=reference.R[k]-2;x++){
                    if(!reference.Core(x,y))continue;var col=z.At(x,y);double a=Q(col,v);
                    if(a>.12){nt++;targetInk[(int)Math.Round(a*255)]++;}
                    if(a<=.1||a>=.9)continue;
                    double dx=Q(z.At(x+1,y),v)-Q(z.At(x-1,y),v);
                    if(Math.Abs(dx)<=.08)continue;
                    double ab=(col.Blue-target.Blue)/(double)(255-target.Blue);
                    double ar=(col.Red-target.Red)/(double)(255-target.Red);double diff=ab-ar;
                    X+=dx;Yt+=diff;XX+=dx*dx;YY+=diff*diff;XY+=dx*diff;n++;
                }}
            double xvar=n>64?XX-X*X/n:0,yvar=n>64?YY-Yt*Yt/n:0;
            double corr=xvar>1e-4&&yvar>1e-4?(XY-X*Yt/n)/Math.Sqrt(xvar*yvar):0;
            bool active=Math.Abs(corr)>.35&&yvar/Math.Max(1,n)>.00025;
            if(active)foreach(var c in z.Cards)for(int y=c.Box.Top+2;y<c.Box.Bottom-2;y++){
                int k=y-c.Box.Top;for(int x=c.L[k]+2;x<=c.R[k]-2;x++){if(!c.Core(x,y))continue;
                    var col=z.At(x,y);int dist=D(col,z.Fill);if(dist<=16){flat++;if(dist>2)perturbed++;}
                    double a=Q(col,f);if(a>.12){ns++;sourceInk[(int)Math.Round(a*255)]++;}}}
            static int Q93(int[] h,int count){int through=0;for(int k=0;k<256;k++){through+=h[k];if(through>=.93*count)return k;}return 255;}
            double gain=active&&nt>64&&ns>64?Math.Clamp(Q93(targetInk,nt)/(double)Math.Max(1,Q93(sourceInk,ns)),.94,1.08):1;
            return new EdgeProfile(z,target,gain,knownLossy||(flat>300&&perturbed>flat*.18),active,corr>=0?1:-1);
        }
        private double A(int x,int y)=>Math.Clamp((Y(z.At(x,y))-f)/(255-f),0,1);
        private static double Channel(byte measured,byte fill)=>Math.Clamp((measured-fill)/(double)Math.Max(1,255-(int)fill),0,1);
        internal SKColor At(int x,int y)
        {
            var c=z.At(x,y);double a=A(x,y);
            if(!lcd)return Mix(target,SKColors.White,(a-.012)/.988);
            if(noisy&&a<=.035)return target;
            double left=A(x-1,y),right=A(x+1,y),delta=(right-left)*.5,curve=right+left-2*a;
            double Shift(int channel){double dx=offset[channel];return a+dx*delta+.5*dx*dx*curve;}
            double ar=Shift(0),ag=Shift(1),ab=Shift(2);
            if(!noisy){
                bool r=z.Fill.Red<=223,g=z.Fill.Green<=223,b=z.Fill.Blue<=223;
                if(r)ar=Channel(c.Red,z.Fill.Red);if(g)ag=Channel(c.Green,z.Fill.Green);if(b)ab=Channel(c.Blue,z.Fill.Blue);
                if(!b&&r&&g)ab=(2*ag+Channel(z.At(x+sign,y).Red,z.Fill.Red))/3;
                if(!r&&b&&g)ar=(2*ag+Channel(z.At(x-sign,y).Blue,z.Fill.Blue))/3;
                if(!g&&r&&b)ag=(ar+ab)*.5;
                if(D(c,z.Fill)<=1)return target;
            }
            byte Tone(byte paper,double ink)=>(byte)Math.Clamp(Math.Round(paper+Math.Clamp(gain*ink,0,1)*(255-paper)),0,255);
            return new SKColor(Tone(target.Red,ar),Tone(target.Green,ag),Tone(target.Blue,ab));
        }
    }
}
