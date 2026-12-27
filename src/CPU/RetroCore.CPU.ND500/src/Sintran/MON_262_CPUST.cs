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
        /// CPUST
        /// Code 262 (octal) = 178 decimal
        /// </summary>
        ///
        /// Function:
        /// Get system information including CPU type and system status.
        ///
        /// Monitor call format:
        ///   MON 262
        ///
        /// Input Parameters:
        ///   A = function code
        ///
        /// Output Parameters:
        ///   Depends on function code
        ///   For CPU type: Returns 100 for ND-100, 500 for ND-500
        ///
        /// Rules:
        /// 1. Useful for programs to detect what CPU they're running on.
        /// 2. Used to query system configuration and status.
        internal MonitorCallResult CPUST(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count and array
            if (argAddresses == null || argAddresses.Length < 2 || argCount < 2)
            {
                Logger.Log($"MON 262B [CPUST / GetSystemInfo]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read system number (input, not really used)
            uint sysNum = ReadMemory32(argAddresses[0]);
            uint bufferAddr = argAddresses[1];

            Logger.Log($"MON 262B [CPUST / GetSystemInfo]: SysNum={sysNum}", Logger.LogLevel.Debug);

            // Write 24-byte buffer
            // Bytes 0:1 - System number (16 bits)
            WriteMemory8(bufferAddr + 0, 0);
            WriteMemory8(bufferAddr + 1, 1);  // System 1

            // Bytes 2:3 describe the FRONT-END ND-100-family CPU that runs SINTRAN III, NOT the
            // ND-500 coprocessor - the L07 oracle (mon-oracle-for-NC/262B-CPUST.md, sec 5) is
            // explicit that there is no ND-500 encoding for these two bytes and that a real machine
            // reports the front-end identity here. On an ND-5800 the front end is an
            // ND-110/CX-class CPU, so per the manual table:
            //   byte 2 = 4  (ND-110/CX or ND-120/CX, 48-bit FP)
            //   byte 3 = 3  (ND-110/CX / ND-120/CX, 16-PIT micro-segment administration)
            // (Previously 0/0, which is not a valid ND-100-family value.)
            WriteMemory8(bufferAddr + 2, 4);   // CPU type: ND-110/CX 48-bit FP
            WriteMemory8(bufferAddr + 3, 3);   // Instruction set: 16-PIT micro-seg admin

            // Bytes 4:5 - Microprogram version. Report the ND-5800 control-store version 11930
            // (0x2E9A = MICRO-5800-B30), the same value the sysgen range-check and the octobus
            // VERSION path expect for an ND-5800.
            WriteMemory8(bufferAddr + 4, (11930 >> 8) & 0xFF);
            WriteMemory8(bufferAddr + 5, 11930 & 0xFF);

            // Bytes 6:7 - System type = the machine MODEL number. This machine is an ND-5800, so
            // report 5800 (the field that carries 100/500/502/5561/... per the manual). This is
            // where "CPU type 5800" belongs - not byte 2, which is the front-end CPU-type enum.
            WriteMemory8(bufferAddr + 6, (5800 >> 8) & 0xFF);
            WriteMemory8(bufferAddr + 7, 5800 & 0xFF);

            // Byte 8 - Operating system (5 = SINTRAN III VSX-500)
            WriteMemory8(bufferAddr + 8, 5);

            // Byte 9 - OS version (ASCII 'L' = 0x4C for SINTRAN L)
            WriteMemory8(bufferAddr + 9, (byte)'L');

            // Bytes 10:11 - Reserved
            WriteMemory8(bufferAddr + 10, 0);
            WriteMemory8(bufferAddr + 11, 0);

            // Bytes 12:13 - Patch level indicator
            WriteMemory8(bufferAddr + 12, 0);
            WriteMemory8(bufferAddr + 13, 0);

            // Bytes 14:15 - Generation time (minutes)
            WriteMemory8(bufferAddr + 14, 0);
            WriteMemory8(bufferAddr + 15, 0);

            // Bytes 16:17 - Generation time (hours)
            WriteMemory8(bufferAddr + 16, 0);
            WriteMemory8(bufferAddr + 17, 0);

            // Bytes 18:19 - Generation time (day)
            WriteMemory8(bufferAddr + 18, 0);
            WriteMemory8(bufferAddr + 19, 1);

            // Bytes 20:21 - Generation time (month)
            WriteMemory8(bufferAddr + 20, 0);
            WriteMemory8(bufferAddr + 21, 1);

            // Bytes 22:23 - Generation time (year - 1990)
            WriteMemory8(bufferAddr + 22, (1990 >> 8) & 0xFF);
            WriteMemory8(bufferAddr + 23, 1990 & 0xFF);

            Logger.Log($"MON 262B [CPUST / GetSystemInfo]: -> SysType=500, OS=VSX-500, Version=L", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
