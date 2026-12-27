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
        private const int MAX_MESSAGE_LEN = 512;

        /// <summary>
        /// MSG (OutMessage)
        /// Code 32B (octal) = 26 decimal
        ///
        /// Writes a message to the user's terminal. This is convenient for error
        /// messages in background programs.
        ///
        /// Parameters:
        ///   [I] Message (STRING): String message to write to user's terminal
        ///       (max 512 characters).
        /// </summary>
        internal MonitorCallResult MSG(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count (mon_32B_OutMessage.c:27-30). Without it a call
            // with no message argument fell straight through and reported SUCCESS having printed
            // nothing, so the caller had no way to tell its message was lost.
            if (argCount < 1 || argAddresses == null || argAddresses.Length < 1)
            {
                Logger.Log($"MON 32B [MSG / OutMessage]: Missing parameters (need 1, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read the message. The C reads it with the shared descriptor decoder
            // (mon_32B_OutMessage.c:34, "Pascal/FORTRAN use descriptors"), and so do we.
            //
            // This used to hand-roll its own detector: "it is a descriptor if byte 0 is 0x00 AND
            // byte 4 is 0x08" - that is, only if the string pointer happened to start 0x08xxxxxx.
            // A real FORTRAN-500 program whose descriptor pointed anywhere else failed the test,
            // fell into the in-place branch, read the descriptor's OWN first byte (0x00), stopped
            // immediately, and printed an EMPTY message - while reporting success. HELLO.DOM did
            // exactly that: six MSG calls, all "ok", nothing on the terminal.
            //
            // ReadDescriptorString validates the descriptor properly (length and pointer both
            // plausible) and returns empty when it is not one, so the in-place fallback below is
            // reached for hand-written callers - the same descriptor-then-fallback shape as
            // MON 12B SETCM and MON 317B UECOM, which hit this identical trap.
            // trimTrailingSpaces: FALSE. A message's length is exact and its trailing blanks are
            // part of the text - HELLO's FORTRAN runtime writes "\r\nprogram " (length 10) and then
            // the program name, so trimming printed "programHELLO terminated".
            string msgText = ReadDescriptorString(argAddresses[0], MAX_MESSAGE_LEN + 1, trimTrailingSpaces: false);
            if (string.IsNullOrEmpty(msgText))
            {
                msgText = ReadSintranString(argAddresses[0], MAX_MESSAGE_LEN + 1);
            }

            // Output the message to console/terminal via _consoleIO (same as OUTBT)
            if (_consoleIO != null)
            {
                for (int i = 0; i < msgText.Length; i++)
                {
                    _consoleIO.WriteChar((byte)msgText[i]);
                }
            }
            else
            {
                // Fallback to Console
                System.Console.Write(msgText);
            }

            // Log the call
            Logger.Log($"MON 32B [MSG / OutMessage]: -> \"{msgText}\" ({msgText.Length} chars)", Logger.LogLevel.Machine);

            // K=0 indicates success
            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
