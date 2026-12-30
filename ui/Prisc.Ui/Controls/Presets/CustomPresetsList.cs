using Prisc.Localization;
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Prisc.Config.Presets;

namespace Prisc.UI.Controls.Presets
{
    /// <summary>
    /// The non-generic face of <see cref="CustomPresetsList{T}"/>, for the settings group's Reset
    /// (<c>SettingsGroupReset.AddCustom</c>), which watches <see cref="IsDefaultProperty"/>.
    /// </summary>
    public abstract class CustomPresetsList : Panel
    {
        public static readonly DirectProperty<CustomPresetsList, bool> IsDefaultProperty =
            AvaloniaProperty.RegisterDirect<CustomPresetsList, bool>(nameof(IsDefault), o => o.IsDefault);

        private bool _isDefault = true;

        /// <summary>True while no custom presets or custom presentation order are configured.</summary>
        public bool IsDefault
        {
            get => _isDefault;
            protected set => SetAndRaise(IsDefaultProperty, ref _isDefault, value);
        }

        /// <summary>Removes every custom preset, without asking: the caller is the section's header
        /// Reset, which has already confirmed.</summary>
        public abstract void ResetAll();

        /// <summary>The custom list was replaced from outside (a menu's delete, an options dialog's
        /// "save as a new preset"): the rows are rebuilt. The list's own writes are ignored.</summary>
        public abstract void OnCustomChanged();
    }

    /// <summary>
    /// One editor's preset settings list, shared by image and video. Built-ins are read-only,
    /// each with Duplicate; custom rows open into an editable name and fields, with Duplicate
    /// and Delete. Every row may be reordered using its grip; "Add preset" appends a new one.
    /// </summary>
    /// <remarks>
    /// <para>Every change goes through the preset kind (<see cref="CustomPresets"/>'s list
    /// operations, then <see cref="IPresetKind{T}.SetCustom"/>) and then <c>changed</c>, which saves
    /// the settings file: the video presets live in another settings section than the page's.
    /// Delete is <see cref="CustomPresets.Delete{T}"/>, the removal path the menus' delete buttons
    /// take too, so both clean up the same references.</para>
    /// <para>The name renames on commit (focus leaving the box, or Enter), not per keystroke, and
    /// never to a name another preset has (<see cref="CustomPresets.Rename{T}"/>). An empty name
    /// is allowed and shows as "Untitled".</para>
    /// <para>The rows hold only a preset's key and read the preset back from the kind each time.</para>
    /// </remarks>
    public sealed class CustomPresetsList<T> : CustomPresetsList where T : class
    {
        private const double LabelWidth = 110;

        private readonly IPresetKind<T> _kind;
        private readonly IPresetFieldEditor<T> _fields;
        private readonly Action _changed;
        private readonly Func<T, string> _builtInSummary;
        private readonly Func<T, string> _builtInTip;
        private readonly StackPanel _stack = new();
        private readonly List<Row> _rows = new();
        private readonly RowReorderDrag _drag;
        private bool _writing;
        private bool _rebuildPosted;

        /// <param name="kind">The editor's presets.</param>
        /// <param name="fields">The editor's fields, shown under the name of an open custom row.</param>
        /// <param name="changed">Called after every write (the settings window's save).</param>
        /// <param name="builtInSummary">A built-in row's one line; default
        /// <see cref="IPresetKind{T}.Summarize"/>.</param>
        /// <param name="builtInTip">A built-in row's tooltip (what it is for), or null.</param>
        public CustomPresetsList(IPresetKind<T> kind, IPresetFieldEditor<T> fields, Action changed,
            Func<T, string> builtInSummary = null, Func<T, string> builtInTip = null)
        {
            _kind = kind ?? throw new ArgumentNullException(nameof(kind));
            _fields = fields ?? throw new ArgumentNullException(nameof(fields));
            _changed = changed;
            _builtInSummary = builtInSummary ?? kind.Summarize;
            _builtInTip = builtInTip;

            // The complete card must fit the settings page even at its narrowest width.
            // Its controls wrap at their measured widths instead of clipping the right side.
            var indicator = new Border
            {
                Height = 2,
                IsHitTestVisible = false,
                IsVisible = false,
                VerticalAlignment = VerticalAlignment.Top,
            };
            indicator.Bind(Border.BackgroundProperty, indicator.GetResourceObservable("SemiColorPrimary"));
            var rowsHost = new Grid { Children = { _stack, indicator } };
            _drag = new RowReorderDrag(_stack, rowsHost, indicator, new RowsHost(this));

            var card = new Border
            {
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                Child = rowsHost,
            };
            card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("SemiColorBorder"));
            card.Bind(Border.BackgroundProperty, card.GetResourceObservable("ButtonDefaultBackground"));

