// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Evaluates the 16 condition codes (0-15) used by Bcc, DBcc, Scc instructions.
    /// Reads from individual flag fields (Musashi-style) in CpuState.
    /// </summary>
    internal static class ConditionCodes
    {
        /// <summary>
        /// Evaluate condition code from 4-bit code (bits 11:8 of opcode for Bcc/Scc,
        /// bits 11:8 for DBcc).
        /// </summary>
        internal static bool Evaluate(ref CpuState cpu, int condition)
        {
            switch (condition & 0xF)
            {
                case 0x0: // T — True (always)
                    return true;

                case 0x1: // F — False (never)
                    return false;

                case 0x2: // HI — Higher (C=0 AND Z=0)
                    return (cpu.CFlag & 0x100) == 0 && cpu.NotZFlag != 0;

                case 0x3: // LS — Lower or Same (C=1 OR Z=1)
                    return (cpu.CFlag & 0x100) != 0 || cpu.NotZFlag == 0;

                case 0x4: // CC/HS — Carry Clear (C=0)
                    return (cpu.CFlag & 0x100) == 0;

                case 0x5: // CS/LO — Carry Set (C=1)
                    return (cpu.CFlag & 0x100) != 0;

                case 0x6: // NE — Not Equal (Z=0)
                    return cpu.NotZFlag != 0;

                case 0x7: // EQ — Equal (Z=1)
                    return cpu.NotZFlag == 0;

                case 0x8: // VC — Overflow Clear (V=0)
                    return (cpu.VFlag & 0x80) == 0;

                case 0x9: // VS — Overflow Set (V=1)
                    return (cpu.VFlag & 0x80) != 0;

                case 0xA: // PL — Plus (N=0)
                    return (cpu.NFlag & 0x80) == 0;

                case 0xB: // MI — Minus (N=1)
                    return (cpu.NFlag & 0x80) != 0;

                case 0xC: // GE — Greater or Equal (N=V)
                {
                    // N and V are both stored with meaningful bit at bit 7
                    int n = (cpu.NFlag >> 7) & 1;
                    int v = (cpu.VFlag >> 7) & 1;
                    return n == v;
                }

                case 0xD: // LT — Less Than (N!=V)
                {
                    int n = (cpu.NFlag >> 7) & 1;
                    int v = (cpu.VFlag >> 7) & 1;
                    return n != v;
                }

                case 0xE: // GT — Greater Than (N=V AND Z=0)
                {
                    int n = (cpu.NFlag >> 7) & 1;
                    int v = (cpu.VFlag >> 7) & 1;
                    return n == v && cpu.NotZFlag != 0;
                }

                case 0xF: // LE — Less or Equal (N!=V OR Z=1)
                {
                    int n = (cpu.NFlag >> 7) & 1;
                    int v = (cpu.VFlag >> 7) & 1;
                    return n != v || cpu.NotZFlag == 0;
                }

                default:
                    return false; // Unreachable due to & 0xF
            }
        }

        /// <summary>
        /// Returns the mnemonic suffix for a condition code (e.g., "HI", "LS", "CC").
        /// </summary>
        internal static string GetMnemonic(int condition)
        {
            switch (condition & 0xF)
            {
                case 0x0: return "T";
                case 0x1: return "F";
                case 0x2: return "HI";
                case 0x3: return "LS";
                case 0x4: return "CC";
                case 0x5: return "CS";
                case 0x6: return "NE";
                case 0x7: return "EQ";
                case 0x8: return "VC";
                case 0x9: return "VS";
                case 0xA: return "PL";
                case 0xB: return "MI";
                case 0xC: return "GE";
                case 0xD: return "LT";
                case 0xE: return "GT";
                case 0xF: return "LE";
                default: return "??";
            }
        }
    }
}
