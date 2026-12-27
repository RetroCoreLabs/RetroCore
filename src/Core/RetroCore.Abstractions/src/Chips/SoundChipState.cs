//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Runtime state + configuration shared by every <see cref="ISoundChip"/>.
    /// Typically held as a <c>SoundState</c> composition property so chip
    /// implementations don't duplicate per-chip volume / pan / mute / mixer
    /// wiring logic.
    /// </summary>
    public class SoundChipState
    {
        private float _volume = 1.0f;
        private float _pan = 0.0f;
        private int _sampleRate = 44100;

        /// <summary>When false the chip produces no output and is skipped by the mixer.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>When true the chip continues running but its output is silenced.</summary>
        public bool Muted { get; set; } = false;

        /// <summary>Chip-level volume multiplier, clamped to <c>[0.0, 1.0]</c>.</summary>
        public float Volume
        {
            get => _volume;
            set => _volume = Math.Clamp(value, 0.0f, 1.0f);
        }

        /// <summary>Stereo panning, clamped to <c>[-1.0, 1.0]</c> — -1 = hard left, 0 = centre, +1 = hard right.</summary>
        public float Pan
        {
            get => _pan;
            set => _pan = Math.Clamp(value, -1.0f, 1.0f);
        }

        /// <summary>Sample rate the chip is generating audio at (Hz). Set by the mixer to match its own rate.</summary>
        public int SampleRate
        {
            get => _sampleRate;
            internal set => _sampleRate = value;
        }

        /// <summary>Mixer the chip is currently registered with. Null until <see cref="RegisterWithSoundMixer"/> is called.</summary>
        public ISoundMixer? Mixer { get; set; }

        /// <summary>
        /// True for a chip with a left and a right output, which pushes both with
        /// <see cref="ISoundMixer.PushSample(ISoundChip, float, float)"/>.
        /// </summary>
        /// <remarks>
        /// Set before the chip is added to a mixer: the mixer then keeps the two sides apart. The pan
        /// setting of such a chip is a balance: it makes the other side quieter.
        /// </remarks>
        public bool Stereo { get; init; }

        /// <summary>
        /// What the board does to the sound between the chip and the output, or null for nothing. The
        /// mixer passes each sample through it as the chip pushes it.
        /// </summary>
        public IStereoFilter? OutputFilter { get; set; }

        /// <summary>Attach this chip's state to the supplied mixer so subsequent sample pushes route through it.</summary>
        public void RegisterWithSoundMixer(ISoundMixer mixer) => Mixer = mixer;
    }
}
