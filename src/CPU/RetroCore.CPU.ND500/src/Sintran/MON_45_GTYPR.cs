//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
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
        /// GTYPR (Get Type Ring)
        /// Code 45 (octal) = 37 decimal
        ///
        /// Source: ND-60.136.04A ND-500 Loader Monitor MON-call table
        ///   (45B GTYPR &lt;unit&gt; &lt;typing&gt; &lt;status&gt; &lt;Sintran III open file number&gt;).
        /// Hands back the SINTRAN III file number that DVINST (MON 503B) needs, plus a
        /// TYPING word and a status word. Equivalent to FSMTY (MON 327B) function 4.
        ///
        /// PARITY NOTE (mirrors nd500x ndmonlib mon_45B_GetTypeRing.c, decision 2026-07-30):
        /// The carved L07 dispatch actually routes an ND-500 45B to the native DBRK worker,
        /// but the FraTor ND-500 tools EMIT 45B with GTYPR's 4-arg signature and consume the
        /// returned file number, so we service it as GTYPR to make those tools run. This C#
        /// port is kept byte-behaviour-identical to the C reference.
        ///
        /// On nd500x/RetroCore the ND-500 open-file number IS the SINTRAN file number (the
        /// file-table key), so the returned &lt;Sintran III open file number&gt; is the input
        /// &lt;unit&gt; (identity). The TYPING flag-bit layout is not byte-proven, so we expose
        /// the open-file number in it as a best-effort value.
        /// </summary>
        internal MonitorCallResult GTYPR(uint argCount, uint[] argAddresses)
        {
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log($"MON 45B [GTYPR / GetTypeRing]: argCount={argCount} -> Error: Missing parameter (need >=1)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Matches C MON_ERR_MISSING_PARAMETER.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            GtyprFill(argAddresses, argCount, 0,
                      argCount > 1 ? 1 : -1,
                      argCount > 2 ? 2 : -1,
                      argCount > 3 ? 3 : -1);

            uint unit = ReadMemory32(argAddresses[0]);
            Logger.Log($"MON 45B [GTYPR / GetTypeRing]: unit={unit} -> sintran-file-number={unit}", Logger.LogLevel.Debug);
            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Shared GTYPR core, also called by MON 327B FSMTY function 4 (which shifts the
        /// argument indices by one for its leading function-code word). Pass -1 for any
        /// output index the caller did not supply. Fills:
        ///   typing  : flag bits + open-file number (best-effort: the open-file number)
        ///   status  : bit 0 = open for write, bit 1 = terminal/TAD
        ///   sfn     : SINTRAN III open file number (= input unit here, identity)
        /// Byte-behaviour-identical to nd500x mon_gtypr_fill() (mon_45B_GetTypeRing.c).
        /// </summary>
        internal void GtyprFill(uint[] argAddresses, uint argCount, int unitIdx,
                                int typingIdx, int statusIdx, int filenumIdx)
        {
            uint unit = ReadMemory32(argAddresses[unitIdx]);
            OpenFileEntry e = _openFileTable.Get((int)unit);

            uint typing = 0;
            uint status = 0;
            uint sfn = unit;   // identity: file-table key == SINTRAN file number

            if (e != null && e.InUse)
            {
                // AccessMode raw code >= 1 -> bit 0 (open for write). Mirrors the C
                // reference exactly ((int)access_mode >= 1); the status word is best-effort
                // and not byte-proven, so C and C# are kept identical rather than "corrected".
                if ((int)e.AccessMode >= 1) status |= 1u;
                // bit 1 = spooling file or terminal/TAD (0 for a plain mass-storage file).
                if (DeviceClassification.IsTerminal(e.ObjectEntry.DeviceNumber)) status |= 2u;
                typing = unit;     // best-effort: TYPING carries the open-file number
            }
            else if (DeviceClassification.IsTerminal(unit))
            {
                // <unit> was a device number for a terminal/TAD, not an open file.
                status |= 2u;
            }

            if (typingIdx >= 0) WriteMemory32(argAddresses[typingIdx], typing);
            if (statusIdx >= 0) WriteMemory32(argAddresses[statusIdx], status);
            if (filenumIdx >= 0) WriteMemory32(argAddresses[filenumIdx], sfn);
        }
    }
}

#endif
