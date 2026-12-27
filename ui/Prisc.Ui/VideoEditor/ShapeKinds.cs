using Prisc.Localization;
using Prisc.VideoSDK.Model;

namespace Prisc.UI.VideoEditor
{
    /// <summary>
    /// What the editor calls each <see cref="ShapeKind"/> and which glyph stands for it: the picker
    /// tiles' labels and tooltips, and the timeline card's glyph and label, all read from here so
    /// the two places never disagree about a name.
    /// </summary>
    internal static class ShapeKinds
    {
        public static string Label(ShapeKind kind) => kind switch
        {
            ShapeKind.Rectangle => Loc.T("Draw_Tool_Rectangle"),
            ShapeKind.Ellipse => Loc.T("Draw_Tool_Ellipse"),
            ShapeKind.Triangle => Loc.T("VideoExtra_Triangle_73d3ae2"),
            ShapeKind.Diamond => Loc.T("VideoExtra_Diamond_b3850e0"),
            ShapeKind.Polygon => Loc.T("VideoExtra_Polygon_85066b2"),
            ShapeKind.Star => Loc.T("VideoExtra_Star_85a7de6"),
            ShapeKind.Heart => Loc.T("VideoExtra_Heart_2a37335"),
            ShapeKind.Bubble => Loc.T("VideoExtra_Bubble_c763b21"),
            ShapeKind.Line => Loc.T("Draw_Tool_Line"),
            ShapeKind.Arrow => Loc.T("Draw_Tool_Arrow"),
            ShapeKind.DoubleArrow => Loc.T("VideoExtra_Double_arrow_68969ec"),
            _ => kind.ToString(),
        };

        /// <summary>The tile's tooltip: the label, except where the short label leaves out what
        /// the shape is for.</summary>
        public static string Tip(ShapeKind kind) => kind == ShapeKind.Bubble ? Loc.T("VideoExtra_Speech_bubble_133e091") : Label(kind);

        /// <summary>The vector icon resource drawn on the kind's timeline card. The image editor's
        /// tool glyphs where it has one for the kind, and the toolbar's shapes glyph for the rest.</summary>
        public static string IconKey(ShapeKind kind) => kind switch
        {
            ShapeKind.Rectangle => "IconToolRectangle",
            ShapeKind.Ellipse => "IconToolEllipse",
            ShapeKind.Star => "IconStarOutline",
            ShapeKind.Line => "IconToolLine",
            ShapeKind.Arrow or ShapeKind.DoubleArrow => "IconToolArrow",
            _ => "IconShapes",
        };
    }
}