            var add = new Button { Content = Loc.T("Ui_AddPreset_8b7ae8b0"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            add.Classes.Add("Tertiary");
            add.Click += (_, _) =>
            {
                var list = CustomPresets.AddNew(_kind, out var added);
                Write(list, expand: _kind.IdOf(added));
            };

            Children.Add(new StackPanel { Children = { card, add } });

            // the rows are built on attach, where their icons resolve; the Reset needs this now
            UpdateIsDefault();
        }

        public override void ResetAll()
        {
            Mutate(() => CustomPresets.Clear(_kind));
            Rebuild(expand: null);
        }

        public override void OnCustomChanged()
        {
            if (_writing || _rebuildPosted)
                return;

            // posted: the change may arrive mid-way through another control's handler
            _rebuildPosted = true;
            Dispatcher.UIThread.Post(() =>
            {
                _rebuildPosted = false;
                Rebuild(ExpandedId);
            });
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);

            // rebuilt on every visit: an editor may have saved or deleted presets while the page
            // was away
            Rebuild(ExpandedId);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            _drag.Cancel();
            // a name typed but not yet committed (the page switched with the box still focused)
            foreach (var row in _rows)
                row.CommitName();
            base.OnDetachedFromVisualTree(e);
        }

        private string ExpandedId => _rows.FirstOrDefault(r => r.IsExpanded)?.Id;

        private T Get(string id) => _kind.Custom.FirstOrDefault(p => KeyEquals(_kind.IdOf(p), id));

        private static bool KeyEquals(string a, string b) => String.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>A write through the kind, then the save; our own change is not an outside one.</summary>
        private void Mutate(Action write)
        {
            _writing = true;
            try
            {
                write();
            }
            finally
            {
                _writing = false;
            }

            _changed?.Invoke();
            UpdateIsDefault();
        }

        /// <summary>Replaces the custom list and refreshes what shows.</summary>
        private void Write(List<T> presets, string expand, bool rebuild = true)
        {
            Mutate(() => _kind.SetCustom(presets));
            if (rebuild)
                Rebuild(expand);
        }

        /// <summary>Replaces one custom preset with <paramref name="edit"/>'s copy of it, in place.</summary>
        private void Update(string id, Func<T, T> edit)
        {
            var list = _kind.Custom.ToList();
            var index = list.FindIndex(p => KeyEquals(_kind.IdOf(p), id));
            if (index < 0)
                return;

            var updated = edit(list[index]);
            if (updated == null || Equals(updated, list[index]))
                return;

            list[index] = updated;
            Write(list, expand: null, rebuild: false);
            _rows.FirstOrDefault(r => KeyEquals(r.Id, id))?.RefreshHeader();
        }

        private void Rename(string id, string name, out string applied)
        {
            var list = CustomPresets.Rename(_kind, id, name, out applied);
            if (applied == null || _kind.NameOf(Get(id)) == applied)
                return;

            Write(list, expand: null, rebuild: false);
            _rows.FirstOrDefault(r => KeyEquals(r.Id, id))?.RefreshHeader();
        }

