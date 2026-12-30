using System;
using System.Threading.Tasks;
using Xunit;

namespace Prisc.Shared.Tests;

public sealed class ClipboardPermissionTests
{
    private sealed class Handle : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TrayUploadReadsOneSnapshotOrCancelsBeforeAnyContentRead(bool available)
    {
        var handle = new Handle();
        int opened = 0, image = 0, text = 0;
        var seen = ClipboardImpl.TakeUploadSnapshot(() => { opened++; return available ? handle : null; },
            h => { Assert.Same(handle, h); Assert.False(h.Disposed); image++; return null; },
            h => { Assert.Same(handle, h); Assert.False(h.Disposed); text++; return "Ёж №6"; });
        Assert.Equal(1, opened);
        Assert.Equal(available ? 1 : 0, image);
        Assert.Equal(available ? 1 : 0, text);
        Assert.Equal(available, handle.Disposed);
        Assert.Equal(available, seen.available);
        Assert.Equal(available ? "Ёж №6" : null, seen.text);
    }

    [Fact]
    public async Task BackgroundDoesNotAttemptToOpenOrReadClipboard()
    {
        int opens = 0;
        var result = await ClipboardAccessRetry.OpenAsync(() => false, () => { opens++; return new Handle(); },
            () => Task.CompletedTask, 10);
        Assert.Null(result);
        Assert.Equal(0, opens);
        // Actual shared entry points must short-circuit before either Win32 or Avalonia access.
        Assert.False(await ClipboardImpl.SetClipboardText(null, "Привет 🌎", () => false));
        Assert.Null(await ClipboardImpl.GetClipboardText(null, () => false));
        Assert.False(await ClipboardImpl.SetClipboardCanvasData(null, null, null, () => false));
        Assert.False(await ClipboardImpl.SetClipboardCanvasData(null, null, null, null, null, () => false));
        Assert.False(await ClipboardImpl.SetClipboardImage(null, null, () => false));
        Assert.False(await ClipboardImpl.SetClipboardFiles(null, null, () => false, "not-a-real-file"));
        var read = await ClipboardImpl.GetClipboardCanvasData(null, () => false);
        Assert.Null(read.bitmap);
        Assert.Null(read.canvasData);
    }

    [Fact]
    public async Task BusyThenAltTabCancelsBeforeAnotherNativeOpen()
    {
        bool foreground = true;
        int opens = 0, waits = 0;
        var result = await ClipboardAccessRetry.OpenAsync<Handle>(() => foreground,
            () => { opens++; return null; },
            () => { waits++; foreground = false; return Task.CompletedTask; }, 10);
        Assert.Null(result);
        Assert.Equal(1, opens);
        Assert.Equal(1, waits);
    }

    [Fact]
    public async Task SuccessfullyOpenedButRevokedClosesHandleWithoutExposingIt()
    {
        bool foreground = true;
        var handle = new Handle();
        var result = await ClipboardAccessRetry.OpenAsync(() => foreground,
            () => { foreground = false; return handle; }, () => Task.CompletedTask, 10);
        Assert.Null(result);
        Assert.True(handle.Disposed);
    }

    [Fact]
    public async Task BusyButStillActiveRetriesAndReturnsSuccessfulHandle()
    {
        int opens = 0, waits = 0;
        var handle = new Handle();
        var result = await ClipboardAccessRetry.OpenAsync(() => true,
            () => ++opens == 3 ? handle : null,
            () => { waits++; return Task.CompletedTask; }, 10);
        Assert.Same(handle, result);
        Assert.False(handle.Disposed);
        Assert.Equal(3, opens);
        Assert.Equal(2, waits);
        result.Dispose();
        Assert.True(handle.Disposed);
    }

    [Fact]
    public async Task BusyRetryIsBounded()
    {
        int opens = 0, waits = 0;
        var result = await ClipboardAccessRetry.OpenAsync<Handle>(() => true,
            () => { opens++; return null; },
            () => { waits++; return Task.CompletedTask; }, 10);
        Assert.Null(result);
        Assert.Equal(10, opens);
        Assert.Equal(9, waits);
    }
}
