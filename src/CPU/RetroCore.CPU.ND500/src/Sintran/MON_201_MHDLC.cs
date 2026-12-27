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
        /// MHDLC
        /// Code 201 (octal) = 129 decimal
        /// </summary>
        ///
        /// Function:
        /// Performs various HDLC functions. A HDLC is a high-level data link to another computer. You may send 
        ///
        /// Input Parameters:
        ///   func - Function code: Use 0 to send DCB to driver and 1 to receive DCB from driver
        ///   devNo - Logical device number: There are different logical device numbers for the input 
        ///   buffer - Address of driver control block: The first word in the DCB contains command info
        ///   uSize - Size of the used part of the driver control block in bytes.
        ///   mSize - Depends on the function code: maximum size of the driver control block in bytes 
        ///   status - HDLC error code:
        ///   param7 - 1: LDN not reserved by calling program.
        ///   param8 - 2: Illegal LDN. Not known by SINTRAN.
        ///   param9 - 3: No DCB in receiver queue.
        ///   param10 - 4: No vacant buffer for DCB.
        ///   param11 - 5: Illegal used DCB size (parameter 4).
        ///   param12 - 6: Illegal LDN. Not permitted from this monitor call.
        ///   param13 - 7: Max. DCB size (parameter 5) is less than used DCB size.
        ///   param14 - 10: Illegal function.
        ///   param15 - 11: Fatal error. The table is inconsistent.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult MHDLC(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint func = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // Function code: Use 0 to send DCB to driver and 1 to receive DCB from driver
            uint devNo = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // Logical device number: There are different logical device numbers for the input 
            uint buffer = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Address of driver control block: The first word in the DCB contains command info
            uint uSize = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Size of the used part of the driver control block in bytes.
            uint mSize = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Depends on the function code: maximum size of the driver control block in bytes 
            uint status = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // HDLC error code:
            uint param7 = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // 1: LDN not reserved by calling program.
            uint param8 = (argCount > 7) ? ReadMemory32(argAddresses[7]) : 0; // 2: Illegal LDN. Not known by SINTRAN.
            uint param9 = (argCount > 8) ? ReadMemory32(argAddresses[8]) : 0; // 3: No DCB in receiver queue.
            uint param10 = (argCount > 9) ? ReadMemory32(argAddresses[9]) : 0; // 4: No vacant buffer for DCB.
            uint param11 = (argCount > 10) ? ReadMemory32(argAddresses[10]) : 0; // 5: Illegal used DCB size (parameter 4).
            uint param12 = (argCount > 11) ? ReadMemory32(argAddresses[11]) : 0; // 6: Illegal LDN. Not permitted from this monitor call.
            uint param13 = (argCount > 12) ? ReadMemory32(argAddresses[12]) : 0; // 7: Max. DCB size (parameter 5) is less than used DCB size.
            uint param14 = (argCount > 13) ? ReadMemory32(argAddresses[13]) : 0; // 10: Illegal function.
            uint param15 = (argCount > 14) ? ReadMemory32(argAddresses[14]) : 0; // 11: Fatal error. The table is inconsistent.

            // TODO: Implement MHDLC logic
            // Performs various HDLC functions. A HDLC is a high-level data link to another computer. You may send 

            // Skeleton: Set K=false and throw not implemented
            Logger.Log($"MON 201B [MHDLC / HDLC functions]: func={func}, devNo={devNo}, buffer=0x{buffer:X}, uSize={uSize}, mSize={mSize} -> Error: Not implemented", Logger.LogLevel.Device);
            return UnimplementedMon(129, "MHDLC", argCount, argAddresses);
        }
    }
}

#endif
