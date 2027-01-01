//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// One block of a tape: something the deck plays as pulses, or a mark that steers it or only says something.
    /// </summary>
    /// <remarks>
    /// A block remembers how far it has been played, so one list of blocks belongs to one deck.
    /// </remarks>
    public abstract class TapeBlock
    {
        /// <summary>
        /// Makes a block.
        /// </summary>
        /// <param name="description">
        /// A short text that says what the block is, for a list of the tape.
        /// </param>
        protected TapeBlock(string description)
        {
            Description = description;
        }

        /// <summary>
        /// Gets a short text that says what the block is.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Gets what the deck does when it comes to the block.
        /// </summary>
        public virtual TapeControl Control => TapeControl.None;

        /// <summary>
        /// Gets the number that goes with <see cref="Control"/>: blocks to jump, or times to repeat.
        /// </summary>
        public virtual int ControlValue => 0;

        /// <summary>
        /// Puts the block back at its first pulse.
        /// </summary>
        public abstract void Restart();

        /// <summary>
        /// Gives the next pulse of the block.
        /// </summary>
        /// <param name="signal">
        /// The levels of the tape. The block sets the level of its pulse, and the level a pulse after it would have.
        /// </param>
        /// <param name="duration">
        /// How long the pulse lasts, in T-states. 0 is allowed: the levels change and no time passes.
        /// </param>
        /// <returns>
        /// True when a pulse was given; false when the block is at its end, and then <paramref name="duration"/> is 0.
        /// </returns>
        public abstract bool NextPulse(ref TapeSignal signal, out int duration);
    }
}
