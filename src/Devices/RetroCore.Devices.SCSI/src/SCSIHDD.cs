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

namespace RetroCore.Devices.SCSI
{
    // for sample implementation check https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/s1410.cpp
    // https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/hd.cpp

    // See also - https://github.com/ZuluSCSI/ZuluSCSI-firmware/blob/main/src/ZuluSCSI_disk.cpp
    // https://github.com/ZuluSCSI/ZuluSCSI-firmware/blob/main/lib/SCSI2SD/src/firmware/scsi.c

    /// <summary>
    /// Legacy hardcoded SCSI hard disk implementation. Superseded by <see cref="SCSIConfigurableHDD"/>
    /// which is data-driven through <see cref="SCSIDeviceConfig"/>.
    /// </summary>
    /// <remarks>
    /// Kept verbatim for the small number of legacy host machines (Sun-2, ND-100 Micropolis variant) that
    /// still rely on the hardcoded subclass dispatch.
    /// </remarks>
    [Obsolete("Use SCSIConfigurableHDD with SCSIDeviceConfig instead")]
    public class SCSIHDD : SCSIFullDevice
    {
        internal ByteStore? SectorData = new ByteStore(1024);
        internal int StartBlock, CurrentBlock, BlockCount;

        /// <summary>
        /// This must be set by the specific SCSI Disk implementation
        /// </summary>
        internal HdInfo? Geometry = null;
        internal ByteStore? InquiryData = null;

        // VERIFY and REASSIGN BLOCKS.
        private readonly ScsiBlockCheck _blockCheck;

        /// <summary>
        /// Creates a SCSI hard disk target attached to the given bus.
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
        public SCSIHDD(SCSIBus bus, byte scsiId, int clockSpeed) : base(bus, scsiId, clockSpeed)
        {
            base.DeviceName = $"SCSI-HDD [{scsiId}]";
            _blockCheck = new ScsiBlockCheck(this, ReadBlock, LastBlock);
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

            if (!HasMedia() || Geometry == null)
            {
                //TODO: find a better solition ..ScsiId = -1;

            }
            else
            {

                //ScsiId = Geometry.

            }
            CurrentBlock = -1;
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
            // The sense data does not come from the pack: without one it says that there is none.
            if (id == TargetStore.SenseAnswer)
                return base.GetByteToSend(id, pos);

            if (!HasMedia() || Geometry == null)
                return 0x00;

            byte data = 0;
            if (id != TargetStore.DiskData)
            {
                // Read some disk internal buffers.. ??
                data = base.GetByteToSend(id, pos);
            }
            else
            {
                int clba = StartBlock + pos / Geometry.SectorBytes;
                if (clba != CurrentBlock)
                {
                    CurrentBlock = clba;
                    SectorData = ReadBlock(CurrentBlock);
                }

                if (SectorData == null)
                    data = 0x00;
                else
                    data = SectorData[pos % Geometry.SectorBytes];
            }

            LogMasked(LogMask.Data, $"nscsi_hd: scsi_get_data, id: {ScsiLogNames.Of(id)} pos:{pos} data:0x{data:X2} {PrintableCharacter(data)}");
            return data;
        }

        // The last block's number: DiskSizeInBlocks is already one less than the count.
        private uint LastBlock() => Geometry!.DiskSizeInBlocks;

        ByteStore? ReadBlock(int blockAddress)
        {
            long location = (long)blockAddress * Geometry!.SectorBytes;

            // Storage path: route through the host-supplied backend.
            // The legacy io_device fallback was dropped at port time —
            // Buses.SCSI no longer exposes that surface.
            if (BlockReadCallback != null)
            {
                try
                {
                    byte[] sector = BlockReadCallback(ControllerId, DeviceUnit, location, Geometry.SectorBytes);
                    if (sector != null)
                        return new ByteStore(sector);
                }
                catch
                {
                    LogRW($"HD READ ERROR!  LBA={blockAddress} ");
                }
                return null;
            }

            LogRW($"HD READ ERROR!  LBA={blockAddress} ");
            return null;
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

            // Command and message bytes first: they need no sector buffer. A read that failed leaves
            // that buffer null, and the drive must still take the next command (a REQUEST SENSE).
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

            if ((Geometry == null) || (SectorData == null))
            {
                LogRW("Horror! scsi_put_data: null pointers!");
                return;
            }

            int offset = pos % Geometry.SectorBytes;
            SectorData[offset] = data;
            CurrentBlock = StartBlock + pos / Geometry.SectorBytes;
            if (offset == Geometry.SectorBytes - 1)
            {
                if (!WriteBlock(CurrentBlock, SectorData))
                    Log($"HD WRITE ERROR lba={CurrentBlock} !");
            }

        }

