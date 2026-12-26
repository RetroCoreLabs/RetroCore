// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Additional load/store instructions: indexed halfword/update variants,
/// byte-reversed, atomic (lwarx/stwcx.), multiple, string.
/// </summary>
internal static partial class Instructions
{
    // ═══════════════════════════════════════════════════════════════════════
    //  HALFWORD INDEXED & UPDATE VARIANTS
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 41, Mnemonic = "LHZU", Form = InstructionForm.D)]
    internal static void OpLHZU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadHalf(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 279, Mnemonic = "LHZX", Form = InstructionForm.X)]
    internal static void OpLHZX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadHalf(ref cpu, ea));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 311, Mnemonic = "LHZUX", Form = InstructionForm.X)]
    internal static void OpLHZUX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadHalf(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 43, Mnemonic = "LHAU", Form = InstructionForm.D)]
    internal static void OpLHAU(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, (uint)(int)(short)MemoryAccess.ReadHalf(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 343, Mnemonic = "LHAX", Form = InstructionForm.X)]
    internal static void OpLHAX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, (uint)(int)(short)MemoryAccess.ReadHalf(ref cpu, ea));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 375, Mnemonic = "LHAUX", Form = InstructionForm.X)]
    internal static void OpLHAUX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, (uint)(int)(short)MemoryAccess.ReadHalf(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 55, Mnemonic = "LWZUX", Form = InstructionForm.X)]
    internal static void OpLWZUX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWord(ref cpu, ea));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  STORE INDEXED & UPDATE VARIANTS
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 215, Mnemonic = "STBX", Form = InstructionForm.X)]
    internal static void OpSTBX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteByte(ref cpu, ea, (byte)RegisterAccess.ReadGPR(ref cpu, rs));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 247, Mnemonic = "STBUX", Form = InstructionForm.X)]
    internal static void OpSTBUX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteByte(ref cpu, ea, (byte)RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 45, Mnemonic = "STHU", Form = InstructionForm.D)]
    internal static void OpSTHU(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        MemoryAccess.WriteHalf(ref cpu, ea, (ushort)RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 407, Mnemonic = "STHX", Form = InstructionForm.X)]
    internal static void OpSTHX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteHalf(ref cpu, ea, (ushort)RegisterAccess.ReadGPR(ref cpu, rs));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 439, Mnemonic = "STHUX", Form = InstructionForm.X)]
    internal static void OpSTHUX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteHalf(ref cpu, ea, (ushort)RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 183, Mnemonic = "STWUX", Form = InstructionForm.X)]
    internal static void OpSTWUX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
        RegisterAccess.WriteGPR(ref cpu, ra, ea);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  BYTE-REVERSED LOAD/STORE
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 790, Mnemonic = "LHBRX", Form = InstructionForm.X)]
    internal static void OpLHBRX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadHalfReversed(ref cpu, ea));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 534, Mnemonic = "LWBRX", Form = InstructionForm.X)]
    internal static void OpLWBRX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWordReversed(ref cpu, ea));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 918, Mnemonic = "STHBRX", Form = InstructionForm.X)]
    internal static void OpSTHBRX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteHalfReversed(ref cpu, ea, (ushort)RegisterAccess.ReadGPR(ref cpu, rs));
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 662, Mnemonic = "STWBRX", Form = InstructionForm.X)]
    internal static void OpSTWBRX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        MemoryAccess.WriteWordReversed(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  ATOMIC: LWARX / STWCX.
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 20, Mnemonic = "LWARX", Form = InstructionForm.X)]
    internal static void OpLWARX(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        RegisterAccess.WriteGPR(ref cpu, rt, MemoryAccess.ReadWord(ref cpu, ea));
        cpu.ReservationAddr = ea;
        cpu.ReservationValid = 1;
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 150, Mnemonic = "STWCX.", Form = InstructionForm.X)]
    internal static void OpSTWCX(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);

        int cr0;
        if (cpu.ReservationValid != 0 && cpu.ReservationAddr == ea)
        {
            MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, rs));
            cr0 = ConditionCodes.CR_EQ; // Success
            cpu.ReservationValid = 0;
        }
        else
        {
            cr0 = 0; // Failure
        }

        if (cpu.XER_SO != 0) cr0 |= ConditionCodes.CR_SO;
        RegisterAccess.WriteCRField(ref cpu, 0, cr0);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  LOAD/STORE MULTIPLE
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 46, Mnemonic = "LMW", Form = InstructionForm.D)]
    internal static void OpLMW(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        for (int r = rt; r < 32; r++)
        {
            RegisterAccess.WriteGPR(ref cpu, r, MemoryAccess.ReadWord(ref cpu, ea));
            ea += 4;
        }
    }

    [Opcode(PrimaryOpcode = 47, Mnemonic = "STMW", Form = InstructionForm.D)]
    internal static void OpSTMW(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + (uint)FieldExtract.SIMM(instr);
        for (int r = rs; r < 32; r++)
        {
            MemoryAccess.WriteWord(ref cpu, ea, RegisterAccess.ReadGPR(ref cpu, r));
            ea += 4;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  LOAD/STORE STRING
    // ═══════════════════════════════════════════════════════════════════════

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 597, Mnemonic = "LSWI", Form = InstructionForm.X)]
    internal static void OpLSWI(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int nb = FieldExtract.RB(instr);
        if (nb == 0) nb = 32;
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra);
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

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 725, Mnemonic = "STSWI", Form = InstructionForm.X)]
    internal static void OpSTSWI(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int ra = FieldExtract.RA(instr);
        int nb = FieldExtract.RB(instr);
        if (nb == 0) nb = 32;
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra);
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
}
