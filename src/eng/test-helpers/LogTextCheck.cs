//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The check that a chip builds no text for a log that is off, for the tests of every chip that is polled.
// A test project takes it in with a Compile line in its project file.

#nullable enable

using System;
using System.Collections.Generic;
using RetroCore.Common;

namespace RetroCore.Testing
{
    /// <summary>Some work on a chip, repeated by <see cref="LogTextCheck"/>.</summary>
    internal delegate void ChipAccess();

    /// <summary>
    /// Checks that a chip builds a text for the log only while that log is on.
    /// </summary>
    /// <remarks>
    /// <see cref="Logger.Log"/> looks at the level inside, so an interpolated text handed to it is
    /// built first, also when nobody reads it. On a register that a program polls that is many
    /// megabytes of short-lived memory a second.
    /// </remarks>
    internal static class LogTextCheck
    {
        /// <summary>How often <see cref="BytesWithLogOff"/> repeats the work.</summary>
        internal const int Rounds = 1000;

        /// <summary>Counts the memory taken by the work while the log is off.</summary>
        /// <param name="access">The work; done once before the counting, so that first-time set-up is not counted.</param>
        /// <returns>Bytes taken by this thread in <see cref="Rounds"/> rounds.</returns>
        internal static long BytesWithLogOff(ChipAccess access)
        {
            Logger.LogDestination before = Logger.GetDestination();
            Logger.SetDestination(Logger.LogDestination.Disabled);
            try
            {
                access();
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < Rounds; i++)
                {
                    access();
                }
                return GC.GetAllocatedBytesForCurrentThread() - start;
            }
            finally
            {
                Logger.SetDestination(before);
            }
        }

        /// <summary>Collects the texts the work writes while the log is on for chips.</summary>
        /// <param name="access">The work, done once.</param>
        /// <returns>The texts in the order they were written.</returns>
        internal static List<string> LinesWithLogOn(ChipAccess access)
        {
            Logger.LogDestination destination = Logger.GetDestination();
            Logger.LogLevel level = Logger.GetLogLevel();
            List<string> lines = new List<string>();
            Logger.LogMessage collect = message => lines.Add(message.LogMessage);
            Logger.OnLogDebugMessage += collect;
            Logger.SetLogLevel(Logger.LogLevel.Device);
            Logger.SetDestination(Logger.LogDestination.Event);
            try
            {
                access();
            }
            finally
            {
                Logger.SetDestination(destination);
                Logger.SetLogLevel(level);
                Logger.OnLogDebugMessage -= collect;
            }
            return lines;
        }
    }
}
