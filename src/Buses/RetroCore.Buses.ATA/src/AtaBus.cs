//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// Raised when the channel's <c>/INTRQ</c> line changes level. A host
    /// adapter wires this to its machine's interrupt input.
    /// </summary>
    /// <param name="asserted"><c>true</c> when the interrupt is now asserted.</param>
    public delegate void AtaInterruptHandler(bool asserted);

    /// <summary>
    /// Raised on every task-file register / data-port access on the channel — the
    /// low-level, lossless bus-debug hook (the counterpart of the IEC/SCSI
    /// <c>OnBusActivity</c> events). Null until a debugger/sniffer subscribes, so it
    /// costs nothing on the hot path.
    /// </summary>
    /// <param name="register">The task-file register accessed (<see cref="AtaRegister.Data"/> for the 16-bit data port).</param>
    /// <param name="value">The byte (registers) or 16-bit word (data port) read or written.</param>
    /// <param name="isWrite"><c>true</c> for a write, <c>false</c> for a read.</param>
    public delegate void AtaBusActivity(AtaRegister register, ushort value, bool isWrite);

    /// <summary>
    /// A passive ATA-channel monitor — a high-level sniffer that reconstructs commands,
    /// phases and data from the low-level register/data traffic without ever driving the
    /// bus. Attach via <see cref="AtaBus.AttachMonitor"/>.
    /// </summary>
    public interface IAtaBusMonitor
    {
        /// <summary>Called on every register / data-port access on the channel.</summary>
        /// <param name="register">The register accessed (<see cref="AtaRegister.Data"/> = data port).</param>
        /// <param name="value">Byte (registers) or word (data port) value.</param>
        /// <param name="isWrite"><c>true</c> for a write.</param>
        void OnBusEvent(AtaRegister register, ushort value, bool isWrite);
    }

    /// <summary>
    /// One ATA (IDE) channel — a master and a slave device sharing an 8-register
    /// task file, a 16-bit PIO data port, and a single <c>/INTRQ</c> line. This is
    /// transport-neutral: a host machine maps the registers into its address space
    /// with its own adapter (the CoCo / Dragon adapters add the 8↔16-bit data
    /// latch); this class only models the protocol.
    /// </summary>
    /// <remarks>
    /// Register writes other than Command are latched into <b>both</b> devices (the
    /// real task file is shared on the cable); the Command write and the data port
    /// are routed only to the selected device — the one whose id matches the DEV
    /// bit (bit 4) of the Device/Head register.
    /// </remarks>
    public sealed class AtaBus : IWakeableDevice, IBusTraceProvider
    {
        private readonly AtaBusDevice?[] _devices = new AtaBusDevice[2];
        private AtaBusActivitySource? _trace;   // the channel's one trace; built on first ask, joins OnBusActivity only while used
        private byte _driveHead;
        private bool _interrupt;
        private DeviceWake? _wake;

        /// <summary>
        /// The rate a machine clocks the channel at (<see cref="Clock"/>): 100 000 Hz, one
        /// clock every 10 microseconds.
        /// </summary>
        /// <remarks>
        /// The channel has no clock of its own on the cable; this is the step in which this
        /// model lets a drive's busy time pass (<see cref="AtaDevice.CommandBusyClocks"/>). A
        /// machine registers the channel with its scheduler at this rate, or a command it
        /// writes is never carried out.
        /// </remarks>
        public const double ClockHz = 100_000.0;

        /// <summary>Raised when the channel <c>/INTRQ</c> line transitions.</summary>
        public event AtaInterruptHandler? OnInterruptChange;

        /// <summary>Low-level bus-debug hook — raised on every register / data-port access.</summary>
        public event AtaBusActivity? OnBusActivity;

        private IAtaBusMonitor? _monitor;

        /// <summary>
        /// Attach a passive high-level monitor (sniffer). One monitor at a time; pass
        /// <c>null</c> to detach. The monitor receives the same access stream as
        /// <see cref="OnBusActivity"/> but reconstructs ATA semantics on top of it.
        /// </summary>
        /// <param name="monitor">The monitor to attach, or <c>null</c> to detach.</param>
        public void AttachMonitor(IAtaBusMonitor? monitor) => _monitor = monitor;

        // Fan the access out to the low-level event + the attached sniffer. Null-guarded
        // → zero cost when nothing is attached.
        private void RaiseActivity(AtaRegister register, ushort value, bool isWrite)
        {
            OnBusActivity?.Invoke(register, value, isWrite);
            _monitor?.OnBusEvent(register, value, isWrite);
        }

        /// <summary>
        /// Gets the channel's one trace for the bus.* commands, the MCP tools and the bus activity
        /// window, building it on the first call. It joins <see cref="OnBusActivity"/> only while
        /// it records or a window watches, so it costs nothing otherwise.
        /// </summary>
        /// <param name="name">The channel's registered name, e.g. "IDE" or "IDE2".</param>
        /// <param name="clock">What stamps each record; null stamps 0.</param>
        /// <returns>The trace.</returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            if (_trace == null)
            {
                _trace = new AtaBusActivitySource(name, this) { Clock = clock };
            }
            return _trace;
        }

        /// <summary>Current <c>/INTRQ</c> line level (<c>true</c> = asserted).</summary>
        public bool Interrupt => _interrupt;

        /// <summary>
        /// The drive the Device/Head register selects now: 0 (master) or 1 (slave), whether or not
        /// a drive is fitted there. The bus trace names each record's drive by it.
        /// </summary>
        public int SelectedDriveNumber => (_driveHead >> 4) & 1;

        /// <summary>The currently selected device (master or slave), or <c>null</c> if that slot is empty.</summary>
        public AtaBusDevice? SelectedDevice => _devices[(_driveHead >> 4) & 1];

        /// <summary>
        /// Attach a device to a channel slot.
        /// </summary>
        /// <param name="device">The drive to attach.</param>
        /// <param name="deviceId">Slot: 0 (master) or 1 (slave).</param>
        public void AttachDevice(AtaBusDevice device, int deviceId)
        {
            _wake?.Invoke();
            _devices[deviceId & 1] = device;
        }

        /// <summary>
        /// Detach whatever device occupies a channel slot, leaving it empty (an
        /// empty slot answers reads with <c>0xFF</c>). Used when a hard-disk image
        /// is ejected/re-mounted at runtime so a stale drive is not left wired to
        /// the channel.
        /// </summary>
        /// <param name="deviceId">Slot: 0 (master) or 1 (slave).</param>
        public void DetachDevice(int deviceId)
        {
            _wake?.Invoke();
            _devices[deviceId & 1] = null;
        }

        /// <summary>Whether a drive is attached to the given channel slot (0 = master, 1 = slave).</summary>
        /// <param name="deviceId">Slot: 0 (master) or 1 (slave).</param>
        /// <returns><c>true</c> when a device occupies that slot.</returns>
        public bool HasDevice(int deviceId)
        {
            return _devices[deviceId & 1] != null;
        }

        /// <summary>Reset the channel and every attached device, and release the interrupt line.</summary>
        public void Reset()
        {
            _wake?.Invoke();
            _driveHead = 0;
            _deviceControl = 0;
            _devices[0]?.Reset();
            _devices[1]?.Reset();
            UpdateInterrupt();
        }

        // ── Task-file access (the host adapter maps addresses to these) ──────

        /// <summary>
        /// Read a task-file register from the selected device. Reading the Status
        /// register acknowledges the interrupt.
        /// </summary>
        /// <param name="register">The register to read.</param>
        /// <returns>The register byte, or <c>0xFF</c> if the selected slot is empty.</returns>
        public byte ReadRegister(AtaRegister register)
        {
            AtaBusDevice? dev = SelectedDevice;
            if (dev == null) return AbsentDeviceRegisterValue;

            byte value = dev.ReadRegister(register);
            if (register == AtaRegister.Status)
                UpdateInterrupt();
            RaiseActivity(register, value, isWrite: false);
            return value;
        }

        /// <summary>
        /// The byte <see cref="ReadRegister"/> would return, without acknowledging the
        /// interrupt and without reporting a bus read, for the debugger and the chip browser.
        /// </summary>
        /// <remarks>
        /// In ATA/ATAPI-4 (NCITS 317-1998) the only command-block read that changes a device is
        /// the Status read, which clears a pending interrupt. Status is therefore answered from
        /// the Alternate Status path, which carries the same bits. Every other task-file
        /// register is answered by the device's own register read, which only returns a stored
        /// byte in both device classes (<see cref="AtaDevice"/> and <see cref="AtapiCdRomDevice"/>).
        /// Nothing is passed to <see cref="OnBusActivity"/> or the bus monitor, so a bus trace
        /// does not show reads the guest never made.
        /// </remarks>
        /// <param name="register">
        /// The register to read.
        /// </param>
        /// <returns>
        /// The register byte, or <see cref="AbsentDeviceRegisterValue"/> if the selected slot is empty.
        /// </returns>
        public byte PeekRegister(AtaRegister register)
        {
            AtaBusDevice? dev = SelectedDevice;
            if (dev == null) return AbsentDeviceRegisterValue;
            return register == AtaRegister.Status ? dev.ReadAltStatus() : dev.ReadRegister(register);
        }

        /// <summary>
        /// Read the Alternate Status register of the selected device (Status without acknowledging
        /// the interrupt). A guest read: it is reported to <see cref="OnBusActivity"/> as
        /// <see cref="AtaRegister.AlternateStatus"/>, so the bus trace shows it. A debugger look
        /// uses <see cref="PeekRegister"/> with <see cref="AtaRegister.Status"/> instead.
        /// </summary>
        /// <returns>The Status byte, or <see cref="AbsentDeviceRegisterValue"/> if the selected slot is empty.</returns>
        public byte ReadAltStatus()
        {
            byte value = SelectedDevice?.ReadAltStatus() ?? AbsentDeviceRegisterValue;
            RaiseActivity(AtaRegister.AlternateStatus, value, isWrite: false);
            return value;
        }

        /// <summary>
        /// What a command-block or control-block register read returns when the selected
        /// slot holds no drive: zero, not all-ones.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A channel that carries only a master must still answer when the host selects the
        /// absent slave, and the answer is 00h in every task-file register. See ATA/ATAPI-4
        /// §9.16 (a device 0 that is the only device on the channel responds for device 1
        /// with all bits cleared). Only the 16-bit data port floats to all-ones, because
        /// nothing drives the data bus.
        /// </para>
        /// <para>
        /// Returning 0xFF here is not harmless: 0xFF has BSY set. The LGPL Bochs rombios
        /// probes the slave last, leaving the drive/head register selecting device 1, and
        /// then reads the Status register at the TOP of every data command, BEFORE it
        /// selects the drive it wants — <c>ata_cmd_data_io</c> starts with
        /// <c>status = inb(...); if (status &amp; ATA_CB_STAT_BSY) return 1;</c>. With an
        /// all-ones answer that check saw a permanently busy channel, so every INT 13h read
        /// failed without a single command reaching the drive, and the BIOS reported
        /// "int13_harddisk: function 02, error 01" then "No bootable device" — with a
        /// perfectly good disk attached (measured on pcat486, 2026-09-06).
        /// </para>
        /// <para>
        /// Cross-checked against dosbox-x <c>src/hardware/ide.cpp ide_baseio_r</c>, which
        /// returns 0x00 for ports 0x1F1-0x1F7 when the selected device is null and
        /// all-ones only for the data port at 0x1F0.
        /// </para>
        /// </remarks>
        public const byte AbsentDeviceRegisterValue = 0x00;

        // Last value written to the Device Control register — kept so the SRST bit is
        // decoded edge-triggered (a re-write of the same value must not re-trigger reset).
        private byte _deviceControl;

        /// <summary>
        /// Write the ATA Device Control register — the control block, port 0x3F6 on the
        /// IBM AT (NOT the floppy controller, which owns 0x3F0-0x3F5 and shares 0x3F7). Two
        /// bits matter: bit 1 = nIEN (interrupt enable, active-low) and bit 2 = SRST
        /// (software reset). SRST is EDGE-triggered: when it transitions high→low (the AT
        /// BIOS writes 0x04 then 0x00) each device completes a soft reset and posts its
        /// power-on diagnostic (ERROR = 0x01, STATUS = DRDY | DSC) — the signature the BIOS
        /// reads back at port 0x1F1 before booting a fixed disk.
        /// </summary>
        /// <param name="value">The byte written to the Device Control register.</param>
        public void WriteDeviceControl(byte value)
        {
            _wake?.Invoke();
            RaiseActivity(AtaRegister.DeviceControl, value, isWrite: true);
            bool srstBefore = (_deviceControl & 0x04) != 0;
            bool srstNow = (value & 0x04) != 0;
            _deviceControl = value;

            if (!srstBefore && srstNow)   // SRST assert → devices go BUSY for the reset
            {
                // ATA/ATAPI-4 §9.3.1: BSY is set within 400 ns of SRST and stays set until
                // the reset finishes. The standard host sequence waits for BSY here before
                // clearing SRST, so a device that never raises it makes the host wait out
                // its whole timeout.
                _devices[0]?.BeginSoftReset();
                _devices[1]?.BeginSoftReset();
                UpdateInterrupt();
            }
            else if (srstBefore && !srstNow)   // SRST deassert → soft reset completes
            {
                // ATA-3 (X3T13 2008D Revision 7b), 8.2.1 g and 8.2.2 i: once SRST is cleared each
                // device sets "the Device/Head register to 00h", so device 0 is selected again.
                // Each device clears its own copy in SoftReset; this is the channel's copy, the one
                // that decides which device answers. Without it a channel left on an absent
                // device 1 (SCO Xenix 286 ends its disk set-up with a Seek there) kept reading 00h
                // after the reset, and the Award 286 BIOS reported "ERROR INITIALIZING HARD DISK
                // CONTROLLER 0" (found 2026-11-08).
                _driveHead = 0;
                _devices[0]?.SoftReset();
                _devices[1]?.SoftReset();
                UpdateInterrupt();
            }
            else
            {
                UpdateInterrupt();   // nIEN may have changed
            }
        }

        /// <summary>
        /// Write a task-file register. Non-command writes latch into both devices;
        /// a Command write executes on the selected device.
        /// </summary>
        /// <param name="register">The register to write.</param>
        /// <param name="value">The byte to store.</param>
        public void WriteRegister(AtaRegister register, byte value)
        {
            _wake?.Invoke();
            if (register == AtaRegister.DriveHead)
                _driveHead = value;

            if (register == AtaRegister.Command)
            {
                SelectedDevice?.WriteRegister(register, value);
            }
            else
            {
                _devices[0]?.WriteRegister(register, value);
                _devices[1]?.WriteRegister(register, value);
            }

            UpdateInterrupt();
            RaiseActivity(register, value, isWrite: true);
        }

        // ── 16-bit PIO data port ─────────────────────────────────────────────

        /// <summary>Read the next 16-bit data word from the selected device's active transfer.</summary>
        /// <returns>The data word, or <c>0xFFFF</c> if the selected slot is empty or no read is active.</returns>
        public ushort ReadData()
        {
            ushort value = SelectedDevice?.ReadDataWord() ?? 0xFFFF;
            UpdateInterrupt();
            RaiseActivity(AtaRegister.Data, value, isWrite: false);
            return value;
        }

        /// <summary>
        /// Peek the next 16-bit data word from the selected device WITHOUT
        /// advancing the transfer — a debug-safe read (no interrupt change, no
        /// cursor move) for the chip browser.
        /// </summary>
        /// <returns>The data word, or <c>0xFFFF</c> if the selected slot is empty or no read is active.</returns>
        public ushort PeekData() => SelectedDevice?.PeekDataWord() ?? 0xFFFF;

        /// <summary>Write the next 16-bit data word into the selected device's active write transfer.</summary>
        /// <param name="value">The data word from the host.</param>
        public void WriteData(ushort value)
        {
            _wake?.Invoke();
            SelectedDevice?.WriteDataWord(value);
            UpdateInterrupt();
            RaiseActivity(AtaRegister.Data, value, isWrite: true);
        }

        /// <summary>
        /// One or more channel clocks (<see cref="ClockHz"/>): each drive lets that time pass
        /// on a command it is busy with, and carries the command out when its busy time is
        /// over (<see cref="AtaDevice.CommandBusyClocks"/>).
        /// </summary>
        /// <param name="tick">
        /// The scheduler tick; <see cref="SchedulerTick.Clocks"/> is the number of channel
        /// clocks it stands for.
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks < 1 ? 1 : tick.Clocks;
            _devices[0]?.ClockCommand(clocks);
            _devices[1]?.ClockCommand(clocks);
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// The channel only counts while a drive is busy with a command, and has nothing to do while none
        /// is. A command starts with a write to the channel, and every write wakes it first, so the busy
        /// time counts from the clock of that write.
        /// </summary>
        /// <returns>
        /// The clocks before the one that ends a command, or <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork()
        {
            int first = _devices[0]?.BusyClocksLeft ?? 0;
            int second = _devices[1]?.BusyClocksLeft ?? 0;
            if (first == 0 && second == 0) return IWakeableDevice.NoWorkUntilWoken;
            if (first == 0) return second - 1;
            return (second == 0 ? first : Math.Min(first, second)) - 1;
        }

        // ── Interrupt aggregation ────────────────────────────────────────────

        private void UpdateInterrupt()
        {
            // ATA-3 (X3T13 2008D Revision 7b), 5.2.7: with nIEN set the device lets go of INTRQ. The
            // request itself stays pending in the device and shows again when nIEN is cleared.
            bool enabled = (_deviceControl & (byte)AtaDeviceControlBits.InterruptDisable) == 0;
            bool irq = enabled && (SelectedDevice?.InterruptPending ?? false);
            if (irq != _interrupt)
            {
                _interrupt = irq;
                OnInterruptChange?.Invoke(irq);
            }
        }
    }
}
