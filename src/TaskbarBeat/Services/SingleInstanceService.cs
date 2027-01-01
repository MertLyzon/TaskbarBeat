using TaskbarBeat.Interop;

namespace TaskbarBeat.Services;

/// <summary>
/// Coordinates single-instance ownership and allows a second launch to wake the running
/// primary instance so it can bring its Settings window to the foreground.
/// </summary>
public sealed class SingleInstanceService : IDisposable
{
    public const string DefaultMutexName = @"Global\TaskbarBeat_SingleInstance_Mutex";
    public const string DefaultActivationEventName = @"Local\TaskbarBeat_ShowSettings_Event";

    private readonly string _activationEventName;
    private readonly Mutex? _mutex;
    private readonly bool _ownsMutex;
    private EventWaitHandle? _activationEvent;
    private RegisteredWaitHandle? _registeredWait;
    private bool _disposed;

    public bool IsPrimaryInstance { get; }
    public event EventHandler? ActivationRequested;

    public SingleInstanceService(
        string mutexName = DefaultMutexName,
        string activationEventName = DefaultActivationEventName)
    {
        _activationEventName = activationEventName;

        try
        {
            _mutex = new Mutex(initiallyOwned: true, mutexName, out bool createdNew);
            if (createdNew)
            {
                _ownsMutex = true;
                IsPrimaryInstance = true;
            }
            else
            {
                // Non-blocking ownership check recovers cleanly if a previous crash abandoned the mutex.
                try
                {
                    if (_mutex.WaitOne(0, exitContext: false))
                    {
                        _ownsMutex = true;
                        IsPrimaryInstance = true;
                    }
                    else
                    {
                        IsPrimaryInstance = false;
                    }
                }
                catch (AbandonedMutexException)
                {
                    _ownsMutex = true;
                    IsPrimaryInstance = true;
                }
            }
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"SingleInstanceService mutex init fallback: {ex.Message}");
            IsPrimaryInstance = true;
        }
    }

    public void StartListening()
    {
        if (!IsPrimaryInstance || _disposed || _activationEvent is not null) return;

        try
        {
            _activationEvent = new EventWaitHandle(
                initialState: false,
                EventResetMode.AutoReset,
                _activationEventName);
            _registeredWait = ThreadPool.RegisterWaitForSingleObject(
                _activationEvent,
                OnActivationSignaled,
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"SingleInstanceService failed to start activation listener: {ex.Message}");
        }
    }

    public bool TrySignalRunningInstance()
    {
        try
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
        }
        catch
        {
            // Non-fatal: foreground bump fallback still handles activation.
        }

        try
        {
            if (EventWaitHandle.TryOpenExisting(_activationEventName, out var existing))
            {
                using (existing)
                {
                    return existing.Set();
                }
            }
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"SingleInstanceService failed to signal running instance: {ex.Message}");
        }

        return false;
    }

    private void OnActivationSignaled(object? state, bool timedOut)
    {
        if (_disposed || timedOut) return;
        ActivationRequested?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_registeredWait is not null)
        {
            try { _registeredWait.Unregister(null); } catch { }
            _registeredWait = null;
        }

        if (_activationEvent is not null)
        {
            try { _activationEvent.Dispose(); } catch { }
            _activationEvent = null;
        }

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try { _mutex.ReleaseMutex(); } catch { }
            }
            try { _mutex.Dispose(); } catch { }
        }
    }
}
