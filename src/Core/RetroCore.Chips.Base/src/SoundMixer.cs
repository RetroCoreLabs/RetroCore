//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;
using RetroCore.Abstractions.Chips;
using RetroCore.Common;

namespace RetroCore.Chips.Base
{
    /// <summary>
    /// Concrete <see cref="ISoundMixer"/> — mixes multiple <see cref="ISoundChip"/>
    /// outputs into a single stereo stream with per-chip volume / pan / mute,
    /// master volume / mute, per-chip ring buffers, and real-time audio
    /// statistics for UI panels.
    ///
    /// <para><b>Push-per-chip architecture.</b> Each registered chip pushes
    /// mono samples via <see cref="PushSample(ISoundChip, float)"/>, or a left and a right
    /// one, during its clock tick; the mixer queues them in a per-chip ring buffer and mixes to stereo at
    /// <see cref="Render"/> time. A background statistics thread (10 Hz) rolls
    /// up counters into an <see cref="AudioSnapshot"/> for cross-thread UI
    /// consumption.</para>
    ///
    /// <code>
    /// SoundMixer mixer = new SoundMixer(sampleRate: 44100, bufferSize: 128);
    /// mixer.AddChip(ay38910);
    /// mixer.AddChip(sid);
    ///
    /// // In audio callback:
    /// mixer.Render(stereoBuffer, offset: 0, frameCount: 128);
    /// </code>
    /// </summary>
    public class SoundMixer : ISoundMixer, IAudioStatistics, IDisposable
    {
        private const int WaveformSampleCount = 2048;

        private readonly List<ISoundChip> _chips = new List<ISoundChip>();
        private readonly Dictionary<ISoundChip, AudioRingBuffer> _ringBuffers = new Dictionary<ISoundChip, AudioRingBuffer>();

        // The right side of the chips that have two; _ringBuffers then holds the left. The right one is
        // written last and read last, so a frame that is in it is in both.
        private readonly Dictionary<ISoundChip, AudioRingBuffer> _rightRingBuffers = new Dictionary<ISoundChip, AudioRingBuffer>();

        // One for each chip: makes its samples fit the device when the machine does not run at 1.0.
        private readonly Dictionary<ISoundChip, SoundSpeedConverter> _converters = new Dictionary<ISoundChip, SoundSpeedConverter>();

        // One for each chip: no click where its samples run out.
        private readonly Dictionary<ISoundChip, SoundGapFade> _fades = new Dictionary<ISoundChip, SoundGapFade>();

        // Set by the host's thread, read by the machine's (see SetRunSpeed).
        private double _runSpeed = 1.0;
        private readonly int _sampleRate;
        private readonly int _bufferSize;
        private readonly int _ringBufferCapacity;

        // Statistics — atomic counters for real-time safety.
        private long _samplesGenerated;
        private long _samplesConsumed;
        private long _underrunCount;
        private long _overrunCount;
        private long _clippedSamples;
        private float _peakLevel;
        private double _rmsAccumulator;
        private int _rmsSampleCount;

        // Statistics monitor thread.
        private Thread? _statsThread;
        private volatile bool _running;
        private readonly int _statsUpdateIntervalMs = 100;
        private readonly object _snapshotLock = new object();
        private AudioSnapshot _snapshot;

        // Waveform visualisation — filled by the stats thread, not the hot audio path.
        private readonly Dictionary<ISoundChip, float[]> _visualizationBuffers = new Dictionary<ISoundChip, float[]>();
        private readonly object _visualizationLock = new object();
        private readonly float[] _tempVisualizationBuffer = new float[WaveformSampleCount];

        /// <summary>Master volume multiplier in <c>[0.0, 1.0]</c>. Applied after per-chip mixing.</summary>
        public float MasterVolume { get; set; } = 1.0f;

        /// <summary>Master mute override — when true, <see cref="Render"/> outputs silence regardless of chip states.</summary>
        public bool MasterMuted { get; set; } = false;

