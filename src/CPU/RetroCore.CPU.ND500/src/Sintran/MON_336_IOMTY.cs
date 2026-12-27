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
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        // Function codes are OCTAL in the manual, so 012B == 10 decimal.
        /// <summary>336B function 12B - set/reset 8-bit unmodified input/output.</summary>
        private const uint IomtyFuncSet8BitUnmodified = 10;   // 12B

        /// <summary>
        /// IOMTY - Terminal / TerminalFunction
        /// Code 336B (octal) = 222 decimal
        ///
        /// I/O multifunction call: changes the attributes of terminal and terminal access device
        /// (TAD) input/output. Also configures NET/One interfaces and SCSI disks. The number of
        /// parameters varies by function, so they are passed in an array.
        ///
        /// The ND-500 form is FOUR arguments, from the manual's own ASSEMBLY-500 example
        /// (ND-860228.2 EN page 503):
        ///
        ///     CALLG TerminalFunction, 4, Func, Size, ParamArray, Status2
        ///     IF K GO Error
        ///     W1 =: Status1
        ///
        ///   [I]  FunctionCode  - see the table below
        ///   [I]  ArrayLength   - array size (no. of parameters); must be at least the minimum
        ///                        for the function
        ///   [IO] ParameterArray- function parameter array (max 760B)
        ///   [O]  Status2       - standard error code (appendix A)
        ///
        /// Function codes (OCTAL; ND-860228.2 EN pages 504-505):
        ///    0 Set logical device number to become own terminal
        ///    1 Reset to original own terminal
        ///    2 Set character conversion mode for device no. 0
        ///    3 Get character conversion mode for device no. 0
        ///    4 Set echo strategy                 5 Get echo strategy
        ///    6 Set break strategy                7 Get break strategy
        ///   10 Set communication mode for terminal
        ///   11 Get communication mode for terminal
        ///   12 Set/reset 8-bit unmodified input and output      &lt;-- IMPLEMENTED
        ///   13 List logical device numbers of terminals and TADs in system
        ///   14 Display functions                15 Change signals on an RS-232 (V.24) connection
        ///   16 Set/reset terminal interface in/from test mode
        ///   17 Connect NIU on specified device number (VSX only)
        ///   20 Disconnect NIU on specified device number (VSX only)
        ///   21 Read/write on a PIO interface     22 Get magic number for a TAD (VSX only)
        ///   23 Access the CI window on a NQTS controller (VSX only)
        ///   24 Get no-reserve status of a device (VSX only)
        ///   25 Set/reset no-reserve status of a device (VSX only)
        ///  100 Return function parameters set by functions 101-177
        ///  101 Set terminal type                102 Set escape or local character
        ///  103 Xon/Xoff protocol, input control 104 Xon/Xoff protocol, output control
        ///  105 Set Xon/Xoff only or dual        106 Set character length
        ///  107 Set baud rate for terminal       110 Set number of stop bits
        ///  111 Set terminal to printer / reset  112 Set half or full duplex on terminal
        ///  113 Set/reset variable speed         114 Set/reset terminal connected to printer
        ///  200-203 NOTS configuration (VSX only)
        ///  300-303 SCSI device definition (VSX only)
        ///
        /// Manual notes (page 505): device number 1 is the console terminal; for a background
        /// program logical device number 0 means own terminal.
        /// </summary>
        /// <remarks>
        /// Ported from nd500x ndmonlib mon_336B_Terminal.c. Two details there are load-bearing and
        /// kept here: the extracted parameter YAML lists only THREE parameters - it dropped
        /// Status2, an OUT parameter - and W1 must be set explicitly on success. Failing either is
        /// the 412B FSCNT / 144B MAGTP defect class, where the call reports success and the caller
        /// then acts on a STALE value (for W1, the CALLG target address) and fails far away from
        /// the real cause.
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult IOMTY(uint argCount, uint[] argAddresses)
        {
            if (argCount < 3 || argAddresses == null || argAddresses.Length < 3)
            {
                Logger.Log($"MON 336B [IOMTY / TerminalFunction]: Missing parameters (need at least 3, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint func = ReadMemory32(argAddresses[0]);
            uint arrayLen = ReadMemory32(argAddresses[1]);
            // The array is passed BY REFERENCE: the argument slot IS the array's address.
            uint arrayAddr = argAddresses[2];

            Logger.Log($"MON 336B [IOMTY / TerminalFunction]: IN: Func={System.Convert.ToString(func, 8)}B, ArrayLength={arrayLen}, ArrayAddr=0x{arrayAddr:X8}", Logger.LogLevel.Device);

            bool ok;
            uint errorCode = 0;

            switch (func)
            {
                case IomtyFuncSet8BitUnmodified:
                    ok = IomtySet8Bit(arrayAddr, arrayLen, out errorCode);
                    break;

                default:
                    // Every other function is a real terminal/NIU/SCSI attribute operation we do
                    // not model. Return a real SINTRAN error rather than pretending to succeed - a
                    // silent success would let a caller act on an unchanged parameter array, which
                    // is exactly the failure mode that made 144B MAGTP so expensive to find.
                    Logger.Log($"MON 336B [IOMTY]: function {System.Convert.ToString(func, 8)}B not implemented", Logger.LogLevel.Warning);
                    // Decimal 124 = "Illegal parameter" (octal 174).
                    errorCode = 124;
                    ok = false;
                    break;
            }

            // Status2 is the 4th ND-500 argument and is an OUT parameter carrying the standard
            // error code. The caller separately takes its own status from W1 ("W1 =: Status1" in
            // the manual's example, which the ND linker does verbatim). Only write it when the
            // caller actually passed it.
            if (argCount >= 4 && argAddresses.Length >= 4)
            {
                WriteMemory32(argAddresses[3], ok ? 0u : 1u);
            }

            if (!ok)
            {
                _regs.I1 = errorCode;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // W1 = Status1 (ND-860228: "W1 =: Status1" on the OK return). Without an explicit
            // W1 = 0 the linker reads a stale value as Status1.
            _regs.I1 = 0;
            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// 336B function 12B - set/reset 8-bit unmodified input/output.
        /// "Unmodified" means no parity on the most significant bit in a byte.
        ///
        ///   Word 1 = logical device number
        ///   Word 2 = 8-bit status: 0 = set 8-bit unmodified I/O
        ///                          1 = reset to 7-bit I/O, parity on most significant bit
        ///
        /// Minimum function parameter array size is 2 (manual page 506 rules table).
        /// </summary>
        /// <remarks>
        /// The ND linker issues exactly this at startup: Func=12B, Size=2, ParamArray=[1, 0] -
        /// "set 8-bit unmodified on the console terminal". Note the INVERTED sense: parameter 0
        /// means enable 8-bit.
        /// </remarks>
        /// <param name="arrayAddr">Address of the function parameter array.</param>
        /// <param name="arrayLen">Number of words in the parameter array.</param>
        /// <param name="errorCode">Receives the SINTRAN error code when the function fails.</param>
        /// <returns>true on success.</returns>
        private bool IomtySet8Bit(uint arrayAddr, uint arrayLen, out uint errorCode)
        {
            if (arrayLen < 2)
            {
                Logger.Log($"MON 336B [IOMTY]: function 12B needs array size >= 2, got {arrayLen}", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174).
                errorCode = 124;
                return false;
            }

            uint deviceNo = ReadMemory32(arrayAddr);
            uint bitStatus = ReadMemory32(arrayAddr + 4);

            // 0 means SET 8-bit unmodified; 1 means reset to 7-bit with parity. The sense is
            // inverted relative to the boolean we keep.
            bool eightBit = bitStatus == 0;
            _terminalStateManager.SetEightBitIO(deviceNo, eightBit);

            Logger.Log($"MON 336B [IOMTY]: function 12B - device {System.Convert.ToString(deviceNo, 8)}B {(eightBit ? "set to 8-bit unmodified I/O (no parity on MSB)" : "reset to 7-bit I/O (parity on MSB)")}", Logger.LogLevel.Device);

            errorCode = 0;
            return true;
        }
    }
}

#endif
