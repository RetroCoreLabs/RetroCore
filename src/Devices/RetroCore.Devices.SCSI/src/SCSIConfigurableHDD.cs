//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;
using RetroCore.Common;

// Disambiguate against System.Buffer — the legacy SCSI port uses an
// internal Buffer class from Buses.SCSI for byte-array packing.

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Configuration-driven SCSI hard disk device.
    /// Replaces the hardcoded SCSIHDD + SCSIHDDMicropolis pattern with a data-driven approach
    /// where all identity, geometry, and quirk parameters come from <see cref="SCSIDeviceConfig"/>.
    /// </summary>
    public class SCSIConfigurableHDD : SCSIFullDevice, ISCSIConfigurable
    {
        #region Fields

        private readonly SCSIDeviceConfig _config;
        private readonly HdInfo _hdinfo;
        private ByteStore? _sectorData;
        private ByteStore _inquiryData;
        private readonly ScsiBlockCheck _blockCheck; // VERIFY and REASSIGN BLOCKS
        private int _lba;
        private int _curLba;
        private int _blocks;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Constructs a configuration-driven SCSI hard disk, deriving geometry and identity from
        /// <paramref name="config"/>.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus this device attaches to.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI target id for this device.
        /// </param>
        /// <param name="clockSpeed">
        /// The device clock speed in Hz.
        /// </param>
        /// <param name="config">
        /// The device configuration carrying geometry and identity.
        /// </param>
        public SCSIConfigurableHDD(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
            : base(bus, scsiId, clockSpeed)
        {
            _config = config;
            _hdinfo = new HdInfo();
            _config.PopulateHdInfo(_hdinfo);
            _inquiryData = _config.BuildInquiryData();

            DeviceName = $"SCSI-{_config.DeviceType} [{scsiId}]";
            _sectorData = new ByteStore(_hdinfo.SectorBytes);
            _curLba = -1;
            _blockCheck = new ScsiBlockCheck(this, ReadBlock, EffectiveLastLba);

            SetLogFilter(LogMask.Command);
            DeviceReset();
        }

        #endregion Constructors

        #region Properties

        /// <inheritdoc/>
        public SCSIDeviceConfig Config => _config;

        #endregion Properties

        #region Public methods

        /// <inheritdoc/>
        public string[] GetConfigKeys() => _config.GetConfigKeys();

        /// <inheritdoc/>
        public string GetConfigValue(string key) => _config.GetValue(key);

        /// <inheritdoc/>
        public bool SetConfigValue(string key, string value)
        {
            bool result = _config.SetValue(key, value);
            if (result)
            {
                // Refresh derived state
                _config.PopulateHdInfo(_hdinfo);
                _inquiryData = _config.BuildInquiryData();
            }
            return result;
        }

        /// <summary>
        /// Resets the device and raises a UNIT ATTENTION sense condition as required after power-on or bus reset.
        /// </summary>
        public override void DeviceReset()
        {
            base.DeviceReset();
            _curLba = -1;

            // SCSI spec: devices shall report UNIT ATTENTION after power-on/reset
            // ASC 0x29 = "Power on, reset, or bus device reset occurred"
            // Verified against real NDMICROP trace: 0x70 0x00 0x06 ... 0x29 0x00
            StoreSenseWithoutInformation(SenseKey.UnitAttention, SCSIAdditionalSenseCodes.PowerOnResetOrBusDeviceResetOccurred);
        }

        /// <summary>
        /// Starts the device. No additional startup work is required.
        /// </summary>
        public override void DeviceStart()
        {
            // No additional startup needed
        }

        /// <summary>
        /// Returns the next byte to send to the initiator from the named buffer, fetching disk sectors on
        /// demand for data transfers.
        /// </summary>
        /// <param name="id">
        /// The source buffer to read from.
        /// </param>
        /// <param name="pos">
        /// The byte position within the current transfer.
        /// </param>
        /// <returns>
        /// The byte at <paramref name="pos"/>, or <c>0x00</c> when no media is present.
        /// </returns>
        public override byte GetByteToSend(TargetStore id, int pos)
        {
            // The sense data does not come from the pack: without one it says that there is none.
            if (id == TargetStore.SenseAnswer)
                return base.GetByteToSend(id, pos);

            if (!HasMedia())
                return 0x00;

            byte data;
            if (id != TargetStore.DiskData)
            {
                data = base.GetByteToSend(id, pos);
            }
            else
            {
                int clba = _lba + pos / _hdinfo.SectorBytes;
                if (clba != _curLba)
                {
                    _curLba = clba;
                    _sectorData = ReadBlock(_curLba);
                }

                if (_sectorData == null)
                    data = 0x00;
                else
                    data = _sectorData[pos % _hdinfo.SectorBytes];
            }

            LogMasked(LogMask.Data, $"scsi_get_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2} {PrintableCharacter(data)}");
            return data;
        }

        /// <summary>
        /// Stores a received byte into the named buffer, flushing a full disk sector to the backend when
        /// the sector boundary is reached.
        /// </summary>
        /// <param name="id">
        /// The destination buffer for the byte.
        /// </param>
        /// <param name="pos">
        /// The byte position within the current transfer.
        /// </param>
        /// <param name="data">
        /// The received byte to store.
        /// </param>
        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            LogMasked(LogMask.Data, $"scsi_put_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2} {PrintableCharacter(data)}");

            // Non-data writes (CDB, sense, message buffers) go to base class always.
            // The _sectorData null check must only apply to TargetStore.DiskData writes.
            if (id != TargetStore.DiskData)
            {
                base.TakeReceivedByte(id, pos, data);
                return;
            }

            if (_blockCheck.TakesData)
            {
                _blockCheck.PutData(pos, data);
                return;
            }

            if (_sectorData == null)
            {
                LogRW("scsi_put_data: null sector buffer!");
                return;
            }

            int offset = pos % _hdinfo.SectorBytes;
            _sectorData[offset] = data;
            _curLba = _lba + pos / _hdinfo.SectorBytes;
            if (offset == _hdinfo.SectorBytes - 1)
            {
                if (!WriteBlock(_curLba, _sectorData))
                    Log($"HD WRITE ERROR lba={_curLba} !");
            }
        }

        /// <summary>
        /// Decodes and executes the current SCSI command from the command buffer, enforcing LUN restrictions.
        /// </summary>
        public override void ExecuteCommand()
        {
            SCSICommands cmd = (SCSICommands)MainStore[0];
            int lun = GetLogicalUnit(MainStore[1] >> 5);
            _blockCheck.NewCommand();

            // LUN check: only INQUIRY, REQUEST_SENSE, and TEST_UNIT_READY allowed for LUN > 0
            if (!_config.SupportLun && lun != 0)
            {
                if (cmd != SCSICommands.Inquiry &&
                    cmd != SCSICommands.RequestSense &&
                    cmd != SCSICommands.TestUnitReady)
                {
                    ReportUnsupportedUnit(cmd, (byte)lun);
                    return;
                }
            }

            if (cmd != SCSICommands.Read6)
            {
                LogMasked(LogMask.Command,
                    $"COMMAND[{ScsiLogNames.Of(cmd)}] : 0x{MainStore[0]:X2}, 0x{MainStore[1]:X2}, 0x{MainStore[2]:X2}, 0x{MainStore[3]:X2}, 0x{MainStore[4]:X2}, 0x{MainStore[5]:X2}");
            }

            switch (cmd)
            {
                case SCSICommands.TestUnitReady:
                    CommandTestUnitReady();
                    break;

                case SCSICommands.RequestSense:
                    CommandRequestSense(lun);
                    break;

                case SCSICommands.Inquiry:
                    CommandInquiry(lun);
                    break;

                case SCSICommands.Read6:
                    CommandRead6();
                    break;

                case SCSICommands.Write6:
                    CommandWrite6();
                    break;

                case SCSICommands.Read10:
                    CommandRead10();
                    break;

                case SCSICommands.Write10:
                    CommandWrite10();
                    break;

                case SCSICommands.ReadCapacity:
                    CommandReadCapacity();
                    break;

                case SCSICommands.ModeSense6:
                    CommandModeSense(lun);
                    break;

                case SCSICommands.ModeSelect6:
                    CommandModeSelect();
                    break;

                case SCSICommands.FormatUnit:
                    CommandFormatUnit();
                    break;

                case SCSICommands.Verify10:
                    _blockCheck.StartVerify(_hdinfo.SectorBytes);
                    break;

                case SCSICommands.ReassignBlocks:
                    _blockCheck.StartReassign();
                    break;

                case SCSICommands.StartStopUnit:
                    Log($"command {((MainStore[4] & 0x1) != 0 ? "START" : "STOP")} UNIT");
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.SendDiagnostic:
                    CommandSendDiagnostic();
                    break;

                case SCSICommands.ReceiveDiagnosticResults:
                    CommandReceiveDiagnostic();
                    break;

                case SCSICommands.Reserve:
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.Release:
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.Seek6:
                    CommandSeek6();
                    break;

                case SCSICommands.PreventAllowMediumRemoval:
                    Log("command PREVENT/ALLOW MEDIUM REMOVAL");
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                default:
                    LogMasked(LogMask.Unsupported, $"command {ScsiLogNames.Of(cmd)} [0x{MainStore[0]:X2}] ***UNKNOWN***");
                    base.ExecuteCommand();
                    break;
            }
        }

        #endregion Public methods

        #region Protected methods

        /// <summary>
        /// Builds the MODE SENSE response for the requested page(s) into the command buffer and completes
        /// the command.
        /// </summary>
        /// <param name="lun">
        /// The logical unit number addressed by the command.
        /// </param>
        protected virtual void CommandModeSense(int lun)
        {
            Log($"command MODE SENSE 6 lun={lun} page=0x{(MainStore[2] & 0x3f):X2} alloc=0x{MainStore[4]:X2}");

            if (lun != 0)
            {
                ReportUnsupportedUnit();
                return;
            }

            int page = MainStore[2] & 0x3f;
            int size = MainStore[4];
            int pos = 1;
            MainStore[pos++] = 0x00; // medium type
            MainStore[pos++] = 0x00; // WP, cache

            uint value = _hdinfo.DiskSizeInBlocks;

            // Block descriptor
            MainStore[pos++] = 0x08; // Block descriptor length
            MainStore[pos++] = 0x00;
            MainStore.WriteUInt24BigEndian(pos, value);
            pos += 3;
            MainStore[pos++] = 0x00;
            MainStore.WriteUInt24BigEndian(pos, _hdinfo.SectorBytes);
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x00: // Unit attention parameters page
                        MainStore[pos++] = 0x80;
                        MainStore[pos++] = 0x02;
                        MainStore[pos++] = 0x00;
                        MainStore[pos++] = 0x00;
                        break;

                    case 0x01: // Read-write error recovery page
                        MainStore[pos++] = 0x01;
                        MainStore[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) MainStore[pos++] = 0x00;
                        break;

                    case 0x02: // Disconnect-reconnect page
                        MainStore[pos++] = 0x02;
                        MainStore[pos++] = 0x0e;
                        for (int i = 0; i < 14; i++) MainStore[pos++] = 0x00;
                        break;

                    case 0x03: // Format parameters page
                        pos = WriteModePage03(pos);
                        break;

                    case 0x04: // Rigid drive geometry page
                        pos = WriteModePage04(pos);
                        break;

                    case 0x08: // Caching page
                        MainStore[pos++] = 0x08;
                        MainStore[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) MainStore[pos++] = 0x00;
                        break;

                    case 0x30: // Apple firmware ID page
                        if (_config.AppleModePage30)
                        {
                            pos = WriteModePage30(pos);
                        }
                        else if (page != 0x3f)
                        {
                            Log($"mode sense page 0x{page:X2} unhandled");
                            fail = true;
                        }
                        break;

                    default:
                        if (page != 0x3f)
                        {
                            Log($"mode sense page 0x{page:X2} unhandled");
                            fail = true;
                        }
                        break;
                }
            }

            if (!fail)
            {
                MainStore[0] = (byte)pos;
                if (pos > size) pos = size;
                SendData(0, pos);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
            }
        }

        /// <summary>
        /// Builds the INQUIRY response from the pre-built inquiry buffer into the command buffer and
        /// completes the command.
        /// </summary>
        /// <param name="lun">
        /// The logical unit number addressed by the command.
        /// </param>
        protected virtual void CommandInquiry(int lun)
        {
            Log($"command INQUIRY lun={lun} EVPD={MainStore[1] & 1} page={MainStore[2]} alloc=0x{MainStore[4]:X2}");

            int page = MainStore[2];
            int size = MainStore[4];

            switch (page)
            {
                case 0:
                    MainStore.Fill(0, 148, 0);
                    MainStore.Fill(8, 28, 0x20);

                    // Copy from pre-built inquiry buffer
                    int copyLen = _inquiryData.Length;
                    if (copyLen > 56) copyLen = 56;
                    for (int i = 0; i < copyLen; i++)
                        MainStore[i] = _inquiryData[i];

                    if (size > 56) size = 56;
                    SendData(0, size);
                    break;
            }

            if (HasMedia())
                CompleteWithStatus(SCSIStatus.Good);
            else
                CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        #endregion Protected methods

        #region Internal methods

        internal override void Clock()
        {
            base.Clock();
        }

        internal override int ClocksBetweenBytes()
        {
            return CalcTimeToTicks(_config.ByteTransferNs, TimeScale.NanoSecond);
        }

        internal override int ClocksBeforeAnswer()
        {
            SCSICommands cmd = (SCSICommands)MainStore[0];
            switch (cmd)
            {
                case SCSICommands.Read6:
                case SCSICommands.Write6:
                case SCSICommands.Read10:
                case SCSICommands.Write10:
                case SCSICommands.Seek6:
                    return CalcTimeToTicks(_config.SeekTimeMs, TimeScale.MilliSecond);
                default:
                    return 0;
            }
        }

        #endregion Internal methods

        #region Private methods

        private ByteStore? ReadBlock(int readLba)
        {
            long location = (long)readLba * _hdinfo.SectorBytes;

            if (BlockReadCallback != null)
            {
                try
                {
                    byte[] sector = BlockReadCallback(ControllerId, DeviceUnit, location, _hdinfo.SectorBytes);
                    if (sector != null)
                        return new ByteStore(sector);
                }
                catch
                {
                    LogRW($"HD READ ERROR!  LBA={readLba}");
                }
                return null;
            }

            LogRW($"HD READ ERROR!  LBA={readLba}");
            return null;
        }

        private bool WriteBlock(int writeLba, ByteStore sectorData)
        {
            long location = (long)writeLba * _hdinfo.SectorBytes;

            if (BlockWriteCallback != null)
            {
                try
                {
                    byte[] buf = sectorData.InternalArray.Length == sectorData.Length
                        ? sectorData.InternalArray
                        : sectorData.InternalArray[..sectorData.Length];
                    BlockWriteCallback(ControllerId, DeviceUnit, location, buf);
                    Log($"**** WRITE LBA={writeLba} ***");
                    return true;
                }
                catch
                {
                    Logger.Log($"WRITE ERROR!  LBA={writeLba}", Logger.LogLevel.Error);
                    return false;
                }
            }

            Logger.Log($"HD SEEK ERROR!  LBA={writeLba}", Logger.LogLevel.Error);
            return false;
        }

        private void CommandTestUnitReady()
        {
            Log("command TEST UNIT READY");
            if (HasMedia())
                CompleteWithStatus(SCSIStatus.Good);
            else
                CompleteWithStatus(SCSIStatus.CheckCondition);
        }

        private void CommandRequestSense(int lun)
        {
            byte allocLen = MainStore[4];
            Log($"command REQUEST SENSE lun={lun} alloc_len={allocLen} senseKey=0x{(SenseStore[2] & 0x0F):X}");

            // The sense is used up by REQUEST SENSE. The bytes are sent after this method returns,
            // so the sense must not simply be cleared here: that sent zeros, and the initiator could
            // not find out what was wrong. See SendSenseAndClear.
            SendSenseAndClear(Math.Min((byte)18, allocLen));
        }

        private void CommandRead6()
        {
            _lba = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;
            _blocks = MainStore[4];
            if (_blocks == 0) _blocks = 256;

            byte control = MainStore[5];
            Log($"command READ start=0x{_lba:X8} blocks=0x{_blocks:X4} control=0x{control:X2}");

            // Let ReadBlock handle range validation — it returns null if beyond image size.
            // Don't use CHS-based DiskSizeInBlocks which may not match the actual image.
            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                SendData(TargetStore.DiskData, _blocks * _hdinfo.SectorBytes);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                LogRW($"READ6 FAILED: ReadBlock returned null for lba=0x{_lba:X}");
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
            }
        }

        private void CommandWrite6()
        {
            _lba = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;
            _blocks = MainStore[4];
            if (_blocks == 0) _blocks = 256;

            Log($"command WRITE start=0x{_lba:X8} blocks=0x{_blocks:X4}");
            // Allocate write buffer BEFORE queuing DATA_OUT — without this,
            // TakeReceivedByte drops all incoming bytes when _sectorData is null.
            _sectorData = new ByteStore(_hdinfo.SectorBytes);
            _curLba = _lba;
            ReceiveData(2, _blocks * _hdinfo.SectorBytes);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandRead10()
        {
            _lba = MainStore.ReadInt32BigEndian(2);
            _blocks = MainStore.ReadUInt16BigEndian(7);

            Log($"command READ EXTENDED start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                SendData(TargetStore.DiskData, _blocks * _hdinfo.SectorBytes);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
            }
        }

        private void CommandWrite10()
        {
            _lba = MainStore.ReadInt32BigEndian(2);
            _blocks = MainStore.ReadUInt16BigEndian(7);

            Log($"command WRITE EXTENDED start=0x{_lba:X8} blocks=0x{_blocks:X4}");
            // Allocate write buffer BEFORE queuing DATA_OUT
            _sectorData = new ByteStore(_hdinfo.SectorBytes);
            _curLba = _lba;
            ReceiveData(2, _blocks * _hdinfo.SectorBytes);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandReadCapacity()
        {
            uint lastLba = EffectiveLastLba();
            Log($"command READ CAPACITY -> lastLBA={lastLba} blockSize={_hdinfo.SectorBytes}");
            MainStore.WriteUInt32BigEndian(0, lastLba);
            MainStore.WriteUInt32BigEndian(4, _hdinfo.SectorBytes);
            SendData(0, 8);
            CompleteWithStatus(SCSIStatus.Good);
        }

        /// <summary>
        /// Returns the address of the LAST logical block on the device (what SCSI READ CAPACITY reports =
        /// total blocks - 1).
        /// </summary>
        /// <returns>
        /// The last logical block address (0-based).
        /// </returns>
        /// <remarks>
        /// When the config has <c>CapacityFromImage</c> set, this is derived from the actual mounted image
        /// size (via <see cref="SCSIFullDevice.DeviceInfoCallback"/>) rather than the fixed CHS geometry —
        /// so the reported capacity matches the on-disk Driver Descriptor Record / partition map. Without
        /// this, a 20 MB Apple-partitioned image was reported as a ~2 GB disk (cylinders*heads*sectors),
        /// and the Macintosh ROM rejected the volume because the capacity disagreed with the DDR's block
        /// count.
        /// </remarks>
        private uint EffectiveLastLba()
        {
            if (_config.CapacityFromImage && DeviceInfoCallback != null && _hdinfo.SectorBytes > 0)
            {
                DeviceInfo? info = DeviceInfoCallback(ControllerId, DeviceUnit);
                if (info != null && info.Size >= _hdinfo.SectorBytes)
                {
                    long blocks = info.Size / _hdinfo.SectorBytes;
                    if (blocks > 0)
                        return (uint)(blocks - 1);
                }
            }
            return _hdinfo.DiskSizeInBlocks; // CHS fallback (already cylinders*heads*sectors - 1)
        }

        private void CommandModeSelect()
        {
            Log($"command MODE SELECT 6 length {MainStore[4]}");
            if (MainStore[4] != 0)
                ReceiveData(2, MainStore[4]);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandFormatUnit()
        {
            string scLog = "command FORMAT UNIT:";
            scLog += (MainStore[1] & 0x80) != 0 ? " FMT-PINFO" : "";
            scLog += (MainStore[1] & 0x40) != 0 ? " RTO_REQ" : "";
            scLog += (MainStore[1] & 0x20) != 0 ? " LONG-LIST" : "";
            scLog += (MainStore[1] & 0x10) != 0 ? " FMTDATA" : "";
            scLog += (MainStore[1] & 0x08) != 0 ? " CMPLIST" : "";
            Log(scLog);

            // Write zeros to all sectors
            ByteStore block = new ByteStore(_hdinfo.SectorBytes);
            for (int cyl = 0; cyl < _hdinfo.Cylinders; cyl++)
            {
                for (int head = 0; head < _hdinfo.Heads; head++)
                {
                    for (int sector = 0; sector < _hdinfo.SectorsPerTrack; sector++)
                    {
                        int formatLba = (cyl * _hdinfo.Heads + head) * _hdinfo.SectorsPerTrack + sector;
                        WriteBlock(formatLba, block);
                    }
                }
            }
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandSeek6()
        {
            _lba = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;
            Log($"command SEEK(6) LBA=0x{_lba:X6}");

            if (_lba > _hdinfo.DiskSizeInBlocks)
            {
                CompleteWithStatus(SCSIStatus.ConditionMet);
                SenseStore[0] = (byte)SenseKey.HardwareError;
            }
            else
            {
                CompleteWithStatus(SCSIStatus.Good);
            }
        }

        private void CommandSendDiagnostic()
        {
            Log("command SEND DIAGNOSTIC");
            int size = MainStore.ReadUInt16BigEndian(3);
            if ((MainStore[1] & 4) != 0)
            {
                CompleteWithStatus(SCSIStatus.Good);
                return;
            }
            int pos = 0;
            MainStore[pos++] = 0;
            MainStore[pos++] = 6;
            MainStore[pos++] = 0; // ROM is OK
            MainStore[pos++] = 0; // RAM is OK
            MainStore[pos++] = 0; // Data buffer is OK
            MainStore[pos++] = 0; // Interface is OK
            MainStore[pos++] = 0;
            MainStore[pos++] = 0;
            if (size > pos) size = pos;
            SendData(0, size);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandReceiveDiagnostic()
        {
            Log("command RECEIVE DIAGNOSTIC RESULTS");
            int size = MainStore.ReadUInt16BigEndian(3);
            int pos = 0;
            MainStore[pos++] = 0;
            MainStore[pos++] = 6;
            MainStore[pos++] = 0; // ROM is OK
            MainStore[pos++] = 0; // RAM is OK
            MainStore[pos++] = 0; // Data buffer is OK
            MainStore[pos++] = 0; // Interface is OK
            MainStore[pos++] = 0;
            if (size > pos) size = pos;
            SendData(0, size);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private int WriteModePage03(int pos)
        {
            MainStore[pos++] = 0x83; // PS, page id
            MainStore[pos++] = 0x16; // Page length
            MainStore.WriteUInt16BigEndian(pos, (ushort)(_hdinfo.Cylinders * _hdinfo.Heads)); // Track/zone
            pos += 2;
            MainStore[pos++] = 0x00; // Alt sect/zone
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Alt track/zone
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Alt track/volume
            MainStore[pos++] = 0x00;
            MainStore.WriteUInt16BigEndian(pos, _hdinfo.SectorsPerTrack); // Sectors/track
            pos += 2;
            MainStore.WriteUInt16BigEndian(pos, _hdinfo.SectorBytes); // Bytes/sector
            pos += 2;
            MainStore[pos++] = 0x00; // Interleave
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Track skew
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Cylinder skew
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Sectoring type
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            return pos;
        }

        private int WriteModePage04(int pos)
        {
            MainStore[pos++] = 0x84; // PS, page id
            MainStore[pos++] = 0x16; // Page length
            MainStore.WriteUInt24BigEndian(pos, _hdinfo.Cylinders);
            pos += 3;
            MainStore[pos++] = _hdinfo.Heads;
            MainStore[pos++] = 0x00; // Starting cylinder - write precomp
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Starting cylinder - reduced write current
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Drive step rate
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // Landing zone cylinder
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00; // RPL
            MainStore[pos++] = 0x00; // Rotational offset
            MainStore[pos++] = 0x00; // Reserved
            MainStore.WriteUInt16BigEndian(pos, _config.RotationRateRPM); // Medium rotation rate
            pos += 2;
            MainStore[pos++] = 0x00;
            MainStore[pos++] = 0x00;
            return pos;
        }

        private int WriteModePage30(int pos)
        {
            MainStore[pos++] = 0xb0; // PS, page id
            MainStore[pos++] = 0x16; // Page length
            byte[] apple = { (byte)'A', (byte)'P', (byte)'P', (byte)'L', (byte)'E',
                             (byte)' ', (byte)'C', (byte)'O', (byte)'M', (byte)'P',
                             (byte)'U', (byte)'T', (byte)'E', (byte)'R', (byte)',',
                             (byte)' ', (byte)'I', (byte)'N', (byte)'C', (byte)' ',
                             (byte)' ', (byte)' ' };
            for (int i = 0; i < apple.Length; i++)
                MainStore[pos++] = apple[i];
            return pos;
        }

        #endregion Private methods

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * IDisposable / Dispose / ClearIODevice paths from the legacy
        //   class were dropped at port time. Storage now flows through
        //   ISCSIStorageBackend (Buses.SCSI) which the host machine owns;
        //   the device does not own any unmanaged resource and does not
        //   need a finaliser.
        // * The legacy io_device fallback path (#pragma warning disable
        //   CS0618 around io_device.Seek/ReadBlock/WriteBlock) was dropped
        //   in lock-step with Buses.SCSI Phase 1 commit 3 — there is no
        //   IODevice surface left on SCSIFullDevice to fall back to. Only
        //   the StorageBackend branch is kept.
        // * Constructor parameter name changed from `scsi_id` to `scsiId`
        //   to follow the C# naming convention now that the field on
        //   SCSIDevice itself is the lower-case original. The public
        //   surface (Config / GetConfigKeys / SetConfigValue) is byte-for
        //   -byte identical to the Emulated.HW class.
    }
}
