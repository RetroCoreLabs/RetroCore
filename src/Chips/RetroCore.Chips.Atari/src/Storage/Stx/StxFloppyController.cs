//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;

namespace RetroCore.Chips.Atari.Storage.Stx
{
    /// <summary>
    /// A WD1772-compatible floppy controller backed by a parsed PASTI (<c>.stx</c>) image,
    /// used by the Atari ST in place of the standard sector-image controller when a
    /// copy-protected <c>.stx</c> disk is inserted in a drive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a deliberate OVERLAY: it re-presents the same register/IRQ surface the ST
    /// DMA already drives (status/command, track, sector, data + a /DRQ and /INTRQ event)
    /// so it drops into the existing <c>SetActiveFdc</c> seam, while the shared
    /// <c>WD17XXFDC</c> core stays completely untouched. The data, however, comes from the
    /// <see cref="StxDiskImage"/>, so it can reproduce what a plain sector image cannot —
    /// most importantly WEAK ("fuzzy") BITS: a fuzzy sector returns different bytes on each
    /// read, which is exactly the protection check (read twice, require a mismatch) that
    /// games like Dungeon Master rely on.
    /// </para>
    /// <para>
    /// Tier A scope (enough to boot the common weak-bit protection): Restore / Seek / Step
    /// and Read Sector (single + multiple). Read Address, Read Track, record-not-found and
    /// timing-based protection are Tier B (not yet implemented). Writes are rejected
    /// (read-only).
    /// </para>
    /// <para>
    /// Register access mirrors the WD1772 as wired on the ST (start port 0, so the port
    /// argument IS the register index 0..3). Timing is "instant": a Read Sector asserts
    /// /DRQ and holds it until every byte has been read, then raises /INTRQ — matching the
    /// drain loop in <c>AtariSTDMA.HandleDRQ</c>.
    /// </para>
    /// </remarks>
    [Chip(8_000_000,
        Name = "WD1772 (STX disk)",
        Description = "Floppy controller for a disk image that keeps the copy protection",
        Manufacturer = "Western Digital",
        PartNumber = "WD1772")]
    [ChipRegisterMap(typeof(Registers))]
    public sealed class StxFloppyController : ChipBase, IIODevice
    {
        // ── WD1772 register indices (start port 0 on the ST) ────────────────
        private const int RegStatusCommand = 0;
        private const int RegTrack = 1;
        private const int RegSector = 2;
        private const int RegData = 3;

        // ── Status register bits ────────────────────────────────────────────
        private const byte StatusBusy = 0x01;
        private const byte StatusDrq = 0x02;
        private const byte StatusLostData = 0x04;
        private const byte StatusTrack00 = 0x04;   // Type I: bit 2 = TR00 (same bit, different command class)
        private const byte StatusCrcError = 0x08;
        private const byte StatusRecordNotFound = 0x10;
        private const byte StatusSeekError = 0x10;  // Type I: bit 4 = seek error
        private const byte StatusHeadLoaded = 0x20;
        private const byte StatusWriteProtect = 0x40;
        private const byte StatusMotorOn = 0x80;

        // ── Bits of a Type I command ────────────────────────────────────────
        private const byte CommandVerify = 0x04;        // V
        private const byte CommandUpdateTrack = 0x10;   // U

        // ── Delegates / events ──────────────────────────────────────────────

        /// <summary>Raised when the controller changes its /DRQ line.</summary>
        /// <param name="active">
        /// <see langword="true"/> when a data byte is ready to transfer, <see langword="false"/> when the
        /// controller asks for no more: the last byte is taken, or the command is ended.
        /// </param>
        public delegate void StxDataRequest(bool active);

        /// <summary>Raised when the controller changes its /INTRQ line (command complete).</summary>
        /// <param name="asserted"><see langword="true"/> when /INTRQ is asserted.</param>
        public delegate void StxInterruptRequest(bool asserted);

        /// <summary>
        /// Fired when /DRQ goes active, and again when it goes inactive. The host (ST DMA) drains the data
        /// register when it goes active, and shows the line in bit 2 of its status.
        /// </summary>
        public event StxDataRequest? OnDataRequest;

        /// <summary>Fired on /INTRQ changes; the host ORs it onto the shared disk interrupt (MFP GPIP5).</summary>
        public event StxInterruptRequest? OnInterruptRequest;

        // ── State ───────────────────────────────────────────────────────────
        private readonly uint _startPort;
        private StxDiskImage? _image;
        private bool _writeProtected;

