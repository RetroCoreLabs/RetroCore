//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The three TTL latches the TDV-2215 firmware writes through I/O ports 0x50, 0x60 and 0x70,
    /// and the status buffer it reads at 0x60.
    /// </summary>
    public enum TdvControlRegister
    {
        /// <summary>
        /// Control port 1, 74LS377 U29: C0 C1 NVSEL V24EN ECSA /SSE /SETSEL DISBRD (write only).
        /// </summary>
        [System.ComponentModel.Description("Control port 1, 74LS377 U29 (write only): memory map select, line interface select and test signals")]
        [ChipRegisterBits(typeof(TdvControlPort1Bits), Access = RegisterAccess.WriteOnly)]
        ControlPort1 = 0x00,

        /// <summary>
        /// Control port 2, 74LS377 U81 (write): ATRW CHRW BKCUR VOF CEN /SELDOM /BAC /DISSEL; status port, 74LS240 U82 (read): RXPR1 MOBAC /CAR /CI.
        /// </summary>
        [System.ComponentModel.Description("Read: status port, 74LS240 U82, bits 0 to 3. Write: control port 2, 74LS377 U81")]
        [ChipRegisterBits(typeof(TdvStatusPortBits), Access = RegisterAccess.ReadWrite)]
        StatusAndControlPort2 = 0x10,

        /// <summary>
        /// Attribute register, 74LS173 U71/U72: the 4-bit attribute stored with the next character RAM write, and the attribute read back after a character RAM read.
        /// </summary>
        [System.ComponentModel.Description("Attribute register, 74LS173 U71/U72: the attribute stored with the next character RAM write, and the attribute that came with the last character RAM read")]
        [ChipRegisterBits(typeof(TdvAttributeBits), Access = RegisterAccess.ReadWrite)]
        AttributeRegister = 0x20,
    }

    /// <summary>
    /// Control port 1 (74LS377 U29).
    /// </summary>
    [Flags]
    public enum TdvControlPort1Bits : byte
    {
        /// <summary>
        /// C0: memory map select, input A5 of the U27 mapper PROM.
        /// </summary>
        [System.ComponentModel.Description("C0: memory map select, input A5 of the U27 mapper PROM")]
        C0 = 1 << 0,
        /// <summary>
        /// C1: memory map select, input A6 of the U27 mapper PROM.
        /// </summary>
        [System.ComponentModel.Description("C1: memory map select, input A6 of the U27 mapper PROM")]
        C1 = 1 << 1,
        /// <summary>
        /// NVSEL: the CNVD window at 0x6000 selects the ER3400 EAROM instead of the character RAM.
        /// </summary>
        [System.ComponentModel.Description("NVSEL: the CNVD window at 0x6000 selects the ER3400 EAROM instead of the character RAM")]
        Nvsel = 1 << 2,
        /// <summary>
        /// V24EN: line interface input from the V.24 connector E3 instead of the V.11 connector E6.
        /// </summary>
        [System.ComponentModel.Description("V24EN: line interface input from the V.24 connector E3 instead of the V.11 connector E6")]
        V24En = 1 << 3,
        /// <summary>
        /// ECSA: external clock select for channel A.
        /// </summary>
        [System.ComponentModel.Description("ECSA: external clock select for channel A")]
        Ecsa = 1 << 4,
        /// <summary>
        /// /SSE: modem speed select (active low).
        /// </summary>
        [System.ComponentModel.Description("/SSE: modem speed select (active low)")]
        SseN = 1 << 5,
        /// <summary>
        /// /SETSEL: select display memory for signature analysis (active low).
        /// </summary>
        [System.ComponentModel.Description("/SETSEL: select display memory for signature analysis (active low)")]
        SetselN = 1 << 6,
        /// <summary>
        /// DISBRD: disable the display memory buffer read (inhibits CHRRD).
        /// </summary>
        [System.ComponentModel.Description("DISBRD: disable the display memory buffer read (inhibits CHRRD)")]
        Disbrd = 1 << 7,
    }

    /// <summary>
    /// The line interface's loop-back test (/BAC, control port 2 bit 6) is switched on or off.
    /// </summary>
    /// <param name="on">
    /// True while the line interface loops the transmitter back into the receiver and the outside
    /// line is disconnected from both.
    /// </param>
    public delegate void TdvLineLoopbackChanged(bool on);

    /// <summary>
    /// Control port 2 (74LS377 U81) on write, status port (74LS240 U82) on read.
    /// </summary>
    [Flags]
    public enum TdvControlPort2Bits : byte
    {
        /// <summary>
        /// write ATRW: attribute write enable / read RXPR1: printer interface receive line.
        /// </summary>
        [System.ComponentModel.Description("write ATRW: attribute write enable / read RXPR1: printer interface receive line")]
        AtrwOrRxpr1 = 1 << 0,
        /// <summary>
        /// write CHRW: character RAM write enable / read MOBAC: /RTS and /DTR of channel A both high.
        /// </summary>
        [System.ComponentModel.Description("write CHRW: character RAM write enable / read MOBAC: /RTS and /DTR of channel A both high")]
        ChrwOrMobac = 1 << 1,
        /// <summary>
        /// write BKCUR: block cursor / read /CAR: carrier from the line interface.
        /// </summary>
        [System.ComponentModel.Description("write BKCUR: block cursor / read /CAR: carrier from the line interface")]
        BkcurOrCarN = 1 << 2,
        /// <summary>
        /// write VOF: video off / read /CI: calling indicator from the line interface.
        /// </summary>
        [System.ComponentModel.Description("write VOF: video off / read /CI: calling indicator from the line interface")]
        VofOrCiN = 1 << 3,
        /// <summary>
        /// CEN: cursor enable.
        /// </summary>
        [System.ComponentModel.Description("CEN: cursor enable")]
        Cen = 1 << 4,
        /// <summary>
        /// /SELDOM: select display memory (active low).
        /// </summary>
        [System.ComponentModel.Description("/SELDOM: select display memory (active low)")]
        SeldomN = 1 << 5,
        /// <summary>
        /// /BAC: line interface loop-back test (active low).
        /// </summary>
        [System.ComponentModel.Description("/BAC: line interface loop-back test (active low)")]
        BacN = 1 << 6,
        /// <summary>
        /// /DISSEL: deselect display memory (active low).
        /// </summary>
        [System.ComponentModel.Description("/DISSEL: deselect display memory (active low)")]
        DisselN = 1 << 7,
    }

    /// <summary>
    /// The TDV-2215's control latches and status buffer: I/O ports 0x50-0x5F (control port 1),
    /// 0x60-0x6F (control port 2 on write, status port on read) and 0x70-0x7F (attribute register).
    /// </summary>
    /// <remarks>
    /// The bits are the ones the schematic names, see <see cref="TdvControlPort1Bits"/> and
    /// <see cref="TdvControlPort2Bits"/>. The memory map reads C0, C1 and NVSEL from here, the display
    /// window reads CHRW and the attribute register, the line interface reads BAC. Of the status
    /// inputs, /CAR follows the host line's cable (<see cref="SetCarrier"/>), RXPR1 the printer
    /// line (<see cref="SetPrinterBusy"/>, ready unless set); the calling indicator has no source
    /// and stays low.
    /// </remarks>
    [Chip(0,
        Name = "TDV control ports",
        Description = "TDV-2215 control latches (74LS377 U29 / U81), status buffer (74LS240 U82) and attribute register (74LS173)",
        Manufacturer = "Tandberg",
        PartNumber = "74LS377/74LS240/74LS173",
        Year = 1982)]
    [ChipRegisterMap(typeof(TdvControlRegister))]
    [ChipIndirectRegisterMap(typeof(TdvLatchRegister), RegionName = "Written")]
    public sealed class TdvControlPorts : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private const uint BasePort = 0x50;
        private const uint LastPort = 0x7F;

        private TdvControlPort1Bits _controlPort1;
        private TdvControlPort2Bits _controlPort2;
        private byte _attributeRegister;

        // The bits the attribute register keeps: 0x0F on the TDV 2215, 0xFF on the TDV 2200/9 S.
        private readonly byte _attributeMask;
        private bool _rtsA;
        private bool _rtsB;
        private bool _dtrA;
        private bool _dtrB;
        private bool _carrier;
        private bool _printerBusy;

        /// <summary>
        /// Creates the port block.
        /// </summary>
        public TdvControlPorts()
            : this(4)
        {
        }

        /// <summary>
        /// Creates the latches for a board whose attribute register is a given number of bits wide.
        /// </summary>
        /// <remarks>
        /// The TDV 2215 keeps 4 bits (its screen test masks both sides with ANI 0Fh, ROM U31 at
        /// 0C20); the TDV 2200/9 S keeps 8 (the same test compares the whole byte, U93 at 07A4).
        /// </remarks>
        /// <param name="attributeBits">
        /// 4 or 8.
        /// </param>
        public TdvControlPorts(int attributeBits)
        {
            if (attributeBits != 4 && attributeBits != 8)
            {
                throw new ArgumentOutOfRangeException(nameof(attributeBits), "The attribute register is 4 or 8 bits wide.");
            }
            Name = "TDV control ports";
            _attributeMask = (byte)((1 << attributeBits) - 1);
        }

        /// <summary>
        /// The last value written to control port 1.
        /// </summary>
        public TdvControlPort1Bits ControlPort1 => _controlPort1;

        /// <summary>
        /// The last value written to control port 2.
        /// </summary>
        public TdvControlPort2Bits ControlPort2 => _controlPort2;

        /// <summary>
        /// Gives what was last written to a control port; the ports themselves read as the status or not at all.
        /// </summary>
        /// <param name="channel">
        /// Not used, there is one set.
        /// </param>
        /// <param name="registerIndex">
        /// A <see cref="TdvLatchRegister"/>.
        /// </param>
        /// <returns>
        /// The register. Nothing changes.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (TdvLatchRegister)registerIndex switch
        {
            TdvLatchRegister.ControlPort1 => (byte)_controlPort1,
            TdvLatchRegister.ControlPort2 => (byte)_controlPort2,
            _ => 0,
        };

        /// <summary>
        /// C0, input A5 of the memory mapper PROM.
        /// </summary>
        public bool C0 => (_controlPort1 & TdvControlPort1Bits.C0) != 0;

        /// <summary>
        /// C1, input A6 of the memory mapper PROM.
        /// </summary>
        public bool C1 => (_controlPort1 & TdvControlPort1Bits.C1) != 0;

        /// <summary>
        /// NVSEL: the 0x6000 window is the EAROM.
        /// </summary>
        public bool Nvsel => (_controlPort1 & TdvControlPort1Bits.Nvsel) != 0;

        /// <summary>
        /// V24EN: V.24 line interface selected.
        /// </summary>
        public bool V24En => (_controlPort1 & TdvControlPort1Bits.V24En) != 0;

        /// <summary>
        /// ATRW: attribute write enable.
        /// </summary>
        public bool Atrw => (_controlPort2 & TdvControlPort2Bits.AtrwOrRxpr1) != 0;

        /// <summary>
        /// CHRW: character RAM write enable.
        /// </summary>
        public bool Chrw => (_controlPort2 & TdvControlPort2Bits.ChrwOrMobac) != 0;

        /// <summary>
        /// BKCUR: block cursor.
        /// </summary>
        public bool Bkcur => (_controlPort2 & TdvControlPort2Bits.BkcurOrCarN) != 0;

        /// <summary>
        /// VOF: video off.
        /// </summary>
        public bool Vof => (_controlPort2 & TdvControlPort2Bits.VofOrCiN) != 0;

        /// <summary>
        /// CEN: cursor enable.
        /// </summary>
        public bool Cen => (_controlPort2 & TdvControlPort2Bits.Cen) != 0;

        /// <summary>
        /// BAC: line interface loop-back test on (the latch bit is active low).
        /// </summary>
        public bool Bac => (_controlPort2 & TdvControlPort2Bits.BacN) == 0;

        /// <summary>
        /// Raised when /BAC changes, so the host line can be disconnected while the power-on test
        /// loops the line interface back on itself.
        /// </summary>
        public event TdvLineLoopbackChanged? OnLineLoopbackChanged;

        /// <summary>
        /// The 4-bit attribute register.
        /// </summary>
        public byte AttributeRegister => _attributeRegister;

        /// <summary>
        /// RXPR1 status input (printer interface receive line), as the firmware reads it in status
        /// port bit 0: true while the printer says it is busy.
        /// </summary>
        /// <remarks>
        /// <para>The firmware reads bit 0 as "printer busy" (ROM listing,
        /// DOCS/TDV2215_ROM_U31_U32_disassembly.lst). With the Printer Handshake switch OFF the
        /// printer interrupt routine at 0x04C7 sends the next byte only when the bit is 0; when it is
        /// 1 it stops the transmit interrupt and loads a 3000-step count (0x04CF); the periodic task
        /// at 0x05CB restarts the transmitter when the bit goes back to 0, and when the count runs out
        /// it reports error 08 (0x05E8) and sets the printer interface up again (0x09A7). That is the
        /// "Time-out when using busy printer" of the error indicator (TDV 2215 Functional
        /// Specifications, publ. 5176, section 6.5.3). The entry at 0x0FF0 (jump table 0x00B8)
        /// answers "not ready" with the bit at 1 the same way.</para>
        /// <para>A printer that is ready, and the strap on connector W14 that the setting-up notes
        /// ask for "if no printer is connected", both read 0. The bit was a constant 1 before the
        /// printer line was built, so the firmware saw a printer that was always busy: every
        /// relayed byte stayed in the terminal and the busy timeout fired.</para>
        /// </remarks>
        public bool Rxpr1 => _printerBusy;

        /// <summary>
        /// Carrier from the line interface (/CAR on the status port, bit 2, active low). Low until
        /// <see cref="SetCarrier"/> raises it.
        /// </summary>
        /// <remarks>
        /// The firmware's periodic task at 0x0530 reads status port bits 3-2 into RAM 0x5DF7 bits
        /// 1-0 and re-evaluates the line state whenever they change. Measured: raising carrier alone
        /// does not change the line mode a terminal boots into (Online switch set: mode 0 with or
        /// without carrier).
        /// </remarks>
        public bool Carrier => _carrier;

        /// <summary>
        /// Calling indicator from the line interface. Always low here.
        /// </summary>
        public bool CallingIndicator => false;

        /// <summary>
        /// MOBAC, NAND U1A: /RTS and /DTR of SIO channel A both high.
        /// </summary>
        public bool Mobac => _rtsA && _dtrA;

        /// <summary>
        /// First bus port of the chip's window.
        /// </summary>
        public uint StartPort => BasePort;

        /// <summary>
        /// Last bus port of the chip's window.
        /// </summary>
        public uint EndPort => LastPort;

        /// <summary>
        /// The value the firmware reads at port 0x60: bit 0 RXPR1, bit 1 MOBAC, bit 2 /CAR, bit 3 /CI.
        /// </summary>
        public byte StatusPort
        {
            get
            {
                byte result = 0;
                if (Rxpr1) result |= 1 << 0;
                if (Mobac) result |= 1 << 1;
                if (!Carrier) result |= 1 << 2;
                if (!CallingIndicator) result |= 1 << 3;
                return result;
            }
        }

        /// <summary>
        /// Sets the carrier input from the line interface.
        /// </summary>
        /// <param name="present">
        /// True while the line has carrier (a host is connected).
        /// </param>
        public void SetCarrier(bool present)
        {
            _carrier = present;
        }

        /// <summary>
        /// Sets the printer's busy state as RXPR1 gives it to the status port (see
        /// <see cref="Rxpr1"/>).
        /// </summary>
        /// <param name="busy">
        /// True while the printer says it cannot take a byte.
        /// </param>
        public void SetPrinterBusy(bool busy)
        {
            _printerBusy = busy;
        }

        /// <summary>
        /// Records an SIO /RTS output level.
        /// </summary>
        /// <param name="channel">
        /// 0 for channel A, 1 for channel B.
        /// </param>
        /// <param name="high">
        /// True when the pin is high (RTS inactive).
        /// </param>
        public void SetRts(int channel, bool high)
        {
            if (channel == 0) _rtsA = high; else _rtsB = high;
        }

        /// <summary>
        /// Records an SIO /DTR output level.
        /// </summary>
        /// <param name="channel">
        /// 0 for channel A, 1 for channel B.
        /// </param>
        /// <param name="high">
        /// True when the pin is high (DTR inactive).
        /// </param>
        public void SetDtr(int channel, bool high)
        {
            if (channel == 0) _dtrA = high; else _dtrB = high;
        }

        /// <summary>
        /// Loads the attribute register, as the display window does after a character RAM read.
        /// </summary>
        /// <param name="value">
        /// The attribute; only the bits the board's register has are kept.
        /// </param>
        public void SetAttributeRegister(byte value)
        {
            _attributeRegister = (byte)(value & _attributeMask);
        }

        /// <summary>
        /// Power-on state: both latches 0, the attribute register 0, RTS and DTR inactive.
        /// </summary>
        public override void Reset()
        {
            _controlPort1 = 0;
            _controlPort2 = 0;
            _attributeRegister = 0;
            _rtsA = false;
            _rtsB = false;
            _dtrA = false;
            _dtrB = false;
        }

        /// <summary>
        /// True when <paramref name="port"/> lies inside the chip's window.
        /// </summary>
        /// <param name="port">
        /// Bus port.
        /// </param>
        /// <returns>
        /// True for a port the chip answers.
        /// </returns>
        public bool IsMappedPort(uint port)
        {
            return port >= BasePort && port <= LastPort;
        }

        /// <summary>
        /// Reads have no side effects: control port 1 is write only (0xFF), 0x60 is the status port,
        /// 0x70 the attribute register.
        /// </summary>
        /// <param name="port">
        /// Bus port, 0x50-0x7F.
        /// </param>
        /// <returns>
        /// The status or attribute byte, or 0xFF for the write-only latch.
        /// </returns>
        public byte ReadPort(uint port)
        {
            switch ((port - BasePort) & 0x30)
            {
                case 0x10:
                    return StatusPort;
                case 0x20:
                    return _attributeRegister;
                default:
                    return 0xFF;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <summary>
        /// A CPU write into the window: loads a register or executes a command strobe, see the register enum.
        /// </summary>
        /// <param name="port">
        /// Bus port inside the window.
        /// </param>
        /// <param name="value">
        /// The data byte; ignored by the command strobes.
        /// </param>
        public void WritePort(uint port, byte value)
        {
            switch ((port - BasePort) & 0x30)
            {
                case 0x00:
                    _controlPort1 = (TdvControlPort1Bits)value;
                    break;
                case 0x10:
                {
                    bool loopedBefore = Bac;
                    _controlPort2 = (TdvControlPort2Bits)value;
                    if (Bac != loopedBefore)
                    {
                        OnLineLoopbackChanged?.Invoke(Bac);
                    }
                }
                break;
                case 0x20:
                    SetAttributeRegister(value);
                    break;
                default:
                    break;
            }
        }
    }
}
