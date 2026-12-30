using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Selection;
using Avalonia.Data.Converters;
using Avalonia.Input;
// Avalonia 12 moved SetTextAsync and friends off IClipboard into extension methods here.
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Prisc.Config;
using Prisc.UI.Controls;
using Prisc.UI.Dialogs;
using Prisc.UI.Helpers;
using Prisc.UI.Preview;
using Prisc.UI.Services;

namespace Prisc.UI
{
    /// <summary>What the Recent list can be narrowed to (issue #62). Not a partition of the list: a
    /// screenshot that has been uploaded is both an <see cref="Image"/> and an <see cref="Upload"/>,
    /// and a text or file upload is only ever the latter.</summary>
    public enum RecentFilter
    {
        All,
        Image,
        Recording,
        Upload,
        Starred,
    }

    public partial class RecentSessionsPage : UserControl, IPageHeaderContent
    {
        private readonly SessionManager _manager;
        private readonly Func<SessionInfo, Predicate<SessionInfo>, bool> _tryDeleteCleanupFolder;
        private bool _deletePending;
        private SessionInfo[] _visible = Array.Empty<SessionInfo>();

        /// <summary>Call-to-action shown while there are no sessions.</summary>
        public string EmptyHint
        {
            get
            {
                // the first of the action's gestures: the hint names one key, not the whole list
                var gesture = Prisc.Config.SettingsRoot.Current?.Hotkeys?.CaptureRegionShortcut?.FirstOrDefault()?.ToString();
                return BuildEmptyHint(gesture);
            }
        }

        internal static string BuildEmptyHint(string gesture)
        {
            return String.IsNullOrEmpty(gesture)
                    ? Prisc.Localization.Loc.T("SettingsExtra_7a3b1b669dbd")
                    : Prisc.Localization.Loc.T("SettingsExtra_f7d8e4f7438b", gesture);
        }

        internal static string NoCapturesTitle => Prisc.Localization.Loc.T("SettingsExtra_21ea8b8345d2");

        private readonly DispatcherTimer _regroupTimer;

        // the filter strip shown beside the page title, and what it currently says. The page owns
        // the control but does not host it — the window's header does (see IPageHeaderContent).
        private readonly CollapsingSegmentedBar _filterBar;
        private RecentFilter _filter = RecentFilter.All;

        // the newest session already auto-selected, so that only happens once per created session
        // (static: the page is rebuilt whenever the Recent tab is re-created).
        private static SessionInfo _autoSelected;
        private readonly FocusedTextClipboard.Backend _clipboardBackend;

        public RecentSessionsPage() : this(SessionManager.Current) { }

        internal RecentSessionsPage(SessionManager manager,
            Func<SessionInfo, Predicate<SessionInfo>, bool> tryDeleteCleanupFolder = null,
            FocusedTextClipboard.Backend clipboardBackend = null)
        {
            _manager = manager;
            _clipboardBackend = clipboardBackend ?? FocusedTextClipboard.Backend.Native;
            _tryDeleteCleanupFolder = tryDeleteCleanupFolder ?? manager.TryDeleteSession;
            InitializeComponent();
            DataContext = this;
            SessionSettingsToggle.IsCheckedChanged += (_, _) =>
            {
                var expanded = SessionSettingsToggle.IsChecked == true;
                SessionSettingsBody.IsVisible = expanded;
                SessionSettingsChevron.RenderTransform = new Avalonia.Media.RotateTransform(expanded ? 180 : 0);
                if (expanded)
                    RefreshCleanupPreview();
            };
            foreach (var picker in new[] { CleanupFrom, CleanupThrough })
            {
                picker.DisplayDateEnd = DateTime.Today;
                if (Prisc.Localization.Loc.CurrentUICulture.TwoLetterISOLanguageName == "ru")
                {
                    picker.SelectedDateFormat = CalendarDatePickerFormat.Custom;
                    picker.CustomDateFormatString = "dd.MM.yyyy";
                }
                picker.PropertyChanged += (_, e) =>
                {
                    if (e.Property == CalendarDatePicker.SelectedDateProperty
                        || e.Property == CalendarDatePicker.TextProperty)
                        RefreshCleanupPreview();
                };
                picker.DateValidationError += (_, e) =>
                {
                    e.ThrowException = false;
                    RefreshCleanupPreview();
                };
            }
            AddHandler(PointerPressedEvent, IgnoreDateHeading, RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, IgnoreDateHeading, RoutingStrategies.Tunnel);

            _filterBar = BuildFilterBar();
            _filterBar.SelectionChanged += FilterChanged;

            // regrouping is throttled to 250 ms (decision table #52 / §6) because
            // TrulyObservableCollection raises Reset for every item property change.
            _regroupTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _regroupTimer.Tick += (s, e) =>
            {
                _regroupTimer.Stop();
                RebuildGroups();
            };

            RebuildGroups();
        }

        /// <summary>Hosts the original SettingsEditor session rows inside Recent, without a
        /// second scroll viewer or duplicated settings model.</summary>
        internal void SetSessionSettingsContent(Control content)
        {
            SessionSettingsRows.Content = content;
            SessionSettingsPanel.IsVisible = content != null;
        }

        /// <summary>The filter strip, shown by the window to the right of the "Recent" title.</summary>
        public Control HeaderContent => _filterBar;

        internal static CollapsingSegmentedBar BuildFilterBar()
        {
            var bar = new CollapsingSegmentedBar
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    // the labels are what the strip has to fit side by side, and what the collapsed
                    // dropdown carries as its own label.
                    Segment(Prisc.Localization.Loc.T("SettingsExtra_47ba132b421a"), RecentFilter.All, Prisc.Localization.Loc.T("SettingsExtra_13bd9a995cc4")),
                    Segment(Prisc.Localization.Loc.T("SettingsExtra_a7ae14420653"), RecentFilter.Image, Prisc.Localization.Loc.T("SettingsExtra_2b5f8194413f")),
                    Segment(Prisc.Localization.Loc.T("SettingsExtra_ad197d3a7f46"), RecentFilter.Recording, Prisc.Localization.Loc.T("SettingsExtra_1c1f6feb4e94")),
                    Segment(Prisc.Localization.Loc.T("SettingsExtra_4828bba7a1ba"), RecentFilter.Upload, Prisc.Localization.Loc.T("SettingsExtra_46ce85d86b0a")),
                    Segment(Prisc.Localization.Loc.T("SettingsExtra_2fef61a828d8"), RecentFilter.Starred, Prisc.Localization.Loc.T("SettingsExtra_d5356f50af6b")),
                },
            };

            return bar;

