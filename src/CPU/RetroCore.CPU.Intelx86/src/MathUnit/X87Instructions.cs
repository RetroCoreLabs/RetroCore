//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common.SoftFloat;
using RetroCore.CPU.Intelx86.Decode;

namespace RetroCore.CPU.Intelx86.MathUnit
{
    /// <summary>
    /// Runs the floating-point instructions (opcodes D8 to DF, and WAIT) on the
    /// <see cref="X87MathUnit"/> fitted to the processor.
    /// </summary>
    /// <remarks>
    /// <para>The order of work in each instruction follows the rule that a memory fault must
    /// leave the math unit as it was: memory operands are read first, results are written to
    /// memory before the stack is popped, and the status word changes last.</para>
    /// <para>Exceptions: each instruction collects its exception flags; a flag is always set in
    /// the status word. An unmasked invalid-operation, zero-divide or denormal-operand exception
    /// leaves the destination unchanged (and does not pop), as Intel describes for the 387 and
    /// later. An UNMASKED overflow or underflow with a register destination writes the true
    /// result divided (overflow) or multiplied (underflow) by 2^24576 and rounded to the
    /// precision in force, C1 telling whether it rounded up; an unmasked underflow is signalled
    /// on a tiny result even when it is exact; a result still out of range after the bias (only
    /// FSCALE) gets the masked round-to-nearest response, a signed infinity or zero (i486
    /// Programmer's Reference Manual 1992, sections 16.2.5.1 and 16.2.5.2). The 24-, 53- and
    /// 64-bit roundings do this in SoftFloat
    /// (<see cref="SoftFloatState.ExtF80UnmaskedRangeExceptions"/>); FSCALE, FPREM and the
    /// transcendentals do it in their own exact packing. With a memory destination nothing is
    /// stored.</para>
    /// <para>Reporting an unmasked exception: the unit sets ES and drives FERR#. At the next
    /// waiting floating-point instruction the processor raises #MF (vector 16) when CR0.NE is 1.
    /// With NE 0 it waits there, accepting interrupts, until IGNNE# goes active (on the PC/AT the
    /// IRQ 13 handler's write to port F0h) - modelled by restarting the instruction.</para>
    /// </remarks>
    internal static class X87Instructions
    {
        /// <summary>
        /// CR0 bit 5, NE: report math errors through #MF instead of FERR#.
        /// </summary>
        private const uint Cr0Ne = 0x20u;

        /// <summary>
        /// The indefinite value: the quiet NaN the unit writes for a masked invalid operation.
        /// </summary>
        internal static readonly Float80 Indefinite = new Float80(0xFFFF, 0xC000000000000000UL);

        /// <summary>
        /// Runs one ESC instruction. EIP is past the opcode byte; the ModR/M byte is next.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        internal static void Execute(ref CpuState8086 cpu, X87MathUnit fpu)
        {
            int esc = cpu.CurrentOpcode & 7;
            DecodedModRm m = ModRm.Decode(ref cpu);
            int modrm = (m.Mod << 6) | (m.Reg << 3) | m.Rm;

            if (!IsNoWait(esc, m, modrm) && !ReportPendingError(ref cpu, fpu))
            {
                return;
            }

            if (!IsControl(esc, m, modrm))
            {
                fpu.LastInstructionOffset = cpu.InstructionStartEip;
                fpu.LastInstructionSelector = cpu.CS;
                fpu.LastOpcode = (ushort)((esc << 8) | modrm);
                if (!m.IsRegister)
                {
                    fpu.LastOperandOffset = Ea(in m);
                    fpu.LastOperandSelector = m.Segment;
                }
            }

            fpu.RaisedThisInstruction = 0;
            if (m.IsRegister)
            {
                ExecuteRegister(ref cpu, fpu, esc, m.Reg, m.Rm, modrm);
            }
            else
            {
                ExecuteMemory(ref cpu, fpu, esc, in m);
            }
            ushort unmaskedRaised = (ushort)(fpu.RaisedThisInstruction & ~fpu.ControlWord & X87MathUnit.ExceptionBits);
            if (unmaskedRaised != 0 && ReportsErrorAtOnce(esc, in m, modrm, unmaskedRaised))
            {
                fpu.UpdateErrorLine();
            }
        }

        /// <summary>
        /// Whether an unmasked exception raised by this instruction drives FERR# at once, or only
        /// when the next floating-point instruction is reached.
        /// </summary>
        /// <param name="esc">
        /// The low three bits of the ESC byte.
        /// </param>
        /// <param name="m">
        /// The decoded ModR/M.
        /// </param>
        /// <param name="modrm">
        /// The ModR/M byte.
        /// </param>
        /// <param name="unmaskedRaised">
        /// The unmasked exception bits the instruction raised.
        /// </param>
        /// <returns>
        /// True when FERR# goes active at the end of this instruction.
        /// </returns>
        /// <remarks>
        /// i486 DX data sheet (October 1992), section 7.2.14: FERR# is driven at the time of the
        /// error for (1) a stack fault, invalid operation or denormal operand on the
        /// transcendental instructions, integer arithmetic, FSQRT, FSCALE, FPREM(1), FXTRACT, FBLD
        /// and FBSTP, and (2) any exception on a store. Every other exception (basic arithmetic,
        /// loads, compares, control) drives FERR# only when the next floating-point instruction is
        /// reached.
        /// </remarks>
        private static bool ReportsErrorAtOnce(int esc, in DecodedModRm m, int modrm, ushort unmaskedRaised)
        {
            bool invalidOrDenormal = (unmaskedRaised & (X87MathUnit.SwInvalid | X87MathUnit.SwDenormal)) != 0;
            if (!m.IsRegister)
            {
                int reg = m.Reg;
                bool store = (esc == 1 && (reg == 2 || reg == 3))
                    || (esc == 3 && (reg == 2 || reg == 3 || reg == 7))
                    || (esc == 5 && (reg == 2 || reg == 3))
                    || (esc == 7 && (reg == 2 || reg == 3 || reg == 6 || reg == 7));
                if (store)
                {
                    return true;
                }
                bool integerArithmetic = (esc == 2 || esc == 6) && reg != 2 && reg != 3;
                bool fbld = esc == 7 && reg == 4;
                return invalidOrDenormal && (integerArithmetic || fbld);
            }
            // D9 F0-FF: the transcendental instructions, FXTRACT, FPREM1, FPREM, FSQRT, FSCALE
            // (FDECSTP F6, FINCSTP F7 and FRNDINT FC are not in the list).
            bool listed = esc == 1 && modrm >= 0xF0 && modrm != 0xF6 && modrm != 0xF7 && modrm != 0xFC;
            return invalidOrDenormal && listed;
        }

        /// <summary>
        /// WAIT (9Bh) with a math unit fitted: reports a pending unmasked exception.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        internal static void Wait(ref CpuState8086 cpu, X87MathUnit fpu)
        {
            ReportPendingError(ref cpu, fpu);
        }

        /// <summary>
        /// Before a waiting instruction: if an unmasked exception is pending, raise #MF (CR0.NE
        /// set) or wait for IGNNE# (NE clear).
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <returns>
        /// True when the instruction goes on; false when it stopped (fault raised, or waiting).
        /// </returns>
        private static bool ReportPendingError(ref CpuState8086 cpu, X87MathUnit fpu)
        {
            // An error deferred by the previous instruction drives FERR# now that a
            // floating-point instruction is reached (ReportsErrorAtOnce).
            fpu.UpdateErrorLine();
            if ((fpu.Status & X87MathUnit.SwErrorSummary) == 0)
            {
                return true;
            }
            if ((cpu.CR0 & Cr0Ne) != 0)
            {
                cpu.EIP = cpu.InstructionStartEip;   // a fault: the saved CS:IP is this instruction
                MemoryAccess.DropFetchBlock(ref cpu);
                Instructions.Instructions.RaiseFault(ref cpu, 16, 0, false);
                return false;
            }
            if (fpu.IgnoreNumericError)
            {
                return true;
            }
            // Frozen until IGNNE# goes active: run the instruction again after the next
            // interrupt chance. No single-step trap, as the instruction did not complete.
            cpu.EIP = cpu.InstructionStartEip;
            MemoryAccess.DropFetchBlock(ref cpu);
            cpu.FaultRaisedThisInstruction = true;
            return false;
        }

        /// <summary>
        /// The instructions that do not wait for, nor report, a pending error: FNINIT, FNCLEX,
        /// FNSTSW, FNSTCW, FNSTENV, FNSAVE, and the 8087 leftovers FENI, FDISI and FSETPM.
        /// </summary>
        /// <param name="esc">
        /// The low three bits of the ESC byte.
        /// </param>
        /// <param name="m">
        /// The decoded ModR/M.
        /// </param>
        /// <param name="modrm">
        /// The ModR/M byte.
        /// </param>
        /// <returns>
        /// True for a no-wait instruction.
        /// </returns>
        private static bool IsNoWait(int esc, in DecodedModRm m, int modrm)
        {
            if (m.IsRegister)
            {
                return (esc == 3 && modrm >= 0xE0 && modrm <= 0xE4) || (esc == 7 && modrm == 0xE0);
            }
            return (esc == 1 && (m.Reg == 6 || m.Reg == 7)) || (esc == 5 && (m.Reg == 6 || m.Reg == 7));
        }

        /// <summary>
        /// The control instructions, which do not change the instruction and operand pointers:
        /// FINIT, FCLEX, FLDCW, FSTCW, FSTSW, FSTENV, FLDENV, FSAVE, FRSTOR, FENI, FDISI, FSETPM.
        /// </summary>
        /// <param name="esc">
        /// The low three bits of the ESC byte.
        /// </param>
        /// <param name="m">
        /// The decoded ModR/M.
        /// </param>
        /// <param name="modrm">
        /// The ModR/M byte.
        /// </param>
        /// <returns>
        /// True for a control instruction.
        /// </returns>
        private static bool IsControl(int esc, in DecodedModRm m, int modrm)
        {
            if (m.IsRegister)
            {
                return (esc == 3 && modrm >= 0xE0 && modrm <= 0xE4) || (esc == 7 && modrm == 0xE0);
            }
            return (esc == 1 && m.Reg >= 4) || (esc == 5 && (m.Reg == 4 || m.Reg == 6 || m.Reg == 7));
        }

        // ── Register forms ─────────────────────────────────────────────

