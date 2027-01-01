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
using RetroCore.Buses.SCSI;
using RetroCore.Common;

using Buffer = RetroCore.Buses.SCSI.Buffer;

namespace RetroCore.Devices.SCSI
{
    // for sample implementation check https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/s1410.cpp
    // https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp

    // See also - https://github.com/ZuluSCSI/ZuluSCSI-firmware/blob/main/src/ZuluSCSI_disk.cpp
    // https://github.com/ZuluSCSI/ZuluSCSI-firmware/blob/main/lib/SCSI2SD/src/firmware/scsi.c

    /// <summary>
    /// Legacy hardcoded SCSI hard disk implementation. Superseded by
    /// <see cref="SCSIConfigurableHDD"/> which is data-driven through
    /// <see cref="SCSIDeviceConfig"/>. Kept verbatim for the small
    /// number of legacy host machines (Sun-2, ND-100 Micropolis variant)
    /// that still rely on the hardcoded subclass dispatch.
    /// </summary>
    [Obsolete("Use SCSIConfigurableHDD with SCSIDeviceConfig instead")]
    public class SCSIHDD : SCSIFullDevice
    {
        internal Buffer? m_sectorData = new Buffer(1024);
        internal int lba, cur_lba, blocks;

        /// <summary>
        /// This must be set by the specific SCSI Disk implementation
        /// </summary>
        internal HdInfo? m_hdinfo = null;
        internal Buffer? m_inquiry_data = null;

        // VERIFY and REASSIGN BLOCKS.
        private readonly ScsiBlockCheck _blockCheck;

        /// <summary>
        /// Creates a SCSI hard disk target attached to the given bus.
        /// </summary>
        /// <param name="bus">The SCSI bus this target is attached to.</param>
        /// <param name="scsi_id">The SCSI target id of this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        public SCSIHDD(SCSIBus bus, byte scsi_id, int clockspeed) : base(bus, scsi_id, clockspeed)
        {
            base.device_name = $"SCSI-HDD [{scsi_id}]";
            _blockCheck = new ScsiBlockCheck(this, readBlock, LastBlock);
        }

        internal override void Clock()
        {
            // Do tick tock stuff
            base.Clock();
        }


        /// <summary>
        /// Resets the hard disk target to its power-on state.
        /// </summary>
        public override void DeviceReset()
        {
            base.DeviceReset();

            if (!HasMedia() || m_hdinfo == null)
            {
                //TODO: find a better solition ..scsi_id = -1;

            }
            else
            {

                //scsi_id = m_hdinfo.

            }
            cur_lba = -1;
        }


        /// <summary>
        /// Get a byte of data from the "pos"ition in the read buffer
        /// </summary>
        /// <param name="id"></param>
        /// <param name="pos"></param>
        /// <returns></returns>
        public override byte scsi_get_data(SBUF id, int pos)
        {
            // The sense data does not come from the pack: without one it says that there is none.
            if (id == SBUF.SBUF_SENSE_REPLY)
                return base.scsi_get_data(id, pos);

            if (!HasMedia() || m_hdinfo == null)
                return 0x00;

            byte data = 0;
            if (id != SBUF.SBUF_DATA)
            {
                // Read some disk internal buffers.. ??
                data = base.scsi_get_data(id, pos);
            }
            else
            {
                int clba = lba + pos / m_hdinfo.sectorbytes;
                if (clba != cur_lba)
                {
                    cur_lba = clba;
                    m_sectorData = readBlock(cur_lba);
                }

                if (m_sectorData == null)
                    data = 0x00;
                else
                    data = m_sectorData[pos % m_hdinfo.sectorbytes];
            }

            LogMasked(LogMask.LOG_DATA, $"nscsi_hd: scsi_get_data, id: {id} pos:{pos} data:0x{data:X2} {data2char(data)}");
            return data;
        }

        // The last block's number: DiskSizeInBlocks is already one less than the count.
        private uint LastBlock() => m_hdinfo!.DiskSizeInBlocks;

