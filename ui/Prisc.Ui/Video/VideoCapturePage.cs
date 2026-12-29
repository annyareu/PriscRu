using System;
using System.Globalization;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using Prisc.Config;
using Prisc.PlatformUtil;
using Prisc.Ipc;
using Prisc.UI.Helpers;
using Prisc.VideoSDK;
using Prisc.VideoSDK.Playback;

namespace Prisc.UI
{
    /// <summary>
    /// Orchestrates a screen-recording session (DESIGN §4.2): hosts the <see cref="RecorderDriver"/>
    /// process, shows the click-through <see cref="BorderWindow"/> and the
    /// <see cref="RecordingFloatingButtons"/>, and creates the recents session when the recording
    /// finishes (§4.5). Window-less <see cref="IPage"/> like <see cref="ScreenCapturePage"/>;
    /// single-instance via <see cref="ActiveInstance"/> (UI thread only). Every async void entry
    /// point wraps its awaits in try/catch routing to the CriticalError path — an unhandled
    /// exception in async void kills the process.
    /// </summary>
    internal sealed class VideoCapturePage : IVideoCapturePage
    {
        /// <summary>The currently open recording session, if any. UI thread only.</summary>
        internal static VideoCapturePage ActiveInstance { get; private set; }

        public bool IsRecording { get; private set; }

        /// <summary>True while the recording is rolling but paused (no frames written).</summary>
        public bool IsPaused { get; private set; }

        public event EventHandler Closed;

        // set once prisc_recorder has emitted "initialized" — Start/Toggle are no-ops before that
        // (the WAIT state, §4.2/F6): an ungated "start" pre-initialized combined with a slow
        // first-run OBS init would time out inside an async void.
        private bool _initialized;
        private bool _initializing;
        private bool _starting;
        private bool _finishing;
        private bool _pausing;
        private bool _closing;
        private bool _resolutionNoticeOpen;
        private bool _normalizingResolutionCaps;
        private bool _closedRaised;

        // a configure is in flight (only one at a time), and a settings change that arrived while
        // it — or the initial spawn — was running, coalesced into one follow-up configure (§4.2).
        private bool _configuring;
        private bool _configurePending;

        // whether the recorder currently running was built WITH a webcam source. Compared against
        // what a configure asks for so a rejected configure is only blamed on (and only reverts)
        // the camera when the camera is the thing that changed.
        private bool _appliedWebcam;

        // whether the recorder currently running was spawned with --multi-track. The flag picks the
        // libobs output object, so unlike everything in the settings file it cannot be configured
        // into an existing process: a change means a respawn.
        private bool _appliedMultiTrack;

        // ...and which capture API it was spawned with, for the same reason: --capture-method picks
        // the capture source built during bootstrap, so a change means a respawn too.
        private ScreenCaptureMethod _appliedCaptureMethod;

        // the container the recorder currently running was spawned to write, i.e. the extension of
        // _outputFile: --output is a command-line argument like the two above, so a change means a
        // respawn. Always Mp4 for a multi-track recording, whatever the setting says.
        private VideoContainer _appliedContainer;

        private RecorderDriver _recorder;
        // shutdown of a capturer being replaced (failed configure) — awaited before the
        // replacement spawns (both write into the same session directory).
        private Task _pendingShutdown;
        private BorderWindow _border;
        private RecordingFrameEditor _frameEditor;
        private ScreenRect _appliedRegion, _originalRegion;
        // Only a preset explicitly chosen here follows orientation. Never swap custom caps.
        private (int Long, int Short)? _chosenOutputLimit;
        private bool _settingLimit;
        private double _originalRadius;
        private RecordingFloatingButtons _toolbar;
        private SettingsRecording _settings;
        private ScreenRect _region;
        // corner radius of _region, in _region's own space (0 = square): what the capturer
        // measured on the picked window. Nothing here rounds anything — the recorder captures the
        // raw region — it travels to the session so the video editor can seed the screen track's
        // rounded-rect mask from it, exactly as the image editor seeds its image graphic.
        private double _cornerRadius;
        private string _binaryPath;
        private string _sessionDir;
        // the file the recorder writes into the session directory: video.mp4, or video.mkv for an
        // Instant recording the user asked for as MKV (see SetOutputFile).
        private string _outputFile;
        private string _settingsPath;
        // where the finished video actually ended up (§4.5 / issue #50): the user's output folder
        // once MoveToOutputFolderAsync has run, and _outputFile while recording or if the move failed.
        private string _savedPath;
        private TimeSpan _lastStatusElapsed;

        public async void Open(ScreenRect region, double cornerRadius, string sessionDir)
        {
            try
            {
                Dispatcher.UIThread.VerifyAccess();

                if (ActiveInstance != null)
                {
                    // a recording session is already active — ignore this request (§4.2). The
                    // freshly-captured dir would otherwise leak: nothing will ever use it.
                    Debug.WriteLine("A recording session is already active; ignoring new video capture.");
                    DeleteDirectory(sessionDir);
                    RaiseClosed();
                    return;
                }

                ActiveInstance = this;
                _originalRegion = _region = region;
                _originalRadius = _cornerRadius = cornerRadius;
                _settings = SettingsRoot.Current.Recording;
                _sessionDir = sessionDir;
                NormalizeResolutionCaps();
                // provisional: InitializeCapturerAsync settles the container from the settings it
                // spawns with, but the crash/cancel paths read these before then.
                SetOutputFile(VideoContainer.Mp4);
                _settingsPath = Path.Combine(sessionDir, RecorderArguments.SettingsFileName);

                // normalize the configured output folder up-front (creating it, or falling back to
                // Videos when it has gone away) and write it back, so the settings page the OPTIONS
                // button opens always names the folder this recording will actually be saved to.
                var outputDir = RecordingOutputPath.ResolveDirectory(_settings);
                if (outputDir != null)
                    _settings.OutputDirectory = outputDir;

                var binary = Prisc.Ipc.HelperLocator.Find(HelperNames.Recorder);
                if (binary == null)
                {
                    await NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Error,
                        Prisc.Localization.Loc.T("SettingsExtra_3317c57a2ea1", Prisc.Interop.NativeProbe.ExeName(HelperNames.Recorder), Prisc.Interop.EnvVars.HelpersDir),
                        Prisc.Localization.Loc.T("SettingsExtra_23c5ef553699"));
                    DeleteDirectory(_sessionDir);
                    Close();
                    return;
                }

                Debug.WriteLine("Resolved recording binary: " + binary);
                _binaryPath = binary;

                _border = new BorderWindow(region);
                _border.SetOverlayText(Prisc.Localization.Loc.T("SettingsExtra_a503e8eb0e2e"));
                _border.Show();

                _toolbar = new RecordingFloatingButtons();
                _toolbar.StartClicked += (s, e) => StartRecording();
                _toolbar.PauseToggleClicked += (s, e) => TogglePauseRecording();
                _toolbar.FinishClicked += (s, action) => FinishRecording(action);
                _toolbar.CancelClicked += (s, e) => Cancel();
                _toolbar.SettingsClicked += (s, e) => PageManager.Current.GetSettingsPage().Open(SettingsPageTab.SettingsRecording);
                // the tray item's and hotkey's entry point: opens the drawing toolbar, or points at the open one
                _toolbar.DrawClicked += (s, e) => DrawOnScreen.DrawOnScreenSession.Toggle();
                // In Studio, pre-start toggles change the track layout via PropertyChanged.
                // Once rolling, these events still mute/unmute each source included at start.
                // Instant keeps its live mutes throughout.
                _toolbar.MicToggled += (s, enabled) => OnAudioToggled(RecorderAudioKind.Microphone, enabled);
                _toolbar.SpeakerToggled += (s, enabled) => OnAudioToggled(RecorderAudioKind.Speaker, enabled);
                _toolbar.WebcamToggled += (s, enabled) => OnWebcamToggled(enabled);
                try
                {
                    _frameEditor = new RecordingFrameEditor(_border, region, CommitRegion);
                    _frameEditor.Show();
                }
                catch (Exception ex)
                {
                    // A desktop backend without interactive overlays can still record the
                    // original region through its ordinary non-interactive border.
                    Debug.WriteLine("Could not display pre-start recording handles: " + ex);
                    RetireFrameEditor();
                }
                _toolbar.SelectFrameRatio = ratio => !_closing && !_starting && !IsRecording
                    && _frameEditor?.SelectRatio(ratio) == true;
                _toolbar.SelectOutputLimit = SelectOutputLimit;
                _toolbar.GetOutputLimit = () => (_settings.MaxResolutionWidth, _settings.MaxResolutionHeight);
                _toolbar.SetFrameSize(region.Width, region.Height);
                _toolbar.SetWaiting(true);
                _toolbar.ShowNear(region);

                // subscribed before the first spawn so a change made during WAIT is not lost.
                _settings.PropertyChanged += OnRecordingSettingChanged;

                await InitializeCapturerAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to open recording session: " + ex);
                SentryConfig.CaptureHandled(ex, "video.open");
                if (!_closing)
                    OnCriticalError(this, ex.Message);
            }
        }

