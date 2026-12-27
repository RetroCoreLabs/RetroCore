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
        /// ROBJE - ReadObjectEntry
        /// Code 41B (octal) = 33 decimal
        ///
        /// Gets information about an opened file or device. An object entry
        /// describes each file. It contains the file name, the access rights,
        /// the date last opened for read and write, the size, and more.
        ///
        /// Parameters (from MASTER reference ND-860228.2 EN):
        ///   [I] FileNumber (WORD) - The file number. See OpenFile.
        ///   [O] Buff (BYTES[64]) - The 64 byte object entry buffer. See appendix C.
        ///
        /// Device routing (SINTRAN Appendix B):
        ///   0-63:   Character devices -> Synthetic ObjectEntry (console)
        ///   64-127: Mass storage files -> OpenFileTable lookup
        ///   1024+:  Terminals -> Synthetic ObjectEntry (console)
        ///   Others: Error 46 (unsupported)
        ///
        /// Returns:
        ///   K flag set on error, error code in W1:
        ///     46  = No such filename (unsupported device) (line 26154)
        ///     90  = No file opened with this number (line 26198)
        ///     111 = Missing parameter (line 26232)
        ///
        /// Reference: SINTRAN III System Supervisor (ND-830003), Appendix C
        /// </summary>
        internal MonitorCallResult ROBJE(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: argCount={argCount} -> Error: Missing parameters", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read file/device number
            uint fileNumber = ReadMemory32(argAddresses[0]);
            uint buffAddr = argAddresses[1];

            Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber}, BuffAddr=0x{buffAddr:X8}", Logger.LogLevel.Debug);

            ObjectEntry entry;

            // Route by device class
            if (DeviceClassification.IsCharacterDevice(fileNumber))
            {
                // Character devices (0-63): Console I/O
                entry = HandleCharacterDeviceROBJE(fileNumber);
                Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> Character device", Logger.LogLevel.Debug);
            }
            else if (DeviceClassification.IsMassStorageFile(fileNumber))
            {
                // Mass storage files (64-127): Look up in OpenFileTable
                OpenFileEntry openEntry = _openFileTable.Get((int)fileNumber);
                if (openEntry == null || !openEntry.InUse)
                {
                    Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> Error: File not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                    // (FileNo already passed the mass-storage range check above; this is purely a not-open check.)
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                entry = openEntry.ObjectEntry;
                Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> '{entry.ObjectName}.{entry.Type}'", Logger.LogLevel.Debug);
            }
            else if (DeviceClassification.IsTerminal(fileNumber))
            {
                // Terminals: Console I/O (similar to character devices)
                entry = HandleTerminalDeviceROBJE(fileNumber);
                Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> Terminal device", Logger.LogLevel.Debug);
            }
            else
            {
                // Unsupported device class
                Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> Error: Unsupported device", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030), as the C reports.
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Serialize ObjectEntry to 64-byte buffer
            byte[] buffer = entry.ToBuffer();

            // Write buffer to memory
            for (int i = 0; i < ObjectEntry.Size; i++)
            {
                WriteMemory8(buffAddr + (uint)i, buffer[i]);
            }

            Logger.Log($"MON 41B [ROBJE / ReadObjectEntry]: FileNo={fileNumber} -> Wrote 64-byte ObjectEntry to 0x{buffAddr:X8}", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Create a synthetic ObjectEntry for character devices (0-63).
        /// Names aligned with C implementation for consistency.
        /// </summary>
        private ObjectEntry HandleCharacterDeviceROBJE(uint deviceNo)
        {
            // Create terminal name based on device number
            // Aligned with C implementation (mon_41B_ReadObjectEntry.c)
            string name;
            switch (deviceNo)
            {
                case 0:
                    name = "TERMINAL";
                    break;
                case 1:
                    name = "INPUT";
                    break;
                case 2:
                    name = "OUTPUT";
                    break;
                case 3:
                    name = "ERROR-LOG";
                    break;
                default:
                    name = $"DEVICE-{deviceNo}";
                    break;
            }

            return ObjectEntry.CreateTerminal(name, (ushort)deviceNo);
        }

        /// <summary>
        /// Create a synthetic ObjectEntry for terminal devices (1024+).
        /// </summary>
        private ObjectEntry HandleTerminalDeviceROBJE(uint deviceNo)
        {
            // Create terminal name based on device number range
            string name;
            int termNumber;

            if (deviceNo >= 1024 && deviceNo <= 1087)
            {
                // Terminals 65-128 (octal 2000-2077)
                termNumber = (int)(deviceNo - 1024 + 65);
            }
            else if (deviceNo >= 1472 && deviceNo <= 1535)
            {
                // Terminals 129-192 (octal 2700-2777)
                termNumber = (int)(deviceNo - 1472 + 129);
            }
            else if (deviceNo >= 1536 && deviceNo <= 1599)
            {
                // Terminals 193-256 (octal 3000-3077)
                termNumber = (int)(deviceNo - 1536 + 193);
            }
            else
            {
                termNumber = (int)deviceNo;
            }

            name = $"TERMINAL-{termNumber}";
            return ObjectEntry.CreateTerminal(name, (ushort)deviceNo);
        }
    }
}

#endif
