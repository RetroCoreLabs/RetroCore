//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Two-level dispatch table for SPARC instructions.
/// Level 1: op field (bits 31-30, 4 entries)
/// Level 2: op3/op2 (6 bits = 64 entries per op=10 and op=11, 8 entries for op=00)
///
/// SPARC instruction dispatch:
/// op=00: Format 2 (branches, SETHI) - dispatched by op2 (3 bits, 8 entries)
/// op=01: Format 1 (CALL) - direct handler, no secondary dispatch
/// op=10: Format 3a (ALU) - dispatched by op3 (6 bits, 64 entries)
/// op=11: Format 3b (Memory) - dispatched by op3 (6 bits, 64 entries)
/// </summary>
internal static class DispatchTable
{
    private static readonly OpHandler _illegal = Instructions.OpILLEGAL;

    /// <summary>Primary dispatch table (4 entries, indexed by bits 31-30).</summary>
    public static OpHandler[] Primary = null!;

    /// <summary>Secondary table for op=00 (Format 2): 8 entries indexed by op2.</summary>
    public static OpHandler[] Format2 = null!;

    /// <summary>Secondary table for op=10 (ALU): 64 entries indexed by op3.</summary>
    public static OpHandler[] ALU = null!;

    /// <summary>Secondary table for op=11 (Memory): 64 entries indexed by op3.</summary>
    public static OpHandler[] Memory = null!;

    /// <summary>
    /// Build dispatch tables from [Opcode] attributes via reflection.
    /// </summary>
    public static void Build(CpuLevel level)
    {
        Primary = new OpHandler[4];
        Format2 = new OpHandler[8];
        ALU = new OpHandler[64];
        Memory = new OpHandler[64];

        // Fill with illegal
        Array.Fill(Primary, _illegal);
        Array.Fill(Format2, _illegal);
        Array.Fill(ALU, _illegal);
        Array.Fill(Memory, _illegal);

        // Set primary dispatchers
        Primary[0] = DispatchFormat2;    // op=00: branches, SETHI
        Primary[1] = Instructions.OpCALL; // op=01: CALL (direct, no secondary)
        Primary[2] = DispatchALU;        // op=10: ALU instructions
        Primary[3] = DispatchMemory;     // op=11: Memory instructions

        // Scan all [Opcode] attributes - register in two passes:
        // Pass 1: base-level handlers (CpuLevel.MB86900)
        // Pass 2: higher-level handlers (override base handlers for the target level)
        // This ensures v9 handlers always override v7/v8 handlers at the same op3 slot.
        MethodInfo[] methods = typeof(Instructions).GetMethods(
            BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);

        // Pass 1: register base-level handlers only
        for (int i = 0; i < methods.Length; i++)
        {
            object[] attrs = methods[i].GetCustomAttributes(typeof(OpcodeAttribute), false);
            for (int j = 0; j < attrs.Length; j++)
            {
                OpcodeAttribute attr = (OpcodeAttribute)attrs[j];
                if (attr.Cpu > level) continue;
                if (attr.Cpu != CpuLevel.MB86900) continue; // Base level only

                OpHandler handler = (OpHandler)Delegate.CreateDelegate(typeof(OpHandler), methods[i]);
                Register(attr, handler);
            }
        }

        // Pass 2: register higher-level handlers (overrides)
        for (int i = 0; i < methods.Length; i++)
        {
            object[] attrs = methods[i].GetCustomAttributes(typeof(OpcodeAttribute), false);
            for (int j = 0; j < attrs.Length; j++)
            {
                OpcodeAttribute attr = (OpcodeAttribute)attrs[j];
                if (attr.Cpu > level) continue;
                if (attr.Cpu == CpuLevel.MB86900) continue; // Already registered

                OpHandler handler = (OpHandler)Delegate.CreateDelegate(typeof(OpHandler), methods[i]);
                Register(attr, handler);
            }
        }
    }

    private static void Register(OpcodeAttribute attr, OpHandler handler)
    {
        int op = attr.Op;
        int op3 = attr.Op3;

        if (op3 < 0)
        {
            // Direct primary dispatch (e.g., CALL)
            return;
        }

        switch (op)
        {
            case 0:
                // Format 2: op2 field (3 bits)
                Format2[op3 & 0x7] = handler;
                break;

            case 2:
                // ALU: op3 field (6 bits)
                ALU[op3 & 0x3F] = handler;
                break;

            case 3:
                // Memory: op3 field (6 bits)
                Memory[op3 & 0x3F] = handler;
                break;
        }
    }

    // ── Secondary dispatchers ────────────────────────────────────────

    private static void DispatchFormat2(ref CpuState cpu, uint instr)
    {
        int op2 = FieldExtract.Op2(instr);
        Format2[op2](ref cpu, instr);
    }

    private static void DispatchALU(ref CpuState cpu, uint instr)
    {
        int op3 = FieldExtract.Op3(instr);
        ALU[op3](ref cpu, instr);
    }

    private static void DispatchMemory(ref CpuState cpu, uint instr)
    {
        int op3 = FieldExtract.Op3(instr);
        Memory[op3](ref cpu, instr);
    }
}
