//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.AppleII
{
    /// <summary>
    /// Apple II / IIe complete memory-map routing chip — the single
    /// <see cref="IMemoryDevice"/> that owns every byte outside the
    /// <c>$C000..$C0FF</c> I/O page. Route decisions are driven by
    /// <see cref="AppleIISoftSwitches"/> state.
    ///
    /// <para><b>Backing storage</b></para>
    /// <list type="bullet">
    ///   <item><description>48 KB main RAM at <c>$0000..$BFFF</c>.</description></item>
    ///   <item><description>48 KB aux RAM at <c>$0000..$BFFF</c> (Apple IIe only; selected by RAMRD/RAMWRT + ALTZP + 80STORE).</description></item>
    ///   <item><description>Language-Card RAM: two <c>$D000..$DFFF</c> banks + one <c>$E000..$FFFF</c> shared region, per memory bank (main + aux).</description></item>
    ///   <item><description>16 KB internal ROM window at <c>$C000..$FFFF</c> — the <c>$C000..$C0FF</c> byte range is never used (the I/O page chips own it).</description></item>
    ///   <item><description>4 KB peripheral-slot ROM window at <c>$C000..$CFFF</c> — populated only when <c>INTCXROM=0</c> / <c>SLOTC3ROM=1</c>. Empty (zero) for the minimal machine without slot cards.</description></item>
    /// </list>
    ///
    /// <para><b>Routing summary</b> (read path; writes follow the same rules except
    /// LC-RAM writes obey <see cref="AppleIISoftSwitches.LcWriteRam"/> and ROM writes are silently dropped):</para>
    /// <list type="bullet">
    ///   <item><description><c>$0000..$01FF</c> — zero page + stack. Aux when <see cref="AppleIISoftSwitches.AltZp"/>, else main.</description></item>
    ///   <item><description><c>$0400..$07FF</c> — text page 1. Aux when 80STORE + PAGE2, else <see cref="AppleIISoftSwitches.AuxRead"/> selects.</description></item>
    ///   <item><description><c>$2000..$3FFF</c> — hi-res page 1. Aux when 80STORE + HIRES + PAGE2, else <see cref="AppleIISoftSwitches.AuxRead"/> selects.</description></item>
    ///   <item><description><c>$0200..$03FF</c>, <c>$0800..$1FFF</c>, <c>$4000..$BFFF</c> — <see cref="AppleIISoftSwitches.AuxRead"/> / <see cref="AppleIISoftSwitches.AuxWrite"/> alone.</description></item>
    ///   <item><description><c>$C100..$CFFF</c> — internal ROM when <see cref="AppleIISoftSwitches.IntCxRom"/>; otherwise slot firmware (with the IIe quirk that <c>$C300..$C3FF</c> still serves internal unless <see cref="AppleIISoftSwitches.SlotC3Rom"/> is set).</description></item>
    ///   <item><description><c>$D000..$DFFF</c> — LC RAM bank 1 or bank 2 (aux when ALTZP) if <see cref="AppleIISoftSwitches.LcReadRam"/>; otherwise internal ROM.</description></item>
    ///   <item><description><c>$E000..$FFFF</c> — LC shared RAM (aux when ALTZP) if <see cref="AppleIISoftSwitches.LcReadRam"/>; otherwise internal ROM.</description></item>
    /// </list>
    /// </summary>
    // A part of the memory map, not one chip: no maker, part number or year is stated.
    // Main and auxiliary memory, the bank-switched memory at $D000 to $FFFF and the soft switches: Apple IIe Technical
    // Reference Manual, chapter 4 ("Bank-Switched Memory", page 79, with figure 4-3).
    [Chip(0,
        Name = "Memory map",
        Description = "All memory of the Apple II and IIe outside the I/O page $C000-$C0FF: main and auxiliary RAM, the language card RAM and the ROMs, switched by the soft switches.")]
    public sealed class AppleIIMemoryMap : IMemoryDevice
    {
        /// <summary>Size of the main/aux RAM window (<c>$0000..$BFFF</c>).</summary>
        public const int MainRamSize = 0xC000;

        /// <summary>Size of the internal ROM window (<c>$C000..$FFFF</c>) — only <c>$C100..$FFFF</c> is actually used.</summary>
        public const int InternalRomSize = 0x4000;

        /// <summary>Size of the peripheral slot ROM window (<c>$C000..$CFFF</c>) — only <c>$C100..$CFFF</c> is actually used.</summary>
        public const int SlotRomSize = 0x1000;

        private readonly AppleIISoftSwitches _sw;

        private readonly byte[] _mainRam = new byte[MainRamSize];
        private readonly byte[] _auxRam = new byte[MainRamSize];

        // $C800-$CFFF shows the //e's own ROM and not that of a card (see SelectExpansionRom).
        private bool _internalExpansionRom;

        // Language Card RAM: $D000..$DFFF bank 1 and bank 2 (4 KB each),
        // $E000..$FFFF shared region (8 KB). One set for main, one for aux.
        private readonly byte[] _lcMainBank1 = new byte[0x1000];
        private readonly byte[] _lcMainBank2 = new byte[0x1000];
        private readonly byte[] _lcMainShared = new byte[0x2000];
        private readonly byte[] _lcAuxBank1 = new byte[0x1000];
        private readonly byte[] _lcAuxBank2 = new byte[0x1000];
        private readonly byte[] _lcAuxShared = new byte[0x2000];

        private readonly byte[] _internalRom = new byte[InternalRomSize];
        private readonly byte[] _slotRom = new byte[SlotRomSize];

        private ushort _memoryType;

        /// <summary>Construct the memory map bound to <paramref name="softSwitches"/>. The switches drive every routing decision; both chips must be installed on the same bus.</summary>
        public AppleIIMemoryMap(AppleIISoftSwitches softSwitches)
        {
            _sw = softSwitches ?? throw new ArgumentNullException(nameof(softSwitches));
        }

        /// <summary>Main (first-bank) RAM — 48 KB, indexed by address <c>0..$BFFF</c>. ROM loaders, display chip, and tests may access this directly.</summary>
        public byte[] MainRam => _mainRam;

        /// <summary>Aux (second-bank) RAM — 48 KB, indexed by address <c>0..$BFFF</c>. Apple IIe 80-column firmware and double-hi-res code use this; Apple II+ leaves it untouched.</summary>
        public byte[] AuxRam => _auxRam;

        /// <summary>Internal ROM — 16 KB covering <c>$C000..$FFFF</c>. Index <c>offset-0</c> corresponds to address <c>$C000</c>; the first 256 bytes are unused because the I/O page chips own them.</summary>
        public byte[] InternalRom => _internalRom;

        /// <summary>Peripheral-slot ROM window — 4 KB covering <c>$C000..$CFFF</c>. Empty on the minimal machine; populated when peripheral cards are installed. Index <c>offset-0</c> corresponds to address <c>$C000</c>.</summary>
        public byte[] SlotRom => _slotRom;

        /// <summary>
        /// Peripheral-slot bus. When set, slot ROM / expansion ROM accesses in
        /// <c>$C100-$CFFF</c> (with <c>INTCXROM</c> not forcing internal firmware)
        /// are routed to the installed cards instead of the flat <see cref="SlotRom"/>
        /// buffer. Null on a machine with no slot bus wired.
        /// </summary>
        public AppleIISlotManager? SlotManager { get; set; }

        /// <summary>
        /// Flat byte-view compatibility helper — exposes a <c>Memory[address]</c>
        /// indexer that maps a 16-bit address to the right backing array
        /// (main RAM for <c>$0000..$BFFF</c>, internal ROM for <c>$C000..$FFFF</c>).
        /// Preserves the byte-array API the legacy <c>FlatAppleIIBus.Memory[]</c>
        /// exposed so existing tests that sample ROM/RAM contents continue to
        /// work. Aux memory, LC RAM, and slot ROM need their own accessors.
        /// </summary>
        public MemoryView Memory => new MemoryView(this);

        /// <summary>Byte indexer that bridges the legacy flat <c>Memory[addr]</c> API to the routed backing arrays. Writes currently target main RAM / internal ROM per the same split; the slot firmware and aux / LC regions need explicit accessors (<see cref="AuxRam"/>, <see cref="SlotRom"/>).</summary>
        public readonly struct MemoryView
        {
            private readonly AppleIIMemoryMap _owner;
            internal MemoryView(AppleIIMemoryMap owner) { _owner = owner; }

            /// <summary>Read / write a byte by 16-bit address. Main RAM for <c>$0000..$BFFF</c>, internal ROM for <c>$C000..$FFFF</c>.</summary>
            public byte this[uint address]
            {
                get => address < 0xC000 ? _owner._mainRam[address] : _owner._internalRom[address - 0xC000];
                set
                {
                    if (address < 0xC000) _owner._mainRam[address] = value;
                    else _owner._internalRom[address - 0xC000] = value;
                }
            }
        }

        // ── IChip ─────────────────────────────────────────────────────────────

        /// <inheritdoc/>
        public string Name => "AppleIIMemoryMap";

        /// <inheritdoc/>
        public string ChipType => "AppleIIMemoryMap";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        // ── IMemoryDevice ─────────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => 0x0000;

        /// <inheritdoc/>
        public uint EndAddress => 0xFFFF;

        /// <inheritdoc/>
        public uint Size => 0x10000;

        /// <summary>Mapped for every 16-bit address except the I/O page <c>$C000..$C0FF</c>, which the keyboard and soft-switch chips claim via the mapper's first-match-wins policy.</summary>
        public bool IsMappedAddress(uint address)
        {
            if (address > 0xFFFF) return false;
            if (address >= 0xC000 && address <= 0xC0FF) return false;
            return true;
        }

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The RESET line: the ROM space at $C800 is free again. Memory keeps what it holds, so BASIC finds its
        /// program after the RESET key (Apple IIe Technical Reference Manual, page 92).
        /// </summary>
        public void Reset() => _internalExpansionRom = false;

        /// <summary>Power off: all memory is lost. The ROMs stay.</summary>
        public void PowerOff()
        {
            Array.Clear(_mainRam);
            Array.Clear(_auxRam);
            Array.Clear(_lcMainBank1);
            Array.Clear(_lcMainBank2);
            Array.Clear(_lcMainShared);
            Array.Clear(_lcAuxBank1);
            Array.Clear(_lcAuxBank2);
            Array.Clear(_lcAuxShared);
        }

        /// <summary>
        /// Reads a byte for a debugger. Only a card's ROM page and $CFFF change anything when they are
        /// read: they pass the expansion ROM window from card to card.
        /// </summary>
        /// <param name="address">
        /// The bus address.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
            => address >= 0xC100 && address <= 0xCFFF ? ReadCxRom(address, peek: true) : ReadByte(address);

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (address < 0xC000)
            {
                return ReadRamBank(address, writing: false)[address];
            }

            // $C000..$C0FF is not mapped here (keyboard + soft switches handle it).
            if (address <= 0xC0FF)
            {
                return 0;
            }

            if (address <= 0xCFFF)
            {
                return ReadCxRom(address, peek: false);
            }

            return ReadLanguageCardRead(address);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address < 0xC000)
            {
                // The text pages $0400-$0BFF and the high-resolution pages $2000-$5FFF: what the beam has
                // passed stays as it was.
                if (address - 0x0400 < 0x0800 || address - 0x2000 < 0x4000) _sw.DisplayChanging?.Invoke();
                ReadRamBank(address, writing: true)[address] = value;
                return;
            }

            if (address <= 0xC0FF)
            {
                // Not our range.
                return;
            }

            if (address <= 0xCFFF)
            {
                // A ROM takes no data, but the address alone switches $C800-$CFFF: the 80-column
                // firmware itself lets the other cards go with STA $CFFF. A card can have registers there.
                if (!ServesInternalRom(address)) SlotManager?.WriteRom(address, value);
                SelectExpansionRom(address);
                return;
            }

            WriteLanguageCard(address, value);
        }

        // ── Main / aux RAM routing ($0000..$BFFF) ─────────────────────────────

        private byte[] ReadRamBank(uint address, bool writing)
        {
            // Zero page + stack: ALTZP selects.
            if (address < 0x0200)
            {
                return _sw.AltZp ? _auxRam : _mainRam;
            }

            // 80STORE carves out the video pages:
            //   $0400..$07FF (text page 1) routes to aux when 80STORE && PAGE2.
            //   $2000..$3FFF (hi-res page 1) routes to aux when 80STORE && HIRES && PAGE2.
            if (_sw.Store80)
            {
                if (address >= 0x0400 && address <= 0x07FF)
                {
                    return _sw.Page2 ? _auxRam : _mainRam;
                }
                if (_sw.HiRes && address >= 0x2000 && address <= 0x3FFF)
                {
                    return _sw.Page2 ? _auxRam : _mainRam;
                }
            }

            // Everything else: RAMRD for reads, RAMWRT for writes.
            if (writing)
            {
                return _sw.AuxWrite ? _auxRam : _mainRam;
            }
            return _sw.AuxRead ? _auxRam : _mainRam;
        }

        // ── CxROM routing ($C100..$CFFF) ─────────────────────────────────────

        private byte ReadCxRom(uint address, bool peek)
        {
            byte value;
            if (ServesInternalRom(address))
            {
                value = _internalRom[address - 0xC000];
            }
            else if (SlotManager != null)
            {
                // Slot space ($C100-$CFFF): the installed cards.
                byte openBus = _sw.ByteOnTheBus();
                value = peek ? SlotManager.PeekRom(address, openBus) : SlotManager.ReadRom(address, openBus);
            }
            else
            {
                value = _slotRom[address - 0xC000];
            }

            if (!peek) SelectExpansionRom(address);
            return value;
        }

        // Who answers in $C100-$CFFF: the ROM of the //e or the cards. Source: Apple IIe Technical
        // Reference Manual, chapter 6, "Switching I/O Memory" (Table 6-5) and "Developing Cards for
        // Slot 3". A ][ or ][+ has no ROM of its own there.
        private bool ServesInternalRom(uint address)
        {
            if (!_sw.IIeMemoryManagement) return false;
            if (_sw.IntCxRom) return true;
            if (address >= 0xC800) return _internalExpansionRom;
            return address >= 0xC300 && address <= 0xC3FF && !_sw.SlotC3Rom;
        }

        // "When the $C3 page is referenced, the IIe hardware automatically switches in its own $C800
        // space" (same manual, page 150). The 80-column firmware at $C300 jumps there. A reference to
        // $CFFF gives the space free again, as it does for the cards (page 133).
        private void SelectExpansionRom(uint address)
        {
            if (address == 0xCFFF)
            {
                _internalExpansionRom = false;
                SlotManager?.ReleaseExpansionRom();
            }
            else if (address >= 0xC300 && address <= 0xC3FF && ServesInternalRom(address))
            {
                _internalExpansionRom = true;
            }
        }

        // ── Language Card routing ($D000..$FFFF) ─────────────────────────────

        private byte ReadLanguageCardRead(uint address)
        {
            if (_sw.LcReadRam)
            {
                byte[] bank = SelectLanguageCardBank(address, forWrite: false);
                return bank[LanguageCardOffset(address)];
            }
            return _internalRom[address - 0xC000];
        }

        private void WriteLanguageCard(uint address, byte value)
        {
            if (!_sw.LcWriteRam)
            {
                // ROM is read-only; write-disabled LC silently drops writes (silicon decodes read-only).
                return;
            }
            byte[] bank = SelectLanguageCardBank(address, forWrite: true);
            bank[LanguageCardOffset(address)] = value;
        }

        private byte[] SelectLanguageCardBank(uint address, bool forWrite)
        {
            bool altZp = _sw.AltZp;
            if (address >= 0xE000)
            {
                return altZp ? _lcAuxShared : _lcMainShared;
            }

            // $D000..$DFFF: bank 1 vs bank 2 decided by LcBank2.
            if (_sw.LcBank2)
            {
                return altZp ? _lcAuxBank2 : _lcMainBank2;
            }
            return altZp ? _lcAuxBank1 : _lcMainBank1;
        }

        private static uint LanguageCardOffset(uint address)
        {
            if (address >= 0xE000)
            {
                return address - 0xE000;
            }
            return address - 0xD000;
        }
    }
}
