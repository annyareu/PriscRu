using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Prisc.UI.Config
{
    /// <summary>
    /// One row on the Hotkeys page. <see cref="Label"/> is the short name shown beside the
    /// shortcuts — it reads on from its section's title ("Draw" / "On Screen"), so it leaves out
    /// what the title already says. Screen readers still get the full [DisplayName].
    /// </summary>
    public sealed record HotkeyRow(HotkeyId Id, string Label);

    /// <summary>One titled group of rows on the Hotkeys page.</summary>
    public sealed record HotkeySection(string Title, IReadOnlyList<HotkeyRow> Rows)
    {
        public IEnumerable<HotkeyId> Actions => Rows.Select(r => r.Id);
    }

    /// <summary>
    /// Which hotkey actions the Hotkeys page shows, grouped and in what order. Every
    /// <see cref="HotkeyId"/> appears exactly once (a test holds it to that, so a new action cannot
    /// be left off the page). Whether a row shows is its [VisibleWhen] on
    /// <see cref="Prisc.Config.SettingsHotkey"/>.
    /// </summary>
    public static class HotkeyPageLayout
    {
        /// <summary>The note above the sections on <paramref name="platform"/>, or null. On macOS:
        /// a MacBook's top row sends its printed functions, which the hook sees as system keys,
        /// not F-keys, so an F-key shortcut seems dead until the user knows about Fn.</summary>
        public static string PlatformNote(OSPlatform platform) =>
            platform == OSPlatform.OSX
                ? Prisc.Localization.Loc.T("SettingsExtra_ade2d6b4fe95")
                : null;

        public static IReadOnlyList<HotkeySection> Sections => new[]
        {
            new HotkeySection(Prisc.Localization.Loc.T("SettingsExtra_ad580fb194a1"), new[]
            {
                new HotkeyRow(HotkeyId.CaptureRegion, Prisc.Localization.Loc.T("SettingsExtra_18f998ff2248")),
                new HotkeyRow(HotkeyId.CaptureFullscreen, Prisc.Localization.Loc.T("SettingsExtra_1a56c015eb34")),
                new HotkeyRow(HotkeyId.CaptureActive, Prisc.Localization.Loc.T("SettingsExtra_35f8eedc9ee7")),
            }),
            // neither name repeats the title, so these two keep their full names
            new HotkeySection(Prisc.Localization.Loc.T("SettingsExtra_cf70f435a52d"), new[]
            {
                new HotkeyRow(HotkeyId.StartStopRecording, Prisc.Localization.Loc.T("SettingsExtra_cc8bd7fa7b88")),
                new HotkeyRow(HotkeyId.ShareRegion, Prisc.Localization.Loc.T("SettingsExtra_265f7b6d2be2")),
            }),
            new HotkeySection(Prisc.Localization.Loc.T("SettingsExtra_baf9e08ee63a"), new[]
            {
                new HotkeyRow(HotkeyId.DrawOnScreen, Prisc.Localization.Loc.T("SettingsExtra_4e7e20490f25")),
                new HotkeyRow(HotkeyId.DrawOnScreenshot, Prisc.Localization.Loc.T("SettingsExtra_cb18c966c213")),
            }),
            // the tool windows and the Recent page, in the tray menu's order
            new HotkeySection(Prisc.Localization.Loc.T("SettingsExtra_6a8cd9dd540e"), new[]
            {
                new HotkeyRow(HotkeyId.ColorWheel, Prisc.Localization.Loc.T("SettingsExtra_7bd2a387b2d0")),
                new HotkeyRow(HotkeyId.NewImageEditor, Prisc.Localization.Loc.T("SettingsExtra_e6bd3029d362")),
                new HotkeyRow(HotkeyId.NewVideoEditor, Prisc.Localization.Loc.T("SettingsExtra_2a0c4127a272")),
                new HotkeyRow(HotkeyId.ShowRecent, Prisc.Localization.Loc.T("SettingsExtra_3939fc1e8a97")),
            }),
            new HotkeySection(Prisc.Localization.Loc.T("SettingsExtra_99f89017baba"), new[]
            {
                new HotkeyRow(HotkeyId.FileUpload, Prisc.Localization.Loc.T("SettingsExtra_38af1144be21")),
                new HotkeyRow(HotkeyId.ClipboardUpload, Prisc.Localization.Loc.T("SettingsExtra_48547e62fd41")),
            }),
        };
    }
}
