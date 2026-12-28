//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Which integer unit's cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns.
/// </summary>
/// <remarks>
/// The machine picks the model for the part on its board. The cost returned is in
/// processor clocks, so a machine that advances its device scheduler by it keeps
/// emulated time in step with the real chip.
/// </remarks>
public enum SparcTimingModel
{
    /// <summary>
    /// Every instruction and every trap entry costs one clock. No integer unit
    /// takes its timing from this; it is what machines without a documented
    /// cycle table use.
    /// </summary>
    OneCyclePerInstruction = 0,

    /// <summary>
    /// LSI Logic L64801 integer unit (SPARCstation 1 and 1+), from its data sheet.
    /// </summary>
    L64801 = 1,

    /// <summary>
    /// Cypress CY7C601 integer unit (SPARCstation 2), from its data sheet.
    /// </summary>
    CY7C601 = 2,

    /// <summary>
    /// The integer unit of the TI TMS390S10 microSPARC (SPARCstation LX and Classic), from the
    /// microSPARC Reference Guide section 2.0.
    /// </summary>
    MicroSparc = 3,

    /// <summary>
    /// The microSPARC-II (SPARCstation 4 and 5), from the microSPARC-II User's Manual
    /// (<see cref="MicroSparc2Timing"/>).
    /// </summary>
    MicroSparc2 = 4,
}

/// <summary>
/// Cycle costs of the LSI Logic L64801 integer unit.
/// </summary>
/// <remarks>
/// <para><b>Sources</b></para>
/// Two copies of the same LSI Logic data:
///  - L64801 Integer Unit data sheet, chapter 2, Table 2.2 "L64801 Instruction Set"
///    (sheet pages 2-18 to 2-20) with its footnotes, and the functional waveforms
///    (pages 2-31 to 2-43).
///  - The L64801 sheet bound into the SPARCstation 1 Programmer's Model (Sun, June 1989),
///    "Instruction Execution Times" (PDF page 31).
/// <para><b>Costs</b></para>
/// With memory that answers without wait states:
///  - load word, halfword or byte 2; load double 3.
///  - store word, halfword or byte 3; store double 4.
///  - atomic load-store (LDSTUB) 4.
///  - JMPL and RETT 2.
///  - branch taken 1, branch untaken 2.
///  - Ticc taken 4, Ticc untaken 1.
///  - floating-point operate 2, plus the FPU's own time.
///  - all other instructions 1.
/// <para><b>Footnotes applied</b></para>
///  - A load other than load double costs one more cycle when the next instruction
///    uses the loaded register (Table 2.2 note 4).
///  - A load double costs one more cycle when the next instruction uses its second
///    register (note 2).
///  - Notes 3 and 4 on the branch rows add one cycle when the delay instruction is
///    annulled. That cycle is the annulled slot, which <see cref="SPARCCpu.ExecuteOne"/>
///    already returns as one step of one cycle, so it is not added here again.
/// <para><b>Choices the sheet does not settle</b></para>
///  - Only a taken Ticc has a trap cost in the table (4). The trap sequence of section 2.5
///    is the same for every trap, so every trap entry (an interrupt, a window trap, an
///    access fault) is charged 4. Not measured.
///  - A store whose data register is the register the previous load wrote is counted as
///    using it (note 4 says "used by the instruction immediately following").
///  - The FPU's time (FHOLD, the "Cf" in "2 + Cf") is not modelled; FPops cost the IU's 2.
///  - Floating-point loads and stores are costed like their integer forms, as the
///    waveforms in figures 2.8 to 2.13 show them with the same cycles.
///  - Memory wait states (MHOLD from a cache miss or slow memory) are the machine's to add.
/// </remarks>
internal static class L64801Timing
{
    /// <summary>
    /// Cycles for a trap entry: the table's cost of a taken Ticc.
    /// </summary>
    internal const int TrapEntryCycles = 4;

    /// <summary>
    /// Cost of each format 3 memory instruction (op = 3), indexed by op3.
    /// A zero entry is an op3 the L64801 does not run as a memory instruction.
    /// </summary>
    private static readonly byte[] s_memoryCycles = BuildMemoryCycles();

