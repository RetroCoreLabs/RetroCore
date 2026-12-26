//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.IEC.Lle
{
    /// <summary>
    /// One physical track of a 1541/1571 GCR disk: the raw serial bitstream the read head sees
    /// as the disk rotates, plus the head model (a rotating bit pointer, SYNC detection, and the
    /// "byte ready" cadence) the VIA2 disk controller polls.
    /// </summary>
    /// <remarks>
    /// <para><b>Layout per sector</b> (verified against VICE <c>gcr.c:gcr_convert_sector_to_GCR()</c>):</para>
    /// <list type="number">
    ///   <item><description>SYNC: 5 bytes of <c>$FF</c> (≥ 10 consecutive 1-bits).</description></item>
    ///   <item><description>Header block: 10 GCR bytes = GCR(<c>$08, hdr-checksum, sector, track</c>) + GCR(<c>id2, id1, $0F, $0F</c>).</description></item>
    ///   <item><description>Header gap: a few <c>$55</c> bytes.</description></item>
    ///   <item><description>SYNC: 5 bytes of <c>$FF</c>.</description></item>
    ///   <item><description>Data block: 325 GCR bytes = GCR of (<c>$07</c> + 256 data + data-checksum + 2×<c>$00</c>) = 65 four-byte groups.</description></item>
    ///   <item><description>Inter-sector gap: <c>$55</c> bytes; the residue of the gap rounds the track out to a fixed size.</description></item>
    /// </list>
    ///
    /// <para><b>Read-head model.</b> The track is a circular array of GCR bytes. The head holds a
    /// <i>bit</i> offset that advances as the disk turns. The controller's PLA shift register
    /// recovers one byte every eight clocked bits UNLESS it is inside a SYNC run (ten or more
    /// consecutive 1-bits), during which the bit counter is held reset and no byte is produced —
    /// exactly the VICE <c>rotation_1541_simple()</c> behaviour
    /// (<c>last_read_data == 0x3ff ⇒ sync</c>). <see cref="AdvanceBits"/> walks the stream a bit
    /// at a time; whenever a full non-sync byte completes it is latched into
    /// <see cref="LastByte"/> and <see cref="ByteReady"/> is raised — the model of the BYTE READY
    /// signal that pulses the 6502 SO pin.</para>
    ///
    /// <para>This is the deterministic "simple" rotation model (constant cell rate, no flux-level
    /// jitter), which is all a stock-ROM sector read needs; the flux-accurate path VICE uses for
    /// copy-protection is out of scope here.</para>
    /// </remarks>
    public sealed class GcrTrack
    {
        /// <summary>SYNC mark length in bytes (5 × <c>$FF</c> = 40 one-bits, well over the 10-bit detector threshold).</summary>
        public const int SyncBytes = 5;

        /// <summary>Header gap length in bytes (between the header block and the data SYNC).</summary>
        public const int HeaderGap = 8;

        /// <summary>Inter-sector tail gap in bytes (between a data block and the next sector's SYNC).</summary>
        public const int TailGap = 8;

        /// <summary>Gap fill byte. <c>$55</c> = <c>01010101</c>, which can never form a SYNC run.</summary>
        private const byte GapByte = 0x55;

        // The raw GCR bitstream of the whole track, one byte per array entry, MSB-first on the wire.
        private readonly byte[] _data;

        // The valid bit length of the track (== _data.Length * 8 here; kept explicit for clarity
        // and to mirror VICE's GCR_current_track_size * 8 head-wrap test).
        private readonly int _bitLength;

        // ── Read-head state ──
        private int _headBit;              // current bit offset into the stream (0.._bitLength-1)
        private int _bitCounter;           // bits accumulated toward the next byte (0..7); reset inside SYNC
        private int _shift;                // last 10 bits clocked through the head (sync detector window)
        private byte _lastByte;            // most recent fully-assembled non-sync byte (VIA2 Port A value)
        private bool _byteReady;           // pulses true on the clock that completes a byte
        private bool _syncFound;           // true while the head is inside a SYNC run

        /// <summary>Construct a track from a fully-built raw GCR byte array.</summary>
        /// <param name="rawGcr">The track's GCR bytes (the head wraps around this circularly).</param>
        /// <exception cref="ArgumentNullException"><paramref name="rawGcr"/> is null.</exception>
        /// <exception cref="ArgumentException"><paramref name="rawGcr"/> is empty.</exception>
        public GcrTrack(byte[] rawGcr)
        {
            _data = rawGcr ?? throw new ArgumentNullException(nameof(rawGcr));
            if (_data.Length == 0)
            {
                throw new ArgumentException("a GCR track must have at least one byte", nameof(rawGcr));
            }
            _bitLength = _data.Length * 8;
        }

        /// <summary>The raw GCR bytes of the whole track (read-only view; the head wraps around this).</summary>
        public ReadOnlySpan<byte> RawData => _data;

        /// <summary>Length of the track in GCR bytes.</summary>
        public int ByteLength => _data.Length;

        /// <summary>The most recently assembled GCR byte — the value VIA2 Port A returns to the drive CPU.</summary>
        public byte LastByte => _lastByte;

        /// <summary>
        /// True on the single <see cref="AdvanceBits"/> step that completed a byte (the BYTE READY
        /// edge). Cleared by reading it through <see cref="TakeByteReadyEdge"/> or by the next
        /// non-completing bit; mirrors the pulse the controller routes to the 6502 SO pin.
        /// </summary>
        public bool ByteReady => _byteReady;

        /// <summary>
        /// True while the head sits inside a SYNC run (ten or more consecutive 1-bits). VIA2 PB7
        /// reports the INVERSE of this (PB7 = 0 means "sync found"); the wiring layer inverts it.
        /// </summary>
        public bool SyncFound => _syncFound;

        /// <summary>The current head position as a bit offset into the track.</summary>
        public int HeadBitPosition => _headBit;

        /// <summary>Reset the head to the start of the track (bit 0) and clear the recovery state.</summary>
        public void ResetHead()
        {
            _headBit = 0;
            _bitCounter = 0;
            _shift = 0;
            _lastByte = 0;
            _byteReady = false;
            _syncFound = false;
        }

        /// <summary>
        /// Atomically read-and-clear the BYTE READY edge. Returns <c>true</c> exactly once per
        /// completed byte, then resets the latch — the way the disk-controller wiring consumes the
        /// edge to pulse the CPU SO pin without double-counting.
        /// </summary>
        /// <returns><c>true</c> if a byte completed since the last call.</returns>
        public bool TakeByteReadyEdge()
        {
            bool edge = _byteReady;
            _byteReady = false;
            return edge;
        }

        /// <summary>
        /// Advance the read head by <paramref name="bits"/> serial bits, updating the SYNC detector
        /// and assembling bytes. Stops early semantics are unnecessary — it always consumes the
        /// whole count. After the call, <see cref="ByteReady"/> reflects whether the LAST bit of
        /// the run completed a byte; callers that step bit-by-bit (the faithful path) see one edge
        /// per byte, while callers that jump several bits at once still latch the final byte.
        /// </summary>
        /// <param name="bits">Number of bits to clock through the head (≥ 0).</param>
        public void AdvanceBits(int bits)
        {
            for (int i = 0; i < bits; i++)
            {
                ClockOneBit();
            }
        }

        /// <summary>
        /// Advance the head until the next complete (non-sync) byte is assembled and return it,
        /// also reporting how many bits were consumed. Used by the deterministic decode path that
        /// walks a track without a running CPU. Caps the search at one full revolution so an
        /// all-sync or empty track cannot loop forever.
        /// </summary>
        /// <param name="bitsConsumed">Receives the number of bits clocked to reach the byte.</param>
        /// <returns>The assembled GCR byte; <c>0</c> if no byte was found within one revolution.</returns>
        public byte ReadNextByte(out int bitsConsumed)
        {
            bitsConsumed = 0;
            int guard = _bitLength + 8;
            while (guard-- > 0)
            {
                ClockOneBit();
                bitsConsumed++;
                if (_byteReady)
                {
                    _byteReady = false;
                    return _lastByte;
                }
            }
            return 0;
        }

        /// <summary>
        /// Spin the head forward to the first bit AFTER the next SYNC run (i.e. position the head on
        /// the first GCR byte that follows a sync mark). Returns the bit position, or -1 if no sync
        /// is found within one revolution. This is how the drive ROM aligns to a header/data block.
        /// </summary>
        /// <returns>The head bit position just past the SYNC, or -1 if none found in one revolution.</returns>
        public int SeekPastNextSync()
        {
            int guard = _bitLength + 16;
            bool wasInSync = false;
            while (guard-- > 0)
            {
                ClockOneBit();
                if (_syncFound)
                {
                    wasInSync = true;
                }
                else if (wasInSync)
                {
                    // Just left a sync run. ClockOneBit has already shifted this first non-sync bit
                    // into the working byte and counted it (bit_counter == 1) — exactly as the
                    // hardware does, so the byte assembly is already correctly aligned. We must NOT
                    // reset the counter here (that would discard this first bit and frame-shift the
                    // whole block by one bit). Just report where the head is.
                    return _headBit;
                }
            }
            return -1;
        }

        // Clock a single bit through the read head: shift it into the 10-bit detector window,
        // update SYNC state, and assemble a byte every 8 non-sync bits. This is the exact
        // VICE rotation_1541_simple() recovery rule (sync = last 10 bits all 1 ⇒ 0x3ff).
        private void ClockOneBit()
        {
            // Read the current bit (MSB-first within each GCR byte).
            int byteIndex = _headBit >> 3;
            int bitInByte = 7 - (_headBit & 7);
            int bit = (_data[byteIndex] >> bitInByte) & 1;

            // Maintain a 10-bit sliding window for SYNC detection.
            _shift = ((_shift << 1) | bit) & 0x3FF;
            _syncFound = _shift == 0x3FF;   // ten consecutive 1-bits

            _byteReady = false;
            if (_syncFound)
            {
                // Inside SYNC: the controller holds the bit counter reset, emits no byte.
                _bitCounter = 0;
            }
            else
            {
                // Shift the recovered bit into the working byte (MSB-first).
                _lastByte = (byte)((_lastByte << 1) | bit);
                if (++_bitCounter == 8)
                {
                    _bitCounter = 0;
                    _byteReady = true;   // BYTE READY edge → SO pin
                }
            }

            // Advance the head, wrapping at the end of the track (the disk is a loop).
            _headBit++;
            if (_headBit >= _bitLength)
            {
                _headBit = 0;
            }
        }
    }
}
