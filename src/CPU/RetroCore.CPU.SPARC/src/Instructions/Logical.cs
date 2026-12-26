//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

internal static partial class Instructions
{
    // ── AND ──────────────────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x01, Mnemonic = "AND")]
    internal static void OpAND(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1 & src2);
    }

    [Opcode(Op = 2, Op3 = 0x11, Mnemonic = "ANDcc")]
    internal static void OpANDcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 & src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    [Opcode(Op = 2, Op3 = 0x05, Mnemonic = "ANDN")]
    internal static void OpANDN(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1 & ~src2);
    }

    [Opcode(Op = 2, Op3 = 0x15, Mnemonic = "ANDNcc")]
    internal static void OpANDNcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 & ~src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    // ── OR ───────────────────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x02, Mnemonic = "OR")]
    internal static void OpOR(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1 | src2);
    }

    [Opcode(Op = 2, Op3 = 0x12, Mnemonic = "ORcc")]
    internal static void OpORcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 | src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    [Opcode(Op = 2, Op3 = 0x06, Mnemonic = "ORN")]
    internal static void OpORN(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1 | ~src2);
    }

    [Opcode(Op = 2, Op3 = 0x16, Mnemonic = "ORNcc")]
    internal static void OpORNcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 | ~src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    // ── XOR ──────────────────────────────────────────────────────────

    [Opcode(Op = 2, Op3 = 0x03, Mnemonic = "XOR")]
    internal static void OpXOR(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), src1 ^ src2);
    }

    [Opcode(Op = 2, Op3 = 0x13, Mnemonic = "XORcc")]
    internal static void OpXORcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = src1 ^ src2;
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }

    [Opcode(Op = 2, Op3 = 0x07, Mnemonic = "XNOR")]
    internal static void OpXNOR(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), ~(src1 ^ src2));
    }

    [Opcode(Op = 2, Op3 = 0x17, Mnemonic = "XNORcc")]
    internal static void OpXNORcc(ref CpuState cpu, uint instr)
    {
        uint src1 = RegisterAccess.ReadReg(ref cpu, FieldExtract.RS1(instr));
        uint src2 = FieldExtract.GetOperand2(ref cpu, instr);
        uint result = ~(src1 ^ src2);
        RegisterAccess.WriteReg(ref cpu, FieldExtract.RD(instr), result);
        ConditionCodes.SetICCLogical(ref cpu, result);
    }
}
