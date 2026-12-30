using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Threading;
using Avalonia.Controls;
using System.Threading.Tasks;
using Prisc.Config;
using Prisc.UI;
using Prisc.UI.Helpers;
using Prisc.UI.Preview;
using Prisc.Util;

namespace Prisc
{
    public partial class SessionManager : SimpleNotifyObject, IDisposable
    {
        public TrulyObservableCollection<SessionInfo> Sessions
        {
            get => _sessions;
            set => Set(ref _sessions, value);
        }

        private static readonly Lazy<SessionManager> Default = new(() => new SessionManager(PathConstants.SessionData, enableRetention: true));
        public static SessionManager Current => Default.Value;
        internal string SessionRoot { get; }

        /// <summary>The session this app instance created most recently, or null once it has been
        /// deleted. The Recent page selects it, so a capture, recording or upload that opens the page
        /// lands on the entry it just made. Always assigned after the session is in
        /// <see cref="Sessions"/>, so a listener reacting to the change can already find it there —
        /// which is why this, and not the collection's own Add, is the signal the page listens to.</summary>
        public SessionInfo LastCreated
        {
            get => _lastCreated;
            private set => Set(ref _lastCreated, value);
        }

        private static readonly object _lock = new object();

        private FileSystemWatcher _fsw;
        private IDisposable _cleanupTimer;
        private TrulyObservableCollection<SessionInfo> _sessions;
        private SessionInfo _lastCreated;

        internal SessionManager(string sessionRoot, bool enableRetention = false)
        {
            SessionRoot = Path.GetFullPath(sessionRoot);
            Sessions = new TrulyObservableCollection<SessionInfo>();
            foreach (var d in Directory.EnumerateDirectories(SessionRoot))
            {
                var jsonPath = Path.Combine(d, "session.json");
                try
                {
                    if (File.Exists(jsonPath))
                        Sessions.Add(new SessionInfo(jsonPath));
                }
                catch (Exception e)
                {
                    Debug.WriteLine("Unable to load session: " + jsonPath + Environment.NewLine + e);
                    SentryConfig.CaptureHandled(e, "session.load");
                }
            }

            _fsw = new FileSystemWatcher(SessionRoot);
            _fsw.NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName;
            _fsw.EnableRaisingEvents = true;
            _fsw.Created += (s, e) => Dispatcher.UIThread.Post(() => OnCreated(s, e));
            _fsw.Deleted += (_, e) => Dispatcher.UIThread.Post(() => ForgetDeletedDirectory(e.FullPath));

            if (enableRetention)
            {
                OnCleanUpTimerTick();
                _cleanupTimer = DisposableTimer.Start(TimeSpan.FromHours(1), OnCleanUpTimerTick);
            }
        }

        private void OnCleanUpTimerTick()
        {
            var deleteAfterOption = SettingsRoot.Current?.Editor?.DeleteSessionsAfter;
            if (deleteAfterOption == null)
                return;

            var deleteSessionsAfter = deleteAfterOption.ToTimeSpan();
            var sessions = Sessions.ToArray();

            // a star means "keep this", and it keeps the whole chain the starred entry sits on:
            // sweeping away the project a starred render came out of, or the recording a starred
            // GIF was made from, would leave the thing the user actually starred stranded with its
            // history gone. Computed over every session, before any of them is deleted.
            var starred = SessionLinks.CollectStarredChains(sessions);

            foreach (var s in sessions)
            {
                if (starred.Contains(s))
                    continue;

                var sAge = DateTime.UtcNow - s.LastModifiedUtc;
                if (sAge > deleteSessionsAfter && s.OpenEditor == null)
                    DeleteSession(s);
            }
        }

        ~SessionManager()
        {
            _fsw?.Dispose();
        }

        internal void ForgetDeletedDirectory(string path)
        {
            lock (_lock)
            {
                // A delete notification can arrive after a new capture has reused this
                // directory name. Its new backing file makes that notification stale.
                if (File.Exists(Path.Combine(path, "session.json"))) return;
                foreach (var s in Sessions.ToArray())
                {
                    if (PathEquals(Path.GetDirectoryName(s.FilePath), path))
                    {
                        Sessions.Remove(s);
                        s.Dispose();
                    }
                }
            }
        }

        internal static bool PathEquals(string a, string b) =>
            !String.IsNullOrEmpty(a) && !String.IsNullOrEmpty(b) &&
            String.Equals(a, b, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

        private void OnCreated(object sender, FileSystemEventArgs e)
        {
            GetSessionFromPath(e.FullPath); // will cause to be loaded if not already
        }

        public void Dispose()
        {
            _cleanupTimer?.Dispose();
            _fsw.Dispose();
            GC.SuppressFinalize(this);
        }

        public SessionInfo GetSessionFromPath(string path)
        {
            lock (_lock)
            {
                var inmem = Sessions.FirstOrDefault(s => s.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase))
                            ?? Sessions.FirstOrDefault(s => s.FilePath.Equals(Path.Combine(path, "session.json"), StringComparison.OrdinalIgnoreCase));

                if (inmem != null)
                    return inmem;

                SessionInfo loaded = null;

                try
                {
                    var jsonPath = Path.Combine(path, "session.json");
                    if (File.Exists(jsonPath) && !FileSyncObject.CheckPathInUse(jsonPath))
                        loaded = new SessionInfo(jsonPath);
                    else if (path.EndsWith("session.json", StringComparison.OrdinalIgnoreCase) && !FileSyncObject.CheckPathInUse(path))
                        loaded = new SessionInfo(path);
                }
                catch (InvalidDataException e)
                {
                    // a corrupt session.json (quarantined to .corrupt by FileSyncObject) is simply
                    // not shown; callers already handle a null return. Only that deliberate
                    // outcome is swallowed — a transient failure propagating here is better than
                    // making a finished capture silently look canceled.
                    Debug.WriteLine("Unable to load session: " + path + Environment.NewLine + e);
                    SentryConfig.CaptureHandled(e, "session.load");
                }

                if (loaded != null)
                    Sessions.Add(loaded);

                return loaded;
            }
        }

