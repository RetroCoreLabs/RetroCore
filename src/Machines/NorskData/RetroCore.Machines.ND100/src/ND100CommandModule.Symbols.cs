//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The symbol words of the old ND-100 debugger besides <c>LoadSym</c>: <c>AddSym</c>,
    /// <c>ClearSym</c> and <c>ListSym</c>. They work on the CPU's symbol table, the one the
    /// disassembler and the debugger read names from.
    /// </content>
    public sealed partial class ND100CommandModule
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
            ND100Machine? machine = Machine(ctx);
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

            if (!Numeric.TryParseUInt32(addressText, out uint addr))
            {
                ctx.Output.WriteError("'" + addressText + "' is not a valid value for <address>");
                return;
            }

            CpuBase cpu = machine.cpu;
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
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ISymbolProvider? provider = machine.cpu.SymbolProvider;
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
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            ISymbolProvider? provider = machine.cpu.SymbolProvider;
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

                if (looksNumeric && Numeric.TryParseUInt32(text, out uint addr))
                {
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
    }
}
