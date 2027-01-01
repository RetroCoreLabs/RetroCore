//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Abstractions.Chips;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

// TODO: Find out what is the correct response for ReadData register
// TODO: Implement missing "FloppyFunction's"

namespace RetroCore.Buses.NDBus
{

    /// <summary>
    /// Floppy Disk Controller - 3112
    /// 3112 is the 8 inch and 5.25 inch floppy controller + streamer controller card
    /// 
    /// https://www.ndwiki.org/wiki/3112
    ///
    /// Alternative: https://www.ndwiki.org/wiki/3027 (only 8 inceh and no streamer)
    /// 
    /// Thumb Wheel
    /// 0 = 1560
    /// 1 = 1570
    /// Implemented in according to the
    /// * "ND-11.015.01 Floppy Disk Controller 3027".pdf
    /// * "ND-11.012.01 FLOPPY DISK SYSTEM.PDF"
    ///
    /// Source code of SINTRAN III J VSX
    /// PDF - Print page 507 (actual PDF page 508)
    /// </summary>
    ///

    /*
	 https://www.ndwiki.org/wiki/ND_floppy_disks

	Format	Identification	Sector size			Sectors/t	Tracks/s	Sides/Density	Capacity pages
	0b		IBM SYS-32-II	512 bytes/sector	8			77			SS/SD			154
	17b		Non IBM			1024 bytes/sector	8			77			DS/DD			616

	* The 8" Norsk Data format 0b was 512 bytes/sector, single sided/single density, 8 sectors per track, 77 tracks. 
	* The total capacity was 154 pages of 2048 bytes per page. Of this 148 pages could be allocated for files.
	* 
	* The 5 1/4" Norsk Data format 17b was 1024 bytes/sector, double sided/double density, 8 sectors per track, 77 tracks per side. 
	* The total capacity was 616 pages. Of this 612 pages could be allocated for files. 
	* 
	* Note that "double density" is actually so-called "1.2MB high density" format in PC terminology, sometimes called "DS/HD" or "MF2-HD". The 5 1/4" media is typically labelled "DS,HD 96TPI".
	* 
	* The floppy controller could use any of its supported formats on any media, 8" or 5 1/4", so it is also possible to have a format 17b 8" floppy disk. 
	* This became feasible when media with higher density became available.
	*/
    [Chip(0,
        Name = "ND floppy DMA controller",
        Description = "Floppy and streamer controller with DMA",
        Manufacturer = "Norsk Data",
        PartNumber = "3112")]
    [ChipRegisterMap(typeof(NDBusFloppyDmaRegister), RegisterWidthBytes = 2)]
    public partial class NDBusFloppyDMA : NDBusDeviceBase
    {
        internal enum Register
        {
            /// <summary>
            /// Read data 
            /// 
            /// </summary>
            ReadData,

            /// <summary>
            /// Not used
            /// 
            /// DevNo +1
            /// </summary>
            NotUsed1,

            /// <summary>
            /// Read status register No. 1
            /// RSR1
            ///
            /// DevNo +2
            /// </summary>
            ReadStatusRegister1,

            /// <summary>
            /// Load control word
            /// WCWD
            /// 
            /// Devno + 3
            /// </summary>
            LoadControlWord,

            /// <summary>
            /// Read status register No. 2
            /// RSR2
            /// 
            /// DevNo + 4
            /// </summary>
            ReadStatusRegister2,

            /// <summary>
            /// Load Pointer High (bit 16-23)
            ///
            /// DevNo +5
            /// </summary>
            LoadPointerHigh,

            /// <summary>
            /// Unused
            ///
            /// DevNo +6
            /// </summary>
            NotUsed6,

            /// <summary>
            /// Load Pointer low / Load Data
            /// 
            /// DevNo +7
            /// </summary>
            LoadPointerLow

        }

        internal enum FloppyFunction
        {

            /// <summary>
            /// Read Data
            /// Data is read from the floppy disk to the ND-100 memory. The start address is given as the logical sector address,
            /// and a choice can be made between the wordecount and the number of sectors to indicate the length of the transfer.
            ///
            /// NOTE: The transfer will always start at the beginning of a sector, but the number of words to be read may be preset to any number of words.
            /// </summary>
            ReadData = 0x00,

            /// <summary>
            /// Write Data
            /// Same procedure as READ DATA, except that transfer is now from ND-100 to the diskette.
            /// </summary>
            WriteData = 0x01,

            /// <summary>
            /// FindEOF - Read Without datatransfer
            /// Same procedure as READ DATA, except that data is only read to the 1local buffer. There is no transfer to ND-100, except for the status.
            /// Bit 5 in status word 1 indicates if it is an EOF (deleted record).
            /// </summary>
            FindEOF = 0x02,

            /// <summary>
            /// Write EOF (Write Deleted Record)
            /// The sector given in the command block is read to the local memory and written back as a deleted record.
            /// </summary>
            WriteEOF = 0x05,

            /// <summary>
            /// Read extended status (036 octal, ND-11.021.1 section 4.1.7).
            /// Board number, micro program version, buffer start and size, Z80 registers, status
            /// words and streamer status bytes are written to the ND-100 memory as if a READ DATA
            /// were performed. The firmware (34300G 03F8H-0462H) clamps the word count to 23.
            /// </summary>
            ReadExtendedStatus = 0x1E,

            /// <summary>
            /// Format Floppy
            /// The floppy disk placed in the specified drive is formatted to the format given in the command word.
            /// </summary>
            FormatFloppy = 0x21,

            /// <summary>
            /// Read format
            /// The format is read from the floppy disk and returned to status word two. The disk address and the format of the command field indicates where the format should be read.
            /// </summary>
            ReadFormat = 0x22,

            /// <summary>
            /// Read deleted record
            /// Reads data from a record marked as a deleted record, and transfers them to ND-100.
            /// </summary>
            ReadDeletedRecord = 0x23,

            /// <summary>
            /// Write deleted record
            /// Writes a record from ND-100 and marks it as a deleted record.
            /// </summary>
            WriteDeletedRecord = 0x24,

            /// <summary>
            /// Copy floppy
            /// Copies from one drive to another. The entire floppy is copied.
            /// </summary>
            CopyFloppy = 0x2C,

            /// <summary>
            /// Format Track
            /// One track on one side is formatted. This command can be used to make IBM compatible diskettes.
            /// NOTE: The track address must be given as logical address to the first sector of the track. ——
            /// </summary>
            FormatTrack = 0x2D,

            /// <summary>
            /// Check Floppy
            /// Data is read to the controllers 1local memory to test for CRC-errors.
            /// The test halts with the first discovered error. The address of the erroneous sector is held in LAST MEMADR. in the status field.
            /// </summary>
            CheckFloppy = 0x2E,


            /// <summary>
            /// Identify Floppy
            /// </summary>
            IdentifyFloppy = 0x38
        }

        internal enum ErrorCode
        {
            TRANSFER_OK = 0,
            CRC_ERROR = 5,
            SECTOR_NOT_FOUND = 6,
            TRACK_NOT_FOUND = 7,
            FORMAT_NOT_FOUND = 8,      // oct 10
            CANNOT_FORMAT = 9,         // oct 11: diskette defect, impossible to format (ND-11.021.1 section 3.9)
            WRITE_PROTECTED = 14,      // oct 16 (value 14 dec; at RSR1 bits 9-14 reads back as octal 016)
            DRIVE_NOT_READY = 0x10, // oct 20

            /*
			FORMAT NOT FOUND = oct 10
			DISKETTE DEFECT (IMPOSSIBLE TO FORMAT) = oct 11
			FORMAT MISMATCH = oct 12
			ILLEGAL FORMAT SPECIFIED oct 13
			SINGLE SIDED DISKETTE INSERTED oct 14
			DOUBLE SIDED DISKETTE INSERTED oct 15
			wRITE PROTECTED DISKETTE/CARTRIGE oct 16
			DELETED RECORD = oct 17 
			DRIVE NOT READV = oct 20
			CONTROLLER Busv ON START = oct 21
			LOST DATA(OVER 0R UNDERRUN) = oct 22
			TRACK ZERO NOT DETECTED = oct 23
			vco FREQUENCV OUT OF RANGE = oct 24
			MICROPROGRAM OUT OF RANGE = oct 25
			TIMEOUT = oct 26
			UNDEFINED ERROR = oct 27
			*/

            MICROPROGRAM_OUT_OF_RANGE = 0x15, // oct 25: the Z80 ran into FFH = RST 38H (ROM 0038H -> 1EAEH)
            TIMEOUT = 0x16,                   // oct 26: the NMI watchdog (ROM 0066H-0075H -> 1EB0H)
            TRACK_OUT_OF_RANGE = 0x18, // oct 30
            // The three bus errors: the ND-100's memory did not answer a cycle of the card. The
            // numbers are 40, 41 and 42 octal in the error code tables of ND-06.015.02 (ND-100
            // Functional Description), ND-60.128.5 (SINTRAN III Reference Manual) and the Monitor
            // Calls manual; the list in the comment below is one too high for them.
            BUS_ERROR_COMMAND_FETCH = 0x20,   // oct 40
            BUS_ERROR_STATUS_TRANSFER = 0x21, // oct 41
            BUS_ERROR_DATA_TRANSFER = 0x22,   // oct 42
            ILLEGAL_COMMAND = 0x23,    // oct 43: a function code the firmware does not know (ND-11.021.1 section 3.9)
            /*
			COMPARE ERROR(DURING COMPARE OF DATA) = oct 32
			INTERNAL DMA ERRORS = oct 33
			ND-100 BUS ERROR COMMAND FETCH = oct 41
			ND-100 BUS ERROR STATUS TRANSFER = oct 42
			ND-IDO BUS ERROR DATA TRANSFER = oct 43
			ILLEGAL COMMAND = oct 43
			WORDCOUNT NOT ZERO = oct 44
			ILLEGAL COMPETION(CONT.TRANSF) = oct 45
			ADR-REG ERROR = 46
			*/

            NO_BOOTSTRAP_FOUND_ON_DISKETTE = 0x28, // Oct 50
            WRONG_BOOTSTRAP = 0x29,                // Oct 51 (TOO OLD FLO—MON VERSION)
            RAM_ERROR = 0x39,                      // oct 71 (57 dec)
            /*
			STREAMER HANDSHAKE ERROR = 60
			STREAMER STATUS TRANSFER ERROR = 61
			BAD CARTRIGE = 62
			NO CARTRIGE INSTALLED = 63
			END OF TAPE, CARTRIGE FULL = 64
			STREAMER DRIVE ERROR = 65
			UNIDENTIFIED EXCEPTION = 66
			ILLEGAL COMMAND TO STREAMER = 67
			PROM CHECKSUM ERROR = oct 70
			RAM ERROR = oct 71
			CTC ERROR = oct 72
			DMACTRL ERROR = oct 73 (selftest error)
			VCO ERROR = oct 74
			FLOPPv CONTROLLER ERROR = oct 75
			STREAMER DATA REGISTER ERROR = 76
			ND-100 REGISTER ERRROR = 77
			*/
        }

        /// <summary>
        /// Status Register 1 bits (IOX +2, Read)
        /// Read by CPU to check state of the floppy DMA controller.
        /// </summary>
        [Flags]
        internal enum StatusRegister1Bits : ushort
        {
            /// <summary>Bit 1: Interrupt enabled on ready for transfer</summary>
            InterruptEnabled = 1 << 1,
            /// <summary>Bit 2: Device active (controller busy)</summary>
            DeviceActive = 1 << 2,
            /// <summary>Bit 3: Device ready for transfer</summary>
            ReadyForTransfer = 1 << 3,
            /// <summary>Bit 4: Inclusive OR of bits in status register 2 (error indicator)</summary>
            InclusiveOrReg2 = 1 << 4,
            /// <summary>Bit 5: Deleted record / EOF</summary>
            DeletedRecord = 1 << 5,
            /// <summary>Bit 6: Internal retries on controller (no error)</summary>
            RetryOnController = 1 << 6,
            /// <summary>Bit 7: Hard error, no memory contact (serious error)</summary>
            HardError = 1 << 7,
            // Bits 8: Not used
            // Bits 9-14: Error code from controller (Listed in Section 4.4.20)
            /// <summary>Bit 15: Always 1 = Dual density controller (DMA, not PIO)</summary>
            DualDensityController = 1 << 15,
        }

