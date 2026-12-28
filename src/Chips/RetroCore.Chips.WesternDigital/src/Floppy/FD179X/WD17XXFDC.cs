//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;
using RetroCore.Common;
using FdcChipType = RetroCore.Chips.WesternDigital.Floppy.FD179X.ChipType;

namespace RetroCore.Chips.WesternDigital.Floppy.FD179X
{
    /// <summary>
    /// Implementation of the WD FD179X-02 and WD279X-02 Floppy Disk Formatter/Controller family.
    /// Copyright Ronny Hansen (c) 2021
    ///
    /// Usage:
    ///		The TIKI-100 has not connected the FD17XX chip INTRQ line to the CPU, so no interrupts will be generated.
    ///		(So polling of registers will be needed)
    ///
    ///		The Dragon32/64 via the DragonDOS cartridge is connected to the WD2797 chip, and is using the IRQ lines
    ///
    /// The FD179X contains all the features in the predecessor the FD1771 plus the added
    /// features neccesary to read/write and format a double density diskette.
    ///
    /// In order to maintain compability, the FD1771, FD1781 and FD179X design where
    /// made as close possible with the computer interface, instruction set,  and I/O registers being identical.
    ///
    /// The WD279X-02 is software compatible with the WD179X-02 series. Commands, status, and data transfers are performed in the same way
    ///
    ///
    /// Wikipedia FD1771
    ///     https://en.wikipedia.org/wiki/Western_Digital_FD1771
    /// Datashet FDC1767-02
    ///     https://datasheet4u.com/datasheet-pdf/SMSC/FDC1767-02/pdf.php?id=1412109
    ///
    /// Datasheet FD1797-02:
    ///     https://datasheet4u.com/datasheet-pdf/WesternDigital/FD1797-02/pdf.php?id=1303530
    ///     https://datasheetspdf.com/pdf-file/1303530/WesternDigital/FD1797-02/1
    ///
    /// The FD1771 was succeeded by many derivatives that were mostly software-compatible:
    ///     The FD1781 was designed for double density, but required external modulation and demodulation circuitry, so it could support MFM, M2FM, GCR or other double-density encodings.
    ///     The FD1791-FD1797 series added internal support for double density(MFM) modulation, compatible with the IBM System/34 disk format. They required an external data separator.
    ///     The WD1761-WD1767 series were versions of the FD179x series rated for a maximum clock frequency of 1 MHz, resulting in a data rate limit of 125 kbit/s for single density and 250 kbit/s for double density, thus preventing them from being used for 8-in (200 mm) floppy drives or the later "high-density" 5.25-inch(133 mm) or 90 mm floppy drives.
    ///     The WD2791-WD2797 series added an internal data separator using an analog phase-locked loop, with some external passive components required for the VCO.They took a 1 MHz or 2 MHz clock and were intended for 8-inch (203 mm) and 5.25-inch(133 mm) drives.
    ///     The WD1770, WD1772, and WD1773 added an internal digital data separator and write precompensator, eliminating the need for external passive components but raising the clock rate requirement to 8 MHz.They supported double density, despite the apparent regression of the part number, and were packaged in 28-pin DIP packages.
    ///     The WD1772PH02-02 was a version of the chip that Atari fitted to the Atari STE which supported high density(500 kbit/s) operation.After production at WD could not be sustained, Atari decided to license the design and modify it to get high density and extra density(1MBit/s) operation. The chip was codenamed "Ajax", had the number C302096 and was produced by Toshiba.
    ///
    /// Many compatible chips were available from other vendors:
    ///
    ///     FD179x series from SMC Microelectronics
    ///     MB887x series from Fujitsu
    ///     VL177x series from VLSI Technology.
    ///     Soviet KR1818WG93 (КР1818ВГ93) was a WD1793 analog
    ///
    /// </summary>
    [Chip(1000, Name = "WD17XX", Manufacturer = "Western Digital",
          Description = "Floppy Disk Controller (FDC)",
          PartNumber = "WD1793/WD1797", Year = 1979)]
    [ChipRegisterMap(typeof(Registers))]
    public class WD17XXFDC : ChipBase, IIODevice, IStorageCallbackReceiver
    {
        /// <summary>Named delegate raised when the FDC's /INTRQ or /DRQ line asserts or clears. The machine wires this to the CPU's interrupt input (or just polls, e.g. Tiki-100 which never connects INTRQ).</summary>
        /// <param name="it">Which line changed — <c>Interrupt</c> is /INTRQ, <c>DataRequest</c> is /DRQ.</param>
        /// <param name="value">New level of the line — <c>true</c> asserted, <c>false</c> cleared.</param>
        public delegate void IrqtRequest(InterruptType it, bool value);

