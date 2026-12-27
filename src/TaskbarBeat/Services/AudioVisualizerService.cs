using NAudio.Wave;

namespace TaskbarBeat.Services;

public sealed class AudioVisualizerService : IDisposable
{
    private readonly object _sync = new();
    private readonly float[] _latestBands = new float[SpectrumAnalyzer.DefaultBandCount];
    private readonly float[] _smoothedBands = new float[SpectrumAnalyzer.DefaultBandCount];
    private readonly float[] _monoBuffer = new float[SpectrumAnalyzer.FftSize * 4];

    private WasapiLoopbackCapture? _capture;
    private double _sensitivity = 1.25;
    private bool _enabled;
    private bool _isPlaying;
    private bool _disposed;

    public int BandCount => _latestBands.Length;

    public void Configure(bool enabled, bool isPlaying, double sensitivity)
    {
        if (_disposed) return;

        lock (_sync)
        {
            _enabled = enabled;
            _isPlaying = isPlaying;
            _sensitivity = Math.Clamp(sensitivity, 0.4, 3.0);
        }

        if (enabled && isPlaying)
        {
            EnsureStarted();
        }
        else
        {
            StopCapture();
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
            if (_capture is null)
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
            if (_disposed || _capture is not null) return;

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

    private void StopCapture()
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
            old.Dispose();
        }
        catch
        {
        }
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

        lock (_sync)
        {
            SpectrumAnalyzer.ComputeBands(
                _monoBuffer.AsSpan(0, framesToRead),
                _latestBands,
                _smoothedBands,
                _sensitivity);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        StopCapture();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopCapture();
    }
}
