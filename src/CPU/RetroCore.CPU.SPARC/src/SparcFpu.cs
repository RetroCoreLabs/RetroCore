//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// The floating-point units with IEEE exceptions and a deferred trap: the one of the TI TMS390S10
/// microSPARC (the Meiko FPU), <see cref="SparcFpuModel.MicroSparc"/>, the microSPARC-II's,
/// <see cref="SparcFpuModel.MicroSparc2"/>, the Cypress CY7C602,
/// <see cref="SparcFpuModel.Cy7C602"/>, and the SuperSPARC's, <see cref="SparcFpuModel.SuperSparc"/>.
/// </summary>
/// <remarks>
/// What is said here without a name holds for the microSPARC; the last parts are the CY7C602 and
/// the SuperSPARC.
/// <para><b>Sources</b></para>
///  - microSPARC Reference Guide (TMS390S10, revision 02, 15 December 1992; Part Two of the
///    SPARCclassic Engine OEM Technical Manual), section 3.0: what the FPU implements, the
///    NaN results (Figures 3.1 and 3.2), the deferred trap queue and its three states (3.0.3,
///    Figure 3.3), the FSR (3.0.4, Table 3.0).
///  - The SPARC Architecture Manual Version 8: the FSR fields and their update rules (section
///    4.4), the complete_fp_execution macro (Appendix C.7), the instruction definitions
///    (Appendix B) and the IEEE recommendations the microSPARC does follow (Appendix N.5 to
///    N.7: underflow detection and integer overflow).
/// <para><b>The deferred trap (3.0.3)</b></para>
/// An FPop that raises an enabled IEEE exception, or that the FPU does not implement, moves
/// the FPU from fp_execute to fp_exception_pending and stays in the 1-entry queue. The trap
/// (tt 8) is taken when the next floating-point instruction, FBfcc included, is about to
/// execute; that instruction does not execute, and the FPU is in fp_exception. There only FP
/// stores run; STDFQ empties the queue and returns the FPU to fp_execute. An FPop or FP load
/// there sets ftt to sequence_error and returns the FPU to fp_exception_pending. A STDFQ with
/// the queue empty traps at once with sequence_error.
/// <para><b>ASSUMPTIONS (not stated by either manual)</b></para>
///  - An FPop or FP load refused with sequence_error does not execute: no register or FSR
///    field other than ftt changes. The guide only says the FPU goes back to pending.
///  - An invalid operation on numbers (0/0, infinity minus infinity, the square root of a
///    negative number) returns ME_NaN. Figure 3.1 writes "IEEE 754" in those cells; ME_NaN is
///    the one NaN the FPU makes itself everywhere else in the figure.
///  - FsTOi and FdTOi of a positive quiet NaN return the single-precision ME_NaN pattern,
///    0x7FFF0000, the only 32-bit ME_NaN Figure 3.2 can mean in a 32-bit destination.
///  - A reset returns the FPU to fp_execute with the queue empty.
///  - A double operand or destination with an odd register number uses the even register
///    below it, as the original path does; the guide does not say whether the FPU raises
///    invalid_fp_register. The PROM's "FPU Misaligned Reg Pair Test" passes with this.
/// <para><b>The CY7C602</b></para>
/// Cypress SPARC RISC User's Guide, February 1990, chapter 3. The three states are the same
/// (3.3.3), and a register pair with an odd number is the even one below it (3.3.1.1). Its queue
/// holds two FPops; this model ends each FPop before the next starts, so one is all it ever holds.
///  - ASSUMPTION: a compare with a quiet NaN is unfinished. Page 3-22 says so of "any FPop
///    encountering a NaN"; the same page repeats the IEEE rule that such a compare is invalid.
///  - ASSUMPTION: the NaN of an invalid operation is the one the Version 8 manual recommends
///    (N.4), all ones with sign 0. The guide says only "a quiet NaN".
///  - ASSUMPTION: STDFQ with an empty queue is a sequence_error (V8 manual, N.2).
///  - The guide contradicts itself on ftt: page 3-14 says software writes and clears it, Table 3-5
///    that LDFSR does not load it. The table is followed, as the V8 manual says the same.
/// <para><b>The SuperSPARC</b></para>
/// Viking User Documentation (Sun 800-4510-02, revision 2.00), section 4.6. Its queue holds four
/// FPops; as this model ends each before the next starts, one is all it ever holds.
///  - ASSUMPTION: the NaN values of Table 4-4 are the result for a quiet NaN operand too ("when
///    Viking produces a NaN result, it is stored in one of the following fixed formats").
///  - ASSUMPTION: the number STDFQ stores outside exception mode is the last FPop's; the
///    manual says "store information the last completed floating point operation".
///  - ASSUMPTION: an FPop refused with sequence_error does not execute, as above.
/// </remarks>
internal static class SparcFpu
{
    /// <summary>
    /// ME_NaN in single precision (Figure 3.1).
    /// </summary>
    public const uint MeNaNSingle = 0x7FFF_0000u;

