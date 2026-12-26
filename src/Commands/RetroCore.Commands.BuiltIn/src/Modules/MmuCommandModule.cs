//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Generic MMU browser — <c>mmu.status</c>, <c>mmu.map</c>, <c>mmu.translate</c>.
    /// Works for any MMU architecture (GIME banking, MC68030 PMMU, Sun segment/page,
    /// SPARC SRMMU, ND-100 paging): the host discovers whichever component implements
    /// <see cref="IMmuInspectable"/> on the attached machine (or its bus chips) and
    /// renders its state and logical→physical mappings.
    /// </summary>
    /// <remarks>
    /// Discovery order: the attached machine object itself, then its public/non-public
    /// properties and fields, then every chip on the bus. The first
    /// <see cref="IMmuInspectable"/> found wins. Machines with no MMU report a clear
    /// "no MMU" message rather than erroring.
    /// </remarks>
    [CommandModule(Name = "mmu", Description = "Inspect the attached machine's MMU — status, logical→physical mappings, single-address translation.")]
    public sealed class MmuCommandModule
    {
        /// <summary>Parameterless ctor — the MMU is resolved per-command from the context services.</summary>
        public MmuCommandModule() { }

        /// <summary>Show the MMU's enable state and architecture-specific status registers.</summary>
        /// <param name="ctx">Context.</param>
        [Command("mmu.status", Description = "Show the attached machine's MMU status (enable, active task/context, page/RAM size, etc.).")]
        public void Status(ICommandContext ctx)
        {
            IMmuInspectable? mmu = FindMmu(ctx, out string note);
            if (mmu == null) { ctx.Output.WriteLine(note); return; }

            ctx.Output.WriteLine(mmu.MmuName + (mmu.MmuEnabled ? "  —  ENABLED" : "  —  disabled"));
            TableModel table = new TableModel("Field", "Value");
            IReadOnlyList<MmuStatusEntry> lines = mmu.GetMmuStatus();
            for (int i = 0; i < lines.Count; i++)
                table.AddRow(lines[i].Name, lines[i].Value);
            ctx.Output.WriteTable(table);
        }

        /// <summary>Dump the MMU's current logical→physical mappings.</summary>
        /// <param name="ctx">Context.</param>
        [Command("mmu.map", Description = "Dump the MMU's current logical→physical mappings (banks / segments / pages) with per-entry detail.")]
        public void Map(ICommandContext ctx)
        {
            IMmuInspectable? mmu = FindMmu(ctx, out string note);
            if (mmu == null) { ctx.Output.WriteLine(note); return; }

            ctx.Output.WriteLine(mmu.MmuName + (mmu.MmuEnabled ? "  —  ENABLED" : "  —  disabled (default map)"));
            TableModel table = new TableModel("Logical", "Physical", "Kind", "Detail");
            IReadOnlyList<MmuMappingEntry> map = mmu.GetMmuMappings();
            for (int i = 0; i < map.Count; i++)
            {
                MmuMappingEntry e = map[i];
                table.AddRow(
                    Hex(e.LogicalStart) + "-" + Hex(e.LogicalEnd),
                    Hex(e.PhysicalStart),
                    e.Kind,
                    e.Detail);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Translate one logical address through the MMU (debug-safe, no side effects).</summary>
        /// <param name="addr">Logical address — hex (<c>$1234</c> / <c>0x1234</c>) or decimal.</param>
        /// <param name="ctx">Context.</param>
        [Command("mmu.translate", Description = "Translate one logical address to physical through the MMU (no side effects).", Aliases = new[] { "mmu.xlate" })]
        public void Translate(
            [Arg(Name = "addr", Description = "Logical address — $hex, 0xhex, or decimal.")] string addr,
            ICommandContext ctx)
        {
            IMmuInspectable? mmu = FindMmu(ctx, out string note);
            if (mmu == null) { ctx.Output.WriteLine(note); return; }

            if (!TryParseAddress(addr, out ulong logical))
            {
                ctx.Output.WriteError("mmu.translate: could not parse address '" + addr + "'. Use $hex, 0xhex, or decimal.");
                return;
            }

            bool mapped = mmu.TryTranslateForDebug(logical, out MmuTranslationResult r);
            TableModel table = new TableModel("Field", "Value");
            table.AddRow("Logical", Hex(logical));
            table.AddRow("Mapped", mapped ? "yes" : "no");
            table.AddRow("Physical", mapped ? Hex(r.PhysicalAddress) : "—");
            table.AddRow("Kind", r.Kind ?? "(unknown)");
            table.AddRow("Detail", r.Detail ?? string.Empty);
            ctx.Output.WriteTable(table);
        }

        // ── Discovery ────────────────────────────────────────────────────────

        private static IMmuInspectable? FindMmu(ICommandContext ctx, out string note)
        {
            note = "No machine attached. Use 'machine.start <id>' first.";

            object? machine = null;
            if (ctx.Services?.GetService(typeof(RetroCore.Hosting.Abstractions.IMachineSession))
                is RetroCore.Hosting.Abstractions.IMachineSession session && session.IsAttached)
            {
                machine = session.Current;
            }

            if (machine != null)
            {
                // 1. The machine object itself implements the interface.
                if (machine is IMmuInspectable direct) return direct;

                // 2. A property or field of the machine exposes it (e.g. Coco3.Gime).
                IMmuInspectable? viaMember = FindOnMembers(machine);
                if (viaMember != null) return viaMember;
            }

            // 3. Any chip on the bus implements it.
            if (ctx.Services?.GetService(typeof(IMachineAttachmentInfo)) is IMachineAttachmentInfo attach)
            {
                IReadOnlyList<object> chips = attach.AllChips;
                for (int i = 0; i < chips.Count; i++)
                    if (chips[i] is IMmuInspectable chipMmu) return chipMmu;
            }

            if (machine != null)
                note = "The attached machine exposes no MMU (no IMmuInspectable). It is a flat-address machine.";
            return null;
        }

        // Reflect over a machine's properties + fields for the first IMmuInspectable.
        private static IMmuInspectable? FindOnMembers(object machine)
        {
            Type t = machine.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            PropertyInfo[] props = t.GetProperties(flags);
            for (int i = 0; i < props.Length; i++)
            {
                PropertyInfo p = props[i];
                if (p.GetIndexParameters().Length != 0) continue;
                if (!typeof(IMmuInspectable).IsAssignableFrom(p.PropertyType)) continue;
                try
                {
                    if (p.GetValue(machine) is IMmuInspectable m) return m;
                }
                catch { /* getter threw — skip */ }
            }

            FieldInfo[] fields = t.GetFields(flags);
            for (int i = 0; i < fields.Length; i++)
            {
                if (!typeof(IMmuInspectable).IsAssignableFrom(fields[i].FieldType)) continue;
                if (fields[i].GetValue(machine) is IMmuInspectable m) return m;
            }
            return null;
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        private static string Hex(ulong value)
        {
            // 16-bit and under render as 4 digits; larger physical addresses widen.
            string digits = value <= 0xFFFF ? value.ToString("X4", CultureInfo.InvariantCulture)
                          : value <= 0xFFFFFF ? value.ToString("X6", CultureInfo.InvariantCulture)
                          : value.ToString("X8", CultureInfo.InvariantCulture);
            return "$" + digits;
        }

        private static bool TryParseAddress(string text, out ulong value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("$", StringComparison.Ordinal))
                return ulong.TryParse(s.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return ulong.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            return ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }
}
