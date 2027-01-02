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
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// <c>ui.*</c>: what the user can do with the window, as commands (house UI style guide, section
    /// 13). The same in a start-up script, the console and MCP.
    /// </summary>
    /// <remarks>
    /// <c>ui.machines.list</c> works in every host; the others need a window
    /// (<see cref="IShellWindow"/>) and say so in a host without one.
    /// </remarks>
    [CommandModule(Name = "ui", Category = CommandCategories.Program, Description = "The window: side panel, machine list, settings, theme.")]
    public sealed class UiCommandModule
    {
        private const string NoWindow = "ui: this program has no window.";

        private readonly IMachineCatalogue _catalogue;

        /// <summary>
        /// Initializes a new instance of the <see cref="UiCommandModule"/> class.
        /// </summary>
        /// <param name="catalogue">The machines the program has.</param>
        public UiCommandModule(IMachineCatalogue catalogue)
        {
            _catalogue = catalogue;
        }

        /// <summary>Set the side panel.</summary>
        /// <param name="state">The state.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.sidepanel.set", Description = "Set the side panel: open, narrow (a strip of icons) or hidden. Window app only.")]
        public void SidePanelSet([Arg(Name = "state", Description = "open, narrow or hidden")] string state, ICommandContext ctx)
        {
            string word = (state ?? string.Empty).ToLowerInvariant();
            if (word != "open" && word != "narrow" && word != "hidden")
            {
                ctx.Output.WriteError("ui: the side panel is open, narrow or hidden, not '" + state + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.SetSidePanel(word));
        }

        /// <summary>Cycle the side panel.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.sidepanel.cycle", Description = "Move the side panel to its next state: open, narrow, hidden. Window app only.")]
        public void SidePanelCycle(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.CycleSidePanel());
        }

        /// <summary>Group the machine list.</summary>
        /// <param name="by">The grouping.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.group", Description = "Group the machine list by cpu, brand or az (alphabetical). Saved. Window app only; ui.machines.list takes the same words in retrocore-cli.")]
        public void MachinesGroup([Arg(Name = "by", Description = "cpu, brand or az")] string by, ICommandContext ctx)
        {
            if (!MachineList.TryParse(by, out MachineListGrouping grouping))
            {
                ctx.Output.WriteError("ui: the machine list is grouped by cpu, brand or az, not '" + by + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.SetGrouping(grouping));
        }

        /// <summary>Print the machine list.</summary>
        /// <param name="by">The grouping, or empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.list", Description = "Print the machine list as the window's side panel shows it: favourites, recent, all. 'ui.machines.list brand' groups by cpu, brand or az for this listing.")]
        public void MachinesList([Arg(Name = "by", Required = false, Description = "cpu, brand or az; empty for the grouping in use")] string? by, ICommandContext ctx)
        {
            IShellWindow? window = Window(ctx);
            MachineListGrouping grouping = window == null ? MachineListGrouping.Cpu : window.Grouping();
            if (!string.IsNullOrWhiteSpace(by) && !MachineList.TryParse(by, out grouping))
            {
                ctx.Output.WriteError("ui: the machine list is grouped by cpu, brand or az, not '" + by + "'.");
                return;
            }

            IReadOnlyList<MachineListRow> rows = MachineList.Build(
                _catalogue.Entries,
                window == null ? Array.Empty<string>() : window.Favourites(),
                window == null ? Array.Empty<string>() : window.Recent(),
                grouping);
            for (int i = 0; i < rows.Count; i++)
            {
                MachineListRow row = rows[i];
                if (row.Kind == MachineListRowKind.Machine)
                {
                    ctx.Output.WriteLine("    " + row.Text + " (" + row.Entry!.Id + ")");
                }
                else
                {
                    ctx.Output.WriteLine((row.Kind == MachineListRowKind.Group ? "  " : string.Empty) + row.Text);
                }
            }
        }

        /// <summary>Show a machine's description.</summary>
        /// <param name="id">The catalogue id.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.select", Description = "Choose a machine in the side panel: shows its description, starts nothing. Window app only (machine.info prints it in retrocore-cli).")]
        public void MachinesSelect([Arg(Name = "id", Description = "Catalogue id (see machine.list)")] string id, ICommandContext ctx)
        {
            if (Known(ctx, id, out string known)) Answer(ctx, Window(ctx)?.SelectMachine(known));
        }

        /// <summary>Start a machine.</summary>
        /// <param name="id">The catalogue id.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.start", Description = "The side panel's Start button: starts the machine, or brings it to the front when it already runs. Window app only (machine.start in retrocore-cli).")]
        public void MachinesStart([Arg(Name = "id", Description = "Catalogue id (see machine.list)")] string id, ICommandContext ctx)
        {
            if (Known(ctx, id, out string known)) Answer(ctx, Window(ctx)?.StartMachine(known));
        }

        /// <summary>Open the Settings tab.</summary>
        /// <param name="section">The section.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.settings.open", Description = "Open the Settings tab, at a section when one is named ('ui.settings.open About'). Window app only.")]
        public void SettingsOpen([Arg(Name = "section", Required = false, Description = "Section name; empty for the one shown last")] string? section, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.OpenSettings(section ?? string.Empty));
        }

        /// <summary>Save the Settings tab.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.settings.save", Description = "The Settings tab's Save button: stores every change made there. Nothing in Settings is stored before this. Window app only.")]
        public void SettingsSave(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.SaveSettings());
        }

        /// <summary>Cancel the Settings tab.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.settings.cancel", Description = "The Settings tab's Cancel button: throws away the changes made there since the last save. Window app only.")]
        public void SettingsCancel(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.CancelSettings());
        }

        /// <summary>Open the help window.</summary>
        /// <param name="id">The catalogue id.</param>
        /// <param name="chapter">The chapter.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.help.open", Description = "Open the help window: 'ui.help.open' for the machine that runs or is chosen, 'ui.help.open sun4m-lx install' for one chapter of a machine. Window app only (machine.help prints it in the console).")]
        public void HelpOpen(
            [Arg(Name = "id", Required = false, Description = "Catalogue id (see machine.list); empty for the machine that runs or is chosen")] string? id,
            [Arg(Name = "chapter", Required = false, Description = "about, start, media, install, login, network, problems or reference")] string? chapter,
            ICommandContext ctx)
        {
            string known = string.Empty;
            if (!string.IsNullOrWhiteSpace(id) && !Known(ctx, id, out known)) return;
            if (!string.IsNullOrWhiteSpace(chapter) && MachineHelpChapters.Find(chapter) == null)
            {
                ctx.Output.WriteError("ui: the help has no chapter '" + chapter + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.OpenHelp(known, chapter ?? string.Empty));
        }

        /// <summary>Open the window with the help of the commands.</summary>
        /// <param name="command">The command to show.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.help.commands", Description = "Open the window with the help of the commands: 'ui.help.commands' for the groups, 'ui.help.commands device.boot' for one command. Window app only (help prints it as text).")]
        public void HelpCommands(
            [Arg(Name = "command", Required = false, Description = "The command to show; empty for the groups")] string? command,
            ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.OpenCommandHelp((command ?? string.Empty).Trim()));
        }

        /// <summary>Close the help windows.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.help.close", Description = "Close the help windows: a machine's and the commands'. Window app only.")]
        public void HelpClose(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.CloseHelp());
        }

        /// <summary>Open the ROM window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.roms.open", Description = "Open the ROM window of the running machine, or bring it to the front: which ROMs it needs, which are missing, and a button that fetches a free one where one is known. Window app only (machine.rom and machine.rom.download in retrocore-cli).")]
        public void RomsOpen(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.OpenRomWindow());
        }

        /// <summary>Let the help open by itself, or not.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.help.atstart", Description = "'off' ticks the help window's box \"Do not show again\": no machine's help opens by itself at its first start. 'on' takes the tick away. Saved. Window app only.")]
        public void HelpAtStart([Arg(Name = "value", Description = "on or off")] string value, ICommandContext ctx)
        {
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("ui: 'ui.help.atstart' takes on or off, not '" + value + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.SetHelpAtStart(on));
        }

        /// <summary>Star a machine or take its star away.</summary>
        /// <param name="id">The catalogue id.</param>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.favourite", Description = "The machine row's menu: 'ui.machines.favourite c64 on' stars a machine, 'off' takes the star away. Saved. Window app only.")]
        public void MachinesFavourite(
            [Arg(Name = "id", Description = "Catalogue id (see machine.list)")] string id,
            [Arg(Name = "value", Description = "on or off")] string value,
            ICommandContext ctx)
        {
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("ui: a favourite is on or off, not '" + value + "'.");
                return;
            }

            if (Known(ctx, id, out string known)) Answer(ctx, Window(ctx)?.SetFavourite(known, on));
        }

        /// <summary>Print every machine's family.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.machines.kinds", Description = "Print each machine's family (home computer, personal computer, Mac, workstation, minicomputer, mainframe, terminal, games console, other machine), which picks its icon in the side panel. Both programs.")]
        public void MachinesKinds(ICommandContext ctx)
        {
            IReadOnlyList<MachineCatalogueEntry> entries = _catalogue.Entries;
            for (int i = 0; i < entries.Count; i++)
            {
                ctx.Output.WriteLine(entries[i].Id + ": " + MachineKinds.Label(MachineKinds.Of(entries[i])));
            }
        }

        /// <summary>List the open question windows.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.dialog.list", Description = "The question windows open now (for example 'Stop the machine and close?'), each with its buttons. Window app only.")]
        public void DialogList(ICommandContext ctx)
        {
            IShellWindow? window = Window(ctx);
            if (window == null)
            {
                ctx.Output.WriteError(NoWindow);
                return;
            }

            IReadOnlyList<string> lines = window.OpenDialogs();
            if (lines.Count == 0) ctx.Output.WriteLine("ui: no question window is open.");
            for (int i = 0; i < lines.Count; i++) ctx.Output.WriteLine(lines[i]);
        }

        /// <summary>Press a button of the open question window.</summary>
        /// <param name="words">The button's words.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The words take the rest of the line, so "Don't save" can be typed with or without quotes
        /// (one pair of surrounding quotes is taken off). Before 2026-12-04 only the first word was
        /// taken and an apostrophe split it, so an unquoted "Don't save" never reached the button.
        /// </remarks>
        [Command("ui.dialog.press", Description = "Press a button of the newest open question window by its words, as a person would: 'ui.dialog.press Cancel', 'ui.dialog.press Don't save' (quotes are allowed, not needed). Words that match no button are an error. Window app only.")]
        public void DialogPress([Arg(Name = "words", Description = "The words on the button", Rest = true)] string words, ICommandContext ctx)
        {
            IShellWindow? window = Window(ctx);
            if (window == null)
            {
                ctx.Output.WriteError(NoWindow);
                return;
            }

            words = Config.MachineArchiveCommandModule.Unquote(words) ?? string.Empty;
            string? answer = window.PressDialog(words, out bool pressed);
            if (!pressed)
            {
                ctx.Output.WriteError("ui: no open question window has a button '" + words + "'. 'ui.dialog.list' shows them.");
                return;
            }

            Answer(ctx, answer);
        }

        /// <summary>Set the theme.</summary>
        /// <param name="theme">The theme.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.theme.set", Description = "Set the theme and save it: a theme name such as Light, RetroDark, AmberCrt or HighContrast, or 'follow' to follow the operating system. Window app only.")]
        public void ThemeSet([Arg(Name = "theme", Description = "Theme name, or follow")] string theme, ICommandContext ctx)
        {
            IShellWindow? window = Window(ctx);
            string? answer = window?.SetTheme(theme);
            if (window != null && answer == null)
            {
                ctx.Output.WriteError("ui: there is no theme named '" + theme + "'.");
                return;
            }

            Answer(ctx, answer);
        }

        /// <summary>Switch coloured icons.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.icons.coloured", Description = "Coloured icons on or off. Saved. Window app only.")]
        public void IconsColoured([Arg(Name = "value", Description = "on or off")] string value, ICommandContext ctx)
        {
            bool on = string.Equals(value, "on", StringComparison.OrdinalIgnoreCase);
            if (!on && !string.Equals(value, "off", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("ui: coloured icons are on or off, not '" + value + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.SetColouredIcons(on));
        }

        /// <summary>Open the bus activity window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.open", Description = "Open the Bus Activity window, or bring it to the front. Window app only (bus.list and bus.read in retrocore-cli).")]
        public void BusOpen(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.BusActivity(BusActivityAction.Open, string.Empty));
        }

        /// <summary>Close the bus activity window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.close", Description = "Close the Bus Activity window. Window app only.")]
        public void BusClose(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.BusActivity(BusActivityAction.Close, string.Empty));
        }

        /// <summary>Select a bus in the bus activity window.</summary>
        /// <param name="bus">The bus.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.select", Description = "Select a bus in the Bus Activity window by its name or the id bus.list prints: ui.bus.select iec. Window app only.")]
        public void BusSelect([Arg(Name = "bus", Description = "The bus id or name", Rest = true)] string bus, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.BusActivity(BusActivityAction.Select, bus));
        }

        /// <summary>Choose the view of the bus activity window.</summary>
        /// <param name="view">The view.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.view", Description = "Choose what the Bus Activity window shows: activity (the selected bus), timeline (every bus that records, in order), story (transfers in words) or records (every single record). Window app only.")]
        public void BusView([Arg(Name = "view", Description = "activity, timeline, story or records")] string view, ICommandContext ctx)
        {
            BusActivityAction action;
            switch ((view ?? string.Empty).ToLowerInvariant())
            {
                case "activity": action = BusActivityAction.ShowSelectedBus; break;
                case "timeline": action = BusActivityAction.ShowTimeline; break;
                case "story": action = BusActivityAction.ShowStory; break;
                case "records": action = BusActivityAction.ShowRecords; break;
                default:
                    ctx.Output.WriteError("ui: the view is activity, timeline, story or records, not '" + view + "'.");
                    return;
            }

            Answer(ctx, Window(ctx)?.BusActivity(action, string.Empty));
        }

        /// <summary>Let the bus activity window stand still.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.freeze", Description = "Let the Bus Activity window stand still while the machine and the recording go on: ui.bus.freeze on, or off. Window app only.")]
        public void BusFreeze([Arg(Name = "value", Description = "on or off")] string value, ICommandContext ctx)
        {
            BusWord(BusActivityAction.Freeze, value, "on or off", BusFreezeWords, ctx);
        }

        /// <summary>Choose a transfer in the bus activity window.</summary>
        /// <param name="which">Which one.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.transfer", Description = "Choose a transfer on the page in front of the Bus Activity window by its number, or 'newest' to follow the newest: ui.bus.transfer 3. Window app only (bus.transfer prints it).")]
        public void BusTransferChoose([Arg(Name = "which", Description = "The number, or newest")] string which, ICommandContext ctx)
        {
            if (!TryTransferNumber(which, ctx, out int number)) return;
            Answer(ctx, Window(ctx)?.BusActivity(BusActivityAction.Transfer, number.ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>Go to the next transfer that went wrong.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.problem", Description = "Go to the next transfer that went wrong on the page in front of the Bus Activity window (F8 there). Window app only.")]
        public void BusProblem(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.BusActivity(BusActivityAction.NextProblem, string.Empty));
        }

        /// <summary>Choose which part of the chosen transfer is shown.</summary>
        /// <param name="part">The part.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.detail", Description = "Show a part of the chosen transfer in the Bus Activity window: steps, bytes, records or lines; off closes it. Window app only.")]
        public void BusDetail([Arg(Name = "part", Description = "steps, bytes, records, lines or off")] string part, ICommandContext ctx)
        {
            BusWord(BusActivityAction.Detail, part, "steps, bytes, records, lines or off", BusDetailWords, ctx);
        }

        /// <summary>Move the time line of the bus activity window.</summary>
        /// <param name="what">What to do.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.time", Description = "Move the time line of the Bus Activity window: whole, transfer (the chosen one across the width), now (go along with the machine), in or out. Window app only.")]
        public void BusTime([Arg(Name = "what", Description = "whole, transfer, now, in or out")] string what, ICommandContext ctx)
        {
            BusWord(BusActivityAction.Time, what, "whole, transfer, now, in or out", BusTimeWords, ctx);
        }

        /// <summary>Choose which transfers the page in front shows.</summary>
        /// <param name="device">The device.</param>
        /// <param name="errors">Only those that went wrong.</param>
        /// <param name="find">Words in the line.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.show", Description = "Choose which transfers the page in front of the Bus Activity window shows: ui.bus.show --device 3 --errors --find READ. An option that is left out means all. Window app only.")]
        public void BusShow(
            [Opt(Name = "device", Description = "Only this device; -1 for all.", DefaultValue = -1)] int device,
            [Opt(Name = "errors", Description = "Only transfers that went wrong.")] bool errors,
            [Opt(Name = "find", Description = "Only lines with these words.", DefaultValue = "")] string find,
            ICommandContext ctx)
        {
            if (device < BusTransferFilter.Every)
            {
                ctx.Output.WriteError("ui: a device is a number from 0, or -1 for all.");
                return;
            }

            Answer(ctx, Window(ctx)?.ShowBusTransfers(new BusTransferFilter(device, BusTransferFilter.Every, errors), find ?? string.Empty));
        }

        /// <summary>Show the records, or the story, of the page in front through a filter.</summary>
        /// <param name="terms">The filter.</param>
        /// <param name="story">Filter the story, not the records.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.bus.filter", Description = "Filter what the page in front of the Bus Activity window shows: ui.bus.filter kind:bytes -command:unlisten. The page goes to its list of records. The terms are the filter words of the bus (bus.fields <bus> lists them); a minus sign in front hides; no terms shows everything again. --story filters the story instead, one line for each piece of work, in words that are the same on every bus: ui.bus.filter --story device:8 -result:ok (device:, channel:, result:ok,failed,note,going, bytes:, block:, text:\"words\"). Nothing changes in what the bus records (that is bus.filter). 'ui.state' tells the filter in use, and why one was refused. Window app only.")]
        public void BusFilter(
            [Arg(Name = "terms", Description = "The filter, e.g. kind:bytes -command:unlisten. Omit to show everything.", Rest = true)] string terms,
            [Opt(Name = "story", Description = "Filter the story (the transfers), not the records.")] bool story,
            ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.FilterBusLists((terms ?? string.Empty).Trim(), story));
        }

        /// <summary>Open the debugger window, or bring it to the front.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.open", Description = "Open the debugger window, or bring it to the front. Window app only.")]
        public void DebuggerOpen(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Open, string.Empty));
        }

        /// <summary>Close the debugger window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.close", Description = "Close the debugger window. Window app only.")]
        public void DebuggerClose(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Close, string.Empty));
        }

        /// <summary>Bring a panel of the debugger window to the front, also one that was closed.</summary>
        /// <param name="panel">Source, Disassembly, Memory, Symbols, Location, Modules, Console, DapLog, Memory.Full, Terminal, Variables, Watch, DebugStatus, Stack, Threads, Breakpoints or CpuTrace.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.panel", Description = "Bring a panel of the debugger window to the front, also one that was closed: ui.debugger.panel Breakpoints. Window app only.")]
        public void DebuggerPanel([Arg(Name = "panel", Description = "Source, Disassembly, Memory, Symbols, Location, Modules, Console, DapLog, Memory.Full, Terminal, Variables, Watch, DebugStatus, Stack, Threads, Breakpoints or CpuTrace")] string panel, ICommandContext ctx)
        {
            DebuggerWord(DebuggerWindowAction.Panel, panel, DebuggerPanels, ctx);
        }

        /// <summary>Choose a layout of the debugger window.</summary>
        /// <param name="layout">source, disasm, memory, triage or the name of a saved layout.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.layout", Description = "Choose a layout of the debugger window: one of the four, or the name of a saved one. Window app only.")]
        public void DebuggerLayout([Arg(Name = "layout", Description = "source, disasm, memory, triage or the name of a saved layout", Rest = true)] string layout, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Layout, layout));
        }

        /// <summary>Press a button of the debugger window's toolbar.</summary>
        /// <param name="what">continue, break, over, in, out or back.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.run", Description = "Press a button of the debugger window's toolbar: ui.debugger.run over. Window app only.")]
        public void DebuggerRun([Arg(Name = "what", Description = "continue, break, over, in, out or back")] string what, ICommandContext ctx)
        {
            DebuggerWord(DebuggerWindowAction.Run, what, DebuggerRunWords, ctx);
        }

        /// <summary>Let the debugger window look at a machine in another program.</summary>
        /// <param name="place">computer:port, pipe:name or socket:path.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.connect", Description = "Let the debugger window look at a machine in another program: ui.debugger.connect localhost:4712. Window app only.")]
        public void DebuggerConnect([Arg(Name = "place", Description = "computer:port, pipe:name or socket:path", Rest = true)] string place, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Connect, place));
        }

        /// <summary>Let the debugger window look at the machine of this program again.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.attach", Description = "Let the debugger window look at the machine of this program again. Window app only.")]
        public void DebuggerAttach(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Attach, string.Empty));
        }

        /// <summary>Start a program file in the machine the debugger window looks at.</summary>
        /// <param name="program">The file.</param>
        /// <param name="stop">Whether to load it and stand still.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.launch", Description = "Start a program file in the machine the debugger window looks at: ui.debugger.launch game.prg --stop. Window app only.")]
        public void DebuggerLaunch(
            [Arg(Name = "program", Description = "The program's file")] string program,
            [Opt(Name = "stop", Description = "Load it and stand still.")] bool stop,
            ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(stop ? DebuggerWindowAction.LaunchStopped : DebuggerWindowAction.Launch, program));
        }

        /// <summary>Let the debugger window leave the machine, which runs on.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.disconnect", Description = "Let the debugger window leave the machine, which runs on. Window app only.")]
        public void DebuggerDisconnect(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Disconnect, string.Empty));
        }

        /// <summary>Press Enable or Disable in the CPU Trace panel of the debugger window.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.trace", Description = "Press Enable or Disable in the CPU Trace panel of the debugger window. Window app only.")]
        public void DebuggerTrace([Arg(Name = "value", Description = "on or off")] string value, ICommandContext ctx)
        {
            DebuggerWord(DebuggerWindowAction.Trace, value, DebuggerOnOff, ctx);
        }

        /// <summary>Add a line to the Watch panel of the debugger window.</summary>
        /// <param name="expression">A register, memory as *0x400, or a sum.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.watch", Description = "Add a line to the Watch panel of the debugger window: ui.debugger.watch *0x400. Window app only.")]
        public void DebuggerWatch([Arg(Name = "expression", Description = "A register, memory as *0x400, or a sum", Rest = true)] string expression, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Watch, expression));
        }

        /// <summary>Take a line out of the Watch panel of the debugger window.</summary>
        /// <param name="expression">The line as it was added, or all.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.unwatch", Description = "Take a line out of the Watch panel of the debugger window. Window app only.")]
        public void DebuggerUnwatch([Arg(Name = "expression", Description = "The line as it was added, or all", Rest = true)] string expression, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Unwatch, expression));
        }

        /// <summary>Work out an expression in the Console panel of the debugger window.</summary>
        /// <param name="expression">A register, a number, memory as [0x400], or a sum.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.eval", Description = "Work out an expression in the Console panel of the debugger window. Window app only.")]
        public void DebuggerEval([Arg(Name = "expression", Description = "A register, a number, memory as [0x400], or a sum", Rest = true)] string expression, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Evaluate, expression));
        }

        /// <summary>Show memory from an address in the debugger window.</summary>
        /// <param name="address">The address, hexadecimal.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.memory", Description = "Show memory from an address in the debugger window: ui.debugger.memory 0400. Window app only.")]
        public void DebuggerMemory([Arg(Name = "address", Description = "The address, hexadecimal", Rest = true)] string address, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Memory, address));
        }

        /// <summary>Start or stop showing the machine's serial console in the debugger window.</summary>
        /// <param name="value">on or off.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.terminal", Description = "Start or stop showing the machine's serial console in the debugger window. Window app only.")]
        public void DebuggerTerminal([Arg(Name = "value", Description = "on or off")] string value, ICommandContext ctx)
        {
            DebuggerWord(DebuggerWindowAction.Terminal, value, DebuggerOnOff, ctx);
        }

        /// <summary>Type a line at the machine's serial console from the debugger window.</summary>
        /// <param name="text">The line.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.debugger.type", Description = "Type a line at the machine's serial console from the debugger window. Window app only.")]
        public void DebuggerType([Arg(Name = "text", Description = "The line", Rest = true)] string text, ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.Debugger(DebuggerWindowAction.Type, text));
        }

        /// <summary>Open the IEC bus window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.open", Description = "Open the page of the IEC bus (transfers, lines and bytes of the serial bus) in the Bus Activity window, or bring it to the front. Window app only (bus.transfers iec in retrocore-cli).")]
        public void IecOpen(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.IecBus(IecBusAction.Open, 0));
        }

        /// <summary>Close the IEC bus window.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.close", Description = "Close the Bus Activity window, where the page of the IEC bus is. Window app only.")]
        public void IecClose(ICommandContext ctx)
        {
            Answer(ctx, Window(ctx)?.IecBus(IecBusAction.Close, 0));
        }

        /// <summary>Choose a transfer in the IEC bus window.</summary>
        /// <param name="which">Which one.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.transfer", Description = "Choose a transfer of the IEC bus in the Bus Activity window by its number, or 'newest' to follow the newest: ui.iec.transfer 3. Window app only (bus.transfer iec 3 prints it).")]
        public void IecTransfer([Arg(Name = "which", Description = "The number, or newest")] string which, ICommandContext ctx)
        {
            if (!TryTransferNumber(which, ctx, out int number)) return;
            Answer(ctx, Window(ctx)?.IecBus(IecBusAction.Choose, number));
        }

        /// <summary>Choose which transfers the IEC bus window shows.</summary>
        /// <param name="device">The device.</param>
        /// <param name="channel">The channel.</param>
        /// <param name="errors">Only those that went wrong.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.show", Description = "Choose which transfers of the IEC bus the Bus Activity window shows: ui.iec.show --device 8 --channel 0 --errors. An option that is left out means all. Window app only.")]
        public void IecShow(
            [Opt(Name = "device", Description = "Only this device, 0 to 30; -1 for all.", DefaultValue = -1)] int device,
            [Opt(Name = "channel", Description = "Only this channel, 0 to 15; -1 for all.", DefaultValue = -1)] int channel,
            [Opt(Name = "errors", Description = "Only transfers that went wrong.")] bool errors,
            ICommandContext ctx)
        {
            if (device < BusTransferFilter.Every || device > 30 || channel < BusTransferFilter.Every || channel > 15)
            {
                ctx.Output.WriteError("ui: a device is 0 to 30 and a channel 0 to 15.");
                return;
            }

            Answer(ctx, Window(ctx)?.ShowTransfers(new BusTransferFilter(device, channel, errors)));
        }

        /// <summary>Choose which bytes the IEC bus window shows.</summary>
        /// <param name="kind">The kind.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.bytes", Description = "Choose which bytes of the chosen transfer of the IEC bus the Bus Activity window shows: data or commands. Window app only.")]
        public void IecBytes([Arg(Name = "kind", Description = "data or commands")] string kind, ICommandContext ctx)
        {
            bool commands = string.Equals(kind, "commands", StringComparison.OrdinalIgnoreCase);
            if (!commands && !string.Equals(kind, "data", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Output.WriteError("ui: the bytes are data or commands, not '" + kind + "'.");
                return;
            }

            Answer(ctx, Window(ctx)?.IecBus(commands ? IecBusAction.ShowCommands : IecBusAction.ShowData, 0));
        }

        /// <summary>Move or zoom the lines in the IEC bus window.</summary>
        /// <param name="what">What to do.</param>
        /// <param name="ctx">Context.</param>
        [Command("ui.iec.lines", Description = "The picture of the lines of the IEC bus in the Bus Activity window: in or out zooms, earlier or later shows the next part of a transfer too long for one picture. Window app only (bus.lines iec prints the lines now).")]
        public void IecLines([Arg(Name = "what", Description = "in, out, earlier or later")] string what, ICommandContext ctx)
        {
            IecBusAction action;
            switch ((what ?? string.Empty).ToLowerInvariant())
            {
                case "in": action = IecBusAction.ZoomIn; break;
                case "out": action = IecBusAction.ZoomOut; break;
                case "earlier": action = IecBusAction.Earlier; break;
                case "later": action = IecBusAction.Later; break;
                default:
                    ctx.Output.WriteError("ui: the lines take in, out, earlier or later, not '" + what + "'.");
                    return;
            }

            Answer(ctx, Window(ctx)?.IecBus(action, 0));
        }

        /// <summary>Print the window's state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.state", Description = "The window's state: side panel, chosen machine, grouping, theme, settings, and what the bus windows show. Window app only.")]
        public void State(ICommandContext ctx)
        {
            IShellWindow? window = Window(ctx);
            if (window == null)
            {
                ctx.Output.WriteError(NoWindow);
                return;
            }

            IReadOnlyList<string> lines = window.State();
            for (int i = 0; i < lines.Count; i++) ctx.Output.WriteLine(lines[i]);
        }

        private static readonly string[] DebuggerRunWords = { "continue", "break", "over", "in", "out", "back" };
        private static readonly string[] DebuggerOnOff = { "on", "off" };
        private static readonly string[] DebuggerPanels =
        {
            "Source", "Disassembly", "Memory", "Symbols", "Location", "Modules", "Console", "DapLog", "Memory.Full", "Terminal",
            "Variables", "Watch", "DebugStatus", "Stack", "Threads", "Breakpoints", "CpuTrace",
        };
        private static readonly string[] BusFreezeWords = { "on", "off" };
        private static readonly string[] BusDetailWords = { "steps", "bytes", "records", "lines", "off" };
        private static readonly string[] BusTimeWords = { "whole", "transfer", "now", "in", "out" };

        // An action of the debugger window that takes one of a few words.
        private static void DebuggerWord(DebuggerWindowAction action, string word, string[] words, ICommandContext ctx)
        {
            for (int i = 0; i < words.Length; i++)
            {
                if (!string.Equals(words[i], word, StringComparison.OrdinalIgnoreCase)) continue;
                Answer(ctx, Window(ctx)?.Debugger(action, words[i]));
                return;
            }
            ctx.Output.WriteError("ui: this takes " + string.Join(", ", words) + ", not '" + word + "'.");
        }

        // A bus action that takes one of a few words.
        private static void BusWord(BusActivityAction action, string word, string allowed, string[] words, ICommandContext ctx)
        {
            for (int i = 0; i < words.Length; i++)
            {
                if (!string.Equals(words[i], word, StringComparison.OrdinalIgnoreCase)) continue;
                Answer(ctx, Window(ctx)?.BusActivity(action, words[i]));
                return;
            }
            ctx.Output.WriteError("ui: this takes " + allowed + ", not '" + word + "'.");
        }

        // The number of a transfer, 0 for the newest.
        private static bool TryTransferNumber(string which, ICommandContext ctx, out int number)
        {
            number = 0;
            if (string.Equals(which, "newest", StringComparison.OrdinalIgnoreCase)) return true;
            if (int.TryParse(which, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0) return true;
            ctx.Output.WriteError("ui: a transfer is a number from 1, or newest, not '" + which + "'.");
            return false;
        }

        /// <summary>The host's window, or null.</summary>
        /// <param name="ctx">Context.</param>
        /// <returns>The window.</returns>
        private static IShellWindow? Window(ICommandContext ctx)
        {
            return (ctx.Services?.GetService(typeof(ShellWindowSource)) as ShellWindowSource)?.Window;
        }

        /// <summary>Writes the answer line, or that there is no window.</summary>
        /// <param name="ctx">Context.</param>
        /// <param name="answer">The answer.</param>
        private static void Answer(ICommandContext ctx, string? answer)
        {
            if (answer == null) ctx.Output.WriteError(NoWindow);
            else ctx.Output.WriteLine(answer);
        }

        /// <summary>Checks a machine id against the catalogue.</summary>
        /// <param name="ctx">Context.</param>
        /// <param name="id">The id typed.</param>
        /// <param name="known">The catalogue's spelling of it.</param>
        /// <returns>True when there is such a machine.</returns>
        private bool Known(ICommandContext ctx, string id, out string known)
        {
            MachineCatalogueEntry? entry = _catalogue.FindById(id);
            known = entry?.Id ?? string.Empty;
            if (entry != null) return true;
            ctx.Output.WriteError("ui: no machine with id '" + id + "'. 'machine.list' shows them.");
            return false;
        }
    }
}
