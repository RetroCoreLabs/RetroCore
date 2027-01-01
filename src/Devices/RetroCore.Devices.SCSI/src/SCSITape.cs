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

using Buffer = RetroCore.Buses.SCSI.Buffer;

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
        simh_tape_image_device m_image; // tape image

        uint m_sequence_counter; // tape image identifier
        bool m_has_tape; // is tape image file available; cached value of m_image.get_file()
        bool m_tape_changed; // should we report medium changed next time we receive command
        uint m_fixed_block_len; // fixed-length block length

        // state for READ and WRITE — uses ArrayPool to avoid allocations on hot path
        uint m_rw_buf_size; // size of read/write buffer
        byte[] m_rw_buf; // read/write buffer (rented from ArrayPool)

        bool m_rw_pending; // should we try to read/write additional blocks
        uint m_rw_len; // length of valid data in read/write buffer
        uint m_rw_blocks_num; // number of blocks read/written so far
        uint m_rw_req_blocks_num; // requested number of blocks to read/write
        uint m_rw_req_block_len; // requested block length
        bool m_rw_fixed_blocks; // should we read/write many fixed-length blocks instead of 1 variable-length block
        bool m_r_suppress_bad_len; // should we suppress indicating incorrect length for read blocks
        uint m_rw_residue_unit = 1; // bytes per residue count: the block length when a fixed-block-only drive took a byte-count READ, else 1

        // state for MODE SELECT
        Buffer m_pl_buf = new Buffer(256); // parameter list buffer
        uint m_pl_len; // length of valid data in parameter list buffer

        uint TAPE_DEFAULT_FIXED_BLOCK_LEN = 512;

        #endregion Fields

        #region Constructors

        /// <summary>
        /// Creates a SCSI tape drive target attached to the given bus.
        /// </summary>
        /// <param name="bus">The SCSI bus this target is attached to.</param>
        /// <param name="scsi_id">The SCSI target id of this device.</param>
        /// <param name="clockspeed">The device clock speed in Hz.</param>
        public SCSITape(SCSIBus bus, byte scsi_id, int clockspeed) : base(bus, scsi_id, clockspeed)
        {
            base.device_name = $"SCSI-Tape [{scsi_id}]";

            this.m_image = new simh_tape_image_device();
            m_sequence_counter = 0;
            m_has_tape = false;
            m_tape_changed = false;

            m_fixed_block_len = TAPE_DEFAULT_FIXED_BLOCK_LEN;
            m_rw_buf_size = 65536; // 64KB — large enough for any tape block
            m_rw_buf = ArrayPool<byte>.Shared.Rent((int)m_rw_buf_size);

            SetLogFilter(LogMask.LOG_COMMAND);

            DeviceReset();
        }

        /// <summary>
        /// Constructor with optional config for identity customization.
        /// When config is provided, INQUIRY uses its Vendor/Product/Revision strings.
        /// </summary>
        public SCSITape(SCSIBus bus, byte scsi_id, int clockspeed, SCSIDeviceConfig config)
            : this(bus, scsi_id, clockspeed)
        {
            _config = config;
            if (_config.SectorBytes > 0)
                m_fixed_block_len = _config.SectorBytes;
            if (_config.DensityCode != 0)
                m_image.get_file().set_density_code(_config.DensityCode);
        }

        #endregion Constructors

        #region Public methods — Tape loading

        /// <summary>
        /// Load tape image from a directory path (TME split-file format).
        /// Called when StorageManager mounts a directory to this device.
        /// </summary>
        public bool LoadTapeDirectory(string directoryPath)
        {
            bool result = m_image.LoadDirectory(directoryPath);
            if (result)
            {
                m_sequence_counter = m_image.sequence_counter();
                m_has_tape = true;
                m_tape_changed = true;
                Log($"Tape loaded from {directoryPath} ({m_image.get_file().SegmentCount} segments)");
            }
            return result;
        }

        /// <summary>
        /// The tape in the drive. It holds its file open until it is disposed.
        /// </summary>
        internal tape_file LoadedTape => m_image.get_file();

        /// <summary>
        /// Try to load tape from StorageManager mount path.
        /// Called automatically when the device detects a mounted path via DeviceInfoCallback.
        /// </summary>
        public bool TryLoadFromStorageManager()
        {
            if (m_has_tape) return true; // Already loaded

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
            bool result = m_image.Load(info.FilePath);
            if (result)
            {
                m_sequence_counter = m_image.sequence_counter();
                m_has_tape = true;
                m_tape_changed = true;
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

            m_sequence_counter = m_image.sequence_counter();
            // Preserve m_has_tape if tape is already loaded — SCSI bus reset should NOT
            // make a mounted tape disappear. The Sun-3 PROM issues bus reset then immediately
            // sends TUR. If we clear m_has_tape, TUR returns NO MEDIUM, triggering a 22-second
            // spin-up delay loop in the PROM (st_open at 0x0FEF91F4).
            if (!m_has_tape)
                m_has_tape = m_image.get_file()?.IsLoaded ?? false;
            m_tape_changed = false;
            m_fixed_block_len = TAPE_DEFAULT_FIXED_BLOCK_LEN;
            m_rw_pending = false;

        }




        /// <summary>
        /// Decodes and executes the current SCSI command for the tape drive.
        /// </summary>
        public override void scsi_command()
        {
            // Lazy-load tape from StorageManager on first command
            if (!m_has_tape)
                TryLoadFromStorageManager();

            SCSICommands cmd = (SCSICommands)scsi_cmdbuf[0];

            if (cmd != SCSICommands.SC_READ_6)
            {
                Log($"COMMAND: 0x{scsi_cmdbuf[0]:X2}, 0x{scsi_cmdbuf[1]:X2}, 0x{scsi_cmdbuf[2]:X2}, 0x{scsi_cmdbuf[3]:X2}, 0x{scsi_cmdbuf[4]:X2}, 0x{scsi_cmdbuf[5]:X2}");
            }

            ForgetOldSense();

            byte lun = (byte)get_lun(scsi_cmdbuf[1] >> 5);

            switch (cmd)
            {
                case SCSICommands.SC_INQUIRY:
                    handle_inquiry(lun);
                    return;
                case SCSICommands.SC_REQUEST_SENSE:
                    if (_config != null && _config.DriveStatusInSense) AddDriveStatus(_config.WriteProtected);
                    handle_request_sense(lun);
                    return;
                default:
                    // will be handled below
                    break;
            }

            if (m_sequence_counter != m_image.sequence_counter())
            { // tape just changed
                m_sequence_counter = m_image.sequence_counter();
                bool had_tape = m_has_tape;
                m_has_tape = m_image.get_file()?.IsLoaded ?? false;
                m_tape_changed = true;
                m_rw_pending = false;
                if (had_tape)
                { // we report no tape to let initiator know old tape has been removed
                    Log($"command {cmd} (ignored)");
                    report_no_medium();
                    return;
                }
            }
            if (m_tape_changed)
            { // tape changed earlier — clear flag but DON'T report UNIT ATTENTION.
              // The Sun-2/Sun-3 PROMs don't handle sense key 6 (UNIT ATTENTION)
              // during boot and treat it as "device not found". The Sun-2 WSL
              // emulator never reports medium changed — it just returns GOOD.
              // Real tape drives report UNIT ATTENTION once, then GOOD on retry.
              // Since the PROM doesn't retry after UNIT ATTENTION, skip it.
                m_tape_changed = false;
                Log($"command {cmd}: tape changed, clearing flag (no UNIT ATTENTION)");
            }
            // Sun-3 PROM puts the SCSI target ID in the CDB LUN field (SCSI-1 convention).
            // As a single-LUN device, ignore the CDB LUN and always use LUN 0.
            // Do NOT reject — the PROM expects commands to succeed regardless of CDB LUN.


            switch (cmd)
            {

                case SCSICommands.SC_MODE_SELECT_6: handle_mode_select_6(); return;
                case SCSICommands.SC_MODE_SENSE_6: handle_mode_sense_6(); return;
                case SCSICommands.SC_SEND_DIAGNOSTIC: handle_send_diagnostic(); return;
                case SCSICommands.SC_TEST_UNIT_READY: handle_test_unit_ready(); return;
                case SCSICommands.SC_PREVENT_ALLOW_MEDIUM_REMOVAL: handle_prevent_allow_medium_removal(); return;
                case SCSICommands.SC_ERASE: handle_erase(); return;
                case SCSICommands.SC_LOAD_UNLOAD: handle_load_unload(); return;
                case SCSICommands.SC_LOCATE: handle_locate(); return;
                case SCSICommands.SC_READ_6: handle_read_6(); return;
                case SCSICommands.SC_READ_BLOCK_LIMITS: handle_read_block_limits(); return;
                case SCSICommands.SC_READ_POSITION: handle_read_position(); return;
                case SCSICommands.SC_RELEASE_UNIT: handle_release_unit(); return;
                case SCSICommands.SC_RESERVE_UNIT: handle_reserve_unit(); return;
                case SCSICommands.SC_REWIND: handle_rewind(); return;
                case SCSICommands.SC_SPACE: handle_space(); return;
                case SCSICommands.SC_WRITE_6: handle_write_6(); return;
                case SCSICommands.SC_WRITE_FILEMARKS: handle_write_filemarks(); return;
                // TODO: support more optional commands
                case SCSICommands.SC_CHANGE_DEFINITION:
                case SCSICommands.SC_COMPARE:
                case SCSICommands.SC_COPY:
                case SCSICommands.SC_COPY_AND_VERIFY:
                case SCSICommands.SC_LOG_SELECT:
                case SCSICommands.SC_LOG_SENSE:
                case SCSICommands.SC_MODE_SELECT_10:
                case SCSICommands.SC_MODE_SENSE_10:
                case SCSICommands.SC_READ_BUFFER:
                case SCSICommands.SC_READ_REVERSE:
                case SCSICommands.SC_RECEIVE_DIAGNOSTIC_RESULTS:
                case SCSICommands.SC_RECOVER_BUFFERED_DATA:
                case SCSICommands.SC_VERIFY_6:
                case SCSICommands.SC_WRITE_BUFFER:
                default:
                    // Parent may handle this
                    Log($"command {cmd} [0x{scsi_cmdbuf[0]}] ***UNKNOWN***");
                    base.scsi_command();
                    break;
            }
        }


        // Bytes 8 and 9 of the sense data, see SCSIDeviceConfig.DriveStatusInSense. They tell the state of now, not of the
        // last error, except the file mark, which is the same bit as in byte 2.
        private void AddDriveStatus(bool isWriteProtected)
        {
            const byte NoCartridge = 0x40, WriteProtected = 0x10, FileMark = 0x01, BeginningOfTape = 0x08;
            bool isAtStart = m_has_tape && m_image.get_file().read_position().status == tape_status.BOM;
            bool isFileMark = (scsi_sense_buffer[2] & 0x80) != 0;
            scsi_sense_buffer[8] = (byte)((m_has_tape ? 0 : NoCartridge) | (isWriteProtected ? WriteProtected : 0) | (isFileMark ? FileMark : 0));
            scsi_sense_buffer[9] = isAtStart ? BeginningOfTape : (byte)0;
        }

        /// <summary>
        /// Get a byte of data from the "pos"ition in the read buffer
        /// </summary>
        /// <param name="id"></param>
        /// <param name="pos"></param>
        /// <returns></returns>
        public override byte scsi_get_data(SBUF id, int pos)
        {
            byte data = 0;
            switch (id)
            {
                // we're handling READ(6); pos = 0 .. (m_rw_req_blocks_num * m_rw_req_block_len - 1)
                case SBUF.TAPE_RW_BUF_ID:
                {
                    int relative_pos = (int)(pos % m_rw_req_block_len);
                    if (m_rw_pending && relative_pos == 0)
                    { // we need to fill buffer by reading another block
                        Debug.Assert(m_rw_len == 0);
                        continue_handling_read_6();
                    }
                    if (m_rw_len == 0) // buffer is still empty, so reading block failed; condition has already been reported; all we can do here is pretend to read 0 from buffer
                        break;

                    m_rw_len--;
                    data = m_rw_buf[relative_pos];
                }
                break;
                default:
                    data = base.scsi_get_data(id, pos);
                    break;
            }

            LogMasked(LogMask.LOG_DATA, $"tape: scsi_get_data, id: {id} pos:{pos} data:0x{data:X2} {data2char(data)}");
            return data;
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


            switch (id)
            {
                // we're handling WRITE(6); pos == 0 .. (m_rw_req_blocks_num * m_rw_req_block_len - 1)
                case SBUF.TAPE_RW_BUF_ID:
                {
                    if (m_rw_len == m_rw_req_block_len) // buffer is still full, so writing block failed; condition has already been reported; all we can do is pretend to write to buffer
                        return;

                    int relative_pos = (int)(pos % m_rw_req_block_len);
                    m_rw_buf[relative_pos] = data;
                    m_rw_len++;
                    if (m_rw_pending && relative_pos == m_rw_req_block_len - 1)
                    { // we need to empty buffer by writing another block
                        Debug.Assert(m_rw_len == m_rw_req_block_len);
                        continue_handling_write_6();
                    }
                    return;
                }
                // we're handling MODE SELECT(6); pos == 0 .. (m_pl_len - 1)
                case SBUF.TAPE_PL_BUF_ID:
                    m_pl_buf[pos] = data;
                    if (pos == m_pl_len - 1)
                        continue_handling_mode_select_6();
                    return;

                default:
                    base.scsi_put_data(id, pos, data); return;
            }
        }


        //////////////////////////////////////////////////////////////////////////////

        // command handling


        private void handle_inquiry(byte lun)
        {


            bool vpd_enable = (scsi_cmdbuf[1] & 0x01) != 0; // should we respond with vital product data
            byte page_code = scsi_cmdbuf[2];
            byte alloc_len = scsi_cmdbuf[4]; // allocation length

            Log($"command INQUIRY lun={lun} vpd_enable={vpd_enable} page_code=0x{page_code:X2} alloc_len={alloc_len}");

            if ((scsi_cmdbuf[1] & 0x1e) != 0 || scsi_cmdbuf[3] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (vpd_enable || page_code != 0) // error: we don't support vital product data or pages other than 0
            {
                report_bad_cdb_field();
                return;
            }

            //assert(sizeof(scsi_cmdbuf) >= 36);
            scsi_cmdbuf.fill(0, 36, 0);

            // Always report as tape (type 1). The Sun PROM encodes the SCSI target ID
            // in the CDB LUN field (SCSI-1 convention), so lun != 0 for target 4.
            // As a single-LUN device, always respond on whatever LUN is addressed.
            scsi_cmdbuf[0] = 0x01; // peripheral device type = 1 (sequential/tape)
            scsi_cmdbuf[1] = 0x80; // we support removing tape
            scsi_cmdbuf[2] = (_config != null) ? _config.ScsiVersion : (byte)0x02;
            scsi_cmdbuf[3] = (_config != null) ? _config.ResponseFormat : (byte)0x02;
            scsi_cmdbuf[4] = 32; // additional length

            if (_config != null)
            {
                scsi_cmdbuf.setText(8, _config.Vendor);
                scsi_cmdbuf.setText(16, _config.Product);
                scsi_cmdbuf.setText(32, _config.Revision);
            }
            else
            {
                scsi_cmdbuf.setText(8, "RETRO");
                scsi_cmdbuf.setText(16, "SCSI tape drive");
                scsi_cmdbuf.setText(32, "1.00");
            }

            for (int i = 8; i < 36; i++)
            {
                if (scsi_cmdbuf[i] == 0)
                    scsi_cmdbuf[i] = (byte)' '; // pad strings with spaces
            }

            scsi_data_in(0, alloc_len);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_mode_select_6() // mandatory; SCSI-2 sections 8.2.8, 8.3.3, 10.3.3
        {
            bool page_format = (scsi_cmdbuf[1] & 0x10) != 0; // ignored; we always treat pages according to SCSI-2
            bool save_pages = (scsi_cmdbuf[1] & 0x01) != 0;
            byte pl_len = scsi_cmdbuf[4]; // parameter list length

            LOG($"command MODE SELECT(6) page_format={page_format} save_pages={save_pages} pl_len={pl_len}");


            if (((scsi_cmdbuf[1] & 0x0e) != 0) || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0) // error: reserved bits set
            { report_bad_cdb_field(); return; }

            if (save_pages) // error: we don't support saving pages
            { report_bad_cdb_field(); return; }

            if (pl_len == 0) // success: we have nothing to do
            { scsi_status_complete(SCSIStatus.SS_GOOD); return; }

            m_pl_len = pl_len;
            scsi_data_out((byte)SBUF.TAPE_PL_BUF_ID, pl_len);
            // we continue in continue_handling_mode_select_6 through scsi_put_data
        }

        void continue_handling_mode_select_6()
        {

            // this function is called by scsi_put_data when parameter list buffer is filled
            if (m_pl_len < 4) // error: truncated header
            { report_bad_pl_len(); return; }

            byte buf_mode = (byte)((m_pl_buf[2] & 0x70) >> 4); // ignored; we don't support buffering
            byte speed = (byte)(m_pl_buf[2] & 0x0f); // ignored; we're always fast
            byte bd_len = m_pl_buf[3]; // block descriptor length

            LOG($"    buf_mode=0x{buf_mode:X2} speed=0x{speed:X2} bd_len={bd_len}");



            if (m_pl_len < 4 + bd_len) // error: truncated block descriptor
            { report_bad_pl_len(); return; }

            if (bd_len != 0 && bd_len != 8) // error: we don't accept more than 1 block descriptor
            { report_bad_pl_field(); return; }

            if (bd_len == 8)
            { // 1 block descriptor
                byte density_code = m_pl_buf[4];
                uint blocks_num = m_pl_buf.get_u24be(5); // number of blocks
                uint block_len = m_pl_buf.get_u24be(9); // block length

                LOG($"    density_code=0x{density_code:X2} blocks_num={blocks_num} block_len={block_len}");

                // Accept density code (store but don't reject — Sun PROMs send non-zero)
                // Accept blocks_num (ignore — we don't limit by block count)
                if (block_len == 0)
                    block_len = m_fixed_block_len; // keep current if not specified

                m_fixed_block_len = block_len;
                if (m_fixed_block_len > m_rw_buf_size)
                {
                    if (m_fixed_block_len > m_rw_buf_size)
                    {
                        ArrayPool<byte>.Shared.Return(m_rw_buf);
                        m_rw_buf_size = m_fixed_block_len;
                        m_rw_buf = ArrayPool<byte>.Shared.Rent((int)m_rw_buf_size);
                    }
                }
            }
            uint page_num = 0;
            int page_pos = (int)(4 + bd_len);

            while (page_pos < m_pl_len)
            { // we accept any number of pages
                if (m_pl_len < page_pos + 2)
                {
                    // SCSI-1 (ANSI X3.131-1986) does not standardize 2-byte mode pages —
                    // anything past the block descriptors is vendor-unique. Sun PROMs/
                    // SunOS st(4) send a 13-byte list (4 header + 8 BD + 1 trailing byte);
                    // accept and ignore trailing bytes that can't form a SCSI-2 page header.
                    break;
                }

                SCSIModeSelectSense page_code = (SCSIModeSelectSense)(m_pl_buf[page_pos] & 0x3f);
                byte page_len = m_pl_buf[page_pos + 1];

                LOG($"    page_num={page_num} page_code={page_code} page_len={page_len}");


                if (m_pl_len < page_pos + 2 + page_len) // error: truncated page
                {
                    report_bad_pl_len();
                    return;
                }

                switch (page_code)
                {
                    case SCSIModeSelectSense.SPC_MEDIUM_PARTITION_PAGE_1:
                    { // TODO: test more software and see if these pages need to be accommodated
                        if (page_len < 6 || (page_len % 2) != 0) // error: malformed page
                        {
                            report_bad_pl_field();
                            return;
                        }


                        byte map = m_pl_buf[page_pos + 2]; // "maximum additional partitions"
                        byte apd = m_pl_buf[page_pos + 3]; // "additional partitions defined"
                        bool fdp = (m_pl_buf[page_pos + 4] & 0x80) != 0; // "fixed data partitions"
                        bool sdp = (m_pl_buf[page_pos + 4] & 0x40) != 0; // "select data partitions"
                        bool idp = (m_pl_buf[page_pos + 4] & 0x20) != 0; // "initiator-defined partitions"
                        byte psum = (byte)((m_pl_buf[page_pos + 4] & 0x18) >> 3); // "partition size unit of measure"
                        byte mfr = (byte)m_pl_buf[page_pos + 5]; // "medium format recognition"

                        //LOG("        map=%d apd=%d fdp=%d sdp=%d idp=%d psum=0x%x mfr=0x%02x\n", map, apd, fdp, sdp, idp, psum, mfr);

                        int psd_num = 0; // partition size descriptor number
                        int psd_pos = 8; // partition size descriptor position
                        while (psd_pos < page_len)
                        {
                            ushort ps = m_pl_buf.get_u16be(page_pos + psd_pos); // "partition size"

                            LOG($"        psd_num={psd_num} ps={ps}");

                            psd_num++;
                            psd_pos += 2;
                        }
                        break;
                    }
                    default:
                        LOG("        *** BAD PAGE\n");
                        break;

                }
                page_num++;
                page_pos += 2 + page_len;
            }
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_mode_sense_6() // mandatory; SCSI-2 sections 8.2.10, 8.3.3, 10.3.3
        {
            bool bd_disable = (scsi_cmdbuf[1] & 0x80) != 0; // should we not respond with block descriptor
            byte page_control = (byte)(scsi_cmdbuf[2] >> 6);
            byte page_code = (byte)(scsi_cmdbuf[2] & 0x3f);

            //LOG("command MODE SENSE(6) bd_disable=%d page_control=0x%02x page_code=0x%02x\n", bd_disable, page_control, page_code);

            if ((scsi_cmdbuf[1] & 0x17) != 0 || scsi_cmdbuf[3] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            if (page_code != 0 && page_code != (byte)SCSIModeSelectSense.SPC_RETURN_ALL_MODE_PAGES) // error: we don't support pages other than 0
            {
                report_bad_cdb_field();
                return;
            }

            // TODO: support more pages, such as SPC_DATA_COMPRESSION_PAGE, and SPC_DEVICE_CONFIGURATION_PAGE with BIS bit set to indicate we support reporting block addresses in response to READ POSITION
            if (page_control == (byte)SCSIModeSense.SPC_SAVED_VALUES) // error: we don't support saving parameters
            {

                report_no_saving_params();
                return;
            }

            byte alloc_len = scsi_cmdbuf[4]; // allocation length
            byte resp_len = (byte)(bd_disable ? 4 : 12); // response length

            Debug.Assert(scsi_cmdbuf.Length >= resp_len);


            scsi_cmdbuf.fill(0, resp_len, 0);

            scsi_cmdbuf[0] = (byte)(resp_len - 1); // mode data length does not include itself, per SCSI-2 section 8.3.3
            scsi_cmdbuf[2] = (byte)((m_has_tape && m_image.get_file().is_read_only()) ? 0x80 : 0); // device-specific parameter
            scsi_cmdbuf[3] = (byte)(bd_disable ? 0 : 8); // block descriptor length
            if (!bd_disable)
            { // respond with block descriptor
                scsi_cmdbuf[4] = (byte)(m_has_tape ? m_image.get_file().get_density_code() : 0); // density code
                scsi_cmdbuf.put_u24be(9, m_fixed_block_len); // block length
            }
            scsi_data_in(SBUF.SBUF_MAIN, Math.Min(alloc_len, resp_len));
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_send_diagnostic() // mandatory; SCSI-2 section 8.2.15
        {
            bool page_format = (scsi_cmdbuf[1] & 0x10) != 0;
            bool self_test = (scsi_cmdbuf[1] & 0x04) != 0;
            bool device_offline = (scsi_cmdbuf[1] & 0x02) != 0;
            bool unit_offline = (scsi_cmdbuf[1] & 0x01) != 0;
            ushort pl_len = scsi_cmdbuf.get_u16be(3); // parameter list length

            LOG($"command SEND DIAGNOSTIC page_format={page_format} self_test={self_test} device_offline={device_offline} unit_offline={unit_offline} pl_len={pl_len}");

            if ((scsi_cmdbuf[1] & 0x08) != 0 || scsi_cmdbuf[2] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (pl_len != 0) // error: we don't support any parameters
            {
                report_bad_cdb_field();
                return;
            }
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_test_unit_ready() // mandatory; SCSI-2 section 8.2.16
        {

            LOG("command TEST UNIT READY");
            if ((scsi_cmdbuf[1] & 0x1f) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
                return;
            }
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_prevent_allow_medium_removal() // optional; SCSI-2 section 9.2.4
        {

            bool prevent = (scsi_cmdbuf[4] & 0x01) != 0; // should we prevent or allow removing tape

            //LOG("command %s MEDIUM REMOVAL\n", prevent ? "PREVENT" : "ALLOW");

            if ((scsi_cmdbuf[1] & 0x1f) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || (scsi_cmdbuf[4] & 0xfe) != 0) // error: reserved bits set
            { report_bad_cdb_field(); return; }

            if (prevent)
            {
                if (!m_has_tape) // error: no tape
                { report_no_medium(); return; }

                // TODO: prevent removing tape, once MAME supports it
                scsi_status_complete(SCSIStatus.SS_GOOD); return;
            }
            else
            { // allow
              // TODO: allow removing tape, once MAME supports it
                scsi_status_complete(SCSIStatus.SS_GOOD); return;
            }
        }

        void handle_erase() // mandatory; SCSI-2 section 10.2.1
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

        void handle_load_unload() // optional; SCSI-2 section 10.2.2
        {
            bool immed = (scsi_cmdbuf[1] & 0x01) != 0; // ignored; we don't support buffering
            bool eom = (scsi_cmdbuf[4] & 0x04) != 0; // should we rewind to EOM instead of BOM on unload
            bool retension = (scsi_cmdbuf[4] & 0x02) != 0; // ignored; we're always tense
            bool load = (scsi_cmdbuf[4] & 0x01) != 0; // should we load or unload tape

            //LOG("command %s immed=%d eom=%d retension=%d\n", load ? "LOAD" : "UNLOAD", immed, eom, retension);

            if ((scsi_cmdbuf[1] & 0x1e) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || (scsi_cmdbuf[4] & 0xf8) != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (load && eom) // error: invalid combination of command options
            {
                report_bad_cdb_field();
                return;
            }


            if (load)
            {
                if (!m_has_tape) // error: no tape
                {
                    report_no_medium();
                    return;
                }

                m_image.get_file().rewind(false);
                scsi_status_complete(SCSIStatus.SS_GOOD);
                return;
            }
            else
            { // unload
                if (m_has_tape) // rewind tape if it's there
                    m_image.get_file().rewind(eom);
                scsi_status_complete(SCSIStatus.SS_GOOD);
                return;
            }
        }

        void handle_locate() // optional; SCSI-2 section 10.2.3
        {

            bool block_addr_type = (scsi_cmdbuf[1] & 0x04) != 0; // ignored; we always use logical block addresses
            bool change_partition = (scsi_cmdbuf[1] & 0x02) != 0;
            bool immed = (scsi_cmdbuf[1] & 0x01) != 0; // ignored; we don't support buffering
            uint req_block_addr = (uint)scsi_cmdbuf.get_u32be(3); // requested block address to locate
            byte partition = scsi_cmdbuf[8];

            //LOG("command LOCATE block_addr_type=%d change_partition=%d immed=%d req_block_addr=%d partition=0x%02x\n", block_addr_type, change_partition, immed, req_block_addr, partition);

            if ((scsi_cmdbuf[1] & 0x18) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[7] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (change_partition) // error: we don't support partitions other than 0
            {
                report_bad_cdb_field();
                return;
            }


            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
                return;
            }

            try
            {
                var status = m_image.get_file().locate_block(req_block_addr);
                switch (status)
                {
                    case tape_status.OK: // success: we located requested block
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                        return;

                    case tape_status.EOD: // error: we reached EOD
                    case tape_status.EOD_EW: // error: we reached EOD and we're also between EW and EOM
                        report_eod(0, status == tape_status.EOD_EW);
                        return;

                    case tape_status.EOM: // error: we reached EOM
                        report_eom(false);
                        return;

                    default:
                        Debug.Assert(false);
                        break;
                }
            }
            catch (System.Exception e)
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_locate:{e.Message}", Logger.LogLevel.Error);
                report_read_failure();
                return;
            }

        }

        void handle_read_6() // mandatory; SCSI-2 section 10.2.4
        {
            bool suppress = (scsi_cmdbuf[1] & 0x02) != 0; // should we suppress indicating incorrect length
            bool fixed_len = (scsi_cmdbuf[1] & 0x01) != 0; // should we read many fixed-length blocks instead of 1 variable-length block
            uint req_items_num = scsi_cmdbuf.get_u24be(2); // requested number of blocks or bytes to read; "transfer length"


            LOG($"command READ(6) suppress={suppress} fixed={fixed_len} req_items_num={req_items_num}");

            if ((scsi_cmdbuf[1] & 0x1c) != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            if (fixed_len && suppress) // error: invalid combination of command options
            {
                report_bad_cdb_field();
                return;
            }

            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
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
            m_rw_residue_unit = 1;
            if (!fixed_len && _config != null && _config.FixedBlockOnly)
            {
                if (req_items_num % m_fixed_block_len != 0)
                {
                    report_bad_cdb_field();
                    return;
                }
                req_items_num /= m_fixed_block_len;
                fixed_len = true;
                m_rw_residue_unit = m_fixed_block_len; // the host asked in bytes; report residue in bytes
            }

            if (req_items_num == 0) // success: we have nothing to do
            {
                scsi_status_complete(SCSIStatus.SS_GOOD);
                return;
            }

            if (!fixed_len && req_items_num > m_rw_buf_size)
            {
                ArrayPool<byte>.Shared.Return(m_rw_buf);
                m_rw_buf_size = req_items_num;
                m_rw_buf = ArrayPool<byte>.Shared.Rent((int)m_rw_buf_size);
            }
            m_rw_pending = true;
            m_rw_len = 0;
            m_rw_blocks_num = 0;
            m_rw_req_blocks_num = fixed_len ? req_items_num : 1;
            m_rw_req_block_len = fixed_len ? m_fixed_block_len : req_items_num;
            m_rw_fixed_blocks = fixed_len;
            m_r_suppress_bad_len = suppress;

            Debug.Assert(m_rw_req_block_len <= m_rw_buf_size);

            scsi_data_in(SBUF.TAPE_RW_BUF_ID, (int)(m_rw_req_blocks_num * m_rw_req_block_len));
            // we continue in continue_handling_read_6 through scsi_get_data
        }

        void continue_handling_read_6()
        {
            // this function is called by scsi_get_data every time read/write buffer is emptied
            Debug.Assert(m_has_tape);
            Debug.Assert(m_rw_len == 0);



            try
            {
                // Read one block from tape. Use m_rw_req_block_len (not m_rw_buf_size) so
                // split-file segments return fixed-size chunks matching the SCSI block size.
                // For CPTP, records are pre-sized so this limits correctly too.
                // A fixed-block-only drive reads its block stream (record sizes in the image are
                // how it was dumped, not structure on the medium); other drives read one record.
                var result = (m_rw_fixed_blocks && _config != null && _config.FixedBlockOnly)
                    ? m_image.get_file().read_fixed_block(m_rw_buf, m_rw_req_block_len)
                    : m_image.get_file().read_block(m_rw_buf, m_rw_req_block_len);
                tape_status status = result.Item1;
                uint block_len = result.Item2;

                switch (status)
                {
                    case tape_status.OK:
                    { // success: we read another block
                        bool over = block_len > m_rw_req_block_len;
                        bool under = block_len < m_rw_req_block_len;

                        if (under && !m_r_suppress_bad_len)
                        {
                            // SCSI spec: underlength variable-length READ transfers the
                            // actual data, then reports CHECK CONDITION with ILI (Incorrect
                            // Length Indicator) and sense key NO_SENSE. The data IS valid —
                            // the record was just shorter than requested. The info field
                            // contains the residual (requested - actual), signed.
                            // The Sun-3 PROM boot block reads 32 bytes from a 32KB record
                            // to check the a.out header — it expects to get the data even
                            // though the lengths don't match.
                            m_rw_len = block_len; // transfer actual data to host
                            m_rw_pending = false;
                            report_bad_len(false, (int)(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) * m_rw_residue_unit : (m_rw_req_block_len - block_len)));
                            return;
                        }

                        if (over)
                        { // overlength: record bigger than buffer — data truncated, error
                            m_rw_pending = false;
                            report_bad_len(true, (int)(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) * m_rw_residue_unit : (m_rw_req_block_len - block_len)));
                            return;
                        }

                        if (under && m_r_suppress_bad_len) LOG("    *** UNDERLENGTH");

                        m_rw_len = block_len;
                        m_rw_blocks_num++;
                        if (m_rw_blocks_num == m_rw_req_blocks_num)
                        { // success: we're done
                            m_rw_pending = false;
                            scsi_status_complete(SCSIStatus.SS_GOOD);
                            return;
                        }
                        return; // we should read some more blocks
                    }
                    case tape_status.FILEMARK: // error: we reached filemark
                    case tape_status.FILEMARK_EW: // error: we reached filemark and we're also between EW and EOM
                        m_rw_pending = false;
                        Debug.Assert(block_len == 0);
                        report_filemark((int)(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) * m_rw_residue_unit : m_rw_req_block_len), status == tape_status.FILEMARK_EW);
                        return;

                    case tape_status.EOD: // error: we reached EOD
                    case tape_status.EOD_EW: // error: we reached EOD and we're also between EW and EOM
                        m_rw_pending = false;
                        Debug.Assert(block_len == 0);
                        report_eod((int)(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) * m_rw_residue_unit : m_rw_req_block_len), status == tape_status.EOD_EW);
                        return;

                    case tape_status.EOM: // error: we reached EOM
                        m_rw_pending = false;
                        Debug.Assert(block_len == 0);
                        report_eom(false, (int)(m_rw_fixed_blocks ? (m_rw_req_blocks_num - m_rw_blocks_num) * m_rw_residue_unit : m_rw_req_block_len));
                        return;

                    default:
                        Debug.Assert(false);
                        break;
                }
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::continue_handling_read_6: {e.Message}", Logger.LogLevel.Error);
                report_read_failure();
                return;
            }
        }

        void handle_read_block_limits() // mandatory; SCSI-2 section 10.2.5
        {
            LOG("command READ BLOCK LIMITS");
            if ((scsi_cmdbuf[1] & 0x1f) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            Debug.Assert(scsi_cmdbuf.Length >= 6);
            scsi_cmdbuf.fill(0, 6, 0);

            scsi_cmdbuf.put_u24be(1, 0xffffff); // 16MB; "maximum block length limit"
            scsi_cmdbuf.put_u16be(4, (ushort)m_fixed_block_len); // "minimum block length limit"
            scsi_data_in(SBUF.SBUF_MAIN, 6);
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_read_position() // optional; SCSI-2 section 10.2.6
        {
            bool block_addr_type = (scsi_cmdbuf[1] & 0x01) != 0; // ignored; we always use logical block addresses
            LOG($"command READ POSITION block_addr_type={block_addr_type}");

            if ((scsi_cmdbuf[1] & 0x1e) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0 || scsi_cmdbuf[5] != 0 || scsi_cmdbuf[6] != 0 || scsi_cmdbuf[7] != 0 || scsi_cmdbuf[8] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
                return;
            }


            try
            {
                var result = m_image.get_file().read_position();
                var status = result.Item1;
                uint block_addr = result.Item2;
                switch (status)
                {
                    case tape_status.OK: // we're right after some block (at EOD, or at filemark, or at another block); block address is valid
                        LOG($"    block_addr={block_addr}");
                        break;

                    case tape_status.BOM: // we're at BOM; block address is valid and 0
                        LOG($"    BOM block_addr={block_addr}");
                        Debug.Assert(block_addr == 0);
                        break;

                    case tape_status.EW: // we're between EW and EOM; block address is valid
                        LOG($"    EW block_addr={block_addr}");
                        break;

                    case tape_status.UNKNOWN: // we're after EOD or inside some block; block address is not valid
                    case tape_status.UNKNOWN_EW: // we're after EOD or inside some block and also between EW and EOM; block address is not valid

                        LOG($"    UNKNOWN{(status == tape_status.UNKNOWN_EW ? " EW" : " ")} block_addr={block_addr}");
                        Debug.Assert(block_addr == 0);
                        break;

                    case tape_status.EOM: // we're at EOM; block address is not valid
                        LOG($"    EOM block_addr={block_addr}");
                        Debug.Assert(block_addr == 0);
                        break;
                    default:
                        Debug.Assert(false);
                        break;
                }
                bool bom = status == tape_status.BOM;
                bool eom = status == tape_status.EW
                              || status == tape_status.UNKNOWN_EW
                              || status == tape_status.EOM;
                bool bpu = status == tape_status.UNKNOWN
                              || status == tape_status.UNKNOWN_EW
                              || status == tape_status.EOM;
                Debug.Assert(scsi_cmdbuf.Length >= 20);
                scsi_cmdbuf.fill(0, 20, 0);

                scsi_cmdbuf[0] = (byte)((bom ? 0x80 : 0) // is position at BOM
                               | (eom ? 0x40 : 0) // is position between EW and EOM
                               | (bpu ? 0x04 : 0)); // is next block address invalid; "block position unknown"

                scsi_cmdbuf.put_u32be(4, block_addr); // address of next block to be read/written; "first block location"
                scsi_cmdbuf.put_u32be(8, block_addr); // address of last buffered block; we don't support buffering, so we set it to next block address; "last block location"
                scsi_data_in(SBUF.SBUF_MAIN, 20);
                scsi_status_complete(SCSIStatus.SS_GOOD);
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_read_position:{e.Message}", Logger.LogLevel.Error);
                report_read_failure();
                return;
            }
        }

        void handle_release_unit() // mandatory; SCSI-2 section 10.2.9
        {

            bool tpr = (scsi_cmdbuf[1] & 0x10) != 0; // "third-party release"
            byte tpdi = (byte)((scsi_cmdbuf[1] & 0x0e) >> 1); // "third-party device id"

            LOG($"command RELEASE UNIT tpr={tpr} tpdi={tpdi}");

            if ((scsi_cmdbuf[1] & 0x01) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            // TODO: release unit, once MAME supports multiple initiators
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_reserve_unit() // mandatory; SCSI-2 section 10.2.10
        {
            bool tpr = (scsi_cmdbuf[1] & 0x10) != 0; // "third-party release"
            byte tpdi = (byte)((scsi_cmdbuf[1] & 0x0e) >> 1); // "third-party device id"

            LOG($"command RESERVE UNIT tpr={tpr} tpdi={tpdi}");

            if ((scsi_cmdbuf[1] & 0x01) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            // TODO: reserve unit, once MAME supports multiple initiators
            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_rewind() // mandatory; SCSI-2 section 10.2.11
        {

            bool immed = (scsi_cmdbuf[1] & 0x01) != 0; // ignored; we don't support buffering
            LOG($"command REWIND immed={immed}");

            if ((scsi_cmdbuf[1] & 0x1e) != 0 || scsi_cmdbuf[2] != 0 || scsi_cmdbuf[3] != 0 || scsi_cmdbuf[4] != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }

            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
                return;
            }

            m_image.get_file().rewind(false);

            scsi_status_complete(SCSIStatus.SS_GOOD);
        }

        void handle_space() // mandatory; SCSI-2 section 10.2.12
        {
            SCSISpace items_type = (SCSISpace)(scsi_cmdbuf[1] & 0x07); // what type of items should we space over
            int req_dir_items_num = scsi_cmdbuf.get_s24be(2); // requested direction and number of items to space over; "count"

            scsi_cmdbuf.get_u24be(2); // requested direction and number of items to space over; "count"
                                      //LOG("command SPACE items_type=0x%02x req_dir_items_num=%d\n", items_type, req_dir_items_num);

            if ((scsi_cmdbuf[1] & 0x18) != 0) // error: reserved bits set
            {
                report_bad_cdb_field();
                return;
            }


            if (items_type != SCSISpace.STC_BLOCKS && items_type != SCSISpace.STC_FILEMARKS && items_type != SCSISpace.STC_END_OF_DATA) // error: we don't support spacing over setmarks or sequential filemarks
            {
                report_bad_cdb_field();
                return;
            }

            if (!m_has_tape) // error: no tape
            {
                report_no_medium();
                return;
            }


            try
            {
                if (items_type == SCSISpace.STC_END_OF_DATA)
                { // spacing EOD needs special handling
                    var status1 = m_image.get_file().space_eod();
                    switch (status1)
                    {
                        case tape_status.OK: // success: we reached EOD
                            scsi_status_complete(SCSIStatus.SS_GOOD);
                            return;

                        case tape_status.EOM: // error: we reached EOM
                            report_eom(false, 0, true);
                            return;

                        default:
                            Debug.Assert(false);
                            break;
                    }
                }
                if (req_dir_items_num == 0) // success: we have nothing to do
                {
                    scsi_status_complete(SCSIStatus.SS_GOOD);
                    return;
                }

                bool marks = items_type == SCSISpace.STC_FILEMARKS;
                bool reverse = req_dir_items_num < 0;
                uint req_items_num = (uint)(reverse ? -req_dir_items_num : req_dir_items_num);
                var result = marks ? (reverse ? m_image.get_file().space_filemarks_reverse(req_items_num)
                                                     : m_image.get_file().space_filemarks(req_items_num))
                                          : (reverse ? m_image.get_file().space_blocks_reverse(req_items_num)
                                                     : m_image.get_file().space_blocks(req_items_num));
                var status = result.Item1;
                uint items_num = result.Item2;
                switch (status)
                {
                    case tape_status.OK: // success: we reached requested item
                        Debug.Assert(items_num == req_items_num);
                        scsi_status_complete(SCSIStatus.SS_GOOD);
                        return;

                    case tape_status.BOM: // error: we reached BOM
                        report_bom((int)(req_items_num - items_num));
                        return;

                    case tape_status.FILEMARK: // error: we reached filemark
                    case tape_status.FILEMARK_EW: // error: we reached filemark and we're also between EW and EOM
                        report_filemark((int)(req_items_num - items_num), status == tape_status.FILEMARK_EW);
                        return;

                    case tape_status.EOD: // error: we reached EOD
                    case tape_status.EOD_EW: // error: we reached EOD and we're also between EW and EOM
                        report_eod((int)(req_items_num - items_num), status == tape_status.EOD_EW);
                        return;

                    case tape_status.EOM: // error: we reached EOM
                        report_eom(false, (int)(req_items_num - items_num));
                        return;

                    default:
                        Debug.Assert(false);
                        return;
                }
            }
            catch (Exception e) // error: reading from tape failed
            {
                Logger.Log($"READ FAILURE: nscsi_tape_device::handle_space:{e.Message}", Logger.LogLevel.Error);
                report_read_failure();
                return;
            }
        }

        void handle_write_6() // mandatory; SCSI-2 section 10.2.14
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

        void continue_handling_write_6()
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

        void handle_write_filemarks() // mandatory; SCSI-2 section 10.2.15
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
            LogMasked(LogMask.LOG_COMMAND, msg);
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

