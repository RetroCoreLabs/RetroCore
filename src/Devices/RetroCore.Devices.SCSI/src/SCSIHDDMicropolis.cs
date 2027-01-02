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
 * MicropolisType.Micropolis1375 (standard):
 *   Vendor: MICROPOL    Product: 1375    Rev: B0C
 *   898 cylinders, 8 heads, 36 sectors, 512 bytes/sector
 *   Capacity: 145.9 MB (258,624 sectors × 512)
 *   ANSI SCSI revision: 00
 *
 * MicropolisType.Micropolis1375NorskData (Norsk Data ND-100/ND-110):
 *   Vendor: NDMICROP    Product: 1375    Rev: B0C
 *   898 cylinders, 8 heads, 18 sectors, 1024 bytes/sector
 *   Capacity: 132,415,488 bytes = ~126 MB (129,312 sectors × 1024)
 *   ANSI SCSI revision: 00
 *   Drive params: {0, 153, 4, 0, 128, 0, 64, 11}
 *
 * MicropolisType.Micropolis1355 (Sun-2):
 *   Vendor: MICROPOL    Product: 1355    Rev: (none)
 *   1018 cylinders, 8 heads, 34 sectors, 512 bytes/sector
 *   Capacity: 150.8 MB (276,895 sectors × 512)
 *   Note: Spec says 1024 cyl / 36 sectors — Sun-2 disk uses 1018 / 34
 *
 * Vendor-specific commands (all variants, from existing code):
 *   0x0C  INIT_DRIVE_PARAMS — receives 8 bytes into _driveParameters[]
 *   0x0E  FORMAT_ALT_TRACK — receives data
 *   0x0F  WRITE_SECTOR_BUFFER — writes to sector buffer
 *   0x10  READ_SECTOR_BUFFER — reads from sector buffer
 *
 * ═══════════════════════════════════════════════════════════════════════════════
 */

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// Legacy hardcoded Micropolis 1375 / 1355 SCSI disk implementation. Superseded by
    /// <see cref="SCSIConfigurableHDD"/> driven by the <c>SCSIDevicePresets.Micropolis*</c> presets.
    /// </summary>
    /// <remarks>
    /// Kept for legacy callers still using the typed enum dispatch.
    /// </remarks>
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
            Unknown,

            /// <summary>
            /// Standard Micropolis 1375 drive.
            /// </summary>
            Micropolis1375,

            /// <summary>
            /// SCSI Disk used in ND-100 series of mini-computers
            /// </summary>
            Micropolis1375NorskData,

            /// <summary>
            /// SCSI Disk used in SUN2
            /// </summary>
            Micropolis1355,
        }
        byte[] _driveParameters = new byte[8];

        MicropolisType _type = MicropolisType.Unknown;

        // Support logical unit number > 0?
        bool _supportsLogicalUnits = false;  // Reject LUN 1+ for TEST UNIT READY, READ, etc. (Allow only INQUIRY and REQUEST SENSE)

        /// <summary>
        /// Creates a Micropolis SCSI hard disk target for the selected drive model.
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
        /// <param name="type">
        /// The Micropolis drive model to emulate.
        /// </param>
        public SCSIHDDMicropolis(SCSIBus bus, byte scsiId, int clockSpeed, MicropolisType type) : base(bus, scsiId, clockSpeed)
        {

            _type = type;

            // Need to define disk parameters for this exact SCSI disk
            Geometry = new HdInfo();


            switch (_type)
            {
                case MicropolisType.Unknown:
                    break;
                case MicropolisType.Micropolis1375:
                    //  145.9 MB  SCSI
                    // https://www.micropolis.com/support/hard-drives/1375
                    Geometry.Heads = 8;
                    Geometry.Cylinders = 898; // 1024 pr spec..
                    Geometry.SectorsPerTrack = 36;
                    Geometry.SectorBytes = 512;


                    break;
                case MicropolisType.Micropolis1375NorskData:
                    Geometry.Heads = 8;
                    Geometry.Cylinders = 898;
                    Geometry.SectorsPerTrack = 18; /*36*/
                    Geometry.SectorBytes = 1024;

                    break;
                case MicropolisType.Micropolis1355:
                    // 150.8 MB  SCSI
                    // https://www.micropolis.com/support/hard-drives/1355
                    Geometry.Heads = 8;
                    Geometry.Cylinders = 1018; // 1024 pr spec..
                    Geometry.SectorsPerTrack = 34;  // Spec sats 36.. sun2 disk days 34
                    Geometry.SectorBytes = 512;
                    break;
                default:
                    break;
            }

            SetInquireBuf();

            DeviceReset();

            //SetLogFilter(LogMask.None);
            SetLogFilter(LogMask.Command);
            //SetLogFilter(LogMask.All);


        }

        /// <summary>
        /// Initialise Drive Parameters
        /// </summary>
        void InitDriveParams()
        {
            _driveParameters[0] = 0;
            _driveParameters[1] = 153;
            _driveParameters[2] = 4;
            _driveParameters[3] = 0;
            _driveParameters[4] = 128;
            _driveParameters[5] = 0;
            _driveParameters[6] = 64;
            _driveParameters[7] = 11;
        }

        /// <summary>
        /// Set up byte array to be delivered to host on INQUIRE message
        /// </summary>
        void SetInquireBuf()
        {
            ByteStore inq = new ByteStore(48 + 8);

            // vendor and product information must be padded with spaces
            inq.Fill(8, 28, 0x20);


            inq.WriteText(8, "MICROPOL");

            switch (_type)
            {
                case MicropolisType.Unknown:
                    break;
                case MicropolisType.Micropolis1375:
                    inq.WriteText(16, "1375");
                    inq.WriteText(32, "B0C");
                    break;
                case MicropolisType.Micropolis1375NorskData:
                    inq.WriteText(8, "NDMICROP");
                    inq.WriteText(16, "1375");
                    inq.WriteText(32, "B0C");
                    break;
                case MicropolisType.Micropolis1355:
                    inq.WriteText(16, "1355");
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

            base.InquiryData = inq;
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
            StoreSenseWithoutInformation(SenseKey.UnitAttention, SCSIAdditionalSenseCodes.PowerOnResetOrBusDeviceResetOccurred);
        }

        /// <summary>
        /// Decodes and executes the current SCSI command, including Micropolis vendor-specific commands.
        /// </summary>
        public override void ExecuteCommand()
        {
            SCSICommands cmd = (SCSICommands)base.MainStore[0];
            int lun = GetLogicalUnit(MainStore[1] >> 5);

            //Debug.WriteLine($"[Micropolis] COMMAND[{lun}]: '{cmd}'");

            // C emulator allows INQUIRY, REQUEST_SENSE, and TEST_UNIT_READY for all LUNs
            // Only READ/WRITE commands check LUN and reject LUN != 0
            if ((cmd != SCSICommands.RequestSense) &&
                (cmd != SCSICommands.Inquiry) &&
                (cmd != SCSICommands.TestUnitReady))
            {
                if ((lun != 0) && (!_supportsLogicalUnits))// error: we don't support LUNs other than 0
                {
                    Debug.WriteLine($"BAD LUN for {ScsiLogNames.Of(cmd)}");
                    ReportUnsupportedUnit(cmd, (byte)lun);
                    return;
                }
            }

            //#endif
            if (cmd != SCSICommands.Read6)
            {
                string cmdTxt = $"[Micropolis] COMMAND[{lun}]: '{ScsiLogNames.Of(cmd)}' 0x{MainStore[0]:X2}, 0x{MainStore[1]:X2}, 0x{MainStore[2]:X2}, 0x{MainStore[3]:X2}, 0x{MainStore[4]:X2}, 0x{MainStore[5]:X2}";
                //Debug.WriteLine(cmdTxt);
                LogMasked(LogMask.Command, cmdTxt);
            }




            switch (cmd)
            {
                // ── Standard SCSI commands ──────────────────────────────────────

                case SCSICommands.Inquiry:
                    // Rebuild INQUIRY buffer (vendor/product/revision depend on _type)
                    SetInquireBuf();
                    base.ExecuteCommand();
                    break;

                case SCSICommands.Reserve:
                    // Accept RESERVE — needed by ND SINTRAN disk initialization
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.Seek6:
                    // Seek to LBA — validates address is within disk bounds
                    // CDB: [0x0B] [LUN|LBA_hi] [LBA_mid] [LBA_lo] [reserved] [control]
                    StartBlock = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;

                    if (((MainStore[1] >> 5) != 0) || (StartBlock > Geometry?.DiskSizeInBlocks))
                    {
                        CompleteWithStatus(SCSIStatus.ConditionMet);
                        SenseStore[0] = (byte)SenseKey.HardwareError;
                    }
                    else
                    {
                        CompleteWithStatus(SCSIStatus.Good);
                    }
                    break;

                case SCSICommands.ReadBuffer:
                    // 0x3C READ BUFFER — not supported by this drive
                    ReportUnknownCommand();
                    break;

                // REQUEST SENSE is the base's: the real NDMICROP drive returns the 18-byte extended
                // sense (trace at the top of this file).

                // ── Micropolis vendor-specific commands ─────────────────────────

                case (SCSICommands)0x0C:
                    // INIT DRIVE PARAMS — host sends 8 bytes of drive configuration
                    // Data is stored in _driveParameters[] via TakeReceivedByte()
                    // Implemented: command dispatch + data receive are both wired
                    ReceiveData((int)TargetStore.DiskData, 8);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                // NOTE: Commands 0x0E, 0x0F, 0x10 have TakeReceivedByte/GetByteToSend
                // handlers below but NO dispatch here — they fall through to base
                // which returns CHECK CONDITION (illegal command). To fully implement
                // them, add cases here with ReceiveData/SendData calls.
                //
                // case (SCSICommands)0x0E:  // FORMAT ALT TRACK — not dispatched
                // case (SCSICommands)0x0F:  // WRITE SECTOR BUFFER — not dispatched
                // case (SCSICommands)0x10:  // READ SECTOR BUFFER — not dispatched

                default:
                    // Delegate to SCSIHDD base (handles READ, WRITE, MODE SENSE, etc.)
                    base.ExecuteCommand();
                    break;
            }
        }

        /// <summary>
        /// Get one byte of data from the read buffer.
        /// </summary>
        /// <remarks>
        /// Handles vendor command 0x10 (READ SECTOR BUFFER) in addition to standard reads. NOTE: 0x10 has a
        /// data handler here but is NOT dispatched in ExecuteCommand() — it falls through to base which
        /// rejects it. This handler is currently unreachable.
        /// </remarks>
        /// <param name="id">
        /// The store the byte comes from.
        /// </param>
        /// <param name="pos">
        /// The place of the byte in the transfer, from 0.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public override byte GetByteToSend(TargetStore id, int pos)
        {
            SCSICommands cmd = (SCSICommands)MainStore[0];
            switch (cmd)
            {
                case (SCSICommands)0x10:
                    // READ SECTOR BUFFER — return raw data from drive's internal sector buffer
                    // (unreachable: no SendData dispatch in ExecuteCommand for 0x10)
                    return SectorData![pos];

                default:
                    return base.GetByteToSend(id, pos);
            }
        }

        /// <summary>
        /// Put one byte of data into the write buffer.
        /// </summary>
        /// <remarks>
        /// Handles vendor commands 0x0C (INIT DRIVE PARAMS), 0x0E (FORMAT ALT TRACK), and 0x0F (WRITE
        /// SECTOR BUFFER) in addition to standard writes. NOTE: Only 0x0C is dispatched in
        /// ExecuteCommand(). 0x0E and 0x0F have data handlers here but are NOT dispatched — they are
        /// currently unreachable.
        /// </remarks>
        /// <param name="id">
        /// The store the byte belongs to.
        /// </param>
        /// <param name="pos">
        /// The place of the byte in the transfer, from 0.
        /// </param>
        /// <param name="data">
        /// The byte the initiator sent.
        /// </param>
        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            // The bytes of a new command are not data of the last one. Without this the drive took
            // the command after an INIT DRIVE PARAMS for eight more parameters and never got it.
            if (id != TargetStore.DiskData)
            {
                base.TakeReceivedByte(id, pos, data);
                return;
            }

            SCSICommands cmd = (SCSICommands)MainStore[0];

            if (cmd != SCSICommands.Write6)
                LogMasked(LogMask.Data, $"[Micropolis] scsi_put_data: '{ScsiLogNames.Of(cmd)}' pos={pos} data=0x{data:X2}");

            switch ((byte)cmd)
            {
                case 0x0c:
                    // INIT DRIVE PARAMS — store 8 bytes of drive configuration
                    // This is the only vendor command fully wired (dispatch + data handler)
                    LogMasked(LogMask.Data, "[Micropolis] scsi_put_data SC_INIT_DRIVE_PARAMS");
                    _driveParameters[pos] = data;
                    break;

                case 0x0e:
                    // FORMAT ALT TRACK — remap bad sectors (unreachable: no dispatch)
                    LogMasked(LogMask.Data, "[Micropolis] scsi_put_data SC_FORMAT_ALT_TRACK");
                    break;

                case 0x0f:
                    // WRITE SECTOR BUFFER — write raw data to internal buffer (unreachable: no dispatch)
                    LogMasked(LogMask.Data, "[Micropolis] scsi_put_data SC_WRITE_SECTOR_BUFFER");
                    SectorData![pos] = data;
                    break;

                default:
                    base.TakeReceivedByte(id, pos, data);
                    break;
            }
        }


        // Byte transfer rate 5Mb/s
        internal override int ClocksBetweenBytes()
        {
            return CalcTimeToTicks(1600, TimeScale.NanoSecond);
        }

        internal override int ClocksBeforeAnswer()
        {
            SCSICommands cmd = (SCSICommands)MainStore[0];

            switch (cmd)
            {
                case SCSICommands.Read6:
                case SCSICommands.Write6:
                case SCSICommands.Seek6:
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
        //   / Micropolis1375NorskData / Micropolis1355.
        // * MicropolisType enum lives here (not in Buses.SCSI) because
        //   it only matters to the legacy dispatch path; new code that
        //   wants per-model identity should go through the preset table.
        // * Vendor commands 0x0E, 0x0F, 0x10 have data handlers but are
        //   NOT dispatched in ExecuteCommand(); the legacy comment block
        //   above documents this and is preserved verbatim.
    }
}
