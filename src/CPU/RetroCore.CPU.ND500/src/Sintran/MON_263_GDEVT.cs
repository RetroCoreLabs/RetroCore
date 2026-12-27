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
        /// GDEVT
        /// Code 263 (octal) = 179 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets the device type (terminal, floppy, mass-storage file, ...) and how the device is
        /// to be handled.
        ///
        /// Input Parameters:
        ///   [I] DeviceNo (INTEGER) - logical device number (1 = own terminal); appendix B
        ///   [I] IOFlag   (INTEGER) - 0 = input part, 1 = output part
        ///
        /// Output Parameters:
        ///   [O] DevType  (INTEGER)  - device type (see the constants below)
        ///   [O] DevAttr  (INTEGER4) - device attribute bits
        ///   K flag set on error, error code in I1
        ///
        /// DevType values (manual):
        ///   0 Unspecified   1 Terminal   2 Terminal access device (TAD)
        ///   3 Communication channel      4 Internal block device
        ///   5 Floppy disk drive          6 Magnetic tape station
        ///   7 Mass-storage file
        ///
        /// DevAttr bits (manual):
        ///   0 InByte/OutByte allowed      1 StartOnInterrupt allowed
        ///   2 DeviceControl allowed       3 Block calls allowed
        ///   4 ClearDevice available       5 Reservation not needed
        ///   6 COSMOS remote open file    10B NOTS terminal    11B MTAD device
        ///
        /// <remarks>
        /// Ported from nd500x ndmonlib mon_263B_GetDeviceType.c. The manual says DevAttr comes back
        /// "in the combined A and D registers", but this ND-500 CALLG passes four parameter
        /// ADDRESSES, so both OUT values are written to the parameter block. Writing them is the
        /// point of the call - a GDEVT that returned success without writing DevType/DevAttr would
        /// be the 412B FSCNT / 144B MAGTP OUT-parameter defect class again.
        /// </remarks>
        internal MonitorCallResult GDEVT(uint argCount, uint[] argAddresses)
        {
            if (argCount < 4 || argAddresses == null || argAddresses.Length < 4)
            {
                Logger.Log($"MON 263B [GDEVT / GetDeviceType]: Missing parameters (need 4, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            uint deviceNo = ReadMemory32(argAddresses[0]);
            uint ioFlag = ReadMemory32(argAddresses[1]);

            uint devType;
            uint devAttr;

            if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                // An open mass-storage file - which is what the ND linker asks about, for the
                // DDBTABLES file it just opened. Byte I/O and block I/O both apply; an
                // already-open file needs no reservation.
                devType = GdevtMassFile;
                devAttr = GdevtAttrInOutByte | GdevtAttrBlockCalls | GdevtAttrNoReserve;
            }
            else if (deviceNo == 1 || DeviceClassification.IsTerminal(deviceNo) || DeviceClassification.IsCharacterDevice(deviceNo))
            {
                // Device 1 is the console; the character-device range covers the terminal. A
                // terminal does byte I/O; it is the program's own terminal, so no reservation.
                devType = GdevtTerminal;
                devAttr = GdevtAttrInOutByte | GdevtAttrNoReserve;
            }
            else
            {
                // Not modelled - report Unspecified with no capabilities rather than guess.
                // UNVERIFIED: whether SINTRAN ever returns 0 for a live device, or errors instead.
                // No program has exercised this branch.
                devType = GdevtUnspecified;
                devAttr = 0;
            }

            // ioFlag (input vs output part) does not change the answer for the device classes
            // modelled here; it is read and logged to keep the contract visible.

            // --- OUTPUT PARAMETERS ---
            WriteMemory32(argAddresses[2], devType);
            // DevAttr is INTEGER4: the C side writes it as a double word (low half then high half),
            // so mirror that layout exactly - high half is always 0 for the bits we set.
            WriteMemory32(argAddresses[3], devAttr);
            WriteMemory32(argAddresses[3] + 4, 0);

            Logger.Log($"MON 263B [GDEVT / GetDeviceType]: device {System.Convert.ToString(deviceNo, 8)}B (io={ioFlag}) -> type={devType} attr=0x{devAttr:X}", Logger.LogLevel.Device);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>GDEVT DevType: device class not modelled.</summary>
        private const uint GdevtUnspecified = 0;
        /// <summary>GDEVT DevType: terminal.</summary>
        private const uint GdevtTerminal = 1;
        /// <summary>GDEVT DevType: mass-storage file.</summary>
        private const uint GdevtMassFile = 7;

        /// <summary>GDEVT DevAttr bit 0: InByte/OutByte allowed.</summary>
        private const uint GdevtAttrInOutByte = 1u << 0;
        /// <summary>GDEVT DevAttr bit 3: block calls allowed.</summary>
        private const uint GdevtAttrBlockCalls = 1u << 3;
        /// <summary>GDEVT DevAttr bit 5: reservation not needed.</summary>
        private const uint GdevtAttrNoReserve = 1u << 5;
    }
}

#endif
