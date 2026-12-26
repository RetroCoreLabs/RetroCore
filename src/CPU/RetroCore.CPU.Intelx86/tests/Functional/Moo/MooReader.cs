//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Generic MOO binary reader — CPU-agnostic.
//
// MOO format spec: https://github.com/dbalsom/moo  (doc/moo_format_v1.md v1.1)
// Reference parser cross-checked: python/moo2json.py (chunk header, REGS /
// RG32 bit orders, RAM 5-byte entry layout, EXCP layout).
//
// Layout (all little-endian, no inter-chunk padding):
//   File   = MOO-header chunk, META chunk, optional RMSK/RM32 chunk, TEST*.
//   Chunk  = 4-byte ASCII FourCC + uint32 payload length + payload.
//   TEST   = uint32 index + sub-chunks NAME/BYTS/INIT/FINA/CYCL/EXCP?/HASH.
//   INIT,
//   FINA   = sub-chunks REGS|RG32 + RMSK|RM32 + RAM + QUEU (+ EA32 on 386).
//
// The reader walks chunks with index-based loops over ReadOnlySpan<byte> (no
// LINQ, no foreach) so it can later move verbatim into a shared package.
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.CPU.Intelx86.Tests.Functional.Moo
{
    /// <summary>
    /// Parses a MOO binary buffer into a <see cref="MooFile"/>. Stateless —
    /// every method is static and operates on caller-owned spans. Callers that
    /// hold a gzip-compressed <c>.MOO.gz</c> file must decompress to a byte
    /// buffer first (see the harness's data resolver); the reader works on the
    /// decompressed bytes only.
    /// </summary>
    public static class MooReader
    {
        /// <summary>
        /// Parse a complete MOO file image.
        /// </summary>
        /// <param name="data">The full, decompressed MOO file bytes.</param>
        /// <returns>The decoded <see cref="MooFile"/> with every <c>TEST</c> chunk.</returns>
        /// <exception cref="InvalidDataException">Thrown when a chunk header runs past the end of <paramref name="data"/>.</exception>
        public static MooFile Parse(ReadOnlySpan<byte> data)
        {
            MooFile file = new MooFile();
            List<MooTest> tests = new List<MooTest>();

            int pos = 0;
            while (pos + 8 <= data.Length)
            {
                ReadOnlySpan<byte> tag = data.Slice(pos, 4);
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 4, 4));
                int payloadStart = pos + 8;
                if (payloadStart + len > data.Length)
                {
                    throw new System.IO.InvalidDataException(
                        $"MOO chunk '{Ascii(tag)}' length {len} runs past end of file at offset {pos}.");
                }
                ReadOnlySpan<byte> payload = data.Slice(payloadStart, len);

                if (Is(tag, "MOO "))
                {
                    ParseHeader(payload, file);
                }
                else if (Is(tag, "META"))
                {
                    ParseMeta(payload, file);
                }
                else if (Is(tag, "RMSK"))
                {
                    file.DefaultMask ??= new MooRegisterSet();
                    ParseRegisterMask(payload, is32: false, file.DefaultMask);
                }
                else if (Is(tag, "RM32"))
                {
                    file.DefaultMask ??= new MooRegisterSet();
                    ParseRegisterMask(payload, is32: true, file.DefaultMask);
                }
                else if (Is(tag, "TEST"))
                {
                    // file.CpuId is already set: the MOO header is the first
                    // top-level chunk, so by the time any TEST is reached the
                    // CPU identity is known and can drive the per-CPU CYCL
                    // bus-status decode.
                    tests.Add(ParseTest(payload, file.CpuId));
                }
                // Unknown top-level chunks are skipped for forward-compat.

                pos = payloadStart + len;
            }

            file.Tests = tests.ToArray();
            file.TestCount = tests.Count;
            return file;
        }

        // ── Top-level chunk parsers ─────────────────────────────────────

        private static void ParseHeader(ReadOnlySpan<byte> payload, MooFile file)
        {
            if (payload.Length < 12)
            {
                throw new System.IO.InvalidDataException($"MOO header chunk too short ({payload.Length} bytes).");
            }
            file.MajorVersion = payload[0];
            file.MinorVersion = payload[1];
            // payload[2..3] reserved.
            file.DeclaredTestCount = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(4, 4));
            file.CpuId = DecodeCpuId(payload.Slice(8, 4));
        }

        private static void ParseMeta(ReadOnlySpan<byte> payload, MooFile file)
        {
            // payload: major(0) minor(1) cpuType(2) opcode(3..6)
            //          mnemonic(7..14) testCount(15..18) seed(19..26)
            //          cpuMode(27) reserved(28..30).
            if (payload.Length >= 15)
            {
                file.Mnemonic = AsciiTrim(payload.Slice(7, 8));
            }
            if (payload.Length >= 28)
            {
                file.CpuMode = payload[27];
            }
        }

        // ── TEST chunk ──────────────────────────────────────────────────

        private static MooTest ParseTest(ReadOnlySpan<byte> payload, MooCpuId cpuId)
        {
            MooTest test = new MooTest();
            if (payload.Length < 4)
            {
                return test;
            }
            test.Index = BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(0, 4));

            int pos = 4;
            while (pos + 8 <= payload.Length)
            {
                ReadOnlySpan<byte> tag = payload.Slice(pos, 4);
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos + 4, 4));
                int subStart = pos + 8;
                if (subStart + len > payload.Length)
                {
                    break;
                }
                ReadOnlySpan<byte> sub = payload.Slice(subStart, len);

                if (Is(tag, "NAME"))
                {
                    int sl = (int)BinaryPrimitives.ReadUInt32LittleEndian(sub.Slice(0, 4));
                    if (4 + sl <= sub.Length)
                    {
                        test.Name = Ascii(sub.Slice(4, sl));
                    }
                }
                else if (Is(tag, "BYTS"))
                {
                    int bc = (int)BinaryPrimitives.ReadUInt32LittleEndian(sub.Slice(0, 4));
                    if (4 + bc <= sub.Length)
                    {
                        test.Bytes = sub.Slice(4, bc).ToArray();
                        test.ByteCount = bc;
                    }
                }
                else if (Is(tag, "INIT"))
                {
                    test.Initial = ParseState(sub);
                }
                else if (Is(tag, "FINA"))
                {
                    test.Final = ParseState(sub);
                }
                else if (Is(tag, "EXCP"))
                {
                    if (sub.Length >= 5)
                    {
                        test.Exception.Present = true;
                        test.Exception.Number = sub[0];
                        test.Exception.FlagsAddressOnStack = BinaryPrimitives.ReadUInt32LittleEndian(sub.Slice(1, 4));
                    }
                }
                else if (Is(tag, "HASH"))
                {
                    int n = sub.Length < 20 ? sub.Length : 20;
                    test.Hash = sub.Slice(0, n).ToArray();
                }
                else if (Is(tag, "CYCL"))
                {
                    ParseCycles(sub, cpuId, test);
                }
                // EA32 (386 descriptor info) is not needed for register/memory
                // or cycle conformance — skipped.

                pos = subStart + len;
            }
            return test;
        }

        // ── INIT / FINA state ───────────────────────────────────────────

        private static MooState ParseState(ReadOnlySpan<byte> payload)
        {
            MooState state = new MooState();
            int pos = 0;
            while (pos + 8 <= payload.Length)
            {
                ReadOnlySpan<byte> tag = payload.Slice(pos, 4);
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(payload.Slice(pos + 4, 4));
                int subStart = pos + 8;
                if (subStart + len > payload.Length)
                {
                    break;
                }
                ReadOnlySpan<byte> sub = payload.Slice(subStart, len);

                if (Is(tag, "REGS"))
                {
                    ParseRegisterValues(sub, is32: false, state.Registers);
                }
                else if (Is(tag, "RG32"))
                {
                    ParseRegisterValues(sub, is32: true, state.Registers);
                }
                else if (Is(tag, "RMSK"))
                {
                    ParseRegisterMask(sub, is32: false, state.Registers);
                }
                else if (Is(tag, "RM32"))
                {
                    ParseRegisterMask(sub, is32: true, state.Registers);
                }
                else if (Is(tag, "RAM "))
                {
                    ParseRam(sub, state);
                }
                else if (Is(tag, "QUEU"))
                {
                    int qn = (int)BinaryPrimitives.ReadUInt32LittleEndian(sub.Slice(0, 4));
                    if (4 + qn <= sub.Length && qn > 0)
                    {
                        state.Queue = sub.Slice(4, qn).ToArray();
                    }
                }
                // EA32 (386 effective-address / descriptor detail) skipped.

                pos = subStart + len;
            }
            return state;
        }

        // ── Register value / mask sub-chunks ────────────────────────────

        private static void ParseRegisterValues(ReadOnlySpan<byte> p, bool is32, MooRegisterSet set)
        {
            set.Is32Bit = is32;
            int count = is32 ? MooRegIndex.Count32 : MooRegIndex.Count16;
            EnsureLength(ref set.Values, count);

            int o = 0;
            uint mask;
            if (is32)
            {
                mask = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o, 4));
                o += 4;
            }
            else
            {
                mask = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o, 2));
                o += 2;
            }
            set.PresentMask = mask;

            for (int i = 0; i < count; i++)
            {
                if ((mask & (1u << i)) != 0)
                {
                    if (is32)
                    {
                        if (o + 4 > p.Length) break;
                        set.Values[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o, 4));
                        o += 4;
                    }
                    else
                    {
                        if (o + 2 > p.Length) break;
                        set.Values[i] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o, 2));
                        o += 2;
                    }
                }
            }
        }

        private static void ParseRegisterMask(ReadOnlySpan<byte> p, bool is32, MooRegisterSet set)
        {
            // RMSK / RM32 share REGS / RG32 layout but the values are
            // per-register validity masks (SET bit = DEFINED, compare it;
            // CLEAR bit = undefined, ignore it).
            int count = is32 ? MooRegIndex.Count32 : MooRegIndex.Count16;
            EnsureLength(ref set.MaskValues, count);

            int o = 0;
            uint mask;
            if (is32)
            {
                mask = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o, 4));
                o += 4;
            }
            else
            {
                mask = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o, 2));
                o += 2;
            }
            set.MaskPresentMask = mask;

            for (int i = 0; i < count; i++)
            {
                if ((mask & (1u << i)) != 0)
                {
                    if (is32)
                    {
                        if (o + 4 > p.Length) break;
                        set.MaskValues[i] = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o, 4));
                        o += 4;
                    }
                    else
                    {
                        if (o + 2 > p.Length) break;
                        set.MaskValues[i] = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o, 2));
                        o += 2;
                    }
                }
            }
        }

        private static void ParseRam(ReadOnlySpan<byte> p, MooState state)
        {
            if (p.Length < 4)
            {
                return;
            }
            int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(0, 4));
            // Each entry is 5 bytes: uint32 little-endian address + 1 byte value.
            int avail = (p.Length - 4) / 5;
            if (n > avail) n = avail;
            MooRamEntry[] ram = new MooRamEntry[n];
            int o = 4;
            for (int i = 0; i < n; i++)
            {
                ram[i].Address = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o, 4));
                ram[i].Value = p[o + 4];
                o += 5;
            }
            state.Ram = ram;
            state.RamCount = n;
        }

        // ── CYCL (per-cycle bus trace) ──────────────────────────────────

        /// <summary>
        /// Number of bytes in one CYCL per-cycle record: pin0(1) + addr(4) +
        /// seg(1) + mem(1) + io(1) + pin1(1) + data(2) + busStatus(1) +
        /// tState(1) + queueOp(1) + queueByte(1).
        /// </summary>
        private const int CycleRecordSize = 15;

        private static void ParseCycles(ReadOnlySpan<byte> p, MooCpuId cpuId, MooTest test)
        {
            if (p.Length < 4)
            {
                return;
            }
            int n = (int)BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(0, 4));
            int avail = (p.Length - 4) / CycleRecordSize;
            if (n > avail) n = avail;

            MooCycle[] cycles = new MooCycle[n];
            int o = 4;
            for (int i = 0; i < n; i++)
            {
                MooCycle c = default;
                c.PinBitfield0 = p[o + 0];
                c.AddressLatch = BinaryPrimitives.ReadUInt32LittleEndian(p.Slice(o + 1, 4));
                c.SegmentStatus = p[o + 5];
                c.MemoryStatus = p[o + 6];
                c.IoStatus = p[o + 7];
                c.PinBitfield1 = p[o + 8];
                c.DataBus = BinaryPrimitives.ReadUInt16LittleEndian(p.Slice(o + 9, 2));
                c.BusStatus = MapBusStatus(cpuId, p[o + 11]);
                c.TState = p[o + 12];
                c.QueueOp = MapQueueOp(p[o + 13]);
                c.QueueByte = p[o + 14];
                cycles[i] = c;
                o += CycleRecordSize;
            }
            test.Cycles = cycles;
            test.CycleCount = n;
        }

        /// <summary>
        /// Map a CPU's raw <c>bus_status</c> byte onto the canonical
        /// <see cref="MooBusStatus"/>. The raw encoding differs per CPU — the
        /// per-CPU tables come from the MOO format spec (moo_format_v1.md).
        /// </summary>
        private static MooBusStatus MapBusStatus(MooCpuId cpuId, byte raw)
        {
            switch (cpuId)
            {
                case MooCpuId.Intel80286:
                    // 80286: S0,S1,M/IO,COD/INTA composite — 0 INTA, 5 MEMR,
                    // 6 MEMW, 9 IOR, 10 IOW, 13 CODE, anything else passive.
                    switch (raw)
                    {
                        case 0: return MooBusStatus.InterruptAck;
                        case 5: return MooBusStatus.MemRead;
                        case 6: return MooBusStatus.MemWrite;
                        case 9: return MooBusStatus.IoRead;
                        case 10: return MooBusStatus.IoWrite;
                        case 13: return MooBusStatus.CodeFetch;
                        default: return MooBusStatus.Passive;
                    }
                case MooCpuId.Intel80386:
                    // 80386: synthesized R,W,M/IO,C/D — 0 INTA/passive, 2 IOR,
                    // 3 IOW, 4 CODE, 5 HALT, 6 MEMR, 7 MEMW.
                    switch (raw)
                    {
                        case 0: return MooBusStatus.InterruptAck;
                        case 2: return MooBusStatus.IoRead;
                        case 3: return MooBusStatus.IoWrite;
                        case 4: return MooBusStatus.CodeFetch;
                        case 5: return MooBusStatus.Halt;
                        case 6: return MooBusStatus.MemRead;
                        case 7: return MooBusStatus.MemWrite;
                        default: return MooBusStatus.Passive;
                    }
                default:
                    // 8088 / 8086 / V20 / V30: octal S0–S2 maps 1:1 to the
                    // canonical enum (0 INTA … 7 PASV).
                    return raw <= 7 ? (MooBusStatus)raw : MooBusStatus.Passive;
            }
        }

        /// <summary>
        /// Map the raw <c>queue_op_status</c> byte onto <see cref="MooQueueOp"/>.
        /// Identical across the 8088 / 8086 family; the 286 / 386 always report
        /// 0 (no queue-status pins).
        /// </summary>
        private static MooQueueOp MapQueueOp(byte raw)
        {
            return raw <= 3 ? (MooQueueOp)raw : MooQueueOp.None;
        }

        // ── Helpers ─────────────────────────────────────────────────────

        private static MooCpuId DecodeCpuId(ReadOnlySpan<byte> id)
        {
            if (Is(id, "8088")) return MooCpuId.Intel8088;
            if (Is(id, "8086")) return MooCpuId.Intel8086;
            if (Is(id, "V20 ")) return MooCpuId.NecV20;
            if (Is(id, "V30 ")) return MooCpuId.NecV30;
            if (Is(id, "186 ")) return MooCpuId.Intel80186;
            if (Is(id, "C286")) return MooCpuId.Intel80286;
            if (Is(id, "386E")) return MooCpuId.Intel80386;
            return MooCpuId.Unknown;
        }

        private static bool Is(ReadOnlySpan<byte> tag, string id)
        {
            if (tag.Length < 4 || id.Length < 4)
            {
                return false;
            }
            return tag[0] == (byte)id[0]
                && tag[1] == (byte)id[1]
                && tag[2] == (byte)id[2]
                && tag[3] == (byte)id[3];
        }

        private static string Ascii(ReadOnlySpan<byte> s)
        {
            return Encoding.ASCII.GetString(s);
        }

        private static string AsciiTrim(ReadOnlySpan<byte> s)
        {
            // Space-padded fixed field — trim trailing spaces and NULs.
            int end = s.Length;
            while (end > 0 && (s[end - 1] == 0x20 || s[end - 1] == 0x00))
            {
                end--;
            }
            return Encoding.ASCII.GetString(s.Slice(0, end));
        }

        private static void EnsureLength(ref uint[] array, int count)
        {
            if (array.Length < count)
            {
                array = new uint[count];
            }
        }
    }
}