        /// <summary>Raised when <see cref="IrqtRequest"/> fires internally from <see cref="FloppyDriver"/>.</summary>
        public event IrqtRequest? OnIrqtRequest;

        /// <summary>Diagnostic: raised after a (non-Force-Interrupt) command executes, with the command byte, track/sector registers, and resulting status. Lets a boot diagnostic see what the OS asks of the FDC.</summary>
        /// <param name="command">The command byte written to the command register.</param>
        /// <param name="track">Track register at command time.</param>
        /// <param name="sector">Sector register at command time.</param>
        /// <param name="status">Status register after the command executed.</param>
        public delegate void FdcCommandTrace(byte command, byte track, byte sector, byte status);

        /// <summary>Diagnostic hook — see <see cref="FdcCommandTrace"/>. Not wired in normal runs.</summary>
        public event FdcCommandTrace? OnCommandTrace;

        private readonly FloppyDriver _floppyDriver;
        private readonly FdcChipType _chipType;
        private readonly uint _startPort;
        private readonly uint _endPort;

        // Block-device wiring (set by the machine's AddController). The FDC is a
        // single-unit controller — one drive per WD17XXFDC instance, unit 0.
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        /// <summary>Controller id assigned by the machine via <c>AddController</c> (e.g. <c>"floppy0"</c>).</summary>
        public string ControllerId { get; private set; } = string.Empty;

        /// <summary>
        /// Timing fidelity for this controller. Default <see cref="FdcTimingMode.Instant"/>
        /// (full speed — commands complete with zero emulated latency). A machine sets
        /// <see cref="FdcTimingMode.Accurate"/> when its guest software depends on real
        /// seek / transfer latency; Accurate REQUIRES the chip to be registered with the
        /// scheduler so <see cref="Clock(in SchedulerTick)"/> advances emulated time.
        /// </summary>
        public FdcTimingMode TimingMode
        {
            get => _floppyDriver.TimingMode;
            set => _floppyDriver.TimingMode = value;
        }

        /// <summary>Diagnostic snapshot of the driver's deferred-timing state (boot debugging).</summary>
        public string DebugTimingState => _floppyDriver.DebugTimingState;

        /// <summary>
        /// Minimum emulated nanoseconds a Type I command (Restore/Seek/Step) holds BUSY in
        /// <see cref="FdcTimingMode.Accurate"/>, even when the datasheet step*rate (+ verify) delay is
        /// shorter. Default 0 = pure datasheet timing (unchanged for every existing machine). A board
        /// whose firmware POLLS the BUSY bit immediately after issuing a command — e.g. the Commodore
        /// 1571 drive ROM, which does an in-place WD1770 SEEK then spins for BUSY — sets a small
        /// non-zero floor so BUSY is observable before the completion clears it (a 0-step, no-verify
        /// seek otherwise returns 0 ns and BUSY vanishes before the poll). Only meaningful in Accurate
        /// timing.
        /// </summary>
        public long MinType1BusyHoldNs
        {
            get => _floppyDriver.MinType1CompletionNs;
            set => _floppyDriver.MinType1CompletionNs = value;
        }

