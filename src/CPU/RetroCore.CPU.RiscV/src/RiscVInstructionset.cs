//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// The decode table: every enabled instruction, found from its <see cref="OpcodeAttribute"/>.
    /// One table serves execution, the disassembler and the debugger.
    /// </summary>
    /// <remarks>
    /// <para><b>Shape.</b></para>
    /// Level 1 has 1024 slots, indexed by <c>ir[6:2]</c> and <c>funct3</c>. A slot that holds more
    /// than one instruction points at a second table indexed by the smallest run of bits that
    /// tells them apart (funct7 for OP, imm12 for SYSTEM). Each leaf keeps the full Mask and
    /// Match and checks them, so bits the index did not look at (bits 1:0, reserved fields)
    /// still make an encoding illegal.
    /// <para><b>Cost.</b></para>
    /// Reflection runs when a table is first built for an extension set, never while
    /// instructions run. Tables are shared between CPUs with the same extension set.
    /// A disabled extension leaves its slots on the illegal handler, so gating costs nothing
    /// per instruction. A wrong or overlapping pattern throws here instead of reaching the
    /// hot path.
    /// </remarks>
    public sealed class RiscVInstructionset
    {
        private static readonly object s_cacheLock = new object();
        private static readonly Dictionary<(Xlen, IsaExtensions), RiscVInstructionset> s_cache = new Dictionary<(Xlen, IsaExtensions), RiscVInstructionset>();

        // Without C every 16-bit code is illegal; all such tables share this one.
        private static readonly uint[] s_noCompressed = new uint[CompressedCodes];

        internal readonly DecodeEntry[] L1;

        /// <summary>
        /// The C extension: the 32-bit instruction each 16-bit code expands to, 0 when the code
        /// is reserved or C is off. Indexed by the 16 instruction bits.
        /// </summary>
        /// <remarks>
        /// 0 needs no test of its own: every 32-bit pattern has bits 1:0 = 11, so the leaf check
        /// refuses it and the instruction is illegal.
        /// </remarks>
        internal readonly uint[] Expand16;

        // For the disassembler: which compressed row each code took (0 = none), and the row names.
        private readonly byte[]? _compressedRow;
        private readonly string[]? _compressedName;

        // Bits the level-1 index covers: opcode (bits 6:0, with 1:0 verified at the leaf) and funct3.
        private const uint L1Bits = 0x0000707Fu;
        private const int L1Size = 1024;

        // The widest second-level index; a wider one means a pattern in the listing is wrong.
        private const int MaxSubBits = 12;

        private const int CompressedCodes = 65536;

        private RiscVInstructionset(Xlen xlen, IsaExtensions enabled)
        {
            Xlen = xlen;
            Enabled = enabled;
            L1 = Build(xlen, enabled);
            if ((enabled & IsaExtensions.C) != 0)
            {
                Expand16 = BuildCompressed(xlen, enabled, L1, out _compressedRow, out _compressedName);
            }
            else
            {
                Expand16 = s_noCompressed;
            }
        }

        /// <summary>
        /// The register width this table was built for.
        /// </summary>
        public Xlen Xlen { get; }

        /// <summary>
        /// The extensions this table was built for.
        /// </summary>
        public IsaExtensions Enabled { get; }

        /// <summary>
        /// Returns the shared RV32 table for <paramref name="enabled"/>, building it the first time.
        /// </summary>
        /// <param name="enabled">
        /// Optional extensions to include. The base set is always present.
        /// </param>
        /// <returns>
        /// The decode table.
        /// </returns>
        public static RiscVInstructionset For(IsaExtensions enabled) => For(Xlen.Rv32, enabled);

        /// <summary>
        /// Returns the shared table for one register width and extension set, building it the first time.
        /// </summary>
        /// <param name="xlen">
        /// <see cref="Xlen.Rv32"/> or <see cref="Xlen.Rv64"/>.
        /// </param>
        /// <param name="enabled">
        /// Optional extensions to include. The base set is always present.
        /// </param>
        /// <returns>
        /// The decode table.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="xlen"/> is not exactly one width.
        /// </exception>
        public static RiscVInstructionset For(Xlen xlen, IsaExtensions enabled)
        {
            if (xlen != Xlen.Rv32 && xlen != Xlen.Rv64)
            {
                throw new ArgumentOutOfRangeException(nameof(xlen), xlen, "A decode table is for one width: Rv32 or Rv64.");
            }
            lock (s_cacheLock)
            {
                if (!s_cache.TryGetValue((xlen, enabled), out RiscVInstructionset? table))
                {
                    table = new RiscVInstructionset(xlen, enabled);
                    s_cache[(xlen, enabled)] = table;
                }
                return table;
            }
        }

        /// <summary>
        /// Finds the instruction an encoding belongs to.
        /// </summary>
        /// <param name="ir">
        /// The 32-bit instruction word.
        /// </param>
        /// <returns>
        /// The instruction, or null when the encoding is illegal for this table.
        /// </returns>
        public OpcodeInfo? Decode(uint ir)
        {
            ref DecodeEntry e = ref Lookup(L1, ir);
            return (ir & e.Mask) == e.Match ? e.Info : null;
        }

        /// <summary>
        /// Finds a 16-bit C instruction: its name and the 32-bit instruction it expands to.
        /// </summary>
        /// <param name="c">
        /// The 16-bit instruction; bits 1:0 are not 11.
        /// </param>
        /// <param name="expanded">
        /// The 32-bit instruction, or 0 when the code is illegal.
        /// </param>
        /// <returns>
        /// The mnemonic (<c>c.addi</c>), or null when the code is illegal for this table.
        /// </returns>
        public string? DecodeCompressed(ushort c, out uint expanded)
        {
            expanded = Expand16[c];
            if (expanded == 0 || _compressedRow == null) return null;
            return _compressedName![_compressedRow[c]];
        }

        /// <summary>
        /// Walks the table to the leaf for <paramref name="ir"/>. The caller still checks Mask and Match.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ref DecodeEntry Lookup(DecodeEntry[] l1, uint ir)
        {
            ref DecodeEntry e = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(l1),
                (int)((((ir >> 2) & 0x1Fu) << 3) | ((ir >> 12) & 0x7u)));
            DecodeEntry[]? sub = e.Sub;
            if (sub != null)
            {
                e = ref Unsafe.Add(ref MemoryMarshal.GetArrayDataReference(sub), (int)((ir >> e.Shift) & e.SubMask));
            }
            return ref e;
        }

        private static DecodeEntry[] Build(Xlen xlen, IsaExtensions enabled)
        {
            List<Row> rows = CollectRows(xlen, enabled);
            CheckOverlaps(rows);

            DecodeEntry[] l1 = new DecodeEntry[L1Size];
            List<Row> inSlot = new List<Row>();
            for (int slot = 0; slot < L1Size; slot++)
            {
                // The opcode and funct3 bits this slot stands for; bits 1:0 = 11.
                uint slotMatch = ((uint)(slot >> 3) << 2) | 0x3u | ((uint)(slot & 7) << 12);
                inSlot.Clear();
                for (int i = 0; i < rows.Count; i++)
                {
                    if (((rows[i].Info.Match ^ slotMatch) & rows[i].Info.Mask & L1Bits) == 0)
                    {
                        inSlot.Add(rows[i]);
                    }
                }

                if (inSlot.Count == 0)
                {
                    l1[slot] = DecodeEntry.Illegal;
                }
                else if (inSlot.Count == 1)
                {
                    l1[slot] = DecodeEntry.Leaf(inSlot[0].Info, inSlot[0].Handler);
                }
                else
                {
                    l1[slot] = BuildSub(inSlot);
                }
            }
            return l1;
        }

        // A second-level table for one slot, indexed by the bits that tell its rows apart.
        // First try the bits every row fixes (funct7 for OP). When rows differ only in bits some
        // of them leave open (CLZ, CTZ, CPOP and SEXT.B differ in bits 24:20, which SLLI uses
        // for its shift amount), index every bit where any two rows that both fix it disagree.
        // CheckOverlaps has made sure such a bit exists for every pair.
        private static DecodeEntry BuildSub(List<Row> rows)
        {
            uint common = ~L1Bits;
            for (int i = 0; i < rows.Count; i++)
            {
                common &= rows[i].Info.Mask;
            }

            uint differ = 0;
            for (int i = 1; i < rows.Count; i++)
            {
                differ |= (rows[i].Info.Match ^ rows[0].Info.Match) & common;
            }
            if (differ != 0 && TryBuildSub(rows, differ, out DecodeEntry node))
            {
                return node;
            }

            uint wide = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                for (int j = i + 1; j < rows.Count; j++)
                {
                    wide |= (rows[i].Info.Match ^ rows[j].Info.Match) & rows[i].Info.Mask & rows[j].Info.Mask & ~L1Bits;
                }
            }
            if (!TryBuildSub(rows, wide, out node))
            {
                throw new InvalidOperationException(
                    $"RISC-V decode: the instructions sharing '{rows[0].Info.Mnemonic}' cannot be told apart; check their patterns.");
            }
            return node;
        }

        // Builds the table indexed by the span of differ. False when two rows land on one index.
        private static bool TryBuildSub(List<Row> rows, uint differ, out DecodeEntry node)
        {
            int lo = BitOperations.TrailingZeroCount(differ);
            int hi = 31 - BitOperations.LeadingZeroCount(differ);
            int width = hi - lo + 1;
            if (width > MaxSubBits)
            {
                throw new InvalidOperationException(
                    $"RISC-V decode: the instructions sharing '{rows[0].Info.Mnemonic}' need a {width}-bit index; check their patterns.");
            }

            uint subMask = (1u << width) - 1;
            uint field = subMask << lo;
            DecodeEntry[] sub = new DecodeEntry[1 << width];
            for (int k = 0; k < sub.Length; k++)
            {
                sub[k] = DecodeEntry.Illegal;
            }

            for (int i = 0; i < rows.Count; i++)
            {
                OpcodeInfo info = rows[i].Info;
                for (int k = 0; k < sub.Length; k++)
                {
                    // A row fills every index whose bits agree with the bits it fixes.
                    if (((((uint)k << lo) ^ info.Match) & info.Mask & field) != 0)
                    {
                        continue;
                    }
                    if (sub[k].Info != null)
                    {
                        node = default;
                        return false;
                    }
                    sub[k] = DecodeEntry.Leaf(info, rows[i].Handler);
                }
            }

            node = DecodeEntry.Illegal;
            node.Sub = sub;
            node.Shift = lo;
            node.SubMask = subMask;
            return true;
        }

        private static List<Row> CollectRows(Xlen xlen, IsaExtensions enabled)
        {
            List<Row> rows = new List<Row>();
            Type width = xlen == Xlen.Rv64 ? typeof(Rv64) : typeof(Rv32);
            MethodInfo[] methods = typeof(Instructions).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            for (int i = 0; i < methods.Length; i++)
            {
                OpcodeAttribute[] attrs = (OpcodeAttribute[])methods[i].GetCustomAttributes(typeof(OpcodeAttribute), false);
                for (int a = 0; a < attrs.Length; a++)
                {
                    OpcodeAttribute attr = attrs[a];
                    if ((attr.Ext & enabled) != attr.Ext || (attr.Xlen & xlen) == 0)
                    {
                        continue;
                    }

                    if ((attr.Match & ~attr.Mask) != 0 || (attr.Mask & 0x7Fu) != 0x7Fu || (attr.Match & 0x3u) != 0x3u)
                    {
                        throw new InvalidOperationException(
                            $"RISC-V decode: '{attr.Mnemonic}' has a bad pattern (Mask 0x{attr.Mask:X8}, Match 0x{attr.Match:X8}).");
                    }

                    // Width-generic handlers get the copy for this table's width.
                    MethodInfo method = methods[i].IsGenericMethodDefinition
                        ? methods[i].MakeGenericMethod(width)
                        : methods[i];
                    OpHandler handler = method.CreateDelegate<OpHandler>();
                    rows.Add(new Row(new OpcodeInfo(attr.Mask, attr.Match, attr.Mnemonic, attr.Ext, attr.Format), handler));
                }
            }
            return rows;
        }

        // Runs every C expander over every 16-bit code once. Each expansion must decode in the
        // 32-bit table, so a wrong field in an expander fails here and not in a guest program.
        private static uint[] BuildCompressed(Xlen xlen, IsaExtensions enabled, DecodeEntry[] l1, out byte[] rowOf, out string[] names)
        {
            List<CompressedAttribute> attrs = new List<CompressedAttribute>();
            List<CompressedExpander> expanders = new List<CompressedExpander>();
            MethodInfo[] methods = typeof(Compressed).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            for (int i = 0; i < methods.Length; i++)
            {
                CompressedAttribute? attr = methods[i].GetCustomAttribute<CompressedAttribute>();
                if (attr == null || (attr.Xlen & xlen) == 0 || (attr.Ext & enabled) != attr.Ext)
                {
                    continue;
                }
                if ((attr.Match & ~attr.Mask) != 0 || (attr.Mask & ~0xFFFFu) != 0 || (attr.Mask & 0x3u) != 0x3u || (attr.Match & 0x3u) == 0x3u)
                {
                    throw new InvalidOperationException(
                        $"RISC-V decode: '{attr.Mnemonic}' has a bad pattern (Mask 0x{attr.Mask:X4}, Match 0x{attr.Match:X4}).");
                }
                attrs.Add(attr);
                expanders.Add(methods[i].CreateDelegate<CompressedExpander>());
            }

            // Overlap is allowed only when one pattern fixes every bit of the other and more.
            for (int i = 0; i < attrs.Count; i++)
            {
                for (int j = i + 1; j < attrs.Count; j++)
                {
                    CompressedAttribute a = attrs[i];
                    CompressedAttribute b = attrs[j];
                    uint both = a.Mask & b.Mask;
                    if (((a.Match ^ b.Match) & both) == 0 && (a.Mask == b.Mask || (both != a.Mask && both != b.Mask)))
                    {
                        throw new InvalidOperationException($"RISC-V decode: '{a.Mnemonic}' and '{b.Mnemonic}' overlap and neither is more specific.");
                    }
                }
            }

            if (attrs.Count > byte.MaxValue)
            {
                throw new InvalidOperationException("RISC-V decode: more compressed patterns than the row index holds.");
            }
            names = new string[attrs.Count + 1];
            for (int i = 0; i < attrs.Count; i++)
            {
                names[i + 1] = attrs[i].Mnemonic;
            }

            uint[] expand = new uint[CompressedCodes];
            rowOf = new byte[CompressedCodes];
            for (uint c = 0; c < CompressedCodes; c++)
            {
                if ((c & 0x3u) == 0x3u) continue;   // a 32-bit instruction's first parcel

                // The most specific matching pattern; the overlap rule makes them a chain.
                int best = -1;
                for (int i = 0; i < attrs.Count; i++)
                {
                    if ((c & attrs[i].Mask) == attrs[i].Match
                        && (best < 0 || BitOperations.PopCount(attrs[i].Mask) > BitOperations.PopCount(attrs[best].Mask)))
                    {
                        best = i;
                    }
                }
                if (best < 0) continue;

                uint word = expanders[best](c);
                if (word == 0) continue;   // reserved code point
                ref DecodeEntry e = ref Lookup(l1, word);
                if ((word & e.Mask) != e.Match)
                {
                    throw new InvalidOperationException(
                        $"RISC-V decode: '{attrs[best].Mnemonic}' 0x{c:X4} expands to 0x{word:X8}, which the 32-bit table does not decode.");
                }
                expand[c] = word;
                rowOf[c] = (byte)(best + 1);
            }
            return expand;
        }

        // Two patterns overlap when no bit fixed by both has different values.
        private static void CheckOverlaps(List<Row> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                OpcodeInfo a = rows[i].Info;
                for (int j = i + 1; j < rows.Count; j++)
                {
                    OpcodeInfo b = rows[j].Info;
                    if (((a.Match ^ b.Match) & a.Mask & b.Mask) == 0)
                    {
                        throw new InvalidOperationException($"RISC-V decode: '{a.Mnemonic}' and '{b.Mnemonic}' overlap.");
                    }
                }
            }
        }

        private readonly struct Row
        {
            public readonly OpcodeInfo Info;
            public readonly OpHandler Handler;

            public Row(OpcodeInfo info, OpHandler handler)
            {
                Info = info;
                Handler = handler;
            }
        }
    }

    /// <summary>
    /// One slot of the decode table: a leaf (handler and pattern) or a pointer to a second level.
    /// </summary>
    internal unsafe struct DecodeEntry
    {
        /// <summary>
        /// Handler run when the word matches, as a function pointer to the static method.
        /// </summary>
        /// <remarks>
        /// A delegate bound to a static method is called through a stub that moves the
        /// arguments first; the pointer calls the method itself. Measured on the desktop image,
        /// first 2 billion instructions, two Release runs each (2026-10-30): 45.7 and 46.9
        /// million instructions per second with the delegate, 49.4 and 49.9 with the pointer.
        /// </remarks>
        public delegate*<ref CpuStateRiscV, uint, void> Exec;

        /// <summary>
        /// Second-level table, or null for a leaf.
        /// </summary>
        public DecodeEntry[]? Sub;

        /// <summary>
        /// The instruction, or null for an illegal slot.
        /// </summary>
        public OpcodeInfo? Info;

        /// <summary>
        /// Fixed bits checked at the leaf. Zero on an illegal slot, so every word reaches OpILLEGAL.
        /// </summary>
        public uint Mask;

        /// <summary>
        /// Value of the fixed bits.
        /// </summary>
        public uint Match;

        /// <summary>
        /// Second-level index: shift of the instruction word.
        /// </summary>
        public int Shift;

        /// <summary>
        /// Second-level index: mask after the shift.
        /// </summary>
        public uint SubMask;

        /// <summary>
        /// A slot no enabled instruction uses.
        /// </summary>
        public static DecodeEntry Illegal => new DecodeEntry { Exec = &Instructions.OpILLEGAL };

        /// <summary>
        /// A slot for one instruction.
        /// </summary>
        /// <remarks>
        /// <paramref name="handler"/> is bound to a static instruction method (the table is built
        /// from the <see cref="OpcodeAttribute"/> methods); its entry point is what gets stored.
        /// </remarks>
        public static DecodeEntry Leaf(OpcodeInfo info, OpHandler handler)
            => new DecodeEntry
            {
                Exec = (delegate*<ref CpuStateRiscV, uint, void>)handler.Method.MethodHandle.GetFunctionPointer(),
                Info = info,
                Mask = info.Mask,
                Match = info.Match,
            };
    }
}
