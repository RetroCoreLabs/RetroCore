//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Ncr.SCSI.NCR5380
{
    /// <summary>
    /// A SCSI target plug-in for the NCR 5380 controller. The chip dispatches
    /// a small set of common 6-byte command-descriptor blocks (CDBs) to the
    /// attached target instance once a CDB has been fully received.
    /// </summary>
    /// <remarks>
    /// This is intentionally a thin abstraction. The legacy RetroCore SCSI bus
    /// uses a much richer SCSIDevice/SCSIBus pair where the target itself drives
    /// the bus protocol. The new NuGet chip package keeps all phase/REQ-ACK logic
    /// inside the chip and delegates only the higher-level data exchange (block
    /// I/O, INQUIRY, sense) to <see cref="INcr5380Target"/>.
    /// </remarks>
    public interface INcr5380Target
    {
        /// <summary>SCSI ID assigned to this target (0-7).</summary>
        int TargetId { get; }

        /// <summary>True when media is present and the target is ready (TEST UNIT READY = good).</summary>
        bool IsReady { get; }

        /// <summary>
        /// Read one logical block (typically 512 bytes) from the target media.
        /// </summary>
        /// <param name="lba">Logical block address.</param>
        /// <param name="buffer">Destination buffer; the target writes up to <c>buffer.Length</c> bytes.</param>
        /// <returns>true on success, false on error (out-of-range, no media).</returns>
        bool ReadBlock(uint lba, Span<byte> buffer);

        /// <summary>
        /// Write one logical block to the target media.
        /// </summary>
        /// <param name="lba">Logical block address.</param>
        /// <param name="data">Source bytes (the target reads up to <c>data.Length</c>).</param>
        /// <returns>true on success, false on error (read-only, no media).</returns>
        bool WriteBlock(uint lba, ReadOnlySpan<byte> data);

        /// <summary>
        /// Return one byte of the standard 36-byte INQUIRY response data
        /// (peripheral type, vendor, product, revision).
        /// </summary>
        /// <param name="offset">Byte offset within the INQUIRY response.</param>
        /// <returns>The byte value, or 0 when out-of-range.</returns>
        byte InquiryByte(int offset);
    }
}
