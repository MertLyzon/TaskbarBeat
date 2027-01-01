using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using TaskbarBeat.Interop;

namespace TaskbarBeat.Services;

public enum LockKeyKind
{
    CapsLock,
    NumLock,
    ScrollLock
}

public enum GlobalHotkeyAction
{
    PlayPause,
    Previous,
    Next,
    ToggleFlyout,
    ToggleFloating
}

public sealed class GlobalInputHookService : IDisposable
{
    private readonly Dictionary<LockKeyKind, bool> _lastLockStates = new();
    private IntPtr _hookHandle;
    private NativeMethods.LowLevelKeyboardProc? _hookCallback;
    private bool _disposed;

    public bool EnableGlobalHotkeys { get; set; }
    public bool IsHookActive => _hookHandle != IntPtr.Zero;

    public event EventHandler<(LockKeyKind Key, bool IsOn)>? LockKeyToggled;
    public event EventHandler<int>? MediaKeyPressed;
    public event EventHandler<GlobalHotkeyAction>? GlobalHotkeyTriggered;

    public void SetHookActive(bool active)
    {
        if (_disposed) return;
        if (active)
        {
            Start();
        }
        else
        {
            Stop();
        }
    }

    public void Start()
    {
        if (_disposed || _hookHandle != IntPtr.Zero) return;

        try
        {
            _hookCallback = HookProc;
            using var currentProc = Process.GetCurrentProcess();
            using var module = currentProc.MainModule;
            IntPtr hMod = NativeMethods.GetModuleHandle(module?.ModuleName);
            _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _hookCallback, hMod, 0);
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Global keyboard hook could not be installed: {ex.Message}");
        }
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
        _hookCallback = null;
        _lastLockStates.Clear();
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
        {
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)info.vkCode;

            switch (vk)
            {
                case NativeMethods.VK_CAPITAL:
                    DispatchLockKey(LockKeyKind.CapsLock, vk);
                    break;
                case NativeMethods.VK_NUMLOCK:
                    DispatchLockKey(LockKeyKind.NumLock, vk);
                    break;
                case NativeMethods.VK_SCROLL:
                    DispatchLockKey(LockKeyKind.ScrollLock, vk);
                    break;
                case NativeMethods.VK_MEDIA_PLAY_PAUSE:
                case NativeMethods.VK_MEDIA_NEXT_TRACK:
                case NativeMethods.VK_MEDIA_PREV_TRACK:
                case NativeMethods.VK_MEDIA_STOP:
                    DispatchMediaKey(vk);
                    break;
                default:
                    if (EnableGlobalHotkeys && IsCtrlAltPressed())
                    {
                        var action = vk switch
                        {
                            NativeMethods.VK_SPACE => (GlobalHotkeyAction?)GlobalHotkeyAction.PlayPause,
                            NativeMethods.VK_LEFT => GlobalHotkeyAction.Previous,
                            NativeMethods.VK_RIGHT => GlobalHotkeyAction.Next,
                            NativeMethods.VK_M => GlobalHotkeyAction.ToggleFlyout,
                            NativeMethods.VK_F => GlobalHotkeyAction.ToggleFloating,
                            _ => null
                        };
                        if (action.HasValue)
                        {
                            DispatchHotkey(action.Value);
                        }
                    }
                    break;
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static bool IsCtrlAltPressed()
    {
        bool ctrl = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_CONTROL) & 0x8000) != 0;
        bool alt = (NativeMethods.GetAsyncKeyState(NativeMethods.VK_MENU) & 0x8000) != 0;
        return ctrl && alt;
    }

    private void DispatchLockKey(LockKeyKind kind, int vk)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;

        dispatcher.BeginInvoke(DispatcherPriority.Background, async () =>
        {
            await Task.Delay(35);
            if (_disposed) return;
            bool isOn = (NativeMethods.GetKeyState(vk) & 0x0001) != 0;
            // Suppress duplicate key-repeat spam when holding Caps/Num/Scroll Lock
            if (_lastLockStates.TryGetValue(kind, out bool prev) && prev == isOn)
            {
                return;
            }
            _lastLockStates[kind] = isOn;
            LockKeyToggled?.Invoke(this, (kind, isOn));
        });
    }

    private void DispatchMediaKey(int vk)
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_disposed) return;
            MediaKeyPressed?.Invoke(this, vk);
        });
    }

    private void DispatchHotkey(GlobalHotkeyAction action)
    {
        Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_disposed) return;
            GlobalHotkeyTriggered?.Invoke(this, action);
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
