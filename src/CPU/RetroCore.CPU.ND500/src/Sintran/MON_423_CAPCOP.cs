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
        /// CAPCOP (CopyCapability)
        /// Code 423 (octal) = 275 decimal
        /// </summary>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the argument words.</param>
        /// <returns>Error result (K=1), or never returns when the unimplemented-MON behaviour is Halt.</returns>
        /// <remarks>
        /// <para>
        /// Ported from nd500x <c>mon_423B_CopyCapability.c</c>, which is a TODO STUB there
        /// too: it logs its input words and returns an error without doing the work. Neither
        /// emulator implements this call yet.
        /// </para>
        /// <para>
        /// The C returns error -1, which is a stub marker rather than a real SINTRAN code. This
        /// side hands the call to the shared <see cref="SintranEmulation.UnimplementedMon"/>, which
        /// logs it in full and then either returns error 201B (illegal function code) so the program
        /// carries on - the DEFAULT - or halts the CPU, depending on the shell setting
        /// MON-UNIMPLEMENTED. See DOCSND500_MON_PORT_DISAGREEMENTS.md #3.
        /// </para>
        /// </remarks>
        internal MonitorCallResult CAPCOP(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS (logged, as the C does) ---
            uint sourceSegNo = (argCount > 0 && argAddresses != null && argAddresses.Length > 0) ? ReadMemory32(argAddresses[0]) : 0;
            uint sourceType = (argCount > 1 && argAddresses != null && argAddresses.Length > 1) ? ReadMemory32(argAddresses[1]) : 0;
            uint destSegNo = (argCount > 2 && argAddresses != null && argAddresses.Length > 2) ? ReadMemory32(argAddresses[2]) : 0;
            uint destType = (argCount > 3 && argAddresses != null && argAddresses.Length > 3) ? ReadMemory32(argAddresses[3]) : 0;
            uint accCode = (argCount > 4 && argAddresses != null && argAddresses.Length > 4) ? ReadMemory32(argAddresses[4]) : 0;

            Logger.Log($"MON 423B [CAPCOP / CopyCapability]: IN: SourceSegNo={sourceSegNo} SourceType={sourceType} DestSegNo={destSegNo} DestType={destType} AccCode={accCode}", Logger.LogLevel.Debug);

            Logger.Log("MON 423B [CAPCOP / CopyCapability]: -> NotImplemented", Logger.LogLevel.Machine);

            return UnimplementedMon(275, "CAPCOP", argCount, argAddresses);
        }
    }
}

#endif
