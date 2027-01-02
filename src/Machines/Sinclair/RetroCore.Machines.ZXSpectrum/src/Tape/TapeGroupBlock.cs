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
        // A header block on the tape: flag, kind, ten characters of name, six more bytes, checksum.
        private const int HeaderBlockBytes = 19;
        private const int HeaderNameAt = 2;
        private const int HeaderNameLength = 10;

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
        /// The block, with the pulse lengths of <see cref="TapeTiming"/>. A header block has the name of its program
        /// as its <see cref="TapeBlock.Name"/>.
        /// </returns>
        public static TapeGroupBlock RomBlock(byte[] data, int pauseMilliseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            int pilot = data.Length == 0 ? TapeTiming.DataPilotPulses : TapeTiming.PilotPulses(data[0]);
            TapeGroupBlock block = TurboBlock(
                data, TapeTiming.PilotPulse, pilot, TapeTiming.FirstSyncPulse, TapeTiming.SecondSyncPulse, TapeTiming.ZeroBitPulse,
                TapeTiming.OneBitPulse, 8, pauseMilliseconds, "standard block, " + data.Length + " bytes");
            block.Named(HeaderName(data));
            return block;
        }

        /// <summary>
        /// Reads the name of the program from a header block.
        /// </summary>
        /// <remarks>
        /// A header as the ROM saves it is 19 bytes: the flag 0, one byte for the kind, ten characters of name, six
        /// more bytes and the checksum. Measured with the Sinclair ROM: <c>SAVE "a"</c> gives a block of 19 bytes with
        /// 0 in the first byte and the letter a in the third (test <c>Save_WritesANewTapFile_ThatLoadsBack</c>).
        /// Only the letters, digits and signs of ASCII from the blank to the tilde are shown as they are, and the
        /// character 96 not, which is another sign on the Spectrum; each other character is shown as a question mark.
        /// </remarks>
        /// <param name="data">
        /// The bytes of a block as they are on the tape: flag byte, content and checksum.
        /// </param>
        /// <returns>
        /// The name without the blanks at its end; empty when the block is no header or the name is all blanks.
        /// </returns>
        public static string HeaderName(ReadOnlySpan<byte> data)
        {
            if (data.Length != HeaderBlockBytes || data[0] != TapFile.HeaderFlag) return string.Empty;
            Span<char> letters = stackalloc char[HeaderNameLength];
            for (int i = 0; i < HeaderNameLength; i++)
            {
                byte letter = data[HeaderNameAt + i];
                letters[i] = letter >= 0x20 && letter <= 0x7E && letter != 0x60 ? (char)letter : '?';
            }
            return new string(letters).TrimEnd();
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
