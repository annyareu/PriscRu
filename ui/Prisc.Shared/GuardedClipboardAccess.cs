using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Clowd.Clipboard;
using Clowd.Clipboard.Formats;

namespace Prisc;

// A retry is a new clipboard access attempt, not permission inherited from the first
// attempt. Remain on the caller's UI context; after an attempt succeeds, all use and
// disposal of its OS handle must happen on this same thread without another await.
internal static class ClipboardAccessRetry
{
    internal static async Task<T> OpenAsync<T>(Func<bool> permitted, Func<T> tryOpen,
        Func<Task> delay, int attempts) where T : class, IDisposable
    {
        for (var i = 0; i < attempts; i++) {
            if (!permitted())
                return null;
            var handle = tryOpen();
            if (handle != null) {
                bool accepted = false;
                try {
                    accepted = permitted();
                    return accepted ? handle : null;
                } finally {
                    if (!accepted)
                        handle.Dispose();
                }
            }
            if (i + 1 < attempts)
                await delay().ConfigureAwait(true);
        }
        return null;
    }
}

/// <summary>Clowd 1.1.4 retries OpenClipboard internally ten times without an access
/// predicate. This narrow adapter owns only Win32 open/read/write/close, retaining
/// Clowd's public format registry and inherited GDI bitmap selection/encoding, Unicode
/// text and file-drop converters. Explicit unsupervised calls still use the original
/// library. Reviewed against 2ccf29267d5dcbba9ce219542e84709033edb5b3 (MIT).</summary>
// The following adaptation of ClipboardHandle retains its MIT notice:
// Copyright 2021 Caelan Sayler
// Permission is hereby granted, free of charge, to any person obtaining a copy of
// this software and associated documentation files (the "Software"), to deal in the
// Software without restriction, including without limitation the rights to use, copy,
// modify, merge, publish, distribute, sublicense, and/or sell copies of the Software,
// and to permit persons to whom the Software is furnished to do so, subject to the
// following conditions:
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
// INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
// PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT
// HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
// CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE
// OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
[SupportedOSPlatform("windows")]
internal sealed class GuardedClipboardHandle : ClipboardHandleGdi
{
    private readonly Func<bool> _permitted;
    private bool _open;
    // Once EmptyClipboard succeeds, finish the synchronous multi-format copy as a
    // transaction; a focus change between its PNG/DIB/private formats must not leave
    // the clipboard empty or describing an incomplete copy. Guard the first mutation.
    private bool _cleared;

    private GuardedClipboardHandle(Func<bool> permitted) => _permitted = permitted;

    internal static GuardedClipboardHandle TryOpen(Func<bool> permitted)
    {
        if (!permitted())
            return null;
        var handle = new GuardedClipboardHandle(permitted);
        if (!permitted() || !OpenClipboard(ClipboardWindow.Handle))
            return null;
        handle._open = true;
        return handle;
    }

    private void EnsureOpen() {
        if (!_open)
            throw new ObjectDisposedException(nameof(GuardedClipboardHandle));
    }

    private void EnsurePermitted() {
        EnsureOpen();
        if (!_permitted())
            throw new OperationCanceledException("Clipboard window lost the foreground");
    }

    public override IEnumerable<ClipboardFormat> GetPresentFormats()
    {
        uint next = 0;
        while (true) {
            EnsurePermitted();
            next = EnumClipboardFormats(next);
            if (next == 0) {
                var error = Marshal.GetLastWin32Error();
                if (error != 0)
                    throw new Win32Exception(error);
                yield break;
            }
            // Preserve OS enumeration order: Clowd needs actual vs synthesized DIB order.
            yield return ClipboardFormat.GetFormatById(next);
        }
    }

    protected override T GetFormatObject<T>(uint format, IDataConverter<T> converter)
    {
        EnsurePermitted();
        var data = GetClipboardData(format);
        if (data == IntPtr.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return converter.ReadFromHGlobal(data);
    }

    public override void Empty()
    {
        EnsurePermitted();
        if (!EmptyClipboard())
            throw new Win32Exception();
        _cleared = true;
    }

    protected override void SetFormatObject<T>(uint format, T obj, IDataConverter<T> converter)
    {
        EnsureOpen();
        if (!_cleared)
            EnsurePermitted();
        // Convert first; a failed conversion or revoked permission must leave the
        // previous clipboard intact. The original converters allocate the same HGLOBALs.
        var data = converter.WriteToHGlobal(obj);
        if (data == IntPtr.Zero)
            throw new InvalidOperationException("Unable to copy data into global memory");
        try {
            if (!_cleared)
                Empty();
            if (SetClipboardData(format, data) == IntPtr.Zero)
                throw new Win32Exception();
            data = IntPtr.Zero; // ownership transfers to the system only on success
        } finally {
            if (data != IntPtr.Zero)
                GlobalFree(data);
        }
    }

    public override void Dispose()
    {
        if (!_open)
            return;
        _open = false;
        CloseClipboard();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr memory);
}
