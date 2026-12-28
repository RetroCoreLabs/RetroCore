//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// An IDE CD-ROM drive: a device on an ATA channel that implements the PACKET command
    /// feature set and takes its commands as 12-byte command packets, as described by
    /// ATA/ATAPI-4 (T13/1153D rev 18) and SFF-8020i rev 2.6.
    /// </summary>
    /// <remarks>
    /// <para>The drive holds one disc image (<see cref="ICdRomMedium"/>): a single-session
    /// disc of one or more tracks, data (Mode 1, Mode 2 Form 1 and Form 2) and audio. It
    /// answers every mandatory packet command of SFF-8020i rev 2.6 Table 37, and SET CD
    /// SPEED. The other optional commands (the PLAY commands, PAUSE/RESUME, SCAN, LOAD/UNLOAD
    /// CD) are refused with ILLEGAL REQUEST / INVALID COMMAND OPERATION CODE: the drive plays
    /// no audio, and section 8.6 has a host learn that from exactly this answer. Audio
    /// sectors are read as data with READ CD.</para>
    /// <para>Data moves by PIO only. The drive has no DMA, no overlapped commands and no
    /// command queuing, and says so in IDENTIFY PACKET DEVICE word 49; a packet with the DMA
    /// bit set in the Features register is aborted when it would move data, and SET
    /// FEATURES refuses every DMA transfer mode.</para>
    /// <para>Timing: every command, and every command packet, keeps the drive busy for
    /// <see cref="CommandBusyClocks"/> channel clocks, the same model the disk uses. Data
    /// blocks follow each other with no busy time between them.</para>
    /// </remarks>
    public sealed partial class AtapiCdRomDevice : AtaBusDevice
    {
        // ── Task-file registers (ATA/ATAPI-4 section 7) ─────────────────────────
        // For a packet device the Sector Count register reads as the Interrupt Reason
        // register and the Cylinder Low / High registers as the Byte Count register
        // (ATA/ATAPI-4 7.5, 7.6, 7.13; SFF-8020i rev 2.6 Tables 14 and 15).
        private byte _features;
        private byte _sectorCount;   // Interrupt Reason while a packet command runs
        private byte _sectorNumber;
        private byte _cylinderLow;   // Byte Count low
        private byte _cylinderHigh;  // Byte Count high
        private byte _driveHead;
        private byte _error;

        // ── Status register bits (SFF-8020i rev 2.6 Table 11) ───────────────────
        private bool _busy;
        private bool _drdy;
        private bool _dsc;
        private bool _drq;
        private bool _chk;
        private bool _interrupt;

        // True between the SRST rising edge and its falling edge.
        private bool _inSoftReset;

        // ── Busy time (the same model as AtaDevice.CommandBusyClocks) ───────────
        private BusyAction _busyAction;
        private byte _busyCommand;
        private int _busyClocksLeft;

        // ── Packet command state ────────────────────────────────────────────────
        private Phase _phase;
        private readonly byte[] _packet = new byte[PacketSize];
        private int _packetWords;
        private byte _packetFeatures;
        private int _byteCountLimit;

        // ── Data transfer ───────────────────────────────────────────────────────
        // One "unit" of data-in: a response, the IDENTIFY block, or one sector (2048 bytes
        // of user data, followed by the C2 / block error bytes when the host asked for them).
        private readonly byte[] _unit = new byte[UnitBufferSize];
        private int _unitLength;
        private int _unitPos;
        private DataSource _source;
        private long _bytesLeft;     // bytes still to move in this command
        private int _blockLeft;      // bytes still to move in the current DRQ block
        private uint _readLba;       // next sector to read into a unit
        private int _readExtraBytes; // zero bytes added after each sector's user data
        private int _readCdFlags;    // READ CD: byte 9 bits 7-3; 0 for READ (10) / (12)

        // A read that stops part way: the blocks before the stop are sent, then the command
        // ends with this CHECK CONDITION instead of good status (SFF-8020i rev 2.6 section 8,
        // CD-ROM error reporting: "The data read up to that block shall be transferred").
        private bool _endWithCheck;
        private byte _endKey;
        private byte _endAsc;
        private bool _endIli;
        private uint _endInfo;

        // Data-out (MODE SELECT parameter list). The Parameter List Length field is 16 bits.
        private readonly byte[] _outBuffer = new byte[0x10000];
        private int _outLength;
        private int _outPos;

        // ── Sense data (SFF-8020i rev 2.6 section 10.8.20) ──────────────────────
        private byte _senseKey;
        private byte _asc;
        private byte _ascq;
        private bool _senseInfoValid;
        private uint _senseInfo;
        private bool _senseIli;

        // The unit attention condition waiting to be reported (SFF-8020i rev 2.6 section 10.6),
        // as its additional sense code: AscPowerOnReset, AscNotReadyToReadyTransition, or 0
        // for none. The drive holds ONE condition, not a queue; see PostUnitAttention.
        private byte _unitAttentionAsc;

        // ── Disc and mechanism ──────────────────────────────────────────────────
        private ICdRomMedium? _medium;
        private CdTrack[] _tracks = System.Array.Empty<CdTrack>();
        private int _trackHint;
        // One whole 2352-byte sector, read to look at its header before a transfer.
        private readonly byte[] _raw = new byte[RawSectorSize];
        // The read speed SET CD SPEED chose, in KB/s (shown in mode page 2Ah).
        private int _readSpeed = MaxReadSpeed;
        private bool _trayOpen;
        private bool _preventRemoval;
        private bool _spinning;
        private uint _headLba;

        // ── SET FEATURES state (ATA/ATAPI-4 8.37) ───────────────────────────────
        private byte _pioMode;
        private bool _revertToDefaults;

        /// <summary>
        /// How many channel clocks (<see cref="AtaBus.ClockHz"/>) the drive stays busy after a
        /// command is written, and again after the last word of a command packet, before it
        /// carries the command out: the same 20 clocks (200 microseconds) as the disk,
        /// <see cref="AtaDevice.CommandBusyClocks"/>.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model. The standards give no busy time for
        /// a packet command; the disk's value is used so that every drive on the channel keeps
        /// the same timing. It fits inside the 3 ms that IDENTIFY PACKET DEVICE word 0
        /// promises for DRQ after the PACKET command (ATA/ATAPI-4 8.13.9, DRQ type 00b).
        /// </remarks>
        public const int CommandBusyClocks = AtaDevice.CommandBusyClocks;

        /// <summary>
        /// The model number in IDENTIFY PACKET DEVICE words 27-46.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string ModelNumber = "RetroCore ATAPI CD-ROM";

        /// <summary>
        /// The serial number in IDENTIFY PACKET DEVICE words 10-19.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string SerialNumber = "RC-CDROM-0001";

        /// <summary>
        /// The firmware revision in IDENTIFY PACKET DEVICE words 23-26.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string FirmwareRevision = "1.0";

        /// <summary>
        /// The vendor identification in INQUIRY data bytes 8-15.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string InquiryVendor = "RETROCOR";

        /// <summary>
        /// The product identification in INQUIRY data bytes 16-31.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string InquiryProduct = "ATAPI CD-ROM";

        /// <summary>
        /// The product revision level in INQUIRY data bytes 32-35.
        /// </summary>
        /// <remarks>
        /// Not from the standard: chosen for this model.
        /// </remarks>
        public const string InquiryRevision = "1.0";

        // A command packet is 12 bytes: IDENTIFY PACKET DEVICE word 0 bits 1-0 = 00b
        // (ATA/ATAPI-4 8.13.9; SFF-8020i rev 2.6 section 7.1.7.1).
        private const int PacketSize = 12;

        // User data of one CD-ROM Mode 1 sector (SFF-8020i rev 2.6 Figure 11).
        private const int UserDataSize = 2048;

        // A whole CD sector: sync, header and the rest (SFF-8020i rev 2.6 Figure 11).
        private const int RawSectorSize = 2352;

        // Largest unit: a whole 2352-byte sector plus 294 C2 bytes plus the block error byte
        // and its pad (SFF-8020i rev 2.6 Table 96 and Table 99, "Repeat All Above and Add" 296).
        private const int UnitBufferSize = RawSectorSize + 296;

        // The fastest read speed, 706 KB/s (4X; 1X is 176 KB/s, SFF-8020i rev 2.6 Table 69),
        // and the slowest a host may ask for, 1X (section 10.8.23: "If the speed selected is
        // less than 1x, then the drive shall reject the command"). Not from the standard: the
        // 4X top speed is chosen for this model; data moves at the model's own pace whatever
        // the speed says.
        private const int MaxReadSpeed = 706;
        private const int MinReadSpeed = 176;

        // C2 error pointers: one bit per byte of the 2352-byte sector = 294 bytes; with the
        // block error byte and its pad, 296 bytes (SFF-8020i rev 2.6 Table 96).
        private const int C2Bytes = 294;
        private const int C2AndBlockErrorBytes = 296;

        // MSF addressing: 75 frames a second, 60 seconds a minute, and logical block 0 at
        // MSF 00:02:00, 150 frames in (SFF-8020i rev 2.6 section 8.2; MSF fields are binary, section 8.6).
        private const int FramesPerSecond = 75;
        private const int FramesPerMinute = 75 * 60;
        private const int Lba0Frames = 150;

        // The M field of an MSF address is one byte (SFF-8020i rev 2.6 Table 27), so the
        // lead-out of a disc must start before minute 256. Not from the standard: the limit
        // is only the width of the field.
        private const uint MaxFrames = (255u * FramesPerMinute) + (59u * FramesPerSecond) + 74u;

        // ATA commands a packet device knows (ATA/ATAPI-4 6.3.2 and section 8).
        private const byte CmdNop = 0x00;
        private const byte CmdDeviceReset = 0x08;
        private const byte CmdReadSectors = 0x20;
        private const byte CmdReadSectorsNoRetry = 0x21;
        private const byte CmdExecuteDeviceDiagnostic = 0x90;
        private const byte CmdPacket = 0xA0;
        private const byte CmdIdentifyPacketDevice = 0xA1;
        private const byte CmdIdentifyDevice = 0xEC;
        private const byte CmdSetFeatures = 0xEF;

        // Interrupt Reason register values: bit 0 C/D, bit 1 I/O, bit 2 REL
        // (ATA/ATAPI-4 7.13; SFF-8020i rev 2.6 Table 15).
        private const byte ReasonCommandPacket = 0x01; // C/D=1, I/O=0
        private const byte ReasonDataToHost = 0x02;    // C/D=0, I/O=1
        private const byte ReasonDataFromHost = 0x00;  // C/D=0, I/O=0
        private const byte ReasonCompletion = 0x03;    // C/D=1, I/O=1

        // Sense keys (SFF-8020i rev 2.6 Table 140).
        private const byte SenseNotReady = 0x02;
        private const byte SenseIllegalRequest = 0x05;
        private const byte SenseUnitAttention = 0x06;

        // Additional sense codes (SFF-8020i rev 2.6 Table 141).
        private const byte AscParameterListLengthError = 0x1A;
        private const byte AscInvalidCommandOperationCode = 0x20;
        private const byte AscLbaOutOfRange = 0x21;
        private const byte AscInvalidFieldInCommandPacket = 0x24;
        private const byte AscInvalidFieldInParameterList = 0x26;
        private const byte AscNotReadyToReadyTransition = 0x28;
        private const byte AscPowerOnReset = 0x29;
        private const byte AscSavingParametersNotSupported = 0x39;
        private const byte AscMediumNotPresent = 0x3A;
        private const byte AscMediaRemovalPrevented = 0x53;
        private const byte AscEndOfUserArea = 0x63;
        private const byte AscIllegalModeForThisTrack = 0x64;

        /// <summary>
        /// Make a CD-ROM drive at channel position <paramref name="deviceId"/>, with no disc
        /// in it and the tray closed, in its power-on state.
        /// </summary>
        /// <param name="deviceId">
        /// Channel position: 0 (master) or 1 (slave).
        /// </param>
        public AtapiCdRomDevice(int deviceId)
            : base(deviceId)
        {
            Reset();
        }

        /// <summary>
        /// The Status register: BSY, DRDY, DSC (bit 4), DRQ and CHK (bit 0), as SFF-8020i rev
        /// 2.6 Table 11 gives them for a packet device. While BSY is set the other bits read 0.
        /// </summary>
        /// <remarks>
        /// ATA/ATAPI-4 7.15.6.1: while BSY is set the other bits of the register are not valid.
        /// Not from the standard: showing them as 0 is chosen for this model.
        /// </remarks>
        public override AtaStatus StatusRegister => (AtaStatus)StatusByte();

        /// <summary>
        /// <c>true</c> while the drive is asserting INTRQ; reading the Status register clears it.
        /// </summary>
        public override bool InterruptPending => _interrupt;

        /// <summary>
        /// <c>true</c> while the drive is busy with a command, or a command packet, that it has
        /// not carried out yet.
        /// </summary>
        public override bool CommandBusy => _busyClocksLeft != 0;

        /// <inheritdoc/>
        internal override int BusyClocksLeft => _busyClocksLeft;

        /// <summary>
        /// The disc in the drive, or <c>null</c> when the drive is empty.
        /// </summary>
        public ICdRomMedium? Medium => _medium;

        /// <summary>
        /// <c>true</c> while the host has locked the disc in with PREVENT/ALLOW MEDIUM REMOVAL
        /// (SFF-8020i rev 2.6 section 10.8.11). Only an allow command or a hard reset ends it.
        /// </summary>
        public bool MediumRemovalPrevented => _preventRemoval;

        /// <summary>
        /// <c>true</c> while the tray is open: after an eject, until a disc is inserted or the
        /// host closes the tray with START/STOP UNIT.
        /// </summary>
        public bool TrayOpen => _trayOpen;

        /// <summary>
        /// <c>true</c> while the disc is spinning. START/STOP UNIT with Start = 0 stops it, and
        /// any read spins it up again (SFF-8020i rev 2.6 section 8.5).
        /// </summary>
        public bool DiscSpinning => _spinning;

        /// <summary>
        /// Put a disc in the drive. The tray closes, and the next packet command other than
        /// INQUIRY or REQUEST SENSE reports UNIT ATTENTION / NOT READY TO READY TRANSITION
        /// (SFF-8020i rev 2.6 Table 141, ASC 28h).
        /// </summary>
        /// <param name="medium">
        /// The disc image. Its track list is read once, here.
        /// </param>
        /// <remarks>
        /// A locked drive still takes a disc: this drive reports the Prevent/Allow jumper as
        /// present (capabilities page byte 6 bit 2 = 0), and SFF-8020i rev 2.6 section 10.8.6.4
        /// says that then "locking the drive with the Prevent/Allow Command shall NOT prevent
        /// the insertion of media".
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// A disc is already in the drive; eject it first.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// The image has no blocks, or more blocks than an MSF address can reach, or its
        /// tracks do not follow each other from block 0 to the lead-out with numbers that
        /// count up by one.
        /// </exception>
        public void InsertMedium(ICdRomMedium medium)
        {
            ArgumentNullException.ThrowIfNull(medium);
            if (_medium != null)
            {
                throw new InvalidOperationException("The CD-ROM drive already holds a disc; eject it first.");
            }
            uint blocks = medium.BlockCount;
            if (blocks == 0 || (ulong)blocks + Lba0Frames > MaxFrames)
            {
                throw new ArgumentException(
                    "A CD image must hold between 1 and " + (MaxFrames - Lba0Frames) + " blocks; this one holds " + blocks + ".",
                    nameof(medium));
            }
            _tracks = ReadTrackList(medium);
            _trackHint = 0;
            _medium = medium;
            _trayOpen = false;
            // SFF-8020i rev 2.6 section 8.5: "The drive shall spin up and make the disc ready
            // for media accesses when a new disc is detected."
            _spinning = true;
            _headLba = 0;
            PostUnitAttention(AscNotReadyToReadyTransition);
        }

        /// <summary>
        /// Press the eject button: the tray opens and the disc, if any, comes out.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the tray opened; <c>false</c> when the host has locked the disc in
        /// (SFF-8020i rev 2.6 Table 84, "Manual Eject ... Locked: No operation occurs"), or
        /// while a command is running.
        /// </returns>
        /// <remarks>
        /// Not from the standard: refusing the button while a command runs is chosen for this
        /// model, so that a transfer never loses its disc half way.
        /// </remarks>
        public bool EjectMedium()
        {
            if (_preventRemoval || _busyClocksLeft != 0 || _phase != Phase.Idle)
            {
                return false;
            }
            RemoveDisc();
            return true;
        }

        /// <summary>
        /// Power-on or hardware reset: any command is dropped and the drive leaves the packet
        /// signature in the task file (ATA/ATAPI-4 9.1, 9.2; SFF-8020i rev 2.6 section 6.1.1).
        /// </summary>
        /// <remarks>
        /// The mode pages go back to their default values, a lock set by PREVENT/ALLOW MEDIUM
        /// REMOVAL is released (SFF-8020i rev 2.6 section 10.8.11 item 2), and the next packet
        /// command reports UNIT ATTENTION / POWER ON, RESET OR BUS DEVICE RESET OCCURRED. That
        /// replaces a medium-change unit attention still waiting, so the host is told once.
        /// A disc in the drive stays in.
        /// </remarks>
        public override void Reset()
        {
            StopCommand();
            _inSoftReset = false;
            _features = 0;
            LoadSignature(0x00);
            // SFF-8020i rev 2.6 section 6.1.1 step 5: "Error = 01h", "Status = 00h".
            _error = 0x01;
            _busy = false;
            _drdy = false;
            _dsc = false;
            _drq = false;
            _chk = false;
            _interrupt = false;

            ClearSense();
            PostUnitAttention(AscPowerOnReset);
            _preventRemoval = false;
            _pioMode = 0;
            _revertToDefaults = false;
            ResetModePages();
            _readSpeed = MaxReadSpeed;
            _spinning = _medium != null;
            _headLba = 0;
        }

        /// <summary>
        /// Enter the software-reset state: BSY is set for as long as the host holds SRST, and
        /// any command is stopped (ATA/ATAPI-4 9.3.1 c; SFF-8020i rev 2.6 section 6.3 item 6).
        /// </summary>
        public override void BeginSoftReset()
        {
            StopCommand();
            _inSoftReset = true;
            _busy = true;
            _interrupt = false;
        }

        /// <summary>
        /// Complete a software reset (the SRST falling edge): the drive leaves the packet
        /// signature, Error 01h, and DRDY clear (ATA/ATAPI-4 9.3.1; SFF-8020i rev 2.6 section 6.3).
        /// </summary>
        /// <remarks>
        /// A software reset keeps the mode pages, the lock and any pending unit attention, and
        /// posts no unit attention of its own (SFF-8020i rev 2.6 section 6.3). The transfer
        /// mode set by SET FEATURES goes back to its default only if the host enabled
        /// reverting to defaults (SET FEATURES CCh; ATA/ATAPI-4 8.37.16). Bit 4 (DSC) keeps its
        /// value (SFF-8020i rev 2.6 section 6.3 step 2, "Status = 00h or 10h").
        /// </remarks>
        public override void SoftReset()
        {
            StopCommand();
            _inSoftReset = false;
            LoadSignature(0x00);
            _error = 0x01;
            _busy = false;
            // ATA/ATAPI-4 9.3.1 m 2: a packet device shall not set DRDY after a reset.
            _drdy = false;
            _drq = false;
            _chk = false;
            _interrupt = false;
            if (_revertToDefaults)
            {
                _pioMode = 0;
            }
        }

        /// <summary>
        /// Let <paramref name="clocks"/> channel clocks pass: a command or command packet the
        /// drive is busy with is carried out once its busy time is over.
        /// </summary>
        /// <param name="clocks">
        /// The number of channel clocks that passed, 1 or more.
        /// </param>
        internal override void ClockCommand(long clocks)
        {
            if (_busyClocksLeft == 0)
            {
                return;
            }
            if (clocks < _busyClocksLeft)
            {
                _busyClocksLeft -= (int)clocks;
                return;
            }
            _busyClocksLeft = 0;
            BusyAction action = _busyAction;
            _busyAction = BusyAction.None;
            switch (action)
            {
                case BusyAction.AtaCommand:
                    RunAtaCommand(_busyCommand);
                    break;
                case BusyAction.AbortCommand:
                    AbortAtaCommand();
                    break;
                case BusyAction.DeviceReset:
                    RunDeviceReset();
                    break;
                case BusyAction.PacketCommand:
                    ExecutePacket();
                    break;
                default:
                    throw new InvalidOperationException("The CD-ROM drive was busy with no command.");
            }
        }

        /// <summary>
        /// Read a task-file register. Sector Count reads as the Interrupt Reason register and
        /// Cylinder Low / High as the Byte Count register. Reading Status clears INTRQ.
        /// </summary>
        /// <param name="register">
        /// The register to read.
        /// </param>
        /// <returns>
        /// The register byte.
        /// </returns>
        internal override byte ReadRegister(AtaRegister register)
        {
            switch (register)
            {
                case AtaRegister.Error:
                    return _error;
                case AtaRegister.SectorCount:
                    return _sectorCount;
                case AtaRegister.LbaLow:
                    return _sectorNumber;
                case AtaRegister.LbaMid:
                    return _cylinderLow;
                case AtaRegister.LbaHigh:
                    return _cylinderHigh;
                case AtaRegister.DriveHead:
                    return _driveHead;
                case AtaRegister.Status:
                    // ATA/ATAPI-4 5.2.9: reading the Status register clears a pending interrupt.
                    _interrupt = false;
                    return StatusByte();
                default:
                    // The data port is 16 bits wide and is read through ReadDataWord.
                    return 0xFF;
            }
        }

        /// <summary>
        /// Read the Alternate Status register: the Status register without clearing INTRQ.
        /// </summary>
        /// <returns>
        /// The Status byte.
        /// </returns>
        internal override byte ReadAltStatus() => StatusByte();

        /// <summary>
        /// Write a task-file register; a write to Command starts an ATA command.
        /// </summary>
        /// <param name="register">
        /// The register to write.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        internal override void WriteRegister(AtaRegister register, byte value)
        {
            if (_busy && register != AtaRegister.Command)
            {
                // ATA/ATAPI-4 7.15.6.1: while BSY is set the device has control of the Command
                // Block registers and ignores the host's writes to them (a write to Command is
                // sorted out in WriteCommand, which still takes DEVICE RESET).
                return;
            }
            switch (register)
            {
                case AtaRegister.Features:
                    _features = value;
                    break;
                case AtaRegister.SectorCount:
                    _sectorCount = value;
                    break;
                case AtaRegister.LbaLow:
                    _sectorNumber = value;
                    break;
                case AtaRegister.LbaMid:
                    _cylinderLow = value;
                    break;
                case AtaRegister.LbaHigh:
                    _cylinderHigh = value;
                    break;
                case AtaRegister.DriveHead:
                    _driveHead = value;
                    break;
                case AtaRegister.Command:
                    WriteCommand(value);
                    break;
                default:
                    break;
            }
        }

        /// <summary>
        /// Read the next data word of a data-in transfer: the IDENTIFY PACKET DEVICE block, or
        /// a DRQ block of a packet command.
        /// </summary>
        /// <returns>
        /// The data word, first byte in the low half; <c>0xFFFF</c> when the drive is not
        /// sending data.
        /// </returns>
        /// <remarks>
        /// When the last block of a command holds an odd number of bytes, the last word carries
        /// the last byte in its low half and 00h in its high half. ATA/ATAPI-4 8.21.5.2 leaves
        /// that pad byte undefined; not from the standard: 00h is chosen for this model.
        /// </remarks>
        internal override ushort ReadDataWord()
        {
            if (_phase == Phase.IdentifyIn)
            {
                ushort id = (ushort)(_unit[_unitPos] | (_unit[_unitPos + 1] << 8));
                _unitPos += 2;
                if (_unitPos >= _unitLength)
                {
                    // ATA/ATAPI-4 8.13.5: after the last word DRQ is cleared; a PIO data-in
                    // command posts no interrupt after its data.
                    _phase = Phase.Idle;
                    _drq = false;
                }
                return id;
            }
            if (_phase != Phase.DataIn)
            {
                return 0xFFFF;
            }

            int lo = NextDataInByte();
            int hi = 0;
            if (_blockLeft > 0)
            {
                hi = NextDataInByte();
            }
            if (_blockLeft == 0)
            {
                if (_bytesLeft == 0)
                {
                    EndDataIn();
                }
                else
                {
                    StartBlock(dataIn: true);
                }
            }
            return (ushort)(lo | (hi << 8));
        }

        /// <summary>
        /// The word <see cref="ReadDataWord"/> would return, without moving the transfer on.
        /// </summary>
        /// <returns>
        /// The data word, or <c>0xFFFF</c> when the drive is not sending data, or when the
        /// next word is in a sector that has not been read from the disc yet (a peek does not
        /// read the disc).
        /// </returns>
        internal override ushort PeekDataWord()
        {
            if (_phase != Phase.IdentifyIn && _phase != Phase.DataIn)
            {
                return 0xFFFF;
            }
            if (_unitPos >= _unitLength)
            {
                return 0xFFFF;
            }
            int lo = _unit[_unitPos];
            int hi = 0;
            bool secondByte = _phase == Phase.IdentifyIn || _blockLeft > 1;
            if (secondByte)
            {
                if (_unitPos + 1 >= _unitLength)
                {
                    return 0xFFFF;
                }
                hi = _unit[_unitPos + 1];
            }
            return (ushort)(lo | (hi << 8));
        }

        /// <summary>
        /// Take the next data word from the host: a word of the command packet, or of a
        /// data-out transfer (the MODE SELECT parameter list). Ignored at any other time.
        /// </summary>
        /// <param name="value">
        /// The data word, first byte in the low half.
        /// </param>
        internal override void WriteDataWord(ushort value)
        {
            if (_phase == Phase.CommandPacket)
            {
                int at = _packetWords * 2;
                _packet[at] = (byte)value;
                _packet[at + 1] = (byte)(value >> 8);
                _packetWords++;
                if (_packetWords == PacketSize / 2)
                {
                    // ATA/ATAPI-4 9.11 and SFF-8020i rev 2.6 section 5.8: after the last word
                    // of the packet the device sets BSY and clears DRQ, then runs the command.
                    _phase = Phase.Idle;
                    _drq = false;
                    StartBusy(BusyAction.PacketCommand, CmdPacket);
                }
                return;
            }
            if (_phase != Phase.DataOut)
            {
                return;
            }

            StoreDataOutByte((byte)value);
            if (_blockLeft > 0)
            {
                StoreDataOutByte((byte)(value >> 8));
            }
            if (_blockLeft == 0)
            {
                if (_bytesLeft == 0)
                {
                    _phase = Phase.Idle;
                    _drq = false;
                    FinishModeSelect();
                }
                else
                {
                    StartBlock(dataIn: false);
                }
            }
        }

        // ── ATA command layer ───────────────────────────────────────────────────

        private void WriteCommand(byte command)
        {
            if (_inSoftReset)
            {
                // The drive is held in reset by SRST; it takes no command until SRST is cleared.
                return;
            }
            if (command == CmdDeviceReset)
            {
                // ATA/ATAPI-4 8.7 and 9.4: DEVICE RESET is taken even while BSY or DRQ is set,
                // and stops the command in progress.
                StopCommand();
                StartBusy(BusyAction.DeviceReset, command);
                return;
            }
            if (_busy)
            {
                // ATA/ATAPI-4 7.15.6.1: while BSY is set "a write to a Command Block register
                // by the host shall be ignored by the device except for writing DEVICE RESET
                // command".
                return;
            }
            if (_phase != Phase.Idle)
            {
                // DRQ is set, so BSY is clear and the write reaches the drive.
                // SFF-8020i rev 2.6 section 5.6: "When a new ATA command is written to the
                // Command Register, before a command has completed, the executing command
                // stops execution and the new command is aborted with an Aborted Command
                // error." A PACKET command written here is aborted the same way ("New ATAPI
                // packet commands received while a previous packet command is still executing
                // shall cause both commands to be aborted").
                StopCommand();
                StartBusy(BusyAction.AbortCommand, command);
                return;
            }
            StartBusy(BusyAction.AtaCommand, command);
        }

        private void StartBusy(BusyAction action, byte command)
        {
            _busyAction = action;
            _busyCommand = command;
            _busyClocksLeft = CommandBusyClocks;
            _busy = true;
            _drq = false;
            // ATA/ATAPI-4 5.2.9: writing the Command register clears a pending interrupt.
            _interrupt = false;
        }

        private void RunAtaCommand(byte command)
        {
            _busy = false;
            switch (command)
            {
                case CmdPacket:
                    AcceptPacketCommand();
                    break;
                case CmdIdentifyPacketDevice:
                    RunIdentifyPacketDevice();
                    break;
                case CmdExecuteDeviceDiagnostic:
                    RunExecuteDeviceDiagnostic();
                    break;
                case CmdSetFeatures:
                    RunSetFeatures();
                    break;
                case CmdIdentifyDevice:
                case CmdReadSectors:
                case CmdReadSectorsNoRetry:
                    // ATA/ATAPI-4 8.12.5 (IDENTIFY DEVICE), 8.27.5 (READ SECTOR(S)) and 9.1: a device
                    // that implements the PACKET command feature set shall abort the command
                    // and put the signature in the task file, so a host that tries a disk
                    // command finds out what answered (ATA/ATAPI-4 9.1).
                    LoadSignature((byte)(_driveHead & 0x10));
                    AbortAtaCommand();
                    break;
                case CmdNop:
                    // ATA/ATAPI-4 8.20.6 and 8.20.8: NOP is always aborted (subcommand 00h) and the
                    // registers other than Error and Status are left as the host wrote them.
                    AbortAtaCommand();
                    break;
                default:
                    // Every other command: the prohibited ones (ATA/ATAPI-4 6.3.2 lists the
                    // commands a packet device shall not take), the optional ones this drive
                    // does not have (FLUSH CACHE, the power management commands, SERVICE, which
                    // needs overlap), and any unknown code: aborted (ATA/ATAPI-4 6.5.1).
                    AbortAtaCommand();
                    break;
            }
        }

        // Aborted ATA command: ABRT in Error, ERR in Status, interrupt (ATA/ATAPI-4 6.5.1).
        // DRDY is left as it was: a packet device sets DRDY only on PACKET and IDENTIFY
        // PACKET DEVICE (ATA/ATAPI-4 9.1).
        private void AbortAtaCommand()
        {
            _busy = false;
            _drq = false;
            _phase = Phase.Idle;
            _error = 0x04;
            _chk = true;
            _interrupt = true;
        }

        private void AcceptPacketCommand()
        {
            // ATA/ATAPI-4 8.21.4: the Features register holds the DMA (bit 0) and OVL (bit 1)
            // bits, and the Byte Count register the byte count limit, for this command.
            _packetFeatures = _features;
            _byteCountLimit = _cylinderLow | (_cylinderHigh << 8);
            _packetWords = 0;
            _phase = Phase.CommandPacket;
            // ATA/ATAPI-4 8.21.5.1: ready for the packet: C/D = 1, I/O = 0, REL = 0, DRQ = 1,
            // BSY = 0, CHK = 0. IDENTIFY PACKET DEVICE word 0 bits 6-5 = 00b, so the drive sets
            // DRQ with no interrupt (ATA/ATAPI-4 8.13.9).
            _sectorCount = ReasonCommandPacket;
            _chk = false;
            _busy = false;
            _drq = true;
        }

        private void RunIdentifyPacketDevice()
        {
            BuildIdentifyPacketDevice(_unit.AsSpan(0, 512));
            _unitLength = 512;
            _unitPos = 0;
            _phase = Phase.IdentifyIn;
            // ATA/ATAPI-4 8.13.5 and 9.7 (PIO data in): DRQ set, BSY clear, INTRQ asserted
            // with the data. IDENTIFY PACKET DEVICE sets DRDY (ATA/ATAPI-4 9.1).
            _busy = false;
            _chk = false;
            _drdy = true;
            _drq = true;
            _interrupt = true;
        }

        private void RunExecuteDeviceDiagnostic()
        {
            // ATA/ATAPI-4 9.5: the device runs its diagnostic, leaves the signature, and posts
            // the result in the Error register: 01h, device passed (and, for device 0, no
            // device 1 failed: this drive does not see the other device, see the remarks of
            // AtaBus, which sends the command to the selected device only).
            StopCommand();
            LoadSignature(0x00);
            _error = 0x01;
            // ATA/ATAPI-4 9.5.1 i and k: bits 5, 4, 3, 2 and 0 cleared, DRDY not set.
            _busy = false;
            _drdy = false;
            _dsc = false;
            _drq = false;
            _chk = false;
            // ATA/ATAPI-4 9.4 e (referred to by 9.5): the diagnostic has the effect of a
            // reset on the drive's settings. The mode pages go back to their defaults, and so
            // a unit attention is posted for the reset. The unit attention is an inference
            // from that text: neither standard names it for this command.
            ResetModePages();
            PostUnitAttention(AscPowerOnReset);
            // ATA/ATAPI-4 9.5.1 l: device 0 asserts INTRQ; 9.5.2: device 1 does not.
            _interrupt = DeviceId == 0;
        }

        private void RunDeviceReset()
        {
            // ATA/ATAPI-4 9.4 and SFF-8020i rev 2.6 section 6.2: signature, Error 01h (bit 7
            // clear), BSY clear, DRDY not set, no interrupt. The DEV bit of the Device/Head
            // register is kept so the host still selects this device. Bit 4 keeps its value
            // (ATA/ATAPI-4 9.4 h). No unit attention, no mode change.
            StopCommand();
            LoadSignature((byte)(_driveHead & 0x10));
            _error = 0x01;
            _busy = false;
            _drdy = false;
            _drq = false;
            _chk = false;
            _interrupt = false;
        }

        private void RunSetFeatures()
        {
            // ATA/ATAPI-4 8.37. Features register = subcommand.
            bool ok;
            switch (_features)
            {
                case 0x03:
                    ok = SetTransferMode(_sectorCount);
                    break;
                case 0x66:
                    // Disable reverting to power-on defaults (ATA/ATAPI-4 8.37.16, Table 19).
                    _revertToDefaults = false;
                    ok = true;
                    break;
                case 0xCC:
                    // Enable reverting to power-on defaults.
                    _revertToDefaults = true;
                    ok = true;
                    break;
                default:
                    // Write cache, look-ahead, release / service interrupts, the address
                    // offset, media status notification and every vendor or unknown code:
                    // not supported, aborted (ATA/ATAPI-4 8.37.6).
                    ok = false;
                    break;
            }
            if (!ok)
            {
                AbortAtaCommand();
                return;
            }
            // ATA/ATAPI-4 8.37.6 normal outputs: ERR clear, interrupt. DRDY is left as it was
            // (ATA/ATAPI-4 9.1; see AbortAtaCommand).
            _busy = false;
            _chk = false;
            _interrupt = true;
        }

        private bool SetTransferMode(byte mode)
        {
            // ATA/ATAPI-4 8.37.10 Table 20: Sector Count bits 7-3 = transfer type, bits 2-0 = mode.
            //   00000 000 = PIO default mode          -> taken
            //   00000 001 = PIO default, IORDY off    -> aborted: IORDY cannot be switched off
            //   00001 nnn = PIO flow control mode nnn -> taken for modes 0 to 2 (word 51)
            //   00010 nnn, 00100 nnn, 01000 nnn       -> DMA modes: aborted, the drive has no DMA
            if (mode == 0x00)
            {
                _pioMode = 0;
                return true;
            }
            if ((mode & 0xF8) == 0x08 && (mode & 0x07) <= 2)
            {
                // The mode is stored only: data moves at the model's speed whatever it is.
                _pioMode = (byte)(mode & 0x07);
                return true;
            }
            return false;
        }

        private void BuildIdentifyPacketDevice(Span<byte> id)
        {
            id.Clear();

            // Word 0 (ATA/ATAPI-4 8.13.9; SFF-8020i rev 2.6 section 7.1.7.1):
            //   bits 15-14 = 10b  ATAPI device
            //   bits 12-8  = 05h  CD-ROM device
            //   bit 7      = 1    removable media
            //   bits 6-5   = 00b  DRQ within 3 ms of the PACKET command
            //   bits 1-0   = 00b  12-byte command packet
            PutWord(id, 0, 0x8580);
            PutString(id, 10, 10, SerialNumber);
            PutString(id, 23, 4, FirmwareRevision);
            PutString(id, 27, 20, ModelNumber);
            // Word 49 (ATA/ATAPI-4 8.13.16): bit 9 LBA supported (shall be set for a packet
            // device); bit 8 DMA, bit 10 IORDY may be disabled, bit 11 IORDY supported, bit 13
            // overlap and bit 14 command queuing are all 0: none of them is supported.
            PutWord(id, 49, 0x0200);
            // Word 51 (ATA/ATAPI-4 8.13.18): PIO data transfer cycle timing mode 2 in bits 15-8.
            // Not from the standard: mode 2 is chosen for this model.
            PutWord(id, 51, 0x0200);
            // Word 53 = 0: words 64-70 and 88 are not valid (no advanced PIO timing, no DMA).
            // Word 80 (ATA/ATAPI-4 8.13.34): bit 4 = ATA/ATAPI-4 supported.
            PutWord(id, 80, 0x0010);
            // Word 81 = 0: ATA/ATAPI-4 Table 12 has no minor version code for revision 18.
            // Word 82 (ATA/ATAPI-4 8.13.36 and 8.12.45): bit 14 NOP, bit 9 DEVICE RESET, bit 4 PACKET.
            PutWord(id, 82, 0x4210);
            // Words 83 and 84: bit 14 set, bit 15 clear, so the words are valid (8.13.36, 8.12.45).
            PutWord(id, 83, 0x4000);
            PutWord(id, 84, 0x4000);
            // Word 85 (8.13.37, 8.12.46): the same features enabled as word 82 lists. Word 86 = 0.
            PutWord(id, 85, 0x4210);
            // Word 87 (8.13.37, 8.12.46): bit 14 set, bit 15 clear.
            PutWord(id, 87, 0x4000);
            // Every other word is 0. Words 73-74 hold the ATAPI version in SFF-8020i rev 2.6
            // sections 7.1.7.18-19, but ATA/ATAPI-4 Table 13 makes them reserved and puts the
            // version in words 80-81; this drive follows ATA/ATAPI-4.
        }

        // ── Packet protocol plumbing (ATA/ATAPI-4 8.21, 9.11; SFF-8020i rev 2.6 5.8-5.13) ──

        // Start a data-in transfer of `total` bytes, already prepared as the data source.
        private void BeginDataIn(long total)
        {
            if (total == 0)
            {
                CompletePacket();
                return;
            }
            if (!DataTransferAllowed())
            {
                return;
            }
            _phase = Phase.DataIn;
            _bytesLeft = total;
            StartBlock(dataIn: true);
        }

        private void BeginDataOut(int total)
        {
            if (!DataTransferAllowed())
            {
                return;
            }
            _phase = Phase.DataOut;
            _outLength = total;
            _outPos = 0;
            _bytesLeft = total;
            StartBlock(dataIn: false);
        }

        // ATA/ATAPI-4 8.21.4: with the DMA bit set the data would move by DMA, which this
        // drive does not have. The byte count limit rules: "the byte count limit shall not be
        // zero" when there is data to move; a limit that cannot hold one even block when more
        // data follows (a limit of 1) gives the same. Both abort the command (ABRT, no sense
        // key: the standard names none).
        private bool DataTransferAllowed()
        {
            int limit = EffectiveByteCountLimit();
            if ((_packetFeatures & 0x01) != 0 || limit == 0)
            {
                AbortPacket();
                return false;
            }
            return true;
        }

        // ATA/ATAPI-4 8.21.4 rule 4: a byte count limit of FFFFh is taken as FFFEh.
        private int EffectiveByteCountLimit() => _byteCountLimit == 0xFFFF ? 0xFFFE : _byteCountLimit;

        // Set up the next DRQ block and tell the host (ATA/ATAPI-4 8.21.5.2 and 8.21.5.3;
        // SFF-8020i rev 2.6 section 5.4):
        //  - a block is the byte count limit or what is left, whichever is less;
        //  - a block that is not the last one is an even number of bytes, so an odd limit is
        //    rounded down (SFF-8020i rev 2.6 section 5.4);
        //  - the block length goes in the Byte Count register, the interrupt reason says the
        //    direction, DRQ is set and INTRQ asserted before each block.
        private void StartBlock(bool dataIn)
        {
            int limit = EffectiveByteCountLimit();
            int block = _bytesLeft < limit ? (int)_bytesLeft : limit;
            if (block < _bytesLeft && (block & 1) != 0)
            {
                block--;
            }
            if (block == 0)
            {
                AbortPacket();
                return;
            }
            _blockLeft = block;
            _cylinderLow = (byte)block;
            _cylinderHigh = (byte)(block >> 8);
            _sectorCount = dataIn ? ReasonDataToHost : ReasonDataFromHost;
            _busy = false;
            _drq = true;
            _interrupt = true;
        }

        private int NextDataInByte()
        {
            if (_unitPos >= _unitLength)
            {
                FillSectorUnit();
            }
            int b = _unit[_unitPos];
            _unitPos++;
            _blockLeft--;
            _bytesLeft--;
            return b;
        }

        // Read the next sector of a read command into the unit buffer: its 2048 bytes of user
        // data (READ (10) / (12)), or the fields READ CD asked for, then the error flag bytes
        // when the host asked for them (READ CD).
        private void FillSectorUnit()
        {
            if (_source != DataSource.Sectors || _medium == null)
            {
                throw new InvalidOperationException("The CD-ROM drive ran out of data in the middle of a transfer.");
            }
            int length = _readCdFlags == 0
                ? ReadUserData(_readLba, _unit)
                : ReadCdFields(_readLba, _readCdFlags, _unit);
            if (_readExtraBytes != 0)
            {
                // SFF-8020i rev 2.6 Table 96: "If the drive does not support the C2 pointers
                // (as reported in the Mode sense Capabilities page) the data returned shall be
                // zero filled." The block error byte (the OR of the C2 bytes) is then 0 too,
                // and its pad byte, which the table leaves undefined, is 0.
                _unit.AsSpan(length, _readExtraBytes).Clear();
            }
            _headLba = _readLba;
            _readLba++;
            _unitLength = length + _readExtraBytes;
            _unitPos = 0;
        }

        private void StoreDataOutByte(byte b)
        {
            _outBuffer[_outPos] = b;
            _outPos++;
            _blockLeft--;
            _bytesLeft--;
        }

        // Response data built in _unit: send min(length, allocation) bytes. SFF-8020i rev 2.6
        // section 10.8.1.2 (and the same rule for every command with an allocation length):
        // the drive stops at the allocation length and does not change the length fields in
        // the data it sends.
        private void SendResponse(int length, int allocation)
        {
            int count = length < allocation ? length : allocation;
            _source = DataSource.Response;
            _unitLength = count;
            _unitPos = 0;
            BeginDataIn(count);
        }

        // Start sending sectors from `lba`: `totalBytes` in all, each sector's fields chosen by
        // `readCdFlags` (0 = the 2048 bytes of user data of READ (10) / (12)) and followed by
        // `extraBytes` error flag bytes.
        private void BeginSectorRead(uint lba, long totalBytes, int readCdFlags, int extraBytes)
        {
            // SFF-8020i rev 2.6 section 8.5: "Any media access that occurs when the drive is
            // not spinning shall spin the drive up and not generate an error."
            _spinning = true;
            _source = DataSource.Sectors;
            _readLba = lba;
            _readCdFlags = readCdFlags;
            _readExtraBytes = extraBytes;
            _unitLength = 0;
            _unitPos = 0;
            BeginDataIn(totalBytes);
        }

        // Arrange for the transfer about to start to end with CHECK CONDITION instead of good
        // status, after its last block (a read that stops part way).
        private void EndTransferWithCheck(byte key, byte asc, bool ili, uint info)
        {
            _endWithCheck = true;
            _endKey = key;
            _endAsc = asc;
            _endIli = ili;
            _endInfo = info;
        }

        // The last byte of a data-in transfer has gone: good status, or the CHECK CONDITION
        // of a read that stopped part way.
        private void EndDataIn()
        {
            if (_endWithCheck)
            {
                _endWithCheck = false;
                CheckCondition(_endKey, _endAsc, 0x00, true, _endInfo, _endIli);
                return;
            }
            CompletePacket();
        }

        // Take the disc out: tray open, nothing spinning, no track list.
        private void RemoveDisc()
        {
            _medium = null;
            _tracks = System.Array.Empty<CdTrack>();
            _trackHint = 0;
            _trayOpen = true;
            _spinning = false;
        }

        // Establish a unit attention condition (SFF-8020i rev 2.6 section 10.6; rev 1.2
        // section 9.6). The drive keeps ONE condition, not a queue: the standard says a drive
        // "may queue unit attention conditions", so keeping one is allowed. Which one is kept:
        //  - a reset (29h) replaces whatever is waiting. A reset tells the host that anything
        //    may have changed, the disc included. The T10 proposal 07-459 for SAM-4 (unit
        //    attention priorities) puts 29h/00h first and says a new condition "should erase
        //    pending unit attention conditions that have lower priority";
        //  - a medium change (28h) is kept only when nothing is waiting: behind a reset it adds
        //    nothing the reset did not already say, and a second 28h is the same condition.
        // Why one and not two: DOS CD drivers of the time (the Windows 95 boot floppy's, UDVD2)
        // accept one unit attention and fail the request on a second one in a row. All the
        // reference implementations checked hold a single condition, never two.
        private void PostUnitAttention(byte asc)
        {
            if (asc == AscPowerOnReset || _unitAttentionAsc == 0)
            {
                _unitAttentionAsc = asc;
            }
        }

        // Command completion (ATA/ATAPI-4 8.21.5.5 and 8.21.6; SFF-8020i rev 2.6 section 5.9):
        // I/O = 1, C/D = 1, BSY = 0, DRQ = 0, DRDY = 1, DSC = 1 (no seek is left running), INTRQ.
        private void CompletePacket()
        {
            _error = 0x00;
            FinishPacket(check: false);
        }

        // CHECK CONDITION: the sense key in Error bits 7-4, CHK in Status, the full sense data
        // kept for REQUEST SENSE (ATA/ATAPI-4 7.11 and 8.21.6; SFF-8020i rev 2.6 Table 12 and
        // section 10.8.20). ABRT is set too when the command code or a command parameter was
        // invalid (ATA/ATAPI-4 8.21.6: "ABRT shall be set to one if the requested command has
        // been command aborted because the command code or a command parameter is invalid").
        private void CheckCondition(byte key, byte asc, byte ascq)
        {
            CheckCondition(key, asc, ascq, false, 0);
        }

        private void CheckCondition(byte key, byte asc, byte ascq, bool infoValid, uint info)
        {
            CheckCondition(key, asc, ascq, infoValid, info, false);
        }

        // `ili`: the Incorrect Length Indicator of the sense data (byte 2 bit 5), which READ
        // (10) / (12) set for a block that is not Mode 1 or Mode 2 Form 1 (SFF-8020i rev 2.6
        // section 10.8.12: "the device shall set the ILI bit in the Request Sense Standard Data
        // and return a ILLEGAL MODE FOR THIS TRACK error").
        private void CheckCondition(byte key, byte asc, byte ascq, bool infoValid, uint info, bool ili)
        {
            _senseKey = key;
            _asc = asc;
            _ascq = ascq;
            _senseInfoValid = infoValid;
            _senseInfo = info;
            _senseIli = ili;
            bool abrt = key == SenseIllegalRequest
                && (asc == AscInvalidCommandOperationCode
                    || asc == AscInvalidFieldInCommandPacket
                    || asc == AscInvalidFieldInParameterList
                    || asc == AscParameterListLengthError
                    || asc == AscSavingParametersNotSupported);
            _error = (byte)((key << 4) | (abrt ? 0x04 : 0x00));
            FinishPacket(check: true);
        }

        // A packet command aborted with ABRT and no sense key (ATA/ATAPI-4 8.21.4).
        private void AbortPacket()
        {
            _error = 0x04;
            FinishPacket(check: true);
        }

        private void FinishPacket(bool check)
        {
            _endWithCheck = false;
            _phase = Phase.Idle;
            _blockLeft = 0;
            _bytesLeft = 0;
            _source = DataSource.None;
            _sectorCount = ReasonCompletion;
            _busy = false;
            _drq = false;
            _drdy = true;
            _dsc = true;
            _chk = check;
            _interrupt = true;
        }

        private void ClearSense()
        {
            _senseKey = 0;
            _asc = 0;
            _ascq = 0;
            _senseInfoValid = false;
            _senseInfo = 0;
            _senseIli = false;
        }

        // Stop whatever the drive was doing: no busy time left, no transfer.
        private void StopCommand()
        {
            _endWithCheck = false;
            _busyAction = BusyAction.None;
            _busyClocksLeft = 0;
            _phase = Phase.Idle;
            _drq = false;
            _blockLeft = 0;
            _bytesLeft = 0;
            _unitLength = 0;
            _unitPos = 0;
            _outLength = 0;
            _outPos = 0;
            _source = DataSource.None;
        }

        // The packet device signature (ATA/ATAPI-4 9.1): Sector Count 01h, Sector Number 01h,
        // Cylinder Low 14h, Cylinder High EBh.
        private void LoadSignature(byte driveHead)
        {
            _sectorCount = 0x01;
            _sectorNumber = 0x01;
            _cylinderLow = 0x14;
            _cylinderHigh = 0xEB;
            _driveHead = driveHead;
        }

        private byte StatusByte()
        {
            if (_busy)
            {
                return 0x80;
            }
            int s = 0;
            if (_drdy)
            {
                s |= 0x40;
            }
            if (_dsc)
            {
                s |= 0x10;
            }
            if (_drq)
            {
                s |= 0x08;
            }
            if (_chk)
            {
                s |= 0x01;
            }
            return (byte)s;
        }

        // A word of the IDENTIFY block, low byte first (the order the data port sends it).
        private static void PutWord(Span<byte> buffer, int wordIndex, ushort value)
        {
            int b = wordIndex << 1;
            buffer[b] = (byte)value;
            buffer[b + 1] = (byte)(value >> 8);
        }

        // An ATA string in the IDENTIFY block: two characters a word, the first in the high
        // byte, padded with spaces (ATA/ATAPI-4 8.13, words 10-19, 23-26 and 27-46).
        private static void PutString(Span<byte> buffer, int wordIndex, int wordLength, string text)
        {
            int chars = wordLength * 2;
            for (int i = 0; i < chars; i++)
            {
                char c = i < text.Length ? text[i] : ' ';
                int b = (wordIndex + (i >> 1)) << 1;
                if ((i & 1) == 0)
                {
                    buffer[b + 1] = (byte)c;
                }
                else
                {
                    buffer[b] = (byte)c;
                }
            }
        }

        private enum BusyAction
        {
            None,
            AtaCommand,
            AbortCommand,
            DeviceReset,
            PacketCommand,
        }

        private enum Phase
        {
            Idle,
            CommandPacket,
            IdentifyIn,
            DataIn,
            DataOut,
        }

        private enum DataSource
        {
            None,
            Response,
            Sectors,
        }
    }
}