        /// <inheritdoc/>
        public int SampleRate => _sampleRate;

        /// <summary>Number of chips currently registered with the mixer.</summary>
        public int ChipCount => _chips.Count;

        /// <summary>Construct a mixer. <paramref name="bufferSize"/> is the stereo-frame count each <see cref="Render"/> call produces. <paramref name="ringBufferCapacity"/> is per-chip ring buffer size in samples (default ~185 ms @ 44.1 kHz).</summary>
        public SoundMixer(int sampleRate = 44100, int bufferSize = 128, int ringBufferCapacity = 8192)
        {
            _sampleRate = sampleRate;
            _bufferSize = bufferSize;
            _ringBufferCapacity = ringBufferCapacity;

            StartStatisticsMonitor();
            Logger.Log($"[SOUND MIXER] Initialized: {sampleRate}Hz, {bufferSize} frames buffer, {ringBufferCapacity} sample ring buffers", Logger.LogLevel.Device);
        }

        /// <summary>Register a chip. The mixer sets the chip's sample rate, allocates its ring buffer, and adds a visualisation buffer for oscilloscope display.</summary>
        public void AddChip(ISoundChip chip)
        {
            if (chip == null) throw new ArgumentNullException(nameof(chip));
            if (_chips.Contains(chip))
            {
                Logger.Log($"[SOUND MIXER] Chip {chip.GetType().Name} already added", Logger.LogLevel.Warning);
                return;
            }

            chip.SetSampleRate(_sampleRate);
            chip.RegisterWithSoundMixer(this);
            _chips.Add(chip);
            _ringBuffers[chip] = new AudioRingBuffer(_ringBufferCapacity);
            if (chip.SoundState.Stereo) _rightRingBuffers[chip] = new AudioRingBuffer(_ringBufferCapacity);
            _fades[chip] = new SoundGapFade();
            _converters[chip] = new SoundSpeedConverter((left, right) => Queue(chip, left, right));

            lock (_visualizationLock)
            {
                _visualizationBuffers[chip] = new float[WaveformSampleCount];
            }

            Logger.Log($"[SOUND MIXER] Added {chip.GetType().Name} with {_ringBufferCapacity} sample buffer (total: {_chips.Count} chips)", Logger.LogLevel.Device);
        }

        /// <summary>Remove a previously registered chip. Returns true when the chip was found and removed.</summary>
        public bool RemoveChip(ISoundChip chip)
        {
            bool removed = _chips.Remove(chip);
            if (removed)
            {
                _ringBuffers.Remove(chip);
                _rightRingBuffers.Remove(chip);
                _converters.Remove(chip);
                _fades.Remove(chip);
                lock (_visualizationLock) { _visualizationBuffers.Remove(chip); }
                Logger.Log($"[SOUND MIXER] Removed {chip.GetType().Name} (remaining: {_chips.Count} chips)", Logger.LogLevel.Device);
            }
            return removed;
        }

