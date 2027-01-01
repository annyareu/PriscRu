using System;
using System.IO;
using Avalonia.Interactivity;
using Avalonia.Media;
using Prisc.Localization;
using Prisc.UI.Dialogs.ColorPicker;
using Prisc.UI.Helpers;

namespace Prisc.UI
{
    public partial class EditorWindow
    {
        private Color? _regionManualFill;

        private void InitImageRegionControls()
        {
            InitRegionAppearance();
            drawingCanvas.PropertyChanged += (_, e) =>
            {
                if (e.Property != Prisc.Drawing.DrawingCanvas.ImageRegionReadyProperty || drawingCanvas.ImageRegionReady)
                    return;
                _regionManualFill = null;
                regionAutoFill.IsChecked = true;
                regionFillSwatch.Background = Brushes.White;
            };
        }

        private void RegionCopy_Click(object sender, RoutedEventArgs e) => ApplyRegion(false);
        private void RegionCut_Click(object sender, RoutedEventArgs e) => ApplyRegion(true);
        private void RegionCancel_Click(object sender, RoutedEventArgs e)
        {
            drawingCanvas.CancelCurrentOperation();
            drawingCanvas.Focus();
        }

        private async void RegionFill_Click(object sender, RoutedEventArgs e)
        {
            if (!drawingCanvas.ImageRegionReady)
                return;
            try
            {
                var initial = _regionManualFill ?? drawingCanvas.SuggestImageRegionFill();
                var dialog = new ColorDialog(initial, true);
                if (await dialog.ShowAsync(this) != true || !drawingCanvas.ImageRegionReady)
                    return;
                // This is a covering layer, therefore opaque (a translucent fill would reveal
                // the original pixels which were meant to be removed).
                var selected = dialog.SelectedColor;
                _regionManualFill = Color.FromRgb(selected.R, selected.G, selected.B);
                regionFillSwatch.Background = new SolidColorBrush(_regionManualFill.Value);
                regionAutoFill.IsChecked = false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error, Loc.T("Region_ColorFailed"),
                    Loc.T("Region_ActionFailed"));
            }
        }

        private async void ApplyRegion(bool cut)
        {
            if (!HasClipboardKeyboardFocus || !drawingCanvas.ImageRegionReady)
                return;
            var path = Path.Combine(Path.GetDirectoryName(_session.FilePath), Guid.NewGuid().ToString() + ".png");
            try
            {
                Color? fill = cut && regionAutoFill.IsChecked == false ? _regionManualFill ?? Colors.White : null;
                if (drawingCanvas.ApplyImageRegion(path, cut, fill))
                    drawingCanvas.Focus();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error,
                    Loc.T("Region_ActionFailedDetail"), Loc.T("Region_ActionFailed"));
            }
        }
    }
}
