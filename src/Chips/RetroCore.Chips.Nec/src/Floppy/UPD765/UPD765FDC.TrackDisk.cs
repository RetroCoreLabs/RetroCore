//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Storage;

namespace RetroCore.Chips.Nec.Floppy.UPD765
{
    /// <summary>
    /// Says which drive the controller's unit select lines pick.
    /// </summary>
    /// <param name="unit">
    /// The unit number of the command, 0 to 3: the lines US0 and US1.
    /// </param>
    /// <returns>
    /// The number of the drive, 0 to 3.
    /// </returns>
    public delegate int Upd765UnitSelect(int unit);

    // The commands on a disk that keeps its ID fields (IFloppyTrackDisk), and the controller wired with its own
    // lines instead of the adapter of a PC.
    public partial class UPD765FDC
    {
        // ── Fields ───────────────────────────────────────────────────────────────

        // FORMAT A TRACK takes four bytes for each sector; the sector count is one byte.
        private const int FormatIdBytes = 4;

        // Where the four ID bytes start in a sector's ID field: after the sync field and the address mark (see the
        // track layout at IdFieldBytes).
        private const int IdBytesOffset = 12 + 4;

        // True when the controller's own lines are in use: INT and DRQ come straight from the chip and the unit
        // select lines pick the drive. False for the adapter of a PC, whose digital output register does both.
        private bool _ownLines;
        private Upd765UnitSelect? _unitSelect;

        // The disk of the command that is running when it keeps ID fields; null for a plain image and between
        // commands. With it: the drive, the cylinder the head stands on, the side, and the place on the track of the
        // sector being moved.
        private IFloppyTrackDisk? _idDisk;
        private int _idDrive;
        private int _idCylinder;
        private int _idSide;
        private int _idIndex;

        // The ID register: C, H, R and N of the command; R counts up from sector to sector.
        private byte _idC;
        private byte _idH;
        private byte _idR;
        private byte _idN;

        // SK of the command, whether the command is one of the two for deleted data, and whether the command ends
        // after the sector in work because its data mark is the other kind.
        private bool _idSkip;
        private bool _idDeletedCommand;
        private bool _idStopAfterSector;

        // FORMAT A TRACK in work: N, the sector count, gap 3 and the filler byte of the command, the ID bytes taken
        // so far, and when the index hole ends the command.
        private bool _formatting;
        private byte _formatSizeCode;
        private int _formatSectors;
        private byte _formatGap;
        private byte _formatFill;
        private readonly byte[] _formatIds = new byte[256 * FormatIdBytes];
        private int _formatAsked;
        private int _formatTaken;
        private long _formatIndexNs;
        private long _formatEndNs;

        // ── Properties ───────────────────────────────────────────────────────────

        /// <summary>
        /// Gets or sets a value indicating whether a drive with no disk in it gives the write protect signal. The
        /// default is <c>false</c>, the drives of a PC.
        /// </summary>
        /// <remarks>
        /// This is a matter of the drive: its write protect sensor may or may not see an empty drive as a protected
        /// disk. The ROM of the ZX Spectrum +3 needs it of its 3 inch drives: it takes a second drive as connected
        /// when its status shows "ready" or "write protected", and an empty drive is not ready.
        /// </remarks>
        public bool EmptyDriveReadsWriteProtected { get; set; }

        // ── Public methods ───────────────────────────────────────────────────────

        /// <summary>
        /// Wires the controller with its own lines, for a machine that is not a PC: the interrupt and the data request
        /// come straight from the chip, and the unit select lines pick the drive.
        /// </summary>
        /// <remarks>
        /// The adapter of a PC puts a register between the chip and the drives (the digital output register, which
        /// picks the drive and lets the interrupt through). A board without it takes the drive from the chip's pins
        /// US0 and US1 (uPD765 data sheet, NEC, December 1978: "USO, US1 Unit Select"). Call this once, before the
        /// machine runs.
        /// </remarks>
        /// <param name="unitSelect">
        /// Says which drive a unit number picks on this board.
        /// </param>
        public void UseOwnLines(Upd765UnitSelect unitSelect)
        {
            _ownLines = true;
            _unitSelect = unitSelect;
        }

