//
// SPDX-License-Identifier: MIT AND BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The structure follows MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/bus/nscsi/tape.cpp
//   license:BSD-3-Clause, copyright-holders:Mietek Bak
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/*
 * ═══════════════════════════════════════════════════════════════════════════════
 *  SCSI streamer target: Tandberg TDC 3600 series
 * ═══════════════════════════════════════════════════════════════════════════════
 *
 * C# port of nd100x src/devices/scsi/scsi_tape.c / scsi_tape.h (nd100x commit
 * a751b4a). The two must behave the same; the NUnit tests in
 * Emulated.Tests/SCSI/SCSITapeTandbergTDC3600Tests.cs mirror nd100x
 * tests/test_scsi_tape.c.
 *
 * The drive ND sold as its SCSI streamer. SCSI-TV (the ND SCSI test program)
 * accepts "TANDBERG" / " TDC 3600" as the streamer, and its device test 3 note
 * says the extended self test "will perform no operation" on that drive.
 *
 * Everything here is from the Tandberg Data "TDC 3620/3640/3660 Streaming
 * Tape Cartridge Drive Reference Manual", chapter 9 (software interface) and
 * appendices A and B. Section numbers in the comments are from that manual;
 * page numbers are the manual's own (9-NN).
 *
 * ASSUMPTION, not verified: ND's "125 MB streamer" is the TDC 3640 (125 MB on
 * a 600 ft cartridge, QIC-120 only). INQUIRY returns " TDC 3600" for every
 * member of the series, so the answer does not tell them apart.
 *
 * The structure follows MAME's nscsi_tape_device (src/devices/bus/nscsi/
 * tape.cpp) and RetroCore's SCSITape.cs, but the behaviour is the TDC's, not
 * MAME's generic SCSI-2 drive: fixed 512-byte blocks, the TDC's own sense
 * block (25 bytes, with the error code and the extended error code), its
 * vendor mode parameters, Request Block Address / Seek Block, the append rule.
 * SCSITape.cs itself is NOT used and NOT changed: the Sun machines' boot ROMs
 * need its Emulex MT-02 behaviour.
 *
 * The tape itself is a SIMH .tap image (SCSITapeSimhImage), reached through the
 * controller's block callbacks.
 *
 * How a transfer runs: READ, WRITE, VERIFY and MODE SELECT queue only their
 * data phase when the command arrives. The STATUS phase is queued from the
 * data hooks, once the last byte has moved or when the transfer has to stop
 * early (a filemark, the end of recorded data, the end of the tape); an early
 * stop also ends the data phase (EndDataPhase), the way the drive
 * changes phase on a real bus. Every other command queues its data phase and
 * status together, as the disk target does.
 *
 * ── What is NOT as the drive (nd100x BUGS.md entry C6, carried over) ─────────
 *
 * RetroCore has no BUGS.md outside Nuget/, so the list lives here until there
 * is one. Each item fails loudly (CHECK CONDITION and an error log) or is an
 * assumption marked at its call site:
 *
 *  - SEND DIAGNOSTIC Selftest 2 (1D 07 00 00 00 00, what SCSI-TV device test 3
 *    sends) is answered GOOD with no operation, as ND-210523G 3.5 says it is on
 *    the TDC 3600 (Ronny's choice, 2026-11-01). The Tandberg manual (9.3.18)
 *    calls Selftest 2 an acceptance test that writes and reads the tape, but
 *    does not describe it. What a real drive answers to SCSI-TV has not been
 *    measured.
 *  - COPY (18h) and linked commands are refused with ILLEGAL REQUEST and an
 *    error in the log. Nothing on the ND side has been seen to send them.
 *  - Filemarks count as blocks for READ POSITION / LOCATE block addresses. The
 *    manual does not say; it is marked as an assumption at
 *    SCSITapeSimhImage.BlockAddress.
 *  - Two Unit Attention assumptions (comment in ExecuteCommand): after power-on,
 *    reset or a new cartridge the tape is taken to be back at the start (the
 *    manual says "logically unloaded"), and a REQUEST SENSE as the first
 *    command returns the Unit Attention sense and clears it (the manual does
 *    not say).
 *  - Magtape is not there. SCSI-TV device tests 20 to 23 are for the HP 88780 /
 *    NDSTK 2925 magtape; a "tape:" unit is always the streamer.
 *
 * ═══════════════════════════════════════════════════════════════════════════════
 */

