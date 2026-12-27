//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.IEC;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// Commodore LCD IEC serial-bus integration: the wired-OR bus + host controller bridged to
    /// VIA0 ($F800) Port B, over a shared <see cref="IecDriveBay"/> that owns the drives (8-11),
    /// printers (4-7) and the device-slot manager.
    /// </summary>
    /// <remarks>
    /// <para><b>VIA0 Port B ↔ IEC wiring</b> (verified against MAME <c>clcd.cpp</c>
    /// <c>via0_pb_w</c>/<c>via0_pb_r</c> and the mnaberez CLCD KERNAL disassembly):</para>
    /// Port B bit map:
    ///  - PB3 = ATN out, PB4 = CLK out, PB5 = DATA out (a written 1 pulls the line LOW via the
    ///    7406 inverters — the same "written 1 = asserted" convention as the C64's CIA2).
    ///  - PB6 = CLK in, PB7 = DATA in on DEDICATED input pins (NOT shared open-drain pins): a line
    ///    pulled LOW reads back as 1 here, INVERTED relative to the C64 (the CLCD KERNAL corrects
    ///    it with an <c>eor #$C0</c> in software — that is guest code, not modelled here).
    ///  - ATN is output-only; SRQ / burst / RESET are not wired.
    /// The CLCD KERNAL bit-bangs the standard Butterfield handshake on these pins exactly like the
    /// C64 KERNAL does on CIA2, so the shared <see cref="IecSerialDevice"/> drive FSM interoperates
    /// with no CLCD-specific trap — the authentic bit-level serial bus IS the load path here. Only
    /// the VIA0 bridge below is machine-specific; the drives / printers / slots live in the bay.
    /// </remarks>
    public sealed partial class CommodoreLcdMachine
    {
        // Device numbers 8..11 (unit 0 = device 8) and the IStorageMountable slot id.
        private const int FirstDriveDevice = 8;
        private const int DriveCount = 4;
        private const string DriveSlotId = "drive";

        // VIA0 Port B IEC line masks (see the class remarks for the full map).
        private const byte PbAtnOut = 0x08;   // PB3
        private const byte PbClkOut = 0x10;   // PB4
        private const byte PbDataOut = 0x20;  // PB5
        private const byte PbClkIn = 0x40;    // PB6
        private const byte PbDataIn = 0x80;   // PB7

        // The authentic IEC serial bus: VIA0 Port B drives the controller side (ATN/CLK/DATA out on
        // PB3-5), and the wired-OR CLK/DATA are reflected back onto PB6/7. The drives, printers and
        // device-slot map live in the shared bay.
        private IECBus _iecBus = null!;
        private IecController _iecController = null!;
        private IecDriveBay _bay = null!;

        /// <summary>The IEC serial bus VIA0 drives (diagnostic / test access).</summary>
        public IECBus IecBus => _iecBus;

        /// <summary>The first drive (device 8), for diagnostics / directory building.</summary>
        public IECDiskDrive Drive => _bay.Drives[0];

        /// <summary>The number of IEC disk drives the machine exposes (devices 8..11).</summary>
        public int DriveUnitCount => DriveCount;

        /// <summary>The IEC device number for a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index.</param>
        /// <returns>The device number, or -1 for an invalid unit.</returns>
        public int DeviceNumberForUnit(int unit) => _bay.DeviceNumberForUnit(unit);

        // ── Construction-time wiring (called from the main constructor) ──

        /// <summary>
        /// Create the IEC bus + controller + shared drive bay and bridge them to VIA0 Port B.
        /// Called once from the constructor.
        /// </summary>
        private void InitializeIec()
        {
            _iecBus = new IECBus();
            DebugBuses.Register("IEC", BusKind.Iec, _iecBus);   // discoverable by the bus-debug UI / tests
            _iecController = new IecController();
            _iecBus.AddDevice(_iecController);

            // VIA0 Port B writes drive the IEC controller lines. This ADDS a second handler alongside
            // the RTC CS2 one already wired in the constructor — the event is multicast, so both fire
            // and the CS2 / SL / power bits are left byte-for-byte unchanged.
            _via0.OnPortBOutput += (data, mask) => DriveIecFromPortB(data);

            // Reflect the wired-OR CLK/DATA back onto VIA0 PB6/PB7 on every bus edge.
            _iecBus.OnBusChanged += _ => UpdateIecInputPins();

            // The shared bay: four HLE 1541s + printers + device-slot manager. The CLCD runs standard
            // (non-burst) serial, so the burst-only lle1571 kind is excluded and there are no special
            // wiring hooks.
            _bay = new IecDriveBay(
                _iecBus, FirstDriveDevice, DriveCount, DriveSlotId,
                "Commodore disk drives (devices 8-11)", new[] { ".d64", ".d71", ".d81" },
                ClcdIecKinds, OnIecChanged, () => PrintersChanged?.Invoke());
            // The drives answer storage through MachineBase like every other machine's slots: one
            // registration of the bay into the shared registry, no private IStorageMountable copy.
            Storage.RegisterSlots(_bay);

            UpdateIecInputPins();
        }

        // Drive ATN/CLK/DATA from VIA0 Port B bits 3/4/5 in one combined bus update. Polarity: a
        // written 1 pulls the line low (asserted) — the CLCD's 7406 inverters, same convention as the
        // C64. All three change together on a single ORB write, so the drives never see a fake
        // intermediate state (ATN before CLK).
        private void DriveIecFromPortB(byte portB)
        {
            _iecController.SetLines(
                atn: (portB & PbAtnOut) != 0,
                clk: (portB & PbClkOut) != 0,
                data: (portB & PbDataOut) != 0);
        }

        // Reflect the wired-OR bus CLK/DATA onto VIA0 Port B input pins PB6/PB7. On the CLCD a line
        // pulled LOW (asserted) reads back as 1 (inverted vs the C64; the KERNAL undoes that with its
        // own eor #$C0). PB6/PB7 are dedicated inputs (DDRB bit6/7 = 0), so SetPortBInput's value shows
        // through on exactly those bits; the output bits PB0-5 read from ORB regardless, so overwriting
        // the whole input byte here is safe (nothing else on VIA0 uses the parallel Port B input).
        private void UpdateIecInputPins()
        {
            byte pbIn = 0;
            if (_iecController.ClockIn)
            {
                pbIn |= PbClkIn;    // CLK asserted (low) → PB6 reads 1
            }
            if (_iecController.DataIn)
            {
                pbIn |= PbDataIn;   // DATA asserted (low) → PB7 reads 1
            }
            _via0.SetPortBInput(pbIn);
        }

        /// <summary>
        /// The IEC kinds the CLCD offers — HLE drives + MPS printers, but NOT the real-ROM drives
        /// (lle1541, lle1571): this machine has no code that mounts a disk into a real-ROM drive.
        /// </summary>
        private static IReadOnlyList<IecDeviceKindInfo> ClcdIecKinds()
        {
            IReadOnlyList<IecDeviceKindInfo> all = IecDeviceFactory.Catalogue;
            List<IecDeviceKindInfo> kinds = new List<IecDeviceKindInfo>(all.Count);
            for (int i = 0; i < all.Count; i++)
            {
                if (!IecDeviceFactory.IsRealRomDrive(all[i].KindId))
                {
                    kinds.Add(all[i]);
                }
            }
            return kinds;
        }

        // ── Disk mounting ──

        /// <summary>Mounts a disk image or a host folder into the first drive (unit 0, device 8).</summary>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the path could not be read.</returns>
        public bool MountDrive(string path) => _bay.MountDrive(0, path);

        /// <summary>Mounts a disk image or a host folder into a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="path">Folder or disk-image path.</param>
        /// <returns><c>true</c> when mounted; <c>false</c> when the unit is invalid or the path could not be read.</returns>
        public bool MountDrive(int unit, string path) => _bay.MountDrive(unit, path);

        /// <summary>Mounts a pre-built disk image into a drive unit (unit 0 → device 8).</summary>
        /// <param name="unit">Drive unit index (0..<see cref="DriveUnitCount"/>-1).</param>
        /// <param name="image">The image to serve, or <c>null</c> to unmount.</param>
        /// <param name="name">Display name for the mounted image.</param>
        public void MountDrive(int unit, IDiskImage? image, string name = "image") => _bay.MountDrive(unit, image, name);

        // ── IStorageMountable (forwarded to the shared bay) ──

        // The drive slot itself (list, mount, eject, mount info) is the bay's, registered into
        // MachineBase.Storage where the bay is built, so every caller sees it whatever type it
        // holds this machine as.

        // ── IEC device slots (IIecBusMachine, forwarded to the bay) ──

        /// <summary>Notify hosts and mark the persisted IEC map dirty after an attach/detach.</summary>
        private void OnIecChanged()
        {
            RaiseStorageChanged();
            MarkPersistentStateDirty();
        }

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceKindInfo> IIecBusMachine.AvailableIecKinds => _bay.AvailableIecKinds;

        /// <inheritdoc/>
        IReadOnlyList<IecDeviceSlotInfo> IIecBusMachine.IecDevices => _bay.IecDevices;

        /// <inheritdoc/>
        bool IIecBusMachine.AttachIecDevice(int deviceNumber, string kindId) => _bay.AttachIecDevice(deviceNumber, kindId);

        /// <inheritdoc/>
        bool IIecBusMachine.DetachIecDevice(int deviceNumber) => _bay.DetachIecDevice(deviceNumber);

        // ── IIecTransportMachine ──
        // The CLCD has no KERNAL LOAD trap: the authentic bit-banged serial bus is the only (and
        // verified) load path, so the mode is fixed at bit-level and setting it is a no-op.

        /// <inheritdoc/>
        IecTransportMode IIecTransportMachine.IecTransportMode
        {
            get => IecTransportMode.BitLevel;
            set { /* no fast trap on the CLCD — always bit-level */ }
        }

        /// <inheritdoc/>
        bool IIecTransportMachine.SupportsFastKernalTrap => false;

        /// <inheritdoc/>
        protected override void WritePersistentState(IMachineStateWriter writer) => _bay.WriteState(writer);

        /// <inheritdoc/>
        protected override void ReadPersistentState(IMachineStateReader reader) => _bay.ReadState(reader);

        // ── IPrinterMachine (captured IEC printer output) ──

        /// <inheritdoc/>
        public event PrinterListChangedHandler? PrintersChanged;

        /// <inheritdoc/>
        IReadOnlyList<IPrinterDevice> IPrinterMachine.Printers => _bay.Printers;

        /// <inheritdoc/>
        IReadOnlyList<PortPrinter> IPrinterPortMachine.PrinterPorts => _bay.PrinterPorts;
    }
}
