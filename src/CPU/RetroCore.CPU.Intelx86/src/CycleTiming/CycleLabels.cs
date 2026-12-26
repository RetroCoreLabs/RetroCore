//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Reflection;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// Turns the <see cref="CyclesAttribute"/> labels on the instruction handlers into the flat
    /// cost arrays the instruction loop reads, once per CPU.
    /// </summary>
    internal static class CycleLabels
    {
        /// <summary>
        /// The cost charged for an instruction whose handler has no label for this CPU or any
        /// older one.
        /// </summary>
        /// <remarks>
        /// Ronny's decision of 2026-11-09: a fixed number larger than 1, so a missing label does
        /// not make an instruction free. 3 is the figure the core used before the labels for an
        /// instruction it had no timing for. It is never silent: the CPU logs every handler
        /// without a label when it is created, and <c>CycleLabelTests</c> lists them and fails.
        /// </remarks>
        public const int FallbackCycles = 3;

        /// <summary>
        /// Builds the cost arrays of <paramref name="table"/> from the labels of its handlers.
        /// </summary>
        /// <param name="table">
        /// A dispatch table whose handlers are all wired.
        /// </param>
        /// <param name="level">
        /// The CPU the costs are for.
        /// </param>
        /// <returns>
        /// The names of the wired handlers that have no label for <paramref name="level"/> or an
        /// older CPU, one entry per handler (sorted), for the creation log and the tests.
        /// </returns>
        public static string[] Build(DispatchTable table, CpuLevel level)
        {
            SortedSet<string> missing = new SortedSet<string>(StringComparer.Ordinal);
            for (int op = 0; op < 256; op++)
            {
                FillRepeat(table, level, op);
                Fill(table.Primary[op], level, op, table.CostReg, table.CostMem, table.CostTaken, table.GroupCostReg, table.GroupCostMem, table.IsGroup, missing);
            }
            for (int op = 0; op < 256; op++)
            {
                Fill(table.Secondary[op], level, op, table.SecondaryCostReg, table.SecondaryCostMem, table.SecondaryCostTaken,
                    table.SecondaryGroupCostReg, table.SecondaryGroupCostMem, table.SecondaryIsGroup, missing);
            }
            string[] names = new string[missing.Count];
            missing.CopyTo(names);
            return names;
        }

        /// <summary>
        /// Finds, among the labels of one handler, the one for <paramref name="level"/>: the
        /// label of the newest CPU that is not newer than <paramref name="level"/>.
        /// </summary>
        /// <remarks>
        /// For a sub-operation (<paramref name="subOp"/> 0 to 7) a label without a SubOp counts
        /// too, as the cost of every sub-operation of the handler. That lets one CPU split a
        /// handler by its reg field while an older CPU keeps one label for all of them: the
        /// shift handlers carry one 80286 label, because the 286 manual gives every shift the
        /// same count, but one 80386 label per sub-operation, because RCL and RCR take longer
        /// there. The newest CPU wins; for the same CPU, the label for the sub-operation wins
        /// over the label for the whole handler.
        /// </remarks>
        /// <param name="labels">
        /// The handler's labels.
        /// </param>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="subOp">
        /// The ModR/M reg field for a group handler, or -1.
        /// </param>
        /// <returns>
        /// The label, or null when there is none.
        /// </returns>
        public static CyclesAttribute? Pick(object[] labels, CpuLevel level, int subOp)
        {
            CyclesAttribute? best = null;
            for (int i = 0; i < labels.Length; i++)
            {
                CyclesAttribute c = (CyclesAttribute)labels[i];
                if ((c.SubOp != subOp && c.SubOp != -1) || c.Cpu > level)
                {
                    continue;
                }
                if (best != null && c.Cpu == best.Cpu && c.SubOp == best.SubOp)
                {
                    throw new InvalidOperationException(
                        "Two cycle labels for the same CPU " + c.Cpu + " and sub-operation " + c.SubOp + ".");
                }
                if (best == null || c.Cpu > best.Cpu || (c.Cpu == best.Cpu && c.SubOp == subOp))
                {
                    best = c;
                }
            }
            return best;
        }

        /// <summary>
        /// Tells whether the handler has a label written for exactly <paramref name="level"/>
        /// (the 8088 counts the 8086 label as its own, since Intel prints one table for both).
        /// </summary>
        /// <param name="handler">
        /// The handler.
        /// </param>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <returns>
        /// True when every form of the handler has its own label for the CPU.
        /// </returns>
        public static bool HasOwnLabel(OpHandler handler, CpuLevel level)
        {
            object[] labels = handler.Method.GetCustomAttributes(typeof(CyclesAttribute), false);
            // The later 486 DX counts the 486 label as its own: Intel's 1992 tables are the 486 DX's.
            CpuLevel own = level == CpuLevel.Intel8088 ? CpuLevel.Intel8086
                : level == CpuLevel.Intel80486DX ? CpuLevel.Intel80486
                : level;
            for (int i = 0; i < labels.Length; i++)
            {
                if (((CyclesAttribute)labels[i]).Cpu == own)
                {
                    return true;
                }
            }
            return false;
        }

        private static void Fill(OpHandler handler, CpuLevel level, int op, int[] reg, int[] mem, int[] taken,
            int[] groupReg, int[] groupMem, bool[] isGroup, SortedSet<string> missing)
        {
            MethodInfo method = handler.Method;
            if (method.Name == nameof(DispatchTable.OpInvalid) || method.Name == nameof(DispatchTable.OpTwoByteEscape))
            {
                // No instruction: an invalid opcode is charged the fallback, and the 0x0F escape's
                // cost is the second byte's (the loop reads the Secondary arrays for it).
                reg[op] = FallbackCycles;
                mem[op] = FallbackCycles;
                taken[op] = FallbackCycles;
                return;
            }
            object[] labels = method.GetCustomAttributes(typeof(CyclesAttribute), false);
            // A group for THIS CPU only when a label that applies to it (its own or an older
            // CPU's) carries a sub-operation: the shift handlers are split by reg field from
            // the 80386 on, and stay one cost on the 8086 to 80286.
            bool group = false;
            for (int i = 0; i < labels.Length; i++)
            {
                CyclesAttribute c = (CyclesAttribute)labels[i];
                if (c.SubOp >= 0 && c.Cpu <= level)
                {
                    group = true;
                }
            }
            isGroup[op] = group;
            if (group)
            {
                for (int r = 0; r < 8; r++)
                {
                    CyclesAttribute? c = Pick(labels, level, r);
                    groupReg[op * 8 + r] = RegOf(c, method, r, missing);
                    groupMem[op * 8 + r] = MemOf(c);
                }
                reg[op] = FallbackCycles;
                mem[op] = FallbackCycles;
                taken[op] = FallbackCycles;
                return;
            }
            CyclesAttribute? label = Pick(labels, level, -1);
            reg[op] = RegOf(label, method, -1, missing);
            mem[op] = MemOf(label);
            // A label without a Taken count (an instruction that never branches, or a branch
            // whose taken count is not written yet: BUGS.md "Intel x86, the run-time parts of a
            // cycle count are not charged") costs its register count when taken.
            taken[op] = label != null && label.Taken >= 0 ? label.Taken : reg[op];
        }

        /// <summary>
        /// Fills the REP cost arrays for one primary opcode from its label: -1 in
        /// <see cref="DispatchTable.RepeatStart"/> when the label gives no Repeated count.
        /// </summary>
        /// <param name="table">
        /// The dispatch table.
        /// </param>
        /// <param name="level">
        /// The CPU.
        /// </param>
        /// <param name="op">
        /// The primary opcode.
        /// </param>
        private static void FillRepeat(DispatchTable table, CpuLevel level, int op)
        {
            table.RepeatStart[op] = -1;
            object[] labels = table.Primary[op].Method.GetCustomAttributes(typeof(CyclesAttribute), false);
            CyclesAttribute? c = Pick(labels, level, -1);
            if (c == null || c.Repeated < 0 || c.PerRepeat < 0)
            {
                return;
            }
            table.RepeatStart[op] = c.Repeated;
            table.RepeatPer[op] = c.PerRepeat;
            table.RepeatNone[op] = c.RepeatedNone >= 0 ? c.RepeatedNone : c.Repeated;
            table.RepeatOnce[op] = c.RepeatedOnce >= 0 ? c.RepeatedOnce : c.Repeated + c.PerRepeat;
        }

        private static int RegOf(CyclesAttribute? c, MethodInfo method, int subOp, SortedSet<string> missing)
        {
            if (c == null || (c.Reg < 0 && c.Mem < 0))
            {
                missing.Add(subOp < 0 ? method.Name : method.Name + " /" + subOp);
                return FallbackCycles;
            }
            return c.Reg >= 0 ? c.Reg : c.Mem;
        }

        private static int MemOf(CyclesAttribute? c)
        {
            if (c == null || (c.Reg < 0 && c.Mem < 0))
            {
                return FallbackCycles;
            }
            return c.Mem >= 0 ? c.Mem : c.Reg;
        }
    }
}