        Buffer? readBlock(int read_lba)
        {
            long location = (long)read_lba * m_hdinfo!.sectorbytes;

            // Storage path: route through the host-supplied backend.
            // The legacy io_device fallback was dropped at port time —
            // Buses.SCSI no longer exposes that surface.
            if (BlockReadCallback != null)
            {
                try
                {
                    byte[] sector = BlockReadCallback(ControllerId, DeviceUnit, location, m_hdinfo.sectorbytes);
                    if (sector != null)
                        return new Buffer(sector);
                }
                catch
                {
                    LogRW($"HD READ ERROR!  LBA={read_lba} ");
                }
                return null;
            }

            LogRW($"HD READ ERROR!  LBA={read_lba} ");
            return null;
        }




        /// <summary>
        /// Stores a byte received from the initiator into the named buffer at the given position.
        /// </summary>
        /// <param name="id">The target buffer the byte belongs to.</param>
        /// <param name="pos">The byte position within the transfer.</param>
        /// <param name="data">The byte value to store.</param>
        public override void scsi_put_data(SBUF id, int pos, byte data)
        {
            LogMasked(LogMask.LOG_DATA, $"nscsi_hd: scsi_put_data, id: {id} pos:{pos} data:0x{data:X2} {data2char(data)}");

            // Command and message bytes first: they need no sector buffer. A read that failed leaves
            // that buffer null, and the drive must still take the next command (a REQUEST SENSE).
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

            if ((m_hdinfo == null) || (m_sectorData == null))
            {
                LogRW("Horror! scsi_put_data: null pointers!");
                return;
            }

            int offset = pos % m_hdinfo.sectorbytes;
            m_sectorData[offset] = data;
            cur_lba = lba + pos / m_hdinfo.sectorbytes;
            if (offset == m_hdinfo.sectorbytes - 1)
            {
                if (!writeBlock(cur_lba, m_sectorData))
                    Log($"HD WRITE ERROR lba={cur_lba} !");
            }

        }

        private bool writeBlock(int write_lba, Buffer sectorData)
        {
            long location = (long)write_lba * m_hdinfo!.sectorbytes;

            // Storage path: route through the host-supplied backend.
            // The legacy io_device fallback was dropped at port time.
            if (BlockWriteCallback != null)
            {
                try
                {
                    byte[] buf = sectorData.internalBuf.Length == sectorData.Length
                        ? sectorData.internalBuf
                        : sectorData.internalBuf[..sectorData.Length];
                    BlockWriteCallback(ControllerId, DeviceUnit, location, buf);
                    Log($"**** WRITE LBA={write_lba} ***");
                    return true;
                }
                catch
                {
                    Logger.Log($"WRITE ERROR!  LBA={write_lba}", Logger.LogLevel.Error);
                    return false;
                }
            }

            Logger.Log($"HD SEEK ERROR!  LBA={write_lba}", Logger.LogLevel.Error);
            return false;
        }

        /// <summary>
        /// Decodes and executes the SCSI command currently held in the command buffer.
        /// </summary>
        public override void scsi_command()
        {


            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];
            _blockCheck.NewCommand();

            if (cmd != SCSICommands.SC_READ_6)
            {
                LogMasked(LogMask.LOG_COMMAND, $"COMMAND[{cmd}] : 0x{scsi_cmdbuf[0]:X2}, 0x{scsi_cmdbuf[1]:X2}, 0x{scsi_cmdbuf[2]:X2}, 0x{scsi_cmdbuf[3]:X2}, 0x{scsi_cmdbuf[4]:X2}, 0x{scsi_cmdbuf[5]:X2}");
            }

