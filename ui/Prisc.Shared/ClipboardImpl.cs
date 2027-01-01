#pragma warning disable CS0618 // Type or member is obsolete
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Clowd.Clipboard;
using AvaBitmap = Avalonia.Media.Imaging.Bitmap;

namespace Prisc;

public static class ClipboardImpl
{
    // §2.11 glue invariants: custom clipboard format carries UTF-8 JSON bytes of GraphicBase[]
    // (GraphicsSerializer); images travel as PNG bytes (decision table #51).
    //
    // Both identifiers must be spelled the way the target platform expects, because
    // DataFormat.CreateBytesPlatformFormat passes them to the OS verbatim — macOS wants a UTI,
    // everyone else wants a mime type. Getting this wrong is silent: writing "image/png" on macOS
    // publishes an NSPasteboard type literally named "image/png" that no other app looks for,
    // which is why copy appeared to do nothing there. The canvas identifier is a valid UTI on
    // every platform (macOS rejects a pasteboard item carrying a malformed type), and clipboard
    // contents are transient so there is no older-build wire format to preserve.
    private const string CANVAS_CLIPBOARD_FORMAT = "com.prisc.canvas-graphics";
    private const string EXACT_SELECTION_FORMAT = "com.prisc.selection-png";
    private static readonly DataFormat<byte[]> exactSelectionDataFormat = DataFormat.CreateBytesPlatformFormat(EXACT_SELECTION_FORMAT);
    private static readonly string PNG_CLIPBOARD_FORMAT = OperatingSystem.IsMacOS() ? "public.png" : "image/png";

    // These stay "Platform" (rather than "Application") formats so the identifier reaches the OS
    // unprefixed — an Application format would prepend a per-backend app prefix and stop other
    // applications from recognizing the data.
    private static readonly DataFormat<byte[]> canvasDataFormat =
        DataFormat.CreateBytesPlatformFormat(CANVAS_CLIPBOARD_FORMAT);

    private static readonly DataFormat<byte[]> pngDataFormat =
        DataFormat.CreateBytesPlatformFormat(PNG_CLIPBOARD_FORMAT);

    // Deliberately not DataFormat.Bitmap on the write side, even though it maps to these same
    // identifiers: that format is served lazily, so the backend re-encodes the Avalonia bitmap
    // whenever the OS gets around to asking for the value. Anything that disposes the bitmap
    // before then (every caller here does) yields a zero-byte image on the clipboard. Handing
    // over bytes we encoded ourselves has no lifetime dependency. Reading is safe either way, so
    // the read path does use DataFormat.Bitmap.
    //
    // Known gap vs the Rust capture overlay: arboard writes public.tiff on macOS (it builds an
    // NSImage and calls writeObjects:), we write public.png. Every modern macOS app accepts PNG,
    // but a legacy TIFF-only app will not see the image, and an app that publishes only
    // public.tiff will not be readable here. Closing that would need native NSBitmapImageRep
    // interop, since neither Avalonia nor SkiaSharp can encode TIFF.

    [SupportedOSPlatform("windows")]
    private static readonly ClipboardFormat<byte[]> canvasFormat;
    private static readonly ClipboardFormat<byte[]> exactSelectionFormat;

