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
        /// GUSNA
        /// Code 214 (octal) = 140 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the name of a user. The user may be on a remote computer if the COSMOS network is installed. Th
        ///
        /// Input Parameters:
        ///   None
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        /// <summary>Width of the GUSNA output name field, in characters.</summary>
        private const int GusnaNameLength = 16;

        /// <remarks>
        /// <para>
        /// Carve-verified contract (006-S3FS:105301B): returns the name of the user identified by
        /// (DirectoryIndex, UserIndex) into a 16-char output buffer, plus a RemoteFlag (0 = local).
        /// The ND LINKER uses it in a two-pass file search (current user, then (SYSTEM)).
        /// </para>
        /// <para>
        /// Parameters: [O] UserName (STRING), [I] DirectoryIndex, [I] UserIndex,
        /// [O] RemoteFlag, [O] RemoteSystem (STRING).
        /// </para>
        /// <para>
        /// We return the emulator's current user name, upper-cased and SPACE-padded to 16 chars
        /// (SINTRAN string convention - no NUL terminator, blank-filled), with RemoteFlag = 0.
        /// Ported from nd500x ndmonlib mon_214B_GetUserName.c.
        /// </para>
        /// </remarks>
        internal MonitorCallResult GUSNA(uint argCount, uint[] argAddresses)
        {
            if (argCount < 3 || argAddresses == null || argAddresses.Length < 3)
            {
                Logger.Log($"MON 214B [GUSNA / GetUserName]: Missing parameters (need >=3, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint directoryIndex = ReadMemory32(argAddresses[1]);
            uint userIndex = ReadMemory32(argAddresses[2]);

            string user = CurrentUser;
            if (string.IsNullOrEmpty(user)) user = "GUEST";

            // --- OUTPUT PARAMETERS ---
            // arg0: the user name, upper-cased and space-padded to exactly 16 chars.
            uint nameAddr = argAddresses[0];
            for (int i = 0; i < GusnaNameLength; i++)
            {
                char c = (i < user.Length) ? user[i] : ' ';
                if (c >= 'a' && c <= 'z') c = (char)(c - 'a' + 'A');
                WriteMemory8(nameAddr + (uint)i, (byte)c);
            }

            // arg3: RemoteFlag = 0 (local user)
            if (argCount >= 4 && argAddresses.Length >= 4)
            {
                WriteMemory32(argAddresses[3], 0);
            }

            Logger.Log($"MON 214B [GUSNA / GetUserName]: DirIndex={directoryIndex}, UserIndex={userIndex} -> UserName='{user}' (local)", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
