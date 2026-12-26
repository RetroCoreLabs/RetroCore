//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// A sleep of less than a millisecond for a machine that waits for its next device. On Windows
    /// <see cref="Thread.Sleep(int)"/> takes 1-2 ms at best, and 15.6 ms in a program that has not
    /// asked for a finer timer.
    /// </summary>
    public static class HostSleep
    {
        /// <summary>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION (Windows 10 1803 and later).</summary>
        private const uint HighResolution = 2;

        /// <summary>TIMER_MODIFY_STATE and SYNCHRONIZE.</summary>
        private const uint Access = 0x00100002;

        /// <summary>WAIT_OBJECT_0 + 1: the second handle of a wait for several ended it.</summary>
        private const uint WaitObject1 = 1;

        /// <summary>This thread's timer; 0 = not made yet, -1 = this host has none.</summary>
        [ThreadStatic]
        private static nint s_timer;

        /// <summary>Sleep about this long.</summary>
        /// <param name="microseconds">How long; 0 or less returns at once.</param>
        public static void Microseconds(long microseconds)
        {
            if (microseconds <= 0) return;
            if (OperatingSystem.IsWindows())
            {
                if (s_timer == 0)
                {
                    s_timer = CreateWaitableTimerExW(0, 0, HighResolution, Access);
                    if (s_timer == 0) s_timer = -1;
                }

                long due = -microseconds * 10;
                if (s_timer != -1 && SetWaitableTimer(s_timer, in due, 0, 0, 0, 0))
                {
                    WaitForSingleObject(s_timer, uint.MaxValue);
                    return;
                }
            }

            Thread.Sleep((int)Math.Clamp((microseconds + 999) / 1000, 1, 1000));
        }

        /// <summary>
        /// Sleep about this long, or less when <paramref name="wake"/> is set first: a machine
        /// thread in an idle wait sleeps until its next event and wakes at once for outside work
        /// (the machine's wake bell, <c>DeviceScheduler.Bell</c>).
        /// </summary>
        /// <param name="microseconds">How long at most; 0 or less returns at once.</param>
        /// <param name="wake">The handle that ends the sleep early.</param>
        /// <returns>True when the handle ended the sleep.</returns>
        public static bool Microseconds(long microseconds, WaitHandle wake)
        {
            if (microseconds <= 0) return false;
            if (OperatingSystem.IsWindows())
            {
                if (s_timer == 0)
                {
                    s_timer = CreateWaitableTimerExW(0, 0, HighResolution, Access);
                    if (s_timer == 0) s_timer = -1;
                }

                long due = -microseconds * 10;
                if (s_timer != -1 && SetWaitableTimer(s_timer, in due, 0, 0, 0, 0))
                {
                    bool added = false;
                    Microsoft.Win32.SafeHandles.SafeWaitHandle handle = wake.SafeWaitHandle;
                    try
                    {
                        handle.DangerousAddRef(ref added);
                        Span<nint> handles = stackalloc nint[2];
                        handles[0] = s_timer;
                        handles[1] = handle.DangerousGetHandle();
                        uint result = WaitForMultipleObjects(2, ref handles[0], 0, uint.MaxValue);
                        return result == WaitObject1;
                    }
                    finally
                    {
                        if (added) handle.DangerousRelease();
                    }
                }
            }

            return wake.WaitOne((int)Math.Clamp((microseconds + 999) / 1000, 1, int.MaxValue));
        }

        [DllImport("kernel32.dll")]
        private static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, int resume);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

        [DllImport("kernel32.dll")]
        private static extern uint WaitForMultipleObjects(uint count, ref nint handles, int waitAll, uint milliseconds);
    }
}
