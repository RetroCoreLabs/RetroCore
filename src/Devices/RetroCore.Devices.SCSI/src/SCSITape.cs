//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.cpp
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Common;

namespace RetroCore.Devices.SCSI
{

    // https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.cpp
    // https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.h


    // Ported from https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.cpp
    // license:BSD-3-Clause
    // copyright-holders:Mietek Bak

    // best read together with SCSI-2 draft spec (rev 10L 7-SEP-93)
    // https://www.staff.uni-mainz.de/tacke/scsi/SCSI2.html

    /// <summary>
    /// Emulates a SCSI sequential-access tape drive target.
    /// </summary>
    public class SCSITape : SCSIFullDevice
    {

        #region Fields

        // Optional config for identity customization (vendor/product/revision in INQUIRY)
        private SCSIDeviceConfig? _config;

        // basic state
        TapeImageDevice _image; // tape image

        uint _sequenceCounter; // tape image identifier
        bool _hasTape; // is tape image file available; cached value of _image.GetFile()
        bool _tapeChanged; // should we report medium changed next time we receive command
        uint _fixedBlockLength; // fixed-length block length

        // state for READ and WRITE — uses ArrayPool to avoid allocations on hot path
        uint _transferBufferSize; // size of read/write buffer
        byte[] _transferBuffer; // read/write buffer (rented from ArrayPool)

        bool _transferPending; // should we try to read/write additional blocks
        uint _transferLength; // length of valid data in read/write buffer
        uint _transferredBlocks; // number of blocks read/written so far
        uint _requestedBlocks; // requested number of blocks to read/write
        uint _requestedBlockLength; // requested block length
        bool _transferFixedBlocks; // should we read/write many fixed-length blocks instead of 1 variable-length block
        bool _suppressIncorrectLength; // should we suppress indicating incorrect length for read blocks
        uint _residueUnit = 1; // bytes per residue count: the block length when a fixed-block-only drive took a byte-count READ, else 1

        // state for MODE SELECT
        ByteStore _parameterList = new ByteStore(256); // parameter list buffer
        uint _parameterListLength; // length of valid data in parameter list buffer

        uint _defaultFixedBlockLength = 512;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Creates a SCSI tape drive target attached to the given bus.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus this target is attached to.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI target id of this device.
        /// </param>
        /// <param name="clockSpeed">
        /// The device clock speed in Hz.
        /// </param>
        public SCSITape(SCSIBus bus, byte scsiId, int clockSpeed) : base(bus, scsiId, clockSpeed)
        {
            base.DeviceName = $"SCSI-Tape [{scsiId}]";

            this._image = new TapeImageDevice();
            _sequenceCounter = 0;
            _hasTape = false;
            _tapeChanged = false;

            _fixedBlockLength = _defaultFixedBlockLength;
            _transferBufferSize = 65536; // 64KB — large enough for any tape block
            _transferBuffer = ArrayPool<byte>.Shared.Rent((int)_transferBufferSize);

            SetLogFilter(LogMask.Command);

            DeviceReset();
        }