    /// <summary>
    /// Cycles the instruction just executed took, and the load-use state for the next one.
    /// </summary>
    /// <param name="cpu">
    /// CPU state after the instruction ran.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <returns>
    /// Processor clocks.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The instruction ran without a trap but the table has no cost for it.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Cost(ref CpuState cpu, uint instr)
    {
        int loadUse = cpu.LoadUseReg;
        cpu.LoadUseReg = 0;

        if (cpu.TrapEntered != 0) return TrapEntryCycles;

        // A trap with ET clear put the CPU in error mode (SPARC V8 7.3): the instruction did not
        // complete and nothing runs after it, so the step is charged like every halted step,
        // one clock (ExecuteOne). Its table row does not apply, and may not exist.
        if (cpu.HaltedFlag != 0) return 1;

        int op = (int)(instr >> 30);
        int cycles;
        switch (op)
        {
            case 1:
                // CALL
                return 1;

            case 0:
                {
                    int op2 = FieldExtract.Op2(instr);
                    int cond = FieldExtract.Cond(instr);
                    // A branch does not change the condition codes, so they still say
                    // whether it was taken.
                    if (op2 == 2) return ConditionCodes.EvaluateICC(ref cpu, cond) ? 1 : 2;
                    if (op2 == 6) return ConditionCodes.EvaluateFCC(ref cpu, cond) ? 1 : 2;
                    // SETHI. UNIMP and CBccc trap and never reach here.
                    return 1;
                }

            case 2:
                {
                    int op3 = FieldExtract.Op3(instr);
                    if (op3 == 0x38 || op3 == 0x39) cycles = 2;        // JMPL, RETT
                    else if (op3 == 0x34 || op3 == 0x35) cycles = 2;   // FPop1, FPop2
                    else cycles = 1;                                    // a taken Ticc trapped above
                    if (loadUse != 0 && ReadsRs(op3) && UsesRegister(instr, loadUse)) cycles++;
                    return cycles;
                }

            default:
                {
                    int op3 = FieldExtract.Op3(instr);
                    cycles = s_memoryCycles[op3];
                    if (cycles == 0)
                        throw new InvalidOperationException(
                            $"L64801 timing: no cycle count for memory op3 0x{op3:X2} (instruction 0x{instr:X8})");
                    if (loadUse != 0)
                    {
                        bool used = UsesRegister(instr, loadUse);
                        // Integer stores also read rd (and rd + 1 for STD) as their data.
                        if (!used && IsIntegerStore(op3))
                        {
                            int rd = FieldExtract.RD(instr);
                            used = rd == loadUse || (IsDoubleStore(op3) && (rd | 1) == loadUse);
                        }
                        if (used) cycles++;
                    }

                    // Note 4: a load other than load double; note 2: the second word of a load double.
                    int dest = FieldExtract.RD(instr);
                    if (IsSingleIntegerLoad(op3)) cpu.LoadUseReg = dest;
                    else if (op3 == 0x03 || op3 == 0x13) cpu.LoadUseReg = dest | 1;
                    return cycles;
                }
        }
    }

    /// <summary>
    /// <c>true</c> when the format 3 ALU instruction reads integer registers rs1 and rs2.
    /// RDY / RDPSR / RDWIM / RDTBR and the FPU and coprocessor operates do not.
    /// </summary>
    /// <param name="op3">
    /// The instruction's op3 field.
    /// </param>
    /// <returns>
    /// Whether the load-use check applies.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool ReadsRs(int op3)
    {
        return !(op3 >= 0x28 && op3 <= 0x2B) && !(op3 >= 0x34 && op3 <= 0x37);
    }

    /// <summary>
    /// <c>true</c> when rs1, or rs2 when the i bit is 0, names <paramref name="reg"/>.
    /// </summary>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <param name="reg">
    /// The register number, 1 to 31.
    /// </param>
    /// <returns>
    /// Whether the instruction reads that register as a source.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool UsesRegister(uint instr, int reg)
    {
        if (FieldExtract.RS1(instr) == reg) return true;
        return FieldExtract.I(instr) == 0 && FieldExtract.RS2(instr) == reg;
    }

    /// <summary>
    /// LD, LDUB, LDUH, LDSB, LDSH and their alternate-space forms.
    /// </summary>
    /// <param name="op3">
    /// The instruction's op3 field.
    /// </param>
    /// <returns>
    /// Whether <paramref name="op3"/> is one of them.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsSingleIntegerLoad(int op3)
    {
        int b = op3 & 0x0F;
        return op3 < 0x20 && (b == 0x00 || b == 0x01 || b == 0x02 || b == 0x09 || b == 0x0A);
    }