        /// <summary>
        /// Spawns prisc_recorder with the current recording settings and waits for it to report
        /// ready. Also the recovery path after a failed <c>configure</c>: the settings file is
        /// rewritten here, so the replacement process starts from exactly the values the running
        /// one refused to take.
        /// </summary>
        private async Task InitializeCapturerAsync()
        {
            _initializing = true;
            _initialized = false;
            SetPrimaryState(waiting: true, Prisc.Localization.Loc.T("SettingsExtra_a503e8eb0e2e"));
            // a respawned capturer with audio removed never emits levels again — clear the
            // stale meters rather than freezing the last values through the WAIT phase.
            _toolbar?.SetAudioLevels(null, null);

            try
            {
                // the replaced process holds video.mp4 open until it exits; spawning its
                // successor first would race it for the file.
                await AwaitPendingShutdownAsync();

                // Cancel/quit during that wait has already deleted the session directory and
                // disposed nothing (there is no process yet) — do not spawn one into it.
                if (_closing)
                    return;

                // the recorder reads the file while parsing its command line, so it has to exist
                // before the spawn. Written here rather than in Open so a change made during a
                // respawn is picked up by the process it starts (hence the flag reset).
                _configurePending = false;
                RecorderArguments.WriteSettingsFile(_settingsPath, _settings);
                // the file just written is what this process is about to be built from.
                _appliedWebcam = IsWebcamCaptured();
                // …and so is the track layout, which is a command-line argument (the output object
                // is built once), hence remembered here rather than reconfigured later.
                _appliedMultiTrack = RecorderArguments.UsesMultiTrack(_settings);
                _appliedCaptureMethod = WantedCaptureMethod();

                SetOutputFile(WantedContainer());

                _recorder = new RecorderDriver();
                _recorder.CriticalError += OnCriticalError;
                _recorder.StatusReceived += OnStatusReceived;
                _recorder.LevelsReceived += OnLevelsReceived;

                await _recorder.InitializeAsync(BuildSpawnArguments(), _binaryPath);
            }
            finally
            {
                _initializing = false;
            }

            if (_closing)
                return;

            _initialized = true;
            // the button says Start; the border has room for the instruction that goes with it.
            SetPrimaryState(waiting: false, Prisc.Localization.UiCorrectionText.T("RecordingFrame_PressStart"));

            // Instant carries configured sources regardless of their live mutes.
            // Studio already excluded disabled devices when it wrote its settings file.
            ApplyCaptureMutes();

            // a change that landed while the pipeline was being built missed the file write above.
            if (_configurePending)
                ApplySettingsChange();
        }