        /// <summary>
        /// Puts a disk that keeps its ID fields into a drive. The drive must be there already (<see cref="InstallDrive"/>).
        /// </summary>
        /// <param name="drive">
        /// The drive, 0 to 3.
        /// </param>
        /// <param name="disk">
        /// The disk.
        /// </param>
        /// <returns>
        /// <c>true</c> when the disk is in; <c>false</c> when there is no such drive.
        /// </returns>
        public bool InsertTrackDisk(int drive, IFloppyTrackDisk disk)
        {
            if (drive < 0 || drive >= _drives.Length || !_drives[drive].Installed) return false;
            _wake?.Invoke();
            _drives[drive].InsertTrackDisk(disk);
            _diskChange[drive] = true;
            return true;
        }

        /// <summary>
        /// Takes a drive away, with the disk that is in it: the opposite of <see cref="InstallDrive"/>. A unit that
        /// reaches no drive gives neither "ready" nor "write protected" in its drive status.
        /// </summary>
        /// <param name="drive">
        /// The drive, 0 to 3.
        /// </param>
        public void RemoveDrive(int drive)
        {
            if (drive < 0 || drive >= _drives.Length || !_drives[drive].Installed) return;
            _wake?.Invoke();
            _drives[drive].EjectMedia();
            _drives[drive].Uninstall();
            _diskChange[drive] = true;
        }

        // ── Private methods ──────────────────────────────────────────────────────

        // The drive a unit number of a command reaches.
        private int DriveOfUnit(int unit) => _unitSelect == null ? unit : _unitSelect(unit) & 3;

        // Whether the command in the command buffer is for a drive whose disk keeps its ID fields.
        private bool CommandIsForTrackDisk()
        {
            byte[] parameters = _commandFifo.ToArray();
            return parameters.Length > 1 && _drives[DriveOfUnit(parameters[1] & 0x03)].TrackDisk != null;
        }

        // Asks the processor or the DMA controller for the next byte of the execution phase, or offers it one.
        //
        // uPD765 data sheet (NEC, December 1978), "Processor Interface": "If the uPD765 is in the NON-DMA Mode, then
        // the receipt of each data byte (if uPD765 is reading data from FDD) is indicated by an Interrupt signal on
        // pin 18 (INT = 1). The generation of a Read signal (RD = 0) will reset the Interrupt as well as output the
        // Data onto the Data Bus. If the processor cannot handle Interrupts fast enough (every 13 us) then it may
        // poll the Main Status Register and then bit D7 (RQM) functions just like the Interrupt signal. If a Write
        // Command is in process then the WR signal performs the reset to the Interrupt signal." In the DMA mode "no
        // Interrupts are generated during the Execution Phase. The uPD765 generates DRQ's".
        private void RequestByte()
        {
            if (!_nonDmaMode)
            {
                UpdateDRQLine(true);
                return;
            }
            if (_writeInProgress || _formatting)
                _msr &= ~MainStatusRegister.DIO;
            else
                _msr |= MainStatusRegister.DIO;
            _msr |= MainStatusRegister.RQM;
            _irqPending = true;
            UpdateIRQLine();
        }

        // The byte of the execution phase has been moved: the request goes down.
        private void ByteMoved()
        {
            if (!_nonDmaMode)
            {
                UpdateDRQLine(false);
                return;
            }
            _msr &= ~MainStatusRegister.RQM;
            _irqPending = false;
            UpdateIRQLine();
        }

