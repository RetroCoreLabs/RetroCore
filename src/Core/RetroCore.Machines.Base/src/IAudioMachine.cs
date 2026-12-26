//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines that produce audio output. The
    /// generic runner queries for this interface, opens an SDL audio device if
    /// it's implemented, and pulls mixed stereo samples from the
    /// <see cref="Mixer"/> on the SDL audio callback thread.
    /// </summary>
    public interface IAudioMachine
    {
        /// <summary>
        /// Sound mixer the machine writes into. The runner calls
        /// <see cref="ISoundMixer.Render(float[], int, int)"/> to pull samples
        /// at the host sample rate; the mixer is responsible for routing from
        /// the individual sound chips' ring buffers.
        /// </summary>
        ISoundMixer Mixer { get; }
    }
}
