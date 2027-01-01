using Prisc.Localization;
using System;
using System.Globalization;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Prisc.Config;
using Prisc.Drawing.Graphics;
using Prisc.Drawing.History;
using Prisc.Drawing.Rendering;
using Prisc.Drawing.Tools;
using Prisc.UI.Helpers;

namespace Prisc.Drawing
{
    public partial class DrawingCanvas : Canvas
    {
        // ====================================================================
        // Styled properties (decision table #2: hand-written, exact names/defaults,
        // TwoWay default binding mode where the WPF DependencyProperty declared it)
        // ====================================================================

        /// <summary>Style of newly drawn arrows in a screen-overlay session. This is not an
        /// editor setting: ordinary image-editor arrows use the property-bar setting.</summary>
        public ArrowHeadStyle NewArrowHeadStyle { get; set; } = ArrowHeadStyle.Tapered;
        public double NewArrowHeadSizePercent { get; set; } = ArrowHeadSizing.DefaultPercent;

        private BrushInkStyle _newBrushStyle = BrushInkStyle.Solid;
        public BrushInkStyle NewBrushStyle
        {
            get => _newBrushStyle;
            set
            {
                if (_newBrushStyle == value)
                    return;
                _newBrushStyle = value;
                if (Tool == ToolType.Brush)
                    ToolBrush?.SetCursor(this);
            }
        }

        public static readonly StyledProperty<ToolType> ToolProperty =
            AvaloniaProperty.Register<DrawingCanvas, ToolType>(nameof(Tool));

        public static readonly StyledProperty<Color> ArtworkBackgroundProperty =
            AvaloniaProperty.Register<DrawingCanvas, Color>(nameof(ArtworkBackground));

