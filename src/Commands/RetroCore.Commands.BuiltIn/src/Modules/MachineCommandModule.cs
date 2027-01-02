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
using System.Reflection;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Abstractions.Printing;
using RetroCore.Abstractions.Storage;
using RetroCore.Common;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Machine lifecycle and catalogue commands — <c>machine.list</c>,
    /// <c>machine.info</c>, <c>machine.start</c>, <c>machine.stop</c>,
    /// <c>machine.switch</c>, <c>machine.current</c>, <c>machine.rescan</c>.
    /// The host supplies the <see cref="IMachineSession"/> and
    /// <see cref="IMachineCatalogue"/> via constructor injection.
    /// </summary>
    [CommandModule(Name = "machine", Category = CommandCategories.Machine, Description = "Machine catalogue + lifecycle — list, info, start, stop, switch, current, rescan.")]
    public sealed class MachineCommandModule
    {
        // The device numbers each sort of IEC device may take, for the machine.iec help texts
        // (IecDeviceFactory holds the real limits; the machine.iec.list table prints them).
        private const string IecAddressHelp =
            "  - Drives (1541, 1571, 1581, their real-ROM forms lle1541, lle1571, lle1581,\n" +
            "    and dir, a host folder) : 8-11.\n" +
            "  - The CMD HD hard drive (cmdhd) : 8-30.\n" +
            "  - Printers (printer-mps803) : 4-7.\n";

        // The word that asks machine.help for every chapter.
        private const string AllChapters = "all";

        // Where the titles stand in machine.help's list: past the longest "machine.help <id> <chapter>" in use.
        private const int HelpCommandColumn = 38;

        private readonly IMachineSession _session;
        private readonly IMachineCatalogue _catalogue;
        private readonly IMachineRunControl? _runControl;
        private readonly IMachineSavedSettings? _savedSettings;

        /// <summary>Construct the module with an active session and catalogue.</summary>
        /// <param name="session">The host's machine session.</param>
        /// <param name="catalogue">The host's machine catalogue.</param>
        public MachineCommandModule(IMachineSession session, IMachineCatalogue catalogue)
            : this(session, catalogue, null)
        {
        }

        /// <summary>
        /// Construct the module with an optional run-control gate. When
        /// supplied, <c>machine.create</c> attaches with auto-tick off and
        /// <c>machine.run</c> / <c>machine.pause</c> toggle the auto-tick.
        /// Runners that don't register an <see cref="IMachineRunControl"/>
        /// in the service container still get <c>machine.start</c> /
        /// <c>machine.stop</c> / <c>machine.switch</c> / <c>machine.mount</c>
        /// with the old semantics.
        /// </summary>
        /// <param name="session">The host's machine session.</param>
        /// <param name="catalogue">The host's machine catalogue.</param>
        /// <param name="runControl">Optional auto-tick gate.</param>
        public MachineCommandModule(IMachineSession session, IMachineCatalogue catalogue, IMachineRunControl? runControl)
            : this(session, catalogue, runControl, null)
        {
        }

        /// <summary>
        /// Construct the module with an optional run-control gate and the host's saved settings.
        /// When the saved settings are supplied, every machine this module attaches
        /// (<c>machine.start</c>, <c>machine.create</c>, <c>machine.switch</c>,
        /// <c>machine.poweroff</c>) gets its board's setup in use - options, cards, printers,
        /// controllers, port connections, cartridge and disks - before its CPU runs, and
        /// <c>--setup</c> picks the setup. The desktop app and <c>retrocore-cli</c> both pass
        /// one, so both start machines the same way.
        /// </summary>
        /// <param name="session">The host's machine session.</param>
        /// <param name="catalogue">The host's machine catalogue.</param>
        /// <param name="runControl">Optional auto-tick gate.</param>
        /// <param name="savedSettings">Optional saved settings and setups.</param>
        public MachineCommandModule(IMachineSession session, IMachineCatalogue catalogue, IMachineRunControl? runControl, IMachineSavedSettings? savedSettings)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _catalogue = catalogue ?? throw new ArgumentNullException(nameof(catalogue));
            _runControl = runControl;
            _savedSettings = savedSettings;
        }

        /// <summary>List every machine the catalogue has discovered.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.list", Description = "List every machine the catalogue has discovered.")]
        public void List(ICommandContext ctx)
        {
            IReadOnlyList<MachineCatalogueEntry> entries = _catalogue.Entries;
            if (entries.Count == 0)
            {
                ctx.Output.WriteLine("No machines in the catalogue. Try 'machine.rescan' after adding DLLs to a --machines-path directory.");
                return;
            }

            TableModel table = new TableModel("Id", "Display name", "Family", "Vendor", "Files", "Tags");
            for (int i = 0; i < entries.Count; i++)
            {
                MachineCatalogueEntry e = entries[i];
                table.AddRow(
                    e.Id,
                    e.DisplayName,
                    e.Family,
                    e.Vendor,
                    e.FilesPresent ? "ok" : "missing",
                    JoinTags(e.Tags));
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Show detailed catalogue info for a single machine.</summary>
        /// <param name="id">Catalogue identifier (as shown in <c>machine.list</c>).</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.info", Description = "Show detailed catalogue info for a single machine by id.")]
        public void Info(
            [Arg(Name = "id", Description = "Catalogue id (see machine.list)")] string id,
            ICommandContext ctx)
        {
            MachineCatalogueEntry? e = _catalogue.FindById(id);
            if (e == null)
            {
                ctx.Output.WriteError("No machine with id '" + id + "'. Run 'machine.list' to see available ids.");
                return;
            }

            TableModel table = new TableModel("Property", "Value");
            table.AddRow("Id", e.Id);
            table.AddRow("Display name", e.DisplayName);
            table.AddRow("Family", e.Family);
            table.AddRow("Vendor", e.Vendor);
            table.AddRow("Description", e.ShortDescription);
            table.AddRow("Tags", JoinTags(e.Tags));
            table.AddRow("Screen", e.ScreenWidth.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                "x" + e.ScreenHeight.ToString(System.Globalization.CultureInfo.InvariantCulture));
            table.AddRow("Assembly", e.AssemblyPath);
            table.AddRow("Type", e.MachineTypeFullName);
            table.AddRow("Icon", e.IconResource ?? "(none)");
            table.AddRow("Default script", e.DefaultStartupScript ?? "(none)");
            table.AddRow("Files present", e.FilesPresent ? "yes" : "no");
            ctx.Output.WriteTable(table);

            // Render [MachineOption] attributes as a second discoverable
            // table so users see what `machine.start --args` knobs exist
            // without reading source. Reflect over the already-loaded
            // assembly — the catalogue scanner loaded it.
            RenderMachineOptions(ctx, e);
        }

        /// <summary>
        /// Print what a machine is: the first chapter of its help.
        /// </summary>
        /// <param name="id">Catalogue id of the machine.</param>
        /// <param name="ctx">Command context.</param>
        [Command("machine.about", Description = "Say what a machine is: the chapter 'about' of its help. 'machine.help' has the other chapters.")]
        public void About(
            [Arg(Name = "id", Description = "Catalogue id (see machine.list)")] string id,
            ICommandContext ctx)
        {
            Help(id, MachineHelpChapters.About.Key, ctx);
        }

        /// <summary>
        /// Print the help of a machine, which need not run.
        /// </summary>
        /// <param name="first">A chapter of the machine that runs, or the catalogue id of any machine; empty for the list of chapters.</param>
        /// <param name="second">The chapter, when the first word is a machine.</param>
        /// <param name="ctx">Command context.</param>
        [Command("machine.help", Description = "Show a machine's help. 'machine.help' lists the chapters of the machine that runs, 'machine.help install' shows one, 'machine.help sun4m-lx install' shows one of a machine that need not run, and 'all' shows every chapter.")]
        public void Help(
            [Arg(Name = "machine-or-chapter", Required = false, Description = "A chapter (about, start, media, install, login, network, problems, reference, all), or a catalogue id")] string? first,
            [Arg(Name = "chapter", Required = false, Description = "The chapter, when the first word is a catalogue id")] string? second,
            ICommandContext ctx)
        {
            bool isChapter = string.IsNullOrWhiteSpace(first) || IsHelpWord(first);
            MachineCatalogueEntry? entry = isChapter ? _session.CurrentEntry : _catalogue.FindById(first!);
            if (entry == null)
            {
                ctx.Output.WriteError(isChapter
                    ? "No machine is running. Name one: 'machine.help c64'. 'machine.list' shows them."
                    : "'" + first + "' is not a chapter and not a machine. 'machine.list' shows the machines.");
                return;
            }

            Type? machineType = MachineTypes.Find(entry);
            if (machineType == null)
            {
                ctx.Output.WriteError("Could not load the machine type for '" + entry.Id + "'.");
                return;
            }

            MachineHelp help = new MachineHelp(machineType, _session.Current as MachineBase);
            string? word = isChapter ? first : second;
            if (string.IsNullOrWhiteSpace(word))
            {
                WriteHelpChapters(ctx, help, isChapter ? string.Empty : entry.Id + " ");
                return;
            }

            MachineHelpChapter? chapter = MachineHelpChapters.Find(word);
            string text = IsHelpWord(word) ? help.ToPlainText(chapter) : string.Empty;
            if (text.Length == 0)
            {
                ctx.Output.WriteError(help.Name + " has no chapter '" + word + "'.");
                WriteHelpChapters(ctx, help, isChapter ? string.Empty : entry.Id + " ");
                return;
            }

            string[] lines = text.TrimEnd().Split(Environment.NewLine);
            for (int i = 0; i < lines.Length; i++) ctx.Output.WriteLine(lines[i]);
        }

        // Whether a word asks for a chapter rather than for a machine.
        private static bool IsHelpWord(string word)
        {
            return string.Equals(word, AllChapters, StringComparison.OrdinalIgnoreCase) || MachineHelpChapters.Find(word) != null;
        }

        private static void WriteHelpChapters(ICommandContext ctx, MachineHelp help, string machine)
        {
            ctx.Output.WriteLine("Help for " + help.Name + ":");
            for (int i = 0; i < help.Chapters.Count; i++)
            {
                MachineHelpChapter chapter = help.Chapters[i];
                ctx.Output.WriteLine("  " + ("machine.help " + machine + chapter.Key).PadRight(HelpCommandColumn) + chapter.Title);
            }
        }

        /// <summary>Reflect [MachineOption] attributes on the machine class and render them as a discoverability table.</summary>
        private static void RenderMachineOptions(ICommandContext ctx, MachineCatalogueEntry e)
        {
            System.Type? machineType = MachineTypes.Find(e);
            if (machineType == null) return;

            // Through the shared parser, the list the Configure window shows: a setting a model
            // declares again (the 486 CS4031 board's mouse, default COM1 where every other PC/AT
            // has none) is one row with the model's own default. Reading the attributes here with
            // inherit: true printed both declarations, with two different defaults (2026-11-09).
            System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Machines.MachineOptionAttribute> attrs =
                RetroCore.Abstractions.Machines.MachineOptionParser.GetOptionAttributes(machineType);
            if (attrs.Count == 0) return;

            ctx.Output.WriteLine("");
            // Every machine's ConfigureFromArgs reads --name=value; a bare name=value is not read.
            ctx.Output.WriteLine("Runtime options (pass via 'machine.start " + e.Id + " --args \"--name=value --name=value\"'):");

            TableModel opts = new TableModel("Name", "Default", "Values", "Description");
            for (int i = 0; i < attrs.Count; i++)
            {
                RetroCore.Abstractions.Machines.MachineOptionAttribute opt = attrs[i];
                string values = opt.Values;
                // A choice of ROM version: the versions the machine knows by checksum, plus any
                // file named by the rule (characters.NAME.bin), found in the ROM folder at start.
                if (!string.IsNullOrEmpty(opt.RomVariants))
                {
                    values = RetroCore.Abstractions.Machines.RomVariantCatalogue.DescribeValues(machineType, opt.RomVariants);
                }
                if (string.IsNullOrEmpty(values) && opt.Repeatable) values = "(repeatable K=V)";
                if (string.IsNullOrEmpty(values)) values = "(free-form)";
                opts.AddRow(opt.Name, opt.Default, values, opt.Description);
            }
            ctx.Output.WriteTable(opts);
        }

        /// <summary>Show the currently attached machine, if any.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.current", Description = "Show the currently attached machine.")]
        public void Current(ICommandContext ctx)
        {
            if (!_session.IsAttached)
            {
                ctx.Output.WriteLine("No machine attached.");
                return;
            }

            MachineCatalogueEntry? e = _session.CurrentEntry;
            if (e == null)
            {
                string runtimeType = _session.Current!.GetType().FullName ?? "(unknown)";
                ctx.Output.WriteLine("Attached (no catalogue entry): " + runtimeType);
                return;
            }

            TableModel table = new TableModel("Property", "Value");
            table.AddRow("Id", e.Id);
            table.AddRow("Display name", e.DisplayName);
            table.AddRow("Assembly", e.AssemblyPath);
            table.AddRow("Type", e.MachineTypeFullName);
            ctx.Output.WriteTable(table);
        }

        /// <summary>Re-walk the catalogue discovery paths and refresh the entry set.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.rescan", Description = "Re-walk discovery paths and refresh the catalogue.")]
        public void Rescan(ICommandContext ctx)
        {
            int before = _catalogue.Entries.Count;
            _catalogue.Rescan();
            int after = _catalogue.Entries.Count;

            ctx.Output.WriteLine(
                "Catalogue rescan complete: " +
                before.ToString(System.Globalization.CultureInfo.InvariantCulture) + " → " +
                after.ToString(System.Globalization.CultureInfo.InvariantCulture) + " entries.");
        }

        /// <summary>Attach a machine by catalogue id, or via a direct DLL path using <c>--dll</c>. Starts the auto-tick immediately (create + run). Use <c>machine.create</c> + <c>machine.run</c> when you need to mount media before the CPU begins executing.</summary>
        /// <param name="id">Catalogue id. May be empty when <c>--dll</c> is used instead.</param>
        /// <param name="dll">Absolute or relative path to a machine DLL. When set, bypasses the catalogue.</param>
        /// <param name="args">Opaque argument string forwarded to <c>IConfigurableMachine.ConfigureFromArgs</c> after attach. Whitespace-split.</param>
        /// <param name="setup">The board's setup to start with; empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.start", Description = "Attach a machine by catalogue id (or --dll <path>), put its saved settings and disks in place, then run it. --setup=\"NAME\" starts it with that setup of the board (see machine.setup.list).")]
        public void Start(
            [Arg(Name = "id", Description = "Catalogue id (see machine.list). Omit when using --dll.", Required = false)] string id,
            [Opt(Name = "dll", Description = "Absolute or relative path to a machine DLL (bypasses the catalogue).")] string dll,
            [Opt(Name = "args", Description = "Arguments forwarded to IConfigurableMachine.ConfigureFromArgs. Whitespace-split.")] string args,
            [Opt(Name = "setup", Description = "The board's setup to start with, by name (machine.setup.list shows them). Omit for the setup in use.")] string setup,
            ICommandContext ctx)
        {
            // If a machine is already attached, machine.start acts as
            // "run / resume" — it flips the auto-tick on and ignores
            // any id / dll args. This is the path a user hits after
            // machine.create + machine.mount — they call machine.start
            // to boot the already-configured machine.
            if (_session.IsAttached)
            {
                if (!string.IsNullOrWhiteSpace(setup))
                {
                    ctx.Output.WriteError("A machine is already selected. To change its setup: machine.setup.load \"" + setup.Trim()
                        + "\" --restart. To start another board with a setup: machine.stop, then machine.start <board> --setup=\"NAME\".");
                    return;
                }

                if (!string.IsNullOrWhiteSpace(args))
                {
                    ctx.Output.WriteError("A machine is already selected, so --args is not used. To start with these switches: machine.stop, then machine.start again.");
                }

                // Gate the resume path too — a machine whose required ROM is still
                // missing must not be flipped into Running.
                if (ReportCriticalRoms(ctx))
                {
                    ctx.Output.WriteError("Cannot run — supply the required ROM(s) above (drop into the ROMs folder or use 'machine.rom <slot> <path>'), then retry.");
                    return;
                }
                _runControl?.SetAutoRun(true);
                ctx.Output.WriteLine("Running: " + (_session.CurrentEntry?.DisplayName ?? "machine")
                    + " (" + (_session.CurrentEntry?.Id ?? "?") + ").");
                return;
            }

            bool hasId = !string.IsNullOrWhiteSpace(id);
            bool hasDll = !string.IsNullOrWhiteSpace(dll);
            if (hasId == hasDll)
            {
                ctx.Output.WriteError(hasId
                    ? "Specify either <id> or --dll, not both."
                    : "machine.start requires <id> or --dll <path>.");
                return;
            }

            MachineCatalogueEntry? entry = hasId
                ? _catalogue.FindById(id)
                : BuildEntryFromDll(dll);

            if (entry == null)
            {
                ctx.Output.WriteError(hasId
                    ? "No machine with id '" + id + "' in the catalogue."
                    : "Could not locate a [Machine]-decorated class in DLL '" + dll + "'.");
                return;
            }

            if (!UseSetup(entry, setup, ctx)) return;

            // The CPU must not run before the saved settings and disks are in place, as a real
            // disk is in the drive before the power switch is pressed; it is switched on below.
            _runControl?.SetAutoRun(false);
            try
            {
                _session.Attach(entry);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Attach failed: " + ex.Message);
                return;
            }

            ApplySavedSettings(ctx);
            if (!string.IsNullOrWhiteSpace(args) && _session.Current != null)
            {
                ApplyMachineArgs(_session.Current, SplitArgs(args), ctx);
            }

            // ROM start-gate: a machine with a missing REQUIRED ROM must not boot
            // (it would run on a zeroed ROM). Leave it attached so the user can
            // supply the file via 'machine.rom <slot> <path>' then 'machine.start'.
            if (ReportCriticalRoms(ctx))
            {
                ctx.Output.WriteError("Cannot start '" + entry.Id + "' — supply the required ROM(s) above (drop into the machine's ROMs folder or use 'machine.rom <slot> <path>'), then 'machine.start'.");
                return;
            }

            // Make sure auto-tick is on — machine.start is explicit
            // "create + run". This flips AutoRun back to true even if
            // someone had paused earlier.
            _runControl?.SetAutoRun(true);
            ctx.Output.WriteLine("Attached: " + entry.DisplayName + " (" + entry.Id + ").");
        }

        /// <summary>
        /// Attach + reset but leave the CPU paused, so the user can mount
        /// disks / cartridges / tapes before the machine starts executing.
        /// Follow up with <c>machine.mount</c>, then <c>machine.run</c> (or
        /// <c>machine.start</c>, which acts as run when already attached).
        /// </summary>
        /// <param name="id">Catalogue id.</param>
        /// <param name="dll">Path to a machine DLL (bypasses the catalogue).</param>
        /// <param name="args">Arguments forwarded to <c>IConfigurableMachine.ConfigureFromArgs</c>.</param>
        /// <param name="setup">The board's setup to build it with; empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.create", Description = "Attach a machine with its saved settings and disks but leave it paused so you can mount more media before it boots. Follow up with machine.run. --setup=\"NAME\" builds it with that setup of the board.")]
        public void Create(
            [Arg(Name = "id", Description = "Catalogue id (see machine.list). Omit when using --dll.", Required = false)] string id,
            [Opt(Name = "dll", Description = "Absolute or relative path to a machine DLL (bypasses the catalogue).")] string dll,
            [Opt(Name = "args", Description = "Arguments forwarded to IConfigurableMachine.ConfigureFromArgs. Whitespace-split.")] string args,
            [Opt(Name = "setup", Description = "The board's setup to build it with, by name (machine.setup.list shows them). Omit for the setup in use.")] string setup,
            ICommandContext ctx)
        {
            if (_session.IsAttached)
            {
                ctx.Output.WriteError("A machine is already attached. Use 'machine.stop' first or 'machine.switch' to swap.");
                return;
            }

            bool hasId = !string.IsNullOrWhiteSpace(id);
            bool hasDll = !string.IsNullOrWhiteSpace(dll);
            if (hasId == hasDll)
            {
                ctx.Output.WriteError(hasId
                    ? "Specify either <id> or --dll, not both."
                    : "machine.create requires <id> or --dll <path>.");
                return;
            }

            // Disable auto-tick FIRST so the machine doesn't race a single
            // frame of execution between Attach() and the user's mount.
            _runControl?.SetAutoRun(false);

            MachineCatalogueEntry? entry = hasId
                ? _catalogue.FindById(id)
                : BuildEntryFromDll(dll);

            if (entry == null)
            {
                ctx.Output.WriteError(hasId
                    ? "No machine with id '" + id + "' in the catalogue."
                    : "Could not locate a [Machine]-decorated class in DLL '" + dll + "'.");
                return;
            }

            if (!UseSetup(entry, setup, ctx)) return;

            try
            {
                _session.Attach(entry);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Attach failed: " + ex.Message);
                return;
            }

            ApplySavedSettings(ctx);
            if (!string.IsNullOrWhiteSpace(args) && _session.Current != null)
            {
                ApplyMachineArgs(_session.Current, SplitArgs(args), ctx);
            }

            if (_runControl == null)
            {
                ctx.Output.WriteLine("Attached (paused): " + entry!.DisplayName + " (" + entry.Id
                    + "). Note: this host doesn't expose a run-control gate, so the CPU may still auto-tick.");
            }
            else
            {
                ctx.Output.WriteLine("Attached (paused): " + entry!.DisplayName + " (" + entry.Id
                    + "). Mount media, then run 'machine.run' (or 'machine.start').");
            }

            // machine.create deliberately leaves the machine paused for setup, so
            // a missing ROM is not fatal here — but surface it now (with the slot
            // detail) so the user fixes it before 'machine.run'.
            if (ReportCriticalRoms(ctx))
            {
                ctx.Output.WriteLine("The required ROM(s) above are missing — supply them with 'machine.rom <slot> <path>' (or drop into the ROMs folder) before 'machine.run'. See 'machine.rom' for the full slot list.");
            }
        }

        /// <summary>Start / resume the attached machine's auto-tick. No-op when already running. Error when no machine is attached.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.run", Description = "Start / resume the attached machine's CPU. No-op when already running.")]
        public void Run(ICommandContext ctx)
        {
            if (!_session.IsAttached)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' or 'machine.create <id>' first.");
                return;
            }
            // ROM start-gate — same as machine.start: don't boot a machine whose
            // required ROM is still missing.
            if (ReportCriticalRoms(ctx))
            {
                ctx.Output.WriteError("Cannot run — supply the required ROM(s) above (use 'machine.rom <slot> <path>' or the ROMs folder), then retry.");
                return;
            }
            _runControl?.RunOn();
            ctx.Output.WriteLine("Running: " + (_session.CurrentEntry?.DisplayName ?? "machine") + ".");
        }

        /// <summary>
        /// Powers the attached machine off and keeps it selected: the machine is built again,
        /// switched off (its CPU has not run), with the same catalogue entry. <c>machine.poweron</c>
        /// (or <c>machine.run</c>) starts it.
        /// </summary>
        /// <remarks>
        /// A powered-off machine is not "no machine" (Ronny, 2026-11-18): <c>machine.stop</c>
        /// detaches and forgets the machine; this keeps it, so its disks and settings can be
        /// changed while it is off and it starts with them. Used by every host (retrocore-cli and
        /// the desktop app).
        /// </remarks>
        /// <param name="ctx">Context.</param>
        [Command("machine.poweroff", Description = "Power the machine off but keep it selected (rebuilt, not running). machine.poweron starts it again.")]
        public void PowerOff(ICommandContext ctx)
        {
            MachineCatalogueEntry? entry = _session.CurrentEntry;
            if (!_session.IsAttached || entry == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }

            // Stop the run first, so the rebuilt machine does not run an instruction.
            _runControl?.SetAutoRun(false);
            _savedSettings?.SaveBatteryMemory();
            try
            {
                _session.Switch(entry);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Power off failed: " + ex.Message);
                return;
            }

            // Switched off with its disks in, as a real machine is: the saved settings and the
            // disks of the setup in use go in now, so Power On starts with them.
            ApplySavedSettings(ctx);
            ctx.Output.WriteLine("Powered off: " + entry.DisplayName + " (" + entry.Id + "). 'machine.poweron' starts it.");
        }

        /// <summary>
        /// Powers on the attached machine: its CPU runs. The same as <c>machine.run</c>, named for
        /// the pair with <c>machine.poweroff</c>; the ROM check applies.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.poweron", Description = "Power on the selected machine (after machine.poweroff or machine.create).")]
        public void PowerOn(ICommandContext ctx)
        {
            if (!_session.IsAttached)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' or 'machine.create <id>' first.");
                return;
            }
            if (ReportCriticalRoms(ctx))
            {
                ctx.Output.WriteError("Cannot power on — supply the required ROM(s) above (use 'machine.rom <slot> <path>' or the ROMs folder), then retry.");
                return;
            }
            _runControl?.SetAutoRun(true);
            ctx.Output.WriteLine("Powered on: " + (_session.CurrentEntry?.DisplayName ?? "machine") + ".");
        }

        /// <summary>Pause the attached machine's auto-tick without detaching it. The CPU state is preserved; call <c>machine.run</c> to resume.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.pause", Description = "Pause the attached machine (freeze CPU) without detaching. machine.run resumes.")]
        public void Pause(ICommandContext ctx)
        {
            if (!_session.IsAttached)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            _runControl?.SetAutoRun(false);
            ctx.Output.WriteLine("Paused: " + (_session.CurrentEntry?.DisplayName ?? "machine") + ".");
        }

        /// <summary>
        /// Shows or sets how fast the host runs the machine: a percentage of its rated clock, or as
        /// fast as the host can go.
        /// </summary>
        /// <param name="mode"><c>full</c>, <c>normal</c>, a percentage such as <c>150</c> or <c>50%</c>, or empty to show the current speed.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.speed", Description = "Show or set the run speed: 'machine.speed 150' runs at 150 % of the machine's clock, 'machine.speed normal' at 100 %, 'machine.speed full' as fast as the host can.")]
        public void Speed(
            [Arg(Name = "mode", Description = "full | normal | a percentage (10-1000, e.g. 50 or 200%). Omit to show the current speed.", Required = false)] string mode,
            ICommandContext ctx)
        {
            // The speed setting lives on the host's run-control object (see IMachineSpeedControl):
            // a host whose loop cannot change speed simply does not offer it.
            IMachineSpeedControl? speed = _runControl as IMachineSpeedControl;
            if (speed == null)
            {
                ctx.Output.WriteError("This host has no speed setting.");
                return;
            }

            if (string.IsNullOrEmpty(mode))
            {
                ctx.Output.WriteLine(DescribeSpeed(speed) + DescribeOwnSpeed());
                return;
            }

            string word = mode.Trim();
            if (string.Equals(word, "full", StringComparison.OrdinalIgnoreCase))
            {
                speed.SetFullSpeed(true);
                ctx.Output.WriteLine(DescribeSpeed(speed) + DescribeOwnSpeed() + " Sound is not kept in time at this speed.");
                return;
            }

            if (string.Equals(word, "normal", StringComparison.OrdinalIgnoreCase))
            {
                speed.SetFullSpeed(false);
                speed.SetSpeedPercent(100);
                ctx.Output.WriteLine(DescribeSpeed(speed) + DescribeOwnSpeed());
                return;
            }

            if (word.EndsWith('%'))
            {
                word = word.Substring(0, word.Length - 1).TrimEnd();
            }

            if (!int.TryParse(word, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int percent) || percent <= 0)
            {
                ctx.Output.WriteError("Unknown speed '" + mode + "'. Use 'full', 'normal' or a percentage such as 50 or 200.");
                return;
            }

            // A percentage always means paced: it switches full speed off.
            speed.SetFullSpeed(false);
            speed.SetSpeedPercent(percent);
            if (speed.SpeedPercent != percent)
            {
                ctx.Output.WriteLine(percent + " % is outside what this host allows; using " + speed.SpeedPercent + " %.");
            }
            ctx.Output.WriteLine(DescribeSpeed(speed) + DescribeOwnSpeed());
        }

        /// <summary>Call <c>Reset()</c> on the attached machine without detaching — CPU registers and RAM are re-initialised, but storage slot mounts survive. Useful after <c>machine.mount</c> to make the ROM re-probe hardware.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.reset", Description = "Reset the attached machine in-place (CPU + RAM re-init). Mounts survive; re-attach is NOT needed.")]
        public void Reset(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            MethodInfo? resetMethod = _session.Current.GetType().GetMethod("Reset", Type.EmptyTypes);
            if (resetMethod == null)
            {
                ctx.Output.WriteError("Attached machine doesn't expose a public Reset() method.");
                return;
            }
            try
            {
                resetMethod.Invoke(_session.Current, null);
                ctx.Output.WriteLine("Reset: " + (_session.CurrentEntry?.DisplayName ?? "machine") + ".");
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Reset threw: " + (ex.InnerException ?? ex).Message);
            }
        }

        /// <summary>
        /// Deletes the attached machine's saved battery-backed memory files (set-up chip, NVRAM,
        /// flash), so its next power-on starts from the factory contents.
        /// </summary>
        /// <remarks>
        /// The memory the running machine holds now is not touched; power the machine off and on
        /// (or start the program again) to start from the factory contents. A setting changed and
        /// saved before that is written to a new file as usual.
        /// </remarks>
        /// <param name="ctx">
        /// Context.
        /// </param>
        [Command("machine.nvram.clear", Description = "Delete the attached machine's saved NVRAM / set-up memory files; the next power-on starts from factory contents.")]
        public void NvramClear(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine keeps no battery-backed memory.");
                return;
            }
            int deleted = machine.DeleteNonVolatileMemory();
            ctx.Output.WriteLine("Deleted " + deleted + " saved memory file(s). Power the machine off and on to start from factory contents.");
        }

        private bool AttachByIdOrDll(string id, string dll, string args, ICommandContext ctx, out MachineCatalogueEntry? entry)
        {
            bool hasId = !string.IsNullOrWhiteSpace(id);
            bool hasDll = !string.IsNullOrWhiteSpace(dll);
            if (hasId == hasDll)
            {
                ctx.Output.WriteError(hasId
                    ? "Specify either <id> or --dll, not both."
                    : "Requires <id> or --dll <path>.");
                entry = null;
                return false;
            }

            entry = hasId ? _catalogue.FindById(id) : BuildEntryFromDll(dll);
            if (entry == null)
            {
                ctx.Output.WriteError(hasId
                    ? "No machine with id '" + id + "' in the catalogue."
                    : "Could not locate a [Machine]-decorated class in DLL '" + dll + "'.");
                return false;
            }

            try
            {
                _session.Attach(entry);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Attach failed: " + ex.Message);
                return false;
            }

            if (!string.IsNullOrWhiteSpace(args) && _session.Current != null)
            {
                ApplyMachineArgs(_session.Current, SplitArgs(args), ctx);
            }
            return true;
        }

        /// <summary>Detach the currently attached machine.</summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.stop", Description = "Detach the currently attached machine.")]
        public void Stop(ICommandContext ctx)
        {
            if (!_session.IsAttached)
            {
                ctx.Output.WriteLine("No machine attached.");
                return;
            }

            MachineCatalogueEntry? entry = _session.CurrentEntry;
            try
            {
                _session.Detach();
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Detach failed: " + ex.Message);
                return;
            }

            string label = entry != null ? entry.DisplayName + " (" + entry.Id + ")" : "(unnamed)";
            ctx.Output.WriteLine("Detached: " + label + ".");
        }

        /// <summary>Atomically detach the current machine and attach a different one.</summary>
        /// <param name="id">Catalogue id of the machine to switch to.</param>
        /// <param name="args">Arguments forwarded to <c>IConfigurableMachine.ConfigureFromArgs</c> after the swap.</param>
        /// <param name="setup">The board's setup to build it with; empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.switch", Description = "Detach the current machine and attach a different one with its saved settings and disks; it runs only if the old one was running. --setup=\"NAME\" picks the setup of the new board.")]
        public void Switch(
            [Arg(Name = "id", Description = "Catalogue id of the machine to switch to.")] string id,
            [Opt(Name = "args", Description = "Arguments forwarded to IConfigurableMachine.ConfigureFromArgs.")] string args,
            [Opt(Name = "setup", Description = "The new board's setup, by name (machine.setup.list shows them). Omit for the setup in use.")] string setup,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                ctx.Output.WriteError("machine.switch requires an id.");
                return;
            }

            MachineCatalogueEntry? entry = _catalogue.FindById(id);
            if (entry == null)
            {
                ctx.Output.WriteError("No machine with id '" + id + "' in the catalogue.");
                return;
            }

            if (!UseSetup(entry, setup, ctx)) return;

            // Hold the CPU until the new machine's disks are in; it runs again only if the old one ran.
            bool wasRunning = _runControl != null && _runControl.IsAutoRunning;
            _runControl?.SetAutoRun(false);
            _savedSettings?.SaveBatteryMemory();
            try
            {
                _session.Switch(entry);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Switch failed: " + ex.Message);
                return;
            }

            ApplySavedSettings(ctx);
            if (wasRunning) _runControl!.SetAutoRun(true);
            if (!string.IsNullOrWhiteSpace(args) && _session.Current != null)
            {
                ApplyMachineArgs(_session.Current, SplitArgs(args), ctx);
            }

            ctx.Output.WriteLine("Switched to: " + entry.DisplayName + " (" + entry.Id + ").");
        }

        /// <summary>List every storage slot the attached machine exposes, with current mount status.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.slots", Category = CommandCategories.Media, Description = "List storage slots (floppy / hdd / cart / tape / etc.) on the attached machine, with mount status.")]
        public void Slots(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IStorageMountable mountable)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine doesn't expose storage slots.");
                return;
            }

            IReadOnlyList<StorageSlotDescriptor> slots = mountable.GetStorageSlots();
            if (slots.Count == 0)
            {
                ctx.Output.WriteLine("Machine exposes no storage slots.");
                return;
            }

            TableModel table = new TableModel("Slot", "Controller", "Unit", "Category", "State", "File", "Size", "Extensions", "Drive");
            for (int i = 0; i < slots.Count; i++)
            {
                StorageSlotDescriptor slot = slots[i];
                string exts = FormatExtensions(slot.FileExtensions);
                string ctrl = FormatController(slot.Controller);
                for (int u = 0; u < slot.MaxUnits; u++)
                {
                    MountedMediaInfo? info = mountable.GetMountInfo(slot.SlotId, u);
                    string state;
                    string file;
                    string size;
                    if (info.HasValue)
                    {
                        state = info.Value.IsReadOnly ? "mounted (ro)" : "mounted (rw)";
                        file = info.Value.Name ?? "";
                        size = info.Value.SizeBytes > 0
                            ? info.Value.SizeBytes.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " B"
                            : "";
                    }
                    else
                    {
                        state = "empty";
                        file = "";
                        size = "";
                    }
                    table.AddRow(
                        slot.SlotId,
                        u == 0 ? ctrl : "",   // print controller once per slot, on the first unit row
                        u.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        // A unit of a slot with device types shows the type it holds, and the drive
                        // model when the type has models ("disk/Sun3Disk").
                        info.HasValue && info.Value.DeviceType != null
                            ? info.Value.DeviceType + (info.Value.DriveModel != null ? "/" + info.Value.DriveModel : string.Empty)
                            : slot.MediaCategory.ToString(),
                        state,
                        file,
                        size,
                        exts,
                        // The drive's own name when the machine gives it one ("BD0", "Device 8").
                        slot.UnitLabels == null ? "" : slot.LabelForUnit(u));
                }
            }
            ctx.Output.WriteTable(table);

            // Slots whose units take any device (a SCSI target): list the types machine.mount --type accepts.
            for (int i = 0; i < slots.Count; i++)
            {
                StorageSlotDescriptor slot = slots[i];
                if (!slot.HasDeviceTypes) continue;
                System.Text.StringBuilder line = new System.Text.StringBuilder();
                line.Append("Slot '").Append(slot.SlotId).Append("' device types (machine.mount --type):");
                for (int t = 0; t < slot.DeviceTypes!.Length; t++)
                {
                    line.Append(t == 0 ? " " : ", ").Append(slot.DeviceTypes[t].Id)
                        .Append(" (").Append(slot.DeviceTypes[t].DisplayName).Append(')');
                }
                ctx.Output.WriteLine(line.ToString());

                // A type that comes in several drive models: list the ids machine.mount --model accepts.
                for (int t = 0; t < slot.DeviceTypes.Length; t++)
                {
                    StorageDeviceType deviceType = slot.DeviceTypes[t];
                    if (!deviceType.HasModels) continue;
                    System.Text.StringBuilder models = new System.Text.StringBuilder();
                    models.Append("  ").Append(deviceType.Id).Append(" drive models (machine.mount --model, default ")
                        .Append(deviceType.DefaultModelId).Append("):");
                    for (int m = 0; m < deviceType.Models!.Length; m++)
                    {
                        models.Append(m == 0 ? " " : ", ").Append(deviceType.Models[m].Id);
                    }
                    ctx.Output.WriteLine(models.ToString());
                }
            }
        }

        // ── machine.iec — populate the Commodore serial bus (kind per address) ──

        /// <summary>List the IEC device catalogue and the current bus occupants.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.list", Category = CommandCategories.Media,
            Description = "List the IEC device catalogue and the current bus occupants (device -> kind). Disk images are still mounted with machine.mount.",
            DetailedHelp =
                "Shows two tables for the attached Commodore machine:\n" +
                "  1. Bus occupants — which device kind currently sits at each address.\n" +
                "  2. Available kinds — every kind you can attach, with its valid address\n" +
                "     window and accepted disk-image extensions.\n" +
                "\n" +
                "Valid addresses (the 'Addresses' column):\n" + IecAddressHelp +
                "Not every machine offers every kind; the second table lists those this one does.")]
        public void IecList(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecBusMachine iec)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no IEC bus.");
                return;
            }

            IReadOnlyList<IecDeviceSlotInfo> occupants = iec.IecDevices;
            TableModel occ = new TableModel("Device", "Kind", "Name");
            for (int i = 0; i < occupants.Count; i++)
            {
                occ.AddRow(
                    occupants[i].DeviceNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    occupants[i].KindId,
                    occupants[i].DisplayName);
            }
            ctx.Output.WriteLine("IEC bus occupants:");
            ctx.Output.WriteTable(occ);

            IReadOnlyList<IecDeviceKindInfo> kinds = iec.AvailableIecKinds;
            TableModel cat = new TableModel("Kind", "Name", "Addresses", "Extensions");
            for (int i = 0; i < kinds.Count; i++)
            {
                IecDeviceKindInfo k = kinds[i];
                string addresses = k.MinAddress == k.MaxAddress
                    ? k.MinAddress.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : k.MinAddress.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + k.MaxAddress.ToString(System.Globalization.CultureInfo.InvariantCulture);
                cat.AddRow(k.KindId, k.DisplayName, addresses, FormatExtensions(k.FileExtensions));
            }
            ctx.Output.WriteLine("Available kinds:");
            ctx.Output.WriteTable(cat);
        }

        /// <summary>Attach an IEC device kind at a bus address.</summary>
        /// <param name="device">The IEC device number (drives 8-11, the CMD HD 8-30, printers 4-7).</param>
        /// <param name="kind">The device kind id (see <c>machine.iec.list</c>).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.attach", Category = CommandCategories.Media,
            Description = "Attach an IEC device kind at a bus address (e.g. machine.iec.attach 8 lle1571). Mount a disk afterwards with machine.mount.",
            DetailedHelp =
                "Places a device kind on the Commodore serial bus at <device>. Attaching a\n" +
                "kind does NOT insert media — after attaching a drive, load a disk with\n" +
                "  machine.mount drive <path> --unit <n>   (unit 0 = device 8, 1 = 9, ...).\n" +
                "The hard disk of a CMD HD is a .dhd file and goes in the same way, on 8-11 only;\n" +
                "machine.newdisk makes a new one, and machine.iec.press presses the drive's buttons.\n" +
                "\n" +
                "Valid <device> numbers depend on <kind>:\n" + IecAddressHelp +
                "Run machine.iec.list to see the kinds this machine supports and their ranges.\n" +
                "\n" +
                "Example — a 1581 at device 9 with a disk:\n" +
                "  machine.iec.attach 9 1581\n" +
                "  machine.mount drive \"D:\\games.d81\" --unit 1")]
        public void IecAttach(
            [Arg(Name = "device", Description = "IEC device number (drives 8-11, the CMD HD 8-30, printers 4-7).")] string device,
            [Arg(Name = "kind", Description = "Device kind id — see machine.iec.list.")] string kind,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecBusMachine iec)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no IEC bus.");
                return;
            }
            if (!int.TryParse(device, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int dev))
            {
                ctx.Output.WriteError("Device must be a number (e.g. 8).");
                return;
            }

            // Resolve the requested kind against this machine's catalogue so we can give
            // a precise error: an unknown kind vs an in-catalogue kind used at a wrong
            // address. AttachIecDevice returns only a bool, so it cannot explain the
            // refusal itself — we pre-flight the same checks here.
            IReadOnlyList<IecDeviceKindInfo> kinds = iec.AvailableIecKinds;
            IecDeviceKindInfo? selected = null;
            for (int i = 0; i < kinds.Count; i++)
            {
                if (string.Equals(kinds[i].KindId, kind, System.StringComparison.OrdinalIgnoreCase))
                {
                    selected = kinds[i];
                    break;
                }
            }
            if (selected == null)
            {
                ctx.Output.WriteError("Unknown IEC kind '" + kind + "'. Run machine.iec.list to see the kinds this machine supports.");
                return;
            }
            if (!selected.AllowsAddress(dev))
            {
                string range = selected.MinAddress == selected.MaxAddress
                    ? "address " + selected.MinAddress.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "addresses " + selected.MinAddress.ToString(System.Globalization.CultureInfo.InvariantCulture) + "-" + selected.MaxAddress.ToString(System.Globalization.CultureInfo.InvariantCulture);
                ctx.Output.WriteError("Device " + dev + " is not valid for '" + selected.KindId + "' (" + selected.DisplayName + ") — valid " + range + ".");
                return;
            }

            bool attached;
            try
            {
                attached = iec.AttachIecDevice(dev, kind);
            }
            catch (System.IO.FileNotFoundException ex)
            {
                // The kind needs a ROM that is not installed (the genuine-ROM 1571). Nothing on
                // the bus was changed; the message names the folder and the file names.
                ctx.Output.WriteError("Could not attach '" + kind + "' at device " + dev + ". " + ex.Message);
                return;
            }
            if (attached)
            {
                ctx.Output.WriteLine("Attached '" + kind + "' at device " + dev + ".");
            }
            else
            {
                // Address was valid and the kind is in the catalogue, so this is a
                // bus-level refusal (e.g. the C64's non-burst bus rejecting lle1571).
                ctx.Output.WriteError("Could not attach '" + kind + "' at device " + dev + " — this kind is not supported on this machine's IEC bus.");
            }
        }

        /// <summary>Detach the IEC device at a bus address; the number is empty afterwards.</summary>
        /// <param name="device">The IEC device number to detach.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.detach", Category = CommandCategories.Media,
            Description = "Detach the IEC device at a bus address; the number is empty afterwards.",
            DetailedHelp =
                "Takes away whatever kind sits at <device>. Nothing takes its place: a program\n" +
                "that calls the number gets no answer (DEVICE NOT PRESENT) until\n" +
                "machine.iec.attach puts a device there again. A disk in a detached drive is\n" +
                "taken out.\n" +
                "Use machine.iec.list first to see what is on the bus.")]
        public void IecDetach(
            [Arg(Name = "device", Description = "IEC device number to detach.")] string device,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecBusMachine iec)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no IEC bus.");
                return;
            }
            if (!int.TryParse(device, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int dev))
            {
                ctx.Output.WriteError("Device must be a number (e.g. 8).");
                return;
            }
            if (iec.DetachIecDevice(dev))
            {
                ctx.Output.WriteLine("Detached device " + dev + ". The number is now empty.");
            }
            else
            {
                ctx.Output.WriteError("Nothing to detach at device " + dev + ".");
            }
        }

        /// <summary>Show what the devices on the IEC bus are and do now.</summary>
        /// <param name="device">The device, or empty for all.</param>
        /// <param name="json">True to answer in JSON.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.state", Category = CommandCategories.Media,
            Description = "Show each device on the IEC bus as it is now: its disk, and for a drive with its real ROM the track and side of the head, the motor and the lights. machine.iec.state 8 shows one.",
            DetailedHelp =
                "Read at the moment the command runs. The built-in drives (1541, 1571, 1581, dir)\n" +
                "answer with whole files and have no head, motor or light to show; the forms with\n" +
                "their real ROM (lle1541, lle1571, lle1581) and the CMD HD have. Of the CMD HD every\n" +
                "lamp on its front is shown; machine.iec.press presses its buttons.\n" +
                "The track is the one the head stands on, counted from 1. bus.lines iec shows which\n" +
                "device pulls which line, and bus.transfers iec what went over the bus.",
            RequiresMachineThread = true)]
        public void IecState(
            [Arg(Name = "device", Required = false, Description = "IEC device number; empty for all.")] string? device,
            [Opt(Name = "json", Description = "Answer in JSON.")] bool json,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecBusMachine iec)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no IEC bus.");
                return;
            }
            int only = -1;
            if (!string.IsNullOrWhiteSpace(device)
                && !int.TryParse(device, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out only))
            {
                ctx.Output.WriteError("Device must be a number (e.g. 8).");
                return;
            }

            IReadOnlyList<IecDeviceSlotInfo> devices = iec.IecDevices;
            System.Text.StringBuilder answer = new System.Text.StringBuilder();
            int found = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                IecDeviceSlotInfo slot = devices[i];
                if (only >= 0 && slot.DeviceNumber != only)
                {
                    continue;
                }
                IecDeviceMedia media = IecDeviceMedia.Of(iec, iec as IStorageMountable, slot);
                IecDriveState? state = iec is MachineBase machine ? IecDeviceCard.DriveState(machine, slot.DeviceNumber) : null;
                IIecFrontPanel? panel = PanelOf(iec, slot.DeviceNumber);
                if (json)
                {
                    answer.Append(found > 0 ? "," : string.Empty);
                    AppendStateJson(answer, slot, media, state, panel);
                }
                else
                {
                    // A front panel has every lamp the state has, by the name that stands on the drive.
                    answer.Append(found > 0 ? "\n" : string.Empty).Append(slot.DeviceNumber).Append("  ").Append(slot.DisplayName)
                        .Append(": ").Append(media.Text).Append("; ")
                        .Append(panel != null ? LitLamps(panel) : state?.ToString() ?? "no head, motor or light to show");
                }
                found++;
            }
            if (found == 0)
            {
                ctx.Output.WriteError(only >= 0 ? "Nothing is attached at device " + only + "." : "No device is on the IEC bus.");
                return;
            }
            ctx.Output.WriteLine(json ? "{\"devices\":[" + answer + "]}" : answer.ToString());
        }

        // What a device does not have is null, so a reader need not know every kind.
        private static void AppendStateJson(System.Text.StringBuilder answer, IecDeviceSlotInfo slot, IecDeviceMedia media, IecDriveState? state, IIecFrontPanel? panel)
        {
            answer.Append("{\"device\":").Append(slot.DeviceNumber)
                .Append(",\"kind\":").Append(JsonText(slot.KindId))
                .Append(",\"name\":").Append(JsonText(slot.DisplayName))
                .Append(",\"disk\":").Append(media.IsMounted ? JsonText(media.Text) : "null")
                .Append(",\"track\":").Append(state?.Track?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null")
                .Append(",\"side\":").Append(state?.Side?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null")
                .Append(",\"motor\":").Append(JsonFlag(state?.MotorOn))
                .Append(",\"light\":").Append(JsonFlag(state?.LightOn))
                .Append(",\"errorLight\":").Append(JsonFlag(state?.ErrorLightOn));
            if (panel == null)
            {
                answer.Append(",\"lamps\":null}");
                return;
            }
            answer.Append(",\"lamps\":{");
            int shown = 0;
            for (int i = 0; i < panel.FrontPanel.Count; i++)
            {
                if (panel.FrontPanel[i] is OperatorLamp lamp)
                {
                    answer.Append(shown++ > 0 ? "," : string.Empty).Append(JsonText(lamp.Label)).Append(':').Append(JsonFlag(lamp.IsLit));
                }
            }
            answer.Append("}}");
        }

        /// <summary>Press a button on the front of a drive, or list its buttons and lamps.</summary>
        /// <param name="device">The IEC device number.</param>
        /// <param name="button">The button's id; empty to list them.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.press", Category = CommandCategories.Media,
            Description = "Press a button on the front of a drive that has some (the CMD HD: reset, swap8, swap9, writeprotect, install, configure). With no button: list them and the lamps.",
            DetailedHelp =
                "The device number is the one the drive is attached on, as machine.iec.list shows it,\n" +
                "also while the drive answers another number on the bus: a CMD HD answers as 30 until\n" +
                "its system is on its disk, then as the number kept there (12 from CREATE SYS), and as\n" +
                "8 or 9 after swap8 or swap9.\n" +
                "The drive lets go of the button by itself, a quarter of a second of its own time later.\n" +
                "  machine.iec.press 9            list the buttons and the lamps\n" +
                "  machine.iec.press 9 install    RESET with SWAP 8 and SWAP 9 held",
            RequiresMachineThread = true)]
        public void IecPress(
            [Arg(Name = "device", Description = "IEC device number.")] string device,
            [Arg(Name = "button", DefaultValue = "", Description = "Button to press, upper or lower case (empty: list the buttons).")] string button,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecBusMachine iec)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no IEC bus.");
                return;
            }
            if (!int.TryParse(device, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number))
            {
                ctx.Output.WriteError("Device must be a number (e.g. 9).");
                return;
            }
            IIecFrontPanel? panel = PanelOf(iec, number);
            if (panel == null)
            {
                ctx.Output.WriteError("Device " + number + " has no buttons. The CMD HD hard drive (cmdhd) has.");
                return;
            }
            OperatorKey? key = OperatorPanels.FindKey(panel.FrontPanel, button.Trim());
            if (key != null)
            {
                ctx.Output.WriteLine("Device " + number + ": " + key.Press(null));
                return;
            }
            if (!string.IsNullOrWhiteSpace(button))
            {
                ctx.Output.WriteError("Device " + number + " has no button '" + button.Trim() + "'. machine.iec.press " + number + " lists its buttons.");
                return;
            }
            for (int i = 0; i < panel.FrontPanel.Count; i++)
            {
                if (panel.FrontPanel[i] is OperatorKey one) ctx.Output.WriteLine("  " + one.Name.PadRight(13) + one.Label + ": " + one.Help);
            }
            ctx.Output.WriteLine("Now: " + LitLamps(panel) + ".");
        }

        private static IIecFrontPanel? PanelOf(IIecBusMachine iec, int device)
        {
            return iec is MachineBase machine ? IecDeviceCard.FrontPanel(machine, device) : null;
        }

        // The lamps that are lit, by their names on the drive.
        private static string LitLamps(IIecFrontPanel panel)
        {
            string lit = string.Empty;
            for (int i = 0; i < panel.FrontPanel.Count; i++)
            {
                if (panel.FrontPanel[i] is OperatorLamp lamp && lamp.IsLit) lit += (lit.Length > 0 ? ", " : string.Empty) + lamp.Label;
            }
            return lit.Length > 0 ? "lamps lit: " + lit : "no lamp lit";
        }

        private static string JsonFlag(bool? value) => value.HasValue ? (value.Value ? "true" : "false") : "null";

        private static string JsonText(string text) => "\"" + System.Text.Json.JsonEncodedText.Encode(text) + "\"";

        /// <summary>Show or set how the machine moves bytes over its IEC bus (fast trap vs bit-level).</summary>
        /// <param name="mode">Empty to show the current mode, or <c>fast</c> / <c>bitlevel</c> to set it.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.iec.mode", Category = CommandCategories.Media,
            Description = "Show or set the IEC transport: 'fast' (KERNAL LOAD trap) or 'bitlevel' (authentic bit-banged serial bus).",
            DetailedHelp =
                "With no argument, prints the current IEC transport mode.\n" +
                "  fast     — the KERNAL LOAD/SAVE trap serves disk access straight from the drive\n" +
                "             (fast, the default; not cycle-authentic).\n" +
                "  bitlevel — the genuine KERNAL bit-bangs ATN/CLK/DATA and the drive answers over the\n" +
                "             real wired-OR bus (authentic + what a bus analyzer sees; ~100x slower).\n" +
                "The choice is persisted per machine. Machines without a LOAD trap (e.g. the Commodore\n" +
                "LCD) are always bit-level and ignore 'fast'.\n" +
                "  machine.iec.mode\n" +
                "  machine.iec.mode bitlevel")]
        public void IecMode(
            [Arg(Name = "mode", DefaultValue = "", Description = "Empty to show; 'fast' or 'bitlevel' to set.")] string mode,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IIecTransportMachine transport)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no selectable IEC transport.");
                return;
            }

            // No argument → report the current mode.
            if (string.IsNullOrWhiteSpace(mode))
            {
                string current = transport.IecTransportMode == IecTransportMode.BitLevel ? "bitlevel" : "fast";
                ctx.Output.WriteLine("IEC transport: " + current
                    + (transport.SupportsFastKernalTrap ? " (fast | bitlevel)" : " (bitlevel only — no KERNAL trap on this machine)"));
                return;
            }

            string want = mode.Trim().ToLowerInvariant();
            if (want == "fast" || want == "trap")
            {
                if (!transport.SupportsFastKernalTrap)
                {
                    ctx.Output.WriteError("This machine has no KERNAL LOAD trap — it is always bit-level.");
                    return;
                }
                transport.IecTransportMode = IecTransportMode.FastKernalTrap;
                ctx.Output.WriteLine("IEC transport set to fast (KERNAL LOAD trap).");
            }
            else if (want == "bitlevel" || want == "bit" || want == "serial")
            {
                transport.IecTransportMode = IecTransportMode.BitLevel;
                ctx.Output.WriteLine("IEC transport set to bitlevel (authentic bit-banged serial bus).");
            }
            else
            {
                ctx.Output.WriteError("Unknown mode '" + mode + "'. Use 'fast' or 'bitlevel'.");
            }
        }

        // ── machine.print — captured printer output (transport-neutral) ──
        // Works for ANY IPrinterMachine: a Commodore IEC printer, a serial (ACIA)
        // printer, or a parallel (LPT) printer all present the same surface, so these
        // verbs are NOT nested under machine.iec — they apply across machines.

        /// <summary>List the captured printer devices the attached machine exposes.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.print.list", Category = CommandCategories.Media,
            Description = "List the captured printer devices on the attached machine (index -> name, captured lines).",
            DetailedHelp =
                "Transport-neutral: shows every printer the machine exposes regardless of how\n" +
                "the bytes reach it (Commodore IEC / serial / parallel). Use the index with\n" +
                "machine.print.save and machine.print.clear.")]
        public void PrintList(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IPrinterMachine pm)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine exposes no printers.");
                return;
            }
            IReadOnlyList<IPrinterDevice> printers = pm.Printers;
            if (printers.Count == 0)
            {
                ctx.Output.WriteLine("No printers on the attached machine. Attach one, e.g. machine.iec.attach 4 printer-mps803.");
                return;
            }
            TableModel table = new TableModel("Index", "Name", "Lines");
            for (int i = 0; i < printers.Count; i++)
            {
                table.AddRow(
                    i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    printers[i].Name,
                    printers[i].Lines.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Save a captured printer's output to a file (PDF when the path ends in <c>.pdf</c>, otherwise text).</summary>
        /// <param name="index">Printer index (see <c>machine.print.list</c>).</param>
        /// <param name="path">Destination file path.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.print.save", Category = CommandCategories.Media,
            Description = "Save a captured printer's output to a file (.pdf -> PDF, otherwise plain text).",
            DetailedHelp =
                "The file extension picks the format: a path ending in .pdf renders the captured\n" +
                "text to a self-contained PDF; any other extension writes plain text.\n" +
                "\n" +
                "Example:\n" +
                "  machine.print.list\n" +
                "  machine.print.save 0 listing.pdf")]
        public void PrintSave(
            [Arg(Name = "index", Description = "Printer index (see machine.print.list).")] string index,
            [Arg(Name = "path", Description = "Destination file (.pdf for PDF, else text).", Type = ParameterType.File)] string path,
            ICommandContext ctx)
        {
            if (!TryResolvePrinter(index, ctx, out IPrinterDevice? printer) || printer == null)
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("machine.print.save requires a <path>.");
                return;
            }
            try
            {
                string full = Path.GetFullPath(path);
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                // Extension decides the format: PDF via ToPdf(), otherwise the plain text.
                if (full.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    File.WriteAllBytes(full, printer.ToPdf());
                }
                else
                {
                    File.WriteAllText(full, printer.GetText());
                }
                ctx.Output.WriteLine("Saved '" + printer.Name + "' output to " + full + ".");
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Could not write '" + path + "': " + ex.Message);
            }
        }

        /// <summary>Clear a captured printer's output.</summary>
        /// <param name="index">Printer index (see <c>machine.print.list</c>).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.print.clear", Category = CommandCategories.Media, Description = "Clear a captured printer's output (see machine.print.list for the index).")]
        public void PrintClear(
            [Arg(Name = "index", Description = "Printer index (see machine.print.list).")] string index,
            ICommandContext ctx)
        {
            if (!TryResolvePrinter(index, ctx, out IPrinterDevice? printer) || printer == null)
            {
                return;
            }
            printer.Clear();
            ctx.Output.WriteLine("Cleared '" + printer.Name + "' output.");
        }

        /// <summary>
        /// Sets up a printer port of the attached machine: the printer model on it and its outputs
        /// (raw byte file, PDF folder). With no settings it shows the port's settings; with no port
        /// it shows every port's.
        /// </summary>
        /// <param name="port">
        /// The port's id (for example <c>parallel1</c>, <c>tty0</c>, <c>iec4</c>, <c>centronics</c>,
        /// <c>parallel</c>, <c>printer</c>, <c>ttyb</c>), or empty.
        /// </param>
        /// <param name="settings">
        /// The settings, for example <c>model=text raw=off pdf=on</c>, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command(PrinterPortSettings.CommandName,
            Description = "Set a printer port's printer model and outputs (raw byte file, PDF folder with one numbered file per print job). An .ini line.",
            DetailedHelp =
                "machine.print.setup                     show every printer port's settings as .ini lines\n" +
                "machine.print.setup PORT                show one port's settings\n" +
                "machine.print.setup PORT SETTINGS...    change them (applies at once, ends the job in progress)\n" +
                "\n" +
                PrinterPortSettings.SettingsHelp + "\n" +
                "\n" +
                "Examples (each is also an .ini startup script line):\n" +
                "  machine.print.setup parallel1 model=text pdf=on       (PC/AT parallel printer card 1)\n" +
                "  machine.print.setup parallel1 raw=listing.prn pdf=\"My printouts\"\n" +
                "  machine.print.setup tty0 model=laserjet2 pdf=on       (PC/AT COM1 set to printer: --tty0=printer)\n" +
                "  machine.print.setup iec4 pdf=on raw=off               (C64, C128, Commodore LCD with an MPS-803 at 4:\n" +
                "                                                         machine.iec.attach 4 printer-mps803)\n" +
                "  machine.print.setup centronics model=fx80 pdf=on      (Tiki-100)\n" +
                "  machine.print.setup parallel model=fx80 pdf=on        (Dragon 32/64, BBC Model B)\n" +
                "  machine.print.setup printer model=text raw=on         (TDV-2215 printer line)\n" +
                "  machine.print.setup ttyb model=fx80 pdf=on            (Sun-2, Sun-3, Sun-4c, Sun-4m serial port B set to printer: --ttyb=printer)\n" +
                "  machine.print.setup printer-port model=imagewriter2 pdf=on  (Macintosh printer port set to printer:\n" +
                "                                                         --printer-port=printer; the Apple ImageWriter II)\n" +
                "A port that a setting puts a printer on (a card, a serial port set to printer, an IEC\n" +
                "printer) exists only after that setting, so in an .ini script its line goes after it.",
            RequiresMachineThread = true)]
        public void PrintSetup(
            [Arg(Name = "port", Description = "Printer port id (machine.print.setup alone lists them).", Required = false)] string port,
            [Arg(Name = "settings", Description = "model=ID raw=off|on|FILE pdf=off|on|FOLDER, in any order.", Required = false, Rest = true)] string settings,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IPrinterPortMachine machine)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine has no printer ports.");
                return;
            }
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            IReadOnlyList<PortPrinter> ports = machine.PrinterPorts;
            if (string.IsNullOrWhiteSpace(port))
            {
                if (ports.Count == 0)
                {
                    ctx.Output.WriteLine(PrinterPortSettings.NoPortsHelp);
                    return;
                }
                for (int i = 0; i < ports.Count; i++)
                {
                    ctx.Output.WriteLine(PrinterPortSettings.FromPrinter(ports[i], catalogue).ToIniLine() + "    (" + ports[i].Name + ")");
                }
                return;
            }
            PortPrinter? printer = PrinterPortSettings.FindPort(machine, port);
            if (printer == null)
            {
                ctx.Output.WriteError("No printer port '" + port + "'. The ports: " + PortIds(ports) + ".");
                return;
            }
            PrinterPortSettings current = PrinterPortSettings.FromPrinter(printer, catalogue);
            if (string.IsNullOrWhiteSpace(settings))
            {
                ctx.Output.WriteLine(current.ToIniLine() + "    (" + printer.Name + ")");
                return;
            }
            if (!PrinterPortSettings.TryParse(settings, current, out PrinterPortSettings wanted, out string error))
            {
                ctx.Output.WriteError(error);
                return;
            }
            Type machineType = _session.Current!.GetType();
            string folder = PrinterPortSettings.MachineFolderOf(machineType);
            if (!wanted.ApplyTo(printer, folder, PrinterPortSettings.MachineIdOf(machineType), catalogue, out string problem))
            {
                ctx.Output.WriteError(problem);
                return;
            }
            ctx.Output.WriteLine(wanted.ToIniLine());
            for (int i = 0; i < printer.Outputs.Count; i++)
            {
                ctx.Output.WriteLine("  " + printer.Outputs[i].Description);
            }
        }

        /// <summary>
        /// Lists the printer models that can be put on a printer port.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.print.models", Category = CommandCategories.Media, Description = "List the printer models (id, name, the cables it can be on) for machine.print.setup model=ID.")]
        public void PrintModels(ICommandContext ctx)
        {
            PrinterModelCatalogue catalogue = PrinterModelCatalogue.FromLoadedAssemblies();
            TableModel table = new TableModel("Id", "Name", "Cables", "Description");
            for (int i = 0; i < catalogue.Count; i++)
            {
                PrinterModelAttribute identity = catalogue[i].Identity;
                table.AddRow(identity.Id, identity.Name, identity.Connections.ToString(), identity.Description);
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>
        /// Sets up a controller port of the attached machine: where its input comes from (nothing,
        /// a game pad, the keyboard joystick), what moves its stick and which pad button is which
        /// fire button. With no settings it shows the port's settings; with no port it shows every
        /// port's.
        /// </summary>
        /// <param name="port">
        /// The port's id (for example <c>control2</c> on a C64, <c>joystickA</c> on a PC/AT with a
        /// game port card), or empty.
        /// </param>
        /// <param name="settings">
        /// The settings, for example <c>source=pad2 fire1=a</c>, or empty.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command(ControllerPortSettings.CommandName,
            Description = "Set a controller port's input: none, a game pad or the keyboard joystick, what moves the stick and which pad button is which fire button. An .ini line.",
            DetailedHelp =
                "machine.controller.setup                   show every controller port's settings as .ini lines\n" +
                "machine.controller.setup PORT              show one port's settings\n" +
                "machine.controller.setup PORT SETTINGS...  change them (applies at once)\n" +
                "\n" +
                ControllerPortSettings.SettingsHelp + "\n" +
                "\n" +
                "Examples (each is also an .ini startup script line):\n" +
                "  machine.controller.setup control2 source=pad1 fire1=face      (C64, C128: port 2 from the first pad)\n" +
                "  machine.controller.setup control1 source=keyboard keys=arrows  (C64, C128: port 1 from the arrow keys)\n" +
                "  machine.controller.setup joystickA source=pad1 fire2=rb       (PC/AT with a game port card)\n" +
                "  machine.controller.setup right source=pad1 directions=stick   (Dragon, CoCo 3)\n" +
                "A port that a card brings exists only after the card is fitted, so in an .ini script\n" +
                "its line goes after the card's.",
            RequiresMachineThread = true)]
        public void ControllerSetup(
            [Arg(Name = "port", Description = "Controller port id (machine.controller.setup alone lists them).", Required = false)] string port,
            [Arg(Name = "settings", Description = "source=none|padN|keyboard directions=both|stick|dpad fireN=BUTTONS keys=numpad|arrows|wasd|custom custom=KEYS, in any order.", Required = false, Rest = true)] string settings,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IControllerPortMachine machine)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;
            if (string.IsNullOrWhiteSpace(port))
            {
                if (ports.Count == 0)
                {
                    ctx.Output.WriteLine(ControllerPortSettings.NoPortsHelp);
                    return;
                }
                for (int i = 0; i < ports.Count; i++)
                {
                    ctx.Output.WriteLine(ControllerPortSettings.FromPort(ports[i]).ToIniLine() + "    (" + ports[i].Info.Name + ", " + ports[i].Info.KindText + ")");
                }
                return;
            }
            ControllerPort? found = machine.ControllerPorts.Find(port);
            if (found == null)
            {
                ctx.Output.WriteError("No controller port '" + port + "'. The ports: " + ControllerPortIds(ports) + ".");
                return;
            }
            ControllerPortSettings current = ControllerPortSettings.FromPort(found);
            if (string.IsNullOrWhiteSpace(settings))
            {
                ctx.Output.WriteLine(current.ToIniLine() + "    (" + found.Info.Name + ", " + found.Info.KindText + ")");
                return;
            }
            if (!ControllerPortSettings.TryParse(settings, current, out ControllerPortSettings wanted, out string error))
            {
                ctx.Output.WriteError(error);
                return;
            }
            if (!wanted.ApplyTo(found, out string problem))
            {
                ctx.Output.WriteError(problem);
                return;
            }
            ctx.Output.WriteLine(ControllerPortSettings.FromPort(found).ToIniLine());
        }

        /// <summary>
        /// Turns the attached machine's keyboard joystick switch on or off, or says what it is.
        /// </summary>
        /// <param name="state">
        /// <c>on</c>, <c>off</c>, or empty to show it.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command(ControllerPortSettings.KeyboardCommandName,
            Description = "Turn the keyboard joystick on or off: while on, the keys of every port set to source=keyboard drive that port and do not reach the machine's keyboard. An .ini line.",
            DetailedHelp = ControllerPortSettings.KeyboardHelp + "\n" +
                "The window program also has a toolbar button and the host key " + ControllerPortSettings.KeyboardHotkeyText + ".",
            RequiresMachineThread = true)]
        public void ControllerKeyboard(
            [Arg(Name = "state", Description = "on or off; empty shows it.", Required = false)] string state,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IControllerPortMachine machine)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            ControllerPortList list = machine.ControllerPorts;
            string value = (state ?? string.Empty).Trim().ToLowerInvariant();
            if (value == "on" || value == "off")
            {
                list.KeyboardJoystick = value == "on";
            }
            else if (value.Length > 0)
            {
                ctx.Output.WriteError("Write on or off.");
                return;
            }
            ctx.Output.WriteLine(ControllerPortSettings.KeyboardIniLine(list.KeyboardJoystick));
            if (list.Ports.Count == 0)
            {
                ctx.Output.WriteLine(ControllerPortSettings.NoPortsHelp);
            }
        }

        /// <summary>
        /// Lists the attached machine's controller ports: what each one is, where its input comes
        /// from, and what the machine sees on it now.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.controller.ports", Category = CommandCategories.Input,
            Description = "List the attached machine's controller ports: what each is (switches, analog stick, paddle; fire buttons; range), its input source, and what the machine sees on it now.",
            DetailedHelp =
                "One line per port:\n" +
                "  PORT  NAME  KIND  fire=N  range=MIN..MAX  source=...  now: directions=... fire=BITS x=... y=...\n" +
                "'now' is the state the machine was last given: the directions closed, the fire buttons\n" +
                "down (bit 0 is fire button 1) and the stick position in the shared sign rule\n" +
                "(-32768..32767, negative is left and UP). The keyboard joystick switch is shown last.\n" +
                "machine.controller.setup shows the full mapping of each port as .ini lines.",
            RequiresMachineThread = true)]
        public void ControllerPorts(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IControllerPortMachine machine)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            ControllerPortList list = machine.ControllerPorts;
            IReadOnlyList<ControllerPort> ports = list.Ports;
            if (ports.Count == 0)
            {
                ctx.Output.WriteLine(ControllerPortSettings.NoPortsHelp);
                return;
            }
            for (int i = 0; i < ports.Count; i++)
            {
                ControllerPort p = ports[i];
                ControllerPortInfo info = p.Info;
                ControllerPortSettings s = p.Settings;
                string range = info.Kind == ControllerPortKind.Switches
                    ? string.Empty
                    : "  range=" + info.AxisMinimum.ToString(CultureInfo.InvariantCulture) + ".." + info.AxisMaximum.ToString(CultureInfo.InvariantCulture);
                ctx.Output.WriteLine(p.Id + "  " + info.Name + "  " + info.KindText
                    + "  fire=" + info.FireButtons.ToString(CultureInfo.InvariantCulture)
                    + range
                    + "  source=" + s.SourceText()
                    + "  now: " + p.State.ToString());
            }
            ctx.Output.WriteLine(ControllerPortSettings.KeyboardIniLine(list.KeyboardJoystick));
        }

        /// <summary>
        /// Presses a button on the cartridge in the attached machine, or lists its buttons.
        /// </summary>
        /// <param name="button">
        /// The button's name; empty to list them.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.cartridge.press", Category = CommandCategories.Media,
            Description = "Press a button on the inserted cartridge, such as Freeze on a C64 Action Replay. With no name: list its buttons.",
            RequiresMachineThread = true)]
        public void PressCartridgeButton(
            [Arg(Name = "button", DefaultValue = "", Description = "Button name, upper or lower case (empty: list the buttons).")] string button,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not ICartridgeButtonMachine machine)
            {
                ctx.Output.WriteError(_session.IsAttached ? "The cartridges of this machine have no buttons." : "No machine attached.");
                return;
            }
            string names = string.Join(", ", machine.CartridgeButtons);
            if (names.Length == 0)
            {
                ctx.Output.WriteError(machine.CurrentCartridge == null ? "No cartridge is inserted." : "This cartridge has no buttons.");
                return;
            }
            if (button.Length == 0)
            {
                ctx.Output.WriteLine("Buttons: " + names);
                return;
            }
            if (!machine.PressCartridgeButton(button))
            {
                ctx.Output.WriteError("No button '" + button + "' on this cartridge. Buttons: " + names);
                return;
            }
            ctx.Output.WriteLine("Pressed: " + button);
        }

        /// <summary>
        /// Shows the text on the attached machine's screen, read from its display memory.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.screen.text", Category = CommandCategories.ScreenAndSound,
            Description = "Show the text on the attached machine's screen, row by row, read from its display memory (a debug read: the machine does not notice). For scripts, tests and MCP.",
            DetailedHelp =
                "Prints one line per text row, top first, between two lines of dashes.\n" +
                "Machines that can do it: C64, C128 (its 40-column VIC-II screen), ZX Spectrum (the bitmap\n" +
                "matched against the ROM's character set). A cell that is not a character the machine can\n" +
                "name prints as '?'. Others say they cannot.",
            RequiresMachineThread = true)]
        public void ScreenText(ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached.");
                return;
            }
            if (_session.Current is not IScreenTextMachine screen)
            {
                ctx.Output.WriteError("This machine cannot show its screen as text.");
                return;
            }
            string[] rows = screen.ReadScreenText();
            ctx.Output.WriteLine("----");
            for (int i = 0; i < rows.Length; i++)
            {
                ctx.Output.WriteLine(rows[i]);
            }
            ctx.Output.WriteLine("----");
        }

        // The controller port ids of a machine, for an error message.
        private static string ControllerPortIds(IReadOnlyList<ControllerPort> ports)
        {
            if (ports.Count == 0) return "(none)";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ports.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ports[i].Id);
            }
            return sb.ToString();
        }

        // The port ids of a machine, for an error message.
        private static string PortIds(IReadOnlyList<PortPrinter> ports)
        {
            if (ports.Count == 0) return "(none)";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < ports.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ports[i].PortId);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Resolve a printer by its list index on the attached machine, writing a
        /// specific error to the output when the machine has no printers or the index
        /// is out of range.
        /// </summary>
        /// <param name="index">The index text as typed by the user.</param>
        /// <param name="ctx">Dispatch context (for error output).</param>
        /// <param name="printer">The resolved printer, or <see langword="null"/> on failure.</param>
        /// <returns><see langword="true"/> when a printer was resolved.</returns>
        private bool TryResolvePrinter(string index, ICommandContext ctx, out IPrinterDevice? printer)
        {
            printer = null;
            if (!_session.IsAttached || _session.Current is not IPrinterMachine pm)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine exposes no printers.");
                return false;
            }
            IReadOnlyList<IPrinterDevice> printers = pm.Printers;
            if (printers.Count == 0)
            {
                ctx.Output.WriteError("No printers on the attached machine. Attach one, e.g. machine.iec.attach 4 printer-mps803.");
                return false;
            }
            if (!int.TryParse(index, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int i)
                || i < 0 || i >= printers.Count)
            {
                ctx.Output.WriteError("Printer index must be 0.." + (printers.Count - 1) + " (see machine.print.list).");
                return false;
            }
            printer = printers[i];
            return true;
        }

        /// <summary>
        /// List the attached machine's ROM slots (declared via <c>[MachineRom]</c>
        /// and resolved by the generic ROM manager) with their resolution state,
        /// or load a file into a specific slot.
        /// <list type="bullet">
        ///   <item><description><c>machine.rom</c> — list every ROM slot + state.</description></item>
        ///   <item><description><c>machine.rom &lt;slot&gt; &lt;path&gt;</c> — override a slot with a specific file (re-resolves + resets the machine), then re-list.</description></item>
        /// </list>
        /// </summary>
        /// <param name="slot">Optional slot id to override (e.g. <c>system</c>, <c>video</c>).</param>
        /// <param name="path">File path to load into <paramref name="slot"/>. Required when <paramref name="slot"/> is given.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.rom", Category = CommandCategories.Media, Description = "List the attached machine's ROM slots + state, or load a file into a slot: machine.rom <slot> <path>.")]
        public void Rom(
            [Arg(Name = "slot", Description = "Slot id to override (e.g. system, video). Omit to just list slots.", Required = false)] string slot,
            [Arg(Name = "path", Description = "File to load into the slot. Required when <slot> is given.", Required = false)] string path,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' or 'machine.create <id>' first.");
                return;
            }

            // machine.rom <slot> <path> — thread a per-slot override through the
            // machine's IConfigurableMachine.ConfigureFromArgs (which re-resolves
            // every slot and power-cycles), then fall through to re-list.
            if (!string.IsNullOrWhiteSpace(slot))
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    ctx.Output.WriteError("machine.rom <slot> <path> — a file path is required when a slot is given.");
                    return;
                }
                ApplyMachineArgs(machine, new[] { "--rom:" + slot + "=" + path }, ctx);
                ctx.Output.WriteLine("Override applied: slot '" + slot + "' → " + path);
            }

            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            if (report.Count == 0)
            {
                ctx.Output.WriteLine("Machine declares no ROM slots (it may use an embedded ROM).");
                return;
            }

            TableModel table = new TableModel("Slot", "State", "Required", "File", "MD5", "Detail");
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                string file = string.IsNullOrEmpty(r.ResolvedPath) ? "" : Path.GetFileName(r.ResolvedPath);
                table.AddRow(
                    r.Slot,
                    r.State.ToString(),
                    r.Required ? "yes" : "optional",
                    file,
                    r.Md5 ?? "",
                    r.Message);
            }
            ctx.Output.WriteTable(table);

            // Re-surface the critical condition under the table so the user sees
            // the actionable message even with a long slot list.
            if (machine.HasMissingRequiredRoms)
            {
                ctx.Output.WriteError(
                    "One or more REQUIRED ROMs are missing — the machine will not boot. Drop the file into the machine's ROMs folder, or run 'machine.rom <slot> <path>'.");
                WriteFreeRoms(machine, ctx);
            }
        }

        // Print one error line per missing REQUIRED ROM slot and return whether
        // any exist. Used to gate machine.start / machine.run so a machine never
        // boots on a zeroed ROM, and to warn (non-blocking) from machine.create.
        private bool ReportCriticalRoms(ICommandContext ctx)
        {
            if (_session.Current is not MachineBase machine) return false;
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            bool critical = false;
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (!r.IsCritical) continue;
                critical = true;
                ctx.Output.WriteError("Missing required ROM '" + r.Slot + "': " + r.Message);
            }
            if (critical) WriteFreeRoms(machine, ctx);
            return critical;
        }

        // Says which command fetches the missing ROMs, when free ones are known.
        private static void WriteFreeRoms(MachineBase machine, ICommandContext ctx)
        {
            IReadOnlyList<MachineFreeRomAttribute> free = FreeRoms.ForMissing(machine.GetType(), machine.RomReport);
            if (free.Count > 0)
            {
                ctx.Output.WriteError("Free to download: " + FreeRoms.Describe(free) + ". 'machine.rom.download' fetches it.");
            }
        }

        /// <summary>
        /// List the storage controllers the attached machine has registered via
        /// <c>AddController</c>, with each controller's units and mount status.
        /// This is the forward-going, slot-free view of storage: a controller
        /// owns units addressed by <c>(controllerId, unit)</c> and the
        /// machine's <see cref="MachineStorageManager"/> tracks what is mounted
        /// on each. Unit counts come from <see cref="DeviceControllerBase.MaxDevices"/>
        /// (or <see cref="IStorageCallbackReceiver.StorageSlotCount"/>); when a
        /// controller declares neither, only mounted units are shown.
        /// </summary>
        /// <param name="controller">The one controller to show. Omit for all.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.controllers", Category = CommandCategories.Media, Description = "List storage controllers on the attached machine and their units / mount status.")]
        public void Controllers(
            [Arg(Name = "controller", Description = "Show this controller only. Omit for all.", Required = false)] string controller,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine is not a MachineBase with a controller registry.");
                return;
            }

            IReadOnlyList<string> ids = machine.GetControllerIds();
            if (ids.Count == 0)
            {
                ctx.Output.WriteLine("Machine exposes no controllers (none registered via AddController).");
                return;
            }

            bool onlyOne = !string.IsNullOrWhiteSpace(controller);
            bool found = false;
            TableModel table = new TableModel("Controller", "Chip", "Unit", "State", "File", "Size");
            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                if (onlyOne && !string.Equals(id, controller.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                found = true;
                object? chip = machine.GetController(id);
                string chipName = FormatController(chip);

                int unitCount = UnitCountFor(chip);
                if (unitCount > 0)
                {
                    for (int u = 0; u < unitCount; u++)
                        AddControllerUnitRow(table, machine, id, u, u == 0 ? chipName : "");
                }
                else
                {
                    // Controller declares no unit count — show only units that
                    // currently have media mounted (from the storage manager).
                    int[] mounted = machine.StorageManager.GetMountedDevices(id);
                    if (mounted.Length == 0)
                    {
                        table.AddRow(id, chipName, "-", "no units mounted", "", "");
                    }
                    else
                    {
                        for (int m = 0; m < mounted.Length; m++)
                            AddControllerUnitRow(table, machine, id, mounted[m], m == 0 ? chipName : "");
                    }
                }
            }
            if (!found)
            {
                ctx.Output.WriteError("No controller '" + controller + "'. The machine has: " + string.Join(", ", ids));
                return;
            }
            ctx.Output.WriteTable(table);
        }

        /// <summary>Resolve a controller object's declared unit count, or 0 when it declares none.</summary>
        private static int UnitCountFor(object? chip)
        {
            if (chip is DeviceControllerBase dcb) return dcb.MaxDevices;
            if (chip is IStorageCallbackReceiver receiver) return receiver.StorageSlotCount;
            return 0;
        }

        /// <summary>Append one (controller, unit) row to the <c>machine.controllers</c> table, reading mount facts from the storage manager.</summary>
        private static void AddControllerUnitRow(TableModel table, MachineBase machine, string controllerId, int unit, string chipCell)
        {
            DeviceInfo? info = machine.StorageManager.GetDeviceInfo(controllerId, unit);
            string state;
            string file;
            string size;
            if (info != null)
            {
                state = info.IsReadOnly ? "mounted (ro)" : "mounted (rw)";
                file = info.FilePath ?? "";
                size = info.Size > 0
                    ? info.Size.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " B"
                    : "";
            }
            else
            {
                state = "empty";
                file = "";
                size = "";
            }
            table.AddRow(
                chipCell == "" ? "" : controllerId,
                chipCell,
                unit.ToString(System.Globalization.CultureInfo.InvariantCulture),
                state,
                file,
                size);
        }

        /// <summary>
        /// Format the controller back-reference for the <c>machine.slots</c>
        /// table. Reads the chip's <see cref="ChipAttribute"/> when present
        /// (Name + PartNumber) and appends the bus window from
        /// <see cref="IMemoryDevice"/> / <see cref="IIODevice"/> when the
        /// controller exposes one. Falls back to the CLR type name.
        /// </summary>
        private static string FormatController(object? controller)
        {
            if (controller == null) return "";
            ChipAttribute? attr = (ChipAttribute?)Attribute.GetCustomAttribute(controller.GetType(), typeof(ChipAttribute));
            string name = attr?.Name ?? controller.GetType().Name;
            string window = "";
            if (controller is IMemoryDevice mem)
                window = " @0x" + mem.StartAddress.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
            else if (controller is IIODevice io)
                window = " :0x" + io.StartPort.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
            return name + window;
        }

        /// <summary>Mount a file into a storage slot on the attached machine.</summary>
        /// <param name="slot">Slot id (see <c>machine.slots</c>).</param>
        /// <param name="path">Absolute or working-directory-relative path to the media file.</param>
        /// <param name="unit">Unit number within the slot (default 0).</param>
        /// <param name="readOnly">When <see langword="true"/>, mount as read-only so the guest can't write back to the host file.</param>
        /// <param name="type">Device type for a slot whose units take a device of a chosen type (a SCSI target: disk, tape, cdrom); empty to let the machine pick from the file.</param>
        /// <param name="model">Drive model for a device type that comes in several (a SCSI disk: Sun3Disk, Micropolis1375, ...); empty for the type's default.</param>
        /// <param name="keep">False: for this run only. Else the disk is noted in the running settings, as a mount in the window is; machine.setup.save saves them.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.mount", Category = CommandCategories.Media, Description = "Mount a file into a storage slot on the attached machine (floppy / hdd / cart / tape / ROM).", RequiresMachineThread = true)]
        public void Mount(
            [Arg(Name = "slot", Description = "Slot id — see machine.slots.")] string slot,
            [Arg(Name = "path", Description = "Path to the media file, or a file name alone to take it from the machine's media folder for that kind of device.")] string path,
            [Opt(Name = "unit", Description = "Unit number within the slot (default 0).")] string unit,
            [Opt(Name = "readonly", Description = "Mount read-only (default false).")] string readOnly,
            [Opt(Name = "type", Description = "Device type for a slot whose units take any device, e.g. a SCSI target: disk, tape, cdrom (default: picked from the file). See machine.slots.")] string type,
            [Opt(Name = "model", Description = "Drive model for a device type that comes in several, e.g. a SCSI disk: Sun3Disk, Micropolis1375 (default: the type's default). See machine.slots.")] string model,
            [Opt(Name = "keep", DefaultValue = true, Description = "false: the disk is in for this run only. Default: it is noted in the machine's settings, as a mount in the window is, and machine.setup.save keeps it for the next start.")] bool keep,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IStorageMountable mountable)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine doesn't expose storage slots.");
                return;
            }
            if (string.IsNullOrWhiteSpace(slot))
            {
                ctx.Output.WriteError("machine.mount requires a <slot> argument. Use machine.slots to list them.");
                return;
            }
            string? deviceType = string.IsNullOrWhiteSpace(type) ? null : type.Trim();
            string? driveModel = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("machine.mount requires a <path> argument.");
                return;
            }
            string absPath;
            try { absPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
            catch (Exception ex) { ctx.Output.WriteError("Bad path: " + ex.Message); return; }
            if (!File.Exists(absPath) && !(Directory.Exists(absPath) && TakesFolders(mountable, slot)))
            {
                // Not an existing absolute/relative path → treat <path> as a BARE FILENAME and
                // resolve it against the attached machine's media folder for what THIS slot takes: the
                // chosen device type's kind, or without --type every kind the slot offers, its own first
                // (RetroCorePaths convention: ROOT/Machines/<FolderName>/Media/<Disks|HardDisks|...>).
                // So `machine.mount floppy "System 7.0 Install 1.img"` finds it under Media/Disks.
                StorageSlotDescriptor? matched = null;
                IReadOnlyList<StorageSlotDescriptor> all = mountable.GetStorageSlots();
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].SlotId, slot, StringComparison.OrdinalIgnoreCase)) { matched = all[i]; break; }
                }
                string? mediaCandidate = null;
                string looked = string.Empty;
                if (matched.HasValue && _session.Current != null)
                {
                    try
                    {
                        System.Type machineType = _session.Current.GetType();
                        RetroCore.Abstractions.Machines.MachineMediaType[] kinds = matched.Value.MediaCategoriesFor(deviceType);
                        for (int i = 0; i < kinds.Length && mediaCandidate == null; i++)
                        {
                            // Honour the machine's [MediaDirectory] declaration (e.g. HardDisks => "Disks")
                            // FIRST, then fall back to the bare enum-name folder.
                            string declared = Path.Combine(
                                RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(machineType, kinds[i]), path);
                            string byName = Path.Combine(
                                RetroCore.Abstractions.Paths.RetroCorePaths.GetMediaPath(machineType, kinds[i]), path);
                            if (File.Exists(declared)) mediaCandidate = declared;
                            else if (File.Exists(byName)) mediaCandidate = byName;
                            looked += (looked.Length == 0 ? string.Empty : ", ") + declared;
                        }
                    }
                    catch { /* folder-name resolution failed — fall through to not-found */ }
                }
                if (mediaCandidate != null)
                {
                    absPath = mediaCandidate;
                }
                else if (matched.HasValue && matched.Value.AllowsNewFile)
                {
                    // A slot that records (a cassette): the file is created on the first write.
                    ctx.Output.WriteLine("New file: " + absPath + " (created when the machine first writes to it).");
                }
                else
                {
                    ctx.Output.WriteError("File not found: '" + path + "'"
                        + (looked.Length > 0 ? " (also looked for: " + looked + ")" : "")
                        + ". Use machine.slots to see the slot, or pass a full path.");
                    return;
                }
            }

            int unitNum = 0;
            if (!string.IsNullOrWhiteSpace(unit)
                && !int.TryParse(unit, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out unitNum))
            {
                ctx.Output.WriteError("--unit must be an integer. Got '" + unit + "'.");
                return;
            }
            bool ro = ParseBoolOpt(readOnly);

            try
            {
                bool ok = mountable.MountFile(slot, unitNum, absPath, ro, deviceType, driveModel);
                if (ok)
                {
                    MountedMediaInfo? mounted = mountable.GetMountInfo(slot, unitNum);
                    string? mountedType = mounted?.DeviceType;
                    string? mountedModel = mounted?.DriveModel;
                    ctx.Output.WriteLine("Mounted " + Path.GetFileName(absPath) + " on slot '" + slot + "' unit " + unitNum
                        + (mountedType != null ? " as " + mountedType : string.Empty)
                        + (mountedModel != null ? " (" + mountedModel + ")" : string.Empty)
                        + (ro ? " (read-only)." : "."));
                    string? note = mountable.MountNote(slot, unitNum);
                    if (note != null) ctx.Output.WriteLine("Note: " + note);
                    KeepDisk(keep, slot, unitNum, absPath, ro, mountedType, mountedModel);
                }
                else
                {
                    // The machine's own reason when it gives one (the same text the Media tab
                    // shows, for example a CD's BIN file that needs its CUE sheet); otherwise the
                    // general refusal.
                    string? problem = mountable.MediaProblem(slot, unitNum, absPath);
                    ctx.Output.WriteError(problem != null
                        ? "Mount refused: " + problem
                        : "Mount refused — slot / unit / device type / drive model invalid, or the machine rejected the file. Run machine.slots to see valid slots, device types and drive models.");
                }
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Mount failed: " + ex.Message);
            }
        }

        // A slot that shows a folder of this computer as a disk.
        private static bool TakesFolders(IStorageMountable mountable, string slot)
        {
            IReadOnlyList<StorageSlotDescriptor> all = mountable.GetStorageSlots();
            for (int i = 0; i < all.Count; i++)
            {
                if (string.Equals(all[i].SlotId, slot, StringComparison.OrdinalIgnoreCase)) return all[i].SupportsFolderMount;
            }
            return false;
        }

        /// <summary>
        /// Load a file into the attached machine with the machine's own loader
        /// (<see cref="MachineBase.TryLoadFile(string, out string)"/>): a program into RAM (RISC-V ELF), a snapshot
        /// or a tape (ZX Spectrum), a disk or a cassette (Apple II), a floppy (PC). Nothing is
        /// typed: a file the machine does not load is an error. Typing a text file is
        /// <c>kb.load</c>.
        /// </summary>
        /// <remarks>
        /// Every machine also takes Motorola S-record and Intel HEX files, which are known by their content, and
        /// with <c>--address</c> any file as plain bytes (<see cref="ProgramFileLoader"/>). Only the program
        /// counter is set then; nothing is started.
        /// On the machine's thread, as are <c>machine.mount</c> and <c>machine.unmount</c>: the loader
        /// changes memory, registers and, for a Spectrum tape, the scheduler's list of devices. Beside the
        /// running machine that stopped it with an error.
        /// </remarks>
        /// <param name="path">Absolute or working-directory-relative path to the file.</param>
        /// <param name="address">Where plain bytes go. Without it the file says itself where it goes.</param>
        /// <param name="length">How many bytes to take from the file; without it, the rest.</param>
        /// <param name="offset">How many bytes of the file to pass over first.</param>
        /// <param name="start">Where the program counter goes after plain bytes; without it, it stays.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.load", Category = CommandCategories.Media, Description = "Load a file into the attached machine: its own programs, snapshots, tapes and disks by file type, and on every machine Motorola S-record and Intel HEX. With --address any file goes in as plain bytes. Nothing is typed; to type a text file use kb.load.", RequiresMachineThread = true)]
        public void Load(
            [Arg(Name = "path", Description = "Path to the file to load.")] string path,
            [Opt(Name = "address", Description = "Take the file as plain bytes and put them at this address, counted as the machine counts.")] string address,
            [Opt(Name = "length", Description = "With --address: how many bytes to load (default: the rest of the file).")] string length,
            [Opt(Name = "offset", Description = "With --address: how many bytes of the file to pass over first (default 0).")] string offset,
            [Opt(Name = "start", Description = "With --address: set the program counter to this address.")] string start,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("machine.load requires a path argument.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }
            string id = _session.CurrentEntry?.Id ?? "the attached machine";
            if (_session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError(id + " has no file loader.");
                return;
            }
            string absPath;
            try { absPath = Path.GetFullPath(path); }
            catch (Exception ex) { ctx.Output.WriteError("Bad path: " + ex.Message); return; }
            if (!File.Exists(absPath))
            {
                ctx.Output.WriteError("File not found: " + absPath);
                return;
            }
            if (!string.IsNullOrWhiteSpace(address))
            {
                LoadPlainBytes(ctx, machine, id, absPath, address, length, offset, start);
                return;
            }
            if (!string.IsNullOrWhiteSpace(length) || !string.IsNullOrWhiteSpace(offset) || !string.IsNullOrWhiteSpace(start))
            {
                ctx.Output.WriteError("machine.load: --length, --offset and --start are for plain bytes and need --address.");
                return;
            }

            bool loaded;
            string note;
            try
            {
                loaded = machine.TryLoadFile(absPath, out note);
                if (!loaded && ProgramFileLoader.Knows(machine, absPath))
                {
                    loaded = ProgramFileLoader.TryLoad(machine, absPath, autoRun: false, out string problem, out note);
                    if (!loaded)
                    {
                        ctx.Output.WriteError("machine.load: " + problem);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                // The loader knew the file type but could not use this file (an RV64 program on
                // an RV32 machine, a segment outside RAM): say why.
                ctx.Output.WriteError("machine.load: " + id + " could not load " + Path.GetFileName(absPath) + ": " + ex.Message);
                return;
            }
            if (!loaded)
            {
                ctx.Output.WriteError("machine.load: " + id + " does not load this kind of file: " + Path.GetFileName(absPath) + ".");
                return;
            }
            ctx.Output.WriteLine("machine.load: " + Path.GetFileName(absPath) + " loaded by " + id + ".");

            // What the machine says about the file it took, as machine.mount prints a machine's note about a disk.
            if (!string.IsNullOrEmpty(note)) ctx.Output.WriteLine("Note: " + note);
        }

        // machine.load with --address: the bytes of a file, or a part of it, as they are.
        private static void LoadPlainBytes(ICommandContext ctx, MachineBase machine, string id, string path, string address, string length, string offset, string start)
        {
            if (!TryReadLoadNumber(ctx, "address", address, out uint? to) || !TryReadLoadNumber(ctx, "length", length, out uint? count)
                || !TryReadLoadNumber(ctx, "offset", offset, out uint? skip) || !TryReadLoadNumber(ctx, "start", start, out uint? entry)) return;

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                ctx.Output.WriteError("machine.load: " + ex.Message);
                return;
            }

            long rest = bytes.Length - (long)(skip ?? 0);
            if (rest <= 0 || count == 0 || count > rest)
            {
                ctx.Output.WriteError("machine.load: " + Path.GetFileName(path) + " has " + bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes; --offset and --length ask for others.");
                return;
            }
            bytes = bytes.AsSpan((int)(skip ?? 0), (int)(count ?? rest)).ToArray();
            if (!ProgramFileLoader.TryLoadBytes(machine, bytes, to!.Value, entry, out string problem, path))
            {
                ctx.Output.WriteError("machine.load: " + problem);
                return;
            }
            ctx.Output.WriteLine("machine.load: " + bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes of " + Path.GetFileName(path) + " loaded by " + id + " at " + Numeric.Num2Str(to.Value, 4, false) + ".");
        }

        // Null for an option that was not typed. False, with the message written, for text that is no 32-bit number.
        private static bool TryReadLoadNumber(ICommandContext ctx, string option, string text, out uint? value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (NumberText.TryParseTyped(text, out ulong typed) && typed <= uint.MaxValue)
            {
                value = (uint)typed;
                return true;
            }
            ctx.Output.WriteError("machine.load: --" + option + " is a number, not '" + text + "'.");
            return false;
        }

        /// <summary>
        /// Create a new, empty disk image as exactly one of the kinds a drive offers, or list those kinds.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A kind is a size of hard disk, an unformatted floppy, or a formatted disk with an empty
        /// file system. The file is made at its full size at once and never changes size afterwards.
        /// A bare file name goes into the machine's own folder for that kind of drive (for a
        /// hard-disk slot, its HardDisks folder). The file is not mounted; <c>machine.mount</c> does that.
        /// </para>
        /// <para>
        /// Without <c>--kind</c> and <c>--size</c> the command lists the kinds the drive offers, the
        /// formatted ones first. The two options take the same ids: <c>--size</c> is the older name,
        /// kept for the hard disk sizes. The PC/AT offers the drive types of the BIOS it has loaded,
        /// so the BIOS sees all of the new disk.
        /// </para>
        /// </remarks>
        /// <param name="slot">
        /// Slot id (see <c>machine.slots</c>).
        /// </param>
        /// <param name="path">
        /// The new file, or a bare file name for the slot's media folder. Not needed to list the kinds.
        /// </param>
        /// <param name="unit">
        /// Unit number within the slot (default 0).
        /// </param>
        /// <param name="size">
        /// Id from the list (for the PC/AT, the drive type number). The same as <paramref name="kind"/>.
        /// </param>
        /// <param name="kind">
        /// Id of the kind of disk from the list.
        /// </param>
        /// <param name="vhd">
        /// true: a fixed VHD (the disk bytes plus a 512-byte trailer with the geometry). Default: a raw image.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("machine.newdisk", Category = CommandCategories.Media, Description = "Create a new, empty disk image as exactly one of the kinds the drive offers: a hard disk size, an unformatted floppy or a formatted disk (it never grows afterwards). Without --kind or --size, list the kinds.")]
        public void NewDisk(
            [Arg(Name = "slot", Description = "Slot id — see machine.slots.")] string slot,
            [Arg(Name = "path", Description = "The new file, or a bare file name for the slot's media folder. Omit to list the kinds.", Required = false)] string path,
            [Opt(Name = "unit", Description = "Unit number within the slot (default 0).")] string unit,
            [Opt(Name = "size", Description = "Id from the list, e.g. a PC/AT drive type number, or HD-20 for a CMD HD. The same as --kind. Omit both to list the kinds.")] string size,
            [Opt(Name = "kind", Description = "Id of the kind of disk from the list, e.g. HD-20 for a CMD HD. Omit it and --size to list the kinds.")] string kind,
            [Opt(Name = "vhd", Description = "true: a fixed VHD file (the disk plus a 512-byte trailer with the geometry), for a hard disk size that has cylinders, heads and sectors. Default: a raw image.")] string vhd,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IStorageMountable mountable)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine doesn't expose storage slots.");
                return;
            }
            if (string.IsNullOrWhiteSpace(slot))
            {
                ctx.Output.WriteError("machine.newdisk requires a <slot> argument. Use machine.slots to list them.");
                return;
            }
            int unitNum = 0;
            if (!string.IsNullOrWhiteSpace(unit)
                && !int.TryParse(unit, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out unitNum))
            {
                ctx.Output.WriteError("--unit must be an integer. Got '" + unit + "'.");
                return;
            }

            // --kind and --size name an entry of the same list; --size is the name the hard disk
            // sizes had before the list could hold floppies and formatted disks.
            bool hasKind = !string.IsNullOrWhiteSpace(kind);
            bool hasSize = !string.IsNullOrWhiteSpace(size);
            if (hasKind && hasSize && !string.Equals(kind.Trim(), size.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("machine.newdisk: --kind '" + kind.Trim() + "' and --size '" + size.Trim() + "' name two different disks. Give one of them.");
                return;
            }
            string chosen = hasKind ? kind.Trim() : hasSize ? size.Trim() : string.Empty;

            IReadOnlyList<StorageImageSize> sizes = mountable.GetImageSizes(slot, unitNum);
            if (sizes.Count == 0)
            {
                ctx.Output.WriteError("machine.newdisk: slot '" + slot + "' unit " + unitNum + " offers no sizes for a new disk.");
                return;
            }

            if (chosen.Length == 0)
            {
                ctx.Output.WriteLine("Kinds of new disk for " + slot + ":" + unitNum + " (pick one with --kind <id>):");
                for (int i = 0; i < sizes.Count; i++)
                {
                    StorageImageSize z = sizes[i];
                    ctx.Output.WriteLine("  " + z.Id.PadLeft(4) + "  " + z.DisplayName + "  ("
                        + (z.HasGeometry ? z.Cylinders + " cylinders, " + z.Heads + " heads, " + z.SectorsPerTrack + " sectors per track, " : string.Empty)
                        + z.Bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes)");
                }
                return;
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("machine.newdisk requires a <path> argument to create a disk.");
                return;
            }

            // A bare file name goes into the machine's declared folder for this slot's kind of drive,
            // the same folder machine.mount looks in.
            string target = path;
            if (Path.GetFileName(path) == path && _session.Current != null)
            {
                IReadOnlyList<StorageSlotDescriptor> all = mountable.GetStorageSlots();
                for (int i = 0; i < all.Count; i++)
                {
                    if (string.Equals(all[i].SlotId, slot, StringComparison.OrdinalIgnoreCase))
                    {
                        target = Path.Combine(
                            RetroCore.Abstractions.Paths.RetroCorePaths.GetDeclaredMediaPath(
                                _session.Current.GetType(), all[i].MediaCategory),
                            path);
                        break;
                    }
                }
            }
            string absPath;
            try { absPath = Path.GetFullPath(target); }
            catch (Exception ex) { ctx.Output.WriteError("Bad path: " + ex.Message); return; }

            // The maker of the formatted kinds is handed in here: the machine packages do not know the disk formats.
            if (!mountable.CreateImage(slot, unitNum, chosen, absPath, ParseBoolOpt(vhd), RetroCore.Media.DiskFiles.BlankDiskImageMaker.Instance, out string? problem))
            {
                ctx.Output.WriteError("machine.newdisk: nothing created: " + problem + ".");
                return;
            }
            ctx.Output.WriteLine("machine.newdisk: created " + absPath + " ("
                + new FileInfo(absPath).Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + " bytes). Mount it with machine.mount.");
        }

        /// <summary>Unmount whatever is currently mounted on <paramref name="slot"/> / <paramref name="unit"/>.</summary>
        /// <param name="slot">Slot id (see <c>machine.slots</c>).</param>
        /// <param name="unit">Unit number within the slot (default 0).</param>
        /// <param name="keep">False: for this run only. Else the running settings note that the drive is empty.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("machine.unmount", Category = CommandCategories.Media, Description = "Unmount a storage slot on the attached machine.", RequiresMachineThread = true)]
        public void Unmount(
            [Arg(Name = "slot", Description = "Slot id — see machine.slots.")] string slot,
            [Opt(Name = "unit", Description = "Unit number within the slot (default 0).")] string unit,
            [Opt(Name = "keep", DefaultValue = true, Description = "false: the drive is empty for this run only. Default: that is noted in the machine's settings, and machine.setup.save keeps it for the next start.")] bool keep,
            ICommandContext ctx)
        {
            if (!_session.IsAttached || _session.Current is not IStorageMountable mountable)
            {
                ctx.Output.WriteError("No machine attached, or the attached machine doesn't expose storage slots.");
                return;
            }
            if (string.IsNullOrWhiteSpace(slot))
            {
                ctx.Output.WriteError("machine.unmount requires a <slot> argument.");
                return;
            }
            int unitNum = 0;
            if (!string.IsNullOrWhiteSpace(unit)
                && !int.TryParse(unit, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out unitNum))
            {
                ctx.Output.WriteError("--unit must be an integer. Got '" + unit + "'.");
                return;
            }
            bool ok = mountable.Unmount(slot, unitNum);
            ctx.Output.WriteLine(ok
                ? "Unmounted slot '" + slot + "' unit " + unitNum + "."
                : "Slot '" + slot + "' unit " + unitNum + " was not mounted — no change.");
            KeepDisk(keep, slot, unitNum, null, false, null, null);
        }

        // The disk goes into the running settings the way the window's mounts do, unless --keep false.
        // A program without saved settings has nowhere to note it.
        private void KeepDisk(bool keep, string slot, int unit, string? path, bool readOnly, string? deviceType, string? driveModel)
        {
            if (!keep) return;
            _savedSettings?.KeepDisk(_session.Current!, _session.CurrentEntry, slot, unit, path, readOnly, deviceType, driveModel);
        }

        private static string FormatExtensions(string[] exts)
        {
            if (exts == null || exts.Length == 0) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < exts.Length; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(exts[i]);
            }
            return sb.ToString();
        }

        private static bool ParseBoolOpt(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return false;
            string v = value.Trim();
            return v.Equals("true", StringComparison.OrdinalIgnoreCase)
                || v.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || v.Equals("1", StringComparison.Ordinal)
                || v.Equals("on", StringComparison.OrdinalIgnoreCase);
        }

        private static MachineCatalogueEntry? BuildEntryFromDll(string dllPath)
        {
            string abs;
            try { abs = Path.GetFullPath(dllPath); }
            catch { return null; }
            if (!File.Exists(abs)) return null;

            Assembly asm;
            try { asm = Assembly.LoadFrom(abs); }
            catch { return null; }

            // Find the first [Machine]-decorated, non-abstract type.
            Type[] types;
            try { types = asm.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = FilterNonNull(ex.Types ?? Array.Empty<Type?>()); }

            for (int i = 0; i < types.Length; i++)
            {
                Type t = types[i];
                if (t == null || t.IsAbstract || t.IsInterface) continue;
                object? attr = null;
                object[] all = t.GetCustomAttributes(inherit: false);
                for (int a = 0; a < all.Length; a++)
                {
                    if (all[a].GetType().FullName == "RetroCore.Abstractions.Machines.MachineAttribute")
                    {
                        attr = all[a];
                        break;
                    }
                }
                if (attr == null) continue;

                // Pull id / display name from the attribute via reflection (avoids a hard dep on Emulation.Abstractions from BuiltInCommands, but Emulation.Abstractions is already referenced — so this is defensive against attribute-version skew).
                string id = ReadAttrString(attr, "Id");
                string folderName = ReadAttrString(attr, "FolderName");
                string displayName = ReadAttrString(attr, "DisplayName");
                string windowTitle = ReadAttrString(attr, "WindowTitle");

                return new MachineCatalogueEntry
                {
                    Id = string.IsNullOrWhiteSpace(id) ? folderName : id,
                    DisplayName = string.IsNullOrWhiteSpace(displayName) ? windowTitle : displayName,
                    AssemblyPath = abs,
                    MachineTypeFullName = t.FullName ?? t.Name,
                    FilesPresent = true,
                };
            }
            return null;
        }

        private static string ReadAttrString(object attr, string propertyName)
        {
            PropertyInfo? p = attr.GetType().GetProperty(propertyName);
            if (p == null) return string.Empty;
            object? v = p.GetValue(attr);
            return v?.ToString() ?? string.Empty;
        }

        /// <summary>
        /// Puts a setup of a board in use before the board's machine is built, when one is named.
        /// </summary>
        /// <param name="entry">The board.</param>
        /// <param name="setup">The setup's name, or empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        /// <returns>False, with the error written, when the setup cannot be used.</returns>
        private bool UseSetup(MachineCatalogueEntry entry, string? setup, ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(setup)) return true;
            if (_savedSettings == null)
            {
                ctx.Output.WriteError("This program keeps no saved settings, so it has no setups; --setup cannot be used here.");
                return false;
            }
            if (!_savedSettings.UseSetup(entry, setup, false, out string? problem))
            {
                ctx.Output.WriteError(problem ?? "The setup '" + setup.Trim() + "' could not be used for " + entry.Id + ".");
                return false;
            }
            return true;
        }

        /// <summary>
        /// Puts the saved settings of the machine just attached in place (options, cards,
        /// printers, controllers, port connections, cartridge and disks), before its CPU runs, and
        /// says what the user should know (an image not on disk).
        /// </summary>
        /// <param name="ctx">Context.</param>
        private void ApplySavedSettings(ICommandContext ctx)
        {
            object? machine = _session.Current;
            if (_savedSettings == null || machine == null) return;
            List<string> notes = new List<string>();
            _savedSettings.ApplyToAttached(machine, _session.CurrentEntry, notes);
            // Each note is a problem the user must see (an image not on disk or not mounted, a refused option),
            // so it is written as an error: a start with no window prints only errors (2026-12-10: a Sun-3
            // whose disk another one was writing booted with an empty drive and no word about it).
            for (int i = 0; i < notes.Count; i++)
            {
                ctx.Output.WriteError(notes[i]);
            }
        }

        private void ApplyMachineArgs(object machine, string[] args, ICommandContext ctx)
        {
            // display-scaling, screens and toolbar-panel belong to the host, not to the machine's own code.
            if (machine is MachineBase based) based.ApplyGivenHostDisplayOptions(args);
            Type[] interfaces = machine.GetType().GetInterfaces();
            for (int i = 0; i < interfaces.Length; i++)
            {
                Type iface = interfaces[i];
                if (iface.Name != "IConfigurableMachine") continue;
                MethodInfo? m = iface.GetMethod("ConfigureFromArgs", new[] { typeof(string[]) });
                if (m == null) continue;
                try
                {
                    m.Invoke(machine, new object[] { args });
                    _savedSettings?.RememberGivenArguments(machine, args);
                }
                catch (TargetInvocationException ex) when (ex.InnerException != null)
                {
                    // Invoke wraps the machine's own error; the wrapper's message says nothing.
                    ReportConfigureFailed(machine, ex.InnerException.Message, ctx);
                }
                catch (Exception ex)
                {
                    ReportConfigureFailed(machine, ex.Message, ctx);
                }
                return;
            }
            ctx.Output.WriteLine("Note: machine does not implement IConfigurableMachine; --args were ignored.");
        }

        /// <summary>
        /// Says that a machine refused its options, where the command was given and in the emulator
        /// log (the log window and file), where it can be read later.
        /// </summary>
        /// <param name="machine">The machine.</param>
        /// <param name="message">The machine's own words.</param>
        /// <param name="ctx">The command's context.</param>
        private static void ReportConfigureFailed(object machine, string message, ICommandContext ctx)
        {
            ctx.Output.WriteError("ConfigureFromArgs failed: " + message);
            RetroCore.Common.Logger.Log("[" + machine.GetType().Name + "] ConfigureFromArgs failed: " + message,
                RetroCore.Common.Logger.LogLevel.Error);
        }

        private static string[] SplitArgs(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return Array.Empty<string>();
            List<string> parts = new List<string>();
            int i = 0;
            while (i < args.Length)
            {
                while (i < args.Length && char.IsWhiteSpace(args[i])) i++;
                if (i >= args.Length) break;

                int start = i;
                if (args[i] == '"')
                {
                    i++;
                    start = i;
                    while (i < args.Length && args[i] != '"') i++;
                    parts.Add(args.Substring(start, i - start));
                    if (i < args.Length) i++;
                }
                else
                {
                    while (i < args.Length && !char.IsWhiteSpace(args[i])) i++;
                    parts.Add(args.Substring(start, i - start));
                }
            }
            string[] result = new string[parts.Count];
            for (int j = 0; j < parts.Count; j++) result[j] = parts[j];
            return result;
        }

        private static string JoinTags(IReadOnlyList<string> tags)
        {
            if (tags == null || tags.Count == 0) return string.Empty;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < tags.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(tags[i]);
            }
            return sb.ToString();
        }

        private static Type[] FilterNonNull(Type?[] input)
        {
            int count = 0;
            for (int i = 0; i < input.Length; i++) if (input[i] != null) count++;
            Type[] result = new Type[count];
            int cursor = 0;
            for (int i = 0; i < input.Length; i++)
            {
                Type? t = input[i];
                if (t != null) result[cursor++] = t;
            }
            return result;
        }

        /// <summary>
        /// The sentence for a machine that keeps its own real time (<see cref="MachineBase.RunsAtHostSpeed"/>).
        /// </summary>
        /// <returns>The sentence with a leading space, or an empty text.</returns>
        private string DescribeOwnSpeed()
        {
            return _session.Current is MachineBase machine && machine.RunsAtHostSpeed
                ? " The machine's own setting is full speed: its CPU runs as fast as the host can and its clocks keep real time (times the percentage). Now: " + machine.HostSpeedMeter.Describe()
                    + " (" + machine.HostSpeedMeter.BusySeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s executing, "
                    + machine.HostSpeedMeter.WaitSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " s waiting since power-on)."
                : string.Empty;
        }

        /// <summary>
        /// Puts the speed into words: the setting, the machine's rated clock and the clock it is
        /// asked to run at.
        /// </summary>
        /// <param name="speed">The host's speed setting.</param>
        /// <returns>For example <c>Speed: 150 % - rated 1.000 MHz, running at 1.500 MHz.</c></returns>
        private string DescribeSpeed(IMachineSpeedControl speed)
        {
            // A machine that runs at host speed has no rated clock to show.
            bool hostSpeed = _session.Current is MachineBase machine && machine.RunsAtHostSpeed;
            double rated = hostSpeed ? 0.0 : speed.RatedClockHz;
            if (speed.IsFullSpeed)
            {
                return "Speed: full (as fast as the host can"
                    + (rated > 0.0 ? "; rated " + FormatMHz(rated) : string.Empty)
                    + "). Without full speed it would be " + speed.SpeedPercent + " %.";
            }

            if (hostSpeed) return "Speed: " + speed.SpeedPercent + " % of real time.";
            if (rated <= 0.0)
            {
                return "Speed: " + speed.SpeedPercent + " % (the machine declares no clock).";
            }

            return "Speed: " + speed.SpeedPercent + " % - rated " + FormatMHz(rated)
                + ", running at " + FormatMHz(rated * speed.SpeedPercent / 100.0) + ".";
        }

        /// <summary>
        /// Formats a clock in megahertz with three decimals.
        /// </summary>
        /// <param name="hz">The clock in hertz.</param>
        /// <returns>For example <c>1.023 MHz</c>.</returns>
        private static string FormatMHz(double hz)
        {
            return (hz / 1_000_000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " MHz";
        }
    }
}