        /// <summary>Starts the recording. No-op unless initialized and not already recording
        /// (the WAIT gate, §4.2/F6).</summary>
        public async void StartRecording()
        {
            // Return before entering the try/finally that owns _starting: a second hotkey
            // during an in-flight Start must not clear the first call's reentrancy gate.
            if (IsRecording || _starting || _initializing || _closing || !_initialized)
                return;
            // Starting while configure still owns the recorder can apply the preceding output
            // cap rather than the visible setting. Wait for the settled configuration in both
            // modes (Studio additionally fixes its audio stream layout here).
            if (_configuring || _configurePending || _resolutionNoticeOpen
                || _frameEditor?.IsDragging == true || !HasMatchingRecorderRegion)
                return;

            NormalizeResolutionCaps();
            var resolutionProblem = RecordingResolutionGuard.Check(_region.Width, _region.Height,
                RecordingResolutionGuard.NormalizeCap(_settings.MaxResolutionWidth),
                RecordingResolutionGuard.NormalizeCap(_settings.MaxResolutionHeight), OperatingSystem.IsWindows());
            if (resolutionProblem != RecordingResolutionProblem.None)
            {
                _resolutionNoticeOpen = true;
                try
                {
                    var message = Prisc.Localization.Loc.T("Recording_UnsafeOutputResolution", RecordingResolutionGuard.MinimumOutputDimension);
                    await NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Warning, message,
                        Prisc.Localization.Loc.T("Recording_UnsafeResolutionTitle"));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("Failed to show recording resolution warning: " + ex);
                }
                finally { _resolutionNoticeOpen = false; }
                return; // leave WAIT open so the user can correct settings; no file recorded
            }
            _starting = true;
            try
            {
                if (_appliedMultiTrack)
                    _toolbar.SetStarting(true);

                // Instant still carries all its configured sources; reapply the live mutes
                // in case a configure rebuilt them. Studio includes only enabled sources.
                ApplyCaptureMutes();

                // clear the overlay BEFORE writing "start": started_recording means frames are
                // already flowing — text cleared after would be captured in the first frames.
                RetireFrameEditor(requireHidden: true);
                // Closing the old native surface (rather than only clearing XAML properties)
                // prevents its previous badge/PRESS START bitmap leaking into frame zero even
                // when the user explicitly told Windows not to exclude Prisc windows.
                _border.Close();
                _border = null;
                _toolbar.HideFrameControls();
                await _recorder.StartAsync();

                if (_closing)
                    return;

                IsRecording = true;
                try
                {
                    _border = new BorderWindow(_region);
                    _border.Show(); // new passive frame, with all ink outside the actual video
                }
                catch (Exception ex)
                {
                    // Recording is already running. A cosmetic overlay must not tear it down.
                    Debug.WriteLine("Could not display passive recording frame: " + ex);
                    try { _border?.Close(); } catch { }
                    _border = null;
                }
                // StartAsync has published the actual stream metadata before returning. Use that,
                // not current settings, to decide which audio sources still have a live mute.
                _toolbar.SetRecordingState(true,
                    AudioTrackAvailable(RecorderAudioKind.Microphone),
                    AudioTrackAvailable(RecorderAudioKind.Speaker));
                // OnStatusReceived feeds SetElapsed and SetActualFps from here on: the primary's
                // timer and the FPS tile's readout.
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to start recording: " + ex);
                SentryConfig.CaptureHandled(ex, "video.start");
                if (!_closing)
                    OnCriticalError(this, ex.Message);
            }
            finally
            {
                _starting = false;
                if (!_closing)
                    _toolbar?.SetStarting(false);
            }
        }

        /// <summary>Pauses or resumes a rolling recording. Paused time is excluded from the output
        /// (prisc_recorder pauses the encoder, not the pipeline: levels keep flowing, statuses stop).
        /// No-op while a start/finish/another toggle is in flight.</summary>
        public async void TogglePauseRecording()
        {
            try
            {
                if (!IsRecording || _pausing || _finishing || _closing)
                    return;
                _pausing = true;

                if (IsPaused)
                {
                    await _recorder.ResumeAsync();
                    IsPaused = false;
                }
                else
                {
                    await _recorder.PauseAsync();
                    IsPaused = true;
                }

                _toolbar?.SetPausedState(IsPaused);
                _border?.SetPausedIndicator(IsPaused);
            }
            catch (Exception ex)
            {
                // an unacked pause means a wedged or dead child, exactly like a failed start.
                Debug.WriteLine("Failed to pause/resume recording: " + ex);
                SentryConfig.CaptureHandled(ex, "video.pause");
                if (!_closing)
                    OnCriticalError(this, ex.Message);
            }
            finally
            {
                _pausing = false;
            }
        }

        /// <summary>Stops the recording, creates the recents session (§4.5) and closes.
        /// A toolbar destination is explicit; a hotkey call with no destination uses preferences.</summary>
        public async void FinishRecording(RecordingFinishAction? requestedAction = null)
        {
            try
            {
                if (!IsRecording || _finishing || _closing)
                    return;
                _finishing = true;

                HideWindows();

                if (!await _recorder.StopAsync())
                    return; // CriticalError has already been raised; its handler owns cleanup

                if (_closing)
                    return;
                _closing = true;

                // the capturer process holds the mp4 open until it exits, so it has to be gone
                // before the file can be moved out of the session directory.
                await ShutdownCapturersAsync();

                var moveError = await MoveToOutputFolderAsync();

                var session = CreateSession();

                // A toolbar click explicitly picks what to open, with the original session
                // intact and no flattened export. The hotkey still honors existing settings:
                // Auto Render and OpenWhenFinished, including the historic webcam/input override.
                var finishSettings = SettingsRoot.Current.Recording;
                var canEdit = session?.CanEditVideo == true;
                var hasUncompositedSources = session != null &&
                    (session.HasWebcamTrack || !String.IsNullOrEmpty(session.InputCapturePath));

                if (RecordingFinishRules.ShouldAutoRender(finishSettings.RenderWhenFinished, requestedAction, canEdit))
                    _ = Services.VideoRenderManager.StartAutoRenderAsync(session);

                var finishAction = RecordingFinishRules.Resolve(finishSettings.OpenWhenFinished,
                    requestedAction, canEdit, hasUncompositedSources);

                switch (finishAction)
                {
                    case RecordingFinishAction.VideoEditor:
                        VideoEditor.VideoEditorWindow.ShowSession(session);
                        break;
                    case RecordingFinishAction.RecentsPage:
                        PageManager.Current.GetSettingsPage().Open(SettingsPageTab.RecentSessions);
                        break;
                    case RecordingFinishAction.OutputFolder:
                        // reveals the saved file in its folder — the same affordance as the
                        // "Show in folder" item in Recents (WPF: OpenFinishedInExplorer).
                        ShellHelper.RevealFileInFolder(_savedPath);
                        break;
                }

                // this is a tray app with no MainWindow, so with nothing open there is simply
                // nowhere to host the toast. That is deliberate now: opening a page the user did
                // not ask for just to carry a toast would override the setting — revealing the
                // folder is its own confirmation, and "None" means none.
                var host = Toast.GetActiveOrMainWindow();
                if (host != null)
                    Toast.Show(host, Prisc.Localization.Loc.T(
                        requestedAction == RecordingFinishAction.VideoEditor && !canEdit
                            ? "RecordingFinish_EditorUnavailable" : "SettingsExtra_ad320f7379d4"));

                // reported after the session exists and the toast has shown: the recording itself
                // is safe either way, this only says it is not in the folder the user picked.
                if (moveError != null)
                {
                    await NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Warning,
                        Prisc.Localization.Loc.T("SettingsExtra_33209cbd274f", _savedPath, Environment.NewLine) +
                        $"{Prisc.Localization.Loc.T("SettingsExtra_d3090e91a3b9")}:{Environment.NewLine}{moveError.Message}",
                        Prisc.Localization.Loc.T("SettingsExtra_3ad9871bfe7d"));
                }

                Close();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to finish recording: " + ex);
                SentryConfig.CaptureHandled(ex, "video.finish");
                if (!_closing)
                    OnCriticalError(this, ex.Message);
            }
        }

        /// <summary>Aborts the session: stops any active recording, deletes the session
        /// directory and closes.</summary>
        public async void Cancel()
        {
            try
            {
                // Once a save has begun, a queued discard click must not delete its source.
                if (_closing || _finishing)
                    return;
                _closing = true; // also suppresses CriticalError from the stop below

                HideWindows();

                if (IsRecording)
                {
                    try
                    {
                        await _recorder.StopAsync();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("Error stopping recording during cancel: " + ex.Message);
                        SentryConfig.CaptureHandled(ex, "video.cancel-stop");
                    }
                }

                // pre-start: writes "quit" → cancel-before-start, exit 0 (§1.2). Awaited so the
                // directory delete below cannot race the process's open file handles, without
                // ever blocking the UI thread (the old sync Dispose froze the app for up to 5 s
                // when canceling during WAIT).
                await ShutdownCapturersAsync();

                DeleteDirectory(_sessionDir);
                Close();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error canceling recording session: " + ex);
                SentryConfig.CaptureHandled(ex, "video.cancel");
                Close();
            }
        }

        /// <summary>Hotkey entry point (Start/Stop Recording): finish if recording, start if the
        /// button would be actionable, ignore during WAIT (§4.2/F6 — WPF parity).</summary>
        public void Toggle()
        {
            try
            {
                if (IsRecording)
                    FinishRecording();
                else if (_initialized)
                    StartRecording();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error toggling recording: " + ex);
                SentryConfig.CaptureHandled(ex, "video.toggle");
            }
        }

        /// <summary>
        /// App-exit path: without this, exiting Prisc during an active recording lets prisc_recorder
        /// flush a valid video.mp4 (stdin EOF == quit, §1.2) but no session.json is ever written,
        /// so the recording is invisible in Recents and the dir leaks forever. Stops the recording
        /// (bounded by the capturer's stop timeout), registers the session — keeping a partial
        /// video if the stop failed — and never shows UI (the app is exiting).
        /// </summary>
        internal async Task ShutdownAsync()
        {
            if (_closing)
                return;
            _closing = true; // suppresses OnCriticalError dialogs; cleanup is handled inline

            HideWindows();

            try
            {
                bool stoppedCleanly = false;
                if (IsRecording)
                {
                    try
                    {
                        stoppedCleanly = await _recorder.StopAsync();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("Error stopping recording during app exit: " + ex.Message);
                        SentryConfig.CaptureHandled(ex, "video.exit-stop");
                    }
                }

                await ShutdownCapturersAsync();

                if (IsRecording && (stoppedCleanly || HasPartialVideo()))
                {
                    await MoveToOutputFolderAsync();
                    CreateSession();
                }
                else
                {
                    DeleteDirectory(_sessionDir); // WAIT state: nothing was recorded
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error shutting down recording session: " + ex);
                SentryConfig.CaptureHandled(ex, "video.shutdown");
            }

            Close();
        }

        public void Close()
        {
            _closing = true;

            if (ReferenceEquals(ActiveInstance, this))
                ActiveInstance = null;

            if (_settings != null)
                _settings.PropertyChanged -= OnRecordingSettingChanged;

            RetireFrameEditor();
            try { _border?.Close(); }
            catch { }
            try { _toolbar?.Close(); }
            catch { }
            _border = null;
            _toolbar = null;

            RaiseClosed();
        }

        /// <summary>
        /// A recording setting changed while this session is open (from the settings page the
        /// OPTIONS button opens, or from the toolbar's own toggles). Mutes are applied live;
        /// anything the recorder reads from its settings file is pushed to the waiting process
        /// with a <c>configure</c>.
        /// </summary>
        private void OnRecordingSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            // A normalization just records an effective cap already used by the writer; no
            // configure is needed for those assignments. Once frames flow, changes are for next time.
            if (_closing || IsRecording || _starting || _normalizingResolutionCaps || _settingLimit)
                return;

            if (e.PropertyName is nameof(SettingsRecording.MaxResolutionWidth) or nameof(SettingsRecording.MaxResolutionHeight))
                _chosenOutputLimit = null; // manual settings edit is authoritative, even if it matches a preset

            if (e.PropertyName is nameof(SettingsRecording.CaptureMicrophone) or nameof(SettingsRecording.CaptureSpeaker))
            {
                // Instant toggles remain live mutes. Studio toggles during WAIT change the actual
                // source list and encoder layout, not merely the mute state. Both modes also
                // use the configure path (the requested mode itself may require a respawn).
                ApplyCaptureMutes();
            }

            if (!ReachesRecorder(e.PropertyName))
                return;

            ApplySettingsChange();
        }

        /// <summary>
        /// True when changing <paramref name="propertyName"/> changes the settings file the
        /// recorder reads. Deliberately a deny-list of the settings that never reach it: a setting
        /// added to <see cref="RecorderArguments.WriteSettingsFile"/> without touching this method costs
        /// at worst a needless configure, never a recording made with the value the user just
        /// changed away from — so a null or empty name ("everything changed") counts too.
        /// </summary>
        private static bool ReachesRecorder(string propertyName) => propertyName switch
        {
            // post-recording UI behavior; the capturer never sees it.
            nameof(SettingsRecording.OpenWhenFinished) => false,
            nameof(SettingsRecording.ShowFinishFolderButton) => false,
            nameof(SettingsRecording.ShowFinishEditorButton) => false,
            // raised alongside Mode (its dependent), which already configures; a second pass for
            // the same change would only be a needless configure.
            nameof(SettingsRecording.IsEnabled) => false,
            // the capturer always writes video.mp4 into the session dir; these only decide where
            // the finished file is moved to afterwards (issue #50), which happens at stop time.
            nameof(SettingsRecording.OutputDirectory) => false,
            nameof(SettingsRecording.FilenamePattern) => false,
            // read by the GIF conversion tool long after a recording has finished; the recorder has
            // never heard of them.
            nameof(SettingsRecording.GifFormat) => false,
            nameof(SettingsRecording.GifQuality) => false,
            nameof(SettingsRecording.GifMaxWidth) => false,
            nameof(SettingsRecording.GifMaxHeight) => false,
            // spelled out rather than left to the default: both halves of the webcam decision feed
            // the settings file's "webcam_device" key, and the recorder rebuilds its pipeline (source,
            // track-1 encoder, obs_view mix) when it changes — so a change to either must configure.
            nameof(SettingsRecording.CaptureWebcam) => true,
            nameof(SettingsRecording.WebcamDeviceId) => true,
            // not a settings-file key at all — it picks the recorder's --multi-track argument, which
            // ApplySettingsChange turns into a respawn. It also gates "webcam_device", so a flip
            // has to rewrite the settings file as well.
            nameof(SettingsRecording.Mode) => true,
            // likewise a command-line argument (--capture-method) rather than a settings-file key,
            // and likewise turned into a respawn by ApplySettingsChange.
            nameof(SettingsRecording.CaptureMethod) => true,
            // and the extension of --output, which is how the recorder picks the container —
            // respawned the same way.
            nameof(SettingsRecording.Container) => true,
            // Instant uses live mutes; Studio's settings file lists only enabled audio sources.
            // These toggles must reach ApplySettingsChange before recording starts.
            nameof(SettingsRecording.CaptureSpeaker) => true,
            nameof(SettingsRecording.CaptureMicrophone) => true,
            _ => true,
        };

        /// <summary>
        /// Pushes the current settings onto the waiting (initialized but not recording) capturer:
        /// rewrite the settings file, <c>configure</c>, wait for the ack. Replaces the old
        /// tear-down-and-RESTART cycle — the user never sees the process being reconfigured.
        /// A rejected, failed or timed-out configure leaves the recorder in a state we can no
        /// longer reason about, so it is silently replaced with a fresh one instead.
        /// Changes arriving while a configure (or the spawn itself) is in flight are coalesced
        /// into a single follow-up pass.
        /// </summary>
        private async void ApplySettingsChange()
        {
            if (_closing || IsRecording || _starting)
                return;

            if (_configuring || _initializing || !_initialized)
            {
                _configurePending = true;
                _toolbar?.SetWaiting(true);
                return;
            }

            _configuring = true;
            _toolbar?.SetWaiting(true);
            try
            {
                while (!_closing && !IsRecording && !_starting && _initialized && _recorder != null)
                {
                    _configurePending = false;
                    var recorder = _recorder;

                    // the track layout is a command-line argument, so a configure could not change
                    // it — and the recorder refuses a webcam a single-track process cannot carry.
                    // Replace the process instead, which rewrites the settings file anyway.
                    if (RecorderArguments.UsesMultiTrack(_settings) != _appliedMultiTrack
                        || WantedCaptureMethod() != _appliedCaptureMethod
                        || WantedContainer() != _appliedContainer
                        || !HasMatchingRecorderRegion)
                    {
                        await RespawnCapturerAsync();
                        return;
                    }

                    // what this pass is asking the recorder to build, remembered across the await so
                    // a rejection can be blamed on the webcam only when the webcam is what changed.
                    var wantedWebcam = IsWebcamCaptured();

                    RecorderConfigureResult result = null;
                    try
                    {
                        RecorderArguments.WriteSettingsFile(_settingsPath, _settings);
                        result = await recorder.ConfigureAsync(_settingsPath);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("Failed to reconfigure the recording process: " + ex.Message);
                        SentryConfig.CaptureHandled(ex, "video.configure");
                    }

                    // the capturer may have been replaced or shut down while we waited; whoever
                    // did that owns the new one.
                    if (_closing || !ReferenceEquals(_recorder, recorder))
                        return;

                    // Defensive against any recording that starts through a future entry point
                    // while configure is in flight: never respawn and truncate flowing frames.
                    // Both current modes wait for settled settings before Start.
                    if (IsRecording || _starting)
                    {
                        if (result == null || !result.Applied)
                            Debug.WriteLine("Recorder did not apply the new settings, but a recording has since started; leaving it alone.");
                        return;
                    }

                    if (result == null || !result.Applied)
                    {
                        Debug.WriteLine("Recorder did not apply the new settings" +
                            (result == null ? "" : $" (restart_required={result.RestartRequired}): {result.Message}") + "; respawning it.");

                        // A camera the recorder refuses (unplugged, held by another app, or a
                        // platform that has no webcam support at all) would otherwise be retried by
                        // the respawn and fail it too, leaving the session with no recorder. Untick
                        // the box first — that raises PropertyChanged, which the toolbar picks up to
                        // unlight CAM and this method turns into a follow-up pass the respawn below
                        // absorbs (InitializeCapturerAsync rewrites the settings file from scratch).
                        if (wantedWebcam && !_appliedWebcam)
                        {
                            _settings.CaptureWebcam = false;
                            NotifyWebcamRejected(result?.Message);
                        }

                        await RespawnCapturerAsync();
                        return;
                    }

                    _appliedWebcam = wantedWebcam;

                    // Rebuilt Instant sources come back unmuted. In Studio a removed source
                    // might never emit levels again, so clear the stale meters after the ack.
                    if (_appliedMultiTrack)
                        _toolbar?.SetAudioLevels(null, null);
                    ApplyCaptureMutes();

                    // the recorder only ignores keys once recording has started, which is not a
                    // state this method runs in — worth knowing about, not worth acting on.
                    if (result.IgnoredKeys.Count > 0)
                        Debug.WriteLine("Recorder ignored settings: " + String.Join(", ", result.IgnoredKeys));

                    if (!_configurePending)
                        return;
                }
            }
            catch (Exception ex)
            {
                // in practice the respawn above failing: there is no recorder left to record with,
                // so this is the same dead end as any other capturer failure.
                Debug.WriteLine("Failed to apply the new recording settings: " + ex);
                SentryConfig.CaptureHandled(ex, "video.apply-settings");
                if (!_closing)
                    OnCriticalError(this, ex.Message);
            }
            finally
            {
                _configuring = false;

                // a change that arrived while this pass (or the respawn it triggered) was running
                // and could not be serviced by the loop above; posted rather than called so it
                // cannot re-enter through the frame that set the flag.
                if (_configurePending && !_closing)
                    Dispatcher.UIThread.Post(ApplySettingsChange);
                else if (!_closing && _initialized && !_initializing && !IsRecording && !_starting)
                    _toolbar?.SetWaiting(false);
            }
        }

        /// <summary>
        /// Replaces the capturer in place after it failed to accept new settings. The old process
        /// is detached before disposal: its exit must not reach the page's critical-error path,
        /// and its statuses must never drive the replacement's UI.
        /// </summary>
        private async Task RespawnCapturerAsync()
        {
            _initialized = false;

            var recorder = _recorder;
            _recorder = null;
            if (recorder != null)
            {
                recorder.CriticalError -= OnCriticalError;
                recorder.StatusReceived -= OnStatusReceived;
                recorder.LevelsReceived -= OnLevelsReceived;
                _toolbar?.SetAudioLevels(null, null);
                _pendingShutdown = recorder.DisposeAsync();
            }

            await InitializeCapturerAsync();
        }

        /// <summary>True when the current settings will actually produce a webcam track — exactly
        /// the condition <see cref="RecorderArguments.WriteSettingsFile"/> uses to emit a non-empty
        /// <c>webcam_device</c>.</summary>
        private bool IsWebcamCaptured() => RecorderArguments.UsesWebcam(_settings);

        /// <summary>The capture API the current settings ask for — what
        /// <see cref="RecorderArguments.Build"/> would put on the next spawn's command line, compared
        /// against <c>_appliedCaptureMethod</c> to decide whether a configure has to become a
        /// respawn.</summary>
        private ScreenCaptureMethod WantedCaptureMethod()
            => _settings?.CaptureMethod ?? ScreenCaptureMethod.Auto;

        /// <summary>The container the current settings ask for, narrowed to what can actually be
        /// written: a multi-track recording is the hybrid MP4 whatever the setting says (the
        /// recorder rejects an .mkv path with --multi-track). Compared against
        /// <c>_appliedContainer</c> like the method above.</summary>
        private VideoContainer WantedContainer()
        {
            if (_settings == null || RecorderArguments.UsesMultiTrack(_settings))
                return VideoContainer.Mp4;
            return _settings.Container;
        }

        /// <summary>Points <c>_outputFile</c> (and, until a move relocates it, <c>_savedPath</c>)
        /// at the session-directory file the recorder writes for <paramref name="container"/>.
        /// Called before every spawn: the extension is what tells the recorder which container to
        /// write, so it has to match the process about to be started.</summary>
        private void SetOutputFile(VideoContainer container)
        {
            _appliedContainer = container;
            _outputFile = Path.Combine(_sessionDir, "video" + container.ToExtension());
            _savedPath = _outputFile;
        }

        /// <summary>
        /// The CAM button was pressed. The toolbar has already written
        /// <see cref="SettingsRecording.CaptureWebcam"/>, and <see cref="OnRecordingSettingChanged"/>
        /// has already turned that into a <c>configure</c> — a webcam is a pipeline element, not a
        /// mute, so there is nothing to apply live here. This only exists to say so in the log when
        /// the click lands in a phase the recorder can no longer act on (a hotkey starting the
        /// recording between the press and this callback).
        /// </summary>
        private void OnWebcamToggled(bool enabled)
        {
            if (IsRecording || _starting)
                Debug.WriteLine($"Webcam toggled ({enabled}) after the recording started; it applies to the next recording.");
        }

        /// <summary>
        /// Tells the user their camera did not make it into the pipeline, after the toggle has
        /// already been reverted. Prefers a toast, but during the WAIT phase the only visible
        /// windows are usually this session's own toolbar and border — a 50px transparent strip is
        /// no place for a notification — so those are skipped and a notice takes over.
        /// </summary>
        private void NotifyWebcamRejected(string recorderMessage)
        {
            var message = Prisc.Localization.Loc.T("SettingsExtra_0c8a799266f2") +
                (String.IsNullOrEmpty(recorderMessage) ? "" : Environment.NewLine + Environment.NewLine + recorderMessage);

            var host = Toast.GetActiveOrMainWindow();
            if (host != null && !ReferenceEquals(host, _toolbar) && !ReferenceEquals(host, _border))
            {
                Toast.Show(host, Prisc.Localization.Loc.T("SettingsExtra_397edd48df33"));
                Debug.WriteLine(message);
                return;
            }

            _ = NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Warning, message, Prisc.Localization.Loc.T("SettingsExtra_3cec0513e28e"));
        }

        internal bool HasMatchingRecorderRegion => _appliedRegion != null && _region == _appliedRegion;

        // Snapshot synchronously, not after READY: a drag may finish during initialization.
        internal System.Collections.Generic.IReadOnlyList<string> BuildSpawnArguments()
        {
            _appliedRegion = _region;
            return RecorderArguments.Build(_appliedRegion, _outputFile, _settingsPath, _settings);
        }

        private void RetireFrameEditor(bool requireHidden = false)
        {
            var editor = _frameEditor;
            _frameEditor = null;
            try { editor?.Dispose(); }
            catch (Exception ex) when (!requireHidden)
            {
                Debug.WriteLine("Could not finish disposing preflight handles: " + ex);
            }
        }

        internal void CommitRegion(ScreenRect next)
        {
            if (_closing || _starting || IsRecording || _region == next) return;
            _region = next;
            _cornerRadius = next == _originalRegion ? _originalRadius : 0;
            _toolbar?.UpdateRegion(next);
            if (_toolbar != null) WindowNativeExtensions.RaiseTopmostNoActivate(_toolbar);
            _toolbar?.SetFrameSize(next.Width, next.Height);
            if (_chosenOutputLimit is { } limit) SetLimitPair(limit);
            // The helper has no live region command. This reuses the same single-flight
            // shutdown/spawn path as changing capture method, and is NEVER called while dragging.
            ApplySettingsChange();
        }

        private void SelectOutputLimit((int Long, int Short) limit)
        {
            if (_closing || _starting || IsRecording || _frameEditor?.IsDragging == true) return;
            _chosenOutputLimit = limit;
            if (SetLimitPair(limit)) ApplySettingsChange();
        }

        private bool SetLimitPair((int Long, int Short) limit)
        {
            var (width, height) = _region.Width >= _region.Height
                ? (limit.Long, limit.Short) : (limit.Short, limit.Long);
            if (width == _settings.MaxResolutionWidth && height == _settings.MaxResolutionHeight)
                return false;
            _settingLimit = true;
            try
            {
                _settings.MaxResolutionWidth = width;
                _settings.MaxResolutionHeight = height;
            }
            finally { _settingLimit = false; }
            try { SettingsService.Save(SettingsRoot.Current); }
            catch (Exception ex) { Debug.WriteLine("Could not save recording size limit: " + ex.Message); }
            return true;
        }

        private void NormalizeResolutionCaps()
        {
            _normalizingResolutionCaps = true;
            try
            {
                if (!RecordingResolutionGuard.NormalizeSettings(_settings))
                    return;
                try { SettingsService.Save(SettingsRoot.Current); }
                catch (Exception ex) { Debug.WriteLine("Could not persist corrected recording resolution: " + ex); }

                // Not a modal dialog: the actual pipeline already uses safe caps, so recording
                // can proceed without making the user open settings. Inform if a normal window
                // can host the toast, and record the reason in the diagnostic log regardless.
                string notice = Prisc.Localization.Loc.T("Recording_ResolutionCapReset", RecordingResolutionGuard.MinimumCap);
                Prisc.AppLog.Info(notice);
                var host = Toast.GetActiveOrMainWindow();
                if (host != null && !ReferenceEquals(host, _toolbar) && !ReferenceEquals(host, _border))
                    Toast.Show(host, notice);
            }
            catch (Exception ex)
            {
                // The recorder writer independently enforces the same normalization, even if a
                // settings notification/save/toast failed. Do not lose the capture over a notice.
                Debug.WriteLine("Could not apply recording resolution normalization: " + ex);
            }
            finally { _normalizingResolutionCaps = false; }
        }

        /// <summary>In Studio a source omitted at Start has no track for the duration of this MP4.
        /// Instant still has its shared mixed audio track and retains the original device toggles.</summary>
        private bool AudioTrackAvailable(RecorderAudioKind kind)
            => !_appliedMultiTrack || _recorder?.LastReport?.Tracks?.Audio?.Any(track => track.Kind == kind) == true;

        private void OnAudioToggled(RecorderAudioKind kind, bool enabled)
        {
            if (_appliedMultiTrack && (!IsRecording || !AudioTrackAvailable(kind)))
                return;
            if (kind == RecorderAudioKind.Microphone)
                _recorder?.SetMicrophoneMute(!enabled);
            else if (kind == RecorderAudioKind.Speaker)
                _recorder?.SetSpeakerMute(!enabled);
        }

        /// <summary>Instant keeps all configured sources and applies Capture* as live mutes.
        /// Studio pre-start configuration instead creates tracks only for enabled devices.</summary>
        private void ApplyCaptureMutes()
        {
            if (_appliedMultiTrack)
                return;
            _recorder?.SetSpeakerMute(!_settings.CaptureSpeaker);
            _recorder?.SetMicrophoneMute(!_settings.CaptureMicrophone);
        }

        /// <summary>Shuts the current capturer down AND waits out a process an in-flight
        /// <see cref="RespawnCapturerAsync"/> is still killing — both hold the session's video.mp4
        /// open, so measuring or deleting that file before this completes races a live
        /// prisc_recorder.</summary>
        private async Task ShutdownCapturersAsync()
        {
            if (_recorder != null)
                await _recorder.DisposeAsync();

            await AwaitPendingShutdownAsync();
        }

        /// <summary>Waits for the replaced process (if any) to exit. Read into a local first:
        /// <see cref="RespawnCapturerAsync"/> and <see cref="ShutdownCapturersAsync"/> can both be
        /// in flight, and the loser must not await a field the winner has already cleared.</summary>
        private async Task AwaitPendingShutdownAsync()
        {
            var shutdown = _pendingShutdown;
            if (shutdown == null)
                return;

            await shutdown;

            if (ReferenceEquals(_pendingShutdown, shutdown))
                _pendingShutdown = null;
        }

        /// <summary>Locks or frees the toolbar's primary button and writes the border overlay text
        /// that goes with it. <paramref name="waiting"/> holds the button (and drops its pulse) for
        /// as long as the recorder is being built — <see cref="StartRecording"/> would ignore a
        /// press then anyway; the button's own label ("Wait…" / "Start") follows it, so only the
        /// border's wording travels here.</summary>
        private void SetPrimaryState(bool waiting, string borderText)
        {
            _border?.SetOverlayText(borderText);
            _toolbar?.SetWaiting(waiting);
        }

        private void OnStatusReceived(object sender, RecorderEvent.Status status)
        {
            var elapsed = TimeSpan.FromMilliseconds(status.TimeMs);
            _lastStatusElapsed = elapsed;
            _toolbar?.SetElapsed(elapsed);
            // the measured rate, dropped frames and all: the FPS tile's readout once frames flow.
            _toolbar?.SetActualFps(status.Fps);
        }

        private void OnLevelsReceived(object sender, RecorderEvent.Levels levels)
        {
            // one device per source type (CLI index 0); an absent source sends an empty array.
            _toolbar?.SetAudioLevels(
                levels.Mic?.Count > 0 ? levels.Mic[0] : null,
                levels.Speaker?.Count > 0 ? levels.Speaker[0] : null);
        }

        /// <summary>
        /// The recording failed (nonzero stop code, unexpected process exit, or a timeout in one
        /// of the entry points): write the process log to a stable location OUTSIDE the session
        /// dir (§4.2 — the session dir is usually deleted below and the log must survive it),
        /// offer to open it, and keep the session when a partial video exists (a crash after
        /// minutes of recording isn't lost).
        /// </summary>
        private async void OnCriticalError(object sender, string message)
        {
            try
            {
                if (_closing)
                    return;
                _closing = true;

                Debug.WriteLine("Recording critical error: " + message);
                HideWindows();

                var logPath = WriteErrorLog(message);

                // shut the process down before touching its output file: the mp4 length check
                // and the directory delete below must not race a still-live prisc_recorder.
                await ShutdownCapturersAsync();

                bool keepSession = HasPartialVideo();
                if (keepSession)
                {
                    // a partial recording is still the user's recording — save it where they
                    // expect it. A failure here only leaves it in the session directory, which
                    // the message below already points at.
                    await MoveToOutputFolderAsync();
                    CreateSession();
                }
                else
                {
                    DeleteDirectory(_sessionDir);
                }

                var content = Prisc.Localization.Loc.T("SettingsExtra_74ef43b5e30d") + message;
                if (keepSession)
                    content += Prisc.Localization.Loc.T("SettingsExtra_e28f940eb87e");

                if (logPath != null)
                {
                    if (await NiceDialog.ShowPromptAsync(null, NiceDialogIcon.Error, content, Prisc.Localization.Loc.T("SettingsExtra_9bb6a57b3b1e"), Prisc.Localization.Loc.T("SettingsExtra_1b48c4e317be")))
                    {
                        try
                        {
                            Process.Start(new ProcessStartInfo(logPath) { UseShellExecute = true });
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine("Failed to open error log: " + ex.Message);
                            SentryConfig.CaptureHandled(ex, "video.open-error-log");
                        }
                    }
                }
                else
                {
                    await NiceDialog.ShowNoticeAsync(null, NiceDialogIcon.Error, content, Prisc.Localization.Loc.T("SettingsExtra_9bb6a57b3b1e"));
                }

                Close();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Error handling recording failure: " + ex);
                SentryConfig.CaptureHandled(ex, "video.handle-failure");
                Close();
            }
        }

        /// <summary>Creates the recents session for the finished (or partially recorded)
        /// video (§4.5). The poster frame (cropped.png) was written by the capture overlay at
        /// region-confirm time (§4.1). Returns the session so the caller can act on it (the
        /// webcam auto-open in <see cref="FinishRecording"/>).</summary>
        private SessionInfo CreateSession()
        {
            var session = SessionManager.Current.CreateSessionInDirectory(_sessionDir);
            // a composition capture is an editable project ("Screen Recording"); one captured with
            // composition off is already the finished, playable thing ("Screen Video").
            session.Name = _appliedMultiTrack ? Prisc.Localization.Loc.T("SettingsExtra_1081d403af82") : Prisc.Localization.Loc.T("SettingsExtra_a5d2027077cd");
            session.CreatedUtc = DateTime.UtcNow;
            session.ContentKind = "video"; // IsUploadOnly=true → no *image* editor affordance (correct); the video editor is offered through CanEditVideo
            // outside the session dir for a "Screen Video" (issue #50), so the recording survives
            // the session being deleted here or expiring out of Recents — the user's file is
            // theirs. A composition recording stays put; see MoveToOutputFolderAsync.
            session.VideoPath = _savedPath;
            session.DurationMs = (long)_lastStatusElapsed.TotalMilliseconds;
            if (_region != _originalRegion) session.IgnoreInitialCapturePoster = true;
            session.PreviewImgPath = _region == _originalRegion ? Path.Combine(_sessionDir, "cropped.png") : null;
            session.OriginalBounds = _region;
            session.CornerRadius = _cornerRadius;
            session.WebcamTrack = ResolveWebcamTrack();
            session.InputCapturePath = ResolveInputCapturePath();
            session.WindowCapturePath = ResolveWindowCapturePath();
            session.AudioTracks = ResolveAudioTracks();
            // the track layout is fixed when the recorder is spawned, so this reports what the file
            // actually got — not what the settings say now, which a mid-recording edit can no
            // longer act on (a respawn is refused once frames are flowing).
            session.SingleTrack = !_appliedMultiTrack;
            // the recording is finished and every path on the session now points at a real file.
            // Stamped explicitly rather than leaning on CreatedUtc above happening to be the same
            // instant, which is only true while this stays one straight-line method.
            session.NotifyContentChanged();
            return session;
        }

        /// <summary>
        /// What the recorder said each audio track of the recording carries, or null when it said
        /// nothing (an older recorder, or a recording that never started). There is deliberately no
        /// probe fallback: the file tells you how many audio streams it has, which the editor reads
        /// for itself, but not which one is the microphone — and that is all this is for.
        /// </summary>
        private SessionAudioTrack[] ResolveAudioTracks()
        {
            return _recorder?.LastReport?.ToSessionAudioTracks();
        }

        /// <summary>
        /// The webcam track this recording ended up with, or null if it has none. Normally read
        /// straight from the recorder's own <c>tracks</c> report (started_recording, refreshed on
        /// done); a recorder too old to send one falls back to probing the finished
        /// file, which is the only way an existing recording can be classified at all. The probe is
        /// deliberately best-effort: a missing FFmpeg only costs the auto-open, never the session.
        /// </summary>
        private SessionVideoTrack ResolveWebcamTrack()
        {
            try
            {
                var reported = _recorder?.LastReport?.Tracks;
                if (reported != null)
                {
                    return reported.Webcam == null
                        ? null
                        : new SessionVideoTrack
                        {
                            Index = (int)reported.Webcam.Index,
                            Width = (int)reported.Webcam.Width,
                            Height = (int)reported.Webcam.Height,
                        };
                }

                if (!FFmpegLoader.TryInitialize(FFmpegLoader.FindBesideRecorder))
                    return null;

                var info = MediaProbe.Probe(_savedPath);
                // stream 0 is the screen, stream 1 (when present) is the webcam — the order the
                // recorder writes the tracks in, and the order the editor reads them back in. Those
                // two are the only video tracks a recording carries.
                if (info?.VideoStreams == null || info.VideoStreams.Count < 2)
                    return null;

                var webcam = info.VideoStreams[1];

                return new SessionVideoTrack
                {
                    Index = webcam.StreamIndex,
                    Width = webcam.Width,
                    Height = webcam.Height,
                };
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not determine the recording's webcam track: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// The input-capture jsonl this recording wrote, or null when there is none on disk —
        /// report-first like the tracks, falling back to the well-known session path the recorder
        /// was given (a recorder too old to echo it back never wrote one, but the check is free).
        /// Existence is the test either way: a path the recorder claims but never flushed is no
        /// better than no data, which is what the editor would degrade to anyway.
        /// </summary>
        private string ResolveInputCapturePath()
        {
            try
            {
                var reported = _recorder?.LastReport?.InputCapturePath;
                if (!String.IsNullOrEmpty(reported) && File.Exists(reported))
                    return reported;

                var expected = RecorderArguments.GetInputCapturePath(_sessionDir);
                return File.Exists(expected) ? expected : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not determine the recording's input-capture file: " + ex.Message);
                return null;
            }
        }

        /// <summary>The window-capture jsonl this recording wrote, or null when there is none on
        /// disk. Report-first then the well-known session path, both existence-checked, exactly
        /// like <see cref="ResolveInputCapturePath"/>. Existence is the only test: the recorder
        /// creates the file when it constructs the writer, so a 0-byte file is a legitimate
        /// outcome of a recording that never started, and emptiness is the parser's problem.</summary>
        private string ResolveWindowCapturePath()
        {
            try
            {
                var reported = _recorder?.LastReport?.WindowCapturePath;
                if (!String.IsNullOrEmpty(reported) && File.Exists(reported))
                    return reported;

                var expected = RecorderArguments.GetWindowCapturePath(_sessionDir);
                return File.Exists(expected) ? expected : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Could not determine the recording's window-capture file: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Moves the finished mp4 out of the session directory into the folder the user chose,
        /// named with their filename pattern (issue #50 — WPF parity with
        /// VideoCaptureWindow.StopRecording). Updates <see cref="_savedPath"/> to wherever the
        /// video ended up and returns the failure, if any, so the caller can report it; a failed
        /// move is never fatal — the video simply stays in the session directory, which is exactly
        /// where the pre-#50 rewrite always left it. Callers must have shut the capturer down
        /// first: prisc_recorder holds the file open until its process exits.
        /// </summary>
        private async Task<Exception> MoveToOutputFolderAsync()
        {
            try
            {
                if (!File.Exists(_outputFile))
                    return null;

                // a composition recording is a project, not a video: its mp4 carries one stream per
                // track and nothing can play it back as the user recorded it. It stays in the
                // session directory (which owns it, and which the render output is keyed to), and
                // the file that reaches the user's output folder is the render.
                if (_appliedMultiTrack)
                    return null;

                // the extension of the file actually written, not the setting: the container is
                // fixed at spawn time and a mid-recording change no longer acts on it.
                var target = RecordingOutputPath.GetSavePath(_settings, Path.GetExtension(_outputFile));
                if (String.IsNullOrEmpty(target))
                    return null; // no writable output folder at all; keep the session copy silently

                // File.Move degrades to a full copy across volumes, which for a long recording is
                // seconds of work — never on the UI thread.
                await Task.Run(() => File.Move(_outputFile, target));

                _savedPath = target;
                Debug.WriteLine("Recording saved to " + target);
                return null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to move the recording to the output folder: " + ex);
                SentryConfig.CaptureHandled(ex, "video.move-output");
                return ex;
            }
        }

        /// <summary>True when the output file holds some recording — a crash or forced stop
        /// after minutes of recording should keep the partial file rather than delete it. An mp4
        /// must hold media (<see cref="Mp4Probe.HasMedia"/>): a recorder killed before its first
        /// fragment leaves just the ftyp header, which no player can open.</summary>
        private bool HasPartialVideo()
        {
            try
            {
                var file = new FileInfo(_outputFile);
                if (!file.Exists || file.Length == 0)
                    return false;
                return _appliedContainer != VideoContainer.Mp4 || Mp4Probe.HasMedia(_outputFile);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Writes the capturer's ring-buffer log next to the settings file
        /// (%APPDATA%\Prisc), falling back to the Desktop (WPF parity). Returns null on
        /// failure.</summary>
        private string WriteErrorLog(string message)
        {
            try
            {
                string dir = null;
                try
                {
                    dir = Path.GetDirectoryName(SettingsService.FilePath);
                }
                catch { }

                if (String.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                    dir = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

                var logPath = Path.Combine(dir, $"capture_error_log_{DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture)}.txt");
                File.WriteAllText(logPath, message + Environment.NewLine + Environment.NewLine + (_recorder?.GetLog() ?? ""));
                return logPath;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to write recording error log: " + ex.Message);
                SentryConfig.CaptureHandled(ex, "video.write-error-log");
                return null;
            }
        }

        private void HideWindows()
        {
            RetireFrameEditor();
            try { _border?.Hide(); }
            catch { }
            try { _toolbar?.Hide(); }
            catch { }
        }

        private void RaiseClosed()
        {
            if (_closedRaised)
                return;
            _closedRaised = true;
            Closed?.Invoke(this, EventArgs.Empty);
        }

        private static void DeleteDirectory(string dir)
        {
            try
            {
                if (!String.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    Directory.Delete(dir, true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to delete session directory: " + ex.Message);
                SentryConfig.CaptureHandled(ex, "video.delete-session-dir");
            }
        }
    }
}
