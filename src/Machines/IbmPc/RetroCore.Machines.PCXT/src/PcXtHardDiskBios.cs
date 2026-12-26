//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Intelx86;

namespace RetroCore.Machines.PCXT
{
    /// <summary>
    /// High-level-emulation (HLE) INT 13h fixed-disk servicer for the
    /// PC/XT machine. This is the C# side of Approach B from
    /// <c>docs/xt-hdd-boot-analysis.md</c>: GLaBIOS ships no hard-disk INT 13h
    /// handler, so we service fixed-disk calls (<c>DL >= 0x80</c>) directly from
    /// the block-device manager (<c>StorageManager</c>)-backed
    /// XT-IDE images instead of routing them through an option-ROM driver. It is
    /// the exact x86 analogue of the C64 KERNAL <c>$FFD5</c> LOAD trap.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The servicer is invoked from the CPU's
    /// <see cref="Cpu8086.OnSoftwareInterrupt"/> hook for vector 0x13 (see
    /// <see cref="PcXtMachine"/> HLE wiring). It reads and writes the
    /// live CPU register file (<see cref="Cpu8086.Registers"/>) and the guest's
    /// physical memory through the machine's <c>ReadGuest</c> / <c>WriteGuest</c>
    /// callbacks. Because the CPU's software-INT trap skips the IVT push, the
    /// servicer reports success/failure by writing the live carry flag (CF)
    /// directly — that is precisely what the caller sees after the <c>INT 13h</c>.
    /// </para>
    /// <para>
    /// Register conventions follow the HDD implementation guide §4. The CHS→LBA
    /// translation (guide §5) is
    /// <c>LBA = (cyl * heads + head) * spt + (sector - 1)</c>, byte offset
    /// <c>LBA * 512</c>. Geometry comes from the geometry the machine derived
    /// when the image was mounted (the same <see cref="RetroCore.Devices.ATA.AtaDiskConfig"/>
    /// the XT-IDE channel uses), surfaced through the <c>GeometryProvider</c>.
    /// </para>
    /// <para>
    /// <b>NO LINQ / NO foreach</b> — indexed loops only, per project standards.
    /// </para>
    /// </remarks>
    public sealed class PcXtHardDiskBios
    {
        // ── Constants ───────────────────────────────────────────────────────

        /// <summary>Bytes per disk sector — the IBM PC/XT 512-byte convention.</summary>
        private const int SectorSize = 512;

        /// <summary>BIOS Data Area segment (linear base 0x00400) — the 40:xx area.</summary>
        private const uint BdaBase = 0x00400u;

        /// <summary>BDA 40:74h — last hard-disk operation status byte (HDD guide §6).</summary>
        private const uint BdaHddStatus = BdaBase + 0x74u;

        // INT 13h status codes (HDD guide §4, AH=01h table).

        /// <summary>Status 0x00 — no error / success.</summary>
        private const byte StatusOk = 0x00;

        /// <summary>Status 0x01 — invalid command / unknown function.</summary>
        private const byte StatusBadCommand = 0x01;

        /// <summary>Status 0x04 — sector not found (CHS out of range).</summary>
        private const byte StatusSectorNotFound = 0x04;

        /// <summary>Status 0xAA — drive not ready (present unit slot but no image mounted).</summary>
        private const byte StatusNotReady = 0xAA;

        // ── Delegates (named, no event Action) ──────────────────────────────

        /// <summary>
        /// Returns whether the given fixed-disk unit (0-based; <c>DL - 0x80</c>)
        /// has a mounted image, and if so its CHS geometry + total sector count.
        /// </summary>
        /// <param name="unit">Zero-based fixed-disk unit (DL minus 0x80).</param>
        /// <param name="cylinders">Out — cylinder count of the mounted image.</param>
        /// <param name="heads">Out — head count of the mounted image.</param>
        /// <param name="sectorsPerTrack">Out — sectors per track of the mounted image.</param>
        /// <param name="totalSectors">Out — total 512-byte sectors on the image.</param>
        /// <returns><c>true</c> when the unit has a mounted image; otherwise <c>false</c>.</returns>
        public delegate bool DiskGeometryProvider(int unit, out int cylinders, out int heads, out int sectorsPerTrack, out long totalSectors);

        /// <summary>Reads <paramref name="count"/> raw bytes at <paramref name="byteOffset"/> from the unit's image.</summary>
        /// <param name="unit">Zero-based fixed-disk unit.</param>
        /// <param name="byteOffset">Byte offset from the start of the image.</param>
        /// <param name="count">Number of bytes to read.</param>
        /// <returns>The bytes read (length == count when in range).</returns>
        public delegate byte[] DiskReader(int unit, long byteOffset, int count);

