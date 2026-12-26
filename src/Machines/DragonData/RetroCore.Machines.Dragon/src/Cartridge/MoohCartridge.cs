//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Buses.SPI;
using RetroCore.Chips.Rictor.Spi65;
using RetroCore.Common;
using RetroCore.Devices.SD;
using RetroCore.Machines.Base.Expansion;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The MOOH memory and SPI cartridge for the Dragon and the CoCo 1/2 (Tormod Volden, 2017).
    /// </summary>
    /// <remarks>
    /// tormod.me/mooh.html: "512 KB RAM, handled by a DAT (dynamic address translator) mostly software compatible
    /// with the DAT in the Tandy CoCo 3; SPI interface with 4 slaves, one connected to the micro-SD card slot; ROM
    /// socket for 27C512 type EPROMs (64KB)". The parts:
    ///
    /// - <see cref="MoohDat"/>: the DAT and its 512 KB ($FF90, $FF91, $FFA0-$FFAF).
    /// - <see cref="MoohRomBank"/>: the EPROM and its bank register ($FF64), seen at $C000-$FEFF.
    /// - <see cref="Spi65Controller"/>: the 65SPI at $FF6C-$FF6F ("The 65SPI-based 4-port SPI interface (and SD card
    ///   socket) remains the same" as on the Spinx-512, Tormod Volden, MOOH forum thread, 14 September 2017; address
    ///   from the NitrOS-9 MOOH boot module, level2mooh modules/boot_65spi.asm: "Address fdb $FF6C").
    /// - <see cref="SdCard"/> on select line 0 ("SPICS equ 1 ; hardcode SEL0", same file and the SDBOOT kernel.def).
    ///
    /// The external SPI clock: the SDBOOT loader switches the 65SPI to the external clock with divisor 1 and calls
    /// it "external 45MHz clock on, divide by 4" (gitlab.com/tormod/sdboot, mooh branch, spi.s); the NitrOS-9 driver
    /// calls the same setting "external clock (48 MHz / 2)" (level2mooh modules/llsd65spi.asm). The two comments do
    /// not agree and no schematic was found; 45 MHz is used. Either rate shifts a byte in under one CPU cycle, and
    /// both programs rely on that: in fast mode they read the data register back to back without polling TC.
    ///
    /// How the cartridge sits on the Dragon bus: it sees every CPU cycle and decides per address whether it answers
    /// (the DAT RAM) or leaves the cycle to the computer. This follows XRoar 0.36.2 (src/mooh.c with src/dragon.c
    /// read_byte / write_byte and src/sam.c): when the cartridge answers a read, the computer's RAM and ROM are not
    /// read. When it answers a write, the computer's own RAM is still written if the SAM drives a RAM write cycle,
    /// which for a write is the case below $8000; above $8000 the SAM selects ROM or I/O and the cartridge's answer
    /// stands alone. The NitrOS-9 MOOH port depends on that write-through: its text screen sits at CPU address $3E00
    /// (level2mooh modules/covdg.asm, "ldx #$3E00"), which the DAT maps to cartridge RAM, while the VDG can only
    /// fetch the computer's own RAM at $3E00.
    ///
    /// The cartridge is installed by the machine (<c>--cart=mooh</c>); the machine puts it in front of the bus with
    /// <see cref="IMemoryIntercept"/> and ticks the 65SPI once per CPU cycle.
    /// </remarks>
    public sealed class MoohCartridge : IExpansionCard, IMemoryIntercept
    {
        /// <summary>
        /// Address of the 65SPI data register.
        /// </summary>
        public const uint SpiBaseAddress = 0xFF6C;

        /// <summary>
        /// StorageManager controller id of the SD card.
        /// </summary>
        public const string SdControllerId = "mooh-sd0";

        /// <summary>
        /// The external SPI clock rate used for the MOOH; see the class remarks.
        /// </summary>
        public const double ExternalSpiClockHz = 45_000_000;

        // Writes below this address also reach the computer's RAM (see the class remarks).
        private const uint WriteThroughLimit = 0x8000;

        private readonly MoohDat _dat;
        private readonly MoohRomBank _romBank;
        private readonly SpiBus _spiBus;
        private readonly Spi65Controller _spi;
        private readonly SdCard _sd;
        private IExpansionHost? _host;

        /// <summary>
        /// Creates the cartridge.
        /// </summary>
        /// <param name="romImage">
        /// The EPROM image (8, 16, 32 or 64 KB), for example the SDBOOT boot ROM.
        /// </param>
        /// <param name="cpuClockHz">
        /// The computer's CPU (E) clock, the 65SPI's PHI2.
        /// </param>
        public MoohCartridge(byte[] romImage, double cpuClockHz)
        {
            _dat = new MoohDat();
            _romBank = new MoohRomBank(romImage);
            _spiBus = new SpiBus();
            _spi = new Spi65Controller(SpiBaseAddress, _spiBus, cpuClockHz, ExternalSpiClockHz, "MOOH 65SPI");
            _sd = new SdCard(0, "MOOH SD");
            _spiBus.Attach(_sd, 0);
        }

        /// <inheritdoc/>
        public string Name => "MOOH";

        /// <summary>
        /// The DAT and its RAM.
        /// </summary>
        public MoohDat Dat => _dat;

        /// <summary>
        /// The EPROM bank register.
        /// </summary>
        public MoohRomBank RomBank => _romBank;

        /// <summary>
        /// The 65SPI.
        /// </summary>
        public Spi65Controller Spi => _spi;

        /// <summary>
        /// The SD card in the micro-SD slot.
        /// </summary>
        public SdCard SdCard => _sd;

        /// <inheritdoc/>
        public void Install(IExpansionHost host)
        {
            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (_host != null)
            {
                throw new InvalidOperationException("The MOOH cartridge is already installed.");
            }

            _host = host;
            host.Bus.InstallOverlay(MoohRomBank.WindowStart, MoohRomBank.WindowEnd, _romBank.Window, readOnly: true, "CartROM", enabled: true);
            host.Bus.AttachMemoryDevice(_spi);
            host.Bus.RegisterDevice(_dat);
            host.Bus.RegisterDevice(_romBank);
            host.Bus.RegisterDevice(_sd);
            host.AddController(SdControllerId, _sd);
            Logger.Log("[Cartridge] Installed MOOH: 512 KB DAT, ROM bank $FF64, 65SPI $FF6C, SD card on /SEL0", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            if (_host == null)
            {
                return;
            }

            // Like the other Dragon cartridges: the ROM overlay is switched off, the 65SPI stays attached for the
            // life of the bus (no detach verb; Dragon cartridges need a reset to swap).
            _host.Bus.SetOverlayEnabled("CartROM", false);
            _host = null;
        }

        /// <summary>
        /// The reset line: DAT, ROM bank and 65SPI back to their reset state. The SD card has no reset pin and keeps
        /// its state.
        /// </summary>
        public void Reset()
        {
            _dat.Reset();
            _romBank.Reset();
            _spi.Reset();
        }

        /// <summary>
        /// Power-on: as <see cref="Reset"/>, and the SD card powers up in SD mode again.
        /// </summary>
        public void PowerOn()
        {
            Reset();
            _sd.Reset();
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            if (_dat.TryReadRegister(address, out value))
            {
                return true;
            }

            int offset = _dat.Translate(address);
            if (offset >= 0)
            {
                value = _dat.Ram[offset];
                return true;
            }

            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            if (address >= 0xFF00 && address < 0xFFF0)
            {
                if (address == MoohRomBank.RegisterAddress)
                {
                    _romBank.Write(value);
                    return true;
                }

                // $FF90, $FF91, $FFA0-$FFAF. The 65SPI at $FF6C is a bus device and is reached through the bus.
                return _dat.TryWriteRegister(address, value);
            }

            int offset = _dat.Translate(address);
            if (offset < 0)
            {
                return false;
            }

            _dat.Ram[offset] = value;
            // Below $8000 the computer's RAM is written as well; above it the cartridge write stands alone.
            return address >= WriteThroughLimit;
        }
    }
}