    /// <summary>
    /// ST, STB, STH, STD and their alternate-space forms.
    /// </summary>
    /// <param name="op3">
    /// The instruction's op3 field.
    /// </param>
    /// <returns>
    /// Whether <paramref name="op3"/> is one of them.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsIntegerStore(int op3)
    {
        int b = op3 & 0x0F;
        return op3 < 0x20 && b >= 0x04 && b <= 0x07;
    }

    /// <summary>
    /// STD and STDA.
    /// </summary>
    /// <param name="op3">
    /// The instruction's op3 field.
    /// </param>
    /// <returns>
    /// Whether <paramref name="op3"/> is one of them.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsDoubleStore(int op3)
    {
        return op3 == 0x07 || op3 == 0x17;
    }

    /// <summary>
    /// Fill the memory-instruction table from Table 2.2 and the waveforms.
    /// </summary>
    /// <returns>
    /// The 64-entry table, indexed by op3.
    /// </returns>
    private static byte[] BuildMemoryCycles()
    {
        byte[] t = new byte[64];
        // Integer forms; the alternate-space form (op3 + 0x10) costs the same (Table 2.2).
        for (int alt = 0; alt <= 0x10; alt += 0x10)
        {
            t[0x00 + alt] = 2;   // LD
            t[0x01 + alt] = 2;   // LDUB
            t[0x02 + alt] = 2;   // LDUH
            t[0x03 + alt] = 3;   // LDD
            t[0x04 + alt] = 3;   // ST
            t[0x05 + alt] = 3;   // STB
            t[0x06 + alt] = 3;   // STH
            t[0x07 + alt] = 4;   // STD
            t[0x09 + alt] = 2;   // LDSB
            t[0x0A + alt] = 2;   // LDSH
            t[0x0D + alt] = 4;   // LDSTUB
            t[0x0F + alt] = 4;   // SWAP: "Atomic Load and Store 4" (Programmer's Model)
        }
        // Floating-point loads and stores (figures 2.8, 2.9, 2.12, 2.13).
        t[0x20] = 2;   // LDF
        t[0x21] = 2;   // LDFSR
        t[0x23] = 3;   // LDDF
        t[0x24] = 3;   // STF
        t[0x25] = 3;   // STFSR
        t[0x26] = 4;   // STDFQ: a store double
        t[0x27] = 4;   // STDF
        return t;
    }
}

/// <summary>
/// Cycle costs of the Cypress CY7C601 integer unit.
/// </summary>
/// <remarks>
/// <para><b>Source</b></para>
/// Cypress SPARC RISC User's Guide, CY7C601 Architecture, Table 2-17 "SPARC Instruction Set"
/// (pages 2-30 and 2-31), and chapter 3 "Pipeline Operation": Table 3-1, "Register Load
/// Interlocks" with figure 3-5, and "Delayed Branch Instructions" with figures 3-6 and 3-7.
/// <para><b>Costs</b></para>
/// With memory that answers without wait states:
///  - load word, halfword or byte 2; load double 3 (also the floating-point and coprocessor forms).
///  - store word, halfword or byte 3; store double 4; store FSR or CSR 3; store queue 4.
///  - LDSTUB and SWAP 4.
///  - JMPL and RETT 2.
///  - Bicc, FBfcc, CBccc and CALL 1, taken or not. The table notes "assumes delay slot is
///    filled with a useful instruction", and chapter 3 says branches "(whether taken or
///    untaken) occur without causing any delays in the pipeline".
///  - Ticc 1, 4 if taken.
///  - FPop and CPop 1 to launch.
///  - all other instructions 1.
/// <para><b>Interlock</b></para>
/// "When a Load is followed by an instruction which reads the contents of that register the
/// CY7C601 automatically generates a 1-cycle delay" (Register Load Interlocks, figure 3-5).
/// A store reads its data register, so a store of the loaded register counts as reading it.
/// <para><b>Choices the sheet does not settle</b></para>
///  - For a load double the sheet does not say which of the two registers interlocks. The
///    second word arrives last, so only a use of rd + 1 is charged, as the L64801 sheet
///    states for its part (its Table 2.2 note 2). Not measured on a CY7C601.
///  - Only a taken Ticc has a trap cost (4). Every other trap entry (an interrupt, a window
///    trap, an access fault) is charged the same 4. Not measured.
///  - The annulled delay slot after a branch is the one cycle <see cref="SPARCCpu.ExecuteOne"/>
///    already returns for it (figure 3-7 shows it as a slot in the pipeline).
///  - Floating-point loads are not counted for the interlock, since they write the FPU's
///    registers, not the integer unit's; the FPU's own time (CY7C608 and its FPU chip) is
///    not counted.
///  - Memory wait states (MHOLD from a cache miss or slow memory) are the machine's to add.
/// </remarks>
internal static class Cy7C601Timing
{
    /// <summary>
    /// Cycles for a trap entry: the table's cost of a taken Ticc.
    /// </summary>
    internal const int TrapEntryCycles = 4;

