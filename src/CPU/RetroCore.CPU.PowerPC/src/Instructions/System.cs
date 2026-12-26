// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PowerPC;

internal static partial class Instructions
{
    // ── MFSPR (opcode 31/339): RT = SPR ───────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 339, Mnemonic = "MFSPR", Form = InstructionForm.XFX)]
    internal static void OpMFSPR(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int spr = FieldExtract.SPR(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, RegisterAccess.ReadSPR(ref cpu, spr));
    }

    // ── MTSPR (opcode 31/467): SPR = RS ───────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 467, Mnemonic = "MTSPR", Form = InstructionForm.XFX)]
    internal static void OpMTSPR(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int spr = FieldExtract.SPR(instr);
        RegisterAccess.WriteSPR(ref cpu, spr, RegisterAccess.ReadGPR(ref cpu, rs));
    }

    // ── MFCR (opcode 31/19): RT = CR ──────────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 19, Mnemonic = "MFCR", Form = InstructionForm.X)]
    internal static void OpMFCR(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, cpu.CR);
    }

    // ── MTCRF (opcode 31/144): CR fields = RS (selected by FXM) ──────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 144, Mnemonic = "MTCRF", Form = InstructionForm.XFX)]
    internal static void OpMTCRF(ref CpuState cpu, uint instr)
    {
        int rs = FieldExtract.RT(instr);
        int fxm = FieldExtract.FXM(instr);
        uint val = RegisterAccess.ReadGPR(ref cpu, rs);

        uint mask = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((fxm & (0x80 >> i)) != 0)
                mask |= (0xFu << (28 - (i << 2)));
        }
        cpu.CR = (cpu.CR & ~mask) | (val & mask);
    }

    // ── MFMSR (opcode 31/83): RT = MSR ───────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 83, Mnemonic = "MFMSR", Form = InstructionForm.X)]
    internal static void OpMFMSR(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        RegisterAccess.WriteGPR(ref cpu, rt, cpu.MSR);
    }

    // ── MFTB (opcode 31/371): RT = TBR ───────────────────────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 371, Mnemonic = "MFTB", Form = InstructionForm.XFX)]
    internal static void OpMFTB(ref CpuState cpu, uint instr)
    {
        int rt = FieldExtract.RT(instr);
        int tbr = FieldExtract.SPR(instr);
        uint value = tbr switch
        {
            268 => cpu.TBL,
            269 => cpu.TBU,
            _ => 0
        };
        RegisterAccess.WriteGPR(ref cpu, rt, value);
    }

    // ── SYNC (opcode 31/598): Memory barrier (NOP for emulator) ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 598, Mnemonic = "SYNC", Form = InstructionForm.X)]
    internal static void OpSYNC(ref CpuState cpu, uint instr) { }

    // ── ISYNC (opcode 19/150): Instruction sync (NOP for emulator) ────────
    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 150, Mnemonic = "ISYNC", Form = InstructionForm.XL)]
    internal static void OpISYNC(ref CpuState cpu, uint instr) { }

    // ── EIEIO (opcode 31/854): Enforce in-order I/O (NOP) ─────────────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 854, Mnemonic = "EIEIO", Form = InstructionForm.X)]
    internal static void OpEIEIO(ref CpuState cpu, uint instr) { }

    // ── DCBF/DCBI/DCBST/DCBT/DCBTST/DCBZ/ICBI: Cache ops (NOP) ───────────
    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 86, Mnemonic = "DCBF", Form = InstructionForm.X)]
    internal static void OpDCBF(ref CpuState cpu, uint instr) { }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 470, Mnemonic = "DCBI", Form = InstructionForm.X)]
    internal static void OpDCBI(ref CpuState cpu, uint instr) { }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 54, Mnemonic = "DCBST", Form = InstructionForm.X)]
    internal static void OpDCBST(ref CpuState cpu, uint instr) { }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 278, Mnemonic = "DCBT", Form = InstructionForm.X)]
    internal static void OpDCBT(ref CpuState cpu, uint instr) { }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 246, Mnemonic = "DCBTST", Form = InstructionForm.X)]
    internal static void OpDCBTST(ref CpuState cpu, uint instr) { }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 1014, Mnemonic = "DCBZ", Form = InstructionForm.X)]
    internal static void OpDCBZ(ref CpuState cpu, uint instr)
    {
        // DCBZ zeros a cache block (32 bytes typically)
        int ra = FieldExtract.RA(instr);
        int rb = FieldExtract.RB(instr);
        uint ea = RegisterAccess.ReadGPR_or_0(ref cpu, ra) + RegisterAccess.ReadGPR(ref cpu, rb);
        ea &= 0xFFFFFFE0; // Align to 32-byte boundary
        for (int i = 0; i < 32; i += 4)
            MemoryAccess.WriteWord(ref cpu, ea + (uint)i, 0);
    }

    [Opcode(PrimaryOpcode = 31, ExtendedOpcode = 982, Mnemonic = "ICBI", Form = InstructionForm.X)]
    internal static void OpICBI(ref CpuState cpu, uint instr) { }

    // ── CR Logical Operations (opcode 19) ──────────────────────────────────

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 257, Mnemonic = "CRAND", Form = InstructionForm.XL)]
    internal static void OpCRAND(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = RegisterAccess.ReadCRBit(ref cpu, ba) & RegisterAccess.ReadCRBit(ref cpu, bb);
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 449, Mnemonic = "CROR", Form = InstructionForm.XL)]
    internal static void OpCROR(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = RegisterAccess.ReadCRBit(ref cpu, ba) | RegisterAccess.ReadCRBit(ref cpu, bb);
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 193, Mnemonic = "CRXOR", Form = InstructionForm.XL)]
    internal static void OpCRXOR(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = RegisterAccess.ReadCRBit(ref cpu, ba) ^ RegisterAccess.ReadCRBit(ref cpu, bb);
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 33, Mnemonic = "CRNOR", Form = InstructionForm.XL)]
    internal static void OpCRNOR(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = (RegisterAccess.ReadCRBit(ref cpu, ba) | RegisterAccess.ReadCRBit(ref cpu, bb)) ^ 1;
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 289, Mnemonic = "CREQV", Form = InstructionForm.XL)]
    internal static void OpCREQV(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = (RegisterAccess.ReadCRBit(ref cpu, ba) ^ RegisterAccess.ReadCRBit(ref cpu, bb)) ^ 1;
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 129, Mnemonic = "CRANDC", Form = InstructionForm.XL)]
    internal static void OpCRANDC(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = RegisterAccess.ReadCRBit(ref cpu, ba) & (RegisterAccess.ReadCRBit(ref cpu, bb) ^ 1);
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 417, Mnemonic = "CRORC", Form = InstructionForm.XL)]
    internal static void OpCRORC(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = RegisterAccess.ReadCRBit(ref cpu, ba) | (RegisterAccess.ReadCRBit(ref cpu, bb) ^ 1);
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 225, Mnemonic = "CRNAND", Form = InstructionForm.XL)]
    internal static void OpCRNAND(ref CpuState cpu, uint instr)
    {
        int bt = FieldExtract.RT(instr);
        int ba = FieldExtract.RA(instr);
        int bb = FieldExtract.RB(instr);
        int result = (RegisterAccess.ReadCRBit(ref cpu, ba) & RegisterAccess.ReadCRBit(ref cpu, bb)) ^ 1;
        RegisterAccess.WriteCRBit(ref cpu, bt, result);
    }

    // ── MCRF (opcode 19/0): Copy CR field ──────────────────────────────────
    [Opcode(PrimaryOpcode = 19, ExtendedOpcode = 0, Mnemonic = "MCRF", Form = InstructionForm.XL)]
    internal static void OpMCRF(ref CpuState cpu, uint instr)
    {
        int bf = FieldExtract.BF(instr);
        int bfa = FieldExtract.RA(instr) >> 2; // bits 11-13
        RegisterAccess.WriteCRField(ref cpu, bf, RegisterAccess.ReadCRField(ref cpu, bfa));
    }
}