        private void Duplicate(string id)
        {
            var list = CustomPresets.Duplicate(_kind, id, out var copy);
            if (copy == null)
                return;

            var copyId = _kind.IdOf(copy);
            var order = CustomPresets.Displayed(_kind).Select(_kind.IdOf).ToList();
            var insertAt = CustomPresets.IsBuiltIn(_kind, id) ? order.Count
                : order.FindIndex(k => KeyEquals(k, id)) + 1;
            order.Insert(insertAt, copyId);
            Mutate(() =>
            {
                _kind.SetCustom(list);
                CustomPresets.SaveDisplayOrder(_kind, order);
            });
            Rebuild(copyId);
        }

        private void Move(string id, int delta, bool restoreGripFocus = false)
        {
            if (_kind is not IPresetDisplayOrdering)
                return;

            // Losing the row visual must not lose a name still being typed.
            foreach (var row in _rows)
                row.CommitName();
            var expand = ExpandedId;
            var moved = false;
            _writing = true;
            try
            {
                moved = CustomPresets.MoveDisplayed(_kind, id, delta);
            }
            finally
            {
                _writing = false;
            }
            if (!moved)
                return;

            _changed?.Invoke();
            Rebuild(expand);
            if (restoreGripFocus)
                Dispatcher.UIThread.Post(() =>
                    _rows.FirstOrDefault(r => KeyEquals(r.Id, id))?.Grip.Focus(NavigationMethod.Tab),
                    DispatcherPriority.Background);
        }

        private sealed class RowsHost : IRowReorderDragHost
        {
            private readonly CustomPresetsList<T> _owner;
            public RowsHost(CustomPresetsList<T> owner) => _owner = owner;
            public int RowCount => _owner._rows.Count;
            public bool CanBeginDrag => RowCount > 1 && _owner._kind is IPresetDisplayOrdering;
            public (int Start, int End) SlotGroup(int row) => (0, RowCount - 1);
            public (double Top, double Height) RowExtent(int row)
            {
                var bounds = _owner._rows[row].Root.Bounds;
                return (bounds.Top, bounds.Height);
            }
            public void SetRowLifted(int row, bool lifted) =>
                _owner._rows[row].Root.Opacity = lifted ? 0.45 : 1;
            public void Drop(int fromRow, int dropSlot)
            {
                var target = RowReorderMath.TargetRow(fromRow, dropSlot);
                if (target != fromRow)
                    _owner.Move(_owner._rows[fromRow].Id, target - fromRow);
            }
        }

        private void Delete(string id)
        {
            Mutate(() => CustomPresets.Delete(_kind, id));
            Rebuild(expand: null);
        }

        private void UpdateIsDefault() => IsDefault = _kind.Custom.Count == 0 && !CustomPresets.HasCustomDisplayOrder(_kind) && _kind is not IPresetMenuPresentation { IsCustomized: true };

        private void Rebuild(string expand)
        {
            _drag.Cancel();
            _rows.Clear();
            _stack.Children.Clear();

            var displayed = CustomPresets.Displayed(_kind);
            for (var index = 0; index < displayed.Count; index++)
            {
                var id = _kind.IdOf(displayed[index]);
                Add(new Row(this, id, CustomPresets.IsBuiltIn(_kind, id), index, displayed.Count));
            }

            if (expand != null && _rows.FirstOrDefault(r => !r.IsBuiltIn && KeyEquals(r.Id, expand)) is { } open)
                open.SetExpanded(true);

            UpdateIsDefault();

            void Add(Row row)
            {
                if (_stack.Children.Count > 0)
                    row.Root.BorderThickness = new Thickness(0, 1, 0, 0);
                _rows.Add(row);
                _stack.Children.Add(row.Root);
            }
        }

        private void OnRowExpanding(Row row)
        {
            foreach (var other in _rows)
                if (!ReferenceEquals(other, row) && other.IsExpanded)
                    other.SetExpanded(false);
        }

        /// <summary>
        /// One preset: a header (name, a "Built-in" tag, summary; a chevron for a custom preset, a
        /// Duplicate button for a built-in) and, for a custom preset, the form it opens into.
        /// </summary>
        private sealed class Row
        {
            public string Id { get; }
            public bool IsBuiltIn { get; }
            public Border Root { get; }
            public Control Grip { get; }
            public bool IsExpanded { get; private set; }

