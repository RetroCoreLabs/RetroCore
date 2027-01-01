//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.ZXSpectrum.Tape
{
    /// <summary>
    /// Several parts played one after the other that count as one block of the tape: a pilot tone, its sync pulses, the
    /// data and the pause after them.
    /// </summary>
    /// <remarks>
    /// The jump, loop and call blocks of a TZX file count blocks ("All blocks are included in the block count!",
    /// "TZX format", revision 1.20, ID 23), so what the file holds as one block stays one block here.
    /// </remarks>
    public sealed class TapeGroupBlock : TapeBlock
    {
        private readonly TapeBlock[] _parts;
        private int _at;

        /// <summary>
        /// Makes a block from its parts.
        /// </summary>
        /// <param name="parts">
        /// The parts, in the order they are played.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        public TapeGroupBlock(TapeBlock[] parts, string description)
            : base(description)
        {
            ArgumentNullException.ThrowIfNull(parts);
            _parts = parts;
        }

        /// <summary>
        /// Makes the block the Spectrum ROM saves: pilot tone, two sync pulses, the bytes and a pause.
        /// </summary>
        /// <param name="data">
        /// The bytes as they are on the tape: flag byte, content and checksum.
        /// </param>
        /// <param name="pauseMilliseconds">
        /// The pause after the block.
        /// </param>
        /// <returns>
        /// The block, with the pulse lengths of <see cref="TapeTiming"/>.
        /// </returns>
        public static TapeGroupBlock RomBlock(byte[] data, int pauseMilliseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            int pilot = data.Length == 0 ? TapeTiming.DataPilotPulses : TapeTiming.PilotPulses(data[0]);
            return TurboBlock(
                data, TapeTiming.PilotPulse, pilot, TapeTiming.FirstSyncPulse, TapeTiming.SecondSyncPulse, TapeTiming.ZeroBitPulse,
                TapeTiming.OneBitPulse, 8, pauseMilliseconds, "standard block, " + data.Length + " bytes");
        }

        /// <summary>
        /// Makes a block laid out as the ROM's, with pulse lengths of its own.
        /// </summary>
        /// <param name="data">
        /// The bytes as they are on the tape.
        /// </param>
        /// <param name="pilotPulse">
        /// Length of one pilot pulse, in T-states.
        /// </param>
        /// <param name="pilotPulses">
        /// Number of pilot pulses.
        /// </param>
        /// <param name="firstSync">
        /// Length of the first sync pulse.
        /// </param>
        /// <param name="secondSync">
        /// Length of the second sync pulse.
        /// </param>
        /// <param name="zeroPulse">
        /// Length of one pulse of a bit that is 0.
        /// </param>
        /// <param name="onePulse">
        /// Length of one pulse of a bit that is 1.
        /// </param>
        /// <param name="usedBitsInLastByte">
        /// How many bits of the last byte are played, 1 to 8.
        /// </param>
        /// <param name="pauseMilliseconds">
        /// The pause after the block.
        /// </param>
        /// <param name="description">
        /// A short text that says what the block is.
        /// </param>
        /// <returns>
        /// The block.
        /// </returns>
        public static TapeGroupBlock TurboBlock(
            byte[] data, int pilotPulse, int pilotPulses, int firstSync, int secondSync, int zeroPulse, int onePulse, int usedBitsInLastByte,
            int pauseMilliseconds, string description)
        {
            TapeBlock[] parts =
            {
                TapePulseBlock.Tone(pilotPulse, pilotPulses, "pilot"),
                TapePulseBlock.Pulses(new[] { firstSync, secondSync }, "sync"),
                TapeDataBlock.TwoPulseBits(data, usedBitsInLastByte, zeroPulse, onePulse, "data"),
                TapePauseBlock.Milliseconds(pauseMilliseconds),
            };
            return new TapeGroupBlock(parts, description);
        }

        /// <inheritdoc/>
        public override void Restart()
        {
            _at = 0;
            for (int i = 0; i < _parts.Length; i++) _parts[i].Restart();
        }

        /// <inheritdoc/>
        public override bool NextPulse(ref TapeSignal signal, out int duration)
        {
            while (_at < _parts.Length)
            {
                if (_parts[_at].NextPulse(ref signal, out duration)) return true;
                _at++;
            }
            duration = 0;
            return false;
        }
    }
}
