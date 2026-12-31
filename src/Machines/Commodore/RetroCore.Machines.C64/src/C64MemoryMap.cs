//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.MMU.MOS6510;
using RetroCore.Chips.MOS.PLA.C64;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// What the processor and the VIC-II see at each address. The PLA decides it from three pins of the
    /// 6510 port (LORAM, HIRAM, CHAREN) and two pins of the cartridge (GAME, EXROM).
    /// </summary>
    internal sealed class C64MemoryMap
    {
        /// <summary>The name of the BASIC ROM on the bus.</summary>
        internal const string Basic = "BASIC";

        /// <summary>The name of the KERNAL ROM on the bus.</summary>
        internal const string Kernal = "KERNAL";

        /// <summary>The name of the cartridge's low ROM on the bus.</summary>
        internal const string CartridgeLow = "CART_ROML";

        /// <summary>The name of the cartridge's high ROM where a 16 KB cartridge has it.</summary>
        internal const string CartridgeHighAtA000 = "CART_ROMH_A000";

        /// <summary>The name of the cartridge's high ROM where an Ultimax cartridge has it.</summary>
        internal const string CartridgeHighAtE000 = "CART_ROMH_E000";

        // The memory as it is when the power comes on: bytes 0-1 of every 8 are $00, 2-5 are $FF and
        // 6-7 are $00, and in $4000-$7FFF and $C000-$FFFF it is the other way round. Read out of a real
        // C64C (board 250469 R4); the pattern differs from board to board. Some tape loaders and disk
        // programs refuse to run when a stretch of memory holds one value only, because they take that
        // for a freezer cartridge.
        private const int PowerOnPatternLength = 8;
        private const int PowerOnPatternFirstSet = 2;
        private const int PowerOnPatternLastSet = 5;
        private const int PowerOnPatternInvertBit = 0x4000;

        private readonly SystemBus.SystemBus _bus;
        private readonly Mos6510CpuPort _cpuPort;
        private readonly C64IoBlock _ioBlock;
        private readonly Vic2Base _vic;
        private readonly C64Cartridge _cartridge;
        private readonly C64ExpansionPort _expansion;
        private readonly byte[] _charGen;
        private readonly C64Pla _pla = new C64Pla();
        private readonly C64UltimaxMemory _ultimaxMemory;
        private readonly C64CartridgeRam _cartridgeRam;

        // The DRAM at $0000-$0001. The CPU always reads its own port there; only the VIC sees this.
        private readonly byte[] _ramUnderPort = new byte[2];

        private readonly int _vicOnBus;
        private int _vicBankBase;

        internal C64MemoryMap(SystemBus.SystemBus bus, Mos6510CpuPort cpuPort, C64IoBlock ioBlock, Vic2Base vic,
            C64Cartridge cartridge, C64ExpansionPort expansion, byte[] charGen)
        {
            _bus = bus;
            _vicOnBus = bus.AddChipOnBus("VIC-II");
            _cpuPort = cpuPort;
            _ioBlock = ioBlock;
            _vic = vic;
            _cartridge = cartridge;
            _expansion = expansion;
            _charGen = charGen;
            _ultimaxMemory = new C64UltimaxMemory(_pla, cartridge, vic.FirstHalfByte);
            _cartridgeRam = new C64CartridgeRam(bus, cartridge);
        }

        /// <summary>Sets which 16 KB of memory the VIC sees, 0-3.</summary>
        internal int VicBank
        {
            set => _vicBankBase = value << 14;
        }

        /// <summary>
        /// Asks the PLA again what is where, and switches the ROMs and the I/O chips in or out.
        /// </summary>
        internal void Apply()
        {
            C64BankSource at8000 = Select(0x8000);
            C64BankSource atA000 = Select(0xA000);
            C64BankSource atD000 = Select(0xD000);
            C64BankSource atE000 = Select(0xE000);

            _cartridgeRam.SelectedAt8000 = at8000 == C64BankSource.CartridgeRomLo;
            _cartridgeRam.SelectedAtA000 = atA000 == C64BankSource.CartridgeRomHi;
            ApplyIntercept();
            _bus.SetOverlayEnabled(Basic, atA000 == C64BankSource.BasicRom);
            _bus.SetOverlayEnabled(Kernal, atE000 == C64BankSource.KernalRom);
            _bus.SetOverlayEnabled(CartridgeLow, at8000 == C64BankSource.CartridgeRomLo);
            _bus.SetOverlayEnabled(CartridgeHighAtA000, atA000 == C64BankSource.CartridgeRomHi);
            _bus.SetOverlayEnabled(CartridgeHighAtE000, atE000 == C64BankSource.CartridgeRomHi);

            _ioBlock.Mode = atD000 switch
            {
                C64BankSource.Io => C64IoMode.Io,
                C64BankSource.CharRom => C64IoMode.CharGen,
                _ => C64IoMode.Ram
            };
        }

        /// <summary>
        /// Gives the bus's one place for an object that sees every memory access to whoever needs it.
        /// </summary>
        /// <remarks>
        /// Three things want it: the Ultimax memory map, a cartridge with RAM of its own, and the listener
        /// for writes to $FF00 that a device on the expansion port needs. This is the only method that sets
        /// it, so a banking change cannot throw the listener out. A cartridge and a device at once cannot
        /// happen: the port holds one of them, and only a cartridge sets the GAME and EXROM lines.
        /// </remarks>
        internal void ApplyIntercept()
        {
            IMemoryIntercept? wanted = null;
            if (_cartridge.IsUltimax)
            {
                wanted = _ultimaxMemory;
            }
            else if (_cartridge.WatchesMemory)
            {
                wanted = _cartridgeRam;
            }
            else if (_expansion.Device != null)
            {
                wanted = _expansion.FF00Watch;
            }
            _bus.SetMemoryIntercept(wanted);
        }

        /// <summary>
        /// Tells whether the VIC sees the character ROM at an address in its half of the clock: at
        /// $1000-$1FFF and $9000-$9FFF, except in Ultimax mode.
        /// </summary>
        /// <param name="vicAddress">The 14-bit address the VIC puts out.</param>
        /// <returns><see langword="true"/> for the character ROM.</returns>
        internal bool IsCharacterRomForVic(ushort vicAddress)
        {
            return IsCharacterRom(FullVicAddress(vicAddress), _cartridge.IsUltimaxInVicHalf);
        }

        /// <summary>
        /// Reads memory for the VIC in its half of the clock: the character ROM, or the RAM. It never sees
        /// the ROMs and I/O chips the processor sees.
        /// </summary>
        /// <param name="vicAddress">The 14-bit address the VIC puts out.</param>
        /// <returns>
        /// The byte in bits 0-7, and the colour RAM's four bits for the same place in bits 8-11: the VIC
        /// has 12 data lines.
        /// </returns>
        internal ushort ReadForVic(ushort vicAddress) => ReadForVic(vicAddress, _cartridge.IsUltimaxInVicHalf, isAccess: true);

        /// <summary>
        /// Reads what <see cref="ReadForVic(ushort)"/> reads without the VIC putting an address on the bus.
        /// </summary>
        /// <param name="vicAddress">The 14-bit address.</param>
        /// <returns>The byte and the colour, as <see cref="ReadForVic(ushort)"/>.</returns>
        internal ushort PeekForVic(ushort vicAddress) => ReadForVic(vicAddress, _cartridge.IsUltimaxInVicHalf, isAccess: false);

        /// <summary>
        /// The same for a read in the processor's half of the clock. The two differ only with a cartridge that
        /// pulls GAME low in that half alone.
        /// </summary>
        /// <param name="vicAddress">The 14-bit address the VIC puts out.</param>
        /// <returns>The byte and the colour, as <see cref="ReadForVic(ushort)"/>.</returns>
        internal ushort ReadForVicInSecondHalf(ushort vicAddress) => ReadForVic(vicAddress, _cartridge.IsUltimax, isAccess: true);

        /// <summary>
        /// Reads what <see cref="ReadForVicInSecondHalf"/> reads without the VIC putting an address on the bus.
        /// </summary>
        /// <param name="vicAddress">The 14-bit address.</param>
        /// <returns>The byte and the colour, as <see cref="ReadForVic(ushort)"/>.</returns>
        internal ushort PeekForVicInSecondHalf(ushort vicAddress) => ReadForVic(vicAddress, _cartridge.IsUltimax, isAccess: false);

        // "The C64 PLA Dissected", T. Giesel: terms p6 and p7 for #CHARROM.
        private static bool IsCharacterRom(int full, bool ultimax) => !ultimax && (full & 0x7000) == 0x1000;

        private ushort ReadForVic(ushort vicAddress, bool ultimax, bool isAccess)
        {
            int full = FullVicAddress(vicAddress);
            byte data;
            if (IsCharacterRom(full, ultimax))
            {
                data = _charGen[full & 0x0FFF];
            }
            else if (ultimax && (vicAddress & 0x3000) == 0x3000)
            {
                // Ultimax: the last 4 KB of every VIC bank are ROMH (term p23). The CPU's address lines
                // A12-A15 are pulled high while the VIC has the bus, so it is the upper half of ROMH.
                data = _cartridge.RomHigh[0x1000 | (vicAddress & 0x0FFF)];
            }
            else if (full >= 0xD000 && full <= 0xDFFF)
            {
                data = _ioBlock.UnderRam[full & 0x0FFF];
            }
            else if (full < _ramUnderPort.Length)
            {
                data = _ramUnderPort[full];
            }
            else
            {
                data = _bus.ReadVideoMemory((uint)full);
            }

            // Every byte above comes over the bus of the machine, also the ones this class keeps. The colour RAM has data
            // lines of its own to the VIC.
            if (isAccess && _bus.IsWatched) TellOfVicRead(full, data, ultimax);

            byte color = _ioBlock.ColorRam[full & 0x03FF];
            return (ushort)(data | (color << 8));
        }

        private void TellOfVicRead(int full, byte data, bool ultimax)
        {
            string answeredBy = "ram";
            if (IsCharacterRom(full, ultimax)) answeredBy = "CHARGEN";
            else if (ultimax && (full & 0x3000) == 0x3000)
            {
                // A12-A15 are high here, see ReadForVic.
                answeredBy = CartridgeHighAtE000;
                full |= 0xF000;
            }
            _bus.TellOfChipAccess((uint)full, data, isWrite: false, _vicOnBus, answeredBy);
        }

        /// <summary>
        /// The processor wrote its port at $0000 or $0001. It does not put the value on the bus, so the
        /// RAM below takes the byte the VIC read in the first half of the same clock.
        /// </summary>
        /// <param name="register">0 or 1.</param>
        internal void WriteRamUnderCpuPort(int register)
        {
            _ramUnderPort[register] = _vic.FirstHalfByte();
        }

        /// <summary>
        /// Fills the memory with what it holds when the power comes on. A reset does not do this: the
        /// memory of a real machine keeps its contents through a reset.
        /// </summary>
        internal void FillAsAtPowerOn()
        {
            byte[] underIo = _ioBlock.UnderRam;
            for (int address = 0; address <= 0xFFFF; address++)
            {
                int place = address % PowerOnPatternLength;
                bool set = place >= PowerOnPatternFirstSet && place <= PowerOnPatternLastSet;
                bool inverted = (address & PowerOnPatternInvertBit) != 0;
                byte value = set != inverted ? (byte)0xFF : (byte)0x00;
                if (address < _ramUnderPort.Length)
                {
                    _ramUnderPort[address] = value;
                }
                else if (address >= 0xD000 && address <= 0xDFFF)
                {
                    underIo[address - 0xD000] = value;
                }
                else
                {
                    // Straight into the RAM: with an Ultimax cartridge in place the processor cannot reach most of it.
                    _bus.WriteVideoMemory((uint)address, value);
                }
            }
        }

        private C64BankSource Select(ushort address)
        {
            return _pla.Resolve(address, _cpuPort.Loram, _cpuPort.Hiram, _cpuPort.Charen, _cartridge.Game, _cartridge.Exrom);
        }

        private int FullVicAddress(ushort vicAddress)
        {
            return _vicBankBase | (vicAddress & 0x3FFF);
        }
    }
}