        /// <summary>
        /// Control Word bits (IOX +3, Write)
        /// Written by CPU to configure the floppy DMA controller.
        /// </summary>
        [Flags]
        internal enum ControlWordBits : ushort
        {
            /// <summary>Bit 1: Enable interrupt on ready for transfer</summary>
            EnableInterrupt = 1 << 1,
            /// <summary>Bit 2: Activate autoload (boot from floppy)</summary>
            ActivateAutoload = 1 << 2,
            /// <summary>Bit 3: Test mode</summary>
            TestMode = 1 << 3,
            /// <summary>Bit 4: Device clear (deselects drive)</summary>
            DeviceClear = 1 << 4,
            /// <summary>Bit 5: Enable streamer (ND-11.021.1)</summary>
            EnableStreamer = 1 << 5,
            /// <summary>Bit 8: Fetch command and execute</summary>
            ExecuteCommand = 1 << 8,
            // Bits 9-13: Used when Bit 3 = 1 (Test mode), see page 16 of 3027 manual
        }

        /// <summary>
        /// Status Register 2 bits (IOX +4, Read)
        /// Format information read from diskette.
        /// </summary>
        [Flags]
        internal enum StatusRegister2Bits : ushort
        {
            /// <summary>Bit 0: Bytes per sector bit 0</summary>
            BytesPrSector0 = 1 << 0,
            /// <summary>Bit 1: Bytes per sector bit 1</summary>
            BytesPrSector1 = 1 << 1,
            /// <summary>Bit 2: Double sided</summary>
            DoubleSided = 1 << 2,
            /// <summary>Bit 3: Double density</summary>
            DoubleDensity = 1 << 3,
            // Bits 8-9: Selected unit, the rest is unused
        }




        private int selectedDrive; // -1 means no drive selected
        private StatusRegister1Bits rsr1;
        private ErrorCode errorCode = ErrorCode.TRANSFER_OK;

        private FloppyFunction command;



        uint pointerHI = 0;
        uint pointerLO = 0;
        uint readFormat = 0;

        // ---- Z80 firmware model used by the test mode (ND-11.021.1 chapter 7, ROM 34300G) ----

        /// <summary>Z80 RAM window modelled for the test mode: 2000H-5FFFH. RAM 1 is 2000H-27FFH
        /// (NDInsight FloppyDMA digest 07); the staging buffer at 2200H is 2048 bytes long, so the
        /// window is kept generously large. Test 6 reports the first address above it (6000H).</summary>
        internal const int Z80RamBase = 0x2000;
        internal const int Z80RamSize = 0x4000;
        /// <summary>sector_data_staging_buf (digest 07): the autoload reads the diskette's first
        /// 2048 bytes here before it scans for the '!' bootstrap signature (digest 04 steps 1-2).</summary>
        internal const int Z80StagingBuffer = 0x2200;
        internal const int BootBlockBytes = 2048;
        /// <summary>Block size of tests 9, 10 and 11.</summary>
        internal const int TestBlockBytes = 128;
        /// <summary>ND-100 words in the test 13/14 parameter field (ROM 1E1AH).</summary>
        private const int ParamFieldWords = 3;
        /// <summary>Sectors/tracks the tests 16, 17 and 18 can damage at the same time.</summary>
        private const int MaxDamaged = 8;
        /// <summary>Read extended status (036 octal), firmware 03F8H-0462H: board number 3112 =
        /// 0C28H (port 77H bit 7 set; 0C22H = 3106 otherwise), word 1 = sub version (bits 15-8) and
        /// micro program version (bits 7-0) = 0006H (version 6 = "G"), at most 23 words (17H).</summary>
        internal const ushort BoardNumber = 0x0C28;
        internal const ushort MicroprogramVersion = 0x0006;
        internal const int ExtStatusWords = 23;
        /// <summary>Test 1 watchdog: the NMI handler (ROM 0066H-0075H) counts (20AAH) down and
        /// raises error 026 when it reaches 0; the manual (section 3.10) calls it a ~10 s watchdog.
        /// One queued delay holds at most 65535 ticks, so the wait is chained: 80 x 65535 ticks.</summary>
        internal const int WatchdogChunks = 80;
        internal const ushort WatchdogChunkTicks = 65535;

        /// <summary>The controller's local Z80 RAM. Z80 address A is z80Ram[A - Z80RamBase]. The floppy
        /// monitor that SINTRAN boot floppies carry copies the rest of itself out of the staging
        /// buffer at 2200H with test 14 "Load Z80 to ND-100".</summary>
        private readonly byte[] z80Ram = new byte[Z80RamSize];
        private bool z80BootBlockStaged;   // z80Ram at 2200H holds the diskette's first 2048 bytes
        private ushort z80StackPointer;    // value loaded by test 22 and returned by test 23
        private bool watchdogActive;       // test 1 is running; the watchdog chain is live
        private int watchdogChunksLeft;    // delay chunks before the watchdog raises error 026
        /// <summary>Data-out register, read with IOX +0 (DLO = bits 0-7, DHI = bits 8-15).</summary>
        private ushort dataOut;
        /// <summary>FD1797 track register as test 24 moves it (restore, seek, step).</summary>
        private byte fdcTrack;
        /// <summary>The last control word written (bit 12 widens the track limit to 153).</summary>
        private ushort lastControlWord;

        /// <summary>
        /// One sector (or one whole track when Sector == 0) damaged by test 16, 17 or 18, and the
        /// error code a later read or check of it reports: 05 CRC error after test 16 (the data CRC
        /// is wrong), 06 sector not found after test 18 (the write track stopped after one sector,
        /// its ID field is gone), 07 track not found after test 17 (the whole track was rewritten
        /// with no ID fields). The codes are what the TPE FLOPPY-STREA PROVOKE-ERRORS command
        /// expects for codes 5, 6 and 7 after those tests. The image file is never written for
        /// these; the marks live here only. The side is not modelled (always side 0).
        /// </summary>
        private struct DamagedMark
        {
            public bool Used;
            public byte Unit;   // drive 0-3, from the one-hot FDVSEL bits 0-3 in POH
            public byte Track;  // FD1797 track register value (POM)
            public byte Sector; // FD1797 sector register value (POL), 1-based; 0 = whole track
            public ErrorCode Error;
        }
        private readonly DamagedMark[] damaged = new DamagedMark[MaxDamaged];




        public NDBusFloppyDMA(byte thumbwheel, byte maxunits = 4) : base("Floppy DMA", maxunits)
        {

            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01560"); // Floppy from o1560-1567
                    base.NDBusAddressLength = 8;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o21");
                    base.InterruptLevel = 11;
                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("01570"); // Floppy from o1570-1577
                    base.NDBusAddressLength = 8;
                    base.IdentCode = (ushort)Numeric.ParseIntValue("o22");
                    base.InterruptLevel = 11;
                    break;

                default:
                    throw new Exception($"Unexpected thumbweel code {thumbwheel} in {MemoryName}");
            }

            base.SetMemoryName($"Floppy DMA {Numeric.Num2Str(thumbwheel, trim: true)}");

        }
        override public void Reset()
        {
            selectedDrive = -1;
            errorCode = ErrorCode.TRANSFER_OK;

            // Master clear leaves the controller NOT ready for transfer: RSR1 (including bit 3,
            // ReadyForTransfer) is cleared outright. The driver gets RFT set by issuing a Device Clear,
            // or by completing a command -- not by the reset itself.
            //
            // This matters because the interrupt is gated on (InterruptEnabled && ReadyForTransfer). If
            // reset left RFT set, then simply writing EnableInterrupt to the control word straight after
            // a master clear would immediately raise a level-11 interrupt that real hardware would not.
            //
            // Matches the C reference emulator nd100x, src/devices/floppy/deviceFloppyDMA.c
            // FloppyDMA_Reset(): `data->status1.raw = 0;` -- where the corresponding
            // `readyForTransfer = true;` line is present but deliberately commented out.
            rsr1 = 0;

            pointerHI = 0;
            pointerLO = 0;
            readFormat = 0;

            // Firmware reset (ROM 34300G 003FH-0045H): DLO = 8, DHI = 0. The self-test writes
            // DLO/DHI only when it fails (01CAH/01D0H), so this is what IOX +0 reads until a
            // test or a command runs.
            dataOut = 0x0008;
            fdcTrack = 0;
            z80BootBlockStaged = false;
            z80StackPointer = 0;
            watchdogActive = false;
            watchdogChunksLeft = 0;
            lastControlWord = 0;
            StopByteLoad();
        }

        /// <summary>
        /// Set the controller state for boot.
        /// Called by the boot path after loading the BPUN bootstrapper into memory.
        /// Sets the selected drive so the bootstrap code can use the controller.
        /// </summary>
        public void InitializeForBoot(byte unit)
        {
            selectedDrive = unit;
            errorCode = ErrorCode.TRANSFER_OK;
            rsr1 = StatusRegister1Bits.ReadyForTransfer;
            // The host loaded the bootstrap itself, so the firmware's staging read (the
            // diskette's first 2048 bytes at Z80 2200H) has not happened. It is done on the
            // first test that needs it, from this unit (StageBootBlock).
            z80BootBlockStaged = false;
        }


        /// <inheritdoc/>
        public override ushort Read(int address) => ReadRegister(address, peek: false);

        /// <inheritdoc/>
        public override ushort Peek(int address) => ReadRegister(address, peek: true);

        /// <summary>
        /// The one place where a register number is turned into a word, for a read and for a look.
        /// </summary>
        /// <param name="address">
        /// The register number.
        /// </param>
        /// <param name="peek">
        /// True for a look: nothing in the card changes and nothing is logged.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private ushort ReadRegister(int address, bool peek)
        {
            Register r = (Register)address;
            ushort value = 0;

            switch (r)
            {
                case Register.ReadData:
                    // Data-out register (DLO/DHI). 0008H after a reset or device clear, cleared at
                    // the start of every test, written by tests 2, 3, 5, 6, 8, 11, 23 and 24, and
                    // holding status word 1 after every command completion (ROM 071CH/0721H).
                    // Tests 13/14/16/17/18 do NOT write status word 1 here, although ND-11.021.1
                    // section 7.2 says so (the ROM has no such write on those paths).
                    value = dataOut;
                    break;

                case Register.ReadStatusRegister1: // HARDWARE STATUS (HDEV+2)
                case Register.ReadStatusRegister2:
                    // Reading either status gives the same result.
                    // They are duplicated to make it possible for microprograms in the ND-100 CPU to perform both Binary Format Load and Mass Storage Load (1560 & 21560)
                    value = CalculateHardwareStatusWord();
                    break;

                default:
                    break;
            }
#if DEBUG_DETAIL
			if (!peek) Log($"Read from {r} value {Numeric.Num2Str(value)}");
#endif
            return value;
        }

        /// <summary>
        /// Hardware Status Word (IOX +2 / +4 read). Carries the handshake/summary flags and
        /// bit 15 "dual density controller" (always 1 on the DMA card — how SINTRAN detects the
        /// 3112), but NO numeric error code. ND-11.021.1 §3.7 / §3.1 Note 1 (+2 == +4).
        /// </summary>
        private ushort CalculateHardwareStatusWord()
        {
            StatusRegister1Bits s = rsr1 | StatusRegister1Bits.DualDensityController;
            // Bit 4 = "OR of errors": set whenever a non-zero error code is present (firmware
            // @06bc sets bit 4 if code != 0).
            if (errorCode != ErrorCode.TRANSFER_OK)
                s |= StatusRegister1Bits.InclusiveOrReg2;
            // Bit 14 "streamer interface present" (ND-11.021.1 section 3.7): a hardware strap,
            // set on a 3106/3112 floppy-and-streamer card. The TPE FLOPPY-STREA-C03 program uses
            // it to tell a 3112 from a 3027 (it reported "3027 Floppy DMA controller" while this
            // bit was 0).
            return (ushort)((ushort)s | (1 << 14));
        }

