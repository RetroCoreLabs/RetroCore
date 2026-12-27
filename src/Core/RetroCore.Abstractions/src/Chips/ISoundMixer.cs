//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Mixer contract referenced by <see cref="ISoundChip"/>. Follows the
    /// push-per-chip pattern: each registered chip pushes mono samples via
    /// <see cref="PushSample(ISoundChip, float)"/> during its clock tick; the mixer buffers per
    /// chip, applies volume / pan / mute from <see cref="SoundChipState"/>,
    /// converts to stereo, and renders mixed output on demand.
    ///
    /// <para>The concrete implementation (ring buffers, sample-rate
    /// conversion, statistics thread) lives in <c>Chips.Base</c>; this
    /// interface keeps the chip contract free of audio-pipeline details.</para>
    /// </summary>
    public interface ISoundMixer
    {
        /// <summary>Sample rate the mixer expects. Chips match this rate via <see cref="ISoundChip.SetSampleRate"/>.</summary>
        int SampleRate { get; }

        /// <summary>Push a mono sample from a specific chip. The mixer resolves the chip's ring buffer, applies statistics tracking, and queues the sample for the next <c>Render</c> cycle.</summary>
        /// <param name="chip">Source chip. Must have been registered via <c>AddChip</c> on the concrete mixer.</param>
        /// <param name="sample">Mono amplitude in the range roughly -1.0 .. +1.0. Values outside this range are clipped at render time and counted against the mixer's clipped-sample statistic.</param>
        void PushSample(ISoundChip chip, float sample);

        /// <summary>
        /// Push one sample for each side from a chip with a left and a right output. A mixer that does
        /// not keep the sides apart gets the mean of the two.
        /// </summary>
        /// <param name="chip">
        /// Source chip, registered with <see cref="SoundChipState.Stereo"/> set.
        /// </param>
        /// <param name="left">
        /// Left amplitude, in the same range as a mono sample.
        /// </param>
        /// <param name="right">
        /// Right amplitude.
        /// </param>
        void PushSample(ISoundChip chip, float left, float right) => PushSample(chip, (left + right) * 0.5f);

        /// <summary>
        /// Pull <paramref name="frameCount"/> mixed stereo frames into
        /// <paramref name="outputBuffer"/> starting at <paramref name="offset"/>.
        /// Each frame is two consecutive floats (L, R). Consumed by the host
        /// audio callback (SDL / WASAPI / etc.) — renders from the per-chip
        /// ring buffers written by <see cref="PushSample(ISoundChip, float)"/>.
        /// </summary>
        /// <param name="outputBuffer">Interleaved stereo float buffer. Length must be ≥ <paramref name="offset"/> + 2 × <paramref name="frameCount"/>.</param>
        /// <param name="offset">Starting index within <paramref name="outputBuffer"/>.</param>
        /// <param name="frameCount">Number of stereo frames to render.</param>
        void Render(float[] outputBuffer, int offset, int frameCount);

        /// <summary>
        /// Says how fast the machine runs, so its sound fits the sound device at that speed.
        /// </summary>
        /// <param name="speed">
        /// 1.0 is the machine's rated speed, 2.0 is twice that. Zero and less are ignored.
        /// </param>
        /// <remarks>
        /// The chips make a fixed number of samples for each second of the machine's time, so at 2.0
        /// twice as many come in as the device takes. A mixer that does not convert them ignores this.
        /// It may be called while the machine runs.
        /// </remarks>
        void SetRunSpeed(double speed)
        {
        }
    }
}
