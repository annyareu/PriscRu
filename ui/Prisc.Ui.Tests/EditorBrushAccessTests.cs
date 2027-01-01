using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.Drawing;
using Prisc.Localization;
using Prisc.UI;
using Prisc.UI.Controls;
using Xunit;

namespace Prisc.Ui.Tests;

[Collection(HeadlessApp.Collection)]
public class EditorBrushAccessTests
{
    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void BrushClickSelectsTheTool_OnlyTopPickerChangesTheStyle_EraserAlsoUsesTopFields()
    {
        var old = SettingsRoot.Current;
        SettingsRoot.Current = new SettingsRoot();
        PriscRuAcceptanceLocalizationTests.IncludeApplicationResources();
        // Unlike the production application, each isolated headless window starts with only Semi.
        foreach (var name in new[] { "ToolButton", "CompactDropDown", "ThemedDropDown" })
        {
            var uri = new Uri("avares://Prisc.Ui/Controls/" + name + ".axaml");
            Application.Current!.Resources.MergedDictionaries.Add(
                new Avalonia.Markup.Xaml.Styling.ResourceInclude(uri) { Source = uri });
        }
        var dir = Directory.CreateTempSubdirectory("prisc-brush-menu-");
        using var session = new SessionInfo(Path.Combine(dir.FullName, "session.json"));
        EditorWindow window = null;
        try
        {
            window = new EditorWindow(session) { Width = 1200, Height = 940 };
            window.Show(); Pump();
            var canvas = window.FindControl<DrawingCanvas>("drawingCanvas")!;
            ToolButton ButtonFor(ToolType type) => window.GetVisualDescendants().OfType<ToolButton>()
                .Single(x => Equals(x.CommandParameter, type.ToString()));
            var brush = ButtonFor(ToolType.Brush);
            var brushTip = Assert.IsType<ToolTipCard>(Assert.IsType<ToolTip>(ToolTip.GetTip(brush)).Content);
            Assert.DoesNotContain(Loc.T("Brush_Style_Tip"), brushTip.Bullets);
            // Left click on the real side-strip button still selects the brush.
            var centre = brush.TranslatePoint(new Point(brush.Bounds.Width / 2, brush.Bounds.Height / 2), window)!.Value;
            var hit = window.InputHitTest(centre) as Visual;
            Assert.True(hit != null && hit.GetSelfAndVisualAncestors().Contains(brush),
                $"Brush hit-test: centre {centre}, bounds {brush.Bounds}, window {window.Bounds}, hit {hit}, visible {brush.IsEffectivelyVisible}");
            window.MouseMove(centre); window.MouseDown(centre, MouseButton.Left); window.MouseUp(centre, MouseButton.Left); Pump();
            Assert.Equal(ToolType.Brush, canvas.Tool);
            bool RightPress(ToolButton b)
            {
                var point = b.TranslatePoint(new Point(b.Bounds.Width / 2, b.Bounds.Height / 2), window)!.Value;
                var args = new PointerPressedEventArgs(b, new Pointer(27, PointerType.Mouse, true), window, point, 0,
                    new PointerPointProperties(RawInputModifiers.RightMouseButton, PointerUpdateKind.RightButtonPressed),
                    KeyModifiers.None, 1);
                b.RaiseEvent(args); Pump();
                return args.Handled;
            }
            // The former duplicate handled this event in the tunnel and opened a flyout.
            Assert.False(RightPress(brush));
            Assert.Equal(ToolType.Brush, canvas.Tool);
            var picker = Assert.Single(window.GetVisualDescendants().OfType<ThemedDropDown>(), d =>
                d.IsEffectivelyVisible && d.ItemsSource?.Cast<object>().Any(v => v is BrushInkStyle) == true);
            Assert.Equal(BrushInkStyle.Solid, picker.SelectedItem);
            picker.SetCurrentValue(ThemedDropDown.SelectedItemProperty, BrushInkStyle.Artistic); Pump();
            Assert.Equal(BrushInkStyle.Artistic, SettingsRoot.Current.Editor.BrushStyle);
            Assert.Equal(BrushInkStyle.Artistic, canvas.NewBrushStyle);
            picker.SetCurrentValue(ThemedDropDown.SelectedItemProperty, BrushInkStyle.Solid); Pump();
            Assert.Equal(BrushInkStyle.Solid, canvas.NewBrushStyle);
            Assert.False(RightPress(ButtonFor(ToolType.Eraser)));
        }
        finally
        {
            window?.Close(); SettingsRoot.Current = old; dir.Delete(true);
        }
    }
}
