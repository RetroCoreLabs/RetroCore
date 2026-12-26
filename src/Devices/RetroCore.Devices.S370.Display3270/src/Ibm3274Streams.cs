//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroIO.Protocols.Tn3270;

namespace RetroCore.Devices.S370.Display3270
{
    /// <summary>
    /// What the next command in a channel program must be after one of the 3274 D unit Select
    /// commands (GA23-0061-2 pages 1-71 and 1-72). A wrong one "will not be accepted, and CE, DE,
    /// UC, OC will be sent to the host" (Figure 3-5, page 3-8: "3274 D Units Only: An incorrect
    /// Select command chain sequence was received").
    /// </summary>
    internal enum Ibm3274SelectExpect
    {
        /// <summary>No Select is waiting for its next command.</summary>
        None,

        /// <summary>After Select RB: a Read Buffer.</summary>
        ReadBuffer,

        /// <summary>After Select RMP: a Write of exactly four bytes (WCC, SBA xx), then a Read Modified.</summary>
        PositionWriteThenReadModified,

        /// <summary>After Select RBP: a Write of exactly four bytes (WCC, SBA xx), then a Read Buffer.</summary>
        PositionWriteThenReadBuffer,

        /// <summary>After Select RMP and its Write: a Read Modified.</summary>
        ReadModifiedFromPosition,

        /// <summary>After Select RBP and its Write: a Read Buffer.</summary>
        ReadBufferFromPosition,

        /// <summary>After Select WRT: a Write or a Write Structured Field.</summary>
        WriteOrStructuredField,
    }

    /// <summary>
    /// Helpers shared by the 3274 display station and printer: the Select chain rule, a scan of a
    /// Write Structured Field's fields, and the "from position" reads of Select RMP and RBP.
    /// </summary>
    internal static class Ibm3274Streams
    {
        /// <summary>Read Partition structured field ID (GA23-0059-4 page 5-47).</summary>
        internal const byte ReadPartitionId = 0x01;

        /// <summary>Outbound 3270DS structured field ID (GA23-0059-4 chapter 5).</summary>
        internal const byte Outbound3270DsId = 0x40;

        /// <summary>Read Partition TYPE Query (page 5-47).</summary>
        internal const byte TypeQuery = 0x02;

        /// <summary>Read Partition TYPE Query List (page 5-47).</summary>
        internal const byte TypeQueryList = 0x03;

