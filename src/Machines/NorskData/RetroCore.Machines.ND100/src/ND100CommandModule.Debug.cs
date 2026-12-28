//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;
using RetroCore.Debugger.Symbols.Readers.Nm;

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

        /// <summary>
        /// Reads a symbol list into the CPU's symbols: one <c>NAME=address</c> a line, or with
        /// <c>--kernel</c> one <c>address letter name</c> a line, the list a Linux kernel gives
        /// in <c>/proc/kallsyms</c> and the program <c>nm</c> prints.
        /// </summary>
        /// <param name="file">The file.</param>
        /// <param name="kernel">The file is a kernel list (the old <c>LOADKSYM</c>).</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// A line without "=" is passed over. A line whose address cannot be read, or is 0, is
        /// not added, and the number of such lines is told. The address is read in the number
        /// base the machine shows numbers in (octal on the ND-100).
        /// <para>In a kernel list the address is always eight hex digits, whatever the machine
        /// shows numbers in; the old command read it in the machine's number base, which on the
        /// ND-100 is octal and reads such a list wrong. As in the old command only names seen
        /// from the whole program are added (big letters: T and A code, D and B data), not the
        /// ones local to one file (small letters). The number of lines left out is told.</para>
        /// </remarks>
        [Command("symbol.load", Description = "Read a symbol list, one NAME=address a line, into the CPU's symbols. With --kernel: a Linux kernel list or nm output, one 'address letter name' a line.", RequiresMachineThread = true)]
        public void LoadSymbols(
            [Arg(Name = "file", Description = "The symbol list file.", Rest = true)] string? file,
            [Opt(Name = "kernel", Description = "The file is a Linux kernel list (/proc/kallsyms) or the output of nm: hex address, letter, name.")] bool kernel,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            string fileName = Unquote(file);
            if (fileName.Length == 0)
            {
                ctx.Output.WriteError("Usage: symbol.load <filename>");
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
                cpu.SymbolProvider = new MutableSymbolProvider("symbol.load");
            }
            else if (cpu.SymbolProvider is not IMutableSymbolProvider)
            {
                ctx.Output.WriteError("symbol.load: the CPU's symbols come from " + cpu.SymbolProvider.Name + ", which takes no added symbols");
                return;
            }

            string[] lines;
            try
            {
                lines = File.ReadAllLines(fileName);
            }
            catch (IOException ex)
            {
                ctx.Output.WriteError("symbol.load: cannot read " + fileName + ": " + ex.Message);
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                ctx.Output.WriteError("symbol.load: cannot read " + fileName + ": " + ex.Message);
                return;
            }

            if (kernel)
            {
                LoadKernelSymbols(cpu, fileName, lines, ctx);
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
                ctx.Output.WriteError("symbol.load: " + notRead.ToString(CultureInfo.InvariantCulture) + " lines not added: their address could not be read, or is 0");
            }
        }

        /// <summary>The kernel list part of <c>symbol.load</c>, read by the shared reader of <c>nm</c> lists.</summary>
        /// <param name="cpu">The CPU, with symbols that take new ones.</param>
        /// <param name="fileName">The file's name, for the messages.</param>
        /// <param name="lines">The lines of the file.</param>
        /// <param name="ctx">Context.</param>
        private static void LoadKernelSymbols(CpuBase cpu, string fileName, string[] lines, ICommandContext ctx)
        {
            ctx.Output.WriteLine("Loading kernel symbols from file: '" + fileName + "'");

            int listLines = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length > 0 && lines[i][0] != '#') listLines++;
            }

            IReadOnlyList<SymbolEntry> read = NmSymbolReader
                .LoadFromString(string.Join('\n', lines), Path.GetFileNameWithoutExtension(fileName), fileName)
                .EnumerateSymbols();
            int added = 0;
            for (int i = 0; i < read.Count; i++)
            {
                SymbolEntry entry = read[i];
                if (entry.Binding != SymbolBinding.Global) continue;
                cpu.AddSymbol(entry.Address, entry.Name, entry.Kind);
                added++;
            }

            ctx.Output.WriteLine("Added " + added.ToString(CultureInfo.InvariantCulture) + " symbols");
            if (read.Count > added)
            {
                ctx.Output.WriteLine((read.Count - added).ToString(CultureInfo.InvariantCulture) + " names local to one file left out");
            }
            if (listLines > read.Count)
            {
                ctx.Output.WriteError("symbol.load: " + (listLines - read.Count).ToString(CultureInfo.InvariantCulture) + " lines not added: not 'address letter name' with an address of eight hex digits, or a name with no address");
            }
        }
    }
}
