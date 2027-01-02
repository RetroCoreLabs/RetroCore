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
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Abstractions.Chips;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Metadata-driven chip browser commands. Chips are discovered via the
    /// IMachineAttachmentInfo service and decoded from their [Chip],
    /// [ChipRegisterMap], [ChipIndirectRegisterMap] and [ChipRegisterBits]
    /// attributes plus the [Description] on each register/bit enum value.
    /// </summary>
    /// <remarks>
    /// Active on every attached machine. A chip lights up the full chip.*
    /// surface the moment it is added to the bus and decorated.
    ///
    /// All attribute decoding, offset arithmetic and debug-safe reads live in the
    /// shared <see cref="ChipRegisterInspection"/> helper so the Avalonia chip
    /// inspector shows exactly what these commands print. This module only
    /// resolves names and renders tables.
    ///
    /// Commands (NAME = chip name or list number, REG = register name or offset):
    ///   chip.list                         every chip on the bus + its [Chip] metadata
    ///   chip.info NAME                    full metadata for one chip
    ///   chip.ports NAME                   list the chip's registers. Offset-mapped chips
    ///                                     show a byte-offset table; register-pointer chips
    ///                                     (Z8530 SCC, AY-3-8910, LANCE) show a logical-index
    ///                                     table. chip.ports auto-detects which.
    ///   chip.read NAME REG [--channel N]  read one register. Offset chips read by byte
    ///                                     (--live for the side-effecting read); register-
    ///                                     pointer chips read a logical register on channel N
    ///                                     (0=A, 1=B), always a safe peek. Auto-detected.
    ///   chip.write NAME REG VALUE         write one register/port byte. Offset chips only;
    ///                                     register-pointer chips are rejected (they need the
    ///                                     chip's own pointer protocol).
    ///   chip.decode NAME REG [--channel N] read + decode each bit
    ///   chip.bits NAME REG                list bit definitions without reading (always safe)
    ///   chip.dump NAME                    read every register on the chip (all safe peeks)
    /// </remarks>
    [CommandModule(Name = "chip", Category = CommandCategories.Hardware, Description = "Metadata-driven chip browser — list, inspect, read/write any chip on the attached machine.")]
    public sealed class ChipBrowserCommandModule
    {
        /// <summary>Parameterless ctor — chip access happens per-command via <see cref="IMachineAttachmentInfo"/>.</summary>
        public ChipBrowserCommandModule() { }

        /// <summary>List every chip on the attached machine's bus.</summary>
        /// <param name="showAll">When <c>true</c>, includes framework bus infrastructure (LambdaIOHandler, RAM regions). Off by default.</param>
        /// <param name="ctx">Context.</param>
        [Command("chip.list", Description = "List every chip on the attached machine's bus, numbered for chip.info N / chip.read N.")]
        public void List(
            [Opt(Name = "all", Aliases = new[] { "a" }, Description = "Include framework infrastructure (LambdaIOHandler, RAM regions).")] bool showAll,
            ICommandContext ctx)
        {
            IMachineAttachmentInfo? attach = GetAttachInfo(ctx);
            if (attach == null || attach.MachineType == null)
            {
                ctx.Output.WriteLine("No machine attached. Use 'machine.start <id>' first.");
                return;
            }

            IReadOnlyList<object> chips = showAll ? attach.AllChips : VisibleChips(attach);
            if (chips.Count == 0)
            {
                ctx.Output.WriteLine(showAll ? "No chips on the attached machine."
                    : "No real chips on the attached machine. Pass --all to include framework infrastructure.");
                return;
            }

            // Build every row with the Space cell included; track whether
            // any chip actually has a space name. After the loop we either
            // keep the 8-column layout (MMU machines) or drop the Space
            // column for flat machines. Single pass through `chips`, single
            // GetChipSpaceName call per chip, single AddRow site.
            string[][] rows = new string[chips.Count][];
            bool anySpace = false;
            for (int i = 0; i < chips.Count; i++)
            {
                object chip = chips[i];
                ChipAttribute? attr = ChipRegisterInspection.Metadata(chip);
                string spaceName = attach.GetChipSpaceName(chip) ?? string.Empty;
                if (spaceName.Length > 0) anySpace = true;
                rows[i] = new[]
                {
                    (i + 1).ToString(CultureInfo.InvariantCulture),
                    attr?.Name ?? chip.GetType().Name,
                    attr?.PartNumber ?? string.Empty,
                    attr?.Manufacturer ?? string.Empty,
                    attr != null && attr.YearIsStated ? attr.Year.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    spaceName,
                    DescribeWindow(chip, ctx),
                    ClassifyMapKind(chip),
                };
            }

            TableModel table = anySpace
                ? new TableModel("#", "Name", "Part #", "Manufacturer", "Year", "Space", "Address window", "Map?")
                : new TableModel("#", "Name", "Part #", "Manufacturer", "Year", "Address window", "Map?");
            for (int i = 0; i < rows.Length; i++)
            {
                string[] r = rows[i];
                if (anySpace) table.AddRow(r);
                else table.AddRow(r[0], r[1], r[2], r[3], r[4], r[6], r[7]);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Full <c>[Chip]</c> metadata for a single chip.</summary>
        /// <param name="name">Chip name (<c>[Chip].Name</c>) or class name.</param>
        /// <param name="ctx">Context.</param>
        [Command("chip.info", Description = "Show full [Chip] metadata for a single chip.")]
        public void Info(
            [Arg(Name = "name", Description = "Chip name as it appears in chip.list.")] string name,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            ChipAttribute? attr = ChipRegisterInspection.Metadata(chip);
            if (attr == null) { ctx.Output.WriteError("Chip '" + name + "' has no [Chip] metadata."); return; }

            TableModel table = new TableModel("Field", "Value");
            table.AddRow("Name", attr.Name);
            table.AddRow("PartNumber", attr.PartNumber);
            table.AddRow("Manufacturer", attr.Manufacturer);
            table.AddRow("Year", attr.YearIsStated ? attr.Year.ToString(CultureInfo.InvariantCulture) : "(not stated)");
            table.AddRow("Frequency (nominal)", attr.Frequency > 0 ? attr.Frequency.ToString("N0", CultureInfo.InvariantCulture) + " Hz" : "(not set)");

            // Scheduler-driven runtime frequency (different from the nominal
            // [Chip].Frequency — set by MachineBuilder.WithFrequency or
            // RegisterDeviceByFrequency, recorded in ScheduledChipInfo).
            IMachineAttachmentInfo? attach = GetAttachInfo(ctx);
            double? scheduledHz = attach?.GetScheduledFrequency(chip);
            table.AddRow("Frequency (scheduler)",
                scheduledHz.HasValue
                    ? scheduledHz.Value.ToString("N2", CultureInfo.InvariantCulture) + " Hz  (DeviceScheduler tick rate)"
                    : "(not on scheduler — driven via direct calls)");

            table.AddRow("Description", attr.Description);
            table.AddRow("Channels", attr.Channels.ToString(CultureInfo.InvariantCulture));
            table.AddRow("Has noise gen", attr.HasNoiseGenerator ? "yes" : "no");
            table.AddRow("Has envelope gen", attr.HasEnvelopeGenerator ? "yes" : "no");
            table.AddRow("Address window", DescribeWindow(chip, ctx));
            table.AddRow("CLR type", chip.GetType().FullName ?? chip.GetType().Name);
            ctx.Output.WriteTable(table);
        }

        /// <summary>List the chip's registers (requires <see cref="ChipRegisterMapAttribute"/>).</summary>
        [Command("chip.ports", Description = "List the chip's registers (requires [ChipRegisterMap]). Without an argument, lists every chip that declares a register map.")]
        public void Ports(
            [Arg(Name = "name", Description = "Chip name or # (optional — omit to list every chip that declares a register map).", Required = false)] string? name,
            ICommandContext ctx)
        {
            // No name supplied → list all chips that have a register map.
            // Helps the user discover which chips are inspectable on the
            // attached machine without scanning chip.list one by one.
            if (string.IsNullOrWhiteSpace(name))
            {
                IMachineAttachmentInfo? attach = GetAttachInfo(ctx);
                if (attach == null || attach.MachineType == null)
                {
                    ctx.Output.WriteLine("No machine attached. Use 'machine.start <id>' first.");
                    return;
                }
                IReadOnlyList<object> visible = VisibleChips(attach);
                TableModel summary = new TableModel("#", "Chip", "Register map", "Channels");
                int withMap = 0;
                for (int i = 0; i < visible.Count; i++)
                {
                    object c = visible[i];
                    bool flat = ChipRegisterInspection.GetRegisterMaps(c).Length > 0;
                    ChipIndirectRegisterMapAttribute? im = ChipRegisterInspection.GetIndirectMap(c);
                    if (flat || im != null) withMap++;
                    string kind = flat ? "offset" : im != null ? "indirect (register-pointer)" : "—";
                    string chans = im != null ? im.ChannelCount.ToString(CultureInfo.InvariantCulture) : string.Empty;
                    summary.AddRow((i + 1).ToString(CultureInfo.InvariantCulture), ChipRegisterInspection.DisplayName(c), kind, chans);
                }
                ctx.Output.WriteTable(summary);
                if (withMap == 0)
                {
                    ctx.Output.WriteLine("No chips on this machine declare a register map. Use chip.read with a raw offset to read by byte.");
                }
                else
                {
                    ctx.Output.WriteLine("Use 'chip.ports <#|name>' for a chip's register table, then 'chip.read <#|name> <register> [--channel N]'.");
                }
                return;
            }

            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);

            if (registers.Length == 0)
            {
                ctx.Output.WriteLine(chipLabel + " declares no register map.");
                return;
            }

            ChipIndirectRegisterMapAttribute? imap = ChipRegisterInspection.GetIndirectMap(chip);
            if (imap != null && ChipRegisterInspection.GetRegisterMaps(chip).Length == 0)
            {
                ctx.Output.WriteLine(chipLabel + " — indirect (register-pointer) access, " + imap.ChannelCount.ToString(CultureInfo.InvariantCulture) + " channel(s). Read with 'chip.read " + name + " <register> [--channel N]'.");
            }

            // One table per register bank. Most chips have a single bank and the
            // descriptors carry no bank label; the RBV and friends have several,
            // and a heading is printed when the bank changes.
            string? currentBank = null;
            TableModel? table = null;
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor r = registers[i];
                if (table == null || !string.Equals(currentBank, r.Bank, StringComparison.Ordinal))
                {
                    if (table != null) ctx.Output.WriteTable(table);
                    currentBank = r.Bank;
                    if (r.Bank != null) ctx.Output.WriteLine("[" + r.Bank + "]");
                    table = new TableModel(r.IsIndirect ? "Index" : "Offset", "Name", "Access", "Bits", "Description", "Width");
                }

                string position = r.IsIndirect
                    ? r.Index.ToString(CultureInfo.InvariantCulture)
                    : NumericFormatter.Format(ctx, r.Offset, 0);
                table.AddRow(position, r.Name, r.Access.ToString(), r.BitsEnum?.Name ?? string.Empty, r.Description,
                    r.WidthBytes.ToString(CultureInfo.InvariantCulture));
            }
            if (table != null) ctx.Output.WriteTable(table);
        }

        /// <summary>Read one register / port byte (debug-safe peek by default).</summary>
        [Command("chip.read",
            Description = "Read a chip register by name, at its full width, or one byte by offset (debug-safe peek by default; --live for the side-effecting read). Auto-decodes bits when [ChipRegisterBits] metadata is present.",
            DetailedHelp = "Default behavior calls IIODevice.PeekPort / IMemoryDevice.PeekByte so a status register isn't accidentally cleared. Pass --live to call the regular ReadPort/ReadByte and trigger the real-hardware side effects.\n\nWhen the register has [ChipRegisterBits(BitsEnum=...)] metadata, the byte value is decoded bit-by-bit using the standard [Description] attribute on each enum value.")]
        public void Read(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            [Arg(Name = "register", Description = "Register name (from chip.ports) or raw offset.")] string register,
            [Opt(Name = "channel", Aliases = new[] { "c" }, Description = "Channel index for register-pointer chips (SCC/SIO): 0=A (default), 1=B. Ignored for offset-mapped chips.")] int channel,
            [Opt(Name = "live", Aliases = new[] { "l" }, Description = "Use the side-effecting Read (e.g., clears interrupt-pending bits, advances FIFOs). Default = debug-safe Peek. Ignored for register-pointer chips (always a safe peek).")] bool live,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);

            // By name: the whole register, at its own width, from whichever map it stands in.
            if (ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? named)
                || ChipRegisterInspection.TryResolveWordPort(chip, register, out named))
            {
                ReadNamed(ctx, chip, chipLabel, named!, channel, live);
                return;
            }

            // By number.
            // Register-pointer / address-latch chips (Z8530 SCC, AY-3-8910,
            // LANCE) can't be read by bus offset — route to the side-effect-free
            // indirect register file. chip.read adapts automatically; the user
            // doesn't need to know which kind of chip it is.
            ChipIndirectRegisterMapAttribute? imap = ChipRegisterInspection.GetIndirectMap(chip);
            if (imap != null && chip is IIndirectRegisterFile ifile)
            {
                ReadIndirect(ctx, chipLabel, imap, ifile, register, channel);
                return;
            }

            // A chip with word ports has no bytes to go to: its ports were all tried above.
            if (ChipRegisterInspection.IsWordPort(chip, out _)
                || !ChipRegisterInspection.TryResolveOffset(chip, register, out ulong offset, out ChipRegisterBitsAttribute? bits, out string regLabel))
            {
                ctx.Output.WriteError("Cannot resolve '" + register + "' on " + chipLabel + ".");
                return;
            }

            if (bits != null && bits.Access == RegisterAccess.WriteOnly && !bits.DebugReadGivesWrittenValue)
            {
                ctx.Output.WriteError(regLabel + " is write-only.");
                return;
            }

            byte value = live ? ChipRegisterInspection.ReadByte(chip, offset) : ChipRegisterInspection.PeekByte(chip, offset);
            string accessKind = live ? "[live read]" : "[peek]";
            ctx.Output.WriteLine(chipLabel + "." + regLabel + " = " + NumericFormatter.FormatByte(ctx, value) + "  " + accessKind);

            // Auto-decode bits when metadata is present so the user gets the
            // human-readable meaning without having to run chip.decode
            // separately. Skipped silently when there's no BitsEnum — the
            // raw value is still useful on its own.
            if (bits?.BitsEnum != null)
            {
                EmitBitDecode(ctx, value, bits.BitsEnum);
            }
        }

        /// <summary>Write one register / port byte.</summary>
        [Command("chip.write", Description = "Write a chip register by name, at its full width, or one byte at a raw offset.")]
        public void Write(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            [Arg(Name = "register", Description = "Register name or raw offset.")] string register,
            [Arg(Name = "value", Description = "Value: up to the register's width by name, one byte by offset (any radix prefix supported: 0x, 0o, 0b, plain decimal).")] string value,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);

            // By name: one write of the register's own width.
            if ((ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? named)
                    || ChipRegisterInspection.TryResolveWordPort(chip, register, out named))
                && !named!.IsIndirect)
            {
                WriteNamed(ctx, chip, chipLabel, named, value);
                return;
            }

            // Register-pointer chips can't be poked by offset — writing one of
            // their logical registers requires the chip's own pointer protocol
            // (e.g. write WR0 to select, then the data port). Not exposed here.
            if (ChipRegisterInspection.GetIndirectMap(chip) != null)
            {
                ctx.Output.WriteError(chipLabel + " uses indirect (register-pointer) access; its logical registers are not writable via chip.write. Drive the chip's bus ports directly.");
                return;
            }

            // A chip with word ports has no bytes to go to: its ports were all tried above.
            if (ChipRegisterInspection.IsWordPort(chip, out _)
                || !ChipRegisterInspection.TryResolveOffset(chip, register, out ulong offset, out ChipRegisterBitsAttribute? bits, out string regLabel))
            {
                ctx.Output.WriteError("Cannot resolve '" + register + "' on " + chipLabel + ".");
                return;
            }
            if (bits != null && bits.Access == RegisterAccess.ReadOnly)
            {
                ctx.Output.WriteError(regLabel + " is read-only.");
                return;
            }
            if (!ChipRegisterInspection.TryParseByte(value, out byte v))
            {
                ctx.Output.WriteError("Cannot parse value '" + value + "'.");
                return;
            }
            ChipRegisterInspection.WriteByte(chip, offset, v);
            ctx.Output.WriteLine(chipLabel + "." + regLabel + " <- " + NumericFormatter.FormatByte(ctx, v));
        }

        /// <summary>Read a register AND decode each bit via <see cref="ChipRegisterBitsAttribute"/>.</summary>
        [Command("chip.decode",
            Description = "Read a register (debug-safe peek by default) and decode each bit via [ChipRegisterBits] + [Description]. Equivalent to chip.read when the register has bit metadata.",
            DetailedHelp = "Default behavior calls IIODevice.PeekPort / IMemoryDevice.PeekByte so a status register isn't accidentally cleared. Pass --live for the side-effecting read.")]
        public void Decode(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            [Arg(Name = "register", Description = "Register name (from chip.ports).")] string register,
            [Opt(Name = "channel", Aliases = new[] { "c" }, Description = "Channel index for register-pointer chips (SCC/SIO): 0=A (default), 1=B. Ignored for offset-mapped chips.")] int channel,
            [Opt(Name = "live", Aliases = new[] { "l" }, Description = "Use the side-effecting Read instead of debug-safe Peek. Ignored for register-pointer chips.")] bool live,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);

            if (ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? named)
                || ChipRegisterInspection.TryResolveWordPort(chip, register, out named))
            {
                if (named!.BitsEnum == null)
                {
                    ctx.Output.WriteError(named.Name + " has no [ChipRegisterBits] decode metadata. Try chip.read for the raw value.");
                    return;
                }
                ReadNamed(ctx, chip, chipLabel, named, channel, live);
                return;
            }

            // Adapt to register-pointer chips (same as chip.read).
            ChipIndirectRegisterMapAttribute? imap = ChipRegisterInspection.GetIndirectMap(chip);
            if (imap != null && chip is IIndirectRegisterFile ifile)
            {
                ReadIndirect(ctx, chipLabel, imap, ifile, register, channel);
                return;
            }

            if (!ChipRegisterInspection.TryResolveOffset(chip, register, out ulong offset, out ChipRegisterBitsAttribute? bits, out string regLabel))
            {
                ctx.Output.WriteError("Cannot resolve register '" + register + "' on " + chipLabel + ".");
                return;
            }
            if (bits?.BitsEnum == null)
            {
                ctx.Output.WriteError(regLabel + " has no [ChipRegisterBits] decode metadata. Try chip.read for the raw value.");
                return;
            }
            if (bits.Access == RegisterAccess.WriteOnly && !bits.DebugReadGivesWrittenValue)
            {
                ctx.Output.WriteError(regLabel + " is write-only.");
                return;
            }

            byte value = live ? ChipRegisterInspection.ReadByte(chip, offset) : ChipRegisterInspection.PeekByte(chip, offset);
            string accessKind = live ? "[live read]" : "[peek]";
            ctx.Output.WriteLine(chipLabel + "." + regLabel + " = " + NumericFormatter.FormatByte(ctx, value) + "  " + accessKind);
            EmitBitDecode(ctx, value, bits.BitsEnum);
        }

        /// <summary>List bit definitions for a register WITHOUT reading. Safe for write-only / side-effecting registers.</summary>
        [Command("chip.bits", Description = "List bit definitions for a register without reading the chip (always safe — no side effects regardless of register access type).")]
        public void Bits(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            [Arg(Name = "register", Description = "Register name.")] string register,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);
            if (!ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found))
            {
                ctx.Output.WriteError("Cannot resolve register '" + register + "' on " + chipLabel + ".");
                return;
            }
            if (found!.BitsEnum == null)
            {
                ctx.Output.WriteLine(found.Name + " has no [ChipRegisterBits] decode metadata.");
                return;
            }
            TableModel table = new TableModel("Bit", "Name", "Description");
            // Value 0 — only the layout is wanted, not a reading, so the chip is never touched.
            ChipBitDecode[] decoded = ChipRegisterInspection.DecodeBits(0, found.BitsEnum);
            for (int i = 0; i < decoded.Length; i++)
            {
                table.AddRow(BitLabel(decoded[i]), decoded[i].Name, decoded[i].Description);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Dump every register in the chip's map (skips side-effecting reads).</summary>
        [Command("chip.dump",
            Description = "Read every register in the chip's map using debug-safe peek.",
            DetailedHelp = "Reads through IIODevice.PeekPort / IMemoryDevice.PeekByte by default — safe to call on a running machine; status registers won't be cleared, FIFOs won't advance. A write-only register shows the value last written when the chip keeps it, and '—' when it does not.")]
        public void Dump(
            [Arg(Name = "name", Description = "Chip name or #.")] string name,
            ICommandContext ctx)
        {
            object? chip = ResolveChip(ctx, name);
            if (chip == null) return;
            string chipLabel = ChipRegisterInspection.DisplayName(chip);
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            if (registers.Length == 0)
            {
                ctx.Output.WriteLine(chipLabel + " declares no register map.");
                return;
            }

            ChipIndirectRegisterMapAttribute? imap = ChipRegisterInspection.GetIndirectMap(chip);
            if (ChipRegisterInspection.GetRegisterMaps(chip).Length == 0)
            {
                // Register-pointer chip: dump logical registers per channel (all peeks).
                if (imap != null && chip is IIndirectRegisterFile ifile)
                {
                    DumpIndirect(ctx, chip, registers, ifile);
                    return;
                }
                ctx.Output.WriteLine(chipLabel + " declares no register map.");
                return;
            }

            string? currentBank = null;
            TableModel? table = null;
            for (int i = 0; i < registers.Length; i++)
            {
                ChipRegisterDescriptor r = registers[i];
                if (r.IsIndirect) continue;
                if (table == null || !string.Equals(currentBank, r.Bank, StringComparison.Ordinal))
                {
                    if (table != null) ctx.Output.WriteTable(table);
                    currentBank = r.Bank;
                    if (r.Bank != null) ctx.Output.WriteLine("[" + r.Bank + "]");
                    table = new TableModel("Offset", "Name", "Value", "Notes");
                }

                string note;
                string val;
                if (!r.IsReadable) { val = "—"; note = "write-only"; }
                else
                {
                    // Always peek — even ReadHasSideEffects registers are safe to peek
                    // because the chip overrides Peek to return state without mutating.
                    if (ChipRegisterInspection.TryReadRegister(chip, r, 0, live: false, out ulong v, out string? reason))
                    {
                        val = FormatValue(ctx, r, v);
                        note = r.ReadHasSideEffects ? "side-effecting (peek used)" : string.Empty;
                    }
                    else
                    {
                        val = "not known";
                        note = reason ?? string.Empty;
                    }
                }
                table.AddRow(NumericFormatter.Format(ctx, r.Offset, 0), r.Name, val, note);
            }
            if (table != null) ctx.Output.WriteTable(table);

            // A chip can have both kinds of map: its bus window, and the registers behind it.
            if (imap != null && chip is IIndirectRegisterFile behind)
            {
                ctx.Output.WriteLine("[" + (imap.RegionName ?? imap.RegisterEnum.Name) + "]");
                DumpIndirect(ctx, chip, registers, behind);
            }
        }

        /// <summary>
        /// Reads a register found by name and prints it at its own width, with its bits.
        /// </summary>
        /// <param name="ctx">
        /// Context.
        /// </param>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="chipLabel">
        /// Its name.
        /// </param>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="channel">
        /// Channel for a register-pointer chip.
        /// </param>
        /// <param name="live">
        /// True for the real read, with its side effects.
        /// </param>
        private static void ReadNamed(ICommandContext ctx, object chip, string chipLabel, ChipRegisterDescriptor register, int channel, bool live)
        {
            if (!register.IsReadable)
            {
                ctx.Output.WriteError(register.Name + " is write-only.");
                return;
            }
            if (register.IsIndirect && (channel < 0 || channel >= register.ChannelCount))
            {
                ctx.Output.WriteError("Channel " + channel.ToString(CultureInfo.InvariantCulture) + " out of range — " + chipLabel + " has " + register.ChannelCount.ToString(CultureInfo.InvariantCulture) + " channel(s).");
                return;
            }

            // The channel by the name the chip gives it (channel A, port B), else by its number.
            string place = chipLabel + (register.IsIndirect && register.ChannelCount > 1 ? " " + register.ChannelLabel(channel) : string.Empty)
                + "." + register.Name;
            if (!ChipRegisterInspection.TryReadRegister(chip, register, channel, live, out ulong value, out string? reason))
            {
                ctx.Output.WriteLine(place + " is not known now: " + reason);
                return;
            }

            string accessKind = register.IsIndirect ? "[indirect peek]" : live ? "[live read]" : "[peek]";
            ctx.Output.WriteLine(place + " = " + FormatValue(ctx, register, value) + "  " + accessKind);

            // Auto-decode bits when metadata is present so the user gets the
            // human-readable meaning without having to run chip.decode
            // separately. Skipped silently when there's no BitsEnum — the
            // raw value is still useful on its own.
            if (register.BitsEnum != null) EmitBitDecode(ctx, value, register.BitsEnum);
        }

        /// <summary>
        /// Writes a register found by name, whole.
        /// </summary>
        /// <param name="ctx">
        /// Context.
        /// </param>
        /// <param name="chip">
        /// The chip.
        /// </param>
        /// <param name="chipLabel">
        /// Its name.
        /// </param>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="value">
        /// The value as typed.
        /// </param>
        private static void WriteNamed(ICommandContext ctx, object chip, string chipLabel, ChipRegisterDescriptor register, string value)
        {
            if (!register.IsWritable)
            {
                ctx.Output.WriteError(register.Name + " is read-only.");
                return;
            }
            if (!ChipRegisterInspection.TryParseNumber(value, out ulong v))
            {
                ctx.Output.WriteError("Cannot parse value '" + value + "'.");
                return;
            }
            if (!ChipRegisterInspection.FitsIn(register, v))
            {
                ctx.Output.WriteError("Value '" + value + "' is too large: " + register.Name + " is "
                    + (register.WidthBytes * 8).ToString(CultureInfo.InvariantCulture) + " bits wide.");
                return;
            }
            ChipRegisterInspection.WriteRegister(chip, register, v);
            ctx.Output.WriteLine(chipLabel + "." + register.Name + " <- " + FormatValue(ctx, register, v));
        }

        /// <summary>
        /// Formats a register value with the number of digits of its width.
        /// </summary>
        /// <param name="ctx">
        /// Context, for the number base.
        /// </param>
        /// <param name="register">
        /// The register.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <returns>
        /// The text.
        /// </returns>
        private static string FormatValue(ICommandContext ctx, ChipRegisterDescriptor register, ulong value)
        {
            switch (register.WidthBytes)
            {
                case 1: return NumericFormatter.FormatByte(ctx, (byte)value);
                case 2: return NumericFormatter.FormatWord(ctx, (ushort)value);
                default: return NumericFormatter.FormatDWord(ctx, (uint)value);
            }
        }

        /// <summary>Print one decoded register as a Bit / Name / Value / Description table.</summary>
        /// <param name="ctx">Context.</param>
        /// <param name="value">The register value.</param>
        /// <param name="bitsEnum">The register's bit enum.</param>
        private static void EmitBitDecode(ICommandContext ctx, ulong value, Type bitsEnum)
        {
            TableModel table = new TableModel("Bit", "Name", "Value", "Description");
            ChipBitDecode[] decoded = ChipRegisterInspection.DecodeBits(value, bitsEnum);
            for (int i = 0; i < decoded.Length; i++)
            {
                table.AddRow(BitLabel(decoded[i]), decoded[i].Name, decoded[i].IsSet ? "1" : "0", decoded[i].Description);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>The Bit column: the bit number for a single bit, the hex mask for a multi-bit field.</summary>
        /// <param name="bit">The decoded bit.</param>
        /// <returns>Column text.</returns>
        private static string BitLabel(ChipBitDecode bit)
        {
            return bit.BitIndex >= 0
                ? bit.BitIndex.ToString(CultureInfo.InvariantCulture)
                : ("0x" + bit.Mask.ToString("X", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Read one logical register of a register-pointer chip, side-effect
        /// free, with bit decode. Shared by <c>chip.read</c> and
        /// <c>chip.decode</c> when the chip declares
        /// <see cref="ChipIndirectRegisterMapAttribute"/>.
        /// </summary>
        private static void ReadIndirect(ICommandContext ctx, string chipLabel,
            ChipIndirectRegisterMapAttribute map, IIndirectRegisterFile file, string register, int channel)
        {
            if (channel < 0 || channel >= map.ChannelCount)
            {
                ctx.Output.WriteError("Channel " + channel.ToString(CultureInfo.InvariantCulture) + " out of range — " + chipLabel + " has " + map.ChannelCount.ToString(CultureInfo.InvariantCulture) + " channel(s).");
                return;
            }
            if (!ChipRegisterInspection.TryResolveIndirectRegister(map, register, out int index, out ChipRegisterBitsAttribute? bits, out string regLabel))
            {
                ctx.Output.WriteError("Cannot resolve register '" + register + "' on " + chipLabel + ". Use 'chip.ports " + chipLabel + "' to list them.");
                return;
            }

            string chanLabel = map.ChannelCount > 1 ? " " + map.ChannelLabel(channel) : string.Empty;
            ulong value;
            try
            {
                value = ChipRegisterInspection.PeekIndirect(file, channel, index, map.RegisterWidthBytes);
            }
            catch (NotSupportedException ex)
            {
                ctx.Output.WriteLine(chipLabel + chanLabel + "." + regLabel + " is not known now: " + ex.Message);
                return;
            }
            string text = map.RegisterWidthBytes == 4 ? NumericFormatter.FormatDWord(ctx, (uint)value)
                : map.RegisterWidthBytes == 2 ? NumericFormatter.FormatWord(ctx, (ushort)value)
                : NumericFormatter.FormatByte(ctx, (byte)value);
            ctx.Output.WriteLine(chipLabel + chanLabel + "." + regLabel + " = " + text + "  [indirect peek]");
            if (bits?.BitsEnum != null) EmitBitDecode(ctx, value, bits.BitsEnum);
        }

        /// <summary>Dump every logical register of a register-pointer chip, per channel (all peeks).</summary>
        private static void DumpIndirect(ICommandContext ctx, object chip, ChipRegisterDescriptor[] registers, IIndirectRegisterFile file)
        {
            TableModel table = new TableModel("Ch", "Index", "Name", "Value", "Notes");
            int channels = 1;
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].ChannelCount > channels) channels = registers[i].ChannelCount;
            }
            for (int ch = 0; ch < channels; ch++)
            {
                for (int i = 0; i < registers.Length; i++)
                {
                    ChipRegisterDescriptor r = registers[i];
                    if (!r.IsIndirect) continue;
                    string val;
                    string note;
                    if (!r.IsReadable) { val = "—"; note = "write-only"; }
                    else if (ChipRegisterInspection.TryReadRegister(chip, r, ch, live: false, out ulong value, out string? reason))
                    {
                        val = FormatValue(ctx, r, value);
                        note = r.ReadHasSideEffects ? "side-effecting (peek used)" : string.Empty;
                    }
                    else
                    {
                        val = "not known";
                        note = reason ?? string.Empty;
                    }
                    // The number is what --channel takes; the name the chip gives the channel stands beside it.
                    string channelText = ch.ToString(CultureInfo.InvariantCulture) + (r.ChannelNames != null ? " " + r.ChannelLabel(ch) : string.Empty);
                    table.AddRow(channelText, r.Index.ToString(CultureInfo.InvariantCulture), r.Name, val, note);
                }
            }
            ctx.Output.WriteTable(table);
        }

        // ─── helpers ─────────────────────────────────────────────────────

        /// <summary>
        /// Resolve the Map? column cell for a chip: <c>"yes"</c> when an
        /// offset-mapped <see cref="ChipRegisterMapAttribute"/> is present,
        /// <c>"indirect"</c> when a register-pointer
        /// <see cref="ChipIndirectRegisterMapAttribute"/> is declared,
        /// empty string otherwise. Both attribute kinds are browsable via
        /// <c>chip.ports</c> / <c>chip.read</c>.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        /// <returns>Cell text for the Map? column.</returns>
        private static string ClassifyMapKind(object chip)
        {
            if (ChipRegisterInspection.GetRegisterMaps(chip).Length > 0) return "yes";
            if (ChipRegisterInspection.GetIndirectMap(chip) != null) return "indirect";
            return "";
        }

        private static IMachineAttachmentInfo? GetAttachInfo(ICommandContext ctx)
        {
            return ctx.Services?.GetService(typeof(IMachineAttachmentInfo)) as IMachineAttachmentInfo;
        }

        private static string DescribeWindow(object chip, ICommandContext ctx)
        {
            if (ChipRegisterInspection.TryGetAddressWindow(chip, out uint start, out uint end))
            {
                return NumericFormatter.FormatDWord(ctx, start) + ".." + NumericFormatter.FormatDWord(ctx, end);
            }
            return string.Empty;
        }

        private static object? ResolveChip(ICommandContext ctx, string name)
        {
            IMachineAttachmentInfo? attach = GetAttachInfo(ctx);
            if (attach == null || attach.MachineType == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return null;
            }

            // 1. Numeric ID — `chip.info 1` / `chip.read 2 0` / etc. The ID is
            //    the 1-based position in the filtered list rendered by
            //    `chip.list`. Falls through to name lookup if the index is
            //    out of range so a chip named "0" or "1" (unusual but
            //    possible) is still reachable by name.
            if (int.TryParse(name, System.Globalization.NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx))
            {
                IReadOnlyList<object> visible = VisibleChips(attach);
                if (idx >= 1 && idx <= visible.Count) return visible[idx - 1];
                // Also try the unfiltered list for chips hidden behind --all.
                if (idx >= 1 && idx <= attach.AllChips.Count) return attach.AllChips[idx - 1];
            }

            // 2. By [Chip].Name (case-insensitive).
            object? chip = attach.FindChipByName(name);
            if (chip != null) return chip;

            // 3. Fallback: case-insensitive match against the CLR class name.
            for (int i = 0; i < attach.AllChips.Count; i++)
            {
                object c = attach.AllChips[i];
                if (string.Equals(c.GetType().Name, name, StringComparison.OrdinalIgnoreCase)) return c;
            }
            ctx.Output.WriteError("Chip '" + name + "' not found. Use chip.list to see available chips by # or name.");
            return null;
        }

        /// <summary>
        /// Filter framework bus infrastructure (LambdaIOHandler, RAM /
        /// ROM regions, MemoryMapper internals) out of the chip list so
        /// the default <c>chip.list</c> shows real emulated chips, not
        /// SystemBus routing fixtures. Pass <c>--all</c> to <c>chip.list</c>
        /// to include everything.
        /// </summary>
        internal static IReadOnlyList<object> VisibleChips(IMachineAttachmentInfo attach)
        {
            List<object> result = new List<object>(attach.AllChips.Count);
            for (int i = 0; i < attach.AllChips.Count; i++)
            {
                object c = attach.AllChips[i];
                if (ChipRegisterInspection.IsInfrastructure(c.GetType())) continue;
                result.Add(c);
            }
            return result;
        }
    }
}
