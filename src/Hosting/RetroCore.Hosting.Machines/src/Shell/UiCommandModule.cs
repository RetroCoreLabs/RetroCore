//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;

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
    [CommandModule(Name = "ui", Description = "The window: side panel, machine list, settings, theme.")]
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

        /// <summary>Print the window's state.</summary>
        /// <param name="ctx">Context.</param>
        [Command("ui.state", Description = "The window's state: side panel, chosen machine, grouping, theme, settings. Window app only.")]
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
