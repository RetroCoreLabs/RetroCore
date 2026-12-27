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
        /// FSMTY (File System Multifunction)
        /// Code 327 (octal) = 215 decimal
        ///
        /// A multifunction call; the function is selected by the first argument.
        /// Introduced J-version, extended J..M. Byte-behaviour-identical port of nd500x
        /// ndmonlib mon_327B_FileSystemFunction.c.
        ///
        /// Functions serviced here (the ones the ND-500 tools use, plus the cheap ones):
        ///   1 WRBIX - write back index blocks: no-op on RetroCore (writes go through the
        ///             host file immediately), so it reports success.
        ///   2 return block size of an open file (in bytes).
        ///   3 get full file name of an open file (into a plain byte buffer at the arg addr).
        ///   4 get file/device info == GTYPR (MON 45B); shares GtyprFill().
        /// Other functions (5..13B) are directory/security operations not exercised by these
        /// tools; they return benign success rather than trapping the DOM.
        ///
        /// Output: K flag set on error, error code in I1.
        /// </summary>
        internal MonitorCallResult FSMTY(uint argCount, uint[] argAddresses)
        {
            if (argAddresses == null || argAddresses.Length < 1 || argCount < 1)
            {
                Logger.Log("MON 327B [FSMTY]: missing function code", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Matches C MON_ERR_MISSING_PARAMETER.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint func = ReadMemory32(argAddresses[0]);

            switch (func)
            {
                case 1: // WRBIX - flush index blocks. RetroCore writes through -> nothing to do.
                    Logger.Log("MON 327B [FSMTY] fn 1 (WRBIX): no-op (write-through)", Logger.LogLevel.Debug);
                    return new MonitorCallResult(success: true, kFlag: false);

                case 2: // [1] open file no, [2] returned block size in bytes
                {
                    uint u = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0;
                    OpenFileEntry e = _openFileTable.Get((int)u);
                    uint bs = (e != null && e.InUse) ? e.BlockSize : 512u;
                    if (argCount > 2 && argAddresses.Length > 2) WriteMemory32(argAddresses[2], bs);
                    Logger.Log($"MON 327B [FSMTY] fn 2 (block size): file={u} -> {bs} bytes", Logger.LogLevel.Debug);
                    return new MonitorCallResult(success: true, kFlag: false);
                }

                case 3: // [1] open file no, [2] byte buffer to receive NAME:TYPE (null-terminated)
                {
                    uint u = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0;
                    OpenFileEntry e = _openFileTable.Get((int)u);
                    if (e == null || !e.InUse)
                    {
                        Logger.Log($"MON 327B [FSMTY] fn 3 (get name): bad file number {u}", Logger.LogLevel.Warning);
                        // Decimal 2 = "Bad file number" (octal 002).
                        _regs.I1 = 2;
                        return new MonitorCallResult(success: false, kFlag: true);
                    }
                    string name = e.ObjectEntry?.ObjectName ?? "";
                    string type = e.ObjectEntry?.Type ?? "";
                    string full = string.IsNullOrEmpty(type) ? name : $"{name}:{type}";
                    if (argCount > 2 && argAddresses.Length > 2)
                    {
                        // Mirror C mon_write_string: raw bytes at the arg address + null terminator.
                        uint addr = argAddresses[2];
                        for (int i = 0; i < full.Length; i++) WriteMemory8(addr + (uint)i, (byte)full[i]);
                        WriteMemory8(addr + (uint)full.Length, 0x00);
                    }
                    Logger.Log($"MON 327B [FSMTY] fn 3 (get name): file={u} -> '{full}'", Logger.LogLevel.Debug);
                    return new MonitorCallResult(success: true, kFlag: false);
                }

                case 4: // file/device info == GTYPR: [1] unit, [2] typing, [3] status, [4] sfn
                    GtyprFill(argAddresses, argCount, 1,
                              argCount > 2 ? 2 : -1,
                              argCount > 3 ? 3 : -1,
                              argCount > 4 ? 4 : -1);
                    Logger.Log($"MON 327B [FSMTY] fn 4 (GTYPR): unit={(argCount > 1 ? ReadMemory32(argAddresses[1]) : 0)}", Logger.LogLevel.Debug);
                    return new MonitorCallResult(success: true, kFlag: false);

                default:
                    // Directory / security / iteration functions (5..13B) - not exercised by
                    // the ND-500 tools. Report success (benign) rather than trapping the DOM.
                    Logger.Log($"MON 327B [FSMTY]: function {func} not implemented (benign success)", Logger.LogLevel.Warning);
                    return new MonitorCallResult(success: true, kFlag: false);
            }
        }
    }
}

#endif
