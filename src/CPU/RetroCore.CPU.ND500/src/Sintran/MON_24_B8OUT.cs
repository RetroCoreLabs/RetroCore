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
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// B8OUT - Out8Bytes
        /// Code 24B (octal) = 20 decimal
        ///
        /// Writes 8 bytes to a character device, e.g. a terminal.
        /// All 8 bytes are output (unlike OutUpTo8Bytes which stops at 0).
        ///
        /// On the ND-500, you are advised to use the faster OutputString.
        ///
        /// Parameters:
        ///   [I] DeviceNumber (INTEGER) - Logical device number. See appendix B.
        ///   [I] OutData (STRING) - Buffer containing 8 bytes to write.
        ///
        /// Returns:
        ///   K flag set on error, error code in W1
        /// </summary>
        internal MonitorCallResult B8OUT(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count. Without this the handler read the device number
            // and the data address from ADDRESS 0 and then wrote 8 bytes anyway - the C has always
            // refused the call instead (mon_24B_Out8Bytes.c:26-32).
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 24B [B8OUT / Out8Bytes]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            uint deviceNo = ReadMemory32(argAddresses[0]);

            // The 8 bytes live AT this address - it is the buffer, not a pointer to read through.
            uint dataAddr = argAddresses[1];

            Logger.Log($"MON 24B [B8OUT / Out8Bytes]: IN: DeviceNo={System.Convert.ToString(deviceNo, 8)}o, DataAddr=0x{dataAddr:X8}", Logger.LogLevel.Debug);

            // Route by device class, exactly as the C does.
            if (DeviceClassification.IsCharacterDevice(deviceNo) ||
                DeviceClassification.IsTerminal(deviceNo))
            {
                // Character device or terminal: all 8 bytes go out, including any NULs. That is
                // what separates B8OUT from M8OUT, which stops at the first 0 byte.
                for (int i = 0; i < 8; i++)
                {
                    byte b = ReadMemory8(dataAddr + (uint)i);
                    WriteCharToDevice(deviceNo, b);
                }

                Logger.Log($"MON 24B [B8OUT / Out8Bytes]: OUT: Wrote 8 bytes to device {System.Convert.ToString(deviceNo, 8)}o", Logger.LogLevel.Device);
            }
            else if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                OpenFileEntry entry = _openFileTable.Get((int)deviceNo);
                if (entry == null || !entry.InUse)
                {
                    Logger.Log($"MON 24B [B8OUT]: File {System.Convert.ToString(deviceNo, 8)}o not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132).
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                // Check the access mode allows writing. The C blocks the two READ-ONLY sequential
                // and random modes (mon_24B_Out8Bytes.c:74).
                if (entry.AccessMode == FileAccessMode.SequentialRead ||
                    entry.AccessMode == FileAccessMode.RandomRead)
                {
                    Logger.Log($"MON 24B [B8OUT]: File {System.Convert.ToString(deviceNo, 8)}o not open for writing", Logger.LogLevel.Warning);
                    // Decimal 124 = "Illegal parameter" (octal 174).
                    _regs.I1 = 124;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                for (int i = 0; i < 8; i++)
                {
                    byte b = ReadMemory8(dataAddr + (uint)i);
                    int result = _openFileTable.WriteByte((int)deviceNo, b);
                    if (result < 0)
                    {
                        Logger.Log($"MON 24B [B8OUT]: Write error on file {System.Convert.ToString(deviceNo, 8)}o", Logger.LogLevel.Warning);
                        _regs.I1 = 124;   // Illegal parameter (octal 174), as the C reports
                        return new MonitorCallResult(success: false, kFlag: true);
                    }
                }

                Logger.Log($"MON 24B [B8OUT]: OUT: Wrote 8 bytes to file {System.Convert.ToString(deviceNo, 8)}o", Logger.LogLevel.Debug);
            }
            else
            {
                // Unsupported device type. The C reports NO SUCH DEVICE NAME here; reporting "no
                // such file name" (46) instead sent the caller looking for a missing file when the
                // real complaint is the DEVICE.
                Logger.Log($"MON 24B [B8OUT / Out8Bytes]: Unsupported device {System.Convert.ToString(deviceNo, 8)}o", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030).
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