        /// <summary>
        /// Runs a register-form instruction (ModR/M mod = 3).
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="esc">
        /// The low three bits of the ESC byte.
        /// </param>
        /// <param name="reg">
        /// The ModR/M reg field.
        /// </param>
        /// <param name="i">
        /// The ModR/M rm field: the stack register ST(i).
        /// </param>
        /// <param name="modrm">
        /// The whole ModR/M byte.
        /// </param>
        private static void ExecuteRegister(ref CpuState8086 cpu, X87MathUnit fpu, int esc, int reg, int i, int modrm)
        {
            switch (esc)
            {
                case 0:
                    // D8: ST(0) = ST(0) op ST(i); FCOM, FCOMP.
                    if (reg == 2 || reg == 3)
                    {
                        CompareStack(fpu, i, signaling: true, pops: reg == 3 ? 1 : 0);
                        Charge(ref cpu, X87Clocks.Compare);
                        return;
                    }
                    ArithStack(fpu, reg, 0, i, reversedForm: false, pop: false);
                    Charge(ref cpu, X87Clocks.ForArith(reg, 0, (fpu.ControlWord >> 8) & 3));
                    return;
                case 1:
                    ExecuteD9Register(ref cpu, fpu, reg, i, modrm);
                    return;
                case 2:
                    if (modrm == 0xE9)
                    {
                        CompareStack(fpu, 1, signaling: false, pops: 2);   // FUCOMPP
                        Charge(ref cpu, X87Clocks.Compare);
                        return;
                    }
                    Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                    return;
                case 3:
                    if (modrm == 0xE2)
                    {
                        fpu.ClearExceptions();   // FNCLEX
                        Charge(ref cpu, X87Clocks.Fclex);
                        return;
                    }
                    if (modrm == 0xE3)
                    {
                        fpu.Initialize();   // FNINIT
                        Charge(ref cpu, X87Clocks.Finit);
                        return;
                    }
                    if (modrm == 0xE0 || modrm == 0xE1 || modrm == 0xE4)
                    {
                        // FENI, FDISI (8087 interrupt mask) and FSETPM (80287 protected mode):
                        // the 387 and later do nothing with them.
                        Charge(ref cpu, X87Clocks.Fnop);
                        return;
                    }
                    Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                    return;
                case 4:
                    // DC: ST(i) = ST(i) op ST(0), with the reversed meaning of SUB/SUBR and DIV/DIVR.
                    if (reg == 2 || reg == 3)
                    {
                        CompareStack(fpu, i, signaling: true, pops: reg == 3 ? 1 : 0);   // aliases of D8 D0/D8
                        Charge(ref cpu, X87Clocks.Compare);
                        return;
                    }
                    ArithStack(fpu, reg, i, 0, reversedForm: true, pop: false);
                    Charge(ref cpu, X87Clocks.ForArith(reg, 0, (fpu.ControlWord >> 8) & 3));
                    return;
                case 5:
                    switch (reg)
                    {
                        case 0:
                            fpu.Free(i);   // FFREE ST(i)
                            SetC1(fpu, false);
                            Charge(ref cpu, X87Clocks.Ffree);
                            return;
                        case 1:
                            Exchange(fpu, i);   // alias of D9 C8+i
                            Charge(ref cpu, X87Clocks.Fxch);
                            return;
                        case 2:
                            StoreStack(fpu, i, pop: false);   // FST ST(i)
                            Charge(ref cpu, X87Clocks.FstRegister);
                            return;
                        case 3:
                            StoreStack(fpu, i, pop: true);   // FSTP ST(i)
                            Charge(ref cpu, X87Clocks.FstRegister);
                            return;
                        case 4:
                            CompareStack(fpu, i, signaling: false, pops: 0);   // FUCOM
                            Charge(ref cpu, X87Clocks.Compare);
                            return;
                        case 5:
                            CompareStack(fpu, i, signaling: false, pops: 1);   // FUCOMP
                            Charge(ref cpu, X87Clocks.Compare);
                            return;
                        default:
                            Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                            return;
                    }
                case 6:
                    // DE: the popping forms.
                    if (reg == 2)
                    {
                        CompareStack(fpu, i, signaling: true, pops: 1);   // alias of D8 D8+i
                        Charge(ref cpu, X87Clocks.Compare);
                        return;
                    }
                    if (reg == 3)
                    {
                        if (i == 1)
                        {
                            CompareStack(fpu, 1, signaling: true, pops: 2);   // FCOMPP
                            Charge(ref cpu, X87Clocks.Compare);
                            return;
                        }
                        Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                        return;
                    }
                    ArithStack(fpu, reg, i, 0, reversedForm: true, pop: true);
                    Charge(ref cpu, X87Clocks.ForArith(reg, 0, (fpu.ControlWord >> 8) & 3));
                    return;
                default:
                    // DF
                    if (modrm == 0xE0)
                    {
                        cpu.AX = fpu.StatusWordWithTop;   // FNSTSW AX
                        Charge(ref cpu, X87Clocks.Fstsw);
                        return;
                    }
                    switch (reg)
                    {
                        case 0:
                            // FFREEP: free ST(i), then pop (an undocumented form of the 387 and later).
                            fpu.Free(i);
                            Pop(fpu);
                            Charge(ref cpu, X87Clocks.Ffree);
                            return;
                        case 1:
                            Exchange(fpu, i);
                            Charge(ref cpu, X87Clocks.Fxch);
                            return;
                        case 2:
                        case 3:
                            StoreStack(fpu, i, pop: true);
                            Charge(ref cpu, X87Clocks.FstRegister);
                            return;
                        default:
                            Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                            return;
                    }
            }
        }

        /// <summary>
        /// Runs a D9 register-form instruction: FLD ST(i), FXCH, FNOP, the one-operand
        /// instructions and the constants.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="reg">
        /// The ModR/M reg field.
        /// </param>
        /// <param name="i">
        /// The ModR/M rm field.
        /// </param>
        /// <param name="modrm">
        /// The whole ModR/M byte.
        /// </param>
        private static void ExecuteD9Register(ref CpuState8086 cpu, X87MathUnit fpu, int reg, int i, int modrm)
        {
            switch (reg)
            {
                case 0:
                    LoadStackRegister(fpu, i);   // FLD ST(i)
                    Charge(ref cpu, X87Clocks.FldRegister);
                    return;
                case 1:
                    Exchange(fpu, i);   // FXCH ST(i)
                    Charge(ref cpu, X87Clocks.Fxch);
                    return;
                case 2:
                    if (modrm == 0xD0)
                    {
                        Charge(ref cpu, X87Clocks.Fnop);   // FNOP
                        return;
                    }
                    Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                    return;
                case 3:
                    StoreStack(fpu, i, pop: true);   // FSTP1, an alias of DD D8+i
                    Charge(ref cpu, X87Clocks.FstRegister);
                    return;
            }

            switch (modrm)
            {
                case 0xE0:
                    ChangeSign(fpu, negate: true);   // FCHS
                    Charge(ref cpu, X87Clocks.Fchs);
                    return;
                case 0xE1:
                    ChangeSign(fpu, negate: false);   // FABS
                    Charge(ref cpu, X87Clocks.Fabs);
                    return;
                case 0xE4:
                    Test(fpu);   // FTST
                    Charge(ref cpu, X87Clocks.Compare);
                    return;
                case 0xE5:
                    Examine(fpu);   // FXAM
                    Charge(ref cpu, X87Clocks.Fxam);
                    return;
                case 0xE8:
                case 0xE9:
                case 0xEA:
                case 0xEB:
                case 0xEC:
                case 0xED:
                case 0xEE:
                    LoadConstant(fpu, modrm - 0xE8);   // FLD1, FLDL2T, FLDL2E, FLDPI, FLDLG2, FLDLN2, FLDZ
                    Charge(ref cpu, modrm == 0xE8 || modrm == 0xEE ? X87Clocks.FldOneZero : X87Clocks.FldConstant);
                    return;
                case 0xF0:
                    X87Transcendentals.F2xm1(fpu);
                    Charge(ref cpu, X87Clocks.F2xm1);
                    return;
                case 0xF1:
                    X87Transcendentals.Fyl2x(fpu, plusOne: false);
                    Charge(ref cpu, X87Clocks.Fyl2x);
                    return;
                case 0xF2:
                    int extraTan = X87Transcendentals.Fptan(fpu);
                    Charge(ref cpu, X87Clocks.Fptan + extraTan);
                    return;
                case 0xF3:
                    X87Transcendentals.Fpatan(fpu);
                    Charge(ref cpu, X87Clocks.Fpatan);
                    return;
                case 0xF4:
                    Extract(fpu);   // FXTRACT
                    Charge(ref cpu, X87Clocks.Fxtract);
                    return;
                case 0xF5:
                    PartialRemainder(fpu, nearest: true);   // FPREM1
                    Charge(ref cpu, X87Clocks.Fprem);
                    return;
                case 0xF6:
                    fpu.Top = (fpu.Top - 1) & 7;   // FDECSTP
                    SetC1(fpu, false);
                    Charge(ref cpu, X87Clocks.Fincstp);
                    return;
                case 0xF7:
                    fpu.Top = (fpu.Top + 1) & 7;   // FINCSTP
                    SetC1(fpu, false);
                    Charge(ref cpu, X87Clocks.Fincstp);
                    return;
                case 0xF8:
                    PartialRemainder(fpu, nearest: false);   // FPREM
                    Charge(ref cpu, X87Clocks.Fprem);
                    return;
                case 0xF9:
                    X87Transcendentals.Fyl2x(fpu, plusOne: true);   // FYL2XP1
                    Charge(ref cpu, X87Clocks.Fyl2xp1);
                    return;
                case 0xFA:
                    SquareRoot(fpu);   // FSQRT
                    Charge(ref cpu, X87Clocks.Fsqrt);
                    return;
                case 0xFB:
                    int extraSinCos = X87Transcendentals.SinCos(fpu, X87Transcendentals.SinCosKind.SinCos);   // FSINCOS
                    Charge(ref cpu, X87Clocks.Fsincos + extraSinCos);
                    return;
                case 0xFC:
                    RoundToInteger(fpu);   // FRNDINT
                    Charge(ref cpu, X87Clocks.Frndint);
                    return;
                case 0xFD:
                    ScaleByPowerOfTwo(fpu);   // FSCALE
                    Charge(ref cpu, X87Clocks.Fscale);
                    return;
                case 0xFE:
                    int extraSin = X87Transcendentals.SinCos(fpu, X87Transcendentals.SinCosKind.Sin);   // FSIN
                    Charge(ref cpu, X87Clocks.Fsin + extraSin);
                    return;
                case 0xFF:
                    int extraCos = X87Transcendentals.SinCos(fpu, X87Transcendentals.SinCosKind.Cos);   // FCOS
                    Charge(ref cpu, X87Clocks.Fsin + extraCos);
                    return;
                default:
                    Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                    return;
            }
        }

        // ── Memory forms ───────────────────────────────────────────────

        /// <summary>
        /// Runs a memory-form instruction.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="esc">
        /// The low three bits of the ESC byte.
        /// </param>
        /// <param name="m">
        /// The decoded memory operand.
        /// </param>
        private static void ExecuteMemory(ref CpuState8086 cpu, X87MathUnit fpu, int esc, in DecodedModRm m)
        {
            int reg = m.Reg;
            switch (esc)
            {
                case 0:
                case 2:
                case 4:
                case 6:
                {
                    // D8 m32real, DA m32int, DC m64real, DE m16int: ST(0) = ST(0) op operand.
                    ushort flags = 0;
                    Float80 operand;
                    if (esc == 0)
                    {
                        operand = FromReal32(ReadDword(ref cpu, in m, 0), ref flags);
                    }
                    else if (esc == 4)
                    {
                        operand = FromReal64(ReadQword(ref cpu, in m), ref flags);
                    }
                    else if (esc == 2)
                    {
                        operand = ExtF80.FromI32((int)ReadDword(ref cpu, in m, 0));
                    }
                    else
                    {
                        operand = ExtF80.FromI32((short)ReadWord(ref cpu, in m, 0));
                    }
                    bool integer = esc == 2 || esc == 6;
                    if (reg == 2 || reg == 3)
                    {
                        CompareWithOperand(fpu, operand, flags, signaling: true, pop: reg == 3);
                        Charge(ref cpu, integer ? X87Clocks.CompareInteger : X87Clocks.Compare);
                        return;
                    }
                    ArithWithOperand(fpu, reg, operand, flags);
                    Charge(ref cpu, integer ? X87Clocks.ForIntegerArith(reg, esc == 6 ? 2 : 4) : X87Clocks.ForArith(reg, esc == 0 ? 4 : 8, (fpu.ControlWord >> 8) & 3));
                    return;
                }
                case 1:
                    ExecuteD9Memory(ref cpu, fpu, in m);
                    return;
                case 3:
                    switch (reg)
                    {
                        case 0:
                            LoadValue(fpu, ExtF80.FromI32((int)ReadDword(ref cpu, in m, 0)), 0);   // FILD m32int
                            Charge(ref cpu, X87Clocks.FildFor(4));
                            return;
                        case 2:
                        case 3:
                            StoreInteger(ref cpu, fpu, in m, 4, pop: reg == 3);   // FIST(P) m32int
                            Charge(ref cpu, X87Clocks.FistFor(4, reg == 3));
                            return;
                        case 5:
                        {
                            Float80 value = ReadExtended(ref cpu, in m);   // FLD m80real: no exception from the format
                            LoadValue(fpu, value, 0);
                            Charge(ref cpu, X87Clocks.FldExtended);
                            return;
                        }
                        case 7:
                            StoreExtended(ref cpu, fpu, in m);   // FSTP m80real
                            Charge(ref cpu, X87Clocks.FstpExtended);
                            return;
                        default:
                            Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                            return;
                    }
                case 5:
                    switch (reg)
                    {
                        case 0:
                        {
                            ushort flags = 0;
                            Float80 value = FromReal64(ReadQword(ref cpu, in m), ref flags);   // FLD m64real
                            LoadValue(fpu, value, flags);
                            Charge(ref cpu, X87Clocks.FldReal);
                            return;
                        }
                        case 2:
                        case 3:
                            StoreReal(ref cpu, fpu, in m, eightBytes: true, pop: reg == 3);   // FST(P) m64real
                            Charge(ref cpu, X87Clocks.FstRealFor(true));
                            return;
                        case 4:
                            Restore(ref cpu, fpu, in m);   // FRSTOR
                            Charge(ref cpu, X87Clocks.ForMode(cpu.Pmode && !cpu.Vm, X87Clocks.FrstorReal, X87Clocks.Frstor));
                            return;
                        case 6:
                            Save(ref cpu, fpu, in m);   // FNSAVE
                            Charge(ref cpu, X87Clocks.ForMode(cpu.Pmode && !cpu.Vm, X87Clocks.FsaveReal, X87Clocks.Fsave));
                            return;
                        case 7:
                            WriteWord(ref cpu, in m, 0, fpu.StatusWordWithTop);   // FNSTSW m16
                            Charge(ref cpu, X87Clocks.Fstsw);
                            return;
                        default:
                            Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                            return;
                    }
                default:
                    // DF
                    switch (reg)
                    {
                        case 0:
                            LoadValue(fpu, ExtF80.FromI32((short)ReadWord(ref cpu, in m, 0)), 0);   // FILD m16int
                            Charge(ref cpu, X87Clocks.FildFor(2));
                            return;
                        case 2:
                        case 3:
                            StoreInteger(ref cpu, fpu, in m, 2, pop: reg == 3);   // FIST(P) m16int
                            Charge(ref cpu, X87Clocks.FistFor(2, reg == 3));
                            return;
                        case 4:
                            LoadValue(fpu, ExtF80.FromI64(ReadPackedBcd(ref cpu, in m)), 0);   // FBLD
                            Charge(ref cpu, X87Clocks.Fbld);
                            return;
                        case 5:
                            LoadValue(fpu, ExtF80.FromI64((long)ReadQword(ref cpu, in m)), 0);   // FILD m64int
                            Charge(ref cpu, X87Clocks.FildFor(8));
                            return;
                        case 6:
                            StorePackedBcd(ref cpu, fpu, in m);   // FBSTP
                            Charge(ref cpu, X87Clocks.Fbstp);
                            return;
                        case 7:
                            StoreInteger(ref cpu, fpu, in m, 8, pop: true);   // FISTP m64int
                            Charge(ref cpu, X87Clocks.FistFor(8, true));
                            return;
                        default:
                            Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                            return;
                    }
            }
        }

