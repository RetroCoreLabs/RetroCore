//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Abstractions.Printing;

namespace RetroCore.Machines.C128.Tests.Geos
{
    /// <summary>
    /// Keeps every byte a printer is sent, so a test can show what GEOS's printer driver really
    /// sends instead of what the printed page looks like.
    /// </summary>
    internal sealed class PrinterByteRecorder : IPrintOutput
    {
        private readonly List<byte> _bytes = new List<byte>();

        /// <inheritdoc/>
        public string Description => "byte recorder of the GEOS tests";

        /// <summary>The bytes received so far, in order.</summary>
        public IReadOnlyList<byte> Bytes => _bytes;

        /// <inheritdoc/>
        public void JobStarted(PrintJob job)
        {
        }

        /// <inheritdoc/>
        public void ByteReceived(byte value)
        {
            _bytes.Add(value);
        }

        /// <inheritdoc/>
        public void PageDone(PrinterPage page)
        {
        }

        /// <inheritdoc/>
        public void JobDone(PrintJob job)
        {
        }

        /// <summary>
        /// Gives the bytes as text for a report: each byte below 80h as two hex digits, and a
        /// run of bytes with bit 7 set (the bit image columns of the MPS-803) as its length, so
        /// the control codes between the strips stand out.
        /// </summary>
        /// <returns>The text, one entry per control byte or run of columns.</returns>
        public string Summary()
        {
            StringBuilder text = new StringBuilder();
            int i = 0;
            while (i < _bytes.Count)
            {
                if (text.Length > 0)
                {
                    text.Append(' ');
                }
                if ((_bytes[i] & 0x80) == 0)
                {
                    text.Append(_bytes[i].ToString("X2", CultureInfo.InvariantCulture));
                    i++;
                    continue;
                }
                int start = i;
                while (i < _bytes.Count && (_bytes[i] & 0x80) != 0)
                {
                    i++;
                }
                if (i - start == 1)
                {
                    text.Append(_bytes[start].ToString("X2", CultureInfo.InvariantCulture));
                }
                else
                {
                    text.Append('[').Append((i - start).ToString(CultureInfo.InvariantCulture)).Append(" bytes with bit 7 set]");
                }
            }
            return text.ToString();
        }
    }
}