        private byte _statusRegister;
        private byte _trackRegister;
        private byte _sectorRegister;
        private byte _dataRegister;
        private int _currentTrack;     // where the head is; the chip itself only sees TR00
        private byte _command;
        private bool _isStepInward;    // the DIRC line, kept for a plain Step
        private int _side;

        // Active Read Sector transfer.
        private byte[] _buffer = Array.Empty<byte>();
        private int _bufferPos;
        private int _bufferLen;
        private bool _multiSector;
        private bool _intrqAsserted;
        private int _readAddrCursor;   // round-robin cursor for successive Read Address commands
        // Error status bits the loaded sector recorded in the image (CRC / deleted), to be
        // surfaced when the read completes — protection often checks for an intentional CRC
        // error on a specific sector.
        private byte _pendingErrorBits;

        // Deterministic PRNG for weak ("fuzzy") bits — seeded so tests are reproducible.
        private uint _rngState;

        /// <summary>
        /// Create an STX-backed floppy controller.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        /// <param name="startPort">Base port; the ST wires the WD1772 at start port 0 so the port argument is the register index.</param>
        /// <param name="weakBitSeed">Seed for the weak-bit PRNG (fixed value keeps fuzzy reads reproducible in tests).</param>
        public StxFloppyController(string name = "STX-FDC", uint startPort = 0, uint weakBitSeed = 0x1F2E3D4C)
        {
            Name = name;
            _startPort = startPort;
            _rngState = weakBitSeed == 0 ? 0x1F2E3D4C : weakBitSeed;
            _statusRegister = StatusHeadLoaded;
        }

        /// <summary><see langword="true"/> once a parsed <c>.stx</c> image is loaded.</summary>
        public bool HasDisk => _image != null;

        /// <summary>The parsed image currently inserted, or <see langword="null"/>.</summary>
        public StxDiskImage? Image => _image;

        /// <summary>
        /// Insert a parsed PASTI image into this drive.
        /// </summary>
        /// <param name="image">The parsed <c>.stx</c> image.</param>
        /// <param name="writeProtected"><see langword="true"/> to report the disk as write-protected.</param>
        public void InsertDisk(StxDiskImage image, bool writeProtected)
        {
            _image = image ?? throw new ArgumentNullException(nameof(image));
            _writeProtected = writeProtected;
        }

        /// <summary>Remove the disk from this drive.</summary>
        public void EjectDisk()
        {
            _image = null;
            _buffer = Array.Empty<byte>();
            _bufferPos = _bufferLen = 0;
        }

        /// <summary>
        /// Set the externally-driven head side (the WD1772 has no side pin; on the ST the
        /// side comes from YM2149 port A bit 0). Mirrors <c>WD17XXFDC.SetSide</c>.
        /// </summary>
        /// <param name="side">Head side: 0 or 1.</param>
        public void SetSide(int side) => _side = side & 1;

        /// <inheritdoc/>
        public override void Reset()
        {
            SetStatus(StatusHeadLoaded);
            _trackRegister = 0;
            _sectorRegister = 1;
            _dataRegister = 0;
            _currentTrack = 0;
            _buffer = Array.Empty<byte>();
            _bufferPos = _bufferLen = 0;
            _multiSector = false;
            SetIntrq(false);
        }

        // ── IIODevice register surface ──────────────────────────────────────

        /// <summary>First port of the four-register window (the ST wires this at 0).</summary>
        public uint StartPort => _startPort;

        /// <summary>Last port of the four-register window (status/track/sector/data).</summary>
        public uint EndPort => _startPort + 3;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _startPort + 3;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadRegister((int)(port - _startPort), peek: false);

        /// <inheritdoc/>
        public override byte PeekPort(uint port) => ReadRegister((int)(port - _startPort), peek: true);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => WriteRegister((int)(port - _startPort), value);

        private byte ReadRegister(int reg, bool peek)
        {
            switch (reg)
            {
                case RegStatusCommand:
                    // Reading the status register clears /INTRQ on the real chip — but only
                    // on a live read, never on a debugger peek.
                    if (!peek && _intrqAsserted) SetIntrq(false);
                    return _statusRegister;

                case RegTrack:
                    return _trackRegister;

                case RegSector:
                    return _sectorRegister;

                case RegData:
                    return peek ? PeekData() : ReadData();

                default:
                    return 0xFF;
            }
        }

