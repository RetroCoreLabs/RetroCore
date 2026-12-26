//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.UnitRecord
{
    /// <summary>
    /// The vertical format of a printer form: the 1403's punched carriage control tape or the
    /// 3211's forms control buffer (FCB). One entry per print line with the carriage channels
    /// (1 to 12) marked on that line, and the line the paper is at now.
    /// </summary>
    /// <remarks>
    /// <para>GA24-3073-8 (1403) "Forms Carriage Control": the tape loop has one line per print
    /// line and twelve channels; a skip moves the form until the named channel's hole reaches the
    /// brushes. GA24-3543-0 (3211) pages 10-11: the FCB has up to 180 positions, each holding a
    /// channel code 1-12 or none, the end-of-form flag on the last line and, on position 1, the
    /// flag that selects 8 lines per inch.</para>
    /// <para>Lines are numbered from 1. Moving down from the last line goes to line 1 of the next
    /// form.</para>
    /// </remarks>
    public sealed class S370FormsControl
    {
        // Channel bits per line, index 1..Length (index 0 unused); bit (n - 1) = channel n.
        private readonly ushort[] _channels;

        /// <summary>
        /// Most lines a 3211 FCB holds (GA24-3543-0 page 10).
        /// </summary>
        public const int MaximumLines = 180;

        /// <summary>
        /// Initializes a new instance of the <see cref="S370FormsControl"/> class with no channels
        /// marked and the paper at line 1.
        /// </summary>
        /// <param name="length">
        /// Lines on the form, 1 to 180.
        /// </param>
        /// <param name="eightLinesPerInch">
        /// True for 8 lines per inch, false for 6.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="length"/> is outside 1 to 180.
        /// </exception>
        public S370FormsControl(int length, bool eightLinesPerInch)
        {
            if (length < 1 || length > MaximumLines)
            {
                throw new ArgumentOutOfRangeException(nameof(length), length, "A form has 1 to 180 lines.");
            }

            _channels = new ushort[length + 1];
            Length = length;
            EightLinesPerInch = eightLinesPerInch;
            Line = 1;
        }

        /// <summary>
        /// Gets the number of lines on the form.
        /// </summary>
        public int Length { get; }

        /// <summary>
        /// Gets a value indicating whether the form is spaced at 8 lines per inch.
        /// </summary>
        public bool EightLinesPerInch { get; }

        /// <summary>
        /// Gets or sets the line the paper is at, 1 to <see cref="Length"/>.
        /// </summary>
        public int Line { get; set; }

        /// <summary>
        /// A 66-line form at 6 lines per inch with channel 1 on line 1, channel 2 on line 7 and
        /// channel 12 on line 60: the example of GA24-3543-0 Figure 4 (an 11-inch form). Used as
        /// the power-on format of both printers; a chosen value, the manuals give no power-on
        /// contents.
        /// </summary>
        /// <returns>
        /// The form.
        /// </returns>
        public static S370FormsControl Standard66()
        {
            var f = new S370FormsControl(66, false);
            f.SetChannel(1, 1);
            f.SetChannel(7, 2);
            f.SetChannel(60, 12);
            return f;
        }

        /// <summary>
        /// Mark <paramref name="channel"/> on <paramref name="line"/>.
        /// </summary>
        /// <param name="line">
        /// The line, 1 to <see cref="Length"/>.
        /// </param>
        /// <param name="channel">
        /// The channel, 1 to 12.
        /// </param>
        public void SetChannel(int line, int channel)
        {
            if (line < 1 || line > Length)
            {
                throw new ArgumentOutOfRangeException(nameof(line));
            }

            if (channel < 1 || channel > 12)
            {
                throw new ArgumentOutOfRangeException(nameof(channel));
            }

            _channels[line] |= (ushort)(1 << (channel - 1));
        }

        /// <summary>
        /// Test whether <paramref name="channel"/> is marked on <paramref name="line"/>.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <param name="channel">
        /// The channel, 1 to 12.
        /// </param>
        /// <returns>
        /// True when marked.
        /// </returns>
        public bool HasChannel(int line, int channel) => (_channels[line] & (1 << (channel - 1))) != 0;

        /// <summary>
        /// The first line holding a channel code (3211 FCB code), 0 when none.
        /// </summary>
        /// <param name="line">
        /// The line.
        /// </param>
        /// <returns>
        /// The lowest channel marked on the line, or 0.
        /// </returns>
        public int ChannelCode(int line)
        {
            ushort bits = _channels[line];
            for (int n = 1; n <= 12; n++)
            {
                if ((bits & (1 << (n - 1))) != 0)
                {
                    return n;
                }
            }

            return 0;
        }

        /// <summary>
        /// Lines to move down from the current line until <paramref name="channel"/> is reached,
        /// counting from the next line and going round the form once.
        /// </summary>
        /// <param name="channel">
        /// The channel, 1 to 12.
        /// </param>
        /// <returns>
        /// 1 to <see cref="Length"/>, or 0 when the channel is on no line.
        /// </returns>
        public int LinesToChannel(int channel)
        {
            int line = Line;
            for (int moved = 1; moved <= Length; moved++)
            {
                line = line == Length ? 1 : line + 1;
                if (HasChannel(line, channel))
                {
                    return moved;
                }
            }

            return 0;
        }

        /// <summary>
        /// Move the paper down one line.
        /// </summary>
        /// <returns>
        /// True when the move went from the last line of a form to line 1 of the next.
        /// </returns>
        public bool Step()
        {
            if (Line == Length)
            {
                Line = 1;
                return true;
            }

            Line++;
            return false;
        }
    }
}
