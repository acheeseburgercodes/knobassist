using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace KnobAssist;

/// <summary>
/// Listens to what the PC is playing (WASAPI loopback) or to the default microphone, and
/// turns it into a loudness level and frequency bands, both smoothed to 0..1.
/// Audio is analysed in memory only; nothing is recorded or saved.
/// </summary>
public sealed class SoundListener : IDisposable
{
    public const int BandCount = 16;
    const int FftSize = 1024, FftLog = 10;

    IWaveIn _capture;
    readonly object _gate = new();
    readonly float[] _ring = new float[FftSize];
    int _ringPos, _filled;
    int _sampleRate = 48000;

    readonly float[] _bands = new float[BandCount];
    readonly float[] _peaks = new float[BandCount]; // slowly falling per-band normaliser
    float _level, _levelPeak = 0.02f;

    public string Source { get; private set; }
    public string Error { get; private set; }
    public string DeviceName { get; private set; }

    /// <summary>Start (or switch) the source: "System" or "Microphone". Returns false on failure.</summary>
    public bool Start(string source)
    {
        Stop();
        Source = source;
        Error = null;
        try
        {
            using var en = new MMDeviceEnumerator();
            if (source == "Microphone")
            {
                var dev = en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                DeviceName = dev.FriendlyName;
                _capture = new WasapiCapture(dev);
            }
            else
            {
                var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                DeviceName = dev.FriendlyName;
                _capture = new WasapiLoopbackCapture(dev);
            }
            _sampleRate = _capture.WaveFormat.SampleRate;
            _capture.DataAvailable += OnData;
            _capture.RecordingStopped += (_, e) => { if (e.Exception != null) Error = e.Exception.Message; };
            _capture.StartRecording();
            return true;
        }
        catch (Exception ex)
        {
            Error = source == "Microphone"
                ? "No microphone available, or Windows blocked access (Settings → Privacy → Microphone)."
                : "Couldn't listen to the PC's audio: " + ex.Message;
            _capture?.Dispose();
            _capture = null;
            return false;
        }
    }

    public void Stop()
    {
        var c = _capture;
        _capture = null;
        if (c == null) return;
        try { c.DataAvailable -= OnData; c.StopRecording(); } catch { }
        c.Dispose();
        lock (_gate) { _filled = 0; Array.Clear(_bands); _level = 0; }
    }

    public bool Running => _capture != null;

    void OnData(object sender, WaveInEventArgs e)
    {
        var fmt = _capture?.WaveFormat;
        if (fmt == null) return;
        int ch = Math.Max(1, fmt.Channels);
        lock (_gate)
        {
            if (fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt is WaveFormatExtensible && fmt.BitsPerSample == 32))
            {
                int frames = e.BytesRecorded / (4 * ch);
                for (int f = 0; f < frames; f++)
                {
                    float s = 0;
                    for (int c = 0; c < ch; c++) s += BitConverter.ToSingle(e.Buffer, (f * ch + c) * 4);
                    Push(s / ch);
                }
            }
            else if (fmt.BitsPerSample == 16)
            {
                int frames = e.BytesRecorded / (2 * ch);
                for (int f = 0; f < frames; f++)
                {
                    float s = 0;
                    for (int c = 0; c < ch; c++) s += BitConverter.ToInt16(e.Buffer, (f * ch + c) * 2) / 32768f;
                    Push(s / ch);
                }
            }
        }
    }

    void Push(float s)
    {
        _ring[_ringPos] = s;
        _ringPos = (_ringPos + 1) % FftSize;
        if (_filled < FftSize) _filled++;
    }

    /// <summary>
    /// Analyse the latest audio window. sensitivity 1..10. Returns smoothed level and bands (0..1).
    /// Call at the frame rate; dt in seconds.
    /// </summary>
    public (float level, float[] bands) Analyse(int sensitivity, float dt)
    {
        var window = new float[FftSize];
        lock (_gate)
        {
            if (_filled < FftSize / 2) return Decay(dt);
            for (int i = 0; i < FftSize; i++) window[i] = _ring[(_ringPos + i) % FftSize];
        }
        return Process(window, _sampleRate, sensitivity, dt);
    }

    (float, float[]) Decay(float dt)
    {
        float k = MathF.Exp(-dt / 0.15f);
        for (int b = 0; b < BandCount; b++) _bands[b] *= k;
        _level *= k;
        return (_level, (float[])_bands.Clone());
    }

    /// <summary>Pure analysis step, also used by the self-test with synthetic audio.</summary>
    public (float level, float[] bands) Process(float[] samples, int sampleRate, int sensitivity, float dt)
    {
        int n = samples.Length;
        double rms = 0;
        var fft = new Complex[n];
        for (int i = 0; i < n; i++)
        {
            float s = samples[i];
            rms += s * s;
            fft[i].X = (float)(s * FastFourierTransform.HannWindow(i, n));
        }
        rms = Math.Sqrt(rms / n);
        FastFourierTransform.FFT(true, FftLog, fft);

        // Log-spaced bands from 40 Hz to 16 kHz.
        double gain = Math.Pow(1.35, sensitivity - 5);
        var raw = new float[BandCount];
        double binHz = (double)sampleRate / n;
        for (int b = 0; b < BandCount; b++)
        {
            double lo = 40 * Math.Pow(16000.0 / 40, (double)b / BandCount);
            double hi = 40 * Math.Pow(16000.0 / 40, (double)(b + 1) / BandCount);
            int i0 = Math.Max(1, (int)(lo / binHz)), i1 = Math.Min(n / 2 - 1, Math.Max(i0 + 1, (int)(hi / binHz)));
            double sum = 0;
            for (int i = i0; i < i1; i++) sum += Math.Sqrt(fft[i].X * fft[i].X + fft[i].Y * fft[i].Y);
            raw[b] = (float)(sum / (i1 - i0) * gain);
        }

        // Normalise each band against its own slowly decaying peak so quiet and loud
        // material both use the full height; attack fast, release slower.
        float attack = 1 - MathF.Exp(-dt / 0.03f), release = 1 - MathF.Exp(-dt / 0.18f);
        for (int b = 0; b < BandCount; b++)
        {
            _peaks[b] = Math.Max(raw[b], Math.Max(0.0015f, _peaks[b] * MathF.Exp(-dt / 3f)));
            float target = Math.Clamp(raw[b] / _peaks[b], 0, 1);
            // Gate: treat near-silence as silence.
            if (raw[b] < 0.0008f * gain) target = 0;
            _bands[b] += (target - _bands[b]) * (target > _bands[b] ? attack : release);
        }

        float lvRaw = (float)(rms * gain);
        _levelPeak = Math.Max(lvRaw, Math.Max(0.01f, _levelPeak * MathF.Exp(-dt / 4f)));
        float lvTarget = lvRaw < 0.002f * gain ? 0 : Math.Clamp(lvRaw / _levelPeak, 0, 1);
        _level += (lvTarget - _level) * (lvTarget > _level ? attack : release);
        return (_level, (float[])_bands.Clone());
    }

    public void Dispose() => Stop();
}