        /// <summary>
        /// Status Word 1 (command block +6 memory writeback). Carries the flags and the numeric
        /// error code in bits 9-14, with bit 15 CLEAR (dual-density belongs only on the IOX
        /// hardware status word, not here). ND-11.021.1 §3.4.
        /// </summary>
        private ushort CalculateStatusWord1()
        {
            StatusRegister1Bits s = rsr1; // low flags only -- NO dual-density (bit 15)
            if (errorCode != ErrorCode.TRANSFER_OK)
                s |= StatusRegister1Bits.InclusiveOrReg2;
            return (ushort)((ushort)s | ((int)errorCode << 9));
        }

        override public void Write(int address, ushort value)
        {
            Register r = (Register)address;
#if DEBUG_DETAIL
			Log($"{base.MemoryName}: Write to {r} value {Numeric.Num2Str(value)}");
#endif


            switch (r)
            {
                case Register.LoadControlWord:
                    ControlWordBits control = (ControlWordBits)value;
                    lastControlWord = value;

                    // Set IE bit in status from control
                    if ((control & ControlWordBits.EnableInterrupt) != 0)
                        rsr1 |= StatusRegister1Bits.InterruptEnabled;
                    else
                        rsr1 &= ~StatusRegister1Bits.InterruptEnabled;

                    bool activates = (control & (ControlWordBits.ActivateAutoload | ControlWordBits.ExecuteCommand)) != 0;

                    if ((control & ControlWordBits.DeviceClear) != 0 || activates)
                    {
                        // A clear restarts the Z80; a new command's ISR runs on top of a test 1
                        // loop and ends with its own NFINI. Either way the test 1 watchdog is
                        // off. (In the ROM the new command's RET lands back in the test 1 loop,
                        // 1D15H, and the watchdog keeps counting; that later error 026 is not
                        // modelled.)
                        watchdogActive = false;
                    }

                    if ((control & ControlWordBits.DeviceClear) != 0)
                    {
                        // Bit 4 restarts the Z80 (the TPE ACTIVATE-SELFTEST command is this bit
                        // followed by a wait for the self-test). The firmware reset (ROM
                        // 003BH-0049H) writes DLO = 8, DHI = 0 and NSTAT = 0 before the
                        // self-test, and a passed self-test writes nothing more (01CAH/01D0H
                        // are the failure path), so IOX +0 reads 0008H and the error bits are
                        // gone. The Z80 RAM is not cleared by the reset.
                        selectedDrive = -1;
                        dataOut = 0x0008;
                        errorCode = ErrorCode.TRANSFER_OK;
                        rsr1 &= ~(StatusRegister1Bits.HardError | StatusRegister1Bits.DeletedRecord
                                  | StatusRegister1Bits.RetryOnController | StatusRegister1Bits.DeviceActive);
                        rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                        z80StackPointer = 0;
                        StopByteLoad();
                    }

                    if (activates)
                    {
                        // Loading a control word with bit 2 or bit 8 activates the controller
                        // (ND-11.021.1 section 3.6): RFT drops and device active rises with the
                        // IOX, so the interrupt enable in the same word cannot fire on the OLD
                        // RFT. Before this was here, that early interrupt was taken and IDENTed
                        // by the program and the completion interrupt was then lost (TPE
                        // FLOPPY-STREA-C03: "Interrupt expected but not detected after transfer").
                        rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
                        rsr1 |= StatusRegister1Bits.DeviceActive;
                    }

                    // While the card sends a bootstrap byte by byte, a control word only asks for
                    // the next byte (NDBusFloppyDMA.Load.cs).
                    if (ByteLoadTakesControlWord()) break;
                    LookAtControlWord(control);

                    SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                        && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);

                    bool streamerEnabled = (control & ControlWordBits.EnableStreamer) != 0;

                    if ((control & ControlWordBits.ActivateAutoload) != 0)
                    {
                        // Load floppy monitor (FLO-LOAD, almost like BPUN from the first sector)
                        StartByteLoad(); // as the card's own program does it (NDBusFloppyDMA.Load.cs)
                    }
                    else if ((control & ControlWordBits.ExecuteCommand) != 0)
                    {
                        if ((control & ControlWordBits.TestMode) != 0)
                        {
                            // Test number = bits 9-15 (ROM 1CDDH-1CDFH: port 54H >> 1), not only
                            // bits 9-13 as the 3027 manual says.
                            ExecuteTest((value >> 9) & 0x7F);
                        }
                        else
                        {
                            if (streamerEnabled)
                                ExecuteStreamerGo();
                            else
                                ExecuteFloppyGo();
                        }
                    }
                    break;

                case Register.LoadPointerHigh: // bit 16-23
                    pointerHI = value;
                    break;

                case Register.LoadPointerLow: // Load pointer low / load data
                    pointerLO = value;
                    break;
            }
        }

        // ---- Autoload / boot error image (native ND-100 print routine + message text) ----
        //
        // When an autoload/boot fails, the 3112 firmware DMAs a small self-contained native
        // ND-100 program into the ND-100 first page and runs it from word 0 to print the failure
        // on the console. Doc: NDInsight\SINTRAN\Devices\FloppyDMA\04-boot-and-autoload.md §4.4.
        //
        // The firmware ALWAYS copies the 0x3A-byte LOAD-ERROR image first, then either patches
        // the two octal error digits into it, OR (for wrong-bootstrap = 51 oct) overlays the
        // "** WRONG BOOTSTTRAP ! **" text at byte offset 0x39. Verified in Ghidra @1f2f-1f6f.
        // These are the EXACT Z80 ROM bytes (@1a92 and @1acc), so it prints identically to HW.
        // Captures: RetroGhidra\N100-FLOPPY-3112\ND Code\{Load_error.txt, wrong_bootstrap.txt}.

        /// <summary>The 0x3A-byte LOAD-ERROR image (ND-100 code + "  ** LOAD-ERROR:    00 **") — Z80 ROM @1a92.</summary>
        private static readonly byte[] LoadErrorImage =
        {
            // -- ND-100 code (13 words) --
            0x50, 0x0D, 0xF1, 0x27, 0xCC, 0x69, 0xF3, 0x00, 0xE8, 0xC6, 0xFA, 0x9D, 0xA8, 0xFE,
            0xC4, 0x80, 0xC4, 0x29, 0xD2, 0x00, 0xE8, 0xC5, 0xF7, 0x01, 0xA8, 0xF8,
            // -- message text: FF SI CR LF "  ** LOAD-ERROR:    00 **" CR LF ' --
            0x0C, 0x0F, 0x0D, 0x0A, 0x20, 0x20, 0x2A, 0x2A, 0x20, 0x4C, 0x4F, 0x41, 0x44, 0x2D,
            0x45, 0x52, 0x52, 0x4F, 0x52, 0x3A, 0x20, 0x20, 0x20, 0x20, 0x30, 0x30, 0x20, 0x2A,
            0x2A, 0x0D, 0x0A, 0x27
        };

        /// <summary>The 0x1C-byte "** WRONG BOOTSTTRAP ! **" text — Z80 ROM @1acc (firmware's "BOOTSTTRAP" typo preserved).</summary>
        private static readonly byte[] WrongBootstrapText =
        {
            0x20, 0x2A, 0x2A, 0x20, 0x57, 0x52, 0x4F, 0x4E, 0x47, 0x20, 0x42, 0x4F, 0x4F, 0x54,
            0x53, 0x54, 0x54, 0x52, 0x41, 0x50, 0x20, 0x21, 0x20, 0x2A, 0x2A, 0x0D, 0x0A, 0x27
        };

        private const int WrongBootstrapOverlayOffset = 0x39; // byte offset the WRONG text overlays at (@1f49: DE=2239)
        private const int ErrorDigitLowOffset = 0x33;         // byte offset of the low octal digit (@1f54: HL=2233)
        private const int WrongBootstrapCodeOctal = 0x29;     // 51 octal = WRONG_BOOTSTRAP (@1f3f: CP 0x29)
        private const int LoadErrorImageEntry = 0;            // ND-100 word the image is executed from

        /// <summary>
        /// Build and DMA the on-card boot error image into ND-100 memory (first page), byte-for-byte
        /// as the 3112 firmware does (@1f2f-1f6f), so the ND-100 prints the failure on the console
        /// when run from word 0. For wrong-bootstrap (51 oct) the "** WRONG BOOTSTTRAP ! **" text is
        /// overlaid after the LOAD-ERROR text; otherwise the two octal error digits are patched in.
        /// Returns the ND-100 word entry point.
        /// </summary>
        internal int DmaAutoloadErrorImage(ErrorCode code, uint address = LoadErrorImageEntry)
        {
            int c = (int)code & 0x3F;

            byte[] buf;
            if (c == WrongBootstrapCodeOctal)
            {
                // Wrong-bootstrap: LOAD-ERROR image up to the overlay point, then the WRONG text.
                buf = new byte[WrongBootstrapOverlayOffset + WrongBootstrapText.Length];
                Array.Copy(LoadErrorImage, 0, buf, 0, WrongBootstrapOverlayOffset);
                Array.Copy(WrongBootstrapText, 0, buf, WrongBootstrapOverlayOffset, WrongBootstrapText.Length);
            }
            else
            {
                // Everything else: LOAD-ERROR image with the two octal digits patched in.
                buf = (byte[])LoadErrorImage.Clone();
                buf[ErrorDigitLowOffset - 1] = (byte)('0' + ((c >> 3) & 7)); // high octal digit
                buf[ErrorDigitLowOffset] = (byte)('0' + (c & 7));            // low octal digit
            }

            // DMA the byte buffer to ND-100 memory as big-endian 16-bit words (the byte->word
            // conversion the card's PAL performs), starting at the first page (word 0).
            for (int i = 0; i < buf.Length; i += 2)
            {
                ushort w = (ushort)((buf[i] << 8) | (i + 1 < buf.Length ? buf[i + 1] : 0));
                // A machine with no memory at its first page has nowhere to take the message.
                if (!TryDMAWrite(address + (uint)(i >> 1), w))
                {
                    Log("Autoload: no memory for the boot error image");
                    break;
                }
            }

            Log($"Autoload: DMA'd boot error image (code {Numeric.Num2Str((ushort)c, 2)}, {buf.Length} bytes) to ND-100 first page");
            return LoadErrorImageEntry;
        }

        /// <summary>
        /// Host boot-path entry point (cross-assembly: the ErrorCode enum is internal). Reports
        /// "no bootstrap found on diskette" (error 50 oct) by DMA-ing the LOAD-ERROR image into
        /// ND-100 memory, and returns the word entry point the CPU should run to print it.
        /// </summary>
        public int LoadNoBootstrapErrorImage()
        {
            errorCode = ErrorCode.NO_BOOTSTRAP_FOUND_ON_DISKETTE;
            return DmaAutoloadErrorImage(errorCode);
        }

        // ---- Z80 RAM model helpers (test mode) ----

        /// <summary>
        /// The first 128 bytes of the Z80 firmware ROM 34300G (0000H-007FH: RST vectors and the
        /// interrupt vector table at 0076H), served to test 5 so that a program reading the ROM
        /// through the controller gets the real bytes. The TPE FLOPPY-STREA-C03 program reads
        /// 0060H and 0061H to name the card and its micro program. The rest of the 8 KB ROM is
        /// not held here; a test 5 read elsewhere in 0000H-1FFFH returns 0.
        /// </summary>
        private static readonly byte[] Z80RomHead =
        {
            0xDB, 0x61, 0x3E, 0x01, 0xD3, 0x74, 0x18, 0x33, 0xD7, 0x21, 0x00, 0x00, 0x39, 0xC3, 0xF8, 0x1E,
            0xE3, 0xD5, 0xC5, 0xF5, 0xDD, 0xE5, 0xE5, 0xC9, 0xE1, 0xDD, 0xE1, 0xF1, 0xC1, 0xD1, 0xE3, 0xC9,
            0xF3, 0xD5, 0x1E, 0x01, 0x16, 0x03, 0x18, 0x38, 0xF3, 0xD5, 0x1E, 0xC5, 0x16, 0x01, 0x18, 0x30,
            0xE5, 0x21, 0x10, 0x00, 0xE3, 0xED, 0x4D, 0x9B, 0xC3, 0xAE, 0x1E, 0x3E, 0x02, 0xD3, 0x70, 0x3E,
            0x08, 0xD3, 0x54, 0xAF, 0x67, 0xD3, 0x55, 0xD3, 0x56, 0x18, 0x3B, 0xF5, 0x78, 0x06, 0x00, 0xCD,
            0x57, 0x00, 0x3D, 0x20, 0xFA, 0xF1, 0xC9, 0xED, 0x4F, 0xED, 0x4F, 0x00, 0x00, 0x10, 0xF8, 0xC9,
            0xED, 0x59, 0xED, 0x51, 0xD1, 0xC9, 0xF5, 0xE5, 0x21, 0xAA, 0x20, 0x35, 0xE1, 0x28, 0x03, 0xF1,
            0xED, 0x45, 0xF1, 0xC3, 0xB0, 0x1E, 0x0C, 0x03, 0xBD, 0x18, 0x0F, 0x0D, 0x88, 0x05, 0x4A, 0x0C,
        };

        /// <summary>Z80 address to index into z80Ram, or -1 when outside the modelled window.</summary>
        private static int Z80RamIndex(int z80Address)
        {
            if (z80Address < Z80RamBase || z80Address >= Z80RamBase + Z80RamSize)
                return -1;
            return z80Address - Z80RamBase;
        }

        /// <summary>Byte at a Z80 address for test 5: ROM head, RAM window, else 0.</summary>
        private byte Z80ReadByte(int z80Address)
        {
            if (z80Address >= 0 && z80Address < Z80RomHead.Length)
                return Z80RomHead[z80Address];
            int idx = Z80RamIndex(z80Address);
            return idx >= 0 ? z80Ram[idx] : (byte)0;
        }

        /// <summary>Test-only view of the Z80 RAM byte at a Z80 address (0 outside the window).</summary>
        internal byte DbgZ80Ram(int z80Address)
        {
            int idx = Z80RamIndex(z80Address);
            return idx >= 0 ? z80Ram[idx] : (byte)0;
        }

        /// <summary>Test-only write of a Z80 RAM byte (ignored outside the window).</summary>
        internal void DbgSetZ80Ram(int z80Address, byte value)
        {
            int idx = Z80RamIndex(z80Address);
            if (idx >= 0) z80Ram[idx] = value;
        }

        /// <summary>24-bit pointer POH:POM:POL (IOX +5 = bits 16-23, IOX +7 = bits 0-15).</summary>
        private uint Pointer24 => ((pointerHI & 0xFF) << 16) | (pointerLO & 0xFFFF);

        /// <summary>The unit the staging read and test 24 use when no command has selected one:
        /// drive 0 (the self-test selects and restores drive 0, ND-11.021.1 section 6.1).</summary>
        private byte CurrentUnit => (byte)(selectedDrive >= 0 && selectedDrive < 4 ? selectedDrive : 0);

        /// <summary>
        /// Fill the Z80 staging buffer at 2200H with the first 2048 bytes of the diskette, which
        /// is what the firmware's autoload does before it scans for the '!' bootstrap signature
        /// (digest 04, steps 1-2). The host's boot path (LoadBootStrapperFromFloppy) bypasses the
        /// autoload and loads the bootstrap itself, so the buffer is filled here, on the first
        /// test that needs it or on an autoload. Returns true when the buffer holds the data.
        /// </summary>
        private bool StageBootBlock(byte unit)
        {
            if (z80BootBlockStaged)
                return true;

            int idx = Z80RamIndex(Z80StagingBuffer);
            if (idx < 0 || idx + BootBlockBytes > Z80RamSize)
                return false;

            byte[] block = ReadBlockFromStorage(unit, 0, BootBlockBytes);
            if (block == null || block.Length < BootBlockBytes)
            {
                Log($"test mode: could not read the first {BootBlockBytes} bytes of floppy unit {unit}");
                return false;
            }

            Array.Copy(block, 0, z80Ram, idx, BootBlockBytes);
            ReturnBlockBuffer(block);
            z80BootBlockStaged = true;
            Log($"staged the first {BootBlockBytes} bytes of unit {unit} at Z80 {Z80StagingBuffer:X4}H");
            return true;
        }

        /// <summary>
        /// Copy byteCount bytes between Z80 RAM and ND-100 memory, the way the card's AM9517
        /// channel 2 and byte/word packer do it for tests 9, 10, 13 and 14 (firmware 0474H/047AH).
        /// ND-100 words are big-endian on that path: the byte at the even Z80 address is the high
        /// byte of the word (firmware 043CH-0449H byte-swaps its own stores before a Z80 to ND-100
        /// DMA, and the command parser takes the command code from the odd byte 2081H). The
        /// ND-100 side moves floor(byteCount/2) words (DMA-end check at 05B5H: SRL D / RR E); what
        /// the hardware does with the last byte of an odd count is not in the ROM, so an odd last
        /// byte is not moved here. Returns false when the Z80 range is outside the modelled window.
        /// </summary>
        private bool CopyZ80Nd100(uint ndAddress, int z80Address, int byteCount, bool toNd100)
        {
            int idx = Z80RamIndex(z80Address);
            if (idx < 0 || byteCount > Z80RamSize || idx + byteCount > Z80RamSize)
            {
                Log($"test mode: Z80 range {z80Address:X4}+{byteCount} is outside the modelled RAM window");
                return false;
            }

            int words = byteCount / 2;
            for (int w = 0; w < words; w++)
            {
                int i = idx + 2 * w;
                if (toNd100)
                {
                    // No memory at the address: the move stops. For the ND-100 that is silent
                    // (tests 13 and 14: the failure is kept in Z80 RAM only).
                    if (!TryDMAWrite(ndAddress + (uint)w, (ushort)((z80Ram[i] << 8) | z80Ram[i + 1])))
                    {
                        return true;
                    }
                }
                else
                {
                    int read = DMAReadOrFail(ndAddress + (uint)w);
                    if (read < 0)
                    {
                        return true;
                    }
                    ushort word = (ushort)read;
                    z80Ram[i] = (byte)(word >> 8);
                    z80Ram[i + 1] = (byte)(word & 0xFF);
                }
            }
            return true;
        }

        // ---- Diskette damage marks (tests 16, 17, 18) ----
        // Nothing is written to the image file; the marks are checked by the read and check
        // commands and cleared by the write and format commands.

        /// <summary>Drive number from a FDVSEL byte: bits 0-3 are the one-hot drive selects
        /// (firmware 0B2CH-0B30H builds 1 &lt;&lt; drive, 1193H-119DH turns it back into a number).
        /// No bit set: drive 0.</summary>
        private static byte FdvselToUnit(byte fdvsel)
        {
            for (byte unit = 0; unit < 4; unit++)
                if ((fdvsel & (1 << unit)) != 0)
                    return unit;
            return 0;
        }

        private void DamageMark(byte unit, byte track, byte sector, ErrorCode error)
        {
            for (int i = 0; i < MaxDamaged; i++)
            {
                if (!damaged[i].Used)
                {
                    damaged[i].Used = true;
                    damaged[i].Unit = unit;
                    damaged[i].Track = track;
                    damaged[i].Sector = sector;
                    damaged[i].Error = error;
                    return;
                }
            }
            Log($"damage list full, unit {unit} track {track} sector {sector} not marked");
        }

        /// <summary>
        /// Sectors per track the way the firmware splits a logical sector (0B4BH-0B72H): 8 for the
        /// ND 512- and 1024-byte formats (315392 and 1261568 byte images); 26 for the 128- and
        /// 256-byte IBM formats is taken from the IBM 3740 layout, not from the ROM (inferred).
        /// </summary>
        private static uint SectorsPerTrack(uint bytesPrSector)
        {
            return bytesPrSector >= 512 ? 8u : 26u;
        }

        /// <summary>
        /// Logical sector to track, side, sector the way the firmware does it (0B4BH-0B72H): the
        /// logical number is divided by the sectors per track; with a double-sided format the
        /// quotient is halved and the bit shifted out is the side. So
        /// logical = (track * sides + side) * spt + (sector - 1).
        /// </summary>
        private static void LogicalToPhysical(uint logical, uint bytesPrSector, bool doubleSided,
                                              out byte track, out byte side, out byte sector)
        {
            uint spt = SectorsPerTrack(bytesPrSector);
            uint q = logical / spt;
            sector = (byte)(logical % spt + 1);
            side = doubleSided ? (byte)(q & 1) : (byte)0;
            track = (byte)(doubleSided ? (q >> 1) : q);
        }

        /// <summary>
        /// Format floppy and format track, as the card's program does them (ROM 12B4H, 12E9H):
        /// every sector of the diskette (tracks 0 to 76, 10D9H-1111H), or of the one track that
        /// holds the command's disk address, is written with the card's filling: E5H in single
        /// density, 40H in double (command word bit 11). The sectors go to the image file one
        /// track at a time.
        ///
        /// An image file is known by its size (see the read format command), so a format with
        /// another sector size or number of sides would make the file another diskette the next
        /// time it is opened. Such a format ends as error 11 octal, a diskette that cannot be
        /// formatted, and writes nothing. A file of another size than the two ND formats is
        /// formatted as asked.
        /// </summary>
        /// <param name="unit">Drive unit.</param>
        /// <param name="whole">True for format floppy, false for format track.</param>
        /// <param name="diskAddress">Logical sector from the command block (format track only).</param>
        /// <param name="bytesPrSector">Sector size from the command word.</param>
        /// <param name="doubleSided">Command word bit 10.</param>
        /// <param name="doubleDensity">Command word bit 11.</param>
        /// <param name="floppySize">Size of the image file in bytes.</param>
        /// <returns>The error code for status word 1; TRANSFER_OK when every sector is written.</returns>
        private ErrorCode FormatSectors(byte unit, bool whole, uint diskAddress, uint bytesPrSector,
                                        bool doubleSided, bool doubleDensity, long floppySize)
        {
            if (floppySize == 0 || BlockWriteCallback == null)
                return ErrorCode.DRIVE_NOT_READY;
            if (IsDeviceReadOnly(unit))
                return ErrorCode.WRITE_PROTECTED;

            bool known = false;
            uint mediaBytesPrSector = 0;
            bool mediaDoubleSided = false;
            if (floppySize == 315392)
            {
                known = true;
                mediaBytesPrSector = 512;
            }
            else if (floppySize >= 1261568)
            {
                known = true;
                mediaBytesPrSector = 1024;
                mediaDoubleSided = true;
            }
            if (known && (bytesPrSector != mediaBytesPrSector || doubleSided != mediaDoubleSided))
                return ErrorCode.CANNOT_FORMAT;

            uint spt = SectorsPerTrack(bytesPrSector);
            uint tracks = whole ? 77u * (doubleSided ? 2u : 1u) : 1u;
            uint first = whole ? 0u : diskAddress;
            first -= first % spt;

            int trackBytes = (int)(spt * bytesPrSector);
            byte[] track = new byte[trackBytes];
            Array.Fill(track, doubleDensity ? (byte)0x40 : (byte)0xE5);

            for (uint t = 0; t < tracks; t++)
            {
                long position = (long)(first + t * spt) * bytesPrSector;
                if (!WriteBlockToStorage(unit, position, track, trackBytes))
                    return ErrorCode.CANNOT_FORMAT;
            }
            return ErrorCode.TRANSFER_OK;
        }

        /// <summary>First logical sector in [first, first + count) of this unit that carries a
        /// damage mark, or -1; error gets the mark's code. Marks are recorded for side 0 only
        /// (the side a test 16/17/18 write lands on is not modelled).</summary>
        private int DamageFirst(byte unit, uint first, uint count, uint bytesPrSector, bool doubleSided,
                                out ErrorCode error)
        {
            error = ErrorCode.TRANSFER_OK;
            for (uint logical = first; logical < first + count; logical++)
            {
                LogicalToPhysical(logical, bytesPrSector, doubleSided, out byte track, out byte side, out byte sector);
                if (side != 0)
                    continue;
                for (int i = 0; i < MaxDamaged; i++)
                {
                    if (damaged[i].Used && damaged[i].Unit == unit && damaged[i].Track == track &&
                        (damaged[i].Sector == 0 || damaged[i].Sector == sector))
                    {
                        error = damaged[i].Error;
                        return (int)logical;
                    }
                }
            }
            return -1;
        }

        /// <summary>Clear the marks of the sectors in [first, first + count) of this unit (a write
        /// rewrites the CRC). A whole-track mark is cleared when any sector of the track is
        /// written (simplification).</summary>
        private void DamageClear(byte unit, uint first, uint count, uint bytesPrSector, bool doubleSided)
        {
            for (uint logical = first; logical < first + count; logical++)
            {
                LogicalToPhysical(logical, bytesPrSector, doubleSided, out byte track, out byte side, out byte sector);
                if (side != 0)
                    continue;
                for (int i = 0; i < MaxDamaged; i++)
                {
                    if (damaged[i].Used && damaged[i].Unit == unit && damaged[i].Track == track &&
                        (damaged[i].Sector == 0 || damaged[i].Sector == sector))
                    {
                        damaged[i].Used = false;
                    }
                }
            }
        }

        private void DamageClearUnit(byte unit)
        {
            for (int i = 0; i < MaxDamaged; i++)
                if (damaged[i].Unit == unit)
                    damaged[i].Used = false;
        }

        /// <summary>
        /// Test mode, modelled on the Z80 firmware ROM 34300G (test dispatcher at 1CDCH, jump
        /// table at 1CFBH, handlers 1D15H-1E0CH). The manual (ND-11.021.1 chapter 7) is used only
        /// where the ROM does the same thing; where they differ the ROM wins and the case says so.
        ///
        /// Entry (1CDCH-1CFAH): the test number is control word bits 9-15 ((CW &gt;&gt; 9) &amp; 7FH,
        /// port 54H shifted right once), DLO/DHI are cleared for EVERY test (1CE3H-1CE6H), then
        /// C = POL, B = POM, A = POH and the handler is jumped to. There is no range check in the
        /// ROM: numbers 26-127 index past the table into code bytes; the model logs them and finishes.
        ///
        /// Exit: every handler except test 1 (loops forever) and test 15 (jumps away) ends at
        /// 1D94H, OUT (57H),0 = NFINI: RFT set, no error bits. The firmware never looks at the
        /// interrupt enable bit; the interrupt on RFT with control word bit 1 set is card hardware
        /// (TestEnd).
        ///
        /// The data-out register (IOX +0) is written by tests 2, 3, 5, 6, 8, 11, 23 and 24 only
        /// (the complete list of OUT (54H)/(55H) in the ROM is at 0041H, 0045H, 01CAH, 01D0H,
        /// 071CH, 0721H, 1BF9H, 1BFBH, 1BFFH, 1CE4H, 1CE6H, 1D2BH, 1D2EH, 1D3DH, 1D40H). Tests 13,
        /// 14, 16, 17 and 18 do NOT write status word 1 there, although the manual (section 7.2)
        /// says they do.
        /// </summary>
        private void ExecuteTest(int test)
        {
            Log($"Executing test {test} (POH={pointerHI & 0xFF:X2} POL/POM={pointerLO & 0xFFFF:X4})");

            // Busy while the test runs; TestEnd clears it after the usual floppy delay.
            rsr1 |= StatusRegister1Bits.DeviceActive;
            rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
            SetInterruptBit(false);

            // 030EH-030FH: the host-command ISR clears the error code (2194H) for every control word.
            errorCode = ErrorCode.TRANSFER_OK;
            // 1CE3H-1CE6H: DHI = DLO = 0 before any test runs.
            dataOut = 0;

            uint pointer = Pointer24;
            int polPom = (int)(pointer & 0xFFFF);        // BC in the firmware
            byte poh = (byte)((pointer >> 16) & 0xFF);   // A in the firmware
            byte pol = (byte)(polPom & 0xFF);
            byte pom = (byte)(polPom >> 8);
            bool finishes = true;
            int idx;

            switch (test)
            {
                case 0: // 1D94H: NFINI only ("do nothing, set RFT")
                    break;

                case 1: // 1D15H: JR to itself with interrupts on; no NFINI, so RFT never comes from
                        // the handler. The NMI watchdog (0066H-0075H) ends it: (20AAH) counts down
                        // to 0 and the stub 1EB0H raises error 026 (hard class -> re-init, status
                        // word 1 to DLO/DHI and NFINI with the OR-of-errors bit, 1FA7H -> 06B3H).
                        // Until then the card is busy; a new control word or a device clear
                        // cancels the wait (see the write handler). TPE PROVOKE-ERRORS code 26
                        // relies on this.
                    finishes = false;
                    watchdogActive = true;
                    watchdogChunksLeft = WatchdogChunks;
                    QueueIODelay(WatchdogChunkTicks, TestWatchdog, 0, InterruptLevel);
                    break;

                case 2: // 1D2AH: DHI = POM, DLO = POL
                    dataOut = (ushort)polPom;
                    break;

                case 3: // 1D2EH: DLO = POH (DHI stays 0)
                    dataOut = poh;
                    break;

                case 4: // 1D32H: Z80 memory[POM:POL] = POH
                    idx = Z80RamIndex(polPom);
                    if (idx >= 0)
                        z80Ram[idx] = poh;
                    break;

                case 5: // 1D35H: DLO = Z80 memory[POM:POL] (ROM head, RAM window, else 0)
                    StageBootBlock(CurrentUnit);
                    dataOut = Z80ReadByte(polPom);
                    break;

                case 6: // 1D38H: DLO/DHI = (20AFH), set by the RAM probe at 02DCH-02E8H: it walks up
                        // from 2000H writing 55H and stops at the first byte that does not hold it,
                        // so the value is the first address ABOVE the RAM. ROM: data-out register,
                        // not POL/POM as the manual says (those are input ports). The real card's
                        // RAM size is not known here; the modelled window gives 6000H.
                    dataOut = Z80RamBase + Z80RamSize;
                    break;

                case 7: // 1D44H: OUT (POL),POM. The Z80 I/O ports (CTC, AM9517, FD1797, display,
                        // ...) are not modelled, so the write has no effect here.
                    break;

                case 8: // 1D48H: DLO = IN (POL). No Z80 ports in the model: reads as 0.
                    dataOut = 0;
                    break;

                case 9:  // 1D4CH: Z80 -> ND-100, 128 bytes (047AH)
                case 10: // 1D54H: ND-100 -> Z80, 128 bytes (0474H)
                {
                    // Block address from 1E78H-1E83H: 2000H + (POH >> 1) * 100H + (POH even ? 80H : 0).
                    // That is the manual's 2000H + 80H * (POH - 1) for odd POH only; for even POH
                    // the ROM address is 100H higher. ND-100 word address = POM:POL, bits 16-23
                    // forced 0 (1E84H). The DMA flag is not checked afterwards (1D52H/1D5AH): a
                    // failure is silent.
                    StageBootBlock(CurrentUnit);
                    int z80Address = Z80RamBase + ((poh >> 1) << 8) + ((poh & 1) != 0 ? 0 : 0x80);
                    CopyZ80Nd100((uint)polPom, z80Address, TestBlockBytes, test == 9);
                    break;
                }

                case 11: // 1D5CH: compare the 128 bytes at POM:POL with the 128 bytes at POM:POL + 80H.
                {
                    // The firmware feeds the second block to the compare hardware by AM9517
                    // channel 3 and LDIRs the first block to F000H; on a mismatch the LDIR is
                    // interrupted and DHI:DLO = BC = the LDIR count left (1D79H -> 1D2AH), 0 when
                    // all 128 bytes matched. LDIR decrements BC after each byte, so the earliest
                    // the interrupt can be taken is after the mismatching byte itself has gone
                    // through: count left = 127 - index of the first mismatch (inferred from the
                    // LDIR semantics; the ROM's abort path is an open point in the firmware
                    // report). A mismatch only in the last byte therefore reads 0.
                    StageBootBlock(CurrentUnit);
                    idx = Z80RamIndex(polPom);
                    dataOut = 0;
                    if (idx >= 0 && idx + 2 * TestBlockBytes <= Z80RamSize)
                    {
                        for (int i = 0; i < TestBlockBytes; i++)
                        {
                            if (z80Ram[idx + i] != z80Ram[idx + TestBlockBytes + i])
                            {
                                dataOut = (ushort)(TestBlockBytes - 1 - i);
                                break;
                            }
                        }
                    }
                    break;
                }

                case 12: // 1D7BH: display counts 0-9. No display in this model.
                    break;

                case 13: // 1D9AH: ND-100 -> Z80 (0474H) with the parameter field from 1E1AH
                case 14: // 1DA2H: Z80 -> ND-100 (047AH), same field
                {
                    // 1E1AH: 3 ND-100 words are DMAed from the full 24-bit pointer POH:POM:POL (a
                    // word address) to Z80 209EH-20A3H: +0 ND-100 address (bits 16-23 forced 0 at
                    // 1E2BH), +1 Z80 address, +2 byte count; each word high byte first. The data
                    // then goes directly between that Z80 address and ND-100 memory; the 2200H
                    // buffer is not involved unless the field points into it. A count of 0 is
                    // 65536 bytes (DEC DE wraps at 07DBH). A DMA failure is recorded in Z80 RAM
                    // only (error 040/042, class 0) and the test still ends with NFINI = 0:
                    // silent for the ND-100.
                    StageBootBlock(CurrentUnit);
                    int field0 = DMAReadOrFail(pointer);
                    int field1 = DMAReadOrFail(pointer + 1);
                    int field2 = DMAReadOrFail(pointer + 2);
                    if (field0 < 0 || field1 < 0 || field2 < 0)
                    {
                        // No memory at the field: the DMA failure is kept in Z80 RAM only and
                        // the test ends silently (see above). Nothing is moved here. Whether the
                        // ROM goes on to the move with what it got has not been read in it.
                        Log($"test {test}: no memory at the parameter field {Numeric.Num2Str((int)pointer)}");
                        break;
                    }
                    ushort ndAddress = (ushort)field0;
                    ushort z80Address = (ushort)field1;
                    int byteCount = (ushort)field2;
                    if (byteCount == 0)
                        byteCount = 0x10000;
                    Log($"test {test}: ND-100 {Numeric.Num2Str(ndAddress)} <-> Z80 {z80Address:X4}H, {byteCount} bytes");
                    CopyZ80Nd100(ndAddress, z80Address, byteCount, test == 14);
                    break; // DLO/DHI stay 0 (ROM); the manual's "status word 1 to data-out" is not done
                }

                case 15: // 1DAFH: PUSH BC / RET = jump to Z80 address POM:POL. No Z80 CPU in the model.
                {
                    // One case is known from the ROM: an FFH opcode is RST 38H, and 0038H jumps
                    // to the stub 1EAEH = error 025 "microprogram out of range" (hard class:
                    // re-init, status word 1 to DLO/DHI, NFINI with the OR-of-errors bit). Memory
                    // that does not exist reads FFH on the Z80 bus (manual section 3.10), so a
                    // jump outside the modelled RAM and ROM head is treated the same. TPE
                    // PROVOKE-ERRORS code 25 writes FFH at 2A00H with test 4 and then starts it
                    // with test 15. Any other target cannot be run here.
                    bool outside = polPom >= Z80RomHead.Length && Z80RamIndex(polPom) < 0;
                    if (outside || Z80ReadByte(polPom) == 0xFF)
                    {
                        finishes = false;
                        QueueIODelay(IODELAY_FLOPPY, TestErrorEnd, (int)ErrorCode.MICROPROGRAM_OUT_OF_RANGE, InterruptLevel);
                    }
                    else
                    {
                        Log($"test 15 (start Z80 program at {polPom:X4}H) cannot be modelled; finishing");
                    }
                    break;
                }

                case 16: // 1DB1H: select drive POH (1E4EH), seek track POM, sector register = POL,
                         // write sector (ACH) and clear the FD1797 in the middle of it -> CRC error
                         // on that sector.
                    DamageMark(FdvselToUnit(poh), pom, pol, ErrorCode.CRC_ERROR);
                    Log($"test 16: unit {FdvselToUnit(poh)} track {pom} sector {pol} marked as CRC error (image not written)");
                    break;

                case 17: // 1DC0H: write track (F0H) on track POM, run to completion -> whole track
                         // destroyed; a later read or check reports 07 track not found.
                    DamageMark(FdvselToUnit(poh), pom, 0, ErrorCode.TRACK_NOT_FOUND);
                    Log($"test 17: unit {FdvselToUnit(poh)} track {pom} marked as destroyed (image not written)");
                    break;

                case 18: // 1DCDH: write track (F0H) on track POM, delay (004BH, B = 14H), then clear
                         // the FD1797 -> the write stops after about one sector. Which physical
                         // sector that is depends on the index hole and the delay; the first
                         // sector of the track is marked (inferred). A later read or check
                         // reports 06 sector not found.
                    DamageMark(FdvselToUnit(poh), pom, 1, ErrorCode.SECTOR_NOT_FOUND);
                    Log($"test 18: unit {FdvselToUnit(poh)} track {pom} sector 1 marked as destroyed (image not written)");
                    break;

                case 19: // 1DDEH: POH times OUT (74H),0FH / delay / OUT (74H),0 (tap-tap on the
                         // drive selects). Nothing to observe from the ND-100.
                case 20: // 1DF6H: RST 20H with C = 17H, stops CTC channel 7 (display timer).
                case 21: // 1DFBH: I = 0, OUT (10H),76H: interrupt vector base to the PROM table at 0076H.
                    break;

                case 22: // 1E07H: SP = POM:POL, then 1D94H pops the saved registers from the new stack.
                    z80StackPointer = (ushort)polPom;
                    break;

                case 23: // 1D24H: HL = SP; DHI = high byte, DLO = low byte of SP. ROM: data-out
                         // register, the manual does not say where it goes.
                    dataOut = z80StackPointer;
                    break;

                case 24: // 1D17H: OUT (73H) = POH (FD1797 data register), OUT (70H) = POL (command),
                         // wait for the chip (1075H), then DHI = track register (IN 71H), DLO = status.
                {
                    // There is no FD1797 in the model. The type I commands that change the track
                    // register are applied to the track the device keeps (fdcTrack); the status
                    // byte is built from that (type I layout: bit 2 track 0, bit 6 write protect,
                    // bit 7 not ready; inferred from the WD1797 data sheet, not from the ROM).
                    // Other commands: status 0.
                    byte fdcStatus = 0;
                    if ((pol & 0x80) == 0)
                    {
                        switch (pol >> 4)
                        {
                            case 0x0: // restore
                                fdcTrack = 0;
                                break;
                            case 0x1: // seek: track register = data register
                                fdcTrack = poh;
                                break;
                            case 0x4: // step in, bit 4 = update track register
                            case 0x5:
                                if ((pol & 0x10) != 0 && fdcTrack < 0xFF)
                                    fdcTrack++;
                                break;
                            case 0x6: // step out
                            case 0x7:
                                if ((pol & 0x10) != 0 && fdcTrack > 0)
                                    fdcTrack--;
                                break;
                            default: // step (0x2X/0x3X): direction not kept, no change
                                break;
                        }
                        if (fdcTrack == 0)
                            fdcStatus |= 0x04;
                        byte unit = CurrentUnit;
                        if (IsDeviceReadOnly(unit))
                            fdcStatus |= 0x40;
                        if (GetDeviceFileLength(unit) == 0)
                            fdcStatus |= 0x80;
                    }
                    dataOut = (ushort)((fdcTrack << 8) | fdcStatus);
                    break;
                }

                case 25: // 1E0CH: (20AEH) = FFH, disables the idle RAM self-test. Not modelled.
                    break;

                default: // No range check in the ROM (1CF0H-1CFAH): the jump goes into code bytes.
                    Log($"test {test} is outside the ROM's table 0-25");
                    break;
            }

            if (finishes)
                QueueIODelay(IODELAY_FLOPPY, TestEnd, test, InterruptLevel);
        }

        /// <summary>
        /// A test ended in a hard-class error (RST 08H with class 80H -> 1EF8H -> 1FA7H: re-init and
        /// the completion routine 06B3H): status word 1 with the error code goes to DLO/DHI, NFINI
        /// sets RFT with the OR-of-errors bit. Used for error 025 (test 15 into FFH) and 026 (test
        /// 1 watchdog). The interrupt is raised here, so false is returned to the delay queue.
        /// </summary>
        internal bool TestErrorEnd(int error)
        {
            errorCode = (ErrorCode)error;
            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            dataOut = CalculateStatusWord1();
            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
            return false;
        }

        /// <summary>One chunk of the test 1 watchdog wait has passed.</summary>
        internal bool TestWatchdog(int unused)
        {
            if (!watchdogActive)
                return false; // cancelled by a later control word or a device clear
            if (--watchdogChunksLeft > 0)
            {
                QueueIODelay(WatchdogChunkTicks, TestWatchdog, 0, InterruptLevel);
                return false;
            }
            watchdogActive = false;
            Log("test 1 ended by the watchdog: error 026 timeout");
            return TestErrorEnd((int)ErrorCode.TIMEOUT);
        }

        /// <summary>
        /// A test has finished (1D94H NFINI): controller idle, ready for transfer, interrupt if
        /// control word bit 1 is set. Nothing is written to the data-out register here (see
        /// ExecuteTest: the ROM does not write status word 1 for tests 13, 14, 16, 17, 18).
        /// </summary>
        internal bool TestEnd(int test)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
            return false;
        }



        /*

		6.3.COMMAND ADDRESS BLOCK & STATUS BLOCK
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|15	   		   8|7			  0 |		| Offset | SINTRAN J - SOURCE Page 411			|  Comment											|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|COMMAND	    |  WORD			|		|  0     | CCBWO, COMMAND WORD					|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|DISK         	| ADDRESS      	|		|  1     | BFDEV, DEVICE ADDRESS				|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|NOT USED     	| MEMADDR HI  )	|		|  2     | FMEMH, MEMORY ADDRESS				| BIT 23-16 is placed in FMEMH						|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|  MEMORY ADDRESS            	|		|  3     | FMEML, MEMORY ADDRESS				|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|WC/SC|Not used | Word Cnt HI  	|		|  4     | OPWCH, OPTIONS AND WORD COUNT (HI)	| Bit 15 = 1 => WordCount. Bit 15=0 => SectorCount	|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|   WORD COUNT / SECTOR COUNT   |		|  5     | WCOUN, WORD/RECORD COUNT (LO)		|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|       STATUS 1              	|		|  6     | FSTA1, STATUS 1						|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|       STATUS 2              	|		|  7     | FSTA2, STATUS 2						|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|               | LAST ADDR(HI)	|		|  8     | LASMH, LAST MEMORY ADDRESS (HI)		|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|   LAST MEM ADDRESS          	|		|  9     | LASML, LAST MEMORY ADDRESS (LO)		|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|               | REM WORD (HI)	|		|  10    | MREMW, MOST REMAINIG WORDS			|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+
		|   REMAINING WORDS           	|		|  11    | LREMW, LEAST REMAINING WORDS			|													|
		+---------------+---------------+		+--------+--------------------------------------+---------------------------------------------------+



		POINTS TO NOTE:

		Offset 6-11 Is the Status-part of the Command Block and is written by means of DMA from the Controller at the end of a Command execution.

		IP WC/SC = 1 = WORDCOUNT
		IF WC/SC = 0 = SECTORCOUNT

		DISK ADDRESS: INDICATES THE START ADDRESS ON THE FLOPPY DISK.
		THIS IS GIVEN AS A LOGICAL SECTOR ADDRESS,
		STARTING WITH TRACK 00, SIDE 0, SECTOR 1 WHICH
		IS ADDRESS 0 AND INCREASING TO THE MAXIMUM
		NUMBER OF SECTORS.

		MEM. ADDRESS: INDICATES WHERE TO START IN THE ND-100 MEMORY.

		WORD/SECT COUNT: WC/SC = 1 INDICATING WORD COUNT (224 BIT)
		WC/SC = 0 INDICATING SECTOR COUNT (NUMBER OF SECTORS TO BE TRANSFERRED).

		IF THE WORD COUNT IS LESS THAN THE NUMBER OF WORDS IN A SECTOR,
		THE TRANSFER WILL START AT THE BEGINNING OF THE SECTOR.


		ND-DUAL-DENSITY-FORMAT = 8 (SECT) X 77 (TRACKS) X 2 (SIDES)


		STATUS WORD 1 - COMMAND ADDRESS BLOCK + 6
			// BIT 0-6 EQUAL to ReadStatusRegister1
			Bit 1 - INT. ENABLED
			Bit 2 - CONTROLLER BUSY
			Bit 3 - CONTROLLER READY
			Bit 4 - 0R OF ERRORS
			Bit 5 - DELETED RECORD / EOF
			Bit 6 - INTERNAL RETRIES (NO ERROR)
			// 

			Bit 7 - SERIOUS ERROR, NO MEMORV CONTACT
			Bit 8 - NOT USE

			BIT 8-15 - ERROR CODE FROM CONTROLLER
			BIT 15 - ALWAYS 1


		STATUS WORD 2 - COMMAND ADDRESS BLOCK + 7
			Bit 0-3 - "Read format" returns format
			Bit 3-4 - Not used
			Bit 6	- TRUE IBM FORMAT (128 B/S on track 0 side 0)
			Bit 8-9 - LAST ACCESSED UNIT (=Selected unit)
			Bit 10-15 - NOT USED
		 */

        #region Sintran source code
        /*
		43.0 BFDIS - Floppy disk driver for single/double density & side

		Modified 24/2-82 by TP

		Exit information:

			If NORMAL operation
				T = Hardware Status (IOX Read ReadStatusRegister1)
				X = STATUS 1 (From FSTAT + 0)
				D = STATUS 2 (From FSTAT + 1)
			If TEST operations
				T = Hardware Status  (IOX Read ReadStatusRegister1)
				X = Hardware Status
				D = 177777


			STATUS 2 (From FSTAT +1)
			Bit 0-3	- If READ FORMAT command or FORMAT ERROR : Format read from diskette, otherwhise =0
		*/
        #endregion Sintran source code



        /// <summary>
        /// Set when a command block word could not be fetched: no memory answered at the address.
        /// </summary>
        private bool commandFetchFailed;

        /// <summary>Fetches one word of the command block.</summary>
        /// <param name="address">Physical word address.</param>
        /// <returns>The word. 0 when no memory answers; <see cref="commandFetchFailed"/> is then
        /// set and the command ends with error 40 before the value is used.</returns>
        private uint FetchCommandWord(uint address)
        {
            int word = DMAReadOrFail(address);
            if (word < 0)
            {
                commandFetchFailed = true;
                return 0;
            }
            return (uint)word;
        }

        /// <summary>
        /// Writes one word of the status block after the command block. When no memory answers it
        /// is error 41 "ND-100 bus error status transfer"; the block cannot tell then, so the hard
        /// error bit (7) of the status register does, with the code in the data register.
        /// </summary>
        /// <param name="address">Physical word address.</param>
        /// <param name="data">The word.</param>
        private void WriteStatusWord(uint address, ushort data)
        {
            if (!TryDMAWrite(address, data))
            {
                errorCode = ErrorCode.BUS_ERROR_STATUS_TRANSFER;
                rsr1 |= StatusRegister1Bits.HardError;
            }
        }

        private void ExecuteFloppyGo()
        {

            uint sector = 1;
            uint track = 0;
            uint bytes_pr_sector = 512;
            uint sectors_pr_track = 18;  // Double Density has 8 sectors pr track ? 

            ushort Status1;
            ushort Status2;
            readFormat = 0;

            // Enter command block to the ND-100  memory, consiting of 6 words
            //
            // * Command
            // * Diskaddress
            // * Dma address
            // * Word count/number of sectors
            //
            // Load Command-block pointer to the controller bu means of IOX. IOX5+7
            //
            // ActivateController by loading the control word with 8 bit set

            // When data transfer has terminated, the status block of 6 words (16 bits) is transfered to ND-100 and placd in memory after the command block
            //
            // Finally the "READY-FOR_TRANSFER" signal is set, which also gives an interrupt to ND-100 (if interrupt is enabled)




            #region READ COMMAND BLOCK

            // Find ND100 memory address
            uint commandBlockAddress = (uint)(pointerLO | (pointerHI << 16));


            // Read COMMAND WORD
            commandFetchFailed = false;
            uint commandWord = FetchCommandWord(commandBlockAddress);


            // Indicates the start address of the floppydisk. This is given as a logical sector address, starting with track 00, Side 0, Sector 1
            // Which is address 0 and increase to the maximum number of sectors
            // block = > address = 0, block 1 = > adddess = 4 (or 2 for 1024 B/sect)
            uint diskAddress = FetchCommandWord(commandBlockAddress + 1);

            //Mem address - indicates where to start in the ND-100 memory
            uint memAddressHi = FetchCommandWord(commandBlockAddress + 2) & 0xFF; // Bits 23-16
            uint memAddress = FetchCommandWord(commandBlockAddress + 3); // Bits 15-0
            memAddress = memAddress | memAddressHi << 16;


            uint wordCountHi = FetchCommandWord(commandBlockAddress + 4); // Bit 15 = 1 => WordCount, 0=SectorCount. Bit 7-0 WordCountHi
            bool isWC = (wordCountHi & 1 << 15) != 0;
            wordCountHi &= 0xFF;

            uint wordCount = FetchCommandWord(commandBlockAddress + 5); // Word count / Sector count
            wordCount |= wordCountHi << 16;

            if (commandFetchFailed)
            {
                // Error 40, "ND-100 bus error command fetch": no memory at the command block.
                // Nothing in the block can be used, and no status can be written to an address
                // that does not answer, so only the registers tell: not active, ready, the code
                // in status word 1 in the data register, and the interrupt.
                Log($"No memory at the command block {Numeric.Num2Str((int)commandBlockAddress)}: error 040");
                errorCode = ErrorCode.BUS_ERROR_COMMAND_FETCH;
                rsr1 &= ~StatusRegister1Bits.DeviceActive;
                rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                dataOut = CalculateStatusWord1();
                SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                    && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
                return;
            }

#if DEBUG_COMMAND_BLOCK
			Log($"Command block received from memory at {commandBlockAddress:X8}");
			Log("------------------------------------------------");
			for (uint i=0;i<12;i++)
			{
				uint memval = (uint)DMARead(commandBlockAddress + i);
				Log($"Command block {i}: {memval:X4}");
			}
			Log("------------------------------------------------");
#endif

            #endregion READ COMMAND BLOCK			




            #region Calculate & Initialize variables before transfer

            // COMMAND WORD
            // Calculate command
            command = (FloppyFunction)(commandWord & 0b111111);
            selectedDrive = (int)((commandWord >> 6) & 0b11);
            uint floppyFormat = (commandWord >> 8) & 0b11;
            uint doubleSided = (commandWord >> 10) & 0b1;
            uint doubleDensity = (commandWord >> 11) & 0b1;

            uint copyDestination = (commandWord >> 14) & 0b1; // When copying from one device to another ?

            // Format bit 2 = double sided (ND-11.021.1 format table; firmware 0B65H BIT 2 when it
            // splits a logical sector into track/side). Used for the track limit and the test
            // 16-18 damage marks.
            bool isDoubleSided = doubleSided != 0;

            byte unit = (byte)selectedDrive;

            if (!IsDeviceAttached(unit))
            {
                Log($"Drive {unit} not attached");
                errorCode = ErrorCode.DRIVE_NOT_READY;
                rsr1 &= ~StatusRegister1Bits.DeviceActive;
                rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                ushort errStatus = CalculateStatusWord1();
                WriteStatusWord(commandBlockAddress + 6, errStatus);
                WriteStatusWord(commandBlockAddress + 7, (ushort)(unit << 8));
                dataOut = CalculateStatusWord1(); // again: the status transfer itself may have failed (error 41)
                SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                    && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
                return;
            }

            // Read out information from floppy - is it write protected ?
            bool floppyIsWriteProtected = IsDeviceReadOnly(unit);
            long floppySize = GetDeviceFileLength(unit);

            // Calculate position
            switch (floppyFormat)
            {
                case 0: bytes_pr_sector = 512; break;
                case 1: bytes_pr_sector = 256; break;
                case 2: bytes_pr_sector = 128; break; // 10 = 128 bytes per sector (ND-11.021.1 3.1, status word 2 bits 0-1)
                case 3: bytes_pr_sector = 1024; break;
            }

            sector = (diskAddress % (sectors_pr_track - 1)) + 1;
            track = diskAddress / sectors_pr_track;

            // TODO: Calculate from diskAddress
            uint position = diskAddress * bytes_pr_sector; // = ((sector - 1) * (bytes_pr_sector)) + (track * bytes_pr_sector * sectors_pr_track);

            // Calculate word to read
            uint wordsToRead;
            wordsToRead = wordCount;
            if (isWC == false) // If not word count, then it's Sector count
                wordsToRead *= (bytes_pr_sector >> 1);

            // Number of whole sectors the transfer covers (the damage marks are per sector).
            uint sectorCount = (wordsToRead * 2) / bytes_pr_sector;

            // Start track check (ROM 0B4BH-0B85H): the logical sector is split into track/side
            // and a track >= 77 (>= 153 with control word bit 12, 96 TPI) is error 030. Applied
            // to the read, write and check commands.
            bool trackOutOfRange;
            {
                LogicalToPhysical(diskAddress, bytes_pr_sector, isDoubleSided, out byte startTrack, out _, out _);
                uint trackLimit = (lastControlWord & (1 << 12)) != 0 ? 153u : 77u;
                trackOutOfRange = startTrack >= trackLimit;
            }
            ErrorCode damageError; // code of a test 16-18 mark hit by this command



            #endregion Calculate & Initialize variables before transfer

            errorCode = ErrorCode.TRANSFER_OK;

            try
            {
                int data;
                rsr1 &= ~StatusRegister1Bits.ReadyForTransfer;
                SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                    && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);

#if DEBUG_HIGH_LEVEL
				Log($"Executing command {command} on drive {selectedDrive}. Mem {Numeric.Num2Str(memAddress)} WC {wordsToRead} Track {track} sector {sector} position {position}");
#endif
                Status1 = 0;
                Status2 = (ushort)(unit << 8); // Selected unit is reported back in bits 8-9

                int wordsTransfered = 0;

                // Write protection: any write-type command on a write-protected diskette is
                // aborted with error 16 (oct) BEFORE any data is written -- firmware reads FD1797
                // status bit 6 and reports via error stub @1ea2 (hard-error class); ND-11.021.1
                // §3.10 ("16 Write protected diskette/cartridge").
                bool isWriteCommand =
                    command == FloppyFunction.WriteData ||
                    command == FloppyFunction.WriteEOF ||
                    command == FloppyFunction.WriteDeletedRecord ||
                    command == FloppyFunction.FormatFloppy ||
                    command == FloppyFunction.FormatTrack;
                if (isWriteCommand && floppyIsWriteProtected)
                {
                    Log($"Write to write-protected floppy unit {unit} rejected (error 16 oct)");
                    errorCode = ErrorCode.WRITE_PROTECTED;
                    rsr1 &= ~StatusRegister1Bits.DeviceActive;
                    rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                    ushort wpStatus = CalculateStatusWord1();
                    WriteStatusWord(commandBlockAddress + 6, wpStatus);
                    WriteStatusWord(commandBlockAddress + 7, (ushort)(unit << 8));
                    dataOut = CalculateStatusWord1(); // again: the status transfer itself may have failed (error 41)
                    SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                        && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
                    return;
                }

                // DIAGNOSTIC: record the command before it runs, so "did SINTRAN ever read the
                // domain files off this floppy" is answerable. RECOVER-DOMAIN must read
                // LINKAGE-LOAD-H02:PSEG/:DSEG from here; if it never does, the swapper is being
                // pointed at a swap file that nothing ever populated.
                RecordTransfer(position,
                    $"{command} unit={unit} pos={position} words={wordsToRead} mem=0x{memAddress:X6}");

                switch (command)
                {
                    case FloppyFunction.ReadData:
                    {
#if DEBUG_DETAIL
						Log($"Starting read data on drive position {position}");
#endif
                        if (trackOutOfRange)
                        {
                            errorCode = ErrorCode.TRACK_OUT_OF_RANGE;
                            QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                            break;
                        }
                        if (DamageFirst(unit, diskAddress, sectorCount, bytes_pr_sector, isDoubleSided, out damageError) >= 0)
                        {
                            // A sector damaged by test 16, 17 or 18: the read fails with the
                            // mark's code (05, 06 or 07). The real controller stops at the
                            // failing sector; the model transfers nothing.
                            errorCode = damageError;
                            QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                            break;
                        }

                        // Single block read instead of N individual StreamReadWord calls
                        int byteCount = (int)(wordsToRead * 2);
                        byte[] block = ReadBlockFromStorage(unit, position, byteCount);
                        if (block == null)
                        {
                            errorCode = ErrorCode.CRC_ERROR;
                            rsr1 &= ~StatusRegister1Bits.DeviceActive;
                            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                            // Write error status to command block so SINTRAN sees the failure
                            ushort errStatus = CalculateStatusWord1();
                            WriteStatusWord(commandBlockAddress + 6, errStatus);
                            WriteStatusWord(commandBlockAddress + 7, (ushort)(unit << 8));
                            dataOut = CalculateStatusWord1(); // again: the status transfer itself may have failed (error 41)
                            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
                            return;
                        }

                        int offset = 0;
                        while (wordsToRead > 0)
                        {
                            ushort word = (ushort)((block[offset] << 8) | block[offset + 1]); // big-endian
                            if (!TryDMAWrite(memAddress, word))
                            {
                                // Error 42, "ND-100 bus error data transfer": no memory at the
                                // address. The command ends here; the status block tells.
                                errorCode = ErrorCode.BUS_ERROR_DATA_TRANSFER;
                                break;
                            }
                            memAddress++;
                            wordsToRead--;
                            wordsTransfered++;
                            offset += 2;
                        }
                        ReturnBlockBuffer(block);
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }
                    case FloppyFunction.WriteData:
                    {
#if DEBUG_DETAIL
						Log($"Starting WriteData on drive position {position}");
#endif
                        if (trackOutOfRange)
                        {
                            errorCode = ErrorCode.TRACK_OUT_OF_RANGE;
                            QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                            break;
                        }

                        // Gather all words from memory into a block, then single block write
                        int byteCount = (int)(wordsToRead * 2);
                        byte[] block = new byte[byteCount];
                        int offset = 0;
                        while (wordsToRead > 0)
                        {
                            data = DMAReadOrFail(memAddress);
                            if (data < 0)
                            {
                                // Error 42, "ND-100 bus error data transfer": no memory at the
                                // address. There is no word to write, so nothing of this
                                // command goes to the diskette.
                                errorCode = ErrorCode.BUS_ERROR_DATA_TRANSFER;
                                break;
                            }
                            block[offset] = (byte)((data >> 8) & 0xFF);     // big-endian high byte
                            block[offset + 1] = (byte)(data & 0xFF);         // big-endian low byte
                            memAddress++;
                            wordsToRead--;
                            wordsTransfered++;
                            offset += 2;
                        }

                        if (errorCode == ErrorCode.BUS_ERROR_DATA_TRANSFER)
                        {
                            QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                            break;
                        }

                        if (!WriteBlockToStorage(unit, position, block, byteCount))
                        {
                            errorCode = ErrorCode.CRC_ERROR;
                            rsr1 &= ~StatusRegister1Bits.DeviceActive;
                            rsr1 |= StatusRegister1Bits.ReadyForTransfer;
                            // Write error status to command block so SINTRAN sees the failure
                            ushort errStatus = CalculateStatusWord1();
                            WriteStatusWord(commandBlockAddress + 6, errStatus);
                            WriteStatusWord(commandBlockAddress + 7, (ushort)(unit << 8));
                            dataOut = CalculateStatusWord1(); // again: the status transfer itself may have failed (error 41)
                            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
                            return;
                        }
                        // Rewritten sectors get a fresh CRC: test 16-18 marks are gone.
                        DamageClear(unit, diskAddress, sectorCount, bytes_pr_sector, isDoubleSided);
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }
                    case FloppyFunction.ReadExtendedStatus:
                    {
                        // Firmware 03F8H-0462H builds this block at Z80 2200H and DMAs it like a read:
                        //  +0 board number (0C28H = 3112 when port 77H bit 7 is set, else 0C22H = 3106)
                        //  +1 sub version : micro program version = 0006H (version 6 = "G" in 34300G)
                        //  +2 buffer start 2200H, +3 (20B1H) = RAM size found by the probe (top - 2000H)
                        //  +4..+11 Z80 IX, AF, BC, DE, HL, SP, PC, IY copied from the save area 2184H
                        //  +12..+17 status 1, status 2, last address hi/lo, remaining words hi/lo (2178H)
                        //  +18..+20 streamer status bytes 0-5 (2164H), +21..+22 two words from 2174H
                        // The word count is the command block count; 0 or >= 23 becomes 23
                        // (044BH-045EH). The manual says 32 octal; the ROM says 27 octal. The
                        // register and status save areas are not traced here: those words are 0
                        // except status 1 and 2. The TPE FLOPPY-STREA program names the card from it.
                        ushort[] ext = new ushort[ExtStatusWords];
                        ext[0] = BoardNumber;
                        ext[1] = MicroprogramVersion;
                        ext[2] = Z80StagingBuffer;
                        ext[3] = Z80RamSize;
                        ext[12] = CalculateStatusWord1();
                        ext[13] = Status2;
                        uint n = wordsToRead;
                        if (n == 0 || n >= ExtStatusWords)
                            n = ExtStatusWords;
                        for (uint w = 0; w < n; w++)
                        {
                            if (!TryDMAWrite(memAddress, ext[w]))
                            {
                                errorCode = ErrorCode.BUS_ERROR_DATA_TRANSFER; // 42, as a read
                                break;
                            }
                            memAddress++;
                            wordsTransfered++;
                        }
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    }
                    case FloppyFunction.FindEOF:
                        //Same procedure as READ DATA, except that data is only read to the local buffer. There is no transfer to the ND - 100, except for the status.Bit 5 in status word 1 indicates if it is an EOT (deleted record).
                        Log($"Starting FindEOF on drive position {position}");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);

                        break;
                    case FloppyFunction.WriteEOF:
                        // The sector given in the command block is read to the local memory and written back as a deleted record.
                        Log($"Starting WriteEOF on drive position {position}");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.FormatFloppy:
                        // The floppy diskette placed in the specified drive is formatted to the format given in the command word.
                        Log($"Starting FormatFloppy on drive position {position}");
                        errorCode = trackOutOfRange
                            ? ErrorCode.TRACK_OUT_OF_RANGE
                            : FormatSectors(unit, true, diskAddress, bytes_pr_sector, isDoubleSided, doubleDensity != 0, floppySize);
                        if (errorCode == ErrorCode.TRANSFER_OK)
                            DamageClearUnit(unit); // every sector is rewritten: the marks go
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);

                        break;
                    case FloppyFunction.ReadFormat:

#if DEBUG_DETAIL
						Log($"Starting ReadFormat on drive position {position}");
#endif

                        //*"Read format" returns format in Status word 2
                        // Format read from diskette, valid for read format command or when eror 12
                        // Bit 0-1 Bytes pr sector
                        //	00 = 512 bytes /sector
                        //	01 = 256 Bytes /sector
                        //	10 = 128 bytes /sector
                        //	11 = 1024 bytes/sector

                        // Calculate what format it must be based on file size ?
                        if (floppySize == 315392)
                        {
                            // 8"

                            readFormat |= 0b00; // 512 bytes

                            //Bit 2 - Doubled sided
                            //readFormat |= (1 << 2); // no

                            //Bit 3 - Doble density
                            //readFormat |= (1 << 3); // no


                        }
                        else if (floppySize >= 1261568)
                        {
                            // 5.14, 1.2 MB
                            readFormat |= 0b11; // 1024 bytes

                            //Bit 2 - Doubled sided
                            readFormat |= (1 << 2); // yes

                            //Bit 3 - Doble density
                            readFormat |= (1 << 3); // yes
                        }
                        else
                            Debug.Assert(false); // Unknown format

                        Status2 |= (ushort)readFormat;

                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.ReadDeletedRecord:
                        // Reads data from a record marked as a deleted record, and transfers the data to the ND - 100.
                        Log($"Starting ReadDeletedRecord on drive position {position}");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.WriteDeletedRecord:
                        // Writes a record from the ND-100 and marks it as a deleted record
                        Log($"Starting WriteDeletedRecord on drive position {position}");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.CopyFloppy:
                        // Copies from one drive to another. The entire floppy is copied.
                        Log($"Starting CopyFloppy on drive position {position}");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.FormatTrack:
                        // One track on one side is formatted. This command can be used to make IBM compatible diskettes.
                        Log($"Starting FormatTrack on drive position {position}");
                        // The disk address is the logical address of the track's first sector;
                        // the track is rewritten, so its test 16-18 marks go (TPE PROVOKE-ERRORS
                        // repairs its test track this way after a provoked CRC error).
                        errorCode = trackOutOfRange
                            ? ErrorCode.TRACK_OUT_OF_RANGE
                            : FormatSectors(unit, false, diskAddress, bytes_pr_sector, isDoubleSided, doubleDensity != 0, floppySize);
                        if (errorCode == ErrorCode.TRANSFER_OK)
                            DamageClear(unit, diskAddress, SectorsPerTrack(bytes_pr_sector), bytes_pr_sector, isDoubleSided);
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.CheckFloppy:
                        /*
							Data is read to the controller's local memory to test for CRC-errors.
							The test halts with the first error discovered. The address of the erroneous sector is held in LAST MEMADDR in the status field.

							The failing sector is in the least significant part of LAST MEMADDR.

							Status field
							+------+-----------------+--------------------+
							| 15   | 14     -      8 | 7                0 |
							+------+-----------------+--------------------+
							| Side |   Track Number  |   Sector number    |
							+------+-----------------+--------------------+

						 */

                        Log($"Starting CheckFloppy on drive position {position}");
                        {
                            // A sector damaged by test 16, 17 or 18 fails the check with the
                            // mark's code (05, 06 or 07), and the failing sector is given as
                            // side/track/sector in LAST MEMADDR (table above). The sectors before
                            // it would have been read; the model does not read any.
                            int bad = DamageFirst(unit, diskAddress, sectorCount, bytes_pr_sector, isDoubleSided, out damageError);
                            if (trackOutOfRange)
                            {
                                errorCode = ErrorCode.TRACK_OUT_OF_RANGE;
                            }
                            else if (bad >= 0)
                            {
                                LogicalToPhysical((uint)bad, bytes_pr_sector, isDoubleSided, out byte badTrack, out byte badSide, out byte badSector);
                                errorCode = damageError;
                                memAddress = ((uint)badSide << 15) | ((uint)badTrack << 8) | badSector;
                            }
                        }
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    case FloppyFunction.IdentifyFloppy:
                        // IDENTIFY must still COMPLETE and signal ready-for-transfer -- never
                        // silently drop a command (that would leave RFT clear and hang the guest
                        // waiting for an interrupt).
                        Log($"Command {command} completing (identify)");
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                    default:
                        // A function code the firmware does not know is answered with error 043
                        // "illegal command" (ND-11.021.1 section 3.9; TPE PROVOKE-ERRORS code 43
                        // sends 072 octal). The firmware acknowledges even rejected commands
                        // (@03e3), so the command completes with RFT and the error code.
                        Log($"Unknown command {command}: error 043 illegal command");
                        errorCode = ErrorCode.ILLEGAL_COMMAND;
                        QueueIODelay(IODELAY_FLOPPY, ReadEnd, unit, InterruptLevel);
                        break;
                }


                /**************************/
                /* Update command block   */
                /**************************/

                // Status 1
                Status1 = CalculateStatusWord1();
                WriteStatusWord(commandBlockAddress + 6, Status1);

                // Status 2
                WriteStatusWord(commandBlockAddress + 7, Status2);

                // Send back last mem address
                WriteStatusWord(commandBlockAddress + 8, (ushort)((memAddress >> 16) & 0xFF)); // HI
                WriteStatusWord(commandBlockAddress + 9, (ushort)(memAddress & 0xFFFF)); // LO

                // Update words to read
                WriteStatusWord(commandBlockAddress + 10, (ushort)((wordsTransfered >> 16) & 0xFF)); // HI
                WriteStatusWord(commandBlockAddress + 11, (ushort)(wordsTransfered & 0xFFFF)); //LO