        /// <summary>Writes <paramref name="data"/> at <paramref name="byteOffset"/> on the unit's image.</summary>
        /// <param name="unit">Zero-based fixed-disk unit.</param>
        /// <param name="byteOffset">Byte offset from the start of the image.</param>
        /// <param name="data">Bytes to write.</param>
        public delegate void DiskWriter(int unit, long byteOffset, byte[] data);

        /// <summary>Reads one byte of guest physical memory.</summary>
        /// <param name="physicalAddress">20-bit physical address.</param>
        /// <returns>The byte at that address.</returns>
        public delegate byte GuestMemoryReader(uint physicalAddress);

        /// <summary>Writes one byte of guest physical memory.</summary>
        /// <param name="physicalAddress">20-bit physical address.</param>
        /// <param name="value">Byte to write.</param>
        public delegate void GuestMemoryWriter(uint physicalAddress, byte value);

        // ── Fields ──────────────────────────────────────────────────────────

        private readonly Cpu8086 _cpu;
        private readonly DiskGeometryProvider _geometry;
        private readonly DiskReader _read;
        private readonly DiskWriter _write;
        private readonly GuestMemoryReader _memRead;
        private readonly GuestMemoryWriter _memWrite;

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>
        /// Build the INT 13h servicer.
        /// </summary>
        /// <param name="cpu">The 8086 whose live register file the servicer reads + writes.</param>
        /// <param name="geometry">Callback supplying per-unit mounted state + geometry.</param>
        /// <param name="read">Callback reading raw image bytes for a unit.</param>
        /// <param name="write">Callback writing raw image bytes for a unit.</param>
        /// <param name="memRead">Callback reading guest physical memory.</param>
        /// <param name="memWrite">Callback writing guest physical memory.</param>
        /// <exception cref="ArgumentNullException">Any argument is null.</exception>
        public PcXtHardDiskBios(
            Cpu8086 cpu,
            DiskGeometryProvider geometry,
            DiskReader read,
            DiskWriter write,
            GuestMemoryReader memRead,
            GuestMemoryWriter memWrite)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
            _read = read ?? throw new ArgumentNullException(nameof(read));
            _write = write ?? throw new ArgumentNullException(nameof(write));
            _memRead = memRead ?? throw new ArgumentNullException(nameof(memRead));
            _memWrite = memWrite ?? throw new ArgumentNullException(nameof(memWrite));
        }

        // ── Public methods ──────────────────────────────────────────────────

        /// <summary>
        /// Service an INT 13h call from the live CPU registers when it targets a
        /// fixed disk (<c>DL >= 0x80</c>). Floppy calls (<c>DL &lt; 0x80</c>) are
        /// NOT handled here — they return <c>false</c> so the trap falls through
        /// to the real GLaBIOS floppy INT 13h handler.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the call was a fixed-disk call and was serviced in C#
        /// (CF + AH + AL written into the live registers); <c>false</c> for a
        /// floppy call that must vector to the BIOS.
        /// </returns>
        public bool TryServiceInt13()
        {
            ref CpuState8086 s = ref _cpu.Registers.State;

            // DL holds the drive number — low byte of DX. < 0x80 is a floppy
            // (handled by the BIOS), >= 0x80 is a fixed disk (handled here).
            byte dl = (byte)(s.DX & 0xFF);
            if (dl < 0x80)
            {
                return false;
            }

            int unit = dl - 0x80;
            byte ah = (byte)(s.AX >> 8);          // function number (AH)

            // Resolve the unit's mounted state + geometry once up front.
            bool mounted = _geometry(unit, out int cyls, out int heads, out int spt, out long totalSectors);

            // A fixed-disk call against a unit with no mounted image → "not
            // ready" per the HDD guide (CF=1, AH=0xAA). We still return true so
            // the BIOS floppy handler never sees a DL>=0x80 call.
            if (!mounted)
            {
                Fail(ref s, StatusNotReady);
                return true;
            }

            switch (ah)
            {
                case 0x00: // Reset Disk System — nothing physical to do for HLE.
                    Succeed(ref s, StatusOk);
                    return true;

                case 0x0D: // Alternate (hard-disk-only) reset — identical to 0x00.
                    Succeed(ref s, StatusOk);
                    return true;

                case 0x01: // Get Status of last operation — return the BDA status byte.
                {
                    byte last = _memRead(BdaHddStatus);
                    // AH = last status, AL = 0; CF = (last != 0).
                    SetAh(ref s, last);
                    SetAl(ref s, 0);
                    s.CF = last != StatusOk;
                    return true;
                }

                case 0x02: // Read Sectors.
                    ServiceRead(ref s, unit, cyls, heads, spt, totalSectors);
                    return true;

                case 0x03: // Write Sectors.
                    ServiceWrite(ref s, unit, cyls, heads, spt, totalSectors);
                    return true;

                case 0x04: // Verify Sectors — no transfer, just validate the CHS range.
                    ServiceVerify(ref s, cyls, heads, spt);
                    return true;

                case 0x08: // Get Drive Parameters.
                    ServiceGetParameters(ref s, cyls, heads, spt);
                    return true;

                case 0x0C: // Seek — no media motion modelled; always succeeds.
                case 0x10: // Test Drive Ready — the image is mounted, so it is ready.
                case 0x11: // Recalibrate — heads "move" to cylinder 0; trivial success.
                    Succeed(ref s, StatusOk);
                    return true;

                case 0x15: // Get Disk Type.
                    ServiceGetType(ref s, totalSectors);
                    return true;

                default:   // Unknown / unimplemented function → invalid command.
                    Fail(ref s, StatusBadCommand);
                    return true;
            }
        }

