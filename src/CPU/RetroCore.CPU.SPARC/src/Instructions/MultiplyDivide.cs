//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── UMUL (v8+): Unsigned Multiply ───────────────────────────────
    // Result = rs1 * rs2 (unsigned 32x32 -> 64)
    // Y = high 32 bits, rd = low 32 bits

    [Opcode(Op = 2, Op3 = 0x0A, Mnemonic = "UMUL", Cpu = CpuLevel.CY7C601)]
    internal static void OpUMUL(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        ulong result64 = (ulong)src1 * (ulong)src2;
        cpu.Y = (uint)(result64 >> 32);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)result64);
    }

    [Opcode(Op = 2, Op3 = 0x1A, Mnemonic = "UMULcc", Cpu = CpuLevel.CY7C601)]
    internal static void OpUMULcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        ulong result64 = (ulong)src1 * (ulong)src2;
        cpu.Y = (uint)(result64 >> 32);
        uint result = (uint)result64;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    // ── SMUL (v8+): Signed Multiply ─────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x0B, Mnemonic = "SMUL", Cpu = CpuLevel.CY7C601)]
    internal static void OpSMUL(ref CpuState cpu, uint instr)
    {
        int src1 = (int)RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int src2 = (int)FieldExtract.GetOperand2(ref cpu, instr);
        long result64 = (long)src1 * (long)src2;
        cpu.Y = (uint)((ulong)result64 >> 32);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), (uint)result64);
    }

    [Opcode(Op = 2, Op3 = 0x1B, Mnemonic = "SMULcc", Cpu = CpuLevel.CY7C601)]
    internal static void OpSMULcc(ref CpuState cpu, uint instr)
    {
        int src1 = (int)RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int src2 = (int)FieldExtract.GetOperand2(ref cpu, instr);
        long result64 = (long)src1 * (long)src2;
        cpu.Y = (uint)((ulong)result64 >> 32);
        uint result = (uint)result64;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    // ── UDIV (v8+): Unsigned Divide ─────────────────────────────────
    // Dividend = Y:rs1 (64 bits), Divisor = rs2
    // Result = (Y:rs1) / rs2 (unsigned), rd = quotient (saturated to 32 bits)

    [Opcode(Op = 2, Op3 = 0x0E, Mnemonic = "UDIV", Cpu = CpuLevel.CY7C601)]
    internal static void OpUDIV(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        ulong dividend = ((ulong)cpu.Y << 32) | src1;
        ulong quotient = dividend / src2;

        // Saturate to 32 bits
        uint result = quotient > 0xFFFFFFFF ? 0xFFFFFFFF : (uint)quotient;
        cpu.DivideOverflowed = quotient > 0xFFFFFFFF ? 1 : 0;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x1E, Mnemonic = "UDIVcc", Cpu = CpuLevel.CY7C601)]
    internal static void OpUDIVcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        ulong dividend = ((ulong)cpu.Y << 32) | src1;
        ulong quotient = dividend / src2;

        bool overflow = quotient > 0xFFFFFFFF;
        uint result = overflow ? 0xFFFFFFFF : (uint)quotient;
        cpu.DivideOverflowed = overflow ? 1 : 0;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = overflow ? 1 : 0;
        cpu.ICC_C = 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    // ── SDIV (v8+): Signed Divide ───────────────────────────────────
    // Dividend = Y:rs1 (64 bits signed), Divisor = rs2 (signed)
    // Result = (Y:rs1) / rs2 (signed), rd = quotient (saturated to 32-bit signed)

    [Opcode(Op = 2, Op3 = 0x0F, Mnemonic = "SDIV", Cpu = CpuLevel.CY7C601)]
    internal static void OpSDIV(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int src2 = (int)FieldExtract.GetOperand2(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        long dividend = (long)(((ulong)cpu.Y << 32) | src1);
        long quotient = dividend / src2;

        // Saturate to signed 32-bit range
        uint result;
        if (quotient > int.MaxValue)
            result = (uint)int.MaxValue;
        else if (quotient < int.MinValue)
            result = unchecked((uint)int.MinValue);
        else
            result = (uint)(int)quotient;

        cpu.DivideOverflowed = quotient > int.MaxValue || quotient < int.MinValue ? 1 : 0;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x1F, Mnemonic = "SDIVcc", Cpu = CpuLevel.CY7C601)]
    internal static void OpSDIVcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        int src2 = (int)FieldExtract.GetOperand2(ref cpu, instr);

        if (src2 == 0)
        {
            ExceptionHandling.DivisionByZero(ref cpu);
            return;
        }

        long dividend = (long)(((ulong)cpu.Y << 32) | src1);
        long quotient = dividend / src2;

        bool overflow = quotient > int.MaxValue || quotient < int.MinValue;
        cpu.DivideOverflowed = overflow ? 1 : 0;
        uint result;
        if (quotient > int.MaxValue)
            result = (uint)int.MaxValue;
        else if (quotient < int.MinValue)
            result = unchecked((uint)int.MinValue);
        else
            result = (uint)(int)quotient;

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = overflow ? 1 : 0;
        cpu.ICC_C = 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }
}
