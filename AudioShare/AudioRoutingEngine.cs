using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using AudioShare.Audio;

namespace AudioShare
{
    /// <summary>
    /// One independent output channel (Device A or B).
    /// Fan-out pattern: each channel owns its own ring buffer, volume and resampler,
    /// so no channel's playback thread can ever block another's.
    /// </summary>
    public class OutputChannel : IDisposable
    {
        public string Label { get; }
        public MMDevice Device { get; }
        public RingBufferProvider RingBuffer { get; }
        public long TotalRead => RingBuffer.TotalRead;
        public FloatVolumeProvider Volume { get; }
        private readonly WasapiOut _output;

        public OutputChannel(string label, MMDevice device, WaveFormat captureFormat,
                             float initialVolume, int delayMs)
        {
            Label = label;
            Device = device;

            // Bluetooth devices cannot handle 10ms renders — their internal codec
            // buffering pulls in bursts, so the render buffer needs headroom or the
            // ring starves (crackling on/off). 100ms is imperceptible (BT is already
            // ~150-300ms) and rock solid.
            const int RenderLatencyMs = 100;

            var deviceFormat = device.AudioClient.MixFormat;
            var needsResample = !WaveFormatHelpers.Equivalent(captureFormat, deviceFormat);

            // MediaFoundationResampler pulls a FULL SECOND from its source on every
            // Read. With a 200ms ring it therefore receives mostly silence and the
            // output gates once per second (the "heartbeat"). Equivalent formats
            // (the common 48kHz float case) take the passthrough path and keep the
            // low-latency 200ms target; only a genuine rate/layout change pays the
            // larger ring.
            var targetLatency = needsResample ? 1200 : 200; // ms the drift guard trims down to
            var maxBuffered = needsResample ? delayMs + 2000 : delayMs + 500; // threshold + manual offset
            RingBuffer = new RingBufferProvider(captureFormat, targetLatency, maxBuffered);

            if (delayMs > 0)
            {
                var delayBytes = (int)(captureFormat.AverageBytesPerSecond * delayMs / 1000.0);
                RingBuffer.Write(new byte[delayBytes], 0, delayBytes);
            }

            Volume = new FloatVolumeProvider(RingBuffer) { Volume = initialVolume };

            // Resample only when the device really runs a different rate/layout.
            // Extensible-vs-IeeeFloat with identical rate/channels/bits is the same
            // samples; report the device format without touching the data.
            IWaveProvider provider = Volume;
            if (needsResample)
                provider = new MediaFoundationResampler(Volume, deviceFormat);
            else if (!deviceFormat.Equals(captureFormat))
                provider = new FormatPassthroughProvider(Volume, deviceFormat);

            // Ultra-low-latency event-driven shared-mode render (spec §2)
            _output = new WasapiOut(device, AudioClientShareMode.Shared, true, RenderLatencyMs);
            _output.PlaybackStopped += (_, args) =>
            {
                if (args.Exception != null)
                    DiagLog.Write($"ERROR: channel {Label} playback stopped: {args.Exception.Message}");
                else
                    DiagLog.Write($"Channel {Label} playback stopped (no exception — device may have disconnected).");
            };
            _output.Init(provider);
        }

        public void Play() => _output.Play();
        public void Stop() => _output.Stop();
        public void Dispose() { try { _output.Stop(); } catch { } _output.Dispose(); }
    }

    /// <summary>
    /// Neutral-master-clock audio router (3-endpoint topology):
    ///   [Capture Source] --fan-out--> [Output A] + [Output B]
    /// Plus a silence keep-alive stream on the capture device so the WASAPI
    /// loopback clock keeps ticking even during digital silence (spec §7).
    /// </summary>
    public class AudioRoutingEngine : IDisposable
    {
        private WasapiLoopbackCapture? _capture;
        private WasapiOut? _keepAlive;
        private OutputChannel? _channelA;
        private OutputChannel? _channelB;
        private CancellationTokenSource? _driftGuardCts;
        private DateTime _lastGuardHeartbeat = DateTime.MinValue;
        private DateTime _startedAt = DateTime.MinValue;
        private volatile bool _running;

        // Relay-device mute management (ADR-0001)
        private MMDevice? _relayDevice;        // kept alive so we can unmute on stop
        private bool _relayOriginalMute;       // restored on clean stop (or crash recovery)

        public event Action<Exception>? ErrorOccurred;

        public bool IsRunning => _running;

        public OutputChannel? ChannelA => _channelA;
        public OutputChannel? ChannelB => _channelB;