        public static readonly StyledProperty<double> LineWidthProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(LineWidth), 3d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<Color> ObjectColorProperty =
            AvaloniaProperty.Register<DrawingCanvas, Color>(nameof(ObjectColor), defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ObjectAngleProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectAngle), defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ObjectFrameWidthProperty = AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectFrameWidth), 0d, defaultBindingMode: BindingMode.TwoWay);
        public static readonly StyledProperty<double> ObjectFrameGlowProperty = AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectFrameGlow), 0d, defaultBindingMode: BindingMode.TwoWay);
        public static readonly StyledProperty<Color> ObjectFrameColorProperty = AvaloniaProperty.Register<DrawingCanvas, Color>(nameof(ObjectFrameColor), Colors.Black, defaultBindingMode: BindingMode.TwoWay);
        public static readonly StyledProperty<double> ObjectImageOpacityProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectImageOpacity), 100d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ObjectFillOpacityProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectFillOpacity), 100d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<Color> ObjectFillProperty =
            AvaloniaProperty.Register<DrawingCanvas, Color>(nameof(ObjectFill), defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<bool> ObjectFillAutoProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(ObjectFillAuto), defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ObjectScaleProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectScale), 1d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<bool> ObjectCursorVisibleProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(ObjectCursorVisible), defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<Color> HandleColorProperty =
            AvaloniaProperty.Register<DrawingCanvas, Color>(nameof(HandleColor));

        public static readonly StyledProperty<string> TextFontFamilyNameProperty =
            AvaloniaProperty.Register<DrawingCanvas, string>(nameof(TextFontFamilyName), EditorFonts.Text, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<FontStyle> TextFontStyleProperty =
            AvaloniaProperty.Register<DrawingCanvas, FontStyle>(nameof(TextFontStyle), FontStyle.Normal, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<FontWeight> TextFontWeightProperty =
            AvaloniaProperty.Register<DrawingCanvas, FontWeight>(nameof(TextFontWeight), FontWeight.Normal, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<FontStretch> TextFontStretchProperty =
            AvaloniaProperty.Register<DrawingCanvas, FontStretch>(nameof(TextFontStretch), FontStretch.Normal,
                                                                  defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> TextFontSizeProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(TextFontSize), EditorFonts.TextSize, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> BlurRadiusProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(BlurRadius), 8d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> BlurFeatherPercentProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(BlurFeatherPercent), SavedToolSettings.DefaultBlurFeatherPercent, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> CornerRadiusProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(CornerRadius), 0d, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ShapeShadowRadiusProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ShapeShadowRadius), AnnotationShadow.LegacyRadius, defaultBindingMode: BindingMode.TwoWay);

        public double ShapeShadowRadius
        {
            get => GetValue(ShapeShadowRadiusProperty);
            set => SetGroupStyleValue(ShapeShadowRadiusProperty, AnnotationShadow.Normalize(value));
        }

        public static readonly StyledProperty<bool> ShapeShadowProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(ShapeShadow), true, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<EllipseForm> ObjectEllipseFormProperty =
            AvaloniaProperty.Register<DrawingCanvas, EllipseForm>(nameof(ObjectEllipseForm), EllipseForm.Full, defaultBindingMode: BindingMode.TwoWay);
        public EllipseForm ObjectEllipseForm
        {
            get => GetValue(ObjectEllipseFormProperty);
            set => SetGroupStyleValue(ObjectEllipseFormProperty, value);
        }

        public static readonly StyledProperty<LineDashStyle> DashStyleProperty =
            AvaloniaProperty.Register<DrawingCanvas, LineDashStyle>(nameof(DashStyle), LineDashStyle.Solid,
                                                                    defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<ArrowHeadStyle> ObjectArrowHeadStyleProperty =
            AvaloniaProperty.Register<DrawingCanvas, ArrowHeadStyle>(nameof(ObjectArrowHeadStyle), ArrowHeadStyle.Tapered, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<double> ObjectArrowHeadSizePercentProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ObjectArrowHeadSizePercent), ArrowHeadSizing.DefaultPercent, defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<ObscureMode> ObscureModeProperty =
            AvaloniaProperty.Register<DrawingCanvas, ObscureMode>(nameof(ObscureMode), ObscureMode.Mosaic,
                                                                  defaultBindingMode: BindingMode.TwoWay);

        public static readonly StyledProperty<bool> IsPanningProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(IsPanning));

        public static readonly StyledProperty<Point> ContentOffsetProperty =
            AvaloniaProperty.Register<DrawingCanvas, Point>(nameof(ContentOffset));

        public static readonly StyledProperty<double> ContentScaleProperty =
            AvaloniaProperty.Register<DrawingCanvas, double>(nameof(ContentScale), 1d);

        /// <summary>
        /// <see cref="ContentScale"/> as seen by UI zoom controls (the toolbar spinner): reads the
        /// same value, but writing it zooms about the viewport center instead of the top-left.
        /// </summary>
        public static readonly DirectProperty<DrawingCanvas, double> ViewportZoomProperty =
            AvaloniaProperty.RegisterDirect<DrawingCanvas, double>(nameof(ViewportZoom),
                o => o.ViewportZoom, (o, v) => o.ViewportZoom = v, 1d);

        public static readonly StyledProperty<GraphicCollection> GraphicsListProperty =
            AvaloniaProperty.Register<DrawingCanvas, GraphicCollection>(nameof(GraphicsList));

        public static readonly StyledProperty<Skill> SubjectSkillProperty =
            AvaloniaProperty.Register<DrawingCanvas, Skill>(nameof(SubjectSkill));

        public static readonly StyledProperty<string> SubjectTypeProperty =
            AvaloniaProperty.Register<DrawingCanvas, string>(nameof(SubjectType));

        public static readonly StyledProperty<bool> IsCanvasSubjectProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(IsCanvasSubject));

        public static readonly StyledProperty<bool> HasStyleSubjectProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(HasStyleSubject));

        public static readonly StyledProperty<bool> HasMeasureSubjectProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(HasMeasureSubject));

        public static readonly StyledProperty<string> SubjectNameProperty =
            AvaloniaProperty.Register<DrawingCanvas, string>(nameof(SubjectName));

        public static readonly StyledProperty<string> SubjectDisplayNameProperty =
            AvaloniaProperty.Register<DrawingCanvas, string>(nameof(SubjectDisplayName));

        public static readonly StyledProperty<bool> IsMultilineSubjectDisplayNameProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(IsMultilineSubjectDisplayName));

        public static readonly StyledProperty<bool> IsOverlayModeProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(IsOverlayMode));

        public static readonly StyledProperty<bool> KeepDrawingToolSelectedProperty =
            AvaloniaProperty.Register<DrawingCanvas, bool>(nameof(KeepDrawingToolSelected));

        public static readonly StyledProperty<int> SelectionMarkerSizeProperty =
            AvaloniaProperty.Register<DrawingCanvas, int>(nameof(SelectionMarkerSize), SettingsEditor.DefaultSelectionMarkerSize);
        public int SelectionMarkerSize
        {
            get => GetValue(SelectionMarkerSizeProperty);
            set => SetValue(SelectionMarkerSizeProperty, value);
        }

        public static readonly StyledProperty<ZoomSampling> ZoomSamplingProperty =
            AvaloniaProperty.Register<DrawingCanvas, ZoomSampling>(nameof(ZoomSampling));

        public ToolType Tool
        {
            get => GetValue(ToolProperty);
            set => SetValue(ToolProperty, value);
        }

        public Color ArtworkBackground
        {
            get => GetValue(ArtworkBackgroundProperty);
            set => SetValue(ArtworkBackgroundProperty, value);
        }

        /// <summary>How bitmaps are sampled when the zoom magnifies them (see
        /// <see cref="ApplyZoomSampling"/>).</summary>
        public ZoomSampling ZoomSampling
        {
            get => GetValue(ZoomSamplingProperty);
            set => SetValue(ZoomSamplingProperty, value);
        }

        public double LineWidth
        {
            get => GetValue(LineWidthProperty);
            set => SetGroupStyleValue(LineWidthProperty, value);
        }

        public Color ObjectColor
        {
            get => GetValue(ObjectColorProperty);
            set => SetGroupStyleValue(ObjectColorProperty, value);
        }

        public double ObjectAngle
        {
            get => GetValue(ObjectAngleProperty);
            set => SetValue(ObjectAngleProperty, value);
        }

        public double ObjectFrameWidth { get => GetValue(ObjectFrameWidthProperty); set => SetValue(ObjectFrameWidthProperty,value); }
        public double ObjectFrameGlow { get => GetValue(ObjectFrameGlowProperty); set => SetValue(ObjectFrameGlowProperty,value); }
        public Color ObjectFrameColor { get => GetValue(ObjectFrameColorProperty); set => SetValue(ObjectFrameColorProperty,value); }
        public double ObjectImageOpacity
        {
            get => GetValue(ObjectImageOpacityProperty);
            set => SetValue(ObjectImageOpacityProperty, value);
        }

        public double ObjectFillOpacity
        {
            get => GetValue(ObjectFillOpacityProperty);
            set => SetValue(ObjectFillOpacityProperty, value);
        }

        public Color ObjectFill
        {
            get => GetValue(ObjectFillProperty);
            set => SetValue(ObjectFillProperty, value);
        }

        public bool ObjectFillAuto
        {
            get => GetValue(ObjectFillAutoProperty);
            set => SetValue(ObjectFillAutoProperty, value);
        }

        public double ObjectScale
        {
            get => GetValue(ObjectScaleProperty);
            set => SetGroupStyleValue(ObjectScaleProperty, value);
        }

        public bool ObjectCursorVisible
        {
            get => GetValue(ObjectCursorVisibleProperty);
            set => SetValue(ObjectCursorVisibleProperty, value);
        }

        public Color HandleColor
        {
            get => GetValue(HandleColorProperty);
            set => SetValue(HandleColorProperty, value);
        }

        public string TextFontFamilyName
        {
            get => GetValue(TextFontFamilyNameProperty);
            set => SetValue(TextFontFamilyNameProperty, value);
        }

        public FontStyle TextFontStyle
        {
            get => GetValue(TextFontStyleProperty);
            set => SetValue(TextFontStyleProperty, value);
        }

        public FontWeight TextFontWeight
        {
            get => GetValue(TextFontWeightProperty);
            set => SetValue(TextFontWeightProperty, value);
        }

        public FontStretch TextFontStretch
        {
            get => GetValue(TextFontStretchProperty);
            set => SetValue(TextFontStretchProperty, value);
        }

        public double TextFontSize
        {
            get => GetValue(TextFontSizeProperty);
            set => SetValue(TextFontSizeProperty, value);
        }

        public double BlurRadius
        {
            get => GetValue(BlurRadiusProperty);
            set => SetValue(BlurRadiusProperty, value);
        }

        public double BlurFeatherPercent
        {
            get => GetValue(BlurFeatherPercentProperty);
            set => SetValue(BlurFeatherPercentProperty, value);
        }

        public double CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetGroupStyleValue(CornerRadiusProperty, value);
        }

        public bool ShapeShadow
        {
            get => GetValue(ShapeShadowProperty);
            set => SetGroupStyleValue(ShapeShadowProperty, value);
        }

        public ArrowHeadStyle ObjectArrowHeadStyle
        {
            get => GetValue(ObjectArrowHeadStyleProperty);
            set => SetGroupStyleValue(ObjectArrowHeadStyleProperty, value);
        }

        public double ObjectArrowHeadSizePercent
        {
            get => GetValue(ObjectArrowHeadSizePercentProperty);
            set => SetGroupStyleValue(ObjectArrowHeadSizePercentProperty, ArrowHeadSizing.Normalize(value));
        }

        public LineDashStyle DashStyle
        {
            get => GetValue(DashStyleProperty);
            set => SetGroupStyleValue(DashStyleProperty, value);
        }

        /// <summary>Item source for the property bar's dash-style picker.</summary>
        public static readonly LineDashStyle[] DashStyleValues =
            (LineDashStyle[])Enum.GetValues(typeof(LineDashStyle));

        public ObscureMode ObscureMode
        {
            get => GetValue(ObscureModeProperty);
            set => SetValue(ObscureModeProperty, value);
        }

        /// <summary>Item source for the property-bar mode selector — XAML cannot enumerate an enum.</summary>
        public static ObscureMode[] ObscureModeValues { get; } = (ObscureMode[])Enum.GetValues(typeof(ObscureMode));

        public bool IsPanning
        {
            get => GetValue(IsPanningProperty);
            set => SetValue(IsPanningProperty, value);
        }

        public Point ContentOffset
        {
            get => GetValue(ContentOffsetProperty);
            set => SetValue(ContentOffsetProperty, value);
        }

        public double ContentScale
        {
            get => GetValue(ContentScaleProperty);
            set => SetValue(ContentScaleProperty, value);
        }

        public double ViewportZoom
        {
            get => ContentScale;
            set => ZoomCentered(value);
        }

        public GraphicCollection GraphicsList
        {
            get => GetValue(GraphicsListProperty);
            set => SetValue(GraphicsListProperty, value);
        }

        public Skill SubjectSkill
        {
            get => GetValue(SubjectSkillProperty);
            private set => SetValue(SubjectSkillProperty, value);
        }

        public string SubjectType
        {
            get => GetValue(SubjectTypeProperty);
            private set => SetValue(SubjectTypeProperty, value);
        }

        /// <summary>
        /// True while the active tool works on the canvas itself — pan or pointer — rather than
        /// drawing into it. Separate from <see cref="SubjectSkill"/> because that describes what is
        /// SELECTED, and the canvas-level rows (zoom, canvas colour) belong to the tool: they stay
        /// put while the pointer moves from one object to another, and are gone the moment a
        /// drawing tool is picked up.
        /// </summary>
        public bool IsCanvasSubject
        {
            get => GetValue(IsCanvasSubjectProperty);
            private set => SetValue(IsCanvasSubjectProperty, value);
        }

        /// <summary>
        /// True while the property bar describes exactly one selected graphic that carries a
        /// style (color, stroke, font...) and that a tool draws — the subject of <see cref="CopyStyleToSimilar"/> and
        /// <see cref="CopyStyleToSettings"/>.
        /// </summary>
        public bool HasStyleSubject
        {
            get => GetValue(HasStyleSubjectProperty);
            private set => SetValue(HasStyleSubjectProperty, value);
        }

        /// <summary>True while the property bar describes exactly one selected measure — the
        /// reference line the measure units are calibrated from.</summary>
        public bool HasMeasureSubject
        {
            get => GetValue(HasMeasureSubjectProperty);
            private set => SetValue(HasMeasureSubjectProperty, value);
        }

        /// <summary>The unit every measure on this canvas reads in (see <see cref="SetMeasureUnits"/>).</summary>
        public MeasureUnitService MeasureUnits { get; } = new MeasureUnitService();

        public string SubjectName
        {
            get => GetValue(SubjectNameProperty);
            private set => SetValue(SubjectNameProperty, value);
        }

        /// <summary>Localized caption for the property bar. SubjectName stays neutral for
        /// style logic and other callers that depend on the original identity.</summary>
        public string SubjectDisplayName
        {
            get => GetValue(SubjectDisplayNameProperty);
            private set => SetValue(SubjectDisplayNameProperty, value);
        }

        public bool IsMultilineSubjectDisplayName
        {
            get => GetValue(IsMultilineSubjectDisplayNameProperty);
            private set => SetValue(IsMultilineSubjectDisplayNameProperty, value);
        }

        private void RefreshSubjectDisplayName(object sender, EventArgs e)
        {
            SubjectDisplayName = EditorText.PropertyBarDisplayName(SubjectName);
            IsMultilineSubjectDisplayName = SubjectDisplayName?.Contains('\n') == true;
        }

        /// <summary>
        /// The draw-on-screen overlay (default false; the editor never sets it). Every behaviour
        /// difference from the editor is gated on this one flag: the clickable surface is
        /// transparent but still hit-testable, the view is fixed at 1:1 with the screen
        /// (canvas units are DIPs, no pan, no wheel zoom), a double-click goes to a drawing tool like
        /// a single click, a right press is ignored (the overlay host handles it), tools stay sticky
        /// and leave nothing selected after a gesture, and a press that ends a text edit only
        /// commits the text.
        /// </summary>
        public bool IsOverlayMode
        {
            get => GetValue(IsOverlayModeProperty);
            set => SetValue(IsOverlayModeProperty, value);
        }

        /// <summary>The screenshot editor uses the all-overlays eraser exclusively.
        /// Host choice; not a saved drawing preference. The screen-drawing host retains its own modes.</summary>
        public bool EditorUsesAllOverlayEraser { get; set; }

        /// <summary>Image-editor repeat-draw preference. The host sets this from its settings
        /// (enabled by default in PriscRu); independent canvases retain the previous behaviour.
        /// Draw-on-screen is always sticky and does not consult the preference.</summary>
        public bool KeepDrawingToolSelected
        {
            get => GetValue(KeepDrawingToolSelectedProperty);
            set => SetValue(KeepDrawingToolSelectedProperty, value);
        }

        internal bool RepeatsDrawingTool => IsOverlayMode || KeepDrawingToolSelected;

        // ====================================================================
        // Public surface
        // ====================================================================

        public GraphicBase this[int index]
        {
            get
            {
                if (index >= 0 && index < Count)
                    return GraphicsList[index];
                return null;
            }
        }

        public int SelectedCount => GraphicsList.SelectedItems.Length;

        public int Count => GraphicsList.Count;

        public event EventHandler<StateChangedEventArgs> StateUpdated;

        /// <summary>
        /// Raised once per non-empty history step appended by a user action — never for a merge
        /// into the current step, an undo or a redo. Cheap (no serialization): the overlay's
        /// cross-canvas undo history records on this rather than subscribing to
        /// <see cref="StateUpdated"/>.
        /// </summary>
        public event EventHandler HistoryAppended;

        /// <summary>Only explicit user lock/unlock actions (including the layer panel).
        /// Restoring history or applying an external preference does not raise this event.</summary>
        public event Action<GraphicBase, bool> GraphicLockChangedByUser;

        // The share mirror, not a transparent ink canvas, owns the live source pixels.
        public bool AllowMirrorBlur { get; set; }
        public double OverlayShadeOpacity { get; set; } = 50;

        /// <summary>True while a tool drag operation is in progress (EditorWindow guards on this).</summary>
        public bool IsToolDragActive => _isToolMouseDown;
        private bool _skipCancelledRepeatRelease;


        /// <summary>True while the text tool's in-place TextBox is open on a graphic.</summary>
        public bool IsTextEditing { get; private set; }

        /// <summary>Raised when <see cref="IsTextEditing"/> changes.</summary>
        public event EventHandler TextEditingChanged;

        /// <summary>
        /// Where the tool skills bind their settings (color, line width, font...). Null means the
        /// editor's persisted <c>SettingsRoot.Current.Editor.GetToolSettings</c>; the overlay
        /// supplies its own per-session dictionary so the editor's preferences are never read or
        /// written by it.
        /// </summary>
        public Func<ToolType, SavedToolSettings> ToolSettingsResolver { get; set; }

        public RelayCommand CommandSelectAll { get; }
        public RelayCommand CommandUnselectAll { get; }
        public RelayCommand CommandDelete { get; }
        public RelayCommand CommandDeleteAll { get; }
        public RelayCommand CommandMoveToFront { get; }
        public RelayCommand CommandMoveToBack { get; }
        public RelayCommand CommandMoveForward { get; }
        public RelayCommand CommandMoveBackward { get; }
        public RelayCommand CommandResetRotation { get; }
        public RelayCommand CommandLock { get; }
        public RelayCommand CommandUnlock { get; }
        public RelayCommand CommandUndo { get; }
        public RelayCommand CommandRedo { get; }
        public RelayCommand CommandZoomPanAuto { get; }
        public RelayCommand CommandZoomPanActualSize { get; }
        public RelayCommand CommandZoomReset { get; }
        public RelayCommand CommandZoomIn { get; }
        public RelayCommand CommandZoomOut { get; }
        public RelayCommand CommandCropImage { get; }

        internal ToolPointer ToolPointer { get; }
        internal ToolText ToolText { get; }
        internal ToolPen ToolPen { get; }
        internal ToolBrush ToolBrush { get; }
        internal ToolEraser ToolEraser { get; }

        private ToolDesc CurrentTool;

        private readonly Dictionary<ToolType, ToolDesc> _toolStore;
        private readonly CheckeredBackground _clickable;
        private readonly ArtworkView _artworkView;
        private readonly UndoManager _undoManager;
        private readonly RelayCommand[] _allCommands;
        private bool _isToolMouseDown;
        private bool _isAutoFit;

        // pointer / capture state (decision table #5/#6/#8)
        private IPointer _capturedPointer;
        private PointerState? _lastPointerState;

        // The cached pointer position for synthetic replays, kept in ROOT-WINDOW space rather than
        // canvas space. A replay resolves it back through the CURRENT canvas transform, so a
        // transform change between caching and replaying (Ctrl+0..3 recenter, or a window resize
        // shifting ContentOffset) can no longer manufacture a delta out of the epoch mismatch and
        // teleport the dragged geometry — the same reason ToolPointer keeps its own drag
        // bookkeeping in root space.
        private Point? _lastPointerRoot;

        // guards the synthetic move replay against key auto-repeat (see OnKeyDown)
        private bool _shiftReplayed;

        // whether a text edit was open when the current press started (see OnPreviewPointerPressed)
        private bool _textEditingAtPress;
        private bool _plainTextCommitAtPress;

        // SyncObjectState bindings (decision table #11/#12)
        private readonly List<IDisposable> _skillBindings = new List<IDisposable>();
        private readonly HashSet<string> _boundGraphicProps = new HashSet<string>();
        private GraphicBase _boundGraphic;
        // Repeat-mode geometry can explicitly select several compatible shapes. A shared
        // property bar value represents that selection, never the active tool's defaults.
        private sealed record GroupStyleField(Func<GraphicBase, object> Read, Action<GraphicBase, object> Write);
        private readonly Dictionary<AvaloniaProperty, GroupStyleField> _groupStyleFields = new();
        private bool _syncingState;
        private bool _documentDirtySinceCommit;

        // persistence boundary (final-design §B.6): immediate StateUpdated for discrete history
        // actions, 150ms trailing-edge debounce for merge-in-place rewrites (the scrub path)
        private readonly AutosaveThrottle _autosaveThrottle;

        // SyncObjectState inputs-changed early-out (final-design §B.6): the rebind (dispose +
        // recreate every skill binding) only runs when what it depends on actually changed —
        // history raises StateChanged once per merged scrub step, and rebinding per pointer
        // event was part of the R2 storm. SelectedItems identity is a valid input because the
        // collection keeps the same array instance when membership+order are unchanged.
        private GraphicBase[] _lastSyncSelection;
        private ToolType _lastSyncTool;
        private bool _lastSyncPanning;
        private bool _syncStateForced = true; // force the first run + after undo/redo/restore

        private ScaleTransform _scaleTransform2;
        private TranslateTransform _translateTransform;

        private record struct ToolDesc(string Name, ToolBase Instance, Type ObjectType = null, Skill Skills = Skill.None);

        /// <summary>What each tool draws, and any skills it has beyond that graphic's own. The one
        /// source for both the tool store and <see cref="GetToolSettingSkills"/>, so the settings
        /// window offers a tool exactly the fields its property bar does. Tools missing here
        /// (panning, the eraser) draw nothing and have no settings.</summary>
        private static readonly Dictionary<ToolType, (Type ObjectType, Skill Skills)> ToolKinds = new()
        {
            [ToolType.Pointer] = (null, Skill.CanvasBackground),
            [ToolType.Rectangle] = (typeof(GraphicRectangle), Skill.None),
            [ToolType.FilledRectangle] = (typeof(GraphicFilledRectangle), Skill.None),
            [ToolType.Ellipse] = (typeof(GraphicEllipse), Skill.None),
            [ToolType.Line] = (typeof(GraphicLine), Skill.None),
            [ToolType.Arrow] = (typeof(GraphicArrow), Skill.None),
            [ToolType.Pen] = (typeof(GraphicPath), Skill.None),
            [ToolType.Brush] = (typeof(GraphicBrush), Skill.BrushStyle),
            [ToolType.Highlighter] = (typeof(GraphicHighlighter), Skill.None),
            [ToolType.Text] = (typeof(GraphicText), Skill.AutoFill),
            [ToolType.StickyNote] = (typeof(GraphicStickyNote), Skill.None),
            [ToolType.Count] = (typeof(GraphicCount), Skill.None),
            [ToolType.Pixelate] = (null, Skill.BlurRadius | Skill.ObscureMode | Skill.BlurFeather),
            [ToolType.Measure] = (typeof(GraphicMeasure), Skill.None),
        };

        /// <summary>The skills the property bar shows while <paramref name="tool"/> is in hand with
        /// nothing selected: those of the graphic it draws plus its own, less the angle (a tool
        /// cannot preset one). Each binds to a <see cref="SavedToolSettings"/> property, except
        /// the pointer's canvas background.</summary>
        public static Skill GetToolSettingSkills(ToolType tool)
        {
            var kind = ToolKinds.GetValueOrDefault(tool);
            return ToolSettingSkills(kind.ObjectType, kind.Skills);
        }

        private static Skill ToolSettingSkills(Type objectType, Skill toolSkills)
        {
            var skills = toolSkills;
            if (objectType?.GetCustomAttribute<GraphicDescAttribute>() is { } attr)
                skills |= attr.Skills;

            // A new sticky note still cycles through its original paper colors.
            // Only a selected note exposes its own fill.
            if (objectType == typeof(GraphicStickyNote))
                skills &= ~Skill.Fill;

            // These are per-object properties, never creation defaults.
            return skills & ~(Skill.Angle | Skill.ImageOpacity | Skill.ImageFrame);
        }

        public DrawingCanvas()
        {
            Focusable = true; // to handle keyboard messages

            // ...but not a tab stop. The canvas is the document surface, not a widget: it takes
            // focus from a click or from the editor handing it back, and Tab belongs to the
            // toolbar. It was also the one stop whose focus ring was nonsense — the theme adorns
            // the whole control, and the border draws through the canvas's own zoom/pan transform,
            // so it landed out in the artwork rather than on the viewport edge. No ring either
            // way; a local value outranks the theme's setter.
            IsTabStop = false;
            FocusAdorner = null;

            UseLayoutRounding = false;

            InitializeZoom();

            // visual tree order (bottom→top, final-design §A.1): _clickable (Children[0] →
            // VisualChildren[0], the ONLY hit-testable surface), _artworkView (VisualChildren[1],
            // the whole document in one SceneRenderer pass), then any remaining Children (e.g.
            // ToolText's TextBox overlay) appended at the end so they render above the artwork.
            _clickable = new CheckeredBackground();
            Children.Add(_clickable);

            _artworkView = new ArtworkView(this);
            VisualChildren.Add(_artworkView);

            MeasureUnits.Changed += OnMeasureUnitsChanged;
            GraphicsList = new GraphicCollection(this);

            // create array of drawing tools
            ToolPointer = new ToolPointer();
            ToolText = new ToolText();
            ToolPen = new ToolPen();
            ToolBrush = new ToolBrush();
            ToolEraser = new ToolEraser(this);

            // the create lambdas close over this canvas, so a new graphic starts out with the
            // property-bar values for every skill its type declares
            var toolRectangle = new ToolDraggable<GraphicRectangle>(
                () => CursorResources.Rect,
                point => new GraphicRectangle(ObjectColor, LineWidth, new Rect(point, new Size(1, 1)))
                {
                    CornerRadius = CornerRadius,
                    DashStyle = DashStyle,
                    ShadowRadius = IsOverlayMode ? AnnotationShadow.LegacyRadius : ShapeShadowRadius,
                },
                (point, g) => g.MoveHandleTo(point, 5),
                snapMode: SnapMode.Diagonal);

            var toolFilledRectangle = new ToolDraggable<GraphicFilledRectangle>(
                () => CursorResources.Rect,
                point => new GraphicFilledRectangle(IsOverlayMode ? Color.FromArgb((byte)Math.Round(Math.Clamp(OverlayShadeOpacity,0,100) * 255 / 100), 0, 0, 0) : ObjectColor, new Rect(point, new Size(1, 1)))
                {
                    CornerRadius = CornerRadius,
                },
                (point, g) => g.MoveHandleTo(point, 5),
                snapMode: SnapMode.Diagonal);

            var toolEllipse = new ToolDraggable<GraphicEllipse>(
                () => CursorResources.Ellipse,
                point => new GraphicEllipse(ObjectColor, LineWidth, new Rect(point, new Size(1, 1)))
                {
                    Form = IsOverlayMode ? EllipseForm.Full : ObjectEllipseForm,
                    DashStyle = DashStyle,
                    ShadowRadius = IsOverlayMode ? AnnotationShadow.LegacyRadius : ShapeShadowRadius,
                },
                (point, g) => g.MoveHandleTo(point, 5),
                snapMode: SnapMode.Diagonal);

            LineTool = new ToolLine(this);

            var toolArrow = new ToolDraggable<GraphicArrow>(
                () => CursorResources.Arrow,
                point => new GraphicArrow(ObjectColor, LineWidth, point, point)
                {
                    DashStyle = DashStyle,
                    ShadowRadius = IsOverlayMode ? AnnotationShadow.LegacyRadius : ShapeShadowRadius,
                    HeadStyle = IsOverlayMode ? NewArrowHeadStyle : ObjectArrowHeadStyle,
                    HeadSizePercent = IsOverlayMode ? NewArrowHeadSizePercent : ObjectArrowHeadSizePercent,
                },
                (point, g) => g.MoveHandleTo(point, 2),
                snapMode: SnapMode.All);

            var toolMeasure = new ToolDraggable<GraphicMeasure>(
                () => CursorResources.Measure,
                point => new GraphicMeasure(ObjectColor, LineWidth, point, point, ObjectScale)
                {
                    ShadowRadius = IsOverlayMode ? AnnotationShadow.LegacyRadius : ShapeShadowRadius,
                },
                (point, g) => g.MoveHandleTo(point, 2),
                snapMode: SnapMode.All);

            ToolDesc Desc(ToolType tool, string name, ToolBase instance)
            {
                var kind = ToolKinds.GetValueOrDefault(tool);
                return new ToolDesc(name, instance, kind.ObjectType, kind.Skills);
            }

            _toolStore = new Dictionary<ToolType, ToolDesc>();
            _toolStore[ToolType.None] = Desc(ToolType.None, "Panning", new ToolPanning());
            _toolStore[ToolType.Pointer] = Desc(ToolType.Pointer, "Pointer", ToolPointer);
            _toolStore[ToolType.ImageRegion] = Desc(ToolType.ImageRegion, "Move / Delete Region", new ToolImageRegion());
            _toolStore[ToolType.Rectangle] = Desc(ToolType.Rectangle, "Rectangle", toolRectangle);
            _toolStore[ToolType.FilledRectangle] = Desc(ToolType.FilledRectangle, "Filled Rectangle", toolFilledRectangle);
            _toolStore[ToolType.Ellipse] = Desc(ToolType.Ellipse, "Ellipse", toolEllipse);
            _toolStore[ToolType.Line] = Desc(ToolType.Line, "Line", LineTool);
            _toolStore[ToolType.Arrow] = Desc(ToolType.Arrow, "Arrow", toolArrow);
            // no entry for ToolType.PolyLine: the legacy pencil is gone (the pen and the brush
            // replaced it); the enum member only survives so saved toolbar orders still parse
            _toolStore[ToolType.Pen] = Desc(ToolType.Pen, "Pen", ToolPen);
            _toolStore[ToolType.Brush] = Desc(ToolType.Brush, "Brush", ToolBrush);
            _toolStore[ToolType.Highlighter] = Desc(ToolType.Highlighter, "Highlighter", new ToolHighlighter());
            _toolStore[ToolType.Text] = Desc(ToolType.Text, "Text", ToolText);
            _toolStore[ToolType.StickyNote] = Desc(ToolType.StickyNote, "Sticky Note", new ToolStickyNote());
            _toolStore[ToolType.Count] = Desc(ToolType.Count, "Step Count", new ToolCount());
            _toolStore[ToolType.Pixelate] = Desc(ToolType.Pixelate, "Pixelate", new ToolPixelate());
            _toolStore[ToolType.Measure] = Desc(ToolType.Measure, "Measure", toolMeasure);
            // overlay-only (not in the editor's toolbar or ToolRegistry): no object type and no
            // skills, so SyncObjectState never creates a settings entry for it
            _toolStore[ToolType.Eraser] = Desc(ToolType.Eraser, "Eraser", ToolEraser);

            _autosaveThrottle = new AutosaveThrottle(this);
            _undoManager = new UndoManager(this);
            _undoManager.StateChanged += UndoManagerStateChanged;

            AddHandler(PointerPressedEvent, OnPreviewPointerPressed, RoutingStrategies.Tunnel);

            double parseDoubleOrDefault(object obj, double def)
            {
                if (obj == null) return def;
                if (obj is string str)
                    if (double.TryParse(str, NumberStyles.Float, CultureInfo.InvariantCulture, out var i))
                        return i;
                try { return Convert.ToDouble(obj, CultureInfo.InvariantCulture); }
                catch { return def; }
            }

            CommandSelectAll = new RelayCommand()
            {
                Executed = (obj) => SelectAll(),
                CanExecute = (obj) => Count > 0,
                Text = Loc.T("Ui_SelectAll_af21d982"),
                Gesture = new SimpleKeyGesture(Key.A, KeyModifiers.Control),
            };
            CommandUnselectAll = new RelayCommand()
            {
                Executed = (obj) => CancelCurrentOperation(), // this resets the tool, unselects all, etc
                CanExecute = (obj) => SelectedCount > 0,
                Text = Loc.T("Ui_UnselectAll_d60bf0bb"),
                Gesture = new SimpleKeyGesture(Key.Escape),
            };
            CommandDelete = new RelayCommand()
            {
                Executed = (obj) => Delete(),
                CanExecute = (obj) => SelectedCount > 0,
                Text = Loc.T("Ui_Delete_baeca396"),
                Gesture = new SimpleKeyGesture(Key.Delete),
            };
            CommandDeleteAll = new RelayCommand()
            {
                Executed = (obj) => DeleteAll(),
                CanExecute = (obj) => Count > 0,
                Text = Loc.T("Ui_DeleteAll_97811183"),
            };
            CommandMoveToFront = new RelayCommand()
            {
                Executed = (obj) => MoveToFront(),
                CanExecute = (obj) => SelectedCount > 0 && _obscureHandle == null,
                Text = Loc.T("Ui_MoveToFront_3e87ef2a"),
                Gesture = new SimpleKeyGesture(Key.Home),
            };
            CommandMoveToBack = new RelayCommand()
            {
                Executed = (obj) => MoveToBack(),
                CanExecute = (obj) => SelectedCount > 0 && _obscureHandle == null,
                Text = Loc.T("Ui_MoveToBack_f58b5ed2"),
                Gesture = new SimpleKeyGesture(Key.End),
            };
            CommandMoveForward = new RelayCommand()
            {
                Executed = (obj) => MoveForward(),
                CanExecute = (obj) => SelectedCount > 0 && _obscureHandle == null,
                Text = Loc.T("Ui_MoveForward_03244d3b"),
                Gesture = new SimpleKeyGesture(Key.Home, KeyModifiers.Control),
            };
            CommandMoveBackward = new RelayCommand()
            {
                Executed = (obj) => MoveBackward(),
                CanExecute = (obj) => SelectedCount > 0 && _obscureHandle == null,
                Text = Loc.T("Ui_MoveBackward_3a1635fe"),
                Gesture = new SimpleKeyGesture(Key.End, KeyModifiers.Control),
            };
            CommandResetRotation = new RelayCommand()
            {
                Executed = (obj) => ResetRotation(),
                CanExecute = (obj) => SelectedCount > 0 && _obscureHandle == null,
                Text = Loc.T("Ui_ResetRotation_bcee1268"),
            };
            CommandLock = new RelayCommand()
            {
                Executed = (obj) => SetSelectionLocked(true),
                CanExecute = (obj) => GraphicsList.SelectedItems.Any(g => !g.Locked),
                Text = Loc.T("Ui_Lock_db44b8db"),
            };
            CommandUnlock = new RelayCommand()
            {
                Executed = (obj) => SetSelectionLocked(false),
                CanExecute = (obj) => GraphicsList.SelectedItems.Any(g => g.Locked),
                Text = Loc.T("Ui_Unlock_4ac709aa"),
            };
            CommandZoomPanAuto = new RelayCommand()
            {
                Executed = (obj) => ZoomPanAuto(),
                CanExecute = (obj) => Count > 0,
                Text = Loc.T("Ui_ZoomToFitContent_709993ee"),
                GestureText = OperatingSystem.IsMacOS() ? "Cmd+0" : "Ctrl+0",
            };
            CommandZoomPanActualSize = new RelayCommand()
            {
                Executed = (obj) => ZoomPanActualSize(parseDoubleOrDefault(obj, 1)),
                CanExecute = (obj) => Count > 0,
                Text = Loc.T("Ui_ZoomToActualSize_de77efed"),
                GestureText = OperatingSystem.IsMacOS() ? "Cmd+1" : "Ctrl+1",
            };
            CommandZoomReset = new RelayCommand()
            {
                Executed = (obj) => ZoomReset(),
                Text = Loc.T("Ui_ResetZoom_91a661b2"),
            };
            CommandZoomIn = new RelayCommand()
            {
                Executed = (obj) => ZoomStepCentered(1),
                CanExecute = (obj) => NextZoomStop(1) != 0,
                Text = Loc.T("Ui_ZoomIn_0e47f09a"),
                GestureText = OperatingSystem.IsMacOS() ? "Cmd+=" : "Ctrl+=",
            };
            CommandZoomOut = new RelayCommand()
            {
                Executed = (obj) => ZoomStepCentered(-1),
                CanExecute = (obj) => NextZoomStop(-1) != 0,
                Text = Loc.T("Ui_ZoomOut_bc7b631a"),
                GestureText = OperatingSystem.IsMacOS() ? "Cmd+-" : "Ctrl+-",
            };
            CommandUndo = new RelayCommand()
            {
                Executed = (obj) => Undo(),
                CanExecute = (obj) => _keyboardPoint.HasValue || _undoManager.CanUndo,
                Text = Loc.T("Ui_Undo_0846d4aa"),
                Gesture = new SimpleKeyGesture(Key.Z, KeyModifiers.Control),
            };
            CommandRedo = new RelayCommand()
            {
                Executed = (obj) => Redo(),
                CanExecute = (obj) => _undoManager.CanRedo,
                Text = Loc.T("Ui_Redo_47994261"),
                Gesture = new SimpleKeyGesture(Key.Y, KeyModifiers.Control),
            };
            CommandCropImage = new RelayCommand()
            {
                Executed = (obj) => CropSelectedImage(),
                CanExecute = (obj) => SelectedCount == 1 && GraphicsList.SelectedItems[0] is GraphicImage,
                Text = Loc.T("Ui_Crop_98caf7c4"),
            };

            _allCommands = new[]
            {
                CommandSelectAll, CommandUnselectAll, CommandDelete, CommandDeleteAll,
                CommandMoveToFront, CommandMoveToBack, CommandMoveForward, CommandMoveBackward,
                CommandResetRotation, CommandLock, CommandUnlock, CommandUndo, CommandRedo, CommandZoomPanAuto,
                CommandZoomPanActualSize, CommandZoomIn, CommandZoomOut, CommandCropImage,
            };

            // decision table #17: ContextMenu opens at the pointer on right-click release.
            var contextMenu = new ContextMenu { Placement = PlacementMode.Pointer };
            contextMenu.Items.Add(CommandSelectAll.CreateMenuItem());
            contextMenu.Items.Add(CommandUnselectAll.CreateMenuItem());
            contextMenu.Items.Add(CommandDelete.CreateMenuItem());
            contextMenu.Items.Add(CommandDeleteAll.CreateMenuItem());
            contextMenu.Items.Add(CreateRestoreErasedAppearanceMenuItem(contextMenu));
            contextMenu.Items.Add(new Separator());
            contextMenu.Items.Add(CommandMoveToFront.CreateMenuItem());
            contextMenu.Items.Add(CommandMoveForward.CreateMenuItem());
            contextMenu.Items.Add(CommandMoveToBack.CreateMenuItem());
            contextMenu.Items.Add(CommandMoveBackward.CreateMenuItem());
            contextMenu.Items.Add(new Separator());
            contextMenu.Items.Add(CommandResetRotation.CreateMenuItem());
            contextMenu.Items.Add(CommandLock.CreateMenuItem());
            contextMenu.Items.Add(CommandUnlock.CreateMenuItem());
            contextMenu.Items.Add(new Separator());
            contextMenu.Items.Add(CommandZoomPanAuto.CreateMenuItem());
            contextMenu.Items.Add(CommandZoomPanActualSize.CreateMenuItem());
            ContextMenu = contextMenu;

            Tool = ToolType.Pointer;
        }

        private void CropSelectedImage()
        {
            if (SelectedCount != 1) return;
            var obj = GraphicsList.SelectedItems[0];
            if (obj is not GraphicImage img) return;
            img.Activate(this);
        }

        // ====================================================================
        // Styled property change dispatch (decision table #2)
        // ====================================================================

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);

            // Two-way bindings from the existing numeric/dropdown/checkbox controls update
            // the styled canvas value; route that change to the selected group as one edit.
            if (!_syncingState && _groupStyleFields?.ContainsKey(change.Property) == true)
                TryApplyGroupStyleValue(change.Property, change.NewValue);

            if (change.Property == ToolProperty)
                OnToolChanged(change.GetNewValue<ToolType>());
            else if (change.Property == GraphicsListProperty)
                OnGraphicsListChanged(change.GetOldValue<GraphicCollection>(), change.GetNewValue<GraphicCollection>());
            else if (change.Property == HandleColorProperty)
                OnHandleColorChanged(change.GetNewValue<Color>());
            else if (change.Property == ArtworkBackgroundProperty)
                OnArtworkBackgroundChanged();
            else if (change.Property == ContentScaleProperty)
            {
                OnContentScaleChanged();
                RaisePropertyChanged(ViewportZoomProperty, change.GetOldValue<double>(), change.GetNewValue<double>());
            }
            else if (change.Property == KeepDrawingToolSelectedProperty && _toolStore != null)
                ResyncToolSettings(); // a pinned geometry tool can edit a selected shape, a one-shot tool cannot
            else if (change.Property == IsOverlayModeProperty)
                OnOverlayModeChanged(change.GetNewValue<bool>());
            else if (change.Property == SelectionMarkerSizeProperty)
                InvalidateArtwork(); // preference only, never document history
            else if (change.Property == ZoomSamplingProperty)
                ApplyZoomSampling();
            else if (change.Property == SubjectNameProperty)
                RefreshSubjectDisplayName(this, EventArgs.Empty);

            if (LineTool is { HasPendingSelection: true } &&
                (change.Property == ObjectColorProperty || change.Property == LineWidthProperty ||
                 change.Property == DashStyleProperty || change.Property == ShapeShadowProperty))
                InvalidateArtwork();

            // the brush and highlighter cursors are drawn at the stroke's on-screen size
            if ((change.Property == ContentScaleProperty || change.Property == LineWidthProperty)
                && (Tool == ToolType.Brush || Tool == ToolType.Highlighter) && _toolStore != null)
                CurrentTool.Instance.SetCursor(this);
            else if (change.Property == ContentOffsetProperty)
                OnContentOffsetChanged(change.GetNewValue<Point>());
        }

        // A one-shot text gesture has just opened its editor before handing the selection
        // to the pointer. That automatic handoff must not commit the brand-new draft.
        private bool _oneShotToolHandoff;

        private void OnToolChanged(ToolType newValue)
        {
            if (_toolStore == null)
                return; // property set during construction, before the tool store exists

            if (_isToolMouseDown)
            {
                bool wasKeyboardStroke = EndKeyboardStroke();
                var wasDelegated = !IsOverlayMode && CurrentTool.Instance is ToolDrawOrSelect { HasDelegatedPress: true };
                var wasObscureTransform = CurrentTool.Instance == ToolPointer && ToolPointer.HasPendingObscureTransform;
                bool wasRegionDraft = CurrentTool.Instance.HasPendingSelection;
                // if there is an operation in progress while the tool changes, try to abort it
                bool wasBrushTransform = CurrentTool.Instance == ToolPointer && ToolPointer.HasBrushTransformDrag;
                if ((_obscureHandle != null && CurrentTool.Instance == ToolPointer) || wasBrushTransform)
                    ToolPointer.EndDelegatedGesture(this);
                CurrentTool.Instance.AbortOperation(this);
                _isToolMouseDown = false;
                // Finish delegated editor gestures on an explicit tool switch as well as Escape;
                // clear the press first so releasing capture cannot trigger another cancellation.
                if (wasKeyboardStroke || wasDelegated || wasObscureTransform || wasBrushTransform || wasRegionDraft || CurrentTool.Instance is ToolImageRegion)
                {
                    _skipCancelledRepeatRelease = true;
                    ReleaseMouseCapture();
                }
                // drag over: the drag may have cleared Bounds caches without a raise
                GraphicsList?.RequestValidation();
            }

            // a persisted name that no longer has a tool (the legacy pencil) falls back to the
            // pointer — through the property, so Tool and CurrentTool never disagree
            if ((IsOverlayMode && newValue == ToolType.ImageRegion) || !_toolStore.TryGetValue(newValue, out var desc))
            {
                Tool = ToolType.Pointer;
                return;
            }

            // the outgoing tool finalizes anything it holds between gestures (a pen path still
            // being extended) so the switch never leaves a half-built graphic behind. Its commit
            // may already have run SyncObjectState against the new Tool value with the OLD
            // CurrentTool, so the resync below is forced rather than early-outing on it.
            if (!_oneShotToolHandoff || CurrentTool.Instance is not global::Prisc.Drawing.Tools.ToolText)
                CurrentTool.Instance?.CommitPending(this);
            _syncStateForced = true;

            // Remember an explicitly selected effect before its selection proxy is
            // discarded on entering the eraser. The eraser itself shows no trackers.
            if(newValue==ToolType.Eraser) ToolEraser.PreferEffect(_obscureHandle?.EraserTarget);
            else ToolEraser.PreferEffect(null);
            CurrentTool = desc;
            RefreshEraserFootprint();
            if (newValue != ToolType.Pointer && (IsOverlayMode || newValue is not (ToolType.Brush or ToolType.Highlighter)))
                foreach (var brush in GraphicsList.SelectedItems.OfType<GraphicBrush>()) brush.EndTransformEditing();
            if (newValue is not (ToolType.Pointer or ToolType.None)) ClearObscureSelection();
            CurrentTool.Instance.SetCursor(this);
            SetHoveredGraphic(null);
            SetHoveredGraphics(null);

            SyncObjectState();
        }

        private void OnOverlayModeChanged(bool overlay)
        {
            if (_clickable == null)
                return; // property set during construction

            // the surface stays the one hit-testable child (so the tools keep receiving the
            // pointer), it just stops painting the checker over the desktop
            _clickable.IsTransparent = overlay;
            _clickable.InvalidateVisual();

            if (overlay)
            {
                // the overlay host owns the right button (it drops to click-through)
                ContextMenu = null;
                ContentOffset = default;
                ApplyOverlayScale();
            }
        }

        /// <summary>
        /// Pins the view at 1:1 with the screen: ContentScale = DpiZoom makes the render scale
        /// (ContentScale / DpiZoom) exactly 1, so canvas units are DIPs and
        /// <see cref="CanvasUiElementScale"/> is 1; the offset is zero. Re-applied whenever the
        /// window's scaling changes (OnLoaded, UpdateForScalingChange).
        /// </summary>
        private void ApplyOverlayScale()
        {
            ContentScale = DpiZoom;
            ContentOffset = default;
            if (_translateTransform != null)
            {
                // the offset setter only re-floors the display translate when the value changed
                _translateTransform.X = 0;
                _translateTransform.Y = 0;
            }

            UpdateScaleTransform();
            UpdateClickableSurface();
        }

        private void OnGraphicsListChanged(GraphicCollection oldValue, GraphicCollection newValue)
        {
            if (oldValue != null)
            {
                oldValue.PropertyChanged -= GraphicsListPropertyChanged;
                oldValue.Clear();
            }

            newValue.PropertyChanged += GraphicsListPropertyChanged;
            _artworkView.InvalidateVisual();
        }

        private void OnHandleColorChanged(Color newValue)
        {
            GraphicBase.HandleBrush = RenderResources.GetBrush(newValue);
            _artworkView?.InvalidateVisual();
        }

        private void OnArtworkBackgroundChanged()
        {
            // history dirt for the commit path (final-design §B.2): the undo engine consumes this
            // alongside GraphicCollection.ConsumeDirty() to know a document-level compare is needed
            _documentDirtySinceCommit = true;
            _artworkView?.InvalidateVisual();
        }

        private void OnContentScaleChanged()
        {
            if (_scaleTransform2 == null)
                return;
            UpdateScaleTransform();
            UpdateClickableSurface();
            _isAutoFit = false;
            // zoom in/out disable at either end of the stops
            CommandZoomIn?.RaiseCanExecuteChanged();
            CommandZoomOut?.RaiseCanExecuteChanged();
        }

        private void OnContentOffsetChanged(Point newValue)
        {
            if (_translateTransform == null)
                return;
            double dpiZoom = DpiZoom;
            // translate floored to whole device pixels so screenshots stay sharp
            _translateTransform.X = Math.Floor(newValue.X * dpiZoom) / dpiZoom;
            _translateTransform.Y = Math.Floor(newValue.Y * dpiZoom) / dpiZoom;
            UpdateClickableSurface();
            _isAutoFit = false;
        }

        // ====================================================================
        // Graphic operations
        // ====================================================================

        private void ApplyGraphicPropertyChange<TType, T>(T newValue, Func<TType, T> getTextProp, Action<TType, T> setTextProp)
            where TType : GraphicBase
        {
            bool wasChange = false;

            foreach (GraphicBase g in GraphicsList.SelectedItems)
            {
                if (g is TType obj)
                {
                    if (!Equals(getTextProp(obj), newValue))
                    {
                        setTextProp(obj, newValue);
                        wasChange = true;
                    }
                }
            }

            if (wasChange)
            {
                AddCommandToHistory(true);
            }
        }

        // ---- measure units --------------------------------------------------------------

        /// <summary>Calibrates the canvas's measure units so that <paramref name="reference"/>'s
        /// line reads <paramref name="length"/> <paramref name="unit"/>; every measure on the canvas
        /// then reads in that unit. Document state: saved with the session and undoable.</summary>
        public void SetMeasureUnits(GraphicMeasure reference, double length, string unit)
        {
            ArgumentNullException.ThrowIfNull(reference);
            unit = Drawing.MeasureUnits.NormalizeUnit(unit);
            if (unit == null || !double.IsFinite(length) || length <= 0 || reference.PixelLength <= 0)
                throw new ArgumentException("A measure unit needs a name, a positive length and a line with length.");
            if (MeasureUnits.Set(new MeasureUnits(unit, reference.PixelLength / length)))
                AddCommandToHistory(false);
        }

        /// <summary>Returns every measure on the canvas to reading in canvas pixels.</summary>
        public void ResetMeasureUnits()
        {
            if (MeasureUnits.Set(null))
                AddCommandToHistory(false);
        }

        // the history engine's write path: no commit, the engine owns the shadow
        internal void RestoreMeasureUnits(MeasureUnits units) => MeasureUnits.Set(units);

        private void OnMeasureUnitsChanged(object sender, EventArgs e)
        {
            _documentDirtySinceCommit = true;

            // every measure's label (and so its bounds) derives from the units; no graphic field
            // changed, so drop the caches by hand and let the frame validator repaint once
            foreach (var g in GraphicsList)
            {
                if (g is GraphicMeasure)
                    g.RenderCache.Clear(InvalidationAspects.Bounds | InvalidationAspects.Geometry | InvalidationAspects.Text);
            }
            GraphicsList.RequestValidation();
        }

        public Bitmap DrawGraphicsToBitmap() => GraphicsList.DrawGraphicsToBitmap(new ImmutableSolidColorBrush(ArtworkBackground));

        public void AddGraphic(GraphicBase g)
        {
            PrepareExplicitObjectPlacement();

            // center the object in the current viewport. The viewport→canvas inverse is
            // (v - offset) / s with s = ContentScale/DpiZoom (UpdateScaleTransform) — dividing by
            // ContentScale alone lands the graphic at 1/DpiZoom of the intended spot, i.e. dragged
            // toward the origin rather than centered, on any monitor above 100%.
            var itemBounds = g.Bounds;
            var scale = ContentScale / DpiZoom;
            var transformX = (-itemBounds.Left - itemBounds.Width / 2) + ((Bounds.Width / 2 - ContentOffset.X) / scale);
            var transformY = (-itemBounds.Top - itemBounds.Height / 2) + ((Bounds.Height / 2 - ContentOffset.Y) / scale);
            g.Move(transformX, transformY);

            // only the newly added item should be selected
            this.UnselectAll();
            g.IsSelected = true;
            g.Normalize();
            this.GraphicsList.Add(g);
            AddCommandToHistory(false);
        }

        public void AddGraphics(GraphicBase[] graphics)
        {
            if (graphics.Length is 0 or 1)
            {
                if (graphics.Length == 1)
                {
                    AddGraphic(graphics[0]);
                }
                return;
            }

            PrepareExplicitObjectPlacement();

            // center the collection of items in the current viewport
            Rect bounds = graphics[0].Bounds;
            for (int i = 1; i < graphics.Length; i++)
                bounds = bounds.Union(graphics[i].Bounds);

            // same viewport→canvas inverse as AddGraphic: s = ContentScale/DpiZoom, not ContentScale
            var scale = ContentScale / DpiZoom;
            var transformX = (-bounds.Left - bounds.Width / 2) + ((Bounds.Width / 2 - ContentOffset.X) / scale);
            var transformY = (-bounds.Top - bounds.Height / 2) + ((Bounds.Height / 2 - ContentOffset.Y) / scale);

            foreach (var g in graphics)
                g.Move(transformX, transformY);

            // only the newly added items should be selected
            this.UnselectAll();
            foreach (var g in graphics)
            {
                g.IsSelected = true;
                g.Normalize();
                this.GraphicsList.Add(g);
            }
            AddCommandToHistory(false);
        }

        /// <summary>Clipboard/file placement is an explicit object insertion rather than a drawing
        /// gesture. Leave the inserted object manipulable (the pointer owns resize handles).</summary>
        private void PrepareExplicitObjectPlacement()
        {
            if (!IsOverlayMode && KeepDrawingToolSelected)
            {
                CommitTextEdit();
                Tool = ToolType.Pointer;
            }
        }

        public void SetBackgroundColor(Color clr)
        {
            CommitPendingToolWork();
            ArtworkBackground = clr;
            AddCommandToHistory(true);
        }

        /// <summary>
        /// The commands that commit a step of their own while a tool may be holding a multi-gesture
        /// edit between pointer events (a pen path still being extended) let the tool finish that
        /// edit as its own step first — the same order Undo/Redo use — so the command's step never
        /// swallows a half-built graphic, and undoing it never leaves a partial path behind.
        /// </summary>
        private void CommitPendingToolWork() => CurrentTool.Instance?.CommitPending(this);

        private GraphicObscureHandle _obscureHandle;

        // A redaction is independently selectable only under the ordinary pointer. Its ephemeral
        // handle uses the same lock/delete/drag primitives as other shapes, but does not touch
        // persisted scene membership or the underlying image selection.
        internal GraphicBase ResolveObscureSelection(GraphicBase hit, Point point, bool cycle = false)
        {
            if (IsOverlayMode || hit is not GraphicImage img || img.Editing) return hit;
            var hits = img.ObscuresAt(point);
            if (hits.Length == 0) return hit;
            int index = hits[0];
            if (_obscureHandle != null)
            {
                var previous = Array.FindIndex(hits, i => _obscureHandle.Matches(img, i));
                if (previous >= 0)
                {
                    if (!cycle) return _obscureHandle;
                    index = hits[(previous + 1) % hits.Length];
                }
            }
            UnselectAll();
            var proxy = new GraphicObscureHandle(this, img, index);
            _obscureHandle = proxy;
            GraphicsList.Add(proxy);
            return proxy;
        }

        internal void ClearObscureSelectionForPointer() => ClearObscureSelection();

        private void ClearObscureSelection(GraphicBase[] keep = null)
        {
            if (_obscureHandle == null || (keep != null && keep.Contains(_obscureHandle))) return;
            var old = _obscureHandle;
            _obscureHandle = null;
            GraphicsList?.Remove(old);
        }

        public void SelectAll()
        {
            if (Tool == ToolType.Eraser && ToolEraser.AllOverlays) return;
            ClearObscureSelection();
            // batch path (final-design §A.4): the collection flips IsSelected in one O(n) sweep
            // with a single deferred SelectedItems rebuild instead of a rebuild per item
            GraphicsList.SelectAll();
        }

        public void UnselectAll()
        {
            ClearObscureSelection();
            GraphicsList.UnselectAll();
        }

        public void UnselectAllExcept(params GraphicBase[] excluded)
        {
            ClearObscureSelection(excluded);
            GraphicsList.UnselectAllExcept(excluded);
        }

        // ====================================================================
        // Layers-panel mutation seam (opt-in editor features): explicit per-graphic operations
        // the panel drives regardless of the current canvas selection.
        // ====================================================================

        /// <summary>Toggles a graphic's Hidden flag. If it becomes hidden while selected it is
        /// unselected first (a hidden graphic is not canvas-interactive).</summary>
        public void ToggleHidden(GraphicBase g)
        {
            if (g == null || !GraphicsList.Contains(g) || g is GraphicFilledRectangle { IsRegionCover: true, Locked: true })
                return;

            CommitPendingToolWork();

            if (!g.Hidden && g.IsSelected)
                g.IsSelected = false; // becoming hidden: drop it from the canvas selection first

            g.Hidden = !g.Hidden;
            AddCommandToHistory(false);
            GraphicsList.RequestValidation();
        }

        /// <summary>Toggles a graphic's Locked flag. Any existing (panel-driven) selection is left
        /// as-is — a locked graphic remains a valid panel selection.</summary>
        public void ToggleLocked(GraphicBase g)
        {
            if (g == null || !GraphicsList.Contains(g))
                return;

            CommitPendingToolWork();
            g.Locked = !g.Locked;
            GraphicLockChangedByUser?.Invoke(g, g.Locked);
            if (g is GraphicObscureHandle) _syncStateForced = true;
            if (g is GraphicImage && g.IsSelected) ResyncToolSettings();
            AddCommandToHistory(false);
            GraphicsList.RequestValidation();
            if (g.IsSelected && !IsOverlayMode && KeepDrawingToolSelected && IsGeometryDrawingTool(Tool)
                && SelectedCount > 1)
                ResyncToolSettings();
            RequeryCommands();
        }

        /// <summary>Applies the global preference to a specific original image without changing
        /// its serialized lock or creating a history step.</summary>
        public void ApplyOriginalImageLock(GraphicImage image, bool locked)
        {
            if (image == null || !GraphicsList.Contains(image))
                return;
            var changed = image.IsSelected && (!image.IsOriginalSessionImage || image.Locked != locked);
            image.ApplyOriginalSessionLock(locked);
            if (changed) ResyncToolSettings();
            GraphicsList.RequestValidation();
            RequeryCommands();
        }

        /// <summary>Locks or unlocks every selected graphic. The selection is kept, so the
        /// handles come and go in place. One history step; a no-op when nothing would change.</summary>
        public void SetSelectionLocked(bool locked)
        {
            var selected = GraphicsList.SelectedItems;
            if (selected.All(g => g.Locked == locked))
                return;

            CommitPendingToolWork();
            foreach (var g in selected)
            {
                if (g.Locked == locked)
                    continue;
                g.Locked = locked;
                GraphicLockChangedByUser?.Invoke(g, locked);
            }
            if (selected.Any(g => g is GraphicObscureHandle)) _syncStateForced = true;
            if (selected.Any(g => g is GraphicImage)) ResyncToolSettings();
            AddCommandToHistory(false);
            GraphicsList.RequestValidation();
            if (!IsOverlayMode && KeepDrawingToolSelected && IsGeometryDrawingTool(Tool) && SelectedCount > 1)
                ResyncToolSettings();
            RequeryCommands(); // Lock/Unlock CanExecute read the flags, which raise no selection change
        }

        /// <summary>
        /// Panel-driven selection: additive toggles the graphic's selection, non-additive makes it
        /// the sole selection. Deliberately bypasses the canvas hit-test rules so the panel can
        /// select even a locked graphic. No history commit — selection is transient; the change
        /// flows through the SelectedItems validation funnel, which raises PropertyChanged and drives
        /// the property-bar SyncObjectState.
        /// </summary>
        public void SetPanelSelection(GraphicBase g, bool additive)
        {
            if (Tool == ToolType.Eraser && ToolEraser.AllOverlays) return;
            if (g == null || !GraphicsList.Contains(g))
                return;
            if (g is GraphicFilledRectangle { IsRegionCover: true } cover)
            {
                if (cover.Locked) return;
                // A deliberate layer selection from another tool must edit this fill,
                // not that tool's creation defaults.
                if (Tool != ToolType.Pointer) Tool = ToolType.Pointer;
            }
            if (g is not GraphicObscureHandle) ClearObscureSelection();

            if (additive)
            {
                g.IsSelected = !g.IsSelected;
            }
            else
            {
                UnselectAllExcept(g);
                g.IsSelected = true;
            }
        }

        /// <summary>
        /// Reorders a single graphic to <paramref name="newIndex"/> (clamped) regardless of the
        /// current selection. Uses the same RemoveAt+Insert approach as <see cref="MoveToIndex"/>.
        /// </summary>
        public void MoveGraphicToIndex(GraphicBase g, int newIndex)
        {
            if (g == null || !GraphicsList.Contains(g) || g is GraphicFilledRectangle { IsRegionCover: true, Locked: true })
                return;

            int currentIndex = GraphicsList.IndexOf(g);
            if (newIndex < 0)
                newIndex = 0;
            if (newIndex > Count - 1)
                newIndex = Count - 1;
            if (newIndex == currentIndex)
                return;

            CommitPendingToolWork();
            GraphicsList.RemoveAt(currentIndex);
            if (newIndex > GraphicsList.Count)
                GraphicsList.Add(g);
            else
                GraphicsList.Insert(newIndex, g);

            // RemoveAt→DisconnectFromParent cleared g's PropertyChanged delegates (skill bindings +
            // BoundGraphicPropertyChanged); force the StateChanged-driven SyncObjectState to rebind
            // even though the selection array instance is unchanged.
            _syncStateForced = true;
            AddCommandToHistory(false);
            GraphicsList.RequestValidation();
            // a no-op commit raises no StateChanged, so resync here to guarantee the forced rebind
            // still happens (early-outs to O(1) when the commit already ran it).
            SyncObjectState();
        }

        public void Delete()
        {
            DeleteGraphics(GraphicsList.SelectedItems);
        }

        /// <summary>
        /// Removes every one of <paramref name="targets"/> still in the list as ONE history step
        /// (none when nothing was removed). The selection is left alone: the eraser deletes what
        /// it hovers or marquees without ever selecting it. Returns whether anything was removed.
        /// </summary>
        public bool DeleteGraphics(IReadOnlyCollection<GraphicBase> targets)
        {
            if (targets == null || targets.Count == 0)
                return false;

            bool wasChange = false;
            foreach (var g in targets)
            {
                if (g is GraphicFilledRectangle { IsRegionCover: true, Locked: true })
                    continue;
                if (g is GraphicObscureHandle handle && ReferenceEquals(handle, _obscureHandle))
                {
                    handle.RemoveEffect();
                    _obscureHandle = null;
                }
                if (GraphicsList.Remove(g))
                    wasChange = true;
            }

            if (wasChange)
            {
                AddCommandToHistory(false);
            }

            return wasChange;
        }

        public void DeleteAll()
        {
            ClearObscureSelection();
            if (GraphicsList.Count > 0)
            {
                GraphicsList.Clear();
                AddCommandToHistory(false);
            }
        }

        public void RestoreState(JsonObject data)
        {
            ClearObscureSelection();
            SetImageRegion(null, false);
            var prev = _syncingState;
            _syncingState = true;
            try
            {
                // any armed autosave tail belongs to the document being replaced — drop it
                // (contract #23: no StateUpdated raise on restore-load)
                _autosaveThrottle.Cancel();

                // in-place load (final-design §B.4): deserialize, Normalize each, Clear+AddRange
                // into the SAME collection, seed the committed shadow, no StateChanged raise
                _undoManager.ClearHistory(data);

                // release escape hatch (final-design risk #5): the first commit after a restore
                // full-scans the document, so a load-time mutation that somehow bypassed the
                // PropertyChanged funnel still lands in history
                _undoManager.FullScanNextCommit = true;

                _syncStateForced = true; // property-bar bindings must resync to the loaded doc
            }
            finally
            {
                _syncingState = prev;
            }

            // ClearHistory raised Count (and requeried) while the OLD history node was still
            // current, then reset _node without a StateChanged raise (contract #23) — refresh
            // Undo/Redo CanExecute against the reset history.
            RequeryCommands();
        }

        public void Nudge(int offsetX, int offsetY)
        {
            if (SelectedCount > 0 && (offsetX != 0 || offsetY != 0))
            {
                CommitPendingToolWork();
                foreach (var obj in GraphicsList.SelectedItems)
                {
                    if (!obj.Locked)
                        obj.Move(offsetX, offsetY);
                }
                // route through AddCommandToHistory so the _syncingState re-entrancy guard is
                // enforced uniformly at the single commit choke point
                AddCommandToHistory(true);
            }
        }

        public void MoveToFront()
        {
            MoveToIndex(int.MaxValue);
        }

        public void MoveForward()
        {
            int idx = GraphicsList.IndexOf(b => b.IsSelected);
            if (idx >= 0)
            {
                MoveToIndex(idx + 1);
            }
        }

        public void MoveBackward()
        {
            int idx = GraphicsList.IndexOf(b => b.IsSelected);
            if (idx >= 0)
            {
                MoveToIndex(idx == 0 ? 0 : idx - 1);
            }
        }

        public void MoveToBack()
        {
            MoveToIndex(0);
        }

        private void MoveToIndex(int idx)
        {
            CommitPendingToolWork();

            List<GraphicBase> list = new List<GraphicBase>();

            for (int i = Count - 1; i >= 0; i--)
            {
                if (this[i].IsSelected)
                {
                    list.Add(this[i]);
                    GraphicsList.RemoveAt(i);
                }
            }

            var shouldAdd = idx > GraphicsList.Count;

            if (list.Count > 0)
            {
                foreach (GraphicBase g in list)
                {
                    if (shouldAdd)
                    {
                        GraphicsList.Add(g);
                    }
                    else
                    {
                        GraphicsList.Insert(idx, g);
                    }
                }
                // RemoveAt→DisconnectFromParent cleared the selected graphics' PropertyChanged
                // delegates (skill bindings + BoundGraphicPropertyChanged); force the
                // StateChanged-driven SyncObjectState to rebind even though the selection array
                // instance is unchanged.
                _syncStateForced = true;
                AddCommandToHistory(false);
                // a no-op move (graphic already at the target index) commits an empty change set,
                // which raises no StateChanged — resync here so the forced rebind still happens
                // (early-outs to O(1) when the commit already ran it)
                SyncObjectState();
            }
        }

        public void ResetRotation()
        {
            ApplyGraphicPropertyChange<GraphicRectangle, double>(0, t => t.Angle, (t, v) => t.Angle = v);
        }

        // ---- styles ---------------------------------------------------------------------

        /// <summary>The skills that make up a graphic's style: everything the property bar edits
        /// except geometry (angle) and per-object state (crop, cursor).</summary>
        private const Skill StyleSkills = Skill.Color | Skill.Fill | Skill.Stroke | Skill.Radius | Skill.DashStyle | Skill.Shadow | Skill.ArrowHead | Skill.ArrowHeadSize
                                          | Skill.Font | Skill.FontFamily | Skill.Scale;

        /// <summary>One style property: the skill that exposes it, the graphic type that carries
        /// it, its property on that graphic, and the <see cref="SavedToolSettings"/> property new
        /// graphics read it from. Mirrors the skill bindings in <see cref="SyncObjectState"/>.</summary>
        private record struct StyleProp(Skill Skill, Type GraphicType, Func<GraphicBase, string> GraphicProp, string Setting);

        private static readonly StyleProp[] StyleProps =
        {
            new(Skill.Color, typeof(GraphicBase), g => g.ColorPropertyName, nameof(SavedToolSettings.ObjectColor)),
            new(Skill.Fill, typeof(GraphicText), _ => nameof(GraphicText.ObjectColor), nameof(SavedToolSettings.FillColor)),
            new(Skill.Stroke, typeof(GraphicBase), _ => nameof(GraphicBase.LineWidth), nameof(SavedToolSettings.LineWidth)),
            new(Skill.Radius, typeof(GraphicRectangle), _ => nameof(GraphicRectangle.CornerRadius), nameof(SavedToolSettings.CornerRadius)),
            new(Skill.DashStyle, typeof(GraphicBase), _ => nameof(GraphicBase.DashStyle), nameof(SavedToolSettings.DashStyle)),
            new(Skill.ArrowHead, typeof(GraphicArrow), _ => nameof(GraphicArrow.HeadStyle), nameof(SavedToolSettings.ArrowHeadStyle)),
            new(Skill.ArrowHeadSize, typeof(GraphicArrow), _ => nameof(GraphicArrow.HeadSizePercent), nameof(SavedToolSettings.ArrowHeadSizePercent)),
            new(Skill.Shadow, typeof(GraphicBase), _ => nameof(GraphicBase.ShadowRadius), nameof(SavedToolSettings.ShadowRadius)),
            new(Skill.Font | Skill.FontFamily, typeof(GraphicText), _ => nameof(GraphicText.FontName), nameof(SavedToolSettings.FontFamily)),
            new(Skill.Font, typeof(GraphicText), _ => nameof(GraphicText.FontWeight), nameof(SavedToolSettings.FontWeight)),
            new(Skill.Font, typeof(GraphicText), _ => nameof(GraphicText.FontStretch), nameof(SavedToolSettings.FontStretch)),
            new(Skill.Font, typeof(GraphicText), _ => nameof(GraphicText.FontSize), nameof(SavedToolSettings.FontSize)),
            new(Skill.Font, typeof(GraphicText), _ => nameof(GraphicText.FontStyle), nameof(SavedToolSettings.FontStyle)),
            new(Skill.Scale, typeof(GraphicStickyNote), _ => nameof(GraphicStickyNote.Scale), nameof(SavedToolSettings.Scale)),
            new(Skill.Scale, typeof(GraphicMeasure), _ => nameof(GraphicMeasure.Scale), nameof(SavedToolSettings.Scale)),
        };

        /// <summary>The style properties <paramref name="g"/> exposes, as (graphic property, setting).</summary>
        private static IEnumerable<(PropertyInfo Graphic, PropertyInfo Setting)> GetStyleProps(GraphicBase g)
        {
            var skills = g.GetType().GetCustomAttribute<GraphicDescAttribute>()?.Skills ?? Skill.None;
            foreach (var p in StyleProps)
            {
                if ((skills & p.Skill) == Skill.None || !p.GraphicType.IsInstanceOfType(g))
                    continue;
                yield return (g.GetType().GetProperty(p.GraphicProp(g)), typeof(SavedToolSettings).GetProperty(p.Setting));
            }
        }

        private GraphicBase StyleSubject
            => HasStyleSubject && GraphicsList.SelectedItems is { Length: 1 } sel ? sel[0] : null;

        /// <summary>The tool that draws graphics like the selected one, or null when there is no
        /// style subject.</summary>
        public ToolType? StyleSubjectTool => StyleSubject is { } g ? ToolForGraphicType(g.GetType()) : null;

        /// <summary>The tool that draws graphics of exactly <paramref name="type"/>, or null when
        /// none does (images).</summary>
        private ToolType? ToolForGraphicType(Type type)
        {
            if (_toolStore == null)
                return null;
            // Line has two creation modes sharing one set of style defaults.
            if (type == typeof(GraphicPolyline)) return ToolType.Line;
            foreach (var (tool, desc) in _toolStore)
                if (desc.ObjectType == type)
                    return tool;
            return null;
        }

        /// <summary>The settings the given tool draws with: the host's
        /// <see cref="ToolSettingsResolver"/>, or the editor's persisted settings.</summary>
        public SavedToolSettings ResolveToolSettings(ToolType tool)
            => ToolSettingsResolver != null ? ToolSettingsResolver(tool) : SettingsRoot.Current.Editor.GetToolSettings(tool);

        /// <summary>Applies the selected graphic's style to every other graphic of exactly the same
        /// type (an arrow's goes to arrows, not to lines), as one undo step. Returns how many
        /// graphics changed.</summary>
        public int CopyStyleToSimilar()
        {
            var source = StyleSubject;
            if (source == null)
                return 0;

            var props = GetStyleProps(source).Select(p => p.Graphic).ToArray();
            int changed = 0;
            foreach (var g in GraphicsList)
            {
                if (ReferenceEquals(g, source) || g.GetType() != source.GetType() ||
                    g is GraphicFilledRectangle { IsRegionCover: true })
                    continue;

                bool any = false;
                foreach (var prop in props)
                {
                    var value = prop.GetValue(source);
                    if (!Equals(prop.GetValue(g), value))
                    {
                        prop.SetValue(g, value);
                        any = true;
                    }
                }
                if (any)
                    changed++;
            }

            if (changed > 0)
                AddCommandToHistory(false);
            return changed;
        }

        /// <summary>Writes the selected graphic's style into <paramref name="settings"/>, so the
        /// tool that draws it makes new graphics that look the same. Returns false when there is
        /// no style subject.</summary>
        public bool CopyStyleToSettings(SavedToolSettings settings)
        {
            var source = StyleSubject;
            if (source == null)
                return false;

            foreach (var (graphic, setting) in GetStyleProps(source))
            {
                // A sticky note's manually chosen paper is per-note. New notes retain their
                // automatic paper cycle; don't save an unused fill setting.
                if (source is GraphicStickyNote && setting.Name == nameof(SavedToolSettings.FillColor))
                    continue;
                setting.SetValue(settings, graphic.GetValue(source));
            }

            // The fill just saved is this plain text's own; auto-fill would pick another one.
            if (source is GraphicText and not GraphicStickyNote &&
                source.GetType().GetCustomAttribute<GraphicDescAttribute>()!.Skills.HasFlag(Skill.Fill))
                settings.AutoFill = false;
            return true;
        }

        public void Undo()
        {
            if (CancelKeyboardStroke()) return;
            ClearObscureSelection();
            // a pen path still being extended becomes its own step first, so this undo takes
            // that path back rather than whatever came before it
            CurrentTool.Instance.CommitPending(this);

            // the delta apply writes fields directly (bypassing property setters), so the
            // property bar must rebind even when the selection/tool inputs look unchanged
            _syncStateForced = true;

            var prev = _syncingState;
            _syncingState = true;
            try
            {
                _undoManager.Undo();
            }
            finally
            {
                _syncingState = prev;
            }
        }

        public void Redo()
        {
            if (CancelKeyboardStroke()) return;
            ClearObscureSelection();
            CurrentTool.Instance.CommitPending(this);

            _syncStateForced = true;

            var prev = _syncingState;
            _syncingState = true;
            try
            {
                _undoManager.Redo();
            }
            finally
            {
                _syncingState = prev;
            }
        }

        // ====================================================================
        // Visual children management (decision table #1)
        // ====================================================================

        internal void InternalAddVisualChild(Visual child) => VisualChildren.Add(child);

        internal void InternalRemoveVisualChild(Visual child) => VisualChildren.Remove(child);

        /// <summary>
        /// Children added through <see cref="Panel.Children"/> (e.g. ToolText's TextBox overlay) are
        /// always appended to the END of VisualChildren so they render above the artwork.
        /// The base Panel implementation inserts at the logical index, which would interleave them
        /// with our manually managed visuals (_clickable, _artworkView).
        /// </summary>
        protected override void ChildrenChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                {
                    var controls = e.NewItems.OfType<Control>().ToList();
                    LogicalChildren.InsertRange(Math.Min(e.NewStartingIndex, LogicalChildren.Count), controls);
                    foreach (var c in controls)
                        VisualChildren.Add(c);
                    break;
                }
                case NotifyCollectionChangedAction.Remove:
                {
                    foreach (var c in e.OldItems.OfType<Control>())
                    {
                        LogicalChildren.Remove(c);
                        VisualChildren.Remove(c);
                    }
                    break;
                }
                case NotifyCollectionChangedAction.Replace:
                {
                    foreach (var c in e.OldItems.OfType<Control>())
                    {
                        LogicalChildren.Remove(c);
                        VisualChildren.Remove(c);
                    }
                    var added = e.NewItems.OfType<Control>().ToList();
                    LogicalChildren.InsertRange(Math.Min(e.NewStartingIndex, LogicalChildren.Count), added);
                    foreach (var c in added)
                        VisualChildren.Add(c);
                    break;
                }
                case NotifyCollectionChangedAction.Move:
                    // logical-only reorder; not used by Prisc
                    break;
                default:
                    throw new NotSupportedException("Reset is not supported on the Children collection.");
            }

            InvalidateMeasure();
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var result = base.ArrangeOverride(finalSize);

            // _artworkView is a visual-only child (not in Children), so the Canvas layout pass
            // does not see it; arrange it over the full canvas. Its content draws at absolute
            // canvas coordinates and is not clipped to these bounds (the EditorWindow Border
            // ClipToBounds provides the viewport clip), same as the old graphic visuals.
            _artworkView.Measure(Size.Infinity);
            _artworkView.Arrange(new Rect(finalSize));
            _eraserFootprint?.Measure(Size.Infinity);
            _eraserFootprint?.Arrange(new Rect(finalSize));

