//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Accp.Devices
{
    /// <summary>Which of the ND-5000 windows a <see cref="Nd5000LinkWindow"/> serves.</summary>
    public enum Nd5000WindowRole
    {
        /// <summary><c>0x220000</c> - clock / command port.</summary>
        Command,

        /// <summary><c>0x330000</c> - control latch; bit 2 gates a control-store operation.</summary>
        Latch,

        /// <summary><c>0x550000</c> - data staging port, the microword path.</summary>
        DataHigh,

        /// <summary><c>0x440000</c> - the low half of the 32-bit data pair.</summary>
        DataLow
    }

    /// <summary>
    /// One bus window belonging to <see cref="Nd5000ControlStoreLink"/>. The ACCP's ND-5000
    /// selects are four separate 64 KB windows, and <see cref="IMemoryDevice"/> covers one
    /// contiguous range, so the link is presented as several small views over shared state -
    /// the same shape <c>NDOBCON</c> already uses for its split registers.
    ///
    /// <para><b>16-bit accesses arrive as byte pairs.</b> The firmware uses <c>move.w</c>
    /// throughout (<c>0x7776</c>: <c>move.w (A3),(A2)</c>), and the MC68000 is big-endian, so the
    /// high byte lands on the even address and the low byte on the odd one. This class buffers the
    /// high byte and acts on the pair when the low byte arrives. Acting on the high byte alone
    /// would halve every command word and silently corrupt the microword.</para>
    /// </summary>
    [Chip(0,
        Name = "ND-5000 link window",
        Description = "Two bytes of the ACCP that go to the ND-5000 link; the registers are on the link",
        Manufacturer = "Norsk Data",
        PartNumber = "ND-324716")]
    public sealed class Nd5000LinkWindow : IMemoryDevice, IChipHost
    {
        private readonly Nd5000ControlStoreLink _link;
        private readonly Nd5000WindowRole _role;
        private readonly uint _start;
        private readonly uint _end;
        private ushort _memoryType;

        /// <summary>Buffered high byte of a 16-bit write, waiting for its low byte.</summary>
        private byte _pendingHigh;

        /// <summary>Creates a window view.</summary>
        /// <param name="link">Shared link state.</param>
        /// <param name="role">Which window this view serves.</param>
        /// <param name="start">First address of the 64 KB select.</param>
        public Nd5000LinkWindow(Nd5000ControlStoreLink link, Nd5000WindowRole role, uint start)
        {
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _role = role;
            _start = start;
            _end = start + 0xFFFF;
        }

        /// <summary>Gets the display name, which names the role so traces stay readable.</summary>
        public string Name => "ND5000-" + _role;

        /// <summary>Gets the chip-type tag used by diagnostics.</summary>
        public string ChipType => "Nd5000LinkWindow";

        /// <summary>Gets or sets whether the window answers.</summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// The link the window belongs to, which has the registers.
        /// </summary>
        public System.Collections.Generic.IReadOnlyList<object> ChipsOnBoard => new object[] { _link };

        /// <summary>Drops any half-finished 16-bit write.</summary>
        public void Reset() { _pendingHigh = 0; }

        /// <summary>Gets the first address of the window.</summary>
        public uint StartAddress => _start;

        /// <summary>Gets the last address of the window.</summary>
        public uint EndAddress => _end;

        /// <summary>Gets the window size in bytes.</summary>
        public uint Size => _end - _start + 1;

        /// <summary>Determines whether <paramref name="address"/> falls in this window.</summary>
        /// <param name="address">Bus address to test.</param>
        /// <returns><see langword="true"/> when the address is in range.</returns>
        public bool IsMappedAddress(uint address) => address >= _start && address <= _end;

        /// <summary>Gets or sets the memory-type tag.</summary>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// Reads a byte. Only the data windows return anything meaningful: the staging port hands
        /// back the read-back word during a verify, and the low half of the pair reads zero
        /// because the control-store path does not use it.
        /// </summary>
        /// <param name="address">Bus address of the byte.</param>
        /// <returns>The byte value.</returns>
        public byte ReadByte(uint address)
        {
            ushort word;
            if (_role == Nd5000WindowRole.DataHigh)
            {
                word = _link.ReadData();
            }
            else if (_role == Nd5000WindowRole.DataLow)
            {
                // The low half of the 32-bit pair. 0x71F8 writes both halves and reads both back,
                // and the card's BUS test compares the round trip - so this must return what was
                // written, not zero.
                word = _link.DataPairLow;
            }
            else
            {
                return 0;
            }

            return (address & 1) == 0 ? (byte)(word >> 8) : (byte)(word & 0xFF);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public byte PeekByte(uint address) => ReadByte(address);

        /// <summary>
        /// Writes a byte, assembling 16-bit values from the big-endian byte pair before handing
        /// them to the link.
        /// </summary>
        /// <param name="address">Bus address of the byte.</param>
        /// <param name="value">Byte value.</param>
        public void WriteByte(uint address, byte value)
        {
            // The latch is a byte register - the firmware does bset/bclr on its RAM shadow and
            // writes the byte through, so there is no pair to assemble.
            if (_role == Nd5000WindowRole.Latch)
            {
                // WHICH latch byte matters. 0x330000 and 0x330001 are two different registers with
                // two different firmware shadows (0x001144EE and 0x001144EF), and the start
                // microprogram sequence at ROM 0x78CA writes both within six instructions. Passing
                // the address without the offset folded them together, so every 0x330001 write was
                // read as a gate change - and its `bclr #1` closed the gate mid-sequence.
                _link.WriteLatch((int)(address - _start), value);
                return;
            }

            if ((address & 1) == 0)
            {
                _pendingHigh = value;
                return;
            }

            ushort word = (ushort)((_pendingHigh << 8) | value);
            _pendingHigh = 0;

            switch (_role)
            {
                case Nd5000WindowRole.Command:
                    _link.WriteCommand(word);
                    break;

                case Nd5000WindowRole.DataHigh:
                    _link.WriteData(word);
                    break;

                case Nd5000WindowRole.DataLow:
                    // The low half of the 32-bit pair. It is deliberately NOT folded into the
                    // microword - the shift engine stages through the HIGH half only (0x7776
                    // writes 0x550000) - but it must be HELD, because 0x71F8 writes both halves
                    // and reads both back.
                    _link.DataPairLow = word;
                    break;
            }
        }
    }
}
