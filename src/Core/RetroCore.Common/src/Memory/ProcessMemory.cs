//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RetroCore.Common.Memory
{
    /// <summary>
    /// Reads how much memory a process uses.
    /// </summary>
    /// <returns>
    /// The bytes in use, or 0 when the system does not say.
    /// </returns>
    public delegate long MemoryReading();

    /// <summary>
    /// Reads this process's private bytes, the measure the memory limit uses.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Private bytes is the memory the system has promised to this process alone, whether it is
    /// in RAM or in the page file. It is what used up the computer's memory on 2026-12-02, when a
    /// test process grew to 17.8 GB. The working set is the wrong measure: Windows takes pages
    /// out of it when memory gets short, so it can go down while the process keeps growing. The
    /// .NET heap size is the wrong measure too: it leaves out memory that is not the garbage
    /// collector's (pixels, sound buffers, native libraries, memory-mapped copies).
    /// </para>
    /// <para>
    /// On Windows the read is one system call and allocates nothing. Elsewhere it goes through
    /// <see cref="Process"/>. ASSUMPTION, not measured: <c>Process.PrivateMemorySize64</c> is
    /// good enough on Linux; where it gives 0 the limit is not checked.
    /// </para>
    /// </remarks>
    public static class ProcessMemory
    {
        /// <summary>The pseudo handle Windows gives for "this process".</summary>
        private static readonly IntPtr s_thisProcess = new IntPtr(-1);

        /// <summary>
        /// Reads the private bytes of this process.
        /// </summary>
        /// <returns>
        /// The private bytes, or 0 when the system does not say (a browser).
        /// </returns>
        public static long ReadPrivateBytes()
        {
            if (OperatingSystem.IsBrowser())
            {
                return 0;
            }

            if (OperatingSystem.IsWindows())
            {
                uint size = (uint)Marshal.SizeOf<ProcessMemoryCountersEx>();
                return GetProcessMemoryInfo(s_thisProcess, out ProcessMemoryCountersEx counters, size) != 0
                    ? (long)counters.PrivateUsage
                    : 0;
            }

            using Process process = Process.GetCurrentProcess();
            return process.PrivateMemorySize64;
        }

        /// <summary>kernel32: the memory counters of a process.</summary>
        /// <param name="process">The process handle.</param>
        /// <param name="counters">Gets the counters.</param>
        /// <param name="size">The size of the structure in bytes.</param>
        /// <returns>Non-zero on success.</returns>
        [DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
        private static extern int GetProcessMemoryInfo(IntPtr process, out ProcessMemoryCountersEx counters, uint size);

        /// <summary>The Windows structure PROCESS_MEMORY_COUNTERS_EX (psapi.h).</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessMemoryCountersEx
        {
            public uint Cb;
            public uint PageFaultCount;
            public nuint PeakWorkingSetSize;
            public nuint WorkingSetSize;
            public nuint QuotaPeakPagedPoolUsage;
            public nuint QuotaPagedPoolUsage;
            public nuint QuotaPeakNonPagedPoolUsage;
            public nuint QuotaNonPagedPoolUsage;
            public nuint PagefileUsage;
            public nuint PeakPagefileUsage;
            public nuint PrivateUsage;
        }
    }
}
