//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The instruction extension (<see cref="S370Facility.InstructionExtension"/>), third pass:
    /// the instructions whose IBM definition needs something a System/370 does not have. BSM,
    /// BASSM, TAM, SAM24, SAM31 and EPSW work with the addressing mode (the 31-bit and 64-bit
    /// modes of ESA/390 and z/Architecture); CRT, CLRT, CIT and CLFIT end in a data exception
    /// whose code IBM stores in a location System/370 uses for something else.
    /// </summary>
    /// <remarks>
    /// <para><b>Source.</b> Ronny's decision 2026-12-02: "check with the oracle". IBM defines
    /// no System/370 mode for these instructions, so each one does what the reference
    /// implementation (the emulator MVS 3.8J turnkey 5 was built for) does in System/370 mode;
    /// its source was read as a specification only. The per-instruction write-up is in the
    /// shared doc <c>architecture/s370-tk5-extra-instructions.md</c>. Where IBM's definition
    /// applies unchanged, the SA22-7832-13 page is given.</para>
    /// <para>In System/370 mode the reference implementation is always in the 24-bit
    /// addressing mode and never changes it: no instruction here changes the mode, and every
    /// branch address is 24 bits.</para>
    /// </remarks>
    public static partial class S370Handlers
    {
        // ================================================================ addressing mode

        /// <summary>
        /// BSM R1,R2 (0B): BRANCH AND SET MODE. Reference behaviour, no IBM System/370-mode
        /// definition (SA22-7832-13 page 7-44 for the instruction in the 24-bit mode): when R1 is
        /// not 0, bit 0 of R1 (bit 32 of the 64-bit register) is set to zero, the 24-bit mode's
        /// value, and bits 1-31 are unchanged; when R2 is not 0, the CPU branches to the address
        /// in R2 (24 bits). The addressing mode is never changed: bit 0 of R2 does not switch to
        /// the 31-bit mode. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BSM(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r1 = S370Fields.R1(i);
            int r2 = S370Fields.R2(i);

            // R2 is read before R1 is changed: BSM 1,1 branches to the address as it was.
            uint target = r.GetGeneral(r2);
            if (r1 != 0) r.SetGeneral(r1, r.GetGeneral(r1) & 0x7FFFFFFFu);
            if (r2 != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// BASSM R1,R2 (0C): BRANCH AND SAVE AND SET MODE. Reference behaviour, no IBM
        /// System/370-mode definition (SA22-7832-13 page 7-43 for the 24-bit mode): the address
        /// of the next instruction goes to R1 with bits 0-7 zero (bit 0 zero = the 24-bit mode),
        /// then, when R2 is not 0, the CPU branches to the address in R2 (24 bits). The
        /// addressing mode is never changed. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void BASSM(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int r2 = S370Fields.R2(i);
            uint target = r.GetGeneral(r2);
            r.SetGeneral(S370Fields.R1(i), r.PC & S370Cpu.AddressMask24);
            if (r2 != 0) cpu.SuccessfulBranch(target);
        }

        /// <summary>
        /// TAM (010B): TEST ADDRESSING MODE. Reference behaviour: the CPU is always in the 24-bit
        /// mode, so the condition code is always 0 (SA22-7832-13 page 10-140: CC 0 is the 24-bit
        /// mode).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void TAM(S370Cpu cpu, ulong i) => cpu.Registers.ConditionCode = 0;

        /// <summary>
        /// SAM24 (010C): SET ADDRESSING MODE 24. Reference behaviour: nothing happens; the CPU is
        /// already in the 24-bit mode, and the IBM specification-exception check (instruction
        /// above 16 MB) cannot fire on 24-bit addresses. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SAM24(S370Cpu cpu, ulong i)
        {
            // Nothing to do: see the summary. The instruction completes.
        }

        /// <summary>
        /// SAM31 (010D): SET ADDRESSING MODE 31. Reference behaviour, no IBM System/370-mode
        /// definition: nothing happens. The CPU stays in the 24-bit mode, because a System/370
        /// PSW has no addressing-mode bit; there is no exception. CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void SAM31(S370Cpu cpu, ulong i)
        {
            // Nothing to do: see the summary. The instruction completes.
        }

        /// <summary>
        /// EPSW R1,R2 (B98D): EXTRACT PSW. Reference behaviour, no IBM System/370-mode definition
        /// (SA22-7832-13 page 10-23 for the general rule): the current PSW, in the form a store
        /// of it would have now (BC or EC layout by PSW bit 12; instruction address = the next
        /// instruction; in BC mode instruction-length code 2, the length of this instruction),
        /// bits 0-31 into R1 and, when R2 is not 0, bits 32-63 into R2. ESA/390 zeroes bits 1-31
        /// of the R2 value; the reference does not in System/370 mode, and neither does this core.
        /// CC unchanged.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void EPSW(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            ulong psw = r.Psw;
            r.SetGeneral(S370Fields.RreR1(i), (uint)(psw >> 32));
            int r2 = S370Fields.RreR2(i);
            if (r2 != 0) r.SetGeneral(r2, (uint)psw);
        }

        // ================================================================ compare and trap

        /// <summary>
        /// CRT R1,R2,M3 (B972): COMPARE AND TRAP, signed 32-bit registers (SA22-7832-13 page
        /// 7-137). When the M3 bit for the result (8 equal, 4 low, 2 high) is one: data
        /// exception with data-exception code FF; otherwise nothing. CC unchanged. The code is
        /// stored as <see cref="S370Cpu"/> stores every data-exception code: see
        /// <c>S370Cpu.DataException.cs</c> (EC mode only, locations 144-147).
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CRT(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int cmp = CompareSigned((int)r.GetGeneral(S370Fields.RreR1(i)), (int)r.GetGeneral(S370Fields.RreR2(i)));
            if (CompareMaskTaken(S370Fields.RrfR3(i), cmp)) cpu.DataException(S370Cpu.DxcCompareAndTrap);
        }

        /// <summary>
        /// CLRT R1,R2,M3 (B973): COMPARE LOGICAL AND TRAP, unsigned 32-bit registers
        /// (SA22-7832-13 page 7-155). Traps as <see cref="CRT"/>.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLRT(S370Cpu cpu, ulong i)
        {
            S370Registers r = cpu.Registers;
            int cmp = CompareUnsigned(r.GetGeneral(S370Fields.RreR1(i)), r.GetGeneral(S370Fields.RreR2(i)));
            if (CompareMaskTaken(S370Fields.RrfR3(i), cmp)) cpu.DataException(S370Cpu.DxcCompareAndTrap);
        }

        /// <summary>
        /// CIT R1,I2,M3 (EC..72): COMPARE IMMEDIATE AND TRAP, R1 against the sign-extended 16-bit
        /// immediate (SA22-7832-13 page 7-137). Traps as <see cref="CRT"/>.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CIT(S370Cpu cpu, ulong i)
        {
            int cmp = CompareSigned((int)cpu.Registers.GetGeneral(S370Fields.R1(i)), S370Fields.I16(i));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.DataException(S370Cpu.DxcCompareAndTrap);
        }

        /// <summary>
        /// CLFIT R1,I2,M3 (EC..73): COMPARE LOGICAL IMMEDIATE AND TRAP, R1 against the
        /// zero-extended 16-bit immediate (SA22-7832-13 page 7-155). Traps as <see cref="CRT"/>.
        /// </summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="i">The instruction.</param>
        public static void CLFIT(S370Cpu cpu, ulong i)
        {
            int cmp = CompareUnsigned(cpu.Registers.GetGeneral(S370Fields.R1(i)), S370Fields.U16(i));
            if (CompareMaskTaken(S370Fields.Bits32To35(i), cmp)) cpu.DataException(S370Cpu.DxcCompareAndTrap);
        }
    }
}