        /// <summary>
        /// Constructor with optional config for identity customization.
        /// When config is provided, INQUIRY uses its Vendor/Product/Revision strings.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus this target is attached to.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI target id of this device.
        /// </param>
        /// <param name="clockSpeed">
        /// The device clock speed in Hz.
        /// </param>
        /// <param name="config">
        /// The drive to be: what INQUIRY answers, the block length and the density code.
        /// </param>
        public SCSITape(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
            : this(bus, scsiId, clockSpeed)
        {
            _config = config;
            if (_config.SectorBytes > 0)
                _fixedBlockLength = _config.SectorBytes;
            if (_config.DensityCode != 0)
                _image.GetFile().SetDensityCode(_config.DensityCode);
        }

        #endregion Constructors

        #region Public methods — Tape loading

        /// <summary>
        /// Load tape image from a directory path (TME split-file format).
        /// Called when StorageManager mounts a directory to this device.
        /// </summary>
        /// <param name="directoryPath">
        /// The folder with the files of the tape.
        /// </param>
        /// <returns>
        /// True when the tape is in the drive; false when the folder holds no tape.
        /// </returns>
        public bool LoadTapeDirectory(string directoryPath)
        {
            bool result = _image.LoadDirectory(directoryPath);
            if (result)
            {
                _sequenceCounter = _image.GetSequenceCounter();
                _hasTape = true;
                _tapeChanged = true;
                Log($"Tape loaded from {directoryPath} ({_image.GetFile().SegmentCount} segments)");
            }
            return result;
        }

        /// <summary>
        /// The tape in the drive. It holds its file open until it is disposed.
        /// </summary>
        internal TapeFile LoadedTape => _image.GetFile();

        /// <summary>
        /// Try to load tape from StorageManager mount path.
        /// Called automatically when the device detects a mounted path via DeviceInfoCallback.
        /// </summary>
        /// <returns>
        /// True when there is a tape in the drive now, also when there was one already.
        /// </returns>
        public bool TryLoadFromStorageManager()
        {
            if (_hasTape) return true; // Already loaded

            if (IsMountedCallback == null || DeviceInfoCallback == null)
            {
                Log($"TryLoad: storage callbacks not wired");
                return false;
            }

            bool mounted = IsMountedCallback(ControllerId, DeviceUnit);
            if (!mounted)
            {
                Log($"TryLoad: not mounted ({ControllerId}:{DeviceUnit})");
                return false;
            }

            DeviceInfo? info = DeviceInfoCallback(ControllerId, DeviceUnit);
            if (info == null || string.IsNullOrEmpty(info.FilePath))
                return false;

            // Auto-detect format: directory = split-file, file = CPTP (or future SIMH)
            bool result = _image.Load(info.FilePath);
            if (result)
            {
                _sequenceCounter = _image.GetSequenceCounter();
                _hasTape = true;
                _tapeChanged = true;
                Log($"Tape loaded from StorageManager: {info.FilePath}");
            }
            return result;
        }

        #endregion Public methods — Tape loading

        internal override void Clock()
        {
            // Do tick tock stuff
            base.Clock();
        }


        /// <summary>
        /// Resets the tape drive to its power-on state while preserving any mounted tape.
        /// </summary>
        public override void DeviceReset()
        {
            base.DeviceReset();

            _sequenceCounter = _image.GetSequenceCounter();
            // Preserve _hasTape if tape is already loaded — SCSI bus reset should NOT
            // make a mounted tape disappear. The Sun-3 PROM issues bus reset then immediately
            // sends TUR. If we clear _hasTape, TUR returns NO MEDIUM, triggering a 22-second
            // spin-up delay loop in the PROM (st_open at 0x0FEF91F4).
            if (!_hasTape)
                _hasTape = _image.GetFile()?.IsLoaded ?? false;
            _tapeChanged = false;
            _fixedBlockLength = _defaultFixedBlockLength;
            _transferPending = false;

        }




        /// <summary>
        /// Decodes and executes the current SCSI command for the tape drive.
        /// </summary>
        public override void ExecuteCommand()
        {
            // Lazy-load tape from StorageManager on first command
            if (!_hasTape)
                TryLoadFromStorageManager();

            SCSICommands cmd = (SCSICommands)MainStore[0];

            if (cmd != SCSICommands.Read6)
            {
                Log($"COMMAND: 0x{MainStore[0]:X2}, 0x{MainStore[1]:X2}, 0x{MainStore[2]:X2}, 0x{MainStore[3]:X2}, 0x{MainStore[4]:X2}, 0x{MainStore[5]:X2}");
            }

            ForgetOldSense();

            byte lun = (byte)GetLogicalUnit(MainStore[1] >> 5);

            switch (cmd)
            {
                case SCSICommands.Inquiry:
                    HandleInquiry(lun);
                    return;
                case SCSICommands.RequestSense:
                    if (_config != null && _config.DriveStatusInSense) AddDriveStatus(_config.WriteProtected);
                    AnswerRequestSense(lun);
                    return;
                default:
                    // will be handled below
                    break;
            }

            if (_sequenceCounter != _image.GetSequenceCounter())
            { // tape just changed
                _sequenceCounter = _image.GetSequenceCounter();
                bool hadTape = _hasTape;
                _hasTape = _image.GetFile()?.IsLoaded ?? false;
                _tapeChanged = true;
                _transferPending = false;
                if (hadTape)
                { // we report no tape to let initiator know old tape has been removed
                    Log($"command {ScsiLogNames.Of(cmd)} (ignored)");
                    ReportMediumNotPresent();
                    return;
                }
            }
            if (_tapeChanged)
            { // tape changed earlier — clear flag but DON'T report UNIT ATTENTION.
              // The Sun-2/Sun-3 PROMs don't handle sense key 6 (UNIT ATTENTION)
              // during boot and treat it as "device not found". The Sun-2 WSL
              // emulator never reports medium changed — it just returns GOOD.
              // Real tape drives report UNIT ATTENTION once, then GOOD on retry.
              // Since the PROM doesn't retry after UNIT ATTENTION, skip it.
                _tapeChanged = false;
                Log($"command {ScsiLogNames.Of(cmd)}: tape changed, clearing flag (no UNIT ATTENTION)");
            }
            // Sun-3 PROM puts the SCSI target ID in the CDB LUN field (SCSI-1 convention).
            // As a single-LUN device, ignore the CDB LUN and always use LUN 0.
            // Do NOT reject — the PROM expects commands to succeed regardless of CDB LUN.


            switch (cmd)
            {

                case SCSICommands.ModeSelect6: HandleModeSelect6(); return;
                case SCSICommands.ModeSense6: HandleModeSense6(); return;
                case SCSICommands.SendDiagnostic: HandleSendDiagnostic(); return;
                case SCSICommands.TestUnitReady: HandleTestUnitReady(); return;
                case SCSICommands.PreventAllowMediumRemoval: HandlePreventAllowMediumRemoval(); return;
                case SCSICommands.Erase: HandleErase(); return;
                case SCSICommands.LoadUnload: HandleLoadUnload(); return;
                case SCSICommands.Locate: HandleLocate(); return;
                case SCSICommands.Read6: HandleRead6(); return;
                case SCSICommands.ReadBlockLimits: HandleReadBlockLimits(); return;
                case SCSICommands.ReadPosition: HandleReadPosition(); return;
                case SCSICommands.ReleaseUnit: HandleReleaseUnit(); return;
                case SCSICommands.ReserveUnit: HandleReserveUnit(); return;
                case SCSICommands.Rewind: HandleRewind(); return;
                case SCSICommands.Space: HandleSpace(); return;
                case SCSICommands.Write6: HandleWrite6(); return;
                case SCSICommands.WriteFilemarks: HandleWriteFilemarks(); return;
                // TODO: support more optional commands
                case SCSICommands.ChangeDefinition:
                case SCSICommands.Compare:
                case SCSICommands.Copy:
                case SCSICommands.CopyAndVerify:
                case SCSICommands.LogSelect:
                case SCSICommands.LogSense:
                case SCSICommands.ModeSelect10:
                case SCSICommands.ModeSense10:
                case SCSICommands.ReadBuffer:
                case SCSICommands.ReadReverse:
                case SCSICommands.ReceiveDiagnosticResults:
                case SCSICommands.RecoverBufferedData:
                case SCSICommands.Verify6:
                case SCSICommands.WriteBuffer:
                default:
                    // Parent may handle this
                    Log($"command {ScsiLogNames.Of(cmd)} [0x{MainStore[0]}] ***UNKNOWN***");
                    base.ExecuteCommand();
                    break;
            }
        }


        // Bytes 8 and 9 of the sense data, see SCSIDeviceConfig.DriveStatusInSense. They tell the state of now, not of the
        // last error, except the file mark, which is the same bit as in byte 2.
        private void AddDriveStatus(bool isWriteProtected)
        {
            const byte NoCartridge = 0x40, WriteProtected = 0x10, FileMark = 0x01, BeginningOfTape = 0x08;
            bool isAtStart = _hasTape && _image.GetFile().ReadPosition().status == TapeStatus.BeginningOfMedium;
            bool isFileMark = (SenseStore[2] & 0x80) != 0;
            SenseStore[8] = (byte)((_hasTape ? 0 : NoCartridge) | (isWriteProtected ? WriteProtected : 0) | (isFileMark ? FileMark : 0));
            SenseStore[9] = isAtStart ? BeginningOfTape : (byte)0;
        }

        /// <summary>
        /// Get a byte of data from the "pos"ition in the read buffer
        /// </summary>
        /// <param name="id">
        /// </param>
        /// <param name="pos">
        /// </param>
        /// <returns>
        /// </returns>
        public override byte GetByteToSend(TargetStore id, int pos)
        {
            byte data = 0;
            switch (id)
            {
                // we're handling READ(6); pos = 0 .. (_requestedBlocks * _requestedBlockLength - 1)
                case TargetStore.TapeData:
                {
                    int relativePosition = (int)(pos % _requestedBlockLength);
                    if (_transferPending && relativePosition == 0)
                    { // we need to fill buffer by reading another block
                        Debug.Assert(_transferLength == 0);
                        ContinueHandlingRead6();
                    }
                    if (_transferLength == 0) // buffer is still empty, so reading block failed; condition has already been reported; all we can do here is pretend to read 0 from buffer
                        break;

                    _transferLength--;
                    data = _transferBuffer[relativePosition];
                }
                break;
                default:
                    data = base.GetByteToSend(id, pos);
                    break;
            }

            LogMasked(LogMask.Data, $"tape: scsi_get_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2} {PrintableCharacter(data)}");
            return data;
        }




        /// <summary>
        /// Stores a byte received from the initiator into the named buffer at the given position.
        /// </summary>
        /// <param name="id">
        /// The target buffer the byte belongs to.
        /// </param>
        /// <param name="pos">
        /// The byte position within the transfer.
        /// </param>
        /// <param name="data">
        /// The byte value to store.
        /// </param>
        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {

            LogMasked(LogMask.Data, $"nscsi_hd: scsi_put_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2} {PrintableCharacter(data)}");


            switch (id)
            {
                // we're handling WRITE(6); pos == 0 .. (_requestedBlocks * _requestedBlockLength - 1)
                case TargetStore.TapeData:
                {
                    if (_transferLength == _requestedBlockLength) // buffer is still full, so writing block failed; condition has already been reported; all we can do is pretend to write to buffer
                        return;

                    int relativePosition = (int)(pos % _requestedBlockLength);
                    _transferBuffer[relativePosition] = data;
                    _transferLength++;
                    if (_transferPending && relativePosition == _requestedBlockLength - 1)
                    { // we need to empty buffer by writing another block
                        Debug.Assert(_transferLength == _requestedBlockLength);
                        ContinueHandlingWrite6();
                    }
                    return;
                }
                // we're handling MODE SELECT(6); pos == 0 .. (_parameterListLength - 1)
                case TargetStore.TapeParameterList:
                    _parameterList[pos] = data;
                    if (pos == _parameterListLength - 1)
                        ContinueHandlingModeSelect6();
                    return;

                default:
                    base.TakeReceivedByte(id, pos, data); return;
            }
        }


        // ----------------------------------------------------------

        // command handling


        private void HandleInquiry(byte lun)
        {


            bool vitalProductData = (MainStore[1] & 0x01) != 0; // should we respond with vital product data
            byte pageCode = MainStore[2];
            byte allocationLength = MainStore[4]; // allocation length

            Log($"command INQUIRY lun={lun} vpd_enable={vitalProductData} page_code=0x{pageCode:X2} alloc_len={allocationLength}");

            if ((MainStore[1] & 0x1e) != 0 || MainStore[3] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (vitalProductData || pageCode != 0) // error: we don't support vital product data or pages other than 0
            {
                ReportInvalidCommandField();
                return;
            }

            //assert(sizeof(MainStore) >= 36);
            MainStore.Fill(0, 36, 0);

            // Always report as tape (type 1). The Sun PROM encodes the SCSI target ID
            // in the CDB LUN field (SCSI-1 convention), so lun != 0 for target 4.
            // As a single-LUN device, always respond on whatever LUN is addressed.
            MainStore[0] = 0x01; // peripheral device type = 1 (sequential/tape)
            MainStore[1] = 0x80; // we support removing tape
            MainStore[2] = (_config != null) ? _config.ScsiVersion : (byte)0x02;
            MainStore[3] = (_config != null) ? _config.ResponseFormat : (byte)0x02;
            MainStore[4] = 32; // additional length

            if (_config != null)
            {
                MainStore.WriteText(8, _config.Vendor);
                MainStore.WriteText(16, _config.Product);
                MainStore.WriteText(32, _config.Revision);
            }
            else
            {
                MainStore.WriteText(8, "RETRO");
                MainStore.WriteText(16, "SCSI tape drive");
                MainStore.WriteText(32, "1.00");
            }

            for (int i = 8; i < 36; i++)
            {
                if (MainStore[i] == 0)
                    MainStore[i] = (byte)' '; // pad strings with spaces
            }

            SendData(0, allocationLength);
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleModeSelect6() // mandatory; SCSI-2 sections 8.2.8, 8.3.3, 10.3.3
        {
            bool pageFormat = (MainStore[1] & 0x10) != 0; // ignored; we always treat pages according to SCSI-2
            bool savePages = (MainStore[1] & 0x01) != 0;
            byte parameterListLength = MainStore[4]; // parameter list length

            LOG($"command MODE SELECT(6) page_format={pageFormat} save_pages={savePages} pl_len={parameterListLength}");


            if (((MainStore[1] & 0x0e) != 0) || MainStore[2] != 0 || MainStore[3] != 0) // error: reserved bits set
            { ReportInvalidCommandField(); return; }

            if (savePages) // error: we don't support saving pages
            { ReportInvalidCommandField(); return; }

            if (parameterListLength == 0) // success: we have nothing to do
            { CompleteWithStatus(SCSIStatus.Good); return; }

            _parameterListLength = parameterListLength;
            ReceiveData((byte)TargetStore.TapeParameterList, parameterListLength);
            // we continue in ContinueHandlingModeSelect6 through TakeReceivedByte
        }

        void ContinueHandlingModeSelect6()
        {

            // this function is called by TakeReceivedByte when parameter list buffer is filled
            if (_parameterListLength < 4) // error: truncated header
            { ReportParameterListLengthError(); return; }

            byte bufferMode = (byte)((_parameterList[2] & 0x70) >> 4); // ignored; we don't support buffering
            byte speed = (byte)(_parameterList[2] & 0x0f); // ignored; we're always fast
            byte blockDescriptorLength = _parameterList[3]; // block descriptor length

            LOG($"    buf_mode=0x{bufferMode:X2} speed=0x{speed:X2} bd_len={blockDescriptorLength}");



            if (_parameterListLength < 4 + blockDescriptorLength) // error: truncated block descriptor
            { ReportParameterListLengthError(); return; }

            if (blockDescriptorLength != 0 && blockDescriptorLength != 8) // error: we don't accept more than 1 block descriptor
            { ReportInvalidParameterField(); return; }

            if (blockDescriptorLength == 8)
            { // 1 block descriptor
                byte densityCode = _parameterList[4];
                uint blockCount = _parameterList.ReadUInt24BigEndian(5); // number of blocks
                uint blockLength = _parameterList.ReadUInt24BigEndian(9); // block length

                LOG($"    density_code=0x{densityCode:X2} blocks_num={blockCount} block_len={blockLength}");

                // Accept density code (store but don't reject — Sun PROMs send non-zero)
                // Accept blockCount (ignore — we don't limit by block count)
                if (blockLength == 0)
                    blockLength = _fixedBlockLength; // keep current if not specified

                _fixedBlockLength = blockLength;
                if (_fixedBlockLength > _transferBufferSize)
                {
                    if (_fixedBlockLength > _transferBufferSize)
                    {
                        ArrayPool<byte>.Shared.Return(_transferBuffer);
                        _transferBufferSize = _fixedBlockLength;
                        _transferBuffer = ArrayPool<byte>.Shared.Rent((int)_transferBufferSize);
                    }
                }
            }
            uint pageNumber = 0;
            int pagePosition = (int)(4 + blockDescriptorLength);

            while (pagePosition < _parameterListLength)
            { // we accept any number of pages
                if (_parameterListLength < pagePosition + 2)
                {
                    // SCSI-1 (ANSI X3.131-1986) does not standardize 2-byte mode pages —
                    // anything past the block descriptors is vendor-unique. Sun PROMs/
                    // SunOS st(4) send a 13-byte list (4 header + 8 BD + 1 trailing byte);
                    // accept and ignore trailing bytes that can't form a SCSI-2 page header.
                    break;
                }

                SCSIModeSelectSense pageCode = (SCSIModeSelectSense)(_parameterList[pagePosition] & 0x3f);
                byte pageLength = _parameterList[pagePosition + 1];

                LOG($"    page_num={pageNumber} page_code={ScsiLogNames.Of(pageCode)} page_len={pageLength}");


                if (_parameterListLength < pagePosition + 2 + pageLength) // error: truncated page
                {
                    ReportParameterListLengthError();
                    return;
                }

                switch (pageCode)
                {
                    case SCSIModeSelectSense.MediumPartitionPage1:
                    { // TODO: test more software and see if these pages need to be accommodated
                        if (pageLength < 6 || (pageLength % 2) != 0) // error: malformed page
                        {
                            ReportInvalidParameterField();
                            return;
                        }


                        byte map = _parameterList[pagePosition + 2]; // "maximum additional partitions"
                        byte apd = _parameterList[pagePosition + 3]; // "additional partitions defined"
                        bool fdp = (_parameterList[pagePosition + 4] & 0x80) != 0; // "fixed data partitions"
                        bool sdp = (_parameterList[pagePosition + 4] & 0x40) != 0; // "select data partitions"
                        bool idp = (_parameterList[pagePosition + 4] & 0x20) != 0; // "initiator-defined partitions"
                        byte psum = (byte)((_parameterList[pagePosition + 4] & 0x18) >> 3); // "partition size unit of measure"
                        byte mfr = (byte)_parameterList[pagePosition + 5]; // "medium format recognition"

                        //LOG("        map=%d apd=%d fdp=%d sdp=%d idp=%d psum=0x%x mfr=0x%02x\n", map, apd, fdp, sdp, idp, psum, mfr);

                        int descriptorNumber = 0; // partition size descriptor number
                        int descriptorPosition = 8; // partition size descriptor position
                        while (descriptorPosition < pageLength)
                        {
                            ushort ps = _parameterList.ReadUInt16BigEndian(pagePosition + descriptorPosition); // "partition size"

                            LOG($"        psd_num={descriptorNumber} ps={ps}");

                            descriptorNumber++;
                            descriptorPosition += 2;
                        }
                        break;
                    }
                    default:
                        LOG("        *** BAD PAGE\n");
                        break;

                }
                pageNumber++;
                pagePosition += 2 + pageLength;
            }
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleModeSense6() // mandatory; SCSI-2 sections 8.2.10, 8.3.3, 10.3.3
        {
            bool blockDescriptorDisabled = (MainStore[1] & 0x80) != 0; // should we not respond with block descriptor
            byte pageControl = (byte)(MainStore[2] >> 6);
            byte pageCode = (byte)(MainStore[2] & 0x3f);

            //LOG("command MODE SENSE(6) blockDescriptorDisabled=%d pageControl=0x%02x pageCode=0x%02x\n", blockDescriptorDisabled, pageControl, pageCode);

            if ((MainStore[1] & 0x17) != 0 || MainStore[3] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            if (pageCode != 0 && pageCode != (byte)SCSIModeSelectSense.ReturnAllModePages) // error: we don't support pages other than 0
            {
                ReportInvalidCommandField();
                return;
            }

            // TODO: support more pages, such as SPC_DATA_COMPRESSION_PAGE, and SCSIModeSelectSense.DeviceConfigurationPage with BIS bit set to indicate we support reporting block addresses in response to READ POSITION
            if (pageControl == (byte)SCSIModeSense.SavedValues) // error: we don't support saving parameters
            {

                ReportSavingNotSupported();
                return;
            }

            byte allocationLength = MainStore[4]; // allocation length
            byte responseLength = (byte)(blockDescriptorDisabled ? 4 : 12); // response length

            Debug.Assert(MainStore.Length >= responseLength);


            MainStore.Fill(0, responseLength, 0);

            MainStore[0] = (byte)(responseLength - 1); // mode data length does not include itself, per SCSI-2 section 8.3.3
            MainStore[2] = (byte)((_hasTape && _image.GetFile().IsReadOnly()) ? 0x80 : 0); // device-specific parameter
            MainStore[3] = (byte)(blockDescriptorDisabled ? 0 : 8); // block descriptor length
            if (!blockDescriptorDisabled)
            { // respond with block descriptor
                MainStore[4] = (byte)(_hasTape ? _image.GetFile().GetDensityCode() : 0); // density code
                MainStore.WriteUInt24BigEndian(9, _fixedBlockLength); // block length
            }
            SendData(TargetStore.Main, Math.Min(allocationLength, responseLength));
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleSendDiagnostic() // mandatory; SCSI-2 section 8.2.15
        {
            bool pageFormat = (MainStore[1] & 0x10) != 0;
            bool selfTest = (MainStore[1] & 0x04) != 0;
            bool deviceOffline = (MainStore[1] & 0x02) != 0;
            bool unitOffline = (MainStore[1] & 0x01) != 0;
            ushort parameterListLength = MainStore.ReadUInt16BigEndian(3); // parameter list length

            LOG($"command SEND DIAGNOSTIC page_format={pageFormat} self_test={selfTest} device_offline={deviceOffline} unit_offline={unitOffline} pl_len={parameterListLength}");

            if ((MainStore[1] & 0x08) != 0 || MainStore[2] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (parameterListLength != 0) // error: we don't support any parameters
            {
                ReportInvalidCommandField();
                return;
            }
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleTestUnitReady() // mandatory; SCSI-2 section 8.2.16
        {

            LOG("command TEST UNIT READY");
            if ((MainStore[1] & 0x1f) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandlePreventAllowMediumRemoval() // optional; SCSI-2 section 9.2.4
        {

            bool prevent = (MainStore[4] & 0x01) != 0; // should we prevent or allow removing tape

            //LOG("command %s MEDIUM REMOVAL\n", prevent ? "PREVENT" : "ALLOW");

            if ((MainStore[1] & 0x1f) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || (MainStore[4] & 0xfe) != 0) // error: reserved bits set
            { ReportInvalidCommandField(); return; }

            if (prevent)
            {
                if (!_hasTape) // error: no tape
                { ReportMediumNotPresent(); return; }

                // TODO: prevent removing tape, once MAME supports it
                CompleteWithStatus(SCSIStatus.Good); return;
            }
            else
            { // allow
              // TODO: allow removing tape, once MAME supports it
                CompleteWithStatus(SCSIStatus.Good); return;
            }
        }

        void HandleErase() // mandatory; SCSI-2 section 10.2.1
        {
#if _later_
			bool immed = scsi_cmdbuf[1] & 0x02; // ignored; we don't support buffering
			bool eom = scsi_cmdbuf[1] & 0x01; // should we erase to EOM instead of 1 block; "long"
			LOG("command ERASE immed=%d eom=%d\n", immed, eom);
			if ((scsi_cmdbuf[1] & 0x1c) || scsi_cmdbuf[2] || scsi_cmdbuf[3] || scsi_cmdbuf[4]) // error: reserved bits set
				return report_bad_cdb_field();

			if (!m_has_tape) // error: no tape
				return report_no_medium();

			if (m_image.get_file().is_read_only()) // error: tape is read-only
				return report_read_only();

			try
			{
				m_image.get_file().erase(eom);
				return scsi_status_complete(SS_GOOD);
			}
			catch (std::exception &e) { // error: writing to tape failed
				osd_printf_error("ERASE FAILURE: nscsi_tape_device::handle_erase: %s\n", e.what());
				return report_erase_failure();
			}
#endif
        }

        void HandleLoadUnload() // optional; SCSI-2 section 10.2.2
        {
            bool immed = (MainStore[1] & 0x01) != 0; // ignored; we don't support buffering
            bool eom = (MainStore[4] & 0x04) != 0; // should we rewind to EOM instead of BOM on unload
            bool retension = (MainStore[4] & 0x02) != 0; // ignored; we're always tense
            bool load = (MainStore[4] & 0x01) != 0; // should we load or unload tape

            //LOG("command %s immed=%d eom=%d retension=%d\n", load ? "LOAD" : "UNLOAD", immed, eom, retension);

            if ((MainStore[1] & 0x1e) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || (MainStore[4] & 0xf8) != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (load && eom) // error: invalid combination of command options
            {
                ReportInvalidCommandField();
                return;
            }


            if (load)
            {
                if (!_hasTape) // error: no tape
                {
                    ReportMediumNotPresent();
                    return;
                }

                _image.GetFile().Rewind(false);
                CompleteWithStatus(SCSIStatus.Good);
                return;
            }
            else
            { // unload
                if (_hasTape) // rewind tape if it's there
                    _image.GetFile().Rewind(eom);
                CompleteWithStatus(SCSIStatus.Good);
                return;
            }
        }

        void HandleLocate() // optional; SCSI-2 section 10.2.3
        {

            bool blockAddressType = (MainStore[1] & 0x04) != 0; // ignored; we always use logical block addresses
            bool changePartition = (MainStore[1] & 0x02) != 0;
            bool immed = (MainStore[1] & 0x01) != 0; // ignored; we don't support buffering
            uint requestedBlockAddress = (uint)MainStore.ReadInt32BigEndian(3); // requested block address to locate
            byte partition = MainStore[8];

            //LOG("command LOCATE blockAddressType=%d changePartition=%d immed=%d requestedBlockAddress=%d partition=0x%02x\n", blockAddressType, changePartition, immed, requestedBlockAddress, partition);

            if ((MainStore[1] & 0x18) != 0 || MainStore[2] != 0 || MainStore[7] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (changePartition) // error: we don't support partitions other than 0
            {
                ReportInvalidCommandField();
                return;
            }


            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }

            try
            {
                TapeStatus status = _image.GetFile().LocateBlock(requestedBlockAddress);
                switch (status)
                {
                    case TapeStatus.Ok: // success: we located requested block
                        CompleteWithStatus(SCSIStatus.Good);
                        return;

                    case TapeStatus.EndOfData: // error: we reached EOD
                    case TapeStatus.EndOfDataEarlyWarning: // error: we reached EOD and we're also between EW and EOM
                        ReportEndOfData(0, status == TapeStatus.EndOfDataEarlyWarning);
                        return;

                    case TapeStatus.EndOfMedium: // error: we reached EOM
                        ReportEndOfMedium(false);
                        return;

                    default:
                        Debug.Assert(false);
                        break;
                }
            }
            catch (System.Exception e)
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_locate:{e.Message}", Logger.LogLevel.Error);
                ReportReadFailure();
                return;
            }

        }

        void HandleRead6() // mandatory; SCSI-2 section 10.2.4
        {
            bool suppress = (MainStore[1] & 0x02) != 0; // should we suppress indicating incorrect length
            bool fixedLength = (MainStore[1] & 0x01) != 0; // should we read many fixed-length blocks instead of 1 variable-length block
            uint requestedItems = MainStore.ReadUInt24BigEndian(2); // requested number of blocks or bytes to read; "transfer length"


            LOG($"command READ(6) suppress={suppress} fixed={fixedLength} req_items_num={requestedItems}");

            if ((MainStore[1] & 0x1c) != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            if (fixedLength && suppress) // error: invalid combination of command options
            {
                ReportInvalidCommandField();
                return;
            }

            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }

            // A fixed-block-only drive (the Emulex MT-02 on QIC-24: 512-byte physical blocks,
            // no larger records) serves every READ from its block stream. The Sun-3/60 v3.0.1
            // PROM boots st(0,4,0) with READ(6) 08 80 00 80 00 00: Fixed bit clear, transfer
            // length 32768, and a SunOS install tape's first file is 64 such blocks. Read that
            // length as bytes and take it as whole blocks. NOT VERIFIED against an MT-02
            // manual: what the real controller does with a Fixed-clear READ is inferred from
            // that PROM and those tapes; a length that is not a whole number of blocks is
            // rejected as an invalid CDB field rather than guessed at.
            _residueUnit = 1;
            if (!fixedLength && _config != null && _config.FixedBlockOnly)
            {
                if (requestedItems % _fixedBlockLength != 0)
                {
                    ReportInvalidCommandField();
                    return;
                }
                requestedItems /= _fixedBlockLength;
                fixedLength = true;
                _residueUnit = _fixedBlockLength; // the host asked in bytes; report residue in bytes
            }

            if (requestedItems == 0) // success: we have nothing to do
            {
                CompleteWithStatus(SCSIStatus.Good);
                return;
            }

            if (!fixedLength && requestedItems > _transferBufferSize)
            {
                ArrayPool<byte>.Shared.Return(_transferBuffer);
                _transferBufferSize = requestedItems;
                _transferBuffer = ArrayPool<byte>.Shared.Rent((int)_transferBufferSize);
            }
            _transferPending = true;
            _transferLength = 0;
            _transferredBlocks = 0;
            _requestedBlocks = fixedLength ? requestedItems : 1;
            _requestedBlockLength = fixedLength ? _fixedBlockLength : requestedItems;
            _transferFixedBlocks = fixedLength;
            _suppressIncorrectLength = suppress;

            Debug.Assert(_requestedBlockLength <= _transferBufferSize);

            SendData(TargetStore.TapeData, (int)(_requestedBlocks * _requestedBlockLength));
            // we continue in ContinueHandlingRead6 through GetByteToSend
        }

        void ContinueHandlingRead6()
        {
            // this function is called by GetByteToSend every time read/write buffer is emptied
            Debug.Assert(_hasTape);
            Debug.Assert(_transferLength == 0);



            try
            {
                // Read one block from tape. Use _requestedBlockLength (not _transferBufferSize) so
                // split-file segments return fixed-size chunks matching the SCSI block size.
                // For CPTP, records are pre-sized so this limits correctly too.
                // A fixed-block-only drive reads its block stream (record sizes in the image are
                // how it was dumped, not structure on the medium); other drives read one record.
                (TapeStatus status, uint bytesRead) result = (_transferFixedBlocks && _config != null && _config.FixedBlockOnly)
                    ? _image.GetFile().ReadFixedBlock(_transferBuffer, _requestedBlockLength)
                    : _image.GetFile().ReadBlock(_transferBuffer, _requestedBlockLength);
                TapeStatus status = result.Item1;
                uint blockLength = result.Item2;

                switch (status)
                {
                    case TapeStatus.Ok:
                    { // success: we read another block
                        bool over = blockLength > _requestedBlockLength;
                        bool under = blockLength < _requestedBlockLength;

                        if (under && !_suppressIncorrectLength)
                        {
                            // SCSI spec: underlength variable-length READ transfers the
                            // actual data, then reports CHECK CONDITION with ILI (Incorrect
                            // Length Indicator) and sense key NO_SENSE. The data IS valid —
                            // the record was just shorter than requested. The info field
                            // contains the residual (requested - actual), signed.
                            // The Sun-3 PROM boot block reads 32 bytes from a 32KB record
                            // to check the a.out header — it expects to get the data even
                            // though the lengths don't match.
                            _transferLength = blockLength; // transfer actual data to host
                            _transferPending = false;
                            ReportIncorrectLength(false, (int)(_transferFixedBlocks ? (_requestedBlocks - _transferredBlocks) * _residueUnit : (_requestedBlockLength - blockLength)));
                            return;
                        }

                        if (over)
                        { // overlength: record bigger than buffer — data truncated, error
                            _transferPending = false;
                            ReportIncorrectLength(true, (int)(_transferFixedBlocks ? (_requestedBlocks - _transferredBlocks) * _residueUnit : (_requestedBlockLength - blockLength)));
                            return;
                        }

                        if (under && _suppressIncorrectLength) LOG("    *** UNDERLENGTH");

                        _transferLength = blockLength;
                        _transferredBlocks++;
                        if (_transferredBlocks == _requestedBlocks)
                        { // success: we're done
                            _transferPending = false;
                            CompleteWithStatus(SCSIStatus.Good);
                            return;
                        }
                        return; // we should read some more blocks
                    }
                    case TapeStatus.Filemark: // error: we reached filemark
                    case TapeStatus.FilemarkEarlyWarning: // error: we reached filemark and we're also between EW and EOM
                        _transferPending = false;
                        Debug.Assert(blockLength == 0);
                        ReportFilemark((int)(_transferFixedBlocks ? (_requestedBlocks - _transferredBlocks) * _residueUnit : _requestedBlockLength), status == TapeStatus.FilemarkEarlyWarning);
                        return;

                    case TapeStatus.EndOfData: // error: we reached EOD
                    case TapeStatus.EndOfDataEarlyWarning: // error: we reached EOD and we're also between EW and EOM
                        _transferPending = false;
                        Debug.Assert(blockLength == 0);
                        ReportEndOfData((int)(_transferFixedBlocks ? (_requestedBlocks - _transferredBlocks) * _residueUnit : _requestedBlockLength), status == TapeStatus.EndOfDataEarlyWarning);
                        return;

                    case TapeStatus.EndOfMedium: // error: we reached EOM
                        _transferPending = false;
                        Debug.Assert(blockLength == 0);
                        ReportEndOfMedium(false, (int)(_transferFixedBlocks ? (_requestedBlocks - _transferredBlocks) * _residueUnit : _requestedBlockLength));
                        return;

                    default:
                        Debug.Assert(false);
                        break;
                }
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::continue_handling_read_6: {e.Message}", Logger.LogLevel.Error);
                ReportReadFailure();
                return;
            }
        }

        void HandleReadBlockLimits() // mandatory; SCSI-2 section 10.2.5
        {
            LOG("command READ BLOCK LIMITS");
            if ((MainStore[1] & 0x1f) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            Debug.Assert(MainStore.Length >= 6);
            MainStore.Fill(0, 6, 0);

            MainStore.WriteUInt24BigEndian(1, 0xffffff); // 16MB; "maximum block length limit"
            MainStore.WriteUInt16BigEndian(4, (ushort)_fixedBlockLength); // "minimum block length limit"
            SendData(TargetStore.Main, 6);
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleReadPosition() // optional; SCSI-2 section 10.2.6
        {
            bool blockAddressType = (MainStore[1] & 0x01) != 0; // ignored; we always use logical block addresses
            LOG($"command READ POSITION block_addr_type={blockAddressType}");

            if ((MainStore[1] & 0x1e) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0 || MainStore[5] != 0 || MainStore[6] != 0 || MainStore[7] != 0 || MainStore[8] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }


            try
            {
                (TapeStatus status, uint position) result = _image.GetFile().ReadPosition();
                TapeStatus status = result.Item1;
                uint blockAddress = result.Item2;
                switch (status)
                {
                    case TapeStatus.Ok: // we're right after some block (at EOD, or at filemark, or at another block); block address is valid
                        LOG($"    block_addr={blockAddress}");
                        break;

                    case TapeStatus.BeginningOfMedium: // we're at BOM; block address is valid and 0
                        LOG($"    BOM block_addr={blockAddress}");
                        Debug.Assert(blockAddress == 0);
                        break;

                    case TapeStatus.EarlyWarning: // we're between EW and EOM; block address is valid
                        LOG($"    EW block_addr={blockAddress}");
                        break;

                    case TapeStatus.Unknown: // we're after EOD or inside some block; block address is not valid
                    case TapeStatus.UnknownEarlyWarning: // we're after EOD or inside some block and also between EW and EOM; block address is not valid

                        LOG($"    UNKNOWN{(status == TapeStatus.UnknownEarlyWarning ? " EW" : " ")} block_addr={blockAddress}");
                        Debug.Assert(blockAddress == 0);
                        break;

                    case TapeStatus.EndOfMedium: // we're at EOM; block address is not valid
                        LOG($"    EOM block_addr={blockAddress}");
                        Debug.Assert(blockAddress == 0);
                        break;
                    default:
                        Debug.Assert(false);
                        break;
                }
                bool bom = status == TapeStatus.BeginningOfMedium;
                bool eom = status == TapeStatus.EarlyWarning
                              || status == TapeStatus.UnknownEarlyWarning
                              || status == TapeStatus.EndOfMedium;
                bool bpu = status == TapeStatus.Unknown
                              || status == TapeStatus.UnknownEarlyWarning
                              || status == TapeStatus.EndOfMedium;
                Debug.Assert(MainStore.Length >= 20);
                MainStore.Fill(0, 20, 0);

                MainStore[0] = (byte)((bom ? 0x80 : 0) // is position at BOM
                               | (eom ? 0x40 : 0) // is position between EW and EOM
                               | (bpu ? 0x04 : 0)); // is next block address invalid; "block position unknown"

                MainStore.WriteUInt32BigEndian(4, blockAddress); // address of next block to be read/written; "first block location"
                MainStore.WriteUInt32BigEndian(8, blockAddress); // address of last buffered block; we don't support buffering, so we set it to next block address; "last block location"
                SendData(TargetStore.Main, 20);
                CompleteWithStatus(SCSIStatus.Good);
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_read_position:{e.Message}", Logger.LogLevel.Error);
                ReportReadFailure();
                return;
            }
        }

        void HandleReleaseUnit() // mandatory; SCSI-2 section 10.2.9
        {

            bool tpr = (MainStore[1] & 0x10) != 0; // "third-party release"
            byte tpdi = (byte)((MainStore[1] & 0x0e) >> 1); // "third-party device id"

            LOG($"command RELEASE UNIT tpr={tpr} tpdi={tpdi}");

            if ((MainStore[1] & 0x01) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            // TODO: release unit, once MAME supports multiple initiators
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleReserveUnit() // mandatory; SCSI-2 section 10.2.10
        {
            bool tpr = (MainStore[1] & 0x10) != 0; // "third-party release"
            byte tpdi = (byte)((MainStore[1] & 0x0e) >> 1); // "third-party device id"

            LOG($"command RESERVE UNIT tpr={tpr} tpdi={tpdi}");

            if ((MainStore[1] & 0x01) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            // TODO: reserve unit, once MAME supports multiple initiators
            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleRewind() // mandatory; SCSI-2 section 10.2.11
        {

            bool immed = (MainStore[1] & 0x01) != 0; // ignored; we don't support buffering
            LOG($"command REWIND immed={immed}");

            if ((MainStore[1] & 0x1e) != 0 || MainStore[2] != 0 || MainStore[3] != 0 || MainStore[4] != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }

            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }

            _image.GetFile().Rewind(false);

            CompleteWithStatus(SCSIStatus.Good);
        }

        void HandleSpace() // mandatory; SCSI-2 section 10.2.12
        {
            SCSISpace itemType = (SCSISpace)(MainStore[1] & 0x07); // what type of items should we space over
            int requestedItemsWithDirection = MainStore.ReadInt24BigEndian(2); // requested direction and number of items to space over; "count"

            MainStore.ReadUInt24BigEndian(2); // requested direction and number of items to space over; "count"
                                      //LOG("command SPACE itemType=0x%02x requestedItemsWithDirection=%d\n", itemType, requestedItemsWithDirection);

            if ((MainStore[1] & 0x18) != 0) // error: reserved bits set
            {
                ReportInvalidCommandField();
                return;
            }


            if (itemType != SCSISpace.Blocks && itemType != SCSISpace.Filemarks && itemType != SCSISpace.EndOfData) // error: we don't support spacing over setmarks or sequential filemarks
            {
                ReportInvalidCommandField();
                return;
            }

            if (!_hasTape) // error: no tape
            {
                ReportMediumNotPresent();
                return;
            }


            try
            {
                if (itemType == SCSISpace.EndOfData)
                { // spacing EOD needs special handling
                    TapeStatus status1 = _image.GetFile().SpaceToEndOfData();
                    switch (status1)
                    {
                        case TapeStatus.Ok: // success: we reached EOD
                            CompleteWithStatus(SCSIStatus.Good);
                            return;

                        case TapeStatus.EndOfMedium: // error: we reached EOM
                            ReportEndOfMedium(false, 0, true);
                            return;

                        default:
                            Debug.Assert(false);
                            break;
                    }
                }
                if (requestedItemsWithDirection == 0) // success: we have nothing to do
                {
                    CompleteWithStatus(SCSIStatus.Good);
                    return;
                }

                bool marks = itemType == SCSISpace.Filemarks;
                bool reverse = requestedItemsWithDirection < 0;
                uint requestedItems = (uint)(reverse ? -requestedItemsWithDirection : requestedItemsWithDirection);
                (TapeStatus status, uint skipped) result = marks ? (reverse ? _image.GetFile().SpaceFilemarksReverse(requestedItems)
                                                     : _image.GetFile().SpaceFilemarks(requestedItems))
                                          : (reverse ? _image.GetFile().SpaceBlocksReverse(requestedItems)
                                                     : _image.GetFile().SpaceBlocks(requestedItems));
                TapeStatus status = result.Item1;
                uint itemCount = result.Item2;
                switch (status)
                {
                    case TapeStatus.Ok: // success: we reached requested item
                        Debug.Assert(itemCount == requestedItems);
                        CompleteWithStatus(SCSIStatus.Good);
                        return;

                    case TapeStatus.BeginningOfMedium: // error: we reached BOM
                        ReportBeginningOfMedium((int)(requestedItems - itemCount));
                        return;

                    case TapeStatus.Filemark: // error: we reached filemark
                    case TapeStatus.FilemarkEarlyWarning: // error: we reached filemark and we're also between EW and EOM
                        ReportFilemark((int)(requestedItems - itemCount), status == TapeStatus.FilemarkEarlyWarning);
                        return;

                    case TapeStatus.EndOfData: // error: we reached EOD
                    case TapeStatus.EndOfDataEarlyWarning: // error: we reached EOD and we're also between EW and EOM
                        ReportEndOfData((int)(requestedItems - itemCount), status == TapeStatus.EndOfDataEarlyWarning);
                        return;

                    case TapeStatus.EndOfMedium: // error: we reached EOM
                        ReportEndOfMedium(false, (int)(requestedItems - itemCount));
                        return;

                    default:
                        Debug.Assert(false);
                        return;
                }
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_space:{e.Message}", Logger.LogLevel.Error);
                ReportReadFailure();
                return;
            }
        }

        void HandleWrite6() // mandatory; SCSI-2 section 10.2.14
        {
#if _later_
			bool fixed = scsi_cmdbuf[1] & 0x01; // should we write many fixed-length blocks instead of 1 variable-length block
			u32 req_items_num = get_u24be(&scsi_cmdbuf[2]); // requested number of blocks or bytes to write; "transfer length"
			LOG("command WRITE(6) fixed=%d req_items_num=%d\n", fixed, req_items_num) ;
			if (scsi_cmdbuf[1] & 0x1e) // error: reserved bits set
				return report_bad_cdb_field();

			if (!m_has_tape) // error: no tape
				return report_no_medium();

			if (m_image.get_file().is_read_only()) // error: tape is read-only
				return report_read_only();

			if (req_items_num == 0) // success: we have nothing to do
				return scsi_status_complete(SS_GOOD);

			if (!fixed && req_items_num > m_rw_buf_size) {
				m_rw_buf_size = req_items_num;
				m_rw_buf = std::make_unique<u8[]>(m_rw_buf_size);
			}
			m_rw_pending = true;
			m_rw_len = 0;
			m_rw_blocks_num = 0;
			m_rw_req_blocks_num = fixed ? req_items_num : 1;
			m_rw_req_block_len = fixed ? m_fixed_block_len : req_items_num;
			m_rw_fixed_blocks = fixed;
			assert(m_rw_req_block_len <= m_rw_buf_size);
			scsi_data_out(TAPE_RW_BUF_ID, m_rw_req_blocks_num * m_rw_req_block_len);
			// we continue in continue_handling_write_6 through scsi_put_data
#endif
        }

        void ContinueHandlingWrite6()
        {
#if _later_
			// this function is called by scsi_put_data every time read/write buffer is filled
			assert(m_has_tape);
			assert(m_rw_len == m_rw_req_block_len);
			try
			{
				auto status = m_image.get_file().write_block(m_rw_buf.get(), m_rw_req_block_len);
				switch (status)
				{
					case tape_status::OK: // success: we wrote another block
						m_rw_len = 0;
						m_rw_blocks_num++;
						if (m_rw_blocks_num == m_rw_req_blocks_num)
						{ // success: we're done
							m_rw_pending = false;
							return scsi_status_complete(SS_GOOD);
						}
						return; // we should write some more blocks

					case tape_status::EW: // success: we wrote another block, but we're between EW and EOM
						m_rw_len = 0;
						m_rw_blocks_num++;
						m_rw_pending = false;
						return report_ew(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) : m_rw_req_block_len);

					case tape_status::EOM: // error: we reached EOM
						m_rw_pending = false;
						return report_eom(true, m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) : m_rw_req_block_len);

					default:
						assert(false);
				}
			}
			catch (std::exception &e) { // error: writing to tape failed
				osd_printf_error("WRITE FAILURE: nscsi_tape_device::continue_handling_write_6: %s\n", e.what());
				return report_write_failure();
			}
#endif
        }

        void HandleWriteFilemarks() // mandatory; SCSI-2 section 10.2.15
        {
#if _later_
				bool setmarks = scsi_cmdbuf[1] & 0x02; // should we write setmarks instead of filemarks
				bool immed = scsi_cmdbuf[1] & 0x01; // ignored; we don't support buffering
				u32 req_marks_num = get_u24be(&scsi_cmdbuf[2]); // requested number of marks to write; "transfer length"
				LOG("command WRITE FILEMARKS setmarks=%d immed=%d req_marks_num=%d\n", setmarks, immed, req_marks_num);
				if (scsi_cmdbuf[1] & 0x1c) // error: reserved bits set
					return report_bad_cdb_field();

				if (setmarks) // error: we don't support writing setmarks
					return report_bad_cdb_field();

				if (!m_has_tape) // error: no tape
					return report_no_medium();

				if (m_image.get_file().is_read_only()) // error: tape is read-only
					return report_read_only();

				try
				{
					auto status = m_image.get_file().write_filemarks(req_marks_num);
					switch (status)
					{
						case tape_status::OK: // success: we wrote all filemarks
							return scsi_status_complete(SS_GOOD);

						case tape_status::EW: // success: we wrote all filemarks, but we're between EW and EOM
							return report_ew();

						case tape_status::EOM: // error: we reached EOM
							return report_eom(true, req_marks_num);

						default:
							assert(false);
					}
				}
				catch (std::exception &e) { // error: writing to tape failed
					osd_printf_error("WRITE FAILURE: nscsi_tape_device::handle_write_filemarks: %s\n", e.what());
					return report_write_failure();
				}
		}
#endif
        }


        void LOG(string msg)
        {
            LogMasked(LogMask.Command, msg);
        }

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * Direct mechanical port of MAME nscsi/tape.cpp (BSD-3-Clause,
        //   Mietek Bak) — datasheet comments + commit-style notes are
        //   kept verbatim.
        // * Tape loading uses the host-supplied ISCSIStorageBackend
        //   (Buses.SCSI). The legacy IsMountedCallback /
        //   DeviceInfoCallback path was rewritten to go through
        //   StorageBackend.IsMounted / StorageBackend.DeviceInfo to
        //   match the ConfigurableHDD precedent.
        // * No IDisposable: the tape device owns an ArrayPool buffer
        //   that is rented once for the lifetime of the device; no
        //   unmanaged resource needs explicit teardown.
    }

}