        // READ DATA, READ DELETED DATA, WRITE DATA and WRITE DELETED DATA on a disk that keeps its ID fields.
        //
        // uPD765 data sheet (NEC, December 1978), READ DATA: the controller "begins reading ID Address Marks and ID
        // fields. When the current sector number ("R") stored in the ID Register (IDR) compares with the sector
        // number read off the diskette, then the FDC outputs data (from the data field) byte-to-byte"; after a
        // sector "the Sector Number is incremented by one, and the data from the next sector is read". Status
        // register 0, NR: "When the FDD is in the not-ready state and a read or write command is issued, this flag is
        // set. If a read or write command is issued to Side 1 of a single sided drive, then this flag is set." Status
        // register 1, NW: "if the FDC detects a write protect signal from the FDD, then this flag is set."
        private void ExecuteTransferOnTrackDisk(bool write, bool deletedCommand)
        {
            // 0: MT/MF/SK + command; 1: HD/US; 2: C; 3: H; 4: R; 5: N; 6: EOT; 7: GPL; 8: DTL.
            byte[] parameters = _commandFifo.ToArray();
            OnDebugCommand?.Invoke(parameters);
            byte unit = (byte)(parameters[1] & 0x03);
            int side = (parameters[1] >> 2) & 0x01;
            int drive = DriveOfUnit(unit);
            FloppyDrive slot = _drives[drive];

            _selectedDrive = unit;
            _idC = parameters[2];
            _idH = parameters[3];
            _idR = parameters[4];
            _idN = parameters[5];
            _endOfTrack = parameters[6];
            _multiTrack = (parameters[0] & 0x80) != 0;
            _idSkip = (parameters[0] & 0x20) != 0;
            _idDeletedCommand = deletedCommand;
            _idStopAfterSector = false;
            _sectorSizeCode = _idN;

            // "When N = 0, then DTL defines the data length which the FDC must treat as a sector" (data sheet, READ
            // DATA). A DTL of 0 or of more than the 128 bytes such a sector has is taken as 128: the data sheet does
            // not say what the chip does with those.
            byte dataLength = parameters[8];
            _sectorSize = 128 << (_idN & 7);
            if ((_idN & 7) == 0 && dataLength > 0 && dataLength < 128) _sectorSize = dataLength;

            _st0 = (StatusRegister0)unit;
            if (side != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            IFloppyTrackDisk? disk = slot.TrackDisk;
            if (disk == null || !slot.Ready || side >= slot.PhysicalHeads)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.NR;
                EnterErrorResultNow(_idC, _idH, _idR, _idN);
                return;
            }
            if (write && disk.IsWriteProtected)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st1 |= StatusRegister1.NW;
                EnterErrorResultNow(_idC, _idH, _idR, _idN);
                return;
            }

            _idDisk = disk;
            _idDrive = drive;
            _idCylinder = _physicalCylinder[drive];
            _idSide = side;
            BeginExecution(_idC, _idH, _idR);
            long readyAtNs = LoadHead();

            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _bytesTransferred = 0;
            _dmaTransferActive = true;
            _writeInProgress = write;
            FindIdSector(readyAtNs);
        }

