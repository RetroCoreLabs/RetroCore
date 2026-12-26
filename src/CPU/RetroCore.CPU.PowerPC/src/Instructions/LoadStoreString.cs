// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Remaining load/store: LSWX, STSWX (string with XER byte count), DCBA, DST/DSTST/DSS.
/// </summary>
internal static partial class Instructions
{
    // ── LSWX (31/533): Load string indexed, byte count from XER ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 533, Mnemonic = "LSWX", Form = InstructionForm.X)]
    internal static void OpLSWX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int nb = cpu.XER_ByteCount;
        if (nb == 0) return;
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        int r = rt;
        int shift = 24;
        uint val = 0;
        for (int i = 0; i < nb; i++)
        {
            if (shift == 24) val = 0;
            val |= (uint)MemoryAccess.ReadByte(ref cpu, ea++) << shift;
            shift -= 8;
            if (shift < 0)
            {
                RegisterAccess.WriteGPR(ref cpu, r, val);
                r = (r + 1) & 31;
                shift = 24;
            }
        }
        if (shift != 24)
            RegisterAccess.WriteGPR(ref cpu, r, val);
    }

    // ── STSWX (31/661): Store string indexed, byte count from XER ─────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 661, Mnemonic = "STSWX", Form = InstructionForm.X)]
    internal static void OpSTSWX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        int nb = cpu.XER_ByteCount;
        if (nb == 0) return;
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        int r = rs;
        int shift = 24;
        uint val = RegisterAccess.ReadGPR(ref cpu, r);
        for (int i = 0; i < nb; i++)
        {
            MemoryAccess.WriteByte(ref cpu, ea++, (byte)(val >> shift));
            shift -= 8;
            if (shift < 0)
            {
                r = (r + 1) & 31;
                val = RegisterAccess.ReadGPR(ref cpu, r);
                shift = 24;
            }
        }
    }

    // ── DCBA (31/758): Data cache block allocate (NOP for emulator) ───────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 758, Mnemonic = "DCBA", Form = InstructionForm.X)]
    internal static void OpDCBA(ref CpuState cpu, uint instr) { }

    // ── DST (31/342): Data stream touch (NOP for emulator) ────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 342, Mnemonic = "DST", Form = InstructionForm.X)]
    internal static void OpDST(ref CpuState cpu, uint instr) { }

    // ── DSTST (31/374): Data stream touch for store (NOP) ─────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 374, Mnemonic = "DSTST", Form = InstructionForm.X)]
    internal static void OpDSTST(ref CpuState cpu, uint instr) { }

    // ── DSS (31/822): Data stream stop (NOP) ──────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 822, Mnemonic = "DSS", Form = InstructionForm.X)]
    internal static void OpDSS(ref CpuState cpu, uint instr) { }

    // ── ECIWX (31/310): External control in word indexed (NOP) ────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 310, Mnemonic = "ECIWX", Form = InstructionForm.X)]
    internal static void OpECIWX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, 0);
    }

    // ── ECOWX (31/438): External control out word indexed (NOP) ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 438, Mnemonic = "ECOWX", Form = InstructionForm.X)]
    internal static void OpECOWX(ref CpuState cpu, uint instr) { }
}
