//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 31, 33 and 44
//   NCR 53C90A, 53C90B Advanced SCSI Controller data manual (1991), pages 12 and 25
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 14, 15 and 29
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The 16-byte FIFO between the SCSI bus and the host.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 53C94 data sheet page 14: "The bottom FIFO element and the FIFO flags are initialized to
    /// zero during hardware reset, software reset chip and the beginning of bus initiated
    /// selection or reselection. The contents of the rest of the FIFO are not changed by any
    /// reset, but when the flags are zero, successive FIFO reads will access the bottom register."
    /// </para>
    /// <para>
    /// The ninth bit of each place (parity) is not kept: the SCSI bus of this program has no
    /// parity line.
    /// </para>
    /// </remarks>
    internal sealed class Ncr53C90Fifo
    {
        /// <summary>
        /// Number of places.
        /// </summary>
        public const int Depth = 16;

        private const int IndexMask = Depth - 1;

        private readonly byte[] _cells = new byte[Depth];
        private int _bottom;
        private int _count;

        /// <summary>
        /// Number of bytes held: the FIFO flags.
        /// </summary>
        public int Count
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _count;
        }

        /// <summary>
        /// True when no byte is held.
        /// </summary>
        public bool IsEmpty
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _count == 0;
        }

        /// <summary>
        /// True when all sixteen places are taken.
        /// </summary>
        public bool IsFull
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _count == Depth;
        }

        /// <summary>
        /// The byte in the bottom register, without taking it out.
        /// </summary>
        public byte Bottom
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _cells[_bottom];
        }

        /// <summary>
        /// Puts a byte on top.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// False when the FIFO was full: the top place was overwritten, which the status
        /// register reports as a gross error (53C94 data sheet page 15, cause 1).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Push(byte value)
        {
            if (_count == Depth)
            {
                _cells[(_bottom + Depth - 1) & IndexMask] = value;
                return false;
            }

            _cells[(_bottom + _count) & IndexMask] = value;
            _count++;
            return true;
        }

        /// <summary>
        /// Takes the bottom byte out.
        /// </summary>
        /// <returns>
        /// The bottom byte. When the FIFO is empty the bottom register is read again and nothing changes.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public byte Pop()
        {
            byte value = _cells[_bottom];
            if (_count == 0)
            {
                return value;
            }

            _count--;
            if (_count != 0)
            {
                // The next byte falls into the bottom register. After the last byte nothing
                // falls in, so the bottom register keeps it.
                _bottom = (_bottom + 1) & IndexMask;
            }

            return value;
        }

        /// <summary>
        /// Empties the FIFO: flags zero and bottom register zero.
        /// </summary>
        /// <remarks>
        /// 53C94 data sheet page 29, flush FIFO: "resetting the FIFO flags and setting the
        /// bottom byte of the FIFO to zero". The other places keep their content.
        /// </remarks>
        public void Flush()
        {
            _count = 0;
            _cells[_bottom] = 0;
        }
    }
}
