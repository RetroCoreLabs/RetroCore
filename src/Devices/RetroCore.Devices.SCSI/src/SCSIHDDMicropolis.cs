//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based on MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/s1410.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert, Curt Coder
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System;
using System.Diagnostics;
using RetroCore.Buses.SCSI;

using Buffer = RetroCore.Buses.SCSI.Buffer;

// Sample implementation
// https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/s1410.cpp

/*
 * ═══════════════════════════════════════════════════════════════════════════════
 *  Micropolis 1375 / 1355 SCSI Hard Disk
 * ═══════════════════════════════════════════════════════════════════════════════
 *
 * References:
 *   https://www.micropolis.com/support/hard-drives/1375
 *   https://www.micropolis.com/support/hard-drives/1355
 *   http://www.bitsavers.org/pdf/micropolis/101689d_1370.pdf
 *   https://www.ndwiki.org/wiki/ND-110_Satellite_9883.21238
 *
 * ── Verified SCSI traces from real NDMICROP 1375 hardware ──────────────────
 *
 * Boot sequence (captured from ND-110 system):
 *
 *   1. REQUEST SENSE after power-on:
 *      Response: 0x70 0x00 0x06 0x00 0x00 0x00 0x00 0x0A
 *                0x00 0x00 0x00 0x00 0x29 0x00 0x00 0x00 0x00 0x00
 *      → 18 bytes, standard extended sense format
 *      → Sense key 0x06 = UNIT ATTENTION
 *      → ASC 0x29 = "Power on, reset, or bus device reset occurred"
 *
 *   2. READ CAPACITY:
 *      CDB:      0x25 0x00 0x00 0x00 0x00 0x00 0x00 0x00 0x00 0x00
 *      Response: 8 bytes, STATUS 0x00 (GOOD)
 *      Result:   129,312 sectors × 1024 bytes = 132,415,488 bytes
 *      → Last LBA = 129,311 (898 × 8 × 18 − 1)
 *
 *   3. INQUIRY:
 *      CDB:      0x12 0x00 0x00 0x00 0x24 0x00
 *      Response: 36 bytes (alloc_len = 0x24), STATUS 0x00 (GOOD)
 *
 * ── Disk image verification ────────────────────────────────────────────────
 *
 *   Image file: HD00_imaged.img = 132,415,488 bytes (exact match)
 *   Geometry:   898 cylinders × 8 heads × 18 sectors × 1024 bytes/sector
 *   Cross-check: 18 × 1024 = 36 × 512 = 18,432 bytes/track
 *     (ND variant uses 1024-byte sectors; standard variant uses 512-byte/36 sectors)
 *
 * ── Drive variants ─────────────────────────────────────────────────────────
 *
 * MICORPOL_1375 (standard):
 *   Vendor: MICROPOL    Product: 1375    Rev: B0C
 *   898 cylinders, 8 heads, 36 sectors, 512 bytes/sector
 *   Capacity: 145.9 MB (258,624 sectors × 512)
 *   ANSI SCSI revision: 00
 *
 * MICORPOL_1375_ND (Norsk Data ND-100/ND-110):
 *   Vendor: NDMICROP    Product: 1375    Rev: B0C
 *   898 cylinders, 8 heads, 18 sectors, 1024 bytes/sector
 *   Capacity: 132,415,488 bytes = ~126 MB (129,312 sectors × 1024)
 *   ANSI SCSI revision: 00
 *   Drive params: {0, 153, 4, 0, 128, 0, 64, 11}
 *
 * MICORPOL_1355 (Sun-2):
 *   Vendor: MICROPOL    Product: 1355    Rev: (none)
 *   1018 cylinders, 8 heads, 34 sectors, 512 bytes/sector
 *   Capacity: 150.8 MB (276,895 sectors × 512)
 *   Note: Spec says 1024 cyl / 36 sectors — Sun-2 disk uses 1018 / 34
 *
 * Vendor-specific commands (all variants, from existing code):
 *   0x0C  INIT_DRIVE_PARAMS — receives 8 bytes into drive_params[]
 *   0x0E  FORMAT_ALT_TRACK — receives data
 *   0x0F  WRITE_SECTOR_BUFFER — writes to sector buffer
 *   0x10  READ_SECTOR_BUFFER — reads from sector buffer
 *
 * ═══════════════════════════════════════════════════════════════════════════════
 */

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Legacy hardcoded Micropolis 1375 / 1355 SCSI disk implementation.
    /// Superseded by <see cref="SCSIConfigurableHDD"/> driven by the
    /// <c>SCSIDevicePresets.Micropolis*</c> presets. Kept for legacy
    /// callers still using the typed enum dispatch.
    /// </summary>
    [Obsolete("Use SCSIConfigurableHDD with SCSIDevicePresets.Micropolis* instead")]
    public class SCSIHDDMicropolis : SCSIHDD
    {

        /// <summary>
        /// Selects which emulated Micropolis drive model this device represents.
        /// </summary>
        public enum MicropolisType
        {
            /// <summary>
            /// Unknown / unspecified drive model.
            /// </summary>
            UNKNOWN,

            /// <summary>
            /// Standard Micropolis 1375 drive.
            /// </summary>
            MICORPOL_1375,

            /// <summary>
            /// SCSI Disk used in ND-100 series of mini-computers
            /// </summary>
            MICORPOL_1375_ND,

            /// <summary>
            /// SCSI Disk used in SUN2
            /// </summary>
            MICORPOL_1355,
        }
        byte[] drive_params = new byte[8];

        MicropolisType _type = MicropolisType.UNKNOWN;

        // Support logical unit number > 0?
        bool _support_lun = false;  // Reject LUN 1+ for TEST UNIT READY, READ, etc. (Allow only INQUIRY and REQUEST SENSE)

        /// <summary>
        /// Creates a Micropolis SCSI hard disk target for the selected drive model.
        /// </summary>
        /// <param name="bus">The SCSI bus this target is attached to.</param>
        /// <param name="scsi_id">The SCSI target id of this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        /// <param name="type">The Micropolis drive model to emulate.</param>
        public SCSIHDDMicropolis(SCSIBus bus, byte scsi_id, int clockspeed, MicropolisType type) : base(bus, scsi_id, clockspeed)
        {

            _type = type;

            // Need to define disk parameters for this exact SCSI disk
            m_hdinfo = new HdInfo();


            switch (_type)
            {
                case MicropolisType.UNKNOWN:
                    break;
                case MicropolisType.MICORPOL_1375:
                    //  145.9 MB  SCSI
                    // https://www.micropolis.com/support/hard-drives/1375
                    m_hdinfo.heads = 8;
                    m_hdinfo.cylinders = 898; // 1024 pr spec..
                    m_hdinfo.sectors = 36;
                    m_hdinfo.sectorbytes = 512;


                    break;
                case MicropolisType.MICORPOL_1375_ND:
                    m_hdinfo.heads = 8;
                    m_hdinfo.cylinders = 898;
                    m_hdinfo.sectors = 18; /*36*/
                    m_hdinfo.sectorbytes = 1024;

                    break;
                case MicropolisType.MICORPOL_1355:
                    // 150.8 MB  SCSI
                    // https://www.micropolis.com/support/hard-drives/1355
                    m_hdinfo.heads = 8;
                    m_hdinfo.cylinders = 1018; // 1024 pr spec..
                    m_hdinfo.sectors = 34;  // Spec sats 36.. sun2 disk days 34
                    m_hdinfo.sectorbytes = 512;
                    break;
                default:
                    break;
            }

            SetInquireBuf();

            DeviceReset();

            //SetLogFilter(LogMask.LOG_NONE);
            SetLogFilter(LogMask.LOG_COMMAND);
            //SetLogFilter(LogMask.LOG_ALL);


        }

        /// <summary>
        /// Initialise Drive Parameters
        /// </summary>
        void InitDriveParams()
        {
            drive_params[0] = 0;
            drive_params[1] = 153;
            drive_params[2] = 4;
            drive_params[3] = 0;
            drive_params[4] = 128;
            drive_params[5] = 0;
            drive_params[6] = 64;
            drive_params[7] = 11;
        }

        /// <summary>
        /// Set up byte array to be delivered to host on INQUIRE message
        /// </summary>
        void SetInquireBuf()
        {
            Buffer inq = new Buffer(48 + 8);

            // vendor and product information must be padded with spaces
            inq.fill(8, 28, 0x20);


            inq.setText(8, "MICROPOL");

            switch (_type)
            {
                case MicropolisType.UNKNOWN:
                    break;
                case MicropolisType.MICORPOL_1375:
                    inq.setText(16, "1375");
                    inq.setText(32, "B0C");
                    break;
                case MicropolisType.MICORPOL_1375_ND:
                    inq.setText(8, "NDMICROP");
                    inq.setText(16, "1375");
                    inq.setText(32, "B0C");
                    break;
                case MicropolisType.MICORPOL_1355:
                    inq.setText(16, "1355");
                    break;
                default:
                    break;
            }


            // Byte 36-55 (Vendor-Specific Information or Reserved)

            /*
            inq[36] = 0x00; // # of extents high
            inq[37] = 0x08; // # of extents low
            inq[38] = 0x00; // group 0 commands 0-1f
            inq[39] = 0x99; // commands 0,3,4,7
            inq[40] = 0xa0; // commands 8, a
            inq[41] = 0x27; // commands 12,15,16,17
            inq[42] = 0x34; // commands 1a,1b,1d
            inq[43] = 0x01; // group 1 commands 20-3f
            inq[44] = 0x04;
            inq[45] = 0xa0;
            inq[46] = 0x01;
            inq[47] = 0x18;
            inq[48] = 0x07; // group 7 commands e0-ff
            inq[49] = 0x00;
            inq[50] = 0xa0; // commands 8, a
            inq[51] = 0x00;
            inq[52] = 0x00;
            inq[53] = 0xff; // end of list
            */

            base.m_inquiry_data = inq;
        }

        /// <summary>
        /// Resets the Micropolis drive to its power-on state and reports UNIT ATTENTION.
        /// </summary>
        public override void DeviceReset()
        {
            InitDriveParams();
            base.DeviceReset();

            // SCSI spec: devices report UNIT ATTENTION after power-on/reset
            // ASC 0x29 = "Power on, reset, or bus device reset occurred"
            // Verified against real NDMICROP trace
            sense_without_information(SCSI_SK.SK_UNIT_ATTENTION, SCSIAdditionalSenseCodes.SKC_POWER_ON_RESET_OR_BUS_DEVICE_RESET_OCCURRED);
        }

        /// <summary>
        /// Decodes and executes the current SCSI command, including Micropolis vendor-specific commands.
        /// </summary>
        public override void scsi_command()
        {
            SCSICommands cmd = (SCSICommands)base.scsi_cmdbuf[0];
            int lun = get_lun(scsi_cmdbuf[1] >> 5);

            //Debug.WriteLine($"[Micropolis] COMMAND[{lun}]: '{cmd}'");

            // C emulator allows INQUIRY, REQUEST_SENSE, and TEST_UNIT_READY for all LUNs
            // Only READ/WRITE commands check LUN and reject LUN != 0
            if ((cmd != SCSICommands.SC_REQUEST_SENSE) &&
                (cmd != SCSICommands.SC_INQUIRY) &&
                (cmd != SCSICommands.SC_TEST_UNIT_READY))
            {
                if ((lun != 0) && (!_support_lun))// error: we don't support LUNs other than 0
                {
                    Debug.WriteLine($"BAD LUN for {cmd}");
                    report_bad_lun(cmd, (byte)lun);
                    return;
                }
            }

            //#endif
            if (cmd != SCSICommands.SC_READ_6)
            {
                string cmdTxt = $"[Micropolis] COMMAND[{lun}]: '{cmd}' 0x{scsi_cmdbuf[0]:X2}, 0x{scsi_cmdbuf[1]:X2}, 0x{scsi_cmdbuf[2]:X2}, 0x{scsi_cmdbuf[3]:X2}, 0x{scsi_cmdbuf[4]:X2}, 0x{scsi_cmdbuf[5]:X2}";
                //Debug.WriteLine(cmdTxt);
                LogMasked(LogMask.LOG_COMMAND, cmdTxt);
            }




            switch (cmd)
            {
                // ── Standard SCSI commands ──────────────────────────────────────

                case SCSICommands.SC_INQUIRY:
                    // Rebuild INQUIRY buffer (vendor/product/revision depend on _type)
                    SetInquireBuf();
                    base.scsi_command();
                    break;

                case SCSICommands.SC_RESERVE_6:
                    // Accept RESERVE — needed by ND SINTRAN disk initialization
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                case SCSICommands.SC_SEEK_6:
                    // Seek to LBA — validates address is within disk bounds
                    // CDB: [0x0B] [LUN|LBA_hi] [LBA_mid] [LBA_lo] [reserved] [control]
                    lba = (int)scsi_cmdbuf.get_u24be(1) & 0x1fffff;

                    if (((scsi_cmdbuf[1] >> 5) != 0) || (lba > m_hdinfo?.DiskSizeInBlocks))
                    {
                        scsi_status_complete(SCSIStatus.SS_CONDITION_MET);
                        scsi_sense_buffer[0] = (byte)SCSI_SK.SK_HARDWARE_ERROR;
                    }
                    else
                    {
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                    }
                    break;

                case SCSICommands.SC_READ_BUFFER:
                    // 0x3C READ BUFFER — not supported by this drive
                    scsi_unknown_command();
                    break;

                // REQUEST SENSE is the base's: the real NDMICROP drive returns the 18-byte extended
                // sense (trace at the top of this file).

                // ── Micropolis vendor-specific commands ─────────────────────────

                case (SCSICommands)0x0C:
                    // INIT DRIVE PARAMS — host sends 8 bytes of drive configuration
                    // Data is stored in drive_params[] via scsi_put_data()
                    // Implemented: command dispatch + data receive are both wired
                    scsi_data_out((int)SBUF.SBUF_DATA, 8);
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    break;

                // NOTE: Commands 0x0E, 0x0F, 0x10 have scsi_put_data/scsi_get_data
                // handlers below but NO dispatch here — they fall through to base
                // which returns CHECK CONDITION (illegal command). To fully implement
                // them, add cases here with scsi_data_out/scsi_data_in calls.
                //
                // case (SCSICommands)0x0E:  // FORMAT ALT TRACK — not dispatched
                // case (SCSICommands)0x0F:  // WRITE SECTOR BUFFER — not dispatched
                // case (SCSICommands)0x10:  // READ SECTOR BUFFER — not dispatched

                default:
                    // Delegate to SCSIHDD base (handles READ, WRITE, MODE SENSE, etc.)
                    base.scsi_command();
                    break;
            }
        }

        /// <summary>
        /// Get one byte of data from the read buffer.
        /// Handles vendor command 0x10 (READ SECTOR BUFFER) in addition to standard reads.
        /// NOTE: 0x10 has a data handler here but is NOT dispatched in scsi_command() —
        /// it falls through to base which rejects it. This handler is currently unreachable.
        /// </summary>
        public override byte scsi_get_data(SBUF id, int pos)
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];
            switch (cmd)
            {
                case (SCSICommands)0x10:
                    // READ SECTOR BUFFER — return raw data from drive's internal sector buffer
                    // (unreachable: no scsi_data_in dispatch in scsi_command for 0x10)
                    return m_sectorData![pos];

                default:
                    return base.scsi_get_data(id, pos);
            }
        }

        /// <summary>
        /// Put one byte of data into the write buffer.
        /// Handles vendor commands 0x0C (INIT DRIVE PARAMS), 0x0E (FORMAT ALT TRACK),
        /// and 0x0F (WRITE SECTOR BUFFER) in addition to standard writes.
        /// NOTE: Only 0x0C is dispatched in scsi_command(). 0x0E and 0x0F have data
        /// handlers here but are NOT dispatched — they are currently unreachable.
        /// </summary>
        public override void scsi_put_data(SBUF id, int pos, byte data)
        {
            // The bytes of a new command are not data of the last one. Without this the drive took
            // the command after an INIT DRIVE PARAMS for eight more parameters and never got it.
            if (id != SBUF.SBUF_DATA)
            {
                base.scsi_put_data(id, pos, data);
                return;
            }

            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];

            if (cmd != SCSICommands.SC_WRITE_6)
                LogMasked(LogMask.LOG_DATA, $"[Micropolis] scsi_put_data: '{cmd}' pos={pos} data=0x{data:X2}");

            switch ((byte)cmd)
            {
                case 0x0c:
                    // INIT DRIVE PARAMS — store 8 bytes of drive configuration
                    // This is the only vendor command fully wired (dispatch + data handler)
                    LogMasked(LogMask.LOG_DATA, "[Micropolis] scsi_put_data SC_INIT_DRIVE_PARAMS");
                    drive_params[pos] = data;
                    break;

                case 0x0e:
                    // FORMAT ALT TRACK — remap bad sectors (unreachable: no dispatch)
                    LogMasked(LogMask.LOG_DATA, "[Micropolis] scsi_put_data SC_FORMAT_ALT_TRACK");
                    break;

                case 0x0f:
                    // WRITE SECTOR BUFFER — write raw data to internal buffer (unreachable: no dispatch)
                    LogMasked(LogMask.LOG_DATA, "[Micropolis] scsi_put_data SC_WRITE_SECTOR_BUFFER");
                    m_sectorData![pos] = data;
                    break;

                default:
                    base.scsi_put_data(id, pos, data);
                    break;
            }
        }


        // Byte transfer rate 5Mb/s
        internal override int scsi_data_byte_period()
        {
            return CalcTimeToTicks(1600, TimeScale.NanoSecond);
        }

        internal override int scsi_data_command_delay()
        {
            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];

            switch (cmd)
            {
                case SCSICommands.SC_READ_6:
                case SCSICommands.SC_WRITE_6:
                case SCSICommands.SC_SEEK_6:
                    // Reduced from 85ms to 1ms - seek time simulation was causing 2+ second delays
                    return CalcTimeToTicks(1, TimeScale.MilliSecond);

                default:
                    return 0;
            }
        }

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * Marked [Obsolete] verbatim from Emulated.HW. New code MUST
        //   use SCSIConfigurableHDD with SCSIDevicePresets.Micropolis1375
        //   / Micropolis1375_ND / Micropolis1355.
        // * MicropolisType enum lives here (not in Buses.SCSI) because
        //   it only matters to the legacy dispatch path; new code that
        //   wants per-model identity should go through the preset table.
        // * Vendor commands 0x0E, 0x0F, 0x10 have data handlers but are
        //   NOT dispatched in scsi_command(); the legacy comment block
        //   above documents this and is preserved verbatim.
    }
}
