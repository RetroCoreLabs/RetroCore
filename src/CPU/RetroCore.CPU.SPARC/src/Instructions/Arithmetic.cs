//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── ADD ──────────────────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x00, Mnemonic = "ADD", Format = InstructionFormat.Format3_ALU)]
    internal static void OpADD(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x10, Mnemonic = "ADDcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpADDcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCAdd(ref cpu, src1, src2, result);
    }

    [Opcode(Op = 2, Op3 = 0x08, Mnemonic = "ADDX", Format = InstructionFormat.Format3_ALU)]
    internal static void OpADDX(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint carry = (uint)cpu.ICC_C;
        uint result = src1 + src2 + carry;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x18, Mnemonic = "ADDXcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpADDXcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint carry = (uint)cpu.ICC_C;
        ulong result64 = (ulong)src1 + (ulong)src2 + carry;
        uint result = (uint)result64;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = (((src1 ^ result) & (src2 ^ result)) >> 31) != 0 ? 1 : 0;
        cpu.ICC_C = result64 > 0xFFFFFFFF ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    // ── SUB ──────────────────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x04, Mnemonic = "SUB", Format = InstructionFormat.Format3_ALU)]
    internal static void OpSUB(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 - src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x14, Mnemonic = "SUBcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpSUBcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 - src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCSub(ref cpu, src1, src2, result);
    }

    [Opcode(Op = 2, Op3 = 0x0C, Mnemonic = "SUBX", Format = InstructionFormat.Format3_ALU)]
    internal static void OpSUBX(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint carry = (uint)cpu.ICC_C;
        uint result = src1 - src2 - carry;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
    }

    [Opcode(Op = 2, Op3 = 0x1C, Mnemonic = "SUBXcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpSUBXcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint carry = (uint)cpu.ICC_C;
        // Use 64-bit arithmetic to detect borrow correctly (src2+carry can overflow 32 bits)
        ulong sub64 = (ulong)src2 + carry;
        uint result = (uint)((ulong)src1 - sub64);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        // Overflow: the operands have different signs and the result has not the sign of src1 (SPARC V8,
        // B.15). The carry is not part of the operand: 0x7FFFFFFF + 1 would change its sign.
        cpu.ICC_V = (((src1 ^ src2) & (src1 ^ result)) >> 31) != 0 ? 1 : 0;
        // Carry (borrow): use 64-bit comparison
        cpu.ICC_C = (ulong)src1 < sub64 ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    // ── Tagged Add/Sub ──────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x20, Mnemonic = "TADDcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpTADDcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        // Tagged overflow: normal overflow OR tag bits set
        int normalV = (int)(((src1 ^ result) & (src2 ^ result)) >> 31);
        int tagV = ((src1 & 3) | (src2 & 3)) != 0 ? 1 : 0;
        cpu.ICC_V = (normalV | tagV) != 0 ? 1 : 0;
        cpu.ICC_C = result < src1 ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    [Opcode(Op = 2, Op3 = 0x22, Mnemonic = "TADDccTV", Format = InstructionFormat.Format3_ALU)]
    internal static void OpTADDccTV(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 + src2;

        int normalV = (int)(((src1 ^ result) & (src2 ^ result)) >> 31);
        int tagV = ((src1 & 3) | (src2 & 3)) != 0 ? 1 : 0;

        if ((normalV | tagV) != 0)
        {
            ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_TAG_OVERFLOW);
            return;
        }

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = 0;
        cpu.ICC_C = result < src1 ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    [Opcode(Op = 2, Op3 = 0x21, Mnemonic = "TSUBcc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpTSUBcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 - src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        int normalV = (int)(((src1 ^ src2) & (src1 ^ result)) >> 31);
        int tagV = ((src1 & 3) | (src2 & 3)) != 0 ? 1 : 0;
        cpu.ICC_V = (normalV | tagV) != 0 ? 1 : 0;
        cpu.ICC_C = src1 < src2 ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    [Opcode(Op = 2, Op3 = 0x23, Mnemonic = "TSUBccTV", Format = InstructionFormat.Format3_ALU)]
    internal static void OpTSUBccTV(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 - src2;

        int normalV = (int)(((src1 ^ src2) & (src1 ^ result)) >> 31);
        int tagV = ((src1 & 3) | (src2 & 3)) != 0 ? 1 : 0;

        if ((normalV | tagV) != 0)
        {
            ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_TAG_OVERFLOW);
            return;
        }

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        cpu.ICC_N = (result >> 31) != 0 ? 1 : 0;
        cpu.ICC_Z = result == 0 ? 1 : 0;
        cpu.ICC_V = 0;
        cpu.ICC_C = src1 < src2 ? 1 : 0;
        RegisterAccess.SyncPSRFromICC(ref cpu);
    }

    // ── MULScc (Multiply Step) ──────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x24, Mnemonic = "MULScc", Format = InstructionFormat.Format3_ALU)]
    internal static void OpMULScc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);

        // Shift src1 right by 1, putting (N ^ V) into bit 31
        uint shifted = (src1 >> 1) | ((uint)((cpu.ICC_N ^ cpu.ICC_V) & 1) << 31);

        // If Y[0] is 0, use 0 instead of src2
        uint addend = (cpu.Y & 1) != 0 ? src2 : 0;
        uint result = shifted + addend;

        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);

        // Shift Y right by 1, putting old src1[0] into Y[31]
        cpu.Y = (cpu.Y >> 1) | ((src1 & 1) << 31);

        ConditionCodes.SetICCAdd(ref cpu, shifted, addend, result);
    }
}
