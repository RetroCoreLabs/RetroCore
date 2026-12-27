//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Machines.ND100.Tests.NDBusDevices
{
    /// <summary>
    /// The HDLC line format on the TCP line, written for the tests from the written rule and NOT
    /// from the card's own code (Emulated.HW HDLCFrame), so a test that uses it checks the card's
    /// bytes against the rule instead of against itself.
    /// </summary>
    /// <remarks>
    /// The rule (DOCS/ND_HDLC_COM5025_REMOVAL_PLAN_2026-12-20.md section 7.1, read there from
    /// nd100x hdlc_frame.c; the same format nd100x and LOKI use and RetroCore already talks to):
    /// <list type="bullet">
    /// <item><description>one frame is: flag 0x7E, the frame bytes, the CRC-16-CCITT, flag 0x7E;</description></item>
    /// <item><description>the CRC starts at 0xFFFF, runs LSB-first (polynomial 0x8408), is
    /// complemented at the end and is sent LOW BYTE FIRST;</description></item>
    /// <item><description>every 0x7E or 0x7D among the frame bytes AND the two CRC bytes goes out as
    /// 0x7D followed by the byte XOR 0x20.</description></item>
    /// </list>
    /// The decoder takes back-to-back flags as one, and checks the CRC by running it over the
    /// frame bytes and the received CRC: a good frame leaves the residue 0xF0B8.
    /// </remarks>
    internal sealed class HdlcLineCodec
    {
        /// <summary>The flag byte that opens and closes every frame.</summary>
        public const byte Flag = 0x7E;

        /// <summary>The escape byte: the next byte is a data byte XOR 0x20.</summary>
        public const byte Escape = 0x7D;

        /// <summary>CRC-16-CCITT residue of a good frame run over its own CRC bytes.</summary>
        public const ushort GoodResidue = 0xF0B8;

        private readonly List<byte> current = new List<byte>(2048);
        private bool inFrame;
        private bool escaped;

        /// <summary>Frames decoded with a good CRC, payload only (the two CRC bytes taken off).</summary>
        public Queue<byte[]> Frames { get; } = new Queue<byte[]>();

        /// <summary>Frames that closed with a bad CRC.</summary>
        public int BadCrcFrames { get; private set; }

        /// <summary>
        /// One CRC-16-CCITT step, bit by bit (no table, so it cannot share a table error with the card).
        /// </summary>
        public static ushort CrcStep(ushort crc, byte b)
        {
            crc ^= b;
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0x8408) : (ushort)(crc >> 1);
            }
            return crc;
        }

        /// <summary>
        /// The line bytes for one frame: flag, stuffed payload, stuffed CRC (low byte first), flag.
        /// </summary>
        public static byte[] Encode(ReadOnlySpan<byte> payload)
        {
            ushort crc = 0xFFFF;
            for (int i = 0; i < payload.Length; i++)
            {
                crc = CrcStep(crc, payload[i]);
            }
            crc = (ushort)~crc;

            var line = new List<byte>(2 * (payload.Length + 2) + 2);
            line.Add(Flag);
            for (int i = 0; i < payload.Length; i++)
            {
                AddStuffed(line, payload[i]);
            }
            AddStuffed(line, (byte)(crc & 0xFF));
            AddStuffed(line, (byte)(crc >> 8));
            line.Add(Flag);
            return line.ToArray();
        }

        /// <summary>
        /// Feed bytes from the line. Complete frames land in <see cref="Frames"/>.
        /// </summary>
        public void Feed(ReadOnlySpan<byte> bytes)
        {
            for (int i = 0; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b == Flag)
                {
                    // A flag closes the frame that is open (if it has anything in it) and opens the
                    // next one. Two flags in a row are one flag.
                    if (inFrame && current.Count > 0)
                    {
                        CloseFrame();
                    }
                    inFrame = true;
                    escaped = false;
                    current.Clear();
                    continue;
                }

                if (!inFrame)
                {
                    continue;
                }

                if (escaped)
                {
                    current.Add((byte)(b ^ 0x20));
                    escaped = false;
                }
                else if (b == Escape)
                {
                    escaped = true;
                }
                else
                {
                    current.Add(b);
                }
            }
        }

        private static void AddStuffed(List<byte> line, byte b)
        {
            if (b == Flag || b == Escape)
            {
                line.Add(Escape);
                line.Add((byte)(b ^ 0x20));
            }
            else
            {
                line.Add(b);
            }
        }

        private void CloseFrame()
        {
            ushort crc = 0xFFFF;
            for (int i = 0; i < current.Count; i++)
            {
                crc = CrcStep(crc, current[i]);
            }

            if (current.Count < 2 || crc != GoodResidue)
            {
                BadCrcFrames++;
                return;
            }

            byte[] payload = new byte[current.Count - 2];
            current.CopyTo(0, payload, 0, payload.Length);
            Frames.Enqueue(payload);
        }
    }
}
