using System;
using System.Linq;
using Prisc.UI;

namespace Prisc.Util;

/// <summary>A passive, opt-in marker for the disposable packaged clipboard acceptance test.
/// It observes actual startup and native registration status; it never creates a window,
/// registers a test shortcut, reads the clipboard or changes the application startup path.</summary>
internal static class ClipboardAcceptanceStartup
{
    internal const string Prefix = "[clipboard-acceptance-startup-v1]";

    internal static bool IsAuthorized(bool windows, string actions, string runner, string nonce) =>
        windows && actions == "true" && runner == "github-hosted" &&
        Guid.TryParseExact(nonce, "N", out var value) && value != Guid.Empty;

    internal static string Describe(string nonce, int pid, bool autoStarted, bool trayAttached,
        HotkeyManager manager)
    {
        bool Registered(HotkeyId id, string gesture) => manager?.GetEntry(id).Shortcuts
            .Any(s => s.IsRegistered && s.Gesture.ToSerializedString() == gesture) == true;
        static int Flag(bool value) => value ? 1 : 0;
        // Exact bare-key gestures from the ordinary HotkeyManager, not merely settings.
        // On Windows a registered shortcut means NativeHotkeyHost accepted it with a
        // Running native hook. The fixture later independently proves real dispatch.
        return $"{Prefix} nonce={nonce} pid={pid} auto={Flag(autoStarted)} tray={Flag(trayAttached)}" +
            $" recentV={Flag(Registered(HotkeyId.ShowRecent, "V"))}" +
            $" colorC={Flag(Registered(HotkeyId.ColorWheel, "C"))}" +
            $" imageX={Flag(Registered(HotkeyId.NewImageEditor, "X"))}";
    }

    private static string AuthorizedNonce()
    {
        var nonce = Environment.GetEnvironmentVariable("PRISC_CLIPBOARD_ACCEPTANCE_NONCE");
        return IsAuthorized(OperatingSystem.IsWindows(), Environment.GetEnvironmentVariable("GITHUB_ACTIONS"),
            Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT"), nonce) ? nonce : null;
    }

    internal static void Stage(string stage)
    {
        if (AuthorizedNonce() is { } nonce)
            AppLog.Info($"[clipboard-acceptance-stage-v1] nonce={nonce} pid={Environment.ProcessId} stage={stage}");
    }

    internal static void Report(bool autoStarted, Func<bool> trayAttached, HotkeyManager manager)
    {
        if (AuthorizedNonce() is not { } nonce)
            return;

        try
        {
            // Use the existing portable PriscRu log. Never accept an externally supplied
            // output path. A fresh nonce/PID distinguish this process from earlier runs.
            AppLog.Info(Describe(nonce, Environment.ProcessId, autoStarted, trayAttached(), manager));
        }
        catch (Exception ex)
        {
            AppLog.Info(Prefix + " diagnostic-error " + ex.GetType().Name);
        }
    }
}