#if DEBUG_COMMAND_BLOCK
				Log($"Command block updated to memory at {commandBlockAddress:X8}");
				Log("------------------------------------------------");
				for (uint i = 0; i < 12; i++)
				{
					uint memval = (uint)DMARead(commandBlockAddress + i);
					Log($"Command block {i}: {memval:X4}");
				}
				Log("------------------------------------------------");
#endif

            }
            catch (Exception ex)
            {

                Logger.Log(ex.ToString(), Logger.LogLevel.Device);
            }

        }


        /// <summary>
        /// Tape stramer interface. Not yet implemented
        /// </summary>
        private void ExecuteStreamerGo()
        {
            Debug.Assert(false);
        }


        internal bool ReadEnd(int drive)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;

            uint commandBlockAddress = pointerLO | (pointerHI << 16);

            ushort Status1 = CalculateStatusWord1();
            WriteStatusWord(commandBlockAddress + 6, Status1);
            Status1 = CalculateStatusWord1(); // again: the status transfer itself may have failed (error 41)
            // Command completion (ROM 06B3H): after the status block DMA the firmware writes the
            // error code to DHI (071CH) and the low status byte to DLO (0721H), so IOX +0 reads
            // status word 1 after every command. TPE FLOPPY-STREA reads it there.
            dataOut = Status1;

            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
            return false;
        }


        internal bool AutoLoadEnd(int drive)
        {
            rsr1 &= ~StatusRegister1Bits.DeviceActive;
            rsr1 |= StatusRegister1Bits.ReadyForTransfer;

            if (errorCode != ErrorCode.TRANSFER_OK)
            {
                // Autoload failed (e.g. error 50, no bootstrap). Reflect it in the hardware
                // status word so the ND-100 LOAD microcode sees the failure: bit 4 (OR of
                // errors) + bit 7 (hard error). The numeric code (bits 9-14) is only carried in
                // a Status Word 1 memory writeback, which autoload has no command block for.
                rsr1 |= StatusRegister1Bits.InclusiveOrReg2 | StatusRegister1Bits.HardError;
            }

            // The autoload path ends in the same completion routine 06B3H (via 1FA7H on failure):
            // status word 1 with the error code goes to the data-out register.
            dataOut = CalculateStatusWord1();

            SetInterruptBit((rsr1 & StatusRegister1Bits.InterruptEnabled) != 0
                && (rsr1 & StatusRegister1Bits.ReadyForTransfer) != 0);
            return false;
        }

        internal override ushort IDENT(ushort level)
        {
            rsr1 &= ~StatusRegister1Bits.InterruptEnabled;
            return base.IDENT(level);
        }
    }
}
