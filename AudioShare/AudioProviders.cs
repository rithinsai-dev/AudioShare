using System;
using NAudio.Utils;
using NAudio.Wave;

namespace AudioShare.Audio
{
    /// <summary>
    /// Decoupled ring buffer between the loopback capture and one output device.
    /// - Write() is called from the capture thread (fan-out: never blocks other channels).
    /// - Read() never returns 0 (pads silence) so WasapiOut's playback thread never
    ///   mistakes an empty buffer for "end of stream" and dies.
    /// - Supports trimming the OLDEST bytes (anti drift-guard).
    /// </summary>
    public class RingBufferProvider : IWaveProvider
    {
        private readonly CircularBuffer _buffer;
        private readonly byte[] _trimScratch = new byte[8192];
        // CircularBuffer is NOT thread-safe. This ring is touched by three
        // threads: the capture callback (Write), the WasapiOut render thread
        // (Read) and the drift guard (TrimExcess/BufferedMs). Without this
        // lock those concurrent accesses corrupt the buffer level and the
        // audio stream.
        private readonly object _gate = new object();

        public WaveFormat WaveFormat { get; }
        /// <summary>Latency budget the drift guard trims down to (ms).</summary>
        public int TargetLatencyMs { get; }
        /// <summary>Hard ceiling before we start discarding old audio (ms).</summary>
        public int MaxBufferedMs { get; }

        public RingBufferProvider(WaveFormat format, int targetLatencyMs, int maxBufferedMs)
        {
            WaveFormat = format;
            TargetLatencyMs = targetLatencyMs;
            MaxBufferedMs = maxBufferedMs;
            // 15 seconds of headroom; overflow is handled by trimming, not by exception
            _buffer = new CircularBuffer(format.AverageBytesPerSecond * 15);
        }

        public int BufferedBytes
        {
            get { lock (_gate) return _buffer.Count; }
        }

        /// <summary>Total bytes handed to the renderer (diagnostics).</summary>
        public long TotalRead { get; private set; }

        /// <summary>Total bytes the renderer asked for (diagnostics).</summary>
        public long TotalRequested { get; private set; }

        /// <summary>Number of renderer Read calls (diagnostics).</summary>
        public long ReadCalls { get; private set; }

        /// <summary>Total bytes received from the capture (diagnostics).</summary>
        public long TotalWritten { get; private set; }

        /// <summary>Current buffered audio expressed in milliseconds.</summary>
        public int BufferedMs
        {
            get
            {
                lock (_gate)
                    return (int)(_buffer.Count * 1000.0 / WaveFormat.AverageBytesPerSecond);
            }
        }

        public void Write(byte[] data, int offset, int count)
        {
            lock (_gate)
            {
                TotalWritten += count;
                _buffer.Write(data, offset, count);
            }
        }

        /// <summary>Discards the oldest samples until BufferedMs falls back to TargetLatencyMs.</summary>
        public void TrimExcess()
        {
            lock (_gate)
            {
                var targetBytes = (long)(WaveFormat.AverageBytesPerSecond * TargetLatencyMs / 1000.0);
                var excess = _buffer.Count - targetBytes;
                while (excess > 0)
                {
                    var toDrop = (int)Math.Min(excess, _trimScratch.Length);
                    var dropped = _buffer.Read(_trimScratch, 0, toDrop);
                    if (dropped <= 0) break;
                    excess -= dropped;
                }
            }
        }

        /// <summary>
        /// Always returns the full requested count: real audio if available,
        /// silence padding when starved. This keeps the WasapiOut render thread alive.
        /// </summary>
        public int Read(byte[] buffer, int offset, int count)
        {
            int read;
            lock (_gate)
            {
                TotalRequested += count;
                ReadCalls++;
                read = _buffer.Read(buffer, offset, count);
                TotalRead += read;
            }
            if (read < count)
                Array.Clear(buffer, offset + read, count - read);
            return count;
        }
    }

