//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/cd.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using RetroCore.Abstractions.Storage;
using RetroCore.Buses.SCSI;

using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// SCSI CD-ROM device — read-only, 2048-byte sectors, device type 0x05.
    /// Supports READ TOC, READ_6/10, READ_CAPACITY, MODE_SENSE,
    /// PREVENT_ALLOW_MEDIUM_REMOVAL, and START_STOP_UNIT.
    /// Rejects all WRITE commands with DATA_PROTECT sense key.
    /// </summary>
    public class SCSICDROM : SCSIFullDevice, ISCSIConfigurable
    {
        #region Fields

        private readonly SCSIDeviceConfig _config;
        private Buffer? _sectorData;
        private Buffer _inquiryData;
        private int _lba;
        private int _curLba;
        private int _blocks;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Constructs a SCSI CD-ROM target, forcing the read-only CD-ROM device type and 2048-byte sectors.
        /// </summary>
        /// <param name="bus">The SCSI bus this device attaches to.</param>
        /// <param name="scsiId">The SCSI target id for this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        /// <param name="config">The device configuration carrying geometry and identity.</param>
        public SCSICDROM(SCSIBus bus, byte scsiId, int clockspeed, SCSIDeviceConfig config)
            : base(bus, scsiId, clockspeed)
        {
            _config = config;
            _config.DeviceType = SCSIDeviceType.CDROM;
            _config.Removable = true;
            if (_config.SectorBytes == 0) _config.SectorBytes = 2048;

            _inquiryData = _config.BuildInquiryData();
            _sectorData = new Buffer(_config.SectorBytes);
            _curLba = -1;

            device_name = $"SCSI-CDROM [{scsiId}]";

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
                _inquiryData = _config.BuildInquiryData();
            return result;
        }

        /// <summary>
        /// Resets the device and raises a UNIT ATTENTION sense condition as required after power-on or bus reset.
        /// </summary>
        public override void DeviceReset()
        {
            base.DeviceReset();
            _curLba = -1;
            sense(false, SCSI_SK.SK_UNIT_ATTENTION, 0x29, 0x00);
        }

        /// <summary>
        /// Starts the device. The CD-ROM requires no additional startup work.
        /// </summary>
        public override void DeviceStart()
        {
        }

        /// <summary>
        /// Returns the next byte to send to the initiator from the named buffer, fetching CD sectors on demand for data transfers.
        /// </summary>
        /// <param name="id">The source buffer to read from.</param>
        /// <param name="pos">The byte position within the current transfer.</param>
        /// <returns>The byte at <paramref name="pos"/>, or <c>0x00</c> when no media is present.</returns>
        public override byte scsi_get_data(SBUF id, int pos)
        {
            if (!HasMedia())
                return 0x00;

            byte data;
            if (id != SBUF.SBUF_DATA)
            {
                data = base.scsi_get_data(id, pos);
            }
            else
            {
                int clba = _lba + pos / _config.SectorBytes;
                if (clba != _curLba)
                {
                    _curLba = clba;
                    _sectorData = ReadBlock(_curLba);
                }

                if (_sectorData == null)
                    data = 0x00;
                else
                    data = _sectorData[pos % _config.SectorBytes];
            }

            LogMasked(LogMask.LOG_DATA, $"scsi_get_data, id: {id} pos:{pos} data:0x{data:X2}");
            return data;
        }

        /// <summary>
        /// Stores a received byte. Command and message bytes are kept as on any target; write
        /// data is rejected, because the CD-ROM is read-only.
        /// </summary>
        /// <remarks>
        /// The command descriptor block and the message bytes arrive through this same method
        /// (into the main buffer), so only the data buffer may be refused here. Refusing every
        /// byte left the command buffer holding a stale opcode 00, and every command then ran as
        /// TEST UNIT READY: INQUIRY and MODE SENSE went straight to status with no data, and the
        /// SPARCstation LX PROM gave up on "boot cdrom".
        /// </remarks>
        /// <param name="id">The destination buffer the byte targets.</param>
        /// <param name="pos">The byte position within the transfer.</param>
        /// <param name="data">The received byte.</param>
        public override void scsi_put_data(SBUF id, int pos, byte data)
        {
            if (id == SBUF.SBUF_DATA)
            {
                // CD-ROM is read-only — reject write data
                Log("WRITE rejected — CD-ROM is read-only");
                return;
            }
            base.scsi_put_data(id, pos, data);
        }

        /// <summary>
        /// Decodes and executes the current SCSI command from the command buffer, rejecting all write commands.
        /// </summary>
        public override void scsi_command()
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];

            LogMasked(LogMask.LOG_COMMAND,
                $"COMMAND[{cmd}] : 0x{scsi_cmdbuf[0]:X2}, 0x{scsi_cmdbuf[1]:X2}, 0x{scsi_cmdbuf[2]:X2}, 0x{scsi_cmdbuf[3]:X2}, 0x{scsi_cmdbuf[4]:X2}, 0x{scsi_cmdbuf[5]:X2}");

            switch (cmd)
            {
                case SCSICommands.SC_TEST_UNIT_READY:
                    Log("command TEST UNIT READY");
                    scsi_status_complete(HasMedia() ? SCSIStatus.SS_GOOD : SCSIStatus.SS_CHECK_CONDITION);
                    break;

                case SCSICommands.SC_INQUIRY:
                    CommandInquiry();
                    break;

                case SCSICommands.SC_REQUEST_SENSE:
                    CommandRequestSense();
                    break;

                case SCSICommands.SC_READ_6:
                    CommandRead6();
                    break;

                case SCSICommands.SC_READ_10:
                    CommandRead10();
                    break;

                case SCSICommands.SC_READ_CAPACITY:
                    CommandReadCapacity();
                    break;

                case SCSICommands.SC_MODE_SENSE_6:
                    CommandModeSense();
                    break;

                case SCSICommands.SC_READ_TOC_PMA_ATIP:
                    CommandReadTOC();
                    break;

                case SCSICommands.SC_START_STOP_UNIT:
                    Log($"command {((scsi_cmdbuf[4] & 0x1) != 0 ? "START" : "STOP")} UNIT (eject={((scsi_cmdbuf[4] & 0x2) != 0)})");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_PREVENT_ALLOW_MEDIUM_REMOVAL:
                    Log($"command PREVENT/ALLOW MEDIUM REMOVAL prevent={((scsi_cmdbuf[4] & 0x1) != 0)}");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_READ_SUB_CHANNEL:
                    CommandReadSubChannel();
                    break;

                // Reject all write commands
                case SCSICommands.SC_WRITE_6:
                case SCSICommands.SC_WRITE_10:
                case SCSICommands.SC_FORMAT_UNIT:
                    Log($"command {cmd} rejected — CD-ROM is read-only");
                    report_read_only();
                    break;

                default:
                    LogMasked(LogMask.LOG_UNSUPPORTED, $"command {cmd} [0x{scsi_cmdbuf[0]:X2}] ***UNKNOWN***");
                    base.scsi_command();
                    break;
            }
        }

        #endregion Public methods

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
                case SCSICommands.SC_READ_10:
                    return CalcTimeToTicks(_config.SeekTimeMs, TimeScale.MilliSecond);
                default:
                    return 0;
            }
        }

        #endregion Internal methods

        #region Private methods

        private Buffer? ReadBlock(int readLba)
        {
            long location = (long)readLba * _config.SectorBytes;

            // Storage path: route through the host-supplied backend.
            // The legacy io_device fallback was dropped at port time
            // in lock-step with Buses.SCSI Phase 1.
            if (BlockReadCallback != null)
            {
                try
                {
                    byte[] sector = BlockReadCallback(ControllerId, DeviceUnit, location, _config.SectorBytes);
                    if (sector != null)
                        return new Buffer(sector);
                }
                catch
                {
                    LogRW($"CDROM READ ERROR!  LBA={readLba}");
                }
                return null;
            }

            LogRW($"CDROM READ ERROR!  LBA={readLba}");
            return null;
        }

        private void CommandInquiry()
        {
            int size = scsi_cmdbuf[4];
            Log($"command INQUIRY alloc=0x{size:X2}");

            scsi_cmdbuf.fill(0, 148, 0);
            scsi_cmdbuf.fill(8, 28, 0x20);

            int copyLen = _inquiryData.Length;
            if (copyLen > 56) copyLen = 56;
            for (int i = 0; i < copyLen; i++)
                scsi_cmdbuf[i] = _inquiryData[i];

            if (size > 56) size = 56;
            scsi_data_in(0, size);
            scsi_status_complete(HasMedia() ? SCSIStatus.SS_GOOD : SCSIStatus.SS_CHECK_CONDITION);
        }

        private void CommandRequestSense()
        {
            byte allocLen = scsi_cmdbuf[4];
            Log($"command REQUEST SENSE alloc_len={allocLen}");

            // The sense is used up by REQUEST SENSE (SCSI-2 8.2.14). The bytes are sent after this
            // method returns, so the buffer must not be cleared here: that sent 18 zeros, and the
            // computer never learned why a command had failed. The status is GOOD with or without a
            // disc: CHECK CONDITION would mean that the sense data itself could not be given.
            send_sense_and_clear(Math.Min((byte)18, allocLen));
        }

        private void CommandRead6()
        {
            _lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;
            _blocks = scsi_cmdbuf[4];
            if (_blocks == 0) _blocks = 256;

            Log($"command READ(6) start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                scsi_data_in(SBUF.SBUF_DATA, _blocks * _config.SectorBytes);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        private void CommandRead10()
        {
            _lba = scsi_cmdbuf.get_u32be(2);
            _blocks = scsi_cmdbuf.get_u16be(7);

            Log($"command READ(10) start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                scsi_data_in(SBUF.SBUF_DATA, _blocks * _config.SectorBytes);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        private void CommandReadCapacity()
        {
            Log("command READ CAPACITY");

            // With CapacityFromImage the size of the mounted image decides, as for the disk
            // device. A CD has no cylinder/head/sector geometry, so without this the reported
            // capacity is one block and the host refuses to read the rest of the disc.
            DeviceInfo? info = _config.CapacityFromImage && DeviceInfoCallback != null && _config.SectorBytes > 0
                ? DeviceInfoCallback(ControllerId, DeviceUnit)
                : null;
            if (info != null && info.Size >= _config.SectorBytes)
            {
                scsi_cmdbuf.put_u32be(0, (uint)(info.Size / _config.SectorBytes - 1));
            }
            else
            {
                uint totalBlocks = _config.DiskSizeInBlocks;
                scsi_cmdbuf.put_u32be(0, totalBlocks > 0 ? totalBlocks - 1 : 0);
            }
            scsi_cmdbuf.put_u32be(4, _config.SectorBytes);
            scsi_data_in(0, 8);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandModeSense()
        {
            int page = scsi_cmdbuf[2] & 0x3f;
            int size = scsi_cmdbuf[4];
            Log($"command MODE SENSE 6 page=0x{page:X2} alloc=0x{size:X2}");

            int pos = 1;
            scsi_cmdbuf[pos++] = 0x00; // medium type
            scsi_cmdbuf[pos++] = 0x80; // write-protected

            // Block descriptor (8 bytes) — TME CD-ROM includes this
            scsi_cmdbuf[pos++] = 0x08; // block descriptor length
            scsi_cmdbuf[pos++] = _config.DensityCode; // density code (0x01 = user data 2048B)
            scsi_cmdbuf.put_u24be(pos, 0); // number of blocks (0 = all remaining)
            pos += 3;
            scsi_cmdbuf[pos++] = 0x00; // reserved
            scsi_cmdbuf.put_u24be(pos, _config.SectorBytes); // block length
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x00:
                        // Page 00h is the vendor-specific page, which needs no page format
                        // (SCSI-2, 8.3.3). This drive has no vendor parameters, so the reply is
                        // the header and the block descriptor alone. The SPARCstation LX PROM
                        // asks for exactly that (MODE SENSE page 0, 12 bytes) to learn the
                        // block length before it reads the boot block.
                        break;

                    case 0x01: // Read-write error recovery
                        scsi_cmdbuf[pos++] = 0x01;
                        scsi_cmdbuf[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x0D: // CD-ROM parameters page
                        scsi_cmdbuf[pos++] = 0x0D;
                        scsi_cmdbuf[pos++] = 0x06;
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        scsi_cmdbuf[pos++] = 0x01; // inactivity timer multiplier
                        scsi_cmdbuf[pos++] = 0x00; // S units per M unit (MSB)
                        scsi_cmdbuf[pos++] = 0x3C; // S units per M unit (LSB) = 60
                        scsi_cmdbuf[pos++] = 0x00; // F units per S unit (MSB)
                        scsi_cmdbuf[pos++] = 0x4B; // F units per S unit (LSB) = 75
                        break;

                    case 0x0E: // CD-ROM audio control page
                        scsi_cmdbuf[pos++] = 0x0E;
                        scsi_cmdbuf[pos++] = 0x0E;
                        scsi_cmdbuf[pos++] = 0x04; // immed bit, SOTC bit
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        for (int i = 0; i < 12; i++) scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x2A: // CD-ROM capabilities page
                        scsi_cmdbuf[pos++] = 0x2A;
                        scsi_cmdbuf[pos++] = 0x12; // page length (18)
                        scsi_cmdbuf[pos++] = 0x01; // read CD-R
                        scsi_cmdbuf[pos++] = 0x00; // no write capability
                        scsi_cmdbuf[pos++] = 0x29; // audio play, mode 2 form 1, mode 2 form 2
                        scsi_cmdbuf[pos++] = 0x00; // no multi-session
                        scsi_cmdbuf[pos++] = 0x03; // lock, eject
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                                                   // Max read speed (176 KB/s = 1x)
                        scsi_cmdbuf.put_u16be(pos, 176);
                        pos += 2;
                        scsi_cmdbuf[pos++] = 0x00; // number of volume levels (MSB)
                        scsi_cmdbuf[pos++] = 0xFF; // number of volume levels (LSB)
                        scsi_cmdbuf.put_u16be(pos, 256); // buffer size (KB)
                        pos += 2;
                        // Current read speed
                        scsi_cmdbuf.put_u16be(pos, 176);
                        pos += 2;
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        scsi_cmdbuf[pos++] = 0x00; // reserved
                        break;

                    case 0x30:
                        if (_config.AppleModePage30)
                        {
                            scsi_cmdbuf[pos++] = 0xb0;
                            scsi_cmdbuf[pos++] = 0x16;
                            byte[] apple = { (byte)'A', (byte)'P', (byte)'P', (byte)'L', (byte)'E',
                                             (byte)' ', (byte)'C', (byte)'O', (byte)'M', (byte)'P',
                                             (byte)'U', (byte)'T', (byte)'E', (byte)'R', (byte)',',
                                             (byte)' ', (byte)'I', (byte)'N', (byte)'C', (byte)' ',
                                             (byte)' ', (byte)' ' };
                            for (int i = 0; i < apple.Length; i++)
                                scsi_cmdbuf[pos++] = apple[i];
                        }
                        else if (page != 0x3f)
                        {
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
                // MODE DATA LENGTH counts the bytes after itself (SCSI-2, 8.3.3).
                scsi_cmdbuf[0] = (byte)(pos - 1);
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

        private void CommandReadTOC()
        {
            int allocLen = scsi_cmdbuf.get_u16be(7);
            byte format = (byte)(scsi_cmdbuf[2] & 0x0F);  // Format field (bits 3-0 of byte 2)
            byte startTrack = scsi_cmdbuf[6];

            Log($"command READ TOC format={format} startTrack={startTrack} alloc={allocLen}");

            switch (format)
            {
                case 0: // TOC: track descriptors
                {
                    int pos = 0;

                    // TOC data length (will be filled at end)
                    pos += 2;

                    // First/last track
                    scsi_cmdbuf[pos++] = 0x01; // first track
                    scsi_cmdbuf[pos++] = 0x01; // last track

                    // Track 1 descriptor (data track)
                    scsi_cmdbuf[pos++] = 0x00; // reserved
                    scsi_cmdbuf[pos++] = 0x14; // ADR=1, Control=4 (data track)
                    scsi_cmdbuf[pos++] = 0x01; // track number
                    scsi_cmdbuf[pos++] = 0x00; // reserved
                    scsi_cmdbuf.put_u32be(pos, 0); // track start LBA
                    pos += 4;

                    // Lead-out track (0xAA)
                    uint leadOutLba = GetLeadOutLba();
                    scsi_cmdbuf[pos++] = 0x00; // reserved
                    scsi_cmdbuf[pos++] = 0x14; // ADR=1, Control=4
                    scsi_cmdbuf[pos++] = 0xAA; // lead-out
                    scsi_cmdbuf[pos++] = 0x00; // reserved
                    scsi_cmdbuf.put_u32be(pos, leadOutLba);
                    pos += 4;

                    // Fill TOC data length
                    scsi_cmdbuf.put_u16be(0, (ushort)(pos - 2));

                    if (pos > allocLen) pos = allocLen;
                    scsi_data_in(0, pos);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;
                }

                case 1: // Session info
                {
                    int pos = 0;
                    scsi_cmdbuf.put_u16be(pos, 10); // TOC data length
                    pos += 2;
                    scsi_cmdbuf[pos++] = 0x01; // first session
                    scsi_cmdbuf[pos++] = 0x01; // last session

                    // Session descriptor
                    scsi_cmdbuf[pos++] = 0x00;
                    scsi_cmdbuf[pos++] = 0x14;
                    scsi_cmdbuf[pos++] = 0x01; // first track in last session
                    scsi_cmdbuf[pos++] = 0x00;
                    scsi_cmdbuf.put_u32be(pos, 0);
                    pos += 4;

                    if (pos > allocLen) pos = allocLen;
                    scsi_data_in(0, pos);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;
                }

                default:
                    Log($"READ TOC format {format} not supported");
                    scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                    sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
                    break;
            }
        }

        private void CommandReadSubChannel()
        {
            Log("command READ SUB-CHANNEL (stub)");

            // Minimal response: no audio status, no sub-channel data
            int pos = 0;
            scsi_cmdbuf[pos++] = 0x00; // reserved
            scsi_cmdbuf[pos++] = 0x00; // audio status: no status
            scsi_cmdbuf[pos++] = 0x00; // sub-channel data length (MSB)
            scsi_cmdbuf[pos++] = 0x00; // sub-channel data length (LSB)

            scsi_data_in(0, pos);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private uint GetLeadOutLba()
        {
            // Use config geometry if set
            if (_config.DiskSizeInBlocks > 0)
                return _config.DiskSizeInBlocks;

            // Default: 650 MB CD
            return 650 * 1024 * 1024 / 2048;
        }

        #endregion Private methods

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * IDisposable / Dispose / ClearIODevice paths dropped at port
        //   time — Storage now flows through ISCSIStorageBackend which
        //   the host machine owns; the CD-ROM owns no unmanaged
        //   resource. Matches SCSIConfigurableHDD precedent.
        // * The legacy io_device fallback (BlockReadCallback +
        //   IODevice.Seek/ReadBlock under CS0618) was dropped — only
        //   the StorageBackend branch remains.
        // * Constructor param name `scsi_id` → `scsiId` per C# style;
        //   public Config / GetConfigKeys / SetConfigValue surface is
        //   byte-for-byte identical with the legacy class.
    }
}