        // Looks on the track for the sector the ID register names, and starts its data or the end of the command.
        //
        // What is compared: C, H, R and N of the ID field with the ID register. The data sheet names R in the text
        // of READ DATA and C in the bits WC and BC of status register 2 ("when the contents of C on the medium is
        // different from that stored in the IDR, this flag is set"; BC: "and the content of C is FF"). That H and N
        // are compared too is taken from the ID register holding all four; the data sheet does not say it in words.
        private void FindIdSector(long fromNs)
        {
            IFloppyTrackDisk disk = _idDisk!;
            FloppyDrive slot = _drives[_idDrive];
            int count = disk.SectorCount(_idCylinder, _idSide);
            if (count == 0)
            {
                // Status register 1, MA: "If the FDC cannot detect the ID Address Mark after encountering the index
                // hole twice, then this flag is set."
                _st1 |= StatusRegister1.MAM;
                EndIdTransferAt(NotFoundAtNs(slot, fromNs));
                return;
            }

            int found = -1;
            long foundNs = long.MaxValue;
            bool otherCylinder = false;
            bool badCylinder = false;
            for (int i = 0; i < count; i++)
            {
                FloppySectorId id = disk.SectorId(_idCylinder, _idSide, i);
                if (id.Sector != _idR) continue;
                if (id.Cylinder != _idC)
                {
                    otherCylinder = true;
                    if (id.Cylinder == 0xFF) badCylinder = true;
                    continue;
                }

                // A sector the image marks "no data" is one whose ID field was not found when the image was made.
                if (id.Head != _idH || id.SizeCode != _idN || (id.Status1 & (byte)StatusRegister1.ND) != 0) continue;
                long atNs = NextTimeAtTrackByte(slot, fromNs, IdSectorOffsetBytes(slot, disk, i));
                if (atNs < foundNs)
                {
                    foundNs = atNs;
                    found = i;
                }
            }
            if (found < 0)
            {
                // READ DATA: "If the FDC detects the Index Hole twice without finding the right sector, (indicated in
                // "R"), then the FDC sets the ND (No Data) flag in Status Register 1".
                _st1 |= StatusRegister1.ND;
                if (otherCylinder) _st2 |= StatusRegister2.WC;
                if (badCylinder) _st2 |= StatusRegister2.BC;
                EndIdTransferAt(NotFoundAtNs(slot, fromNs));
                return;
            }

            _idIndex = found;
            FloppySectorId sector = disk.SectorId(_idCylinder, _idSide, found);
            if (HasIdFieldError(sector))
            {
                // A checksum error in the ID field: "If a read error is detected (incorrect CRC in ID field), the
                // FDC sets the DE (Data Error) flag in Status Register 1" (READ DATA, and the same for WRITE DATA).
                _st1 |= StatusRegister1.DE;
                EndIdTransferAt(foundNs + (IdFieldBytes * ByteTimeNs()));
                return;
            }
            if ((sector.Status2 & (byte)StatusRegister2.MD) != 0 && !_writeInProgress)
            {
                // Status register 1, MA: "If the FDC cannot detect the Data Address Mark or Deleted Data Address
                // Mark, this flag is set. Also at the same time, the MD (Missing Address Mark in Data Field) of
                // Status Register 2 is set."
                _st1 |= StatusRegister1.MAM;
                _st2 |= StatusRegister2.MD;
                EndIdTransferAt(foundNs + (DataFieldOffsetBytes * ByteTimeNs()));
                return;
            }

            if (!_writeInProgress)
            {
                bool deleted = (sector.Status2 & (byte)StatusRegister2.CM) != 0;
                if (deleted != _idDeletedCommand)
                {
                    // READ DATA: "If the FDC reads a Deleted Data Address Mark off the diskette, and the SK bit ... is
                    // not set (SK = 0), then the FDC sets the CM (Control Mark) flag in Status Register 2 to a 1
                    // (high), and terminates the Read Data Command, after reading all the data in the Sector. If
                    // SK = 1, the FDC skips the sector with the Deleted Data Address Mark and reads the next sector."
                    // READ DELETED DATA is the same with the two kinds of mark the other way round.
                    if (_idSkip)
                    {
                        long passedNs = foundNs + ((DataFieldOffsetBytes + sector.Size + DataCrcBytes) * ByteTimeNs());
                        if (NextIdSector()) FindIdSector(passedNs);
                        return;
                    }
                    _st2 |= StatusRegister2.CM;
                    _idStopAfterSector = true;
                }

                // What the image does not hold of the sector reads as zeros.
                int have = disk.ReadSector(_idCylinder, _idSide, found, _sectorBuffer);
                if (have < _sectorSize) Array.Clear(_sectorBuffer, have, _sectorSize - have);
            }

            _sectorDataStartNs = foundNs + (DataFieldOffsetBytes * ByteTimeNs());
            _byteSlot = 0;
            _dmaBufferIndex = 0;
            _dmaBytesRemaining = _sectorSize;
            ScheduleNextByte();
        }

        // Whether the ID field of a sector reads with a checksum error: the image has the error bit of status register
        // 1 without the bit of status register 2 that puts the error in the data.
        private static bool HasIdFieldError(FloppySectorId sector)
        {
            return (sector.Status1 & (byte)StatusRegister1.DE) != 0 && (sector.Status2 & (byte)StatusRegister2.DD) == 0;
        }

        // The checksum after the data of a sector has passed the head: report the sector's error, end the command,
        // or go on to the next sector.
        private void IdSectorEnd()
        {
            FloppySectorId sector = _idDisk!.SectorId(_idCylinder, _idSide, _idIndex);
            if (!_writeInProgress)
            {
                if ((sector.Status2 & (byte)StatusRegister2.DD) != 0)
                {
                    // READ DATA: "if a CRC error occurs in the Data Field the FDC also sets the DD (Data Error in
                    // Data Field) flag in Status Register 2 to a 1 (high), and terminates the Read Data Command."
                    _st1 |= StatusRegister1.DE;
                    _st2 |= StatusRegister2.DD;
                    EndTransferAbnormally();
                    return;
                }
                if (_idStopAfterSector)
                {
                    // The command ends after a sector with the other kind of data mark. The data sheet does not
                    // give the interrupt code of this end; it is left at "normal termination".
                    _dmaTransferActive = false;
                    ByteMoved();
                    PrepareResultPhase();
                    return;
                }
            }
            if (NextIdSector())
                FindIdSector(_timeNs);
        }

