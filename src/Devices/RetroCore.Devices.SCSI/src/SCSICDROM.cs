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

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// SCSI CD-ROM device — read-only, 2048-byte sectors, device type 0x05. Supports READ TOC, READ_6/10,
    /// READ_CAPACITY, MODE_SENSE, PREVENT_ALLOW_MEDIUM_REMOVAL, and START_STOP_UNIT.
    /// </summary>
    /// <remarks>
    /// Rejects all WRITE commands with DATA_PROTECT sense key.
    /// </remarks>
    public class SCSICDROM : SCSIFullDevice, ISCSIConfigurable
    {
        #region Fields

        private readonly SCSIDeviceConfig _config;
        private ByteStore? _sectorData;
        private ByteStore _inquiryData;
        private int _lba;
        private int _curLba;
        private int _blocks;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Constructs a SCSI CD-ROM target, forcing the read-only CD-ROM device type and 2048-byte sectors.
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
        public SCSICDROM(SCSIBus bus, byte scsiId, int clockSpeed, SCSIDeviceConfig config)
            : base(bus, scsiId, clockSpeed)
        {
            _config = config;
            _config.DeviceType = SCSIDeviceType.CDROM;
            _config.Removable = true;
            if (_config.SectorBytes == 0) _config.SectorBytes = 2048;

            _inquiryData = _config.BuildInquiryData();
            _sectorData = new ByteStore(_config.SectorBytes);
            _curLba = -1;

            DeviceName = $"SCSI-CDROM [{scsiId}]";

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
            StoreSense(false, SenseKey.UnitAttention, 0x29, 0x00);
        }

        /// <summary>
        /// Starts the device. The CD-ROM requires no additional startup work.
        /// </summary>
        public override void DeviceStart()
        {
        }

        /// <summary>
        /// Returns the next byte to send to the initiator from the named buffer, fetching CD sectors on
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
            if (!HasMedia())
                return 0x00;

            byte data;
            if (id != TargetStore.DiskData)
            {
                data = base.GetByteToSend(id, pos);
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

            LogMasked(LogMask.Data, $"scsi_get_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2}");
            return data;
        }

        /// <summary>
        /// Stores a received byte. Command and message bytes are kept as on any target; write data is
        /// rejected, because the CD-ROM is read-only.
        /// </summary>
        /// <remarks>
        /// The command descriptor block and the message bytes arrive through this same method (into the
        /// main buffer), so only the data buffer may be refused here. Refusing every byte left the command
        /// buffer holding a stale opcode 00, and every command then ran as TEST UNIT READY: INQUIRY and
        /// MODE SENSE went straight to status with no data, and the SPARCstation LX PROM gave up on "boot
        /// cdrom".
        /// </remarks>
        /// <param name="id">
        /// The destination buffer the byte targets.
        /// </param>
        /// <param name="pos">
        /// The byte position within the transfer.
        /// </param>
        /// <param name="data">
        /// The received byte.
        /// </param>
        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            if (id == TargetStore.DiskData)
            {
                // CD-ROM is read-only — reject write data
                Log("WRITE rejected — CD-ROM is read-only");
                return;
            }
            base.TakeReceivedByte(id, pos, data);
        }

        /// <summary>
        /// Decodes and executes the current SCSI command from the command buffer, rejecting all write commands.
        /// </summary>
        public override void ExecuteCommand()
        {
            SCSICommands cmd = (SCSICommands)MainStore[0];

            LogMasked(LogMask.Command,
                $"COMMAND[{ScsiLogNames.Of(cmd)}] : 0x{MainStore[0]:X2}, 0x{MainStore[1]:X2}, 0x{MainStore[2]:X2}, 0x{MainStore[3]:X2}, 0x{MainStore[4]:X2}, 0x{MainStore[5]:X2}");

            switch (cmd)
            {
                case SCSICommands.TestUnitReady:
                    Log("command TEST UNIT READY");
                    CompleteWithStatus(HasMedia() ? SCSIStatus.Good : SCSIStatus.CheckCondition);
                    break;

                case SCSICommands.Inquiry:
                    CommandInquiry();
                    break;

                case SCSICommands.RequestSense:
                    CommandRequestSense();
                    break;

                case SCSICommands.Read6:
                    CommandRead6();
                    break;

                case SCSICommands.Read10:
                    CommandRead10();
                    break;

                case SCSICommands.ReadCapacity:
                    CommandReadCapacity();
                    break;

                case SCSICommands.ModeSense6:
                    CommandModeSense();
                    break;

                case SCSICommands.ReadToc:
                    CommandReadTOC();
                    break;

                case SCSICommands.StartStopUnit:
                    Log($"command {((MainStore[4] & 0x1) != 0 ? "START" : "STOP")} UNIT (eject={((MainStore[4] & 0x2) != 0)})");
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.PreventAllowMediumRemoval:
                    Log($"command PREVENT/ALLOW MEDIUM REMOVAL prevent={((MainStore[4] & 0x1) != 0)}");
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.ReadSubChannel:
                    CommandReadSubChannel();
                    break;

                // Reject all write commands
                case SCSICommands.Write6:
                case SCSICommands.Write10:
                case SCSICommands.FormatUnit:
                    Log($"command {ScsiLogNames.Of(cmd)} rejected — CD-ROM is read-only");
                    ReportWriteProtected();
                    break;

                default:
                    LogMasked(LogMask.Unsupported, $"command {ScsiLogNames.Of(cmd)} [0x{MainStore[0]:X2}] ***UNKNOWN***");
                    base.ExecuteCommand();
                    break;
            }
        }

        #endregion Public methods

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
                case SCSICommands.Read10:
                    return CalcTimeToTicks(_config.SeekTimeMs, TimeScale.MilliSecond);
                default:
                    return 0;
            }
        }

        #endregion Internal methods

        #region Private methods

        private ByteStore? ReadBlock(int readLba)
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
                        return new ByteStore(sector);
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
            int size = MainStore[4];
            Log($"command INQUIRY alloc=0x{size:X2}");

            MainStore.Fill(0, 148, 0);
            MainStore.Fill(8, 28, 0x20);

            int copyLen = _inquiryData.Length;
            if (copyLen > 56) copyLen = 56;
            for (int i = 0; i < copyLen; i++)
                MainStore[i] = _inquiryData[i];

            if (size > 56) size = 56;
            SendData(0, size);
            CompleteWithStatus(HasMedia() ? SCSIStatus.Good : SCSIStatus.CheckCondition);
        }

        private void CommandRequestSense()
        {
            byte allocLen = MainStore[4];
            Log($"command REQUEST SENSE alloc_len={allocLen}");

            // The sense is used up by REQUEST SENSE (SCSI-2 8.2.14). The bytes are sent after this
            // method returns, so the buffer must not be cleared here: that sent 18 zeros, and the
            // computer never learned why a command had failed. The status is GOOD with or without a
            // disc: CHECK CONDITION would mean that the sense data itself could not be given.
            SendSenseAndClear(Math.Min((byte)18, allocLen));
        }

        private void CommandRead6()
        {
            _lba = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;
            _blocks = MainStore[4];
            if (_blocks == 0) _blocks = 256;

            Log($"command READ(6) start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                SendData(TargetStore.DiskData, _blocks * _config.SectorBytes);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
            }
        }

        private void CommandRead10()
        {
            _lba = MainStore.ReadInt32BigEndian(2);
            _blocks = MainStore.ReadUInt16BigEndian(7);

            Log($"command READ(10) start=0x{_lba:X8} blocks=0x{_blocks:X4}");

            _sectorData = ReadBlock(_lba);
            if (_sectorData != null)
            {
                SendData(TargetStore.DiskData, _blocks * _config.SectorBytes);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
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
                MainStore.WriteUInt32BigEndian(0, (uint)(info.Size / _config.SectorBytes - 1));
            }
            else
            {
                uint totalBlocks = _config.DiskSizeInBlocks;
                MainStore.WriteUInt32BigEndian(0, totalBlocks > 0 ? totalBlocks - 1 : 0);
            }
            MainStore.WriteUInt32BigEndian(4, _config.SectorBytes);
            SendData(0, 8);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandModeSense()
        {
            int page = MainStore[2] & 0x3f;
            int size = MainStore[4];
            Log($"command MODE SENSE 6 page=0x{page:X2} alloc=0x{size:X2}");

            int pos = 1;
            MainStore[pos++] = 0x00; // medium type
            MainStore[pos++] = 0x80; // write-protected

            // Block descriptor (8 bytes) — TME CD-ROM includes this
            MainStore[pos++] = 0x08; // block descriptor length
            MainStore[pos++] = _config.DensityCode; // density code (0x01 = user data 2048B)
            MainStore.WriteUInt24BigEndian(pos, 0); // number of blocks (0 = all remaining)
            pos += 3;
            MainStore[pos++] = 0x00; // reserved
            MainStore.WriteUInt24BigEndian(pos, _config.SectorBytes); // block length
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
                        MainStore[pos++] = 0x01;
                        MainStore[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) MainStore[pos++] = 0x00;
                        break;

                    case 0x0D: // CD-ROM parameters page
                        MainStore[pos++] = 0x0D;
                        MainStore[pos++] = 0x06;
                        MainStore[pos++] = 0x00; // reserved
                        MainStore[pos++] = 0x01; // inactivity timer multiplier
                        MainStore[pos++] = 0x00; // S units per M unit (MSB)
                        MainStore[pos++] = 0x3C; // S units per M unit (LSB) = 60
                        MainStore[pos++] = 0x00; // F units per S unit (MSB)
                        MainStore[pos++] = 0x4B; // F units per S unit (LSB) = 75
                        break;

                    case 0x0E: // CD-ROM audio control page
                        MainStore[pos++] = 0x0E;
                        MainStore[pos++] = 0x0E;
                        MainStore[pos++] = 0x04; // immed bit, SOTC bit
                        MainStore[pos++] = 0x00; // reserved
                        for (int i = 0; i < 12; i++) MainStore[pos++] = 0x00;
                        break;

                    case 0x2A: // CD-ROM capabilities page
                        MainStore[pos++] = 0x2A;
                        MainStore[pos++] = 0x12; // page length (18)
                        MainStore[pos++] = 0x01; // read CD-R
                        MainStore[pos++] = 0x00; // no write capability
                        MainStore[pos++] = 0x29; // audio play, mode 2 form 1, mode 2 form 2
                        MainStore[pos++] = 0x00; // no multi-session
                        MainStore[pos++] = 0x03; // lock, eject
                        MainStore[pos++] = 0x00; // reserved
                                                   // Max read speed (176 KB/s = 1x)
                        MainStore.WriteUInt16BigEndian(pos, 176);
                        pos += 2;
                        MainStore[pos++] = 0x00; // number of volume levels (MSB)
                        MainStore[pos++] = 0xFF; // number of volume levels (LSB)
                        MainStore.WriteUInt16BigEndian(pos, 256); // buffer size (KB)
                        pos += 2;
                        // Current read speed
                        MainStore.WriteUInt16BigEndian(pos, 176);
                        pos += 2;
                        MainStore[pos++] = 0x00; // reserved
                        MainStore[pos++] = 0x00; // reserved
                        MainStore[pos++] = 0x00; // reserved
                        MainStore[pos++] = 0x00; // reserved
                        break;

                    case 0x30:
                        if (_config.AppleModePage30)
                        {
                            MainStore[pos++] = 0xb0;
                            MainStore[pos++] = 0x16;
                            byte[] apple = { (byte)'A', (byte)'P', (byte)'P', (byte)'L', (byte)'E',
                                             (byte)' ', (byte)'C', (byte)'O', (byte)'M', (byte)'P',
                                             (byte)'U', (byte)'T', (byte)'E', (byte)'R', (byte)',',
                                             (byte)' ', (byte)'I', (byte)'N', (byte)'C', (byte)' ',
                                             (byte)' ', (byte)' ' };
                            for (int i = 0; i < apple.Length; i++)
                                MainStore[pos++] = apple[i];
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
                MainStore[0] = (byte)(pos - 1);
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

        private void CommandReadTOC()
        {
            int allocLen = MainStore.ReadUInt16BigEndian(7);
            byte format = (byte)(MainStore[2] & 0x0F);  // Format field (bits 3-0 of byte 2)
            byte startTrack = MainStore[6];

            Log($"command READ TOC format={format} startTrack={startTrack} alloc={allocLen}");

            switch (format)
            {
                case 0: // TOC: track descriptors
                {
                    int pos = 0;

                    // TOC data length (will be filled at end)
                    pos += 2;

                    // First/last track
                    MainStore[pos++] = 0x01; // first track
                    MainStore[pos++] = 0x01; // last track

                    // Track 1 descriptor (data track)
                    MainStore[pos++] = 0x00; // reserved
                    MainStore[pos++] = 0x14; // ADR=1, Control=4 (data track)
                    MainStore[pos++] = 0x01; // track number
                    MainStore[pos++] = 0x00; // reserved
                    MainStore.WriteUInt32BigEndian(pos, 0); // track start LBA
                    pos += 4;

                    // Lead-out track (0xAA)
                    uint leadOutLba = GetLeadOutLba();
                    MainStore[pos++] = 0x00; // reserved
                    MainStore[pos++] = 0x14; // ADR=1, Control=4
                    MainStore[pos++] = 0xAA; // lead-out
                    MainStore[pos++] = 0x00; // reserved
                    MainStore.WriteUInt32BigEndian(pos, leadOutLba);
                    pos += 4;

                    // Fill TOC data length
                    MainStore.WriteUInt16BigEndian(0, (ushort)(pos - 2));

                    if (pos > allocLen) pos = allocLen;
                    SendData(0, pos);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;
                }

                case 1: // Session info
                {
                    int pos = 0;
                    MainStore.WriteUInt16BigEndian(pos, 10); // TOC data length
                    pos += 2;
                    MainStore[pos++] = 0x01; // first session
                    MainStore[pos++] = 0x01; // last session

                    // Session descriptor
                    MainStore[pos++] = 0x00;
                    MainStore[pos++] = 0x14;
                    MainStore[pos++] = 0x01; // first track in last session
                    MainStore[pos++] = 0x00;
                    MainStore.WriteUInt32BigEndian(pos, 0);
                    pos += 4;

                    if (pos > allocLen) pos = allocLen;
                    SendData(0, pos);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;
                }

                default:
                    Log($"READ TOC format {format} not supported");
                    CompleteWithStatus(SCSIStatus.CheckCondition);
                    StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
                    break;
            }
        }

        private void CommandReadSubChannel()
        {
            Log("command READ SUB-CHANNEL (stub)");

            // Minimal response: no audio status, no sub-channel data
            int pos = 0;
            MainStore[pos++] = 0x00; // reserved
            MainStore[pos++] = 0x00; // audio status: no status
            MainStore[pos++] = 0x00; // sub-channel data length (MSB)
            MainStore[pos++] = 0x00; // sub-channel data length (LSB)

            SendData(0, pos);
            CompleteWithStatus(SCSIStatus.Good);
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