    /// <summary>
    /// Cost of each format 3 memory instruction (op = 3), indexed by op3.
    /// A zero entry is an op3 Table 2-17 does not list.
    /// </summary>
    private static readonly byte[] s_memoryCycles = BuildMemoryCycles();

    /// <summary>
    /// Cycles the instruction just executed took, and the load-use state for the next one.
    /// </summary>
    /// <param name="cpu">
    /// CPU state after the instruction ran.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <returns>
    /// Processor clocks.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The instruction ran without a trap but the table has no cost for it.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Cost(ref CpuState cpu, uint instr)
    {
        int loadUse = cpu.LoadUseReg;
        cpu.LoadUseReg = 0;

        if (cpu.TrapEntered != 0) return TrapEntryCycles;

        // A trap with ET clear put the CPU in error mode (SPARC V8 7.3): the instruction did not
        // complete and nothing runs after it, so the step is charged like every halted step,
        // one clock (ExecuteOne). Its table row does not apply, and may not exist.
        if (cpu.HaltedFlag != 0) return 1;

        int op = (int)(instr >> 30);
        int cycles;
        switch (op)
        {
            case 1:
                // CALL
                return 1;

            case 0:
                // Bicc, FBfcc and CBccc cost 1 taken or not; SETHI 1. UNIMP traps above.
                return 1;

            case 2:
                {
                    int op3 = FieldExtract.Op3(instr);
                    if (op3 == 0x38 || op3 == 0x39) cycles = 2;   // JMPL, RETT
                    else cycles = 1;                               // ALU, FPop/CPop launch; a taken Ticc trapped above
                    if (loadUse != 0 && L64801Timing.ReadsRs(op3) && L64801Timing.UsesRegister(instr, loadUse)) cycles++;
                    return cycles;
                }

            default:
                {
                    int op3 = FieldExtract.Op3(instr);
                    cycles = s_memoryCycles[op3];
                    if (cycles == 0)
                        throw new InvalidOperationException(
                            $"CY7C601 timing: no cycle count for memory op3 0x{op3:X2} (instruction 0x{instr:X8})");
                    if (loadUse != 0)
                    {
                        bool used = L64801Timing.UsesRegister(instr, loadUse);
                        // Integer stores also read rd (and rd + 1 for STD) as their data.
                        if (!used && L64801Timing.IsIntegerStore(op3))
                        {
                            int rd = FieldExtract.RD(instr);
                            used = rd == loadUse || (L64801Timing.IsDoubleStore(op3) && (rd | 1) == loadUse);
                        }
                        if (used) cycles++;
                    }

                    // A single load interlocks on rd; a load double on rd + 1 (see the remarks).
                    int dest = FieldExtract.RD(instr);
                    if (L64801Timing.IsSingleIntegerLoad(op3)) cpu.LoadUseReg = dest;
                    else if (op3 == 0x03 || op3 == 0x13) cpu.LoadUseReg = dest | 1;
                    return cycles;
                }
        }
    }

    /// <summary>
    /// Fill the memory-instruction table from Table 2-17.
    /// </summary>
    /// <returns>
    /// The 64-entry table, indexed by op3.
    /// </returns>
    private static byte[] BuildMemoryCycles()
    {
        byte[] t = new byte[64];
        // Integer forms; the alternate-space form (op3 + 0x10) costs the same (Table 2-17).
        for (int alt = 0; alt <= 0x10; alt += 0x10)
        {
            t[0x00 + alt] = 2;   // LD
            t[0x01 + alt] = 2;   // LDUB
            t[0x02 + alt] = 2;   // LDUH
            t[0x03 + alt] = 3;   // LDD
            t[0x04 + alt] = 3;   // ST
            t[0x05 + alt] = 3;   // STB
            t[0x06 + alt] = 3;   // STH
            t[0x07 + alt] = 4;   // STD
            t[0x09 + alt] = 2;   // LDSB
            t[0x0A + alt] = 2;   // LDSH
            t[0x0D + alt] = 4;   // LDSTUB
            t[0x0F + alt] = 4;   // SWAP
        }
        t[0x20] = 2;   // LDF
        t[0x21] = 2;   // LDFSR
        t[0x23] = 3;   // LDDF
        t[0x24] = 3;   // STF
        t[0x25] = 3;   // STFSR
        t[0x26] = 4;   // STDFQ
        t[0x27] = 4;   // STDF
        t[0x30] = 2;   // LDC
        t[0x31] = 2;   // LDCSR
        t[0x33] = 3;   // LDDC
        t[0x34] = 3;   // STC
        t[0x35] = 3;   // STCSR
        t[0x36] = 4;   // STDCQ
        t[0x37] = 4;   // STDC
        return t;
    }
}

