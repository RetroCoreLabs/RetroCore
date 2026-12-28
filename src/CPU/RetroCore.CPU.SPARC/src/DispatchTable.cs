//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Reflection;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// The instructions of one CPU level: a handler for each value of op (bits 31-30) and the six bits
/// 24-19 together, 256 entries.
/// </summary>
/// <remarks>
/// Those six bits are op3 in format 3 (op=10, ALU; op=11, memory). In format 2 (op=00, branches and
/// SETHI) the upper three of them are op2, so eight entries in a row hold the same handler. In
/// format 1 (op=01, CALL) they belong to the displacement, and all 64 entries hold CALL. One table
/// makes one look-up and one call for each instruction, with no branch on op.
/// </remarks>
internal static class DispatchTable
{
    private const int EntryCount = 256;
    private const int EntriesPerOp = 64;
    private const int EntriesPerOp2 = 8;

    private static readonly OpHandler _illegal = Instructions.OpILLEGAL;

    /// <summary>
    /// Builds the table of one CPU level from the [Opcode] attributes.
    /// </summary>
    /// <param name="level">
    /// The CPU level.
    /// </param>
    /// <returns>
    /// The table, for one CPU: two CPUs of different levels can run side by side.
    /// </returns>
    public static OpHandler[] Build(CpuLevel level)
    {
        OpHandler[] table = new OpHandler[EntryCount];
        Array.Fill(table, _illegal);
        Array.Fill(table, Instructions.OpCALL, EntriesPerOp, EntriesPerOp);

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
                Register(table, attr, handler);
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
                Register(table, attr, handler);
            }
        }
        return table;
    }

    private static void Register(OpHandler[] table, OpcodeAttribute attr, OpHandler handler)
    {
        int op3 = attr.Op3;
        if (op3 < 0)
        {
            // CALL: no second op field.
            return;
        }

        switch (attr.Op)
        {
            case 0:
                Array.Fill(table, handler, (op3 & 0x7) * EntriesPerOp2, EntriesPerOp2);
                break;

            case 2:
            case 3:
                table[(attr.Op * EntriesPerOp) + (op3 & 0x3F)] = handler;
                break;
        }
    }

    /// <summary>
    /// Runs one instruction.
    /// </summary>
    /// <param name="table">
    /// The CPU's table.
    /// </param>
    /// <param name="cpu">
    /// The CPU state the instruction works on.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Execute(OpHandler[] table, ref CpuState cpu, uint instr)
    {
        table[(int)(((instr >> 24) & 0xC0) | ((instr >> 19) & 0x3F))](ref cpu, instr);
    }
}