        /// <inheritdoc/>
        public int StorageSlotCount => 1;

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            ControllerId = controllerId;
            _readBlock = readBlock;
            _writeBlock = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <summary>Base I/O port (same addressing as the old MemoryBase — 4 consecutive registers).</summary>
        public uint StartAddress => _startPort;

        /// <summary>
        /// Constructor.
        /// Default assumes the FD1797 chip.
        /// </summary>
        public WD17XXFDC(ushort startPort = 0, uint length = 4, string name = "FD179X",
            FdcChipType chip = FdcChipType.FD1797)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + length - 1;
            _chipType = chip;
            _floppyDriver = new FloppyDriver(chip);
            _floppyDriver.OnIrqtRequest += FloppyDriver_OnIrqtRequest;
        }

        #region HW interface

        /// <summary>
        /// Reset FDC controller
        /// </summary>
        public override void Reset()
        {
            _floppyDriver?.Reset();
        }

        /// <summary>
        /// Clock the FDC controller. The old MemoryBase.Clock(InterruptInfo) has been
        /// reshaped into the generic <see cref="ChipBase.Tick()"/> — the InterruptInfo
        /// parameter was unused by every consumer, so the port drops it.
        /// </summary>
        public override void Tick()
        {
            _floppyDriver?.Clock();
        }

        /// <summary>
        /// Scheduler tick carrying emulated time. Forwards the nanosecond clock to
        /// the driver so that, in <see cref="FdcTimingMode.Accurate"/>, deferred
        /// /INTRQ (and, in a later slice, /DRQ) edges fire at the correct emulated
        /// time. Overrides <see cref="ChipBase.Clock(in SchedulerTick)"/>, which
        /// otherwise just forwards to the time-less <see cref="Tick"/>.
        /// </summary>
        /// <param name="tick">Per-tick payload; only <see cref="SchedulerTick.EmulatedNanoseconds"/> is used.</param>
        public override void Clock(in SchedulerTick tick)
        {
            _floppyDriver?.Clock(tick.EmulatedNanoseconds);
        }

        private void FloppyDriver_OnIrqtRequest(InterruptType it, bool value)
        {
            OnIrqtRequest?.Invoke(it, value);
        }

        /// <summary>
        /// HW Pin READY (pin 32)
        /// </summary>
        public void SetReady(bool state)
        {
            _floppyDriver.SetReadyState(state);
        }

        #endregion HW interface

        #region Floppy insert / removal

        /// <summary>
        /// Insert the floppy currently mounted on this controller's unit 0 in the
        /// machine's StorageManager. Geometry and format are read from the backing
        /// store via the block-read callback — the chip holds no Stream or file handle.
        /// The machine calls this after mounting media (and after wiring the
        /// controller via <c>AddController</c>).
        /// </summary>
        /// <param name="writeProtected">When <see langword="true"/>, the drive reports the floppy as write-protected and refuses writes.</param>
        /// <returns><see langword="true"/> when a recognised floppy was inserted; otherwise <see langword="false"/>.</returns>
        public bool InsertMountedFloppy(bool writeProtected = false)
        {
            if (_readBlock is null || _isMounted is null || _deviceInfo is null) return false;
            if (!_isMounted(ControllerId, 0)) return false;

            DeviceInfo? info = _deviceInfo(ControllerId, 0);
            if (info is null || info.Size <= 0) return false;

            FloppyDisk floppy = new FloppyDisk
            {
                read = _readBlock,
                write = _writeBlock,
                controllerId = ControllerId,
                unit = 0,
                fileName = info.FilePath,
                extensionName = Path.GetExtension(info.FilePath).ToUpper(),
                fileSize = info.Size,
                floppyWriteProtected = writeProtected || info.IsReadOnly,
            };

            if (!floppy.AutoidentifyConfig())
            {
                // Unidentified floppy format
                Logger.Dbg($"{Name}: Failed to identify floppy format on file {info.FilePath}");
                return false;
            }

            return _floppyDriver.InsertFloppy(floppy);
        }