            switch (cmd)
            {
                case SCSICommands.SC_TEST_UNIT_READY:
                    CommandTestUnitReady();
                    break;

                case SCSICommands.SC_READ_6:
                    lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;

                    blocks = scsi_cmdbuf[4];  // TRANSFER LENGTH (the number of logical blocks to be read from the device)
                    if (blocks == 0)
                        blocks = 256;

                    byte control = scsi_cmdbuf[5];
                    Log($"command READ start=0x{lba:X8} blocks=0x{blocks:X4} control=0x{control:X2}");

                    if (lba > m_hdinfo?.DiskSizeInBlocks)
                    {
                        m_sectorData = null;
                    }
                    else
                    {
                        m_sectorData = readBlock(lba);
                    }

                    if (m_sectorData != null)
                    {
                        scsi_data_in(SBUF.SBUF_DATA, blocks * m_hdinfo!.sectorbytes);
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                    }
                    else
                    {
                        scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                        sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
                    }
                    break;
                case SCSICommands.SC_WRITE_6:
                    lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;
                    blocks = scsi_cmdbuf[4];
                    if (blocks == 0)
                        blocks = 256;

                    Log($"command WRITE start=0x{lba:X8} blocks=0x{blocks:X4}");

                    // A read that failed left no buffer; the data would be thrown away.
                    m_sectorData ??= new Buffer(m_hdinfo!.sectorbytes);
                    scsi_data_out(2, blocks * m_hdinfo!.sectorbytes);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;


                case SCSICommands.SC_INQUIRY:
                    CommandInquiry();
                    break;

                case SCSICommands.SC_REQUEST_SENSE:
                    CommandRequestSense();
                    break;

                case SCSICommands.SC_MODE_SENSE_6:
                    CommandModeSense();
                    break;
                case SCSICommands.SC_START_STOP_UNIT:
                    Log($"command {((scsi_cmdbuf[4] & 0x1) != 0 ? "START" : "STOP")} UNIT");
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_RECEIVE_DIAGNOSTIC_RESULTS:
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
                    if (size > pos)
                        size = pos;
                    scsi_data_in(0, size);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;
                }

                case SCSICommands.SC_SEND_DIAGNOSTIC:
                {
                    Log("command SEND DIAGNOSTIC");
                    int size = scsi_cmdbuf.get_u16be(3);
                    if ((scsi_cmdbuf[1] & 4) != 0)
                    {
                        // Self-test
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                        break;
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
                    if (size > pos)
                        size = pos;
                    scsi_data_in(0, size);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;
                }

                case SCSICommands.SC_READ_CAPACITY:
                    CommandReadCapacity();
                    break;
                case SCSICommands.SC_READ_10:
                    lba = scsi_cmdbuf.get_u32be(2);
                    blocks = scsi_cmdbuf.get_u16be(7);

                    Log($"command READ EXTENDED start=0x{lba:X8} blocks=0x{blocks:X4}");

                    m_sectorData = readBlock(lba);
                    if (m_sectorData != null)
                    {
                        scsi_data_in(SBUF.SBUF_DATA, blocks * m_hdinfo!.sectorbytes);
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                    }
                    else
                    {
                        scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                        sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
                    }
                    break;

                case SCSICommands.SC_WRITE_10:
                    lba = scsi_cmdbuf.get_u32be(2);
                    blocks = scsi_cmdbuf.get_u16be(7);

                    Log($"command WRITE EXTENDED start=0x{lba:X8} blocks=0x{blocks:X4}");

                    m_sectorData ??= new Buffer(m_hdinfo!.sectorbytes); // see WRITE (6)
                    scsi_data_out(2, blocks * m_hdinfo!.sectorbytes);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_FORMAT_UNIT:
                    string scLog = "command FORMAT UNIT:";
                    scLog += (scsi_cmdbuf[1] & 0x80) != 0 ? " FMT-PINFO" : "";
                    scLog += (scsi_cmdbuf[1] & 0x40) != 0 ? " RTO_REQ" : "";
                    scLog += (scsi_cmdbuf[1] & 0x20) != 0 ? " LONG-LIST" : "";
                    scLog += (scsi_cmdbuf[1] & 0x10) != 0 ? " FMTDATA" : "";
                    scLog += (scsi_cmdbuf[1] & 0x08) != 0 ? " CMPLIST" : "";
                    Log(scLog);

                    if (m_hdinfo != null)
                    {
                        Buffer block = new Buffer(m_hdinfo.sectorbytes);

                        for (int cyl = 0; cyl < m_hdinfo.cylinders; cyl++)
                        {
                            for (int head = 0; head < m_hdinfo.heads; head++)
                            {
                                for (int sector = 0; sector < m_hdinfo.sectors; sector++)
                                {
                                    writeBlock(cyl * head * sector, block);
                                }
                            }
                        }
                    }
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_MODE_SELECT_6:
                    Log($"command MODE SELECT 6 length {scsi_cmdbuf[4]}");

                    // accept mode select parameter data
                    if (scsi_cmdbuf[4] != 0)
                        scsi_data_out(2, scsi_cmdbuf[4]);

                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_VERIFY_10:
                    _blockCheck.StartVerify(m_hdinfo!.sectorbytes);
                    break;

                case SCSICommands.SC_REASSIGN_BLOCKS:
                    _blockCheck.StartReassign();
                    break;

                default:
                    // Parent may handle this
                    LogMasked(LogMask.LOG_UNSUPPORTED, $"command {cmd} [0x{scsi_cmdbuf[0]}] ***UNKNOWN***");
                    base.scsi_command();
                    break;
            }

        }