        // Moves the ID register to the next sector: R + 1, and with MT from the last sector of side 0 to sector 1 of
        // side 1. After the last sector the command ends with EN.
        //
        // Status register 1, EN: "When the FDC tries to access a Sector beyond the final Sector of a Cylinder, this
        // flag is set." READ DATA: the multi-track function "allows the FDC to read data from both sides of the
        // diskette. For a particular cylinder, data will be transferred starting at Sector 0, Side 0 and completing
        // at Sector L, Side 1". The values of C, H, R and N in the result after an end with EN are not in the data
        // sheet (its Table 2 is for an end by the Terminal Count); R is given as the last sector plus one here, as
        // for a plain image.
        private bool NextIdSector()
        {
            bool wasLast = _idR == _endOfTrack;
            _idR++;
            if (!wasLast) return true;
            if (_multiTrack && _idSide == 0 && _drives[_idDrive].PhysicalHeads > 1)
            {
                _idSide = 1;
                _idH ^= 1;
                _idR = 1;
                _st0 |= StatusRegister0.HD;
                return true;
            }
            _st1 |= StatusRegister1.EN;
            EndTransferAbnormally();
            return false;
        }

        // Writes the sector in the buffer to the disk.
        private bool WriteIdSector()
        {
            return _idDisk!.WriteSector(_idCylinder, _idSide, _idIndex, _sectorBuffer, _sectorSize, _idDeletedCommand);
        }

        // Ends a command that moved no data of the sector it wanted, at the given time, with abnormal termination.
        // The caller has set the reason bits.
        private void EndIdTransferAt(long atNs)
        {
            _dmaTransferActive = false;
            _st0 = (StatusRegister0)((byte)_st0 & 0x3F);
            _st0 |= (StatusRegister0)InterruptCode.Abnormal;
            _step = TimedStep.IdEnd;
            _stepAtNs = atNs;
        }

        // The time the index hole has passed twice, counted from a time.
        private long NotFoundAtNs(FloppyDrive slot, long fromNs)
        {
            long revolutionNs = RevolutionNs(slot);
            return fromNs - (fromNs % revolutionNs) + (2 * revolutionNs);
        }

        // Where sector `index` of a track starts: the first byte of its sync field, counted in bytes from the index
        // hole.
        //
        // An image keeps the sectors in their order and the gap 3 of the track, not the place of each sector. The
        // track is laid out as the controller formats one (see the track layout constants): the track header, then
        // for each sector its ID field, gap 2, the data with its mark and checksum, and gap 3. When that is longer
        // than one turn of the disk, gap 3 is made smaller.
        private long IdSectorOffsetBytes(FloppyDrive slot, IFloppyTrackDisk disk, int index)
        {
            int count = disk.SectorCount(_idCylinder, _idSide);
            long trackBytes = RevolutionNs(slot) / ByteTimeNs();
            long before = 0;
            long all = 0;
            for (int i = 0; i < count; i++)
            {
                long bytes = DataFieldOffsetBytes + disk.SectorId(_idCylinder, _idSide, i).Size + DataCrcBytes;
                if (i < index) before += bytes;
                all += bytes;
            }
            long gap3 = disk.Gap3Length(_idCylinder, _idSide);
            long room = (trackBytes - TrackHeaderBytes - all) / count;
            if (gap3 > room) gap3 = room > 0 ? room : 0;
            return TrackHeaderBytes + before + (index * gap3);
        }

