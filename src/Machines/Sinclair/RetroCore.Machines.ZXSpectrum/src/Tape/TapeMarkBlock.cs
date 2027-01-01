//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// A block with no pulses: it steers the deck (stop, jump, loop, call), sets the level of the next pulse, or only
    /// holds a text or data that is not played.
    /// </summary>
    public sealed class TapeMarkBlock : TapeBlock
    {
        private readonly TapeControl _control;
        private readonly int _value;
        private readonly TapeStartLevel _level;
        private bool _levelSet;

        /// <summary>
        /// Makes a block that is not played and does nothing.
        /// </summary>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        public TapeMarkBlock(string description)
            : this(TapeControl.None, 0, null, TapeStartLevel.Current, description)
        {
        }

        /// <summary>
        /// Makes a block that steers the deck.
        /// </summary>
        /// <param name="control">
        /// What the deck does.
        /// </param>
        /// <param name="value">
        /// Blocks to jump, or times to repeat.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        public TapeMarkBlock(TapeControl control, int value, string description)
            : this(control, value, null, TapeStartLevel.Current, description)
        {
        }

        private TapeMarkBlock(TapeControl control, int value, int[]? targets, TapeStartLevel level, string description)
            : base(description)
        {
            _control = control;
            _value = value;
            _level = level;
            Targets = targets;
        }

        /// <inheritdoc/>
        public override TapeControl Control => _control;

        /// <inheritdoc/>
        public override int ControlValue => _value;

        /// <summary>
        /// Gets, for a call block, where each call goes, counted in blocks from the call block; null for other blocks.
        /// </summary>
        public int[]? Targets { get; }

        /// <summary>
        /// Makes a call block.
        /// </summary>
        /// <param name="targets">
        /// Where each call goes, counted in blocks from this block.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapeMarkBlock Call(int[] targets)
        {
            System.ArgumentNullException.ThrowIfNull(targets);
            return new TapeMarkBlock(TapeControl.Call, targets.Length, targets, TapeStartLevel.Current, "call " + targets.Length + " sequences");
        }

        /// <summary>
        /// Makes a block that sets the level of the pulse after it.
        /// </summary>
        /// <param name="high">
        /// True for high.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapeMarkBlock SetLevel(bool high)
        {
            return new TapeMarkBlock(
                TapeControl.None, 0, null, high ? TapeStartLevel.High : TapeStartLevel.Low, high ? "set level high" : "set level low");
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _levelSet = false;
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            // "This block sets the signal level of the subsequent pulse to be played" (TZX 1.20, ID 2B): no time passes
            // and the level on the tape now stays.
            if (_level != TapeStartLevel.Current && !_levelSet)
            {
                _levelSet = true;
                signal.NextLevel = _level == TapeStartLevel.High;
            }
            duration = 0;
            return false;
        }
    }
}