    /// <summary>
    /// ME_NaN in double precision (Figure 3.1).
    /// </summary>
    public const ulong MeNaNDouble = 0x7FFF_E000_0000_0000UL;

    /// <summary>
    /// The FSR bits an LDFSR writes on the microSPARC: RD, TEM, fcc, aexc and cexc (Table 3.0,
    /// "writeable by LDFSR"); NS, ver, ftt, qne and the reserved bits keep their value.
    /// </summary>
    public const uint LdfsrMask = 0xCF80_0FFFu;

    // The CY7C602 also loads RP, bits 29:28, and NS, bit 22 (its guide, Table 3-5).
    private const uint Cy7C602LdfsrMask = 0xFFC0_0FFFu;

    // FSR bits 19:17: microSPARC guide Table 3.0, microSPARC-II manual Table 6; CY7C602 page 3-14.
    private const uint MicroSparcVersion = 4;
    private const uint SuperSparcVersion = 0; // Viking 4.6.1, page 66

    // The SuperSPARC also loads NS (4.6.5: "can be read or written, but has no effect").
    private const uint SuperSparcLdfsrMask = LdfsrMask | FsrNonStandard;

    // Viking Table 4-4, page 66.
    private const uint SuperSparcNaNSingle = 0x7FC0_0000u;
    private const ulong SuperSparcNaNDouble = 0x7FF8_0000_0000_0000UL;
    private const uint Cy7C602Version = 3;
    private const uint FsrNonStandard = 1u << 22;

    /// <summary>
    /// fp_execute: the normal state.
    /// </summary>
    public const int StateExecute = 0;

    /// <summary>
    /// fp_exception_pending: an FPop is in the queue and the trap waits for the next FP
    /// instruction.
    /// </summary>
    public const int StatePending = 1;

    /// <summary>
    /// fp_exception: the trap was taken; only FP stores run until STDFQ empties the queue.
    /// </summary>
    public const int StateException = 2;

    private const uint FsrQne = 1u << 13;
    private const int FsrFttShift = 14;
    private const uint FsrFttMask = 7u << FsrFttShift;
    private const uint FsrVerMask = 7u << 17;
    private const int FttIeee754 = 1;
    private const int FttUnfinished = 2;
    private const int FttUnimplemented = 3;
    private const int FttSequenceError = 4;

    /// <summary>
    /// Puts the FPU in its power-on state: fp_execute, queue empty, its own FSR version.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    public static void Reset(ref CpuState cpu)
    {
        cpu.FpState = StateExecute;
        cpu.FqAddress = 0;
        cpu.FqInstruction = 0;
        // CY7C602 page 3-24: RESET "sets the writable fields" of the FSR to zero.
        cpu.FSR = IsCy7C602(ref cpu)
            ? Cy7C602Version << 17
            : (cpu.FSR & ~(FsrQne | FsrVerMask)) | ((IsSuperSparc(ref cpu) ? SuperSparcVersion : MicroSparcVersion) << 17);
    }

    /// <summary>
    /// LDFSR: loads the fields of the FSR that the FPU lets software write.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    /// <param name="value">
    /// The word from memory.
    /// </param>
    public static void LoadFsr(ref CpuState cpu, uint value)
    {
        uint mask = IsCy7C602(ref cpu) ? Cy7C602LdfsrMask : IsSuperSparc(ref cpu) ? SuperSparcLdfsrMask : LdfsrMask;
        cpu.FSR = (cpu.FSR & ~mask) | (value & mask);
    }