        private void WriteRegister(int reg, byte value)
        {
            switch (reg)
            {
                case RegStatusCommand:
                    ExecuteCommand(value);
                    break;
                case RegTrack:
                    _trackRegister = value;
                    break;
                case RegSector:
                    _sectorRegister = value;
                    break;
                case RegData:
                    _dataRegister = value;
                    break;
            }
        }

        // ── Command execution ───────────────────────────────────────────────

        private void ExecuteCommand(byte command)
        {
            _command = command;
            int type = command >> 4;
            switch (type)
            {
                case 0x0:                       // Restore (seek to track 0)
                    DoRestore();
                    break;
                case 0x1:                       // Seek (to the track in the Data register)
                    DoSeek();
                    break;
                case 0x2:                       // Step
                case 0x3:
                case 0x4:                       // Step in
                case 0x5:
                case 0x6:                       // Step out
                case 0x7:
                    DoStep();
                    break;
                case 0x8:                       // Read Sector (single)
                case 0x9:                       // Read Sector (multiple, bit 4 set)
                    DoReadSector((command & 0x10) != 0);
                    break;
                case 0xC:                       // Read Address (Type III)
                    DoReadAddress();
                    break;
                case 0xD:                       // Force Interrupt
                    DoForceInterrupt();
                    break;
                case 0xE:                       // Read Track (Type III)
                    DoReadTrack();
                    break;
                default:
                    // Write Sector / Write Track — not supported (read-only). Report
                    // record-not-found so a probing OS sees a clean error rather than
                    // hanging (and never a false success).
                    SetStatus(StatusRecordNotFound);
                    SetIntrq(true);
                    break;
            }
        }

        // Restore, Seek, Step, Step-in and Step-out after the flow chart "Type I command flow" in Western
        // Digital's Storage Management Products Handbook of 1986, pages 1-7 and 1-8. The steps take no time
        // here. The chip knows the head only through the TR00 line: all it counts is the track register.

        private void DoRestore()
        {
            _trackRegister = 0xFF;
            _dataRegister = 0;
            MoveToDataRegister();
            FinishMove();
        }

        private void DoSeek()
        {
            MoveToDataRegister();
            FinishMove();
        }

        // Steps until the track register is equal to the data register, or the head is at track 0 on its way out.
        private void MoveToDataRegister()
        {
            while (_trackRegister != _dataRegister)
            {
                _isStepInward = _dataRegister > _trackRegister;
                if (!StepHead(true))
                {
                    return;
                }
            }
        }

        // A plain Step goes the way the last step went. Bit 4 of the command, U, lets the track register count.
        private void DoStep()
        {
            int direction = _command & 0x60;
            if (direction == 0x40)
            {
                _isStepInward = true;
            }
            else if (direction == 0x60)
            {
                _isStepInward = false;
            }
            StepHead((_command & CommandUpdateTrack) != 0);
            FinishMove();
        }

        // One step. False when the head is at track 0 and should go further out: the track register then
        // becomes 0 and there is no step pulse.
        private bool StepHead(bool updateTrackRegister)
        {
            if (updateTrackRegister)
            {
                _trackRegister = (byte)(_trackRegister + (_isStepInward ? 1 : -1));
            }
            if (!_isStepInward && _currentTrack == 0)
            {
                _trackRegister = 0;
                return false;
            }
            _currentTrack += _isStepInward ? 1 : -1;
            return true;
        }

        private void FinishMove()
        {
            byte status = StatusHeadLoaded;
            if (_currentTrack == 0) status |= StatusTrack00;
            if ((_command & CommandVerify) != 0) status |= VerifyTrack();
            SetStatus(status);
            SetIntrq(true);
        }

        // V = 1: an ID field with the number of the track register and a good CRC must come by within five
        // turns, or the seek error is set; one with a bad CRC sets the CRC error on the way (page 1-6 and 1-7).
        // In the image a sector with both the not-found and the CRC flag has the bad CRC in its ID field.
        // With no disk in the drive nothing is verified here.
        private byte VerifyTrack()
        {
            if (_image == null)
            {
                return 0;
            }
            const byte BadIdField = StxSector.FlagRnf | StxSector.FlagCrc;
            StxTrack? track = _image.FindTrack(_currentTrack, _side);
            byte errors = StatusSeekError;
            for (int i = 0; track != null && i < track.SectorCount; i++)
            {
                StxSector sector = track[i];
                if (sector.IdTrack != _trackRegister)
                {
                    continue;
                }
                if ((sector.FdcStatus & BadIdField) != BadIdField)
                {
                    return 0;
                }
                errors |= StatusCrcError;
            }
            return errors;
        }

