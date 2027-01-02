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
        /// Gets the name the tape gives this place: the name of a program in its header, or the text of a mark that
        /// names a part of the tape. Empty for a block with no name.
        /// </summary>
        public string Name { get; private set; } = string.Empty;

        /// <summary>
        /// Gets what the deck does when it comes to the block.
        /// </summary>
        public virtual TapeControl Control => TapeControl.None;

        /// <summary>
        /// Gets the number that goes with <see cref="Control"/>: blocks to jump, or times to repeat.
        /// </summary>
        public virtual int ControlValue => 0;

        /// <summary>
        /// Gets where the block starts in the tape file, counted in bytes from the start of the file. 0 for a block
        /// that was not read from a file.
        /// </summary>
        public long FileOffset { get; private set; }

        /// <summary>
        /// Gets how many bytes of the tape file the block takes, with its own header. 0 for a block that was not read
        /// from a file.
        /// </summary>
        public long FileLength { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the tape can be moved to a place inside the block. False for a block with a
        /// pilot tone and data, which only loads from its start; true for a recording, which is one long row of
        /// pulses with no start of its own.
        /// </summary>
        public virtual bool CanStartInside => false;

        /// <summary>
        /// Says where in the tape file the block was read from.
        /// </summary>
        /// <param name="offset">
        /// The first byte of the block in the file.
        /// </param>
        /// <param name="length">
        /// The number of bytes the block takes in the file.
        /// </param>
        /// <returns>
        /// The block itself.
        /// </returns>
        public TapeBlock PlaceInFile(long offset, long length)
        {
            FileOffset = offset;
            FileLength = length;
            return this;
        }

        /// <summary>
        /// Gives the block the name the tape has for this place.
        /// </summary>
        /// <param name="name">
        /// The name. Blanks at its ends are taken off.
        /// </param>
        /// <returns>
        /// The block itself.
        /// </returns>
        public TapeBlock Named(string name)
        {
            Name = (name ?? string.Empty).Trim();
            return this;
        }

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