/// <summary>
/// Cycle costs of the TI TMS390S10 microSPARC integer unit.
/// </summary>
/// <remarks>
/// <para><b>Source</b></para>
/// microSPARC Reference Guide (TMS390S10, revision 02, 15 December 1992; Part Two of the
/// SPARCclassic Engine OEM Technical Manual), section 2.0: Table 2.0 "Cycles per Instruction",
/// 2.0.3 memory operations, 2.0.5 integer multiply, 2.0.6 integer divide, 2.0.7 control
/// transfers, 2.0.10 interlocks.
/// <para><b>Costs</b></para>
/// With caches that hit:
///  - single loads 1; double loads 2 (2.0.3: "All load operations take 1 cycle ... except LDD").
///  - single stores 2; double stores 3 (2.0.3.2).
///  - atomic load-store (LDSTUB) 2; SWAP 2.
///  - JMPL and RETT 2.
///  - CALL and every branch 1, taken or not (2.0.7: "no penalty for taken vs. untaken branches").
///  - a taken trap 3.
///  - integer multiply 19 (2.0.5); integer divide 39, or 6 when it overflows (2.0.6).
///  - all others 1, FPops included.
/// <para><b>Interlocks (2.0.10)</b></para>
///  - Load: one cycle when the next instruction uses the loaded register as a source.
///  - Special register: the result of a read of Y, PSR, WIM or TBR cannot be bypassed to
///    the next instruction, which waits one cycle when it uses it.
/// <para><b>Choices the guide does not settle</b></para>
///  - For a load double only a use of rd + 1 is charged, as the L64801 sheet states for its
///    part (its Table 2.2 note 2): the odd word is written last (2.0.3, stage R2). Not measured.
///  - A store reads its data register, so a store of the loaded register counts as using it.
///  - Floating-point loads and stores cost the integer forms (Table 2.0 does not split them);
///    floating-point loads write the FPU's registers and are not counted for the interlock.
///  - Every trap entry (an interrupt, a window trap, an access fault) costs the taken trap's 3.
///  - The divide-by-zero trap is charged as a trap entry, not as the divide's first cycle.
/// <para><b>Not modelled</b></para>
///  - The FPU's own time (FHOLD while it is busy, 2.0.10.2 and the FPU timing table) and the
///    FCCV wait of an FBfcc.
///  - Cache misses (the pipeline holds during a line fill, 2.0.8 and 2.0.9) and slow memory.
///    Bus wait states, an SBus device's acknowledge for example, are the machine's to add.
/// </remarks>
internal static class MicroSparcTiming
{
    /// <summary>
    /// Cycles for a trap entry: Table 2.0 "Taken Trap".
    /// </summary>
    internal const int TrapEntryCycles = 3;

    /// <summary>
    /// Integer multiply (UMUL, SMUL, UMULcc, SMULcc): 2.0.5.
    /// </summary>
    private const int MultiplyCycles = 19;

    /// <summary>
    /// Integer divide (UDIV, SDIV, UDIVcc, SDIVcc): 2.0.6.
    /// </summary>
    private const int DivideCycles = 39;

    /// <summary>
    /// An integer divide that detects an overflow and stops early: 2.0.6.
    /// </summary>
    private const int DivideOverflowCycles = 6;

    /// <summary>
    /// Cost of each format 3 memory instruction (op = 3), indexed by op3.
    /// A zero entry is an op3 Table 2.0 does not cover.
    /// </summary>
    private static readonly byte[] s_memoryCycles = BuildMemoryCycles();

