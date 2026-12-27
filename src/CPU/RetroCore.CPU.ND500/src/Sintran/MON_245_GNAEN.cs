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
        /// GNAEN
        /// Code 245 (octal) = 165 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about devices, e.g. disks and floppy disks. The monitor call returns the name entry
        ///
        /// Input Parameters:
        ///   param1 - The name index of the device.
        ///   param2 - The 28 byte name entry. It contains the following:
        ///   param2 - Device name.
        ///   param3 - Storage capacity in pages (PAVA1 and PAVA2)
        ///   param4 - Sector size of the disk.
        ///   param5 - Various flags.
        ///   bit15 - Cartridge disk.
        ///   bit14 - Not used.
        ///   bit13 - Single user device, e.g. floppy disk or magnetic tape.
        ///   bit12 - Not used.
        ///   bit11 - Magnetic tape station.
        ///   bit10 - EEC disks.
        ///   bit9 - Not used.
        ///   bit8 - Floppy disk.
        ///   bit7 - Phoenix disk.
        ///   bit6 - Little Winchester disk.
        ///   bit5 - SCSI streamer.
        ///   bit4 - SCSI disk.
        ///   bit3 - Read-only WORM disk (optical).
        ///   bit20 - Maximum number of subunits on this device (000<sub>2</sub> means 8 subunits, 001
        ///   param20 - Address of data transfer routine in SINTRAN III.
        ///   param21 - Logical device number of the disk's semaphore.
        ///   param23 - Standard Error Code. See appendix A.
        ///
        /// Output Parameters:
        ///   K flag set on error, error code in I1
        internal MonitorCallResult GNAEN(uint argCount, uint[] argAddresses)
        {
            // --- INPUT PARAMETERS ---
            uint nameIndex = (argCount > 0) ? ReadMemory32(argAddresses[0]) : 0; // The name index of the device.
            uint nameEntry = (argCount > 1) ? ReadMemory32(argAddresses[1]) : 0; // The 28 byte name entry. It contains the following:
            uint deviceName = (argCount > 2) ? ReadMemory32(argAddresses[2]) : 0; // Device name.
            uint param3 = (argCount > 3) ? ReadMemory32(argAddresses[3]) : 0; // Storage capacity in pages (PAVA1 and PAVA2)
            uint param4 = (argCount > 4) ? ReadMemory32(argAddresses[4]) : 0; // Sector size of the disk.
            uint param5 = (argCount > 5) ? ReadMemory32(argAddresses[5]) : 0; // Various flags.
            uint bit15 = (argCount > 6) ? ReadMemory32(argAddresses[6]) : 0; // Cartridge disk.
            uint bit14 = (argCount > 7) ? ReadMemory32(argAddresses[7]) : 0; // Not used.
            uint bit13 = (argCount > 8) ? ReadMemory32(argAddresses[8]) : 0; // Single user device, e.g. floppy disk or magnetic tape.
            uint bit12 = (argCount > 9) ? ReadMemory32(argAddresses[9]) : 0; // Not used.
            uint bit11 = (argCount > 10) ? ReadMemory32(argAddresses[10]) : 0; // Magnetic tape station.
            uint bit10 = (argCount > 11) ? ReadMemory32(argAddresses[11]) : 0; // EEC disks.
            uint bit9 = (argCount > 12) ? ReadMemory32(argAddresses[12]) : 0; // Not used.
            uint bit8 = (argCount > 13) ? ReadMemory32(argAddresses[13]) : 0; // Floppy disk.
            uint bit7 = (argCount > 14) ? ReadMemory32(argAddresses[14]) : 0; // Phoenix disk.
            uint bit6 = (argCount > 15) ? ReadMemory32(argAddresses[15]) : 0; // Little Winchester disk.
            uint bit5 = (argCount > 16) ? ReadMemory32(argAddresses[16]) : 0; // SCSI streamer.
            uint bit4 = (argCount > 17) ? ReadMemory32(argAddresses[17]) : 0; // SCSI disk.
            uint bit3 = (argCount > 18) ? ReadMemory32(argAddresses[18]) : 0; // Read-only WORM disk (optical).
            uint bit20 = (argCount > 19) ? ReadMemory32(argAddresses[19]) : 0; // Maximum number of subunits on this device (000<sub>2</sub> means 8 subunits, 001
            uint param20 = (argCount > 20) ? ReadMemory32(argAddresses[20]) : 0; // Address of data transfer routine in SINTRAN III.
            uint param21 = (argCount > 21) ? ReadMemory32(argAddresses[21]) : 0; // Logical device number of the disk's semaphore.
            uint param23 = (argCount > 22) ? ReadMemory32(argAddresses[22]) : 0; // Standard Error Code. See appendix A.

            Logger.Log($"MON 245B [GNAEN / GetNameEntry]: nameIndex={nameIndex} -> Not implemented", Logger.LogLevel.Warning);

            // TODO: Implement GNAEN logic
            // Gets information about devices, e.g. disks and floppy disks. The monitor call returns the name entry

            // Skeleton: Set K=false and throw not implemented
            return UnimplementedMon(165, "GNAEN", argCount, argAddresses);
        }
    }
}

#endif
