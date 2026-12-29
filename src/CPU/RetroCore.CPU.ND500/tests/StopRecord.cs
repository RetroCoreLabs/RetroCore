//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: StopRecord.cs
// PURPOSE: Lets a test put marks in what the CPU remembers about its last stop, so that a stop that writes nothing
//          there can be seen. A program cannot set these two; the CPU base class keeps them for itself.
// ============================================================================

using System.Reflection;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>Marks the CPU's record of its last stop.</summary>
    internal static class StopRecord
    {
        /// <summary>Empties the reason text.</summary>
        /// <param name="cpu">The CPU.</param>
        internal static void ClearReason(CpuBase cpu) => Set(cpu, nameof(CpuBase.LastStopReason), null);

        /// <summary>Puts a mark in the address of the last fault.</summary>
        /// <param name="cpu">The CPU.</param>
        /// <param name="address">The mark.</param>
        internal static void SetFaultingPC(CpuBase cpu, uint address) => Set(cpu, nameof(CpuBase.LastFaultingPC), address);

        private static void Set(CpuBase cpu, string name, object? value)
        {
            PropertyInfo property = typeof(CpuBase).GetProperty(name)
                ?? throw new System.InvalidOperationException("the CPU base class has no " + name);
            property.SetValue(cpu, value);
        }
    }
}