        public void Start(
            MMDevice captureSource,
            MMDevice deviceA, float volumeA, int delayAms,
            MMDevice? deviceB, float volumeB, int delayBms)
        {
            if (_running) Stop();

            // Guard against the "heartbeat" feedback loop: a loopback capture of
            // an endpoint also used as an output re-captures the app's own audio,
            // so every pass replays it and the sound ping-pongs between devices.
            if (deviceA.ID == captureSource.ID)
                throw new ArgumentException("Device A is the capture source. Capturing and playing to the same endpoint creates a feedback loop.");
            if (deviceB != null && deviceB.ID == captureSource.ID)
                throw new ArgumentException("Device B is the capture source. Capturing and playing to the same endpoint creates a feedback loop.");
            if (deviceB != null && deviceA.ID == deviceB.ID)
                throw new ArgumentException("Device A and Device B must be different endpoints.");
            if (deviceB != null && DeviceEnumeration.SamePhysicalDevice(deviceA, deviceB))
                throw new ArgumentException("Device A and Device B are two endpoints of the same physical device (e.g. a Bluetooth headset's Headphones + Hands-Free endpoints). Windows switches between them; pick two different physical devices.");
            if (DeviceEnumeration.SamePhysicalDevice(captureSource, deviceA) ||
                (deviceB != null && DeviceEnumeration.SamePhysicalDevice(captureSource, deviceB)))
                throw new ArgumentException("The capture source and an output are Bluetooth endpoints of the same physical device (e.g. Headphones + Hands-Free). Windows will switch profiles; use a separate source such as a virtual cable.");

            DiagLog.Clear();
            _startedAt = DateTime.Now;
            DiagLog.Write($"START. Relay device: {captureSource.FriendlyName}");

            // --- Mute the relay device (ADR-0001) ---
            // The relay device must receive Windows audio for loopback capture to work,
            // but the user must not hear it.  Save its original mute state, persist it
            // to disk (crash-safe), then mute it.
            _relayDevice = captureSource;
            try
            {
                _relayOriginalMute = captureSource.AudioEndpointVolume.Mute;
                MuteStatePersistence.Save(captureSource.ID, _relayOriginalMute);
                captureSource.AudioEndpointVolume.Mute = true;
                DiagLog.Write($"Relay device muted (was {(_relayOriginalMute ? "already muted" : "unmuted")}).");
            }
            catch (Exception ex)
            {
                DiagLog.Write("WARNING: could not mute relay device: " + ex.Message);
            }

            // --- Capture (neutral master clock) ---
            _capture = new WasapiLoopbackCapture(captureSource);
            var captureFormat = _capture.WaveFormat;
            DiagLog.Write($"Capture format: {captureFormat}");

            _channelA = new OutputChannel("A", deviceA, captureFormat, volumeA, delayAms);
            DiagLog.Write($"Channel A: {deviceA.FriendlyName}, delay={delayAms}ms, vol={volumeA:0.00}, mix={deviceA.AudioClient.MixFormat}");
            if (deviceB != null)
            {
                _channelB = new OutputChannel("B", deviceB, captureFormat, volumeB, delayBms);
                DiagLog.Write($"Channel B: {deviceB.FriendlyName}, delay={delayBms}ms, vol={volumeB:0.00}, mix={deviceB.AudioClient.MixFormat}");
            }
            else
            {
                _channelB = null;
                DiagLog.Write("Channel B: not configured (single-output mode).");
            }

            // --- Silence keep-alive on the capture device (spec §7) ---
            try
            {
                _keepAlive = new WasapiOut(captureSource, AudioClientShareMode.Shared, true, 100);
                _keepAlive.Init(new SilenceProvider(captureSource.AudioClient.MixFormat));
                _keepAlive.Play();
                DiagLog.Write("Keep-alive silence stream started on capture device.");
            }
            catch (Exception ex)
            {
                DiagLog.Write("Keep-alive failed (non-fatal): " + ex.Message);
                _keepAlive = null;
            }

            _capture.DataAvailable += OnDataAvailable;
            _capture.RecordingStopped += OnRecordingStopped;

            _capture.StartRecording();
            DiagLog.Write("Capture started.");

            // Pre-buffer: wait until both rings hold ~200ms of audio (max 400ms wait),
            // then start the renderers. Never begin playback on a starved buffer.
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 400 &&
                   (_channelA.RingBuffer.BufferedMs < 200 ||
                    (_channelB != null && _channelB.RingBuffer.BufferedMs < 200)))
            {
                Thread.Sleep(20);
            }
            // Loopback capture often delivers a large first burst, leaving the ring
            // well above the intended cushion. Trim the excess BEFORE playback so
            // the session starts at the design latency instead of carrying the
            // overshoot for its whole lifetime.
            _channelA.RingBuffer.TrimExcess();
            _channelB?.RingBuffer.TrimExcess();

            DiagLog.Write($"Pre-buffered: A={_channelA.RingBuffer.BufferedMs}ms" +
                          (_channelB != null ? $" B={_channelB.RingBuffer.BufferedMs}ms" : "") +
                          $" in {sw.ElapsedMilliseconds}ms");

