//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.GeneralInstruments;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The TDV 2200 family memory map: the 82S129 mapper PROM U27 decodes A11-A15 plus the C0 / C1
    /// latch bits into one of eight chip selects, and this device routes every CPU memory access to
    /// the chip the terminal model fits behind that select.
    /// </summary>
    /// <remarks>
    /// <para><b>Which chip is behind which select</b></para>
    /// The decode is the same on every model; what each select enables is board wiring, so the
    /// model hands it in as a table of <see cref="TdvChipSelectEntry"/> (one per select). The TDV
    /// 2215 constructor builds the 2215's table below. The TDV 2200/9 S has its own (see
    /// src/docs/tdv2200-9s-hardware-facts.md).
    /// <para><b>The TDV 2215's PROM</b></para>
    /// U27 is addressed with A11-A15 in A0-A4, C0 in A5, C1 in A6 and /INTDIS in A7 (always high
    /// here: no interrupt-acknowledge cycles reach the mapper). Its low three output bits select:
    ///  - CES0: U31, 8 KB firmware ROM (0x0000-0x1FFF with C0 = C1 = 0).
    ///  - CES1: U32, 8 KB firmware ROM (0x2000-0x3FFF).
    ///  - CES2: U33, 2 KB EPROM socket, RAM-backed here as in the legacy machine (0x4000-0x47FF).
    ///  - CES3, CES4: 2 KB sockets not fitted, read as 0x00.
    ///  - CES5: U38, 2 KB static RAM (0x5800-0x5FFF), the firmware's work area and stack.
    ///  - CNVD: the 0x6000-0x7FFF window, the ER3400 EAROM when NVSEL is set, else the character RAM.
    /// The decode table for every C0 / C1 combination is in
    /// DOCS/TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md.
    /// <para><b>The CNVD window</b></para>
    /// With NVSEL clear a read returns the character RAM byte and loads the attribute register from
    /// the attribute RAM (that is how the firmware reads an attribute back); a write stores the byte
    /// in the character RAM when CHRW is set and the attribute register in the attribute RAM when
    /// ATRW is set, the two enables being independent. With NVSEL set the
    /// window is the EAROM: a read returns the 4-bit word, a write with A10 clear writes the word and a
    /// write with A10 set erases it (see <see cref="Er3400"/> and the analysis document).
    /// </remarks>
    [Chip(0,
        Name = "TDV memory map",
        Description = "82S129 mapper PROM U27 decode: firmware ROMs, EPROM socket, work RAM, and the EAROM / character RAM window",
        Manufacturer = "Tandberg",
        PartNumber = "82S129 U27",
        Year = 1982)]
    public sealed class TdvMemoryMap : ChipBase, IMemoryDevice
    {
        private const byte IntdisInactive = 0x80;

        private readonly byte[] _u27;
        private readonly TdvChipSelectEntry[] _selects;
        private readonly Er3400 _earom;
        private readonly TdvDisplay _display;
        private readonly TdvControlPorts _ports;

        /// <summary>
        /// Creates the map over the given chips.
        /// </summary>
        /// <param name="mapperProm">
        /// U27, 256 bytes.
        /// </param>
        /// <param name="u31">
        /// Firmware ROM U31, 8 KB.
        /// </param>
        /// <param name="u32">
        /// Firmware ROM U32, 8 KB.
        /// </param>
        /// <param name="u33">
        /// EPROM U33 contents, 2 KB; copied so writes stay local.
        /// </param>
        /// <param name="earom">
        /// The ER3400 behind the CNVD window.
        /// </param>
        /// <param name="display">
        /// The character and attribute RAM behind the CNVD window.
        /// </param>
        /// <param name="ports">
        /// The control latches providing C0, C1, NVSEL, CHRW and the attribute register.
        /// </param>
        public TdvMemoryMap(byte[] mapperProm, byte[] u31, byte[] u32, byte[] u33, Er3400 earom, TdvDisplay display, TdvControlPorts ports)
            : this(mapperProm, BuildTdv2215Selects(u31, u32, u33), earom, display, ports)
        {
        }

        /// <summary>
        /// Creates the map over a terminal model's own chip-select table.
        /// </summary>
        /// <param name="mapperProm">
        /// U27, 256 bytes.
        /// </param>
        /// <param name="selects">
        /// Eight entries, one per select the PROM can name (output bits 0-2). Select 6 is always the
        /// screen RAM / set-up memory window, whatever its entry says.
        /// </param>
        /// <param name="earom">
        /// The ER3400 behind the window.
        /// </param>
        /// <param name="display">
        /// The character and attribute RAM behind the window.
        /// </param>
        /// <param name="ports">
        /// The control latches providing C0, C1, NVSEL, CHRW and the attribute register.
        /// </param>
        public TdvMemoryMap(byte[] mapperProm, TdvChipSelectEntry[] selects, Er3400 earom, TdvDisplay display, TdvControlPorts ports)
        {
            Name = "TDV memory map";
            _u27 = mapperProm ?? throw new ArgumentNullException(nameof(mapperProm));
            if (selects == null || selects.Length != 8)
            {
                throw new ArgumentException("The mapper PROM names eight selects; give one entry for each.", nameof(selects));
            }
            _selects = selects;
            _earom = earom ?? throw new ArgumentNullException(nameof(earom));
            _display = display ?? throw new ArgumentNullException(nameof(display));
            _ports = ports ?? throw new ArgumentNullException(nameof(ports));
        }

        /// <summary>
        /// The chip selects the mapper PROM produces (its output bits 0-2).
        /// </summary>
        public enum ChipSelect
        {
            /// <summary>
            /// U31 firmware ROM.
            /// </summary>
            Ces0 = 0,
            /// <summary>
            /// U32 firmware ROM.
            /// </summary>
            Ces1 = 1,
            /// <summary>
            /// U33 EPROM socket.
            /// </summary>
            Ces2 = 2,
            /// <summary>
            /// U34 socket, not fitted.
            /// </summary>
            Ces3 = 3,
            /// <summary>
            /// U35 socket, not fitted.
            /// </summary>
            Ces4 = 4,
            /// <summary>
            /// U38 work RAM.
            /// </summary>
            Ces5 = 5,
            /// <summary>
            /// The EAROM / character RAM window.
            /// </summary>
            Cnvd = 6,
            /// <summary>
            /// Nothing selected.
            /// </summary>
            NotInUse = 7,
        }

        /// <summary>
        /// First address of the device: the whole 64 KB map starts at 0.
        /// </summary>
        public uint StartAddress => 0x0000;

        /// <summary>
        /// Last address of the device: 0xFFFF.
        /// </summary>
        public uint EndAddress => 0xFFFF;

        /// <summary>
        /// Size of the device: the whole 64 KB address space.
        /// </summary>
        public uint Size => 0x10000;

        /// <summary>
        /// Memory type tag the bus assigns; not used by the map itself.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The mapper PROM's answer for an address under the current C0 / C1 bits.
        /// </summary>
        /// <param name="address">
        /// CPU address.
        /// </param>
        /// <returns>
        /// The chip select.
        /// </returns>
        public ChipSelect Decode(uint address)
        {
            int promAddress = (int)((address >> 11) & 0x1F);
            if (_ports.C0) promAddress |= 0x20;
            if (_ports.C1) promAddress |= 0x40;
            promAddress |= IntdisInactive;
            return (ChipSelect)(_u27[promAddress & 0xFF] & 0x07);
        }

        /// <summary>
        /// True for every address: the mapper PROM answers the whole space.
        /// </summary>
        /// <param name="address">
        /// CPU address.
        /// </param>
        /// <returns>
        /// Always true for a 16-bit address.
        /// </returns>
        public bool IsMappedAddress(uint address) => address <= 0xFFFF;

        /// <summary>
        /// A CPU read, with the side effect a character RAM read has on the attribute register.
        /// </summary>
        /// <param name="address">
        /// CPU address.
        /// </param>
        /// <returns>
        /// The byte the selected chip drives, or 0x00 when nothing is selected.
        /// </returns>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// A debugger read: the same byte as <see cref="ReadByte"/> without touching the attribute register.
        /// </summary>
        /// <param name="address">
        /// CPU address.
        /// </param>
        /// <returns>
        /// The byte the selected chip drives, or 0x00 when nothing is selected.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <summary>
        /// A CPU write: the EPROM socket and work RAM store it, the CNVD window routes it to the EAROM or the display, ROM ignores it.
        /// </summary>
        /// <param name="address">
        /// CPU address.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            ChipSelect select = Decode(address);
            switch (select)
            {
                case ChipSelect.Cnvd:
                    if (_ports.Nvsel)
                    {
                        // Board decode: a write with A10 set is a word erase, with A10 clear a write.
                        if ((address & 0x0400) != 0)
                        {
                            _earom.EraseWord((int)(address & 0x3FF));
                        }
                        else
                        {
                            _earom.WriteWord((int)(address & 0x3FF), value);
                        }
                    }
                    else
                    {
                        // Two independent write enables on the board: CHRW lets the byte into the
                        // character RAM, ATRW lets the attribute register into the attribute RAM.
                        // The firmware sets ATRW alone to paint attributes onto text already there
                        // (routine 0x1596 loads the register, then sets ATRW), so gating both on
                        // CHRW dropped every attribute write.
                        if (_ports.Chrw)
                        {
                            _display.WriteCharacter(address, value);
                        }
                        if (_ports.Atrw)
                        {
                            _display.WriteAttribute(address, _ports.AttributeRegister);
                        }
                    }
                    break;
                default:
                    // RAM takes the byte; ROM, empty sockets and nothing selected let it go nowhere.
                    TdvChipSelectEntry entry = _selects[(int)select];
                    if (entry.Kind == TdvChipSelectKind.Ram)
                    {
                        entry.Data[address & entry.AddressMask] = value;
                    }
                    break;
            }
        }

        /// <summary>
        /// Power-on: the work RAM and the display RAMs come up cleared. The EPROM socket contents and
        /// the EAROM survive.
        /// </summary>
        public override void Reset()
        {
            for (int i = 0; i < _selects.Length; i++)
            {
                if (_selects[i].ClearOnReset)
                {
                    Array.Clear(_selects[i].Data, 0, _selects[i].Data.Length);
                }
            }
            _display.ClearRam();
        }

        /// <summary>
        /// The TDV 2215's table: U31 and U32 ROM, U33 EPROM socket (RAM-backed, keeps its contents
        /// over a reset, as the legacy machine did), U38 work RAM (cleared at power-on), the window,
        /// two empty sockets and nothing.
        /// </summary>
        /// <param name="u31">
        /// Firmware ROM U31, 8 KB.
        /// </param>
        /// <param name="u32">
        /// Firmware ROM U32, 8 KB.
        /// </param>
        /// <param name="u33">
        /// EPROM U33 contents, 2 KB; copied so writes stay local.
        /// </param>
        /// <returns>
        /// The eight entries.
        /// </returns>
        public static TdvChipSelectEntry[] BuildTdv2215Selects(byte[] u31, byte[] u32, byte[] u33)
        {
            byte[] u33Copy = new byte[0x800];
            Array.Copy(u33 ?? throw new ArgumentNullException(nameof(u33)), u33Copy, Math.Min(u33.Length, u33Copy.Length));
            return new TdvChipSelectEntry[]
            {
                TdvChipSelectEntry.Rom(u31 ?? throw new ArgumentNullException(nameof(u31)), 0x1FFF), // CES0
                TdvChipSelectEntry.Rom(u32 ?? throw new ArgumentNullException(nameof(u32)), 0x1FFF), // CES1
                TdvChipSelectEntry.Ram(u33Copy, 0x7FF, clearOnReset: false),                          // CES2
                TdvChipSelectEntry.Empty,                                                             // CES3
                TdvChipSelectEntry.Empty,                                                             // CES4
                TdvChipSelectEntry.Ram(new byte[0x800], 0x7FF, clearOnReset: true),                   // CES5 U38
                TdvChipSelectEntry.Empty,                                                             // CNVD (the window)
                TdvChipSelectEntry.Empty,                                                             // not in use
            };
        }

        private byte ReadImpl(uint address, bool peek)
        {
            ChipSelect select = Decode(address);
            switch (select)
            {
                case ChipSelect.Cnvd:
                    if (_ports.Nvsel)
                    {
                        // Only D0-D3 come from the chip; the firmware masks with 0x0F itself.
                        return _earom.ReadWord((int)(address & 0x3FF));
                    }
                    if (!peek)
                    {
                        // A character RAM read loads the attribute register from the attribute RAM.
                        _ports.SetAttributeRegister(_display.ReadAttribute(address));
                    }
                    return _display.ReadCharacter(address);
                default:
                    TdvChipSelectEntry entry = _selects[(int)select];
                    return entry.Kind == TdvChipSelectKind.Empty ? (byte)0x00 : entry.Data[address & entry.AddressMask];
            }
        }
    }
}
