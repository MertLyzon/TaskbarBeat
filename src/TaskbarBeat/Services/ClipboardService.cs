using System.Runtime.InteropServices;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

internal interface IClipboardBackend
{
    bool OpenClipboard(IntPtr hWndNewOwner);
    bool CloseClipboard();
    bool EmptyClipboard();
    IntPtr SetClipboardData(uint uFormat, IntPtr hMem);
    IntPtr GetClipboardData(uint uFormat);
    IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);
    IntPtr GlobalLock(IntPtr hMem);
    bool GlobalUnlock(IntPtr hMem);
    IntPtr GlobalFree(IntPtr hMem);
    bool IsWindow(IntPtr hWnd);
    void Sleep(int milliseconds);
}

internal sealed class Win32ClipboardBackend : IClipboardBackend
{
    public static readonly Win32ClipboardBackend Instance = new();

    public bool OpenClipboard(IntPtr hWndNewOwner) => NativeMethods.OpenClipboard(hWndNewOwner);
    public bool CloseClipboard() => NativeMethods.CloseClipboard();
    public bool EmptyClipboard() => NativeMethods.EmptyClipboard();
    public IntPtr SetClipboardData(uint uFormat, IntPtr hMem) => NativeMethods.SetClipboardData(uFormat, hMem);
    public IntPtr GetClipboardData(uint uFormat) => NativeMethods.GetClipboardData(uFormat);
    public IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes) => NativeMethods.GlobalAlloc(uFlags, dwBytes);
    public IntPtr GlobalLock(IntPtr hMem) => NativeMethods.GlobalLock(hMem);
    public bool GlobalUnlock(IntPtr hMem) => NativeMethods.GlobalUnlock(hMem);
    public IntPtr GlobalFree(IntPtr hMem) => NativeMethods.GlobalFree(hMem);
    public bool IsWindow(IntPtr hWnd) => NativeMethods.IsWindow(hWnd);
    public void Sleep(int milliseconds) => Thread.Sleep(milliseconds);
}

/// <summary>
/// Thread-safe, retry-enabled Win32 clipboard helper that avoids WPF OLE Clipboard crashes,
/// freezes under clipboard contention, and native memory leaks.
/// </summary>
public static class ClipboardService
{
    private static readonly object CopyLock = new();

    public static string FormatTrackText(MediaSessionInfo info)
        => info.HasTitle ? FormatTrackText(info.Title, info.Artist) : string.Empty;

    public static string FormatTrackText(string? title, string? artist)
    {
        string cleanTitle = Sanitize(title).Trim();
        if (cleanTitle.Length == 0) return string.Empty;

        string cleanArtist = Sanitize(artist).Trim();
        return cleanArtist.Length == 0
            ? cleanTitle
            : $"{cleanTitle} - {cleanArtist}";
    }

    public static bool TrySetText(
        string? text,
        IntPtr ownerHwnd = default,
        int maxAttempts = 10,
        int retryDelayMs = 15)
        => TrySetText(text, Win32ClipboardBackend.Instance, ownerHwnd, maxAttempts, retryDelayMs);

