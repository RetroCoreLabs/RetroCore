// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Reflection;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Two-level dispatch table for PowerPC instructions.
/// Level 1: primary opcode (bits 0-5, 64 entries)
/// Level 2: extended opcode (varies by primary - up to 1024 entries)
/// </summary>
internal static class DispatchTable
{
    // Primary opcodes that use extended opcode dispatch
    // Opcode 4: AltiVec (VX/VA/VXR forms, XO bits 21-30 or 26-30)
    // Opcode 19: XL-form (BCLR, CRAND, etc., XO bits 21-30)
    // Opcode 31: X/XO-form (integer ops, XO bits 21-30 or 22-30)
    // Opcode 59: A-form FPU single (XO bits 26-30)
    // Opcode 63: X/A-form FPU double (XO bits 21-30 or 26-30)

    private static readonly OpHandler _illegal = Instructions.OpILLEGAL;

    /// <summary>
    /// Primary dispatch table (64 entries, indexed by bits 0-5).
    /// For simple opcodes (D-form, I-form), this handler runs directly.
    /// For complex opcodes (31, 19, 63, etc.), this dispatches to secondary.
    /// </summary>
    public static OpHandler[] Primary = null!;

    /// <summary>Secondary tables for extended-opcode primaries.</summary>
    public static OpHandler[] Secondary4 = null!;   // AltiVec: 2048 entries (11-bit XO)
    public static OpHandler[] Secondary19 = null!;  // XL-form: 1024 entries (10-bit XO)
    public static OpHandler[] Secondary31 = null!;  // X/XO-form: 1024 entries (10-bit XO)
    public static OpHandler[] Secondary59 = null!;  // FPU single: 32 entries (5-bit XO)
    public static OpHandler[] Secondary63_10 = null!; // FPU double X-form: 1024 entries
    public static OpHandler[] Secondary63_5 = null!;  // FPU double A-form: 32 entries

    /// <summary>
    /// Build dispatch tables from [Opcode] attributes via reflection.
    /// </summary>
    public static void Build(CpuLevel level)
    {
        Primary = new OpHandler[64];
        Secondary4 = new OpHandler[2048];
        Secondary19 = new OpHandler[1024];
        Secondary31 = new OpHandler[1024];
        Secondary59 = new OpHandler[32];
        Secondary63_10 = new OpHandler[1024];
        Secondary63_5 = new OpHandler[32];

        // Fill with illegal
        Array.Fill(Primary, _illegal);
        Array.Fill(Secondary4, _illegal);
        Array.Fill(Secondary19, _illegal);
        Array.Fill(Secondary31, _illegal);
        Array.Fill(Secondary59, _illegal);
        Array.Fill(Secondary63_10, _illegal);
        Array.Fill(Secondary63_5, _illegal);

        // Set primary dispatchers for extended-opcode groups
        Primary[4] = DispatchOpcode4;
        Primary[19] = DispatchOpcode19;
        Primary[31] = DispatchOpcode31;
        Primary[59] = DispatchOpcode59;
        Primary[63] = DispatchOpcode63;

        // Scan all [Opcode] attributes
        var methods = typeof(Instructions).GetMethods(
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        for (int i = 0; i < methods.Length; i++)
        {
            var attrs = methods[i].GetCustomAttributes<OpcodeAttribute>(false);
            foreach (var attr in attrs)
            {
                if (attr.Cpu > level) continue;

                var handler = (OpHandler)Delegate.CreateDelegate(typeof(OpHandler), methods[i]);
                Register(attr, handler);
            }
        }
    }

    private static void Register(OpcodeAttribute attr, OpHandler handler)
    {
        int primary = attr.PrimaryOpcode;
        int xo = attr.ExtendedOpcode;

        if (xo < 0)
        {
            // No extended opcode - direct primary dispatch
            Primary[primary] = handler;
            return;
        }

        switch (primary)
        {
            case 4:
                // AltiVec: use 11-bit XO (bits 21-31 minus Rc)
                if (attr.ExtendedBits == 5)
                {
                    // VA-form: 5-bit XO at bits 26-30
                    // Map all 64 possible upper bit combos
                    for (int upper = 0; upper < 64; upper++)
                        Secondary4[(upper << 5) | xo] = handler;
                }
                else
                {
                    Secondary4[xo & 0x7FF] = handler;
                }
                break;

            case 19:
                Secondary19[xo & 0x3FF] = handler;
                break;

            case 31:
                if (attr.ExtendedBits == 9)
                {
                    // XO-form: 9-bit XO. Map both OE=0 and OE=1 variants
                    Secondary31[xo & 0x1FF] = handler;
                    Secondary31[(xo & 0x1FF) | 0x200] = handler;
                }
                else
                {
                    Secondary31[xo & 0x3FF] = handler;
                }
                break;

            case 59:
                Secondary59[xo & 0x1F] = handler;
                break;

            case 63:
                if (attr.ExtendedBits == 5)
                {
                    Secondary63_5[xo & 0x1F] = handler;
                }
                else
                {
                    Secondary63_10[xo & 0x3FF] = handler;
                }
                break;
        }
    }

    // ── Secondary dispatchers (called from Primary table) ──────────────────

    private static void DispatchOpcode4(ref CpuState cpu, uint instr)
    {
        int xo = (int)((instr >> 1) & 0x7FF); // 11-bit
        Secondary4[xo](ref cpu, instr);
    }

    private static void DispatchOpcode19(ref CpuState cpu, uint instr)
    {
        int xo = (int)((instr >> 1) & 0x3FF);
        Secondary19[xo](ref cpu, instr);
    }

    private static void DispatchOpcode31(ref CpuState cpu, uint instr)
    {
        int xo = (int)((instr >> 1) & 0x3FF);
        Secondary31[xo](ref cpu, instr);
    }

    private static void DispatchOpcode59(ref CpuState cpu, uint instr)
    {
        int xo = (int)((instr >> 1) & 0x1F);
        Secondary59[xo](ref cpu, instr);
    }

    private static void DispatchOpcode63(ref CpuState cpu, uint instr)
    {
        // Try 10-bit XO first (X-form), then 5-bit (A-form)
        int xo10 = (int)((instr >> 1) & 0x3FF);
        if (Secondary63_10[xo10] != _illegal)
        {
            Secondary63_10[xo10](ref cpu, instr);
            return;
        }
        int xo5 = (int)((instr >> 1) & 0x1F);
        Secondary63_5[xo5](ref cpu, instr);
    }
}