        // ── Private methods ─────────────────────────────────────────────────

        // AH=02h Read: pull AL sectors from the image into ES:BX, sector by sector.
        private void ServiceRead(ref CpuState8086 s, int unit, int cyls, int heads, int spt, long totalSectors)
        {
            DecodeChs(ref s, out int cyl, out int sector, out int head);
            int count = (byte)(s.AX & 0xFF);     // AL — sector count (0 is treated as 0 here; boot uses 1)

            // Validate the starting CHS against the geometry (sector is 1-based).
            if (!ValidChs(cyl, head, sector, cyls, heads, spt))
            {
                Fail(ref s, StatusSectorNotFound);
                return;
            }

            long startLba = ChsToLba(cyl, head, sector, heads, spt);
            uint dest = SegOff(s.ES, s.BX);      // ES:BX physical destination

            int done = 0;
            for (int i = 0; i < count; i++)
            {
                long lba = startLba + i;
                if (lba >= totalSectors)
                {
                    break; // ran off the end of the disk — report what we managed
                }

                byte[] sectorBytes = _read(unit, lba * SectorSize, SectorSize);
                int n = sectorBytes.Length < SectorSize ? sectorBytes.Length : SectorSize;
                for (int b = 0; b < n; b++)
                {
                    _memWrite(dest + (uint)(i * SectorSize + b), sectorBytes[b]);
                }
                done++;
            }

            SetAl(ref s, (byte)done);
            if (done == count)
            {
                Succeed(ref s, StatusOk);
            }
            else
            {
                // Short read — the boot read always asks for sectors that exist,
                // so this only fires on a genuinely out-of-range multi-sector read.
                Fail(ref s, StatusSectorNotFound);
            }
        }

        // AH=03h Write: push AL sectors from ES:BX into the image.
        private void ServiceWrite(ref CpuState8086 s, int unit, int cyls, int heads, int spt, long totalSectors)
        {
            DecodeChs(ref s, out int cyl, out int sector, out int head);
            int count = (byte)(s.AX & 0xFF);

            if (!ValidChs(cyl, head, sector, cyls, heads, spt))
            {
                Fail(ref s, StatusSectorNotFound);
                return;
            }

            long startLba = ChsToLba(cyl, head, sector, heads, spt);
            uint src = SegOff(s.ES, s.BX);

            byte[] buffer = new byte[SectorSize];
            int done = 0;
            for (int i = 0; i < count; i++)
            {
                long lba = startLba + i;
                if (lba >= totalSectors)
                {
                    break;
                }

                for (int b = 0; b < SectorSize; b++)
                {
                    buffer[b] = _memRead(src + (uint)(i * SectorSize + b));
                }
                _write(unit, lba * SectorSize, buffer);
                done++;
            }

            SetAl(ref s, (byte)done);
            if (done == count)
            {
                Succeed(ref s, StatusOk);
            }
            else
            {
                Fail(ref s, StatusSectorNotFound);
            }
        }

        // AH=04h Verify: validate the CHS range without transferring data.
        private void ServiceVerify(ref CpuState8086 s, int cyls, int heads, int spt)
        {
            DecodeChs(ref s, out int cyl, out int sector, out int head);
            int count = (byte)(s.AX & 0xFF);

            if (!ValidChs(cyl, head, sector, cyls, heads, spt))
            {
                Fail(ref s, StatusSectorNotFound);
                return;
            }

            SetAl(ref s, (byte)count);
            Succeed(ref s, StatusOk);
        }

