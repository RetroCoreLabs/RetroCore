//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// SINTRAN III Device Classification based on Appendix B.
    ///
    /// Logical Device Number Ranges:
    ///   Octal 0-77 (0-63):           Character devices (terminals, printers, etc.)
    ///   Octal 100-177 (64-127):      Open mass storage files
    ///   Octal 2000-2077 (1024-1087): Terminals 65-128
    ///   Octal 2700-2777 (1472-1535): Terminals 129-192
    ///   Octal 3000-3077 (1536-1599): Terminals 193-256
    ///   All others:                  Unsupported -> Error 46
    /// </summary>
    public static class DeviceClassification
    {
        /// <summary>
        /// File number range for mass storage files.
        /// </summary>
        public const int FileNumberMin = 64;   // Octal 100
        public const int FileNumberMax = 127;  // Octal 177
        public const int FileTableSize = 64;   // 127 - 64 + 1
        public const int MaxDevices = 2048;    // Max device number for reservations

        /// <summary>
        /// Check if device is a character device (0-63).
        /// These are console I/O devices.
        /// </summary>
        public static bool IsCharacterDevice(uint deviceNo)
        {
            return deviceNo <= 63;
        }

        /// <summary>
        /// Check if device is a mass storage file (64-127).
        /// These require OpenFileTable lookup.
        /// </summary>
        public static bool IsMassStorageFile(uint deviceNo)
        {
            return deviceNo >= 64 && deviceNo <= 127;
        }

        /// <summary>
        /// Check if device is a terminal (various ranges).
        /// These are console I/O devices.
        /// </summary>
        public static bool IsTerminal(uint deviceNo)
        {
            return (deviceNo >= 1024 && deviceNo <= 1087) ||  // Terminals 65-128 (octal 2000-2077)
                   (deviceNo >= 1472 && deviceNo <= 1535) ||  // Terminals 129-192 (octal 2700-2777)
                   (deviceNo >= 1536 && deviceNo <= 1599);    // Terminals 193-256 (octal 3000-3077)
        }

        /// <summary>
        /// Check if device is a console device (character device or terminal).
        /// </summary>
        public static bool IsConsoleDevice(uint deviceNo)
        {
            return IsCharacterDevice(deviceNo) || IsTerminal(deviceNo);
        }

        /// <summary>
        /// Check if file number is valid for mass storage.
        /// </summary>
        public static bool IsValidFileNumber(int fileNumber)
        {
            return fileNumber >= FileNumberMin && fileNumber <= FileNumberMax;
        }

        /// <summary>
        /// Get terminal number from device number.
        /// </summary>
        public static uint GetTerminalNumber(uint deviceNo)
        {
            if (deviceNo >= 1024 && deviceNo <= 1087)
                return deviceNo - 1024 + 65;   // Terminals 65-128
            if (deviceNo >= 1472 && deviceNo <= 1535)
                return deviceNo - 1472 + 129;  // Terminals 129-192
            if (deviceNo >= 1536 && deviceNo <= 1599)
                return deviceNo - 1536 + 193;  // Terminals 193-256
            return deviceNo;  // Character device, return as-is
        }

        /// <summary>
        /// Get a descriptive name for the device.
        /// </summary>
        public static string GetDeviceName(uint deviceNo)
        {
            if (deviceNo == 0) return "TERMINAL";
            if (deviceNo == 1) return "INPUT";
            if (deviceNo == 2) return "OUTPUT";
            if (deviceNo == 3) return "ERROR-LOG";
            if (deviceNo <= 63) return $"DEVICE-{deviceNo}";
            if (IsMassStorageFile(deviceNo)) return $"FILE-{deviceNo}";
            if (IsTerminal(deviceNo)) return $"TERMINAL-{GetTerminalNumber(deviceNo)}";
            return $"UNKNOWN-{deviceNo}";
        }
    }
}

#endif
