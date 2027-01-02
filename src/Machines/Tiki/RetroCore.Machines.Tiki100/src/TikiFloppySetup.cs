//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Machines.Tiki100
{
    /// <summary>
    /// The floppy part of the TIKI-100: one FD1797 controller at ports 0x10 to 0x13 and two drives, with the lines the
    /// system register (port 0x1C) gives the drives.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// "KONTIKI-100 teknisk beskrivelse", revision C: table 2 on page 1.5 (system register), table 5 on page 1.9 (port
    /// addresses), page 1.22 and following (disk system), page 1.42 (jumpers), and sheet 2 of the circuit diagram on page
    /// 2.7 (drawing 29095-2).
    /// <para><b>Lines</b></para>
    ///  - Bits 0 and 1 of the system register, DRIS0 and DRIS1, each go through a buffer to the select line of one drive.
    ///    The lamp on the front of a drive is the drive's own and follows its select line; the computer has no register
    ///    bit for it.
    ///  - Bit 6, MOTON, goes through the same buffer to the motor line, which both drives share.
    ///  - Bit 4, SDEN, is the /DDEN pin of the controller: high is single density.
    ///  - The side select line comes from the SSO pin of the controller, which the U bit of a command sets.
    ///  - The READY pin: jumper ST6 ties the line from the drives to ground, which the controller sees as ready. CHOICE:
    ///    this model is the board with ST6 fitted.
    ///  - INTRQ and DRQ are not connected. Programs read the status register.
    /// <para><b>Two chip objects for one chip</b></para>
    /// A <see cref="WD17XXFDC"/> is a controller together with one drive. The board has one controller, so the track,
    /// sector and data registers are carried over when another drive is selected.
    /// </remarks>
    // The controller and the drives as one part. The FD1797 is a part of its own in the chip list: no maker, part number or year is stated here.
    // Ports 10 to 13 (status and command, track, sector, data) and the system register at 1C to 1F: "KONTIKI-100 teknisk
    // beskrivelse", revision C, table 5 (page 1.9). Its bits MOTON (6), SDEN (4), DRIS1 (1) and DRIS0 (0): table 2 (page 1.5).
    // The 1797 controller, with the drive select and the motor from the system register: section 3.6 (pages 1.21 and 1.22).
    // The first line of that section prints the number of the chip as "WD 1779"; the rest of it says 1797.
    [Chip(0,
        Name = "Floppy disk system",
        Description = "The FD1797 controller at ports $10-$13 with its two drives, and the drive select, motor and density lines from the system register at port $1C.")]
    internal class TikiFloppySetup : IChip
    {
        private readonly WD17XXFDC[] _drives = new WD17XXFDC[DriveCount];
        private WD17XXFDC _current;
        private bool _select0;
        private bool _select1;
        private bool _singleDensity;

        private const int DriveCount = 2;
        private const uint RegisterMask = 0x03;

        // Registers of the FD1797, in the order of the ports 0x10 to 0x13 (table 5, page 1.9).
        private const uint StatusOrCommand = 0;
        private const uint Track = 1;
        private const uint Sector = 2;
        private const uint Data = 3;

        /// <summary>
        /// Creates the controller with two empty drives.
        /// </summary>
        public TikiFloppySetup()
        {
            for (int i = 0; i < DriveCount; i++)
            {
                _drives[i] = new WD17XXFDC(0, 4, "FD1797-" + (char)('0' + i), Chips.WesternDigital.Floppy.FD179X.ChipType.FD1797)
                {
                    TimingMode = FdcTimingMode.Accurate,
                    // A byte the processor does not take in time is lost and the command goes on, to end with LOST DATA
                    // (data sheet, READ SECTOR).
                    LosesBytesNotTaken = true,
                };
                _drives[i].SetReady(true);
                _drives[i].SetDoubleDensity(true);
            }
            _current = _drives[0];
            ApplySelect();
        }

        /// <inheritdoc/>
        public string Name => "TIKI-FDC";

        /// <inheritdoc/>
        public string ChipType => "WD1797-MultiDrive";

        /// <inheritdoc/>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// The controller object that answers at the ports: that of the drive selected last.
        /// </summary>
        public WD17XXFDC currentFloppy => _current;

        /// <summary>
        /// Whether the motor line is on (bit 6 of the system register).
        /// </summary>
        /// <remarks>
        /// Only kept: the floppy chip object has no motor, and its disk turns also with this line off.
        /// </remarks>
        internal bool MotorOn { get; private set; }

        /// <summary>
        /// The reset line: the controller is reset, and the system register is 0, so no drive is selected, the motor is
        /// off and the density is double (page 1.5).
        /// </summary>
        public void Reset()
        {
            for (int i = 0; i < DriveCount; i++) _drives[i].Reset();
            _select0 = false;
            _select1 = false;
            MotorOn = false;
            _current = _drives[0];
            ApplySelect();
            SetSingleDensity(false);
        }

        /// <summary>
        /// The controller object of one drive, for putting disks in and out and for its clock.
        /// </summary>
        /// <param name="drive">
        /// Drive number, 0 or 1.
        /// </param>
        /// <returns>
        /// The controller object, or null when there is no such drive.
        /// </returns>
        internal WD17XXFDC? GetController(byte drive) => drive < DriveCount ? _drives[drive] : null;

        /// <summary>
        /// Selects one drive and no other, as setting one of the bits 0 and 1 of the system register does.
        /// </summary>
        /// <param name="controllerID">
        /// Drive number, 0 or 1.
        /// </param>
        /// <returns>
        /// False when there is no such drive; nothing changes then.
        /// </returns>
        public bool SetActiveController(byte controllerID)
        {
            if (controllerID >= DriveCount) return false;
            _select0 = controllerID == 0;
            _select1 = controllerID == 1;
            ApplySelect();
            return true;
        }

        #region Ports 0x10 to 0x13

        /// <summary>
        /// Port 0x10 written: a command.
        /// </summary>
        /// <param name="value">
        /// The command.
        /// </param>
        public void WriteControlData(byte value) => _current.Write(StatusOrCommand, value);

        /// <summary>
        /// Port 0x11 written: the track register.
        /// </summary>
        /// <param name="value">
        /// The track.
        /// </param>
        public void WriteTrackData(byte value) => _current.Write(Track, value);

        /// <summary>
        /// Port 0x12 written: the sector register.
        /// </summary>
        /// <param name="value">
        /// The sector.
        /// </param>
        public void WriteSectorData(byte value) => _current.Write(Sector, value);

        /// <summary>
        /// Port 0x13 written: the data register.
        /// </summary>
        /// <param name="value">
        /// The byte for the disk, or the track a seek goes to.
        /// </param>
        public void WriteDataRegister(byte value) => _current.Write(Data, value);

        /// <summary>
        /// Port 0x10 read: the status register.
        /// </summary>
        /// <returns>
        /// The status.
        /// </returns>
        public byte ReadControlData() => _current.Read(StatusOrCommand);

        /// <summary>
        /// Port 0x11 read: the track register.
        /// </summary>
        /// <returns>
        /// The track.
        /// </returns>
        public byte ReadTrackData() => _current.Read(Track);

        /// <summary>
        /// Port 0x12 read: the sector register.
        /// </summary>
        /// <returns>
        /// The sector.
        /// </returns>
        public byte ReadSectorData() => _current.Read(Sector);

        /// <summary>
        /// Port 0x13 read: the data register. Takes the byte.
        /// </summary>
        /// <returns>
        /// The byte from the disk.
        /// </returns>
        public byte ReadDataRegister() => _current.Read(Data);

        /// <summary>
        /// A look at a register that changes nothing, for the debugger.
        /// </summary>
        /// <param name="register">
        /// Register 0 to 3, in the order of the ports.
        /// </param>
        /// <returns>
        /// The byte in the register.
        /// </returns>
        public byte PeekRegister(uint register) => _current.PeekPort(register & RegisterMask);

        #endregion

        #region System register, port 0x1C

        /// <summary>
        /// Bit 0 of the system register, DRIS0: the select line of drive 0.
        /// </summary>
        /// <param name="status">
        /// True to select the drive.
        /// </param>
        public void ActivateDrive0(bool status)
        {
            if (status == _select0) return;
            _select0 = status;
            ApplySelect();
        }

        /// <summary>
        /// Bit 1 of the system register, DRIS1: the select line of drive 1.
        /// </summary>
        /// <param name="status">
        /// True to select the drive.
        /// </param>
        public void ActivateDrive1(bool status)
        {
            if (status == _select1) return;
            _select1 = status;
            ApplySelect();
        }

        /// <summary>
        /// Bit 6 of the system register, MOTON: the motor line of both drives.
        /// </summary>
        /// <param name="status">
        /// True to turn the motors on.
        /// </param>
        public void diskMotor(bool status) => MotorOn = status;

        /// <summary>
        /// Bit 4 of the system register, SDEN: the density the controller reads and writes.
        /// </summary>
        /// <param name="enableSingleDensity">
        /// True for single density, false for double density.
        /// </param>
        internal void SetSingleDensity(bool enableSingleDensity)
        {
            if (enableSingleDensity == _singleDensity) return;
            _singleDensity = enableSingleDensity;
            for (int i = 0; i < DriveCount; i++) _drives[i].SetDoubleDensity(!enableSingleDensity);
        }

        #endregion

        /// <summary>
        /// Puts the disk that is mounted for a drive into it.
        /// </summary>
        /// <param name="drive">
        /// Drive number, 0 or 1.
        /// </param>
        /// <param name="writeProtected">
        /// True when the disk may not be written.
        /// </param>
        /// <returns>
        /// True when the disk is in and its format is known.
        /// </returns>
        public bool InsertMounted(byte drive, bool writeProtected = false)
            => drive < DriveCount && _drives[drive].InsertMountedFloppy(writeProtected);

        // The two select lines. With none the controller is there but no drive answers it. With both, both drives would
        // step and read at once; a program has no use for it. CHOICE: drive 0 answers then.
        private void ApplySelect()
        {
            WD17XXFDC next = _select0 ? _drives[0] : _select1 ? _drives[1] : _current;
            if (!ReferenceEquals(next, _current))
            {
                // The registers belong to the one controller, not to the drive.
                if (next.IsIdle)
                {
                    for (uint register = Track; register <= Data; register++) next.Write(register, _current.PeekPort(register));
                }
                _current = next;
            }
            _drives[0].SetDrivePresent(_select0);
            _drives[1].SetDrivePresent(_select1);
        }
    }
}