    /// <summary>
    /// Float-sample volume scaler with a LIVE-adjustable Volume property (0.0–1.0).
    /// Changes ramp linearly over ~10 ms to avoid audible clicks on sudden jumps.
    /// Passes through untouched for non-float formats.
    /// </summary>
    public class FloatVolumeProvider : IWaveProvider
    {
        private readonly IWaveProvider _source;
        private readonly bool _isFloat;

        // _targetVolume is written from the UI thread and read from the render thread;
        // volatile guarantees the render thread always sees the latest write (float
        // reads/writes are atomic on x86-64 so torn reads are not possible).
        private volatile float _targetVolume = 1.0f;

        // _currentVolume is only ever touched inside Read() (render thread), no lock needed.
        private float _currentVolume = 1.0f;

        // Step applied per sample to reach _targetVolume: covers the full 0→1 range
        // in ~10 ms regardless of sample rate.
        private readonly float _rampStepPerSample;

        /// <summary>
        /// Target volume 0.0–1.0.  Setting this never causes an instant jump —
        /// the render thread ramps <see cref="_currentVolume"/> toward this value at
        /// <see cref="_rampStepPerSample"/> per sample.
        /// </summary>
        public float Volume
        {
            get => _targetVolume;
            set => _targetVolume = Math.Clamp(value, 0f, 1f);
        }

        public FloatVolumeProvider(IWaveProvider source)
        {
            _source = source;
            WaveFormat = source.WaveFormat;
            _isFloat = WaveFormatHelpers.IsFloat(WaveFormat);
            // 10 ms ramp: 1.0 / (sampleRate * 0.010) step per sample
            _rampStepPerSample = 1.0f / (WaveFormat.SampleRate * 0.010f);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(byte[] buffer, int offset, int count)
        {
            var read = _source.Read(buffer, offset, count);
            if (!_isFloat) return read;

            var target  = _targetVolume;   // snapshot — volatile read
            var current = _currentVolume;
            var step    = _rampStepPerSample;

            // Fast path: settled at unity gain — nothing to do.
            if (current >= 0.9999f && target >= 0.9999f) return read;

            var samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(
                buffer.AsSpan(offset, read));

            for (int i = 0; i < samples.Length; i++)
            {
                // Ramp current one step toward target each sample.
                if (current < target)
                    current = MathF.Min(current + step, target);
                else if (current > target)
                    current = MathF.Max(current - step, target);

                samples[i] *= current;
            }

            _currentVolume = current;
            return read;
        }
    }

    /// <summary>
    /// WaveFormat helpers. WASAPI reports the mix format as
    /// WaveFormatExtensible even when it is plain 32-bit IEEE float, while a
    /// loopback capture reports WaveFormatEncoding.IeeeFloat. WaveFormat.Equals
    /// treats those as different, which used to insert a MediaFoundationResampler
    /// that pulls a full second at a time — far more than the 200ms ring holds.
    /// </summary>
    public static class WaveFormatHelpers
    {
        private static readonly Guid IeeeFloatSubFormat =
            new Guid("00000003-0000-0010-8000-00aa00389b71");

        public static bool IsFloat(WaveFormat format)
        {
            if (format.Encoding == WaveFormatEncoding.IeeeFloat) return true;
            return format is WaveFormatExtensible ext && ext.SubFormat == IeeeFloatSubFormat;
        }

        /// <summary>True when the two formats carry identical sample data.</summary>
        public static bool Equivalent(WaveFormat a, WaveFormat b)
        {
            return a.SampleRate == b.SampleRate &&
                   a.Channels == b.Channels &&
                   a.BitsPerSample == b.BitsPerSample &&
                   (a.Encoding == b.Encoding || (IsFloat(a) && IsFloat(b)));
        }
    }

    /// <summary>
    /// Reports the device's mix format while passing the (equivalent) capture
    /// samples through unchanged. Avoids an unnecessary resampler.
    /// </summary>
    public class FormatPassthroughProvider : IWaveProvider
    {
        private readonly IWaveProvider _source;

        public WaveFormat WaveFormat { get; }

        public FormatPassthroughProvider(IWaveProvider source, WaveFormat format)
        {
            _source = source;
            WaveFormat = format;
        }

        public int Read(byte[] buffer, int offset, int count) => _source.Read(buffer, offset, count);
    }
}