    internal static bool TrySetText(
        string? text,
        IClipboardBackend backend,
        IntPtr ownerHwnd = default,
        int maxAttempts = 10,
        int retryDelayMs = 15)
    {
        if (string.IsNullOrEmpty(text)) return false;

        string sanitized = Sanitize(text);
        if (sanitized.Length == 0) return false;

        int attempts = Math.Max(1, maxAttempts);
        int delay = Math.Max(0, retryDelayMs);

        lock (CopyLock)
        {
            IntPtr safeOwner = (ownerHwnd != IntPtr.Zero && SafeIsWindow(backend, ownerHwnd))
                ? ownerHwnd
                : IntPtr.Zero;

            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                bool opened = false;
                IntPtr hGlobal = IntPtr.Zero;
                bool locked = false;
                bool ownershipTransferred = false;

                try
                {
                    if (!backend.OpenClipboard(safeOwner))
                    {
                        if (attempt < attempts && delay > 0) backend.Sleep(delay);
                        continue;
                    }
                    opened = true;

                    if (!backend.EmptyClipboard())
                    {
                        if (attempt < attempts && delay > 0) backend.Sleep(delay);
                        continue;
                    }

                    // Allocate UTF-16 buffer including null terminator.
                    char[] chars = new char[sanitized.Length + 1];
                    sanitized.CopyTo(0, chars, 0, sanitized.Length);
                    UIntPtr byteCount = new((uint)(chars.Length * sizeof(char)));

                    hGlobal = backend.GlobalAlloc(NativeMethods.GMEM_MOVEABLE | NativeMethods.GMEM_ZEROINIT, byteCount);
                    if (hGlobal == IntPtr.Zero)
                    {
                        LoggerService.Warn("Clipboard copy failed: GlobalAlloc returned null.");
                        return false;
                    }

                    IntPtr target = backend.GlobalLock(hGlobal);
                    if (target == IntPtr.Zero)
                    {
                        LoggerService.Warn("Clipboard copy failed: GlobalLock returned null.");
                        return false;
                    }
                    locked = true;

                    Marshal.Copy(chars, 0, target, chars.Length);
                    backend.GlobalUnlock(hGlobal);
                    locked = false;

                    if (backend.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                    {
                        LoggerService.Warn("Clipboard copy failed: SetClipboardData returned null.");
                        return false;
                    }

                    // OS now owns hGlobal; never free it after SetClipboardData succeeds.
                    ownershipTransferred = true;
                    return true;
                }
                catch (Exception ex)
                {
                    LoggerService.Warn($"Clipboard copy failed on attempt {attempt}: {ex.Message}");
                    return false;
                }
                finally
                {
                    if (locked && hGlobal != IntPtr.Zero)
                    {
                        try { backend.GlobalUnlock(hGlobal); } catch { }
                    }
                    if (!ownershipTransferred && hGlobal != IntPtr.Zero)
                    {
                        try { backend.GlobalFree(hGlobal); } catch { }
                    }
                    if (opened)
                    {
                        try { backend.CloseClipboard(); } catch { }
                    }
                }
            }

            LoggerService.Warn($"Clipboard copy failed: clipboard remained locked after {attempts} attempts.");
            return false;
        }
    }

    public static string? TryGetText(int maxAttempts = 5, int retryDelayMs = 10)
    {
        int attempts = Math.Max(1, maxAttempts);
        int delay = Math.Max(0, retryDelayMs);

        lock (CopyLock)
        {
            for (int attempt = 1; attempt <= attempts; attempt++)
            {
                bool opened = false;
                try
                {
                    if (!NativeMethods.OpenClipboard(IntPtr.Zero))
                    {
                        if (attempt < attempts && delay > 0) Thread.Sleep(delay);
                        continue;
                    }
                    opened = true;

                    IntPtr handle = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                    if (handle == IntPtr.Zero) return null;

                    IntPtr ptr = NativeMethods.GlobalLock(handle);
                    if (ptr == IntPtr.Zero) return null;

                    try
                    {
                        return Marshal.PtrToStringUni(ptr);
                    }
                    finally
                    {
                        NativeMethods.GlobalUnlock(handle);
                    }
                }
                catch (Exception ex)
                {
                    LoggerService.Warn($"Clipboard read failed: {ex.Message}");
                    return null;
                }
                finally
                {
                    if (opened)
                    {
                        try { NativeMethods.CloseClipboard(); } catch { }
                    }
                }
            }
            return null;
        }
    }

    private static bool SafeIsWindow(IClipboardBackend backend, IntPtr hWnd)
    {
        try { return backend.IsWindow(hWnd); }
        catch { return false; }
    }

    private static string Sanitize(string? value)
        => string.IsNullOrEmpty(value) ? string.Empty : value.Replace("\0", string.Empty, StringComparison.Ordinal);
}