        // READ ID on a disk that keeps its ID fields: the first ID field to pass the head that reads without an error.
        //
        // uPD765 data sheet (NEC, December 1978), READ ID: "The FDC stores the values from the first ID Field it is
        // able to read. If no proper ID Address Mark is found on the diskette, before the INDEX HOLE is encountered
        // for the second time then the MA (Missing Address Mark) flag in Status Register 1 is set to a 1 (high), and
        // if no data is found then the ND (No Data) flag is also set in Status Register 1". Status register 1, ND:
        // "During executing the READ ID Command, if the FDC cannot read the ID field without an error, then this flag
        // is set." So a track with no ID field at all ends with MA alone, and a track whose ID fields all have a
        // checksum error ends with ND.
        private void ExecuteReadIdOnTrackDisk()
        {
            byte[] parameters = _commandFifo.ToArray();
            byte unit = (byte)(parameters[1] & 0x03);
            int side = (parameters[1] >> 2) & 0x01;
            int drive = DriveOfUnit(unit);
            FloppyDrive slot = _drives[drive];

            _selectedDrive = unit;
            _st0 = (StatusRegister0)unit;
            if (side != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;
            _sectorSizeCode = 0;

            IFloppyTrackDisk? disk = slot.TrackDisk;
            if (disk == null || !slot.Ready || side >= slot.PhysicalHeads)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.NR;
                EnterErrorResultNow(_currentCylinder[unit], (byte)side, 0, 0);
                return;
            }

            _idDisk = disk;
            _idDrive = drive;
            _idCylinder = _physicalCylinder[drive];
            _idSide = side;
            BeginExecution(_currentCylinder[unit], (byte)side, 0);
            long readyAtNs = LoadHead();

            int found = -1;
            long foundNs = long.MaxValue;
            int count = disk.SectorCount(_idCylinder, _idSide);
            for (int i = 0; i < count; i++)
            {
                if (HasIdFieldError(disk.SectorId(_idCylinder, _idSide, i))) continue;
                long atNs = NextTimeAtTrackByte(slot, readyAtNs, IdSectorOffsetBytes(slot, disk, i));
                if (atNs < foundNs)
                {
                    foundNs = atNs;
                    found = i;
                }
            }
            if (found < 0)
            {
                _st1 |= count == 0 ? StatusRegister1.MAM : StatusRegister1.ND;
                StartSectorNotFound(slot, readyAtNs);
                return;
            }

            FloppySectorId sector = disk.SectorId(_idCylinder, _idSide, found);
            _commandCylinder = sector.Cylinder;
            _commandHead = sector.Head;
            _readIdSector = sector.Sector;
            _sectorSizeCode = sector.SizeCode;
            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _step = TimedStep.ReadIdDone;
            _stepAtNs = foundNs + (IdFieldBytes * ByteTimeNs());
        }

        // FORMAT A TRACK on a disk that keeps its ID fields.
        //
        // uPD765 data sheet (NEC, December 1978), FORMAT A TRACK: "After the INDEX HOLE is detected, Data is written
        // on the Diskette; Gaps, Address Marks, ID Fields and Data Fields ... The Data Field is filled with the Byte
        // of data stored in D. The ID Field for each sector is supplied by the processor; that is, four data
        // requests per sector are made by the FDC for C (Cylinder Number), H (Head Number), R (Sector Number) and N
        // (Number of Bytes/Sector) ... This incrementing and formatting continues for the whole cylinder until the
        // FDC encounters the INDEX HOLE for the second time, whereupon it terminates the command." The four requests
        // of a sector are made one byte time apart, when its ID field is written; a byte that has not come when the
        // next one is asked for ends the command with an overrun, as in WRITE DATA.
        private void ExecuteFormatOnTrackDisk()
        {
            // 0: MF + command; 1: HD/US; 2: N; 3: SC; 4: GPL; 5: D.
            byte[] parameters = _commandFifo.ToArray();
            byte unit = (byte)(parameters[1] & 0x03);
            int side = (parameters[1] >> 2) & 0x01;
            int drive = DriveOfUnit(unit);
            FloppyDrive slot = _drives[drive];

            _selectedDrive = unit;
            _formatSizeCode = parameters[2];
            _formatSectors = parameters[3];
            _formatGap = parameters[4];
            _formatFill = parameters[5];
            _sectorSizeCode = _formatSizeCode;

            _st0 = (StatusRegister0)unit;
            if (side != 0)
                _st0 |= StatusRegister0.HD;
            _st1 = 0;
            _st2 = 0;

            IFloppyTrackDisk? disk = slot.TrackDisk;
            if (disk == null || !slot.Ready || side >= slot.PhysicalHeads)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.NR;
                EnterErrorResultNow(_currentCylinder[unit], (byte)side, 0, _formatSizeCode);
                return;
            }
            if (disk.IsWriteProtected)
            {
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st1 |= StatusRegister1.NW;
                EnterErrorResultNow(_currentCylinder[unit], (byte)side, 0, _formatSizeCode);
                return;
            }

