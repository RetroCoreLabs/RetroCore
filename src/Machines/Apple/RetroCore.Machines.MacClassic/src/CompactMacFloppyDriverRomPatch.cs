//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Replaces the <c>.Sony</c> floppy driver inside a compact Macintosh ROM (Plus V3, SE) with a
    /// small driver that hands every call to the host through the host call (<see cref="HostFloppyDriver"/>),
    /// and fixes the ROM checksum afterwards so the ROM's own power-on checksum test passes on
    /// the changed image. The driver is found by its DRVR header, not by a fixed offset.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Acknowledgement.</b> Replacing the ROM's <c>.Sony</c> driver with a stub that calls the
    /// host is the approach Basilisk II takes, and the Macintosh Plus flavour of it, with the
    /// host trap at <c>$C00069</c>, comes from Matt Evans' umac. The stub here is written from
    /// the Device Manager's driver contract in Inside Macintosh and does its own
    /// <c>_AddDrive</c>, <c>_PostEvent</c> and memory calls in 68000 code; the trap address was
    /// kept so older pre-patched ROM images keep working.
    /// </para>
    /// <para>
    /// This is the whole of <see cref="MacFloppyMode.PatchedRom"/> on the ROM side. Applying it in
    /// code, at load time, means the patch is reproducible from the stock ROM and lives in the
    /// repository instead of in an opaque pre-patched file. An already-patched image (an older
    /// stub at the same place) is accepted too: the driver region is rewritten and the earlier
    /// checksum work-around in the power-on test is put back to the stock instruction.
    /// </para>
    /// <para>
    /// <b>Where the driver lives.</b> In the Mac Plus V3 ROM (checksum <c>4D1F8172</c>) the
    /// <c>.Sony</c> DRVR header sits at ROM offset <c>0x17D30</c> (Mac address <c>$417D30</c>):
    /// flags <c>$4F00</c>, then the Open/Prime/Control/Status/Close offsets, then the name
    /// <c>.Sony</c>. Its Prime routine is the furthest entry at <c>+$33A</c>, so the stock driver
    /// body is at least that long; nothing else in the ROM points into it (checked by scanning the
    /// stock image for long words in that range). The replacement is 284 bytes and stays well
    /// inside the first <c>$33A</c>.
    /// </para>
    /// <para>
    /// <b>The driver itself</b> (MC68000, assembled by hand and checked with a disassembler) follows
    /// the Device Manager's contract for a ROM driver: on entry A0 is the parameter block and A1
    /// the device control entry; a result comes back in D0; an immediate call (ioTrap bit 9 set)
    /// returns with RTS, a queued call finishes by jumping through <c>JIODone</c> at <c>$8FC</c>,
    /// and a positive D0 means "still in progress" so the driver returns without IODone.
    /// </para>
    /// <list type="bullet">
    /// <item><description><b>Header:</b> <c>drvrFlags = $6F00</c> — dNeedLock, dNeedTime, and
    /// Status/Control/Write/Read enabled. <c>drvrDelay = 0</c> so the Device Manager calls the
    /// accRun control (csCode 65) on every SystemTask pass.</description></item>
    /// <item><description><b>Open:</b> allocates the driver's variable block (<c>$310</c> bytes,
    /// cleared, pointer stored in the <c>SonyVars</c> low-memory global at <c>$134</c> as the stock
    /// driver does) and puts one timer task that never runs into the Time Manager queue
    /// (<c>_InsTime</c>, Inside Macintosh IV-300). The stock drivers of the Plus and the SE do so
    /// too (measured), and System 6.0.7 counts on it: when it puts its own Time Manager in, it
    /// disposes of the first task in the queue. It also puts a task into the vertical retrace queue
    /// (<c>_VInstall</c>; Inside Macintosh II-212 says the Disk Driver has one), see below. Then for
    /// each of the two drive connectors it allocates a 32-byte drive status record, calls the host with function 0 (D3 = connector 0 or 1, A2 = the record) and, when
    /// the host answers with a drive number in D0, calls <c>_AddDrive</c> with that drive number
    /// and the <c>.Sony</c> refnum (-5). A connector the host declines is freed again.</description></item>
    /// <item><description><b>Prime / Status:</b> host function 1 / 3, then the common return.</description></item>
    /// <item><description><b>Control:</b> host function 2. For accRun the stub then repeats host
    /// function 4 ("which drive got a disk?") and posts a disk-inserted event (<c>_PostEvent</c>,
    /// A0 = 7, D0 = drive number) for each one, until the host answers 0. KillIO (csCode 1) returns
    /// straight to the caller.</description></item>
    /// <item><description><b>The retrace task:</b> twice a second, the same question and the same
    /// event as for accRun. accRun alone is not enough: the System's "Please insert the disk" box
    /// does not call SystemTask, so a disk put in there was never seen.</description></item>
    /// <item><description><b>Close:</b> returns <c>closErr</c> — the ROM disk driver cannot be closed.</description></item>
    /// </list>
    /// <para>
    /// <b>Checksum.</b> The first long word of a Macintosh ROM is the 32-bit sum of every 16-bit
    /// word after it; the power-on test recomputes it and compares. The stock image gives
    /// <c>4D1F8172</c>. After the driver is replaced the sum is recomputed and stored, so the test
    /// passes with the real instruction in place rather than a patched-out compare.
    /// </para>
    /// </remarks>
    public static class CompactMacFloppyDriverRomPatch
    {
        #region Constants

        /// <summary>Size of a Macintosh Plus ROM image.</summary>
        public const int PlusRomSize = 128 * 1024;

        /// <summary>Size of a Macintosh SE ROM image.</summary>
        public const int SeRomSize = 256 * 1024;

        /// <summary>Checksum (first long word) of the stock Mac Plus V3 ROM.</summary>
        public const uint StockChecksum = 0x4D1F8172;

        /// <summary>ROM offset of the <c>.Sony</c> DRVR header in the Mac Plus V3 ROM (what <see cref="FindSonyDriver"/> returns for it).</summary>
        public const int PlusSonyDriverOffset = 0x17D30;

        /// <summary>ROM offset of the <c>.Sony</c> DRVR header in the Mac SE ROM (what <see cref="FindSonyDriver"/> returns for it).</summary>
        public const int SeSonyDriverOffset = 0x34680;

        /// <summary>Length of the DRVR header up to and including the name: 18 bytes of fields, then the 6-byte name.</summary>
        private const int DriverHeaderLength = 24;

        /// <summary>The DRVR name field: length 5, <c>.Sony</c>.</summary>
        private static readonly byte[] SonyName = { 0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79 };

        /// <summary>The address the stub writes its function code to — the host-call byte.</summary>
        public const uint HostCallAddress = 0x00C0_0069;

        /// <summary>
        /// ROM offset of the <c>eor.l d3,d1</c> in the power-on checksum test. An earlier patch
        /// turned it into <c>eor.l d1,d1</c> to defeat the test; this patch puts the stock
        /// instruction back and fixes the checksum instead.
        /// </summary>
        private const int ChecksumCompareOffset = 0x00D92;

        /// <summary>Stock <c>eor.l d3,d1</c>.</summary>
        private static readonly byte[] StockChecksumCompare = { 0xB7, 0x81 };

        /// <summary>
        /// The replacement <c>.Sony</c> driver. Offsets in the header are relative to the header
        /// start: Open <c>$18</c>, Prime <c>$6E</c>, Control <c>$78</c>, Status <c>$AE</c>,
        /// Close <c>$CA</c>; the host-call address is the long word at <c>$CE</c>.
        /// </summary>
        private static readonly byte[] ReplacementSonyDriver =
        {
            // ── DRVR header ──
            0x6F, 0x00,             // drvrFlags: dNeedLock | dNeedTime | dStatEnable | dCtlEnable | dWritEnable | dReadEnable
            0x00, 0x00,             // drvrDelay 0 — accRun on every SystemTask pass
            0x00, 0x00,             // drvrEMask
            0x00, 0x00,             // drvrMenu
            0x00, 0x18,             // Open
            0x00, 0x6E,             // Prime
            0x00, 0x78,             // Control
            0x00, 0xAE,             // Status
            0x00, 0xCA,             // Close
            0x05, 0x2E, 0x53, 0x6F, 0x6E, 0x79, // ".Sony"

            // ── Open ($18) ──
            0x48, 0xE7, 0x10, 0x3C,             // movem.l d3/a2-a5,-(sp)
            0x28, 0x48,                         // movea.l a0,a4            keep the parameter block
            0x2A, 0x49,                         // movea.l a1,a5            keep the DCE
            0x26, 0x7A, 0x00, 0xAC,             // movea.l PVADDR(pc),a3
            0x20, 0x3C, 0x00, 0x00, 0x03, 0x10, // move.l #$310,d0          driver variable block, stock size
            0xA7, 0x1E,                         // _NewPtr ,SYS,CLEAR
            0x61, 0x00, 0x00, 0xA4,             // bsr.w keepAndTasks       SonyVars and the two tasks
            0x76, 0x00,                         // moveq #0,d3              connector index
            // next:
            0x70, 0x20,                         // moveq #32,d0             drive status record
            0xA7, 0x1E,                         // _NewPtr ,SYS,CLEAR
            0x24, 0x48,                         // movea.l a0,a2
            0x20, 0x0A,                         // move.l a2,d0
            0x67, 0x2A,                         // beq.s fail               out of memory
            0x20, 0x4C,                         // movea.l a4,a0
            0x22, 0x4D,                         // movea.l a5,a1
            0x16, 0xBC, 0x00, 0x00,             // move.b #0,(a3)           host OPEN: A0 pb, A1 dce, A2 record, D3 connector → D0 drive number
            0x4A, 0x80,                         // tst.l d0
            0x6F, 0x0E,                         // ble.s noDrive            0 or negative: no drive on this connector
            0x48, 0x40,                         // swap d0                  drive number to the high word
            0x30, 0x3C, 0xFF, 0xFB,             // move.w #-5,d0            .Sony refnum in the low word
            0x20, 0x4A,                         // movea.l a2,a0
            0x5C, 0x88,                         // addq.l #6,a0             → dsQLink, the drive queue element
            0xA0, 0x4E,                         // _AddDrive
            0x60, 0x04,                         // bra.s cont
            // noDrive:
            0x20, 0x4A,                         // movea.l a2,a0
            0xA0, 0x1F,                         // _DisposPtr
            // cont:
            0x52, 0x43,                         // addq.w #1,d3
            0x0C, 0x43, 0x00, 0x02,             // cmpi.w #2,d3
            0x6D, 0xD0,                         // blt.s next
            0x70, 0x00,                         // moveq #0,d0              noErr
            0x60, 0x02,                         // bra.s exit
            // fail:
            0x70, 0xE9,                         // moveq #-23,d0            openErr
            // exit:
            0x4C, 0xDF, 0x3C, 0x08,             // movem.l (sp)+,d3/a2-a5
            0x4E, 0x75,                         // rts

            // ── Prime ($6E) ──
            0x24, 0x7A, 0x00, 0x5E,             // movea.l PVADDR(pc),a2
            0x14, 0xBC, 0x00, 0x01,             // move.b #1,(a2)           host PRIME
            0x60, 0x3E,                         // bra.s IOReturn

            // ── Control ($78) ──
            0x24, 0x7A, 0x00, 0x54,             // movea.l PVADDR(pc),a2
            0x14, 0xBC, 0x00, 0x02,             // move.b #2,(a2)           host CONTROL
            0x0C, 0x68, 0x00, 0x41, 0x00, 0x1A, // cmpi.w #65,csCode(a0)    accRun?
            0x66, 0x1C,                         // bne.s notAccRun
            // poll:
            0x14, 0xBC, 0x00, 0x04,             // move.b #4,(a2)           host POLL → D0 = drive with a new disk, 0 = none
            0x4A, 0x40,                         // tst.w d0
            0x67, 0x10,                         // beq.s polled
            0x48, 0xE7, 0x00, 0xC0,             // movem.l a0-a1,-(sp)
            0x30, 0x7C, 0x00, 0x07,             // movea.w #7,a0            diskEvt
            0xA0, 0x2F,                         // _PostEvent               message = drive number
            0x4C, 0xDF, 0x03, 0x00,             // movem.l (sp)+,a0-a1
            0x60, 0xE8,                         // bra.s poll
            // polled:
            0x70, 0x00,                         // moveq #0,d0
            0x60, 0x12,                         // bra.s IOReturn
            // notAccRun:
            0x0C, 0x68, 0x00, 0x01, 0x00, 0x1A, // cmpi.w #1,csCode(a0)     KillIO?
            0x66, 0x0A,                         // bne.s IOReturn
            0x4E, 0x75,                         // rts

            // ── Status ($AE) ──
            0x24, 0x7A, 0x00, 0x1E,             // movea.l PVADDR(pc),a2
            0x14, 0xBC, 0x00, 0x03,             // move.b #3,(a2)           host STATUS
            // IOReturn:
            0x32, 0x28, 0x00, 0x06,             // move.w ioTrap(a0),d1
            0x08, 0x01, 0x00, 0x09,             // btst #9,d1               noQueueBit → immediate call
            0x66, 0x08,                         // bne.s ret
            0x4A, 0x40,                         // tst.w d0
            0x6E, 0x04,                         // bgt.s ret                positive: still in progress
            0x2F, 0x38, 0x08, 0xFC,             // move.l JIODone($8FC).w,-(sp)
            // ret:
            0x4E, 0x75,                         // rts

            // ── Close ($CA) ──
            0x70, 0xE8,                         // moveq #-24,d0            closErr
            0x4E, 0x75,                         // rts

            // ── PVADDR ($CE) ──
            0x00, 0xC0, 0x00, 0x69,

            // ── keepAndTasks ($D2), part of Open ──
            0x21, 0xC8, 0x01, 0x34,             // move.l a0,SonyVars($134).w
            0x70, 0x0E,                         // moveq #14,d0             a TMTask whose tmCount is read as a long word
            0xA7, 0x1E,                         // _NewPtr ,SYS,CLEAR
            0x4A, 0x40,                         // tst.w d0
            0x66, 0x20,                         // bne.s noTask             out of memory
            0xA0, 0x58,                         // _InsTime
            0x70, 0x0E,                         // moveq #14,d0             a VBLTask
            0xA7, 0x1E,                         // _NewPtr ,SYS,CLEAR
            0x4A, 0x40,                         // tst.w d0
            0x66, 0x16,                         // bne.s noTask             out of memory
            0x31, 0x7C, 0x00, 0x01, 0x00, 0x04, // move.w #1,qType(a0)      vType
            0x43, 0xFA, 0x00, 0x10,             // lea diskTask(pc),a1
            0x21, 0x49, 0x00, 0x06,             // move.l a1,vblAddr(a0)
            0x31, 0x7C, 0x00, 0x1E, 0x00, 0x0A, // move.w #30,vblCount(a0)  half a second
            0xA0, 0x33,                         // _VInstall
            // noTask:
            0x4E, 0x75,                         // rts

            // ── diskTask ($100): the vertical retrace interrupt calls it, A0 = its VBLTask ──
            0x31, 0x7C, 0x00, 0x1E, 0x00, 0x0A, // move.w #30,vblCount(a0)  call it again
            0x24, 0x7A, 0xFF, 0xC6,             // movea.l PVADDR(pc),a2
            // nextDisk:
            0x14, 0xBC, 0x00, 0x04,             // move.b #4,(a2)           host POLL → D0 = drive with a new disk, 0 = none
            0x4A, 0x40,                         // tst.w d0
            0x67, 0x08,                         // beq.s noDisk
            0x30, 0x7C, 0x00, 0x07,             // movea.w #7,a0            diskEvt
            0xA0, 0x2F,                         // _PostEvent               message = drive number
            0x60, 0xF0,                         // bra.s nextDisk
            // noDisk:
            0x4E, 0x75,                         // rts
        };

        #endregion Constants

        #region Public methods

        /// <summary>
        /// Is <paramref name="rom"/> a Mac Plus V3 image this patch can be applied to — either the
        /// stock ROM, or one that already carries a replacement floppy driver at the same place?
        /// </summary>
        /// <param name="rom">ROM image bytes.</param>
        /// <returns><c>true</c> when <see cref="Apply"/> will accept the image.</returns>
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
        /// Apply the patch to a COPY of <paramref name="rom"/>: install the host call <c>.Sony</c> driver
        /// over the ROM's own, put back the Plus power-on checksum compare if an earlier patch
        /// had defeated it, and store the recomputed checksum in the first long word.
        /// </summary>
        /// <param name="rom">The source image (left untouched).</param>
        /// <param name="patched">The patched copy.</param>
        /// <returns><c>false</c> when the image has no <c>.Sony</c> driver header; <paramref name="patched"/> is then null.</returns>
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
            Logger.Log($"[MacClassic] host call .Sony driver installed at ROM offset 0x{driver:X5} ({ReplacementSonyDriver.Length} bytes); ROM checksum rewritten to 0x{sum:X8}",
                       Logger.LogLevel.Machine);
            patched = copy;
            return true;
        }

        /// <summary>
        /// The ROM's own checksum: the 32-bit sum of every big-endian 16-bit word after the first
        /// long word. The stock Mac Plus V3 image sums to <see cref="StockChecksum"/>.
        /// </summary>
        /// <param name="rom">ROM image bytes (even length).</param>
        /// <returns>The sum the power-on test expects to find at offset 0.</returns>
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
        /// Does the image carry a host call <c>.Sony</c> driver at the stock driver's place? True for
        /// both the earlier pre-patched file and an image produced by <see cref="Apply"/>: each has a
        /// DRVR header there whose name is <c>.Sony</c>, and the host-call address somewhere in the
        /// first <c>$33A</c> bytes of the driver.
        /// </summary>
        /// <param name="rom">ROM image bytes.</param>
        /// <returns><c>true</c> when a replacement floppy driver is present.</returns>
        public static bool IsPatchedDriver(byte[] rom)
        {
            int driver = FindSonyDriver(rom);
            if (driver < 0) return false;
            byte[] trap = { 0x00, 0xC0, 0x00, 0x69 };
            int last = Math.Min(rom.Length, driver + 0x33A) - trap.Length;
            for (int i = driver + DriverHeaderLength; i <= last; i += 2)
            {
                if (MatchesAt(rom, i, trap)) return true;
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