        private void CommandReadCapacity()
        {
            Log("command READ CAPACITY");

            /*
             * Command parameters
             *
              Byte 0: Operation Code (0x25 for READ CAPACITY (10)).
              Byte 1: Obsolete bits in SCSI-2, and in SCSI-3 and later, it's reserved (usually set to 0).
              Bytes 2-5: Logical Block Address (LBA) of the first block the host is interested in; for READ CAPACITY (10), this is typically set to 0 to request information about the maximum LBA.
              Bytes 6-7: Reserved (set to 0).
              Byte 8: Partial Medium Indicator (PMI). Set to 0 to request the capacity of the entire medium; set to 1 to request the capacity from the specified LBA to the end of the medium. Typically set to 0.
              Byte 9: Control byte, used for various control purposes, generally set to 0.
             */

            /*
            Response Data
            The device's response to a READ CAPACITY (10) command contains the following information in an 8-byte structure:

            Bytes 0 - 3: The Logical Block Address(LBA) of the last block on the device, in a big-endian format.This number is one less than the total number of blocks because block addresses start at zero.
            Bytes 4 - 7: The block length, specifying the size of each logical block in bytes, also in a big-endian format.Common block sizes include 512, 1024, 2048 bytes, etc.
            */



            scsi_cmdbuf.put_u32be(0, (uint)m_hdinfo!.DiskSizeInBlocks);
            scsi_cmdbuf.put_u32be(4, m_hdinfo.sectorbytes);

            scsi_data_in(0, 8);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        private void CommandTestUnitReady()
        {
            Log("command TEST UNIT READY");

            // Return GOOD if device has media/is ready, CHECK_CONDITION if not
            // This matches INQUIRY behavior: Device 0 (no media) returns 0x01, Device 1 (media) returns 0x00
            if (HasMedia())
            {
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
            }
        }

        private void CommandRequestSense()
        {
            int lun = get_lun(scsi_cmdbuf[1] >> 5);
            byte alloc_len = scsi_cmdbuf[4]; // allocation length
            Log($"command REQUEST SENSE lun={lun} alloc_len={alloc_len}");

            // The extended sense, 18 bytes, or as many as the computer has room for. No room given
            // means four bytes: the rule of the first SCSI standard, X3.131-1986, which this drive
            // follows (its INQUIRY gives ANSI version 0). A real NDMICROP 1375 sent all 18, see the
            // trace at the top of SCSIHDDMicropolis.cs.
            //
            // The status is GOOD with or without a pack: CHECK CONDITION here would mean that the
            // sense itself could not be given (SCSI-2 8.2.14).
            send_sense_and_clear(alloc_len == 0 ? 4 : Math.Min((byte)18, alloc_len));
        }

        private void CommandInquiry()
        {
            int lun = get_lun(scsi_cmdbuf[1] >> 5);
            Log($"command INQUIRY lun={lun} EVPD={scsi_cmdbuf[1] & 1} page={scsi_cmdbuf[2]} alloc=0x{scsi_cmdbuf[4]:X2} link=0x{scsi_cmdbuf[5]:X2}");


            int page = scsi_cmdbuf[2];
            int size = scsi_cmdbuf[4];

            switch (page)
            {
                case 0:
                    scsi_cmdbuf.fill(0, 148, 0);

                    // vendor and product information must be padded with spaces
                    scsi_cmdbuf.fill(8, 28, 0x20);

                    // CRITICAL: Do NOT echo LUN in byte 0!
                    // The working emulator returns identical INQUIRY data for all LUNs (emulator bug).
                    // SunOS uses this to detect phantom devices - identical responses get rejected as "not real".
                    // If we echo LUN (making responses different), SunOS thinks multiple LUNs are valid.
                    // Byte 0 = Device Type only (0x00 = disk)
                    scsi_cmdbuf[0] = 0x00;
                    scsi_cmdbuf[1] = 0x00; // media is not removable
                    scsi_cmdbuf[2] = 0x05; // device complies with SPC-3 standard
                    scsi_cmdbuf[3] = 0x01; // response data format = CCS
                    scsi_cmdbuf[4] = 52;   // additional length

                    if (m_inquiry_data != null)
                    {
                        m_inquiry_data.CopyData(8, 48, scsi_cmdbuf, 8);
                    }
                    // Else use default
                    else
                    {
                        Log("IDNT tag not found in chd metadata, using default inquiry data");

                        // Apple HD SC setup utility needs to see this
                        scsi_cmdbuf.setText(8, " SEAGATE");
                        scsi_cmdbuf.setText(16, "          ST225N");
                        scsi_cmdbuf.setText(32, "1.00");


                        // Byte 36-55: Vendor - Specific Information or Reserved

                        scsi_cmdbuf[36] = 0x00; // # of extents high
                        scsi_cmdbuf[37] = 0x08; // # of extents low
                        scsi_cmdbuf[38] = 0x00; // group 0 commands 0-1f
                        scsi_cmdbuf[39] = 0x99; // commands 0,3,4,7
                        scsi_cmdbuf[40] = 0xa0; // commands 8, a
                        scsi_cmdbuf[41] = 0x27; // commands 12,15,16,17
                        scsi_cmdbuf[42] = 0x34; // commands 1a,1b,1d
                        scsi_cmdbuf[43] = 0x01; // group 1 commands 20-3f
                        scsi_cmdbuf[44] = 0x04;
                        scsi_cmdbuf[45] = 0xa0;
                        scsi_cmdbuf[46] = 0x01;
                        scsi_cmdbuf[47] = 0x18;
                        scsi_cmdbuf[48] = 0x07; // group 7 commands e0-ff
                        scsi_cmdbuf[49] = 0x00;
                        scsi_cmdbuf[50] = 0xa0; // commands 8, a
                        scsi_cmdbuf[51] = 0x00;
                        scsi_cmdbuf[52] = 0x00;
                        scsi_cmdbuf[53] = 0xff; // end of list
                    }

                    if (size > 56)
                        size = 56;

                    scsi_data_in(0, size);

                    break;
            }

            // Return GOOD if device has media/is ready, CHECK_CONDITION if not
            // This allows the host to distinguish between device present with media (GOOD)
            // and device present without media (CHECK_CONDITION)
            // Note: Don't set sense data here - logs show REQUEST SENSE returns all zeros
            if (HasMedia())
            {
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
            }
        }


        private void CommandModeSense()
        {
            int lun = get_lun(scsi_cmdbuf[1] >> 5);
            Log($"command MODE SENSE 6 lun={lun} page=0x{(scsi_cmdbuf[2] & 0x3f):X2} alloc=0x{scsi_cmdbuf[4]:X2} link=0x{scsi_cmdbuf[5]:X2}");

            if ((lun != 0) || (m_hdinfo == null))
            {
                base.bad_lun();
                return;
            }

            int page = scsi_cmdbuf[2] & 0x3f;
            int size = scsi_cmdbuf[4];
            int pos = 1;
            scsi_cmdbuf[pos++] = 0x00; // medium type
            scsi_cmdbuf[pos++] = 0x00; // WP, cache


            uint dsize = (uint)m_hdinfo.DiskSizeInBlocks;

            scsi_cmdbuf[pos++] = 0x08; // Block descriptor length
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, dsize);
            pos += 3;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, m_hdinfo.sectorbytes);
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x00: // Unit attention parameters page (weird)
                        scsi_cmdbuf[pos++] = 0x80; // PS, page id
                        scsi_cmdbuf[pos++] = 0x02; // Page length
                        scsi_cmdbuf[pos++] = 0x00; // Meh
                        scsi_cmdbuf[pos++] = 0x00; // Double meh
                        break;