        private void DoForceInterrupt()
        {
            _buffer = Array.Empty<byte>();
            _bufferPos = _bufferLen = 0;
            _multiSector = false;
            byte status = StatusHeadLoaded;
            if (_currentTrack == 0) status |= StatusTrack00;
            SetStatus(status);
            SetIntrq(true);
        }

        private void DoReadSector(bool multiple)
        {
            if (_image == null)
            {
                SetStatus(StatusRecordNotFound);
                SetIntrq(true);
                return;
            }

            _multiSector = multiple;
            if (LoadSectorIntoBuffer(_sectorRegister))
            {
                // Data ready — assert BUSY + DRQ and ask the host to drain.
                _statusRegister = (byte)(StatusBusy | StatusDrq);
                OnDataRequest?.Invoke(true);
            }
            // LoadSectorIntoBuffer already set the error status + INTRQ when it failed.
        }

        /// <summary>
        /// Read Address (Type III): return the RECORDED address field of the next sector on
        /// the current track — including a deliberately-wrong ID_Track/ID_Sector and the
        /// recorded ID CRC (which protections fingerprint), surfacing the recorded CRC error.
        /// Successive commands step through the track's sectors.
        /// </summary>
        private void DoReadAddress()
        {
            StxTrack? track = _image?.FindTrack(_currentTrack, _side);
            if (track == null || track.SectorCount == 0)
            {
                SetStatus(StatusRecordNotFound);
                SetIntrq(true);
                return;
            }

            StxSector sector = track[_readAddrCursor % track.SectorCount];
            _readAddrCursor++;

            if (_buffer.Length < 6) _buffer = new byte[6];
            _buffer[0] = sector.IdTrack;
            _buffer[1] = sector.IdHead;
            _buffer[2] = sector.IdSector;
            _buffer[3] = sector.IdSize;
            _buffer[4] = (byte)(sector.IdCrc >> 8);   // recorded CRC (may be deliberately bad)
            _buffer[5] = (byte)(sector.IdCrc & 0xFF);

            // The WD177x copies the ID's track byte into the Sector Register.
            _sectorRegister = sector.IdTrack;
            _pendingErrorBits = (byte)(sector.FdcStatus & StxSector.FlagCrc);

            _bufferPos = 0;
            _bufferLen = 6;
            _multiSector = false;
            _statusRegister = (byte)(StatusBusy | StatusDrq);
            OnDataRequest?.Invoke(true);
        }

        /// <summary>
        /// Read Track (Type III): return the RECORDED raw track image (the exact MFM byte
        /// stream the imager captured, including non-standard gaps/marks a protection scans
        /// for). When the image has no track image for this track, report record-not-found.
        /// </summary>
        private void DoReadTrack()
        {
            StxTrack? track = _image?.FindTrack(_currentTrack, _side);
            if (track == null || !track.HasTrackImage)
            {
                SetStatus(StatusRecordNotFound);
                SetIntrq(true);
                return;
            }

            ReadOnlySpan<byte> img = track.TrackImage;
            if (_buffer.Length < img.Length) _buffer = new byte[img.Length];
            img.CopyTo(_buffer);

            _bufferPos = 0;
            _bufferLen = img.Length;
            _multiSector = false;
            _pendingErrorBits = 0;
            _statusRegister = (byte)(StatusBusy | StatusDrq);
            OnDataRequest?.Invoke(true);
        }

        /// <summary>
        /// Find the sector on <paramref name="track"/> whose recorded ID matches BOTH the
        /// requested sector number and the track register, or <see langword="null"/>.
        /// </summary>
        private static StxSector? FindSectorByIdAndTrack(StxTrack? track, int idSector, int idTrack)
        {
            if (track == null) return null;
            for (int i = 0; i < track.SectorCount; i++)
            {
                StxSector s = track[i];
                if (s.IdSector == idSector && s.IdTrack == idTrack) return s;
            }
            return null;
        }

