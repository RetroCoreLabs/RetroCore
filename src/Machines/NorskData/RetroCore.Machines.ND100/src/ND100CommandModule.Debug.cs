//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old set-up words for the log: <c>DebugTrace</c> and <c>SetLogID</c>. (<c>LoadSym</c>
    /// is <c>symbol.load</c> now, a command for every machine: <c>SymbolCommandModule</c>.)
    /// </content>
    public sealed partial class ND100CommandModule
    {
        // Where the log goes, by the numbers the old program took after DEBUGTRACE. Its list
        // was counted 0, 1, 2, 3, 4, 5; the logger here gives each place a bit of its own
        // (1, 2, 4, 8, 16), so "5" must be turned into NATS and not read as "console and event".
        private static readonly Logger.LogDestination[] OldLogDestinations =
        {
            Logger.LogDestination.Disabled,
            Logger.LogDestination.Console,
            Logger.LogDestination.Trace,
            Logger.LogDestination.Event,
            Logger.LogDestination.File,
            Logger.LogDestination.Nats,
        };

        /// <summary>Sends the emulator log to the trace output, or to the place named, at the level named.</summary>
        /// <param name="level">The log level as a number, 0 (every instruction) to 9 (fatal only); left out, the level stays.</param>
        /// <param name="destination">Where the log goes: 0 nowhere, 1 console, 2 trace, 3 event, 4 file, 5 NATS; left out, trace.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.debug-trace", Description = "Send the emulator log to the trace output, or to the place named by the second number (0 nowhere, 1 console, 2 trace, 3 event, 4 file, 5 NATS). The first number is the log level, 0 (every instruction) to 9 (fatal only).", Aliases = new[] { "debugtrace" })]
        public void DebugTrace(
            [Arg(Name = "level", Description = "The log level, 0 to 9.")] string? level,
            [Arg(Name = "destination", Description = "Where the log goes, 0 to 5.")] string? destination,
            ICommandContext ctx)
        {
            Logger.LogLevel newLevel = Logger.GetLogLevel();
            if (!string.IsNullOrWhiteSpace(level))
            {
                if (!Numeric.TryParseUInt32(level, out uint levelNumber) || levelNumber > (uint)Logger.LogLevel.Fatal)
                {
                    ctx.Output.WriteError("DebugTrace: the log level is a number from 0 to 9, not '" + level + "'");
                    return;
                }

                newLevel = (Logger.LogLevel)levelNumber;
            }

            Logger.LogDestination newDestination = Logger.LogDestination.Trace;
            if (!string.IsNullOrWhiteSpace(destination))
            {
                if (!Numeric.TryParseUInt32(destination, out uint destinationNumber) || destinationNumber >= (uint)OldLogDestinations.Length)
                {
                    ctx.Output.WriteError("DebugTrace: where the log goes is a number from 0 to 5 (0 nowhere, 1 console, 2 trace, 3 event, 4 file, 5 NATS), not '" + destination + "'");
                    return;
                }

                newDestination = OldLogDestinations[destinationNumber];
            }

            Logger.SetLogLevel(newLevel);
            Logger.SetDestination(newDestination);
            ctx.Output.WriteLine("Enabled TRACE logging. Level = " + Logger.GetLogLevel().ToString() + " Destination = " + Logger.GetDestination().ToString());
        }
    }
}
