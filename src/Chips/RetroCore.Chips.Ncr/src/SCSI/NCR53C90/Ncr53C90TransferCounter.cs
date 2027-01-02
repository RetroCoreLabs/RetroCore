//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 31, 37 and 42
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 11 to 13
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 13, 14 and 16
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The transfer count, which the host writes, and the transfer counter, which runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 53C94 data sheet page 13: the values written "will be stored internally and loaded into
    /// the transfer counter by any DMA command. These values remain unchanged while the transfer
    /// counter decrements." "Zero specifies a maximum length count (65536)." "These registers
    /// are not changed by any reset."
    /// </para>
    /// <para>
    /// The counter is sixteen bits wide. A count of zero so runs through 65536 steps before it
    /// is zero again, and that is the moment the terminal count bit is set: "This bit is set
    /// when the transfer counter decrements to zero. It resets when the transfer count is
    /// loaded" (53C94 data sheet page 16). The end of a transfer is therefore the terminal
    /// count bit, not a counter that reads zero.
    /// </para>
    /// </remarks>
    internal sealed class Ncr53C90TransferCounter
    {
        private ushort _count;
        private ushort _counter;
        private bool _terminalCount;

        /// <summary>
        /// The transfer count as the host wrote it.
        /// </summary>
        public ushort Count => _count;

        /// <summary>
        /// The running counter.
        /// </summary>
        public ushort Counter => _counter;

        /// <summary>
        /// True from the step that brings the counter to zero until the next load.
        /// </summary>
        public bool TerminalCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _terminalCount;
        }

        /// <summary>
        /// Writes the low byte of the transfer count.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteCountLow(byte value)
        {
            _count = (ushort)((_count & 0xFF00) | value);
        }

        /// <summary>
        /// Writes the high byte of the transfer count.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteCountHigh(byte value)
        {
            _count = (ushort)((_count & 0x00FF) | (value << 8));
        }

        /// <summary>
        /// Copies the transfer count into the counter and clears the terminal count bit.
        /// </summary>
        public void Load()
        {
            _counter = _count;
            _terminalCount = false;
        }

        /// <summary>
        /// Loads the counter with the number of bytes left of a command block.
        /// </summary>
        /// <param name="bytes">
        /// The number of bytes still to come.
        /// </param>
        /// <remarks>
        /// 53C90 data sheet page 42, receive command sequence: "the Transfer Counter is loaded
        /// with the appropriate value (5, 9 or 11)".
        /// </remarks>
        public void LoadValue(int bytes)
        {
            _counter = (ushort)bytes;
            _terminalCount = false;
        }

        /// <summary>
        /// Counts one byte.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Decrement()
        {
            _counter--;
            if (_counter == 0)
            {
                _terminalCount = true;
            }
        }

        /// <summary>
        /// Clears the terminal count bit and leaves count and counter as they are.
        /// </summary>
        public void ClearTerminalCount()
        {
            _terminalCount = false;
        }
    }
}