            _idDisk = disk;
            _idDrive = drive;
            _idCylinder = _physicalCylinder[drive];
            _idSide = side;
            _idC = _currentCylinder[unit];
            _idH = (byte)side;
            _idR = 0;
            _idN = _formatSizeCode;
            BeginExecution(_idC, _idH, _idR);
            long readyAtNs = LoadHead();

            _st0 |= (StatusRegister0)InterruptCode.Normal;
            _formatting = true;
            _dmaTransferActive = true;
            _writeInProgress = false;
            _formatAsked = 0;
            _formatTaken = 0;
            _formatIndexNs = NextTimeAtTrackByte(slot, readyAtNs, 0);
            _formatEndNs = _formatIndexNs + RevolutionNs(slot);
            ScheduleFormatByte();
        }

        // Schedules the request for the next ID byte of the track being formatted, or the end of the command at the
        // index hole when every sector has its four bytes or the turn of the disk is over.
        private void ScheduleFormatByte()
        {
            if (_formatAsked < _formatSectors * FormatIdBytes)
            {
                long sectorBytes = DataFieldOffsetBytes + (128L << (_formatSizeCode & 7)) + DataCrcBytes + _formatGap;
                long offset = TrackHeaderBytes + ((_formatAsked / FormatIdBytes) * sectorBytes) + IdBytesOffset + (_formatAsked % FormatIdBytes);
                long atNs = _formatIndexNs + (offset * ByteTimeNs());
                if (atNs < _formatEndNs)
                {
                    _step = TimedStep.FormatByte;
                    _stepAtNs = atNs;
                    return;
                }
            }
            _step = TimedStep.FormatEnd;
            _stepAtNs = _formatEndNs;
        }

        // The time for the next ID byte of a format has come: ask for it.
        private void FormatByteDue()
        {
            if (_byteWaiting)
            {
                EndFormatWithOverrun();
                return;
            }
            _byteWaiting = true;
            _formatAsked++;
            ScheduleFormatByte();
            RequestByte();
        }

        // Takes an ID byte of the track being formatted.
        private void TakeFormatByte(byte data)
        {
            _byteWaiting = false;
            _formatIds[_formatTaken++] = data;
            _bytesTransferred++;
            ByteMoved();
        }

        // The index hole has come round: the track is written.
        //
        // A disk image that has no room for the track cannot take it. The command then ends as for a fault signal
        // from the drive ("If a FAULT signal is received from the FDD at the end of a write operation, then the FDC
        // sets the EC flag of Status Register 0 to a 1 (high), and terminates the command after setting bits 7 and 6
        // of Status Register 0 to 0 and 1 respectively"): the program sees that the track was not formatted.
        private void FormatEnd()
        {
            if (_byteWaiting)
            {
                EndFormatWithOverrun();
                return;
            }

            int sectors = _formatTaken / FormatIdBytes;
            FloppySectorId[] ids = new FloppySectorId[sectors];
            for (int i = 0; i < sectors; i++)
            {
                int at = i * FormatIdBytes;
                ids[i] = new FloppySectorId(_formatIds[at], _formatIds[at + 1], _formatIds[at + 2], _formatIds[at + 3], 0, 0, 128 << (_formatIds[at + 3] & 7));
                _idC = _formatIds[at];
                _idH = _formatIds[at + 1];
                _idR = _formatIds[at + 2];
                _idN = _formatIds[at + 3];
            }
            if (!_idDisk!.FormatTrack(_idCylinder, _idSide, ids, sectors, _formatGap, _formatFill))
            {
                _st0 = (StatusRegister0)((byte)_st0 & 0x3F);
                _st0 |= (StatusRegister0)InterruptCode.Abnormal;
                _st0 |= StatusRegister0.UC;
            }
            _formatting = false;
            _dmaTransferActive = false;
            PrepareResultPhase();
        }

        // Ends a format whose ID byte did not come in time: OR in status register 1, abnormal termination. Nothing
        // is written to the disk image.
        private void EndFormatWithOverrun()
        {
            _formatting = false;
            _st1 |= StatusRegister1.OR;
            EndTransferAbnormally();
        }
    }
}
