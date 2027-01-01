//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// A Commodore RAM Expansion Unit: the 1700 (128 KB), the 1764 (256 KB) or the 1750 (512 KB).
    /// Its controller chip (the REC) moves blocks of bytes between the unit's own RAM and the
    /// computer's memory, told what to do through eleven registers at <c>$DF00-$DF0A</c>.
    /// </summary>
    /// <remarks>
    /// Where each rule comes from is written at the rule. The short names used there:
    ///  - HABLE: "Programming the Commodore RAM Expansion Units (REUs)" by Richard Hable,
    ///    Commodore Hacking issue 8.
    ///  - GUIDE: the programmer's reference (section 6) of the user's guide of the Super 1750
    ///    Clone by Chip Level Designs, Project 64 text; the unit is a copy of the Commodore 1750.
    ///  - REC: "Technical Reference Documentation, Commodore RAM Expansion Unit Controller,
    ///    8726R1" by Wolfgang Moser, version 1.0; tested by its author on real units.
    ///  - FLOAT: the public C64 test programs REU/floatingbus, whose text gives what a real 256 KB
    ///    unit reads from the banks that have no RAM chips.
    ///  - CHOICE: no source found; the value was picked.
    ///
    /// What this model does NOT do:
    ///  - Timing. A real unit halts the processor and moves one byte per clock cycle (two for a
    ///    swap) (HABLE section 6). The port gives a device no way to halt the processor, so a
    ///    whole transfer happens inside the one register write that starts it. Software cannot
    ///    see the difference in the registers: on a real machine too the transfer is over when
    ///    the next instruction runs (HABLE section 7).
    ///
    /// The computer's ROMs and I/O chips: a real unit reads and writes the computer's memory as
    /// the processor has it banked at that moment: "without the FF00 option, I/O space would be
    /// enabled when DMA was initiated" (GUIDE). The transfer therefore uses the port's banked
    /// calls (<see cref="ICommodoreExpansionPort.ReadDmaBanked"/> /
    /// <see cref="ICommodoreExpansionPort.WriteDmaBanked"/>): a transfer over
    /// <c>$D000-$DFFF</c> with the I/O chips banked in moves the chips' registers, and with
    /// them banked out the RAM.
    /// </remarks>
    [Chip(0,
        Name = "Commodore RAM Expansion Unit",
        Description = "RAM of 128 to 512 KB behind a transfer controller at $DF00-$DF0A",
        Manufacturer = "Commodore",
        PartNumber = "1700/1764/1750")]
    [ChipIndirectRegisterMap(typeof(CommodoreReuRegister))]
    public sealed class CommodoreReu : CommodoreExpansionRam, IIndirectRegisterFile
    {
        // ── Fields ──

        private readonly CommodoreReuModel _model;

        // The address counter goes from here to 0.
        private readonly int _lastReuAddress;

        // Which address lines reach the RAM chips: addresses above this repeat the RAM below.
        private readonly int _ramAddressMask;

        private byte _status;
        private byte _command;
        private byte _interruptMask;
        private byte _addressControl;

        // The three register pairs, each a counter with its start value, and the bank register:
        // the same with three bits (REC section 3.2).
        private ReloadingCounter16 _computerAddress;
        private ReloadingCounter16 _reuAddress;
        private ReloadingCounter16 _length;
        private byte _bank;
        private byte _bankStart;

        // What the data lines of the unit's RAM held last. A read where no RAM chip sits gives
        // this. CHOICE: $FF before the first transfer.
        private byte _ramDataLines = 0xFF;

        // The unit holds the bus: it does not answer at its own registers now (REC section 3.4).
        private bool _transferRunning;

        // ── Constants ──

        /// <summary>First address of the unit's registers.</summary>
        public const uint RegisterBase = 0xDF00;

        /// <summary>Status register <c>$DF00</c>, bit 7: an interrupt is waiting (HABLE section 2).</summary>
        public const byte StatusInterruptPending = 0x80;

        /// <summary>Status register <c>$DF00</c>, bit 6: the transfer reached its end (HABLE section 2).</summary>
        public const byte StatusEndOfBlock = 0x40;

        /// <summary>Status register <c>$DF00</c>, bit 5: a compare found a difference (HABLE section 2).</summary>
        public const byte StatusVerifyFault = 0x20;

        /// <summary>
        /// Status register <c>$DF00</c>, bit 4: the size of the RAM chips. HABLE section 2:
        /// "set on 1764 and 1750, clear on 1700".
        /// </summary>
        public const byte StatusSize = 0x10;

        /// <summary>Command register <c>$DF01</c>, bit 7: do the transfer (HABLE section 2).</summary>
        public const byte CommandExecute = 0x80;

        /// <summary>Command register <c>$DF01</c>, bit 5: autoload (HABLE section 2).</summary>
        public const byte CommandAutoload = 0x20;

        /// <summary>
        /// Command register <c>$DF01</c>, bit 4: set = start at once; clear = wait for a write
        /// to <c>$FF00</c> (HABLE section 2).
        /// </summary>
        public const byte CommandStartAtOnce = 0x10;

        /// <summary>Command register <c>$DF01</c>, bits 1-0: the kind of transfer (HABLE section 2).</summary>
        public const byte CommandTypeMask = 0x03;

        /// <summary>Kind 0: computer to unit.</summary>
        public const byte TypeStash = 0x00;

        /// <summary>Kind 1: unit to computer.</summary>
        public const byte TypeFetch = 0x01;

        /// <summary>Kind 2: exchange.</summary>
        public const byte TypeSwap = 0x02;

        /// <summary>Kind 3: compare.</summary>
        public const byte TypeVerify = 0x03;

        /// <summary>Interrupt mask register <c>$DF09</c>, bit 7: interrupts on (HABLE section 2).</summary>
        public const byte MaskInterruptEnable = 0x80;

        /// <summary>Interrupt mask register <c>$DF09</c>, bit 6: interrupt at the end of a block.</summary>
        public const byte MaskEndOfBlock = 0x40;

        /// <summary>Interrupt mask register <c>$DF09</c>, bit 5: interrupt on a compare difference.</summary>
        public const byte MaskVerifyFault = 0x20;

        /// <summary>Address control register <c>$DF0A</c>, bit 7: the computer address stays put (HABLE section 2).</summary>
        public const byte ControlFixComputerAddress = 0x80;

        /// <summary>Address control register <c>$DF0A</c>, bit 6: the unit's address stays put (HABLE section 2).</summary>
        public const byte ControlFixReuAddress = 0x40;

        // Register numbers, as offsets from $DF00 (HABLE section 2).
        private const int RegStatus = 0x00;
        private const int RegCommand = 0x01;
        private const int RegComputerLow = 0x02;
        private const int RegComputerHigh = 0x03;
        private const int RegReuLow = 0x04;
        private const int RegReuHigh = 0x05;
        private const int RegBank = 0x06;
        private const int RegLengthLow = 0x07;
        private const int RegLengthHigh = 0x08;
        private const int RegInterruptMask = 0x09;
        private const int RegAddressControl = 0x0A;

        // The chip looks at five address lines, so its 32 addresses repeat through all of
        // $DF00-$DFFF; the 21 addresses after the eleven registers read $FF (REC section 2.1).
        private const uint RegisterSelectMask = 0x1F;

        // Bits that are not there read as 1. HABLE section 2: bank "only bits 2..0 ... are valid
        // ..., the other bits are always set"; $DF09 "Bits 4..0: unused (normally all set)";
        // $DF0A "Bits 5..0: unused (normally all set)".
        private const byte BankUnusedBits = 0xF8;
        private const byte InterruptMaskUnusedBits = 0x1F;
        private const byte AddressControlUnusedBits = 0x3F;

        // The address counter is the three bank bits and the sixteen address bits: 512 KB.
        // HABLE section 2: "If the transfer length plus the REU base address exceeds 512K, the
        // REU address will overflow and cause REU memory from 0 on to be accessed."
        private const int CounterBits = 0x7FFFF;

        // The 1700 is built with 64K x 1 chips, sixteen address bits in each of two banks, and its
        // jumper J1 is closed: the RAM repeats every 128 KB and the counter goes from $1FFFF to 0
        // (REC sections 2.3.8 and 3.5).
        private const int Last128K = 0x1FFFF;

        // ── Constructors ──

        /// <summary>Makes a unit with its RAM cleared and its registers as after a reset.</summary>
        /// <param name="model">Which unit: 1700, 1764 or 1750.</param>
        public CommodoreReu(CommodoreReuModel model = CommodoreReuModel.Reu1750)
            : base(MemoryBytesOf(model))
        {
            _model = model;
            _lastReuAddress = model == CommodoreReuModel.Reu1700 ? Last128K : CounterBits;
            _ramAddressMask = _lastReuAddress;
            Reset();
        }

        // ── Properties ──

        /// <summary>Which unit this is.</summary>
        public CommodoreReuModel Model => _model;

        /// <inheritdoc/>
        public override string Name
        {
            get
            {
                switch (_model)
                {
                    case CommodoreReuModel.Reu1700: return "Commodore 1700 RAM Expansion Unit";
                    case CommodoreReuModel.Reu1764: return "Commodore 1764 RAM Expansion Unit";
                    default: return "Commodore 1750 RAM Expansion Unit";
                }
            }
        }

        // ── Public methods ──

        /// <summary>How many bytes of RAM a unit has.</summary>
        /// <param name="model">Which unit.</param>
        /// <returns>131072, 262144 or 524288.</returns>
        public static int MemoryBytesOf(CommodoreReuModel model)
        {
            switch (model)
            {
                case CommodoreReuModel.Reu1700: return 128 * 1024;
                case CommodoreReuModel.Reu1764: return 256 * 1024;
                case CommodoreReuModel.Reu1750: return 512 * 1024;
                default: throw new ArgumentOutOfRangeException(nameof(model));
            }
        }

        #region ICommodoreExpansionDevice

        /// <inheritdoc/>
        /// <remarks>
        /// Reading the status register <c>$DF00</c> clears its bits 7-5 and lets go of IRQ.
        /// GUIDE: "Interrupt flags are cleared upon reading the Status Register."
        /// The unit does not answer <c>$DE00-$DEFF</c>, nor its own transfer (REC section 3.4).
        /// </remarks>
        public override byte ReadIo(uint address)
        {
            if (_transferRunning)
            {
                return CommodoreExpansionIo.OpenBus;
            }
            byte value = PeekIo(address);
            if ((address & 0xFF00) == RegisterBase && (address & RegisterSelectMask) == RegStatus)
            {
                _status &= unchecked((byte)~(StatusInterruptPending | StatusEndOfBlock | StatusVerifyFault));
                Port?.SetIrq(false);
            }
            return value;
        }

        /// <inheritdoc/>
        public override byte PeekIo(uint address)
        {
            if ((address & 0xFF00) != RegisterBase)
            {
                return CommodoreExpansionIo.OpenBus;
            }
            switch ((int)(address & RegisterSelectMask))
            {
                case RegStatus: return _status;
                case RegCommand: return _command;
                case RegComputerLow: return (byte)_computerAddress.Count;
                case RegComputerHigh: return (byte)(_computerAddress.Count >> 8);
                case RegReuLow: return (byte)_reuAddress.Count;
                case RegReuHigh: return (byte)(_reuAddress.Count >> 8);
                case RegBank: return (byte)(_bank | BankUnusedBits);
                case RegLengthLow: return (byte)_length.Count;
                case RegLengthHigh: return (byte)(_length.Count >> 8);
                case RegInterruptMask: return (byte)(_interruptMask | InterruptMaskUnusedBits);
                case RegAddressControl: return (byte)(_addressControl | AddressControlUnusedBits);
                default: return CommodoreExpansionIo.OpenBus;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => PeekIo(RegisterBase + (uint)registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The unit has the low byte at the lower address.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => (ushort)(PeekIo(RegisterBase + (uint)registerIndex) | (PeekIo(RegisterBase + (uint)registerIndex + 1) << 8));

        /// <inheritdoc/>
        /// <remarks>
        /// The address and length registers go through their start values, see
        /// <see cref="ReloadingCounter16"/>. The bank register has a start value of its own and is
        /// not coupled to <c>$DF04</c> and <c>$DF05</c> (REC section 3.2).
        /// The unit does not answer its own transfer (REC section 3.4).
        /// </remarks>
        public override void WriteIo(uint address, byte value)
        {
            if ((address & 0xFF00) != RegisterBase || _transferRunning)
            {
                return;
            }
            switch ((int)(address & RegisterSelectMask))
            {
                // $DF00 is read only (REC section 2.2.1).
                case RegCommand:
                    // Bits 6, 3 and 2 do nothing but keep what is written (REC section 2.4.2).
                    _command = value;
                    if ((value & CommandExecute) != 0 && (value & CommandStartAtOnce) != 0)
                    {
                        RunTransfer();
                    }
                    break;
                case RegComputerLow: _computerAddress.WriteLow(value); break;
                case RegComputerHigh: _computerAddress.WriteHigh(value); break;
                case RegReuLow: _reuAddress.WriteLow(value); break;
                case RegReuHigh: _reuAddress.WriteHigh(value); break;
                case RegBank:
                    _bankStart = (byte)(value & ~BankUnusedBits);
                    _bank = _bankStart;
                    break;
                case RegLengthLow: _length.WriteLow(value); break;
                case RegLengthHigh: _length.WriteHigh(value); break;
                case RegInterruptMask:
                    // Switching a source on while its flag is up interrupts at once: the test program
                    // of the author of REC does that and expects the interrupt (its fifth test).
                    _interruptMask = (byte)(value & ~InterruptMaskUnusedBits);
                    RaiseInterruptIfEnabled();
                    break;
                case RegAddressControl:
                    _addressControl = (byte)(value & ~AddressControlUnusedBits);
                    break;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Starts the transfer a command with the execute bit set and bit 4 clear left waiting.
        /// GUIDE: "If the FF00 option is enabled, the DMA begins immediately after a write to
        /// address FF00 is detected, providing the execute bit was previously set in the
        /// Command Register." The value written does not matter (HABLE section 5: "an
        /// arbitrary value").
        /// On the C128 the same write changes the MMU configuration. GUIDE says what the option
        /// is for: "to bank out the computer I/O space, replacing it with the RAM underneath,
        /// before the DMA takes place", so the new configuration counts for the transfer. The
        /// C128 sees to that: it puts the value into its MMU before it passes the write on to
        /// the device (C128Machine, the notice of a write to $FF00).
        /// </remarks>
        public override void FF00Written(byte value)
        {
            if ((_command & CommandExecute) != 0 && (_command & CommandStartAtOnce) == 0)
            {
                RunTransfer();
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Puts the registers back to their start values and lets go of IRQ; the RAM keeps its
        /// content (GUIDE section 5: "Using the reset button does not clear the expansion RAM
        /// banks"). The start values are those of REC section 2.2: status only the size bit,
        /// command <c>$10</c>, both addresses and the bank 0, length <c>$FFFF</c>, no interrupt
        /// enabled, both addresses counting.
        /// </remarks>
        public override void Reset()
        {
            _status = _model == CommodoreReuModel.Reu1700 ? (byte)0 : StatusSize;
            _command = CommandStartAtOnce;
            _computerAddress.Reset(0);
            _reuAddress.Reset(0);
            _bank = _bankStart = 0;
            _length.Reset(0xFFFF);
            _interruptMask = 0;
            _addressControl = 0;
            Port?.SetIrq(false);
        }

        #endregion

        // ── Protected methods ──

        /// <inheritdoc/>
        protected override void DescribeRegisters(List<CartridgeDetail> details)
        {
            details.Add(new CartridgeDetail("Banks", (MemorySize / 0x10000) + " of 64 KB"));
            details.Add(new CartridgeDetail("Registers", "$DF00-$DF0A"));
        }

        // ── Private methods ──

        // The whole transfer the registers describe, then what the unit does at its end
        // (REC section 2.3.1, steps 6 to 9).
        private void RunTransfer()
        {
            ICommodoreExpansionPort? port = Port;
            if (port == null || _transferRunning)
            {
                return;
            }

            _transferRunning = true;
            byte flags;
            try
            {
                flags = (_command & CommandTypeMask) == TypeVerify ? CompareBlocks(port) : MoveBlock(port);
            }
            finally
            {
                _transferRunning = false;
            }

            if ((_command & CommandAutoload) != 0)
            {
                // Also after a compare that found a difference: GUIDE, "the address where the
                // verify error occurred is lost".
                _computerAddress.Reload();
                _reuAddress.Reload();
                _length.Reload();
                _bank = _bankStart;
            }

            // The execute bit falls and bit 4 goes back to 1 (REC section 2.3.3). The flags are
            // added to those already up; only a read of $DF00 clears them (REC section 2.3.9).
            _command = (byte)((_command & ~CommandExecute) | CommandStartAtOnce);
            _status |= flags;
            RaiseInterruptIfEnabled();
        }

        // Stash, fetch and swap. Gives the status flags to add: always end of block.
        private byte MoveBlock(ICommodoreExpansionPort port)
        {
            int kind = _command & CommandTypeMask;
            int computerStep = (_addressControl & ControlFixComputerAddress) == 0 ? 1 : 0;
            bool reuCounts = (_addressControl & ControlFixReuAddress) == 0;
            ushort computer = _computerAddress.Count;
            int reu = (_bank << 16) | _reuAddress.Count;
            ushort left = _length.Count;

            while (true)
            {
                switch (kind)
                {
                    case TypeStash:
                        WriteRam(reu, port.ReadDmaBanked(computer));
                        break;
                    case TypeFetch:
                        port.WriteDmaBanked(computer, ReadRam(reu));
                        break;
                    default:
                        // Two cycles: both bytes are read before either is written (REC section 3.6
                        // gives this as one possible order; what a program sees is the same).
                        byte fromReu = ReadRam(reu);
                        byte fromComputer = port.ReadDmaBanked(computer);
                        WriteRam(reu, fromComputer);
                        port.WriteDmaBanked(computer, fromReu);
                        break;
                }

                computer = (ushort)(computer + computerStep);
                if (reuCounts)
                {
                    reu = NextReuAddress(reu);
                }

                // The length is looked at before it is counted, so it ends at 1, and a start value
                // of 0 moves 65536 bytes (REC sections 2.3.1 and 2.3.4).
                if (left == 1)
                {
                    break;
                }
                left--;
            }

            if (kind == TypeFetch)
            {
                // The unit reads one byte ahead. FLOAT: after a fetch the RAM's data lines hold the
                // byte at the next address, not the last byte moved.
                ReadRam(reu);
            }
            KeepCounters(computer, reu, left);
            return StatusEndOfBlock;
        }

        // Compare (REC section 2.3.6). Gives the status flags to add.
        private byte CompareBlocks(ICommodoreExpansionPort port)
        {
            int computerStep = (_addressControl & ControlFixComputerAddress) == 0 ? 1 : 0;
            bool reuCounts = (_addressControl & ControlFixReuAddress) == 0;
            ushort computer = _computerAddress.Count;
            int reu = (_bank << 16) | _reuAddress.Count;
            ushort left = _length.Count;
            byte flags = 0;

            while (true)
            {
                bool same = port.ReadDmaBanked(computer) == ReadRam(reu);

                // The addresses count on after a difference too: they end one past it.
                computer = (ushort)(computer + computerStep);
                if (reuCounts)
                {
                    reu = NextReuAddress(reu);
                }

                if (left == 1)
                {
                    flags = same ? StatusEndOfBlock : (byte)(StatusEndOfBlock | StatusVerifyFault);
                    break;
                }
                left--;
                if (!same)
                {
                    flags = StatusVerifyFault;

                    // A difference in the byte before the last: the unit takes one more cycle and
                    // looks at the last byte too, and the end-of-block flag comes up only when that
                    // one is the same. The addresses do not count for it. Source: tests 5 and 7 of
                    // QuickReuTest 1.1.1 by the author of REC, status and cycle count of real units;
                    // it is newer than REC 1.0, which has the flag up in both cases.
                    // CHOICE: whether the unit also looks one byte on after a difference further
                    // from the end is not known; it does not here.
                    if (left == 1 && port.ReadDmaBanked(computer) == ReadRam(reu))
                    {
                        flags |= StatusEndOfBlock;
                    }
                    break;
                }
            }

            KeepCounters(computer, reu, left);
            return flags;
        }

        // Leaves the registers where the transfer stopped, for the program to read.
        private void KeepCounters(ushort computer, int reu, ushort left)
        {
            _computerAddress.Count = computer;
            _reuAddress.Count = (ushort)reu;
            _bank = (byte)(reu >> 16);
            _length.Count = left;
        }

        // Interrupt pending = enable AND (a flag that is up AND its mask bit); the flags have the
        // same places in $DF00 and $DF09 (REC section 2.3.10). It stays until $DF00 is read, also
        // when the mask is changed after it. CHOICE: no source says what clearing the mask does.
        private void RaiseInterruptIfEnabled()
        {
            if ((_interruptMask & MaskInterruptEnable) != 0
                && (_status & _interruptMask & (MaskEndOfBlock | MaskVerifyFault)) != 0)
            {
                _status |= StatusInterruptPending;
                Port?.SetIrq(true);
            }
        }

        // The unit's address one byte on: 19 bits that start again at 0. In a 1700 they also start
        // again after $1FFFF, and only there: from bank 3 the counter goes on to bank 4
        // (REC section 2.3.8).
        private int NextReuAddress(int address)
        {
            return address == _lastReuAddress ? 0 : (address + 1) & CounterBits;
        }

        // One read of the unit's RAM. Where no chip sits (banks 4-7 of a 1764) nothing drives the
        // data lines and the unit gets what they held last (FLOAT).
        private byte ReadRam(int address)
        {
            byte[] memory = MemoryArray;
            int cell = address & _ramAddressMask;
            if ((uint)cell < (uint)memory.Length)
            {
                _ramDataLines = memory[cell];
            }
            return _ramDataLines;
        }

        // One write to the unit's RAM. The byte stays on the data lines, also when no chip took it
        // (FLOAT).
        private void WriteRam(int address, byte value)
        {
            byte[] memory = MemoryArray;
            int cell = address & _ramAddressMask;
            _ramDataLines = value;
            if ((uint)cell < (uint)memory.Length)
            {
                memory[cell] = value;
            }
        }
    }
}