        // AH=08h Get Parameters — pack max-CHS into CH/CL/DH and drive count into DL.
        private void ServiceGetParameters(ref CpuState8086 s, int cyls, int heads, int spt)
        {
            // The BIOS reports MAX values (counts minus one for cylinder/head).
            int maxCyl = cyls - 1;
            int maxHead = heads - 1;
            int maxSector = spt;                 // sectors are 1-based, so max == spt

            // CH = low 8 bits of max cylinder.
            // CL = (max sector & 0x3F) | ((max cylinder >> 2) & 0xC0).
            byte ch = (byte)(maxCyl & 0xFF);
            byte cl = (byte)((maxSector & 0x3F) | ((maxCyl >> 2) & 0xC0));
            SetCh(ref s, ch);
            SetCl(ref s, cl);

            // DH = max head; DL = number of fixed disks (we report 1).
            SetDh(ref s, (byte)(maxHead & 0xFF));
            SetDl(ref s, 1);

            Succeed(ref s, StatusOk);
        }

        // AH=15h Get Disk Type — AH=03 (fixed disk), CX:DX = total sector count.
        private void ServiceGetType(ref CpuState8086 s, long totalSectors)
        {
            uint sectors = (uint)totalSectors;
            // CX:DX is a 32-bit sector count — CX = high word, DX = low word.
            s.CX = (ushort)(sectors >> 16);
            s.DX = (ushort)(sectors & 0xFFFF);
            SetAh(ref s, 0x03);                  // 0x03 = fixed disk present
            s.CF = false;
            // Note: do not touch the BDA status byte for AH=15h (it is not an
            // I/O operation), per the typical BIOS behaviour.
        }

        // Decode the CHS triplet from CH/CL/DH per the HDD guide §4 AH=02h mapping.
        private static void DecodeChs(ref CpuState8086 s, out int cyl, out int sector, out int head)
        {
            byte ch = (byte)(s.CX >> 8);         // CH
            byte cl = (byte)(s.CX & 0xFF);       // CL
            byte dh = (byte)(s.DX >> 8);         // DH
            // Cylinder = CH | ((CL & 0xC0) << 2); Sector = CL & 0x3F; Head = DH.
            cyl = ch | ((cl & 0xC0) << 2);
            sector = cl & 0x3F;
            head = dh;
        }

        // CHS → LBA per the HDD guide §5: (C*heads + H)*spt + (S-1).
        private static long ChsToLba(int cyl, int head, int sector, int heads, int spt)
        {
            return ((long)cyl * heads + head) * spt + (sector - 1);
        }

        // True when the CHS triplet lies within the geometry (sector is 1-based).
        private static bool ValidChs(int cyl, int head, int sector, int cyls, int heads, int spt)
        {
            if (sector < 1 || sector > spt) return false;
            if (head < 0 || head >= heads) return false;
            if (cyl < 0 || cyl >= cyls) return false;
            return true;
        }

        // Compose a 20-bit physical address from a real-mode segment:offset pair.
        private static uint SegOff(ushort segment, ushort offset)
        {
            return (uint)(((segment << 4) + offset) & 0xFFFFF);
        }

        // Success: CF clear, AH = status, and mirror the status to BDA 40:74h.
        private void Succeed(ref CpuState8086 s, byte status)
        {
            SetAh(ref s, status);
            s.CF = false;
            _memWrite(BdaHddStatus, status);
        }

        // Failure: CF set, AH = status, and mirror the status to BDA 40:74h.
        private void Fail(ref CpuState8086 s, byte status)
        {
            SetAh(ref s, status);
            s.CF = true;
            _memWrite(BdaHddStatus, status);
        }

        // ── 8-bit register helpers (the state struct exposes only 16-bit words) ──

        // Set AH (high byte of AX) while preserving AL.
        private static void SetAh(ref CpuState8086 s, byte value)
        {
            s.AX = (ushort)((s.AX & 0x00FF) | (value << 8));
        }

        // Set AL (low byte of AX) while preserving AH.
        private static void SetAl(ref CpuState8086 s, byte value)
        {
            s.AX = (ushort)((s.AX & 0xFF00) | value);
        }

        // Set CH (high byte of CX) while preserving CL.
        private static void SetCh(ref CpuState8086 s, byte value)
        {
            s.CX = (ushort)((s.CX & 0x00FF) | (value << 8));
        }

        // Set CL (low byte of CX) while preserving CH.
        private static void SetCl(ref CpuState8086 s, byte value)
        {
            s.CX = (ushort)((s.CX & 0xFF00) | value);
        }

        // Set DH (high byte of DX) while preserving DL.
        private static void SetDh(ref CpuState8086 s, byte value)
        {
            s.DX = (ushort)((s.DX & 0x00FF) | (value << 8));
        }

        // Set DL (low byte of DX) while preserving DH.
        private static void SetDl(ref CpuState8086 s, byte value)
        {
            s.DX = (ushort)((s.DX & 0xFF00) | value);
        }
    }
}
