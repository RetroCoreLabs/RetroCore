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
    ///  - OTHER: not measured.
    ///  - OUR CHOICE: no source found; the value was picked.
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

        // The address counter counts up to here and then starts again at 0.
        private readonly int _counterWrap;

        // Which address lines reach the RAM chips: addresses above this repeat the RAM below.
        private readonly int _ramAddressMask;

        private byte _status;
        private byte _command;
        private byte _interruptMask;
        private byte _addressControl;

        // The registers the transfer counts with, and beside each the value the program last
        // wrote ("reload"): autoload puts the reload value back when the transfer is over.
        private ushort _computerAddress;
        private ushort _computerAddressReload;
        private ushort _reuAddress;
        private ushort _reuAddressReload;
        private byte _bank;
        private byte _bankReload;
        private ushort _length;
        private ushort _lengthReload;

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

        // OTHER: the chip answers 32 addresses and the 32 repeat through all of $DF00-$DFFF;
        // the 21 addresses after the eleven registers read $FF.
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
        private const int Wrap512K = 0x80000;

        // OTHER: the 1700 starts again at 128 KB, not at 512 KB.
        private const int Wrap128K = 0x20000;

        // OUR CHOICE: what a read gives where no RAM chip sits (the upper 256 KB of a 1764).
        // Unknown on a real unit. $FF makes a program that probes the banks see no memory
        // there, which is what GEOS must find on a 1764 (it reports 256 KB for one).
        private const byte NoRamValue = 0xFF;

        // ── Constructors ──

        /// <summary>Makes a unit with its RAM cleared and its registers as after a reset.</summary>
        /// <param name="model">Which unit: 1700, 1764 or 1750.</param>
        public CommodoreReu(CommodoreReuModel model = CommodoreReuModel.Reu1750)
            : base(MemoryBytesOf(model))
        {
            _model = model;
            _counterWrap = model == CommodoreReuModel.Reu1700 ? Wrap128K : Wrap512K;
            _ramAddressMask = _counterWrap - 1;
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
        /// The unit does not answer <c>$DE00-$DEFF</c>.
        /// </remarks>
        public override byte ReadIo(uint address)
        {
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
                case RegComputerLow: return (byte)_computerAddress;
                case RegComputerHigh: return (byte)(_computerAddress >> 8);
                case RegReuLow: return (byte)_reuAddress;
                case RegReuHigh: return (byte)(_reuAddress >> 8);
                case RegBank: return (byte)(_bank | BankUnusedBits);
                case RegLengthLow: return (byte)_length;
                case RegLengthHigh: return (byte)(_length >> 8);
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
        /// A write to an address or length register sets both the counting register and its
        /// reload value. OTHER: the byte of the pair that was not written goes back to its
        /// reload value too, which shows only after a transfer without autoload.
        /// </remarks>
        public override void WriteIo(uint address, byte value)
        {
            if ((address & 0xFF00) != RegisterBase)
            {
                return;
            }
            switch ((int)(address & RegisterSelectMask))
            {
                case RegStatus:
                    // HABLE section 2: the status register is read only.
                    break;
                case RegCommand:
                    // OTHER: all eight bits read back, the reserved ones too.
                    _command = value;
                    if ((value & CommandExecute) != 0 && (value & CommandStartAtOnce) != 0)
                    {
                        RunTransfer();
                    }
                    break;
                case RegComputerLow:
                    _computerAddress = _computerAddressReload = (ushort)((_computerAddressReload & 0xFF00) | value);
                    break;
                case RegComputerHigh:
                    _computerAddress = _computerAddressReload = (ushort)((_computerAddressReload & 0x00FF) | (value << 8));
                    break;
                case RegReuLow:
                    _reuAddress = _reuAddressReload = (ushort)((_reuAddressReload & 0xFF00) | value);
                    break;
                case RegReuHigh:
                    _reuAddress = _reuAddressReload = (ushort)((_reuAddressReload & 0x00FF) | (value << 8));
                    break;
                case RegBank:
                    _bank = _bankReload = (byte)(value & ~BankUnusedBits);
                    break;
                case RegLengthLow:
                    _length = _lengthReload = (ushort)((_lengthReload & 0xFF00) | value);
                    break;
                case RegLengthHigh:
                    _length = _lengthReload = (ushort)((_lengthReload & 0x00FF) | (value << 8));
                    break;
                case RegInterruptMask:
                    _interruptMask = (byte)(value & ~InterruptMaskUnusedBits);
                    // OTHER: a flag that is already up when its interrupt is switched on
                    // interrupts at once. GUIDE asks programs to read the status register
                    // before using interrupts, "to clear out the previous status".
                    RaiseInterruptFor(_status);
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
        /// banks"). The start values are OTHER, not measured: status only the size bit, command
        /// <c>$10</c>, both addresses and the bank 0, length <c>$FFFF</c>, no interrupt
        /// enabled, both addresses counting.
        /// </remarks>
        public override void Reset()
        {
            _status = _model == CommodoreReuModel.Reu1700 ? (byte)0 : StatusSize;
            _command = CommandStartAtOnce;
            _computerAddress = _computerAddressReload = 0;
            _reuAddress = _reuAddressReload = 0;
            _bank = _bankReload = 0;
            _length = _lengthReload = 0xFFFF;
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

        // Does the whole transfer the registers describe, then leaves the registers, the status
        // bits and the IRQ line as a real unit has them when the processor runs again.
        private void RunTransfer()
        {
            ICommodoreExpansionPort? port = Port;
            if (port == null)
            {
                return;     // not plugged in: there is no computer memory to move to or from
            }

            // HABLE section 2: "The value 0 stands for 64 KBytes."
            int count = _length == 0 ? 0x10000 : _length;
            ushort computer = _computerAddress;
            int reu = (_bank << 16) | _reuAddress;
            // HABLE section 2, $DF0A: "If a base address is fixed, the same byte is used repeatedly."
            int computerStep = (_addressControl & ControlFixComputerAddress) != 0 ? 0 : 1;
            int reuStep = (_addressControl & ControlFixReuAddress) != 0 ? 0 : 1;
            byte ended = StatusEndOfBlock;

            switch (_command & CommandTypeMask)
            {
                case TypeStash:
                    while (count > 0)
                    {
                        WriteRam(reu, port.ReadDmaBanked(computer));
                        computer = (ushort)(computer + computerStep);
                        reu = NextReuAddress(reu, reuStep);
                        count--;
                    }
                    break;

                case TypeFetch:
                    while (count > 0)
                    {
                        port.WriteDmaBanked(computer, ReadRam(reu));
                        computer = (ushort)(computer + computerStep);
                        reu = NextReuAddress(reu, reuStep);
                        count--;
                    }
                    break;

                case TypeSwap:
                    while (count > 0)
                    {
                        byte fromReu = ReadRam(reu);
                        byte fromComputer = port.ReadDmaBanked(computer);
                        WriteRam(reu, fromComputer);
                        port.WriteDmaBanked(computer, fromReu);
                        computer = (ushort)(computer + computerStep);
                        reu = NextReuAddress(reu, reuStep);
                        count--;
                    }
                    break;

                default:    // TypeVerify
                    ended = 0;
                    while (count > 0)
                    {
                        bool same = ReadRam(reu) == port.ReadDmaBanked(computer);
                        // The addresses move on before the unit stops. GUIDE: "upon finding a
                        // verify error, the REC halts the DMA cycle and both Address Registers
                        // and the Bank Register point to one location above the address that
                        // failed to verify."
                        computer = (ushort)(computer + computerStep);
                        reu = NextReuAddress(reu, reuStep);
                        count--;
                        if (!same)
                        {
                            ended = StatusVerifyFault;
                            break;
                        }
                    }
                    if (count == 0)
                    {
                        // Every byte was looked at. OTHER: the end-of-block bit goes up also
                        // when it was the last byte that differed.
                        ended |= StatusEndOfBlock;
                    }
                    else if (count == 1 && ReadRam(reu) == port.ReadDmaBanked(computer))
                    {
                        // OTHER: a difference in the byte before the last one sets the
                        // end-of-block bit too when the last byte is equal.
                        ended |= StatusEndOfBlock;
                    }
                    break;
            }

            // OTHER: the status bits are added to what is there; a transfer never clears one.
            // HABLE section 5 says the same for the fault bit: "this bit has to be cleared
            // before comparing. This is possible by reading the status register."
            _status |= ended;

            if ((_command & CommandAutoload) != 0)
            {
                // GUIDE: with autoload the address, bank and byte counter registers "at the end
                // of a transfer are automatically reloaded".
                _computerAddress = _computerAddressReload;
                _reuAddress = _reuAddressReload;
                _bank = _bankReload;
                _length = _lengthReload;
            }
            else
            {
                // GUIDE: "both Address Registers point to the next sequential memory location
                // outside the selected transfer range at the end of the transfer ... except one
                // that is held fixed. The Bank pointer is also updated ... the Byte Counter
                // decrements to the value 1."
                // After a compare that stopped early the byte counter holds how many bytes
                // were left (OTHER).
                _computerAddress = computer;
                _reuAddress = (ushort)reu;
                _bank = (byte)((reu >> 16) & ~BankUnusedBits);
                _length = (ushort)(count == 0 ? 1 : count);
            }

            // GUIDE: "The FF00 option is cleared each time it is used." OTHER: the execute bit
            // reads 0 again and bit 4 reads 1 after any transfer.
            _command = (byte)((_command & ~CommandExecute) | CommandStartAtOnce);

            RaiseInterruptFor(ended);
        }

        // Pulls IRQ when one of the given status flags has its interrupt switched on.
        // GUIDE: "An interrupt can be generated on an end of block condition or verify error by
        // enabling interrupts and setting the corresponding mask bits in the Interrupt Mask
        // Register ($09)."
        private void RaiseInterruptFor(byte flags)
        {
            if ((_interruptMask & MaskInterruptEnable) == 0)
            {
                return;
            }
            bool end = (flags & StatusEndOfBlock) != 0 && (_interruptMask & MaskEndOfBlock) != 0;
            bool fault = (flags & StatusVerifyFault) != 0 && (_interruptMask & MaskVerifyFault) != 0;
            if (end || fault)
            {
                _status |= StatusInterruptPending;
                Port?.SetIrq(true);
            }
        }

        // The unit's address after one byte: it counts through the banks and starts again at 0
        // after the last one (HABLE section 2; for the 1700 see Wrap128K).
        private int NextReuAddress(int address, int step)
        {
            int next = address + step;
            if (next == _counterWrap)
            {
                next = 0;
            }
            return next & CounterBits;
        }

        private byte ReadRam(int address)
        {
            int index = address & _ramAddressMask;
            return index < MemorySize ? MemoryArray[index] : NoRamValue;
        }

        private void WriteRam(int address, byte value)
        {
            int index = address & _ramAddressMask;
            if (index < MemorySize)
            {
                MemoryArray[index] = value;
            }
            // No RAM chip at that address (upper half of a 1764): the byte is lost.
        }
    }
}