        /// <summary>
        /// Whether a command is the one a pending Select needs next (pages 1-71, 1-72).
        /// </summary>
        /// <param name="expect">What the Select needs.</param>
        /// <param name="command">The command now selected.</param>
        /// <returns>True when it is accepted.</returns>
        internal static bool Fits(Ibm3274SelectExpect expect, byte command)
        {
            switch (expect)
            {
                case Ibm3274SelectExpect.None:
                    return true;
                case Ibm3274SelectExpect.ReadBuffer:
                case Ibm3274SelectExpect.ReadBufferFromPosition:
                    return command == Ibm3274Command.ReadBuffer;
                case Ibm3274SelectExpect.ReadModifiedFromPosition:
                    return command == Ibm3274Command.ReadModified;
                case Ibm3274SelectExpect.PositionWriteThenReadModified:
                case Ibm3274SelectExpect.PositionWriteThenReadBuffer:
                    return command == Ibm3274Command.Write;
                case Ibm3274SelectExpect.WriteOrStructuredField:
                    return command == Ibm3274Command.Write || command == Ibm3274Command.WriteStructuredField;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Walk the structured fields of a Write Structured Field (each: a 2-byte length counting
        /// itself, 0 meaning "to the end", then the ID; GA23-0059-4 chapter 5) and report the Read
        /// Partition and Outbound 3270DS ones.
        /// </summary>
        /// <param name="fields">The bytes after the command code.</param>
        /// <param name="query">Set when a Read Partition Query or Query List is present.</param>
        /// <param name="readOperation">Set when a Read Partition with a read operation (RB, RM, RMA) is present.</param>
        /// <param name="printWcc">The WCC of the last Outbound 3270DS write-type partition command whose WCC has Start Print, or 0 for none.</param>
        /// <returns>False when a length runs past the end (the stream is left to the screen model to refuse).</returns>
        internal static bool Scan(ReadOnlySpan<byte> fields, out bool query, out bool readOperation, out byte printWcc)
        {
            query = false;
            readOperation = false;
            printWcc = 0;
            int i = 0;
            while (i < fields.Length)
            {
                if (fields.Length - i < 3)
                {
                    return false;
                }

                int length = (fields[i] << 8) | fields[i + 1];
                if (length == 0)
                {
                    length = fields.Length - i;
                }

                if (length < 3 || i + length > fields.Length)
                {
                    return false;
                }

                ReadOnlySpan<byte> field = fields.Slice(i, length);
                byte id = field[2];
                if (id == ReadPartitionId && field.Length >= 5)
                {
                    byte type = field[4];
                    if (type == TypeQuery || type == TypeQueryList)
                    {
                        query = true;
                    }
                    else
                    {
                        readOperation = true;
                    }
                }
                else if (id == Outbound3270DsId && field.Length >= 6)
                {
                    // L L X'40' PID command WCC ... (GA23-0059-4 chapter 5, Outbound 3270DS): the
                    // write-type partition commands carry a WCC.
                    byte command = field[4];
                    bool writeType = command == Command3270.Write || command == Command3270.EraseWrite || command == Command3270.EraseWriteAlternate;
                    if (writeType && (field[5] & Wcc.StartPrinter) != 0)
                    {
                        printWcc = field[5];
                    }
                }

                i += length;
            }

            return true;
        }

        /// <summary>
        /// Whether the Read Partition in a stream is a query a 3274 D unit takes: the last field,
        /// and exactly five bytes, L L X'01' X'FF' X'02' (GA23-0061-2 page 1-35: "must be the only
        /// or last structured field"; "If bytes 3 and 4 do not exist or bytes exist after byte 4,
        /// an Op Chk"; "If byte 3 does not contain X'FF' or byte 4 does not contain X'02', an Op
        /// Chk"). Query List is not in the 3274's list.
        /// </summary>
        /// <param name="fields">The structured fields; must have passed <see cref="Scan"/>.</param>
        /// <returns>True when the query is acceptable.</returns>
        internal static bool QueryIsLastAndExact(ReadOnlySpan<byte> fields)
        {
            int i = 0;
            while (i < fields.Length)
            {
                int length = (fields[i] << 8) | fields[i + 1];
                if (length == 0)
                {
                    length = fields.Length - i;
                }

                if (fields[i + 2] == ReadPartitionId)
                {
                    return i + length == fields.Length && length == 5 && fields[i + 3] == 0xFF && fields[i + 4] == TypeQuery;
                }

                i += length;
            }

            return false;
        }

        /// <summary>
        /// Remove every Read Partition structured field from a structured-field stream (what the
        /// TN3270 client is sent: the device itself answers a query, GA23-0061-2 page 1-65).
        /// </summary>
        /// <param name="fields">The structured fields; must have passed <see cref="Scan"/>.</param>
        /// <returns>The other fields, in their order.</returns>
        internal static byte[] WithoutReadPartition(ReadOnlySpan<byte> fields)
        {
            byte[] result = new byte[fields.Length];
            int n = 0;
            int i = 0;
            while (i < fields.Length)
            {
                int length = (fields[i] << 8) | fields[i + 1];
                if (length == 0)
                {
                    length = fields.Length - i;
                }

                if (fields[i + 2] != ReadPartitionId)
                {
                    fields.Slice(i, length).CopyTo(result.AsSpan(n));
                    n += length;
                }

                i += length;
            }

            Array.Resize(ref result, n);
            return result;
        }

        /// <summary>
        /// A Read Buffer reply that starts at a buffer address instead of 0: "From the current
        /// buffer address if the Read Buffer command is chained" (GA23-0061-2 page 1-44), which is
        /// what Select RBP sets up with its four-byte Write (page 1-72). The read heading (AID and
        /// cursor address) stays; the buffer part is walked position by position: a data byte, an
        /// SF with its attribute, an SFE with its pairs and a GE with its character are one
        /// position each, an SA order none.
        /// </summary>
        /// <param name="reply">The whole Read Buffer reply from address 0.</param>
        /// <param name="position">The address to start at.</param>
        /// <returns>The reply from that address.</returns>
        /// <remarks>
        /// In character reply mode an SA order before the start address is dropped with the rest
        /// of what comes before it; the manuals do not say what a read from position sends there.
        /// </remarks>
        internal static byte[] ReadBufferFrom(ReadOnlySpan<byte> reply, int position)
        {
            if (reply.Length < 3 || position <= 0)
            {
                return reply.ToArray();
            }

            int i = 3;
            int at = 0;
            while (i < reply.Length && at < position)
            {
                i += ItemLength(reply, i, out bool isPosition);
                if (isPosition)
                {
                    at++;
                }
            }

            byte[] result = new byte[3 + Math.Max(0, reply.Length - i)];
            reply.Slice(0, 3).CopyTo(result);
            if (i < reply.Length)
            {
                reply.Slice(i).CopyTo(result.AsSpan(3));
            }

            return result;
        }

        /// <summary>
        /// A Read Modified reply whose search for modified fields begins at a buffer address: "The
        /// current address if the Read Modified command is chained from a Write" (GA23-0061-2 page
        /// 1-46), set by the four-byte Write after Select RMP (page 1-71). Fields whose attribute
        /// lies before the address are left out. An unformatted buffer's reply is not changed:
        /// "Data transfer starts at address 0, regardless of command chaining" (page 1-47).
        /// </summary>
        /// <param name="reply">The whole Read Modified reply from address 0.</param>
        /// <param name="position">The address the search begins at.</param>
        /// <returns>The reply from that address.</returns>
        internal static byte[] ReadModifiedFrom(ReadOnlySpan<byte> reply, int position)
        {
            if (reply.Length < 3 || position <= 0 || reply[3 < reply.Length ? 3 : 0] != Order3270.SetBufferAddress)
            {
                return reply.ToArray();
            }

            byte[] result = new byte[reply.Length];
            reply.Slice(0, 3).CopyTo(result);
            int n = 3;
            int i = 3;
            while (i < reply.Length)
            {
                // One group: SBA, the address of the field's first character (the attribute + 1,
                // page 1-46), then its data up to the next SBA.
                int start = i;
                int end = i + 3;
                while (end < reply.Length && reply[end] != Order3270.SetBufferAddress)
                {
                    end += ItemLength(reply, end, out _);
                }

                if (end > reply.Length)
                {
                    end = reply.Length;
                }

                bool keep = true;
                if (start + 2 < reply.Length && BufferAddress.TryDecode(reply[start + 1], reply[start + 2], out int address))
                {
                    keep = address - 1 >= position;
                }

                if (keep)
                {
                    reply.Slice(start, end - start).CopyTo(result.AsSpan(n));
                    n += end - start;
                }

                i = end;
            }

            Array.Resize(ref result, n);
            return result;
        }

        /// <summary>The length of the item at an index of an inbound stream, and whether it is a buffer position.</summary>
        /// <param name="s">The stream.</param>
        /// <param name="i">The index.</param>
        /// <param name="isPosition">Set when the item fills one buffer position.</param>
        /// <returns>Its length in bytes (at least 1).</returns>
        private static int ItemLength(ReadOnlySpan<byte> s, int i, out bool isPosition)
        {
            isPosition = true;
            byte b = s[i];
            if (b == Order3270.StartField || b == Order3270.GraphicEscape)
            {
                return 2;
            }

            if (b == Order3270.StartFieldExtended)
            {
                int pairs = i + 1 < s.Length ? s[i + 1] : 0;
                return 2 + (2 * pairs);
            }

            if (b == Order3270.SetAttribute)
            {
                isPosition = false;
                return 3;
            }

            if (b == Order3270.SetBufferAddress)
            {
                isPosition = false;
                return 3;
            }

            return 1;
        }
    }
}
