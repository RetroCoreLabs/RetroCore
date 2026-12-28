//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.CpmZ80
{
    /// <summary>
    /// IDE-style disk controller used by the cpuville CP/M reference board.
    /// Exposes eight port registers (data / sector / track / disk / LBA mode
    /// / command / status) that the Z80 monitor + CP/M BIOS drives via
    /// <c>IN</c> / <c>OUT</c> instructions. 78-track × 27-sector × 256-byte
    /// geometry across up to four attached disks.
    ///
    /// <para>CPU-agnostic: backed by <see cref="Stream"/>, so the host app
    /// can mount a file stream (persistent disk image) or an in-memory
    /// stream (volatile / test scenario) as each drive.</para>
    /// </summary>
    public class CpmDiskController : DeviceControllerBase
    {
        /// <summary>Bytes per sector — fixed at 256 on the cpuville board.</summary>
        public const ushort SectorSize = 256;

        /// <summary>Tracks per disk (0-based index 0..77).</summary>
        public const ushort TotalDiskTracks = 78;

        /// <summary>Sectors per track (0-based index 0..26).</summary>
        public const ushort TotalDiskSectors = 27;

        /// <summary>Maximum number of attached disks.</summary>
        public const ushort MaxDisks = 4;

        /// <summary>Sector-sized scratch buffer used for both read and write transfers.</summary>
        public byte[] Data = new byte[SectorSize];

        /// <summary>Pointer into <see cref="Data"/> advanced one byte at a time by <see cref="ReadNextByte"/> / <see cref="WriteNextByte"/>.</summary>
        public ushort DataPointer;

        /// <summary>BSY status bit — drive-busy flag returned in status register bit 7.</summary>
        public bool DriveBusy { get; internal set; }

        /// <summary>DRDY status bit — drive-ready flag returned in status register bit 6.</summary>
        public bool DriveReady { get; internal set; }

        /// <summary>DRQ status bit — data-request flag returned in status register bit 3 while a sector transfer is in progress.</summary>
        public bool DriveDRQ { get; internal set; }

        /// <summary>INTRQ — asserted when a command completes; cleared by reading the status register.</summary>
        public bool IntrQ { get; internal set; }

        /// <summary>Number of sectors queued for the upcoming command.</summary>
        public byte SectorCount { get; internal set; }

        /// <summary>LBA bits 0..7 (low byte of the sector number).</summary>
        public byte Sector { get; internal set; }

        /// <summary>LBA bits 8..15 (track number).</summary>
        public byte Track { get; internal set; }

        /// <summary>LBA bits 16..17 — selects which physical disk is active.</summary>
        public byte DiskNo { get; internal set; }

        /// <summary>Drive / head / mode register — <c>0xE0</c> selects master, LBA mode.</summary>
        public byte LBAMode { get; internal set; }

        /// <summary>Most recently written command byte (<c>0x10</c> restore, <c>0x20</c> read, <c>0x30</c> write).</summary>
        public byte Command { get; internal set; }

        /// <summary>Drives hosted by this controller (units 0..3) — surfaces through <c>AddController</c> / <c>machine.controllers</c>.</summary>
        public override int MaxDevices => MaxDisks;

        /// <summary>Construct with every status bit at the power-on default (ready, not busy) and the scratch buffer primed with an ascending byte sequence for easier debugging.</summary>
        public CpmDiskController()
        {
            DriveBusy = false;
            DriveReady = true;
            for (int i = 0; i < SectorSize; i++) Data[i] = (byte)i;
        }

        /// <summary>Total bytes in a fully-populated disk image (for sanity-checking disk files at attach time).</summary>
        public long CalculateMaxDiscSize() => TotalDiskTracks * TotalDiskSectors * SectorSize;

        internal long CalculateOffset() => (Track * SectorSize * TotalDiskSectors) + (Sector * SectorSize);

        internal bool CopyFromPhysicalDisc()
        {
            if (DiskNo >= MaxDisks) return false;
            // Read the sector through the machine's StorageManager (the backing
            // store), keyed by (ControllerId, DiskNo). Guard on mount state so an
            // unmounted drive leaves the scratch buffer untouched (matches the
            // old null-stream behaviour) rather than throwing.
            if (IsMountedCallback == null || !IsMountedCallback(ControllerId, DiskNo)) return false;
            byte[] sector = ReadBlock(DiskNo, CalculateOffset(), SectorSize);
            System.Array.Copy(sector, 0, Data, 0, SectorSize);
            return true;
        }

        internal bool CopyToPhysicalDisc()
        {
            if (DiskNo >= MaxDisks) return false;
            if (IsMountedCallback == null || !IsMountedCallback(ControllerId, DiskNo)) return false;
            WriteBlock(DiskNo, CalculateOffset(), Data);
            return true;
        }

        /// <summary>Execute the currently-loaded command — called when the CPU writes the command register (port 0x0F).</summary>
        public void Execute()
        {
            switch (Command)
            {
                case 0x10:   // RESTORE — reset R/W head to track 0.
                    Track = 0;
                    Sector = 0;
                    DataPointer = 0;
                    DriveDRQ = false;
                    break;

                case 0x20:   // READ SECTOR
                    CopyFromPhysicalDisc();
                    DataPointer = 0;
                    DriveDRQ = true;
                    break;

                case 0x30:   // WRITE SECTOR
                    DataPointer = 0;
                    DriveDRQ = true;
                    break;

                default:
                    Logger.Log($"[CpmDisk] Unknown command 0x{Command:X2} => Disk:{DiskNo} Track:{Track} Sector:{Sector} SectorCount:{SectorCount} LBAMode:{LBAMode:X2}", Logger.LogLevel.Device);
                    break;
            }
        }

        /// <summary>Advance-by-one-byte write used by the CPU's <c>OUT</c> to port 0x08. Automatically flushes to the backing stream once a full sector has been written.</summary>
        public void WriteNextByte(byte data)
        {
            if (DataPointer < SectorSize)
            {
                Data[DataPointer] = data;
                DataPointer++;
                if (DataPointer >= SectorSize)
                {
                    DriveDRQ = false;
                    CopyToPhysicalDisc();
                }
            }
        }

        /// <summary>Gives the byte the next <see cref="ReadNextByte"/> gives, for the debugger; none is taken.</summary>
        /// <returns>The byte, or 0 at the end of the sector.</returns>
        public byte PeekNextByte() => DataPointer < SectorSize ? Data[DataPointer] : (byte)0x00;

        /// <summary>Advance-by-one-byte read used by the CPU's <c>IN</c> from port 0x08. DRQ drops when the whole sector has been transferred.</summary>
        public byte ReadNextByte()
        {
            byte retval = 0x00;
            if (DataPointer < SectorSize)
            {
                retval = Data[DataPointer];
                DataPointer++;
                if (DataPointer >= SectorSize) DriveDRQ = false;
            }
            return retval;
        }
    }
}
