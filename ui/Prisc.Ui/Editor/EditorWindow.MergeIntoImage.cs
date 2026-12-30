using System;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Prisc.Drawing;
using Prisc.Drawing.Graphics;
using Prisc.Localization;
using Prisc.UI.Helpers;

namespace Prisc.UI;

public partial class EditorWindow
{
    private void InitMergeIntoImageMenu() =>
        AttachMergeIntoImageMenu(drawingCanvas, () => OriginalImage, MergeIntoImage_Click);

    internal static MenuItem AttachMergeIntoImageMenu(DrawingCanvas canvas, Func<GraphicImage> sourceProvider,
        EventHandler<RoutedEventArgs> click)
    {
        if (canvas.ContextMenu is not { } menu)
            return null;

        var item = new MenuItem { Header = EditorText.T("Extra_MergeIntoImage") };
        // Existing context menu, immediately after Delete/Delete All. No new toolbar mode.
        menu.Items.Insert(4, item);
        ToolTip.SetShowOnDisabled(item, true);
        menu.Opened += (_, _) =>
        {
            item.Header = EditorText.T("Extra_MergeIntoImage");
            var selected = canvas.GraphicsList.SelectedItems;
            var source = sourceProvider();
            item.IsVisible = selected.Length == 1 && selected[0] != source;
            var blocked = canvas.CheckMergeIntoImage(source);
            item.IsEnabled = blocked == ImageMergeBlock.None;
            ToolTip.SetTip(item, EditorText.T("Extra_MergeIntoImage_" + blocked));
        };
        item.Click += click;
        return item;
    }

    private async void MergeIntoImage_Click(object sender, RoutedEventArgs e)
    {
        string path = Path.Combine(Path.GetDirectoryName(_session.FilePath)!, Guid.NewGuid().ToString() + ".png");
        try
        {
            var result = drawingCanvas.MergeIntoImage(OriginalImage, path);
            if (result != ImageMergeBlock.None)
                await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Information,
                    EditorText.T("Extra_MergeIntoImage_" + result), EditorText.T("Extra_MergeIntoImage"));
            else
                drawingCanvas.Focus();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            await NiceDialog.ShowNoticeAsync(this, NiceDialogIcon.Error,
                EditorText.T("Extra_MergeIntoImage_Failed"), EditorText.T("Extra_MergeIntoImage"));
        }
    }
}
