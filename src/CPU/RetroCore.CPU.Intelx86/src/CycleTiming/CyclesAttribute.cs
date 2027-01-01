//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// The clock-cycle cost of one instruction handler on one CPU type, written next to the
    /// handler's code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every number in a label is a count of clock cycles of that CPU's own clock (an 8086 at
    /// 4.77 MHz and a 486 at 33 MHz each count their own ticks): the figure Intel prints in the
    /// "Clocks" column of the instruction set reference. -1 in any field means "not given".
    /// </para>
    /// <para>
    /// Example, on the handler for ADD r/m8,r8 (opcode 00):
    /// </para>
    /// <code>
    /// [Cycles(CpuLevel.Intel8086, Reg = 0, Mem = 0, Source = "TODO")]
    /// [Cycles(CpuLevel.Intel80286, Reg = 0, Mem = 0, Source = "TODO")]
    /// </code>
    /// <para>
    /// This reads: on an 8086, 3 clocks when both operands are registers, and 16 clocks plus the
    /// address cost when one is in memory; on an 80286, 2, and 7 plus the address cost. The
    /// 80186 has no label in this example, so it would use the 8086 one; the 80386 and 80486
    /// use the 80286 one.
    /// </para>
    /// <para>
    /// A handler carries one label per CPU type. A CPU without a label of its own uses the label
    /// of the nearest older CPU (the 8088 uses the 8086 label, the 80386 the 80286 label), and an
    /// instruction with no label at all costs <see cref="CycleLabels.FallbackCycles"/>. The labels
    /// are read once, when the CPU is created (<see cref="CycleLabels.Build"/>), into flat arrays;
    /// the instruction loop does one array read per instruction, as before.
    /// </para>
    /// <para>
    /// What the instruction loop (<c>Cpu8086.ExecuteOne</c>) adds on top of a label, on the
    /// 8086, 8088, 80186 and 80286:
    ///  - the effective-address cost of a memory operand (<see cref="CycleTables.EaFor"/>).
    ///  - the cost of a segment-override prefix (<see cref="CycleTables.OverrideCostFor"/>).
    ///  - a fixed instruction-fetch cost per instruction (<see cref="CycleTables.PrefetchBaseFor"/>
    ///    and <see cref="CycleTables.PrefetchPerByteFor"/>), tuned against test data, not taken
    ///    from a manual.
    /// So on those CPUs a label holds the instruction's own cost WITHOUT those three, as their
    /// manuals print it ("+EA").
    /// </para>
    /// <para>
    /// On the 80386 and 80486 the loop adds none of the three (all are zero there), because
    /// those manuals print the WHOLE memory-form cost, address included, and count the
    /// instruction as already fetched (80386 PRM 17.2.2.3; i486 PRM 26.2.2.3, p. 26-11). Their
    /// labels were copied from those manuals on 2026-11-09, each with the page line it came from
    /// in <see cref="Source"/>.
    /// </para>
    /// <para>
    /// <see cref="Taken"/> is charged: a branch handler that goes to its target sets
    /// <see cref="CpuState8086.BranchTaken"/> and the instruction loop then charges Taken instead
    /// of <see cref="Reg"/>. A REP-prefixed string instruction is charged <see cref="Repeated"/>
    /// plus its repetitions times <see cref="PerRepeat"/>. The other parts that vary at run time
    /// (<see cref="PerBit"/>, <see cref="Protected"/>) can be written but are not charged yet
    /// (BUGS.md "Intel x86, the run-time parts of a cycle count are not charged").
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class CyclesAttribute : Attribute
    {
        /// <summary>
        /// Creates a label for one CPU type.
        /// </summary>
        /// <param name="cpu">
        /// The CPU type the counts are for.
        /// </param>
        public CyclesAttribute(CpuLevel cpu)
        {
            Cpu = cpu;
        }

        /// <summary>
        /// Gets the CPU type the counts are for.
        /// </summary>
        /// <remarks>
        /// The label also serves every newer CPU that has no label of its own on this handler.
        /// The 8088 shares the 8086 label and the 80188 the 80186 label, because Intel prints one
        /// table for each pair (their slower 8-bit bus is not part of these numbers).
        /// </remarks>
        public CpuLevel Cpu { get; }

        /// <summary>
        /// Gets or sets the ModR/M reg field (0 to 7) this label is for, on a group handler whose
        /// sub-operation is chosen by that field (0x80-0x83, 0xF6, 0xF7, 0xFF); -1 on any other
        /// handler.
        /// </summary>
        /// <remarks>
        /// Example: opcode F7 with reg field 4 is MUL r/m16 and with 6 it is DIV r/m16, so the F7
        /// handler carries one label per CPU for each sub-operation: <c>SubOp = 4</c>,
        /// <c>SubOp = 6</c> and so on. A handler with any SubOp label is costed only through its
        /// SubOp labels; a sub-operation without one costs
        /// <see cref="CycleLabels.FallbackCycles"/>.
        /// </remarks>
        public int SubOp { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles with register operands, or with no operand at all; for
        /// a conditional jump or loop, the cycles when it is NOT taken (the taken cost goes in
        /// <see cref="Taken"/>). -1 means not given.
        /// </summary>
        /// <remarks>
        /// This is the number left of the slash in Intel's "Clocks" column ("2/7" means Reg = 2
        /// and Mem = 7), or the only number when there is no slash. When both Reg and
        /// <see cref="Mem"/> are -1 the label counts as missing and the instruction costs
        /// <see cref="CycleLabels.FallbackCycles"/>.
        /// </remarks>
        public int Reg { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles with a memory operand. -1 means the same as
        /// <see cref="Reg"/> (an instruction without a memory form, such as MOV r16,imm16).
        /// </summary>
        /// <remarks>
        /// The number right of the slash in Intel's "Clocks" column. On the 8086, 8088, 80186
        /// and 80286 it is WITHOUT the effective-address cost, as those manuals print it ("+EA"),
        /// and the loop adds that cost. On the 80386 and 80486 it is the whole cost, address
        /// included, as those manuals print it, and the loop adds nothing.
        /// </remarks>
        public int Mem { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles of a conditional jump, JCXZ or LOOP when it IS taken (the
        /// branch goes to its target). -1 means not given.
        /// </summary>
        /// <remarks>
        /// Charged when the handler sets <see cref="CpuState8086.BranchTaken"/>: the conditional
        /// jumps (70-7F and 0F 80-8F), JCXZ, LOOP, LOOPE, LOOPNE and INTO. A label without a
        /// Taken count costs its <see cref="Reg"/> count when taken. The 80386 and 80486 manuals
        /// write a taken branch as "7+m", where m is the number of parts (bytes, displacement,
        /// immediate) of the instruction at the target; that part is not charged (BUGS.md "Intel
        /// x86, the run-time parts of a cycle count are not charged").
        /// </remarks>
        public int Taken { get; set; } = -1;

        /// <summary>
        /// Gets or sets the start cost of the instruction with a REP, REPE or REPNE prefix (the
        /// string instructions MOVS, STOS, LODS, CMPS, SCAS, INS and OUTS). -1 means not given.
        /// </summary>
        /// <remarks>
        /// Intel prints a repeated string instruction as a start cost plus a cost per repetition,
        /// "5+4*CX" for REP MOVS on the 80286 (80286 PRM 1987, page B-92): Repeated = 5 and
        /// <see cref="PerRepeat"/> = 4. The start cost is not the plain form's
        /// <see cref="Reg"/> (MOVS alone is 5 on the 80286 but 7 on the 80386, whose REP MOVS
        /// starts at 5). Charged when both Repeated and PerRepeat are given and a REP prefix is
        /// present; otherwise the instruction is charged its plain cost once, whatever CX holds.
        /// </remarks>
        public int Repeated { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles of each repetition of a REP-prefixed string instruction,
        /// on top of <see cref="Repeated"/>. -1 means not given.
        /// </summary>
        /// <remarks>
        /// The number after the plus in Intel's "5+4*CX". The repetitions counted are the ones
        /// done (<see cref="CpuState8086.RepeatCount"/>): CX for REP, and the manuals' "N" for
        /// REPE and REPNE, which stop early.
        /// </remarks>
        public int PerRepeat { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles of a REP-prefixed string instruction whose count is 0.
        /// -1 means <see cref="Repeated"/>.
        /// </summary>
        /// <remarks>
        /// The 80486 gives its own figure for a count of 0 ("C = 0: 5", i486 PRM 1992, Appendix
        /// E, page E-10).
        /// </remarks>
        public int RepeatedNone { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles of a REP-prefixed string instruction whose count is 1.
        /// -1 means <see cref="Repeated"/> plus <see cref="PerRepeat"/>.
        /// </summary>
        /// <remarks>
        /// The 80486 gives its own figure for REP MOVS with a count of 1 ("C = 1: 13", i486 PRM
        /// 1992, Appendix E, page E-10).
        /// </remarks>
        public int RepeatedOnce { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles of each bit position of a shift or rotate by CL or by an
        /// immediate count, on top of <see cref="Reg"/> or <see cref="Mem"/>. -1 means not given.
        /// </summary>
        /// <remarks>
        /// Intel writes this as "8+4/bit" (8086 SHL r16,CL): Reg = 8, PerBit = 4. Written but not
        /// charged yet: today a shift is charged as if it moved one position.
        /// </remarks>
        public int PerBit { get; set; } = -1;

        /// <summary>
        /// Gets or sets the clock cycles in protected mode, where the manual gives a different
        /// figure from the real-mode one in <see cref="Reg"/>. -1 means the same as real mode.
        /// </summary>
        /// <remarks>
        /// Intel's "pm=" entries, e.g. a far JMP or a segment-register load, which in protected
        /// mode has to read a descriptor. Written but not charged yet: today the real-mode figure
        /// is charged in both modes.
        /// </remarks>
        public int Protected { get; set; } = -1;

        /// <summary>
        /// Gets or sets where the numbers come from: the manual and its section or page for a
        /// count read from a manual, otherwise one of the <see cref="CycleSource"/> notes.
        /// </summary>
        /// <remarks>
        /// The default is <see cref="CycleSource.NotChecked"/>, so a label without a Source is
        /// one whose numbers have not been checked against a manual. Every label written on
        /// 2026-11-09, when the old tables moved onto the handlers, is such a label.
        /// </remarks>
        public string Source { get; set; } = CycleSource.NotChecked;
    }

    /// <summary>
    /// Standard notes for <see cref="CyclesAttribute.Source"/> when a label does not cite a
    /// manual page.
    /// </summary>
    public static class CycleSource
    {
        /// <summary>
        /// The number came from the per-form tables this core used before the labels
        /// (<see cref="CycleTables"/>, "the published 8086 / 80186 / 80286 instruction-timing
        /// table"); the manual and page it was copied from were never written down, so it has
        /// not been checked against a manual.
        /// </summary>
        public const string NotChecked = "Not checked against a manual: copied from CycleTables, which names no page";

        /// <summary>
        /// The number was derived from the SingleStepTests 80386 test data (mean measured total
        /// minus the instruction-fetch cost this core adds), not from a manual. Some of these
        /// instructions take a data-dependent time, so the figure is a middle value.
        /// </summary>
        public const string Measured386Corpus = "Derived from the SingleStepTests 80386 data, not a manual (CycleTables.SecondaryEuFor)";
    }
}
