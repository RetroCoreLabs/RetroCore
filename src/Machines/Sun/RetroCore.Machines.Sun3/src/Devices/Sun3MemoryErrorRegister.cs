//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.ComponentModel;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Devices
{
    /// <summary>
    /// The bytes of <see cref="Sun3MemoryErrorRegister"/>.
    /// </summary>
    public enum Sun3MemoryErrorRegisterMap
    {
        /// <summary>
        /// The control register.
        /// </summary>
        [Description("Control -- which bytes were wrong, and the parity enables; the interrupt bit and the error bits are read only")]
        [ChipRegisterBits(typeof(Sun3MemoryErrorBits), Access = RegisterAccess.ReadWrite)]
        Csr = 0,

        /// <summary>
        /// The address register, bits 31 to 24.
        /// </summary>
        [Description("Error address, bits 31-24: DVMA, context, address. A write to this byte clears the error")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        FaultAddress0 = 4,

        /// <summary>
        /// The address register, bits 23 to 16.
        /// </summary>
        [Description("Error address, bits 23-16; a write does nothing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress1 = 5,

        /// <summary>
        /// The address register, bits 15 to 8.
        /// </summary>
        [Description("Error address, bits 15-8; a write does nothing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress2 = 6,

        /// <summary>
        /// The address register, bits 7 to 0.
        /// </summary>
        [Description("Error address, bits 7-0; a write does nothing")]
        [ChipRegisterBits(Access = RegisterAccess.ReadOnly)]
        FaultAddress3 = 7,
    }

    /// <summary>
    /// The bits of the control register on a machine with parity memory (Sun-3 Architecture Manual
    /// 2.0, section 5.5.1, page 24).
    /// </summary>
    [Flags]
    public enum Sun3MemoryErrorBits : byte
    {
        /// <summary>
        /// The byte on D7 to D0 was wrong.
        /// </summary>
        [Description("Parity error in byte lane 3 (physical address AND 3 = 3)")]
        Lane3Error = 1 << 0,

        /// <summary>
        /// The byte on D15 to D8 was wrong.
        /// </summary>
        [Description("Parity error in byte lane 2 (physical address AND 3 = 2)")]
        Lane2Error = 1 << 1,

        /// <summary>
        /// The byte on D23 to D16 was wrong.
        /// </summary>
        [Description("Parity error in byte lane 1 (physical address AND 3 = 1)")]
        Lane1Error = 1 << 2,

        /// <summary>
        /// The byte on D31 to D24 was wrong.
        /// </summary>
        [Description("Parity error in byte lane 0 (physical address AND 3 = 0)")]
        Lane0Error = 1 << 3,

        /// <summary>
        /// Parity is checked when memory is read.
        /// </summary>
        [Description("Parity check: memory reads are checked; turning it off clears the error")]
        ParityEnable = 1 << 4,

        /// <summary>
        /// Memory writes get the wrong parity.
        /// </summary>
        [Description("Parity test: memory writes store the wrong parity")]
        ParityTest = 1 << 5,

        /// <summary>
        /// A parity error interrupts.
        /// </summary>
        [Description("Interrupt enable: a parity error raises the level 7 interrupt")]
        EnableInterrupt = 1 << 6,

        /// <summary>
        /// The interrupt is on.
        /// </summary>
        [Description("Interrupt pending at level 7; read only, goes when the error is cleared")]
        InterruptActive = 1 << 7,
    }

    /// <summary>
    /// The memory error registers of a Sun-3 with parity memory: one control byte and one address of
    /// 32 bits.
    /// </summary>
    /// <remarks>
    /// Sun-3 Architecture Manual, Revision 2.0, 16 May 1985, section 5.5, pages 23 to 25; the names
    /// are those of SunOS <c>sun3/memerr.h</c>.
    /// <para><b>The first error stays</b></para>
    /// An error stores which byte was wrong and the address of the bus cycle. Both stay as they are,
    /// whatever errors follow, until the program clears them: by a write to bits 31 to 24 of the
    /// address register, or by turning the parity check off. The first leaves the three enable bits
    /// as they are. A reset clears the whole control register.
    /// <para><b>Bad parity belongs to a byte of memory</b></para>
    /// While the parity test bit is on, a write stores its byte with the wrong parity; a write with
    /// the bit off stores the right one. A read of a wrong byte is an error while the check is on. The
    /// memory itself has no parity bits here, so this class remembers the wrong bytes.
    /// <para><b>What the machine has to do</b></para>
    /// The address translator looks at <see cref="ParityTestArmed"/> and
    /// <see cref="ParityCheckArmed"/> on every access, and calls only when one is true. Both are false
    /// on a running system: then no byte is wrong and the test bit is off.
    /// <para><b>Choices, where the manual says nothing</b></para>
    /// The address register reads 0 when no error is stored. The three bytes after the control byte
    /// read 0xFF. Bad parity is forgotten at a reset.
    /// <para><b>Not here</b></para>
    /// The error correcting memory of the Sun-3/200, which has other bits in the same byte.
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 MEMERR",
        Description = "Sun-3 memory error register (OBIO 0x080000) -- parity error CSR and the fault virtual address",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Memory Error register")]
    [ChipRegisterMap(typeof(Sun3MemoryErrorWideRegister), ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun3MemoryErrorRegister : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// True when writes to memory must be reported with <see cref="NotifyObmemRamWrite"/>: the test
        /// bit is on, or a byte with the wrong parity is left that a write can put right.
        /// </summary>
        /// <remarks>
        /// A field, because the translator reads it on every access.
        /// </remarks>
        public bool ParityTestArmed;

        /// <summary>
        /// True when reads of memory must be reported with <see cref="TriggerParityError"/>: the check
        /// bit is on, and there is a byte with the wrong parity.
        /// </summary>
        /// <remarks>
        /// A field, because the translator reads it on every access.
        /// </remarks>
        public bool ParityCheckArmed;

        // The physical addresses of the bytes that were written with the wrong parity.
        private readonly HashSet<uint> _wrongBytes = new HashSet<uint>();

        // The bits a program can write, and the four error bits. Bit 7 is made from them.
        private byte _enables;
        private byte _errors;
        private uint _errorAddress;
        private bool _interrupt;

        /// <summary>
        /// The address in the on-board I/O space (Architecture Manual 2.0, section 5.5, page 23).
        /// </summary>
        public const uint OBIO_BASE = 0x0008_0000u;

        /// <summary>
        /// The offset of the control byte.
        /// </summary>
        public const uint OFF_CSR = 0;

        /// <summary>
        /// The offset of the address register.
        /// </summary>
        public const uint OFF_VADDR = 4;

        /// <summary>
        /// The size of both registers, with the gap between them.
        /// </summary>
        public const uint SIZE = 8;

        /// <summary>
        /// The interrupt is on.
        /// </summary>
        public const byte MEMERR_INT_ACTIVE = 0x80;

        /// <summary>
        /// The interrupt enable.
        /// </summary>
        public const byte MEMERR_ENABLE_INT = 0x40;

        /// <summary>
        /// The parity test: writes store the wrong parity.
        /// </summary>
        public const byte MEMERR_PAR_TEST = 0x20;

        /// <summary>
        /// The parity check.
        /// </summary>
        public const byte MEMERR_PAR_ENABLE = 0x10;

        /// <summary>
        /// The four error bits, one for each byte of the 32 bit memory.
        /// </summary>
        public const byte MEMERR_ERR_MASK = 0x0F;

        /// <summary>
        /// The bits a write does not change.
        /// </summary>
        public const byte MEMERR_RO_BITS = MEMERR_INT_ACTIVE | MEMERR_ERR_MASK;

        private const byte NothingDrivesTheBus = 0xFF;

        /// <summary>
        /// Receives the interrupt line.
        /// </summary>
        /// <param name="asserted">
        /// True while the line asks for the level 7 interrupt.
        /// </param>
        public delegate void InterruptChangedHandler(bool asserted);

        /// <summary>
        /// The interrupt line changed.
        /// </summary>
        public event InterruptChangedHandler? OnInterruptChanged;

        /// <summary>
        /// Creates the registers as they are after a reset.
        /// </summary>
        public Sun3MemoryErrorRegister()
        {
            Name = "Sun-3 MEMERR";
        }

        /// <summary>
        /// The control register as a program reads it.
        /// </summary>
        public byte Csr => (byte)(_enables | _errors | (_interrupt ? MEMERR_INT_ACTIVE : 0));

        /// <summary>
        /// The address register: bit 31 is 1 for a DVMA cycle, bits 30 to 28 are the context, bits 27
        /// to 0 the virtual address. It is 0 when no error is stored.
        /// </summary>
        public uint FaultVAddr => _errorAddress;

        /// <inheritdoc/>
        public uint StartAddress => OBIO_BASE;

        /// <inheritdoc/>
        public uint EndAddress => OBIO_BASE + SIZE - 1;

        /// <inheritdoc/>
        public uint Size => SIZE;

        /// <summary>
        /// The space number a bus with several address spaces files the registers under.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Clears both registers, as power-on and the watchdog do (page 23).
        /// </summary>
        public override void Reset()
        {
            _enables = 0;
            _wrongBytes.Clear();
            ClearError();
            SetGates();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - OBIO_BASE < SIZE;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            uint offset = address - OBIO_BASE;
            if (offset == OFF_CSR) return Csr;
            if (offset - OFF_VADDR >= SIZE - OFF_VADDR) return NothingDrivesTheBus;
            return (byte)(_errorAddress >> (int)((SIZE - 1 - offset) * 8));
        }

        /// <inheritdoc/>
        /// <remarks>
        /// In the address register only the byte of bits 31 to 24 takes a write (page 23). The value
        /// does not count.
        /// </remarks>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - OBIO_BASE;
            if (offset == OFF_CSR)
            {
                _enables = (byte)(value & ~MEMERR_RO_BITS);
                if ((_enables & MEMERR_PAR_ENABLE) == 0) ClearError();
                else UpdateInterrupt();
                SetGates();
            }
            else if (offset == OFF_VADDR)
            {
                ClearError();
            }
        }

        /// <summary>
        /// A byte of memory was written: with the wrong parity while the test bit is on, else with the
        /// right one (page 24).
        /// </summary>
        /// <param name="physicalAddress">
        /// The address in main memory.
        /// </param>
        public void NotifyObmemRamWrite(uint physicalAddress)
        {
            if ((_enables & MEMERR_PAR_TEST) != 0) _wrongBytes.Add(physicalAddress);
            else _wrongBytes.Remove(physicalAddress);
            SetGates();
        }

        /// <summary>
        /// A byte of memory was read. It is an error when its parity is wrong and the check is on.
        /// </summary>
        /// <param name="virtualAddress">
        /// The bus cycle as the address register stores it: bit 31 DVMA, bits 30 to 28 the context,
        /// bits 27 to 0 the virtual address.
        /// </param>
        /// <param name="physicalAddress">
        /// The address in main memory; its two low bits say which of the four bytes was wrong.
        /// </param>
        public void TriggerParityError(uint virtualAddress, uint physicalAddress)
        {
            if ((_enables & MEMERR_PAR_ENABLE) == 0 || _errors != 0 || !_wrongBytes.Contains(physicalAddress)) return;

            _errorAddress = virtualAddress;
            _errors = (byte)((byte)Sun3MemoryErrorBits.Lane0Error >> (int)(physicalAddress & 3));
            UpdateInterrupt();
        }

        private void ClearError()
        {
            _errors = 0;
            _errorAddress = 0;
            UpdateInterrupt();
        }

        private void SetGates()
        {
            bool anyWrong = _wrongBytes.Count != 0;
            ParityTestArmed = anyWrong || (_enables & MEMERR_PAR_TEST) != 0;
            ParityCheckArmed = anyWrong && (_enables & MEMERR_PAR_ENABLE) != 0;
        }

        // The interrupt is on while an error is stored and the enable bit is 1.
        private void UpdateInterrupt()
        {
            bool interrupt = _errors != 0 && (_enables & MEMERR_ENABLE_INT) != 0;
            if (interrupt == _interrupt) return;
            _interrupt = interrupt;
            OnInterruptChanged?.Invoke(interrupt);
        }
    }
}