            _channelA.Play();
            _channelB?.Play();
            DiagLog.Write(_channelB != null
                ? "Both output channels playing."
                : "Channel A playing (B not configured).");

            StartDriftGuard();
            _running = true;
        }

        private void OnDataAvailable(object? sender, WaveInEventArgs e)
        {
            try
            {
                // Fan-out into two completely decoupled ring buffers
                _channelA?.RingBuffer.Write(e.Buffer, 0, e.BytesRecorded);
                _channelB?.RingBuffer.Write(e.Buffer, 0, e.BytesRecorded);
            }
            catch (Exception ex)
            {
                // NEVER let an exception escape the WASAPI capture callback —
                // that silently kills the whole capture thread.
                DiagLog.Write("ERROR in OnDataAvailable: " + ex);
            }
        }

        private void OnRecordingStopped(object? sender, StoppedEventArgs e)
        {
            if (e.Exception != null)
            {
                DiagLog.Write("CAPTURE STOPPED: " + e.Exception.Message);
                ErrorOccurred?.Invoke(e.Exception);
            }
        }

        /// <summary>
        /// Background drift guard (spec §4): two hardware clocks (48001 vs 47999 Hz)
        /// slowly accumulate latency. Every 250ms, trim any channel whose buffered
        /// duration exceeds its MaxBufferedMs back down to TargetLatencyMs.
        /// </summary>
        private void StartDriftGuard()
        {
            _driftGuardCts = new CancellationTokenSource();
            var token = _driftGuardCts.Token;
            Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(250, token).ContinueWith(_ => { });
                    try
                    {
                        // Heartbeat every ~2s, safely outside the capture callback
                        if ((DateTime.Now - _lastGuardHeartbeat).TotalMilliseconds >= 2000 && _running)
                        {
                            _lastGuardHeartbeat = DateTime.Now;
                            var elapsed = (DateTime.Now - _startedAt).TotalSeconds;
                            DiagLog.Write($"Heartbeat t={elapsed:0.0}s: " +
                                $"A ring={_channelA?.RingBuffer.BufferedMs}ms write={_channelA?.RingBuffer.TotalWritten:N0} read={_channelA?.TotalRead:N0} req={_channelA?.RingBuffer.TotalRequested:N0} calls={_channelA?.RingBuffer.ReadCalls} | " +
                                $"B ring={_channelB?.RingBuffer.BufferedMs}ms write={_channelB?.RingBuffer.TotalWritten:N0} read={_channelB?.TotalRead:N0} req={_channelB?.RingBuffer.TotalRequested:N0} calls={_channelB?.RingBuffer.ReadCalls}");
                        }

                        foreach (var ch in new[] { _channelA, _channelB })
                        {
                            if (ch == null) continue;
                            if (ch.RingBuffer.BufferedMs > ch.RingBuffer.MaxBufferedMs)
                            {
                                DiagLog.Write($"Drift guard: {ch.Label} buffered {ch.RingBuffer.BufferedMs}ms > max {ch.RingBuffer.MaxBufferedMs}ms — trimming.");
                                ch.RingBuffer.TrimExcess();
                            }
                        }
                    }
                    catch { /* never let the guard take the engine down */ }
                }
            }, token);
        }

        public void Stop()
        {
            if (!_running && _capture == null) return;
            _running = false;

            _driftGuardCts?.Cancel();
            _driftGuardCts?.Dispose();
            _driftGuardCts = null;

            if (_capture != null)
            {
                try { _capture.StopRecording(); } catch { }
                _capture.DataAvailable -= OnDataAvailable;
                _capture.RecordingStopped -= OnRecordingStopped;
                _capture.Dispose();
                _capture = null;
            }

            foreach (var ch in new[] { _channelA, _channelB })
            {
                ch?.Stop();
                ch?.Dispose();
            }
            _channelA = null;
            _channelB = null;

            if (_keepAlive != null)
            {
                try { _keepAlive.Stop(); } catch { }
                _keepAlive.Dispose();
                _keepAlive = null;
            }

            // --- Restore relay device mute state (ADR-0001) ---
            if (_relayDevice != null)
            {
                try
                {
                    _relayDevice.AudioEndpointVolume.Mute = _relayOriginalMute;
                    DiagLog.Write($"Relay device unmuted (restored to {(_relayOriginalMute ? "muted" : "unmuted")}).");
                }
                catch (Exception ex)
                {
                    DiagLog.Write("WARNING: could not restore relay device mute state: " + ex.Message);
                }
                _relayDevice = null;
                MuteStatePersistence.Clear();
            }

            DiagLog.Write("STOPPED.");
        }

        public void Dispose() => Stop();
    }
}
