//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Contract implemented by every emulated sound chip. Static identity is
    /// advertised through the <see cref="ChipAttribute"/>; runtime
    /// volume / pan / mixer wiring lives on <see cref="SoundChipState"/>.
    /// </summary>
    public interface ISoundChip
    {
        /// <summary>Per-chip runtime state (volume, pan, sample rate, mixer binding).</summary>
        SoundChipState SoundState { get; }

        /// <summary>Update the chip's sample rate (Hz). The mixer calls this to match its own rate.</summary>
        void SetSampleRate(int hz);

        /// <summary>Reset the chip's internal state to power-on defaults.</summary>
        void Reset();

        /// <summary>
        /// Render <paramref name="length"/> stereo frames into <paramref name="buffer"/> starting at
        /// <paramref name="offset"/>. Interleaved L,R,L,R pattern. Returns the number of frames generated.
        /// </summary>
        int Render(float[] buffer, int offset, int length);

        /// <summary>Register with a mixer so the chip can push samples directly rather than routing them through <see cref="InterruptInfo"/>.</summary>
        void RegisterWithSoundMixer(ISoundMixer mixer);
    }
}