            static ToggleButton Segment(string label, RecentFilter filter, string tip)
            {
                var segment = new ToggleButton { Content = label, Tag = filter };
                ToolTip.SetTip(segment, tip);
                return segment;
            }
        }

        private void FilterChanged(object sender, EventArgs e)
        {
            var selected = _filterBar.SelectedValue is RecentFilter filter ? filter : RecentFilter.All;
            if (selected == _filter)
                return;

            _filter = selected;

            // the user is waiting on this one: regroup now rather than on the throttle.
            _regroupTimer.Stop();
            RebuildGroups();
        }

        /// <summary>Moves the filter, keeping the strip and the list in step. A no-op when it is
        /// already there.</summary>
        private void SetFilter(RecentFilter filter)
        {
            if (_filter == filter)
                return;

            // _filter first, so the strip's own change notification finds nothing left to do.
            _filter = filter;
            _filterBar.SelectedValue = filter;

            _regroupTimer.Stop();
            RebuildGroups();
        }

        private bool MatchesFilter(SessionInfo session)
        {
            return _filter switch
            {
                // a capture or editor session carries no ContentKind at all; an entry the upload
                // path created names what it holds, and only "image" is one.
                RecentFilter.Image => !session.IsVideo && !session.IsProject
                                      && (!session.IsUploadOnly
                                          || String.Equals(session.ContentKind, "image", StringComparison.OrdinalIgnoreCase)),
                RecentFilter.Recording => IsRecording(session),
                // anything with a link, plus everything the upload path started even if it has no
                // link (yet, or ever — a failed or canceled upload still belongs here).
                RecentFilter.Upload => session.ActiveUpload != null
                                       || session.AllUploads.Length > 0
                                       || IsUploadEntry(session),
                // deliberately the narrow answer: the list itself widens this to the whole linked
                // chain (see SessionLinks.CollectStarredChains), but callers here ask about one
                // entry on its own — "is this row's own reason for being here still true?".
                RecentFilter.Starred => session.Starred,
                _ => true,
            };
        }

        /// <summary>A recording Prisc made — or the project, render or GIF that came out of one.
        /// All of them are "video" entries carrying the file they wrote; a video *file* someone
        /// uploaded is one too, but has no VideoPath of its own, which is what tells the two apart.
        /// A blank video project has no file at all and is caught by IsProject.</summary>
        private static bool IsRecording(SessionInfo session)
        {
            return session.IsProject || (session.IsVideo && !String.IsNullOrEmpty(session.VideoPath));
        }

        /// <summary>An entry started by uploading something rather than by capturing it: the upload
        /// path is the only one that sets ContentKind without also writing a VideoPath.</summary>
        private static bool IsUploadEntry(SessionInfo session)
        {
            return session.IsUploadOnly && String.IsNullOrEmpty(session.VideoPath);
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            _manager.Sessions.CollectionChanged += OnSessionsChanged;
            _manager.PropertyChanged += OnSessionManagerPropertyChanged;
            SettingsRoot.Current.Recording.PropertyChanged += OnFeatureModeChanged;
            SettingsRoot.Current.Uploads.PropertyChanged += OnFeatureModeChanged;
            SessionScroller.ScrollChanged += OnSessionsScrolled;
            RebuildGroups();

            // a capture, recording or upload creates its session and then opens this page — so by the
            // time we get here the entry the user just made already exists, and is what they came to
            // see. This covers the page not existing yet when it was created; if it did already exist,
            // OnSessionManagerPropertyChanged got there first.
            SelectNewSession();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _manager.Sessions.CollectionChanged -= OnSessionsChanged;
            _manager.PropertyChanged -= OnSessionManagerPropertyChanged;
            SettingsRoot.Current.Recording.PropertyChanged -= OnFeatureModeChanged;
            SettingsRoot.Current.Uploads.PropertyChanged -= OnFeatureModeChanged;
            SessionScroller.ScrollChanged -= OnSessionsScrolled;
            _regroupTimer.Stop();
        }

        /// <summary>Recording Off takes the Edit and Render buttons off every project row, and
        /// Uploads Off the Upload button off every row (SessionInfo.ShowEditVideo / ShowRender /
        /// CanUpload read the modes); the rows only find out through PropertyChanged, which the
        /// settings cannot raise on their behalf. Both pages call their switch "Mode".</summary>
        private void OnFeatureModeChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!String.IsNullOrEmpty(e.PropertyName) && e.PropertyName != "Mode" && e.PropertyName != nameof(SettingsUpload.TelegramEnabled))
                return;

            foreach (var session in _manager.Sessions)
                session.RaiseRowAffordances();
        }

        /// <summary>During a fling the rows under the pointer change faster than any of them can be
        /// produced, so the cheap preview lane is gated shut for a beat rather than made to chase
        /// them. Already-decoded previews are unaffected — this pauses dequeue, not drawing — and
        /// requests still arrive and are still ordered while the gate is down, so whatever the user
        /// lands on is at the head of the queue when it lifts.</summary>
        private void OnSessionsScrolled(object sender, ScrollChangedEventArgs e)
        {
            SessionPreviewEngine.Current.SuspendFor(TimeSpan.FromMilliseconds(120));
        }

        private void OnSessionsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            _regroupTimer.Stop();
            _regroupTimer.Start();
        }

        /// <summary>A session created while the page is already open — a recording finishing, a tray
        /// upload — selects itself here.</summary>
        private void OnSessionManagerPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SessionManager.LastCreated))
                return;

            // the clipboard / file upload paths create their session off the UI thread.
            if (Dispatcher.UIThread.CheckAccess())
                SelectNewSession();
            else
                Dispatcher.UIThread.Post(SelectNewSession);
        }

        /// <summary>Selects the session most recently created by this app instance, once. Does nothing
        /// when there is none, when it has already been selected, or when it has since been
        /// deleted.</summary>
        private void SelectNewSession()
        {
            var created = _manager.LastCreated;
            if (created == null || ReferenceEquals(created, _autoSelected))
                return;

            if (!_manager.Sessions.Contains(created))
                return;

            _autoSelected = created;
            // Do not replace a carefully assembled bulk selection with an incoming capture.
            if (!_deletePending && SessionList.SelectedItems.Count < 2)
                FocusSession(created);
        }

        private void RebuildGroups()
        {
            var newestFirst = _manager.Sessions
                                            .OrderByDescending(s => s.CreatedUtc)
                                            .ToArray();

            // Starred is the one filter not decided one entry at a time: a star anywhere on a chain
            // keeps the whole chain on the list, so it has to be resolved against every session
            // before anything is dropped.
            var starred = _filter == RecentFilter.Starred ? SessionLinks.CollectStarredChains(newestFirst) : null;

            var sessions = starred != null
                ? newestFirst.Where(starred.Contains).ToArray()
                : newestFirst.Where(MatchesFilter).ToArray();

            var rows = OrderWithLinkedEntries(sessions);

            string previous = null;
            foreach (var row in rows)
            {
                var key = GetTimeAgoGroupName(row.GroupTime);
                row.Session.RecentGroupHeading = previous == key ? null : key;
                previous = key;
            }
            UpdateEmptyState(rows.Count);
            RefreshCleanupPreview();
            var next = rows.Select(r => r.Session).ToArray();
            if (_visible.SequenceEqual(next))
                return; // property refreshes need not recreate rows or disturb focus

            var selected = SessionList.SelectedItems.OfType<SessionInfo>().ToHashSet();
            var oldAnchor = SessionList.Selection.AnchorIndex;
            var anchor = oldAnchor >= 0 && oldAnchor < _visible.Length ? _visible[oldAnchor] : null;
            _visible = next;
            SessionList.ItemsSource = next;
            using (SessionList.Selection.BatchUpdate())
            {
                SessionList.Selection.Clear();
                for (int i = 0; i < next.Length; i++)
                    if (selected.Contains(next[i]))
                        SessionList.Selection.Select(i);
            }
            var restored = Array.IndexOf(next, anchor);
            SessionList.Selection.AnchorIndex = restored >= 0 ? restored : SessionList.SelectedIndex;
            RefreshSelectionButton();
        }

        /// <summary>One row of the list: the entry, and the timestamp its whole chain is grouped
        /// by (its own, or the entry it was made from).</summary>
        private readonly record struct SessionRow(SessionInfo Session, DateTime GroupTime);

        /// <summary>
        /// Lays <paramref name="newestFirst"/> out so that an entry made <i>from</i> another one —
        /// a render from its project, a GIF from the video it was converted from — sits directly
        /// above it, whatever the two were created at, and travels with it into its time group.
        /// A chain of them (project → render → GIF) reads top to bottom as output first, origin
        /// last. Also refreshes the two row properties only this layout knows: the chain-link
        /// marker, and a project's render status line.
        /// </summary>
        private List<SessionRow> OrderWithLinkedEntries(IReadOnlyList<SessionInfo> newestFirst)
        {
            var (parents, children) = SessionLinks.BuildGraph(newestFirst);

            var rows = new List<SessionRow>(newestFirst.Count);
            var placed = new HashSet<SessionInfo>();

            void Emit(SessionInfo session, DateTime groupTime)
            {
                if (!placed.Add(session))
                    return; // already placed, or a cycle of source paths pointing at each other

                if (children.TryGetValue(session, out var siblings))
                {
                    foreach (var child in siblings)
                        Emit(child, groupTime);
                }

                rows.Add(new SessionRow(session, groupTime));
            }

            foreach (var session in newestFirst)
            {
                if (!parents.ContainsKey(session))
                    Emit(session, session.CreatedUtc);
            }

            // only a cycle can leave anything behind; it keeps its own place rather than vanishing.
            foreach (var session in newestFirst)
            {
                if (placed.Add(session))
                    rows.Add(new SessionRow(session, session.CreatedUtc));
            }

            ApplyRowLinks(rows, parents);
            return rows;
        }

        /// <summary>Points each row's chain-link marker and render status line at what the layout
        /// just decided. Every session is written, including the ones this filter hides, so nothing
        /// carries a marker from a list it is no longer part of.</summary>
        /// <remarks>Each session is assigned exactly once, from a value worked out first: writing
        /// these properties announces a change, and an announced change is what schedules the next
        /// rebuild — a clear-then-set pass would toggle every linked row on every rebuild and never
        /// settle.</remarks>
        private void ApplyRowLinks(List<SessionRow> rows, Dictionary<SessionInfo, SessionInfo> parents)
        {
            var marks = new Dictionary<SessionInfo, (bool Previous, bool Next, string RenderStatus)>();

            foreach (var row in rows)
                marks[row.Session] = (false, false, row.Session.IsProject ? DescribeRender(row.Session) : null);

            for (var i = 0; i + 1 < rows.Count; i++)
            {
                // the bracket joins two adjacent rows, and each of them draws its own half of it
                // (see SessionInfo.LinkedToPrevious). It belongs there only when the upper row was
                // made from the lower one — never across a group boundary, nor between two siblings.
                if (!parents.TryGetValue(rows[i].Session, out var parent) || !ReferenceEquals(parent, rows[i + 1].Session))
                    continue;

                var upper = rows[i].Session;
                var lower = rows[i + 1].Session;
                marks[upper] = (marks[upper].Previous, true, marks[upper].RenderStatus);
                marks[lower] = (true, marks[lower].Next, marks[lower].RenderStatus);
            }

            foreach (var session in _manager.Sessions)
            {
                var mark = marks.GetValueOrDefault(session);
                session.LinkedToPrevious = mark.Previous;
                session.LinkedToNext = mark.Next;
                session.RenderStatusText = mark.RenderStatus;
            }
        }

        /// <summary>What a project row says in place of "Not uploaded". It is only rendered once
        /// the output entry has actually landed — while the render is still running that entry,
        /// chained directly above, is the one showing the progress bar. The date is the output
        /// entry's own, so the two rows agree on when it was made.</summary>
        private string DescribeRender(SessionInfo project)
        {
            var output = VideoRenderManager.FindExisting(project.RenderSourceKey, _manager.Sessions);
            if (output == null || output.ActiveRender != null)
                return Prisc.Localization.Loc.T("SettingsExtra_f0df9de17f8e");

            return Prisc.Localization.Loc.T("SettingsExtra_19e9f9348568", ToLocalTime(output.CreatedUtc).ToString(AppStyles.UiDateTimePattern, CultureInfo.CurrentCulture));
        }

        /// <summary>Words the zero state for whichever kind of empty this is: nothing captured yet
        /// (where the call to action belongs) or a filter that happens to match nothing.</summary>
        private void UpdateEmptyState(int matched)
        {
            EmptyState.IsVisible = matched == 0;
            if (matched > 0)
                return;

            if (_filter == RecentFilter.All || _manager.Sessions.Count == 0)
            {
                EmptyTitle.Text = NoCapturesTitle;
                EmptyDetail.Text = EmptyHint;
                return;
            }

            EmptyTitle.Text = _filter switch
            {
                RecentFilter.Image => Prisc.Localization.Loc.T("SettingsExtra_d0afd2d76ac3"),
                RecentFilter.Recording => Prisc.Localization.Loc.T("SettingsExtra_88fdcc780b10"),
                RecentFilter.Upload => Prisc.Localization.Loc.T("SettingsExtra_676f2d0acd40"),
                RecentFilter.Starred => Prisc.Localization.Loc.T("SettingsExtra_aa2aa9b734c9"),
                _ => Prisc.Localization.Loc.T("SettingsExtra_31dd98d5e6d1"),
            };

            // the starred list is the one an empty page can be *fixed* from, so it says how rather
            // than pointing back at "All".
            EmptyDetail.Text = _filter == RecentFilter.Starred
                ? Prisc.Localization.Loc.T("SettingsExtra_11b5a1f36dbc")
                : Prisc.Localization.Loc.T("SettingsExtra_d7464e98638b");
        }

        /// <summary>Selects a session's row and scrolls it into view — used to walk the user to the
        /// entry a gif conversion just created. Safe for a session that is not on the page. The row
        /// pulses once it settles, because the user did not ask for this selection and needs pointing
        /// at it.</summary>
        public void FocusSession(SessionInfo session)
        {
            if (session == null)
                return;

            // the app is walking the user to this entry, so a filter that hides it has to give way —
            // otherwise a screenshot taken while the list shows Recordings lands on an empty page.
            if (!MatchesFilter(session))
                SetFilter(RecentFilter.All);

            // a session created moments ago isn't grouped yet: the rebuild is throttled to 250 ms.
            if (!_visible.Contains(session))
            {
                _regroupTimer.Stop();
                RebuildGroups();
            }

            // containers for a freshly rebuilt group only exist after the next layout pass.
            if (_visible.Contains(session))
            {
                using (SessionList.Selection.BatchUpdate())
                {
                    SessionList.Selection.Clear();
                    SessionList.Selection.Select(Array.IndexOf(_visible, session));
                }
                Dispatcher.UIThread.Post(() => ScrollAndPulseIfSelected(session), DispatcherPriority.Loaded);
            }
        }

        // A posted focus request must not override a more recent click or resurrect a filtered row.
        private void ScrollAndPulseIfSelected(SessionInfo session)
        {
            if (SessionList.SelectedItems.Count != 1 || !ReferenceEquals(SessionList.SelectedItem, session))
                return;
            SessionList.ScrollIntoView(session);
            Dispatcher.UIThread.Post(() =>
            {
                if (SessionList.SelectedItems.Count != 1 || !ReferenceEquals(SessionList.SelectedItem, session)
                    || SessionList.ContainerFromItem(session) is not Control container)
                    return;
                PulseSelection(SessionList, session);
                if (ReferenceEquals(_visible.FirstOrDefault(), session))
                    SessionScroller.Offset = SessionScroller.Offset.WithY(0);
                else
                    container.BringIntoView(new Rect(container.Bounds.Size).Inflate(new Thickness(0, SessionScroller.FadeSize + 4)));
            }, DispatcherPriority.Loaded);
        }

        /// <summary>Washes the row's overlay orange and back twice, to point out a selection the user
        /// did not make. Cosmetic throughout: a row whose container or overlay cannot be found (or an
        /// animation that is interrupted) just means no pulse.</summary>
        private static void PulseSelection(ListBox listBox, SessionInfo session)
        {
            // one hop, so the container exists even when the list was only just given its items.
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    if (listBox.ContainerFromItem(session) is not Control container)
                        return;

                    var overlay = container.GetVisualDescendants()
                                           .OfType<Border>()
                                           .FirstOrDefault(b => b.Name == "PulseOverlay");
                    if (overlay == null)
                        return;

                    var pulse = new Animation
                    {
                        Duration = TimeSpan.FromMilliseconds(450),
                        IterationCount = new IterationCount(2),
                        Easing = new SineEaseInOut(),
                        Children =
                        {
                            new KeyFrame { Cue = new Cue(0d), Setters = { new Setter(OpacityProperty, 0d) } },
                            // a tint, not a flash: the wash reads as the selection warming up rather
                            // than the row changing color.
                            new KeyFrame { Cue = new Cue(0.5d), Setters = { new Setter(OpacityProperty, 0.2d) } },
                            new KeyFrame { Cue = new Cue(1d), Setters = { new Setter(OpacityProperty, 0d) } },
                        },
                    };

                    _ = pulse.RunAsync(overlay);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Pulse selection failed: " + ex);
                }
            }, DispatcherPriority.Loaded);
        }

        private void IgnoreDateHeading(object sender, PointerEventArgs e)
        {
            // Gate the native selection gesture before it reaches ListBoxItem. The date
            // stays a page heading even though it travels with the first session in its group.
            if (e.Source is Visual v && (v is Border b && b.Classes.Contains("recentDateHeading")
                || v.GetVisualAncestors().OfType<Border>().Any(p => p.Classes.Contains("recentDateHeading"))))
                e.Handled = true;
        }

        private void SessionSelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshSelectionButton();

        private void RefreshSelectionButton()
        {
            var count = SessionList?.SelectedItems?.Count ?? 0;
            DeleteSelectionButton.IsVisible = count > 1;
            DeleteSelectionButton.Content = Prisc.Localization.UiCorrectionText.T("RecentDeleteSelected", count);
        }

        // group keys ported from the WPF TimeAgoConverter (PrettyTime approximated locally).
        // Bucketing happens in *local* time so "Today"/"Yesterday" match the user's clock.
        private static string GetTimeAgoGroupName(DateTime timeUtc)
        {
            if (timeUtc == default)
                return Prisc.Localization.Loc.T("SettingsExtra_201fa3693818");

            var time = ToLocalTime(timeUtc);

            if (time.Date == DateTime.Now.Date)
                return Prisc.Localization.Loc.T("SettingsExtra_a129abf90cfa");

            if (time.Date == DateTime.Now.Date.AddDays(-1))
                return Prisc.Localization.Loc.T("SettingsExtra_909514562e0f");

            if (time.Date >= DateTime.Now.Date.AddDays(-7))
                return Prisc.Localization.Loc.T("SettingsExtra_a9bed6f6f610");

            var days = Math.Abs((DateTime.Now - time).TotalDays);

            if (days < 32)
                return Prisc.Localization.Loc.T("SettingsExtra_622d93c7732d", Math.Max(2, (int)Math.Round(days / 7d)));

            if (days < 365)
            {
                var months = Math.Max(1, (int)Math.Round(days / 30.4));
                return months == 1 ? Prisc.Localization.Loc.T("SettingsExtra_f6a4651a928b") : Prisc.Localization.Loc.T("SettingsExtra_e72969c693a2", months);
            }

            var years = Math.Max(1, (int)Math.Round(days / 365.25));
            return years == 1 ? Prisc.Localization.Loc.T("SettingsExtra_ed4e2aaeb934") : Prisc.Localization.Loc.T("SettingsExtra_5a2f3bc83dfd", years);
        }

        /// <summary>Session timestamps are written with DateTime.UtcNow — normalize to local
        /// time for anything user-facing.</summary>
        internal static DateTime ToLocalTime(DateTime time)
        {
            return time.Kind == DateTimeKind.Local
                ? time
                : DateTime.SpecifyKind(time, DateTimeKind.Utc).ToLocalTime();
        }

        private static SessionInfo GetSessionFromEvent(object sender)
        {
            return (sender as Control)?.DataContext as SessionInfo;
        }

        private void OpenItemClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session != null)
                _manager.OpenSession(session);
        }

        private void RenameItemClicked(object sender, RoutedEventArgs e)
        {
            // a rename can rebuild the page's rows (under a filter, say) and take the button with
            // it; the keyboard then goes back to the list instead
            renamePopup.FallbackFocus = (sender as Control)?.FindAncestorOfType<ListBox>();
            renamePopup.Open(GetSessionFromEvent(sender), sender as Control);
        }

        private void ToggleStarClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null)
                return;

            session.Starred = !session.Starred;

            // under the Starred filter the click changes which rows belong on the page, and that is
            // the whole of its feedback — the throttled rebuild is too slow to read as a response.
            if (_filter != RecentFilter.Starred)
                return;

            // the row keeps its place when the chain it sits on is still starred elsewhere, so this
            // is a rebuild rather than a removal.
            _regroupTimer.Stop();
            RebuildGroups();
        }

        private async void CopyItemClicked(object sender, RoutedEventArgs e) =>
            await CopyEntryAsync(GetSessionFromEvent(sender));

        private async System.Threading.Tasks.Task CopyEntryAsync(SessionInfo session)
        {
            if (session is not { IsIdle: true, CanCopy: true })
                return;

            try
            {
                await _manager.CopySessionAsync(session, TopLevel.GetTopLevel(this));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Copy session failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.copy");
            }
        }

        private async void TelegramItemClicked(object sender, RoutedEventArgs e)
        {
            if (!TelegramShare.IsEnabled)
                return;
            var session = GetSessionFromEvent(sender);
            if (session == null)
                return;
            var host = TopLevel.GetTopLevel(this) as Window;
            if (!session.IsVideo && EditorWindow.FindWindowForSession(session) is EditorWindow editor)
                await editor.ShareCurrentToTelegramAsync(host);
            else
                await TelegramShare.ShareSessionAsync(host, session);
        }

        private async void UploadItemClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null)
                return;

            try
            {
                // reports its own failures (provider selection, transfer, missing file) — the row's
                // progress and resulting link come back through the session.
                await UploadManager.UploadSession(session);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Upload session failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.upload");
            }
        }

        private async void DeleteItemClicked(object sender, RoutedEventArgs e)
        {
            var clicked = GetSessionFromEvent(sender);
            if (clicked != null)
                await DeleteSelectionOrEntry(clicked);
        }

        private async void DeleteSelectionClicked(object sender, RoutedEventArgs e) =>
            await DeleteSelectionOrEntry(null);

        // A trash button on an unselected row still refers to *that row*, never to
        // some highlighted rows elsewhere. Capture identity before opening a modal.
        private async System.Threading.Tasks.Task DeleteSelectionOrEntry(SessionInfo clicked)
        {
            if (_deletePending) return;
            var selected = SessionList.SelectedItems.OfType<SessionInfo>().ToHashSet();
            var targets = clicked != null && !selected.Contains(clicked)
                ? new[] { clicked }
                : _visible.Where(selected.Contains).ToArray();
            if (targets.Length == 0) return;

            _deletePending = true;
            try
            {
                if (targets.Length == 1)
                {
                    if (_manager.Sessions.Contains(targets[0]))
                        await DeleteWithConfirmation(targets[0]); // preserve single-entry choices
                    return;
                }

                // Never promote an initially ineligible entry, even if it becomes idle
                // while the prompt is open. The count shown is the maximum authorized set.
                await DeleteFolderBatchAsync(targets, targets.Where(CanDeleteFolder).ToArray());
            }
            finally { _deletePending = false; }
        }

        // A date is the same local calendar day shown in Recent, not the last modification time
        // used by automatic retention. A blank start means all dates through the chosen end day.
        private static bool InCleanupRange(SessionInfo session, DateTime? from, DateTime through)
        {
            if (session.CreatedUtc == default)
                return false; // no date is not a match for a date-bounded request
            var day = ToLocalTime(session.CreatedUtc).Date;
            return (!from.HasValue || day >= from.Value.Date) && day <= through.Date;
        }

        private bool TryGetCleanupRange(out DateTime? from, out DateTime through)
        {
            from = CleanupFrom.SelectedDate?.Date;
            var end = CleanupThrough.SelectedDate?.Date;
            through = end.GetValueOrDefault();
            return end.HasValue && through <= DateTime.Today
                && (!from.HasValue || from.Value <= through)
                && DateFieldMatchesSelection(CleanupFrom) && DateFieldMatchesSelection(CleanupThrough);
        }

        // Never treat invalid typed input as a previous selection (or an unbounded start).
        private static bool DateFieldMatchesSelection(CalendarDatePicker picker)
        {
            var text = picker.Text?.Trim();
            var day = picker.SelectedDate?.Date;
            if (String.IsNullOrEmpty(text))
                return !day.HasValue;
            if (!day.HasValue)
                return false;
            var parsedOk = picker.SelectedDateFormat == CalendarDatePickerFormat.Custom
                ? DateTime.TryParseExact(text, picker.CustomDateFormatString,
                    CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed)
                : DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out parsed);
            return parsedOk && parsed.Date == day.Value;
        }

        private static string CleanupDate(DateTime day) => day.ToString(
            Prisc.Localization.Loc.CurrentUICulture.TwoLetterISOLanguageName == "ru"
                ? "dd.MM.yyyy" : "d", CultureInfo.CurrentCulture);

        private SessionInfo[] CleanupTargets(DateTime? from, DateTime through, bool all) =>
            _manager.Sessions.Where(s => all || InCleanupRange(s, from, through))
                .OrderByDescending(s => s.CreatedUtc).ToArray();

        private SessionInfo[] CleanupEligible(SessionInfo[] candidates)
        {
            var sessions = _manager.Sessions.ToArray();
            var allowed = candidates.Where(CanDeleteFolder).ToHashSet();
            // The same whole-chain star protection as automatic retention.
            allowed.ExceptWith(SessionLinks.CollectStarredChains(sessions));
            // Keeping a newer (or protected) derivative must also keep its older source.
            // Do not add any dependent entries to the user's date-selected deletion set.
            var (parents, _) = SessionLinks.BuildGraph(sessions);
            var kept = sessions.Where(s => !allowed.Contains(s)).ToHashSet();
            var pending = new Queue<SessionInfo>(kept);
            while (pending.TryDequeue(out var item))
                if (parents.TryGetValue(item, out var parent) && kept.Add(parent))
                {
                    allowed.Remove(parent);
                    pending.Enqueue(parent);
                }
            return CleanupChildFirst(candidates.Where(allowed.Contains).ToArray(), parents);
        }

        // A derivative must be removed before its source, regardless of timestamp order.
        // Leave cyclic/ambiguous dependency chains alone rather than delete in arbitrary order.
        private static SessionInfo[] CleanupChildFirst(SessionInfo[] candidates,
            Dictionary<SessionInfo, SessionInfo> parents)
        {
            var childCount = candidates.ToDictionary(s => s, _ => 0);
            foreach (var child in candidates)
                if (parents.TryGetValue(child, out var parent) && childCount.ContainsKey(parent))
                    childCount[parent]++;

            var ready = new Queue<SessionInfo>(candidates.Where(s => childCount[s] == 0));
            var ordered = new List<SessionInfo>(candidates.Length);
            while (ready.TryDequeue(out var child))
            {
                ordered.Add(child);
                if (parents.TryGetValue(child, out var parent) && childCount.ContainsKey(parent)
                    && --childCount[parent] == 0)
                    ready.Enqueue(parent);
            }
            return ordered.ToArray();
        }

        // Recheck immediately under the manager's deletion lock: a newly busy, starred or
        // still-referenced source cannot be removed even if it qualified for the dialog.
        private bool CanDeleteCleanupFolderNow(SessionInfo session)
        {
            if (!CanDeleteFolder(session))
                return false;
            var sessions = _manager.Sessions.ToArray();
            if (SessionLinks.CollectStarredChains(sessions).Contains(session))
                return false;
            var (_, children) = SessionLinks.BuildGraph(sessions);
            return !children.TryGetValue(session, out var derivatives) || derivatives.Count == 0;
        }

        private void RefreshCleanupPreview()
        {
            if (!SessionSettingsBody.IsVisible)
                return;

            CleanupAllButton.IsEnabled = !_deletePending && _manager.Sessions.Count > 0;
            if (!TryGetCleanupRange(out var from, out var through))
            {
                CleanupPreview.Text = Prisc.Localization.Loc.T(
                    CleanupThrough.SelectedDate == null && String.IsNullOrWhiteSpace(CleanupThrough.Text)
                    ? "RecentCleanup_ChooseEnd" : "RecentCleanup_InvalidRange");
                CleanupRangeButton.IsEnabled = false;
                return;
            }

            var targets = CleanupTargets(from, through, false);
            var eligible = CleanupEligible(targets);
            CleanupPreview.Text = Prisc.Localization.Loc.T("RecentCleanup_Preview",
                targets.Length, eligible.Length, targets.Length - eligible.Length);
            CleanupRangeButton.IsEnabled = !_deletePending && eligible.Length > 0;
        }

        private async void CleanupClicked(object sender, RoutedEventArgs e)
        {
            if (_deletePending)
                return;
            var all = ReferenceEquals(sender, CleanupAllButton);
            DateTime? from = null;
            DateTime through = default;
            if (!all && !TryGetCleanupRange(out from, out through))
                return;

            var targets = CleanupTargets(from, through, all);
            if (targets.Length == 0)
                return;
            var scope = all ? Prisc.Localization.Loc.T("RecentCleanup_AllTime")
                : from.HasValue
                    ? Prisc.Localization.Loc.T("RecentCleanup_Bounded", CleanupDate(from.Value), CleanupDate(through))
                    : Prisc.Localization.Loc.T("RecentCleanup_Cutoff", CleanupDate(through));

            _deletePending = true;
            RefreshCleanupPreview();
            try
            {
                await DeleteFolderBatchAsync(targets, CleanupEligible(targets), scope,
                    approved => CleanupEligible(approved.Where(s =>
                        all || InCleanupRange(s, from, through)).ToArray()));
            }
            finally
            {
                _deletePending = false;
                RefreshCleanupPreview();
            }
        }

        // Shared single confirmation and directory-only deletion path for both existing
        // selection deletion and explicitly requested date cleanup.
        private async System.Threading.Tasks.Task DeleteFolderBatchAsync(
            SessionInfo[] targets, SessionInfo[] eligible, string cleanupScope = null,
            Func<SessionInfo[], SessionInfo[]> recheck = null)
        {
            var manualCleanup = cleanupScope != null;
            var skipped = targets.Length - eligible.Length;
            if (eligible.Length == 0)
            {
                var none = manualCleanup
                    ? Prisc.Localization.Loc.T("RecentCleanup_None", targets.Length)
                    : Prisc.Localization.UiCorrectionText.T("RecentDeleteNone", targets.Length);
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information,
                    none, Prisc.Localization.Loc.T("Ui_Delete_e2d0a549"));
                return;
            }

            var confirmation = manualCleanup
                ? Prisc.Localization.Loc.T("RecentCleanup_Confirm", cleanupScope, targets.Length, eligible.Length, skipped)
                : Prisc.Localization.UiCorrectionText.T("RecentDeleteConfirm", targets.Length, eligible.Length, skipped);
            var answer = await NiceDialog.ShowDialogAsync(this, NiceDialogIcon.Warning, confirmation,
                Prisc.Localization.UiCorrectionText.T("RecentDeleteTitle", eligible.Length),
                Prisc.Localization.Loc.T("Ui_Delete_e2d0a549"), Prisc.Localization.Loc.T("SettingsExtra_a2892bb0e98b"));
            if (!answer)
                return;

            // Re-evaluate the protection of the captured, already-authorized subset after
            // the modal: a newly captured item or newly eligible entry is never added.
            var allowedNow = recheck?.Invoke(eligible).ToHashSet();
            // The snapshot survives deletion failures: TryDeleteSession removes/disposes an
            // entry before deleting its directory, so an IO failure can leave a derivative on
            // disk even though it has disappeared from the live link graph.
            var snapshotParents = manualCleanup ? SessionLinks.BuildGraph(_manager.Sessions.ToArray()).Parents : null;
            var ordered = manualCleanup ? CleanupChildFirst(eligible, snapshotParents) : eligible;
            var protectedAncestors = new HashSet<SessionInfo>();
            void ProtectAncestors(SessionInfo child)
            {
                if (snapshotParents == null)
                    return;
                while (snapshotParents.TryGetValue(child, out var parent) && protectedAncestors.Add(parent))
                    child = parent;
            }
            foreach (var unordered in eligible.Except(ordered))
            {
                skipped++;
                ProtectAncestors(unordered);
            }

            int removed = 0, failed = 0;
            foreach (var target in ordered)
            {
                var deleted = false;
                try
                {
                    if ((allowedNow == null || allowedNow.Contains(target))
                        && !protectedAncestors.Contains(target))
                        deleted = manualCleanup
                            ? _tryDeleteCleanupFolder(target, CanDeleteCleanupFolderNow)
                            : _manager.TryDeleteSession(target, CanDeleteFolder);
                    if (deleted) removed++;
                    else skipped++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or InvalidOperationException)
                {
                    failed++;
                    System.Diagnostics.Debug.WriteLine("Unable to remove selected session folder: " + ex);
                    SentryConfig.CaptureHandled(ex, "recents.delete-selected");
                }
                // Failed/skipped descendants protect their old ancestors transitively, even
                // if the failed child is no longer listed. Other independent targets proceed.
                if (!deleted)
                    ProtectAncestors(target);
            }
            _regroupTimer.Stop();
            RebuildGroups();
            if (skipped + failed > 0)
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Warning,
                    manualCleanup
                        ? Prisc.Localization.Loc.T("RecentCleanup_Result", removed, skipped, failed)
                        : Prisc.Localization.UiCorrectionText.T("RecentDeleteResult", removed, skipped, failed),
                    Prisc.Localization.Loc.T("Ui_Delete_e2d0a549"));
        }

        private bool CanDeleteFolder(SessionInfo s)
        {
            if (!_manager.Sessions.Contains(s) || s.OpenEditor != null || !s.IsIdle || s.ActiveUpload != null
                || EditorWindow.FindWindowForSession(s) != null || VideoEditor.VideoEditorWindow.IsOpenFor(s))
                return false;
            // Do not remove the source directory of a running render/conversion either.
            if (_manager.Sessions.Any(other =>
                (other.ActiveRender != null && !String.IsNullOrEmpty(other.EditSourceVideoPath)
                    && String.Equals(other.EditSourceVideoPath, s.RenderSourceKey, StringComparison.OrdinalIgnoreCase))
                || (other.ActiveGifConversion != null && !String.IsNullOrEmpty(other.SourceVideoPath)
                    && String.Equals(other.SourceVideoPath, s.VideoPath, StringComparison.OrdinalIgnoreCase))))
                return false;
            try
            {
                var file = Path.GetFullPath(s.FilePath);
                var dir = new DirectoryInfo(Path.GetDirectoryName(file));
                return SessionManager.PathEquals(Path.GetFileName(file), "session.json")
                       && SessionManager.PathEquals(dir.Parent?.FullName, _manager.SessionRoot)
                       && dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) == 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return false; // unknown ownership is never authorization for recursive removal
            }
        }

        private async System.Threading.Tasks.Task DeleteWithConfirmation(SessionInfo session)
        {
            // a conversion or a render owns the (incomplete) entry it is writing into: canceling is
            // what removes the row, so there is nothing to confirm and nothing finished to lose.
            var conversion = session.ActiveGifConversion;
            if (conversion != null)
            {
                conversion.Cancel();
                return;
            }

            var render = session.ActiveRender;
            if (render != null)
            {
                render.Cancel();
                return;
            }

            if (session.OpenEditor != null)
            {
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information,
                    Prisc.Localization.Loc.T("SettingsExtra_7a13e7b5155b"));
                return;
            }

            var noun = DescribeEntry(session);

            // the one file the entry owns that deleting its session directory would leave behind
            // (a recording saved to the user's output folder, a GIF, a render). Null when the entry
            // keeps everything with itself, which is the only case with nothing to choose between.
            var external = GetExternalContentPath(session, out var userFile);

            // a render over a file that was already there (the user's own clip) points the entry at
            // the user's file: removing the entry is all there is to offer
            if (external == null && userFile != null)
            {
                if (await NiceDialog.ShowDialogAsync(this, NiceDialogIcon.Warning,
                        Prisc.Localization.Loc.T("SettingsExtra_001fd23e5727", DescribeExternalFile(session, userFile), userFile),
                        Prisc.Localization.Loc.T("SettingsExtra_7d5d87bf96d0", noun), Prisc.Localization.Loc.T("SettingsExtra_f9545056a57f"), Prisc.Localization.Loc.T("SettingsExtra_a2892bb0e98b")))
                {
                    _manager.DeleteSession(session);
                }

                return;
            }

            if (external == null)
            {
                // a project's mp4 carries one stream per track and lives in the session directory
                // beside the composition that gives it meaning — the two are one thing, and there
                // is no version of deleting the entry that keeps the video.
                string content;
                if (session.IsVideoProject)
                    content = Prisc.Localization.Loc.T("SettingsExtra_9e092ba7ff0f")
                              + Prisc.Localization.Loc.T("SettingsExtra_8edfbb916ee8");
                else if (session.IsProject)
                    content = Prisc.Localization.Loc.T("SettingsExtra_8a9e282c0ae0");
                else
                    content = Prisc.Localization.Loc.T("SettingsExtra_6791841740d7", noun);

                // a file the editor saved (or rendered) the entry to is the user's, not the entry's:
                // deleting the entry leaves it alone, which the "stored with the entry" above hides
                var saved = GetSavedFilePath(session);
                if (saved != null)
                    content += Prisc.Localization.Loc.T("SettingsExtra_abd5ed56a0ec", session.IsProject ? Prisc.Localization.Loc.T("SettingsExtra_1a206a20daf9") : Prisc.Localization.Loc.T("SettingsExtra_232dcf521cce"), saved);

                if (await NiceDialog.ShowDialogAsync(this, NiceDialogIcon.Warning, content,
                        Prisc.Localization.Loc.T("SettingsExtra_5fd1ec85c8fb", noun), Prisc.Localization.Loc.T("SettingsExtra_5b64e0a7dc58"), Prisc.Localization.Loc.T("SettingsExtra_a2892bb0e98b")))
                {
                    _manager.DeleteSession(session);
                }

                return;
            }

            var fileNoun = DescribeExternalFile(session, external);
            var choice = await NiceDialog.ShowThreeWayPromptAsync(this, NiceDialogIcon.Warning,
                Prisc.Localization.Loc.T("SettingsExtra_a5c79a275a4e", fileNoun, external),
                Prisc.Localization.Loc.T("SettingsExtra_5fd1ec85c8fb", noun),
                Prisc.Localization.Loc.T("SettingsExtra_f9545056a57f"), Prisc.Localization.Loc.T("SettingsExtra_914ea78ecbb5"));

            if (choice == MessageDialogChoice.Cancel)
                return;

            if (choice == MessageDialogChoice.Alternate)
                await TryDeleteExternalFileAsync(external);

            _manager.DeleteSession(session);
        }

        /// <summary>What the confirmation calls this entry: the same word the Recent list has
        /// taught the user for it, lowercased to sit inside a sentence.</summary>
        private static string DescribeEntry(SessionInfo session)
        {
            if (session.IsVideoProject)
                return Prisc.Localization.Loc.T("SettingsExtra_8a4ba0ffddef");

            // a composition capture: a project too, but one the user thinks of as their recording.
            if (session.IsProject)
                return Prisc.Localization.Loc.T("SettingsExtra_6bfc36e15cd4");

            if (!String.IsNullOrEmpty(session.SourceVideoPath))
                return "GIF";

            if (!String.IsNullOrEmpty(session.EditSourceVideoPath))
                return Prisc.Localization.Loc.T("SettingsExtra_08c60c4c5f8a");

            if (session.IsVideo)
                return Prisc.Localization.Loc.T("SettingsExtra_f668af194d99");

            return session.ContentKind?.ToLowerInvariant() switch
            {
                "image" => Prisc.Localization.Loc.T("SettingsExtra_a9b8f18294af"),
                "text" => Prisc.Localization.Loc.T("SettingsExtra_147cf267464f"),
                "file" => Prisc.Localization.Loc.T("SettingsExtra_6a929ef31f31"),
                _ => Prisc.Localization.Loc.T("SettingsExtra_19a4af377760"), // a screenshot or a scrolling capture
            };
        }

        /// <summary>
        /// The file this entry owns that does <i>not</i> live in its session directory, and so
        /// would survive the session being deleted. Null when there is none — a project (whose
        /// media is inseparable from it), a capture, an upload — and null when the file has since
        /// gone missing, because then there is nothing left to offer to delete. Only a file Prisc
        /// itself made counts: one that is the user's (<see cref="SaveDestinations.IsUserFile"/>:
        /// a render over a file already there, or a file a session was opened from) is returned
        /// in <paramref name="userFile"/> instead, never offered for deletion.
        /// </summary>
        private string GetExternalContentPath(SessionInfo session, out string userFile)
        {
            userFile = null;
            if (session.IsProject)
                return null;

            // the recording/GIF/render first, then the image: a video entry's PreviewImgPath is
            // only its poster frame, which lives in the session directory either way.
            var candidates = new[] { session.VideoPath, session.PreviewImgPath };
            for (var i = 0; i < candidates.Length; i++)
            {
                var path = candidates[i];
                if (String.IsNullOrEmpty(path) || session.IsInsideSessionDirectory(path))
                    continue;

                try
                {
                    if (!File.Exists(path))
                        continue;

                    var replaced = i == 0 && session.VideoReplacedUserFile;
                    var opened = _manager.Sessions.ToArray().Select(s => s.InitialFilePath);
                    if (SaveDestinations.IsUserFile(path, replaced, opened))
                    {
                        userFile ??= path;
                        continue;
                    }

                    return path;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // an unreachable path is one this dialog cannot promise to delete either.
                }
            }

            return null;
        }

        /// <summary>The file the editor last saved or rendered this entry to
        /// (<see cref="SessionInfo.SaveDestination"/>) when it is still there outside the entry.
        /// Deleting the entry never deletes it.</summary>
        private static string GetSavedFilePath(SessionInfo session)
        {
            var path = session.SaveDestination;
            if (String.IsNullOrEmpty(path) || session.IsInsideSessionDirectory(path))
                return null;

            try
            {
                return File.Exists(path) ? path : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>What the confirmation calls the file kept outside the entry.</summary>
        private static string DescribeExternalFile(SessionInfo session, string path)
        {
            if (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                return Prisc.Localization.Loc.T("SettingsExtra_169134224445");

            if (path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
                return Prisc.Localization.Loc.T("SettingsExtra_37693600bebc");

            return session.IsVideo ? Prisc.Localization.Loc.T("SettingsExtra_e096afaab619") : Prisc.Localization.Loc.T("SettingsExtra_f0dee9ca9e74");
        }

        /// <summary>Deletes the kept-outside file the user asked to go with the entry. A failure
        /// is reported and then let go: the entry itself is still removed, which is the part of
        /// the request that can be honoured.</summary>
        private async System.Threading.Tasks.Task TryDeleteExternalFileAsync(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Delete session file failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.delete-file");
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error,
                    Prisc.Localization.Loc.T("SettingsExtra_09a3766e4a79", path, ex.Message), Prisc.Localization.Loc.T("SettingsExtra_cb7978249956"));
            }
        }

        private void ViewDoubleClick(object sender, TappedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null || !session.IsIdle || SessionList.SelectedItems.Count != 1
                || !ReferenceEquals(SessionList.SelectedItem, session)
                || (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0)
                return;

            DefaultAction(session);
        }

        /// <summary>What double-click and Enter do to a row: open it in the editor that owns it —
        /// the video editor for a recording, the image editor for a capture. A video with no editor
        /// behind it (a GIF, a single-track capture, or any recording on a platform the video editor
        /// does not ship on) plays instead, which is what those rows have always done.</summary>
        private void DefaultAction(SessionInfo session)
        {
            if (session.CanEditVideo)
                Prisc.UI.VideoEditor.VideoEditorWindow.ShowSession(session);
            else if (session.IsVideo)
                PlayVideo(session);
            else if (!session.IsUploadOnly)
                _manager.OpenSession(session);
        }

        private void PlayItemClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session != null)
                PlayVideo(session);
        }

        private static void PlayVideo(SessionInfo session)
        {
            if (session == null || String.IsNullOrEmpty(session.VideoPath) || !File.Exists(session.VideoPath))
                return;

            try
            {
                // hand the file to the OS default player.
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(session.VideoPath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Play video failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.play-video");
            }
        }

        private void ShowInFolderClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null)
                return;

            var target = !String.IsNullOrEmpty(session.VideoPath) ? session.VideoPath : session.PreviewImgPath;
            Helpers.ShellHelper.RevealFileInFolder(target);
        }

        private async void SessionListKeyDown(object sender, KeyEventArgs e)
        {
            // A focused row button/link still owns its native Enter/Space activation. In
            // particular, Enter on an upload or trash button must not open the parent capture.
            var source = e.Source as Visual;
            if (e.Handled || renamePopup.IsOpen || sender is not ListBox list
                || source?.FindAncestorOfType<TextBox>(true) != null)
                return;

            var actionModifier = e.KeyModifiers == KeyModifiers.Control
                || OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta;
            // The clickable upload URL has an existing "copy link" action. When that link
            // has focus, Ctrl+C copies the link, never the surrounding capture.
            if (actionModifier && AcceleratedButton.MatchesAccelerator(e, Key.C)
                && source?.FindAncestorOfType<HyperlinkButton>(true)?.DataContext is UploadRecord record)
            {
                e.Handled = true;
                await CopyUrlAsync(record);
                return;
            }

            if (source?.FindAncestorOfType<Button>(true) != null
                || source?.FindAncestorOfType<MenuItem>(true) != null)
                return;

            if (actionModifier && AcceleratedButton.MatchesAccelerator(e, Key.A))
            {
                e.Handled = true;
                using (list.Selection.BatchUpdate())
                {
                    for (int i = 0; i < _visible.Length; i++)
                        list.Selection.Select(i);
                }
                return;
            }

            if (list.SelectedItem is not SessionInfo session)
                return;

            if (actionModifier && AcceleratedButton.MatchesAccelerator(e, Key.C))
            {
                e.Handled = true;
                if (list.SelectedItems.Count == 1)
                    await CopyEntryAsync(session); // one image/video, same as the row's Copy button
                return;
            }

            if (e.KeyModifiers != KeyModifiers.None)
                return;

            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (SessionList.SelectedItems.Count != 1 || !session.IsIdle)
                    return; // ambiguous selection or still being written — there is nothing to open yet

                DefaultAction(session);
            }
            else if (e.Key == Key.Delete)
            {
                e.Handled = true;
                await DeleteSelectionOrEntry(null);
            }
        }

        private async void CreateGifClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null || !session.IsIdle || !session.CanCreateGif)
                return; // a rendering edit is still being written — there is no usable mp4 yet

            try
            {
                // a recording converts once — asking again just walks the user to the entry it made.
                var existing = GifConversionManager.FindExisting(session);
                if (existing != null)
                {
                    FocusSession(existing);
                    return;
                }

                var created = await GifConversionManager.StartConversionAsync(session);
                if (created != null)
                    FocusSession(created);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Create gif failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.create-gif");
            }
        }

        private async void RenderVideoClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null || !session.IsIdle || !session.ShowRender)
                return;

            try
            {
                // a render already running for this project owns its output entry; StartRender
                // hands that same entry back, so either way this walks the user to the row.
                var created = await VideoRenderManager.StartRenderFromSessionAsync(session);
                if (created != null)
                    FocusSession(created);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Render video failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.render-video");
            }
        }

        private void EditVideoClicked(object sender, RoutedEventArgs e)
        {
            var session = GetSessionFromEvent(sender);
            if (session == null || !session.CanEditVideo)
                return;

            Prisc.UI.VideoEditor.VideoEditorWindow.ShowSession(session);
        }

        private void CancelGifClicked(object sender, RoutedEventArgs e)
        {
            ((sender as Control)?.DataContext as GifConversion)?.Cancel();
        }

        private void CancelRenderClicked(object sender, RoutedEventArgs e)
        {
            ((sender as Control)?.DataContext as VideoRender)?.Cancel();
        }

        private void CancelUploadClicked(object sender, RoutedEventArgs e)
        {
            ((sender as Control)?.DataContext as ActiveUpload)?.Cancel();
        }

        private async void CopyUrlClicked(object sender, RoutedEventArgs e) =>
            await CopyUrlAsync((sender as Control)?.DataContext as UploadRecord);

        private async System.Threading.Tasks.Task CopyUrlAsync(UploadRecord record)
        {
            if (record == null || String.IsNullOrEmpty(record.Url))
                return;

            try
            {
                var window = TopLevel.GetTopLevel(this) as Window;
                var allowed = WindowNativeExtensions.ClipboardGesture(window, _clipboardBackend.IsForeground);
                if (allowed() && await _clipboardBackend.WriteText(window, record.Url, allowed))
                    Toast.Show(window, Prisc.Localization.Loc.T("SettingsExtra_ec6ecbd92bdb"));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Copy upload link failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.copy-link");
            }
        }

        private void OpenUrlClicked(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not UploadRecord record || String.IsNullOrEmpty(record.Url))
                return;

            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(record.Url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Open upload link failed: " + ex);
                SentryConfig.CaptureHandled(ex, "recents.open-link");
            }
        }

        private async void DeleteUploadClicked(object sender, RoutedEventArgs e)
        {
            if ((sender as Control)?.DataContext is not UploadRecord record)
                return;

            if (!await NiceDialog.ShowYesNoPromptAsync(this, NiceDialogIcon.Warning,
                    Prisc.Localization.Loc.T("SettingsExtra_2fe0fb69e224")))
                return;

            try
            {
                await UploadManager.DeleteUploadAsync(record);
            }
            catch (Exception ex)
            {
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, ex.Message, Prisc.Localization.Loc.T("SettingsExtra_cb7978249956"));
                SentryConfig.CaptureHandled(ex, "recents.delete");
                return;
            }

            // drop the record from its owning session (records are always session-owned now).
            var session = (sender as Control)?.GetLogicalAncestors()
                                              .OfType<Control>()
                                              .Select(c => c.DataContext)
                                              .OfType<SessionInfo>()
                                              .FirstOrDefault();

            if (session == null)
                return;

            session.Uploads = (session.Uploads ?? Array.Empty<UploadRecord>())
                              .Where(u => !ReferenceEquals(u, record))
                              .ToArray();

            if (record.Url == session.UploadUrl)
            {
                session.UploadUrl = null;
                session.UploadFileKey = null;
            }
        }
    }

    /// <summary>Formats a (UTC) DateTime in local time using AppStyles.UiDateTimePattern.</summary>
    public sealed class UiDateTimeConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            // legacy synthesized records carry no upload date — hide it rather than show the epoch.
            if (value is DateTime time && time != default)
                return RecentSessionsPage.ToLocalTime(time).ToString(AppStyles.UiDateTimePattern, culture);

            return null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