        private bool WriteBlock(int blockAddress, ByteStore sectorData)
        {
            long location = (long)blockAddress * Geometry!.SectorBytes;

            // Storage path: route through the host-supplied backend.
            // The legacy io_device fallback was dropped at port time.
            if (BlockWriteCallback != null)
            {
                try
                {
                    byte[] buf = sectorData.InternalArray.Length == sectorData.Length
                        ? sectorData.InternalArray
                        : sectorData.InternalArray[..sectorData.Length];
                    BlockWriteCallback(ControllerId, DeviceUnit, location, buf);
                    Log($"**** WRITE LBA={blockAddress} ***");
                    return true;
                }
                catch
                {
                    Logger.Log($"WRITE ERROR!  LBA={blockAddress}", Logger.LogLevel.Error);
                    return false;
                }
            }

            Logger.Log($"HD SEEK ERROR!  LBA={blockAddress}", Logger.LogLevel.Error);
            return false;
        }

        /// <summary>
        /// Decodes and executes the SCSI command currently held in the command buffer.
        /// </summary>
        public override void ExecuteCommand()
        {


            SCSICommands cmd = (SCSICommands)MainStore[0];
            _blockCheck.NewCommand();

            if (cmd != SCSICommands.Read6)
            {
                LogMasked(LogMask.Command, $"COMMAND[{ScsiLogNames.Of(cmd)}] : 0x{MainStore[0]:X2}, 0x{MainStore[1]:X2}, 0x{MainStore[2]:X2}, 0x{MainStore[3]:X2}, 0x{MainStore[4]:X2}, 0x{MainStore[5]:X2}");
            }

            switch (cmd)
            {
                case SCSICommands.TestUnitReady:
                    CommandTestUnitReady();
                    break;

                case SCSICommands.Read6:
                    StartBlock = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;

                    BlockCount = MainStore[4];  // TRANSFER LENGTH (the number of logical blocks to be read from the device)
                    if (BlockCount == 0)
                        BlockCount = 256;

                    byte control = MainStore[5];
                    Log($"command READ start=0x{StartBlock:X8} blocks=0x{BlockCount:X4} control=0x{control:X2}");

                    if (StartBlock > Geometry?.DiskSizeInBlocks)
                    {
                        SectorData = null;
                    }
                    else
                    {
                        SectorData = ReadBlock(StartBlock);
                    }

                    if (SectorData != null)
                    {
                        SendData(TargetStore.DiskData, BlockCount * Geometry!.SectorBytes);
                        CompleteWithStatus(SCSIStatus.Good);
                    }
                    else
                    {
                        CompleteWithStatus(SCSIStatus.CheckCondition);
                        StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
                    }
                    break;
                case SCSICommands.Write6:
                    StartBlock = (int)MainStore.ReadUInt24BigEndian(1) & 0x1fffff;
                    BlockCount = MainStore[4];
                    if (BlockCount == 0)
                        BlockCount = 256;

                    Log($"command WRITE start=0x{StartBlock:X8} blocks=0x{BlockCount:X4}");

                    // A read that failed left no buffer; the data would be thrown away.
                    SectorData ??= new ByteStore(Geometry!.SectorBytes);
                    ReceiveData(2, BlockCount * Geometry!.SectorBytes);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;


                case SCSICommands.Inquiry:
                    CommandInquiry();
                    break;

                case SCSICommands.RequestSense:
                    CommandRequestSense();
                    break;

                case SCSICommands.ModeSense6:
                    CommandModeSense();
                    break;
                case SCSICommands.StartStopUnit:
                    Log($"command {((MainStore[4] & 0x1) != 0 ? "START" : "STOP")} UNIT");
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.ReceiveDiagnosticResults:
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
                    if (size > pos)
                        size = pos;
                    SendData(0, size);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;
                }

                case SCSICommands.SendDiagnostic:
                {
                    Log("command SEND DIAGNOSTIC");
                    int size = MainStore.ReadUInt16BigEndian(3);
                    if ((MainStore[1] & 4) != 0)
                    {
                        // Self-test
                        CompleteWithStatus(SCSIStatus.Good);
                        break;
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
                    if (size > pos)
                        size = pos;
                    SendData(0, size);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;
                }

                case SCSICommands.ReadCapacity:
                    CommandReadCapacity();
                    break;
                case SCSICommands.Read10:
                    StartBlock = MainStore.ReadInt32BigEndian(2);
                    BlockCount = MainStore.ReadUInt16BigEndian(7);

                    Log($"command READ EXTENDED start=0x{StartBlock:X8} blocks=0x{BlockCount:X4}");

                    SectorData = ReadBlock(StartBlock);
                    if (SectorData != null)
                    {
                        SendData(TargetStore.DiskData, BlockCount * Geometry!.SectorBytes);
                        CompleteWithStatus(SCSIStatus.Good);
                    }
                    else
                    {
                        CompleteWithStatus(SCSIStatus.CheckCondition);
                        StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
                    }
                    break;

                case SCSICommands.Write10:
                    StartBlock = MainStore.ReadInt32BigEndian(2);
                    BlockCount = MainStore.ReadUInt16BigEndian(7);

                    Log($"command WRITE EXTENDED start=0x{StartBlock:X8} blocks=0x{BlockCount:X4}");

                    SectorData ??= new ByteStore(Geometry!.SectorBytes); // see WRITE (6)
                    ReceiveData(2, BlockCount * Geometry!.SectorBytes);
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.FormatUnit:
                    string scLog = "command FORMAT UNIT:";
                    scLog += (MainStore[1] & 0x80) != 0 ? " FMT-PINFO" : "";
                    scLog += (MainStore[1] & 0x40) != 0 ? " RTO_REQ" : "";
                    scLog += (MainStore[1] & 0x20) != 0 ? " LONG-LIST" : "";
                    scLog += (MainStore[1] & 0x10) != 0 ? " FMTDATA" : "";
                    scLog += (MainStore[1] & 0x08) != 0 ? " CMPLIST" : "";
                    Log(scLog);

                    if (Geometry != null)
                    {
                        ByteStore block = new ByteStore(Geometry.SectorBytes);

                        for (int cyl = 0; cyl < Geometry.Cylinders; cyl++)
                        {
                            for (int head = 0; head < Geometry.Heads; head++)
                            {
                                for (int sector = 0; sector < Geometry.SectorsPerTrack; sector++)
                                {
                                    WriteBlock(cyl * head * sector, block);
                                }
                            }
                        }
                    }
                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.ModeSelect6:
                    Log($"command MODE SELECT 6 length {MainStore[4]}");

                    // accept mode select parameter data
                    if (MainStore[4] != 0)
                        ReceiveData(2, MainStore[4]);

                    CompleteWithStatus(SCSIStatus.Good);
                    break;

                case SCSICommands.Verify10:
                    _blockCheck.StartVerify(Geometry!.SectorBytes);
                    break;

                case SCSICommands.ReassignBlocks:
                    _blockCheck.StartReassign();
                    break;

                default:
                    // Parent may handle this
                    LogMasked(LogMask.Unsupported, $"command {ScsiLogNames.Of(cmd)} [0x{MainStore[0]}] ***UNKNOWN***");
                    base.ExecuteCommand();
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



            MainStore.WriteUInt32BigEndian(0, (uint)Geometry!.DiskSizeInBlocks);
            MainStore.WriteUInt32BigEndian(4, Geometry.SectorBytes);

            SendData(0, 8);
            CompleteWithStatus(SCSIStatus.Good);
        }

        private void CommandTestUnitReady()
        {
            Log("command TEST UNIT READY");

            // Return GOOD if device has media/is ready, CHECK_CONDITION if not
            // This matches INQUIRY behavior: Device 0 (no media) returns 0x01, Device 1 (media) returns 0x00
            if (HasMedia())
            {
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
            }
        }

        private void CommandRequestSense()
        {
            int lun = GetLogicalUnit(MainStore[1] >> 5);
            byte allocationLength = MainStore[4]; // allocation length
            Log($"command REQUEST SENSE lun={lun} alloc_len={allocationLength}");

            // The extended sense, 18 bytes, or as many as the computer has room for. No room given
            // means four bytes: the rule of the first SCSI standard, X3.131-1986, which this drive
            // follows (its INQUIRY gives ANSI version 0). A real NDMICROP 1375 sent all 18, see the
            // trace at the top of SCSIHDDMicropolis.cs.
            //
            // The status is GOOD with or without a pack: CHECK CONDITION here would mean that the
            // sense itself could not be given (SCSI-2 8.2.14).
            SendSenseAndClear(allocationLength == 0 ? 4 : Math.Min((byte)18, allocationLength));
        }

        private void CommandInquiry()
        {
            int lun = GetLogicalUnit(MainStore[1] >> 5);
            Log($"command INQUIRY lun={lun} EVPD={MainStore[1] & 1} page={MainStore[2]} alloc=0x{MainStore[4]:X2} link=0x{MainStore[5]:X2}");


            int page = MainStore[2];
            int size = MainStore[4];

            switch (page)
            {
                case 0:
                    MainStore.Fill(0, 148, 0);

                    // vendor and product information must be padded with spaces
                    MainStore.Fill(8, 28, 0x20);

                    // CRITICAL: Do NOT echo LUN in byte 0!
                    // The working emulator returns identical INQUIRY data for all LUNs (emulator bug).
                    // SunOS uses this to detect phantom devices - identical responses get rejected as "not real".
                    // If we echo LUN (making responses different), SunOS thinks multiple LUNs are valid.
                    // Byte 0 = Device Type only (0x00 = disk)
                    MainStore[0] = 0x00;
                    MainStore[1] = 0x00; // media is not removable
                    MainStore[2] = 0x05; // device complies with SPC-3 standard
                    MainStore[3] = 0x01; // response data format = CCS
                    MainStore[4] = 52;   // additional length

                    if (InquiryData != null)
                    {
                        InquiryData.CopyData(8, 48, MainStore, 8);
                    }
                    // Else use default
                    else
                    {
                        Log("IDNT tag not found in chd metadata, using default inquiry data");

                        // Apple HD SC setup utility needs to see this
                        MainStore.WriteText(8, " SEAGATE");
                        MainStore.WriteText(16, "          ST225N");
                        MainStore.WriteText(32, "1.00");


                        // Byte 36-55: Vendor - Specific Information or Reserved

                        MainStore[36] = 0x00; // # of extents high
                        MainStore[37] = 0x08; // # of extents low
                        MainStore[38] = 0x00; // group 0 commands 0-1f
                        MainStore[39] = 0x99; // commands 0,3,4,7
                        MainStore[40] = 0xa0; // commands 8, a
                        MainStore[41] = 0x27; // commands 12,15,16,17
                        MainStore[42] = 0x34; // commands 1a,1b,1d
                        MainStore[43] = 0x01; // group 1 commands 20-3f
                        MainStore[44] = 0x04;
                        MainStore[45] = 0xa0;
                        MainStore[46] = 0x01;
                        MainStore[47] = 0x18;
                        MainStore[48] = 0x07; // group 7 commands e0-ff
                        MainStore[49] = 0x00;
                        MainStore[50] = 0xa0; // commands 8, a
                        MainStore[51] = 0x00;
                        MainStore[52] = 0x00;
                        MainStore[53] = 0xff; // end of list
                    }

                    if (size > 56)
                        size = 56;

                    SendData(0, size);

                    break;
            }

            // Return GOOD if device has media/is ready, CHECK_CONDITION if not
            // This allows the host to distinguish between device present with media (GOOD)
            // and device present without media (CHECK_CONDITION)
            // Note: Don't set sense data here - logs show REQUEST SENSE returns all zeros
            if (HasMedia())
            {
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
            }
        }


        private void CommandModeSense()
        {
            int lun = GetLogicalUnit(MainStore[1] >> 5);
            Log($"command MODE SENSE 6 lun={lun} page=0x{(MainStore[2] & 0x3f):X2} alloc=0x{MainStore[4]:X2} link=0x{MainStore[5]:X2}");

            if ((lun != 0) || (Geometry == null))
            {
                base.ReportUnsupportedUnit();
                return;
            }

            int page = MainStore[2] & 0x3f;
            int size = MainStore[4];
            int pos = 1;
            MainStore[pos++] = 0x00; // medium type
            MainStore[pos++] = 0x00; // WP, cache


            uint value = (uint)Geometry.DiskSizeInBlocks;

            MainStore[pos++] = 0x08; // Block descriptor length
            MainStore[pos++] = 0x00;
            MainStore.WriteUInt24BigEndian(pos, value);
            pos += 3;
            MainStore[pos++] = 0x00;
            MainStore.WriteUInt24BigEndian(pos, Geometry.SectorBytes);
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x00: // Unit attention parameters page (weird)
                        MainStore[pos++] = 0x80; // PS, page id
                        MainStore[pos++] = 0x02; // Page length
                        MainStore[pos++] = 0x00; // Meh
                        MainStore[pos++] = 0x00; // Double meh
                        break;

                    case 0x01: // read-write error recovery page
                        MainStore[pos++] = 0x01; // !PS, page id
                        MainStore[pos++] = 0x0a; // page length
                        MainStore[pos++] = 0; // various bits
                        MainStore[pos++] = 0; // read retry count
                        MainStore[pos++] = 0; // correction span
                        MainStore[pos++] = 0; // head offset count
                        MainStore[pos++] = 0; // data strobe offset count
                        MainStore[pos++] = 0; // reserved
                        MainStore[pos++] = 0; // write retry count
                        MainStore[pos++] = 0; // reserved
                        MainStore[pos++] = 0; // recovery time limit (msb)
                        MainStore[pos++] = 0; // recovery time limit (lsb)
                        break;

                    case 0x02: // disconnect-reconnect page
                        MainStore[pos++] = 0x02; // !PS, page id
                        MainStore[pos++] = 0x0e; // page length
                        MainStore[pos++] = 0; // buffer full ratio
                        MainStore[pos++] = 0; // buffer empty ratio
                        MainStore[pos++] = 0; // bus inactivity limit (msb)
                        MainStore[pos++] = 0; // bus inactivity limit (lsb)
                        MainStore[pos++] = 0; // disconnect time limit (msb)
                        MainStore[pos++] = 0; // disconnect time limit (lsb)
                        MainStore[pos++] = 0; // connect time limit (msb)
                        MainStore[pos++] = 0; // connect time limit (lsb)
                        MainStore[pos++] = 0; // maximum burst size (msb)
                        MainStore[pos++] = 0; // maximum burst size (lsb)
                        MainStore[pos++] = 0; // reserved
                        MainStore[pos++] = 0; // reserved
                        MainStore[pos++] = 0; // reserved
                        MainStore[pos++] = 0; // reserved
                        break;

                    case 0x03:
                    { // Format parameters page
                        MainStore[pos++] = 0x83; // PS, page id
                        MainStore[pos++] = 0x16; // Page length
                        MainStore.WriteUInt16BigEndian(pos, (ushort)(Geometry.Cylinders * Geometry.Heads)); // Track/zone
                        pos += 2;
                        MainStore[pos++] = 0x00; // Alt sect/zone
                        MainStore[pos++] = 0x00; // Alt sect/zone
                        MainStore[pos++] = 0x00; // Alt track/zone
                        MainStore[pos++] = 0x00; // Alt track/zone
                        MainStore[pos++] = 0x00; // Alt track/volume
                        MainStore[pos++] = 0x00; // Alt track/volume
                        MainStore.WriteUInt16BigEndian(pos, Geometry.SectorsPerTrack); // Sectors/track
                        pos += 2;
                        MainStore.WriteUInt16BigEndian(pos, Geometry.SectorBytes); // Bytes/sector
                        pos += 2;
                        MainStore[pos++] = 0x00; // Interleave
                        MainStore[pos++] = 0x00; // Interleave
                        MainStore[pos++] = 0x00; // Track skew
                        MainStore[pos++] = 0x00; // Track skew
                        MainStore[pos++] = 0x00; // Cylinder skew
                        MainStore[pos++] = 0x00; // Cylinder skew
                        MainStore[pos++] = 0x00; // Sectoring type
                        MainStore[pos++] = 0x00; // Reserved
                        MainStore[pos++] = 0x00; // Reserved
                        MainStore[pos++] = 0x00; // Reserved
                        break;
                    }

                    case 0x04:
                    { // Rigid drive geometry page
                        MainStore[pos++] = 0x84; // PS, page id
                        MainStore[pos++] = 0x16; // Page length
                        MainStore.WriteUInt24BigEndian(pos, Geometry.Cylinders); // Cylinders
                        pos += 3;
                        MainStore[pos++] = Geometry.Heads;              // Heads
                        MainStore[pos++] = 0x00;                    // Starting cylinder - write precomp
                        MainStore[pos++] = 0x00;                    // Starting cylinder - write precomp
                        MainStore[pos++] = 0x00;                    // Starting cylinder - write precomp
                        MainStore[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        MainStore[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        MainStore[pos++] = 0x00;                    // Starting cylinder - reduced write current
                        MainStore[pos++] = 0x00;                    // Drive step rate
                        MainStore[pos++] = 0x00;                    // Drive step rate
                        MainStore[pos++] = 0x00;                    // Landing zone cylinder
                        MainStore[pos++] = 0x00;                    // Landing zone cylinder
                        MainStore[pos++] = 0x00;                    // Landing zone cylinder
                        MainStore[pos++] = 0x00;                    // RPL
                        MainStore[pos++] = 0x00;                    // Rotational offset
                        MainStore[pos++] = 0x00;                    // Reserved
                        MainStore.WriteUInt16BigEndian(pos, 10000);          // Medium rotation rate
                        pos += 2;
                        MainStore[pos++] = 0x00;                    // Reserved
                        MainStore[pos++] = 0x00;                    // Reserved
                        break;
                    }

                    case 0x08: // caching page
                        MainStore[pos++] = 0x08; // !PS, page id
                        MainStore[pos++] = 0x0a; // page length
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        MainStore[pos++] = 0;
                        break;

                    case 0x30:
                    { // Apple firmware ID page
                        MainStore[pos++] = 0xb0; // cPS, page id
                        MainStore[pos++] = 0x16; // Page length
                        MainStore[pos++] = (byte)'A';
                        MainStore[pos++] = (byte)'P';
                        MainStore[pos++] = (byte)'P';
                        MainStore[pos++] = (byte)'L';
                        MainStore[pos++] = (byte)'E';
                        MainStore[pos++] = (byte)' ';
                        MainStore[pos++] = (byte)'C';
                        MainStore[pos++] = (byte)'O';
                        MainStore[pos++] = (byte)'M';
                        MainStore[pos++] = (byte)'P';
                        MainStore[pos++] = (byte)'U';
                        MainStore[pos++] = (byte)'T';
                        MainStore[pos++] = (byte)'E';
                        MainStore[pos++] = (byte)'R';
                        MainStore[pos++] = (byte)',';
                        MainStore[pos++] = (byte)' ';
                        MainStore[pos++] = (byte)'I';
                        MainStore[pos++] = (byte)'N';
                        MainStore[pos++] = (byte)'C';
                        MainStore[pos++] = (byte)' ';
                        MainStore[pos++] = (byte)' ';
                        MainStore[pos++] = (byte)' ';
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
                MainStore[0] = (byte)pos;
                if (pos > size)
                    pos = size;

                SendData(0, pos);
                CompleteWithStatus(SCSIStatus.Good);
            }
            else
            {
                CompleteWithStatus(SCSIStatus.CheckCondition);
                StoreSenseWithoutInformation(SenseKey.IllegalRequest, SCSIAdditionalSenseCodes.InvalidFieldInCdb);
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
