using System.Windows.Threading;
using NAudio.Wave;

namespace TaskbarBeat.Services;

public sealed class AudioVisualizerService : IDisposable
{
    private const int MaxReconnectAttempts = 4;

    private readonly object _sync = new();
    private readonly float[] _latestBands = new float[SpectrumAnalyzer.DefaultBandCount];
    private readonly float[] _smoothedBands = new float[SpectrumAnalyzer.DefaultBandCount];
    private readonly float[] _monoBuffer = new float[SpectrumAnalyzer.FftSize * 4];
    private readonly float[] _sharedFrame = new float[SpectrumAnalyzer.DefaultBandCount];
    private readonly List<Action<float[]>> _consumers = [];

    private DispatcherTimer? _frameTimer;
    private WasapiLoopbackCapture? _capture;
    private CancellationTokenSource? _reconnectCts;
    private long _lastAudioTickMs;
    private double _sensitivity = 1.25;
    private int _reconnectAttempts;
    private bool _enabled;
    private bool _isPlaying;
    private bool _disposed;

    public int BandCount => _latestBands.Length;
    public int ActiveConsumerCount => _consumers.Count;

    public void RegisterConsumer(Action<float[]> onFrame)
    {
        if (_disposed || onFrame is null) return;
        if (!_consumers.Contains(onFrame))
        {
            _consumers.Add(onFrame);
        }

        if (_frameTimer is null)
        {
            _frameTimer = new DispatcherTimer(DispatcherPriority.Render, Dispatcher.CurrentDispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(33) // ~30 fps shared clock for all visualizer views
            };
            _frameTimer.Tick += OnFrameTimerTick;
        }

        if (!_frameTimer.IsEnabled)
        {
            _frameTimer.Start();
        }
    }

    public void UnregisterConsumer(Action<float[]> onFrame)
    {
        _consumers.Remove(onFrame);
        if (_consumers.Count == 0 && _frameTimer is not null)
        {
            try { _frameTimer.Stop(); } catch { }
        }
    }

    internal void DispatchTestFrame(float[] levels)
    {
        if (levels is null) return;
        for (int i = 0; i < _consumers.Count; i++)
        {
            _consumers[i](levels);
        }
    }

    private void OnFrameTimerTick(object? sender, EventArgs e)
    {
        if (_consumers.Count == 0)
        {
            _frameTimer?.Stop();
            return;
        }

        StepFrame(_sharedFrame);
        for (int i = 0; i < _consumers.Count; i++)
        {
            _consumers[i](_sharedFrame);
        }
    }

    public void RestartCapture()
    {
        bool shouldRestart;
        lock (_sync)
        {
            shouldRestart = !_disposed && _enabled && _isPlaying;
            _reconnectAttempts = 0;
        }

        if (!shouldRestart) return;
        StopCapture(disposeAsync: true);
        EnsureStarted();
    }

    public void Configure(bool enabled, bool isPlaying, double sensitivity)
    {
        if (_disposed) return;

        lock (_sync)
        {
            _enabled = enabled;
            _isPlaying = isPlaying;
            _sensitivity = Math.Clamp(sensitivity, 0.4, 3.0);
            _reconnectAttempts = 0;
        }

        if (enabled && isPlaying)
        {
            EnsureStarted();
        }
        else
        {
            CancelReconnect();
            StopCapture(disposeAsync: false);
            lock (_sync)
            {
                Array.Clear(_latestBands);
                Array.Clear(_smoothedBands);
            }
        }
    }

    public void CopyLevels(Span<float> destination)
    {
        lock (_sync)
        {
            int count = Math.Min(destination.Length, _latestBands.Length);
            _latestBands.AsSpan(0, count).CopyTo(destination);
        }
    }

    public void StepFrame(Span<float> destination)
    {
        lock (_sync)
        {
            if (_capture is null || (Environment.TickCount64 - _lastAudioTickMs) > 90)
            {
                SpectrumAnalyzer.DecayToZero(_latestBands, _smoothedBands);
            }

            int count = Math.Min(destination.Length, _latestBands.Length);
            _latestBands.AsSpan(0, count).CopyTo(destination);
        }
    }

    private void EnsureStarted()
    {
        lock (_sync)
        {
            if (_disposed || _capture is not null || !_enabled || !_isPlaying) return;

            try
            {
                var capture = new WasapiLoopbackCapture();
                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();
                _capture = capture;
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"WASAPI visualizer unavailable: {ex.Message}");
                _capture = null;
            }
        }
    }

    private void StopCapture(bool disposeAsync)
    {
        WasapiLoopbackCapture? old;
        lock (_sync)
        {
            old = _capture;
            _capture = null;
        }

        if (old is null) return;

        try
        {
            old.DataAvailable -= OnDataAvailable;
            old.RecordingStopped -= OnRecordingStopped;
            old.StopRecording();
        }
        catch
        {
        }

        if (disposeAsync)
        {
            _ = Task.Run(() =>
            {
                try { old.Dispose(); } catch { }
            });
        }
        else
        {
            try { old.Dispose(); } catch { }
        }
    }

    private void CancelReconnect()
    {
        CancellationTokenSource? cts;
        lock (_sync)
        {
            cts = _reconnectCts;
            _reconnectCts = null;
        }

        if (cts is not null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }
    }

    private void ScheduleReconnect()
    {
        CancellationTokenSource cts;
        lock (_sync)
        {
            if (_disposed || !_enabled || !_isPlaying) return;
            if (_reconnectAttempts >= MaxReconnectAttempts) return;

            _reconnectAttempts++;
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            cts = new CancellationTokenSource();
            _reconnectCts = cts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(900, cts.Token);
                if (!cts.IsCancellationRequested && !_disposed)
                {
                    EnsureStarted();
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0 || sender is not WasapiLoopbackCapture cap) return;

        var fmt = cap.WaveFormat;
        int channels = Math.Max(1, fmt.Channels);
        int bytesPerSample = fmt.BitsPerSample / 8;
        if (bytesPerSample != 4 || fmt.Encoding != WaveFormatEncoding.IeeeFloat)
        {
            return;
        }

        int totalFrames = e.BytesRecorded / (bytesPerSample * channels);
        lock (_sync)
        {
            if (_disposed || !ReferenceEquals(sender, _capture)) return;
            _reconnectAttempts = 0;
            _lastAudioTickMs = Environment.TickCount64;

            int framesToRead = Math.Min(totalFrames, _monoBuffer.Length);
            int startFrame = totalFrames - framesToRead;

            for (int f = 0; f < framesToRead; f++)
            {
                int bytePos = (startFrame + f) * channels * 4;
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    sum += BitConverter.ToSingle(e.Buffer, bytePos + c * 4);
                }
                _monoBuffer[f] = sum / channels;
            }

            SpectrumAnalyzer.ComputeBands(
                _monoBuffer.AsSpan(0, framesToRead),
                _latestBands,
                _smoothedBands,
                _sensitivity);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        // Never call Dispose() synchronously from the WASAPI capture callback thread.
        StopCapture(disposeAsync: true);
        ScheduleReconnect();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _consumers.Clear();
        if (_frameTimer is not null)
        {
            try { _frameTimer.Stop(); } catch { }
            _frameTimer.Tick -= OnFrameTimerTick;
            _frameTimer = null;
        }
        CancelReconnect();
        StopCapture(disposeAsync: false);
    }
}