using System;
using System.Buffers.Binary;
using System.Text;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using RetroCore.Buses.SCSI; using RetroCore.Devices.SCSI; namespace RetroCore.Buses.NDBus.SCSI
{
    /// <summary>
    /// What the drive is doing, for the block and filemark counters of the
    /// sense block: they are "cleared when a transition is made from one mode
    /// (Read, Write or Position) to Read or Write mode" (section 9.3.14.2).
    /// </summary>
    public enum TDCOperationMode
    {
        None = 0,
        Read,
        Write,
        Position
    }

    /// <summary>
    /// The Tandberg TDC 3600 SCSI streamer on a SIMH .tap image. Port of nd100x
    /// scsi_tape.c.
    /// </summary>
    public class SCSITapeTandbergTDC3600 : SCSIFullDevice
    {
        #region Command opcodes (section 9.2, command summary)

        public const byte TDC_TEST_UNIT_READY = 0x00;
        public const byte TDC_REWIND = 0x01;
        public const byte TDC_REQUEST_BLOCK_ADDR = 0x02;
        public const byte TDC_REQUEST_SENSE = 0x03;
        public const byte TDC_READ_BLOCK_LIMITS = 0x05;
        public const byte TDC_READ = 0x08;
        public const byte TDC_WRITE = 0x0A;
        public const byte TDC_SEEK_BLOCK = 0x0C;
        public const byte TDC_WRITE_FILEMARK = 0x10;
        public const byte TDC_SPACE = 0x11;
        public const byte TDC_INQUIRY = 0x12;
        public const byte TDC_VERIFY = 0x13;
        public const byte TDC_RECOVER_BUFFERED = 0x14;
        public const byte TDC_MODE_SELECT = 0x15;
        public const byte TDC_RESERVE_UNIT = 0x16;
        public const byte TDC_RELEASE_UNIT = 0x17;
        public const byte TDC_COPY = 0x18;
        public const byte TDC_ERASE = 0x19;
        public const byte TDC_MODE_SENSE = 0x1A;
        public const byte TDC_LOAD_UNLOAD = 0x1B;
        public const byte TDC_SEND_DIAGNOSTIC = 0x1D;
        public const byte TDC_PREVENT_ALLOW = 0x1E;

        // READ BUFFER and WRITE BUFFER are the standard SCSI commands: WRITE BUFFER
        // is 3Bh and READ BUFFER is 3Ch (T10 operation code list; SCSI-2 sections
        // 7.2.17 and 7.2.12). The scanned Tandberg manual prints the two the other
        // way round (sections 9.3.10 "Read Data Buffer (3BH)" and 9.3.23 "Write
        // Data Buffer (3CH)", and its command table). ND's SCSI-TV, written for this
        // drive (B00 and C04, device test 4), sends 3Ch with an allocation length of
        // 4 to read the header first, then 3Bh to write and 3Ch to read the data
        // back - the standard meaning. With the manual's meaning that sequence reads
        // before it writes, and test 4 fails on C04. The standard is followed here
        // (same as nd100x scsi_tape.h).
        public const byte TDC_WRITE_DATA_BUFFER = 0x3B;
        public const byte TDC_READ_DATA_BUFFER = 0x3C;

        #endregion Command opcodes (section 9.2, command summary)

        #region Sizes

        /// <summary>
        /// The only block length the drive has (section 9.3.9: "Since the block
        /// length is fixed to 512 bytes for QIC-11, QIC-24, QIC-120 and QIC-150 ...").
        /// </summary>
        public const int TDC_BLOCK_BYTES = 512;

        /// <summary>INQUIRY data: five-byte header plus 46 (section 9.3.3).</summary>
        public const int TDC_INQUIRY_BYTES = 51;

        /// <summary>
        /// Extended sense block, bytes 0 to 24: additional sense length 17 in the
        /// normal (non-Copy) case (section 9.3.14.2).
        /// </summary>
        public const int TDC_SENSE_BYTES = 25;
        public const int TDC_SENSE_ADD_LEN = 17;

        /// <summary>Standard (normal) sense block (section 9.3.14.1).</summary>
        public const int TDC_NORMAL_SENSE_BYTES = 4;

        // Mode Select / Mode Sense parameter list: four-byte header, one 8-byte
        // block descriptor, 12 vendor bytes, "in total 24 bytes" (section 9.3.5).
        public const int TDC_MODE_HEADER_BYTES = 4;
        public const int TDC_MODE_DESC_BYTES = 8;
        public const int TDC_MODE_VENDOR_BYTES = 12;
        public const int TDC_MODE_LIST_BYTES = 24;

        // The data buffer used by Read/Write Data Buffer. Section 9.3.10: the
        // available length "may be up to 65.531 bytes (64 Kbytes minus a 4-byte
        // header), or the Drive's maximum buffer size, whichever is less". Section
        // 9.3.5 gives 16 and 64 KB buffer versions, and a default buffer size of
        // 120 blocks "for a Drive with 64 KByte buffer". ASSUMPTION: the ND drive
        // has the 64 KB buffer, so the available length is 65531.
        public const int TDC_DATA_BUFFER_BYTES = 65536;
        public const int TDC_DATA_BUFFER_AVAILABLE = 65531;
        public const int TDC_DATA_BUFFER_HEADER = 4;

        /// <summary>
        /// "Pseudo Early Warning" (section 9.3.22, Write): the drive stops a write
        /// and reports end of medium when it writes past it, and "between Pseudo
        /// Early Warning and the physical End Of Tape, the Drive will normally be
        /// able to write 200 KBytes of data". The image has no tracks or feet, so
        /// PEW is put 200 KB before the end of the image.
        /// </summary>
        public const long TDC_PEW_BYTES = 200L * 1024L;

        /// <summary>
        /// The target base counts a data phase in an int. A transfer of more
        /// blocks than that can carry (over 4 million, 2 GB - sixteen times the 125
        /// MB cartridge) is refused with an error log; the drive itself would take
        /// the count and stop at the end of the tape.
        /// </summary>
        private const uint TDC_MAX_PHASE_BLOCKS = 0x7fffffffu / TDC_BLOCK_BYTES;

        /// <summary>Index of the normal sense threshold in the vendor bytes.</summary>
        public const int TDC_VENDOR_NORMAL_SENSE_THRESHOLD = 8;

        #endregion Sizes

        #region Sense keys, flags, error codes

        // Sense keys this drive uses beyond those in the common SenseKey enum are
        // the same values (SCSI-2 table 69; the TDC uses the same values, section
        // 9.3.14.2).
        public const byte TDC_SK_VOLUME_OVERFLOW = 0x0D;
        public const byte TDC_SK_MISCOMPARE = 0x0E;

        // Sense block byte 2 flags.
        private const byte TDC_SENSE_FM = 0x80;
        private const byte TDC_SENSE_EOM = 0x40;

        /*
         * Error class / error code (sense byte 14, and byte 0 of the standard
         * sense block) and extended error code EXERCD (sense byte 15). Appendix A
         * gives each EXERCD with its error code and sense key; the ones used here:
         *
         *   mnemonic  EXERCD code key   meaning
         *   E$OK       00     00  00   no error
         *   E$APPN     01     33  05   append error
         *   E$BADC     02     20  05   bad command block
         *   E$BADP     03     20  05   bad parameter block
         *   E$COMP     08     1D  0E   compare error
         *   E$FIMK     0B     1C  80   file mark (NO SENSE + FM bit)
         *   E$ILCM     0D     20  05   illegal command
         *   E$INAP     10     20  05   inappropriate request
         *   E$NCAR     12     09  02   no cartridge
         *   E$NLOD     13     09  02   not loaded
         *   E$QRND     15     14  03   QIC no data detect
         *   E$RDWR     16     34  05   read after write
         *   E$REOL     17     34  08   read EOM logical
         *   E$REOP     18     34  40   read EOM physical (NO SENSE + EOM bit)
         *   E$UATT     1C     30  06   unit attention
         *   E$WEOW     1D     0A  00   write EOM warning
         *   E$WEOM     1E     0A  00   write EOM
         *   E$WPRO     1F     17  07   cartridge write protected
         *   E$16RW     20     11  03   16 rewrite errors
         *   E$24RE     22     19  03   24 rereads, block not found
         *
         * Where a command's own page gives a different sense key, the command page
         * is followed and the call site says so.
         */
        private const byte TDC_EC_NONE = 0x00;
        private const byte TDC_EC_NOT_LOADED = 0x09;
        private const byte TDC_EC_CAPACITY = 0x0A;
        private const byte TDC_EC_UNCORRECTABLE = 0x11;
        private const byte TDC_EC_NO_RECORD = 0x14;
        private const byte TDC_EC_WRITE_PROT = 0x17;
        private const byte TDC_EC_BAD_BLOCK = 0x19;
        private const byte TDC_EC_FILEMARK = 0x1C;
        private const byte TDC_EC_COMPARE = 0x1D;
        private const byte TDC_EC_INVALID_CMD = 0x20;
        private const byte TDC_EC_UNIT_ATTN = 0x30;
        private const byte TDC_EC_APPEND = 0x33;
        private const byte TDC_EC_READ_EOM = 0x34;

        private const byte TDC_X_OK = 0x00;
        private const byte TDC_X_APPN = 0x01;
        private const byte TDC_X_BADC = 0x02;
        private const byte TDC_X_BADP = 0x03;
        private const byte TDC_X_COMP = 0x08;
        private const byte TDC_X_FIMK = 0x0B;
        private const byte TDC_X_ILCM = 0x0D;
        private const byte TDC_X_INAP = 0x10;
        private const byte TDC_X_NCAR = 0x12;
        private const byte TDC_X_NLOD = 0x13;
        private const byte TDC_X_QRND = 0x15;
        private const byte TDC_X_RDWR = 0x16;
        private const byte TDC_X_REOL = 0x17;
        private const byte TDC_X_REOP = 0x18;
        private const byte TDC_X_UATT = 0x1C;
        private const byte TDC_X_WEOW = 0x1D;
        private const byte TDC_X_WEOM = 0x1E;
        private const byte TDC_X_WPRO = 0x1F;
        private const byte TDC_X_16RW = 0x20;
        private const byte TDC_X_24RE = 0x22;

        // The common sense keys, as bytes.
        private const byte SK_NO_SENSE = (byte)SenseKey.NoSense;
        private const byte SK_NOT_READY = (byte)SenseKey.NotReady;
        private const byte SK_MEDIUM_ERROR = (byte)SenseKey.MediumError;
        private const byte SK_ILLEGAL_REQUEST = (byte)SenseKey.IllegalRequest;
        private const byte SK_UNIT_ATTENTION = (byte)SenseKey.UnitAttention;
        private const byte SK_DATA_PROTECT = (byte)SenseKey.DataProtect;
        private const byte SK_BLANK_CHECK = (byte)SenseKey.BlankCheck;

        #endregion Sense keys, flags, error codes

        /// <summary>
        /// Vendor unique mode parameters at power-on (section 9.3.5 defaults):
        /// page code 00, write threshold 2, read threshold 2, buffer size 120
        /// blocks ("Default for a Drive with 64 KByte buffer = 120"), forced
        /// streaming count 0000, bus threshold 8, copy threshold 8, normal sense
        /// threshold 0, copy sense allocation 4, load function 00 (auto load),
        /// power-up delay 00.
        /// </summary>
        private static readonly byte[] TdcDefaultVendor =
        {
            0x00, 0x02, 0x02, 120, 0x00, 0x00, 0x08, 0x08, 0x00, 0x04, 0x00, 0x00
        };

        /// <summary>
        /// READ DATA BUFFER header: two reserved bytes, then the available length
        /// (section 9.3.10).
        /// </summary>
        private static readonly byte[] DataBufferHeader =
        {
            0x00, 0x00, (byte)(TDC_DATA_BUFFER_AVAILABLE >> 8), (byte)(TDC_DATA_BUFFER_AVAILABLE & 0xff)
        };

        #region State

        /// <summary>The tape: a SIMH .tap image through the block callbacks.</summary>
        public SCSITapeSimhImage Tape { get; }

        /// <summary>An image (a cartridge) is mounted.</summary>
        internal bool Present;

        /// <summary>Not unloaded by Load/Unload.</summary>
        internal bool Loaded;

        /// <summary>
        /// Unit Attention (section 8.6.2): after power-on, a bus reset or a new
        /// cartridge, the next command (other than INQUIRY) gets CHECK CONDITION /
        /// UNIT ATTENTION and is not performed.
        /// </summary>
        internal bool UnitAttentionPending;

        // Sense data for the last command (section 9.3.14.2 layout).
        private readonly byte[] _sense = new byte[TDC_SENSE_BYTES];

        // Counters reported in the sense block.
        private TDCOperationMode _opMode;
        private uint _blockCounter;      // 24 bits in the sense block
        private ushort _filemarkCounter;

        private bool _lastWasWrite;      // a Write / Write File Mark with no rewind since
        private bool _writeError;        // a write failed; the next Write is refused
        private bool _pewReported;       // the Pseudo Early Warning was reported

        // Mode parameters, current and saved (section 9.3.5). SMP saves them; a
        // reset loads the saved ones. Kept in memory only.
        private byte _density;
        private bool _bufferedMode;
        private readonly byte[] _vendor = new byte[TDC_MODE_VENDOR_BYTES];
        private byte _savedDensity;
        private bool _savedBufferedMode;
        private readonly byte[] _savedVendor = new byte[TDC_MODE_VENDOR_BYTES];

        // The block being moved by a Read, Write or Verify, and the transfer.
        private readonly byte[] _block = new byte[TDC_BLOCK_BYTES];
        private uint _xferBlocks;        // blocks the CDB asked for
        private uint _xferDone;          // blocks moved so far
        private bool _verifyMismatch;    // Verify with byte compare: a byte differed

        // Mode Select parameter list, filled by the DATA OUT phase.
        private readonly byte[] _modeSelect = new byte[TDC_MODE_LIST_BYTES];
        private int _modeSelectLength;
        private bool _modeSelectSave;

        // Command reply staged for a DATA IN phase (INQUIRY, sense, mode data,
        // block limits, block address).
        private readonly byte[] _reply = new byte[TDC_SENSE_BYTES + TDC_INQUIRY_BYTES];

        private readonly byte[] _dataBuffer = new byte[TDC_DATA_BUFFER_BYTES];

        #endregion State

        /// <summary>
        /// Attach a TDC 3600 streamer to the bus at scsi_id (nd100x scsi_tape_init).
        /// Its tape is the image the block callbacks reach; they may be wired
        /// after this, and the image is looked for again at every command.
        /// </summary>
        /// <param name="bus">SCSI bus to attach the target to.</param>
        /// <param name="scsi_id">SCSI id the target answers to.</param>
        /// <param name="clockspeed">Clock for the bus timing helpers.</param>
        public SCSITapeTandbergTDC3600(SCSIBus bus, byte scsi_id, int clockspeed = 0) : base(bus, scsi_id, clockspeed)
        {
            DeviceName = "SCSI-TAPE";
            Tape = new SCSITapeSimhImage(this);

            // Mode parameter defaults (section 9.3.5): BM = 1, density 00.
            _savedBufferedMode = true;
            _savedDensity = 0x00;
            TdcDefaultVendor.AsSpan().CopyTo(_savedVendor);

            // The target base reset: idle state, bus lines released, and the wait
            // mask set so the bus tells this target about SEL / BSY / RST.
            DeviceReset();

            ResetState();
            RefreshMedia();
        }

        #region Logging

        private static bool DebugLogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        private void TdcLog(string msg)
        {
            Logger.Log($"TAPE{ScsiId}: {msg}", Logger.LogLevel.Device);
        }

        private void TdcError(string msg)
        {
            Logger.Log($"TAPE{ScsiId}: {msg}", Logger.LogLevel.Error);
        }

        #endregion Logging

        #region Sense and status

        /*
         * Fill the extended sense block (section 9.3.14.2):
         *   0      VADD | 70h
         *   1      segment number (Copy only) = 0
         *   2      FM | EOM | sense key
         *   3-6    information bytes (residue), MSB first
         *   7      additional sense length = 17
         *   8-9    source / destination sense pointer (Copy only) = 0
         *   10-11  reserved
         *   12-13  number of recoverable errors = 0 (no retries on an image)
         *   14     error class / error code
         *   15     EXERCD
         *   16-18  block counter
         *   19-20  filemark counter
         *   21-22  underrun counter = 0 (the image never runs dry)
         *   23     marginal counter = 0
         *   24     remaining counter = 0
         */
        private void SetSense(byte key, byte flags, byte code, byte exercd, bool vadd, uint info)
        {
            Span<byte> s = _sense;
            s.Clear();
            s[0] = (byte)((vadd ? 0x80 : 0x00) | 0x70);
            s[2] = (byte)(flags | (key & 0x0f));
            if (vadd)
            {
                BinaryPrimitives.WriteUInt32BigEndian(s.Slice(3), info);
            }
            s[7] = TDC_SENSE_ADD_LEN;
            s[14] = code;
            s[15] = exercd;
            PutU24(s.Slice(16), _blockCounter);
            BinaryPrimitives.WriteUInt16BigEndian(s.Slice(19), _filemarkCounter);
        }

        private void ClearSense()
        {
            SetSense(SK_NO_SENSE, 0, TDC_EC_NONE, TDC_X_OK, false, 0);
        }

        /// <summary>
        /// The image block cache goes back to the image before any status, so a
        /// command's writes are on the image when the host sees it end.
        /// </summary>
        private void Status(SCSIStatus status)
        {
            Tape.Flush();
            CompleteWithStatus(status);
        }

        private void Good()
        {
            Status(SCSIStatus.Good);
        }

        private void Check(byte key, byte flags, byte code, byte exercd, bool vadd, uint info)
        {
            SetSense(key, flags, code, exercd, vadd, info);
            if (DebugLogOn)
            {
                TdcLog($"CHECK CONDITION key={key:X} fm={((flags & TDC_SENSE_FM) != 0 ? 1 : 0)} eom={((flags & TDC_SENSE_EOM) != 0 ? 1 : 0)} code={code:X2} exercd={exercd:X2} info={(vadd ? info : 0)}");
            }
            Status(SCSIStatus.CheckCondition);
        }

        private void Illegal(byte exercd)
        {
            Check(SK_ILLEGAL_REQUEST, 0, TDC_EC_INVALID_CMD, exercd, false, 0);
        }

        /// <summary>
        /// Block and filemark counters restart when the drive goes from one mode
        /// to Read or Write (section 9.3.14.2).
        /// </summary>
        private void EnterMode(TDCOperationMode mode)
        {
            if (mode != _opMode && (mode == TDCOperationMode.Read || mode == TDCOperationMode.Write))
            {
                _blockCounter = 0;
                _filemarkCounter = 0;
            }
            _opMode = mode;
        }

        #endregion Sense and status

        #region Cartridge state

        /// <summary>
        /// Back to BOT with no write pending - what a rewind, a load, an erase and
        /// a Unit Attention all leave behind.
        /// </summary>
        private void ToBot()
        {
            Tape.Rewind(false);
            _lastWasWrite = false;
            _pewReported = false;
            _opMode = TDCOperationMode.Position;
        }

        /// <summary>
        /// Follow the image: an image that appears is a cartridge put in (auto
        /// load, the default Load Function 00, and Unit Attention: section 8.6.2
        /// "If a cartridge is then loaded, the first command sent by all
        /// Initiators will cause ... UNIT ATTENTION"); one that goes away is a
        /// cartridge taken out.
        /// </summary>
        private void RefreshMedia()
        {
            if (!Present)
            {
                if (Tape.Open())
                {
                    Present = true;
                    Loaded = true;
                    UnitAttentionPending = true;
                    _writeError = false;
                    ToBot();
                    if (DebugLogOn)
                    {
                        TdcLog($"cartridge in: {Tape.Size} bytes{(Tape.ReadOnly ? ", write protected" : "")}");
                    }
                }
                return;
            }

            if (!Tape.QueryImage(out long imageSize, out _) || imageSize == 0)
            {
                Present = false;
                Loaded = false;
                if (DebugLogOn)
                {
                    TdcLog("cartridge out");
                }
            }
        }

        /// <summary>
        /// For the commands that move or read the tape: CHECK CONDITION / NOT
        /// READY when there is no cartridge or it was unloaded (section 8.6.2,
        /// Appendix A E$NCAR and E$NLOD).
        /// </summary>
        private bool Ready()
        {
            if (!Present)
            {
                Check(SK_NOT_READY, 0, TDC_EC_NOT_LOADED, TDC_X_NCAR, false, 0);
                return false;
            }
            if (!Loaded)
            {
                Check(SK_NOT_READY, 0, TDC_EC_NOT_LOADED, TDC_X_NLOD, false, 0);
                return false;
            }
            return true;
        }

        /// <summary>Writes must not be refused by write protection.</summary>
        private bool Writable()
        {
            if (Tape.ReadOnly)
            {
                Check(SK_DATA_PROTECT, 0, TDC_EC_WRITE_PROT, TDC_X_WPRO, false, 0);
                return false;
            }
            return true;
        }

        /// <summary>
        /// Append rule (section 9.3.22 table, "Append Error (33): An attempt to
        /// append data occurred when the tape was not at the
        /// End-Of-Recorded-Media"; Appendix A E$APPN): writing starts at BOT or
        /// where the recorded data ends.
        /// </summary>
        private bool MayAppend()
        {
            if (Tape.IsBot())
            {
                return true;
            }

            if (Tape.AtEod(out bool atEod) != TapeImageStatus.Ok)
            {
                Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, false, 0);
                return false;
            }
            if (!atEod)
            {
                Check(SK_ILLEGAL_REQUEST, 0, TDC_EC_APPEND, TDC_X_APPN, false, 0);
                return false;
            }
            return true;
        }

        #endregion Cartridge state

        #region Reading

        /// <summary>
        /// Read the next tape block into the block buffer. A data record that is
        /// not 512 bytes long cannot come from this drive, so it is a bad block
        /// here.
        /// </summary>
        private TapeImageStatus ReadNext()
        {
            TapeImageStatus st = Tape.ReadBlock(_block, out uint len);
            if (st == TapeImageStatus.Ok && len != TDC_BLOCK_BYTES)
            {
                TdcError($"tape record of {len} bytes, the drive has only {TDC_BLOCK_BYTES}");
                return TapeImageStatus.Error;
            }
            return st;
        }

        /*
         * A Read or Verify stopped before the last block (section 9.3.8 and the
         * table in 9.3.8.1; Appendix A). residue = blocks not transferred.
         *   filemark      NO SENSE, FM, code 1C, E$FIMK; the tape is after the mark
         *   end of data   BLANK CHECK, code 34, E$REOL
         *   physical end  NO SENSE, EOM, code 34, E$REOP (the 9.3.8.1 table and
         *                 Appendix A; the running text of 9.3.8 says MEDIA ERROR)
         *   bad image     MEDIA ERROR, code 19, E$24RE
         */
        private void ReportReadStop(TapeImageStatus st, uint residue)
        {
            switch (st)
            {
                case TapeImageStatus.Filemark:
                case TapeImageStatus.FilemarkEw:
                    _filemarkCounter++;
                    Check(SK_NO_SENSE, TDC_SENSE_FM, TDC_EC_FILEMARK, TDC_X_FIMK, true, residue);
                    break;
                case TapeImageStatus.Eod:
                case TapeImageStatus.EodEw:
                    Check(SK_BLANK_CHECK, 0, TDC_EC_READ_EOM, TDC_X_REOL, true, residue);
                    break;
                case TapeImageStatus.Eom:
                    Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_READ_EOM, TDC_X_REOP, true, residue);
                    break;
                default:
                    Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, true, residue);
                    break;
            }
        }

        #endregion Reading

        #region Data phase hooks

        /// <inheritdoc/>
        public override byte GetByteToSend(TargetStore id, int pos)
        {
            if (id != TargetStore.DiskData)
            {
                return base.GetByteToSend(id, pos);
            }

            switch (MainStore[0])
            {
                case TDC_READ:
                {
                    int at = pos % TDC_BLOCK_BYTES;
                    byte value = _block[at];
                    if (at == TDC_BLOCK_BYTES - 1)
                    {
                        // Last byte of a block: count it, then fetch the next block
                        // now, so a filemark or the end of data ends the phase right
                        // here.
                        _xferDone++;
                        _blockCounter++;
                        if (_xferDone == _xferBlocks)
                        {
                            Good();
                        }
                        else
                        {
                            TapeImageStatus st = ReadNext();
                            if (st != TapeImageStatus.Ok)
                            {
                                EndDataPhase();
                                ReportReadStop(st, _xferBlocks - _xferDone);
                            }
                        }
                    }
                    return value;
                }

                case TDC_READ_DATA_BUFFER:
                    // Header: two reserved bytes, then the available length (section
                    // 9.3.10). The length is not cut down when the allocation length
                    // is shorter.
                    if (pos < TDC_DATA_BUFFER_HEADER)
                    {
                        return pos < 0 ? (byte)0 : DataBufferHeader[pos];
                    }
                    pos -= TDC_DATA_BUFFER_HEADER;
                    return pos < TDC_DATA_BUFFER_BYTES ? _dataBuffer[pos] : (byte)0;

                default:
                    return (pos >= 0 && pos < _reply.Length) ? _reply[pos] : (byte)0;
            }
        }

        /// <inheritdoc/>
        public override void TakeReceivedByte(TargetStore id, int pos, byte data)
        {
            // The COMMAND phase stores the CDB through this same hook into
            // TargetStore.Main; only the DATA OUT phase uses TargetStore.DiskData.
            if (id != TargetStore.DiskData)
            {
                base.TakeReceivedByte(id, pos, data);
                return;
            }

            switch (MainStore[0])
            {
                case TDC_WRITE:
                {
                    int at = pos % TDC_BLOCK_BYTES;
                    _block[at] = data;
                    if (at != TDC_BLOCK_BYTES - 1)
                    {
                        return;
                    }

                    TapeImageStatus st = Tape.WriteBlock(_block);
                    if (st == TapeImageStatus.Ok || st == TapeImageStatus.Ew)
                    {
                        _xferDone++;
                        _blockCounter++;
                        uint residue = _xferBlocks - _xferDone;

                        // Section 9.3.22: past the Pseudo Early Warning "the Drive
                        // stops transferring data and reports CHECK CONDITION. All
                        // received data will be written to the tape. ... EOM and
                        // VADD bits will be set, the Sense Key will be set to NO
                        // SENSE, and the Sense Code to INSUFFICIENT CAPACITY",
                        // residue in the information bytes. Reported once; after it
                        // the host may write on to the physical end.
                        if (!_pewReported && Tape.Size - Tape.Pos <= TDC_PEW_BYTES)
                        {
                            _pewReported = true;
                            EndDataPhase();
                            Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_CAPACITY, TDC_X_WEOW, true, residue);
                            return;
                        }
                        if (residue == 0)
                        {
                            Good();
                        }
                        return;
                    }

                    EndDataPhase();
                    uint left = _xferBlocks - _xferDone;
                    if (st == TapeImageStatus.Eom)
                    {
                        // Physical end: VOLUME OVERFLOW, code 0A (section 9.3.22 and
                        // its error table). Appendix A lists E$WEOM with sense key 00;
                        // the command page is followed.
                        Check(TDC_SK_VOLUME_OVERFLOW, TDC_SENSE_EOM, TDC_EC_CAPACITY, TDC_X_WEOM, true, left);
                    }
                    else
                    {
                        _writeError = true;
                        Check(SK_MEDIUM_ERROR, 0, TDC_EC_UNCORRECTABLE, TDC_X_16RW, true, left);
                    }
                    return;
                }

                case TDC_VERIFY:
                {
                    // Byte compare (BC = 1): the host's data against the block read
                    // from the tape (section 9.3.21).
                    int at = pos % TDC_BLOCK_BYTES;
                    if (data != _block[at])
                    {
                        _verifyMismatch = true;
                    }
                    if (at != TDC_BLOCK_BYTES - 1)
                    {
                        return;
                    }

                    if (_verifyMismatch)
                    {
                        // "The tape will stop after the erroneous block"; MISCOMPARE,
                        // code 1D, VADD, the number of unverified blocks.
                        EndDataPhase();
                        Check(TDC_SK_MISCOMPARE, 0, TDC_EC_COMPARE, TDC_X_COMP, true, _xferBlocks - _xferDone);
                        return;
                    }

                    _xferDone++;
                    _blockCounter++;
                    if (_xferDone == _xferBlocks)
                    {
                        Good();
                        return;
                    }

                    TapeImageStatus st = ReadNext();
                    if (st != TapeImageStatus.Ok)
                    {
                        EndDataPhase();
                        ReportReadStop(st, _xferBlocks - _xferDone);
                    }
                    return;
                }

                case TDC_MODE_SELECT:
                    if (pos >= 0 && pos < _modeSelectLength)
                    {
                        _modeSelect[pos] = data;
                        if (pos == _modeSelectLength - 1)
                        {
                            ApplyModeSelect();
                        }
                    }
                    return;

                case TDC_WRITE_DATA_BUFFER:
                {
                    // The four header bytes are reserved (section 9.3.23).
                    int at = pos - TDC_DATA_BUFFER_HEADER;
                    if (at >= 0 && at < TDC_DATA_BUFFER_BYTES)
                    {
                        _dataBuffer[at] = data;
                    }
                    return;
                }

                default:
                    return;
            }
        }

        #endregion Data phase hooks

        #region Commands

        /// <summary>The CDB as the COMMAND phase stored it.</summary>
        private ReadOnlySpan<byte> Cdb => MainStore.InternalArray;

        /*
         * INQUIRY (section 9.3.3). Bytes 0-4 header, 8-15 vendor, 16-31 product,
         * 32-35 revision, 36-37 option level, 38-44 "CREATED", 45-50 month/day/year
         * ASCII.
         *
         * NOT KNOWN: the ISO/ECMA/ANSI version byte, the revision level and the
         * date of the drive ND shipped; the manual does not print them and no
         * INQUIRY capture of a real drive has been found. Byte 2 is set to 01h
         * (ANSI X3.131-1986, the standard the manual names in section 8); the
         * revision and the date are left as blanks rather than made up. The option
         * level is "00", the manual's value for standard firmware.
         */
        private void CommandInquiry()
        {
            Span<byte> r = _reply.AsSpan(0, TDC_INQUIRY_BYTES);
            r.Clear();
            r[0] = 0x01; // sequential-access device
            r[1] = 0x80; // RMB: removable medium
            r[2] = 0x01;
            r[4] = TDC_INQUIRY_BYTES - 5; // additional length = 46
            PutAscii(r.Slice(8), "TANDBERG");
            PutAscii(r.Slice(16), " TDC 3600       ");
            PutAscii(r.Slice(32), "    ");
            PutAscii(r.Slice(36), "00");
            PutAscii(r.Slice(38), "CREATED");
            PutAscii(r.Slice(45), "      ");

            // Allocation length 0 means no data and is not an error.
            int size = Cdb[4];
            if (size > TDC_INQUIRY_BYTES)
            {
                size = TDC_INQUIRY_BYTES;
            }
            if (size > 0)
            {
                SendData(TargetStore.DiskData, size);
            }
            // "A Check Condition status will never be reported for this command."
            Good();
        }

        /// <summary>
        /// REQUEST SENSE (section 9.3.14). Allocation length above the normal
        /// sense threshold (mode parameter, default 0) gives the extended block,
        /// otherwise the 4-byte standard block - and length 0 gives the 4-byte
        /// standard block. The sense data stays until it is read or the next
        /// command arrives.
        /// </summary>
        private void CommandRequestSense()
        {
            int alloc = Cdb[4];
            int threshold = _vendor[TDC_VENDOR_NORMAL_SENSE_THRESHOLD];
            Span<byte> r = _reply;
            int size;

            if (alloc > threshold)
            {
                _sense.AsSpan().CopyTo(r);
                size = alloc < TDC_SENSE_BYTES ? alloc : TDC_SENSE_BYTES;
            }
            else
            {
                // Standard sense block (section 9.3.14.1): VADD, error class and
                // code in byte 0, then three information bytes with the top three
                // bits of byte 1 zero.
                bool vadd = (_sense[0] & 0x80) != 0;
                uint info = BinaryPrimitives.ReadUInt32BigEndian(_sense.AsSpan(3));
                r.Slice(0, TDC_NORMAL_SENSE_BYTES).Clear();
                r[0] = (byte)((vadd ? 0x80 : 0x00) | (_sense[14] & 0x7f));
                PutU24(r.Slice(1), info & 0x1fffff);
                size = (alloc == 0 || alloc > TDC_NORMAL_SENSE_BYTES) ? TDC_NORMAL_SENSE_BYTES : alloc;
            }

            SendData(TargetStore.DiskData, size);
            ClearSense();
            Good();
        }

        /// <summary>
        /// MODE SENSE (section 9.3.6): the 24-byte list. Byte 0 is the length of
        /// the data after it. MDTY (byte 1 bit 0) is 0 for a 600 ft cartridge, the
        /// 125 MB one. The density code is "the tape format that has been found on
        /// the last tape read. If ... the last tape operation was NOT a read
        /// operation, the configured format is reported"; an image records no
        /// format, so the configured code is the answer either way.
        /// </summary>
        private void CommandModeSense()
        {
            Span<byte> r = _reply.AsSpan(0, TDC_MODE_LIST_BYTES);
            r.Clear();
            r[0] = TDC_MODE_LIST_BYTES - 1;
            r[1] = 0x00;
            r[2] = (byte)(((Present && Tape.ReadOnly) ? 0x80 : 0x00) | (_bufferedMode ? 0x10 : 0x00));
            r[3] = TDC_MODE_DESC_BYTES;
            r[4] = _density;
            BinaryPrimitives.WriteUInt16BigEndian(r.Slice(10), TDC_BLOCK_BYTES);
            _vendor.AsSpan().CopyTo(r.Slice(TDC_MODE_HEADER_BYTES + TDC_MODE_DESC_BYTES));

            int size = Cdb[4];
            if (size > TDC_MODE_LIST_BYTES)
            {
                size = TDC_MODE_LIST_BYTES;
            }
            if (size > 0)
            {
                SendData(TargetStore.DiskData, size);
            }
            Good();
        }

        /// <summary>
        /// MODE SELECT parameter list (section 9.3.5), applied when its last byte
        /// has arrived. The header's BM bit sets buffered mode; a block descriptor
        /// (length 8 or 0) carries the density code - 00 or 0F for the TDC 3640,
        /// which writes only QIC-120 - and the block size, which can only be 512;
        /// the 12 vendor bytes follow, page code 00. Anything else is a bad
        /// parameter block (Appendix A E$BADP: ILLEGAL REQUEST, code 20).
        /// </summary>
        private void ApplyModeSelect()
        {
            ReadOnlySpan<byte> p = _modeSelect;
            int len = _modeSelectLength;

            if (len < TDC_MODE_HEADER_BYTES)
            {
                Illegal(TDC_X_BADP);
                return;
            }

            int descLen = p[3];
            if (descLen != 0 && descLen != TDC_MODE_DESC_BYTES)
            {
                Illegal(TDC_X_BADP);
                return;
            }

            byte density = _density;
            if (descLen == TDC_MODE_DESC_BYTES)
            {
                if (len < TDC_MODE_HEADER_BYTES + TDC_MODE_DESC_BYTES)
                {
                    Illegal(TDC_X_BADP);
                    return;
                }
                ReadOnlySpan<byte> d = p.Slice(TDC_MODE_HEADER_BYTES);
                if (d[0] != 0x00 && d[0] != 0x0F)
                {
                    Illegal(TDC_X_BADP);
                    return;
                }
                if (BinaryPrimitives.ReadUInt16BigEndian(d.Slice(6)) != TDC_BLOCK_BYTES)
                {
                    Illegal(TDC_X_BADP);
                    return;
                }
                density = d[0];
            }

            Span<byte> vendor = stackalloc byte[TDC_MODE_VENDOR_BYTES];
            _vendor.AsSpan().CopyTo(vendor);
            int vstart = TDC_MODE_HEADER_BYTES + descLen;
            int vlen = len - vstart;
            if (vlen > 0)
            {
                if (p[vstart] != 0x00)
                {
                    Illegal(TDC_X_BADP);
                    return;
                }
                if (vlen > TDC_MODE_VENDOR_BYTES)
                {
                    vlen = TDC_MODE_VENDOR_BYTES;
                }
                p.Slice(vstart, vlen).CopyTo(vendor);
            }

            _bufferedMode = (p[2] & 0x10) != 0;
            _density = density;
            vendor.CopyTo(_vendor);
            if (_modeSelectSave)
            {
                _savedBufferedMode = _bufferedMode;
                _savedDensity = _density;
                _vendor.AsSpan().CopyTo(_savedVendor);
            }

            if (DebugLogOn)
            {
                TdcLog($"MODE SELECT bm={(_bufferedMode ? 1 : 0)} density={_density:X2} buffer={_vendor[3]} nst={_vendor[TDC_VENDOR_NORMAL_SENSE_THRESHOLD]}{(_modeSelectSave ? " (saved)" : "")}");
            }
            Good();
        }

        private void CommandRead()
        {
            // Byte 1 bit 0 is the fixed-block bit and must be 1 (section 9.3.8).
            if ((Cdb[1] & 0x01) == 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }
            if (!Ready())
            {
                return;
            }

            // "A Read command was issued after a Write command, but no intervening
            // rewind operation occurred": ILLEGAL REQUEST, code 34 (9.3.8.1;
            // E$RDWR).
            if (_lastWasWrite)
            {
                Check(SK_ILLEGAL_REQUEST, 0, TDC_EC_READ_EOM, TDC_X_RDWR, false, 0);
                return;
            }

            _xferBlocks = GetU24(Cdb.Slice(2));
            _xferDone = 0;
            if (DebugLogOn)
            {
                TdcLog($"READ {_xferBlocks} blocks");
            }
            if (_xferBlocks == 0)
            {
                Good();
                return;
            }

            if (_xferBlocks > TDC_MAX_PHASE_BLOCKS)
            {
                TdcError($"READ of {_xferBlocks} blocks is too long for one data phase");
                Illegal(TDC_X_BADC);
                return;
            }

            EnterMode(TDCOperationMode.Read);
            TapeImageStatus st = ReadNext();
            if (st != TapeImageStatus.Ok)
            {
                ReportReadStop(st, _xferBlocks);
                return;
            }
            // Status is queued by GetByteToSend.
            SendData(TargetStore.DiskData, (int)(_xferBlocks * TDC_BLOCK_BYTES));
        }

        private void CommandWrite()
        {
            if ((Cdb[1] & 0x01) == 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }
            if (!Ready() || !Writable())
            {
                return;
            }

            // Section 9.3.22: "If an additional Write command is issued after a
            // write error has occurred ... UNRECOVERABLE ERROR ... MEDIA ERROR".
            if (_writeError)
            {
                Check(SK_MEDIUM_ERROR, 0, TDC_EC_UNCORRECTABLE, TDC_X_16RW, false, 0);
                return;
            }

            _xferBlocks = GetU24(Cdb.Slice(2));
            _xferDone = 0;
            if (DebugLogOn)
            {
                TdcLog($"WRITE {_xferBlocks} blocks at {Tape.Pos}");
            }
            if (_xferBlocks == 0)
            {
                Good();
                return;
            }
            if (_xferBlocks > TDC_MAX_PHASE_BLOCKS)
            {
                TdcError($"WRITE of {_xferBlocks} blocks is too long for one data phase");
                Illegal(TDC_X_BADC);
                return;
            }
            if (!MayAppend())
            {
                return;
            }

            EnterMode(TDCOperationMode.Write);
            _lastWasWrite = true;
            // Status is queued by TakeReceivedByte.
            ReceiveData((int)TargetStore.DiskData, (int)(_xferBlocks * TDC_BLOCK_BYTES));
        }

        /// <summary>
        /// WRITE FILE MARK (section 9.3.24). Count 0 writes no filemark and only
        /// empties the drive buffer, which the image never holds data in.
        /// </summary>
        private void CommandWriteFilemark()
        {
            uint count = GetU24(Cdb.Slice(2));

            if (!Ready() || !Writable())
            {
                return;
            }
            if (DebugLogOn)
            {
                TdcLog($"WRITE FILE MARK {count}");
            }
            if (count == 0)
            {
                Good();
                return;
            }
            if (!MayAppend())
            {
                return;
            }

            EnterMode(TDCOperationMode.Write);
            _lastWasWrite = true;
            TapeImageStatus st = Tape.WriteFilemarks(count);
            switch (st)
            {
                case TapeImageStatus.Ok:
                case TapeImageStatus.Ew:
                    _filemarkCounter = (ushort)(_filemarkCounter + count);
                    Good();
                    break;
                case TapeImageStatus.Eom:
                    Check(TDC_SK_VOLUME_OVERFLOW, TDC_SENSE_EOM, TDC_EC_CAPACITY, TDC_X_WEOM, true, count);
                    break;
                default:
                    _writeError = true;
                    Check(SK_MEDIUM_ERROR, 0, TDC_EC_UNCORRECTABLE, TDC_X_16RW, true, count);
                    break;
            }
        }

        /// <summary>
        /// VERIFY (section 9.3.21). BC = 1: the host sends the blocks and they are
        /// compared byte by byte. BC = 0: the blocks are read and checked (a CRC
        /// check on the drive; an image block either reads or does not).
        /// </summary>
        private void CommandVerify()
        {
            bool bc = (Cdb[1] & 0x02) != 0;

            if ((Cdb[1] & 0x01) == 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }
            if (!Ready())
            {
                return;
            }
            // 9.3.21.1: ILLEGAL REQUEST, Invalid Command when "the last command
            // issued was a Write command".
            if (_lastWasWrite)
            {
                Illegal(TDC_X_INAP);
                return;
            }

            _xferBlocks = GetU24(Cdb.Slice(2));
            _xferDone = 0;
            _verifyMismatch = false;
            if (DebugLogOn)
            {
                TdcLog($"VERIFY {_xferBlocks} blocks bc={(bc ? 1 : 0)}");
            }
            if (_xferBlocks == 0)
            {
                Good();
                return;
            }

            EnterMode(TDCOperationMode.Read);
            if (bc)
            {
                if (_xferBlocks > TDC_MAX_PHASE_BLOCKS)
                {
                    TdcError($"VERIFY of {_xferBlocks} blocks is too long for one data phase");
                    Illegal(TDC_X_BADC);
                    return;
                }
                TapeImageStatus first = ReadNext();
                if (first != TapeImageStatus.Ok)
                {
                    ReportReadStop(first, _xferBlocks);
                    return;
                }
                ReceiveData((int)TargetStore.DiskData, (int)(_xferBlocks * TDC_BLOCK_BYTES));
                return;
            }

            while (_xferDone < _xferBlocks)
            {
                TapeImageStatus st = ReadNext();
                if (st != TapeImageStatus.Ok)
                {
                    ReportReadStop(st, _xferBlocks - _xferDone);
                    return;
                }
                _xferDone++;
                _blockCounter++;
            }
            Good();
        }

        /// <summary>
        /// SPACE (section 9.3.19). Code in byte 1 bits 0-1, count bytes 2-4 as a
        /// 24-bit two's complement number.
        /// </summary>
        private void CommandSpace()
        {
            int code = Cdb[1] & 0x03;
            int count = (int)GetU24(Cdb.Slice(2));
            if ((count & 0x800000) != 0)
            {
                count -= 0x1000000;
            }

            if (!Ready())
            {
                return;
            }
            if (DebugLogOn)
            {
                TdcLog($"SPACE code={code} count={count}");
            }
            EnterMode(TDCOperationMode.Position);

            uint done;
            TapeImageStatus st;

            if (code == 3)
            {
                // Logical end of media: the count is ignored. Physical end: EOM
                // bit, READ EOM, NO SENSE.
                st = Tape.SpaceEod();
                if (st == TapeImageStatus.Ok)
                {
                    Good();
                }
                else if (st == TapeImageStatus.Eom)
                {
                    Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_READ_EOM, TDC_X_REOP, false, 0);
                }
                else
                {
                    Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, false, 0);
                }
                return;
            }

            if (count == 0)
            {
                Good();
                return;
            }

            if (code == 2)
            {
                // Sequential filemarks: forward only; logical end -> EOM bit, READ
                // EOM, BLANK CHECK; physical end -> EOM bit, READ EOM, NO SENSE.
                if (count < 0)
                {
                    Illegal(TDC_X_BADC);
                    return;
                }
                st = Tape.SpaceFilemarks((uint)count, true, out done);
                if (st == TapeImageStatus.Ok)
                {
                    Good();
                }
                else if (st == TapeImageStatus.Eod || st == TapeImageStatus.EodEw)
                {
                    Check(SK_BLANK_CHECK, TDC_SENSE_EOM, TDC_EC_READ_EOM, TDC_X_REOL, false, 0);
                }
                else if (st == TapeImageStatus.Eom)
                {
                    Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_READ_EOM, TDC_X_REOP, false, 0);
                }
                else
                {
                    Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, false, 0);
                }
                return;
            }

            uint want = (uint)(count < 0 ? -count : count);
            if (count > 0)
            {
                st = code == 0 ? Tape.SpaceBlocks(want, out done)
                               : Tape.SpaceFilemarks(want, false, out done);
            }
            else
            {
                st = code == 0 ? Tape.SpaceBlocksReverse(want, out done)
                               : Tape.SpaceFilemarksReverse(want, out done);
            }
            uint residue = want - done;

            switch (st)
            {
                case TapeImageStatus.Ok:
                    Good();
                    break;
                case TapeImageStatus.Filemark:
                case TapeImageStatus.FilemarkEw:
                    // Spacing over blocks met a filemark: FM and VADD, residue not
                    // counting the filemark; forward the tape is after it, reverse
                    // before it.
                    Check(SK_NO_SENSE, TDC_SENSE_FM, TDC_EC_FILEMARK, TDC_X_FIMK, true, residue);
                    break;
                case TapeImageStatus.Eod:
                case TapeImageStatus.EodEw:
                    // End of recorded data: BLANK CHECK, VADD.
                    Check(SK_BLANK_CHECK, 0, TDC_EC_READ_EOM, TDC_X_REOL, true, residue);
                    break;
                case TapeImageStatus.Bom:
                    // Reverse into the beginning of the medium: EOM bit, NO SENSE.
                    Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_NONE, TDC_X_OK, true, residue);
                    break;
                case TapeImageStatus.Eom:
                    // Forward into the physical end: EOM bit, MEDIA ERROR.
                    Check(SK_MEDIUM_ERROR, TDC_SENSE_EOM, TDC_EC_READ_EOM, TDC_X_REOP, true, residue);
                    break;
                default:
                    Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, true, residue);
                    break;
            }
        }

        /// <summary>
        /// REQUEST BLOCK ADDRESS (section 9.3.13): up to 3 bytes, allocation
        /// length 0 meaning the default 3. "Block addresses begin with block
        /// number 1."
        /// </summary>
        private void CommandRequestBlockAddress()
        {
            if (!Ready())
            {
                return;
            }

            if (Tape.BlockAddress(out uint records) != TapeImageStatus.Ok)
            {
                Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, false, 0);
                return;
            }

            PutU24(_reply, records + 1);
            int size = Cdb[4];
            if (size == 0 || size > 3)
            {
                size = 3;
            }
            SendData(TargetStore.DiskData, size);
            Good();
        }

        /// <summary>
        /// SEEK BLOCK (section 9.3.17): address in bytes 2-4. Address 0 is ILLEGAL
        /// REQUEST / Invalid Command; an address not on the tape is BLANK CHECK /
        /// No Record Found (code 14).
        /// </summary>
        private void CommandSeekBlock()
        {
            uint address = GetU24(Cdb.Slice(2));

            if (address == 0)
            {
                Illegal(TDC_X_ILCM);
                return;
            }
            if (!Ready())
            {
                return;
            }

            if (DebugLogOn)
            {
                TdcLog($"SEEK BLOCK {address}");
            }
            EnterMode(TDCOperationMode.Position);
            TapeImageStatus st = Tape.Locate(address - 1);
            if (st == TapeImageStatus.Ok)
            {
                Good();
            }
            else if (st == TapeImageStatus.Error)
            {
                Check(SK_MEDIUM_ERROR, 0, TDC_EC_BAD_BLOCK, TDC_X_24RE, false, 0);
            }
            else
            {
                Check(SK_BLANK_CHECK, 0, TDC_EC_NO_RECORD, TDC_X_QRND, false, 0);
            }
        }

        /// <summary>
        /// LOAD/UNLOAD (section 9.3.4): byte 4 bit 0 Load, bit 1 Retension; byte 5
        /// bit 7 EOT (unload to the end of the tape). A retension pass runs the
        /// tape to the end and back, which leaves the image as it was.
        /// </summary>
        private void CommandLoadUnload()
        {
            bool load = (Cdb[4] & 0x01) != 0;
            bool eot = (Cdb[5] & 0x80) != 0;

            if (!Present)
            {
                Check(SK_NOT_READY, 0, TDC_EC_NOT_LOADED, TDC_X_NCAR, false, 0);
                return;
            }

            if (DebugLogOn)
            {
                TdcLog($"{(load ? "LOAD" : "UNLOAD")}{((!load && eot) ? " to EOT" : "")}");
            }
            ToBot();
            if (load)
            {
                Loaded = true;
            }
            else
            {
                Loaded = false;
                Tape.Rewind(eot);
            }
            Good();
        }

        /// <summary>
        /// ERASE (section 9.3.2): the LONG bit (byte 1 bit 0) must be set; the
        /// whole tape is erased and left at BOT.
        /// </summary>
        private void CommandErase()
        {
            if ((Cdb[1] & 0x01) == 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }
            if (!Ready() || !Writable())
            {
                return;
            }

            if (DebugLogOn)
            {
                TdcLog("ERASE");
            }
            ToBot();
            if (Tape.Erase() != TapeImageStatus.Ok)
            {
                Check(SK_MEDIUM_ERROR, 0, TDC_EC_UNCORRECTABLE, TDC_X_16RW, false, 0);
                return;
            }
            _writeError = false;
            Good();
        }

        /*
         * SEND DIAGNOSTIC (section 9.3.18). Byte 1: bit 2 STest, bit 1 DevOfl, bit
         * 0 UniOfl; parameter list length in bytes 3-4.
         *   STest = 1, not both offline bits:  Selftest 1, no tape motion.
         *   STest = 1, both offline bits:      Selftest 2, the acceptance test,
         *                                      which writes and reads the cartridge.
         *   STest = 0: both offline bits must be set; list length 0 is "no
         *              operation", 8 is a Selftest 2 parameter block.
         * Selftest 1 checks the drive's own hardware, which has nothing that can
         * fail here, so it passes. Selftest 2 is answered GOOD with no tape
         * motion and nothing written. That follows ND, not Tandberg: ND-210523G,
         * "3.5 Known but not Corrected Errors", says SCSI-TV device test 3 (which
         * sends Selftest 2, 1D 07) "executed on TANDBERG TDC 3600 will perform no
         * operation". The Tandberg manual calls Selftest 2 an acceptance test
         * that writes and reads the cartridge, but does not say what it writes
         * or reports (section 10.1.2). Chosen by Ronny, 2026-11-01. The header of
         * this file and nd100x BUGS.md C6 keep the open question of what a real
         * drive answers.
         */
        private void CommandSendDiagnostic()
        {
            bool stest = (Cdb[1] & 0x04) != 0;
            bool bothOffline = (Cdb[1] & 0x03) == 0x03;
            ushort listLen = BinaryPrimitives.ReadUInt16BigEndian(Cdb.Slice(3));

            if (DebugLogOn)
            {
                TdcLog($"SEND DIAGNOSTIC stest={(stest ? 1 : 0)} devofl/uniofl={Cdb[1] & 0x03} len={listLen}");
            }

            if (stest)
            {
                if (listLen != 0)
                {
                    Illegal(TDC_X_BADC);
                    return;
                }
                if (!bothOffline)
                {
                    Good();
                    return;
                }
            }
            else
            {
                if (!bothOffline || (listLen != 0 && listLen != 8))
                {
                    Illegal(TDC_X_BADC);
                    return;
                }
                if (listLen == 0)
                {
                    Good();
                    return;
                }
            }

            if (DebugLogOn)
            {
                TdcLog("SEND DIAGNOSTIC Selftest 2: no operation (ND-210523G 3.5)");
            }
            Good();
        }

        /// <summary>
        /// RECOVER BUFFERED DATA (section 9.3.11): returns blocks the drive took
        /// but did not get onto the tape. Every block written here is on the
        /// image before the command ends, so the buffer is always empty: any count
        /// above 0 is "the buffer contains less than the specified number of
        /// blocks" - CHECK CONDITION with EOM and VADD and the difference. The
        /// manual gives no sense key or error code for this case, so both are left
        /// 0.
        /// </summary>
        private void CommandRecoverBuffered()
        {
            uint count = GetU24(Cdb.Slice(2));

            if ((Cdb[1] & 0x01) == 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }
            if (!Ready())
            {
                return;
            }
            if (count == 0)
            {
                Good();
                return;
            }
            Check(SK_NO_SENSE, TDC_SENSE_EOM, TDC_EC_NONE, TDC_X_OK, true, count);
        }

        /// <inheritdoc/>
        public override void ExecuteCommand()
        {
            byte cmd = Cdb[0];
            int lun = GetLogicalUnit(Cdb[1] >> 5);
            // Control byte: the last CDB byte. Bit 0 is Link.
            byte control = Cdb[State.CommandLength > 0 ? State.CommandLength - 1 : 5];

            if (DebugLogOn)
            {
                int n = State.CommandLength < 16 ? State.CommandLength : 16;
                var bytes = new StringBuilder(3 * 16);
                for (int i = 1; i < n; i++)
                {
                    if (i > 1)
                    {
                        bytes.Append(',');
                    }
                    bytes.Append(Cdb[i].ToString("X2"));
                }
                TdcLog($"CDB op=0x{cmd:X2} cdb={bytes} lun={lun}");
            }

            RefreshMedia();

            // INQUIRY "will perform the Inquiry command and will not clear the Unit
            // Attention Condition" (section 9.3.3).
            if (cmd == TDC_INQUIRY)
            {
                CommandInquiry();
                return;
            }

            /*
             * Unit Attention: the command is not performed (Appendix B / sense
             * code 30: "The requested command is then not performed. This condition
             * is cleared when the next I/O is issued by the same Initiator"), and
             * "the tape cartridge is logically unloaded" (section 8.6.2).
             * ASSUMPTION: "logically unloaded" is taken to mean the drive forgets
             * the tape position and starts again from BOT (section 9.3.8: a Read
             * after reset first searches the reference burst and reads from BOT) -
             * not that a LOAD command is needed, since the default Load Function is
             * auto load.
             * ASSUMPTION: a REQUEST SENSE as the first command returns the Unit
             * Attention sense and clears it (the usual SCSI-1 behaviour; the manual
             * does not say).
             */
            if (UnitAttentionPending && Present)
            {
                UnitAttentionPending = false;
                ToBot();
                if (cmd == TDC_REQUEST_SENSE)
                {
                    SetSense(SK_UNIT_ATTENTION, 0, TDC_EC_UNIT_ATTN, TDC_X_UATT, false, 0);
                    CommandRequestSense();
                    return;
                }
                Check(SK_UNIT_ATTENTION, 0, TDC_EC_UNIT_ATTN, TDC_X_UATT, false, 0);
                return;
            }

            if (cmd == TDC_REQUEST_SENSE)
            {
                CommandRequestSense();
                return;
            }

            // "Sense Data will be cleared upon receipt of any subsequent command"
            // (section 9.3.14).
            ClearSense();

            if (lun != 0)
            {
                Illegal(TDC_X_BADC);
                return;
            }

            // Linked commands (Link bit) answer with INTERMEDIATE status and run
            // the next CDB; that is not modelled. Refused loudly; nd100x BUGS.md
            // names it (C6), and so does the header of this file.
            if ((control & 0x01) != 0)
            {
                TdcError($"linked command 0x{cmd:X2} is not supported");
                Illegal(TDC_X_BADC);
                return;
            }

            switch (cmd)
            {
                case TDC_TEST_UNIT_READY:
                    if (Ready())
                    {
                        Good();
                    }
                    break;

                case TDC_REWIND:
                    if (Ready())
                    {
                        if (DebugLogOn)
                        {
                            TdcLog("REWIND");
                        }
                        ToBot();
                        Good();
                    }
                    break;

                case TDC_REQUEST_BLOCK_ADDR:
                    CommandRequestBlockAddress();
                    break;

                case TDC_READ_BLOCK_LIMITS:
                    // Section 9.3.9: maximum and minimum block length both 200h.
                    _reply.AsSpan(0, 6).Clear();
                    PutU24(_reply.AsSpan(1), TDC_BLOCK_BYTES);
                    BinaryPrimitives.WriteUInt16BigEndian(_reply.AsSpan(4), TDC_BLOCK_BYTES);
                    SendData(TargetStore.DiskData, 6);
                    Good();
                    break;

                case TDC_READ:
                    CommandRead();
                    break;

                case TDC_WRITE:
                    CommandWrite();
                    break;

                case TDC_SEEK_BLOCK:
                    CommandSeekBlock();
                    break;

                case TDC_WRITE_FILEMARK:
                    CommandWriteFilemark();
                    break;

                case TDC_SPACE:
                    CommandSpace();
                    break;

                case TDC_VERIFY:
                    CommandVerify();
                    break;

                case TDC_RECOVER_BUFFERED:
                    CommandRecoverBuffered();
                    break;

                case TDC_MODE_SELECT:
                    _modeSelectLength = Cdb[4];
                    _modeSelectSave = (Cdb[5] & 0x40) != 0;
                    if (_modeSelectLength > TDC_MODE_LIST_BYTES)
                    {
                        // The list is 24 bytes in all (section 9.3.5).
                        Illegal(TDC_X_BADP);
                        break;
                    }
                    if (_modeSelectLength == 0)
                    {
                        Good();
                        break;
                    }
                    // Applied, and status queued, when the last byte arrives.
                    ReceiveData((int)TargetStore.DiskData, _modeSelectLength);
                    break;

                case TDC_MODE_SENSE:
                    CommandModeSense();
                    break;

                case TDC_RESERVE_UNIT:
                case TDC_RELEASE_UNIT:
                    // Reservation keeps other initiators out (RESERVATION CONFLICT).
                    // The ND-100 is the only initiator on this bus, and the target
                    // base does not record which initiator selected it, so there is
                    // nobody to keep out: both commands complete.
                    Good();
                    break;

                case TDC_ERASE:
                    CommandErase();
                    break;

                case TDC_LOAD_UNLOAD:
                    CommandLoadUnload();
                    break;

                case TDC_SEND_DIAGNOSTIC:
                    CommandSendDiagnostic();
                    break;

                case TDC_PREVENT_ALLOW:
                    // Only the front LED (section 9.3.7).
                    Good();
                    break;

                case TDC_READ_DATA_BUFFER:
                {
                    // SCSI-2 READ BUFFER: mode in byte 1 bits 0-2, allocation length
                    // in bytes 6-8. Only mode 000b (header and data) is known for this
                    // drive: the Tandberg manual describes exactly that layout
                    // (section 9.3.10: four-byte header, then the buffer data). Any
                    // other mode is refused loudly. Length 0 is no data and not an
                    // error; never more than header + available length.
                    if ((Cdb[1] & 0x07) != 0)
                    {
                        TdcError($"READ BUFFER mode {Cdb[1] & 0x07} is not supported");
                        Illegal(TDC_X_BADC);
                        break;
                    }
                    int alloc = (Cdb[6] << 16) | BinaryPrimitives.ReadUInt16BigEndian(Cdb.Slice(7));
                    int max = TDC_DATA_BUFFER_HEADER + TDC_DATA_BUFFER_AVAILABLE;
                    if (alloc > max)
                    {
                        alloc = max;
                    }
                    if (alloc > 0)
                    {
                        SendData(TargetStore.DiskData, alloc);
                    }
                    Good();
                    break;
                }

                case TDC_WRITE_DATA_BUFFER:
                {
                    // SCSI-2 WRITE BUFFER: mode in byte 1 bits 0-2, transfer length in
                    // bytes 6-8. Only mode 000b (header and data, section 9.3.23 of
                    // the Tandberg manual) is known; other modes, among them download
                    // microcode, are refused loudly. A length above header +
                    // available length is ILLEGAL REQUEST and no data is taken
                    // (section 9.3.23).
                    if ((Cdb[1] & 0x07) != 0)
                    {
                        TdcError($"WRITE BUFFER mode {Cdb[1] & 0x07} is not supported");
                        Illegal(TDC_X_BADC);
                        break;
                    }
                    int len = (Cdb[6] << 16) | BinaryPrimitives.ReadUInt16BigEndian(Cdb.Slice(7));
                    if (len > TDC_DATA_BUFFER_HEADER + TDC_DATA_BUFFER_AVAILABLE)
                    {
                        Illegal(TDC_X_BADC);
                        break;
                    }
                    if (len > 0)
                    {
                        ReceiveData((int)TargetStore.DiskData, len);
                    }
                    Good();
                    break;
                }

                case TDC_COPY:
                    // Copy (section 9.3.1) makes the drive an initiator that reads a
                    // disk on the same bus. Not modelled; refused loudly, nd100x
                    // BUGS.md (C6) and the header of this file.
                    TdcError("COPY is not supported");
                    Illegal(TDC_X_ILCM);
                    break;

                default:
                    if (DebugLogOn)
                    {
                        TdcLog($"command 0x{cmd:X2} *** UNKNOWN ***");
                    }
                    Illegal(TDC_X_ILCM);
                    break;
            }
        }

        #endregion Commands

        #region Reset

        /// <summary>
        /// Power-on and SCSI bus reset: saved mode parameters back in force, Unit
        /// Attention posted (section 8.6.2: "The first command sent by each
        /// Initiator to the Drive after a SCSI-bus reset condition causes ... UNIT
        /// ATTENTION").
        /// </summary>
        private void ResetState()
        {
            Tape.Flush();
            _density = _savedDensity;
            _bufferedMode = _savedBufferedMode;
            _savedVendor.AsSpan().CopyTo(_vendor);
            UnitAttentionPending = true;
            _writeError = false;
            _blockCounter = 0;
            _filemarkCounter = 0;
            ClearSense();
        }

        /// <inheritdoc/>
        internal override void BusWasReset()
        {
            ResetState();
        }

        /// <summary>
        /// Write any cached part of the tape image back to the image
        /// (nd100x scsi_tape_flush).
        /// </summary>
        public void Flush()
        {
            Tape.Flush();
        }

        #endregion Reset

        #region Big-endian helpers

        // EVERY multi-byte field in a SCSI CDB or data-in payload is big-endian
        // (MSB first). BinaryPrimitives has no 24-bit form, so these two do it.

        private static void PutU24(Span<byte> dst, uint value)
        {
            dst[0] = (byte)(value >> 16);
            dst[1] = (byte)(value >> 8);
            dst[2] = (byte)value;
        }

        private static uint GetU24(ReadOnlySpan<byte> src)
        {
            return ((uint)src[0] << 16) | ((uint)src[1] << 8) | src[2];
        }

        /// <summary>Copy an ASCII string into the reply, one byte per character.</summary>
        private static void PutAscii(Span<byte> dst, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                dst[i] = (byte)text[i];
            }
        }

        #endregion Big-endian helpers
    }
}
