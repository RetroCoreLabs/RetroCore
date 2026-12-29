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
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>symbol.*</c> commands: names for addresses in the CPU's symbol table, the one the
    /// disassembler and the debugger read names from. They work on every machine.
    /// </summary>
    /// <remarks>
    /// They come from the old ND-100 debugger, where they were <c>AddSym</c>, <c>ClearSym</c>,
    /// <c>ListSym</c>, <c>LoadSym</c> and <c>LoadKSym</c>.
    /// </remarks>
    [CommandModule(Name = "symbol", Category = CommandCategories.Debugger, Description = "Symbols - give addresses names, read them from a file, list and forget them.")]
    public sealed class SymbolCommandModule
    {
        /// <summary>
        /// The old <c>ADDSYM</c>: gives an address a name.
        /// </summary>
        /// <param name="address">The address, in the number base the machine shows numbers in.</param>
        /// <param name="symbol">The name.</param>
        /// <param name="kind">What the symbol is: <c>function</c>, <c>variable</c> or <c>label</c>. Without it, a label.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// An address can have several names; a second one is added to the first, as in the old
        /// command, which then answered with all of them.
        /// The old command read the address from the third word of the line and the name from the
        /// fourth, one further on than its own usage line says. This one takes them as the usage
        /// line says: the address first, then the name.
        /// </remarks>
        [Command("symbol.add", Description = "Give an address a name in the CPU's symbols.", RequiresMachineThread = true)]
        public void AddSymbol(
            [Arg(Name = "address", Description = "The address.", Required = false)] string? address,
            [Arg(Name = "symbol", Description = "The name.", Required = false)] string? symbol,
            [Opt(Name = "kind", Description = "What the symbol is: function, variable or label (label when not given).")] string? kind,
            ICommandContext ctx)
        {
            MachineBase? machine = Machine(ctx);
            if (machine == null) return;

            string addressText = (address ?? string.Empty).Trim();
            string name = (symbol ?? string.Empty).Trim();
            if (addressText.Length == 0 || name.Length == 0)
            {
                ctx.Output.WriteError("Usage: symbol.add <address> <symbol>");
                return;
            }

            string kindText = (kind ?? string.Empty).Trim();
            SymbolKind symbolKind;
            if (kindText.Length == 0 || kindText.Equals("label", StringComparison.OrdinalIgnoreCase)) symbolKind = SymbolKind.Label;
            else if (kindText.Equals("function", StringComparison.OrdinalIgnoreCase)) symbolKind = SymbolKind.Function;
            else if (kindText.Equals("variable", StringComparison.OrdinalIgnoreCase)) symbolKind = SymbolKind.GlobalVariable;
            else
            {
                ctx.Output.WriteError("symbol.add: '" + kindText + "' is not a kind of symbol; use function, variable or label");
                return;
            }

            if (!NumberText.TryParseTyped(addressText, out ulong typed) || typed > uint.MaxValue)
            {
                ctx.Output.WriteError("'" + addressText + "' is not a valid value for <address>");
                return;
            }
            uint addr = (uint)typed;

            CpuBase cpu = machine.Cpu;
            if (cpu.SymbolProvider == null)
            {
                cpu.SymbolProvider = new MutableSymbolProvider("symbol.add");
            }
            else if (cpu.SymbolProvider is not IMutableSymbolProvider)
            {
                ctx.Output.WriteError("symbol.add: the CPU's symbols come from " + cpu.SymbolProvider.Name + ", which takes no new symbols");
                return;
            }

            cpu.AddSymbol(addr, name, symbolKind);

            IReadOnlyList<SymbolEntry> there = cpu.SymbolProvider.GetSymbolsAt(addr);
            string symbols = string.Empty;
            for (int i = 0; i < there.Count; i++)
            {
                symbols = i == 0 ? there[i].Name : symbols + ", " + there[i].Name;
            }
            ctx.Output.WriteLine("Symbols at " + Numeric.Num2Str(addr) + " : " + symbols);
        }

        /// <summary>
        /// The old <c>CLEARSYM</c>: forgets all symbols. Says nothing, as the old command.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("symbol.clear", Description = "Forget all symbols of the CPU.", RequiresMachineThread = true)]
        public void ClearSymbols(ICommandContext ctx)
        {
            MachineBase? machine = Machine(ctx);
            if (machine == null) return;

            ISymbolProvider? provider = machine.Cpu.SymbolProvider;
            if (provider == null) return;

            if (provider is IMutableSymbolProvider mutable)
            {
                mutable.Clear();
                return;
            }

            ctx.Output.WriteError("symbol.clear: the CPU's symbols come from " + provider.Name + ", which cannot be emptied");
        }

        /// <summary>
        /// The old <c>LISTSYM</c>: lists the symbols; with an address, the symbol there or the
        /// nearest below and above; with other text, the symbols whose name holds that text.
        /// </summary>
        /// <param name="filter">An address or a part of a name; nothing lists all.</param>
        /// <param name="ctx">Context.</param>
        [Command("symbol.list", Description = "List the CPU's symbols: all, the ones at or near an address, or the ones whose name holds a text.", RequiresMachineThread = true)]
        public void ListSymbols(
            [Arg(Name = "filter", Description = "An address, or a part of a name. Nothing lists all.", Required = false)] string? filter,
            ICommandContext ctx)
        {
            MachineBase? machine = Machine(ctx);
            if (machine == null) return;

            ISymbolProvider? provider = machine.Cpu.SymbolProvider;
            IReadOnlyList<SymbolEntry> all = provider == null ? Array.Empty<SymbolEntry>() : provider.EnumerateSymbols();

            if (all.Count == 0)
            {
                ctx.Output.WriteLine("=== SYMBOL TABLE ===");
                ctx.Output.WriteLine("(no symbols)");
                ctx.Output.WriteLine("");
                return;
            }

            // LISTSYM <addr> | <name-substring>: filter instead of dumping the whole table.
            // An argument is treated as an address when it parses numerically AND looks like
            // one ($xxxx, 0x..., or digits) - symbol names like "5PIT" would otherwise
            // false-positive as hex.
            List<SymbolEntry> lst = new List<SymbolEntry>(all.Count);
            string text = (filter ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                for (int i = 0; i < all.Count; i++) lst.Add(all[i]);
            }
            else
            {
                bool looksNumeric = text.StartsWith('$') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
                if (!looksNumeric)
                {
                    looksNumeric = true;
                    for (int i = 0; i < text.Length; i++)
                    {
                        if (text[i] < '0' || text[i] > '9') { looksNumeric = false; break; }
                    }
                }

                if (looksNumeric && NumberText.TryParseTyped(text, out ulong typed) && typed <= uint.MaxValue)
                {
                    uint addr = (uint)typed;
                    // Exact hits, plus the nearest symbol at-or-below and the nearest above -
                    // the "which routine contains this address" question a debugger user asks.
                    bool hasBelow = false, hasAbove = false;
                    SymbolEntry below = default, above = default;
                    for (int i = 0; i < all.Count; i++)
                    {
                        SymbolEntry s = all[i];
                        if (s.Address == addr)
                        {
                            lst.Add(s);
                        }
                        else if (s.Address < addr)
                        {
                            if (!hasBelow || s.Address > below.Address) { below = s; hasBelow = true; }
                        }
                        else
                        {
                            if (!hasAbove || s.Address < above.Address) { above = s; hasAbove = true; }
                        }
                    }
                    if (lst.Count == 0)
                    {
                        ctx.Output.WriteLine("No symbol exactly at " + Numeric.Num2Str(addr) + "; nearest:");
                        // Every name at the nearest address, not only the first one met.
                        for (int i = 0; hasBelow && i < all.Count; i++)
                        {
                            if (all[i].Address == below.Address) lst.Add(all[i]);
                        }
                        for (int i = 0; hasAbove && i < all.Count; i++)
                        {
                            if (all[i].Address == above.Address) lst.Add(all[i]);
                        }
                    }
                }
                else
                {
                    // Case-insensitive substring match on the name.
                    for (int i = 0; i < all.Count; i++)
                    {
                        SymbolEntry s = all[i];
                        if (!string.IsNullOrEmpty(s.Name) &&
                            s.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
                        {
                            lst.Add(s);
                        }
                    }
                }

                if (lst.Count == 0)
                {
                    ctx.Output.WriteLine("No symbols matching '" + text + "' (of " + all.Count.ToString(CultureInfo.InvariantCulture) + " loaded)");
                    ctx.Output.WriteLine("");
                    return;
                }
            }

            // Display header
            ctx.Output.WriteLine("=== SYMBOL TABLE ===");
            ctx.Output.WriteLine("Total symbols: " + lst.Count.ToString(CultureInfo.InvariantCulture));
            ctx.Output.WriteLine("");

            // Display table headers
            ctx.Output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-4} {1,-20} {2,-12} {3,-10} {4}",
                "Idx", "Name", "Type", "Value", "Desc"));
            ctx.Output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-4} {1,-20} {2,-12} {3,-10} {4}",
                "---", "----", "----", "-----", "----"));

            // Display symbols
            for (int i = 0; i < lst.Count; i++)
            {
                SymbolEntry s = lst[i];
                string name = string.IsNullOrEmpty(s.Name) ? "(unnamed)" : s.Name;
                // What kind the symbol table says the symbol is. The old table knew code from
                // data; here code is a function and data a variable. A name with no kind given
                // is a label.
                string type = s.Kind == SymbolKind.GlobalVariable ? "VARIABLE" : s.Kind.ToString().ToUpperInvariant();
                string value = Numeric.Num2Str(s.Address);
                string desc = "0";  // Future: could show symbol size or other metadata

                ctx.Output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0,-4} {1,-20} {2,-12} {3,-10} {4}",
                    i,
                    name.Length > 20 ? name.Substring(0, 20) : name,
                    type,
                    value,
                    desc));
            }

            ctx.Output.WriteLine("");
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
            MachineBase? machine = Machine(ctx);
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

            CpuBase cpu = machine.Cpu;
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

        private static string Unquote(string? text)
        {
            string s = (text ?? string.Empty).Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
            {
                s = s.Substring(1, s.Length - 2);
            }

            return s;
        }

        private static MachineBase? Machine(ICommandContext ctx)
        {
            MachineBase? machine = ctx.Host as MachineBase;
            if (machine == null) ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
            return machine;
        }
    }
}