        /// <summary>Loads (or finds, if the watcher got there first) a session the capturer just
        /// wrote, and makes it <see cref="LastCreated"/> — it is a new capture, so it is the entry
        /// the Recent page should land on, exactly as for a session this process created itself.
        /// Null when the session could not be loaded.</summary>
        public SessionInfo RegisterCapturedSession(string jsonPath)
        {
            lock (_lock)
            {
                var session = GetSessionFromPath(jsonPath);
                if (session != null)
                    LastCreated = session;
                return session;
            }
        }

        public void OpenSession(SessionInfo session)
        {
            EditorWindow.ShowSession(session);
        }

        public void DeleteSession(SessionInfo session) => TryDeleteSession(session);

        // A delayed confirmation or retention pass must not act on a directory name that
        // is now owned by a different session object. Check identity and the caller's
        // eligibility predicate under the same lock as deletion.
        internal bool TryDeleteSession(SessionInfo session, Predicate<SessionInfo> eligible = null)
        {
            lock (_lock)
            {
                if (!Sessions.Contains(session) || (eligible != null && !eligible(session)))
                    return false;
                if (session.OpenEditor != null)
                    throw new InvalidOperationException("Can't delete session that is opened in an editor");

                var sessionDir = Path.GetDirectoryName(session.FilePath);
                if (Dispatcher.UIThread.CheckAccess())
                    SessionPreviewEngine.Current.PurgeSession(sessionDir);
                else
                    Dispatcher.UIThread.Post(() => SessionPreviewEngine.Current.PurgeSession(sessionDir));

                Sessions.Remove(session);
                if (ReferenceEquals(LastCreated, session))
                    LastCreated = null;
                session.Dispose();
                DeleteDirectoryWithRetry(sessionDir);
                return true;
            }
        }

        /// <summary>
        /// Deletes a session directory, retrying briefly while something still holds a file in it.
        /// The usual holder is the window that just let go of the session — an editor closing,
        /// decoders and preview readers still winding down — and a recursive delete that gives up
        /// part-way leaves a half-deleted directory that is re-imported, broken, on the next launch.
        /// The directory cannot be deleted before the session is disposed instead: its watcher
        /// re-creates the session file the moment it sees it deleted.
        /// </summary>
        private static void DeleteDirectoryWithRetry(string dir)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    Directory.Delete(dir, true);
                    return;
                }
                catch (DirectoryNotFoundException)
                {
                    return;
                }
                catch (Exception ex) when (attempt < 5 && ex is IOException or UnauthorizedAccessException)
                {
                    System.Threading.Thread.Sleep(100 * attempt);
                }
            }
        }

        public Task CopySessionAsync(SessionInfo session, TopLevel top)
        {
            var allowed = WindowNativeExtensions.ClipboardGesture(top as Window);
            if (!allowed())
                return Task.CompletedTask;
            // a video goes on the clipboard as the file itself (a file-drop list, like the render
            // dialog's "Copy to clipboard"), never as its poster frame.
            // Use the owning Recent page's live clipboard; do not borrow another window.
            if (session != null && session.IsVideo)
            {
                var video = session.VideoPath;
                if (String.IsNullOrEmpty(video) || !File.Exists(video))
                    return Task.CompletedTask;

                return ClipboardImpl.SetClipboardFiles(top?.Clipboard, top?.StorageProvider, allowed, video);
            }

            var path = session?.PreviewImgPath;
            if (String.IsNullOrEmpty(path) || !File.Exists(path))
                return Task.CompletedTask;

            return ClipboardImpl.SetClipboardImage(top?.Clipboard, File.ReadAllBytes(path), allowed);
        }

        public string GetNextSessionDirectory()
        {
            return PathConstants.GetDatedFilePath("session", "0", SessionRoot);
        }

        public SessionInfo CreateNewSession()
        {
            var dir = GetNextSessionDirectory();
            Directory.CreateDirectory(dir);
            var jsonPath = Path.Combine(dir, "session.json");
            var session = new SessionInfo(jsonPath);
            session.Name = Prisc.Localization.Loc.T("SettingsExtra_2fcea8d45404");
            session.CreatedUtc = DateTime.UtcNow;
            Sessions.Add(session);
            LastCreated = session;
            return session;
        }

        /// <summary>Creates a session backed by an already-existing directory (e.g. a video
        /// recording dir the capturer pre-populated with cropped.png). Identical to
        /// <see cref="CreateNewSession"/> except the directory is not created, and a session the
        /// FileSystemWatcher may have already registered for this dir is reused rather than
        /// duplicated.</summary>
        public SessionInfo CreateSessionInDirectory(string dir)
        {
            lock (_lock)
            {
                var jsonPath = Path.Combine(dir, "session.json");

                var existing = Sessions.FirstOrDefault(s => s.FilePath.Equals(jsonPath, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    // the watcher got here first — this is still the session the caller is creating.
                    LastCreated = existing;
                    return existing;
                }

                var session = new SessionInfo(jsonPath);
                session.Name = Prisc.Localization.Loc.T("SettingsExtra_2fcea8d45404");
                session.CreatedUtc = DateTime.UtcNow;
                Sessions.Add(session);
                LastCreated = session;
                return session;
            }
        }
    }
}
