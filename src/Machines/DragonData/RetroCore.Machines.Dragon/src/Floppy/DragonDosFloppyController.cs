//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using RetroCore.Common;

namespace RetroCore.Machines.Dragon.Floppy
{
    /// <summary>
    /// Raised when the DragonDOS NMI-enabled /INTRQ line transitions; cartridge wires it to CPU NMI.
    /// </summary>
    /// <param name="asserted">
    /// <c>true</c> when the line is active.
    /// </param>
    public delegate void DragonDosNmiHandler(bool asserted);

    /// <summary>
    /// Raised when the DragonDOS /DRQ line transitions; cartridge wires it to CPU FIRQ.
    /// </summary>
    /// <param name="asserted">
    /// <c>true</c> when the line is active.
    /// </param>
    public delegate void DragonDosFirqHandler(bool asserted);

    /// <summary>
    /// Memory-mapped DragonDOS floppy controller (WD2797 + 4 drives + hardware control register).
    /// </summary>
    /// <remarks>
    /// Register layout:
    /// - $FF40 — WD2797 command/status register
    /// - $FF41 — WD2797 track register
    /// - $FF42 — WD2797 sector register
    /// - $FF43 — WD2797 data register
    /// - $FF48 — DragonDOS hardware control register (drive select, motor, density, precomp, NMI enable)
    ///
    /// References:
    /// - DragonDOS 1.0 disassembly: http://www.dragondata.co.uk/tech/Code/DragonDOS/ddos12.asm.txt
    /// - Disk format reference: https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation
    /// - Prime6809 DragonDOS source: https://github.com/prime6809/DragonDOS
    /// </remarks>
    [Chip(2_000_000,
        Name = "DragonDOS controller",
        Description = "DragonDOS cartridge: WD2797 floppy chip and a control register for drive, motor and density",
        Manufacturer = "Dragon Data",
        PartNumber = "DragonDOS")]
    [ChipRegisterMap(typeof(DragonDosRegister))]
    public sealed class DragonDosFloppyController : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Maximum drives multiplexed via the drive-select bits of the hardware control register.
        /// </summary>
        public const byte MaxDrives = 4;

        private readonly WD17XXFDC[] _drives;
        private WD17XXFDC _currentDrive;
        private byte _controlRegister;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        // Current /INTRQ and /DRQ line levels from the selected WD2797. The lines
        // are routed to the CPU the instant the chip changes them (real hardware is
        // not polled), so we only keep the levels to re-evaluate the NMI gate when
        // the control register's NMI-enable bit changes.
        private bool _intrqLine;
        private bool _drqLine;

        // Hardware-control-register shadow (from legacy State).
        private byte _oldConfig;
        private int _driveSelect;
        private bool _motorEnable;
        private bool _precompEnable;
        private bool _density;
        private bool _nmiEnable;

        /// <summary>
        /// Fires on NMI-gated /INTRQ transitions; cartridge routes to <see cref="Base.Expansion.IExpansionHost.RaiseNMI"/>.
        /// </summary>
        public event DragonDosNmiHandler? OnNmi;

        /// <summary>
        /// Fires on /DRQ transitions; cartridge routes to <see cref="Base.Expansion.IExpansionHost.RaiseFIRQ"/>.
        /// </summary>
        public event DragonDosFirqHandler? OnFirq;

        /// <summary>
        /// The underlying FDC for a given drive — used by the cartridge for insert/eject on behalf of the storage slot handlers.
        /// </summary>
        /// <param name="drive">
        /// Drive number 0..<see cref="MaxDrives"/>-1.
        /// </param>
        /// <returns>
        /// The WD17XX instance, or <c>null</c> when out of range.
        /// </returns>
        public WD17XXFDC? GetDrive(byte drive)
        {
            if (drive >= MaxDrives) return null;
            return _drives[drive];
        }

        /// <summary>
        /// True when the hardware control register's NMI-enable bit (bit 5) is set.
        /// </summary>
        public bool NmiEnabled => _nmiEnable;

        /// <summary>
        /// True when the motor-enable bit (bit 2) is set.
        /// </summary>
        public bool MotorEnabled => _motorEnable;

        /// <summary>
        /// Currently-selected drive index (0..3, from hardware control register bits 0-1).
        /// </summary>
        public int SelectedDrive => _driveSelect;

        /// <summary>
        /// Timing fidelity applied to every WD2797 drive. Defaults to
        /// <see cref="FdcTimingMode.Accurate"/> (datasheet-timed /INTRQ — needs the
        /// controller ticked by the scheduler). Set to <see cref="FdcTimingMode.Instant"/>
        /// for zero-latency full-speed operation (e.g. headless tests).
        /// </summary>
        public FdcTimingMode TimingMode
        {
            get => _drives[0].TimingMode;
            set
            {
                for (byte i = 0; i < MaxDrives; i++)
                    _drives[i].TimingMode = value;
            }
        }

        /// <summary>
        /// Construct the controller. DragonDOS maps at $FF40 with length 9 (registers 0-3 plus the hardware-control register at offset 8).
        /// </summary>
        /// <param name="startAddress">
        /// Base address — typically <c>0xFF40</c>.
        /// </param>
        /// <param name="length">
        /// Byte length of the window — typically 9.
        /// </param>
        /// <param name="name">
        /// Diagnostic name.
        /// </param>
        public DragonDosFloppyController(uint startAddress = 0xFF40, uint length = 9, string name = "DragonDOS-FDC")
        {
            Name = name;
            _startAddress = startAddress;
            _endAddress = startAddress + length - 1;

            _drives = new WD17XXFDC[MaxDrives];
            for (byte i = 0; i < MaxDrives; i++)
            {
                _drives[i] = new WD17XXFDC(name: "WD2797-" + i.ToString(),
                    chip: RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType.WD2797);
                _drives[i].Reset();
                _drives[i].OnIrqtRequest += Drive_OnIrqtRequest;
                _drives[i].SetReady(true); // The DragonDOS cartridge ties the READY pin to HIGH
                // DragonDOS drives its disk operations off the WD2797 timed /INTRQ
                // (command-complete → NMI), so model the real seek/settle latency.
                // Requires the controller to be ticked by the machine scheduler.
                _drives[i].TimingMode = FdcTimingMode.Accurate;
            }

            _currentDrive = _drives[0];
            Reset();
        }

