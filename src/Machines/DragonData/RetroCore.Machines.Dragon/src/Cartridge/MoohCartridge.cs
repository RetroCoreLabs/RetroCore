//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References, all by Tormod Volden, who made the board:
//   [page]   "The MOOH", tormod.me/mooh.html
//   [forum]  "The MOOH memory & SPI board", World of Dragon forum, September 2017 (topic 5629)
//   [fuzix]  FUZIX, Kernel/platform/platform-dragon-mooh: README, kernel.def
//   [sdboot] SDBOOT boot loader, gitlab.com/tormod/sdboot, branch mooh: kernel.def, spi.s
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SPI;
using RetroCore.Chips.Rictor.Spi65;
using RetroCore.Devices.SD;
using RetroCore.Machines.Base.Expansion;
using RetroCore.Machines.Base.Storage;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// The MOOH cartridge: 512 KB of RAM, a socket for a 64 KB EPROM, an SPI interface and a micro-SD card.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The parts are <see cref="MoohDat"/>, <see cref="MoohRomBank"/>, a 65SPI at $FF6C-$FF6F and the SD card on the
    /// first of its four select lines ([forum], [sdboot]). The machine must put the cartridge in front of its bus with
    /// <see cref="SystemBus.SystemBus.SetMemoryIntercept"/>, and clock <see cref="Spi"/> at the processor clock.
    /// </para>
    /// <para>
    /// The cartridge cannot stop a write to the lower 32 KB of the computer, so a write there goes to both memories.
    /// A write to the upper 32 KB goes to the cartridge alone ([fuzix] README). The video chip always reads the memory
    /// of the computer.
    /// </para>
    /// <para>
    /// The maker's pages do not tell which line of the cartridge port the interrupt output of the 65SPI goes to. His
    /// programs never turn that interrupt on. It is not connected here.
    /// </para>
    /// </remarks>
    public sealed class MoohCartridge : IExpansionCard, IMemoryIntercept
    {
        /// <summary>
        /// The address of the 65SPI ([fuzix] and [sdboot] kernel.def, SPIDATA).
        /// </summary>
        public const uint SpiBaseAddress = 0xFF6C;

        /// <summary>
        /// The name the SD card has in the storage of the machine.
        /// </summary>
        public const string SdControllerId = "mooh-sd0";

        /// <summary>
        /// The external clock of the 65SPI, in Hz.
        /// </summary>
        /// <remarks>
        /// [sdboot] spi.s says "external 45MHz clock". The NitrOS-9 driver for the board says 48 MHz
        /// (gitlab.com/tormod/level2mooh, llsd65spi.asm). With either one a byte is out long before the next
        /// instruction can touch the 65SPI.
        /// </remarks>
        public const double ExternalSpiClockHz = 45_000_000;

        // The name by which the machine hides the cartridge ROM when the SAM maps RAM there.
        private const string RomOverlayName = "CartROM";

        private const uint UpperHalf = 0x8000;
        private const int SdSelectLine = 0;

        private IExpansionHost? _host;

        /// <summary>
        /// Builds the cartridge.
        /// </summary>
        /// <param name="romImage">
        /// The EPROM in the socket: 8, 16, 32 or 64 KB.
        /// </param>
        /// <param name="cpuClockHz">
        /// The processor clock in Hz, which the 65SPI also runs on.
        /// </param>
        public MoohCartridge(byte[] romImage, double cpuClockHz)
        {
            Dat = new MoohDat();
            RomBank = new MoohRomBank(romImage);
            SdCard = new SdCard(unit: 0, name: "MOOH SD card");
            SpiBus bus = new SpiBus();
            bus.Attach(SdCard, SdSelectLine);
            Spi = new Spi65Controller(SpiBaseAddress, bus, cpuClockHz, ExternalSpiClockHz, "MOOH 65SPI");
        }

        /// <inheritdoc/>
        public string Name => "MOOH";

        /// <summary>
        /// Gets the RAM and its address translator.
        /// </summary>
        public MoohDat Dat { get; }

        /// <summary>
        /// Gets the ROM socket.
        /// </summary>
        public MoohRomBank RomBank { get; }

        /// <summary>
        /// Gets the SPI interface.
        /// </summary>
        public Spi65Controller Spi { get; }

        /// <summary>
        /// Gets the SD card.
        /// </summary>
        public SdCard SdCard { get; }

        /// <inheritdoc/>
        public void Install(IExpansionHost host)
        {
            ArgumentNullException.ThrowIfNull(host);
            if (_host != null) throw new InvalidOperationException("The MOOH is already in a cartridge port.");

            _host = host;
            host.Bus.InstallOverlay(MoohRomBank.WindowStart, MoohRomBank.WindowEnd, RomBank.Window, readOnly: true, RomOverlayName, enabled: true);
            host.Bus.AttachMemoryDevice(Dat);
            host.Bus.AttachMemoryDevice(RomBank);
            host.Bus.AttachMemoryDevice(Spi);
            host.Bus.RegisterDevice(Dat);
            host.Bus.RegisterDevice(RomBank);
            host.Bus.RegisterDevice(Spi);
            host.Bus.RegisterDevice(SdCard);

            // The machine keeps the first card it was given under this name. A cartridge that is fitted later has a
            // card of its own, which must reach the image too.
            MachineStorageManager? storage = host.StorageManager;
            if (!host.AddController(SdControllerId, SdCard) && storage != null)
            {
                SdCard.WireStorageCallbacks(SdControllerId, storage.ReadBlock, storage.WriteBlock, storage.IsMounted, storage.GetDeviceInfo);
            }
        }

        /// <inheritdoc/>
        public void Uninstall()
        {
            if (_host == null) return;

            _host.Bus.SetOverlayEnabled(RomOverlayName, false);
            _host.Bus.DetachDevice(Dat.Name);
            _host.Bus.DetachDevice(RomBank.Name);
            _host.Bus.DetachDevice(Spi.Name);

            // The SD card comes out with the cartridge: a file left open could not be used elsewhere.
            _host.StorageManager?.Unmount(SdControllerId, 0);
            _host = null;
        }

        /// <summary>
        /// A reset of the computer. The SD card has no reset line and the RAM keeps its contents.
        /// </summary>
        public void Reset()
        {
            Dat.Reset();
            RomBank.Reset();
            Spi.Reset();
        }

        /// <summary>
        /// The power goes off and on: the RAM is empty and the SD card starts again too.
        /// </summary>
        public void PowerOn()
        {
            Array.Clear(Dat.Ram);
            Reset();
            SdCard.Reset();
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            int place = Dat.Translate(address);
            if (place < 0)
            {
                value = 0;
                return false;
            }

            value = Dat.Ram[place];
            return true;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            int place = Dat.Translate(address);
            if (place < 0) return false;

            Dat.Ram[place] = value;
            return address >= UpperHalf;
        }
    }
}