                    case 0x01: // read-write error recovery page
                        scsi_cmdbuf[pos++] = 0x01; // !PS, page id
                        scsi_cmdbuf[pos++] = 0x0a; // page length
                        scsi_cmdbuf[pos++] = 0; // various bits
                        scsi_cmdbuf[pos++] = 0; // read retry count
                        scsi_cmdbuf[pos++] = 0; // correction span
                        scsi_cmdbuf[pos++] = 0; // head offset count
                        scsi_cmdbuf[pos++] = 0; // data strobe offset count
                        scsi_cmdbuf[pos++] = 0; // reserved
                        scsi_cmdbuf[pos++] = 0; // write retry count
                        scsi_cmdbuf[pos++] = 0; // reserved
                        scsi_cmdbuf[pos++] = 0; // recovery time limit (msb)
                        scsi_cmdbuf[pos++] = 0; // recovery time limit (lsb)
                        break;

                    case 0x02: // disconnect-reconnect page
                        scsi_cmdbuf[pos++] = 0x02; // !PS, page id
                        scsi_cmdbuf[pos++] = 0x0e; // page length
                        scsi_cmdbuf[pos++] = 0; // buffer full ratio
                        scsi_cmdbuf[pos++] = 0; // buffer empty ratio
                        scsi_cmdbuf[pos++] = 0; // bus inactivity limit (msb)
                        scsi_cmdbuf[pos++] = 0; // bus inactivity limit (lsb)
                        scsi_cmdbuf[pos++] = 0; // disconnect time limit (msb)
                        scsi_cmdbuf[pos++] = 0; // disconnect time limit (lsb)
                        scsi_cmdbuf[pos++] = 0; // connect time limit (msb)
                        scsi_cmdbuf[pos++] = 0; // connect time limit (lsb)
                        scsi_cmdbuf[pos++] = 0; // maximum burst size (msb)
                        scsi_cmdbuf[pos++] = 0; // maximum burst size (lsb)
                        scsi_cmdbuf[pos++] = 0; // reserved
                        scsi_cmdbuf[pos++] = 0; // reserved
                        scsi_cmdbuf[pos++] = 0; // reserved
                        scsi_cmdbuf[pos++] = 0; // reserved
                        break;