        // ── IMemoryDevice ───────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            ushort offset = (ushort)(address - _startAddress);
            if (_currentDrive is null) return 0xFF;

            if (offset <= 3)
                return _currentDrive.ReadPort(offset);

            if (offset == 0x08)
                return _controlRegister;

            Logger.Log($"DragonDOS: unknown read {address:X4}/{offset}", Logger.LogLevel.Device);
            return 0xFF;
        }

        /// <summary>
        /// Reads one register for a debugger, without what a read does to the WD2797: the status
        /// register's read takes the interrupt line down and the data register's read takes the byte.
        /// </summary>
        /// <param name="address">
        /// The bus address, $FF40 to $FF48.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public byte PeekByte(uint address)
        {
            ushort offset = (ushort)(address - _startAddress);
            if (_currentDrive is null) return 0xFF;
            if (offset <= 3) return _currentDrive.PeekPort(offset);
            return offset == 0x08 ? _controlRegister : (byte)0xFF;
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            ushort offset = (ushort)(address - _startAddress);
            if (_currentDrive is null) return;

            if (offset <= 3)
            {
                _currentDrive.WritePort(offset, value);
                return;
            }

            if (offset == 0x08)
            {
                WriteHardwareControl(value);
                return;
            }

            Logger.Log($"DragonDOS: unknown write {address:X4}/{offset} 0x{value:X2}", Logger.LogLevel.Device);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (byte i = 0; i < MaxDrives; i++)
                _drives[i].Reset();
            _oldConfig = 0x00;
            WriteHardwareControl(0x00);
        }

        /// <summary>
        /// Advance the currently-selected drive by one scheduler tick (no emulated
        /// time). Kept for the legacy parameterless tick path; the machine drives
        /// the WD2797 through <see cref="Clock"/> so its Accurate /INTRQ timing
        /// actually advances.
        /// </summary>
        public override void Tick()
        {
            _currentDrive?.Tick();
        }

        /// <summary>
        /// Scheduler tick carrying emulated time. Forwards to the selected WD2797 so
        /// its deferred /INTRQ (Accurate timing) fires at the right emulated time;
        /// when it does, the chip raises <see cref="WD17XXFDC.OnIrqtRequest"/>, which
        /// <see cref="Drive_OnIrqtRequest"/> routes straight to NMI/FIRQ.
        /// </summary>
        /// <param name="tick">Per-tick payload (emulated nanoseconds + CPU-tick counter).</param>
        public override void Clock(in SchedulerTick tick)
        {
            _currentDrive?.Clock(tick);
        }

        // ── Internals ───────────────────────────────────────────────────────

        /// <summary>
        /// The WD2797 changed a line. DragonDOS wires /INTRQ to the CPU NMI (gated by
        /// the control-register NMI-enable bit) and /DRQ to FIRQ. We route the edge
        /// to the CPU immediately — the line follows the chip with no polling delay,
        /// exactly like the real cartridge logic.
        /// </summary>
        /// <param name="it">Which line changed.</param>
        /// <param name="value">New line level (true = asserted).</param>
        private void Drive_OnIrqtRequest(InterruptType it, bool value)
        {
            switch (it)
            {
                case InterruptType.Interrupt:
                    _intrqLine = value;
                    // /INTRQ → NMI, but only when the cartridge's NMI-enable bit is set.
                    OnNmi?.Invoke(value && _nmiEnable);
                    break;
                case InterruptType.DataRequest:
                    _drqLine = value;
                    // /DRQ → FIRQ (ungated on DragonDOS).
                    OnFirq?.Invoke(value);
                    break;
            }
        }

        private void WriteHardwareControl(byte controlByte)
        {
            _controlRegister = controlByte;

            if (controlByte != _oldConfig)
                Logger.Log($"DragonDOS: Write $FF48 → ${controlByte:X2} (DS={controlByte & 0x03} MOTOR={((controlByte & 0x04) != 0 ? "ON" : "OFF")} DENSITY={((controlByte & 0x08) != 0 ? "SD" : "DD")} NMI={((controlByte & 0x20) != 0 ? "ON" : "OFF")})", Logger.LogLevel.Device);
            _oldConfig = controlByte;

            _driveSelect = controlByte & 0x03;
            if (_driveSelect < MaxDrives)
            {
                _currentDrive = _drives[_driveSelect];
            }
            else
            {
                _driveSelect = 0;
                _currentDrive = _drives[0];
            }

            _motorEnable = (controlByte & 0x04) != 0;
            _density = (controlByte & 0x08) != 0;
            _precompEnable = (controlByte & 0x10) != 0;

            bool nmiEnabledNow = (controlByte & 0x20) != 0;
            bool nmiEnableChanged = nmiEnabledNow != _nmiEnable;
            _nmiEnable = nmiEnabledNow;

            // DragonDOS arms the NMI by setting bit 5 AFTER issuing the command. If
            // the WD2797 has already finished (e.g. a fast Force-Interrupt) its
            // /INTRQ is latched high, so enabling NMI here must deliver it now.
            // Likewise clearing the bit releases NMI.
            if (nmiEnableChanged)
                OnNmi?.Invoke(_nmiEnable && _intrqLine);
        }
    }
}