    /// <summary>
    /// The deferred-trap check for an FPop or an FP load (LDF, LDDF, LDFSR); a load calls it
    /// after its alignment check (V8 Table 7-1 priorities).
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    /// <returns>
    /// True when the instruction may execute; false when it trapped or was refused.
    /// </returns>
    public static bool BeginOperateOrLoad(ref CpuState cpu)
    {
        if (cpu.FpState == StatePending)
        {
            TakeDeferredTrap(ref cpu);
            return false;
        }
        if (cpu.FpState == StateException && IsSuperSparc(ref cpu))
        {
            // Viking 4.6.4: "reported to the instruction causing the sequence error".
            SetFtt(ref cpu, FttSequenceError);
            ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_FP_EXCEPTION);
            return false;
        }
        if (cpu.FpState == StateException)
        {
            // 3.0.3: back to pending with ftt = sequence_error; the instruction is not
            // entered into the queue (ASSUMPTION: and does not execute).
            cpu.FpState = StatePending;
            SetFtt(ref cpu, FttSequenceError);
            return false;
        }
        return true;
    }

    /// <summary>
    /// The deferred-trap check for an FP store (STF, STDF, STFSR) or an FBfcc, which run in
    /// fp_exception; a store calls it after its alignment check (V8 Table 7-1 priorities).
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    /// <returns>
    /// True when the instruction may execute; false when it took the deferred trap.
    /// </returns>
    public static bool BeginStoreOrBranch(ref CpuState cpu)
    {
        if (cpu.FpState == StatePending)
        {
            TakeDeferredTrap(ref cpu);
            return false;
        }
        return true;
    }

    /// <summary>
    /// STDFQ: stores the queued FPop's address and instruction and empties the queue.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state; the caller has checked supervisor mode and PSR.EF.
    /// </param>
    /// <param name="ea">
    /// The effective address.
    /// </param>
    public static void StoreQueue(ref CpuState cpu, uint ea)
    {
        // mem_address_not_aligned (priority 10) before any fp_exception (11), V8 Table 7-1.
        if ((ea & 0x7) != 0)
        {
            ExceptionHandling.MemAddressNotAligned(ref cpu);
            return;
        }
        if (cpu.FpState == StatePending)
        {
            TakeDeferredTrap(ref cpu);
            return;
        }
        if (cpu.FpState == StateExecute && !IsSuperSparc(ref cpu))
        {
            // 3.0.3: an immediate (not deferred) trap with ftt = sequence_error; the FPU
            // stays in fp_execute.
            SetFtt(ref cpu, FttSequenceError);
            ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_FP_EXCEPTION);
            return;
        }
        // "The STDFQ instruction will store the address from the FQ to the effective address,
        // and the instruction from the FQ to the effective address +4."
        MemoryAccess.WriteWord(ref cpu, ea, cpu.FqAddress);
        if (cpu.AccessTrapTaken != 0)
        {
            return;
        }
        MemoryAccess.WriteWord(ref cpu, ea + 4, cpu.FqInstruction);
        if (cpu.AccessTrapTaken != 0)
        {
            return;
        }
        cpu.FpState = StateExecute;
        cpu.FSR &= ~FsrQne;
    }

    /// <summary>
    /// Executes an FPop1 instruction (op3 0x34).
    /// </summary>
    /// <param name="cpu">
    /// The CPU state; the caller has checked PSR.EF.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    public static void FPop1(ref CpuState cpu, uint instr)
    {
        if (!BeginOperateOrLoad(ref cpu))
        {
            return;
        }

        int opf = FieldExtract.OPF(instr);
        int rs1 = FieldExtract.RS1(instr);
        int rs2 = FieldExtract.RS2(instr);
        int rd = FieldExtract.RD(instr);
        NoteLastFPop(ref cpu, instr);
        int rdir = (int)(cpu.FSR >> 30);
        // The CY7C602 must see every denormalized result, exact ones too.
        bool ufTrap = (cpu.FSR & (1u << 25)) != 0 || IsCy7C602(ref cpu);
        int flags = 0;
        if (IsCy7C602(ref cpu) && !Cy7C602TakesOperands(ref cpu, opf, rs1, rs2))
        {
            EnterPending(ref cpu, instr, FttUnfinished);
            return;
        }

        switch (opf)
        {
            case 0x01: // FMOVs
            case 0x05: // FNEGs
            case 0x09: // FABSs
            {
                // No IEEE exceptions: cexc cleared, aexc unchanged (V8 section 5.1.7.7).
                uint bits = RegisterAccess.ReadFReg(ref cpu, rs2);
                if (opf == 0x05)
                {
                    bits ^= 0x8000_0000u;
                }
                else if (opf == 0x09)
                {
                    bits &= 0x7FFF_FFFFu;
                }
                CompleteSingle(ref cpu, instr, rd, bits, 0);
                return;
            }

            case 0x29: // FSQRTs
            {
                ulong b = OperandSingle(ref cpu, rs2);
                ulong r;
                FloatClass cb = Ieee754.Classify(b, Ieee754.Single, out _, out _, out _);
                if (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
                {
                    r = NaNResult(ref cpu, b, Ieee754.Single, ref flags);
                }
                else
                {
                    r = Ieee754.SquareRoot(b, Ieee754.Single, rdir, ref flags, out bool invalid);
                    if (invalid)
                    {
                        r = NaNResult(ref cpu, b, Ieee754.Single, ref flags);
                    }
                }
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0x2A: // FSQRTd
            {
                ulong b = OperandDouble(ref cpu, rs2 & 0x1E);
                ulong r;
                FloatClass cb = Ieee754.Classify(b, Ieee754.Double, out _, out _, out _);
                if (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
                {
                    r = NaNResult(ref cpu, b, Ieee754.Double, ref flags);
                }
                else
                {
                    r = Ieee754.SquareRoot(b, Ieee754.Double, rdir, ref flags, out bool invalid);
                    if (invalid)
                    {
                        r = NaNResult(ref cpu, b, Ieee754.Double, ref flags);
                    }
                }
                CompleteDouble(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0x41: // FADDs
            case 0x45: // FSUBs
            case 0x49: // FMULs
            case 0x4D: // FDIVs
            {
                ulong a = OperandSingle(ref cpu, rs1);
                ulong b = OperandSingle(ref cpu, rs2);
                ulong r = Binary(ref cpu, opf, a, b, Ieee754.Single, rdir, ufTrap, ref flags);
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0x42: // FADDd
            case 0x46: // FSUBd
            case 0x4A: // FMULd
            case 0x4E: // FDIVd
            {
                ulong a = OperandDouble(ref cpu, rs1 & 0x1E);
                ulong b = OperandDouble(ref cpu, rs2 & 0x1E);
                ulong r = Binary(ref cpu, opf, a, b, Ieee754.Double, rdir, ufTrap, ref flags);
                CompleteDouble(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xC4: // FiTOs
            {
                int value = (int)RegisterAccess.ReadFReg(ref cpu, rs2);
                ulong r = Ieee754.FromInt32(value, Ieee754.Single, rdir, ref flags);
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0xC8: // FiTOd
            {
                int value = (int)RegisterAccess.ReadFReg(ref cpu, rs2);
                ulong r = Ieee754.FromInt32(value, Ieee754.Double, rdir, ref flags);
                CompleteDouble(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xD1: // FsTOi
            {
                ulong b = OperandSingle(ref cpu, rs2);
                uint r = ToInt(ref cpu, b, Ieee754.Single, ref flags);
                if (IsCy7C602(ref cpu) && (flags & Ieee754.FlagInvalid) != 0)
                {
                    // Page 3-22: a conversion to integer that overflows is unfinished.
                    EnterPending(ref cpu, instr, FttUnfinished);
                    return;
                }
                CompleteSingle(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xD2: // FdTOi
            {
                ulong b = OperandDouble(ref cpu, rs2 & 0x1E);
                uint r = ToInt(ref cpu, b, Ieee754.Double, ref flags);
                if (IsCy7C602(ref cpu) && (flags & Ieee754.FlagInvalid) != 0)
                {
                    // Page 3-22: a conversion to integer that overflows is unfinished.
                    EnterPending(ref cpu, instr, FttUnfinished);
                    return;
                }
                CompleteSingle(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xC9: // FsTOd
            {
                ulong b = OperandSingle(ref cpu, rs2);
                FloatClass cb = Ieee754.Classify(b, Ieee754.Single, out _, out _, out _);
                ulong r;
                if (cb == FloatClass.QuietNaN && !IsSuperSparc(ref cpu))
                {
                    // (QNaN2): the operand's fraction bits on top, the extra low bits and the
                    // sign zeroed (Figure 3.2).
                    r = 0x7FF0_0000_0000_0000UL | ((b & 0x007F_FFFFUL) << 29);
                }
                else if (cb == FloatClass.SignalingNaN)
                {
                    flags |= Ieee754.FlagInvalid;
                    r = OwnNaN(ref cpu, Ieee754.Double);
                }
                else if (cb == FloatClass.QuietNaN)
                {
                    r = OwnNaN(ref cpu, Ieee754.Double);
                }
                else
                {
                    r = Ieee754.Convert(b, Ieee754.Single, Ieee754.Double, rdir, ufTrap, ref flags);
                }
                CompleteDouble(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xC6: // FdTOs
            {
                ulong b = OperandDouble(ref cpu, rs2 & 0x1E);
                FloatClass cb = Ieee754.Classify(b, Ieee754.Double, out _, out _, out _);
                ulong r;
                if (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
                {
                    // Figure 3.2: every NaN becomes ME_NaN; a signaling one is invalid
                    // (V8 Appendix N.4).
                    if (cb == FloatClass.SignalingNaN)
                    {
                        flags |= Ieee754.FlagInvalid;
                    }
                    r = OwnNaN(ref cpu, Ieee754.Single);
                }
                else
                {
                    r = Ieee754.Convert(b, Ieee754.Double, Ieee754.Single, rdir, ufTrap, ref flags);
                }
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0x69 when IsSuperSparc(ref cpu): // FsMULd
            {
                ulong r = SingleTimesSingleToDouble(ref cpu, OperandSingle(ref cpu, rs1), OperandSingle(ref cpu, rs2), rdir, ref flags);
                CompleteDouble(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0x69 when cpu.FpuModel == (int)SparcFpuModel.MicroSparc2:
                // The microSPARC-II executes FsMULd, "except FSMULd, will complete in hardware
                // for all cases. Therefore the microSPARC-II FPU could only generate an
                // unfinished exception for FsMULd" (User's Manual 4.1). Which operands leave it
                // unfinished is not given, so neither the result nor the trap is known.
                throw new NotSupportedException(
                    $"microSPARC-II FPU: FsMULd at PC 0x{cpu.PC:X8}. It runs in hardware but may end unfinished, " +
                    "and the User's Manual (4.1) does not say for which operands.");

            default:
                // fsmuld on the microSPARC, every quad-precision FPop, and opf values V8 does
                // not define: the FPU traps them to unimplemented (3.0.1, 3.0.2; microSPARC-II
                // 4.3 for quad precision).
                EnterPending(ref cpu, instr, FttUnimplemented);
                return;
        }
    }

    /// <summary>
    /// Executes an FPop2 instruction (op3 0x35): the compares.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state; the caller has checked PSR.EF.
    /// </param>
    /// <param name="instr">
    /// The instruction word.
    /// </param>
    public static void FPop2(ref CpuState cpu, uint instr)
    {
        if (!BeginOperateOrLoad(ref cpu))
        {
            return;
        }

        int opf = FieldExtract.OPF(instr);
        int rs1 = FieldExtract.RS1(instr);
        int rs2 = FieldExtract.RS2(instr);
        NoteLastFPop(ref cpu, instr);
        int precision;
        bool signalOnQuiet;
        switch (opf)
        {
            case 0x51: precision = Ieee754.Single; signalOnQuiet = false; break; // FCMPs
            case 0x52: precision = Ieee754.Double; signalOnQuiet = false; break; // FCMPd
            case 0x55: precision = Ieee754.Single; signalOnQuiet = true; break;  // FCMPEs
            case 0x56: precision = Ieee754.Double; signalOnQuiet = true; break;  // FCMPEd
            default:
                // Quad compares and undefined opf values: unimplemented (3.0.2).
                EnterPending(ref cpu, instr, FttUnimplemented);
                return;
        }

        if (IsCy7C602(ref cpu) && !Cy7C602TakesOperands(ref cpu, opf, rs1, rs2))
        {
            EnterPending(ref cpu, instr, FttUnfinished);
            return;
        }

        ulong a = precision == Ieee754.Single ? OperandSingle(ref cpu, rs1) : OperandDouble(ref cpu, rs1 & 0x1E);
        ulong b = precision == Ieee754.Single ? OperandSingle(ref cpu, rs2) : OperandDouble(ref cpu, rs2 & 0x1E);
        FloatClass ca = Ieee754.Classify(a, precision, out _, out _, out _);
        FloatClass cb = Ieee754.Classify(b, precision, out _, out _, out _);
        int flags = 0;
        int fcc;
        if (ca == FloatClass.QuietNaN || ca == FloatClass.SignalingNaN
            || cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
        {
            // V8 Appendix N.4: FCMPE with any NaN, FCMP with a signaling NaN, is invalid;
            // the relation is unordered.
            if (signalOnQuiet || ca == FloatClass.SignalingNaN || cb == FloatClass.SignalingNaN)
            {
                flags |= Ieee754.FlagInvalid;
            }
            fcc = 3;
        }
        else
        {
            fcc = Ieee754.Compare(a, b, precision);
        }

        if (TrapIfEnabled(ref cpu, instr, flags))
        {
            return; // fcc unchanged (V8 Table 4-5 note)
        }
        cpu.FSR = (cpu.FSR & ~0x0000_0C00u) | ((uint)fcc << 10);
    }

    // The arithmetic FPops with two operands, NaN rules of Figure 3.1 first.
    private static ulong Binary(ref CpuState cpu, int opf, ulong a, ulong b, int precision, int rdir, bool ufTrap, ref int flags)
    {
        FloatClass ca = Ieee754.Classify(a, precision, out _, out _, out _);
        FloatClass cb = Ieee754.Classify(b, precision, out _, out _, out _);
        if (ca == FloatClass.SignalingNaN || cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
            return OwnNaN(ref cpu, precision);
        }
        if (IsSuperSparc(ref cpu) && (ca == FloatClass.QuietNaN || cb == FloatClass.QuietNaN))
        {
            return OwnNaN(ref cpu, precision);
        }
        if (ca == FloatClass.QuietNaN)
        {
            return a & ~Ieee754.SignMask(precision);
        }
        if (cb == FloatClass.QuietNaN)
        {
            return b & ~Ieee754.SignMask(precision);
        }

        bool invalid;
        ulong r;
        switch (opf & 0xFC)
        {
            case 0x40: r = Ieee754.Add(a, b, false, precision, rdir, ufTrap, ref flags, out invalid); break;
            case 0x44: r = Ieee754.Add(a, b, true, precision, rdir, ufTrap, ref flags, out invalid); break;
            case 0x48: r = Ieee754.Multiply(a, b, precision, rdir, ufTrap, ref flags, out invalid); break;
            default: r = Ieee754.Divide(a, b, precision, rdir, ufTrap, ref flags, out invalid); break;
        }
        if (invalid)
        {
            // ASSUMPTION for each FPU (see the class remarks).
            return OwnNaN(ref cpu, precision);
        }
        return r;
    }

    // FsMULd: the product of two singles always fits a double exactly, so only a NaN or infinity
    // times zero is special.
    private static ulong SingleTimesSingleToDouble(ref CpuState cpu, uint a, uint b, int rdir, ref int flags)
    {
        FloatClass ca = Ieee754.Classify(a, Ieee754.Single, out _, out _, out _);
        FloatClass cb = Ieee754.Classify(b, Ieee754.Single, out _, out _, out _);
        if (ca == FloatClass.SignalingNaN || cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
            return OwnNaN(ref cpu, Ieee754.Double);
        }
        if (ca == FloatClass.QuietNaN || cb == FloatClass.QuietNaN)
        {
            return OwnNaN(ref cpu, Ieee754.Double);
        }
        ulong da = Ieee754.Convert(a, Ieee754.Single, Ieee754.Double, rdir, false, ref flags);
        ulong db = Ieee754.Convert(b, Ieee754.Single, Ieee754.Double, rdir, false, ref flags);
        return Binary(ref cpu, 0x4A, da, db, Ieee754.Double, rdir, false, ref flags);
    }

    // The result of a single-operand FPop with a NaN operand (Figure 3.1, row "none"): a quiet
    // NaN comes back with its sign cleared, a signaling one gives ME_NaN and invalid. For an
    // invalid operation on a number (the root of a negative number) it is ME_NaN too
    // (ASSUMPTION, see the class remarks); the caller has already raised invalid then.
    private static ulong NaNResult(ref CpuState cpu, ulong b, int precision, ref int flags)
    {
        FloatClass cb = Ieee754.Classify(b, precision, out _, out _, out _);
        if (cb == FloatClass.QuietNaN && !IsSuperSparc(ref cpu))
        {
            return b & ~Ieee754.SignMask(precision);
        }
        if (cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
        }
        return OwnNaN(ref cpu, precision);
    }

    // FsTOi / FdTOi. Figure 3.2: +QNaN gives ME_NaN, -QNaN -imax, +SNaN +imax, -SNaN -imax.
    // Every NaN is invalid (V8 Appendix N.7).
    // The SuperSPARC gives 0 for each (Viking 4.6.2.1).
    private static uint ToInt(ref CpuState cpu, ulong b, int precision, ref int flags)
    {
        FloatClass cb = Ieee754.Classify(b, precision, out int sign, out _, out _);
        if (IsSuperSparc(ref cpu) && (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN))
        {
            flags |= Ieee754.FlagInvalid;
            return 0;
        }
        if (cb == FloatClass.QuietNaN)
        {
            flags |= Ieee754.FlagInvalid;
            return sign != 0 ? 0x8000_0000u : MeNaNSingle;
        }
        if (cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
            return sign != 0 ? 0x8000_0000u : 0x7FFF_FFFFu;
        }
        return Ieee754.ToInt32(b, precision, ref flags);
    }

    private static bool IsCy7C602(ref CpuState cpu) => cpu.FpuModel == (int)SparcFpuModel.Cy7C602;

    private static bool IsSuperSparc(ref CpuState cpu) => cpu.FpuModel == (int)SparcFpuModel.SuperSparc;

    // The front of the SuperSPARC's queue as STDFQ stores it outside exception mode (4.6.3).
    private static void NoteLastFPop(ref CpuState cpu, uint instr)
    {
        if (IsSuperSparc(ref cpu))
        {
            cpu.FqAddress = cpu.PC;
            cpu.FqInstruction = instr;
        }
    }

    // The quiet NaN an FPU makes itself.
    private static ulong OwnNaN(ref CpuState cpu, int precision)
    {
        if (IsSuperSparc(ref cpu))
        {
            return precision == Ieee754.Single ? SuperSparcNaNSingle : SuperSparcNaNDouble;
        }
        if (IsCy7C602(ref cpu))
        {
            return precision == Ieee754.Single ? 0x7FFF_FFFFUL : 0x7FFF_FFFF_FFFF_FFFFUL;
        }
        return precision == Ieee754.Single ? MeNaNSingle : MeNaNDouble;
    }

    // Whether the CY7C602 can work on the operands of an FPop: a NaN or a denormalized number
    // leaves it unfinished (page 3-22), except in a move, which looks at no value (page 3-16), and
    // except a denormalized number in non-standard mode, which is read as zero. An integer operand
    // is always taken, and an FPop the chip does not have is refused elsewhere.
    private static bool Cy7C602TakesOperands(ref CpuState cpu, int opf, int rs1, int rs2)
    {
        switch (opf)
        {
            case 0x41: case 0x45: case 0x49: case 0x4D: // FADDs FSUBs FMULs FDIVs
            case 0x51: case 0x55:                       // FCMPs FCMPEs
                return IsNumber(OperandSingle(ref cpu, rs1), Ieee754.Single)
                    && IsNumber(OperandSingle(ref cpu, rs2), Ieee754.Single);
            case 0x42: case 0x46: case 0x4A: case 0x4E: // FADDd FSUBd FMULd FDIVd
            case 0x52: case 0x56:                       // FCMPd FCMPEd
                return IsNumber(OperandDouble(ref cpu, rs1 & 0x1E), Ieee754.Double)
                    && IsNumber(OperandDouble(ref cpu, rs2 & 0x1E), Ieee754.Double);
            case 0x29: case 0xC9: case 0xD1:            // FSQRTs FsTOd FsTOi
                return IsNumber(OperandSingle(ref cpu, rs2), Ieee754.Single);
            case 0x2A: case 0xC6: case 0xD2:            // FSQRTd FdTOs FdTOi
                return IsNumber(OperandDouble(ref cpu, rs2 & 0x1E), Ieee754.Double);
            default:
                return true;
        }
    }

    // Zero, a normalized number or infinity.
    private static bool IsNumber(ulong bits, int precision)
    {
        FloatClass kind = Ieee754.Classify(bits, precision, out _, out _, out _);
        return kind != FloatClass.QuietNaN && kind != FloatClass.SignalingNaN && !IsDenormal(bits, precision);
    }

    private static bool IsDenormal(ulong bits, int precision)
    {
        ulong magnitude = bits & ~Ieee754.SignMask(precision);
        int fractionBits = precision == Ieee754.Single ? 23 : 52;
        return magnitude != 0 && (magnitude >> fractionBits) == 0;
    }

    private static uint OperandSingle(ref CpuState cpu, int register)
    {
        uint bits = RegisterAccess.ReadFReg(ref cpu, register);
        return ReadsDenormalsAsZero(ref cpu) && IsDenormal(bits, Ieee754.Single) ? bits & 0x8000_0000u : bits;
    }

    private static ulong OperandDouble(ref CpuState cpu, int register)
    {
        ulong bits = RegisterAccess.ReadFRegDouble(ref cpu, register);
        return ReadsDenormalsAsZero(ref cpu) && IsDenormal(bits, Ieee754.Double) ? bits & (1UL << 63) : bits;
    }

    private static bool ReadsDenormalsAsZero(ref CpuState cpu)
        => IsCy7C602(ref cpu) && (cpu.FSR & FsrNonStandard) != 0;

    // A result too small for a normalized number on the CY7C602: zero in non-standard mode
    // (page 3-14; ASSUMPTION: with the sign of the result, and inexact, which is "a loss of
    // accuracy", page 3-22), otherwise unfinished. Returns true when the FPop ends in a trap.
    private static bool Cy7C602CannotFinish(ref CpuState cpu, uint instr, ulong signBit, ref ulong result, ref int flags)
    {
        if (!IsCy7C602(ref cpu) || (flags & Ieee754.FlagUnderflow) == 0)
        {
            return false;
        }
        if ((cpu.FSR & FsrNonStandard) == 0)
        {
            EnterPending(ref cpu, instr, FttUnfinished);
            return true;
        }
        result &= signBit;
        flags = (flags & ~Ieee754.FlagUnderflow) | Ieee754.FlagInexact;
        return false;
    }

    private static void CompleteSingle(ref CpuState cpu, uint instr, int rd, uint result, int flags)
    {
        ulong value = result;
        if (Cy7C602CannotFinish(ref cpu, instr, 0x8000_0000UL, ref value, ref flags))
        {
            return;
        }
        if (TrapIfEnabled(ref cpu, instr, flags))
        {
            return;
        }
        RegisterAccess.WriteFReg(ref cpu, rd, (uint)value);
    }

    private static void CompleteDouble(ref CpuState cpu, uint instr, int rd, ulong result, int flags)
    {
        if (Cy7C602CannotFinish(ref cpu, instr, 1UL << 63, ref result, ref flags))
        {
            return;
        }
        if (TrapIfEnabled(ref cpu, instr, flags))
        {
            return;
        }
        RegisterAccess.WriteFRegDouble(ref cpu, rd & 0x1E, result);
    }

    // The end of an FPop (V8 Appendix C.7, complete_fp_execution). With an enabled exception:
    // cexc gets the most significant bit of (texc AND TEM), aexc, fcc and the destination are
    // unchanged, ftt = IEEE_754_exception, and the FPU goes to pending. Otherwise cexc = texc,
    // aexc |= texc, ftt = 0, and the caller writes the result. Returns true when it trapped.
    private static bool TrapIfEnabled(ref CpuState cpu, uint instr, int flags)
    {
        if (IsSuperSparc(ref cpu) && (flags & Ieee754.FlagNormalAfterRounding) != 0)
        {
            // Viking 4.6.2.3: "detects underflow after the rounding operation".
            flags &= ~Ieee754.FlagUnderflow;
        }
        flags &= 0x1F;
        int tem = (int)(cpu.FSR >> 23) & 0x1F;
        int enabled = flags & tem;
        if (enabled != 0)
        {
            int msb = 0x10;
            while ((enabled & msb) == 0)
            {
                msb >>= 1;
            }
            cpu.FSR = (cpu.FSR & ~0x1Fu) | (uint)msb;
            EnterPending(ref cpu, instr, FttIeee754);
            return true;
        }
        cpu.FSR = (cpu.FSR & ~(0x1Fu | FsrFttMask)) | (uint)flags | ((uint)flags << 5);
        return false;
    }

    private static void EnterPending(ref CpuState cpu, uint instr, int ftt)
    {
        cpu.FqAddress = cpu.PC;
        cpu.FqInstruction = instr;
        cpu.FpState = StatePending;
        cpu.FSR |= FsrQne;
        SetFtt(ref cpu, ftt);
    }

    // FXACK (3.0.3): the FP instruction about to execute takes the fp_exception trap instead.
    private static void TakeDeferredTrap(ref CpuState cpu)
    {
        cpu.FpState = StateException;
        ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_FP_EXCEPTION);
    }

    private static void SetFtt(ref CpuState cpu, int ftt)
    {
        cpu.FSR = (cpu.FSR & ~FsrFttMask) | ((uint)ftt << FsrFttShift);
    }
}
