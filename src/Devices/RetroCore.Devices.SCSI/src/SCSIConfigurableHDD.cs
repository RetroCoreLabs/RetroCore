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
using Buffer = RetroCore.Buses.SCSI.Buffer;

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
        private Buffer? _sectorData;
        private Buffer _inquiryData;
        private readonly ScsiBlockCheck _blockCheck; // VERIFY and REASSIGN BLOCKS
        private int _lba;
        private int _curLba;
        private int _blocks;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Constructs a configuration-driven SCSI hard disk, deriving geometry and identity from <paramref name="config"/>.
        /// </summary>
        /// <param name="bus">The SCSI bus this device attaches to.</param>
        /// <param name="scsiId">The SCSI target id for this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        /// <param name="config">The device configuration carrying geometry and identity.</param>
        public SCSIConfigurableHDD(SCSIBus bus, byte scsiId, int clockspeed, SCSIDeviceConfig config)
            : base(bus, scsiId, clockspeed)
        {
            _config = config;
            _hdinfo = new HdInfo();
            _config.PopulateHdInfo(_hdinfo);
            _inquiryData = _config.BuildInquiryData();

            device_name = $"SCSI-{_config.DeviceType} [{scsiId}]";
            _sectorData = new Buffer(_hdinfo.sectorbytes);
            _curLba = -1;
            _blockCheck = new ScsiBlockCheck(this, ReadBlock, EffectiveLastLba);

            SetLogFilter(LogMask.LOG_COMMAND);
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
            sense_without_information(SCSI_SK.SK_UNIT_ATTENTION, SCSIAdditionalSenseCodes.SKC_POWER_ON_RESET_OR_BUS_DEVICE_RESET_OCCURRED);
        }

        /// <summary>
        /// Starts the device. No additional startup work is required.
        /// </summary>
        public override void DeviceStart()
        {
            // No additional startup needed
        }

        /// <summary>
        /// Returns the next byte to send to the initiator from the named buffer, fetching disk sectors on demand for data transfers.
        /// </summary>
        /// <param name="id">The source buffer to read from.</param>
        /// <param name="pos">The byte position within the current transfer.</param>
        /// <returns>The byte at <paramref name="pos"/>, or <c>0x00</c> when no media is present.</returns>
        public override byte scsi_get_data(SBUF id, int pos)
        {
            // The sense data does not come from the pack: without one it says that there is none.
            if (id == SBUF.SBUF_SENSE_REPLY)
                return base.scsi_get_data(id, pos);

            if (!HasMedia())
                return 0x00;

            byte data;
            if (id != SBUF.SBUF_DATA)
            {
                data = base.scsi_get_data(id, pos);
            }
            else
            {
                int clba = _lba + pos / _hdinfo.sectorbytes;
                if (clba != _curLba)
                {
                    _curLba = clba;
                    _sectorData = ReadBlock(_curLba);
                }

                if (_sectorData == null)
                    data = 0x00;
                else
                    data = _sectorData[pos % _hdinfo.sectorbytes];
            }

            LogMasked(LogMask.LOG_DATA, $"scsi_get_data, id: {id} pos:{pos} data:0x{data:X2} {data2char(data)}");
            return data;
        }

        /// <summary>
        /// Stores a received byte into the named buffer, flushing a full disk sector to the backend when the sector boundary is reached.
        /// </summary>
        /// <param name="id">The destination buffer for the byte.</param>
        /// <param name="pos">The byte position within the current transfer.</param>
        /// <param name="data">The received byte to store.</param>
        public override void scsi_put_data(SBUF id, int pos, byte data)
        {
            LogMasked(LogMask.LOG_DATA, $"scsi_put_data, id: {id} pos:{pos} data:0x{data:X2} {data2char(data)}");

            // Non-data writes (CDB, sense, message buffers) go to base class always.
            // The _sectorData null check must only apply to SBUF_DATA writes.
            if (id != SBUF.SBUF_DATA)
            {
                base.scsi_put_data(id, pos, data);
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

            int offset = pos % _hdinfo.sectorbytes;
            _sectorData[offset] = data;
            _curLba = _lba + pos / _hdinfo.sectorbytes;
            if (offset == _hdinfo.sectorbytes - 1)
            {
                if (!WriteBlock(_curLba, _sectorData))
                    Log($"HD WRITE ERROR lba={_curLba} !");
            }
        }

        /// <summary>
        /// Decodes and executes the current SCSI command from the command buffer, enforcing LUN restrictions.
        /// </summary>
        public override void scsi_command()
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];
            int lun = get_lun(scsi_cmdbuf[1] >> 5);
            _blockCheck.NewCommand();

            // LUN check: only INQUIRY, REQUEST_SENSE, and TEST_UNIT_READY allowed for LUN > 0
            if (!_config.SupportLun && lun != 0)
            {
                if (cmd != SCSICommands.SC_INQUIRY &&
                    cmd != SCSICommands.SC_REQUEST_SENSE &&
                    cmd != SCSICommands.SC_TEST_UNIT_READY)
                {
                    report_bad_lun(cmd, (byte)lun);
                    return;
                }
            }

            if (cmd != SCSICommands.SC_READ_6)
            {
                LogMasked(LogMask.LOG_COMMAND,
                    $"COMMAND[{cmd}] : 0x{scsi_cmdbuf[0]:X2}, 0x{scsi_cmdbuf[1]:X2}, 0x{scsi_cmdbuf[2]:X2}, 0x{scsi_cmdbuf[3]:X2}, 0x{scsi_cmdbuf[4]:X2}, 0x{scsi_cmdbuf[5]:X2}");
            }

            switch (cmd)
            {
                case SCSICommands.SC_TEST_UNIT_READY:
                    CommandTestUnitReady();
                    break;

                case SCSICommands.SC_REQUEST_SENSE:
                    CommandRequestSense(lun);
                    break;

                case SCSICommands.SC_INQUIRY:
                    CommandInquiry(lun);
                    break;

                case SCSICommands.SC_READ_6:
                    CommandRead6();
                    break;

                case SCSICommands.SC_WRITE_6:
                    CommandWrite6();
                    break;

                case SCSICommands.SC_READ_10:
                    CommandRead10();
                    break;

                case SCSICommands.SC_WRITE_10:
                    CommandWrite10();
                    break;

                case SCSICommands.SC_READ_CAPACITY:
                    CommandReadCapacity();
                    break;

                case SCSICommands.SC_MODE_SENSE_6:
                    CommandModeSense(lun);
                    break;

                case SCSICommands.SC_MODE_SELECT_6:
                    CommandModeSelect();
                    break;

                case SCSICommands.SC_FORMAT_UNIT:
                    CommandFormatUnit();
                    break;

                case SCSICommands.SC_VERIFY_10:
                    _blockCheck.StartVerify(_hdinfo.sectorbytes);
                    break;

                case SCSICommands.SC_REASSIGN_BLOCKS:
                    _blockCheck.StartReassign();
                    break;

                case SCSICommands.SC_START_STOP_UNIT:
                    Log($"command {((scsi_cmdbuf[4] & 0x1) != 0 ? "START" : "STOP")} UNIT");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_SEND_DIAGNOSTIC:
                    CommandSendDiagnostic();
                    break;

                case SCSICommands.SC_RECEIVE_DIAGNOSTIC_RESULTS:
                    CommandReceiveDiagnostic();
                    break;

                case SCSICommands.SC_RESERVE_6:
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_RELEASE_6:
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_SEEK_6:
                    CommandSeek6();
                    break;

                case SCSICommands.SC_PREVENT_ALLOW_MEDIUM_REMOVAL:
                    Log("command PREVENT/ALLOW MEDIUM REMOVAL");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                default:
                    LogMasked(LogMask.LOG_UNSUPPORTED, $"command {cmd} [0x{scsi_cmdbuf[0]:X2}] ***UNKNOWN***");
                    base.scsi_command();
                    break;
            }
        }

        #endregion Public methods

        #region Protected methods

        /// <summary>
        /// Builds the MODE SENSE response for the requested page(s) into the command buffer and completes the command.
        /// </summary>
        /// <param name="lun">The logical unit number addressed by the command.</param>
        protected virtual void CommandModeSense(int lun)
        {
            Log($"command MODE SENSE 6 lun={lun} page=0x{(scsi_cmdbuf[2] & 0x3f):X2} alloc=0x{scsi_cmdbuf[4]:X2}");

            if (lun != 0)
            {
                bad_lun();
                return;
            }

            int page = scsi_cmdbuf[2] & 0x3f;
            int size = scsi_cmdbuf[4];
            int pos = 1;
            scsi_cmdbuf[pos++] = 0x00; // medium type
            scsi_cmdbuf[pos++] = 0x00; // WP, cache

            uint dsize = _hdinfo.DiskSizeInBlocks;

            // Block descriptor
            scsi_cmdbuf[pos++] = 0x08; // Block descriptor length
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, dsize);
            pos += 3;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, _hdinfo.sectorbytes);
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x00: // Unit attention parameters page
                        scsi_cmdbuf[pos++] = 0x80;
                        scsi_cmdbuf[pos++] = 0x02;
                        scsi_cmdbuf[pos++] = 0x00;
                        scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x01: // Read-write error recovery page
                        scsi_cmdbuf[pos++] = 0x01;
                        scsi_cmdbuf[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x02: // Disconnect-reconnect page
                        scsi_cmdbuf[pos++] = 0x02;
                        scsi_cmdbuf[pos++] = 0x0e;
                        for (int i = 0; i < 14; i++) scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x03: // Format parameters page
                        pos = WriteModePage03(pos);
                        break;

                    case 0x04: // Rigid drive geometry page
                        pos = WriteModePage04(pos);
                        break;

                    case 0x08: // Caching page
                        scsi_cmdbuf[pos++] = 0x08;
                        scsi_cmdbuf[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) scsi_cmdbuf[pos++] = 0x00;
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
                scsi_cmdbuf[0] = (byte)pos;
                if (pos > size) pos = size;
                scsi_data_in(0, pos);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        /// <summary>
        /// Builds the INQUIRY response from the pre-built inquiry buffer into the command buffer and completes the command.
        /// </summary>
        /// <param name="lun">The logical unit number addressed by the command.</param>
        protected virtual void CommandInquiry(int lun)
        {
            Log($"command INQUIRY lun={lun} EVPD={scsi_cmdbuf[1] & 1} page={scsi_cmdbuf[2]} alloc=0x{scsi_cmdbuf[4]:X2}");

            int page = scsi_cmdbuf[2];
            int size = scsi_cmdbuf[4];

            switch (page)
            {
                case 0:
                    scsi_cmdbuf.fill(0, 148, 0);
                    scsi_cmdbuf.fill(8, 28, 0x20);

                    // Copy from pre-built inquiry buffer
                    int copyLen = _inquiryData.Length;
                    if (copyLen > 56) copyLen = 56;
                    for (int i = 0; i < copyLen; i++)
                        scsi_cmdbuf[i] = _inquiryData[i];

                    if (size > 56) size = 56;
                    scsi_data_in(0, size);
                    break;
            }

            if (HasMedia())
                scsi_status_complete(SCSIStatus.SS_GOOD);
            else
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
        }

        #endregion Protected methods

        #region Internal methods

        internal override void Clock()
        {
            base.Clock();
        }

        internal override int scsi_data_byte_period()
        {
            return CalcTimeToTicks(_config.ByteTransferNs, TimeScale.NanoSecond);
        }

        internal override int scsi_data_command_delay()
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];
            switch (cmd)
            {
                case SCSICommands.SC_READ_6:
                case SCSICommands.SC_WRITE_6:
                case SCSICommands.SC_READ_10:
                case SCSICommands.SC_WRITE_10:
                case SCSICommands.SC_SEEK_6:
                    return CalcTimeToTicks(_config.SeekTimeMs, TimeScale.MilliSecond);
                default:
                    return 0;
            }
        }

        #endregion Internal methods

        #region Private methods

        private Buffer? ReadBlock(int readLba)
        {
            long location = (long)readLba * _hdinfo.sectorbytes;

            if (BlockReadCallback != null)
            {
                try
                {
                    byte[] sector = BlockReadCallback(ControllerId, DeviceUnit, location, _hdinfo.sectorbytes);
                    if (sector != null)
                        return new Buffer(sector);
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

        private bool WriteBlock(int writeLba, Buffer sectorData)
        {
            long location = (long)writeLba * _hdinfo.sectorbytes;

            if (BlockWriteCallback != null)
            {
                try
                {
                    byte[] buf = sectorData.internalBuf.Length == sectorData.Length
                        ? sectorData.internalBuf
                        : sectorData.internalBuf[..sectorData.Length];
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
                scsi_status_complete(SCSIStatus.SS_GOOD);
            else
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
        }

        private void CommandRequestSense(int lun)
        {
            byte allocLen = scsi_cmdbuf[4];
            Log($"command REQUEST SENSE lun={lun} alloc_len={allocLen} senseKey=0x{(scsi_sense_buffer[2] & 0x0F):X}");

            // The sense is used up by REQUEST SENSE. The bytes are sent after this method returns,
            // so the sense must not simply be cleared here: that sent zeros, and the initiator could
            // not find out what was wrong. See send_sense_and_clear.
            send_sense_and_clear(Math.Min((byte)18, allocLen));
        }

        private void CommandRead6()
        {
            _lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;
            _blocks = scsi_cmdbuf[4];
            if (_blocks == 0) _blocks = 256;

            byte control = scsi_cmdbuf[5];
            Log($"command READ start=0x{_lba:X8} blocks=0x{_blocks:X4} control=0x{control:X2}");

            // Let ReadBlock handle range validation — it returns null if beyond image size.
            // Don't use CHS-based DiskSizeInBlocks which may not match the actual image.
            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                scsi_data_in(SBUF.SBUF_DATA, _blocks * _hdinfo.sectorbytes);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                LogRW($"READ6 FAILED: ReadBlock returned null for lba=0x{_lba:X}");
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        private void CommandWrite6()
        {
            _lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;
            _blocks = scsi_cmdbuf[4];
            if (_blocks == 0) _blocks = 256;

            Log($"command WRITE start=0x{_lba:X8} blocks=0x{_blocks:X4}");
            // Allocate write buffer BEFORE queuing DATA_OUT — without this,
            // scsi_put_data drops all incoming bytes when _sectorData is null.
            _sectorData = new Buffer(_hdinfo.sectorbytes);
            _curLba = _lba;
            scsi_data_out(2, _blocks * _hdinfo.sectorbytes);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandRead10()
        {
            _lba = scsi_cmdbuf.get_u32be(2);
            _blocks = scsi_cmdbuf.get_u16be(7);

            Log($"command READ EXTENDED start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                scsi_data_in(SBUF.SBUF_DATA, _blocks * _hdinfo.sectorbytes);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        private void CommandWrite10()
        {
            _lba = scsi_cmdbuf.get_u32be(2);
            _blocks = scsi_cmdbuf.get_u16be(7);

            Log($"command WRITE EXTENDED start=0x{_lba:X8} blocks=0x{_blocks:X4}");
            // Allocate write buffer BEFORE queuing DATA_OUT
            _sectorData = new Buffer(_hdinfo.sectorbytes);
            _curLba = _lba;
            scsi_data_out(2, _blocks * _hdinfo.sectorbytes);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandReadCapacity()
        {
            uint lastLba = EffectiveLastLba();
            Log($"command READ CAPACITY -> lastLBA={lastLba} blockSize={_hdinfo.sectorbytes}");
            scsi_cmdbuf.put_u32be(0, lastLba);
            scsi_cmdbuf.put_u32be(4, _hdinfo.sectorbytes);
            scsi_data_in(0, 8);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        /// <summary>
        /// Returns the address of the LAST logical block on the device (what SCSI READ CAPACITY
        /// reports = total blocks - 1). When the config has <c>CapacityFromImage</c> set, this is
        /// derived from the actual mounted image size (via <see cref="SCSIFullDevice.DeviceInfoCallback"/>)
        /// rather than the fixed CHS geometry — so the reported capacity matches the on-disk
        /// Driver Descriptor Record / partition map. Without this, a 20 MB Apple-partitioned image
        /// was reported as a ~2 GB disk (cylinders*heads*sectors), and the Macintosh ROM rejected
        /// the volume because the capacity disagreed with the DDR's block count.
        /// </summary>
        /// <returns>The last logical block address (0-based).</returns>
        private uint EffectiveLastLba()
        {
            if (_config.CapacityFromImage && DeviceInfoCallback != null && _hdinfo.sectorbytes > 0)
            {
                DeviceInfo? info = DeviceInfoCallback(ControllerId, DeviceUnit);
                if (info != null && info.Size >= _hdinfo.sectorbytes)
                {
                    long blocks = info.Size / _hdinfo.sectorbytes;
                    if (blocks > 0)
                        return (uint)(blocks - 1);
                }
            }
            return _hdinfo.DiskSizeInBlocks; // CHS fallback (already cylinders*heads*sectors - 1)
        }

        private void CommandModeSelect()
        {
            Log($"command MODE SELECT 6 length {scsi_cmdbuf[4]}");
            if (scsi_cmdbuf[4] != 0)
                scsi_data_out(2, scsi_cmdbuf[4]);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandFormatUnit()
        {
            string scLog = "command FORMAT UNIT:";
            scLog += (scsi_cmdbuf[1] & 0x80) != 0 ? " FMT-PINFO" : "";
            scLog += (scsi_cmdbuf[1] & 0x40) != 0 ? " RTO_REQ" : "";
            scLog += (scsi_cmdbuf[1] & 0x20) != 0 ? " LONG-LIST" : "";
            scLog += (scsi_cmdbuf[1] & 0x10) != 0 ? " FMTDATA" : "";
            scLog += (scsi_cmdbuf[1] & 0x08) != 0 ? " CMPLIST" : "";
            Log(scLog);

            // Write zeros to all sectors
            Buffer block = new Buffer(_hdinfo.sectorbytes);
            for (int cyl = 0; cyl < _hdinfo.cylinders; cyl++)
            {
                for (int head = 0; head < _hdinfo.heads; head++)
                {
                    for (int sector = 0; sector < _hdinfo.sectors; sector++)
                    {
                        int formatLba = (cyl * _hdinfo.heads + head) * _hdinfo.sectors + sector;
                        WriteBlock(formatLba, block);
                    }
                }
            }
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandSeek6()
        {
            _lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;
            Log($"command SEEK(6) LBA=0x{_lba:X6}");

            if (_lba > _hdinfo.DiskSizeInBlocks)
            {
                scsi_status_complete(SCSIStatus.SS_CONDITION_MET);
                scsi_sense_buffer[0] = (byte)SCSI_SK.SK_HARDWARE_ERROR;
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
        }

        private void CommandSendDiagnostic()
        {
            Log("command SEND DIAGNOSTIC");
            int size = scsi_cmdbuf.get_u16be(3);
            if ((scsi_cmdbuf[1] & 4) != 0)
            {
                scsi_status_complete(SCSIStatus.SS_GOOD);
                return;
            }
            int pos = 0;
            scsi_cmdbuf[pos++] = 0;
            scsi_cmdbuf[pos++] = 6;
            scsi_cmdbuf[pos++] = 0; // ROM is OK
            scsi_cmdbuf[pos++] = 0; // RAM is OK
            scsi_cmdbuf[pos++] = 0; // Data buffer is OK
            scsi_cmdbuf[pos++] = 0; // Interface is OK
            scsi_cmdbuf[pos++] = 0;
            scsi_cmdbuf[pos++] = 0;
            if (size > pos) size = pos;
            scsi_data_in(0, size);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandReceiveDiagnostic()
        {
            Log("command RECEIVE DIAGNOSTIC RESULTS");
            int size = scsi_cmdbuf.get_u16be(3);
            int pos = 0;
            scsi_cmdbuf[pos++] = 0;
            scsi_cmdbuf[pos++] = 6;
            scsi_cmdbuf[pos++] = 0; // ROM is OK
            scsi_cmdbuf[pos++] = 0; // RAM is OK
            scsi_cmdbuf[pos++] = 0; // Data buffer is OK
            scsi_cmdbuf[pos++] = 0; // Interface is OK
            scsi_cmdbuf[pos++] = 0;
            if (size > pos) size = pos;
            scsi_data_in(0, size);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private int WriteModePage03(int pos)
        {
            scsi_cmdbuf[pos++] = 0x83; // PS, page id
            scsi_cmdbuf[pos++] = 0x16; // Page length
            scsi_cmdbuf.put_u16be(pos, (ushort)(_hdinfo.cylinders * _hdinfo.heads)); // Track/zone
            pos += 2;
            scsi_cmdbuf[pos++] = 0x00; // Alt sect/zone
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Alt track/zone
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Alt track/volume
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u16be(pos, _hdinfo.sectors); // Sectors/track
            pos += 2;
            scsi_cmdbuf.put_u16be(pos, _hdinfo.sectorbytes); // Bytes/sector
            pos += 2;
            scsi_cmdbuf[pos++] = 0x00; // Interleave
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Track skew
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Cylinder skew
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Sectoring type
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            return pos;
        }

        private int WriteModePage04(int pos)
        {
            scsi_cmdbuf[pos++] = 0x84; // PS, page id
            scsi_cmdbuf[pos++] = 0x16; // Page length
            scsi_cmdbuf.put_u24be(pos, _hdinfo.cylinders);
            pos += 3;
            scsi_cmdbuf[pos++] = _hdinfo.heads;
            scsi_cmdbuf[pos++] = 0x00; // Starting cylinder - write precomp
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Starting cylinder - reduced write current
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Drive step rate
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // Landing zone cylinder
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00; // RPL
            scsi_cmdbuf[pos++] = 0x00; // Rotational offset
            scsi_cmdbuf[pos++] = 0x00; // Reserved
            scsi_cmdbuf.put_u16be(pos, _config.RotationRateRPM); // Medium rotation rate
            pos += 2;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf[pos++] = 0x00;
            return pos;
        }

        private int WriteModePage30(int pos)
        {
            scsi_cmdbuf[pos++] = 0xb0; // PS, page id
            scsi_cmdbuf[pos++] = 0x16; // Page length
            byte[] apple = { (byte)'A', (byte)'P', (byte)'P', (byte)'L', (byte)'E',
                             (byte)' ', (byte)'C', (byte)'O', (byte)'M', (byte)'P',
                             (byte)'U', (byte)'T', (byte)'E', (byte)'R', (byte)',',
                             (byte)' ', (byte)'I', (byte)'N', (byte)'C', (byte)' ',
                             (byte)' ', (byte)' ' };
            for (int i = 0; i < apple.Length; i++)
                scsi_cmdbuf[pos++] = apple[i];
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
