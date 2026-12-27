//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.CPU.ND100.OldFramework.Chips
{
    /// <summary>
    /// Interface for chips that support debugging and inspection
    /// Provides safe, non-destructive access to chip state for UI debugging
    /// </summary>
    public interface IDebugChip
    {
        /// <summary>
        /// Safe read that doesn't affect chip state or trigger side effects
        /// This method should return the current register value without:
        /// - Clearing interrupt flags
        /// - Advancing counters or timers
        /// - Triggering any chip state changes
        /// - Generating events or signals
        /// </summary>
        /// <param name="address">Register address to read</param>
        /// <returns>Current register value</returns>
        byte ReadDebug(uint address);

        /// <summary>
        /// Safe 16-bit read for debugging (little-endian: low byte, high byte)
        /// </summary>
        /// <param name="address">Starting address to read</param>
        /// <returns>16-bit value from two consecutive addresses</returns>
        ushort ReadDebugW(uint address);

        /// <summary>
        /// Safe 32-bit read for debugging (little-endian)
        /// </summary>
        /// <param name="address">Starting address to read</param>
        /// <returns>32-bit value from four consecutive addresses</returns>
        uint ReadDebugL(uint address);

        /// <summary>
        /// Get chip metadata for automatic UI generation
        /// Includes chip information, register definitions, and bit field descriptions
        /// </summary>
        /// <returns>Complete chip information for UI display</returns>
        ChipInfo? GetChipInfo();

        /// <summary>
        /// Get all register values for debugging (non-destructive snapshot)
        /// Useful for exporting chip state or bulk register inspection
        /// </summary>
        /// <returns>Dictionary of register addresses and their current values</returns>
        Dictionary<uint, byte> GetRegisterSnapshot();

        /// <summary>
        /// Get register information including current values and bit field breakdowns
        /// This is the primary method used by the chip inspector UI
        /// </summary>
        /// <returns>List of register information with current values</returns>
        List<RegisterInfo> GetRegisterInfo();

        /// <summary>
        /// Check if register value has changed since last check
        /// Used for highlighting changed registers in the UI
        /// </summary>
        /// <param name="address">Register address to check</param>
        /// <returns>True if register has changed since last call</returns>
        bool HasRegisterChanged(uint address);

        /// <summary>
        /// Reset change tracking for all registers
        /// Clears the "changed" state for all registers
        /// </summary>
        void ResetChangeTracking();

        /// <summary>
        /// Get a human-readable name for this chip instance
        /// Used for display in chip lists and debugging output
        /// </summary>
        string GetChipDisplayName();
    }

    /// <summary>
    /// Enhanced interface for schedulable chips with debug support
    /// Combines device scheduling with debugging capabilities
    /// </summary>
    public interface ISchedulableDebugChip : ISchedulableDevice, IDebugChip
    {
        /// <summary>
        /// Get execution statistics for performance monitoring
        /// Useful for analyzing chip performance and timing issues
        /// </summary>
        /// <returns>Execution statistics including cycle counts and timing</returns>
        ChipExecutionStats GetExecutionStats();

        /// <summary>
        /// Get the current scheduling frequency for this chip
        /// </summary>
        double GetSchedulingFrequency();

        /// <summary>
        /// Get the number of clock cycles since last reset
        /// </summary>
        long GetClockCycleCount();
    }

    /// <summary>
    /// Execution statistics for performance monitoring and debugging
    /// </summary>
    public class ChipExecutionStats
    {
        /// <summary>Total number of clock cycles executed</summary>
        public long TotalCycles { get; set; }

        /// <summary>Last execution time in ticks</summary>
        public long LastExecutionTime { get; set; }

        /// <summary>Average execution time per cycle in microseconds</summary>
        public double AverageExecutionTime { get; set; }

        /// <summary>Total number of interrupts generated</summary>
        public long InterruptCount { get; set; }

        /// <summary>Current scheduling frequency in Hz</summary>
        public double FrequencyHz { get; set; }

        /// <summary>Time when statistics collection started</summary>
        public long StartTime { get; set; }

        /// <summary>Total time spent executing in ticks</summary>
        public long TotalExecutionTime { get; set; }

        /// <summary>
        /// Get cycles per second based on execution statistics
        /// </summary>
        public double CyclesPerSecond
        {
            get
            {
                var elapsedTime = LastExecutionTime - StartTime;
                if (elapsedTime <= 0) return 0.0;
                return TotalCycles * 10_000_000.0 / elapsedTime; // Convert ticks to seconds
            }
        }

        /// <summary>
        /// Get average execution time per cycle in nanoseconds
        /// </summary>
        public double AverageExecutionTimeNanoseconds
        {
            get
            {
                if (TotalCycles <= 0) return 0.0;
                return TotalExecutionTime * 100.0 / TotalCycles; // Convert ticks to nanoseconds
            }
        }

        /// <summary>
        /// Reset all statistics
        /// </summary>
        public void Reset()
        {
            TotalCycles = 0;
            LastExecutionTime = 0;
            AverageExecutionTime = 0.0;
            InterruptCount = 0;
            StartTime = System.Environment.TickCount64;
            TotalExecutionTime = 0;
        }
    }
}