                    case 0x03:
                    { // Format parameters page
                        scsi_cmdbuf[pos++] = 0x83; // PS, page id
                        scsi_cmdbuf[pos++] = 0x16; // Page length
                        scsi_cmdbuf.put_u16be(pos, (ushort)(m_hdinfo.cylinders * m_hdinfo.heads)); // Track/zone
                        pos += 2;
                        scsi_cmdbuf[pos++] = 0x00; // Alt sect/zone
                        scsi_cmdbuf[pos++] = 0x00; // Alt sect/zone
                        scsi_cmdbuf[pos++] = 0x00; // Alt track/zone
                        scsi_cmdbuf[pos++] = 0x00; // Alt track/zone
                        scsi_cmdbuf[pos++] = 0x00; // Alt track/volume
                        scsi_cmdbuf[pos++] = 0x00; // Alt track/volume
                        scsi_cmdbuf.put_u16be(pos, m_hdinfo.sectors); // Sectors/track
                        pos += 2;
                        scsi_cmdbuf.put_u16be(pos, m_hdinfo.sectorbytes); // Bytes/sector
                        pos += 2;
                        scsi_cmdbuf[pos++] = 0x00; // Interleave
                        scsi_cmdbuf[pos++] = 0x00; // Interleave
                        scsi_cmdbuf[pos++] = 0x00; // Track skew
                        scsi_cmdbuf[pos++] = 0x00; // Track skew
                        scsi_cmdbuf[pos++] = 0x00; // Cylinder skew
                        scsi_cmdbuf[pos++] = 0x00; // Cylinder skew
                        scsi_cmdbuf[pos++] = 0x00; // Sectoring type
                        scsi_cmdbuf[pos++] = 0x00; // Reserved
                        scsi_cmdbuf[pos++] = 0x00; // Reserved
                        scsi_cmdbuf[pos++] = 0x00; // Reserved
                        break;
                    }

