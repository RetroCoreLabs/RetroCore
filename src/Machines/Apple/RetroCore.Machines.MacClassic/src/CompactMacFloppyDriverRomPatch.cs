//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using RetroCore.Common;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Replaces the <c>.Sony</c> floppy driver inside a compact Macintosh ROM (Plus V3, SE) with a
    /// small driver that hands every call to the host (<see cref="HostFloppyDriver"/>),
    /// and fixes the ROM checksum afterwards so the ROM's own power-on checksum test passes on
    /// the changed image. The driver is found by its DRVR header, not by a fixed offset.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The driver is written from Apple's documents: Inside Macintosh volume II, chapters 6 "The Device Manager",
    /// 7 "The Disk Driver" and 11 "The Vertical Retrace Manager"; volume IV, chapter 34 "The Time Manager"; Inside
    /// Macintosh: Devices, chapter 1; Technical Notes #108 and #272. What they leave open was measured on the
    /// driver in the Macintosh Plus ROM.
    /// </para>
    /// <para>
    /// This is the whole of <see cref="MacFloppyMode.PatchedRom"/> on the ROM side. Applying it in
    /// code, at load time, means the patch is reproducible from the stock ROM and lives in the
    /// repository instead of in an opaque pre-patched file. An already-patched image (an older
    /// stub at the same place) is accepted too: the driver region is rewritten and the earlier
    /// checksum work-around in the power-on test is put back to the stock instruction.
    /// </para>
    /// <para><b>Where the driver lives</b></para>
    /// <para>
    /// In the Mac Plus V3 ROM (checksum <c>4D1F8172</c>) the
    /// <c>.Sony</c> DRVR header sits at ROM offset <c>0x17D30</c> (Mac address <c>$417D30</c>):
    /// flags <c>$4F00</c>, then the Open/Prime/Control/Status/Close offsets, then the name
    /// <c>.Sony</c>. Its Prime routine is the furthest entry at <c>+$33A</c>, so the stock driver
    /// body is at least that long; nothing else in the ROM points into it (checked by scanning the
    /// stock image for long words in that range). The replacement is 296 bytes and stays well
    /// inside the first <c>$33A</c>.
    /// </para>
    /// <para><b>What the driver does</b></para>
    /// <para>
    /// The work is done by the host. The driver keeps the rules of the Device
    /// Manager and makes what the System expects a disk driver to have:
    ///  - Open makes the driver's variables ($310 bytes in the system heap, address in the low-memory variable
    ///    SonyVars), a drive status record and a place in the drive queue for each drive the host has, a timer
    ///    task that never runs, and a vertical retrace task. It answers <c>openErr</c> when the heap is full, and
    ///    gives back what it had got by then.
    ///  - Read, Write, Control and Status ask the host. A queued call ends in <c>IODone</c>, an immediate one and
    ///    <c>KillIO</c> with a return.
    ///  - The periodic Control call and the retrace task, twice a second, ask the host which drives got a disk
    ///    and post a disk-inserted event for each. The retrace task is there for the box that asks for a disk: it
    ///    does not call SystemTask.
    ///  - Close answers <c>closErr</c>.
    /// </para>
    /// <para><b>How it calls the host</b></para>
    /// <para>
    /// All of them go through one routine. It puts D0, D1, A0 and A1 on the stack,
    /// which is the call record (<see cref="HostFloppyCallRecord"/>), and writes the address of the record to
    /// <see cref="HostCallAddress"/>. The host does the work before that write ends and puts the answer into the
    /// record, from where the routine takes D0. A record belongs to one call, so an interrupt between two
    /// instructions can make a call of its own.
    /// </para>
    /// <para><b>Checksum</b></para>
    /// <para>
    /// The first long word of a Macintosh ROM is the 32-bit sum of every 16-bit
    /// word after it; the power-on test recomputes it and compares. The stock image gives
    /// <c>4D1F8172</c>. After the driver is replaced the sum is recomputed and stored, so the test
    /// passes with the real instruction in place rather than a patched-out compare.
    /// </para>
    /// </remarks>
    public static class CompactMacFloppyDriverRomPatch
    {
        #region Constants

        /// <summary>
        /// Size of a Macintosh Plus ROM image.
        /// </summary>
        public const int PlusRomSize = 128 * 1024;

        /// <summary>
        /// Size of a Macintosh SE ROM image.
        /// </summary>
        public const int SeRomSize = 256 * 1024;

        /// <summary>
        /// Checksum (first long word) of the stock Mac Plus V3 ROM.
        /// </summary>
        public const uint StockChecksum = 0x4D1F8172;

        /// <summary>
        /// ROM offset of the <c>.Sony</c> DRVR header in the Mac Plus V3 ROM (what <see cref="FindSonyDriver"/> returns for it).
        /// </summary>
        public const int PlusSonyDriverOffset = 0x17D30;

        /// <summary>
        /// ROM offset of the <c>.Sony</c> DRVR header in the Mac SE ROM (what <see cref="FindSonyDriver"/> returns for it).
        /// </summary>
        public const int SeSonyDriverOffset = 0x34680;

        /// <summary>
        /// Length of the DRVR header up to and including the name: 18 bytes of fields, then the 6-byte name.
        /// </summary>
        private const int DriverHeaderLength = 24;

        /// <summary>
        /// The DRVR name field: length 5, <c>.Sony</c>.
        /// </summary>
        private static readonly byte[] SonyName = { 0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79 };

        /// <summary>
        /// The long word the driver writes the address of a call record to. It is in the floppy chip's address
        /// range, which nothing else uses once the ROM's own driver is gone.
        /// </summary>
        public const uint HostCallAddress = 0x00C0_0100;

        /// <summary>
        /// The address in ROM files whose floppy driver was changed by another program. Such a file is known by it.
        /// </summary>
        private const uint ForeignHostCallAddress = 0x00C0_0069;

        /// <summary>
        /// ROM offset of the <c>eor.l d3,d1</c> in the power-on checksum test. An earlier patch
        /// turned it into <c>eor.l d1,d1</c> to defeat the test; this patch puts the stock
        /// instruction back and fixes the checksum instead.
        /// </summary>
        private const int ChecksumCompareOffset = 0x00D92;

        /// <summary>
        /// Stock <c>eor.l d3,d1</c>.
        /// </summary>
        private static readonly byte[] StockChecksumCompare = { 0xB7, 0x81 };

        /// <summary>
        /// The driver that takes the place of the ROM's: 68000 code, one instruction a line, with its offset from
        /// the driver's header.
        /// </summary>
        /// <remarks>
        /// II, IV and Devices with a page number are Inside Macintosh. In the variables, which are cleared when
        /// they are made, are used: at $2E0 a long word that stays 0, at $2E4 the addresses of the two drive
        /// status records and of the timer task (Blocks), at $2F0 the vertical retrace task (RetraceTask, its
        /// count VblCount at $2FA).
        /// </remarks>
        private static readonly byte[] ReplacementSonyDriver =
        {
            // The header of a driver (Inside Macintosh II-188; Devices 1-25 to 1-28).
            // Header:
            0x6F, 0x00,                                  // $000  dc.w  $6F00                      ; read, write, control, status, time wanted, locked
            0x00, 0x1E,                                  // $002  dc.w  30                         ; an accRun call every half second
            0x00, 0x00, 0x00, 0x00,                      // $004  dc.w  0, 0                       ; no event mask, no menu
            0x00, 0x92,                                  // $008  dc.w  Open
            0x00, 0x18,                                  // $00A  dc.w  Prime
            0x00, 0x22,                                  // $00C  dc.w  Control
            0x00, 0x1C,                                  // $00E  dc.w  Status
            0x00, 0x5A,                                  // $010  dc.w  Close
            0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79,          // $012  dc.b  5, '.Sony'

            // Read and Write. A0 = parameter block, A1 = device control entry, here and in Control and Status.
            // Prime:
            0x70, 0x02,                                  // $018  moveq   #2,d0                    ; HostFloppyRequest.Transfer
            0x60, 0x02,                                  // $01A  bra.s   Ask

            // Status:
            0x70, 0x04,                                  // $01C  moveq   #4,d0                    ; HostFloppyRequest.Status

            // Ask:
            0x61, 0x60,                                  // $01E  bsr.s   HostCall
            0x60, 0x16,                                  // $020  bra.s   Finish

            // Control:
            0x70, 0x03,                                  // $022  moveq   #3,d0                    ; HostFloppyRequest.Control
            0x61, 0x5A,                                  // $024  bsr.s   HostCall
            0x0C, 0x68, 0x00, 0x01, 0x00, 0x1A,          // $026  cmpi.w  #1,26(a0)                ; csCode = killCode?
            0x67, 0x1A,                                  // $02C  beq.s   Return                   ; KillIO always ends with RTS (II-194)
            0x0C, 0x68, 0x00, 0x41, 0x00, 0x1A,          // $02E  cmpi.w  #65,26(a0)               ; csCode = accRun?
            0x66, 0x02,                                  // $034  bne.s   Finish
            0x61, 0x30,                                  // $036  bsr.s   Poll

            // The end of a Prime, Control or Status call with the result in D0 (II-193; Devices 1-30).
            // Finish:
            0x08, 0x28, 0x00, 0x01, 0x00, 0x06,          // $038  btst    #1,6(a0)                 ; noQueueBit, bit 9 of ioTrap
            0x66, 0x0E,                                  // $03E  bne.s   Immediate
            0x4A, 0x40,                                  // $040  tst.w   d0
            0x6E, 0x06,                                  // $042  bgt.s   StillBusy
            0x2F, 0x38, 0x08, 0xFC,                      // $044  move.l  $8FC.w,-(sp)             ; jIODone: takes D0 and A1

            // Return:
            0x4E, 0x75,                                  // $048  rts

            // StillBusy:
            0x70, 0x00,                                  // $04A  moveq   #0,d0                    ; "in progress" is not an error
            0x4E, 0x75,                                  // $04C  rts

            // Immediate:
            0x4A, 0x40,                                  // $04E  tst.w   d0
            0x6F, 0x02,                                  // $050  ble.s   Store
            0x70, 0x00,                                  // $052  moveq   #0,d0

            // Store:
            0x31, 0x40, 0x00, 0x10,                      // $054  move.w  d0,16(a0)                ; ioResult
            0x4E, 0x75,                                  // $058  rts

            // Close:
            0x70, 0xE8,                                  // $05A  moveq   #-24,d0                  ; closErr: the disk driver stays open
            0x4E, 0x75,                                  // $05C  rts

            // The vertical retrace task: A0-A3 and D0-D3 are free (II-351).
            // Retrace:
            0x20, 0x78, 0x01, 0x34,                      // $05E  movea.l $134.w,a0                ; SonyVars
            0x31, 0x7C, 0x00, 0x1E, 0x02, 0xFA,          // $062  move.w  #30,VblCount(a0)         ; or the task is taken out of the queue (II-350)

            // Posts a disk-inserted event for every drive that got a disk. Keeps all registers.
            // Poll:
            0x48, 0xE7, 0x80, 0x80,                      // $068  movem.l d0/a0,-(sp)

            // NextDisk:
            0x70, 0x05,                                  // $06C  moveq   #5,d0                    ; HostFloppyRequest.Poll
            0x61, 0x10,                                  // $06E  bsr.s   HostCall
            0x67, 0x08,                                  // $070  beq.s   NoMore
            0x30, 0x7C, 0x00, 0x07,                      // $072  movea.w #7,a0                    ; diskEvt; the message is the drive number in D0 (II-68)
            0xA0, 0x2F,                                  // $076  _PostEvent
            0x60, 0xF2,                                  // $078  bra.s   NextDisk

            // NoMore:
            0x4C, 0xDF, 0x01, 0x01,                      // $07A  movem.l (sp)+,d0/a0
            0x4E, 0x75,                                  // $07E  rts

            // Every request to the host. The four registers on the stack are the call record; the write of its
            // address carries out the request, and the host puts the answer where D0 is. D1, A0 and A1 are kept,
            // and the flags are those of the answer.
            // HostCall:
            0x48, 0xE7, 0xC0, 0xC0,                      // $080  movem.l d0-d1/a0-a1,-(sp)
            0x23, 0xCF, 0x00, 0xC0, 0x01, 0x00,          // $084  move.l  sp,$C00100               ; HostCallAddress
            0x4C, 0xDF, 0x03, 0x03,                      // $08A  movem.l (sp)+,d0-d1/a0-a1
            0x4A, 0x80,                                  // $08E  tst.l   d0

            // Never:
            0x4E, 0x75,                                  // $090  rts                              ; also the routine of the timer task

            // A2 = variables, A3 = parameter block, A4 = list of blocks in the variables, D3 = connector.
            // Open:
            0x48, 0xE7, 0x10, 0xF8,                      // $092  movem.l d3/a0-a4,-(sp)
            0x26, 0x48,                                  // $096  movea.l a0,a3
            0x20, 0x3C, 0x00, 0x00, 0x03, 0x10,          // $098  move.l  #$310,d0
            0xA7, 0x1E,                                  // $09E  _NewPtr ,SYS,CLEAR               ; D0 = size, A0 = block (II-36)
            0x66, 0x7A,                                  // $0A0  bne.s   Failed
            0x24, 0x48,                                  // $0A2  movea.l a0,a2
            0x49, 0xEA, 0x02, 0xE4,                      // $0A4  lea     Blocks(a2),a4
            0x76, 0x02,                                  // $0A8  moveq   #2,d3

            // All memory is fetched before anything goes into a queue, so that a full heap leaves nothing behind.
            // GetBlock:
            0x70, 0x20,                                  // $0AA  moveq   #32,d0
            0xA7, 0x1E,                                  // $0AC  _NewPtr ,SYS,CLEAR
            0x66, 0x5E,                                  // $0AE  bne.s   GiveBack
            0x28, 0xC8,                                  // $0B0  move.l  a0,(a4)+
            0x51, 0xCB, 0xFF, 0xF6,                      // $0B2  dbra    d3,GetBlock
            0x21, 0xCA, 0x01, 0x34,                      // $0B6  move.l  a2,$134.w                ; SonyVars
            0x49, 0xEA, 0x02, 0xE4,                      // $0BA  lea     Blocks(a2),a4
            0x76, 0x00,                                  // $0BE  moveq   #0,d3

            // NextDrive:
            0x20, 0x5C,                                  // $0C0  movea.l (a4)+,a0                 ; the drive status record
            0x22, 0x03,                                  // $0C2  move.l  d3,d1
            0x70, 0x01,                                  // $0C4  moveq   #1,d0                    ; HostFloppyRequest.Open; A1 is still the device control entry
            0x61, 0xB8,                                  // $0C6  bsr.s   HostCall                 ; D0 = drive number
            0x67, 0x0C,                                  // $0C8  beq.s   NoDrive
            0x48, 0x40,                                  // $0CA  swap    d0
            0x30, 0x3C, 0xFF, 0xFB,                      // $0CC  move.w  #-5,d0                   ; drive number : reference number of .Sony
            0x5C, 0x88,                                  // $0D0  addq.l  #6,a0                    ; the drive queue element in the record
            0xA0, 0x4E,                                  // $0D2  _AddDrive                        ; Technical Note #108
            0x60, 0x06,                                  // $0D4  bra.s   Drive2

            // NoDrive:
            0xA0, 0x1F,                                  // $0D6  _DisposPtr
            0x42, 0xAC, 0xFF, 0xFC,                      // $0D8  clr.l   -4(a4)

            // Drive2:
            0x52, 0x43,                                  // $0DC  addq.w  #1,d3
            0x0C, 0x43, 0x00, 0x02,                      // $0DE  cmpi.w  #2,d3
            0x6D, 0xDC,                                  // $0E2  blt.s   NextDrive
            0x20, 0x54,                                  // $0E4  movea.l (a4),a0                  ; the timer task: a block of its own, because the System may dispose of it
            0x49, 0xFA, 0xFF, 0xA8,                      // $0E6  lea     Never(pc),a4
            0x21, 0x4C, 0x00, 0x06,                      // $0EA  move.l  a4,6(a0)                 ; tmAddr (IV-299)
            0xA0, 0x58,                                  // $0EE  _InsTime                         ; never started with _PrimeTime
            0x41, 0xEA, 0x02, 0xF0,                      // $0F0  lea     RetraceTask(a2),a0
            0x31, 0x7C, 0x00, 0x01, 0x00, 0x04,          // $0F4  move.w  #1,4(a0)                 ; qType = vType (II-350)
            0x49, 0xFA, 0xFF, 0x62,                      // $0FA  lea     Retrace(pc),a4
            0x21, 0x4C, 0x00, 0x06,                      // $0FE  move.l  a4,6(a0)                 ; vblAddr
            0x31, 0x7C, 0x00, 0x1E, 0x00, 0x0A,          // $102  move.w  #30,10(a0)               ; vblCount: half a second
            0xA0, 0x33,                                  // $108  _VInstall
            0x70, 0x00,                                  // $10A  moveq   #0,d0                    ; noErr
            0x60, 0x10,                                  // $10C  bra.s   Opened

            // The long word in front of the list is 0 and ends the loop.
            // GiveBack:
            0x20, 0x24,                                  // $10E  move.l  -(a4),d0
            0x67, 0x06,                                  // $110  beq.s   FreeVariables
            0x20, 0x40,                                  // $112  movea.l d0,a0
            0xA0, 0x1F,                                  // $114  _DisposPtr
            0x60, 0xF6,                                  // $116  bra.s   GiveBack

            // FreeVariables:
            0x20, 0x4A,                                  // $118  movea.l a2,a0
            0xA0, 0x1F,                                  // $11A  _DisposPtr

            // Failed:
            0x70, 0xE9,                                  // $11C  moveq   #-23,d0                  ; openErr

            // Opened:
            0x37, 0x40, 0x00, 0x10,                      // $11E  move.w  d0,16(a3)                ; ioResult: D0 alone is not enough for Open (II-193)
            0x4C, 0xDF, 0x1F, 0x08,                      // $122  movem.l (sp)+,d3/a0-a4
            0x4E, 0x75,                                  // $126  rts
        };
        #endregion Constants

        #region Public methods

        /// <summary>
        /// Is <paramref name="rom"/> a Mac Plus V3 image this patch can be applied to — either the
        /// stock ROM, or one that already carries a replacement floppy driver at the same place?
        /// </summary>
        /// <param name="rom">
        /// ROM image bytes.
        /// </param>
        /// <returns>
        /// <c>true</c> when <see cref="Apply"/> will accept the image.
        /// </returns>
        public static bool CanApply(byte[] rom)
        {
            return FindSonyDriver(rom) >= 0;
        }

        /// <summary>
        /// Find the <c>.Sony</c> DRVR header in a compact-Mac ROM image: the name field
        /// <c>.Sony</c> preceded by a header whose flags word has the four driver-enable bits and
        /// the lock bit set and whose five entry offsets are even and small. The other places the
        /// string appears in a ROM (name lists) have no such header in front of them.
        /// </summary>
        /// <param name="rom">
        /// ROM image bytes (128 KB Plus or 256 KB SE).
        /// </param>
        /// <returns>
        /// The header's offset, or -1 when no driver header is present or the image size is not a
        /// compact-Mac ROM size.
        /// </returns>
        public static int FindSonyDriver(byte[] rom)
        {
            if (rom == null || (rom.Length != PlusRomSize && rom.Length != SeRomSize)) return -1;
            int last = rom.Length - DriverHeaderLength;
            for (int header = 0; header <= last; header += 2)
            {
                if (!MatchesAt(rom, header + 18, SonyName)) continue;
                // drvrFlags: the enable bits $0F00 and the lock bit $4000 are set on a disk driver.
                if ((rom[header] & 0x4F) != 0x4F || rom[header + 1] != 0x00) continue;
                bool offsetsLookRight = true;
                for (int entry = 8; entry <= 16 && offsetsLookRight; entry += 2)
                {
                    int offset = (rom[header + entry] << 8) | rom[header + entry + 1];
                    if ((offset & 1) != 0 || offset >= 0x1000) offsetsLookRight = false;
                }
                if (offsetsLookRight) return header;
            }
            return -1;
        }

        /// <summary>
        /// Apply the patch to a COPY of <paramref name="rom"/>: install the small <c>.Sony</c> driver
        /// over the ROM's own, put back the Plus power-on checksum compare if an earlier patch
        /// had defeated it, and store the recomputed checksum in the first long word.
        /// </summary>
        /// <param name="rom">
        /// The source image (left untouched).
        /// </param>
        /// <param name="patched">
        /// The patched copy.
        /// </param>
        /// <returns>
        /// <c>false</c> when the image has no <c>.Sony</c> driver header; <paramref name="patched"/> is then null.
        /// </returns>
        public static bool Apply(byte[] rom, out byte[]? patched)
        {
            patched = null;
            int driver = FindSonyDriver(rom);
            if (driver < 0) return false;
            byte[] copy = new byte[rom.Length];
            Array.Copy(rom, copy, rom.Length);
            Array.Copy(ReplacementSonyDriver, 0, copy, driver, ReplacementSonyDriver.Length);
            if (rom.Length == PlusRomSize
                && copy[ChecksumCompareOffset] == 0xB3 && copy[ChecksumCompareOffset + 1] == 0x81)
            {
                // The older pre-patched Plus image defeated the checksum test (eor.l d1,d1); the
                // test can pass honestly now that the checksum is recomputed.
                Array.Copy(StockChecksumCompare, 0, copy, ChecksumCompareOffset, StockChecksumCompare.Length);
            }
            uint sum = ComputeRomSum(copy);
            copy[0] = (byte)(sum >> 24);
            copy[1] = (byte)(sum >> 16);
            copy[2] = (byte)(sum >> 8);
            copy[3] = (byte)sum;
            Logger.Log($"[MacClassic] small .Sony driver installed at ROM offset 0x{driver:X5} ({ReplacementSonyDriver.Length} bytes); ROM checksum rewritten to 0x{sum:X8}",
                       Logger.LogLevel.Machine);
            patched = copy;
            return true;
        }

        /// <summary>
        /// The ROM's own checksum: the 32-bit sum of every big-endian 16-bit word after the first
        /// long word. The stock Mac Plus V3 image sums to <see cref="StockChecksum"/>.
        /// </summary>
        /// <param name="rom">
        /// ROM image bytes (even length).
        /// </param>
        /// <returns>
        /// The sum the power-on test expects to find at offset 0.
        /// </returns>
        public static uint ComputeRomSum(byte[] rom)
        {
            uint sum = 0;
            int end = rom.Length & ~1;
            for (int i = 4; i < end; i += 2)
            {
                sum += (uint)((rom[i] << 8) | rom[i + 1]);
            }
            return sum;
        }

        /// <summary>
        /// Does the image carry a <c>.Sony</c> driver that calls the host? True for an image made by
        /// <see cref="Apply"/> and for a file changed by another program: each has a DRVR header whose name is
        /// <c>.Sony</c>, and the address of its host call somewhere in the first <c>$33A</c> bytes of the driver.
        /// </summary>
        /// <param name="rom">
        /// ROM image bytes.
        /// </param>
        /// <returns>
        /// <c>true</c> when a replacement floppy driver is present.
        /// </returns>
        public static bool IsPatchedDriver(byte[] rom)
        {
            int driver = FindSonyDriver(rom);
            if (driver < 0) return false;
            int last = Math.Min(rom.Length, driver + 0x33A) - sizeof(uint);
            for (int i = driver + DriverHeaderLength; i <= last; i += 2)
            {
                uint address = BinaryPrimitives.ReadUInt32BigEndian(rom.AsSpan(i));
                if (address == HostCallAddress || address == ForeignHostCallAddress) return true;
            }
            return false;
        }

        #endregion Public methods

        #region Private methods

        private static bool MatchesAt(byte[] haystack, int offset, byte[] needle)
        {
            if (offset < 0 || offset + needle.Length > haystack.Length) return false;
            for (int i = 0; i < needle.Length; i++)
            {
                if (haystack[offset + i] != needle[i]) return false;
            }
            return true;
        }

        #endregion Private methods
    }
}
