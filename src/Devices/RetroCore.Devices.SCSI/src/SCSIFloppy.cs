//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.SCSI;

namespace RetroCore.Devices.SCSI
{
    /// <summary>
    /// SCSI floppy device — a removable disk with flexible disk mode page (0x05)
    /// instead of rigid disk geometry page (0x04).
    /// Device type 0x00 with removable bit set.
    /// </summary>
    public class SCSIFloppy : SCSIConfigurableHDD
    {
        #region Constructors

        /// <summary>
        /// Constructs a SCSI floppy target, forcing the supplied configuration to a removable device.
        /// </summary>
        /// <param name="bus">The SCSI bus this device attaches to.</param>
        /// <param name="scsiId">The SCSI target id for this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        /// <param name="config">The device configuration carrying geometry and identity.</param>
        public SCSIFloppy(SCSIBus bus, byte scsiId, int clockspeed, SCSIDeviceConfig config)
            : base(bus, scsiId, clockspeed, EnsureRemovable(config))
        {
            device_name = $"SCSI-Floppy [{scsiId}]";
        }

        #endregion Constructors

        #region Protected methods

        /// <summary>
        /// Builds the INQUIRY response by delegating to the base device, then forces the removable bit in the response.
        /// </summary>
        /// <param name="lun">The logical unit number addressed by the command.</param>
        protected override void CommandInquiry(int lun)
        {
            // Call base to fill standard inquiry data
            base.CommandInquiry(lun);

            // Ensure removable bit is set in byte 1
            scsi_cmdbuf[1] = 0x80;
        }

        /// <summary>
        /// Builds the MODE SENSE response using the flexible disk page (<c>0x05</c>) in place of the rigid geometry page and completes the command.
        /// </summary>
        /// <param name="lun">The logical unit number addressed by the command.</param>
        protected override void CommandModeSense(int lun)
        {
            Log($"command MODE SENSE 6 (floppy) lun={lun} page=0x{(scsi_cmdbuf[2] & 0x3f):X2} alloc=0x{scsi_cmdbuf[4]:X2}");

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

            uint dsize = Config.DiskSizeInBlocks;

            // Block descriptor
            scsi_cmdbuf[pos++] = 0x08;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, dsize);
            pos += 3;
            scsi_cmdbuf[pos++] = 0x00;
            scsi_cmdbuf.put_u24be(pos, Config.SectorBytes);
            pos += 3;

            int pmax = page == 0x3f ? 0x3e : page;
            int pmin = page == 0x3f ? 0x00 : page;

            bool fail = false;
            for (int p = pmax; p >= pmin; p--)
            {
                switch (p)
                {
                    case 0x01: // Read-write error recovery page
                        scsi_cmdbuf[pos++] = 0x01;
                        scsi_cmdbuf[pos++] = 0x0a;
                        for (int i = 0; i < 10; i++) scsi_cmdbuf[pos++] = 0x00;
                        break;

                    case 0x05: // Flexible disk page (replaces rigid geometry 0x04)
                        pos = WriteModePage05(pos);
                        break;

                    case 0x04: // Skip rigid geometry for floppies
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

        #endregion Protected methods

        #region Private methods

        private int WriteModePage05(int pos)
        {
            // Flexible disk page (SPC page 0x05)
            scsi_cmdbuf[pos++] = 0x05; // page code
            scsi_cmdbuf[pos++] = 0x1e; // page length (30 bytes)

            // Transfer rate (250 kbit/s for HD floppy)
            scsi_cmdbuf.put_u16be(pos, 250);
            pos += 2;

            scsi_cmdbuf[pos++] = Config.Heads;                 // Number of heads
            scsi_cmdbuf[pos++] = (byte)Config.SectorsPerTrack;  // Sectors per track
            scsi_cmdbuf.put_u16be(pos, Config.SectorBytes);    // Bytes per sector
            pos += 2;
            scsi_cmdbuf.put_u16be(pos, Config.Cylinders);      // Number of cylinders
            pos += 2;

            // Remaining fields: zeros (write precomp, reduced current, step rate, etc.)
            for (int i = 0; i < 20; i++)
                scsi_cmdbuf[pos++] = 0x00;

            return pos;
        }

        private static SCSIDeviceConfig EnsureRemovable(SCSIDeviceConfig config)
        {
            config.Removable = true;
            config.DeviceType = SCSIDeviceType.HardDisk; // SCSI floppies use type 0x00
            return config;
        }

        #endregion Private methods

        // Known limitations / legacy preservation notes
        // -------------------------------------------------
        // * Floppy is a thin SCSIConfigurableHDD subclass — every command
        //   other than INQUIRY (removable bit) and MODE SENSE (flex-disk
        //   page 0x05 instead of rigid 0x04) inherits from the HDD path.
        // * Storage flows through ISCSIStorageBackend the same way as
        //   SCSIConfigurableHDD — there is no separate floppy backend.
        // * EnsureRemovable mutates the supplied config in-place (sets
        //   Removable=true and forces DeviceType=HardDisk). Pre-existing
        //   behaviour preserved verbatim from Emulated.HW.
    }
}
