//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//

using System;
using System.Reflection;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Builds dispatch tables at runtime using reflection on [Opcode] attributes.
    /// This replaces compile-time source generation with one-time runtime initialization.
    /// </summary>
    internal static class DispatchTableBuilder
    {
        /// <summary>
        /// Build a complete 65536-entry dispatch table for the specified CPU level.
        /// Uses reflection to find all methods with [Opcode] attributes and expands them
        /// using the same carry-ripple algorithm as the old source generator.
        /// </summary>
        public static OpHandler[] BuildTable(CpuLevel level)
        {
            BuildTableAndMnemonics(level, out var table, out _);
            return table;
        }

        /// <summary>
        /// Build both dispatch table and mnemonic table for the specified CPU level.
        /// </summary>
        public static void BuildTableAndMnemonics(CpuLevel level, out OpHandler[] table, out string[] mnemonics)
        {
            table = new OpHandler[65536];
            mnemonics = new string[65536];
            var opcodeInfos = new OpcodeInfo[65536];

            // Initialize all entries to ILLEGAL (with mask=0 so anything can replace it)
            for (int i = 0; i < 65536; i++)
            {
                table[i] = Instructions.OpILLEGAL;
                mnemonics[i] = "ILLEGAL";
                opcodeInfos[i] = new OpcodeInfo(0x0000, 0, "", CpuLevel.M68000, 0, 0, 0, null);
            }

            // Use reflection to find all instruction handlers with [Opcode] attributes.
            // For M68060: we build the table normally (inheriting all <= M68040),
            // then apply removals for instructions deleted in the 68060.
            var methods = typeof(Instructions).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

            foreach (var method in methods)
            {
                var attributes = method.GetCustomAttributes<OpcodeAttribute>(false);
                if (!attributes.Any())
                    continue;

                foreach (var attr in attributes)
                {
                    // Skip if this instruction requires a higher CPU level
                    if (attr.Cpu > level)
                        continue;

                    // Create delegate for this handler
                    var handler = (OpHandler)Delegate.CreateDelegate(typeof(OpHandler), method);

                    // Create OpcodeInfo for expansion
                    var info = new OpcodeInfo(
                        attr.Mask,
                        attr.Match,
                        attr.Mnemonic ?? "",
                        attr.Cpu,
                        attr.BaseCycles,
                        (ushort)attr.SourceEA,
                        (ushort)attr.DestEA,
                        handler
                    );

                    // Expand this opcode pattern and fill table entries
                    ExpandOpcode(table, mnemonics, opcodeInfos, info);
                }
            }

            // Apply 68060 instruction removals: replace removed opcodes with
            // exception-generating handlers. These instructions exist on 68040
            // but were removed from the 68060 silicon.
            if (level >= CpuLevel.M68060)
            {
                Apply68060Removals(table, mnemonics);
            }
        }

        /// <summary>
        /// Expands a single opcode pattern (mask/match) into all matching table entries.
        /// Uses carry-ripple algorithm to iterate through all don't-care bit combinations.
        /// </summary>
        private static void ExpandOpcode(OpHandler[] table, string[] mnemonics, OpcodeInfo[] infos, OpcodeInfo info)
        {
            ushort mask = info.Mask;
            ushort match = info.Match;

            // Carry-ripple through all don't-care bit combinations.
            // Standard submask enumeration: OR with mask forces care bits to 1,
            // adding 1 propagates carry past care bits into the next don't-care region,
            // AND with ~mask clears care bits back to 0. This correctly handles
            // non-contiguous don't-care bit regions (e.g., ADDQ mask 0xF1C0 has
            // don't-care bits at 5:0 and 11:9, separated by care bits at 8:6).
            ushort sub = 0;
            do
            {
                ushort opcode = (ushort)(match | sub);

                // Check if this opcode passes EA filtering
                if (IsValidEA(opcode, info.SourceEA, info.DestEA))
                {
                    // Check if this entry should be assigned (specificity rules)
                    if (ShouldAssign(infos[opcode], info))
                    {
                        table[opcode] = info.Handler!;
                        mnemonics[opcode] = info.Mnemonic;
                        infos[opcode] = info;
                    }
                }

                // Increment sub within don't-care bits only:
                // OR with mask sets care bits to 1, +1 carries past them,
                // AND with ~mask keeps only don't-care bits
                sub = (ushort)(((sub | mask) + 1) & ~mask);
            } while (sub != 0);
        }

        /// <summary>
        /// Check if the opcode's EA bits match the SourceEA/DestEA filters.
        /// Returns true if no filter is set (0) or if the EA mode is in the allowed set.
        /// </summary>
        private static bool IsValidEA(ushort opcode, ushort sourceEA, ushort destEA)
        {
            // Check source EA (bits 5:0)
            if (sourceEA != 0)
            {
                int mode = (opcode >> 3) & 7;
                int reg = opcode & 7;
                ushort eaBit = GetEABit(mode, reg);
                if ((sourceEA & eaBit) == 0)
                    return false;
            }

            // Check dest EA (bits 11:6, used by MOVE only)
            if (destEA != 0)
            {
                int mode = (opcode >> 6) & 7;
                int reg = (opcode >> 9) & 7;
                ushort eaBit = GetEABit(mode, reg);
                if ((destEA & eaBit) == 0)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Maps EA (mode, reg) to a ValidEA bit position.
        /// </summary>
        private static ushort GetEABit(int mode, int reg)
        {
            if (mode == 7)
            {
                // Mode 7 variants map to bits 7-11 based on register
                return reg switch
                {
                    0 => 1 << 7,  // AbsShort
                    1 => 1 << 8,  // AbsLong
                    2 => 1 << 9,  // PCDisp
                    3 => 1 << 10, // PCIndex
                    4 => 1 << 11, // Immediate
                    _ => 0        // Invalid
                };
            }
            else
            {
                // Modes 0-6 map directly to bits 0-6
                return (ushort)(1 << mode);
            }
        }

        /// <summary>
        /// Determine if a new opcode info should replace the current table entry.
        /// More specific masks (fewer don't-care bits) win.
        /// </summary>
        private static bool ShouldAssign(OpcodeInfo current, OpcodeInfo candidate)
        {
            // Count specificity (number of 1 bits in mask = number of specified bits)
            int currentSpecificity = CountBits(current.Mask);
            int candidateSpecificity = CountBits(candidate.Mask);

            // Higher mask specificity wins
            if (candidateSpecificity != currentSpecificity)
                return candidateSpecificity > currentSpecificity;

            // Same specificity: higher CPU level wins (more specific override)
            return candidate.Cpu >= current.Cpu;
        }

        /// <summary>
        /// Count the number of 1 bits in a value.
        /// </summary>
        private static int CountBits(ushort value)
        {
            int count = 0;
            while (value != 0)
            {
                count++;
                value &= (ushort)(value - 1); // Clear lowest set bit
            }
            return count;
        }

        /// <summary>
        /// Apply 68060 instruction removals. These instructions exist on the 68040
        /// but are removed from the 68060 and must generate the appropriate exception.
        /// Removed integer instructions → vector 61 (UnimplementedInteger).
        /// </summary>
        private static void Apply68060Removals(OpHandler[] table, string[] mnemonics)
        {
            // MOVEP: removed on 68060. 4 variants, each with mask 0xF1F8.
            OverwriteByMaskMatch(table, mnemonics, 0xF1F8, 0x0108, Instructions.Op060UnimplInteger, "MOVEP*");
            OverwriteByMaskMatch(table, mnemonics, 0xF1F8, 0x0148, Instructions.Op060UnimplInteger, "MOVEP*");
            OverwriteByMaskMatch(table, mnemonics, 0xF1F8, 0x0188, Instructions.Op060UnimplInteger, "MOVEP*");
            OverwriteByMaskMatch(table, mnemonics, 0xF1F8, 0x01C8, Instructions.Op060UnimplInteger, "MOVEP*");

            // PTEST: line F, vector 11 (M68060 User's Manual, section 8.2.4).
            OverwriteByMaskMatch(table, mnemonics, 0xFFD8, 0xF548, Instructions.Op060NoPtest, "PTEST*");

            // CAS2.W: fixed opcode 0x0CFC
            table[0x0CFC] = Instructions.Op060UnimplInteger;
            mnemonics[0x0CFC] = "CAS2.W*";

            // CAS2.L: fixed opcode 0x0EFC
            table[0x0EFC] = Instructions.Op060UnimplInteger;
            mnemonics[0x0EFC] = "CAS2.L*";

            // CHK2/CMP2: mask 0xF9C0, match 0x00C0 (3 sizes: byte 0x00C0, word 0x02C0, long 0x04C0)
            OverwriteByMaskMatch(table, mnemonics, 0xFFC0, 0x00C0, Instructions.Op060UnimplInteger, "CHK2/CMP2*");
            OverwriteByMaskMatch(table, mnemonics, 0xFFC0, 0x02C0, Instructions.Op060UnimplInteger, "CHK2/CMP2*");
            OverwriteByMaskMatch(table, mnemonics, 0xFFC0, 0x04C0, Instructions.Op060UnimplInteger, "CHK2/CMP2*");
        }

        /// <summary>
        /// Overwrite all dispatch table entries matching mask/match with the given handler.
        /// Uses the same carry-ripple algorithm as ExpandOpcode.
        /// </summary>
        private static void OverwriteByMaskMatch(OpHandler[] table, string[] mnemonics,
            ushort mask, ushort match, OpHandler handler, string mnemonic)
        {
            ushort sub = 0;
            do
            {
                ushort opcode = (ushort)(match | sub);
                // Only overwrite if the current entry is not already ILLEGAL
                // (the removed instruction must have been valid on 68040)
                if (table[opcode] != Instructions.OpILLEGAL)
                {
                    table[opcode] = handler;
                    mnemonics[opcode] = mnemonic;
                }
                sub = (ushort)(((sub | mask) + 1) & ~mask);
            } while (sub != 0);
        }

        /// <summary>
        /// Internal structure to track opcode info during table building.
        /// </summary>
        private readonly struct OpcodeInfo
        {
            public readonly ushort Mask;
            public readonly ushort Match;
            public readonly string Mnemonic;
            public readonly CpuLevel Cpu;
            public readonly int BaseCycles;
            public readonly ushort SourceEA;
            public readonly ushort DestEA;
            public readonly OpHandler? Handler;

            public OpcodeInfo(ushort mask, ushort match, string mnemonic, CpuLevel cpu,
                            int baseCycles, ushort sourceEA, ushort destEA, OpHandler? handler)
            {
                Mask = mask;
                Match = match;
                Mnemonic = mnemonic;
                Cpu = cpu;
                BaseCycles = baseCycles;
                SourceEA = sourceEA;
                DestEA = destEA;
                Handler = handler;
            }
        }
    }
}
