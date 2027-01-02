//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.RiscV
{
    /// <summary>
    /// Raised when one of the CLINT's per-hart interrupt outputs changes level.
    /// </summary>
    /// <param name="hart">
    /// The hart the line goes to.
    /// </param>
    /// <param name="asserted">
    /// True when the line is now high.
    /// </param>
    public delegate void ClintInterruptChanged(int hart, bool asserted);

    /// <summary>
    /// Returns how many timer ticks have passed since power-on: the clock that drives mtime.
    /// </summary>
    /// <returns>
    /// Elapsed ticks.
    /// </returns>
    public delegate ulong ClintTickSource();

    /// <summary>
    /// The RISC-V core-local interruptor: one 64-bit mtime, and per hart an msip bit and a
    /// 64-bit mtimecmp.
    /// </summary>
    /// <remarks>
    /// Register layout, the SiFive CLINT that the ACLINT spec (riscv-aclint 1.0, MSWI and MTIMER)
    /// keeps, at the QEMU virt addresses:
    ///  - 0x0000 + 4 x hart: msip, bit 0 only. It drives the hart's MSIP line.
    ///  - 0x4000 + 8 x hart: mtimecmp, 64 bits, little-endian.
    ///  - 0xBFF8: mtime, 64 bits, little-endian.
    /// <para>
    /// MTIP is high while mtime is at or past mtimecmp (Vol II, "Machine Timer Registers").
    /// mtime is the tick count from <see cref="ClintTickSource"/> plus an offset, so a write to
    /// mtime moves the offset. The chip has no clock of its own: the machine calls
    /// <see cref="Update"/> once the tick count reaches <see cref="NextDeadline"/>, and every
    /// register write updates the lines at once.
    /// </para>
    /// <para>
    /// Every access is one byte, as the bus delivers them; a 32-bit store arrives as four bytes,
    /// lowest address first, and the lines are updated after each one. Offsets that hold no
    /// register read 0 and ignore writes.
    /// </para>
    /// </remarks>
    // SiFive's FE310 manual v1.0 (29 November 2016) describes the CLINT. The chip has no
    // clock of its own: mtime counts the board's timebase.
    [Chip(Name = "CLINT",
        Description = "RISC-V core-local interruptor: mtime, mtimecmp and msip",
        Manufacturer = "SiFive",
        PartNumber = "clint0",
        Year = 2016)]
    [ChipRegisterMap(typeof(ClintRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.LittleEndian)]
    public sealed class Clint : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Size of the register window.
        /// </summary>
        public const uint WindowSize = 0x10000;

        /// <summary>
        /// Offset of the first msip register.
        /// </summary>
        public const uint MsipBase = 0x0000;

        /// <summary>
        /// Offset of the first mtimecmp register.
        /// </summary>
        public const uint MtimecmpBase = 0x4000;

        /// <summary>
        /// Offset of mtime.
        /// </summary>
        public const uint MtimeOffset = 0xBFF8;

        private readonly uint _start;
        private readonly int _harts;
        private readonly ClintTickSource _ticks;
        private readonly uint[] _msip;
        private readonly ulong[] _mtimecmp;
        private readonly bool[] _mtip;
        private ulong _offset;
        private ulong _nextDeadline;
        private ushort _memoryType;

        /// <summary>
        /// Raised when a hart's MSIP line changes.
        /// </summary>
        public event ClintInterruptChanged? OnSoftwareInterrupt;

        /// <summary>
        /// Raised when a hart's MTIP line changes.
        /// </summary>
        public event ClintInterruptChanged? OnTimerInterrupt;

        /// <summary>
        /// Builds a CLINT for <paramref name="harts"/> harts at <paramref name="start"/>.
        /// </summary>
        /// <param name="start">
        /// Base address of the 64 KiB window.
        /// </param>
        /// <param name="harts">
        /// Number of harts, 1 to 4095.
        /// </param>
        /// <param name="ticks">
        /// The timer clock: ticks since power-on.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="harts"/> is outside 1 to 4095.
        /// </exception>
        public Clint(uint start, int harts, ClintTickSource ticks)
        {
            if (harts < 1 || harts > 4095)
            {
                throw new ArgumentOutOfRangeException(nameof(harts), harts, "The CLINT holds 1 to 4095 harts.");
            }
            Name = "CLINT";
            _start = start;
            _harts = harts;
            _ticks = ticks;
            _msip = new uint[harts];
            _mtimecmp = new ulong[harts];
            _mtip = new bool[harts];
            Reset();
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowSize - 1;

        /// <inheritdoc/>
        public uint Size => WindowSize;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The current mtime.
        /// </summary>
        public ulong Mtime => _ticks() + _offset;

        /// <summary>
        /// The tick count (from the tick source) at which some MTIP line next goes high;
        /// <see cref="ulong.MaxValue"/> when none will.
        /// </summary>
        /// <remarks>
        /// The machine compares its tick count with this after each instruction and calls
        /// <see cref="Update"/> when it is reached: one compare instead of a call per tick.
        /// </remarks>
        public ulong NextDeadline => _nextDeadline;

        /// <summary>
        /// Reads a hart's mtimecmp, for the debugger and tests.
        /// </summary>
        /// <param name="hart">
        /// The hart.
        /// </param>
        /// <returns>
        /// The register.
        /// </returns>
        public ulong GetMtimecmp(int hart) => _mtimecmp[hart];

        /// <summary>
        /// The level of a hart's MTIP line, for a machine that wires the line after construction.
        /// </summary>
        /// <param name="hart">
        /// The hart.
        /// </param>
        /// <returns>
        /// True when the line is high.
        /// </returns>
        public bool IsTimerInterruptAsserted(int hart) => _mtip[hart];

        /// <summary>
        /// The level of a hart's MSIP line.
        /// </summary>
        /// <param name="hart">
        /// The hart.
        /// </param>
        /// <returns>
        /// True when the line is high.
        /// </returns>
        public bool IsSoftwareInterruptAsserted(int hart) => _msip[hart] != 0;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowSize;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - _start;
            if (offset >= MtimeOffset)
            {
                return (byte)(Mtime >> (int)((offset - MtimeOffset) * 8));
            }
            if (offset >= MtimecmpBase)
            {
                uint index = (offset - MtimecmpBase) >> 3;
                return index < (uint)_harts ? (byte)(_mtimecmp[index] >> (int)((offset & 7) * 8)) : (byte)0;
            }
            uint hart = offset >> 2;
            return hart < (uint)_harts && (offset & 3) == 0 ? (byte)_msip[hart] : (byte)0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            if (offset >= MtimeOffset)
            {
                int shift = (int)((offset - MtimeOffset) * 8);
                ulong mtime = Mtime;
                mtime = (mtime & ~(0xFFul << shift)) | ((ulong)value << shift);
                _offset = mtime - _ticks();
                Update();
                return;
            }
            if (offset >= MtimecmpBase)
            {
                uint index = (offset - MtimecmpBase) >> 3;
                if (index < (uint)_harts)
                {
                    int shift = (int)((offset & 7) * 8);
                    _mtimecmp[index] = (_mtimecmp[index] & ~(0xFFul << shift)) | ((ulong)value << shift);
                    Update();
                }
                return;
            }
            uint hart = offset >> 2;
            if (hart < (uint)_harts && (offset & 3) == 0)
            {
                // msip bits 31:1 are read-only zero.
                uint bit = value & 1u;
                if (bit != _msip[hart])
                {
                    _msip[hart] = bit;
                    OnSoftwareInterrupt?.Invoke((int)hart, bit != 0);
                }
            }
        }

        /// <summary>
        /// Sets each MTIP line from mtime and mtimecmp, and works out <see cref="NextDeadline"/>.
        /// </summary>
        public void Update()
        {
            ulong now = _ticks();
            ulong mtime = now + _offset;
            ulong next = ulong.MaxValue;
            for (int hart = 0; hart < _harts; hart++)
            {
                bool due = mtime >= _mtimecmp[hart];
                if (!due)
                {
                    // Ticks still to go before mtime reaches mtimecmp.
                    ulong deadline = now + (_mtimecmp[hart] - mtime);
                    if (deadline < now) deadline = ulong.MaxValue;   // past the end of the tick count
                    if (deadline < next) next = deadline;
                }
                if (due != _mtip[hart])
                {
                    _mtip[hart] = due;
                    OnTimerInterrupt?.Invoke(hart, due);
                }
            }
            _nextDeadline = next;
        }

        /// <summary>
        /// Clears msip and mtime and updates the lines. mtimecmp keeps its value.
        /// </summary>
        /// <remarks>
        /// The ACLINT spec clears mtime and msip on reset and leaves mtimecmp in an unknown
        /// state; this chip leaves it as it was. At power-on it is 0, as on QEMU's virt board, so
        /// MTIP is high until software programs mtimecmp (MTIE is clear after reset, so nothing
        /// is taken).
        /// </remarks>
        public override void Reset()
        {
            _offset = 0ul - _ticks();
            for (int hart = 0; hart < _harts; hart++)
            {
                if (_msip[hart] != 0)
                {
                    _msip[hart] = 0;
                    OnSoftwareInterrupt?.Invoke(hart, false);
                }
            }
            Update();
        }
    }
}
