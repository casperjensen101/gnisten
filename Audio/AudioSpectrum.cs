using System.Runtime.InteropServices;

namespace Gnisten.Audio;

/// <summary>
/// Listens to whatever the default speakers are playing (WASAPI loopback, built into Windows) and
/// turns it into a few frequency-band levels (bass to treble) for the visualizer. Audio is only
/// analysed in memory; nothing is recorded or stored.
/// </summary>
public sealed class AudioSpectrum : IDisposable
{
    public const int BandCount = 4;

    private const int N = 1024;                                      // FFT size (~21 ms at 48 kHz)
    private static readonly double[] BandEdgesHz = [40, 180, 700, 2800, 11000];
    private const double RangeDb = 22;        // dynamic range shown by a bar, below its recent peak
    private const double PeakFallDb = 0.04;    // per frame (~1.2 dB/s at 30 fps)
    private const double MinPeakDb = -95;      // never boost quieter than this (keeps noise flat)
    private const double SilenceDb = -115;

    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00AA00389B71");

    private readonly object _lock = new();
    private readonly float[] _ring = new float[N];
    private int _write;
    private long _lastDataAt;
    private int _sampleRate = 48000;

    private readonly double[] _window = new double[N];
    private readonly double[] _re = new double[N];
    private readonly double[] _im = new double[N];

    private readonly double[] _peakDb = [-60, -60, -60, -60];
    private Thread? _thread;
    private volatile bool _stop;

    public AudioSpectrum()
    {
        for (int i = 0; i < N; i++)
            _window[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (N - 1)); // Hann
    }

    public void Start()
    {
        if (_thread != null) return;
        _thread = new Thread(Run) { IsBackground = true, Name = "Audio loopback" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    public void Dispose()
    {
        _stop = true;
        _thread?.Join(500);
    }

    /// <summary>Fills <paramref name="levels"/> with 0..1 per band. All zero when nothing is playing.</summary>
    public void GetLevels(float[] levels)
    {
        lock (_lock)
        {
            // Windows stops delivering loopback packets during silence, so treat stale data as silence.
            if (Environment.TickCount64 - _lastDataAt > 150)
            {
                Array.Clear(levels);
                return;
            }
            for (int i = 0; i < N; i++)
            {
                _re[i] = _ring[(_write + i) % N] * _window[i];
                _im[i] = 0;
            }
        }

        Fft(_re, _im);

        double binHz = (double)_sampleRate / N;
        for (int b = 0; b < BandCount && b < levels.Length; b++)
        {
            int lo = Math.Max(1, (int)(BandEdgesHz[b] / binHz));
            int hi = Math.Min(N / 2, Math.Max(lo + 1, (int)(BandEdgesHz[b + 1] / binHz)));

            double power = 0;
            for (int k = lo; k < hi; k++) power += _re[k] * _re[k] + _im[k] * _im[k];
            double amplitude = Math.Sqrt(power / (hi - lo)) / (N / 4.0); // ~1.0 for a full-scale sine
            double db = 20 * Math.Log10(amplitude + 1e-9);

            if (db < SilenceDb)
            {
                levels[b] = 0;
                continue;
            }

            // Auto-gain per band: follow recent peaks (falling slowly), show the top RangeDb below them.
            // Works at any playback volume and evens out the natural bass-heavy tilt of music.
            _peakDb[b] = Math.Max(db, Math.Max(_peakDb[b] - PeakFallDb, MinPeakDb));
            levels[b] = (float)Math.Clamp((db - (_peakDb[b] - RangeDb)) / RangeDb, 0, 1);
        }
    }

    private void Run()
    {
        while (!_stop)
        {
            try
            {
                Capture();
            }
            catch
            {
                // Device unplugged / changed / audio service restarted: try again shortly.
            }
            if (!_stop) Thread.Sleep(500);
        }
    }

    /// <summary>Captures from the current default device until it changes or fails.</summary>
    private void Capture()
    {
        var enumerator = CoreAudio.CreateEnumerator();
        var device = CoreAudio.GetDefaultRenderDevice(enumerator);
        if (device == null) return;
        device.GetId(out string deviceId);

        var client = CoreAudio.Activate<IAudioClient>(device);
        Marshal.ThrowExceptionForHR(client.GetMixFormat(out IntPtr format));

        int channels, bitsPerSample;
        bool isFloat;
        try
        {
            ushort tag = (ushort)Marshal.ReadInt16(format, 0);
            channels = Marshal.ReadInt16(format, 2);
            _sampleRate = Marshal.ReadInt32(format, 4);
            bitsPerSample = Marshal.ReadInt16(format, 14);
            isFloat = tag == 3 || (tag == 0xFFFE && Marshal.PtrToStructure<Guid>(format + 24) == FloatSubFormat);

            Marshal.ThrowExceptionForHR(client.Initialize(CoreAudio.AUDCLNT_SHAREMODE_SHARED,
                CoreAudio.AUDCLNT_STREAMFLAGS_LOOPBACK, 2_000_000 /* 200 ms */, 0, format, IntPtr.Zero));
        }
        finally
        {
            Marshal.FreeCoTaskMem(format);
        }

        if (!(isFloat && bitsPerSample == 32) && bitsPerSample != 16) return; // unexpected format

        var iid = typeof(IAudioCaptureClient).GUID;
        Marshal.ThrowExceptionForHR(client.GetService(ref iid, out object service));
        var capture = (IAudioCaptureClient)service;

        Marshal.ThrowExceptionForHR(client.Start());
        long lastDeviceCheck = Environment.TickCount64;
        var floats = Array.Empty<float>();
        var shorts = Array.Empty<short>();

        try
        {
            while (!_stop)
            {
                Thread.Sleep(10);

                while (true)
                {
                    Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out uint packet));
                    if (packet == 0) break;

                    Marshal.ThrowExceptionForHR(capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
                    int count = (int)frames * channels;
                    bool silent = (flags & CoreAudio.AUDCLNT_BUFFERFLAGS_SILENT) != 0;

                    if (!silent && isFloat)
                    {
                        if (floats.Length < count) floats = new float[count];
                        Marshal.Copy(data, floats, 0, count);
                    }
                    else if (!silent)
                    {
                        if (shorts.Length < count) shorts = new short[count];
                        Marshal.Copy(data, shorts, 0, count);
                    }
                    Marshal.ThrowExceptionForHR(capture.ReleaseBuffer(frames));

                    lock (_lock)
                    {
                        for (int f = 0; f < frames; f++)
                        {
                            float mono = 0;
                            if (!silent)
                            {
                                for (int c = 0; c < channels; c++)
                                    mono += isFloat ? floats[f * channels + c] : shorts[f * channels + c] / 32768f;
                                mono /= channels;
                            }
                            _ring[_write] = mono;
                            _write = (_write + 1) % N;
                        }
                        _lastDataAt = Environment.TickCount64;
                    }
                }

                // Follow the user if they switch speakers/headphones.
                if (Environment.TickCount64 - lastDeviceCheck > 2000)
                {
                    lastDeviceCheck = Environment.TickCount64;
                    var current = CoreAudio.GetDefaultRenderDevice(enumerator);
                    if (current == null) return;
                    current.GetId(out string currentId);
                    if (currentId != deviceId) return;
                }
            }
        }
        finally
        {
            client.Stop();
        }
    }

    /// <summary>In-place iterative radix-2 FFT.</summary>
    private static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = -2 * Math.PI / len;
            double wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci;
                    double xi = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - xr; im[b] = im[a] - xi;
                    re[a] += xr; im[a] += xi;
                    double next = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = next;
                }
            }
        }
    }
}
