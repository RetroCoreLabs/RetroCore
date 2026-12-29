//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;

namespace RetroCore.CPU.Base.Perf
{
    /// <summary>
    /// The processor time the calling thread has used. Time in which another program had the processor is
    /// not in it, so a speed measured with it does not depend on how busy the computer is.
    /// </summary>
    internal static class ThreadTime
    {
        // CLOCK_THREAD_CPUTIME_ID in Linux's <linux/time.h>. Other systems have other numbers.
        private const int LinuxThreadClock = 3;

        // Windows counts it at its clock interrupt, every 15.6 ms unless a program asked for more. A window
        // of ten of those is right to a tenth.
        private const long WindowsShortestWindow = 160_000_000;

        // The clock interrupt of Windows: 64 a second.
        private const long WindowsStep = 15_625_000;

        /// <summary>
        /// The shortest time worth measuring here, in nanoseconds; 0 when any is.
        /// </summary>
        public static long ShortestWindow => OperatingSystem.IsWindows() ? WindowsShortestWindow : 0;

        /// <summary>
        /// The step the time moves in, in nanoseconds. A thread that has used less than this can read as
        /// having used nothing.
        /// </summary>
        public static long SmallestStep => OperatingSystem.IsWindows() ? WindowsStep : 1;

        /// <summary>
        /// Reads the time.
        /// </summary>
        /// <param name="nanoseconds">Processor time of the thread since it began.</param>
        /// <returns>False where it cannot be read: neither Linux nor Windows, or the call failed.</returns>
        public static bool TryRead(out long nanoseconds)
        {
            nanoseconds = 0;
            if (OperatingSystem.IsWindows())
            {
                if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user)) return false;
                nanoseconds = (kernel + user) * 100;    // units of 100 ns
                return true;
            }

            if (!OperatingSystem.IsLinux() || clock_gettime(LinuxThreadClock, out TimeSpec time) != 0) return false;
            nanoseconds = (time.Seconds * 1_000_000_000L) + time.Nanoseconds;
            return true;
        }

        // struct timespec: two machine words on the 64-bit systems.
        [StructLayout(LayoutKind.Sequential)]
        private struct TimeSpec
        {
            public nint Seconds;
            public nint Nanoseconds;
        }

        [DllImport("libc")]
        private static extern int clock_gettime(int clock, out TimeSpec time);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetThreadTimes(IntPtr thread, out long creation, out long exit, out long kernel, out long user);
    }
}
