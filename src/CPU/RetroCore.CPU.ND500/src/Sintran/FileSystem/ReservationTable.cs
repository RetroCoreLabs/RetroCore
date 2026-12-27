//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System.Collections.Generic;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran.FileSystem
{
    /// <summary>
    /// I/O flags for device reservation.
    /// </summary>
    public enum IoFlag
    {
        Input = 0,
        Output = 1
    }

    /// <summary>
    /// Tracks reservation state for a device.
    /// </summary>
    public class ReservationEntry
    {
        public bool ReservedInput { get; set; }
        public bool ReservedOutput { get; set; }
        public uint OwnerProcess { get; set; }
    }

    /// <summary>
    /// SINTRAN III Device Reservation Table.
    ///
    /// Implements MON 122 (RESRV) and MON 123 (RELES) functionality.
    /// Tracks which devices are reserved for input/output by which process.
    /// </summary>
    public class ReservationTable
    {
        private readonly Dictionary<uint, ReservationEntry> _reservations = new Dictionary<uint, ReservationEntry>();

        /// <summary>
        /// Initialize the reservation table.
        /// </summary>
        public ReservationTable()
        {
        }

        /// <summary>
        /// Reset the table, releasing all reservations.
        /// </summary>
        public void Reset()
        {
            _reservations.Clear();
            Logger.Log("MON: Reservation table reset", Logger.LogLevel.Debug);
        }

        /// <summary>
        /// Reserve a device.
        /// </summary>
        /// <param name="deviceNo">Logical device number</param>
        /// <param name="ioFlag">0=input, 1=output</param>
        /// <param name="wait">If true, wait for device (not implemented, always returns immediately)</param>
        /// <returns>0 on success, negative on error</returns>
        public int Reserve(uint deviceNo, uint ioFlag, bool wait)
        {
            if (deviceNo >= DeviceClassification.MaxDevices)
            {
                Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={ioFlag} -> Error: Device out of range", Logger.LogLevel.Warning);
                return -1;
            }

            if (ioFlag > 1)
            {
                Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={ioFlag} -> Error: Invalid IOFlag", Logger.LogLevel.Warning);
                return -52;  // Invalid parameter
            }

            if (!_reservations.TryGetValue(deviceNo, out ReservationEntry entry))
            {
                entry = new ReservationEntry();
                _reservations[deviceNo] = entry;
            }

            if (ioFlag == (uint)IoFlag.Input)
            {
                if (entry.ReservedInput)
                {
                    Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag=input -> Error: Already reserved", Logger.LogLevel.Warning);
                    return -1;  // Already reserved
                }
                entry.ReservedInput = true;
            }
            else
            {
                if (entry.ReservedOutput)
                {
                    Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag=output -> Error: Already reserved", Logger.LogLevel.Warning);
                    return -1;  // Already reserved
                }
                entry.ReservedOutput = true;
            }

            Logger.Log($"MON 122B [RESRV / ReserveResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Reserved", Logger.LogLevel.Debug);
            return 0;
        }

        /// <summary>
        /// Release a device reservation.
        /// </summary>
        /// <param name="deviceNo">Logical device number</param>
        /// <param name="ioFlag">0=input, 1=output</param>
        /// <returns>0 on success, negative on error</returns>
        public int Release(uint deviceNo, uint ioFlag)
        {
            if (deviceNo >= DeviceClassification.MaxDevices)
            {
                return -1;
            }

            if (ioFlag > 1)
            {
                Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={ioFlag} -> Error: Invalid IOFlag", Logger.LogLevel.Warning);
                return -52;  // Invalid parameter
            }

            if (!_reservations.TryGetValue(deviceNo, out ReservationEntry entry))
            {
                Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Not reserved", Logger.LogLevel.Debug);
                return -1;  // Not reserved
            }

            if (ioFlag == (uint)IoFlag.Input)
            {
                if (!entry.ReservedInput)
                {
                    Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag=input -> Not reserved", Logger.LogLevel.Debug);
                    return -1;
                }
                entry.ReservedInput = false;
            }
            else
            {
                if (!entry.ReservedOutput)
                {
                    Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag=output -> Not reserved", Logger.LogLevel.Debug);
                    return -1;
                }
                entry.ReservedOutput = false;
            }

            // Clean up entry if both input and output are released to prevent memory leak
            if (!entry.ReservedInput && !entry.ReservedOutput)
            {
                _reservations.Remove(deviceNo);
            }

            Logger.Log($"MON 123B [RELES / ReleaseResource]: DeviceNo={deviceNo}, IOFlag={(ioFlag == 0 ? "input" : "output")} -> Released", Logger.LogLevel.Debug);
            return 0;
        }

        /// <summary>
        /// Check if a device is reserved.
        /// </summary>
        public bool IsReserved(uint deviceNo, uint ioFlag)
        {
            if (!_reservations.TryGetValue(deviceNo, out ReservationEntry entry))
            {
                return false;
            }
            return ioFlag == (uint)IoFlag.Input ? entry.ReservedInput : entry.ReservedOutput;
        }
    }
}

#endif