        /// <inheritdoc/>
        public void PushSample(ISoundChip chip, float sample)
        {
            if (chip.SoundState.Stereo)
            {
                PushSample(chip, sample, sample);
                return;
            }
            IStereoFilter? filter = chip.SoundState.OutputFilter;
            if (filter != null)
            {
                float unused = sample;
                filter.Process(ref sample, ref unused);
            }
            FitToSpeed(chip, sample, sample);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The change is made here, where the chips hand their samples in, and not in the chips: some
        /// make their samples from a timer of their machine and cannot change their rate, and a chip
        /// that sleeps may only be touched by the machine's own thread. The samples in the buffer are
        /// always the device's, so <see cref="BufferedSamples"/> means the same at every speed.
        /// </remarks>
        public void SetRunSpeed(double speed)
        {
            if (speed > 0.0) Volatile.Write(ref _runSpeed, speed);
        }

        /// <summary>
        /// Queues a chip's sample, or at another speed than 1.0 the samples made from it.
        /// </summary>
        /// <param name="chip">The chip.</param>
        /// <param name="left">The left side.</param>
        /// <param name="right">The right side; the same as the left for a chip with one side.</param>
        private void FitToSpeed(ISoundChip chip, float left, float right)
        {
            if (!_converters.TryGetValue(chip, out SoundSpeedConverter? converter)) return;

            double speed = Volatile.Read(ref _runSpeed);
            if (speed == 1.0)
            {
                converter.Skip(left, right);
                Queue(chip, left, right);
                return;
            }

            converter.Take(left, right, speed);
        }

        /// <summary>
        /// Puts one sample for the sound device in the chip's buffer and counts it.
        /// </summary>
        /// <param name="chip">The chip.</param>
        /// <param name="left">The left side, or the only one.</param>
        /// <param name="right">The right side; not used for a chip with one side.</param>
        private void Queue(ISoundChip chip, float left, float right)
        {
            if (_rightRingBuffers.TryGetValue(chip, out AudioRingBuffer? rightBuffer))
            {
                QueueStereo(chip, rightBuffer, left, right);
                return;
            }

            float sample = left;
            if (_ringBuffers.TryGetValue(chip, out AudioRingBuffer? buffer))
            {
                if (!buffer.Write(sample))
                {
                    Interlocked.Increment(ref _overrunCount);
                }
                else
                {
                    Interlocked.Increment(ref _samplesGenerated);

                    float absSample = Math.Abs(sample);
                    if (absSample > _peakLevel) _peakLevel = absSample;
                    if (absSample > 1.0f) Interlocked.Increment(ref _clippedSamples);

                    _rmsAccumulator += sample * sample;
                    Interlocked.Increment(ref _rmsSampleCount);
                }
            }
        }

        /// <inheritdoc/>
        public void PushSample(ISoundChip chip, float left, float right)
        {
            if (!_rightRingBuffers.ContainsKey(chip))
            {
                // A chip that did not say it has two sides.
                if (!chip.SoundState.Stereo) PushSample(chip, (left + right) * 0.5f);
                return;
            }

            chip.SoundState.OutputFilter?.Process(ref left, ref right);
            FitToSpeed(chip, left, right);
        }

        /// <summary>
        /// Puts one sample of a chip with two sides in its two buffers and counts it.
        /// </summary>
        /// <param name="chip">The chip.</param>
        /// <param name="rightBuffer">The chip's buffer for the right side.</param>
        /// <param name="left">The left side.</param>
        /// <param name="right">The right side.</param>
        private void QueueStereo(ISoundChip chip, AudioRingBuffer rightBuffer, float left, float right)
        {
            if (rightBuffer.IsFull)
            {
                Interlocked.Increment(ref _overrunCount);
                return;
            }
            _ringBuffers[chip].Write(left);
            rightBuffer.Write(right);

            // One frame counts as one sample: the host paces the machine on the number of frames.
            Interlocked.Increment(ref _samplesGenerated);
            float peak = Math.Max(Math.Abs(left), Math.Abs(right));
            if (peak > _peakLevel) _peakLevel = peak;
            if (peak > 1.0f) Interlocked.Increment(ref _clippedSamples);
            _rmsAccumulator += ((left * left) + (right * right)) * 0.5;
            Interlocked.Increment(ref _rmsSampleCount);
        }

        /// <summary>Render mixed stereo audio from every registered chip. <paramref name="outputBuffer"/> is interleaved L,R,L,R…; <paramref name="frameCount"/> is the number of stereo frames produced starting at <paramref name="offset"/>.</summary>
        public void Render(float[] outputBuffer, int offset, int frameCount)
        {
            if (outputBuffer == null) throw new ArgumentNullException(nameof(outputBuffer));

            // Clamp to the CALLER'S buffer, not a fixed internal size. The host audio device
            // routinely asks for more frames than _bufferSize (e.g. SDL's 512-frame buffer
            // vs a 128-frame mixer). Filling only _bufferSize and returning left the tail of
            // the caller's buffer STALE/uninitialised — the host then played that garbage as
            // audible WHITE NOISE around the real samples. Fill every frame the caller asked
            // for (an empty ring fades to 0 = silence for the tail, never garbage).
            int maxFrames = (outputBuffer.Length - offset) / 2;
            if (frameCount > maxFrames) frameCount = maxFrames;
            if (frameCount < 0) frameCount = 0;

            int sampleCount = frameCount * 2;
            for (int i = 0; i < sampleCount; i++) outputBuffer[offset + i] = 0.0f;

            if (MasterMuted || MasterVolume <= 0.0f) return;
            if (_chips.Count == 0) return;

            for (int chipIdx = 0; chipIdx < _chips.Count; chipIdx++)
            {
                ISoundChip chip = _chips[chipIdx];

                if (!IsHeard(chip)) continue;
                if (!_ringBuffers.TryGetValue(chip, out AudioRingBuffer? ringBuffer)) continue;

                if (!_fades.TryGetValue(chip, out SoundGapFade? fade)) continue;

                _rightRingBuffers.TryGetValue(chip, out AudioRingBuffer? rightRing);

                // Pan coefficients — -1.0 hard left, 0 centre, +1.0 hard right.
                float panLeft = 1.0f;
                float panRight = 1.0f;
                if (chip.SoundState.Pan < 0.0f) panRight = 1.0f + chip.SoundState.Pan;
                else if (chip.SoundState.Pan > 0.0f) panLeft = 1.0f - chip.SoundState.Pan;

                for (int frame = 0; frame < frameCount; frame++)
                {
                    // Decide "consumed" or "underrun" from whether a sample was there BEFORE the read.
                    // Deciding it after the read, from the value and the emptiness, counted the last
                    // queued sample as an underrun whenever it was 0.0, so BufferedSamples (generated
                    // minus consumed) crept upward and the engine, which paces on it, misjudged the
                    // backlog. Only this thread reads the ring, so it cannot empty in between; the machine
                    // can fill it in between, so without a sample nothing is read at all.
                    bool hadSample = rightRing == null ? !ringBuffer.IsEmpty : !rightRing.IsEmpty;
                    float chipLeft = hadSample ? ringBuffer.ReadSingle() : 0.0f;
                    float chipRight = !hadSample ? 0.0f : rightRing == null ? chipLeft : rightRing.ReadSingle();

                    if (hadSample)
                    {
                        Interlocked.Increment(ref _samplesConsumed);
                    }
                    else
                    {
                        Interlocked.Increment(ref _underrunCount);
                    }

                    fade.Process(hadSample, ref chipLeft, ref chipRight);
                    float leftSample = chipLeft * chip.SoundState.Volume * panLeft;
                    float rightSample = chipRight * chip.SoundState.Volume * panRight;

                    int bufIdx = offset + (frame * 2);
                    outputBuffer[bufIdx] += leftSample;
                    outputBuffer[bufIdx + 1] += rightSample;
                }
            }

            if (MasterVolume != 1.0f)
            {
                for (int i = 0; i < sampleCount; i++) outputBuffer[offset + i] *= MasterVolume;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The chip with the fewest samples decides. A chip that has been empty for a while makes no sound
        /// now and does not hold the others back.
        /// </remarks>
        public int FramesReady
        {
            get
            {
                int ready = int.MaxValue;
                bool empty = false;
                for (int i = 0; i < _chips.Count; i++)
                {
                    ISoundChip chip = _chips[i];
                    if (!IsHeard(chip) || !_ringBuffers.TryGetValue(chip, out AudioRingBuffer? ring)) continue;
                    // Of a chip with two sides the right one is written last.
                    if (_rightRingBuffers.TryGetValue(chip, out AudioRingBuffer? right)) ring = right;
                    int available = ring.Available;
                    if (available == 0 && _fades.TryGetValue(chip, out SoundGapFade? fade) && fade.IsEmpty) empty = true;
                    else if (available < ready) ready = available;
                }

                return ready == int.MaxValue && empty ? 0 : ready;
            }
        }

        // Whether Render takes a chip's samples.
        private static bool IsHeard(ISoundChip chip)
        {
            return chip.SoundState.Enabled && !chip.SoundState.Muted && chip.SoundState.Volume > 0.0f;
        }

        /// <summary>All currently-registered chips, in registration order.</summary>
        public IReadOnlyList<ISoundChip> GetChips() => _chips.AsReadOnly();

        /// <summary>Reset every registered chip to its power-on state.</summary>
        public void Reset()
        {
            for (int i = 0; i < _chips.Count; i++) _chips[i].Reset();
            Logger.Log($"[SOUND MIXER] Reset {_chips.Count} sound chips", Logger.LogLevel.Device);
        }

        // ── Waveform visualisation (non-hot-path) ───────────────────────────

        /// <summary>Snapshot of the most recent <see cref="WaveformSampleCount"/> samples for the given chip — used by oscilloscope UI. Returns a copy so the caller can read without locking.</summary>
        public float[] GetChipWaveform(ISoundChip chip)
        {
            lock (_visualizationLock)
            {
                if (_visualizationBuffers.TryGetValue(chip, out float[]? buffer))
                {
                    float[] copy = new float[buffer.Length];
                    Array.Copy(buffer, copy, buffer.Length);
                    return copy;
                }
            }
            return Array.Empty<float>();
        }

        /// <summary>
        /// Copy the chip's most recent samples straight out of its ring, oldest first, without
        /// consuming them and without allocating. Returns how many were copied (0 when the chip is
        /// unknown or has produced nothing yet); the rest of <paramref name="destination"/> is cleared.
        /// </summary>
        /// <remarks>
        /// This is the live path for an oscilloscope. <see cref="GetChipWaveformNonAlloc"/> hands out
        /// the copy the statistics thread refreshes on its own schedule, so it can be a few hundred
        /// milliseconds stale; this reads what the chip pushed up to this very call. The ring is
        /// written by the emulation thread and read by the audio thread; a peek from a third thread
        /// can see a sample or two mid-flight, which for a picture is harmless and is exactly what the
        /// statistics thread already does.
        /// </remarks>
        /// <param name="chip">A registered chip.</param>
        /// <param name="destination">Receives up to its length of the newest samples, oldest first.</param>
        /// <returns>Samples copied.</returns>
        public int PeekRecentSamples(ISoundChip chip, float[] destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (!_ringBuffers.TryGetValue(chip, out AudioRingBuffer? ring))
            {
                Array.Clear(destination, 0, destination.Length);
                return 0;
            }

            int copied = ring.PeekRecent(destination, 0, destination.Length);
            if (_rightRingBuffers.TryGetValue(chip, out AudioRingBuffer? right)) right.AverageRecent(destination, copied);
            if (copied < destination.Length) Array.Clear(destination, copied, destination.Length - copied);
            return copied;
        }

        /// <summary>Copy the chip's most recent samples into <paramref name="destination"/> without allocating. Fills the remainder with silence when the destination is larger than the chip's buffer.</summary>
        public void GetChipWaveformNonAlloc(ISoundChip chip, float[] destination)
        {
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            lock (_visualizationLock)
            {
                if (_visualizationBuffers.TryGetValue(chip, out float[]? buffer))
                {
                    int count = Math.Min(destination.Length, buffer.Length);
                    Array.Copy(buffer, destination, count);
                    for (int i = count; i < destination.Length; i++) destination[i] = 0.0f;
                }
                else
                {
                    Array.Clear(destination, 0, destination.Length);
                }
            }
        }

        /// <summary>Human-readable class names of every registered chip — used by chip-picker UI.</summary>
        public List<string> GetChipNames()
        {
            List<string> names = new List<string>();
            for (int i = 0; i < _chips.Count; i++) names.Add(_chips[i].GetType().Name);
            return names;
        }

        /// <summary>Chip at <paramref name="index"/> in registration order, or null if out of range.</summary>
        public ISoundChip? GetChipByIndex(int index)
        {
            if (index >= 0 && index < _chips.Count) return _chips[index];
            return null;
        }

        /// <summary>Human-readable dump of mixer state — used by the debug panel.</summary>
        public List<string> GetMixerInfo()
        {
            List<string> info = new List<string>();
            info.Add($"Sound Mixer: {_sampleRate}Hz, {_bufferSize} frames");
            info.Add($"Master Volume: {MasterVolume:F2}, Muted: {MasterMuted}");
            info.Add($"Registered Chips: {_chips.Count}");
            info.Add(string.Empty);
            for (int i = 0; i < _chips.Count; i++)
            {
                ISoundChip chip = _chips[i];
                info.Add($"Chip {i + 1}: {chip.GetType().Name}");
                info.Add($"  Enabled: {chip.SoundState.Enabled}, Muted: {chip.SoundState.Muted}");
                info.Add($"  Volume: {chip.SoundState.Volume:F2}, Pan: {chip.SoundState.Pan:F2}");
                info.Add($"  Sample Rate: {chip.SoundState.SampleRate}Hz");
                info.Add(string.Empty);
            }
            return info;
        }

        // ── IAudioStatistics ────────────────────────────────────────────────

        /// <inheritdoc/>
        public long SamplesGenerated => Interlocked.Read(ref _samplesGenerated);
        /// <inheritdoc/>
        public long SamplesConsumed => Interlocked.Read(ref _samplesConsumed);

        /// <inheritdoc/>
        /// <remarks>
        /// PER-CHIP backlog (audio latency in frames), NOT the sum across chips. The
        /// generated/consumed counters tally every chip's pushes/reads, so a machine
        /// with N sound chips accumulates N samples per output frame; dividing by the
        /// chip count yields the actual queued-frame depth. This matters because the
        /// host's audio back-pressure sleeps the emulation while this exceeds a fixed
        /// high-water mark — if it scaled with chip count, a 2-chip machine (ZX
        /// Spectrum 128: Beeper + AY) would throttle twice as hard and run at half
        /// real-time for the same audio latency.
        /// </remarks>
        public int BufferedSamples
        {
            get
            {
                int chips = _chips.Count;
                if (chips <= 0) return _deviceBacklog;
                long generated = Interlocked.Read(ref _samplesGenerated);
                long consumed = Interlocked.Read(ref _samplesConsumed);
                long perChip = (generated - consumed) / chips;
                return (perChip < 0 ? 0 : (int)perChip) + _deviceBacklog;
            }
        }

        // Written by the sound thread, read by the machine's thread.
        private volatile int _deviceBacklog;

        /// <inheritdoc/>
        public int DeviceBacklog
        {
            get { return _deviceBacklog; }
            set { _deviceBacklog = value; }
        }

        /// <inheritdoc/>
        /// <remarks>The per-chip ring depth (the latency ceiling), to match the per-chip <see cref="BufferedSamples"/>.</remarks>
        public int BufferCapacity => _ringBufferCapacity;

        /// <inheritdoc/>
        public double DriftSamples
        {
            get
            {
                int buffered = BufferedSamples;
                int target = BufferCapacity / 2;
                return buffered - target;
            }
        }

        /// <inheritdoc/>
        public double DriftMilliseconds => DriftSamples / (_sampleRate / 1000.0);

        /// <inheritdoc/>
        public double SyncQuality
        {
            get
            {
                int capacity = BufferCapacity;
                if (capacity == 0) return 1.0;
                double drift = Math.Abs(DriftSamples);
                double maxDrift = capacity / 2.0;
                return 1.0 - Math.Min(1.0, drift / maxDrift);
            }
        }

        /// <inheritdoc/>
        public long UnderrunCount => Interlocked.Read(ref _underrunCount);
        /// <inheritdoc/>
        public long OverrunCount => Interlocked.Read(ref _overrunCount);
        /// <inheritdoc/>
        public double AverageLatencyMs => (BufferedSamples / (double)_sampleRate) * 1000.0;
        /// <inheritdoc/>
        public double MaxLatencyMs => (BufferCapacity / (double)_sampleRate) * 1000.0;
        /// <inheritdoc/>
        public float PeakLevel => _peakLevel;
        /// <inheritdoc/>
        public float RmsLevel { get; private set; }
        /// <inheritdoc/>
        public long ClippedSamples => Interlocked.Read(ref _clippedSamples);
        /// <inheritdoc/>
        public DateTime LastUpdateTime { get; private set; } = DateTime.UtcNow;

        /// <summary>Thread-safe snapshot of the most recent statistics pass — safe for UI polling.</summary>
        public AudioSnapshot GetSnapshot()
        {
            lock (_snapshotLock) { return _snapshot; }
        }

        /// <summary>High-level health verdict derived from the current metrics.</summary>
        public AudioHealthState GetHealth()
        {
            if (MasterMuted) return AudioHealthState.Muted;

            int buffered = BufferedSamples;
            int capacity = BufferCapacity;

            if (buffered < 128) return AudioHealthState.UnderrunImminent;
            if (buffered > capacity - 128) return AudioHealthState.OverrunImminent;
            if (Math.Abs(DriftSamples) > (capacity / 2) * 0.25) return AudioHealthState.SlightDrift;
            return AudioHealthState.Ok;
        }

        // ── Statistics monitor ──────────────────────────────────────────────

        private void StartStatisticsMonitor()
        {
            _running = true;
            _statsThread = new Thread(StatisticsLoop!)
            {
                IsBackground = true,
                Priority = ThreadPriority.BelowNormal,
                Name = "SoundMixer Statistics"
            };

            try
            {
                _statsThread.Start(new WeakReference<SoundMixer>(this));
                Logger.Log("[SOUND MIXER] Statistics monitor started", Logger.LogLevel.Device);
            }
            catch (PlatformNotSupportedException)
            {
                // Single-threaded runtimes (browser/WebAssembly) cannot start a background thread. The
                // statistics monitor is purely diagnostic (RMS / peak / health sampling), so degrade
                // gracefully: drop the thread, leave the stats at their defaults, and let audio run.
                _running = false;
                _statsThread = null;
                Logger.Log("[SOUND MIXER] Statistics monitor unavailable on this platform (no background threads); continuing without it.", Logger.LogLevel.Device);
            }
        }

        private void StopStatisticsMonitor()
        {
            _running = false;
            _statsThread?.Join(1000);
            Logger.Log("[SOUND MIXER] Statistics monitor stopped", Logger.LogLevel.Device);
        }

        // Static, with a weak reference: a running thread keeps what it holds, and a host that only
        // drops a machine never disposes its mixer, so every such machine stayed in memory with its
        // thread (32 PC/AT machines in one heap, 2026-12-02). The loop ends with the mixer.
        private static void StatisticsLoop(object state)
        {
            WeakReference<SoundMixer> owner = (WeakReference<SoundMixer>)state;
            while (StatisticsPass(owner, out int wait)) Thread.Sleep(wait);
        }

        // A method of its own so no local of the loop holds the mixer while the thread sleeps.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool StatisticsPass(WeakReference<SoundMixer> owner, out int wait)
        {
            wait = 0;
            if (!owner.TryGetTarget(out SoundMixer? mixer) || !mixer._running) return false;
            mixer.CollectStatistics();
            wait = mixer._statsUpdateIntervalMs;
            return true;
        }

        private void CollectStatistics()
        {
            try
            {
                long generated = Interlocked.Read(ref _samplesGenerated);
                long consumed = Interlocked.Read(ref _samplesConsumed);
                int buffered = BufferedSamples;   // per-chip backlog (see property remarks)

                float peak = Interlocked.Exchange(ref _peakLevel, 0.0f);

                double rmsSum = Interlocked.Exchange(ref _rmsAccumulator, 0.0);
                int rmsCount = Interlocked.Exchange(ref _rmsSampleCount, 0);
                float rms = rmsCount > 0 ? (float)Math.Sqrt(rmsSum / rmsCount) : 0.0f;
                RmsLevel = rms;

                int capacity = BufferCapacity;
                int target = capacity / 2;
                double driftSamples = buffered - target;
                double driftMs = driftSamples / (_sampleRate / 1000.0);

                double syncQuality = 1.0;
                if (capacity > 0)
                {
                    double maxDrift = capacity / 2.0;
                    syncQuality = 1.0 - Math.Min(1.0, Math.Abs(driftSamples) / maxDrift);
                }

                double avgLatency = (buffered / (double)_sampleRate) * 1000.0;
                double maxLatency = (capacity / (double)_sampleRate) * 1000.0;

                lock (_snapshotLock)
                {
                    _snapshot = new AudioSnapshot
                    {
                        SamplesGenerated = generated,
                        SamplesConsumed = consumed,
                        BufferedSamples = buffered,
                        BufferCapacity = capacity,
                        DriftSamples = driftSamples,
                        DriftMilliseconds = driftMs,
                        SyncQuality = syncQuality,
                        UnderrunCount = Interlocked.Read(ref _underrunCount),
                        OverrunCount = Interlocked.Read(ref _overrunCount),
                        AverageLatencyMs = avgLatency,
                        MaxLatencyMs = maxLatency,
                        PeakLevel = peak,
                        RmsLevel = rms,
                        ClippedSamples = Interlocked.Read(ref _clippedSamples),
                        Timestamp = DateTime.UtcNow
                    };
                }

                LastUpdateTime = DateTime.UtcNow;
                UpdateVisualizationBuffers();
            }
            catch (Exception ex)
            {
                Logger.Log($"[SOUND MIXER] Statistics collection error: {ex.Message}", Logger.LogLevel.Error);
            }
        }

        private void UpdateVisualizationBuffers()
        {
            for (int i = 0; i < _chips.Count; i++)
            {
                ISoundChip chip = _chips[i];
                if (!_ringBuffers.TryGetValue(chip, out AudioRingBuffer? ringBuffer)) continue;

                int available = ringBuffer.Available;
                int toRead = Math.Min(WaveformSampleCount, available);
                if (toRead == 0) continue;

                toRead = ringBuffer.PeekRecent(_tempVisualizationBuffer, 0, toRead);
                if (_rightRingBuffers.TryGetValue(chip, out AudioRingBuffer? rightRing)) rightRing.AverageRecent(_tempVisualizationBuffer, toRead);

                lock (_visualizationLock)
                {
                    if (_visualizationBuffers.TryGetValue(chip, out float[]? vizBuffer))
                    {
                        Array.Copy(_tempVisualizationBuffer, 0, vizBuffer, 0, toRead);
                        if (toRead < WaveformSampleCount) Array.Clear(vizBuffer, toRead, WaveformSampleCount - toRead);
                    }
                }
            }
        }

        // ── IDisposable ─────────────────────────────────────────────────────

        private bool _disposed;

        /// <summary>Stop the statistics thread, clear all ring buffers, and release every chip reference.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            StopStatisticsMonitor();
            for (int i = 0; i < _chips.Count; i++)
            {
                if (_ringBuffers.TryGetValue(_chips[i], out AudioRingBuffer? buffer)) buffer.Clear();
            }
            _chips.Clear();
            _ringBuffers.Clear();
            _rightRingBuffers.Clear();
            _converters.Clear();
            _fades.Clear();
            _disposed = true;
            Logger.Log("[SOUND MIXER] Disposed", Logger.LogLevel.Device);
        }
    }
}
