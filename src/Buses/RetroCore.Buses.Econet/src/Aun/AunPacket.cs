//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Buses.Econet.Aun
{
    /// <summary>
    /// AUN packet type (the first header byte). Values are the standard Acorn AUN numbering.
    /// </summary>
    /// <remarks>
    /// Values 1 to 6: "Econet over IP" (J.G. Harston, mdfs.net), the table of the UDP data, "Transaction Type".
    /// Acorn's own chapter on AUN (RISC OS Programmer's Reference Manual, volume 5a, chapter 122) tells
    /// what the messages do, but gives no numbers. Value 7 is not an Acorn value, see <see cref="ImmediateNak"/>.
    /// </remarks>
    public enum AunPacketType : byte
    {
        /// <summary>Broadcast — delivered to every station, no acknowledgement expected (ECONET_AUN_BCAST).</summary>
        Broadcast = 0x01,

        /// <summary>Unicast data — a normal request; the peer acknowledges with <see cref="Ack"/> (ECONET_AUN_DATA).</summary>
        Unicast = 0x02,

        /// <summary>Acknowledgement — echoes the sequence number of the data it confirms (ECONET_AUN_ACK).</summary>
        Ack = 0x03,

        /// <summary>Negative acknowledgement — the data was not accepted (ECONET_AUN_NAK).</summary>
        Nak = 0x04,

        /// <summary>Immediate operation (peek / poke / halt / machine-type etc.) (ECONET_AUN_IMM).</summary>
        Immediate = 0x05,

        /// <summary>Immediate reply — the response to an <see cref="Immediate"/> (ECONET_AUN_IMMREP).</summary>
        ImmediateReply = 0x06,

        /// <summary>Immediate NAK: the immediate target was not listening. Not in the Acorn numbering; an addition of today's Econet bridges on the Raspberry Pi. No document found for it.</summary>
        ImmediateNak = 0x07,
    }

    /// <summary>
    /// AUN (Acorn Universal Networking) wire format — Econet carried over UDP. The 8-byte
    /// header is <c>type, port, control, pad, seq(4 little-endian)</c>, followed by the
    /// Econet data payload. The Econet 4-byte address header is NOT on the wire: the
    /// destination is the datagram's IP target and the source is recovered from the
    /// sender's address via the station map.
    /// </summary>
    /// <remarks>
    /// Layout: "Econet over IP" (J.G. Harston, mdfs.net). No document found for the byte order of the
    /// sequence number: that text says only that it is a 32-bit number that goes up by 4.
    /// </remarks>
    public static class AunPacket
    {
        /// <summary>Size of the fixed AUN header in bytes.</summary>
        public const int HeaderSize = 8;

        /// <summary>
        /// Encode an AUN datagram into <paramref name="destination"/>.
        /// </summary>
        /// <param name="destination">Buffer to write into; must be at least <c>HeaderSize + payload.Length</c>.</param>
        /// <param name="type">The AUN packet type.</param>
        /// <param name="port">The Econet port byte.</param>
        /// <param name="control">The Econet control byte.</param>
        /// <param name="sequence">The transaction sequence number (little-endian on the wire).</param>
        /// <param name="payload">The Econet data payload (no address header).</param>
        /// <returns>The number of bytes written.</returns>
        public static int Encode(Span<byte> destination, AunPacketType type, byte port, byte control, uint sequence, ReadOnlySpan<byte> payload)
        {
            int total = HeaderSize + payload.Length;
            if (destination.Length < total)
                throw new ArgumentException("destination buffer too small for the AUN datagram", nameof(destination));

            destination[0] = (byte)type;
            destination[1] = port;
            // Econet carries the control byte with bit 7 set; AUN strips it on the UDP wire
            // ("Econet over IP", mdfs.net: "from Econet packet header with bit 7 cleared",
            // and it is set again in the receive block). Decode restores it.
            destination[2] = (byte)(control & 0x7F);
            destination[3] = 0;                       // pad / retry
            destination[4] = (byte)sequence;
            destination[5] = (byte)(sequence >> 8);
            destination[6] = (byte)(sequence >> 16);
            destination[7] = (byte)(sequence >> 24);
            payload.CopyTo(destination.Slice(HeaderSize));
            return total;
        }

        /// <summary>
        /// Decode an AUN datagram's header fields. The payload is the remainder after the header.
        /// </summary>
        /// <param name="datagram">The received datagram bytes.</param>
        /// <param name="type">Decoded packet type.</param>
        /// <param name="port">Decoded Econet port byte.</param>
        /// <param name="control">Decoded Econet control byte.</param>
        /// <param name="sequence">Decoded sequence number.</param>
        /// <param name="payloadOffset">Offset of the payload within <paramref name="datagram"/> (always <see cref="HeaderSize"/> on success).</param>
        /// <returns><c>true</c> if the datagram is at least a full header; otherwise <c>false</c>.</returns>
        public static bool TryDecode(ReadOnlySpan<byte> datagram, out AunPacketType type, out byte port, out byte control, out uint sequence, out int payloadOffset)
        {
            if (datagram.Length < HeaderSize)
            {
                type = default; port = 0; control = 0; sequence = 0; payloadOffset = 0;
                return false;
            }

            type = (AunPacketType)datagram[0];
            port = datagram[1];
            // Restore the Econet control-byte high bit that AUN strips on the wire (see Encode).
            control = (byte)(datagram[2] | 0x80);
            sequence = (uint)(datagram[4] | (datagram[5] << 8) | (datagram[6] << 16) | (datagram[7] << 24));
            payloadOffset = HeaderSize;
            return true;
        }
    }
}