        /// <summary>
        /// Runs a D9 memory-form instruction: FLD/FST/FSTP m32real, FLDENV, FLDCW, FNSTENV,
        /// FNSTCW.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The decoded memory operand.
        /// </param>
        private static void ExecuteD9Memory(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            switch (m.Reg)
            {
                case 0:
                {
                    ushort flags = 0;
                    Float80 value = FromReal32(ReadDword(ref cpu, in m, 0), ref flags);   // FLD m32real
                    LoadValue(fpu, value, flags);
                    Charge(ref cpu, X87Clocks.FldReal);
                    return;
                }
                case 2:
                case 3:
                    StoreReal(ref cpu, fpu, in m, eightBytes: false, pop: m.Reg == 3);   // FST(P) m32real
                    Charge(ref cpu, X87Clocks.FstRealFor(false));
                    return;
                case 4:
                    LoadEnvironment(ref cpu, fpu, in m);   // FLDENV
                    Charge(ref cpu, X87Clocks.ForMode(cpu.Pmode && !cpu.Vm, X87Clocks.FldenvReal, X87Clocks.Fldenv));
                    return;
                case 5:
                    fpu.ControlWord = ReadWord(ref cpu, in m, 0);   // FLDCW
                    fpu.RecomputeErrorSummary();
                    Charge(ref cpu, X87Clocks.Fldcw);
                    return;
                case 6:
                    StoreEnvironment(ref cpu, fpu, in m);   // FNSTENV
                    fpu.ControlWord |= X87MathUnit.ExceptionBits;   // then every exception is masked
                    Charge(ref cpu, X87Clocks.ForMode(cpu.Pmode && !cpu.Vm, X87Clocks.FstenvReal, X87Clocks.Fstenv));
                    return;
                case 7:
                    WriteWord(ref cpu, in m, 0, fpu.ControlWord);   // FNSTCW
                    Charge(ref cpu, X87Clocks.Fstcw);
                    return;
                default:
                    Instructions.Instructions.RaiseInvalidOpcode(ref cpu);
                    return;
            }
        }

        // ── Arithmetic ─────────────────────────────────────────────────

        /// <summary>
        /// The six two-operand operations by ModR/M reg field, for the "ST(0) = ST(0) op source"
        /// forms: 0 add, 1 multiply, 4 subtract, 5 reverse subtract, 6 divide, 7 reverse divide.
        /// </summary>
        /// <param name="reg">
        /// The reg field.
        /// </param>
        /// <param name="dest">
        /// The destination operand's value.
        /// </param>
        /// <param name="src">
        /// The source operand's value.
        /// </param>
        /// <param name="state">
        /// The SoftFloat state with the unit's rounding.
        /// </param>
        /// <returns>
        /// The rounded result.
        /// </returns>
        private static Float80 Operate(int reg, Float80 dest, Float80 src, ref SoftFloatState state)
        {
            switch (reg)
            {
                case 0:
                    return ExtF80.Add(dest, src, ref state);
                case 1:
                    return ExtF80.Mul(dest, src, ref state);
                case 4:
                    return ExtF80.Sub(dest, src, ref state);
                case 5:
                    return ExtF80.Sub(src, dest, ref state);
                case 6:
                    return ExtF80.Div(dest, src, ref state);
                default:
                    return ExtF80.Div(src, dest, ref state);
            }
        }

        /// <summary>
        /// A two-operand operation on two stack registers.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="reg">
        /// The ModR/M reg field (operation).
        /// </param>
        /// <param name="dest">
        /// The destination stack register.
        /// </param>
        /// <param name="src">
        /// The source stack register.
        /// </param>
        /// <param name="reversedForm">
        /// True for the DC and DE register forms, where reg 4/5 and 6/7 swap meaning.
        /// </param>
        /// <param name="pop">
        /// True to pop after the operation (DE).
        /// </param>
        private static void ArithStack(X87MathUnit fpu, int reg, int dest, int src, bool reversedForm, bool pop)
        {
            if (fpu.IsEmpty(dest) || fpu.IsEmpty(src))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                fpu.WriteStack(dest, Indefinite);
                if (pop)
                {
                    Pop(fpu);
                }
                return;
            }
            int op = reg;
            if (reversedForm && reg >= 4)
            {
                op = reg ^ 1;
            }
            if (Arith(fpu, op, fpu.ReadStack(dest), fpu.ReadStack(src), 0, out Float80 result))
            {
                fpu.WriteStack(dest, result);
                if (pop)
                {
                    Pop(fpu);
                }
            }
        }

