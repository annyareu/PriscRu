using System;
using Avalonia.Automation;
using Avalonia.Controls;
using Prisc.Localization;
using Prisc.UI.Controls.Tray;

namespace Prisc.UI
{
    /// <summary>A video-only pre-start menu. Region shape and output caps are independent.
    /// Reading settings, hovering the tile and reopening it never write configuration.</summary>
    internal sealed class RecordingSizeMenu
    {
        private static readonly (int W, int H)[] Ratios =
            { (0, 0), (16, 9), (9, 16), (4, 3), (3, 4), (1, 1), (4, 5), (5, 4), (21, 9) };
        private static readonly (int Long, int Short)[] Limits =
            { (0, 0), (2560, 1440), (1920, 1080), (1280, 720) };
        private readonly Action<MenuFlyout, Control> _show;
        private MenuFlyout _menu;
        private (int W, int H) _ratio, _frame;
        private bool _retired;

        internal Func<(int W, int H), bool> SelectFrameRatio { private get; set; }
        internal Action<(int Long, int Short)> SelectOutputLimit { private get; set; }
        internal Func<(int Width, int Height)> GetOutputLimit { private get; set; }
        internal Func<(int W, int H)?> GetMonitorSize { private get; set; }
        internal TrayButton Button { get; } = new() { Glyph = TrayGlyphs.Resize };

        internal RecordingSizeMenu(Action<MenuFlyout, Control> show)
        {
            _show = show;
            AutomationProperties.SetName(Button, UiCorrectionText.T("RecordingFrame_SizeMenu"));
            ToolTip.SetTip(Button, UiCorrectionText.T("RecordingFrame_SizeMenu"));
            Button.Click += (_, _) => Open();
        }

        internal void SetFrameSize(int width, int height)
        {
            if (_retired) return;
            _frame = (width, height);
            ToolTip.SetTip(Button, UiCorrectionText.T("RecordingFrame_SizeMenu") + Environment.NewLine + Area());
        }

        internal bool Hide()
        {
            if (_retired) return false;
            _retired = true;
            _menu?.Hide();
            _menu = null;
            Button.IsVisible = false;
            return true;
        }

        private string Area() => UiCorrectionText.T("RecordingFrame_Area", _frame.W, _frame.H);
        private static string RatioLabel((int W, int H) ratio) => ratio == (0, 0)
            ? UiCorrectionText.T("RecordingFrame_Free") : $"{ratio.W}:{ratio.H}";

        private void Open()
        {
            if (_retired || _frame.W <= 0 || _frame.H <= 0 || SelectFrameRatio == null
                || SelectOutputLimit == null || GetOutputLimit == null) return;
            _menu?.Hide();
            var menu = _menu = new MenuFlyout();
            var current = GetOutputLimit();
            menu.Items.Add(Caption(Area()));
            if (OperatingSystem.IsWindows())
            {
                var (w, h) = PredictWindowsOutput(_frame, current);
                menu.Items.Add(Caption(UiCorrectionText.T("RecordingFrame_Result", w, h)));
            }

            var ratios = new MenuItem { Header = UiCorrectionText.T("RecordingFrame_Ratio", RatioLabel(_ratio)) };
            menu.Items.Add(ratios);
            foreach (var ratio in Ratios)
            {
                var item = Choice(RatioLabel(ratio), "priscFrameShape", ratio == _ratio);
                item.Click += (_, _) =>
                {
                    if (ReferenceEquals(_menu, menu) && SelectFrameRatio(ratio)) _ratio = ratio;
                };
                ratios.Items.Add(item);
            }

            // Compare the configured W/H in that order. A pre-existing landscape cap applied to
            // portrait capture is NOT equivalent to a portrait-adapted preset of the same name.
            var limits = new MenuItem();
            menu.Items.Add(limits);
            string selected = null;
            var monitor = GetMonitorSize?.Invoke();
            foreach (var limit in Limits)
            {
                var cap = _frame.W >= _frame.H ? (limit.Long, limit.Short) : (limit.Short, limit.Long);
                var label = limit.Long == 0 ? UiCorrectionText.T("RecordingFrame_Original")
                    : UiCorrectionText.T("RecordingFrame_Capped", cap.Item1, cap.Item2);
                bool match = current == cap;
                var display = limit.Long == 0 ? label : $"{limit.Short}p · {label}";
                var available = FitsMonitor(limit, monitor);
                if (match) selected = available ? display : UiCorrectionText.T("RecordingFrame_SavedLimit", display);
                if (!available) continue;
                var item = Choice(display, "priscFrameOutput", match);
                item.Click += (_, _) =>
                {
                    if (ReferenceEquals(_menu, menu) && FitsMonitor(limit, GetMonitorSize?.Invoke()))
                        SelectOutputLimit(limit);
                };
                limits.Items.Add(item);
            }
            if (selected == null)
            {
                selected = UiCorrectionText.T("RecordingFrame_Custom", Axis(current.Width), Axis(current.Height));
                var custom = Choice(selected, "priscFrameOutput", true);
                custom.IsEnabled = false;
                limits.Items.Add(custom);
            }
            limits.Header = UiCorrectionText.T("RecordingFrame_Limit", selected);
            if (!HasKnownMonitor(monitor))
                limits.Items.Add(Caption(UiCorrectionText.T("RecordingFrame_MonitorUnknown")));
            limits.Items.Add(Caption(UiCorrectionText.T("RecordingFrame_NoUpscale")));
            _show(menu, Button);
        }

        // These are resolution classes, not promised output dimensions. A portrait monitor and
        // a landscape monitor with the same physical pixel counts offer the same set of caps.
        // Never derive this list from a crop or a previous monitor. With no trustworthy monitor
        // bounds the unlimited Original remains usable, and saved caps are still displayed.
        internal static bool FitsMonitor((int Long, int Short) limit, (int W, int H)? monitor)
            => limit == (0, 0) || HasKnownMonitor(monitor)
                && limit.Long <= Math.Max(monitor.Value.W, monitor.Value.H)
                && limit.Short <= Math.Min(monitor.Value.W, monitor.Value.H);

        private static bool HasKnownMonitor((int W, int H)? monitor) =>
            monitor.HasValue && monitor.Value.W > 0 && monitor.Value.H > 0;

        internal static (int W, int H) PredictWindowsOutput((int W, int H) frame, (int W, int H) limit)
            => RecordingResolutionGuard.PredictWindowsOutput(frame.W, frame.H,
                RecordingResolutionGuard.NormalizeCap(limit.W), RecordingResolutionGuard.NormalizeCap(limit.H));

        private static string Axis(int cap) => cap == 0 ? "∞" : cap.ToString();
        private static MenuItem Choice(string label, string group, bool check) => new()
        {
            Header = label, ToggleType = MenuItemToggleType.Radio, GroupName = group, IsChecked = check
        };
        private static MenuItem Caption(string text) => new() { Header = text, IsEnabled = false, Classes = { "header" } };
    }
}
