//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// IOUT - OutNumber
        /// Code 35B (octal) = 29 decimal
        ///
        /// Writes a number to the user's terminal.
        /// The number can be output as an octal or a decimal value.
        ///
        /// Parameters:
        ///   [I] Format (INTEGER2) - Output format:
        ///       2 = binary (bit pattern)
        ///       8 = octal
        ///       10 = decimal
        ///       16 = hexadecimal
        ///   [I] Number (INTEGER2) - The number to be written (-32768 to 32767).
        ///
        /// Returns:
        ///   No error return
        /// </summary>
        internal MonitorCallResult IOUT(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count. Without it a short call read the format and the
            // number from ADDRESS 0 and printed whatever that produced, so a caller that got its
            // arguments wrong saw plausible output instead of an error
            // (mon_35B_OutNumber.c:26-32 refuses the call).
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 35B [IOUT / OutNumber]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read format (base)
            uint format = ReadMemory32(argAddresses[0]);

            // Read number as signed 16-bit value
            uint rawNumber = ReadMemory32(argAddresses[1]);
            short number = (short)(rawNumber & 0xFFFF);

            // Convert number to string based on format
            string output;
            switch (format)
            {
                case 2:
                    // Binary - show 16-bit pattern
                    output = Convert.ToString((ushort)number, 2).PadLeft(16, '0');
                    break;
                case 8:
                    // Octal
                    if (number < 0)
                    {
                        output = "-" + Convert.ToString(-number, 8);
                    }
                    else
                    {
                        output = Convert.ToString(number, 8);
                    }
                    break;
                case 16:
                    // Hexadecimal
                    if (number < 0)
                    {
                        output = "-" + Convert.ToString(-number, 16).ToUpperInvariant();
                    }
                    else
                    {
                        output = Convert.ToString(number, 16).ToUpperInvariant();
                    }
                    break;
                case 10:
                default:
                    // Decimal (default)
                    output = number.ToString();
                    break;
            }

            // Output to console
            WriteStringToConsole(output);

            Logger.Log($"MON 35B [IOUT / OutNumber]: Format={format}, Number={number} -> \"{output}\"", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Helper method to write a string to the console using _consoleIO.
        /// </summary>
        private void WriteStringToConsole(string text)
        {
            if (_consoleIO != null)
            {
                for (int i = 0; i < text.Length; i++)
                {
                    _consoleIO.WriteChar((byte)text[i]);
                }
            }
            else
            {
                System.Console.Write(text);
            }
        }
    }
}

#endif