        /// <summary>
        /// A two-operand operation of ST(0) with a memory operand already converted.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="reg">
        /// The ModR/M reg field (operation).
        /// </param>
        /// <param name="operand">
        /// The memory operand as an 80-bit value.
        /// </param>
        /// <param name="loadFlags">
        /// Status flags raised by the conversion of the operand.
        /// </param>
        private static void ArithWithOperand(X87MathUnit fpu, int reg, Float80 operand, ushort loadFlags)
        {
            if (fpu.IsEmpty(0))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                fpu.WriteStack(0, Indefinite);
                return;
            }
            if (Arith(fpu, reg, fpu.ReadStack(0), operand, loadFlags, out Float80 result))
            {
                fpu.WriteStack(0, result);
            }
        }

        /// <summary>
        /// Runs one rounding operation with the x87 operand checks and exception rules.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="op">
        /// The operation in the "dest op src" sense (see <see cref="Operate"/>).
        /// </param>
        /// <param name="dest">
        /// The destination operand's value.
        /// </param>
        /// <param name="src">
        /// The source operand's value.
        /// </param>
        /// <param name="extraFlags">
        /// Flags already raised by loading an operand (invalid for a signaling NaN, denormal).
        /// </param>
        /// <param name="result">
        /// The value to write when the method returns true.
        /// </param>
        /// <returns>
        /// True when the destination is to be written; false when an unmasked exception stops it.
        /// </returns>
        private static bool Arith(X87MathUnit fpu, int op, Float80 dest, Float80 src, ushort extraFlags, out Float80 result)
        {
            result = Indefinite;
            ushort flags = extraFlags;
            if (IsUnsupported(dest) || IsUnsupported(src))
            {
                flags |= X87MathUnit.SwInvalid;
                return Finish(fpu, flags, roundedUp: false, registerDestination: true);
            }
            if (!IsNaN(dest) && !IsNaN(src) && (IsDenormal(dest) || IsDenormal(src)))
            {
                flags |= X87MathUnit.SwDenormal;
            }
            if (IsUnmasked(fpu, (ushort)(flags & (X87MathUnit.SwInvalid | X87MathUnit.SwDenormal))))
            {
                return Finish(fpu, flags, roundedUp: false, registerDestination: true);
            }
            SoftFloatState state = NewState(fpu, usePrecision: true);
            result = Operate(op, dest, src, ref state);
            flags |= ToStatusFlags(state.ExceptionFlags);
            return Finish(fpu, flags, state.RoundedUp, registerDestination: true);
        }

        /// <summary>
        /// FSQRT: ST(0) = square root of ST(0), under precision control.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void SquareRoot(X87MathUnit fpu)
        {
            if (!ReadForUnary(fpu, out Float80 value))
            {
                return;
            }
            ushort flags = 0;
            if (IsUnsupported(value))
            {
                Finish(fpu, X87MathUnit.SwInvalid, false, true);
                return;
            }
            if (IsDenormal(value))
            {
                flags |= X87MathUnit.SwDenormal;
                if (IsUnmasked(fpu, flags))
                {
                    Finish(fpu, flags, false, true);
                    return;
                }
            }
            SoftFloatState state = NewState(fpu, usePrecision: true);
            Float80 result = ExtF80.Sqrt(value, ref state);
            flags |= ToStatusFlags(state.ExceptionFlags);
            if (Finish(fpu, flags, state.RoundedUp, true))
            {
                fpu.WriteStack(0, result);
            }
        }

        /// <summary>
        /// FRNDINT: rounds ST(0) to a whole number with the rounding control.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void RoundToInteger(X87MathUnit fpu)
        {
            if (!ReadForUnary(fpu, out Float80 value))
            {
                return;
            }
            ushort flags = 0;
            if (IsUnsupported(value))
            {
                Finish(fpu, X87MathUnit.SwInvalid, false, true);
                return;
            }
            if (IsDenormal(value))
            {
                flags |= X87MathUnit.SwDenormal;
                if (IsUnmasked(fpu, flags))
                {
                    Finish(fpu, flags, false, true);
                    return;
                }
            }
            SoftFloatState state = NewState(fpu, usePrecision: false);
            Float80 result = ExtF80.RoundToInt(value, state.RoundingMode, true, ref state);
            flags |= ToStatusFlags(state.ExceptionFlags);
            // C1 tells whether the value was rounded away from zero.
            bool roundedUp = (flags & X87MathUnit.SwPrecision) != 0 && MagnitudeGreater(result, value);
            if (Finish(fpu, flags, roundedUp, true))
            {
                fpu.WriteStack(0, result);
            }
        }

        /// <summary>
        /// FSCALE: ST(0) = ST(0) times 2 to the power of ST(1) chopped to a whole number.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void ScaleByPowerOfTwo(X87MathUnit fpu)
        {
            if (fpu.IsEmpty(0) || fpu.IsEmpty(1))
            {
                if (!StackUnderflow(fpu))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            Float80 x = fpu.ReadStack(0);
            Float80 y = fpu.ReadStack(1);
            ushort flags = 0;
            if (IsUnsupported(x) || IsUnsupported(y))
            {
                if (Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            if (IsNaN(x) || IsNaN(y))
            {
                SoftFloatState nanState = NewState(fpu, usePrecision: false);
                Float80 nan = ExtF80.Add(x, y, ref nanState);   // the 8086 NaN choice of the two
                if (Finish(fpu, ToStatusFlags(nanState.ExceptionFlags), false, true))
                {
                    fpu.WriteStack(0, nan);
                }
                return;
            }
            if (IsDenormal(x) || IsDenormal(y))
            {
                flags |= X87MathUnit.SwDenormal;
                if (IsUnmasked(fpu, flags))
                {
                    Finish(fpu, flags, false, true);
                    return;
                }
            }
            bool xInf = IsInfinity(x);
            bool yInf = IsInfinity(y);
            bool yNeg = (y.SignExp & 0x8000) != 0;
            if (yInf)
            {
                // 0 times 2^+inf and infinity times 2^-inf have no value.
                if ((IsZero(x) && !yNeg) || (xInf && yNeg))
                {
                    if (Finish(fpu, (ushort)(flags | X87MathUnit.SwInvalid), false, true))
                    {
                        fpu.WriteStack(0, Indefinite);
                    }
                    return;
                }
                Float80 r = IsZero(x) || xInf
                    ? x
                    : (yNeg ? new Float80((ushort)(x.SignExp & 0x8000), 0) : new Float80((ushort)((x.SignExp & 0x8000) | 0x7FFF), 0x8000000000000000UL));
                if (Finish(fpu, flags, false, true))
                {
                    fpu.WriteStack(0, r);
                }
                return;
            }
            if (IsZero(x) || xInf)
            {
                if (Finish(fpu, flags, false, true))
                {
                    fpu.WriteStack(0, x);
                }
                return;
            }
            // The power: ST(1) chopped toward zero, clamped far enough out that the result has
            // overflowed or underflowed past rounding either way.
            SoftFloatState chop = NewState(fpu, usePrecision: false);
            int power = ExtF80.ToI32(y, RoundingMode.MinMag, false, ref chop);
            const int Limit = 0x10000;
            if ((chop.ExceptionFlags & ExceptionFlags.Invalid) != 0 || power > Limit || power < -Limit)
            {
                power = yNeg ? -Limit : Limit;
            }
            Float80 scaled = ScaleExact(x, power, fpu, out ushort scaleFlags, out bool roundedUp);
            flags |= scaleFlags;
            if (Finish(fpu, flags, roundedUp, true))
            {
                fpu.WriteStack(0, scaled);
            }
        }

        /// <summary>
        /// Multiplies a finite non-zero value by 2^power with one rounding, only when the result
        /// leaves the normal range.
        /// </summary>
        /// <param name="x">
        /// The value, finite and not zero.
        /// </param>
        /// <param name="power">
        /// The power of two.
        /// </param>
        /// <param name="fpu">
        /// The math unit (rounding control).
        /// </param>
        /// <param name="flags">
        /// The status flags raised.
        /// </param>
        /// <param name="roundedUp">
        /// True when the result was rounded away from zero.
        /// </param>
        /// <returns>
        /// The scaled value.
        /// </returns>
        private static Float80 ScaleExact(Float80 x, int power, X87MathUnit fpu, out ushort flags, out bool roundedUp)
        {
            // Normalize first, so a denormal's exponent is known exactly.
            int exponent = x.SignExp & 0x7FFF;
            ulong significand = x.Significand;
            if (exponent == 0)
            {
                exponent = 1;
            }
            while ((significand & 0x8000000000000000UL) == 0)
            {
                significand <<= 1;
                exponent--;
            }
            int target = exponent + power;
            ushort sign = (ushort)(x.SignExp & 0x8000);
            flags = 0;
            roundedUp = false;
            if (target >= 1 && target <= 0x7FFE)
            {
                return new Float80((ushort)(sign | target), significand);
            }
            // Unmasked overflow or underflow: the true result (exact, a power-of-two scaling)
            // biased by 2^24576. When even that is out of range, the masked round-to-nearest
            // response: a signed infinity or zero (i486 PRM 1992, 16.2.5.1 and 16.2.5.2).
            ExceptionFlags unmasked = UnmaskedRangeExceptions(fpu);
            if (target > 0x7FFE && (unmasked & ExceptionFlags.Overflow) != 0)
            {
                target -= 0x6000;
                if (target <= 0x7FFE)
                {
                    flags = X87MathUnit.SwOverflow;
                    return new Float80((ushort)(sign | target), significand);
                }
                flags = (ushort)(X87MathUnit.SwOverflow | X87MathUnit.SwPrecision);
                roundedUp = true;
                return new Float80((ushort)(sign | 0x7FFF), 0x8000000000000000UL);
            }
            if (target < 1 && (unmasked & ExceptionFlags.Underflow) != 0)
            {
                target += 0x6000;
                if (target >= 1)
                {
                    flags = X87MathUnit.SwUnderflow;
                    return new Float80((ushort)(sign | target), significand);
                }
                flags = (ushort)(X87MathUnit.SwUnderflow | X87MathUnit.SwPrecision);
                return new Float80(sign, 0);
            }
            // Out of the normal range: let one SoftFloat multiplication do the rounding. The
            // value is first placed at the edge of the range (exactly), then multiplied by the
            // remaining power of two, which is itself exactly representable.
            int edge = target > 0x7FFE ? 0x7FFE : 1;
            Float80 atEdge = new Float80((ushort)(sign | edge), significand);
            int rest = target - edge;
            if (rest > 16383)
            {
                rest = 16383;
            }
            if (rest < -16445)
            {
                rest = -16445;
            }
            Float80 factor = PowerOfTwo(rest);
            SoftFloatState state = NewState(fpu, usePrecision: false);
            Float80 result = ExtF80.Mul(atEdge, factor, ref state);
            flags = ToStatusFlags(state.ExceptionFlags);
            roundedUp = state.RoundedUp;
            return result;
        }

        /// <summary>
        /// The exact 80-bit value 2^power, for power from -16445 (the smallest denormal) to 16383.
        /// </summary>
        /// <param name="power">
        /// The power of two.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        private static Float80 PowerOfTwo(int power)
        {
            int biased = power + 16383;
            if (biased >= 1)
            {
                return new Float80((ushort)biased, 0x8000000000000000UL);
            }
            // A denormal: biased exponent 0 scales like 1, with the bit moved down.
            return new Float80(0, 0x8000000000000000UL >> (1 - biased));
        }

        /// <summary>
        /// FXTRACT: replaces ST(0) by its exponent (as a value) and pushes its significand with
        /// the exponent of 1.0.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void Extract(X87MathUnit fpu)
        {
            if (fpu.IsEmpty(0))
            {
                if (!StackUnderflow(fpu))
                {
                    fpu.WriteStack(0, Indefinite);
                    PushIndefiniteOrOverflow(fpu);
                }
                return;
            }
            if (!fpu.IsEmpty(7))
            {
                StackOverflowOnPush(fpu);
                return;
            }
            Float80 x = fpu.ReadStack(0);
            ushort flags = 0;
            Float80 exponentValue;
            Float80 significandValue;
            if (IsUnsupported(x) || IsSignalingNaN(x))
            {
                if (!Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    return;
                }
                exponentValue = IsUnsupported(x) ? Indefinite : Quiet(x);
                significandValue = exponentValue;
            }
            else if (IsNaN(x))
            {
                exponentValue = x;
                significandValue = x;
            }
            else if (IsZero(x))
            {
                // Zero: the exponent is minus infinity, with the zero-divide exception.
                if (!Finish(fpu, X87MathUnit.SwZeroDivide, false, true))
                {
                    return;
                }
                exponentValue = new Float80(0xFFFF, 0x8000000000000000UL);
                significandValue = x;
            }
            else if (IsInfinity(x))
            {
                exponentValue = new Float80(0x7FFF, 0x8000000000000000UL);
                significandValue = x;
            }
            else
            {
                int exponent = x.SignExp & 0x7FFF;
                ulong significand = x.Significand;
                if (exponent == 0)
                {
                    flags |= X87MathUnit.SwDenormal;
                    if (IsUnmasked(fpu, flags))
                    {
                        Finish(fpu, flags, false, true);
                        return;
                    }
                    exponent = 1;
                    while ((significand & 0x8000000000000000UL) == 0)
                    {
                        significand <<= 1;
                        exponent--;
                    }
                }
                exponentValue = ExtF80.FromI32(exponent - 16383);
                significandValue = new Float80((ushort)((x.SignExp & 0x8000) | 0x3FFF), significand);
                Finish(fpu, flags, false, true);
            }
            fpu.WriteStack(0, exponentValue);
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, significandValue);
        }

        /// <summary>
        /// FPREM and FPREM1: the partial remainder of ST(0) by ST(1), with the low three
        /// quotient bits in C0, C3 and C1, and C2 set when the reduction is not complete.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="nearest">
        /// False for FPREM (quotient chopped toward zero), true for FPREM1 (quotient rounded to
        /// nearest, the IEEE remainder).
        /// </param>
        /// <remarks>
        /// The remainder is exact. Intel's description of FPREM: with an exponent difference D
        /// below 64 the reduction is complete (C2 = 0); otherwise C2 = 1 and the exponent of
        /// ST(0) is reduced by N, N being "a number between 32 and 63" (i486 PRM 1992, FPREM
        /// page 26-113: the exponent drops by at least 32 and by no more than 63 per pass). Which
        /// N the 486 picks is not in Intel's text. N = 32 + (D mod 32) here: other
        /// implementations agree, not measured on a real 486 DX. A program loops on C2, so the
        /// final remainder is the same for every N; only the partial remainder of a pass
        /// depends on it.
        /// </remarks>
        private static void PartialRemainder(X87MathUnit fpu, bool nearest)
        {
            if (fpu.IsEmpty(0) || fpu.IsEmpty(1))
            {
                if (!StackUnderflow(fpu))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            Float80 a = fpu.ReadStack(0);
            Float80 b = fpu.ReadStack(1);
            ushort flags = 0;
            if (IsUnsupported(a) || IsUnsupported(b))
            {
                if (Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            if (IsNaN(a) || IsNaN(b))
            {
                SoftFloatState nanState = NewState(fpu, usePrecision: false);
                Float80 nan = ExtF80.Add(a, b, ref nanState);
                if (Finish(fpu, ToStatusFlags(nanState.ExceptionFlags), false, true))
                {
                    fpu.WriteStack(0, nan);
                    SetConditionCodes(fpu, false, false, false, false);
                }
                return;
            }
            if (IsInfinity(a) || IsZero(b))
            {
                if (Finish(fpu, X87MathUnit.SwInvalid, false, true))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            if (IsDenormal(a) || IsDenormal(b))
            {
                flags |= X87MathUnit.SwDenormal;
                if (IsUnmasked(fpu, flags))
                {
                    Finish(fpu, flags, false, true);
                    return;
                }
            }
            if (IsZero(a) || IsInfinity(b))
            {
                // The remainder is ST(0) itself, the quotient 0.
                Finish(fpu, flags, false, true);
                SetConditionCodes(fpu, false, false, false, false);
                return;
            }

            NormalizeFinite(a, out int expA, out ulong sigA);
            NormalizeFinite(b, out int expB, out ulong sigB);
            int d = expA - expB;
            bool negativeA = (a.SignExp & 0x8000) != 0;
            if (d < 0)
            {
                // |ST(0)| < |ST(1)|: the chopped quotient is 0. For FPREM1 the nearest quotient is
                // 1 when |ST(0)| is above half |ST(1)|.
                if (nearest && d == -1 && sigA > sigB)
                {
                    // |a| in (|b|/2, |b|): remainder a - sign*b, magnitude |b| - |a|.
                    UInt128 diffSig = ((UInt128)sigB << 1) - sigA;   // in units of 2^(expA - 63)
                    Float80 rem = PackExact(!negativeA, expA, diffSig);
                    rem = BiasTinyResult(fpu, rem, ref flags);
                    Finish(fpu, flags, false, true);
                    fpu.WriteStack(0, rem);
                    SetQuotientBits(fpu, 1, complete: true);
                    return;
                }
                Finish(fpu, flags, false, true);
                SetQuotientBits(fpu, 0, complete: true);
                return;
            }
            bool complete = d < 64;
            int shift = complete ? d : 32 + (d & 31);   // see the remarks: N = 32 + (D mod 32)
            // Exact long division of sigA * 2^shift by sigB.
            UInt128 dividend = (UInt128)sigA << shift;
            UInt128 quotient = dividend / sigB;
            UInt128 remainder = dividend - quotient * sigB;
            bool resultNegative = negativeA;
            if (nearest && complete)
            {
                UInt128 twice = remainder << 1;
                if (twice > sigB || (twice == sigB && (quotient & 1) != 0))
                {
                    quotient += 1;
                    remainder = sigB - remainder;
                    resultNegative = !negativeA;
                }
            }
            // The remainder is in units of 2^(expB - 63) when complete, of
            // 2^(expA - shift - 63) otherwise (the part of the dividend not yet divided).
            int unitExponent = complete ? expB : expA - shift;
            Float80 result = PackExact(resultNegative, unitExponent, remainder);
            result = BiasTinyResult(fpu, result, ref flags);
            Finish(fpu, flags, false, true);
            fpu.WriteStack(0, result);
            ulong q = (ulong)(quotient & 7);
            if (complete)
            {
                SetQuotientBits(fpu, q, complete: true);
            }
            else
            {
                // An incomplete reduction leaves C0, C3 and C1 undefined in Intel's text; they are
                // cleared here.
                SetConditionCodes(fpu, false, true, false, false);
            }
        }

        /// <summary>
        /// Sets C2 from <paramref name="complete"/> and Q2, Q1, Q0 of the quotient into C0, C3, C1.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="q">
        /// The quotient's low bits.
        /// </param>
        /// <param name="complete">
        /// True when the reduction is complete (C2 = 0).
        /// </param>
        private static void SetQuotientBits(X87MathUnit fpu, ulong q, bool complete)
        {
            SetConditionCodes(fpu, c3: (q & 2) != 0, c2: !complete, c1: (q & 1) != 0, c0: (q & 4) != 0);
        }

        /// <summary>
        /// The unmasked-underflow response for an exact result (FPREM and FPREM1): a tiny result
        /// raises UE, exact or not, and goes to the register multiplied by 2^24576 (i486 PRM
        /// 1992, section 16.2.5.2; FPREM lists U among its exceptions). With UE masked an exact
        /// denormal raises nothing and is kept.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="value">
        /// The exact result as packed, a denormal when tiny.
        /// </param>
        /// <param name="flags">
        /// The instruction's flags; UE is added when the response applies.
        /// </param>
        /// <returns>
        /// The value to write.
        /// </returns>
        private static Float80 BiasTinyResult(X87MathUnit fpu, Float80 value, ref ushort flags)
        {
            if ((value.SignExp & 0x7FFF) != 0 || value.Significand == 0
                || (UnmaskedRangeExceptions(fpu) & ExceptionFlags.Underflow) == 0)
            {
                return value;
            }
            // A denormal is sig * 2^(1 - 16383 - 63): normalize to find its true biased exponent,
            // 1 minus the shift, then add the bias. An exact remainder is never below 2^-16445,
            // so the biased exponent is always at least 1.
            ulong sig = value.Significand;
            int exponent = 1;
            while ((sig & 0x8000000000000000UL) == 0)
            {
                sig <<= 1;
                exponent--;
            }
            flags |= X87MathUnit.SwUnderflow;
            return new Float80((ushort)((value.SignExp & 0x8000) | (exponent + 0x6000)), sig);
        }

        /// <summary>
        /// Packs an exact finite value <c>units * 2^(unitExponent - 63)</c> into 80 bits, as a
        /// denormal when it is too small for a normal. The value must fit without rounding.
        /// </summary>
        /// <param name="negative">
        /// The sign.
        /// </param>
        /// <param name="unitExponent">
        /// The unbiased exponent of the unit's bit 63.
        /// </param>
        /// <param name="units">
        /// The magnitude in units, below 2^64.
        /// </param>
        /// <returns>
        /// The packed value (a signed zero when <paramref name="units"/> is 0).
        /// </returns>
        private static Float80 PackExact(bool negative, int unitExponent, UInt128 units)
        {
            ushort sign = negative ? (ushort)0x8000 : (ushort)0;
            if (units == UInt128.Zero)
            {
                return new Float80(sign, 0);
            }
            ulong sig = (ulong)units;
            int exponent = unitExponent + 16383;
            while ((sig & 0x8000000000000000UL) == 0 && exponent > 1)
            {
                sig <<= 1;
                exponent--;
            }
            if ((sig & 0x8000000000000000UL) == 0)
            {
                return new Float80(sign, sig);   // a denormal
            }
            return new Float80((ushort)(sign | exponent), sig);
        }

        /// <summary>
        /// Splits a finite non-zero value into its unbiased exponent and a normalized significand.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <param name="exponent">
        /// The unbiased exponent of bit 63 of <paramref name="significand"/>.
        /// </param>
        /// <param name="significand">
        /// The significand with bit 63 set.
        /// </param>
        internal static void NormalizeFinite(Float80 v, out int exponent, out ulong significand)
        {
            int biased = v.SignExp & 0x7FFF;
            significand = v.Significand;
            if (biased == 0)
            {
                biased = 1;
            }
            exponent = biased - 16383;
            while ((significand & 0x8000000000000000UL) == 0)
            {
                significand <<= 1;
                exponent--;
            }
        }

        // ── Compare ────────────────────────────────────────────────────

        /// <summary>
        /// FCOM/FCOMP/FCOMPP/FUCOM/FUCOMP/FUCOMPP: compares ST(0) with ST(i).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="i">
        /// The other register.
        /// </param>
        /// <param name="signaling">
        /// True for FCOM (any NaN is invalid), false for FUCOM (only a signaling NaN is).
        /// </param>
        /// <param name="pops">
        /// How many times to pop afterwards (0, 1 or 2).
        /// </param>
        private static void CompareStack(X87MathUnit fpu, int i, bool signaling, int pops)
        {
            if (fpu.IsEmpty(0) || fpu.IsEmpty(i))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                SetConditionCodes(fpu, true, true, false, true);
                PopTimes(fpu, pops);
                return;
            }
            if (Compare(fpu, fpu.ReadStack(0), fpu.ReadStack(i), 0, signaling))
            {
                PopTimes(fpu, pops);
            }
        }

        /// <summary>
        /// FCOM(P)/FICOM(P) with a memory operand.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="operand">
        /// The memory operand as an 80-bit value.
        /// </param>
        /// <param name="loadFlags">
        /// Flags from converting the operand.
        /// </param>
        /// <param name="signaling">
        /// True: any NaN is an invalid operation.
        /// </param>
        /// <param name="pop">
        /// True to pop afterwards.
        /// </param>
        private static void CompareWithOperand(X87MathUnit fpu, Float80 operand, ushort loadFlags, bool signaling, bool pop)
        {
            if (fpu.IsEmpty(0))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                SetConditionCodes(fpu, true, true, false, true);
                if (pop)
                {
                    Pop(fpu);
                }
                return;
            }
            if (Compare(fpu, fpu.ReadStack(0), operand, loadFlags, signaling) && pop)
            {
                Pop(fpu);
            }
        }

        /// <summary>
        /// FTST: compares ST(0) with +0.0.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void Test(X87MathUnit fpu)
        {
            if (fpu.IsEmpty(0))
            {
                if (!StackUnderflow(fpu))
                {
                    SetConditionCodes(fpu, true, true, false, true);
                }
                return;
            }
            Compare(fpu, fpu.ReadStack(0), new Float80(0, 0), 0, signaling: true);
        }

        /// <summary>
        /// Compares two values and sets C3, C2, C0: greater 000, less 001, equal 100,
        /// unordered 111. C1 is cleared.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="a">
        /// The first value, ST(0).
        /// </param>
        /// <param name="b">
        /// The second value.
        /// </param>
        /// <param name="extraFlags">
        /// Flags already raised.
        /// </param>
        /// <param name="signaling">
        /// True: any NaN is an invalid operation; false: only a signaling NaN.
        /// </param>
        /// <returns>
        /// True when the instruction completes (a pop may follow); false when an unmasked
        /// exception stops it.
        /// </returns>
        private static bool Compare(X87MathUnit fpu, Float80 a, Float80 b, ushort extraFlags, bool signaling)
        {
            ushort flags = extraFlags;
            bool unordered = false;
            if (IsUnsupported(a) || IsUnsupported(b))
            {
                flags |= X87MathUnit.SwInvalid;
                unordered = true;
            }
            else if (IsNaN(a) || IsNaN(b))
            {
                unordered = true;
                if (signaling || IsSignalingNaN(a) || IsSignalingNaN(b))
                {
                    flags |= X87MathUnit.SwInvalid;
                }
            }
            else if (IsDenormal(a) || IsDenormal(b))
            {
                flags |= X87MathUnit.SwDenormal;
            }
            if (!Finish(fpu, flags, false, false))
            {
                return false;
            }
            if (unordered)
            {
                SetConditionCodes(fpu, true, true, false, true);
                return true;
            }
            SoftFloatState state = default;
            if (ExtF80.Eq(a, b, ref state))
            {
                SetConditionCodes(fpu, true, false, false, false);
            }
            else if (ExtF80.LtQuiet(a, b, ref state))
            {
                SetConditionCodes(fpu, false, false, false, true);
            }
            else
            {
                SetConditionCodes(fpu, false, false, false, false);
            }
            return true;
        }

        /// <summary>
        /// FXAM: classifies ST(0) into C3, C2, C0 and its sign into C1.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void Examine(X87MathUnit fpu)
        {
            Float80 v = fpu.ReadStack(0);
            bool sign = (v.SignExp & 0x8000) != 0;
            if (fpu.IsEmpty(0))
            {
                SetConditionCodes(fpu, true, false, sign, true);   // empty 101
                return;
            }
            if (IsUnsupported(v))
            {
                SetConditionCodes(fpu, false, false, sign, false);   // unsupported 000
            }
            else if (IsNaN(v))
            {
                SetConditionCodes(fpu, false, false, sign, true);   // NaN 001
            }
            else if (IsInfinity(v))
            {
                SetConditionCodes(fpu, false, true, sign, true);   // infinity 011
            }
            else if (IsZero(v))
            {
                SetConditionCodes(fpu, true, false, sign, false);   // zero 100
            }
            else if (IsDenormal(v))
            {
                SetConditionCodes(fpu, true, true, sign, false);   // denormal 110
            }
            else
            {
                SetConditionCodes(fpu, false, true, sign, false);   // normal 010
            }
        }

        // ── Loads ──────────────────────────────────────────────────────

        /// <summary>
        /// Pushes a value already converted from memory (FLD, FILD, FBLD).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="value">
        /// The value to push.
        /// </param>
        /// <param name="loadFlags">
        /// The flags the conversion raised (invalid for a signaling NaN, denormal).
        /// </param>
        private static void LoadValue(X87MathUnit fpu, Float80 value, ushort loadFlags)
        {
            if (!fpu.IsEmpty(7))
            {
                StackOverflowOnPush(fpu);
                return;
            }
            if (!Finish(fpu, loadFlags, false, true))
            {
                return;
            }
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, value);
        }

        /// <summary>
        /// FLD ST(i): pushes a copy of ST(i).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="i">
        /// The register copied.
        /// </param>
        private static void LoadStackRegister(X87MathUnit fpu, int i)
        {
            if (fpu.IsEmpty(i))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                PushIndefiniteOrOverflow(fpu);
                return;
            }
            Float80 value = fpu.ReadStack(i);
            LoadValue(fpu, value, 0);
        }

        /// <summary>
        /// FLD1, FLDL2T, FLDL2E, FLDPI, FLDLG2, FLDLN2, FLDZ.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="which">
        /// 0 to 6 in that order.
        /// </param>
        private static void LoadConstant(X87MathUnit fpu, int which)
        {
            Float80 value;
            switch (which)
            {
                case 0:
                    value = new Float80(0x3FFF, 0x8000000000000000UL);
                    break;
                case 6:
                    value = new Float80(0, 0);
                    break;
                default:
                    value = X87Transcendentals.Constant(which, RoundingControl(fpu));
                    break;
            }
            LoadValue(fpu, value, 0);
        }

        /// <summary>
        /// FXCH ST(i).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="i">
        /// The register exchanged with ST(0).
        /// </param>
        private static void Exchange(X87MathUnit fpu, int i)
        {
            bool empty0 = fpu.IsEmpty(0);
            bool emptyI = fpu.IsEmpty(i);
            if (empty0 || emptyI)
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                // Masked: an empty register is taken as the indefinite value.
                Float80 v0 = empty0 ? Indefinite : fpu.ReadStack(0);
                Float80 vi = emptyI ? Indefinite : fpu.ReadStack(i);
                fpu.WriteStack(0, vi);
                fpu.WriteStack(i, v0);
                return;
            }
            Float80 a = fpu.ReadStack(0);
            Float80 b = fpu.ReadStack(i);
            fpu.WriteStack(0, b);
            fpu.WriteStack(i, a);
            SetC1(fpu, false);
        }

        /// <summary>
        /// FCHS and FABS.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="negate">
        /// True for FCHS (flip the sign), false for FABS (clear it).
        /// </param>
        private static void ChangeSign(X87MathUnit fpu, bool negate)
        {
            if (fpu.IsEmpty(0))
            {
                if (!StackUnderflow(fpu))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return;
            }
            Float80 v = fpu.ReadStack(0);
            ushort signExp = negate ? (ushort)(v.SignExp ^ 0x8000) : (ushort)(v.SignExp & 0x7FFF);
            fpu.WriteStack(0, new Float80(signExp, v.Significand));
            SetC1(fpu, false);
        }

        // ── Stores ─────────────────────────────────────────────────────

        /// <summary>
        /// FST/FSTP ST(i).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="i">
        /// The destination register.
        /// </param>
        /// <param name="pop">
        /// True for FSTP.
        /// </param>
        private static void StoreStack(X87MathUnit fpu, int i, bool pop)
        {
            if (fpu.IsEmpty(0))
            {
                if (StackUnderflow(fpu))
                {
                    return;
                }
                fpu.WriteStack(i, Indefinite);
                if (pop)
                {
                    Pop(fpu);
                }
                return;
            }
            fpu.WriteStack(i, fpu.ReadStack(0));
            SetC1(fpu, false);
            if (pop)
            {
                Pop(fpu);
            }
        }

        /// <summary>
        /// FST/FSTP m32real and m64real: rounds ST(0) to the memory format with the rounding
        /// control.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="eightBytes">
        /// True for m64real, false for m32real.
        /// </param>
        /// <param name="pop">
        /// True for FSTP.
        /// </param>
        private static void StoreReal(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m, bool eightBytes, bool pop)
        {
            ulong bits;
            ushort flags = 0;
            bool roundedUp = false;
            if (fpu.IsEmpty(0))
            {
                flags = X87MathUnit.SwInvalid | X87MathUnit.SwStackFault;
                bits = eightBytes ? 0xFFF8000000000000UL : 0xFFC00000UL;
            }
            else
            {
                Float80 v = fpu.ReadStack(0);
                if (IsUnsupported(v))
                {
                    flags = X87MathUnit.SwInvalid;
                    bits = eightBytes ? 0xFFF8000000000000UL : 0xFFC00000UL;
                }
                else
                {
                    if (!IsNaN(v) && IsDenormal(v))
                    {
                        flags |= X87MathUnit.SwDenormal;
                    }
                    SoftFloatState state = NewState(fpu, usePrecision: false);
                    bits = eightBytes ? ExtF80.ToF64(v, ref state) : ExtF80.ToF32(v, ref state);
                    flags |= ToStatusFlags(state.ExceptionFlags);
                    roundedUp = state.RoundedUp;
                }
            }
            // An unmasked invalid, overflow, underflow or denormal leaves memory unchanged.
            ushort blocking = (ushort)(X87MathUnit.SwInvalid | X87MathUnit.SwOverflow | X87MathUnit.SwUnderflow | X87MathUnit.SwDenormal);
            if (IsUnmasked(fpu, (ushort)(flags & blocking)))
            {
                Finish(fpu, flags, roundedUp, false);
                return;
            }
            if (eightBytes)
            {
                WriteQword(ref cpu, in m, bits);
            }
            else
            {
                WriteDword(ref cpu, in m, 0, (uint)bits);
            }
            Finish(fpu, flags, roundedUp, false);
            if (pop)
            {
                Pop(fpu);
            }
        }

        /// <summary>
        /// FSTP m80real: stores ST(0) as it is and pops.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        private static void StoreExtended(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            Float80 v = Indefinite;
            if (fpu.IsEmpty(0))
            {
                if (IsUnmasked(fpu, X87MathUnit.SwInvalid))
                {
                    StackUnderflow(fpu);
                    return;
                }
            }
            else
            {
                v = fpu.ReadStack(0);
            }
            WriteQword(ref cpu, in m, v.Significand);
            WriteWord(ref cpu, in m, 8, v.SignExp);
            if (fpu.IsEmpty(0))
            {
                StackUnderflow(fpu);
            }
            else
            {
                SetC1(fpu, false);
            }
            Pop(fpu);
        }

        /// <summary>
        /// FIST/FISTP to a 16-, 32- or 64-bit integer, rounded with the rounding control.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="size">
        /// 2, 4 or 8 bytes.
        /// </param>
        /// <param name="pop">
        /// True for FISTP.
        /// </param>
        private static void StoreInteger(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m, int size, bool pop)
        {
            // The integer indefinite: the most negative integer of the size.
            ulong indefinite = size == 2 ? 0x8000UL : (size == 4 ? 0x80000000UL : 0x8000000000000000UL);
            ulong bits = indefinite;
            ushort flags;
            bool roundedUp = false;
            if (fpu.IsEmpty(0))
            {
                flags = X87MathUnit.SwInvalid | X87MathUnit.SwStackFault;
            }
            else
            {
                Float80 v = fpu.ReadStack(0);
                flags = 0;
                if (IsUnsupported(v))
                {
                    flags = X87MathUnit.SwInvalid;
                }
                else
                {
                    if (!IsNaN(v) && IsDenormal(v))
                    {
                        flags |= X87MathUnit.SwDenormal;
                    }
                    SoftFloatState state = NewState(fpu, usePrecision: false);
                    if (size == 8)
                    {
                        bits = (ulong)ExtF80.ToI64(v, state.RoundingMode, true, ref state);
                    }
                    else
                    {
                        int value = ExtF80.ToI32(v, state.RoundingMode, true, ref state);
                        if (size == 2 && (state.ExceptionFlags & ExceptionFlags.Invalid) == 0 && (value < short.MinValue || value > short.MaxValue))
                        {
                            state.ExceptionFlags = ExceptionFlags.Invalid;
                        }
                        bits = (state.ExceptionFlags & ExceptionFlags.Invalid) != 0 ? indefinite : (uint)value;
                    }
                    if ((state.ExceptionFlags & ExceptionFlags.Invalid) != 0)
                    {
                        // An invalid conversion raises only the invalid exception.
                        state.ExceptionFlags = ExceptionFlags.Invalid;
                        bits = indefinite;
                    }
                    flags |= ToStatusFlags(state.ExceptionFlags);
                    if ((flags & X87MathUnit.SwPrecision) != 0)
                    {
                        roundedUp = IntegerMagnitudeAbove(bits, size, v);
                    }
                }
            }
            ushort blocking = (ushort)(X87MathUnit.SwInvalid | X87MathUnit.SwDenormal);
            if (IsUnmasked(fpu, (ushort)(flags & blocking)))
            {
                Finish(fpu, flags, roundedUp, false);
                return;
            }
            if (size == 2)
            {
                WriteWord(ref cpu, in m, 0, (ushort)bits);
            }
            else if (size == 4)
            {
                WriteDword(ref cpu, in m, 0, (uint)bits);
            }
            else
            {
                WriteQword(ref cpu, in m, bits);
            }
            Finish(fpu, flags, roundedUp, false);
            if (pop)
            {
                Pop(fpu);
            }
        }

        /// <summary>
        /// FBSTP: rounds ST(0) to a whole number with the rounding control and stores it as 18
        /// packed BCD digits with a sign byte, then pops.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        private static void StorePackedBcd(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            ushort flags = 0;
            bool invalid;
            ulong magnitude = 0;
            bool negative = false;
            if (fpu.IsEmpty(0))
            {
                flags = X87MathUnit.SwInvalid | X87MathUnit.SwStackFault;
                invalid = true;
            }
            else
            {
                Float80 v = fpu.ReadStack(0);
                negative = (v.SignExp & 0x8000) != 0;
                invalid = IsUnsupported(v) || IsNaN(v) || IsInfinity(v);
                if (!invalid)
                {
                    if (IsDenormal(v))
                    {
                        flags |= X87MathUnit.SwDenormal;
                    }
                    SoftFloatState state = NewState(fpu, usePrecision: false);
                    long whole = ExtF80.ToI64(v, state.RoundingMode, true, ref state);
                    const long Max = 999999999999999999L;
                    if ((state.ExceptionFlags & ExceptionFlags.Invalid) != 0 || whole > Max || whole < -Max)
                    {
                        invalid = true;
                    }
                    else
                    {
                        flags |= ToStatusFlags(state.ExceptionFlags);
                        magnitude = whole < 0 ? (ulong)(-whole) : (ulong)whole;
                    }
                }
                if (invalid)
                {
                    flags = X87MathUnit.SwInvalid;
                }
            }
            if (IsUnmasked(fpu, (ushort)(flags & (X87MathUnit.SwInvalid | X87MathUnit.SwDenormal))))
            {
                Finish(fpu, flags, false, false);
                return;
            }
            Span<byte> bytes = stackalloc byte[10];
            if (invalid)
            {
                // The packed BCD indefinite. Bytes 9 and 8 = FFh: i486 PRM (1992) packed decimal
                // table, page 16-15, which calls bytes 7-0 "undefined". Byte 7 = C0h and bytes 6-0
                // = 0: other implementations agree, not measured on a real 486 DX.
                bytes[9] = 0xFF;
                bytes[8] = 0xFF;
                bytes[7] = 0xC0;
            }
            else
            {
                for (int i = 0; i < 9; i++)
                {
                    int low = (int)(magnitude % 10);
                    magnitude /= 10;
                    int high = (int)(magnitude % 10);
                    magnitude /= 10;
                    bytes[i] = (byte)((high << 4) | low);
                }
                bytes[9] = negative ? (byte)0x80 : (byte)0;
            }
            for (int i = 0; i < 10; i += 2)
            {
                WriteWord(ref cpu, in m, (uint)i, (ushort)(bytes[i] | (bytes[i + 1] << 8)));
            }
            Finish(fpu, flags, false, false);
            Pop(fpu);
        }

        /// <summary>
        /// Reads an 18-digit packed BCD operand (FBLD) as a whole number.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <returns>
        /// The number, with the sign of byte 9 bit 7. A digit above 9 is taken at its value
        /// (Intel leaves the result undefined).
        /// </returns>
        private static long ReadPackedBcd(ref CpuState8086 cpu, in DecodedModRm m)
        {
            ulong low = ReadQword(ref cpu, in m);
            ushort high = ReadWord(ref cpu, in m, 8);
            long value = 0;
            int byte8 = high & 0xFF;
            value = (byte8 >> 4) * 10 + (byte8 & 0xF);
            for (int i = 7; i >= 0; i--)
            {
                int b = (int)((low >> (i * 8)) & 0xFF);
                value = value * 100 + (b >> 4) * 10 + (b & 0xF);
            }
            return (high & 0x8000) != 0 ? -value : value;
        }

        // ── Environment ────────────────────────────────────────────────

        /// <summary>
        /// FNSTENV: stores the control, status and tag words and the pointers, in the format of
        /// the current mode (real or protected) and operand size (14 or 28 bytes).
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <returns>
        /// The size of the environment in bytes.
        /// </returns>
        private static uint StoreEnvironment(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            bool protectedFormat = cpu.Pmode && !cpu.Vm;
            bool big = cpu.OperandSize == 4;
            uint fip = fpu.LastInstructionOffset;
            uint fdp = fpu.LastOperandOffset;
            if (!protectedFormat)
            {
                // Real-mode format: 20-bit (or 32-bit) linear addresses.
                fip = (uint)(fpu.LastInstructionSelector << 4) + fip;
                fdp = (uint)(fpu.LastOperandSelector << 4) + fdp;
            }
            if (!big)
            {
                WriteWord(ref cpu, in m, 0, fpu.ControlWord);
                WriteWord(ref cpu, in m, 2, fpu.StatusWordWithTop);
                WriteWord(ref cpu, in m, 4, fpu.TagWord);
                if (protectedFormat)
                {
                    WriteWord(ref cpu, in m, 6, (ushort)fip);
                    WriteWord(ref cpu, in m, 8, fpu.LastInstructionSelector);
                    WriteWord(ref cpu, in m, 10, (ushort)fdp);
                    WriteWord(ref cpu, in m, 12, fpu.LastOperandSelector);
                }
                else
                {
                    WriteWord(ref cpu, in m, 6, (ushort)fip);
                    WriteWord(ref cpu, in m, 8, (ushort)(((fip >> 4) & 0xF000) | (fpu.LastOpcode & 0x7FFu)));
                    WriteWord(ref cpu, in m, 10, (ushort)fdp);
                    WriteWord(ref cpu, in m, 12, (ushort)((fdp >> 4) & 0xF000));
                }
                return 14;
            }
            // The reserved upper halves: the i486 PRM (1992) figures 15-6 and 15-7 show them as
            // "RESERVED" with no value. FFFFh is written: other implementations disagree (some
            // FFFFh, one 0000h), not measured on a real 486 DX (Nuget/BUGS.md, "Intel x87").
            WriteDword(ref cpu, in m, 0, 0xFFFF0000u | fpu.ControlWord);
            WriteDword(ref cpu, in m, 4, 0xFFFF0000u | fpu.StatusWordWithTop);
            WriteDword(ref cpu, in m, 8, 0xFFFF0000u | fpu.TagWord);
            if (protectedFormat)
            {
                WriteDword(ref cpu, in m, 12, fip);
                WriteDword(ref cpu, in m, 16, fpu.LastInstructionSelector | ((uint)(fpu.LastOpcode & 0x7FF) << 16));
                WriteDword(ref cpu, in m, 20, fdp);
                WriteDword(ref cpu, in m, 24, 0xFFFF0000u | fpu.LastOperandSelector);
            }
            else
            {
                WriteDword(ref cpu, in m, 12, 0xFFFF0000u | (fip & 0xFFFF));
                WriteDword(ref cpu, in m, 16, ((fip >> 4) & 0x0FFFF000u) | (fpu.LastOpcode & 0x7FFu));
                WriteDword(ref cpu, in m, 20, 0xFFFF0000u | (fdp & 0xFFFF));
                WriteDword(ref cpu, in m, 24, (fdp >> 4) & 0x0FFFF000u);
            }
            return 28;
        }

        /// <summary>
        /// FLDENV: loads what <see cref="StoreEnvironment"/> stores.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <returns>
        /// The size of the environment in bytes.
        /// </returns>
        private static uint LoadEnvironment(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            bool protectedFormat = cpu.Pmode && !cpu.Vm;
            bool big = cpu.OperandSize == 4;
            ushort cw;
            ushort sw;
            ushort tw;
            uint fip;
            ushort fcs;
            ushort opcode;
            uint fdp;
            ushort fds;
            if (!big)
            {
                cw = ReadWord(ref cpu, in m, 0);
                sw = ReadWord(ref cpu, in m, 2);
                tw = ReadWord(ref cpu, in m, 4);
                ushort w6 = ReadWord(ref cpu, in m, 6);
                ushort w8 = ReadWord(ref cpu, in m, 8);
                ushort w10 = ReadWord(ref cpu, in m, 10);
                ushort w12 = ReadWord(ref cpu, in m, 12);
                if (protectedFormat)
                {
                    fip = w6;
                    fcs = w8;
                    opcode = fpu.LastOpcode;
                    fdp = w10;
                    fds = w12;
                }
                else
                {
                    fip = w6 | ((uint)(w8 & 0xF000) << 4);
                    fcs = 0;
                    opcode = (ushort)(w8 & 0x7FF);
                    fdp = w10 | ((uint)(w12 & 0xF000) << 4);
                    fds = 0;
                }
            }
            else
            {
                cw = (ushort)ReadDword(ref cpu, in m, 0);
                sw = (ushort)ReadDword(ref cpu, in m, 4);
                tw = (ushort)ReadDword(ref cpu, in m, 8);
                uint d12 = ReadDword(ref cpu, in m, 12);
                uint d16 = ReadDword(ref cpu, in m, 16);
                uint d20 = ReadDword(ref cpu, in m, 20);
                uint d24 = ReadDword(ref cpu, in m, 24);
                if (protectedFormat)
                {
                    fip = d12;
                    fcs = (ushort)d16;
                    opcode = (ushort)((d16 >> 16) & 0x7FF);
                    fdp = d20;
                    fds = (ushort)d24;
                }
                else
                {
                    fip = (d12 & 0xFFFF) | ((d16 & 0x0FFFF000u) << 4);
                    fcs = 0;
                    opcode = (ushort)(d16 & 0x7FF);
                    fdp = (d20 & 0xFFFF) | ((d24 & 0x0FFFF000u) << 4);
                    fds = 0;
                }
            }
            fpu.ControlWord = cw;
            fpu.LoadTagWord(tw);
            fpu.LastInstructionOffset = fip;
            fpu.LastInstructionSelector = fcs;
            fpu.LastOpcode = opcode;
            fpu.LastOperandOffset = fdp;
            fpu.LastOperandSelector = fds;
            fpu.LoadStatusWord(sw);
            return big ? 28u : 14u;
        }

        /// <summary>
        /// FNSAVE: the environment, then the eight registers ST(0) to ST(7) at 10 bytes each,
        /// then FNINIT.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        private static void Save(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            uint at = StoreEnvironment(ref cpu, fpu, in m);
            for (int i = 0; i < 8; i++)
            {
                Float80 v = fpu.ReadStack(i);
                WriteDword(ref cpu, in m, at, (uint)v.Significand);
                WriteDword(ref cpu, in m, at + 4, (uint)(v.Significand >> 32));
                WriteWord(ref cpu, in m, at + 8, v.SignExp);
                at += 10;
            }
            fpu.Initialize();
        }

        /// <summary>
        /// FRSTOR: loads what <see cref="Save"/> stores.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        private static void Restore(ref CpuState8086 cpu, X87MathUnit fpu, in DecodedModRm m)
        {
            // Read every register first, so a fault part-way leaves the unit unchanged.
            uint at = cpu.OperandSize == 4 ? 28u : 14u;
            Span<ulong> sig = stackalloc ulong[8];
            Span<ushort> se = stackalloc ushort[8];
            for (int i = 0; i < 8; i++)
            {
                uint lo = ReadDword(ref cpu, in m, at);
                uint hi = ReadDword(ref cpu, in m, at + 4);
                sig[i] = lo | ((ulong)hi << 32);
                se[i] = ReadWord(ref cpu, in m, at + 8);
                at += 10;
            }
            LoadEnvironment(ref cpu, fpu, in m);
            for (int i = 0; i < 8; i++)
            {
                fpu.LoadPhysicalKeepTag((fpu.Top + i) & 7, new Float80(se[i], sig[i]));
            }
        }

        // ── Stack and exception helpers ────────────────────────────────

        /// <summary>
        /// Pops the stack: marks ST(0) empty and adds one to TOP.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void Pop(X87MathUnit fpu)
        {
            fpu.Free(0);
            fpu.Top = (fpu.Top + 1) & 7;
        }

        /// <summary>
        /// Pops the stack <paramref name="times"/> times.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="times">
        /// 0, 1 or 2.
        /// </param>
        private static void PopTimes(X87MathUnit fpu, int times)
        {
            for (int i = 0; i < times; i++)
            {
                Pop(fpu);
            }
        }

        /// <summary>
        /// A stack underflow (an empty register read): IE and SF set, C1 cleared.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <returns>
        /// True when the invalid exception is unmasked (the instruction stops); false when masked
        /// (the instruction goes on with the indefinite value).
        /// </returns>
        internal static bool StackUnderflow(X87MathUnit fpu)
        {
            SetC1(fpu, false);
            return !Finish(fpu, (ushort)(X87MathUnit.SwInvalid | X87MathUnit.SwStackFault), false, false);
        }

        /// <summary>
        /// A stack overflow on a push (ST(7) not empty): IE and SF set, C1 set; when masked the
        /// indefinite value is pushed.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        internal static void StackOverflowOnPush(X87MathUnit fpu)
        {
            bool goOn = Finish(fpu, (ushort)(X87MathUnit.SwInvalid | X87MathUnit.SwStackFault), false, false);
            SetC1(fpu, true);
            if (!goOn)
            {
                return;
            }
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, Indefinite);
        }

        /// <summary>
        /// Pushes the indefinite value after a masked stack underflow, or reports a stack overflow
        /// when there is no room.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        private static void PushIndefiniteOrOverflow(X87MathUnit fpu)
        {
            if (!fpu.IsEmpty(7))
            {
                StackOverflowOnPush(fpu);
                return;
            }
            fpu.Top = (fpu.Top - 1) & 7;
            fpu.WriteStack(0, Indefinite);
        }

        /// <summary>
        /// Reads ST(0) for a one-operand instruction, handling an empty register.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="value">
        /// ST(0) when the method returns true.
        /// </param>
        /// <returns>
        /// True when ST(0) holds a value; false when it was empty (underflow handled).
        /// </returns>
        internal static bool ReadForUnary(X87MathUnit fpu, out Float80 value)
        {
            value = Indefinite;
            if (fpu.IsEmpty(0))
            {
                if (!StackUnderflow(fpu))
                {
                    fpu.WriteStack(0, Indefinite);
                }
                return false;
            }
            value = fpu.ReadStack(0);
            return true;
        }

        /// <summary>
        /// Sets the instruction's exception flags in the status word, and C1 from the rounding.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="flags">
        /// The status-word exception bits raised (SF included).
        /// </param>
        /// <param name="roundedUp">
        /// True when the result was rounded away from zero (C1 = 1 with PE).
        /// </param>
        /// <param name="registerDestination">
        /// True when the result goes to a register. An unmasked overflow or underflow there has
        /// already been given the biased-exponent response by the rounding; for a memory
        /// destination the store instructions check the blocking flags themselves. Kept so each
        /// call names its destination.
        /// </param>
        /// <returns>
        /// True when the destination is to be written: no unmasked invalid, zero-divide or
        /// denormal exception was raised.
        /// </returns>
        internal static bool Finish(X87MathUnit fpu, ushort flags, bool roundedUp, bool registerDestination)
        {
            // C1: 0 after a stack underflow (a push overflow sets it to 1 afterwards), the
            // rounding direction when the result was inexact, 0 otherwise.
            SetC1(fpu, (flags & X87MathUnit.SwStackFault) == 0 && (flags & X87MathUnit.SwPrecision) != 0 && roundedUp);
            if (flags == 0)
            {
                return true;
            }
            ushort unmasked = (ushort)(flags & ~fpu.ControlWord & X87MathUnit.ExceptionBits);
            // An unmasked overflow or underflow does not stop the write: with a register
            // destination the result already carries the 2^24576 bias (the rounding did it, see
            // UnmaskedRangeExceptions); with a memory destination the caller stores nothing.
            fpu.Status |= flags;
            if (unmasked != 0)
            {
                // ES and B now; FERR# follows at the end of the instruction or when the next
                // floating-point instruction is reached (see ReportsErrorAtOnce).
                fpu.Status |= X87MathUnit.SwErrorSummary | X87MathUnit.SwBusy;
            }
            fpu.RaisedThisInstruction |= flags;
            return (unmasked & (X87MathUnit.SwInvalid | X87MathUnit.SwZeroDivide | X87MathUnit.SwDenormal)) == 0;
        }

        /// <summary>
        /// Tells whether any of <paramref name="flags"/> is unmasked in the control word.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="flags">
        /// Exception bits.
        /// </param>
        /// <returns>
        /// True when one of them is unmasked.
        /// </returns>
        internal static bool IsUnmasked(X87MathUnit fpu, ushort flags)
        {
            return (flags & ~fpu.ControlWord & X87MathUnit.ExceptionBits) != 0;
        }

        /// <summary>
        /// Sets or clears C1.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="value">
        /// The new C1.
        /// </param>
        internal static void SetC1(X87MathUnit fpu, bool value)
        {
            fpu.Status = value ? (ushort)(fpu.Status | X87MathUnit.SwC1) : (ushort)(fpu.Status & ~X87MathUnit.SwC1);
        }

        /// <summary>
        /// Sets the four condition codes.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="c3">
        /// The new C3.
        /// </param>
        /// <param name="c2">
        /// The new C2.
        /// </param>
        /// <param name="c1">
        /// The new C1.
        /// </param>
        /// <param name="c0">
        /// The new C0.
        /// </param>
        internal static void SetConditionCodes(X87MathUnit fpu, bool c3, bool c2, bool c1, bool c0)
        {
            int s = fpu.Status & ~(X87MathUnit.SwC0 | X87MathUnit.SwC1 | X87MathUnit.SwC2 | X87MathUnit.SwC3);
            if (c3)
            {
                s |= X87MathUnit.SwC3;
            }
            if (c2)
            {
                s |= X87MathUnit.SwC2;
            }
            if (c1)
            {
                s |= X87MathUnit.SwC1;
            }
            if (c0)
            {
                s |= X87MathUnit.SwC0;
            }
            fpu.Status = (ushort)s;
        }

        /// <summary>
        /// A SoftFloat state with the unit's rounding control and, when asked, its precision
        /// control (only FADD, FSUB, FMUL, FDIV and FSQRT use it).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <param name="usePrecision">
        /// True to round to the precision control's width.
        /// </param>
        /// <returns>
        /// The state, with no flags.
        /// </returns>
        internal static SoftFloatState NewState(X87MathUnit fpu, bool usePrecision)
        {
            SoftFloatState state = new SoftFloatState(RoundingControl(fpu));
            if (usePrecision)
            {
                int pc = (fpu.ControlWord >> 8) & 3;
                // PC 00 = 24-bit significand, 10 = 53-bit, 11 = 64-bit. 01 is "(reserved)" in
                // the i486 Programmer's Reference Manual (1992), figure 15-3, which does not say
                // what the unit does with it. It is taken as 64-bit: other implementations agree,
                // not measured on a real 486 DX.
                state.ExtF80RoundingPrecision = pc == 0 ? (byte)32 : (pc == 2 ? (byte)64 : (byte)80);
            }
            state.ExtF80UnmaskedRangeExceptions = UnmaskedRangeExceptions(fpu);
            return state;
        }

        /// <summary>
        /// The overflow and underflow exceptions that are unmasked in the control word, as
        /// SoftFloat flags: for those, a result going to a register gets the unmasked response
        /// (its exponent biased by 24576, i486 PRM 1992 sections 16.2.5.1 and 16.2.5.2).
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <returns>
        /// <see cref="ExceptionFlags.Overflow"/> when OM is clear, plus
        /// <see cref="ExceptionFlags.Underflow"/> when UM is clear.
        /// </returns>
        internal static ExceptionFlags UnmaskedRangeExceptions(X87MathUnit fpu)
        {
            ExceptionFlags f = ExceptionFlags.None;
            if ((fpu.ControlWord & X87MathUnit.SwOverflow) == 0)
            {
                f |= ExceptionFlags.Overflow;
            }
            if ((fpu.ControlWord & X87MathUnit.SwUnderflow) == 0)
            {
                f |= ExceptionFlags.Underflow;
            }
            return f;
        }

        /// <summary>
        /// The rounding mode the RC field (control word bits 10-11) selects.
        /// </summary>
        /// <param name="fpu">
        /// The math unit.
        /// </param>
        /// <returns>
        /// 00 nearest even, 01 down, 10 up, 11 toward zero.
        /// </returns>
        internal static RoundingMode RoundingControl(X87MathUnit fpu)
        {
            switch ((fpu.ControlWord >> 10) & 3)
            {
                case 0:
                    return RoundingMode.NearEven;
                case 1:
                    return RoundingMode.Min;
                case 2:
                    return RoundingMode.Max;
                default:
                    return RoundingMode.MinMag;
            }
        }

        /// <summary>
        /// Maps SoftFloat's exception flags onto the status word's exception bits.
        /// </summary>
        /// <param name="flags">
        /// The SoftFloat flags.
        /// </param>
        /// <returns>
        /// The status word bits.
        /// </returns>
        internal static ushort ToStatusFlags(ExceptionFlags flags)
        {
            int s = 0;
            if ((flags & ExceptionFlags.Invalid) != 0)
            {
                s |= X87MathUnit.SwInvalid;
            }
            if ((flags & ExceptionFlags.Infinite) != 0)
            {
                s |= X87MathUnit.SwZeroDivide;
            }
            if ((flags & ExceptionFlags.Overflow) != 0)
            {
                s |= X87MathUnit.SwOverflow;
            }
            if ((flags & ExceptionFlags.Underflow) != 0)
            {
                s |= X87MathUnit.SwUnderflow;
            }
            if ((flags & ExceptionFlags.Inexact) != 0)
            {
                s |= X87MathUnit.SwPrecision;
            }
            return (ushort)s;
        }

        // ── Value classes ──────────────────────────────────────────────

        /// <summary>
        /// True for a NaN (exponent all ones, fraction not zero), pseudo-NaNs included.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a NaN.
        /// </returns>
        internal static bool IsNaN(Float80 v)
        {
            return (v.SignExp & 0x7FFF) == 0x7FFF && (v.Significand << 1) != 0;
        }

        /// <summary>
        /// True for a signaling NaN (quiet bit 62 clear).
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a signaling NaN.
        /// </returns>
        internal static bool IsSignalingNaN(Float80 v)
        {
            return IsNaN(v) && (v.Significand & 0x4000000000000000UL) == 0;
        }

        /// <summary>
        /// True for an infinity (exponent all ones, significand 8000000000000000h).
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for an infinity.
        /// </returns>
        internal static bool IsInfinity(Float80 v)
        {
            return (v.SignExp & 0x7FFF) == 0x7FFF && v.Significand == 0x8000000000000000UL;
        }

        /// <summary>
        /// True for a zero of either sign.
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for zero.
        /// </returns>
        internal static bool IsZero(Float80 v)
        {
            return (v.SignExp & 0x7FFF) == 0 && v.Significand == 0;
        }

        /// <summary>
        /// True for a denormal or pseudo-denormal (exponent 0, significand not zero).
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for a denormal.
        /// </returns>
        internal static bool IsDenormal(Float80 v)
        {
            return (v.SignExp & 0x7FFF) == 0 && v.Significand != 0;
        }

        /// <summary>
        /// True for the formats the 387 and later refuse as operands: an unnormal, a
        /// pseudo-NaN or a pseudo-infinity (exponent not zero with the integer bit clear).
        /// </summary>
        /// <param name="v">
        /// The value.
        /// </param>
        /// <returns>
        /// True for an unsupported format.
        /// </returns>
        internal static bool IsUnsupported(Float80 v)
        {
            return (v.SignExp & 0x7FFF) != 0 && (v.Significand & 0x8000000000000000UL) == 0;
        }

        /// <summary>
        /// The quiet form of a NaN (bit 62 set).
        /// </summary>
        /// <param name="v">
        /// A NaN.
        /// </param>
        /// <returns>
        /// The quiet NaN.
        /// </returns>
        internal static Float80 Quiet(Float80 v)
        {
            return new Float80(v.SignExp, v.Significand | 0x4000000000000000UL);
        }

        /// <summary>
        /// True when |a| &gt; |b| for two finite values.
        /// </summary>
        /// <param name="a">
        /// The first value.
        /// </param>
        /// <param name="b">
        /// The second value.
        /// </param>
        /// <returns>
        /// True when the magnitude of a is above that of b.
        /// </returns>
        private static bool MagnitudeGreater(Float80 a, Float80 b)
        {
            SoftFloatState s = default;
            Float80 absA = new Float80((ushort)(a.SignExp & 0x7FFF), a.Significand);
            Float80 absB = new Float80((ushort)(b.SignExp & 0x7FFF), b.Significand);
            return ExtF80.LtQuiet(absB, absA, ref s);
        }

        /// <summary>
        /// True when the stored integer's magnitude is above the value's: the rounding went away
        /// from zero.
        /// </summary>
        /// <param name="bits">
        /// The integer as stored.
        /// </param>
        /// <param name="size">
        /// 2, 4 or 8 bytes.
        /// </param>
        /// <param name="v">
        /// The value that was rounded.
        /// </param>
        /// <returns>
        /// True when rounded away from zero.
        /// </returns>
        private static bool IntegerMagnitudeAbove(ulong bits, int size, Float80 v)
        {
            long value = size == 2 ? (short)bits : (size == 4 ? (int)bits : (long)bits);
            return MagnitudeGreater(ExtF80.FromI64(value), v);
        }

        /// <summary>
        /// Converts a 32-bit memory real to 80 bits (exact), raising the denormal flag for a
        /// denormal and the invalid flag for a signaling NaN.
        /// </summary>
        /// <param name="bits">
        /// The memory value.
        /// </param>
        /// <param name="flags">
        /// Status flags, ORed into.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        private static Float80 FromReal32(uint bits, ref ushort flags)
        {
            if ((bits & 0x7F800000u) == 0 && (bits & 0x007FFFFFu) != 0)
            {
                flags |= X87MathUnit.SwDenormal;
            }
            SoftFloatState state = default;
            Float80 v = ExtF80.FromF32(bits, ref state);
            flags |= ToStatusFlags(state.ExceptionFlags);
            return v;
        }

        /// <summary>
        /// Converts a 64-bit memory real to 80 bits (exact), raising the denormal flag for a
        /// denormal and the invalid flag for a signaling NaN.
        /// </summary>
        /// <param name="bits">
        /// The memory value.
        /// </param>
        /// <param name="flags">
        /// Status flags, ORed into.
        /// </param>
        /// <returns>
        /// The 80-bit value.
        /// </returns>
        private static Float80 FromReal64(ulong bits, ref ushort flags)
        {
            if ((bits & 0x7FF0000000000000UL) == 0 && (bits & 0x000FFFFFFFFFFFFFUL) != 0)
            {
                flags |= X87MathUnit.SwDenormal;
            }
            SoftFloatState state = default;
            Float80 v = ExtF80.FromF64(bits, ref state);
            flags |= ToStatusFlags(state.ExceptionFlags);
            return v;
        }

        // ── Memory access ──────────────────────────────────────────────

        /// <summary>
        /// The effective address of a memory operand, 16- or 32-bit.
        /// </summary>
        /// <param name="m">
        /// The decoded operand.
        /// </param>
        /// <returns>
        /// The offset in the segment.
        /// </returns>
        private static uint Ea(in DecodedModRm m)
        {
            return m.Is32Bit ? m.EffectiveAddress32 : m.EffectiveAddress;
        }

        /// <summary>
        /// Reads a word at the operand plus <paramref name="delta"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="delta">
        /// The byte offset into the operand.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        private static ushort ReadWord(ref CpuState8086 cpu, in DecodedModRm m, uint delta)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                uint ea = m.EffectiveAddress32 + delta;
                MemoryAccess.GuardEa32(ref cpu, ea, 2);
                return MemoryAccess.ReadWord32(ref cpu, ea);
            }
            return MemoryAccess.ReadWord(ref cpu, (ushort)(m.EffectiveAddress + delta));
        }

        /// <summary>
        /// Reads a dword at the operand plus <paramref name="delta"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="delta">
        /// The byte offset into the operand.
        /// </param>
        /// <returns>
        /// The dword.
        /// </returns>
        private static uint ReadDword(ref CpuState8086 cpu, in DecodedModRm m, uint delta)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                uint ea = m.EffectiveAddress32 + delta;
                MemoryAccess.GuardEa32(ref cpu, ea, 4);
                return MemoryAccess.ReadDword32(ref cpu, ea);
            }
            return MemoryAccess.ReadDword(ref cpu, (ushort)(m.EffectiveAddress + delta));
        }

        /// <summary>
        /// Reads the 8-byte operand.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <returns>
        /// The qword, low dword first in memory.
        /// </returns>
        private static ulong ReadQword(ref CpuState8086 cpu, in DecodedModRm m)
        {
            uint low = ReadDword(ref cpu, in m, 0);
            uint high = ReadDword(ref cpu, in m, 4);
            return low | ((ulong)high << 32);
        }

        /// <summary>
        /// Reads a 10-byte extended real.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        private static Float80 ReadExtended(ref CpuState8086 cpu, in DecodedModRm m)
        {
            ulong significand = ReadQword(ref cpu, in m);
            ushort signExp = ReadWord(ref cpu, in m, 8);
            return new Float80(signExp, significand);
        }

        /// <summary>
        /// Writes a word at the operand plus <paramref name="delta"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="delta">
        /// The byte offset into the operand.
        /// </param>
        /// <param name="value">
        /// The word.
        /// </param>
        private static void WriteWord(ref CpuState8086 cpu, in DecodedModRm m, uint delta, ushort value)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                uint ea = m.EffectiveAddress32 + delta;
                MemoryAccess.GuardEa32(ref cpu, ea, 2);
                MemoryAccess.WriteWord32(ref cpu, ea, value);
                return;
            }
            MemoryAccess.WriteWord(ref cpu, (ushort)(m.EffectiveAddress + delta), value);
        }

        /// <summary>
        /// Writes a dword at the operand plus <paramref name="delta"/>.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="delta">
        /// The byte offset into the operand.
        /// </param>
        /// <param name="value">
        /// The dword.
        /// </param>
        private static void WriteDword(ref CpuState8086 cpu, in DecodedModRm m, uint delta, uint value)
        {
            Translation.SegmentRegisterIndex.Use(ref cpu, in m);
            if (m.Is32Bit)
            {
                uint ea = m.EffectiveAddress32 + delta;
                MemoryAccess.GuardEa32(ref cpu, ea, 4);
                MemoryAccess.WriteDword32(ref cpu, ea, value);
                return;
            }
            MemoryAccess.WriteDword(ref cpu, (ushort)(m.EffectiveAddress + delta), value);
        }

        /// <summary>
        /// Writes the 8-byte operand.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="m">
        /// The memory operand.
        /// </param>
        /// <param name="value">
        /// The qword.
        /// </param>
        private static void WriteQword(ref CpuState8086 cpu, in DecodedModRm m, ulong value)
        {
            WriteDword(ref cpu, in m, 0, (uint)value);
            WriteDword(ref cpu, in m, 4, (uint)(value >> 32));
        }

        /// <summary>
        /// Adds an instruction's clocks to the cycle count.
        /// </summary>
        /// <param name="cpu">
        /// The CPU state.
        /// </param>
        /// <param name="clocks">
        /// The clocks.
        /// </param>
        private static void Charge(ref CpuState8086 cpu, int clocks)
        {
            cpu.Cycles += clocks;
        }
    }
}
