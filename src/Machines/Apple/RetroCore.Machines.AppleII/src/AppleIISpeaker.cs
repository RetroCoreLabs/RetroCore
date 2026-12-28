//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Apple II speaker — a single-bit audio device driven by every access
    /// to soft switch <c>$C030</c>. The real silicon toggles the speaker
    /// cone position on each read or write of that address; Applesoft's
    /// <c>BELL</c> routine at <c>$FBDD</c> drives it ~500 times over ~100 ms
    /// to produce a ~1 kHz tone (CTRL-G or <c>PRINT CHR$(7)</c>).
    ///
    /// <para><b>Emulation model.</b> The chip maintains a single-bit cone
    /// state. <see cref="Click"/> (invoked from the soft-switch handler)
    /// flips the bit. <see cref="EmitSample"/> is called at the audio
    /// sample rate (by the scheduler) and pushes the current bit to the
    /// mixer as a mono sample in the range <c>[-0.5, +0.5]</c>. This is a
    /// naive square-wave model — no filtering, no cycle-exact pulse shaping
    /// — but it matches the 1-bit hardware well enough that the bell,
    /// Lemonade Stand SFX, and typical games sound right.</para>
    /// </summary>
    public sealed class AppleIISpeaker : IChip, ISoundChip, ISchedulableDevice
    {
        /// <summary>Peak amplitude of the square wave. Kept modest so mixing with future chips doesn't clip.</summary>
        public const float Amplitude = 0.35f;

        private readonly SoundChipState _state = new SoundChipState();
        private int _sampleRate = 44100;
        private bool _cone;   // false = -Amplitude, true = +Amplitude.
        private long _clickCount;

        // Emission model — see comment on EmitSample. We don't push the cone
        // DC level directly because modern audio drivers HP-filter DC to
        // silence; instead we track how many clicks happened since the last
        // emit and push the *edge count* as a signed impulse. This gives an
        // audible square-wave during BELL runs and silence when idle.
        private int _pendingClickDelta;
        private float _lastEmittedLevel;

        /// <summary>True while the speaker cone is in the "up" position — visible for tests / diagnostics.</summary>
        public bool ConeUp => _cone;

        /// <summary>Total number of <see cref="Click"/> calls since construction — diagnostic only (not cleared on Reset so tests can compare before/after).</summary>
        public long ClickCount => _clickCount;

        // ── IChip ────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name => "AppleIISpeaker";

        /// <inheritdoc/>
        public string ChipType => "Speaker";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public void Reset()
        {
            _cone = false;
        }

        // ── ISoundChip ───────────────────────────────────────────────────────

        /// <inheritdoc/>
        public SoundChipState SoundState => _state;

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _sampleRate = hz;   // SoundChipState.SampleRate is assembly-internal; keep a local copy.
        }

        /// <summary>Current sample rate the mixer is driving us at (Hz).</summary>
        public int SampleRate => _sampleRate;

        /// <inheritdoc/>
        public int Render(float[] buffer, int offset, int length)
        {
            // Pull fallback — the push path (<see cref="EmitSample"/>) is the
            // normal one; this fills silence if the mixer pulls without
            // enough pushed samples.
            float v = _cone ? Amplitude : -Amplitude;
            for (int i = 0; i < length; i++)
            {
                buffer[offset + i * 2] = v;
                buffer[offset + i * 2 + 1] = v;
            }
            return length;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _state.RegisterWithSoundMixer(mixer);
        }

        // ── ISchedulableDevice ───────────────────────────────────────────────

        /// <summary>Makes one sound sample. The scheduler calls it at the sample rate.</summary>
        /// <param name="tick">The scheduler's tick; not used.</param>
        public void Clock(in SchedulerTick tick) => EmitSample();

        // ── Speaker-specific API ─────────────────────────────────────────────

        /// <summary>Toggle the cone. Invoked once per CPU access to <c>$C030</c> (read or write — the real silicon doesn't distinguish).</summary>
        public void Click()
        {
            _cone = !_cone;
            _clickCount++;
            _pendingClickDelta++;
        }

        /// <summary>
        /// Push one audio sample to the mixer. Emission model:
        /// <list type="bullet">
        ///   <item><description>If one or more clicks happened since the previous emit, push a sample reflecting the NEW cone state and decay the pending counter.</description></item>
        ///   <item><description>If no clicks happened, push a sample that decays exponentially back toward zero.</description></item>
        /// </list>
        /// <para>This produces an audible square wave while <c>$C030</c> is
        /// being toggled (BELL, game SFX, Moebius FX etc.) and clean silence
        /// when the CPU stops accessing the speaker — which is what the
        /// real hardware sounds like after audio-driver AC-coupling removes
        /// the DC offset.</para>
        /// </summary>
        public void EmitSample()
        {
            if (!IsEnabled || _state.Muted) return;
            ISoundMixer? mixer = _state.Mixer;
            if (mixer == null) return;

            float target;
            if (_pendingClickDelta > 0)
            {
                target = _cone ? Amplitude : -Amplitude;
                _pendingClickDelta = 0;
            }
            else
            {
                // Decay toward zero (~1-second time constant at 44.1 kHz).
                target = _lastEmittedLevel * 0.9995f;
                if (System.Math.Abs(target) < 0.0005f) target = 0f;
            }
            _lastEmittedLevel = target;
            mixer.PushSample(this, target);
        }
    }
}
