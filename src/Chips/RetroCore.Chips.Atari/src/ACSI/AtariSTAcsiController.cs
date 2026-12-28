//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Storage;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Atari.ACSI
{
    /// <summary>
    /// Atari ST ACSI (Atari Computer System Interface) hard-disk target.
    /// </summary>
    /// <remarks>
    /// <para>
    /// ACSI is Atari's simplified, SCSI-derived 8-bit hard-disk interface. The
    /// host (CPU) drives it through the custom DMA chip at <c>$FF8604</c>: it
    /// shifts a 6- or 10-byte SCSI command descriptor block (CDB) out one byte at
    /// a time, the target executes the command, sectors move through the DMA, and
    /// the target returns a one-byte status. This class is the TARGET side — it
    /// decodes the CDB and services it against a block-device image through the
    /// machine's storage callbacks (<see cref="IStorageCallbackReceiver"/>), the
    /// same backing store the floppy / SCSI controllers use.
    /// </para>
    /// <para>
    /// The DMA bus protocol (CDB shift-out, IRQ-per-byte on MFP GPIP5, the data
    /// phase) lives in <c>AtariSTDMA</c>; this class is purely the command
    /// executor: feed it a complete CDB via <see cref="Execute"/>, read back the
    /// status byte, and copy <see cref="ResponseData"/> (for device-to-host
    /// commands) into RAM through the DMA.
    /// </para>
    /// <para>
    /// Implemented command set (the minimum EmuTOS issues to detect and boot from
    /// an ACSI disk — see EmuTOS <c>bios/acsi.c</c>):
    ///  - <c>TEST UNIT READY (0x00)</c> — ready / not-ready probe.
    ///  - <c>REQUEST SENSE (0x03)</c> — sense data after a check condition.
    ///  - <c>READ(6) (0x08)</c> — read 1..256 sectors (the boot path).
    ///  - <c>INQUIRY (0x12)</c> — device-type / vendor string.
    ///  - <c>READ CAPACITY (0x25)</c> — last LBA + block size (10-byte CDB).
    ///  - <c>WRITE(6) (0x0A)</c> — write 1..256 sectors.
    /// </para>
    /// </remarks>
    [Chip(8_000_000,
        Name = "Atari ST ACSI",
        Description = "ACSI hard-disk target — SCSI-derived command set over the $FF8604 DMA",
        Manufacturer = "Atari",
        PartNumber = "ACSI-HDC",
        Year = 1985)]
    public sealed class AtariSTAcsiController : ChipBase, IStorageCallbackReceiver
    {
        /// <summary>Bytes per ACSI/SCSI sector.</summary>
        public const int SectorSize = 512;

        /// <summary>SCSI status byte: command completed without error.</summary>
        public const byte StatusGood = 0x00;

        /// <summary>SCSI status byte: check condition (error — host should REQUEST SENSE).</summary>
        public const byte StatusCheckCondition = 0x02;

        // Block-device wiring (set by the machine's AddController). Single unit (0).
        private BlockReadDelegate? _readBlock;
        private BlockWriteDelegate? _writeBlock;
        private IsMountedDelegate? _isMounted;
        private DeviceInfoDelegate? _deviceInfo;

        // Response buffer for device-to-host commands (READ / INQUIRY / SENSE /
        // CAPACITY). Sized for the largest READ(6) burst (256 sectors).
        private readonly byte[] _response = new byte[256 * SectorSize];
        private int _responseLen;

        // Sense data latched after the last command, returned by REQUEST SENSE.
        private byte _senseKey;       // SCSI sense key (0 = no sense)
        private byte _senseAsc;       // additional sense code

        /// <summary>Controller id assigned by the machine via <c>AddController</c> (e.g. <c>"acsi0"</c>).</summary>
        public string ControllerId { get; private set; } = string.Empty;

        /// <summary>
        /// Number of CDBs executed since power-on — a diagnostic signal that the
        /// host has actually talked to the ACSI bus (e.g. probed / booted a disk).
        /// </summary>
        public long ExecutedCommandCount { get; private set; }

        /// <summary>
        /// Construct the ACSI target controller.
        /// </summary>
        /// <param name="name">Diagnostic name shown in logs / the chip browser.</param>
        public AtariSTAcsiController(string name = "AtariST-ACSI")
        {
            Name = name;
        }

        /// <inheritdoc/>
        public int StorageSlotCount => 1;

        /// <summary>
        /// Device-to-host payload produced by the last <see cref="Execute"/> call
        /// (READ / INQUIRY / REQUEST SENSE / READ CAPACITY). The DMA copies this
        /// into RAM during the data phase. Empty span for non-data commands.
        /// </summary>
        public ReadOnlySpan<byte> ResponseData => _response.AsSpan(0, _responseLen);

        /// <inheritdoc/>
        public void WireStorageCallbacks(
            string controllerId,
            BlockReadDelegate readBlock,
            BlockWriteDelegate writeBlock,
            IsMountedDelegate isMounted,
            DeviceInfoDelegate deviceInfo)
        {
            ControllerId = controllerId;
            _readBlock = readBlock;
            _writeBlock = writeBlock;
            _isMounted = isMounted;
            _deviceInfo = deviceInfo;
        }

        /// <summary>
        /// True when the ACSI target <paramref name="dev"/> is present and ready —
        /// i.e. a disk image is mounted. Only device 0 is populated; the DMA uses
        /// this to decide whether to acknowledge (assert IRQ) or let the host's
        /// command time out (absent device), which is exactly how the OS probes
        /// the ACSI bus for attached drives.
        /// </summary>
        /// <param name="dev">ACSI target device number (0-7, from the CDB top 3 bits).</param>
        /// <returns>True if the target has a mounted image.</returns>
        public bool IsPresent(int dev)
        {
            if (dev != 0) return false;
            return _isMounted != null && _isMounted(ControllerId, 0);
        }

        /// <summary>
        /// Execute a complete SCSI command descriptor block and return the SCSI
        /// status byte. Device-to-host data is left in <see cref="ResponseData"/>.
        /// </summary>
        /// <param name="cdb">The command bytes (already stripped of any ICD <c>0x1f</c> prefix by the caller, with the device number removed from the opcode byte).</param>
        /// <param name="cdbLen">Number of valid bytes in <paramref name="cdb"/>.</param>
        /// <returns><see cref="StatusGood"/> on success, <see cref="StatusCheckCondition"/> on error.</returns>
        public byte Execute(ReadOnlySpan<byte> cdb, int cdbLen)
        {
            _responseLen = 0;
            ExecutedCommandCount++;
            if (cdbLen < 1)
                return Fail(0x05, 0x24); // illegal request / invalid field

            // Decode the opcode. The device number lives in the TOP 3 bits of the
            // FIRST byte only. For commands with opcode > 0x1e EmuTOS uses the ICD
            // trick: the first byte is 0x1f|(dev<<5) and the REAL (full, unmasked)
            // opcode follows in the next byte. For ordinary 6-byte commands the
            // opcode is the low 5 bits of the first byte.
            byte opcode;
            ReadOnlySpan<byte> realCdb;
            if ((cdb[0] & 0x1F) == 0x1F)
            {
                if (cdbLen < 2)
                    return Fail(0x05, 0x24);
                opcode = cdb[1];        // full real opcode (e.g. 0x25 READ CAPACITY)
                realCdb = cdb.Slice(1);
            }
            else
            {
                opcode = (byte)(cdb[0] & 0x1F);
                realCdb = cdb;
            }

            switch (opcode)
            {
                case 0x00: // TEST UNIT READY
                    return IsPresent(0) ? ClearSenseAndSucceed() : Fail(0x02, 0x3A);

                case 0x03: // REQUEST SENSE
                    return RequestSense();

                case 0x08: // READ(6)
                    return Read6(realCdb);

                case 0x0A: // WRITE(6)
                    return Write6(realCdb);

                case 0x12: // INQUIRY
                    return Inquiry(realCdb);

                case 0x25: // READ CAPACITY (10-byte CDB, arrives via the ICD prefix)
                    return ReadCapacity();

                default:
                    // Unsupported command — report check condition; the OS will
                    // REQUEST SENSE and move on (this is normal during probing).
                    return Fail(0x05, 0x20); // illegal request / invalid command op
            }
        }

        /// <summary>
        /// Load host-to-device data (a WRITE command's sector payload) into the
        /// staging buffer before <see cref="Execute"/> runs the write. The DMA
        /// calls this after pulling the bytes out of RAM.
        /// </summary>
        /// <param name="data">The sectors the host is writing.</param>
        public void LoadHostWriteData(ReadOnlySpan<byte> data)
        {
            int len = Math.Min(data.Length, _response.Length);
            data.Slice(0, len).CopyTo(_response.AsSpan(0, len));
            _responseLen = len;
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _responseLen = 0;
            _senseKey = 0;
            _senseAsc = 0;
        }

        // ── SCSI command implementations ─────────────────────────────────────

        /// <summary>READ(6): transfer 1..256 sectors from the image into the response buffer.</summary>
        /// <param name="cdb">The 6-byte READ(6) CDB.</param>
        /// <returns>Status byte.</returns>
        private byte Read6(ReadOnlySpan<byte> cdb)
        {
            if (_readBlock == null || !IsPresent(0))
                return Fail(0x02, 0x3A); // not ready / medium not present

            // LBA = 21-bit address (cdb[1] low 5 bits : cdb[2] : cdb[3]); a count
            // byte of 0 means 256 sectors (SCSI READ(6) convention).
            long lba = ((cdb[1] & 0x1F) << 16) | (cdb[2] << 8) | cdb[3];
            int count = cdb[4] == 0 ? 256 : cdb[4];
            int bytes = count * SectorSize;

            byte[] data = _readBlock(ControllerId, 0, lba * SectorSize, bytes);
            if (data == null || data.Length == 0)
                return Fail(0x03, 0x11); // medium error / unrecovered read error

            int copy = Math.Min(data.Length, _response.Length);
            Array.Copy(data, 0, _response, 0, copy);
            _responseLen = copy;
            return ClearSenseAndSucceed();
        }

        /// <summary>WRITE(6): transfer 1..256 sectors from the response buffer to the image.</summary>
        /// <param name="cdb">The 6-byte WRITE(6) CDB.</param>
        /// <returns>Status byte.</returns>
        private byte Write6(ReadOnlySpan<byte> cdb)
        {
            if (_writeBlock == null || !IsPresent(0))
                return Fail(0x02, 0x3A); // not ready / medium not present
            if (_deviceInfo?.Invoke(ControllerId, 0)?.IsReadOnly == true)
                return Fail(0x07, 0x27); // data protect / write protected

            long lba = ((cdb[1] & 0x1F) << 16) | (cdb[2] << 8) | cdb[3];
            int count = cdb[4] == 0 ? 256 : cdb[4];
            int bytes = count * SectorSize;

            // The DMA fills _response (host-to-device) before calling; write it out.
            byte[] data = new byte[bytes];
            Array.Copy(_response, 0, data, 0, Math.Min(bytes, _response.Length));
            _writeBlock(ControllerId, 0, lba * SectorSize, data);
            _responseLen = 0;
            return ClearSenseAndSucceed();
        }

        /// <summary>INQUIRY: report a fixed direct-access (disk) device identity.</summary>
        /// <param name="cdb">The 6-byte INQUIRY CDB (allocation length in byte 4).</param>
        /// <returns>Status byte.</returns>
        private byte Inquiry(ReadOnlySpan<byte> cdb)
        {
            // Standard 36-byte INQUIRY response. Peripheral device type 0 =
            // direct-access block device (disk). Removable bit clear (fixed disk).
            byte[] inq = new byte[36];
            inq[0] = 0x00;        // peripheral qualifier 0, device type 0 (disk)
            inq[1] = 0x00;        // RMB=0 (not removable)
            inq[2] = 0x02;        // SCSI-2
            inq[3] = 0x02;        // response data format
            inq[4] = 31;          // additional length (36 - 5 + ... = 31)
            // Vendor (bytes 8-15), product (16-31), revision (32-35) — ASCII, space-padded.
            WriteAscii(inq, 8, "HCLABS  ");
            WriteAscii(inq, 16, "RetroCore ACSI  ");
            WriteAscii(inq, 32, "1.0 ");

            int alloc = cdb.Length > 4 && cdb[4] != 0 ? cdb[4] : inq.Length;
            int len = Math.Min(alloc, inq.Length);
            Array.Copy(inq, 0, _response, 0, len);
            _responseLen = len;
            return ClearSenseAndSucceed();
        }

        /// <summary>REQUEST SENSE: return the sense data latched by the previous command.</summary>
        /// <returns>Status byte.</returns>
        private byte RequestSense()
        {
            // Minimal 18-byte fixed-format sense data.
            byte[] sense = new byte[18];
            sense[0] = 0x70;          // current error, fixed format, valid=0
            sense[2] = (byte)(_senseKey & 0x0F);
            sense[7] = 10;            // additional sense length
            sense[12] = _senseAsc;    // ASC
            Array.Copy(sense, 0, _response, 0, sense.Length);
            _responseLen = sense.Length;
            // REQUEST SENSE itself always succeeds; it does not clear sense here
            // (clearing happens on the next successful non-sense command).
            return StatusGood;
        }

        /// <summary>READ CAPACITY: report the last LBA and the 512-byte block size.</summary>
        /// <returns>Status byte.</returns>
        private byte ReadCapacity()
        {
            if (_deviceInfo == null || !IsPresent(0))
                return Fail(0x02, 0x3A);

            DeviceInfo? info = _deviceInfo(ControllerId, 0);
            long sizeBytes = info?.Size ?? 0;
            uint totalSectors = sizeBytes > 0 ? (uint)(sizeBytes / SectorSize) : 0;
            uint lastLba = totalSectors == 0 ? 0 : totalSectors - 1;

            byte[] cap = new byte[8];
            cap[0] = (byte)(lastLba >> 24);
            cap[1] = (byte)(lastLba >> 16);
            cap[2] = (byte)(lastLba >> 8);
            cap[3] = (byte)lastLba;
            cap[4] = (byte)((SectorSize >> 24) & 0xFF);
            cap[5] = (byte)((SectorSize >> 16) & 0xFF);
            cap[6] = (byte)((SectorSize >> 8) & 0xFF);
            cap[7] = (byte)(SectorSize & 0xFF);
            Array.Copy(cap, 0, _response, 0, cap.Length);
            _responseLen = cap.Length;
            return ClearSenseAndSucceed();
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>Latch sense key + ASC and return a check-condition status.</summary>
        /// <param name="key">SCSI sense key.</param>
        /// <param name="asc">Additional sense code.</param>
        /// <returns><see cref="StatusCheckCondition"/>.</returns>
        private byte Fail(byte key, byte asc)
        {
            _senseKey = key;
            _senseAsc = asc;
            _responseLen = 0;
            return StatusCheckCondition;
        }

        /// <summary>Clear the sense data and return a good status.</summary>
        /// <returns><see cref="StatusGood"/>.</returns>
        private byte ClearSenseAndSucceed()
        {
            _senseKey = 0;
            _senseAsc = 0;
            return StatusGood;
        }

        /// <summary>Write a space-padded ASCII string into a buffer at an offset.</summary>
        /// <param name="buffer">Destination buffer.</param>
        /// <param name="offset">Start offset.</param>
        /// <param name="text">ASCII text (written byte-for-byte, no terminator).</param>
        private static void WriteAscii(byte[] buffer, int offset, string text)
        {
            for (int i = 0; i < text.Length && offset + i < buffer.Length; i++)
                buffer[offset + i] = (byte)text[i];
        }
    }
}
