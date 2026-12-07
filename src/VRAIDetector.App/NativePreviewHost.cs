using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>A child HWND owned by Avalonia. libobs renders directly into it on Windows.</summary>
public sealed class NativePreviewHost : NativeControlHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private readonly IMediaEngine _media;
    private nint _hwnd;

    /// <summary>The window libobs is drawing the preview into. Avalonia destroys a replaced host only after the new one
    /// was created, and DetachPreview is global, so only the host that owns the current preview may detach it.</summary>
    private static nint s_previewOwner;

    /// <summary>Set when Windows refused the child window Avalonia hosts the preview in. Studio then shows a message
    /// instead of the preview; the game is still captured and can still be streamed and recorded.</summary>
    public static bool Unavailable { get; set; }

    /// <summary>Avalonia's error when it can't create the child window for a native control host.</summary>
    public static bool IsHostFailure(Exception ex) =>
        ex is InvalidOperationException && ex.Message.Contains("native control host", StringComparison.OrdinalIgnoreCase);

    public NativePreviewHost(IMediaEngine media)
    {
        _media = media;
        ClipToBounds = true;
        SizeChanged += (_, _) => Resize();
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Native preview requires Windows.");
        var (width, height) = PixelSize();
        _hwnd = CreateWindowExW(0, "STATIC", "", WsChild | WsVisible, 0, 0,
            width, height,
            parent.Handle, nint.Zero, nint.Zero, nint.Zero);
        if (_hwnd == nint.Zero)
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            _media.AttachPreview(_hwnd, width, height);
            s_previewOwner = _hwnd;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or ObjectDisposedException)
        {
            // The window stays empty instead of taking the whole page (or app) down; the reason is in the log history.
            PreviewFailed?.Invoke(ex.Message);
        }
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        try { if (_hwnd != nint.Zero && s_previewOwner == _hwnd) { _media.DetachPreview(); s_previewOwner = nint.Zero; } }
        finally
        {
            if (_hwnd != nint.Zero && OperatingSystem.IsWindows()) DestroyWindow(_hwnd);
            _hwnd = nint.Zero;
        }
    }

    /// <summary>Raised when libobs couldn't draw the preview into this window.</summary>
    public static event Action<string>? PreviewFailed;

    private void Resize()
    {
        if (_hwnd == nint.Zero || !OperatingSystem.IsWindows() || s_previewOwner != _hwnd) return;
        var (width, height) = PixelSize();
        MoveWindow(_hwnd, 0, 0, width, height, true);
        _media.ResizePreview(width, height);
    }

    private (int Width, int Height) PixelSize()
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        return (Math.Max(1, (int)Math.Round(Bounds.Width * scale)),
            Math.Max(1, (int)Math.Round(Bounds.Height * scale)));
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(int exStyle, string className, string windowName,
        int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveWindow(nint hwnd, int x, int y, int width, int height, [MarshalAs(UnmanagedType.Bool)] bool repaint);
}