    static ClipboardImpl()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            exactSelectionFormat = ClipboardFormat.CreateCustomFormat(EXACT_SELECTION_FORMAT, new global::Clowd.Clipboard.Formats.BytesDataConverter());
            canvasFormat = ClipboardFormat.CreateCustomFormat(CANVAS_CLIPBOARD_FORMAT, new global::Clowd.Clipboard.Formats.BytesDataConverter());
        }
    }

    // An editor or deferred action can revoke clipboard access while an OS open or
    // file lookup is awaiting. The supplied guard is rechecked on its original
    // (UI) context immediately before each read/write. Explicit callers that have
    // no editable window (capture Copy, deliberate tray actions) keep their own authorization.
    private static bool Permitted(Func<bool> canAccess) => canAccess?.Invoke() ?? true;

    [SupportedOSPlatform("windows")]
    private static async Task<ClipboardHandleGdi> OpenClipboardAsync(Func<bool> canAccess)
        => canAccess == null ? await ClipboardGdi.OpenAsync().ConfigureAwait(false) :
            await ClipboardAccessRetry.OpenAsync(canAccess, () => GuardedClipboardHandle.TryOpen(canAccess),
                () => Task.Delay(100), 10).ConfigureAwait(true);

    public static async Task<bool> SetClipboardCanvasData(IClipboard clipboard, AvaBitmap bitmap, byte[] canvasData, Func<bool> canAccess = null)
    {
        if (!Permitted(canAccess))
            return false;
        using var ms = new MemoryStream();
        bitmap.Save(ms);
        if (!Permitted(canAccess))
            return false;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null)
                return false;
            ms.Position = 0;
            using var gdi = new Bitmap(ms);
            if (!Permitted(canAccess))
                return false;
            try {
                handle.SetImage(gdi);
                handle.SetFormat(canvasFormat, canvasData);
                return true;
            } catch (OperationCanceledException) when (!Permitted(canAccess)) { return false; }
        } else {
            if (clipboard == null || !Permitted(canAccess))
                return false;

            var item = new DataTransferItem();
            item.Set(pngDataFormat, ms.ToArray());
            item.Set(canvasDataFormat, canvasData);
            using var data = new DataTransfer();
            data.Add(item);
            await clipboard.SetDataAsync(data).ConfigureAwait(canAccess != null);
        }
        return true;
    }

    /// <summary>
    /// The image editor's Copy through a save preset: <paramref name="pngBytes"/> (the preset's
    /// result, re-encoded as PNG so every app can paste it) as the image, Prisc's own graphics
    /// (<paramref name="canvasData"/>) so pasting back into an editor keeps the layers, and, when
    /// <paramref name="filePath"/> is given, the preset's encoded file itself as a file-drop entry —
    /// what Explorer, Finder, Discord and Slack paste, so they get the compressed file rather than
    /// a fresh PNG of the pixels. One clipboard write, so every format describes the same copy.
    /// </summary>
    /// <param name="clipboard">The clipboard of a live top-level; unused on Windows.</param>
    /// <param name="storage">Resolves <paramref name="filePath"/> off Windows; unused on Windows.</param>
    public static async Task<bool> SetClipboardCanvasData(IClipboard clipboard, IStorageProvider storage, byte[] pngBytes,
        byte[] canvasData, string filePath, Func<bool> canAccess = null, byte[] exactSelectionPng = null)
    {
        if (!Permitted(canAccess))
            return false;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null)
                return false;
            using var ms = new MemoryStream(pngBytes);
            using var gdi = new Bitmap(ms);
            if (!Permitted(canAccess))
                return false;
            try {
                handle.SetImage(gdi);
                handle.SetFormat(canvasFormat, canvasData);
                if (exactSelectionPng != null)
                    handle.SetFormat(exactSelectionFormat, exactSelectionPng);
                if (!String.IsNullOrEmpty(filePath))
                    handle.SetFileDropList(new[] { filePath });
                return true;
            } catch (OperationCanceledException) when (!Permitted(canAccess)) { return false; }
        }

        if (clipboard == null)
            return false;

        var item = new DataTransferItem();
        item.Set(pngDataFormat, pngBytes);
        item.Set(canvasDataFormat, canvasData);
        if (exactSelectionPng != null)
            item.Set(exactSelectionDataFormat, exactSelectionPng);
        if (!String.IsNullOrEmpty(filePath) && storage != null) {
            var file = await storage.TryGetFileFromPathAsync(filePath).ConfigureAwait(canAccess != null);
            if (file != null)
                item.SetFile(file);
        }

        using var data = new DataTransfer();
        data.Add(item);
        if (!Permitted(canAccess))
            return false;
        await clipboard.SetDataAsync(data).ConfigureAwait(canAccess != null);
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static AvaBitmap ReadWindowsBitmap(ClipboardHandleGdi handle)
    {
        if (!handle.ContainsImage())
            return null;
        using var gdi = handle.GetImage();
        var bitmapData = gdi.LockBits(
            new Rectangle(0, 0, gdi.Width, gdi.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppPArgb);
        try {
            return new AvaBitmap(
                Avalonia.Platform.PixelFormat.Bgra8888,
                Avalonia.Platform.AlphaFormat.Premul,
                bitmapData.Scan0,
                new Avalonia.PixelSize(bitmapData.Width, bitmapData.Height),
                new Avalonia.Vector(gdi.HorizontalResolution, gdi.VerticalResolution),
                bitmapData.Stride);
        } finally {
            gdi.UnlockBits(bitmapData);
        }
    }

    /// <summary>A deliberate "Upload clipboard" tray click takes one immediate snapshot.
    /// No waiting for another application's next copy; both formats come from the same
    /// Win32 lock. The network operation receives only the completed snapshot.</summary>
    [SupportedOSPlatform("windows")]
    public static (bool available, AvaBitmap bitmap, string text) TakeExplicitUploadSnapshot() =>
        TakeUploadSnapshot(() => GuardedClipboardHandle.TryOpen(() => true), ReadWindowsBitmap,
            handle => handle.ContainsText() ? handle.GetText() : null);

    internal static (bool available, AvaBitmap bitmap, string text) TakeUploadSnapshot<T>(
        Func<T> openNow, Func<T, AvaBitmap> image, Func<T, string> text) where T : class, IDisposable
    {
        using var handle = openNow();
        if (handle == null)
            return (false, null, null);
        AvaBitmap bitmap = null;
        try { bitmap = image(handle); }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        return (true, bitmap, bitmap == null ? text(handle) : null);
    }

    public static async Task<(AvaBitmap bitmap, byte[] canvasData)> GetClipboardCanvasData(IClipboard clipboard, Func<bool> canAccess = null, bool preferExactSelection = false)
    {
        if (!Permitted(canAccess))
            return (null, null);
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null || !Permitted(canAccess))
                return (null, null);
            byte[] clipGraphics = null;
            AvaBitmap clipImage = null;
            // Each format is independent: a malformed/stale private graphics format must not
            // discard an otherwise valid bitmap, nor a bad bitmap discard valid editable data.
            try {
                if (Permitted(canAccess) && handle.ContainsFormat(canvasFormat))
                    clipGraphics = handle.GetFormatBytes(canvasFormat);
            } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }

            try {
                if (preferExactSelection && Permitted(canAccess) && handle.ContainsFormat(exactSelectionFormat))
                    clipImage = DecodeExactSelection(handle.GetFormatBytes(exactSelectionFormat));
            } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            try {
                if (clipImage == null && Permitted(canAccess))
                    clipImage = ReadWindowsBitmap(handle);
            } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }

            return (clipImage, clipGraphics);
        } else {
            if (clipboard == null)
                return (null, null);

            byte[] clipGraphics = null;
            AvaBitmap clipImage = null;

            try {
                using var data = await clipboard.TryGetDataAsync().ConfigureAwait(canAccess != null);
                if (data != null && Permitted(canAccess)) {
                    try {
                        if (data.Contains(canvasDataFormat) && Permitted(canAccess))
                            clipGraphics = await data.TryGetValueAsync(canvasDataFormat).ConfigureAwait(canAccess != null);
                    } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    // Fetch the bitmap even when private JSON is present; its validity (including
                    // referenced files) is checked by the receiving editor, which may need fallback.
                    try {
                        if (preferExactSelection && Permitted(canAccess) && data.Contains(exactSelectionDataFormat))
                            clipImage = DecodeExactSelection(await data.TryGetValueAsync(exactSelectionDataFormat).ConfigureAwait(canAccess != null));
                    } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                    try {
                        if (clipImage == null && data.Contains(DataFormat.Bitmap) && Permitted(canAccess))
                            clipImage = await data.TryGetValueAsync(DataFormat.Bitmap).ConfigureAwait(canAccess != null);
                    } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                }
            } catch {; }

            return (clipImage, clipGraphics);
        }
    }

    private static AvaBitmap DecodeExactSelection(byte[] png)
    {
        if (png == null || png.Length == 0) return null;
        using var stream = new MemoryStream(png, writable: false);
        return new AvaBitmap(stream);
    }

    public static async Task<bool> SetClipboardImage(IClipboard clipboard, byte[] pngBytes, Func<bool> canAccess = null)
    {
        if (!Permitted(canAccess))
            return false;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null)
                return false;
            using var ms = new MemoryStream(pngBytes);
            using var gdi = new Bitmap(ms);
            if (!Permitted(canAccess))
                return false;
            try { handle.SetImage(gdi); return true; }
            catch (OperationCanceledException) when (!Permitted(canAccess)) { return false; }
        } else {
            if (clipboard == null || !Permitted(canAccess))
                return false;

            using var data = new DataTransfer();
            data.Add(DataTransferItem.Create(pngDataFormat, pngBytes));
            await clipboard.SetDataAsync(data).ConfigureAwait(canAccess != null);
        }
        return true;
    }

    /// <summary>
    /// Puts <paramref name="paths"/> on the clipboard as a file-drop list, so pasting into
    /// Explorer/Finder copies the files and pasting into Discord, Slack or Teams attaches them —
    /// what "Copy file to clipboard" after a video render means. On Windows this is CF_HDROP
    /// through the GDI handle, for the same reason the image path takes it: the Avalonia backend
    /// serves its values lazily, so it must stay the owner of the data. Everywhere else the files
    /// travel as Avalonia storage items, one <see cref="DataTransferItem"/> each (the shape every
    /// receiving app expects of a multi-file drag).
    /// </summary>
    /// <param name="clipboard">The clipboard of a live top-level; unused on Windows.</param>
    /// <param name="storage">The storage provider the paths are resolved through; unused on
    /// Windows. Null (or a path it cannot resolve) means nothing is copied.</param>
    /// <param name="paths">Full paths of files that exist. An empty list is a no-op — the
    /// clipboard is never cleared over nothing.</param>
    public static Task SetClipboardFiles(IClipboard clipboard, IStorageProvider storage, params string[] paths)
        => SetClipboardFiles(clipboard, storage, null, paths);

    public static async Task<bool> SetClipboardFiles(IClipboard clipboard, IStorageProvider storage, Func<bool> canAccess, params string[] paths)
    {
        if (paths == null || paths.Length == 0 || !Permitted(canAccess))
            return false;

        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null || !Permitted(canAccess))
                return false;
            try { handle.SetFileDropList(paths); return true; }
            catch (OperationCanceledException) when (!Permitted(canAccess)) { return false; }
        }

        if (clipboard == null || storage == null)
            return false;

        using var data = new DataTransfer();
        foreach (var path in paths) {
            if (!Permitted(canAccess))
                return false;
            var file = await storage.TryGetFileFromPathAsync(path).ConfigureAwait(canAccess != null);
            if (file != null)
                data.Add(DataTransferItem.CreateFile(file));
        }

        if (data.Items.Count == 0 || !Permitted(canAccess))
            return false;

        await clipboard.SetDataAsync(data).ConfigureAwait(canAccess != null);
        return true;
    }

    public static async Task<string[]> GetClipboardFilePaths(IClipboard clipboard, Func<bool> canAccess = null)
    {
        if (!Permitted(canAccess))
            return null;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null || !Permitted(canAccess))
                return null;
            var paths = handle.GetFileDropList();
            return Permitted(canAccess) ? paths : null;
        }
        if (clipboard == null || !Permitted(canAccess))
            return null;
        var files = await clipboard.TryGetFilesAsync().ConfigureAwait(canAccess != null);
        return Permitted(canAccess) ? files?.Select(f => f.TryGetLocalPath()).ToArray() : null;
    }

    public static async Task<string> GetClipboardText(IClipboard clipboard, Func<bool> canAccess = null)
    {
        if (!Permitted(canAccess))
            return null;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null || !Permitted(canAccess))
                return null;
            // Clowd.GetText reads CF_UNICODETEXT. Keep its exact converter; no ANSI or
            // byte/string reinterpretation. Recheck permission after a potentially slow read.
            var text = handle.GetText();
            return Permitted(canAccess) ? text : null;
        }
        if (clipboard == null || !Permitted(canAccess))
            return null;
        var result = await clipboard.TryGetTextAsync().ConfigureAwait(canAccess != null);
        return Permitted(canAccess) ? result : null;
    }

    public static async Task<bool> SetClipboardText(IClipboard clipboard, string text, Func<bool> canAccess = null)
    {
        if (!Permitted(canAccess))
            return false;
        if (OperatingSystem.IsWindowsVersionAtLeast(6, 1)) {
            using var handle = await OpenClipboardAsync(canAccess).ConfigureAwait(canAccess != null);
            if (handle == null || !Permitted(canAccess))
                return false;
            try { handle.SetText(text); return true; }
            catch (OperationCanceledException) when (!Permitted(canAccess)) { return false; }
        } else {
            if (clipboard == null || !Permitted(canAccess))
                return false;

            await clipboard.SetTextAsync(text).ConfigureAwait(canAccess != null);
        }
        return true;
    }
}