            private readonly CustomPresetsList<T> _owner;
            private readonly TextBlock _title;
            private readonly TextBlock _summary;
            private readonly Border _header;
            private readonly RotateTransform _chevronRotation = new();
            private readonly Border _body;
            private TextBox _nameBox;
            private Button _deleteButton;
            private Button _eye, _pencil;
            private TextBox _builtinName;
            private bool _inlineEditing;

            // the name CommitName last put in the box (or the one it opened with)
            private string _appliedName;

            public Row(CustomPresetsList<T> owner, string id, bool builtIn, int rowIndex, int rowCount)
            {
                _owner = owner;
                Id = id;
                IsBuiltIn = builtIn;

                _title = new TextBlock
                {
                    MinWidth = 0,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 12, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                _summary = new TextBlock
                {
                    Opacity = 0.65,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };

                // Keep the summary under the name on narrow windows. The grip and end actions
                // have their own cells, so they cannot push the title off the right edge.
                var titleLine = new WrapPanel { Children = { _title }, ItemSpacing = 6, LineSpacing = 2 };
                if (builtIn)
                    titleLine.Children.Add(Tag(UiCorrectionText.T("PresetBuiltIn")));
                if (builtIn && owner._kind is IPresetMenuPresentation)
                {
                    _builtinName = new TextBox { MaxLength = 60, MinWidth = 75, IsVisible = false };
                    AutomationProperties.SetName(_builtinName, Loc.T("Ui_Name_dcd1d522"));
                    titleLine.Children.Add(_builtinName);
                    _builtinName.LostFocus += (_, _) => EndInline(true);
                    _builtinName.KeyDown += (_, e) =>
                    {
                        if (e.Key is Key.Enter or Key.Escape)
                        {
                            e.Handled = true;
                            EndInline(e.Key == Key.Enter);
                            _pencil.Focus();
                        }
                    };
                }
                var info = new StackPanel { Spacing = 2, Children = { titleLine, _summary } };
                var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto,Auto") };
                headerGrid.Children.Add(info);

                _header = new Border
                {
                    Padding = new Thickness(14, 10, 14, 10),
                    MinHeight = 44,
                    Background = Brushes.Transparent,
                    Child = headerGrid,
                };

                if (builtIn)
                {
                    headerGrid.Children.Add(DuplicateButton());
                }
                else
                {
                    var chevron = new PathIcon
                    {
                        Width = 10,
                        Height = 10,
                        Opacity = 0.65,
                        // centred under a built-in row's Duplicate icon (14px, flush with the edge)
                        Margin = new Thickness(8, 0, 2, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        RenderTransform = _chevronRotation,
                    };
                    if (owner.TryFindResource("IconChevronDown", out var chevronGeometry) && chevronGeometry is Geometry cg)
                        chevron.Data = cg;
                    Grid.SetColumn(chevron, 3);
                    headerGrid.Children.Add(chevron);
                    MakeToggle(_header);
                    PresetDeleteGesture.Bind(_header, () => _owner.Delete(Id));
                }

                _body = new Border { Padding = new Thickness(14, 2, 16, 16), IsVisible = false };

                IBrush ThemeBrush(string key, IBrush fallback) =>
                    owner.TryFindResource(key, out var resource) && resource is IBrush brush ? brush : fallback;
                Grip = owner._drag.BuildGrip(rowIndex, rowCount > 1 && owner._kind is IPresetDisplayOrdering,
                    ThemeBrush("SemiColorText3", Brushes.Gray), ThemeBrush("SemiColorText1", Brushes.Gray),
                    new Thickness(12, 4, 0, 4));
                Grip.Focusable = rowCount > 1 && owner._kind is IPresetDisplayOrdering;
                if (Grip.Focusable && !IsBuiltIn)
                    PresetDeleteGesture.Bind(Grip, () => _owner.Delete(Id));
                if (Grip.Focusable)
                {
                    var help = Loc.T("SettingsExtra_401e07e88781") + "\n↑ " + Loc.T("Ui_MoveUp_c66feb5e")
                        + " / ↓ " + Loc.T("Ui_MoveDown_40bb50da");
                    ToolTip.SetTip(Grip, help);
                    Grip.KeyDown += (_, e) =>
                    {
                        if (e.Key is Key.Up or Key.Down)
                        {
                            e.Handled = true;
                            owner.Move(Id, e.Key == Key.Up ? -1 : 1, restoreGripFocus: true);
                        }
                    };
                    if (Grip is Border gripBorder)
                    {
                        gripBorder.GotFocus += (_, _) => gripBorder.Background = ThemeBrush("SemiColorFill1", Brushes.Gray);
                        gripBorder.LostFocus += (_, _) => gripBorder.Background = Brushes.Transparent;
                    }
                }
                var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                header.Children.Add(Grip);
                Grid.SetColumn(_header, 1);
                header.Children.Add(_header);
                if (owner._kind is IPresetMenuPresentation presentation)
                {
                    // Outside the collapsible header: operating an eye or pencil never toggles a row.
                    header.ColumnDefinitions.Insert(1, new ColumnDefinition(GridLength.Auto));
                    Grid.SetColumn(_header, 2);
                    _eye = IconAction(() =>
                    {
                        owner.Mutate(() => presentation.SetHidden(Id, !presentation.IsHidden(Id)));
                        RefreshHeader();
                    });
                    _eye.ActualThemeVariantChanged += (_, _) => MarkVisibilityColor(presentation.IsHidden(Id));
                    _pencil = IconAction(() =>
                    {
                        TextBox field;
                        if (IsBuiltIn)
                        {
                            _inlineEditing = true;
                            _builtinName.Text = Title;
                            _title.IsVisible = false;
                            _builtinName.IsVisible = true;
                            field = _builtinName;
                        }
                        else
                        {
                            SetExpanded(true);
                            field = _nameBox;
                        }
                        field.Focus();
                        field.SelectAll();
                    });
                    var actions = new StackPanel { Children = { _eye, _pencil }, Margin = new Thickness(0, 3, 0, 3) };
                    Grid.SetColumn(actions, 1);
                    header.Children.Add(actions);
                }
                var stack = new StackPanel { Children = { header, _body } };
                Root = new Border { Child = stack };
                Root.Bind(Border.BorderBrushProperty, Root.GetResourceObservable("SemiColorBorder"));

                RefreshHeader();
            }

            private T Preset => IsBuiltIn
                ? CustomPresets.Find(_owner._kind, Id)
                : _owner.Get(Id);

            private string Title => Preset is { } p ? CustomPresets.RowTitle(_owner._kind, p) : "";

            private void EndInline(bool commit)
            {
                if (!_inlineEditing) return;
                _inlineEditing = false;
                if (commit && _builtinName.Text != Title)
                    _owner.Mutate(() => ((IPresetMenuPresentation)_owner._kind).SetBuiltInLabel(Id, _builtinName.Text));
                _title.IsVisible = true;
                _builtinName.IsVisible = false;
                RefreshHeader();
            }

            private Button IconAction(Action run)
            {
                var button = new Button { Width = 28, Height = 22, MinHeight = 0, MinWidth = 0,
                    Padding = new Thickness(4, 2), HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center, Content = new PathIcon { Width = 15, Height = 15 } };
                if (_owner.TryFindResource("BorderlessButton", out var res) && res is ControlTheme theme) button.Theme = theme;
                button.Classes.Add("Tertiary");
                button.Click += (_, e) => { e.Handled = true; run(); };
                return button;
            }

            private void MarkAction(Button button, string geometry, string hint)
            {
                if (button.Content is PathIcon icon && _owner.TryFindResource(geometry, out var resource) && resource is Geometry g)
                    icon.Data = g;
                AutomationProperties.SetName(button, hint);
                ToolTip.SetTip(button, hint);
            }

            private void MarkVisibilityColor(bool hidden)
            {
                if (_eye?.Content is PathIcon icon)
                {
                    bool light = _eye.ActualThemeVariant == ThemeVariant.Light;
                    icon.Foreground = new SolidColorBrush(Color.Parse(hidden
                        ? (light ? "#777777" : "#909090")
                        : (light ? "#202020" : "#FFFFFF")));
                }
            }

            public void RefreshHeader()
            {
                if (Preset is not { } preset)
                    return;

                _title.Text = Title;
                if (_eye != null && _owner._kind is IPresetMenuPresentation ui)
                {
                    var hidden = ui.IsHidden(Id);
                    MarkAction(_eye, hidden ? "IconEyeOff" : "IconEye", Loc.T(hidden ? "ImagePreset_ShowInSave" : "ImagePreset_HideFromSave", _title.Text));
                    MarkVisibilityColor(hidden);
                    MarkAction(_pencil, "IconPresetRenameText", Loc.T("ImagePreset_Rename", _title.Text));
                }
                _summary.Text = IsBuiltIn ? _owner._builtInSummary(preset) : _owner._kind.Summarize(preset);
                AutomationProperties.SetName(_header, _title.Text);
                AutomationProperties.SetName(Grip, _title.Text + " — " + Loc.T("SettingsExtra_401e07e88781"));
                if (_deleteButton != null)
                    AutomationProperties.SetName(_deleteButton, Prisc.Localization.Loc.T("SettingsExtra_913b6959265d", _title.Text));
                if (IsBuiltIn && _owner._builtInTip?.Invoke(preset) is { Length: > 0 } tip)
                    ToolTip.SetTip(_header, tip);
            }

            public void SetExpanded(bool expanded)
            {
                if (IsBuiltIn || expanded == IsExpanded)
                    return;

                if (!expanded)
                    CommitName();

                IsExpanded = expanded;
                if (expanded)
                {
                    _owner.OnRowExpanding(this);
                    _body.Child = BuildForm();
                }
                else
                {
                    _body.Child = null;
                    _nameBox = null;
                    _deleteButton = null;
                }

                _body.IsVisible = expanded;
                _chevronRotation.Angle = expanded ? 180 : 0;
            }

            /// <summary>Applies a name typed into the open row's box, if it differs.</summary>
            public void CommitName()
            {
                if (_inlineEditing) EndInline(true);
                if (_nameBox == null || Preset is not { } preset)
                    return;

                var typed = _nameBox.Text ?? "";
                if (typed == _owner._kind.NameOf(preset))
                    return;

                _owner.Rename(Id, typed, out var applied);
                if (applied == null || _nameBox == null)
                    return;

                var clean = CustomPresets.CleanName(typed) ?? "";
                _appliedName = applied;
                _nameBox.Text = applied;
                if (_nameBox.Tag is TextBlock hint)
                    hint.IsVisible = applied != clean;
            }

            private void MakeToggle(Border header)
            {
                header.Cursor = new Cursor(StandardCursorType.Hand);
                header.Focusable = true;
                IDisposable hover = null;
                header.PointerEntered += (_, _) => hover = header.Bind(Border.BackgroundProperty, header.GetResourceObservable("ButtonDefaultPointeroverBackground"));
                header.PointerExited += (_, _) =>
                {
                    hover?.Dispose();
                    header.Background = Brushes.Transparent;
                };
                header.PointerPressed += (_, e) =>
                {
                    if (e.GetCurrentPoint(header).Properties.IsLeftButtonPressed)
                        SetExpanded(!IsExpanded);
                };
                header.KeyDown += (_, e) =>
                {
                    if (e.Key is Key.Enter or Key.Space)
                    {
                        e.Handled = true;
                        SetExpanded(!IsExpanded);
                    }
                };
            }

            private Control DuplicateButton()
            {
                var icon = new PathIcon { Width = 14, Height = 14 };
                if (_owner.TryFindResource("IconCopyDocument", out var geometry) && geometry is Geometry g)
                    icon.Data = g;

                var button = new Button
                {
                    Content = icon,
                    Padding = new Thickness(6, 4),
                    Margin = new Thickness(8, -4, -6, -4),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var app = Application.Current;
                if (app != null && app.TryGetResource("BorderlessButton", app.ActualThemeVariant, out var theme) && theme is ControlTheme borderless)
                    button.Theme = borderless;
                button.Classes.Add("Tertiary");
                Grid.SetColumn(button, 3);

                var name = Title;
                AutomationProperties.SetName(button, Prisc.Localization.Loc.T("SettingsExtra_1e1f0c3417c8", name));
                ToolTip.SetTip(button, Prisc.Localization.Loc.T("SettingsExtra_d6804d7e693c", name));
                button.Click += (_, e) =>
                {
                    e.Handled = true;
                    _owner.Duplicate(Id);
                };
                return button;
            }

            /// <summary>The "Built-in" tag beside a built-in's name.</summary>
            private static Control Tag(string text)
            {
                var tag = new Border
                {
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1),
                    Margin = new Thickness(0, 0, 12, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = text, FontSize = 11, Opacity = 0.75 },
                };
                tag.Bind(Border.BorderBrushProperty, tag.GetResourceObservable("SemiColorBorder"));
                Grid.SetColumn(tag, 1);
                return tag;
            }

            // ---- the form ---------------------------------------------------------------------

            private Control BuildForm()
            {
                var preset = Preset;

                // the name, owned here rather than by the fields: it renames on commit and stays
                // unique, the same for every editor's presets
                _nameBox = new TextBox
                {
                    Text = preset == null ? "" : _owner._kind.NameOf(preset),
                    MaxWidth = 240,
                    MaxLength = 60,
                    PlaceholderText = CustomPresets.UntitledName,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                AutomationProperties.SetName(_nameBox, Loc.T("Ui_Name_dcd1d522"));
                var renamed = new TextBlock
                {
                    Text = Prisc.Localization.Loc.T("SettingsExtra_71a18f2a766b"),
                    FontSize = 12,
                    Opacity = 0.65,
                    Margin = new Thickness(0, 4, 0, 0),
                    IsVisible = false,
                };
                _nameBox.Tag = renamed;
                var box = _nameBox;
                _appliedName = box.Text;
                // TextChanged is dispatcher-posted, so CommitName's own write arrives after it showed
                // the note: only a text other than the applied name is the user typing again
                box.TextChanged += (_, _) =>
                {
                    if (box.Text != _appliedName)
                        renamed.IsVisible = false;
                };
                box.LostFocus += (_, _) => CommitName();
                box.KeyDown += (_, e) =>
                {
                    if (e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        CommitName();
                    }
                };

                var nameRow = new Grid
                {
                    ColumnDefinitions = { new(LabelWidth, GridUnitType.Pixel), new(1, GridUnitType.Star) },
                    Margin = new Thickness(0, 0, 0, 8),
                };
                nameRow.Children.Add(new TextBlock { Text = Loc.T("Ui_Name_dcd1d522"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
                var nameStack = new StackPanel { Children = { box, renamed } };
                Grid.SetColumn(nameStack, 1);
                nameRow.Children.Add(nameStack);

                var fields = _owner._fields.Build(() => Preset, edit => _owner.Update(Id, edit),
                    new PresetFieldOptions(LabelWidth: LabelWidth));

                var duplicate = new Button { Content = Loc.T("Ui_Duplicate_02cdaabf") };
                duplicate.Click += (_, _) => _owner.Duplicate(Id);

                var delete = new Button { Content = Loc.T("Ui_Delete_e2d0a549") };
                delete.Classes.Add("Danger");
                ToolTip.SetTip(delete, Loc.T("Ui_DeleteThisPreset_a491e6ac"));
                // named after the preset; RefreshHeader keeps the name current across renames
                AutomationProperties.SetName(delete, Prisc.Localization.Loc.T("SettingsExtra_913b6959265d", Title));
                _deleteButton = delete;
                delete.Click += (_, _) => _owner.Delete(Id);

                var buttons = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    ItemSpacing = 8,
                    LineSpacing = 4,
                    Margin = new Thickness(LabelWidth, 14, 0, 0),
                    Children = { duplicate, delete },
                };
                return new StackPanel { Children = { nameRow, fields, buttons } };
            }
        }
    }
}
