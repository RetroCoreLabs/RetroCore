//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// UEADM (UEAdministrator) - "Handle User Environment"
        /// Code 321 (octal) = 209 decimal
        ///
        /// LIVE, IMPLEMENTED call on real SINTRAN L / VSX-500 (NOT deprecated - the earlier
        /// "deprecated" claim here was wrong). The C-side carve of the real image found a named
        /// UEADM worker @126111B (present in the ND-500 monitor segments 026-S3IMPIT and
        /// 030-S3SM5) and 312B MOINF's MCTAB reports 321B as a populated, available slot.
        ///
        /// NC A06's feature-detect loop (PC 0x08029092: 262B CPUST then 312B MOINF for 321B)
        /// gates on UEADM being available; when it is, NC calls UEADM(handle, buffer, size) to
        /// FILL a buffer with user-environment entries and walks the resulting list. Returning
        /// unavailable (or an error here) leaves that list empty -> NC walks a NULL entry -> the
        /// converged codegen crash at PV 0x080241FC. See project_nd500_cross_emulator_alignment.
        ///
        /// STATUS: the availability (312B) side is correct (this handler is wired, so 312B
        /// MOINF reports 321B available). The DISPOSITION is now ported from the C side; the
        /// buffer PAYLOAD is still not implemented - see below.
        ///
        /// DISPOSITION (ported verbatim from nd500x
        /// src/_libmon.old/handlers/mon_321B_UEAdministrator.c), byte-proven by the L-VSX-500
        /// carve of the real worker at 065453B:
        ///   - arg[0] is a sub-function SELECTOR, range-checked to [1..8]
        ///     (065461-065467: SAT 1 / SKP IF DA GRE ST ... SAT 10 / SKP IF DT LST SA).
        ///   - IN RANGE -> the success epilogue at 066644B takes the SKIP return, i.e. the call
        ///     returns with the error (K) flag CLEAR.
        ///   - OUT OF RANGE -> the worker stores 124B into the selector slot
        ///     (065470 LDA 124 / 065471 STA ,X 12) and takes the non-skip (error) return.
        ///   - w1 on success: the ND-100 worker leaves A = the param-block base and conveys its
        ///     real result through the skip-return, not through A. Callers pre-zero their result
        ///     slot, so 0 ("no error") is returned. [inference, marked as such in the C]
        ///
        /// WHY THIS CHANGED: returning an error for EVERY call - including the in-range selector 1
        /// that every real caller uses - is not "no silent fallback", it is the WRONG byte-proven
        /// answer. It broke LED: LED calls 321B during start-up, took the error path and trapped
        /// instead of drawing its screen. The C reference has returned success for in-range
        /// selectors since its own carve; C# was simply behind.
        ///
        /// STILL OPEN - the buffer PAYLOAD. The C carries the same gap and says so: returning K
        /// clear is NECESSARY but not sufficient for the linker's HELP/REFER crash, because UEADM
        /// must ALSO write per-user data into a caller buffer that the caller later walks. The
        /// CONTENT of that buffer is NOT byte-proven by the carve, so neither emulator invents it.
        /// See nd500x docs/CARVE-QUESTION-321B-UEADM.md.
        /// </summary>
        internal MonitorCallResult UEADM(uint argCount, uint[] argAddresses)
        {
            // Log the 3 args NC passes (handle, buffer, size) - byte-verified ground truth for the
            // cross-emulator diff. NC iterates handle = 1 then 2, buffer = 0x0801CA58, size = 0x30
            // (48 bytes = 24 halfword entries) per the converged CHECK-B run.
            uint handle = argCount >= 1 && argAddresses != null && argAddresses.Length >= 1 ? ReadMemory32(argAddresses[0]) : 0;
            uint buffer = argCount >= 2 && argAddresses != null && argAddresses.Length >= 2 ? ReadMemory32(argAddresses[1]) : 0;
            uint size = argCount >= 3 && argAddresses != null && argAddresses.Length >= 3 ? ReadMemory32(argAddresses[2]) : 0;

            // arg[0] carries the sub-function SELECTOR (the C reads the same slot with
            // mon_read_param_word(ctx, 0)). NC's "handle" 1 then 2 IS that selector - the C notes
            // HELP issues selectors 1, 1, 2. With no argument at all, treat it as the in-range
            // default rather than faulting, exactly as the C does.
            uint selector = argCount >= 1 && argAddresses != null && argAddresses.Length >= 1 ? handle : 1;

            Logger.Log($"MON 321B [UEADM / UEAdministrator]: IN: selector={selector} (args={argCount}) " +
                       $"a1=0x{buffer:X8} size=0x{size:X8}", Logger.LogLevel.Debug);

            // Range-check [1..8], exactly as the worker does at 065461-065467.
            if (selector < 1 || selector > 8)
            {
                Logger.Log($"MON 321B [UEADM]: selector {selector} out of range [1..8] - returning error 124B",
                           Logger.LogLevel.Warning);

                // The worker stores 124B into the SELECTOR SLOT on the error path
                // (065470 LDA 124 / 065471 STA ,X 12).
                // Decimal 124 = "Illegal parameter" (octal 174).
                if (argCount >= 1 && argAddresses != null && argAddresses.Length >= 1)
                {
                    WriteMemory32(argAddresses[0], 124);
                }

                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // EXPERIMENT RESULTS (2026-07-13, C-side UPDATE 31/34) - kept because they still bound
            // what the PAYLOAD work below must explain: with 312B reporting 321B available, NC takes
            // the UEADM path (crash pushed ~1700 instr later) but the converged PV 0x080241FC
            // persists. Filling UEADM's output param-1 (C side) AND the region NC indexes 0x0801CA58 +
            // all three arg slots (C# causality test) does NOT move the crash's NULL p = mem[callerB+
            // 0x14] off 0. So UEADM's output is NOT the source of that NULL list - the list is filled
            // from a different structure (parent walk at 0x080240CA, cursor = parent-b.0x14 - 2),
            // which is being traced separately.
            //
            // Note what those results do and do NOT say: they say filling the buffer does not fix
            // NC's crash. They never said the DISPOSITION should be an error - that part was ours,
            // and it was wrong.

            // In range -> success epilogue at 066644B takes the skip return (K clear).
            // No per-user table is exposed, so w1 = 0.
            _regs.I1 = 0;
            Logger.Log($"MON 321B [UEADM]: OUT: selector {selector} handled (success)", Logger.LogLevel.Machine);
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
