using System;
using Prisc.Interop;

namespace Prisc.UI
{
    /// <summary>
    /// The one owner of the user-visible hotkey texts, keyed by prisc_hotkeys' status code
    /// (<see cref="HotkeyErrorCodes"/>, generated from the crate's code table). The in-process hook
    /// (<see cref="NativeHotkeyHost"/>, whose states and refusals map onto the codes) renders
    /// through it.
    /// </summary>
    internal static class HotkeyStatusText
    {
        /// <summary>No restart hint: the hook picks the grant up by itself.</summary>
        internal static string PermissionMessage => Prisc.Localization.Loc.T("SettingsExtra_4f48719697cf", MacPermissions.GrantLocation);

        /// <summary>The permission reads as granted, yet the tap was made without key events: a grant
        /// macOS still lists (an older build's, or one removed with '−' while it still answers yes)
        /// but no longer honours. Granting again does nothing; re-adding does. The System page shows
        /// Accessibility as granted, so this must not ask for it.</summary>
        internal static string StaleGrantMessage => Prisc.Localization.Loc.T("SettingsExtra_d673c6b3a781");

        internal static string UnsupportedMessage => Prisc.Localization.Loc.T("SettingsExtra_f31e1edb0d36");

        internal static string DuplicateMessage => Prisc.Localization.Loc.T("SettingsExtra_346bf151abd4");

        internal static string ModifierKeyMessage => Prisc.Localization.Loc.T("SettingsExtra_9a6c342a46d4");

        internal static string NoKeyMessage => Prisc.Localization.Loc.T("SettingsExtra_f448b10c6870");

        /// <summary>The text for <paramref name="code"/>. <paramref name="detail"/> is the hook's own
        /// words (a start failure's message, a stop reason), used where the code alone cannot say
        /// enough; <paramref name="recoverable"/> says whether a stopped hook comes back by itself;
        /// <paramref name="gesture"/> names the key a refusal is about. An unknown or missing code
        /// shows <paramref name="detail"/> as it came.</summary>
        internal static string For(string code, string detail, bool recoverable, HotkeyGesture gesture = null) => code switch
        {
            HotkeyErrorCodes.Permission => PermissionMessage,
            HotkeyErrorCodes.StaleGrant => StaleGrantMessage,
            HotkeyErrorCodes.HookFailed => StartError(detail),
            HotkeyErrorCodes.HookStopped => StoppedError(detail, recoverable),
            HotkeyErrorCodes.Unsupported => UnsupportedMessage,
            HotkeyErrorCodes.Duplicate => DuplicateMessage,
            HotkeyErrorCodes.UnsupportedKey => gesture != null
                ? Prisc.Localization.Loc.T("SettingsExtra_180c6d403974", gesture)
                : Prisc.Localization.Loc.T("SettingsExtra_f4506989cad7"),
            HotkeyErrorCodes.ModifierKey => ModifierKeyMessage,
            HotkeyErrorCodes.NoKey => NoKeyMessage,
            HotkeyErrorCodes.InvalidGesture => InvalidGestureError(detail),
            _ => detail ?? "",
        };

        /// <summary>The code of a down <paramref name="state"/>; null for <see cref="HookState.Running"/>.</summary>
        internal static string CodeOf(HookState state) => state switch
        {
            HookState.Running => null,
            HookState.PermissionMissing => HotkeyErrorCodes.Permission,
            HookState.PermissionStale => HotkeyErrorCodes.StaleGrant,
            HookState.Stopped => HotkeyErrorCodes.HookStopped,
            _ => HotkeyErrorCodes.HookFailed,
        };

        /// <summary>Why a gesture the hook refused cannot be a global hotkey.</summary>
        internal static string For(GestureRefusal refusal, HotkeyGesture gesture) => refusal switch
        {
            GestureRefusal.Duplicate => For(HotkeyErrorCodes.Duplicate, null, false, gesture),
            GestureRefusal.UnsupportedKey or GestureRefusal.InvalidKey => For(HotkeyErrorCodes.UnsupportedKey, null, false, gesture),
            GestureRefusal.ModifierOnly => For(HotkeyErrorCodes.ModifierKey, null, false, gesture),
            GestureRefusal.NoKey => For(HotkeyErrorCodes.NoKey, null, false, gesture),
            _ => Prisc.Localization.Loc.T("SettingsExtra_4ed019a3e128", refusal),
        };

        /// <summary>A gesture string the capturer could not parse, with its parse error.</summary>
        internal static string InvalidGestureError(string detail) =>
            Prisc.Localization.Loc.T("SettingsExtra_07587e78f319") + (String.IsNullOrEmpty(detail) ? "." : ": " + detail.TrimEnd('.') + ".");

        /// <summary>Why the hook could not start, in its own words.</summary>
        internal static string StartError(string detail) =>
            Prisc.Localization.Loc.T("SettingsExtra_140946d6cca7") + (String.IsNullOrEmpty(detail) ? Prisc.Localization.Loc.T("SettingsExtra_cc68ffedcfea") : detail);

        /// <summary>What every registration and recording reports once the hook stopped, with the
        /// reason it gave (or none). Only a hook that comes back by itself
        /// (<paramref name="restartsItself"/>, macOS) asks for no restart.</summary>
        internal static string StoppedError(string reason, bool restartsItself = false) =>
            Prisc.Localization.Loc.T("SettingsExtra_d36df0cee391") + (String.IsNullOrEmpty(reason) ? "." : ": " + reason.TrimEnd('.') + ".")
            + (restartsItself ? "" : Prisc.Localization.Loc.T("SettingsExtra_e02457717c79"));
    }
}
