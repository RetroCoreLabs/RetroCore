//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.SCSI;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Devices.SCSI;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The NCR89C100 DMA2 of a Sun-4m desktop and the devices behind it: the ESP SCSI controller
    /// with its DMA port, the LANCE Ethernet with its E-cache channel, and the parallel port.
    /// </summary>
    /// <remarks>
    /// <para><b>One part, every machine</b></para>
    /// The SPARCstation LX and the SPARCstation 4 and 5 carry the same 89C100 in SBus slot 4, at
    /// the same offsets (<see cref="Sun4mDma2Addresses.SlotFour"/>); the SPARCstation 10 and 20
    /// have the same devices in SBus slot 15 (<see cref="Sun4mDma2Addresses.Ss10Ss20SlotF"/>).
    /// Each machine builds this part at its own addresses, connects it to its 89C105 interrupt controller
    /// (<see cref="Connect"/>) and to its own DVMA path (<see cref="ConnectDvma"/>), installs it
    /// with <see cref="Install"/> and schedules it with <see cref="Schedule"/>.
    /// <para><b>The LANCE goes through DMA2</b></para>
    /// The LANCE is an SBus master through DMA2 (NCR89C100 page 3-14): each bus hold it reports
    /// opens and closes an E-cache hold, and its half-word reads and writes go through the
    /// E-cache. The word is the 16 bits as they sit on DAL15:0, which on this big endian bus is
    /// the byte at the lower address in DAL15:8 (the byte order in the buffers is CSR3 BSWP). Its
    /// interrupt goes through DMA2 too: E_INT_PEND, gated by E_INT_EN (page 3-17), and e_reset
    /// holds it in reset (page 3-19).
    /// </remarks>
    public sealed class Sun4mDma2
    {
        private readonly SunESPBoard _esp;
        private readonly SunLance _lance;
        private readonly Dma2EthernetChannel _enet;
        private readonly Dma2ParallelPort _parallel;
        private readonly Dma2IdRegister? _id;
        private readonly Sun4mParallelPrinter _parallelPrinter;
        private readonly Sun4mDma2Addresses _addresses;
        private SlavioIntCtl? _intCtl;
        private Sun4mSbus? _sbus;

        /// <summary>
        /// The storage slot and controller id of the ESP.
        /// </summary>
        public const string ScsiControllerId = "scsi0";

        // SCSI targets 0 to 6; 7 is the ESP itself, the host adapter.
        private const int ScsiTargets = 7;

        // The SBus level the parallel port's sb_p_irq_ pulls.
        private const int ParallelSbusLevel = 2;

        /// <summary>
        /// The ESP's input clock on the SPARCstation LX: 40 MHz, the clock-frequency attribute
        /// (0x02625A00) of /iommu/sbus/espdma/esp in the LX's own PROM (lx.bin, read with
        /// .attributes on 2026-11-04).
        /// </summary>
        /// <remarks>
        /// The SunOS 4.1.4 esp driver sets the selection timeout from this attribute, so a chip
        /// counting at another clock makes every timeout of an empty target wrong by the ratio.
        /// </remarks>
        public const int LxEspClockHz = 40_000_000;

        /// <summary>
        /// Builds the 89C100 and the devices behind it.
        /// </summary>
        /// <param name="espClockHz">
        /// The ESP's input clock in Hz, which its timeouts count; the board's PROM gives it as the
        /// esp node's clock-frequency attribute.
        /// </param>
        public Sun4mDma2(int espClockHz)
            : this(espClockHz, Sun4mDma2Addresses.SlotFour)
        {
        }

        /// <summary>
        /// Builds the 89C100 and the devices behind it at a board's own addresses.
        /// </summary>
        /// <param name="espClockHz">
        /// The ESP's input clock in Hz, which its timeouts count; the board's PROM gives it as the
        /// esp node's clock-frequency attribute.
        /// </param>
        /// <param name="addresses">
        /// Where the board decodes the part (<see cref="Sun4mDma2Addresses.SlotFour"/> on the LX,
        /// SS4 and SS5, <see cref="Sun4mDma2Addresses.Ss10Ss20SlotF"/> on the SS10 and SS20).
        /// </param>
        public Sun4mDma2(int espClockHz, Sun4mDma2Addresses addresses)
        {
            _addresses = addresses;
            // The SCSI DMA is the NCR89C100 DMA2 core: D_DEV_ID 1010 and the DMA2 D_CSR.
            _esp = new SunESPBoard(addresses.Esp, 0x40, "esp", addresses.ScsiDma, espClockHz, SunESPBoard.DmaRevisionDma2);
            _lance = new SunLance(startAddress: addresses.Lance, length: 0x20, name: "lance");
            _enet = new Dma2EthernetChannel(addresses.EnetChannel);
            _parallel = new Dma2ParallelPort(addresses.ParallelPort);
            _id = addresses.Id is uint id ? new Dma2IdRegister(id) : null;
            _parallelPrinter = new Sun4mParallelPrinter(_parallel);

            _lance.OnInterrupt += _enet.SetEnetInterrupt;
            _enet.OnEnetResetChanged += OnEnetResetChanged;
            _lance.Chip.DmaHoldBegin = _enet.BeginEnetHold;
            _lance.Chip.DmaHoldEnd = _enet.EndEnetHold;
            _lance.Chip.DmaIn = _enet.EnetRead16;
            _lance.Chip.DmaOut = _enet.EnetWrite16;
            _enet.ReadyWithheld = _lance.Chip.ReadyTimedOut;
        }

        /// <summary>
        /// The ESP SCSI board: the NCR 53C90 and its DMA2 port.
        /// </summary>
        public SunESPBoard Esp => _esp;

        /// <summary>
        /// The LANCE Ethernet.
        /// </summary>
        public SunLance Lance => _lance;

        /// <summary>
        /// The DMA2 Ethernet channel.
        /// </summary>
        public Dma2EthernetChannel Enet => _enet;

        /// <summary>
        /// The DMA2 parallel port.
        /// </summary>
        public Dma2ParallelPort Parallel => _parallel;

        /// <summary>
        /// The Centronics printer on the parallel port.
        /// </summary>
        public Sun4mParallelPrinter ParallelPrinter => _parallelPrinter;

        /// <summary>
        /// Where this board decodes the part.
        /// </summary>
        public Sun4mDma2Addresses Addresses => _addresses;

        /// <summary>
        /// Wires the part's interrupts into the 89C105's interrupt controller.
        /// </summary>
        /// <param name="slavio">
        /// The machine's 89C105.
        /// </param>
        /// <param name="sbus">
        /// The machine's SBus, whose level 2 the parallel port pulls.
        /// </param>
        /// <remarks>
        /// The ESP to the SCSI source, the Ethernet channel to E (level 6), and the parallel
        /// port's open-drain sb_p_irq_ to SBus level 2 (NCR89C105 Figure 6-11), which the SBus
        /// cards can pull too; the 89C100 is in the board's slot 4.
        /// </remarks>
        public void Connect(Sun4mSlavio slavio, Sun4mSbus sbus)
        {
            _intCtl = slavio.IntCtl;
            _sbus = sbus;
            _esp.OnInterrupt += OnEspInterrupt;
            _enet.OnInterruptChanged += OnEnetInterrupt;
            _parallel.OnInterruptChanged += OnParallelInterrupt;
        }

        /// <summary>
        /// Connects the three SBus masters, the ESP's DMA port, the Ethernet E-cache and the
        /// parallel port's DMA, to the machine's DVMA path.
        /// </summary>
        /// <param name="espRead">
        /// A DVMA byte read for the ESP.
        /// </param>
        /// <param name="espWrite">
        /// A DVMA byte write for the ESP.
        /// </param>
        /// <param name="enetRead">
        /// A DVMA byte read for the Ethernet channel.
        /// </param>
        /// <param name="enetWrite">
        /// A DVMA byte write for the Ethernet channel.
        /// </param>
        /// <param name="parallelRead">
        /// A DVMA byte read for the parallel port (its DMA only reads: transfers to memory are
        /// not modelled, Dma2ParallelPort).
        /// </param>
        public void ConnectDvma(SunESPBoardDmaRead espRead, SunESPBoardDmaWrite espWrite,
                                Dma2EthernetChannel.DvmaByteReader enetRead, Dma2EthernetChannel.DvmaByteWriter enetWrite,
                                Dma2EthernetChannel.DvmaByteReader parallelRead)
        {
            _parallel.DvmaRead = parallelRead;
            _esp.DmaRead = espRead;
            _esp.DmaWrite = espWrite;
            _enet.DvmaRead = enetRead;
            _enet.DvmaWrite = enetWrite;
        }

        /// <summary>
        /// Puts the part's registers on the CPU's physical space, and the ESP on the flat physical
        /// surface when the machine has one for DMA.
        /// </summary>
        /// <param name="space0">
        /// Physical space 0, the CPU's view after translation.
        /// </param>
        /// <param name="flat">
        /// The flat physical surface, or null to leave it out.
        /// </param>
        public void Install(SpaceMemoryBuilder space0, MemoryBuilder? flat)
        {
            if (flat != null)
            {
                flat
                    .Chip(_esp, "ESP SCSI")
                    .Memory()
                    .Device(_esp.DmaRegisters, "DMA2 ESP port");
            }

            space0
                .Chip(_esp, "ESP SCSI")
                .Device(_esp.DmaRegisters, "DMA2 ESP port")
                .Chip(_enet, "DMA2 Ethernet channel")
                // The CPU reaches the LANCE through DMA2, which drains or invalidates its E-cache
                // on those accesses (NCR89C100 pages 3-14, 3-15).
                .Device(_enet.WrapEnetRegisters(_lance), "LANCE Ethernet (through DMA2)")
                .Chip(_parallel, "DMA2 parallel port");
            if (_id != null)
            {
                space0.Device(_id, "DMA2 ID");
            }
        }

        /// <summary>
        /// Registers the LANCE for chip.list: it is mapped through the DMA2 view, not by itself.
        /// </summary>
        /// <param name="bus">
        /// The built bus.
        /// </param>
        public void RegisterForDiscovery(SystemBus.SystemBus bus)
        {
            bus.RegisterDevice(_lance);
        }

        /// <summary>
        /// Registers the part's clocked devices with the machine's device scheduler.
        /// </summary>
        /// <param name="machine">
        /// The machine, with its device scheduler enabled.
        /// </param>
        /// <param name="sbusClockHz">
        /// The board's SBus clock, which the parallel port's transfer timing counts (NCR89C100
        /// page 3-44: DSS and DSW are in SBus clocks).
        /// </param>
        /// <remarks>
        /// The ESP board at the input clock it was built with; the Sun LANCE wrapper declares no
        /// clock, so it ticks at the clock the Am7990 inside it declares; the parallel port at the
        /// SBus clock.
        /// </remarks>
        public void Schedule(MachineBase machine, double sbusClockHz)
        {
            machine.RegisterDeviceByFrequency(_parallel, sbusClockHz, "DMA2 parallel port");
            machine.RegisterDeviceByFrequency(_esp, _esp.ClockHz, "ESP SCSI board");
            machine.RegisterDeviceByFrequency(_lance, ((IChip)_lance.Chip).GetChipMetadata()!.Frequency, "LANCE Ethernet");
        }

        /// <summary>
        /// Makes the ESP the machine's SCSI controller and registers the shared SCSI storage slot:
        /// one unit per ESP target, each a disk or CD-ROM of a chosen drive model.
        /// </summary>
        /// <param name="machine">
        /// The machine whose storage manager mounts the media.
        /// </param>
        /// <param name="machineName">
        /// The machine's name, for the slot's labels.
        /// </param>
        /// <param name="description">
        /// The slot description shown to the user.
        /// </param>
        /// <remarks>
        /// The shared <see cref="ScsiStorageSlot"/> (Devices.SCSI) owns the per-target device type
        /// and drive model, creates the SCSI device from the preset the model names, and mounts
        /// media through the storage manager. Unmount leaves the device on the bus: a real drive
        /// with no medium still answers selection.
        /// </remarks>
        public void RegisterScsiStorageSlot(MachineBase machine, string machineName, string description)
        {
            _esp.ControllerId = ScsiControllerId;
            machine.AddController(ScsiControllerId, _esp);
            ScsiStorageSlot slot = new ScsiStorageSlot(
                _esp,
                ScsiControllerId,
                ScsiTargets,
                -1,
                machineName,
                machine.StorageManager.Mount,
                machine.StorageManager.MountFromData,
                machine.StorageManager.Unmount,
                defaultDiskModel: "Sun3Disk",
                defaultTapeModel: null,
                defaultCdromModel: "GenericCDROM",
                adjust: AdjustScsiPreset);
            machine.Storage.RegisterSlot(
                slot.Descriptor(ScsiControllerId, description),
                mountHandler: slot.MountStream,
                unmountHandler: slot.Unmount,
                isMountedHandler: slot.IsMounted,
                mountTypedFileHandler: slot.MountFile,
                suggestDeviceTypeHandler: slot.SuggestDeviceType,
                describeUnitHandler: slot.Describe);
        }

        /// <summary>
        /// Power-on reset of the ESP, the LANCE, the Ethernet channel and the parallel port.
        /// </summary>
        public void Reset()
        {
            _esp.Reset();
            _lance.Reset();
            _enet.Reset();
            _parallel.Reset();
            _parallelPrinter.Reset();
        }

        /// <summary>
        /// Tunes a preset before the target is created from it: every target's capacity follows
        /// its image, and a CD-ROM reads 512-byte blocks.
        /// </summary>
        /// <param name="deviceType">
        /// The device type the preset is for.
        /// </param>
        /// <param name="config">
        /// The preset, changed in place.
        /// </param>
        private static void AdjustScsiPreset(string deviceType, SCSIDeviceConfig config)
        {
            // READ CAPACITY reports the real image size; a CD has no geometry to take it from.
            config.CapacityFromImage = true;
            if (deviceType == ScsiStorageSlot.CdromType)
            {
                // A drive strapped for 512-byte blocks at power-on, as the CD-ROM drives
                // Sun shipped were: the Toshiba XM-3301/3401 FAQ ("Using a Toshiba 3401
                // CD-ROM Drive on a SPARCstation") says Sun uses 512-byte blocks, that the
                // SunOS sr driver does not handle 2048-byte sectors, and that drives shipped
                // to Sun carry the Sun jumper-pad setting. The SunOS CD's own label also
                // counts 512-byte blocks ("cyl 2048 alt 0 hd 1 sec 640").
                config.SectorBytes = 512;
            }
        }

        private void OnEnetResetChanged(bool asserted)
        {
            // e_reset holds the LANCE in reset (page 3-19). While it is held DMA2 passes no CPU
            // data to the LANCE, so the reset state stays until it is released.
            if (asserted)
            {
                _lance.Reset();
            }
        }

        private void OnEspInterrupt(bool asserted) => _intCtl!.SetIrq(Sun4mSlavio.IrqScsi, asserted);

        private void OnEnetInterrupt(bool asserted) => _intCtl!.SetIrq(Sun4mSlavio.IrqEthernet, asserted);

        private void OnParallelInterrupt(bool asserted) => _sbus!.SetLevel(Sun4mSbus.OnBoardSlot, ParallelSbusLevel, asserted);
    }
}