        /// <summary>
        /// "Insert" a floppy object to the drive
        /// </summary>
        public bool InsertFloppy(FloppyDisk floppy)
        {
            return _floppyDriver.InsertFloppy(floppy);
        }

        /// <summary>
        /// Remove the floppy from the drive
        /// </summary>
        public void RemoveFloppy()
        {
            _floppyDriver.RemoveFloppy();
        }

        /// <summary>
        /// Set whether a physical drive is currently selected/connected on the bus.
        /// </summary>
        /// <remarks>
        /// Multi-drive boards that select among several drives over a single FDC
        /// (the Atari ST selects drive 0/1 via YM2149 PSG port A) call this from the
        /// decoded drive-select line. When the selected drive is not connected, Type
        /// I commands behave as "no drive" (RESTORE returns SEEK_ERROR with TRACK_00
        /// clear), so a probe like EmuTOS <c>flop_detect_drive()</c> reports only the
        /// drives that physically exist. Single-drive machines never call this and
        /// keep the power-on default of "present".
        /// </remarks>
        /// <param name="present"><see langword="true"/> when the selected drive is connected.</param>
        public void SetDrivePresent(bool present)
        {
            _floppyDriver.DrivePresent = present;
        }

        /// <summary>
        /// Allow a connected-but-empty drive to complete Type I commands (RESTORE /
        /// SEEK / STEP) successfully, so the host can DETECT the drive even when no
        /// disk is inserted. Type II/III data commands still report NOT_READY without
        /// media.
        /// </summary>
        /// <remarks>
        /// Off by default (existing single-drive machines keep "empty drive →
        /// SEEK_ERROR"). The Atari ST enables it so EmuTOS shows the floppy desktop
        /// icon even with no disk — letting a disk be inserted after boot without a
        /// reboot. See <c>FloppyDriver.AllowEmptyDrivePresent</c>.
        /// </remarks>
        /// <param name="allow"><see langword="true"/> to report connected empty drives as present.</param>
        public void SetAllowEmptyDrivePresent(bool allow)
        {
            _floppyDriver.AllowEmptyDrivePresent = allow;
        }

        /// <summary>
        /// HW pin /WPRT: the drive's write protect line. While set, Write Sector and Write
        /// Track are refused with WRITE PROTECT in the status register and nothing is written.
        /// </summary>
        /// <param name="isWriteProtected">True when the disk in the drive is write protected.</param>
        public void SetWriteProtect(bool isWriteProtected)
        {
            _floppyDriver.SetWriteProtect(isWriteProtected);
        }

        /// <summary>
        /// When true, Write Track takes the byte stream of one turn of the disk, finds the
        /// sectors in it (ID field and data field as the WD177x data sheet's format bytes
        /// 0xF5, 0xFE, 0xFB, 0xF7 write them) and stores them in the image; BUSY reads 1 for
        /// the whole turn and the command ends by itself. Default false: Write Track keeps
        /// its old behaviour. The exact rules are on <c>FloppyDriver.WriteTrackDecodesFormat</c>.
        /// </summary>
        public bool WriteTrackDecodesFormat
        {
            get => _floppyDriver.WriteTrackDecodesFormat;
            set => _floppyDriver.WriteTrackDecodesFormat = value;
        }

        /// <summary>
        /// When true, Read Sector and Read Address go on at the speed of the disk also when the host does not
        /// take their bytes, and end with LOST DATA, as the chip does. When false (the default) each byte waits for
        /// the host. Only with <see cref="FdcTimingMode.Accurate"/>.
        /// </summary>
        public bool LosesBytesNotTaken
        {
            get => _floppyDriver.LosesBytesNotTaken;
            set => _floppyDriver.LosesBytesNotTaken = value;
        }

