//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old set-up words for the log and for symbols: <c>DebugTrace</c>, <c>SetLogID</c>
    /// and <c>LoadSym</c>.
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

        /// <summary>Sets the text that stands in front of every log line, so the logs of two machines can be told apart.</summary>
        /// <param name="id">The text; it is put in capitals.</param>
        /// <param name="ctx">Context.</param>
        [Command("nd100.log-id", Description = "Set the text that stands in front of every emulator log line as [ID:text], so the logs of two machines can be told apart.", Aliases = new[] { "setlogid" })]
        public void SetLogId(
            [Arg(Name = "id", Description = "The text; it is put in capitals.")] string? id,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                ctx.Output.WriteError("SetLogID <ID> - set log ID to identify this log");
                return;
            }

            string upper = id.Trim().ToUpperInvariant();
            Logger.SetLogID(upper);
            ctx.Output.WriteLine("Set log ID to " + upper);
        }

        /// <summary>Reads a symbol list, one <c>NAME=address</c> a line, into the CPU's symbols.</summary>
        /// <param name="file">The file.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// A line without "=" is passed over. A line whose address cannot be read, or is 0, is
        /// not added, and the number of such lines is told. The address is read in the number
        /// base the machine shows numbers in (octal on the ND-100).
        /// </remarks>
        [Command("nd100.load-symbols", Description = "Read a symbol list, one NAME=address a line, into the CPU's symbols.", Aliases = new[] { "loadsym" }, RequiresMachineThread = true)]
        public void LoadSymbols(
            [Arg(Name = "file", Description = "The symbol list file.", Rest = true)] string? file,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string fileName = Unquote(file);
            if (fileName.Length == 0)
            {
                ctx.Output.WriteError("Usage: LOADSYM <filename>");
                return;
            }

            if (!File.Exists(fileName))
            {
                ctx.Output.WriteError("File " + fileName + " doesnt exist!");
                return;
            }

            CpuBase cpu = machine.cpu;
            if (cpu.SymbolProvider == null)
            {
                cpu.SymbolProvider = new MutableSymbolProvider("LOADSYM");
            }
            else if (cpu.SymbolProvider is not IMutableSymbolProvider)
            {
                ctx.Output.WriteError("LOADSYM: the CPU's symbols come from " + cpu.SymbolProvider.Name + ", which takes no added symbols");
                return;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(fileName);
            }
            catch (IOException ex)
            {
                ctx.Output.WriteError("LOADSYM: cannot read " + fileName + ": " + ex.Message);
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                ctx.Output.WriteError("LOADSYM: cannot read " + fileName + ": " + ex.Message);
                return;
            }

            ctx.Output.WriteLine("Loading symbols from file: '" + fileName + "'");
            int added = 0;
            int notRead = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int equals = line.IndexOf('=', StringComparison.Ordinal);
                if (equals < 0) continue;

                // As the old command: the name is what stands before the first "=", the
                // address what stands between the first and the second.
                string symbol = line.Substring(0, equals).Trim();
                string rest = line.Substring(equals + 1);
                int second = rest.IndexOf('=', StringComparison.Ordinal);
                string addressText = second < 0 ? rest : rest.Substring(0, second);
                if (Numeric.TryParseUInt32(addressText, out uint address) && (int)address > 0)
                {
                    cpu.AddSymbol(address, symbol);
                    added++;
                }
                else
                {
                    notRead++;
                }
            }

            ctx.Output.WriteLine("Added " + added.ToString(CultureInfo.InvariantCulture) + " symbols");
            if (notRead > 0)
            {
                ctx.Output.WriteError("LOADSYM: " + notRead.ToString(CultureInfo.InvariantCulture) + " lines not added: their address could not be read, or is 0");
            }
        }
    }
}
