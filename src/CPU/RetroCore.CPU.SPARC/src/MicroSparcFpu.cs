//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.SPARC;

/// <summary>
/// The floating-point unit of the TI TMS390S10 microSPARC (the Meiko FPU), selected by
/// <see cref="SparcFpuModel.MicroSparc"/>, and of the microSPARC-II, selected by
/// <see cref="SparcFpuModel.MicroSparc2"/>.
/// </summary>
/// <remarks>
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
/// </remarks>
internal static class MicroSparcFpu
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
    /// The FSR version number of this FPU, FSR bits 19:17 (Table 3.0).
    /// </summary>
    public const uint FsrVersion = 4;

    /// <summary>
    /// The FSR bits an LDFSR writes: RD, TEM, fcc, aexc and cexc (Table 3.0, "writeable by
    /// LDFSR"); NS, ver, ftt, qne and the reserved bits keep their value.
    /// </summary>
    public const uint LdfsrMask = 0xCF80_0FFFu;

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
    private const int FttUnimplemented = 3;
    private const int FttSequenceError = 4;

    /// <summary>
    /// Puts the FPU in its power-on state: fp_execute, queue empty, FSR version 4.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    public static void Reset(ref CpuState cpu)
    {
        cpu.FpState = StateExecute;
        cpu.FqAddress = 0;
        cpu.FqInstruction = 0;
        cpu.FSR = (cpu.FSR & ~(FsrQne | FsrVerMask)) | (FsrVersion << 17);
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
        if (cpu.FpState == StateExecute)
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
        int rdir = (int)(cpu.FSR >> 30);
        bool ufTrap = (cpu.FSR & (1u << 25)) != 0;
        int flags = 0;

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
                ulong b = RegisterAccess.ReadFReg(ref cpu, rs2);
                ulong r;
                FloatClass cb = Ieee754.Classify(b, Ieee754.Single, out _, out _, out _);
                if (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
                {
                    r = NaNResult(b, Ieee754.Single, ref flags);
                }
                else
                {
                    r = Ieee754.SquareRoot(b, Ieee754.Single, rdir, ref flags, out bool invalid);
                    if (invalid)
                    {
                        r = NaNResult(b, Ieee754.Single, ref flags);
                    }
                }
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0x2A: // FSQRTd
            {
                ulong b = RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E);
                ulong r;
                FloatClass cb = Ieee754.Classify(b, Ieee754.Double, out _, out _, out _);
                if (cb == FloatClass.QuietNaN || cb == FloatClass.SignalingNaN)
                {
                    r = NaNResult(b, Ieee754.Double, ref flags);
                }
                else
                {
                    r = Ieee754.SquareRoot(b, Ieee754.Double, rdir, ref flags, out bool invalid);
                    if (invalid)
                    {
                        r = NaNResult(b, Ieee754.Double, ref flags);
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
                ulong a = RegisterAccess.ReadFReg(ref cpu, rs1);
                ulong b = RegisterAccess.ReadFReg(ref cpu, rs2);
                ulong r = Binary(opf, a, b, Ieee754.Single, rdir, ufTrap, ref flags);
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
                return;
            }

            case 0x42: // FADDd
            case 0x46: // FSUBd
            case 0x4A: // FMULd
            case 0x4E: // FDIVd
            {
                ulong a = RegisterAccess.ReadFRegDouble(ref cpu, rs1 & 0x1E);
                ulong b = RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E);
                ulong r = Binary(opf, a, b, Ieee754.Double, rdir, ufTrap, ref flags);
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
                ulong b = RegisterAccess.ReadFReg(ref cpu, rs2);
                uint r = ToInt(b, Ieee754.Single, ref flags);
                CompleteSingle(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xD2: // FdTOi
            {
                ulong b = RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E);
                uint r = ToInt(b, Ieee754.Double, ref flags);
                CompleteSingle(ref cpu, instr, rd, r, flags);
                return;
            }

            case 0xC9: // FsTOd
            {
                ulong b = RegisterAccess.ReadFReg(ref cpu, rs2);
                FloatClass cb = Ieee754.Classify(b, Ieee754.Single, out _, out _, out _);
                ulong r;
                if (cb == FloatClass.QuietNaN)
                {
                    // (QNaN2): the operand's fraction bits on top, the extra low bits and the
                    // sign zeroed (Figure 3.2).
                    r = 0x7FF0_0000_0000_0000UL | ((b & 0x007F_FFFFUL) << 29);
                }
                else if (cb == FloatClass.SignalingNaN)
                {
                    flags |= Ieee754.FlagInvalid;
                    r = MeNaNDouble;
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
                ulong b = RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E);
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
                    r = MeNaNSingle;
                }
                else
                {
                    r = Ieee754.Convert(b, Ieee754.Double, Ieee754.Single, rdir, ufTrap, ref flags);
                }
                CompleteSingle(ref cpu, instr, rd, (uint)r, flags);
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

        ulong a = precision == Ieee754.Single ? RegisterAccess.ReadFReg(ref cpu, rs1) : RegisterAccess.ReadFRegDouble(ref cpu, rs1 & 0x1E);
        ulong b = precision == Ieee754.Single ? RegisterAccess.ReadFReg(ref cpu, rs2) : RegisterAccess.ReadFRegDouble(ref cpu, rs2 & 0x1E);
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
    private static ulong Binary(int opf, ulong a, ulong b, int precision, int rdir, bool ufTrap, ref int flags)
    {
        FloatClass ca = Ieee754.Classify(a, precision, out _, out _, out _);
        FloatClass cb = Ieee754.Classify(b, precision, out _, out _, out _);
        if (ca == FloatClass.SignalingNaN || cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
            return precision == Ieee754.Single ? MeNaNSingle : MeNaNDouble;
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
            // ASSUMPTION: ME_NaN (see the class remarks).
            return precision == Ieee754.Single ? MeNaNSingle : MeNaNDouble;
        }
        return r;
    }

    // The result of a single-operand FPop with a NaN operand (Figure 3.1, row "none"): a quiet
    // NaN comes back with its sign cleared, a signaling one gives ME_NaN and invalid. For an
    // invalid operation on a number (the root of a negative number) it is ME_NaN too
    // (ASSUMPTION, see the class remarks); the caller has already raised invalid then.
    private static ulong NaNResult(ulong b, int precision, ref int flags)
    {
        FloatClass cb = Ieee754.Classify(b, precision, out _, out _, out _);
        if (cb == FloatClass.QuietNaN)
        {
            return b & ~Ieee754.SignMask(precision);
        }
        if (cb == FloatClass.SignalingNaN)
        {
            flags |= Ieee754.FlagInvalid;
        }
        return precision == Ieee754.Single ? MeNaNSingle : MeNaNDouble;
    }

    // FsTOi / FdTOi. Figure 3.2: +QNaN gives ME_NaN, -QNaN -imax, +SNaN +imax, -SNaN -imax.
    // Every NaN is invalid (V8 Appendix N.7).
    private static uint ToInt(ulong b, int precision, ref int flags)
    {
        FloatClass cb = Ieee754.Classify(b, precision, out int sign, out _, out _);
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

    private static void CompleteSingle(ref CpuState cpu, uint instr, int rd, uint result, int flags)
    {
        if (TrapIfEnabled(ref cpu, instr, flags))
        {
            return;
        }
        RegisterAccess.WriteFReg(ref cpu, rd, result);
    }

    private static void CompleteDouble(ref CpuState cpu, uint instr, int rd, ulong result, int flags)
    {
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