        /// <summary>Sectors the last decoded Write Track stored in the image (see <see cref="WriteTrackDecodesFormat"/>).</summary>
        public int LastFormatSectorsStored => _floppyDriver.LastFormatSectorsStored;

        /// <summary>
        /// Sectors the last decoded Write Track described that the image has no place for
        /// (another track number, a sector number or size the image does not have, or a data
        /// field without its CRC byte).
        /// </summary>
        public int LastFormatSectorsDropped => _floppyDriver.LastFormatSectorsDropped;

        /// <summary>The track the head is on, counted from 0 (diagnostic and test access).</summary>
        public int HeadTrack => _floppyDriver.currentTrack;

        /// <summary>
        /// The /DDEN pin, which the board drives: true is double density (MFM), false is single density (FM).
        /// It decides the time one byte takes and which bytes Write Track takes for marks. Double density when
        /// the board never sets it.
        /// </summary>
        /// <param name="isDoubleDensity">True for double density.</param>
        public void SetDoubleDensity(bool isDoubleDensity) => _floppyDriver.SetDoubleDensity(isDoubleDensity);

        /// <summary>
        /// Set the externally-driven head side (0 or 1) for boards that select the
        /// side outside the FDC. The 28-pin WD1770 / WD1772 have no side-select pin,
        /// so the side is driven by the board — on the Atari ST from YM2149 PSG port A
        /// bit 0 (bit0=1 → side 0, bit0=0 → side 1, matching MAME and Hatari). Has no
        /// effect on 40-pin parts, which take the side from their command's
        /// side-select bit.
        /// </summary>
        /// <param name="side">Head side: 0 or 1.</param>
        public void SetSide(int side)
        {
            _floppyDriver.SetExternalSide((byte)side);
        }

        /// <summary>
        /// Declare that the board, not the chip, drives the drive cable's side-select
        /// line, so the head side always comes from <see cref="SetSide"/>. Needed for a
        /// 40-pin FD1791 / FD1793, which has no side-select output (the S bit of its
        /// Type II commands is only the side compare value); 28-pin parts already behave
        /// this way. The Tandy CoCo Disk BASIC controller drives the side from DSKREG
        /// bit 6.
        /// </summary>
        public void UseBoardSideSelect()
        {
            _floppyDriver.UseBoardSideSelect();
        }

        /// <summary>Diagnostic: the detected geometry of the inserted floppy (or "none"). For tests/host introspection.</summary>
        public string DebugGeometry => _floppyDriver.DebugGeometry;

        #endregion Floppy insert

        #region Read and Write to FDC registers — IIODevice surface

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => Read(port - _startPort);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => Write(port - _startPort, value);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadPort"/> would, but WITHOUT the hardware side effects:
        /// reading the status register does not clear INTRQ and reading the data
        /// register does not advance the transfer.
        /// </summary>
        /// <param name="port">Full bus port address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekPort(uint port) => Read(port - _startPort, peek: true);

        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>Reads an FDC register at local offset 0..3 (status / track / sector / data).</summary>
        /// <param name="address">Local register offset (0 = StatusCommand, 1 = Track, 2 = Sector, 3 = Data).</param>
        /// <returns>Register value, optionally inverted when the floppy driver runs in inverted-data mode.</returns>
        public byte Read(uint address) => Read(address, peek: false);