#if DEBUG
            // final-design §A.3: Visual.Effect is never used again anywhere in the canvas tree
            foreach (var child in VisualChildren)
                System.Diagnostics.Debug.Assert(child.Effect == null,
                                                "Visual.Effect must not be used in the DrawingCanvas tree (final-design §A.3)");
#endif

            return result;
        }

        /// <summary>
        /// One re-record of the whole artwork (final-design §A.4). Called by the collection's
        /// frame validator (once per frame, no matter how many changes arrived) and by the
        /// Dpi/HandleColor/ArtworkBackground retargets.
        /// </summary>
        internal void InvalidateArtwork() => _artworkView?.InvalidateVisual();

        /// <summary>
        /// The graphic under the pointer tool while the mouse is up, set by its hover hit-test; null
        /// for none. The scene pass outlines it unless it is already selected.
        /// </summary>
        internal GraphicBase HoveredGraphic { get; private set; }

        internal void SetHoveredGraphic(GraphicBase graphic)
        {
            if (ReferenceEquals(HoveredGraphic, graphic))
                return;

            HoveredGraphic = graphic;
            _artworkView?.InvalidateVisual();
        }

        /// <summary>
        /// The graphics the eraser's marquee currently encloses, each outlined like
        /// <see cref="HoveredGraphic"/> (same pen, same suppression rules); null for none.
        /// </summary>
        internal IReadOnlySet<GraphicBase> HoveredGraphics { get; private set; }

        internal void SetHoveredGraphics(IEnumerable<GraphicBase> graphics)
        {
            var set = graphics == null ? null : new HashSet<GraphicBase>(graphics, ReferenceEqualityComparer.Instance);
            if (set is { Count: 0 })
                set = null;

            if (HoveredGraphics == null && set == null)
                return;
            if (HoveredGraphics != null && set != null && HoveredGraphics.SetEquals(set))
                return;

            HoveredGraphics = set;
            _artworkView?.InvalidateVisual();
        }

        // ====================================================================
        // Text-edit seam (the overlay commits an open text edit before toolbar actions)
        // ====================================================================

        /// <summary>ToolText reports its in-place TextBox opening and closing here.</summary>
        internal void SetTextEditing(bool editing)
        {
            if (IsTextEditing == editing)
                return;

            IsTextEditing = editing;
            TextEditingChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Ends an open text edit as a click on the canvas would: focusing the canvas takes focus
        /// off the TextBox, whose LostFocus runs the text tool's FinishEdit. No-op otherwise.
        /// </summary>
        public void CommitTextEdit()
        {
            if (!IsTextEditing)
                return;
            Focus();
            // The edit's initial focus is dispatcher-posted. A rapid next press before it
            // lands cannot raise LostFocus; finish that editor explicitly before another starts.
            if (IsTextEditing)
                foreach (var tool in _toolStore.Values.Select(d => d.Instance).OfType<ToolText>())
                {
                    if (!IsTextEditing)
                        break;
                    tool.CommitPending(this);
                }
        }

        /// <summary>
        /// A drawing gesture is over (ToolBase.OnMouseUp or a finished pen path). In
        /// repeat mode keep the tool ready for another drawing. Geometry and text tools may
        /// delegate a later press on an eligible finished graphic to the pointer. A text editor stays open.
        /// Without repeat mode hand the selected object back to the pointer as before.
        /// </summary>
        internal void OnToolGestureEnded()
        {
            // Tools such as region extraction may explicitly hand their new object to the
            // pointer. Do not clear that selection just because repeat mode is enabled.
            if (!IsOverlayMode && Tool == ToolType.Pointer)
            {
                Cursor = HelperFunctions.DefaultCursor;
                return;
            }

            if (RepeatsDrawingTool)
            {
                if (IsOverlayMode || !IsTextEditing)
                    UnselectAll();
                CurrentTool.Instance.SetCursor(this);
            }
            else
            {
                _oneShotToolHandoff = true;
                try { Tool = ToolType.Pointer; }
                finally { _oneShotToolHandoff = false; }
                Cursor = HelperFunctions.DefaultCursor;
            }
        }

        // ====================================================================
        // State synchronization
        // ====================================================================

        private void GraphicsListPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(GraphicCollection.SelectedItems))
            {
                SyncObjectState();
                RequeryCommands();
            }
            else if (e.PropertyName == nameof(GraphicCollection.Count))
            {
                // structural changes need no visual-tree work anymore — the collection's frame
                // validator re-records the artwork view; only command state depends on Count here
                RequeryCommands();
            }
            else if (e.PropertyName == nameof(GraphicCollection.ContentBounds))
            {
                _isAutoFit = false;
                _artworkView?.InvalidateVisual(); // the background fill covers the new bounds
            }
        }

        /// <summary>
        /// Replaces WPF CommandManager.InvalidateRequerySuggested (decision table #10); called at the
        /// 3 WPF invalidation sites (GraphicsList PropertyChanged ×2, UndoManager StateChanged).
        /// </summary>
        internal void RequeryCommands()
        {
            if (_allCommands == null)
                return;
            foreach (var command in _allCommands)
                command.RaiseCanExecuteChanged();
        }

        /// <summary>Re-applies the current tool's cursor, for a host that has just made the canvas
        /// take the mouse again (an overlay leaving click-through) and wants the tool's cursor up
        /// before the first press rather than after it.</summary>
        public void RefreshToolCursor()
        {
            if (_toolStore != null)
                CurrentTool.Instance.SetCursor(this);
        }

        /// <summary>Rebinds the property bar to the current tool's SavedToolSettings. Call after
        /// Editor.Tools is replaced wholesale (reset to defaults) — the skill bindings hold the
        /// previous instances and would otherwise keep reading/writing orphaned settings.</summary>
        public void ResyncToolSettings()
        {
            _syncStateForced = true;
            SyncObjectState();
        }

        private void SyncObjectState()
        {
            // we connect the current "object config" properties on this class to the relevant object.
            // decision table #11/#12: WPF SetBinding/ClearBinding becomes this.Bind + disposables, and
            // NotifyOnSourceUpdated becomes a PropertyChanged whitelist on the bound graphic, with the
            // _syncingState re-entrancy guard active for the duration of this method.

            // inputs-changed early-out (final-design §B.6): this runs per history mutation, so a
            // merged scrub must not dispose+recreate every binding per step. The full rebind only
            // happens when an input changed: the selection array (same instance when membership
            // and order are unchanged), the tool, panning mode, or a forced resync (first run and
            // undo/redo/restore, which write fields directly underneath any active bindings).
            var selected = GraphicsList.SelectedItems;
            if (!_syncStateForced && ReferenceEquals(selected, _lastSyncSelection) &&
                Tool == _lastSyncTool && IsPanning == _lastSyncPanning)
                return;
            _syncStateForced = false;
            _lastSyncSelection = selected;
            _lastSyncTool = Tool;
            _lastSyncPanning = IsPanning;

            var prev = _syncingState;
            _syncingState = true;
            try
            {
                foreach (var property in _groupStyleFields.Keys)
                    ClearValue(property);
                _groupStyleFields.Clear();
                foreach (var binding in _skillBindings)
                    binding.Dispose();
                _skillBindings.Clear();
                DetachBoundGraphic();

                // before the panning early-out below: the canvas rows are shown for a held-key pan
                // too, which is the same canvas-level context by another route. A selection takes
                // them away even under the pointer — the bar is then describing the arrow you
                // picked, and the canvas is no longer the subject.
                IsCanvasSubject = IsPanning
                                  || Tool == ToolType.None
                                  || (Tool == ToolType.Pointer && selected.Length == 0);
                HasStyleSubject = false;
                HasMeasureSubject = false;

                if (IsPanning)
                {
                    SubjectType = "Mode";
                    SubjectName = "Panning";
                    SubjectSkill = Skill.None;
                    return;
                }

                // Repeated text tools also accept additive selection of text and notes. Their
                // properties are not a shared batch-edit surface: match the ordinary Pointer's
                // multiple-selection behavior rather than expose creation defaults by mistake.
                if (!IsOverlayMode && KeepDrawingToolSelected && selected.Length > 1
                    && Tool is ToolType.Text or ToolType.StickyNote)
                {
                    SubjectType = "Selection";
                    SubjectName = "Multiple";
                    SubjectSkill = Skill.None;
                    return;
                }

                // Pointer multi-selection, overlay and one-shot tools keep their old behavior.
                // With a repeating geometry tool, explicitly selecting multiple objects must
                // not expose the creation defaults as if they were the selection's style.
                if (!IsOverlayMode && KeepDrawingToolSelected && selected.Length > 1
                    && IsGeometryDrawingTool(Tool))
                {
                    BindGroupStyleFields(selected);
                    return;
                }

                // the pen stays active with the path it just drew (or is still extending) selected,
                // and the bar then describes that path, as it would under the pointer — otherwise
                // a color or width change would land in the pen's settings and never reach it
                var editsSelection = Tool == ToolType.Pointer
                                     || (Tool == ToolType.Pen && selected.Length == 1 && selected[0] is GraphicPath)
                                     || (!IsOverlayMode && KeepDrawingToolSelected && selected.Length == 1
                                         && CurrentTool.Instance.EditsExistingStyle(selected[0]));

                // if we are not editing the selection, or if there are no objects selected, use tool skills
                if (selected.Length == 0 || !editsSelection)
                {
                    Skill skills = ToolSettingSkills(CurrentTool.ObjectType, CurrentTool.Skills);

                    // a tool with no skills (the eraser, panning) has nothing to bind, so it never
                    // looks its settings up either: the lookup creates the entry, and an entry for
                    // a tool the editor does not know would land in the persisted settings
                    if (skills == Skill.None)
                    {
                        SubjectType = "Tool";
                        SubjectName = CurrentTool.Name;
                        SubjectSkill = skills;
                        return;
                    }

                    var settings = ResolveToolSettings(Tool);
                    void AddSettingBinding(Skill sk, AvaloniaProperty prop, string path)
                    {
                        if (skills.HasFlag(sk))
                        {
                            _skillBindings.Add(this.Bind(prop, new Binding(path) { Source = settings }));
                        }
                    }

                    AddSettingBinding(Skill.Color, ObjectColorProperty, nameof(SavedToolSettings.ObjectColor));
                    AddSettingBinding(Skill.FillOpacity, ObjectFillOpacityProperty, nameof(SavedToolSettings.FillOpacityPercent));
                    AddSettingBinding(Skill.Fill, ObjectFillProperty, nameof(SavedToolSettings.FillColor));
                    AddSettingBinding(Skill.AutoFill, ObjectFillAutoProperty, nameof(SavedToolSettings.AutoFill));
                    AddSettingBinding(Skill.Stroke, LineWidthProperty, nameof(SavedToolSettings.LineWidth));
                    AddSettingBinding(Skill.Font, TextFontFamilyNameProperty, nameof(SavedToolSettings.FontFamily));
                    AddSettingBinding(Skill.Font, TextFontWeightProperty, nameof(SavedToolSettings.FontWeight));
                    AddSettingBinding(Skill.Font, TextFontStretchProperty, nameof(SavedToolSettings.FontStretch));
                    AddSettingBinding(Skill.Font, TextFontSizeProperty, nameof(SavedToolSettings.FontSize));
                    AddSettingBinding(Skill.Font, TextFontStyleProperty, nameof(SavedToolSettings.FontStyle));
                    AddSettingBinding(Skill.FontFamily, TextFontFamilyNameProperty, nameof(SavedToolSettings.FontFamily));
                    AddSettingBinding(Skill.Scale, ObjectScaleProperty, nameof(SavedToolSettings.Scale));
                    AddSettingBinding(Skill.BlurRadius, BlurRadiusProperty, nameof(SavedToolSettings.BlurRadius));
                    AddSettingBinding(Skill.BlurFeather, BlurFeatherPercentProperty, nameof(SavedToolSettings.BlurFeatherPercent));
                    AddSettingBinding(Skill.Radius, CornerRadiusProperty, nameof(SavedToolSettings.CornerRadius));
                    AddSettingBinding(Skill.EllipseShape, ObjectEllipseFormProperty, nameof(SavedToolSettings.EllipseShape));
                    AddSettingBinding(Skill.DashStyle, DashStyleProperty, nameof(SavedToolSettings.DashStyle));
                    AddSettingBinding(Skill.ArrowHead, ObjectArrowHeadStyleProperty, nameof(SavedToolSettings.ArrowHeadStyle));
                    AddSettingBinding(Skill.ArrowHeadSize, ObjectArrowHeadSizePercentProperty, nameof(SavedToolSettings.ArrowHeadSizePercent));
                    AddSettingBinding(Skill.Shadow, ShapeShadowRadiusProperty, nameof(SavedToolSettings.ShadowRadius));
                    AddSettingBinding(Skill.Shadow, ShapeShadowProperty, nameof(SavedToolSettings.DropShadowEffect));
                    AddSettingBinding(Skill.ObscureMode, ObscureModeProperty, nameof(SavedToolSettings.ObscureMode));

                    SubjectType = "Tool";
                    SubjectName = CurrentTool.Name;
                    SubjectSkill = skills;
                }
                // if there is precisely 1 object selected, use the object skills
                else if (selected.Length == 1)
                {
                    var obj = selected[0];
                    var attr = obj.GetType().GetCustomAttribute<GraphicDescAttribute>();
                    var skills = attr?.Skills ?? Skill.None;

                    if (obj is GraphicImage gi && (gi.IsOriginalSessionImage || gi.Locked))
                        skills &= ~Skill.ImageFrame; // decoration belongs to an editable insertion only

                    if (obj is GraphicFilledRectangle { IsPolygonRegionCover: true })
                        skills &= ~Skill.Radius; // corner rounding would corrupt the concave cut mask

                    // this is less than ideal. need to hide Cursor button if it was not captured.
                    if (obj is GraphicImage img && !img.HasCursor) skills &= ~Skill.Cursor;

                    void AddObjectBinding<T>(Skill sk, AvaloniaProperty prop, Func<T, string> getPath) where T : GraphicBase
                    {
                        if (skills.HasFlag(sk) && obj is T x)
                        {
                            var path = getPath(x);
                            _skillBindings.Add(this.Bind(prop, new Binding(path) { Source = obj }));
                            _boundGraphicProps.Add(path);
                        }
                    }

                    AddObjectBinding<GraphicBase>(Skill.Color, ObjectColorProperty, x => x.ColorPropertyName);
                    AddObjectBinding<GraphicText>(Skill.Fill, ObjectFillProperty, x => nameof(x.ObjectColor));
                    AddObjectBinding<GraphicBase>(Skill.Stroke, LineWidthProperty, x => nameof(x.LineWidth));
                    AddObjectBinding<GraphicRectangle>(Skill.Angle, ObjectAngleProperty, x => nameof(x.Angle));
                    AddObjectBinding<GraphicImage>(Skill.ImageFrame, ObjectFrameWidthProperty, x => nameof(x.FrameWidth));
                    AddObjectBinding<GraphicImage>(Skill.ImageFrame, ObjectFrameGlowProperty, x => nameof(x.FrameGlow));
                    AddObjectBinding<GraphicImage>(Skill.ImageFrame, ObjectFrameColorProperty, x => nameof(x.FrameColor));
                    AddObjectBinding<GraphicImage>(Skill.ImageOpacity, ObjectImageOpacityProperty, x => nameof(x.OpacityPercent));
                    AddObjectBinding<GraphicFilledRectangle>(Skill.FillOpacity, ObjectFillOpacityProperty, x => nameof(x.FillOpacityPercent));
                    AddObjectBinding<GraphicRectangle>(Skill.Radius, CornerRadiusProperty, x => nameof(x.CornerRadius));
                    AddObjectBinding<GraphicEllipse>(Skill.EllipseShape, ObjectEllipseFormProperty, x => nameof(x.Form));
                    AddObjectBinding<GraphicBase>(Skill.DashStyle, DashStyleProperty, x => nameof(x.DashStyle));
                    AddObjectBinding<GraphicArrow>(Skill.ArrowHead, ObjectArrowHeadStyleProperty, x => nameof(x.HeadStyle));
                    AddObjectBinding<GraphicArrow>(Skill.ArrowHeadSize, ObjectArrowHeadSizePercentProperty, x => nameof(x.HeadSizePercent));
                    AddObjectBinding<GraphicBase>(Skill.Shadow, ShapeShadowRadiusProperty, x => nameof(x.ShadowRadius));
                    AddObjectBinding<GraphicBase>(Skill.Shadow, ShapeShadowProperty, x => nameof(x.DropShadowEffect));
                    AddObjectBinding<GraphicText>(Skill.Font, TextFontFamilyNameProperty, x => nameof(x.FontName));
                    AddObjectBinding<GraphicText>(Skill.Font, TextFontWeightProperty, x => nameof(x.FontWeight));
                    AddObjectBinding<GraphicText>(Skill.Font, TextFontStretchProperty, x => nameof(x.FontStretch));
                    AddObjectBinding<GraphicText>(Skill.Font, TextFontSizeProperty, x => nameof(x.FontSize));
                    AddObjectBinding<GraphicText>(Skill.Font, TextFontStyleProperty, x => nameof(x.FontStyle));
                    AddObjectBinding<GraphicText>(Skill.FontFamily, TextFontFamilyNameProperty, x => nameof(x.FontName));
                    AddObjectBinding<GraphicStickyNote>(Skill.Scale, ObjectScaleProperty, x => nameof(x.Scale));
                    AddObjectBinding<GraphicMeasure>(Skill.Scale, ObjectScaleProperty, x => nameof(x.Scale));
                    AddObjectBinding<GraphicImage>(Skill.Cursor, ObjectCursorVisibleProperty, x => nameof(x.CursorVisible));
                    if (obj is GraphicObscureHandle { Locked: true })
                        skills &= ~(Skill.BlurRadius | Skill.ObscureMode | Skill.BlurFeather);
                    AddObjectBinding<GraphicObscureHandle>(Skill.BlurRadius, BlurRadiusProperty, x => nameof(x.BlurRadius));
                    AddObjectBinding<GraphicObscureHandle>(Skill.BlurFeather, BlurFeatherPercentProperty, x => nameof(x.BlurFeatherPercent));
                    AddObjectBinding<GraphicObscureHandle>(Skill.ObscureMode, ObscureModeProperty, x => nameof(x.ObscureMode));

                    if (_boundGraphicProps.Count > 0)
                    {
                        _boundGraphic = obj;
                        _boundGraphic.PropertyChanged += BoundGraphicPropertyChanged;
                    }

                    SubjectType = "Selection";
                    SubjectName = obj is GraphicFilledRectangle { IsRegionCover: true } ? "Region cover" : attr?.Name ?? "Unknown";
                    SubjectSkill = skills;
                    // only graphics a tool draws: the style menu's actions are about making more
                    // of them look alike, which an image never is
                    HasStyleSubject = (skills & StyleSkills) != Skill.None && ToolForGraphicType(obj.GetType()) != null &&
                                      obj is not GraphicFilledRectangle { IsRegionCover: true };
                    HasMeasureSubject = obj is GraphicMeasure;
                }
                // if there are multiple objects selected
                else
                {
                    SubjectType = "Selection";
                    SubjectName = "Multiple";
                    SubjectSkill = Skill.None;
                }
            }
            finally
            {
                _syncingState = prev;
            }
        }

        private static bool IsGeometryDrawingTool(ToolType tool) =>
            tool is ToolType.Arrow or ToolType.Line or ToolType.Rectangle or ToolType.FilledRectangle
                or ToolType.Ellipse or ToolType.Measure;

        private void BindGroupStyleFields(GraphicBase[] selected)
        {
            SubjectType = "Selection";
            SubjectName = "Multiple";
            SubjectSkill = Skill.None;
            // Do not partially mutate an incompatible or locked/hidden selection. Keep the
            // selected objects and hide fields that cannot consistently act on all of them.
            if (selected.Any(g => !CurrentTool.Instance.EditsExistingStyle(g)))
                return;

            var common = selected.Aggregate(StyleSkills, (skills, g) =>
                skills & (g.GetType().GetCustomAttribute<GraphicDescAttribute>()?.Skills ?? Skill.None));
            var shown = Skill.None;
            void Add<T, V>(Skill skill, StyledProperty<V> property, Func<T, V> read, Action<T, V> write)
                where T : GraphicBase
            {
                if (!common.HasFlag(skill) || selected.Any(g => g is not T))
                    return;
                var field = new GroupStyleField(g => read((T)g), (g, value) => write((T)g, (V)value));
                _groupStyleFields.Add(property, field);
                SetCurrentValue(property, read((T)selected[0]));
                shown |= skill;
            }

            // Only already existing geometry style controls, and only their common skills.
            // Angle belongs to the individual geometry, not the shared style.
            Add<GraphicBase, Color>(Skill.Color, ObjectColorProperty, g => g.ObjectColor, (g, v) => g.ObjectColor = v);
            Add<GraphicBase, double>(Skill.Stroke, LineWidthProperty, g => g.LineWidth, (g, v) => g.LineWidth = v);
            Add<GraphicRectangle, double>(Skill.Radius, CornerRadiusProperty, g => g.CornerRadius, (g, v) => g.CornerRadius = v);
            Add<GraphicBase, LineDashStyle>(Skill.DashStyle, DashStyleProperty, g => g.DashStyle, (g, v) => g.DashStyle = v);
            Add<GraphicArrow, ArrowHeadStyle>(Skill.ArrowHead, ObjectArrowHeadStyleProperty, g => g.HeadStyle, (g, v) => g.HeadStyle = v);
            Add<GraphicArrow, double>(Skill.ArrowHeadSize, ObjectArrowHeadSizePercentProperty, g => g.HeadSizePercent, (g, v) => g.HeadSizePercent = v);
            Add<GraphicBase, double>(Skill.Shadow, ShapeShadowRadiusProperty, g => g.ShadowRadius, (g, v) => g.ShadowRadius = v);
            Add<GraphicBase, bool>(Skill.Shadow, ShapeShadowProperty, g => g.DropShadowEffect, (g, v) => g.DropShadowEffect = v);
            Add<GraphicMeasure, double>(Skill.Scale, ObjectScaleProperty, g => g.Scale, (g, v) => g.Scale = v);
            SubjectSkill = shown;
        }

        // CLR property writes (notably the existing color picker's reflection-based setter)
        // are deliberate actions even when the value equals the first selected shape. The
        // remaining shapes may differ, so don't depend on a value-changed event for this case.
        private void SetGroupStyleValue<T>(StyledProperty<T> property, T value)
        {
            if (!TryApplyGroupStyleValue(property, value))
                SetValue(property, value);
        }

        private bool TryApplyGroupStyleValue(AvaloniaProperty property, object value)
        {
            if (_syncingState || _groupStyleFields?.ContainsKey(property) != true)
                return false;
            var selected = GraphicsList.SelectedItems; // force any queued selection rebind
            if (!_groupStyleFields.TryGetValue(property, out var field))
                return true; // a stale group control must not write the newly rebound defaults
            if (selected.Length <= 1 || selected.Any(g => !CurrentTool.Instance.EditsExistingStyle(g)))
            {
                // A panel may lock an already selected object. Do not write to it, nor drop
                // through to creation settings because the old controls have not refreshed yet.
                ResyncToolSettings();
                return true;
            }

            bool changed = false;
            _syncingState = true;
            try
            {
                foreach (var graphic in selected)
                {
                    var before = field.Read(graphic);
                    if (Equals(before, value))
                        continue;
                    field.Write(graphic, value);
                    changed |= !Equals(before, field.Read(graphic));
                }
                SetCurrentValue(property, field.Read(selected[0]));
            }
            finally { _syncingState = false; }

            if (changed)
                AddCommandToHistory(false);
            return true;
        }

        private void DetachBoundGraphic()
        {
            if (_boundGraphic != null)
                _boundGraphic.PropertyChanged -= BoundGraphicPropertyChanged;
            _boundGraphic = null;
            _boundGraphicProps.Clear();
        }

        private void BoundGraphicPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // replaces WPF NotifyOnSourceUpdated/SourceUpdated (decision table #12): a bound object
            // property was written through (or alongside) the binding, so add a mergable undo step.
            if (_syncingState)
                return;
            if (e.PropertyName == null || !_boundGraphicProps.Contains(e.PropertyName))
                return;

            // A text handle drag writes several bound fields; ToolPointer commits the whole
            // gesture after release. Do not record each live font/scale update separately.
            if (sender is GraphicText && IsMouseCaptured && ToolPointer.Selection == ToolPointer.SelectionMode.HandleDrag)
                return;

            // a path the pen is still extending is not committed yet: the edit rides along in the
            // path's own step rather than committing the half-built path now
            if (sender is GraphicPath path && ToolPen.IsExtending(path))
            {
                ToolPen.MarkEdited();
                return;
            }

            AddCommandToHistory(true);
        }

        private void UndoManagerStateChanged(object sender, StateChangedEventArgs e)
        {
            // command state still requeries per mutation (cheap); persistence routes through the
            // autosave throttle (final-design §B.6) — discrete actions (append/undo/redo) carry
            // the serialized document in the args and raise StateUpdated immediately, merge
            // rewrites (null State, the scrub path) only re-arm its 150ms trailing edge; and
            // SyncObjectState early-outs unless its inputs actually changed.
            RequeryCommands();
            _autosaveThrottle.OnHistoryChanged(_undoManager.LastChangeKind, e);
            SyncObjectState();

            // an empty change set never reaches here (AddCommandStep returns before raising), so
            // every Append is a real step; merges, undo and redo are not appends
            if (_undoManager.LastChangeKind == HistoryChangeKind.Append)
                HistoryAppended?.Invoke(this, EventArgs.Empty);
        }

        // ====================================================================
        // Pointer / keyboard handling
        // ====================================================================

        /// <summary>
        /// Tunnel phase of a press. A press lands on the clickable surface (a child), and
        /// Avalonia's focus-on-press handler runs AT the source during the tunnel phase, walking up
        /// to the first focusable ancestor — this canvas — before the bubbling
        /// <see cref="OnPointerPressed"/> runs. That focus change is what closes an open text edit
        /// (TextBox LostFocus → FinishEdit), so whether an edit was open has to be read here, one
        /// element earlier on the route, and not in OnPointerPressed.
        /// </summary>
        private void OnPreviewPointerPressed(object sender, PointerPressedEventArgs e)
        {
            _textEditingAtPress = IsTextEditing;
            _plainTextCommitAtPress = HasOrdinaryPlainTextEdit;
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);

            // the tunnel latch, or the edit is still open because nothing has focused away from
            // its TextBox yet (then our own Focus() below closes it)
            bool wasEditing = _textEditingAtPress || IsTextEditing;
            bool plainTextCommit = _plainTextCommitAtPress;
            _textEditingAtPress = _plainTextCommitAtPress = false;

            this.Focus();
            // Commit the previous text before a rapid repeat press can create another one.
            if ((RepeatsDrawingTool || plainTextCommit) && wasEditing && IsTextEditing)
                CommitTextEdit();

            var s = PointerState.From(e, this);
            var priorKeyboard = _keyboardPoint.HasValue;
            if (priorKeyboard && e.GetCurrentPoint(this).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed
                && !IsOverlayMode)
                s = MapKeyboardPointer(s);
            _lastPointerState = s;
            _lastPointerRoot = CanvasToRoot(s.Position);
            TrackEraserPointer(_lastPointerRoot);

            // Re-seed the auto-repeat latch from the real modifier state at drag start. OnKeyDown /
            // OnKeyUp only observe keys routed through the canvas, so a Shift press or release that
            // happened while focus sat in a property-bar TextBox or a popup is invisible to them and
            // can leave the latch stale — which would swallow the next legitimate mid-drag replay.
            _shiftReplayed = (s.Modifiers & KeyModifiers.Shift) != 0;

            var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
            if (kind == PointerUpdateKind.LeftButtonPressed)
            {
                EndKeyboardStroke();
                StartStrokeTracking(s.Position);
                _skipCancelledRepeatRelease = false;
                if (ConsumePolygonCloseResidue(s.Position, e.ClickCount))
                {
                    _skipCancelledRepeatRelease = true;
                    e.Handled = true;
                    return;
                }
                // A plain-text edit exits to the selected object's frame on this click. A
                // separate next click creates/selects the next object. Overlay already commits
                // without passing this press through, and other annotations keep their policy.
                if (plainTextCommit || IsOverlayMode && wasEditing)
                {
                    if (plainTextCommit) _skipCancelledRepeatRelease = true;
                    e.Handled = true;
                    return;
                }

                // Repeated drawing treats a quick second click as another drawing, not object
                // activation. Pen is the exception: double-click is one of its finish gestures.
                // The raster region tool always handles its own selection, even in one-shot mode.
                if (e.ClickCount == 2 && !(IsOverlayMode && OverlayControlSelectionGesture) &&
                    (!RepeatsDrawingTool || Tool == ToolType.Pointer || Tool == ToolType.Pen)
                    && Tool != ToolType.Eraser && Tool != ToolType.ImageRegion
                    && !(UsePolygonRegions && Tool == ToolType.Pixelate)
                    && !(Tool == ToolType.Line && !IsOverlayMode && UseContinuousLine))
                {
                    // on double click, execute GraphicBase.Activate().
                    // this allows GraphicText to launch an editor etc.
                    Point point = s.Position;
                    // a locked graphic still takes the double-click (it is on top), but opens no editor
                    var clicked = ToolPointer.MakeHitTest(this, point, out var handleNum, includeLocked: true, includeObscureHandle: Tool == ToolType.Pointer);
                    if (Tool == ToolType.Pointer && handleNum == 0) clicked = ResolveObscureSelection(clicked, point);
                    if (clicked is { Locked: false })
                        clicked.Activate(this, point);
                }
                else
                {
                    _isToolMouseDown = true;
                    CurrentTool.Instance.OnMouseDown(this, s, e.ClickCount);
                }
            }
            else if (kind == PointerUpdateKind.RightButtonPressed)
            {
                // overlay: the right button belongs to the host window (it drops to click-through
                // from a tunnel handler, so this is only a backstop) — no forced pointer tool and
                // no selection change
                if (IsOverlayMode || Tool == ToolType.Eraser && ToolEraser.AllOverlays)
                    return;

                // Fake a mouse up if there was an active gesture. A context menu is not an
                // explicit tool change in repeat mode; the right-click selection still works.
                var wasDragging = _isToolMouseDown;
                _isToolMouseDown = false;
                // The right-click finishes a delegated left press before opening its menu.
                // A later physical left release must not run a fresh drawing-tool mouse-up.
                if (wasDragging && (priorKeyboard || CurrentTool.Instance.HasPendingSelection ||
                    KeepDrawingToolSelected && CurrentTool.Instance is ToolDrawOrSelect { HasDelegatedPress: true }))
                    _skipCancelledRepeatRelease = true;
                if (wasDragging || !KeepDrawingToolSelected)
                    CurrentTool.Instance.OnMouseUp(this, s with { LeftPressed = false });
                if (KeepDrawingToolSelected && (CurrentTool.Instance is global::Prisc.Drawing.Tools.ToolPen
                    || CurrentTool.Instance is ToolLine { HasPendingSelection: true }))
                    CurrentTool.Instance.CommitPending(this);
                if (!KeepDrawingToolSelected)
                    Tool = ToolType.Pointer;

                // Change current selection if necessary
                Point point = s.Position;
                var hitObject = ToolPointer.MakeHitTest(this, point, out var _hn, includeLocked: true, includeObscureHandle: true); // so the menu can unlock it
                if (Tool == ToolType.Pointer && _hn == 0) hitObject = ResolveObscureSelection(hitObject, point);
                if (hitObject == null)
                {
                    UnselectAll();
                }
                else if (!hitObject.IsSelected)
                {
                    UnselectAll();
                    hitObject.IsSelected = true;
                }

                // ContextMenu (Placement = Pointer) opens automatically on right-click release.
            }
        }

        protected override void OnPointerEntered(PointerEventArgs e)
        {
            base.OnPointerEntered(e);
            TrackEraserPointer(CanvasToRoot(e.GetPosition(this)));
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);

            var s = PointerState.From(e, this);
            var rawRoot = CanvasToRoot(s.Position);
            var moved = !_lastPointerRoot.HasValue || ((Vector)(rawRoot - _lastPointerRoot.Value)).Length > 0.00001;
            if (_keyboardPoint.HasValue && !ReferenceEquals(e.Pointer, _capturedPointer)) return;
            s = MapKeyboardPointer(s);
            _lastPointerState = s;
            _lastPointerRoot = rawRoot;
            TrackEraserPointer(rawRoot);

            if (!s.MiddlePressed && !s.RightPressed)
            {
                CurrentTool.Instance.OnMouseMove(this, s);
                TrackPhysicalStroke(s, moved);
            }
        }

        private bool HasOrdinaryPlainTextEdit => IsTextEditing && !IsOverlayMode &&
            _toolStore.Values.Select(d => d.Instance).OfType<ToolText>().Any(t => t.IsEditingPlainText);

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);

            // A native TextBox press/drag is handled by its TextPresenter, but its release
            // can still bubble through this canvas. There is NO corresponding canvas press.
            // Dispatching ToolText.OnMouseUp here would abort the live editor and roll back
            // its selection. Only a genuine canvas-owned gesture (e.g. the first captured
            // body press or creating a draft) may reach the canvas tool's mouse-up handler.
            if (e.InitialPressMouseButton == MouseButton.Left && HasOrdinaryPlainTextEdit &&
                !_isToolMouseDown && !IsMouseCaptured)
                return;

            var s = PointerState.From(e, this);
            var rawRoot = CanvasToRoot(s.Position);
            if (_keyboardPoint.HasValue && !ReferenceEquals(e.Pointer, _capturedPointer)) return;
            if (e.InitialPressMouseButton == MouseButton.Left)
                s = MapKeyboardPointer(s);
            _lastPointerState = s;
            _lastPointerRoot = rawRoot;
            TrackEraserPointer(rawRoot);

            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                EndKeyboardStroke();
                _isToolMouseDown = false;
                if (_skipCancelledRepeatRelease)
                {
                    _skipCancelledRepeatRelease = false;
                    return; // the cancelled press no longer belongs to this tool
                }
                CurrentTool.Instance.OnMouseUp(this, s);
                // drag over: the drag may have cleared Bounds caches without a raise (e.g. the
                // drag-end re-round in ToolPointer), so revalidate the content bounds
                GraphicsList.RequestValidation();
            }
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            TrackEraserPointer(null);
            SetHoveredGraphic(null);
            CurrentTool.Instance?.OnMouseLeave(this);
        }

        protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
        {
            base.OnPointerCaptureLost(e);

            if (EndKeyboardStroke() && _isToolMouseDown) _skipCancelledRepeatRelease = true;
            _capturedPointer = null;
            if (_isToolMouseDown)
            {
                if (!IsOverlayMode && (CurrentTool.Instance.HasPendingSelection ||
                    KeepDrawingToolSelected && CurrentTool.Instance is ToolDrawOrSelect { HasDelegatedPress: true }))
                    _skipCancelledRepeatRelease = true;
                CancelCurrentOperation(KeepDrawingToolSelected || CurrentTool.Instance.HasPendingSelection);
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);

            if (IsPanning)
                return;

            // the overlay is pinned 1:1 to the screen
            if (IsOverlayMode)
                return;

            // decision table #16, revised for issue #68: integer deltas are classic wheel notches
            // (±1 per notch on Windows) and step through the discrete zoom stops. Fractional deltas
            // must NOT be pooled toward a ±1.0 threshold — on macOS every external mouse delivers
            // small accelerated line fractions (the native backend divides non-precise deltas by 5
            // and precise/trackpad streams by 50), so the old accumulator silently swallowed dozens
            // of notches and then lurched a whole stop. Fractional input instead zooms smoothly and
            // proportionally, anchored at the pointer like the stepped path.
            var delta = e.Delta.Y;
            if (delta == Math.Floor(delta))
            {
                for (var i = 0; i < Math.Abs(delta); i++)
                    ZoomStep(Math.Sign(delta), e.GetPosition(this));
            }
            else
            {
                var newZoom = Math.Clamp(ContentScale * Math.Pow(2, delta), _zoomStops[0], MaxZoom);
                ApplyZoomAnchored(newZoom, e.GetPosition(this));
            }
        }

        private const double MaxZoom = 20;
        private static readonly double[] _zoomStops = { 0.1, 0.25, 0.50, 0.75, 1, 1.5, 2, 3 };

        /// <summary>The zoom one wheel notch away in <paramref name="direction"/>, or 0 when the
        /// current zoom is already at that end of the range.</summary>
        private double NextZoomStop(int direction)
        {
            double newZoom = 0;

            if (ContentScale > 2.99)
            {
                newZoom = ContentScale + (direction > 0 ? 1 : -1);
                if (newZoom > MaxZoom) newZoom = 0;
            }
            else if (direction > 0)
            {
                newZoom = _zoomStops.Where(z => z > ContentScale).Min();
            }
            else if (direction < 0 && ContentScale > 0.1)
            {
                newZoom = _zoomStops.Where(z => z < ContentScale).Max();
            }

            return newZoom;
        }

        private void ZoomStep(int direction, Point relativeMouse)
        {
            var newZoom = NextZoomStop(direction);
            if (newZoom == 0)
                return;

            ApplyZoomAnchored(newZoom, relativeMouse);
        }

        /// <summary>One wheel notch of zoom, anchored at the viewport center rather than the
        /// pointer: what the zoom buttons and keys do, where there is no pointer to anchor to.</summary>
        public void ZoomStepCentered(int direction)
        {
            var newZoom = NextZoomStop(direction);
            if (newZoom == 0)
                return;

            ZoomCentered(newZoom);
        }

        private void ApplyZoomAnchored(double newZoom, Point relativeMouse)
        {
            // Wheel zoom is anchored at the pointer position: the viewport point under the cursor
            // must not move. The render transform scales canvas-local coordinates by
            // ContentScale/DpiZoom (see UpdateScaleTransform), NOT by ContentScale — anchoring with
            // ContentScale alone only happens to be correct at 100% DPI, and drifts proportionally
            // to (DpiZoom - 1) everywhere else.
            // Anchor against ContentOffset, NOT _translateTransform: the transform is the *display*
            // value, floored to a whole device pixel for sharpness. Feeding that floored value back
            // in as the new offset discards the fractional part on every step, and because it is a
            // floor rather than a round the loss is signed — so repeated wheel clicks walked the
            // anchor steadily away from the pointer instead of jittering around it.
            var dpiZoom = DpiZoom;
            double absoluteX = relativeMouse.X * (ContentScale / dpiZoom) + ContentOffset.X;
            double absoluteY = relativeMouse.Y * (ContentScale / dpiZoom) + ContentOffset.Y;

            ContentScale = newZoom;

            ContentOffset = new Point(
                absoluteX - relativeMouse.X * (ContentScale / dpiZoom),
                absoluteY - relativeMouse.Y * (ContentScale / dpiZoom));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);

            if (!e.Handled && !IsOverlayMode && TryStepStroke(e.Key, e.KeyModifiers))
            {
                e.Handled = true;
                return;
            }
            // Shift key replays a synthetic MouseMove, so any drag-based snapping will be updated.
            // Only the transition matters: Windows key auto-repeat delivers OnKeyDown continuously
            // while Shift is held, and re-running a drag step is not idempotent for every tool
            // (aspect-ratio resize re-derives from the graphic's *current* bounds, and a rotated
            // rectangle un-rotates the pointer about a center that has just moved), so a held Shift
            // made the shape creep with the pointer completely stationary.
            // The flag latches on the first key-down whether or not a drag is in progress, so that
            // Shift held from BEFORE the drag started cannot land a replay part-way through it.
            if (e.Key == Key.LeftShift || e.Key == Key.RightShift)
            {
                if (_shiftReplayed)
                    return;

                _shiftReplayed = true;

                if (IsMouseCaptured)
                    ReplayCachedPointerMove(addShift: true);
            }
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);

            // Shift key replays a synthetic MouseMove, so any drag-based snapping will be updated.
            // Releasing ONE of two held shift keys is not a transition: KeyModifiers still reports
            // Shift, so replaying un-shifted would pop the shape out of its constrained aspect for a
            // frame, and clearing the latch would re-arm the replay the next auto-repeat delivers.
            if ((e.Key == Key.LeftShift || e.Key == Key.RightShift) && (e.KeyModifiers & KeyModifiers.Shift) == 0)
            {
                _shiftReplayed = false;

                if (IsMouseCaptured)
                    ReplayCachedPointerMove(addShift: false);
            }
        }

        // The non-activating draw-on-screen canvas can receive the mouse while its separate
        // toolbar receives the keyboard. Replay only this modifier on the canvas owning the
        // live ink gesture; do not enable any of the editor's shortcuts in the overlay.
        public void ReplayOverlayInkShift(bool down)
        {
            if (IsOverlayMode && IsMouseCaptured && (_keyboardPoint.HasValue || Tool == ToolType.Brush || Tool == ToolType.Highlighter))
                ReplayCachedPointerMove(down);
        }

        /// <summary>
        /// Replays the cached PointerState as a synthetic move with updated modifiers (decision
        /// table #8 — replaces WPF's synthesized MouseMove on Shift press/release mid-drag).
        /// The synthetic state carries a null Pointer so capture state is unchanged.
        /// </summary>
        private void ReplayCachedPointerMove(bool addShift)
        {
            if (!addShift) {
                _keyboardOwnsShift = false;
                _beforeShiftTip = null;
            }
            if (addShift && _keyboardOwnsShift) return;
            if (_lastPointerState is not { } last)
                return;

            if (addShift && !_keyboardSequence && CurrentTool.Instance.KeyboardStrokeTip is { } tip)
            {
                _beforeShiftTip = CurrentTool.Instance == ToolEraser ? last.Position : tip;
                _beforeShiftDirection = CurrentTool.Instance.DrawnDirection ?? _lastMouseDirection;
            }
            var modifiers = addShift ? last.Modifiers | KeyModifiers.Shift : last.Modifiers & ~KeyModifiers.Shift;

            // resolve the cached point through the transform as it is NOW, not as it was when the
            // point was cached — see _lastPointerRoot
            var position = _keyboardPoint ?? (_lastPointerRoot is { } root ? RootToCanvas(root) : last.Position);

            // null Pointer and Args ⇔ synthetic: no capture change, no new input sample to read
            var synthetic = new PointerState(position, modifiers, last.LeftPressed, last.MiddlePressed, last.RightPressed,
                                             null, last.Timestamp, null);
            _lastPointerState = synthetic;

            if (!synthetic.MiddlePressed && !synthetic.RightPressed)
            {
                CurrentTool.Instance.OnMouseMove(this, synthetic);
            }
        }

        /// <summary>Escape in repeat mode first cancels unfinished work, then leaves the
        /// selected tool on a fresh idle press. Pointer, one-shot and overlay behavior is unchanged.</summary>
        public bool TryCancelOverlayDraft()
        {
            if (!IsOverlayMode || !(IsToolDragActive || IsMouseCaptured || IsTextEditing))
                return false;
            if (IsToolDragActive && Tool != ToolType.Pointer)
                _skipCancelledRepeatRelease = true;
            if (IsTextEditing)
            {
                foreach (var tool in _toolStore.Values.Select(d => d.Instance).OfType<global::Prisc.Drawing.Tools.ToolText>())
                    if (tool.TryAbortTextEdit(this))
                        break;
                if (!IsToolDragActive && !IsMouseCaptured)
                    return true;
            }
            // Pointer move/resize keeps the pre-existing completion semantics; a drawing/eraser
            // draft or unfinished text is aborted, never recorded as a new graphic.
            CancelCurrentOperation(preserveTool: true);
            return true;
        }

        public void CancelCurrentOperation()
        {
            bool repeatTool = !IsOverlayMode && KeepDrawingToolSelected
                && Tool is not (ToolType.Pointer or ToolType.None);
            bool pending = IsToolDragActive || IsMouseCaptured || IsTextEditing
                || (Tool == ToolType.ImageRegion && ImageRegionReady)
                || (Tool == ToolType.Pen && ToolPen.HasPendingGesture)
                || CurrentTool.Instance.HasPendingSelection;
            var polygonPending = CurrentTool.Instance.HasPendingSelection;
            if ((repeatTool || polygonPending) && IsToolDragActive)
                _skipCancelledRepeatRelease = true;
            CancelCurrentOperation(preserveTool: polygonPending || repeatTool && pending, cancelPenDraft: repeatTool && pending);
        }

        internal void EndPendingPointerTransformDrag()
        {
            _isToolMouseDown = false;
            _skipCancelledRepeatRelease = true;
            ReleaseMouseCapture();
        }

        private void CancelCurrentOperation(bool preserveTool, bool cancelPenDraft = false)
        {
            // A canceled overlay press may return from temporary Pointer to its drawing
            // tool before the physical release arrives. That stale release belongs to the
            // canceled gesture, not to the new tool.
            if (EndKeyboardStroke()) _skipCancelledRepeatRelease = true;
            bool canceledOverlayPress = IsOverlayMode && OverlaySelectionLockActive && _isToolMouseDown;
            if (canceledOverlayPress)
                _skipCancelledRepeatRelease = true;
            // Escape/capture loss while adjusting an existing marquee rolls back that edit;
            // a subsequent idle Escape follows the ordinary tool cancellation policy.
            preserveTool |= CurrentTool.Instance is ToolImageRegion { IsAdjusting: true };
            if (Tool == ToolType.Pointer)
            {
                bool wasObscureTransform = ToolPointer.HasPendingObscureTransform;
                bool wasBrushTransform = ToolPointer.HasBrushTransformDrag;
                if (wasObscureTransform || wasBrushTransform)
                    _skipCancelledRepeatRelease = true;
                if (!wasBrushTransform && GraphicsList.Count > 0)
                {
                    if (GraphicsList[GraphicsList.Count - 1] is GraphicSelectionRectangle sel && sel is not GraphicObscureHandle)
                        GraphicsList.Remove(sel); // discard the draft marquee
                    else if (!canceledOverlayPress && !wasObscureTransform)
                        AddCommandToHistory(false); // historic ordinary pointer completion
                }
                // Normalize/commit a real move once; reset the pointer snapshot even when
                // the operation was only an additive click or the discarded marquee.
                if (canceledOverlayPress || wasObscureTransform || wasBrushTransform)
                    ToolPointer.EndDelegatedGesture(this);
            }
            else
            {
                // A text field can still be awaiting its posted focus. Cancel the actual
                // editor instance without focusing the canvas first (that would commit it).
                if (IsTextEditing && preserveTool)
                {
                    foreach (var tool in _toolStore.Values.Select(d => d.Instance).OfType<ToolText>())
                        if (tool.TryAbortTextEdit(this))
                            break;
                }
                else if (cancelPenDraft && CurrentTool.Instance is global::Prisc.Drawing.Tools.ToolPen pen)
                    pen.CancelPendingGesture(this);
                else
                    CurrentTool.Instance.AbortOperation(this);
            }

            // An active repeat-tool gesture is canceled without leaving its mode;
            // idle Escape leaves it, capture loss and overlay keep their old semantics.
            bool keepTool = IsOverlayMode || preserveTool;
            if (!keepTool)
                Tool = ToolType.Pointer;
            _isToolMouseDown = false;
            GraphicsList.RequestValidation(); // the gesture may have cleared Bounds caches without a raise

            this.ReleaseMouseCapture();
            if (keepTool)
                CurrentTool.Instance.SetCursor(this);
            else
                this.Cursor = HelperFunctions.DefaultCursor;
            UnselectAll();
        }

        /// <summary>Bare-key dispatch for the editor's tunnel handler: the tool first, then
        /// single-anchor deletion on a selected path. True when the key was consumed.</summary>
        public bool HandleToolKey(Key key)
        {
            if (CurrentTool.Instance.OnKeyDown(this, key))
                return true;

            if (key == Key.F2 && !IsOverlayMode && !IsTextEditing && !IsToolDragActive &&
                SelectedCount == 1 && GraphicsList.SelectedItems[0] is GraphicText text &&
                text.GetType() == typeof(GraphicText) && !text.Locked && !text.Hidden)
            {
                text.Activate(this);
                return true;
            }

            // Enter confirms an image's crop and Escape cancels it, leaving the image selected.
            // Mid-drag, Escape keeps its usual abort-the-gesture path.
            if ((key == Key.Enter || key == Key.Escape) && !IsToolDragActive && SelectedCount == 1
                && GraphicsList.SelectedItems[0] is GraphicImage { Editing: true } img)
            {
                img.EndCrop(commit: key == Key.Enter);
                return true;
            }

            if ((key == Key.Delete || key == Key.Back) && SelectedCount == 1
                && GraphicsList.SelectedItems[0] is GraphicPath path && path.TryRemoveActiveAnchor())
            {
                AddCommandToHistory(false);
                return true;
            }

            return false;
        }

        internal void AddCommandToHistory(bool mergable)
        {
            // the guard is enforced HERE, not just at the callers (final-design §B.4): the
            // in-place restore resets selection/editing state, and side effects of that (e.g.
            // GraphicImage.IsSelected=false → EndCrop → AddCommandToHistory) must be inert
            // while an undo/redo/restore is applying — they would otherwise commit phantom
            // steps mid-restore
            if (_syncingState)
                return;
            // a crop is one step: the handle drags inside crop mode change the bounds but not
            // the Crop, and a snapshot of that half-done state restores (outside crop mode) as
            // the whole bitmap squeezed into the dragged bounds. GraphicImage.EndCrop commits
            // once crop mode has closed, taking every drag with it.
            if (IsCropOpen())
                return;
            _undoManager.AddCommandStep(mergable);
        }

        private bool IsCropOpen()
        {
            foreach (var g in GraphicsList.SelectedItems)
                if (g is GraphicImage { Editing: true })
                    return true;
            return false;
        }

        /// <summary>
        /// Fires any armed autosave trailing edge synchronously (final-design §B.6): if a merged
        /// scrub's 150ms debounce is still pending, the live document is serialized once and
        /// <see cref="StateUpdated"/> raised before this returns. Called by EditorWindow during
        /// teardown (before it flushes its background graphics.json writer) and on
        /// DetachedFromVisualTree, so the latest committed state always reaches disk.
        /// </summary>
        public void FlushPendingState() => _autosaveThrottle.Flush();

        /// <summary>Serializes the undo chain for history.json (MIGRATION.md §8.8); the autosave
        /// throttle attaches it to every <see cref="StateUpdated"/> raise that carries a
        /// document, so graphics.json and history.json always land as a consistent pair.</summary>
        internal JsonObject SerializeHistory() => _undoManager.SerializeHistory();

        /// <summary>
        /// Rehydrates undo/redo history persisted alongside a graphics.json document (session
        /// reopen — MIGRATION.md §8.8). Call immediately after <see cref="RestoreState"/> with
        /// the same state object: the history is accepted only if replaying its baseline to its
        /// saved cursor reproduces <paramref name="expectedState"/> exactly (graphics.json
        /// remains the authority; null compares against the live document), and is discarded
        /// silently otherwise — identical to opening with no history file. The load boundary is
        /// never mergable: the first commit after a successful rehydrate starts a fresh merge
        /// chain. Raises no <see cref="StateUpdated"/> (contract #23 extends to history loading).
        /// </summary>
        public bool TryRestoreHistory(JsonObject history, JsonObject expectedState = null)
        {
            var ok = _undoManager.TryRehydrateHistory(history, expectedState ?? UndoManager.SerializeDocument(this));
            if (ok)
                RequeryCommands(); // Undo/Redo CanExecute now reflect the rehydrated chain
            return ok;
        }

        /// <summary>Raises <see cref="StateUpdated"/>; the autosave throttle is the only caller
        /// (every payload funnels through the §B.6 policy).</summary>
        internal void RaiseStateUpdated(StateChangedEventArgs e) => StateUpdated?.Invoke(this, e);

        /// <summary>The throttle skips building the history payload (and its emission caches)
        /// when nothing consumes the event — e.g. headless/benchmark canvases.</summary>
        internal bool HasStateUpdatedSubscribers => StateUpdated != null;

        /// <summary>
        /// Companion to <see cref="GraphicCollection.ConsumeDirty"/> (final-design §B.2): true if
        /// a document-level property (ArtworkBackground, the measure units) changed since the last
        /// consume. Read by the history engine at commit.
        /// </summary>
        internal bool ConsumeDocumentDirty()
        {
            var dirty = _documentDirtySinceCommit;
            _documentDirtySinceCommit = false;
            return dirty;
        }

        // ====================================================================
        // Mouse capture (decision table #6)
        // ====================================================================

        internal bool IsMouseCaptured => _capturedPointer != null;

        internal void CaptureMouse(IPointer pointer)
        {
            if (pointer == null)
                return; // synthetic replay — capture state is unchanged
            _capturedPointer = pointer;
            pointer.Capture(this);
        }

        internal void ReleaseMouseCapture()
        {
            EndKeyboardStroke();
            var pointer = _capturedPointer;
            _capturedPointer = null;
            if (pointer != null && ReferenceEquals(pointer.Captured, this))
            {
                pointer.Capture(null);
            }
        }

        // ====================================================================
        // Zoom / pan
        // ====================================================================

        public DpiScale CanvasUiElementScale
        {
            get
            {
                var dpi = DpiZoom;
                return new DpiScale(dpi * (1 / ContentScale), dpi * (1 / ContentScale));
            }
        }

        internal double DpiZoom => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;

        private Point CanvasToRoot(Point canvasPt) =>
            this.TranslatePoint(canvasPt, (Visual)TopLevel.GetTopLevel(this) ?? this) ?? canvasPt;

        private Point RootToCanvas(Point rootPt) =>
            ((Visual)TopLevel.GetTopLevel(this) ?? this).TranslatePoint(rootPt, this) ?? rootPt;

        /// <summary>
        /// Re-applies every scaling-derived value after the window moves to a monitor with different
        /// DPI. UpdateScaleTransform alone is not enough: the display translate is still floored onto
        /// the OLD monitor's device-pixel grid (so raster content renders soft until the next pan or
        /// zoom happens to re-floor it), and the clickable hit surface still pairs the new scale with
        /// geometry sized for the old one, which can leave dead zones for the pointer.
        /// </summary>
        public void UpdateForScalingChange()
        {
            if (_scaleTransform2 == null)
                return;

            // the overlay follows the monitor's scaling 1:1 rather than keeping a zoom of its own
            if (IsOverlayMode)
            {
                ApplyOverlayScale();
                return;
            }

            UpdateScaleTransform();

            var dpiZoom = DpiZoom;
            _translateTransform.X = Math.Floor(ContentOffset.X * dpiZoom) / dpiZoom;
            _translateTransform.Y = Math.Floor(ContentOffset.Y * dpiZoom) / dpiZoom;

            UpdateClickableSurface();
        }

        protected override void OnLoaded(RoutedEventArgs e)
        {
            base.OnLoaded(e);

            // Full scaling refresh, not just the scale transform: DpiZoom falls back to 1.0 while
            // detached, so a ContentOffset restored before attach was floored onto the logical grid
            // rather than the monitor's device-pixel grid. On a >100% monitor that leaves restored
            // sessions rendering soft until the first pan or zoom happens to re-floor it.
            UpdateForScalingChange();
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            Loc.CultureChanged += RefreshSubjectDisplayName;
            RefreshSubjectDisplayName(this, EventArgs.Empty);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _eraserPointerRoot = null;
            Loc.CultureChanged -= RefreshSubjectDisplayName;
            base.OnDetachedFromVisualTree(e);
            // teardown flush (final-design §B.6): a debounced scrub tail must not die with the
            // visual tree — serialize and raise StateUpdated now so the session writer gets it
            FlushPendingState();
        }

        protected override void OnSizeChanged(SizeChangedEventArgs e)
        {
            base.OnSizeChanged(e);

            // the overlay's origin is the screen's: no recentering shift and no auto-fit, but the
            // hit surface still has to grow with the window
            if (IsOverlayMode)
            {
                ContentOffset = default;
                UpdateClickableSurface();
                return;
            }

            bool isAutoFit = _isAutoFit;
            ContentOffset = new Point(
                ContentOffset.X + e.NewSize.Width / 2 - e.PreviousSize.Width / 2,
                ContentOffset.Y + e.NewSize.Height / 2 - e.PreviousSize.Height / 2);
            if (isAutoFit)
                ZoomPanAuto();
        }

        public void UpdateClickableSurface()
        {
            _eraserFootprint?.InvalidateVisual();
            if (_scaleTransform2 == null)
                return;

            // _clickable is an element that simply spans the entire visible canvas area
            // this is necessary because the "real" canvas element may actually not even be on screen
            // (for example, if the current translation is large) and if that's the case, we would not
            // receive any mouse events.

            // the parallax calculation here is to give the effect that the background is moving when the
            // canvas is being dragged (despite it actually being stationary and fixed to the viewport)
            double parallaxSize = 100 * _scaleTransform2.ScaleX;
            var xp = ((_translateTransform.X % parallaxSize) - parallaxSize) / _scaleTransform2.ScaleX;
            var yp = ((_translateTransform.Y % parallaxSize) - parallaxSize) / _scaleTransform2.ScaleY;

            // this is to "undo" the current zoom/pan transform on the canvas
            Canvas.SetLeft(_clickable, -_translateTransform.X / _scaleTransform2.ScaleX + xp);
            Canvas.SetTop(_clickable, -_translateTransform.Y / _scaleTransform2.ScaleY + yp);
            _clickable.Width = Bounds.Width / _scaleTransform2.ScaleX + Math.Abs(xp);
            _clickable.Height = Bounds.Height / _scaleTransform2.ScaleY + Math.Abs(yp);
        }

        public void UpdateScaleTransform()
        {
            if (_scaleTransform2 == null)
                return;

            double adjustment = 1 / DpiZoom; // undo the current dpi zoom so screenshots appear sharp

            _scaleTransform2.ScaleX = ContentScale * adjustment;
            _scaleTransform2.ScaleY = ContentScale * adjustment;

            // ui controls (resize handles) scale with canvas zoom + dpi
            GraphicsList.Dpi = CanvasUiElementScale;

            ApplyZoomSampling();
        }

        /// <summary>
        /// Sets how every bitmap in the canvas is sampled for the current zoom. Set on the canvas
        /// itself, it reaches the graphics drawn inside it: Avalonia merges render options outer
        /// first, so an Unspecified child keeps this value. <see cref="ContentScale"/> is device
        /// pixels per image pixel (the DPI is undone in <see cref="UpdateScaleTransform"/>), so
        /// above 1 the image is magnified. Nearest-neighbor applies only then; below 1 it would drop
        /// pixels, so Unspecified (bilinear) stays.
        /// </summary>
        private void ApplyZoomSampling()
        {
            var mode = ZoomSampling == ZoomSampling.Sharp && ContentScale > 1
                ? BitmapInterpolationMode.None
                : BitmapInterpolationMode.Unspecified;
            if (RenderOptions.GetBitmapInterpolationMode(this) != mode)
                RenderOptions.SetBitmapInterpolationMode(this, mode);
        }

        private void InitializeZoom()
        {
            TransformGroup group = new TransformGroup();
            _scaleTransform2 = new ScaleTransform();
            group.Children.Add(_scaleTransform2);
            _translateTransform = new TranslateTransform();
            group.Children.Add(_translateTransform);
            RenderTransform = group;
            // decision table #15: Avalonia defaults to center; WPF implicitly used the top-left
            RenderTransformOrigin = new RelativePoint(0.0, 0.0, RelativeUnit.Relative);
        }

        public void ZoomPanFit()
        {
            var rect = GraphicsList.ContentBounds;
            var dpiZoom = DpiZoom;
            ContentScale = Math.Min(Bounds.Width / rect.Width * dpiZoom, Bounds.Height / rect.Height * dpiZoom);
            ZoomPanCenter();
        }

        public void ZoomPanActualSize(double zoom = 1d)
        {
            ContentScale = zoom;
            ZoomPanCenter();
        }

        /// <summary>
        /// Returns to 100% zoom anchored at the viewport center, so the part of the drawing being
        /// looked at stays put. If that would leave too little of the drawing on screen (less than
        /// a tenth of what could be visible), falls back to <see cref="ZoomPanActualSize"/>, which
        /// also recenters the drawing. Used by the toolbar's zoom reset dot.
        /// </summary>
        public void ZoomReset()
        {
            const double newZoom = 1d;
            var rect = GraphicsList.ContentBounds;
            if (rect.Width <= 0 || rect.Height <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0)
            {
                ZoomPanActualSize(newZoom);
                return;
            }

            var offset = CenteredZoomOffset(newZoom);
            var newScale = newZoom / DpiZoom;

            var left = rect.Left * newScale + offset.X;
            var top = rect.Top * newScale + offset.Y;
            var right = rect.Right * newScale + offset.X;
            var bottom = rect.Bottom * newScale + offset.Y;
            var visibleArea = Math.Max(0, Math.Min(right, Bounds.Width) - Math.Max(left, 0))
                * Math.Max(0, Math.Min(bottom, Bounds.Height) - Math.Max(top, 0));

            // measured against the smaller of drawing and viewport, so a small drawing that is
            // fully on screen never triggers the recenter just for being small
            var possibleArea = Math.Min((right - left) * (bottom - top), Bounds.Width * Bounds.Height);
            if (visibleArea < possibleArea * 0.1)
            {
                ZoomPanActualSize(newZoom);
                return;
            }

            ContentScale = newZoom;
            ContentOffset = offset;
        }

        /// <summary>Zooms to <paramref name="newZoom"/> keeping the canvas point under the
        /// viewport center fixed (no other pan).</summary>
        public void ZoomCentered(double newZoom)
        {
            if (newZoom == ContentScale)
                return;
            if (Bounds.Width <= 0 || Bounds.Height <= 0)
            {
                ContentScale = newZoom;
                return;
            }

            var offset = CenteredZoomOffset(newZoom);
            ContentScale = newZoom;
            ContentOffset = offset;
        }

        /// <summary>The ContentOffset that keeps the canvas point under the viewport center fixed
        /// when the zoom changes from the current one to <paramref name="newZoom"/>.</summary>
        private Point CenteredZoomOffset(double newZoom)
        {
            // canvas space -> viewport space is v = c * scale + ContentOffset (see EnsureVisible)
            var dpiZoom = DpiZoom;
            var oldScale = ContentScale / dpiZoom;
            var newScale = newZoom / dpiZoom;
            var cx = Bounds.Width / 2;
            var cy = Bounds.Height / 2;
            return new Point(
                cx - (cx - ContentOffset.X) / oldScale * newScale,
                cy - (cy - ContentOffset.Y) / oldScale * newScale);
        }

        public void ZoomPanCenter()
        {
            var rect = GraphicsList.ContentBounds;
            var scale = ContentScale / DpiZoom;
            var x = Bounds.Width / 2 - rect.Width * scale / 2 - rect.Left * scale;
            var y = Bounds.Height / 2 - rect.Height * scale / 2 - rect.Top * scale;
            ContentOffset = new Point(x, y);
        }

        /// <summary>
        /// Pans (never zooms) so <paramref name="g"/> is fully on screen. The shift is the smallest
        /// one that brings the graphic inside the viewport with a small margin; a graphic too big to
        /// fit is centered instead, unless it already covers the whole viewport, in which case
        /// nothing moves. Used by the layers panel so selecting an off-screen row reveals it.
        /// </summary>
        public void EnsureVisible(GraphicBase g, double padding = 16)
        {
            if (g == null || Bounds.Width <= 0 || Bounds.Height <= 0)
                return;

            // canvas space -> viewport space is v = c * scale + ContentOffset, with the same
            // s = ContentScale/DpiZoom the rest of the zoom/pan code uses
            var scale = ContentScale / DpiZoom;
            var b = g.Bounds;
            var offset = ContentOffset;

            var dx = PanShift(b.Left * scale + offset.X, b.Width * scale, Bounds.Width, padding);
            var dy = PanShift(b.Top * scale + offset.Y, b.Height * scale, Bounds.Height, padding);
            if (dx == 0 && dy == 0)
                return;

            ContentOffset = new Point(offset.X + dx, offset.Y + dy);
        }

        /// <summary>One axis of <see cref="EnsureVisible"/>: how far the viewport-space span
        /// [start, start+size] must move to sit inside [0, viewport].</summary>
        private static double PanShift(double start, double size, double viewport, double padding)
        {
            double end = start + size;

            if (size > viewport)
            {
                // cannot fit: leave it alone while it spans the whole viewport, otherwise center it
                if (start <= 0 && end >= viewport)
                    return 0;

                return (viewport - size) / 2 - start;
            }

            // never let the margin push the graphic back out of the viewport it just fit into
            padding = Math.Min(padding, (viewport - size) / 2);

            if (start < padding)
                return padding - start;
            if (end > viewport - padding)
                return viewport - padding - end;

            return 0;
        }

        public void ZoomPanAuto()
        {
            var artBounds = GraphicsList.ContentBounds;
            var dpiZoom = DpiZoom;
            if (Bounds.Height * dpiZoom > artBounds.Height && Bounds.Width * dpiZoom > artBounds.Width)
                ZoomPanActualSize();
            else
                ZoomPanFit();
            _isAutoFit = true;
        }
    }
}
