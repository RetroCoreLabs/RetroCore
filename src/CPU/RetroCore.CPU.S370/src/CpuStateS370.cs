//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.S370
{
    /// <summary>
    /// The whole CPU state the instructions work on, as plain public fields.
    /// </summary>
    /// <remarks>
    /// <para>Held as a FIELD of <see cref="S370Registers"/> so instructions change it in place.
    /// Registers of one kind sit side by side so an instruction can index them with
    /// <c>Unsafe.Add</c> from the first one.</para>
    /// <para><b>The PSW is kept in pieces</b>, one field per part, because instructions read and
    /// change single parts (the condition code most of all). <see cref="S370Registers.Psw"/>
    /// packs and unpacks the 64 bits. Layout in basic control mode (GA22-6821-8 Figure 14,
    /// page 15; GA22-7000-4 for System/370):</para>
    ///  - bits 0-7 system mask.
    ///  - bits 8-11 protection key.
    ///  - bit 12 the ASCII bit on System/360, the extended-control-mode bit on System/370.
    ///  - bit 13 machine-check mask, bit 14 wait state, bit 15 problem state.
    ///  - bits 16-31 interruption code.
    ///  - bits 32-33 instruction-length code, bits 34-35 condition code, bits 36-39 program mask.
    ///  - bits 40-63 instruction address.
    /// </remarks>
    public struct CpuStateS370
    {
        /// <summary>
        /// General registers 0-15, 32 bits each. Kept side by side; index from <see cref="GPR0"/>.
        /// </summary>
        public uint GPR0, GPR1, GPR2, GPR3, GPR4, GPR5, GPR6, GPR7,
            GPR8, GPR9, GPR10, GPR11, GPR12, GPR13, GPR14, GPR15;

        /// <summary>
        /// The other 32 bits of each general register (bits 0-31 of a 64-bit register), not seen
        /// by any System/370 instruction. Index from <see cref="GPRH0"/>. Only the instruction
        /// extension uses them, as the reference implementation does in System/370 mode: CSST
        /// function code 1 compares and replaces all 64 bits of R3, and LLILH, LLILL and LLILF
        /// set them to zero. Zero after power-on (this struct is cleared); CPU resets keep them,
        /// as they keep the general registers. See <c>S370Handlers.ExtensionGeneral.cs</c>, CSST.
        /// </summary>
        public uint GPRH0, GPRH1, GPRH2, GPRH3, GPRH4, GPRH5, GPRH6, GPRH7,
            GPRH8, GPRH9, GPRH10, GPRH11, GPRH12, GPRH13, GPRH14, GPRH15;

        /// <summary>
        /// Floating-point registers 0-15 as raw 64-bit bits, side by side; register N is at index
        /// N from <see cref="FPR0"/>. Registers 0, 2, 4 and 6 are the System/370 ones; the other
        /// twelve are the additional floating-point (AFP) registers of SA22-7832-13 page 9-9,
        /// which exist only when the binary floating-point group is installed (the CPU then
        /// acts as if the AFP-register-control bit were one). Without that group no instruction
        /// can reach them.
        /// </summary>
        public ulong FPR0, FPR1, FPR2, FPR3, FPR4, FPR5, FPR6, FPR7,
            FPR8, FPR9, FPR10, FPR11, FPR12, FPR13, FPR14, FPR15;

        /// <summary>
        /// Floating-point-control register (binary floating-point group only; SA22-7832-13
        /// page 9-9): byte 0 IEEE masks, byte 1 IEEE flags, byte 2 data-exception code, bits
        /// 25-28 of the word the BFP rounding mode (bits 61-63 in a z register). Zero on reset.
        /// </summary>
        public uint FPC;

        /// <summary>
        /// Control registers 0-15 (System/370 only; zero and unused on System/360).
        /// </summary>
        public uint CR0, CR1, CR2, CR3, CR4, CR5, CR6, CR7,
            CR8, CR9, CR10, CR11, CR12, CR13, CR14, CR15;

        /// <summary>
        /// PSW bits 40-63: the address of the next instruction (24 bits).
        /// </summary>
        public uint InstructionAddress;

        /// <summary>
        /// PSW bits 34-35: condition code, 0-3.
        /// </summary>
        public int ConditionCode;

        /// <summary>
        /// PSW bits 36-39: program mask (fixed-point overflow, decimal overflow, exponent underflow, significance).
        /// </summary>
        public int ProgramMask;

        /// <summary>
        /// PSW bits 32-33: instruction-length code of the last interruption.
        /// </summary>
        public int InstructionLengthCode;

        /// <summary>
        /// PSW bits 0-7: system mask.
        /// </summary>
        public int SystemMask;

        /// <summary>
        /// PSW bits 8-11: protection key.
        /// </summary>
        public int ProtectionKey;

        /// <summary>
        /// PSW bits 16-31: interruption code.
        /// </summary>
        public int InterruptionCode;

        /// <summary>
        /// PSW bit 12: ASCII mode on System/360, extended-control mode on System/370.
        /// </summary>
        public bool PswBit12;

        /// <summary>
        /// Unassigned bits of an EC-mode PSW (bits 16-17 and 24-39, in their PSW positions),
        /// kept only so that an invalid PSW is stored back unmodified as the old PSW
        /// (GA22-7000-4 "Early Exception Recognition", page 34). Zero in a valid PSW.
        /// </summary>
        public ulong PswUnassignedBits;

        /// <summary>
        /// PSW bit 13: machine-check mask.
        /// </summary>
        public bool MachineCheckMask;

        /// <summary>
        /// PSW bit 14: wait state.
        /// </summary>
        public bool WaitState;

        /// <summary>
        /// PSW bit 15: problem state (false = supervisor state).
        /// </summary>
        public bool ProblemState;

        /// <summary>
        /// System/370 prefix register: bits 8-19 of an address, the rest zero (zero on initial CPU reset; applied by S370Cpu.RealToAbsolute).
        /// </summary>
        public uint Prefix;

        /// <summary>
        /// System/370 CPU timer (zero on reset).
        /// </summary>
        public ulong CpuTimer;

        /// <summary>
        /// System/370 clock comparator (zero on reset).
        /// </summary>
        public ulong ClockComparator;

        /// <summary>
        /// Address of the instruction now running (for traces and stop reports).
        /// </summary>
        public uint CurrentInstructionAddress;

        /// <summary>
        /// Instructions completed since reset.
        /// </summary>
        public long TotalInstructionsExecuted;
    }
}