        /// <summary>
        /// Locate the sector matching the current track/side and the given sector id, copy
        /// its data into the transfer buffer (applying weak bits for a fuzzy sector), and
        /// return whether the sector was found and has data. On failure the status register
        /// and /INTRQ are set to report the error.
        /// </summary>
        private bool LoadSectorIntoBuffer(int sectorId)
        {
            StxTrack? track = _image!.FindTrack(_currentTrack, _side);
            // The real WD177x matches a sector's ADDRESS FIELD on BOTH the track register
            // (ID_Track == TR) and the sector register (ID_Sector == SR) — not the physical
            // track. PASTI protections exploit this with sectors whose ID_Track deliberately
            // mismatches the physical track, or with duplicate sector numbers. Find the
            // sector whose recorded ID matches both registers.
            StxSector? sector = FindSectorByIdAndTrack(track, sectorId, _trackRegister);

            if (sector == null || sector.IsRecordNotFound)
            {
                SetStatus(StatusRecordNotFound);
                SetIntrq(true);
                return false;
            }

            int len = sector.SectorSize;
            if (_buffer.Length < len) _buffer = new byte[len];
            sector.Data.Slice(0, len).CopyTo(_buffer);

            if (sector.HasFuzzyBits)
                ApplyWeakBits(_buffer, sector.FuzzyMask, len);

            // Surface the recorded CRC / deleted-data error (if any) when the read finishes
            // — bits 3 (CRC) and 5 (deleted) share their meaning with the WD1772 status reg.
            _pendingErrorBits = (byte)(sector.FdcStatus & (StxSector.FlagCrc | StxSector.FlagDeleted));

            _bufferPos = 0;
            _bufferLen = len;
            return true;
        }

        /// <summary>
        /// Apply the PASTI weak-bit ("fuzzy") mask so the sector reads differently each time.
        /// In the PASTI format a SET mask bit marks a STABLE/known bit (keep the recorded
        /// data) and a CLEAR mask bit marks a WEAK bit (random on every read) — i.e. the mask
        /// is a mask of valid bits, NOT of weak bits. So each data bit becomes
        /// <c>(data &amp; mask) | (random &amp; ~mask)</c>. The fixed-seed PRNG keeps this
        /// reproducible for tests while still differing between successive reads.
        /// </summary>
        private void ApplyWeakBits(byte[] data, ReadOnlySpan<byte> fuzzyMask, int len)
        {
            int maskLen = fuzzyMask.Length;
            for (int i = 0; i < len; i++)
            {
                // Beyond the supplied mask, treat bytes as fully stable (no weak bits).
                byte mask = i < maskLen ? fuzzyMask[i] : (byte)0xFF;
                if (mask == 0xFF) continue;   // all bits stable → unchanged
                byte rnd = (byte)NextRandom();
                data[i] = (byte)((data[i] & mask) | (rnd & ~mask));
            }
        }

        private byte ReadData()
        {
            if (_bufferPos < _bufferLen)
            {
                _dataRegister = _buffer[_bufferPos++];

                if (_bufferPos >= _bufferLen)
                {
                    // End of this sector.
                    if (_multiSector && _image != null)
                    {
                        // Continue the multi-sector run with the next sector id; the ST DMA
                        // stops once it has the programmed sector count and discards the rest.
                        _sectorRegister++;
                        if (LoadSectorIntoBuffer(_sectorRegister))
                        {
                            // Keep DRQ asserted for the next sector's bytes.
                            _statusRegister = (byte)(StatusBusy | StatusDrq);
                            return _dataRegister;
                        }
                        // No further sector — fall through to completion below.
                    }
                    CompleteRead();
                }
            }
            return _dataRegister;
        }

        private byte PeekData()
        {
            return _bufferPos < _bufferLen ? _buffer[_bufferPos] : _dataRegister;
        }

        private void CompleteRead()
        {
            _multiSector = false;
            // BUSY + DRQ cleared; surface any recorded CRC / deleted-data error so a
            // protection check that expects it on this sector is satisfied.
            SetStatus((byte)(StatusHeadLoaded | _pendingErrorBits));
            _pendingErrorBits = 0;
            SetIntrq(true);
        }

        // ── /DRQ, /INTRQ + weak-bit PRNG ─────────────────────────────────────

        // A new status without the DRQ bit, after one with it, is the /DRQ line going inactive.
        private void SetStatus(byte status)
        {
            bool wasAsking = (_statusRegister & StatusDrq) != 0;
            _statusRegister = status;
            if (wasAsking && (status & StatusDrq) == 0) OnDataRequest?.Invoke(false);
        }

        private void SetIntrq(bool asserted)
        {
            _intrqAsserted = asserted;
            OnInterruptRequest?.Invoke(asserted);
        }

        /// <summary>xorshift32 — a tiny, allocation-free deterministic PRNG for weak bits.</summary>
        private uint NextRandom()
        {
            uint x = _rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            _rngState = x;
            return x;
        }
    }
}