    /// <summary>
    /// Cycles the instruction just executed took, and the interlock state for the next one.
    /// </summary>
    /// <param name="cpu">
    /// CPU state after the instruction ran.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    /// <returns>
    /// Processor clocks.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// The instruction ran without a trap but the table has no cost for it.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Cost(ref CpuState cpu, uint instr)
    {
        int interlock = cpu.LoadUseReg;
        cpu.LoadUseReg = 0;

        if (cpu.TrapEntered != 0) return TrapEntryCycles;

        // Error mode (SPARC V8 7.3): the instruction did not complete; charged like every
        // halted step, one clock (ExecuteOne).
        if (cpu.HaltedFlag != 0) return 1;

        int op = (int)(instr >> 30);
        int cycles;
        switch (op)
        {
            case 1:
                // CALL
                return 1;

            case 0:
                // Bicc, FBfcc and SETHI cost 1, taken or not. UNIMP traps above.
                return 1;

            case 2:
                {
                    int op3 = FieldExtract.Op3(instr);
                    if (op3 == 0x38 || op3 == 0x39) cycles = 2;                     // JMPL, RETT
                    else if ((op3 & 0x2E) == 0x0A) cycles = MultiplyCycles;         // UMUL 0A, SMUL 0B, UMULcc 1A, SMULcc 1B
                    else if ((op3 & 0x2E) == 0x0E)                                  // UDIV 0E, SDIV 0F, UDIVcc 1E, SDIVcc 1F
                        cycles = cpu.DivideOverflowed != 0 ? DivideOverflowCycles : DivideCycles;
                    else cycles = 1;
                    if (interlock != 0 && L64801Timing.ReadsRs(op3) && L64801Timing.UsesRegister(instr, interlock)) cycles++;

                    // RDY, RDPSR, RDWIM, RDTBR: the next instruction cannot take the result
                    // from the bypass (2.0.10.3).
                    if (op3 >= 0x28 && op3 <= 0x2B) cpu.LoadUseReg = FieldExtract.RD(instr);
                    return cycles;
                }

            default:
                {
                    int op3 = FieldExtract.Op3(instr);
                    cycles = s_memoryCycles[op3];
                    if (cycles == 0)
                        throw new InvalidOperationException(
                            $"microSPARC timing: no cycle count for memory op3 0x{op3:X2} (instruction 0x{instr:X8})");
                    if (interlock != 0)
                    {
                        bool used = L64801Timing.UsesRegister(instr, interlock);
                        // Integer stores also read rd (and rd + 1 for STD) as their data.
                        if (!used && L64801Timing.IsIntegerStore(op3))
                        {
                            int rd = FieldExtract.RD(instr);
                            used = rd == interlock || (L64801Timing.IsDoubleStore(op3) && (rd | 1) == interlock);
                        }
                        if (used) cycles++;
                    }

                    // A single load interlocks on rd; a load double on rd + 1 (see the remarks).
                    int dest = FieldExtract.RD(instr);
                    if (L64801Timing.IsSingleIntegerLoad(op3)) cpu.LoadUseReg = dest;
                    else if (op3 == 0x03 || op3 == 0x13) cpu.LoadUseReg = dest | 1;
                    return cycles;
                }
        }
    }

    /// <summary>
    /// Fill the memory-instruction table from Table 2.0.
    /// </summary>
    /// <returns>
    /// The 64-entry table, indexed by op3.
    /// </returns>
    private static byte[] BuildMemoryCycles()
    {
        byte[] t = new byte[64];
        // Integer forms; the alternate-space form (op3 + 0x10) costs the same.
        for (int alt = 0; alt <= 0x10; alt += 0x10)
        {
            t[0x00 + alt] = 1;   // LD
            t[0x01 + alt] = 1;   // LDUB
            t[0x02 + alt] = 1;   // LDUH
            t[0x03 + alt] = 2;   // LDD
            t[0x04 + alt] = 2;   // ST
            t[0x05 + alt] = 2;   // STB
            t[0x06 + alt] = 2;   // STH
            t[0x07 + alt] = 3;   // STD
            t[0x09 + alt] = 1;   // LDSB
            t[0x0A + alt] = 1;   // LDSH
            t[0x0D + alt] = 2;   // LDSTUB
            t[0x0F + alt] = 2;   // SWAP
        }
        t[0x20] = 1;   // LDF
        t[0x21] = 1;   // LDFSR
        t[0x23] = 2;   // LDDF
        t[0x24] = 2;   // STF
        t[0x25] = 2;   // STFSR
        t[0x26] = 3;   // STDFQ
        t[0x27] = 3;   // STDF
        // The microSPARC has no coprocessor: LDC, STC and the rest trap (cp_disabled) and are
        // charged as a trap entry above.
        return t;
    }
}