        /// <summary>
        /// Core read implementation. When <paramref name="peek"/> is true the
        /// hardware side effects (INTRQ clear on status read, data-register
        /// advance on data read, device-log line) are suppressed so a debugger
        /// can inspect the chip without disturbing the running emulation.
        /// </summary>
        /// <param name="address">Local register offset (0 = StatusCommand, 1 = Track, 2 = Sector, 3 = Data).</param>
        /// <param name="peek">True for a side-effect-free debug read; false for a real CPU-side read.</param>
        /// <returns>Register value, optionally inverted when the floppy driver runs in inverted-data mode.</returns>
        private byte Read(uint address, bool peek)
        {
            byte retval = 0x00;

            Registers readRegister = (Registers)address;

            switch (readRegister)
            {
                case Registers.StatusCommandRegister:
                    // Reading the status register clears INTRQ on real hardware —
                    // skip that on a peek so debug inspection is harmless.
                    if (!peek && !_floppyDriver.IrqImmediateInterrupt)
                        _floppyDriver.ResetIntrq();

                    if (_floppyDriver.StatusType1)
                    {
                        _floppyDriver.UpdateStatusRegister();
                    }

                    retval = _floppyDriver.StatusRegister;
                    break;
                case Registers.TrackRegister:
                    retval = _floppyDriver.TrackRegister;
                    break;
                case Registers.SectorRegister:
                    retval = _floppyDriver.SectorRegister;
                    break;
                case Registers.DataRegister:
                    // ReadDataRegister() advances the transfer; the DataRegister
                    // property is the current latched byte (non-advancing) for peek.
                    retval = peek ? _floppyDriver.DataRegister : _floppyDriver.ReadDataRegister();
                    break;
            }
            if (_floppyDriver.invertedData)
                retval = (byte)(retval ^ 0xFF);

            if (LogOn && !peek && readRegister != Registers.DataRegister)
                Logger.Log($"{Name}: Read {readRegister} = {retval:X2}", Logger.LogLevel.Device);

            return retval;
        }

        /// <summary>Writes an FDC register at local offset 0..3 (command / track / sector / data).</summary>
        /// <param name="address">Local register offset (0 = StatusCommand, 1 = Track, 2 = Sector, 3 = Data).</param>
        /// <param name="value">Byte value to write; inverted by the floppy driver when inverted-data mode is active.</param>
        public void Write(uint address, byte value)
        {
            Registers writeRegister = (Registers)address;

            if (_floppyDriver.invertedData)
                value = (byte)(value ^ 0xFF);

            if (LogOn && writeRegister != Registers.DataRegister)
                Logger.Log($"{Name}: Write {writeRegister} {value:X2}", Logger.LogLevel.Device);


            bool controllerIsBusy = (_floppyDriver.StatusRegister & (byte)StatusForType1Commands.BUSY) != 0;
            bool commandIsForceInterrupt = (value & 0xF0) == 0xD0;

            switch (writeRegister)
            {
                case Registers.StatusCommandRegister:

                    // Ignore busy for this command
                    if (commandIsForceInterrupt)
                    {
                        _floppyDriver.CommandRegister = value;
                        _floppyDriver.ExecuteCommand();
                        break;
                    }

                    // Other commands are run IF the controller is NOT busy
                    if (!controllerIsBusy)
                    {
                        if (!_floppyDriver.IrqImmediateInterrupt)
                            _floppyDriver.ResetIntrq();

                        _floppyDriver.CommandRegister = value;
                        _floppyDriver.ExecuteCommand();

                        // Diagnostic: report the command + the registers + the
                        // resulting status (in instant timing the status already
                        // reflects completion) so a host can see exactly what the OS
                        // asked of the FDC and whether it errored. Not wired in normal runs.
                        OnCommandTrace?.Invoke(value, _floppyDriver.TrackRegister, _floppyDriver.SectorRegister, _floppyDriver.StatusRegister);
                    }
                    else
                    {
                        if (LogOn) Logger.Log($"{Name}: Received command {value:X2} while drive is busy - ignoring!", Logger.LogLevel.Device);
                    }


                    break;

                case Registers.TrackRegister:
                    _floppyDriver.TrackRegister = value;
                    break;
                case Registers.SectorRegister:
                    _floppyDriver.SectorRegister = value;
                    break;
                case Registers.DataRegister:
                    _floppyDriver.ResetDRQ();
                    _floppyDriver.SetDataRegister(value);
                    break;
            }
        }

        #endregion Read and Write to FDC registers
    }
}