                    case 0x04:
                    { // Rigid drive geometry page
                        scsi_cmdbuf[pos++] = 0x84; // PS, page id
                        scsi_cmdbuf[pos++] = 0x16; // Page length
                        scsi_cmdbuf.put_u24be(pos, m_hdinfo.cylinders); // Cylinders
                        pos += 3;
                        scsi_cmdbuf[pos++] = m_hdinfo.heads;              // Heads
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - write precomp
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - write precomp
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - write precomp
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        scsi_cmdbuf[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        scsi_cmdbuf[pos++] = 0x00;                    // Drive step rate
                        scsi_cmdbuf[pos++] = 0x00;                    // Drive step rate
                        scsi_cmdbuf[pos++] = 0x00;                    // Landing zone cylinder
                        scsi_cmdbuf[pos++] = 0x00;                    // Landing zone cylinder
                        scsi_cmdbuf[pos++] = 0x00;                    // Landing zone cylinder
                        scsi_cmdbuf[pos++] = 0x00;                    // RPL
                        scsi_cmdbuf[pos++] = 0x00;                    // Rotational offset
                        scsi_cmdbuf[pos++] = 0x00;                    // Reserved
                        scsi_cmdbuf.put_u16be(pos, 10000);          // Medium rotation rate
                        pos += 2;
                        scsi_cmdbuf[pos++] = 0x00;                    // Reserved
                        scsi_cmdbuf[pos++] = 0x00;                    // Reserved
                        break;
                    }

                    case 0x08: // caching page
                        scsi_cmdbuf[pos++] = 0x08; // !PS, page id
                        scsi_cmdbuf[pos++] = 0x0a; // page length
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        scsi_cmdbuf[pos++] = 0;
                        break;

                    case 0x30:
                    { // Apple firmware ID page
                        scsi_cmdbuf[pos++] = 0xb0; // cPS, page id
                        scsi_cmdbuf[pos++] = 0x16; // Page length
                        scsi_cmdbuf[pos++] = (byte)'A';
                        scsi_cmdbuf[pos++] = (byte)'P';
                        scsi_cmdbuf[pos++] = (byte)'P';
                        scsi_cmdbuf[pos++] = (byte)'L';
                        scsi_cmdbuf[pos++] = (byte)'E';
                        scsi_cmdbuf[pos++] = (byte)' ';
                        scsi_cmdbuf[pos++] = (byte)'C';
                        scsi_cmdbuf[pos++] = (byte)'O';
                        scsi_cmdbuf[pos++] = (byte)'M';
                        scsi_cmdbuf[pos++] = (byte)'P';
                        scsi_cmdbuf[pos++] = (byte)'U';
                        scsi_cmdbuf[pos++] = (byte)'T';
                        scsi_cmdbuf[pos++] = (byte)'E';
                        scsi_cmdbuf[pos++] = (byte)'R';
                        scsi_cmdbuf[pos++] = (byte)',';
                        scsi_cmdbuf[pos++] = (byte)' ';
                        scsi_cmdbuf[pos++] = (byte)'I';
                        scsi_cmdbuf[pos++] = (byte)'N';
                        scsi_cmdbuf[pos++] = (byte)'C';
                        scsi_cmdbuf[pos++] = (byte)' ';
                        scsi_cmdbuf[pos++] = (byte)' ';
                        scsi_cmdbuf[pos++] = (byte)' ';
                        break;
                    }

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
                if (pos > size)
                    pos = size;

                scsi_data_in(0, pos);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            else
            {
                scsi_status_complete(SCSIStatus.SS_CHECK_CONDITION);
                sense(false, SCSI_SK.SK_ILLEGAL_REQUEST, (int)SCSIAdditionalSenseCodeQualifiers.SK_ASC_INVALID_FIELD_IN_CDB);
            }
        }

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * Marked [Obsolete] verbatim from Emulated.HW. New code MUST
        //   use SCSIConfigurableHDD with SCSIDeviceConfig; this class is
        //   retained only so legacy callers continue to compile and so
        //   SCSIHDDMicropolis still has a parent type.
        // * The legacy io_device fallback path (BlockReadCallback +
        //   IODevice.Seek/ReadBlock/WriteBlock) was dropped at port
        //   time in lock-step with Buses.SCSI Phase 1 — there is no
        //   IODevice surface left on SCSIFullDevice to fall back to.
        //   Only the StorageBackend branch is kept.
        // * The HdInfo class was extracted to Buses.SCSI in Phase 1, so
        //   it is referenced from there now and not redeclared here.
        // * Constructor parameter naming preserved (`scsi_id`) to keep
        //   the public surface byte-for-byte identical with the legacy
        //   Emulated.HW class.
    }
}
