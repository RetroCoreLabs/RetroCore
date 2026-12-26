//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction extension (<see cref="S370Facility.InstructionExtension"/>), first pass:
    /// the later IBM general instructions on 32-bit registers and storage that MVS 3.8J turnkey
    /// 5 switches on. Immediate, relative-branch, relative-long, long-displacement, distinct-
    /// operands, load/store-on-condition, interlocked-access, compare-and-branch, logical
    /// multiply/divide, add/subtract with carry, reversed load/store, the storage-immediate
    /// instructions, MOVE STRING, COMPARE LOGICAL STRING, SEARCH STRING, CHECKSUM and
    /// TRANSLATE AND TEST REVERSE.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> IBM z/Architecture Principles of Operation, SA22-7832-13 (2022),
    /// chapter 7 "General Instructions"; page numbers below are from it. Each instruction is
    /// run as that manual defines it for the 24-bit addressing mode and for bits 32-63 of a
    /// general register, which are the 32 bits of a System/370 register. This mapping (System/370
    /// = 24-bit mode, register = bits 32-63) is this core's choice: IBM defines no System/370
    /// mode for these instructions.</para>
    /// <para><b>Alignment.</b> Most of these instructions take any operand alignment. The
    /// exceptions are checked here, outside <see cref="S370Cpu.CheckOperand"/> (which skips
    /// alignment on System/370): the relative-long word forms (LRL, STRL, CRL, CLRL) and the
    /// interlocked-access forms (LAA, LAAL, LAN, LAO, LAX) need a word boundary.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        /// <summary>
        /// The amount of a string, checksum or search operation this core does before it sets
        /// condition code 3: 256 bytes. The manual leaves the amount to the CPU, "at least one"
        /// for MVST and "at least 256" for CLST and SRST (pages 7-305, 7-167, 7-377); 256 meets
        /// every one of them.
        /// </summary>
        private const int StringUnit = 256;

        // ================================================================ immediate (RI, RIL)

        /// <summary>LHI R1,I2 (A7x8): the 16-bit immediate sign-extended into R1. CC unchanged. Page 7-279.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LHI(S370Cpu cpu, ulong i) => cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)S370Fields.I16(i));

        /// <summary>AHI R1,I2 (A7xA): signed add of the sign-extended immediate; CC and overflow as ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AHI(S370Cpu cpu, ulong i) => Add(cpu, S370Fields.R1(i), (uint)S370Fields.I16(i));

        /// <summary>MHI R1,I2 (A7xC): low 32 bits of the signed product; no overflow indication, CC unchanged. Page 7-309.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MHI(S370Cpu cpu, ulong i) => MultiplySingle(cpu, S370Fields.R1(i), S370Fields.I16(i));

        /// <summary>CHI R1,I2 (A7xE): signed compare with the sign-extended immediate. Page 7-151.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CHI(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), S370Fields.I16(i));
        }

        /// <summary>TMLH R1,I2 (A7x0, also TMH): bits 0-15 of the 32-bit register under the 16-bit mask. Page 7-416.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TMLH(S370Cpu cpu, ulong i)
            => cpu.Registers.ConditionCode = TestUnderMask16(cpu.Registers.GetGeneral(S370Fields.R1(i)) >> 16, S370Fields.U16(i));

        /// <summary>TMLL R1,I2 (A7x1, also TML): bits 16-31 of the 32-bit register under the 16-bit mask. Page 7-416.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TMLL(S370Cpu cpu, ulong i)
            => cpu.Registers.ConditionCode = TestUnderMask16(cpu.Registers.GetGeneral(S370Fields.R1(i)) & 0xFFFF, S370Fields.U16(i));

        /// <summary>IILH R1,I2 (A5x2): the immediate replaces bits 0-15 of the 32-bit register. CC unchanged. Page 7-266.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void IILH(S370Cpu cpu, ulong i) => SetHalf(cpu, i, true, S370Fields.U16(i));

        /// <summary>IILL R1,I2 (A5x3): the immediate replaces bits 16-31. CC unchanged. Page 7-266.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void IILL(S370Cpu cpu, ulong i) => SetHalf(cpu, i, false, S370Fields.U16(i));

        /// <summary>NILH R1,I2 (A5x6): AND into bits 0-15; CC from those 16 result bits. Page 7-34.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NILH(S370Cpu cpu, ulong i) => LogicHalf(cpu, i, true, 0);

        /// <summary>NILL R1,I2 (A5x7): AND into bits 16-31. Page 7-34.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NILL(S370Cpu cpu, ulong i) => LogicHalf(cpu, i, false, 0);

        /// <summary>OILH R1,I2 (A5xA): OR into bits 0-15. Page 7-316.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OILH(S370Cpu cpu, ulong i) => LogicHalf(cpu, i, true, 1);

        /// <summary>OILL R1,I2 (A5xB): OR into bits 16-31. Page 7-316.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OILL(S370Cpu cpu, ulong i) => LogicHalf(cpu, i, false, 1);

        /// <summary>
        /// LLILH R1,I2 (A5xE): the immediate into bits 0-15, zeros elsewhere. CC unchanged. Page
        /// 7-284. "Zeros elsewhere" covers the hidden high half too (bits 0-31 of the 64-bit
        /// register, <see cref="CpuStateS370.GPRH0"/>), as the reference implementation does in
        /// System/370 mode; only CSST function code 1 can see it.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLILH(S370Cpu cpu, ulong i) => LoadLogicalImmediate(cpu, S370Fields.R1(i), S370Fields.U16(i) << 16);

        /// <summary>LLILL R1,I2 (A5xF): the immediate into bits 16-31, zeros elsewhere (the hidden high half too, as LLILH). CC unchanged. Page 7-284.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLILL(S370Cpu cpu, ulong i) => LoadLogicalImmediate(cpu, S370Fields.R1(i), S370Fields.U16(i));

        /// <summary>IILF R1,I2 (C0x9): the 32-bit immediate replaces the register. CC unchanged. Page 7-266.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void IILF(S370Cpu cpu, ulong i) => cpu.Registers.SetGeneral(S370Fields.R1(i), S370Fields.I32(i));

        /// <summary>LLILF R1,I2 (C0xF): on the 32-bit register the same result as IILF; unlike IILF it also zeroes the hidden high half (as LLILH). CC unchanged. Page 7-284.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLILF(S370Cpu cpu, ulong i) => LoadLogicalImmediate(cpu, S370Fields.R1(i), S370Fields.I32(i));

        /// <summary>NILF R1,I2 (C0xB): AND; CC 0 zero, 1 not zero. Page 7-34.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NILF(S370Cpu cpu, ulong i) => LogicFull(cpu, S370Fields.R1(i), S370Fields.I32(i), 0);

        /// <summary>OILF R1,I2 (C0xD): OR. Page 7-316.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OILF(S370Cpu cpu, ulong i) => LogicFull(cpu, S370Fields.R1(i), S370Fields.I32(i), 1);

        /// <summary>XILF R1,I2 (C0x7): exclusive OR. Page 7-259.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XILF(S370Cpu cpu, ulong i) => LogicFull(cpu, S370Fields.R1(i), S370Fields.I32(i), 2);

        /// <summary>MSFI R1,I2 (C2x1): low 32 bits of the signed product, CC unchanged. Page 7-311.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MSFI(S370Cpu cpu, ulong i) => MultiplySingle(cpu, S370Fields.R1(i), (int)S370Fields.I32(i));

        /// <summary>SLFI R1,I2 (C2x5): logical subtract of the immediate. Page 7-401.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLFI(S370Cpu cpu, ulong i) => SubLogical(cpu, S370Fields.R1(i), S370Fields.I32(i));

        /// <summary>AFI R1,I2 (C2x9): signed add, CC and overflow as ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AFI(S370Cpu cpu, ulong i) => Add(cpu, S370Fields.R1(i), S370Fields.I32(i));

        /// <summary>ALFI R1,I2 (C2xB): logical add. Page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALFI(S370Cpu cpu, ulong i) => AddLogical(cpu, S370Fields.R1(i), S370Fields.I32(i));

        /// <summary>CFI R1,I2 (C2xD): signed compare. Page 7-136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CFI(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)S370Fields.I32(i));
        }

        /// <summary>CLFI R1,I2 (C2xF): unsigned compare. Page 7-153.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLFI(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), S370Fields.I32(i));
        }

        // ================================================================ relative branches

        /// <summary>BRC M1,RI2 (A7x4): branch relative on the condition-code mask. Page 7-46.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRC(S370Cpu cpu, ulong i)
        {
            if (Taken(S370Fields.R1(i), cpu.Registers.ConditionCode)) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>BRCL M1,RI2 (C0x4): BRC with a 32-bit offset. Page 7-46.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRCL(S370Cpu cpu, ulong i)
        {
            if (Taken(S370Fields.R1(i), cpu.Registers.ConditionCode)) cpu.SuccessfulBranch(cpu.BranchRelative((int)S370Fields.I32(i)));
        }

        /// <summary>
        /// BASR R1,R2 (0D): the updated instruction address with bits 0-7 zero goes to R1, then
        /// branch to bits 8-31 of R2 unless R2 is 0. GA22-7000-7 page 7-9. The branch address is
        /// taken before the link is loaded. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BASR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r2 = S370Fields.R2(i);
            uint target = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            r.SetGeneral(S370Fields.R1(i), r.PC & S370Cpu.AddressMask24);
            if (r2 != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BAS R1,D2(X2,B2) (4D): the updated instruction address with bits 0-7 zero goes to R1,
        /// then branch to the second-operand address. GA22-7000-7 page 7-9. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BAS(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressRX(i);
            S370Registers r = cpu.Registers;
            r.SetGeneral(S370Fields.R1(i), r.PC & S370Cpu.AddressMask24);
            cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BRAS R1,RI2 (A7x5): link information as BRANCH AND SAVE, then branch relative. In the
        /// 24-bit addressing mode the link is the updated instruction address with bits 0-7 zero
        /// (page 7-36, BAS; page 7-45, BRAS).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRAS(S370Cpu cpu, ulong i)
        {
            uint target = cpu.BranchRelative(S370Fields.I16(i));
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Registers.PC & S370Cpu.AddressMask24);
            cpu.SuccessfulBranch(target);
        }

        /// <summary>BRASL R1,RI2 (C0x5): BRAS with a 32-bit offset. Page 7-45.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRASL(S370Cpu cpu, ulong i)
        {
            uint target = cpu.BranchRelative((int)S370Fields.I32(i));
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Registers.PC & S370Cpu.AddressMask24);
            cpu.SuccessfulBranch(target);
        }

        /// <summary>BRCT R1,RI2 (A7x6): one is subtracted from R1; branch relative when the result is not zero. Page 7-47.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRCT(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint v = r.GetGeneral(r1) - 1;
            r.SetGeneral(r1, v);
            if (v != 0) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>BRXH R1,R3,RI2 (84): BXH with a relative branch address. Page 7-48.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRXH(S370Cpu cpu, ulong i)
        {
            if (IndexStepRelative(cpu, i) > 0) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>BRXLE R1,R3,RI2 (85): BXLE with a relative branch address. Page 7-48.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BRXLE(S370Cpu cpu, ulong i)
        {
            if (IndexStepRelative(cpu, i) <= 0) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        // ================================================================ compare and branch (RIE, RRS, RIS)

        /// <summary>CRJ R1,R2,M3,RI4 (EC..76): signed compare, branch relative when the M3 bit for the result is one. CC unchanged. Page 7-137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CRJ(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int cmp = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)r.GetGeneral(S370Fields.R2(i)));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>CLRJ R1,R2,M3,RI4 (EC..77): unsigned compare and branch relative. Page 7-155.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLRJ(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int cmp = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), r.GetGeneral(S370Fields.R2(i)));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>CIJ R1,I2,M3,RI4 (EC..7E): compare with the sign-extended 8-bit immediate, branch relative. Page 7-137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CIJ(S370Cpu cpu, ulong i)
        {
            int cmp = CompareSigned((int)cpu.Registers.GetGeneral(S370Fields.R1(i)), S370Fields.I8At32(i));
            if (CompareMaskTaken(S370Fields.R2(i), cmp)) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>CLIJ R1,I2,M3,RI4 (EC..7F): unsigned compare with the 8-bit immediate (zero-extended), branch relative. Page 7-155.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLIJ(S370Cpu cpu, ulong i)
        {
            int cmp = CompareUnsigned(cpu.Registers.GetGeneral(S370Fields.R1(i)), (uint)(byte)S370Fields.I8At32(i));
            if (CompareMaskTaken(S370Fields.R2(i), cmp)) cpu.SuccessfulBranch(cpu.BranchRelative(S370Fields.I16(i)));
        }

        /// <summary>CRB R1,R2,M3,D4(B4) (EC..F6): signed compare, branch to D4(B4). Page 7-137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CRB(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressBD1(i);
            S370Registers r = cpu.Registers;
            int cmp = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)r.GetGeneral(S370Fields.R2(i)));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.SuccessfulBranch(target);
        }

        /// <summary>CLRB R1,R2,M3,D4(B4) (EC..F7): unsigned compare, branch to D4(B4). Page 7-155.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLRB(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressBD1(i);
            S370Registers r = cpu.Registers;
            int cmp = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), r.GetGeneral(S370Fields.R2(i)));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.SuccessfulBranch(target);
        }

        /// <summary>CIB R1,I2,M3,D4(B4) (EC..FE): compare with the sign-extended 8-bit immediate, branch to D4(B4). Page 7-137.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CIB(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressBD1(i);
            int cmp = CompareSigned((int)cpu.Registers.GetGeneral(S370Fields.R1(i)), S370Fields.I8At32(i));
            if (CompareMaskTaken(S370Fields.R2(i), cmp)) cpu.SuccessfulBranch(target);
        }

        /// <summary>CLIB R1,I2,M3,D4(B4) (EC..FF): unsigned compare with the 8-bit immediate, branch to D4(B4). Page 7-155.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLIB(S370Cpu cpu, ulong i)
        {
            uint target = cpu.AddressBD1(i);
            int cmp = CompareUnsigned(cpu.Registers.GetGeneral(S370Fields.R1(i)), (uint)(byte)S370Fields.I8At32(i));
            if (CompareMaskTaken(S370Fields.R2(i), cmp)) cpu.SuccessfulBranch(target);
        }

        // ================================================================ relative long (RIL)

        /// <summary>
        /// LARL R1,RI2 (C0x0): the relative address into R1; in the 24-bit mode bits 0-7 of the
        /// 32-bit register become zero. CC unchanged. Page 7-270.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LARL(S370Cpu cpu, ulong i) => cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.AddressRelative((int)S370Fields.I32(i)));

        /// <summary>LRL R1,RI2 (C4xD): load a word at a relative address; the word must be on a word boundary. Page 7-267.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!Aligned(cpu, a, 4) || !cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read32(a));
        }

        /// <summary>STRL R1,RI2 (C4xF): store a word at a relative address on a word boundary. Page 7-388.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!Aligned(cpu, a, 4) || !cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>LHRL R1,RI2 (C4x5): load a sign-extended halfword at a relative address. Page 7-279.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LHRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)(int)(short)cpu.Read16(a));
        }

        /// <summary>LLHRL R1,RI2 (C4x2): load a zero-extended halfword at a relative address. Page 7-283.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLHRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read16(a));
        }

        /// <summary>STHRL R1,RI2 (C4x7): store bits 16-31 at a relative address. Page 7-395.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STHRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!cpu.CheckOperand(a, 2, 1, true)) return;
            cpu.Write16(a, (ushort)cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>CRL R1,RI2 (C6xD): signed compare with a word at a relative address (word boundary). Page 7-136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!Aligned(cpu, a, 4) || !cpu.CheckOperand(a, 4, 1, false)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)cpu.Read32(a));
        }

        /// <summary>CLRL R1,RI2 (C6xF): unsigned compare with a word at a relative address (word boundary). Page 7-154.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!Aligned(cpu, a, 4) || !cpu.CheckOperand(a, 4, 1, false)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), cpu.Read32(a));
        }

        /// <summary>CHRL R1,RI2 (C6x5): signed compare with a sign-extended halfword at a relative address. Page 7-151.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CHRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (short)cpu.Read16(a));
        }

        /// <summary>CLHRL R1,RI2 (C6x7): unsigned compare with a zero-extended halfword at a relative address. Page 7-154.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLHRL(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRelative((int)S370Fields.I32(i));
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), cpu.Read16(a));
        }

        /// <summary>
        /// EXRL R1,RI2 (C6x0): EXECUTE with the subject at a relative address. The ILC is 3;
        /// the subject may not be EXECUTE or EXECUTE RELATIVE LONG. Page 7-259.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void EXRL(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.R1(i);
            byte or = r1 == 0 ? (byte)0 : (byte)cpu.Registers.GetGeneral(r1);
            cpu.ExecuteSubject(cpu.AddressRelative((int)S370Fields.I32(i)), or);
        }

        /// <summary>
        /// PFDRL M1,RI2 (C6x2) and PFD M1,D2(X2,B2) (E3..36): prefetch data. Page 7-370: the
        /// instruction only signals intended use to the CPU's cache; it recognizes no access
        /// exceptions and has no result the program can observe. This core has no cache, so the
        /// operation is complete once decoded.
        /// </summary>
        /// <param name="cpu">The CPU (unused).</param>
        /// <param name="i">The instruction (unused).</param>
        public static void PFD(S370Cpu cpu, ulong i)
        {
        }

        // ================================================================ RRE / RRF

        /// <summary>MSR R1,R2 (B252): low 32 bits of the signed product, CC unchanged. Page 7-310.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MSR(S370Cpu cpu, ulong i)
            => MultiplySingle(cpu, S370Fields.RreR1(i), (int)cpu.Registers.GetGeneral(S370Fields.RreR2(i)));

        /// <summary>LBR R1,R2 (B926): bits 24-31 of R2 sign-extended into R1. Page 7-275.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LBR(S370Cpu cpu, ulong i)
            => cpu.Registers.SetGeneral(S370Fields.RreR1(i), (uint)(int)(sbyte)cpu.Registers.GetGeneral(S370Fields.RreR2(i)));

        /// <summary>LHR R1,R2 (B927): bits 16-31 of R2 sign-extended into R1. Page 7-278.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LHR(S370Cpu cpu, ulong i)
            => cpu.Registers.SetGeneral(S370Fields.RreR1(i), (uint)(int)(short)cpu.Registers.GetGeneral(S370Fields.RreR2(i)));

        /// <summary>LLCR R1,R2 (B994): bits 24-31 of R2 zero-extended. Page 7-282.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLCR(S370Cpu cpu, ulong i)
            => cpu.Registers.SetGeneral(S370Fields.RreR1(i), cpu.Registers.GetGeneral(S370Fields.RreR2(i)) & 0xFF);

        /// <summary>LLHR R1,R2 (B995): bits 16-31 of R2 zero-extended. Page 7-283.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLHR(S370Cpu cpu, ulong i)
            => cpu.Registers.SetGeneral(S370Fields.RreR1(i), cpu.Registers.GetGeneral(S370Fields.RreR2(i)) & 0xFFFF);

        /// <summary>LRVR R1,R2 (B91F): the four bytes of R2 in reverse order. Page 7-290.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LRVR(S370Cpu cpu, ulong i)
            => cpu.Registers.SetGeneral(S370Fields.RreR1(i), ReverseBytes(cpu.Registers.GetGeneral(S370Fields.RreR2(i))));

        /// <summary>MLR R1,R2 (B996): unsigned R1+1 times R2, the 64-bit product into the even-odd pair R1. Page 7-309.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MLR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            if (!EvenRegister(cpu, r1)) return;
            MultiplyLogical(cpu, r1, cpu.Registers.GetGeneral(S370Fields.RreR2(i)));
        }

        /// <summary>DLR R1,R2 (B997): unsigned 64-bit pair divided by R2. Page 7-256.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void DLR(S370Cpu cpu, ulong i)
        {
            int r1 = S370Fields.RreR1(i);
            if (!EvenRegister(cpu, r1)) return;
            DivideLogical(cpu, r1, cpu.Registers.GetGeneral(S370Fields.RreR2(i)));
        }

        /// <summary>ALCR R1,R2 (B998): logical add with the carry (CC 2 or 3) added. Page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALCR(S370Cpu cpu, ulong i) => AddLogicalCarry(cpu, S370Fields.RreR1(i), cpu.Registers.GetGeneral(S370Fields.RreR2(i)));

        /// <summary>SLBR R1,R2 (B999): logical subtract with a borrow (CC 0 or 1) taken off. Page 7-402.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLBR(S370Cpu cpu, ulong i) => SubLogicalBorrow(cpu, S370Fields.RreR1(i), cpu.Registers.GetGeneral(S370Fields.RreR2(i)));

        /// <summary>LOCR R1,R2,M3 (B9F2): R2 into R1 when the M3 mask selects the condition code. Page 7-287.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LOCR(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (Taken(S370Fields.RrfR3(i), r.ConditionCode)) r.SetGeneral(S370Fields.RreR1(i), r.GetGeneral(S370Fields.RreR2(i)));
        }

        /// <summary>ARK R1,R2,R3 (B9F8): R2 + R3 into R1, CC and overflow as ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ARK(S370Cpu cpu, ulong i) => DistinctAdd(cpu, S370Fields.RreR1(i), RrfOp2(cpu, i), RrfOp3(cpu, i));

        /// <summary>SRK R1,R2,R3 (B9F9): R2 - R3 into R1, CC and overflow as SUBTRACT. Page 7-399.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRK(S370Cpu cpu, ulong i) => DistinctSub(cpu, S370Fields.RreR1(i), RrfOp2(cpu, i), RrfOp3(cpu, i));

        /// <summary>ALRK R1,R2,R3 (B9FA): logical R2 + R3. Page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALRK(S370Cpu cpu, ulong i)
        {
            ulong sum = (ulong)RrfOp2(cpu, i) + RrfOp3(cpu, i);
            SetLogical(cpu, S370Fields.RreR1(i), sum);
        }

        /// <summary>SLRK R1,R2,R3 (B9FB): logical R2 - R3. Page 7-401.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLRK(S370Cpu cpu, ulong i)
        {
            ulong sum = (ulong)RrfOp2(cpu, i) + (~RrfOp3(cpu, i)) + 1UL;
            SetLogical(cpu, S370Fields.RreR1(i), sum);
        }

        /// <summary>NRK R1,R2,R3 (B9F4): R2 AND R3 into R1. Page 7-32.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NRK(S370Cpu cpu, ulong i) => SetBitwise(cpu, S370Fields.RreR1(i), RrfOp2(cpu, i) & RrfOp3(cpu, i));

        /// <summary>ORK R1,R2,R3 (B9F6): R2 OR R3 into R1. Page 7-315.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ORK(S370Cpu cpu, ulong i) => SetBitwise(cpu, S370Fields.RreR1(i), RrfOp2(cpu, i) | RrfOp3(cpu, i));

        /// <summary>XRK R1,R2,R3 (B9F7): R2 XOR R3 into R1. Page 7-257.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XRK(S370Cpu cpu, ulong i) => SetBitwise(cpu, S370Fields.RreR1(i), RrfOp2(cpu, i) ^ RrfOp3(cpu, i));

        /// <summary>AHIK R1,R3,I2 (EC..D8): R3 plus the sign-extended immediate into R1, CC and overflow as ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AHIK(S370Cpu cpu, ulong i)
            => DistinctAdd(cpu, S370Fields.R1(i), cpu.Registers.GetGeneral(S370Fields.R2(i)), (uint)S370Fields.I16(i));

        /// <summary>
        /// ALHSIK R1,R3,I2 (EC..DA): logical R3 plus the sign-extended immediate; a negative
        /// immediate sets the CC as SUBTRACT LOGICAL would, which adding the sign-extended value
        /// gives exactly. Page 7-31.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALHSIK(S370Cpu cpu, ulong i)
        {
            ulong sum = (ulong)cpu.Registers.GetGeneral(S370Fields.R2(i)) + (uint)S370Fields.I16(i);
            SetLogical(cpu, S370Fields.R1(i), sum);
        }

        // ================================================================ RXY (20-bit displacement)

        /// <summary>LY R1,D2(X2,B2) (E3..58). Page 7-267.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LY(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read32(a));
        }

        /// <summary>LT R1,D2(X2,B2) (E3..12): load and test; CC from the sign. Page 7-273.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LT(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            uint v = cpu.Read32(a);
            cpu.Registers.SetGeneral(S370Fields.R1(i), v);
            SetSignCC(cpu, v);
        }

        /// <summary>STY R1,D2(X2,B2) (E3..50). Page 7-388.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STY(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>LB R1,D2(X2,B2) (E3..76): a sign-extended byte. Page 7-275.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LB(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 1, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)(int)(sbyte)cpu.Read8(a));
        }

        /// <summary>LHY R1,D2(X2,B2) (E3..78): a sign-extended halfword. Page 7-278.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LHY(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)(int)(short)cpu.Read16(a));
        }

        /// <summary>LLC R1,D2(X2,B2) (E3..94): a zero-extended byte. Page 7-282.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLC(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 1, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read8(a));
        }

        /// <summary>LLH R1,D2(X2,B2) (E3..95): a zero-extended halfword. Page 7-283.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LLH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read16(a));
        }

        /// <summary>LRV R1,D2(X2,B2) (E3..1E): a word with its bytes reversed. Page 7-290.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LRV(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), ReverseBytes(cpu.Read32(a)));
        }

        /// <summary>LRVH R1,D2(X2,B2) (E3..1F): a halfword reversed into bits 16-31; bits 0-15 unchanged. Page 7-290.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LRVH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            ushort h = cpu.Read16(a);
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            r.SetGeneral(r1, (r.GetGeneral(r1) & 0xFFFF0000u) | (uint)((h >> 8) | ((h & 0xFF) << 8)));
        }

        /// <summary>STRV R1,D2(X2,B2) (E3..3E): R1 stored with its bytes reversed. Page 7-398.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STRV(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, ReverseBytes(cpu.Registers.GetGeneral(S370Fields.R1(i))));
        }

        /// <summary>STRVH R1,D2(X2,B2) (E3..3F): bits 16-31 stored with the two bytes reversed. Page 7-398.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STRVH(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRXY(i);
            if (!cpu.CheckOperand(a, 2, 1, true)) return;
            uint v = cpu.Registers.GetGeneral(S370Fields.R1(i));
            cpu.Write16(a, (ushort)(((v & 0xFF) << 8) | ((v >> 8) & 0xFF)));
        }

        /// <summary>AY R1,D2(X2,B2) (E3..5A). Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) Add(cpu, S370Fields.R1(i), v);
        }

        /// <summary>SY R1,D2(X2,B2) (E3..5B). Page 7-399.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) Sub(cpu, S370Fields.R1(i), v);
        }

        /// <summary>ALY R1,D2(X2,B2) (E3..5E). Page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) AddLogical(cpu, S370Fields.R1(i), v);
        }

        /// <summary>SLY R1,D2(X2,B2) (E3..5F). Page 7-401.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) SubLogical(cpu, S370Fields.R1(i), v);
        }

        /// <summary>ALC R1,D2(X2,B2) (E3..98): logical add with carry. Page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALC(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) AddLogicalCarry(cpu, S370Fields.R1(i), v);
        }

        /// <summary>SLB R1,D2(X2,B2) (E3..99): logical subtract with borrow. Page 7-402.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLB(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) SubLogicalBorrow(cpu, S370Fields.R1(i), v);
        }

        /// <summary>CY R1,D2(X2,B2) (E3..59). Page 7-136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CY(S370Cpu cpu, ulong i)
        {
            if (!Word(cpu, i, out uint v)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), (int)v);
        }

        /// <summary>CLY R1,D2(X2,B2) (E3..55). Page 7-153.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLY(S370Cpu cpu, ulong i)
        {
            if (!Word(cpu, i, out uint v)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareUnsigned(r.GetGeneral(S370Fields.R1(i)), v);
        }

        /// <summary>NY R1,D2(X2,B2) (E3..54). Page 7-32.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void NY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) LogicFull(cpu, S370Fields.R1(i), v, 0);
        }

        /// <summary>OY R1,D2(X2,B2) (E3..56). Page 7-315.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void OY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) LogicFull(cpu, S370Fields.R1(i), v, 1);
        }

        /// <summary>XY R1,D2(X2,B2) (E3..57). Page 7-257.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void XY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) LogicFull(cpu, S370Fields.R1(i), v, 2);
        }

        /// <summary>MSY R1,D2(X2,B2) (E3..51): low 32 bits of the signed product. Page 7-310.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MSY(S370Cpu cpu, ulong i)
        {
            if (Word(cpu, i, out uint v)) MultiplySingle(cpu, S370Fields.R1(i), (int)v);
        }

        /// <summary>MS R1,D2(X2,B2) (71): low 32 bits of the signed product. Page 7-310.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MS(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressRX(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            MultiplySingle(cpu, S370Fields.R1(i), (int)cpu.Read32(a));
        }

        /// <summary>MFY R1,D2(X2,B2) (E3..5C): as MULTIPLY (M), R1 even. Page 7-307.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MFY(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            if (Word(cpu, i, out uint v)) Multiply(cpu, S370Fields.R1(i), (int)v);
        }

        /// <summary>ML R1,D2(X2,B2) (E3..96): unsigned multiply into the pair, R1 even. Page 7-309.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ML(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            if (Word(cpu, i, out uint v)) MultiplyLogical(cpu, S370Fields.R1(i), v);
        }

        /// <summary>DL R1,D2(X2,B2) (E3..97): unsigned divide of the pair, R1 even. Page 7-256.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void DL(S370Cpu cpu, ulong i)
        {
            if (!EvenR1(cpu, i)) return;
            if (Word(cpu, i, out uint v)) DivideLogical(cpu, S370Fields.R1(i), v);
        }

        /// <summary>AHY R1,D2(X2,B2) (E3..7A): halfword sign-extended, then ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AHY(S370Cpu cpu, ulong i)
        {
            if (Half(cpu, i, out int v)) Add(cpu, S370Fields.R1(i), (uint)v);
        }

        /// <summary>SHY R1,D2(X2,B2) (E3..7B). Page 7-400.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SHY(S370Cpu cpu, ulong i)
        {
            if (Half(cpu, i, out int v)) Sub(cpu, S370Fields.R1(i), (uint)v);
        }

        /// <summary>CHY R1,D2(X2,B2) (E3..79). Page 7-151.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CHY(S370Cpu cpu, ulong i)
        {
            if (!Half(cpu, i, out int v)) return;
            S370Registers r = cpu.Registers;
            r.ConditionCode = CompareSigned((int)r.GetGeneral(S370Fields.R1(i)), v);
        }

        /// <summary>MHY R1,D2(X2,B2) (E3..7C): low 32 bits of R1 times the halfword, CC unchanged. Page 7-308.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MHY(S370Cpu cpu, ulong i)
        {
            if (Half(cpu, i, out int v)) MultiplySingle(cpu, S370Fields.R1(i), v);
        }

        // ================================================================ RSY

        /// <summary>RLL R1,R3,D2(B2) (EB..1D): R3 rotated left by the low six address bits (modulo 32) into R1. CC unchanged. Page 7-371.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void RLL(S370Cpu cpu, ulong i)
        {
            int n = (int)(cpu.AddressLongBD(i) & 0x3F) & 31;
            uint v = cpu.Registers.GetGeneral(S370Fields.R2(i));
            cpu.Registers.SetGeneral(S370Fields.R1(i), (v << n) | (v >> ((32 - n) & 31)));
        }

        /// <summary>SLLK R1,R3,D2(B2) (EB..DF): R3 shifted left logically into R1. CC unchanged. Page 7-384.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLLK(S370Cpu cpu, ulong i)
        {
            int n = (int)(cpu.AddressLongBD(i) & 0x3F);
            uint v = cpu.Registers.GetGeneral(S370Fields.R2(i));
            cpu.Registers.SetGeneral(S370Fields.R1(i), n >= 32 ? 0u : v << n);
        }

        /// <summary>SRLK R1,R3,D2(B2) (EB..DE): R3 shifted right logically into R1. CC unchanged. Page 7-387.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRLK(S370Cpu cpu, ulong i)
        {
            int n = (int)(cpu.AddressLongBD(i) & 0x3F);
            uint v = cpu.Registers.GetGeneral(S370Fields.R2(i));
            cpu.Registers.SetGeneral(S370Fields.R1(i), n >= 32 ? 0u : v >> n);
        }

        /// <summary>SRAK R1,R3,D2(B2) (EB..DC): R3 shifted right arithmetically into R1; CC from the sign. Page 7-386.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRAK(S370Cpu cpu, ulong i)
        {
            int n = (int)(cpu.AddressLongBD(i) & 0x3F);
            int v = (int)cpu.Registers.GetGeneral(S370Fields.R2(i));
            uint result = (uint)(v >> (n > 31 ? 31 : n));
            cpu.Registers.SetGeneral(S370Fields.R1(i), result);
            SetSignCC(cpu, result);
        }

        /// <summary>
        /// SLAK R1,R3,D2(B2) (EB..DD): R3 shifted left arithmetically into R1, bit by bit as SLA
        /// (page 7-384); overflow gives CC 3 and the fixed-point-overflow interruption when the
        /// program mask allows it.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SLAK(S370Cpu cpu, ulong i)
        {
            int n = (int)(cpu.AddressLongBD(i) & 0x3F);
            ulong v = ShiftLeftArithmetic(cpu.Registers.GetGeneral(S370Fields.R2(i)), 32, n, out bool overflow);
            cpu.Registers.SetGeneral(S370Fields.R1(i), (uint)v);
            if (overflow)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, (uint)v);
        }

        /// <summary>LOC R1,D2(B2),M3 (EB..F2): load the word when M3 selects the condition code. Page 7-287.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <remarks>
        /// When the condition is not met, it is unpredictable whether access exceptions for the
        /// operand are recognized (page 7-287); this core recognizes none and does not touch storage.
        /// </remarks>
        public static void LOC(S370Cpu cpu, ulong i)
        {
            if (!Taken(S370Fields.R2(i), cpu.Registers.ConditionCode)) return;
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.SetGeneral(S370Fields.R1(i), cpu.Read32(a));
        }

        /// <summary>STOC R1,D2(B2),M3 (EB..F3): store the word when M3 selects the condition code. Page 7-397.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void STOC(S370Cpu cpu, ulong i)
        {
            if (!Taken(S370Fields.R2(i), cpu.Registers.ConditionCode)) return;
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, cpu.Registers.GetGeneral(S370Fields.R1(i)));
        }

        /// <summary>LAA R1,R3,D2(B2) (EB..F8): load and add, interlocked; CC and overflow as ADD. Page 7-270.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LAA(S370Cpu cpu, ulong i) => LoadAndUpdate(cpu, i, 0);

        /// <summary>LAAL R1,R3,D2(B2) (EB..FA): load and add logical, interlocked. Page 7-271.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LAAL(S370Cpu cpu, ulong i) => LoadAndUpdate(cpu, i, 1);

        /// <summary>LAN R1,R3,D2(B2) (EB..F4): load and AND, interlocked. Page 7-272.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LAN(S370Cpu cpu, ulong i) => LoadAndUpdate(cpu, i, 2);

        /// <summary>LAO R1,R3,D2(B2) (EB..F6): load and OR, interlocked. Page 7-273.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LAO(S370Cpu cpu, ulong i) => LoadAndUpdate(cpu, i, 3);

        /// <summary>LAX R1,R3,D2(B2) (EB..F7): load and exclusive OR, interlocked. Page 7-272.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void LAX(S370Cpu cpu, ulong i) => LoadAndUpdate(cpu, i, 4);

        // ================================================================ storage and immediate (SIY, SIL)

        /// <summary>ASI D1(B1),I2 (EB..6A): the sign-extended 8-bit immediate added to the storage word; CC and overflow as ADD. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ASI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            uint first = cpu.Read32(a);
            uint operand = (uint)(int)(sbyte)S370Fields.Byte1(i);
            uint sum = first + operand;
            cpu.Write32(a, sum);
            if ((((first ^ sum) & (operand ^ sum)) >> 31) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, sum);
        }

        /// <summary>ALSI D1(B1),I2 (EB..6E): logical add of the sign-extended immediate to the storage word. Page 7-31.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            ulong sum = (ulong)cpu.Read32(a) + (uint)(int)(sbyte)S370Fields.Byte1(i);
            cpu.Write32(a, (uint)sum);
            cpu.Registers.ConditionCode = ((int)(sum >> 32) << 1) | ((uint)sum != 0 ? 1 : 0);
        }

        /// <summary>AGSI D1(B1),I2 (EB..7A): the immediate added to a 64-bit storage doubleword; CC and overflow as ADD on 64 bits. Page 7-29.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void AGSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 8, 1, true)) return;
            ulong first = Read64(cpu, a);
            ulong operand = (ulong)(long)(sbyte)S370Fields.Byte1(i);
            ulong sum = first + operand;
            Write64(cpu, a, sum);
            if ((((first ^ sum) & (operand ^ sum)) >> 63) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC64(cpu, sum);
        }

        /// <summary>ALGSI D1(B1),I2 (EB..7E): logical add of the sign-extended immediate to a 64-bit doubleword. Page 7-31.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void ALGSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressLongBD(i);
            if (!cpu.CheckOperand(a, 8, 1, true)) return;
            ulong first = Read64(cpu, a);
            ulong operand = (ulong)(long)(sbyte)S370Fields.Byte1(i);
            ulong sum = first + operand;
            Write64(cpu, a, sum);
            int carry = sum < first ? 1 : 0;
            cpu.Registers.ConditionCode = (carry << 1) | (sum != 0 ? 1 : 0);
        }

        /// <summary>MVHHI D1(B1),I2 (E544): store the 16-bit immediate. CC unchanged. Page 7-292.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVHHI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 2, 1, true)) return;
            cpu.Write16(a, (ushort)S370Fields.SilI2(i));
        }

        /// <summary>MVHI D1(B1),I2 (E54C): store the sign-extended immediate as a word. Page 7-292.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVHI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, true)) return;
            cpu.Write32(a, (uint)(int)(short)S370Fields.SilI2(i));
        }

        /// <summary>MVGHI D1(B1),I2 (E548): store the sign-extended immediate as a doubleword. Page 7-292.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVGHI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 8, 1, true)) return;
            Write64(cpu, a, (ulong)(long)(short)S370Fields.SilI2(i));
        }

        /// <summary>CHHSI D1(B1),I2 (E554): signed compare of a storage halfword with the immediate. Page 7-151.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CHHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.ConditionCode = CompareSigned((short)cpu.Read16(a), (short)S370Fields.SilI2(i));
        }

        /// <summary>CLHHSI D1(B1),I2 (E555): unsigned compare of a storage halfword with the immediate. Page 7-153.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLHHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 2, 1, false)) return;
            cpu.Registers.ConditionCode = CompareUnsigned(cpu.Read16(a), S370Fields.SilI2(i));
        }

        /// <summary>CHSI D1(B1),I2 (E55C): signed compare of a storage word with the sign-extended immediate. Page 7-136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.ConditionCode = CompareSigned((int)cpu.Read32(a), (short)S370Fields.SilI2(i));
        }

        /// <summary>CLFHSI D1(B1),I2 (E55D): unsigned compare of a storage word with the zero-extended immediate. Page 7-153.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLFHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 4, 1, false)) return;
            cpu.Registers.ConditionCode = CompareUnsigned(cpu.Read32(a), S370Fields.SilI2(i));
        }

        /// <summary>CGHSI D1(B1),I2 (E558): signed compare of a storage doubleword with the sign-extended immediate. Page 7-136.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CGHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 8, 1, false)) return;
            long v = (long)Read64(cpu, a);
            long imm = (short)S370Fields.SilI2(i);
            cpu.Registers.ConditionCode = v == imm ? 0 : v < imm ? 1 : 2;
        }

        /// <summary>CLGHSI D1(B1),I2 (E559): unsigned compare of a storage doubleword with the zero-extended immediate. Page 7-153.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLGHSI(S370Cpu cpu, ulong i)
        {
            uint a = cpu.AddressBD1(i);
            if (!cpu.CheckOperand(a, 8, 1, false)) return;
            ulong v = Read64(cpu, a);
            ulong imm = S370Fields.SilI2(i);
            cpu.Registers.ConditionCode = v == imm ? 0 : v < imm ? 1 : 2;
        }

        // ================================================================ string and checksum

        /// <summary>
        /// MVST R1,R2 (B255): move bytes from the R2 address to the R1 address until the ending
        /// character (general register 0 bits 24-31) has been moved. Page 7-305. CC 1 done (R1 =
        /// address of the ending character in the first operand), CC 3 after this core's
        /// CPU-determined amount (R1 and R2 = next bytes).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void MVST(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (!EndingCharacter(cpu, out byte end)) return;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            for (int n = 0; n < StringUnit; n++)
            {
                if (!cpu.CheckOperand(a2, 1, 1, false) || !cpu.CheckOperand(a1, 1, 1, true)) return;
                byte b = cpu.Read8(a2);
                cpu.Write8(a1, b);
                if (b == end)
                {
                    r.SetGeneral(r1, a1);
                    r.ConditionCode = 1;
                    return;
                }

                a1 = (a1 + 1) & S370Cpu.AddressMask24;
                a2 = (a2 + 1) & S370Cpu.AddressMask24;
            }

            r.SetGeneral(r1, a1);
            r.SetGeneral(r2, a2);
            r.ConditionCode = 3;
        }

        /// <summary>
        /// CLST R1,R2 (B25D): compare two strings ended by the character in general register 0
        /// bits 24-31. Page 7-167. CC 0 equal (registers unchanged), 1 first low, 2 first high
        /// (registers = the last bytes processed), 3 after this core's CPU-determined amount.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLST(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (!EndingCharacter(cpu, out byte end)) return;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            uint a1 = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            for (int n = 0; n < StringUnit; n++)
            {
                if (!cpu.CheckOperand(a1, 1, 1, false) || !cpu.CheckOperand(a2, 1, 1, false)) return;
                byte b1 = cpu.Read8(a1);
                byte b2 = cpu.Read8(a2);
                bool end1 = b1 == end;
                bool end2 = b2 == end;
                if (end1 && end2)
                {
                    r.ConditionCode = 0;
                    return;
                }

                // An ending character in only one operand makes that operand low.
                int cc = end1 ? 1 : end2 ? 2 : b1 < b2 ? 1 : b1 > b2 ? 2 : 0;
                if (cc != 0)
                {
                    r.SetGeneral(r1, a1);
                    r.SetGeneral(r2, a2);
                    r.ConditionCode = cc;
                    return;
                }

                a1 = (a1 + 1) & S370Cpu.AddressMask24;
                a2 = (a2 + 1) & S370Cpu.AddressMask24;
            }

            r.SetGeneral(r1, a1);
            r.SetGeneral(r2, a2);
            r.ConditionCode = 3;
        }

        /// <summary>
        /// SRST R1,R2 (B25E): search from the R2 address up to (not including) the R1 address
        /// for the character in general register 0 bits 24-31. Page 7-377. CC 1 found (R1 = its
        /// address), CC 2 not found (registers unchanged; immediately, with no access, when the
        /// two addresses are equal), CC 3 after this core's CPU-determined amount (R2 = next).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SRST(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            if (!EndingCharacter(cpu, out byte c)) return;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            uint end = r.GetGeneral(r1) & S370Cpu.AddressMask24;
            uint a2 = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            for (int n = 0; n < StringUnit; n++)
            {
                if (a2 == end)
                {
                    r.ConditionCode = 2;
                    return;
                }

                if (!cpu.CheckOperand(a2, 1, 1, false)) return;
                if (cpu.Read8(a2) == c)
                {
                    r.SetGeneral(r1, a2);
                    r.ConditionCode = 1;
                    return;
                }

                a2 = (a2 + 1) & S370Cpu.AddressMask24;
            }

            r.SetGeneral(r2, a2);
            r.ConditionCode = 3;
        }

        /// <summary>
        /// CKSM R1,R2 (B241): add the four-byte elements of the second operand (address R2,
        /// length R2+1; R2 even) to R1 with end-around carry; a short last element is padded
        /// with zero bytes. Page 7-49. CC 0 all done, 3 after this core's CPU-determined amount;
        /// R2 and R2+1 advance by the bytes added.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CKSM(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.RreR1(i);
            int r2 = S370Fields.RreR2(i);
            if (!EvenRegister(cpu, r2)) return;
            uint sum = r.GetGeneral(r1);
            uint a = r.GetGeneral(r2) & S370Cpu.AddressMask24;
            uint length = r.GetGeneral(r2 + 1);
            for (int n = 0; n < StringUnit / 4 && length != 0; n++)
            {
                uint take = length < 4 ? length : 4;
                if (!cpu.CheckOperand(a, take, 1, false)) return;
                uint element = 0;
                for (uint k = 0; k < 4; k++)
                {
                    element <<= 8;
                    if (k < take) element |= cpu.Read8((a + k) & S370Cpu.AddressMask24);
                }

                ulong s = (ulong)sum + element;
                sum = (uint)s + (uint)(s >> 32);
                a = (a + take) & S370Cpu.AddressMask24;
                length -= take;
            }

            r.SetGeneral(r1, sum);
            r.SetGeneral(r2, a);
            r.SetGeneral(r2 + 1, length);
            r.ConditionCode = length == 0 ? 0 : 3;
        }

        /// <summary>
        /// TRTR D1(L,B1),D2(B2) (D0): TRANSLATE AND TEST, right to left: the first operand is
        /// examined from its rightmost byte. Page 7-415. CC 0 all function bytes zero, 1 a
        /// nonzero one before the leftmost byte, 2 at the leftmost byte. On a nonzero function
        /// byte its address goes to bits 8-31 of register 1 (24-bit mode) and the function byte
        /// to bits 24-31 of register 2, as TRT (page 7-414).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TRTR(S370Cpu cpu, ulong i)
        {
            uint len = (uint)S370Fields.Byte1(i) + 1;
            uint a1 = cpu.AddressBD1(i);
            uint a2 = cpu.AddressBD2(i);
            S370Registers r = cpu.Registers;
            for (uint n = 0; n < len; n++)
            {
                uint p = (a1 - n) & S370Cpu.AddressMask24;

                // As TRT: each 2K block is checked when the scan enters it, here from its last byte.
                if ((n == 0 || (p & 0x7FF) == 0x7FF) && !cpu.CheckOperand(p, 1, 1, false)) return;
                uint f = (a2 + cpu.Read8(p)) & S370Cpu.AddressMask24;
                if (!cpu.CheckOperand(f, 1, 1, false)) return;
                byte fb = cpu.Read8(f);
                if (fb != 0)
                {
                    r.SetGeneral(1, (r.GetGeneral(1) & 0xFF000000u) | p);
                    r.SetGeneral(2, (r.GetGeneral(2) & 0xFFFFFF00u) | fb);
                    r.ConditionCode = n == len - 1 ? 2 : 1;
                    return;
                }
            }

            r.ConditionCode = 0;
        }

        // ================================================================ helpers

        /// <summary>LOAD LOGICAL IMMEDIATE body: the value into the register and zero into its hidden high half.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="value">The 32-bit value.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void LoadLogicalImmediate(S370Cpu cpu, int r1, uint value)
        {
            cpu.Registers.SetGeneral(r1, value);
            cpu.Registers.SetGeneralHigh(r1, 0);
        }

        /// <summary>CC for TEST UNDER MASK on 16 bits (page 7-416).</summary>
        /// <param name="value">The 16 tested bits.</param>
        /// <param name="mask">The 16-bit mask.</param>
        /// <returns>0 selected bits zero or mask zero, 1 mixed and leftmost selected zero, 2 mixed and leftmost selected one, 3 all ones.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int TestUnderMask16(uint value, uint mask)
        {
            uint selected = value & mask;
            if (selected == 0) return 0;
            if (selected == mask) return 3;
            uint leftmost = 0x8000;
            while ((mask & leftmost) == 0) leftmost >>= 1;
            return (value & leftmost) != 0 ? 2 : 1;
        }

        /// <summary>Replace one halfword of R1 (IILH/IILL).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="high">True for bits 0-15.</param>
        /// <param name="value">The 16-bit value.</param>
        private static void SetHalf(S370Cpu cpu, ulong i, bool high, uint value)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint old = r.GetGeneral(r1);
            r.SetGeneral(r1, high ? (old & 0x0000FFFFu) | (value << 16) : (old & 0xFFFF0000u) | value);
        }

        /// <summary>AND (0) or OR (1) one halfword of R1 with the immediate; CC from the 16 result bits.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="high">True for bits 0-15.</param>
        /// <param name="op">0 AND, 1 OR.</param>
        private static void LogicHalf(S370Cpu cpu, ulong i, bool high, int op)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            uint old = r.GetGeneral(r1);
            uint half = high ? old >> 16 : old & 0xFFFF;
            uint imm = S370Fields.U16(i);
            uint v = op == 0 ? half & imm : half | imm;
            r.SetGeneral(r1, high ? (old & 0x0000FFFFu) | (v << 16) : (old & 0xFFFF0000u) | v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>AND (0), OR (1) or XOR (2) into R1; CC 0 zero, 1 not zero.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="operand">The second operand.</param>
        /// <param name="op">0 AND, 1 OR, 2 XOR.</param>
        private static void LogicFull(S370Cpu cpu, int r1, uint operand, int op)
        {
            S370Registers r = cpu.Registers;
            uint a = r.GetGeneral(r1);
            uint v = op == 0 ? a & operand : op == 1 ? a | operand : a ^ operand;
            r.SetGeneral(r1, v);
            r.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>Store a bitwise result into R1; CC 0 zero, 1 not zero.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="v">The result.</param>
        private static void SetBitwise(S370Cpu cpu, int r1, uint v)
        {
            cpu.Registers.SetGeneral(r1, v);
            cpu.Registers.ConditionCode = v == 0 ? 0 : 1;
        }

        /// <summary>MULTIPLY SINGLE: low 32 bits of the 64-bit signed product into R1, CC unchanged, no overflow indication (page 7-310).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="multiplier">The second operand.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void MultiplySingle(S370Cpu cpu, int r1, int multiplier)
        {
            long product = (long)(int)cpu.Registers.GetGeneral(r1) * multiplier;
            cpu.Registers.SetGeneral(r1, (uint)product);
        }

        /// <summary>MULTIPLY LOGICAL: unsigned odd register times the operand into the pair (page 7-309).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <param name="multiplier">The second operand.</param>
        private static void MultiplyLogical(S370Cpu cpu, int r1, uint multiplier)
        {
            ulong product = (ulong)cpu.Registers.GetGeneral(r1 + 1) * multiplier;
            SetPair(cpu, r1, product);
        }

        /// <summary>
        /// DIVIDE LOGICAL (page 7-256): the unsigned 64-bit pair divided by the unsigned divisor;
        /// remainder to the even register, quotient to the odd one. A zero divisor or a quotient
        /// that does not fit in 32 bits is the fixed-point-divide exception, and nothing changes.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The even register.</param>
        /// <param name="divisor">The divisor.</param>
        private static void DivideLogical(S370Cpu cpu, int r1, uint divisor)
        {
            ulong dividend = GetPair(cpu, r1);
            if (divisor == 0 || (dividend >> 32) >= divisor)
            {
                cpu.ProgramInterruption(S370ProgramInterruption.FixedPointDivide);
                return;
            }

            cpu.Registers.SetGeneral(r1, (uint)(dividend % divisor));
            cpu.Registers.SetGeneral(r1 + 1, (uint)(dividend / divisor));
        }

        /// <summary>ADD LOGICAL WITH CARRY: the carry is CC bit 0 (CC 2 or 3), page 7-30.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="operand">The second operand.</param>
        private static void AddLogicalCarry(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            ulong sum = (ulong)r.GetGeneral(r1) + operand + (uint)(r.ConditionCode >> 1);
            SetLogical(cpu, r1, sum);
        }

        /// <summary>
        /// SUBTRACT LOGICAL WITH BORROW (page 7-402): first + ~second + (1 when there is no
        /// borrow, that is CC 2 or 3).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="operand">The second operand.</param>
        private static void SubLogicalBorrow(S370Cpu cpu, int r1, uint operand)
        {
            S370Registers r = cpu.Registers;
            ulong sum = (ulong)r.GetGeneral(r1) + (~operand) + (uint)(r.ConditionCode >> 1);
            SetLogical(cpu, r1, sum);
        }

        /// <summary>Store a 33-bit logical sum into R1; CC = carry * 2 + (result not zero).</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The register.</param>
        /// <param name="sum">The sum with the carry in bit 32.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetLogical(S370Cpu cpu, int r1, ulong sum)
        {
            cpu.Registers.SetGeneral(r1, (uint)sum);
            cpu.Registers.ConditionCode = ((int)(sum >> 32) & 1) << 1 | ((uint)sum != 0 ? 1 : 0);
        }

        /// <summary>Signed a + b into R1 with ADD's CC and overflow.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The target register.</param>
        /// <param name="a">First addend.</param>
        /// <param name="b">Second addend.</param>
        private static void DistinctAdd(S370Cpu cpu, int r1, uint a, uint b)
        {
            uint sum = a + b;
            cpu.Registers.SetGeneral(r1, sum);
            if ((((a ^ sum) & (b ^ sum)) >> 31) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, sum);
        }

        /// <summary>Signed a - b into R1 with SUBTRACT's CC and overflow.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="r1">The target register.</param>
        /// <param name="a">Minuend.</param>
        /// <param name="b">Subtrahend.</param>
        private static void DistinctSub(S370Cpu cpu, int r1, uint a, uint b)
        {
            uint diff = a - b;
            cpu.Registers.SetGeneral(r1, diff);
            if ((((a ^ b) & (a ^ diff)) >> 31) != 0)
            {
                FixedOverflow(cpu);
                return;
            }

            SetSignCC(cpu, diff);
        }

        /// <summary>RRF second operand: the register in bits 28-31.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>Its contents.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint RrfOp2(S370Cpu cpu, ulong i) => cpu.Registers.GetGeneral(S370Fields.RreR2(i));

        /// <summary>RRF third operand: the register in bits 16-19.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>Its contents.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint RrfOp3(S370Cpu cpu, ulong i) => cpu.Registers.GetGeneral(S370Fields.RrfR3(i));

        /// <summary>
        /// True when the compare-and-branch mask selects the comparison result: mask bit 0 (8)
        /// equal, bit 1 (4) first low, bit 2 (2) first high; bit 3 is ignored (page 7-137).
        /// </summary>
        /// <param name="mask">The M3 field.</param>
        /// <param name="compare">0 equal, 1 low, 2 high.</param>
        /// <returns>True to branch.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool CompareMaskTaken(int mask, int compare) => ((mask >> (3 - compare)) & 1) != 0;

        /// <summary>The BXH/BXLE step for BRXH/BRXLE: R1 += R3, compared with the odd register of R3.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <returns>The sum against the comparand: negative, zero or positive.</returns>
        private static int IndexStepRelative(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            int r3 = S370Fields.R2(i);
            int increment = (int)r.GetGeneral(r3);
            int comparand = (int)r.GetGeneral(r3 | 1);
            int sum = unchecked((int)r.GetGeneral(r1) + increment);
            r.SetGeneral(r1, (uint)sum);
            return sum.CompareTo(comparand);
        }

        /// <summary>Specification exception unless <paramref name="address"/> is a multiple of <paramref name="boundary"/>.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="address">The operand address.</param>
        /// <param name="boundary">2, 4 or 8.</param>
        /// <returns>True when aligned.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Aligned(S370Cpu cpu, uint address, uint boundary)
        {
            if ((address & (boundary - 1)) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>Specification exception when <paramref name="register"/> is odd.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="register">The register number.</param>
        /// <returns>True when even.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool EvenRegister(S370Cpu cpu, int register)
        {
            if ((register & 1) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>The ending or search character in general register 0 bits 24-31; bits 0-23 must be zero, else a specification exception.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="c">The character.</param>
        /// <returns>False after the exception.</returns>
        private static bool EndingCharacter(S370Cpu cpu, out byte c)
        {
            uint g0 = cpu.Registers.GetGeneral(0);
            c = (byte)g0;
            if ((g0 & 0xFFFFFF00u) == 0) return true;
            cpu.ProgramInterruption(S370ProgramInterruption.Specification);
            return false;
        }

        /// <summary>Fetch the RXY word operand.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="value">The word.</param>
        /// <returns>False after an access exception.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Word(S370Cpu cpu, ulong i, out uint value)
        {
            uint a = cpu.AddressRXY(i);
            value = 0;
            if (!cpu.CheckOperand(a, 4, 1, false)) return false;
            value = cpu.Read32(a);
            return true;
        }

        /// <summary>Fetch the RXY halfword operand, sign-extended.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="value">The halfword.</param>
        /// <returns>False after an access exception.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Half(S370Cpu cpu, ulong i, out int value)
        {
            uint a = cpu.AddressRXY(i);
            value = 0;
            if (!cpu.CheckOperand(a, 2, 1, false)) return false;
            value = (short)cpu.Read16(a);
            return true;
        }

        /// <summary>The four bytes in reverse order.</summary>
        /// <param name="v">The word.</param>
        /// <returns>The reversed word.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReverseBytes(uint v)
            => (v >> 24) | ((v >> 8) & 0xFF00u) | ((v << 8) & 0xFF0000u) | (v << 24);

        /// <summary>Read a checked doubleword as two words.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">The address.</param>
        /// <returns>The doubleword.</returns>
        private static ulong Read64(S370Cpu cpu, uint a)
            => ((ulong)cpu.Read32(a) << 32) | cpu.Read32((a + 4) & S370Cpu.AddressMask24);

        /// <summary>Store a checked doubleword as two words.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="a">The address.</param>
        /// <param name="v">The doubleword.</param>
        private static void Write64(S370Cpu cpu, uint a, ulong v)
        {
            cpu.Write32(a, (uint)(v >> 32));
            cpu.Write32((a + 4) & S370Cpu.AddressMask24, (uint)v);
        }

        /// <summary>
        /// The interlocked-access updates (pages 7-270 to 7-273): the word must be on a word
        /// boundary (else specification); the original word goes to R1 and the result of the
        /// word with R3 to storage. One CPU and channels that run between instructions keep the
        /// fetch and the store together, which is the interlock.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        /// <param name="op">0 add, 1 add logical, 2 AND, 3 OR, 4 XOR.</param>
        private static void LoadAndUpdate(S370Cpu cpu, ulong i, int op)
        {
            uint a = cpu.AddressLongBD(i);
            if (!Aligned(cpu, a, 4) || !cpu.CheckOperand(a, 4, 1, true)) return;
            S370Registers r = cpu.Registers;
            uint original = cpu.Read32(a);
            uint operand = r.GetGeneral(S370Fields.R2(i));
            uint result;
            int cc;
            bool overflow = false;
            switch (op)
            {
                case 0:
                    result = original + operand;
                    overflow = (((original ^ result) & (operand ^ result)) >> 31) != 0;
                    cc = result == 0 ? 0 : (int)result < 0 ? 1 : 2;
                    break;
                case 1:
                    ulong sum = (ulong)original + operand;
                    result = (uint)sum;
                    cc = ((int)(sum >> 32) << 1) | (result != 0 ? 1 : 0);
                    break;
                case 2:
                    result = original & operand;
                    cc = result == 0 ? 0 : 1;
                    break;
                case 3:
                    result = original | operand;
                    cc = result == 0 ? 0 : 1;
                    break;
                default:
                    result = original ^ operand;
                    cc = result == 0 ? 0 : 1;
                    break;
            }

            cpu.Write32(a, result);
            r.SetGeneral(S370Fields.R1(i), original);
            if (overflow)
            {
                FixedOverflow(cpu);
                return;
            }

            r.ConditionCode = cc;
        }
    }
}
