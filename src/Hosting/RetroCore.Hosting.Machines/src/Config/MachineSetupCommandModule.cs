//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Machines;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The <c>machine.setup.*</c> commands: list, show, load, save, save as, rename and delete the
    /// setups of the selected machine's board, from the command line, a startup script or MCP, and
    /// <c>machine.option</c>, which shows and changes the options a setup holds.
    /// </summary>
    /// <remarks>
    /// <para>A setup is a saved, named version of one board: options, cards, ports, printers,
    /// controllers, disks and its own BIOS settings (see
    /// <c>src/docs/architecture/machine-setups-design.md</c>). A setup name is unique only
    /// within its board, so every command works on the board of the selected machine, running or
    /// powered off. The Setups tab of the desktop app's settings window does the same work on the
    /// same files.</para>
    /// <para>Load works as the Setups tab does: it puts the setup in use, and the machine gets it
    /// when it is built again. <c>machine.setup.load NAME --restart</c> does that at once
    /// (<c>machine.poweroff</c>, then <c>machine.poweron</c> when it was running).</para>
    /// <para>Registered by the bootstrap when the host keeps saved settings
    /// (<see cref="MachineStartSettings"/> in its services); a host without them has no
    /// <c>machine.setup.*</c> commands.</para>
    /// </remarks>
    [CommandModule(Name = "setup", Category = CommandCategories.Machine, Description = "Machine setups: saved, named versions of a board (settings, disks, BIOS settings).")]
    public sealed class MachineSetupCommandModule
    {
        /// <summary>The host's machine session: the selected machine names the board.</summary>
        private readonly IMachineSession _session;

        /// <summary>The host's saved settings and the start path that applies them.</summary>
        private readonly MachineStartSettings _settings;

        /// <summary>Runs <c>machine.poweroff</c> and <c>machine.poweron</c> for <c>--restart</c>, the same commands a user types.</summary>
        private readonly ICommandDispatcher _dispatcher;
        /// <summary>Said when no machine is selected.</summary>
        private const string NoMachine = "No machine selected. Start one first (machine.start <board>, or machine.create <board>).";

        /// <summary>Said when the host keeps no saved settings.</summary>
        private const string NoSettings = "This program keeps no saved settings, so it has no setups.";
        /// <summary>
        /// Creates the module.
        /// </summary>
        /// <param name="session">The host's machine session.</param>
        /// <param name="settings">The host's saved settings.</param>
        /// <param name="dispatcher">The host's command dispatcher.</param>
        public MachineSetupCommandModule(IMachineSession session, MachineStartSettings settings, ICommandDispatcher dispatcher)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        }


        /// <summary>
        /// Lists the setups of the selected machine's board.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.list", Description = "List the setups of the selected machine's board: * marks the one in use; a setup naming a disk image that is not on disk says so.")]
        public void List(ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            List<MachineSetupInfo> setups = store.Setups.List(key);
            ctx.Output.WriteLine("Setups of " + key.MachineId + ":");
            for (int i = 0; i < setups.Count; i++)
            {
                MachineSetupInfo s = setups[i];
                string line = (s.IsCurrent ? "* " : "  ") + s.Name;
                if (s.IsCurrent && store.HasUnsavedChanges(key)) line += "   (changes not saved)";
                if (s.MissingImages.Count > 0) line += "   image missing: " + System.IO.Path.GetFileName(s.MissingImages[0]);
                ctx.Output.WriteLine(line);
            }
        }

        /// <summary>
        /// Shows what a setup holds.
        /// </summary>
        /// <param name="name">The setup; empty for the one in use.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.show", Description = "Show what a setup of the selected board holds (description, BIOS ROM, options, disks). No name shows the one in use.")]
        public void Show(
            [Arg(Name = "name", Description = "The setup's name, as machine.setup.list shows it. Omit for the setup in use.", Required = false)] string name,
            ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            string wanted = string.IsNullOrWhiteSpace(name) ? store.CurrentSetupName(key) : name.Trim();
            MachineConfig? config = store.Setups.ReadSetup(key, wanted);
            if (config == null)
            {
                ctx.Output.WriteError(MachineStartSettings.NoSuchSetup(store, key, wanted));
                return;
            }
            ctx.Output.WriteLine("Setup '" + (config.Name ?? wanted) + "' of " + key.MachineId
                + (string.Equals(store.CurrentSetupName(key), wanted, StringComparison.OrdinalIgnoreCase) ? " (in use)" : string.Empty) + ":");
            if (!string.IsNullOrWhiteSpace(config.Description)) ctx.Output.WriteLine("  " + config.Description);
            if (config.Roms != null)
            {
                Dictionary<string, string>.Enumerator roms = config.Roms.GetEnumerator();
                while (roms.MoveNext()) ctx.Output.WriteLine("  ROM " + roms.Current.Key + ": " + roms.Current.Value);
            }
            if (config.Options != null)
            {
                Dictionary<string, string>.Enumerator options = config.Options.GetEnumerator();
                while (options.MoveNext()) ctx.Output.WriteLine("  " + options.Current.Key + " = " + options.Current.Value);
            }
            if (!string.IsNullOrEmpty(config.Cartridge)) ctx.Output.WriteLine("  cartridge: " + config.Cartridge);
            MountedImage[]? disks = config.Storage?.Disks;
            if (disks == null || disks.Length == 0)
            {
                ctx.Output.WriteLine("  no disks");
                return;
            }
            for (int i = 0; i < disks.Length; i++)
            {
                MountedImage d = disks[i];
                bool there = System.IO.File.Exists(d.Path) || System.IO.Directory.Exists(d.Path);
                ctx.Output.WriteLine("  " + d.SlotId + ":" + d.Unit + "  " + d.Path + (d.ReadOnly ? "  (read-only)" : string.Empty)
                    + (there ? string.Empty : "  NOT FOUND - the drive stays empty"));
            }
        }

        /// <summary>
        /// Puts a setup in use for the selected machine's board.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <param name="restart">Build the machine again with it at once.</param>
        /// <param name="discard">Throw away changes to the setup in use that are not saved.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.load", Description = "Put a setup of the selected board in use. Like the Setups tab, the machine gets it when it is built again: add --restart, or run machine.poweroff then machine.poweron. Refused while the setup in use has changes not saved, unless --discard; BIOS settings are saved by themselves and never refuse it.")]
        public void Load(
            [Arg(Name = "name", Description = "The setup's name, as machine.setup.list shows it.", Required = true)] string name,
            [Opt(Name = "restart", Description = "Build the machine again with the setup now and power it on (machine.poweroff, then machine.poweron), also when it was powered off.")] bool restart,
            [Opt(Name = "discard", Description = "Throw away changes to the setup in use that are not saved.")] bool discard,
            ICommandContext ctx)
        {
            MachineCatalogueEntry? entry = _session.CurrentEntry;
            if (entry == null || _settings.Store == null)
            {
                ctx.Output.WriteError(entry == null ? NoMachine : NoSettings);
                return;
            }
            if (!_settings.UseSetup(entry, name, discard, out string? problem))
            {
                ctx.Output.WriteError(problem ?? "The setup could not be put in use.");
                return;
            }
            ctx.Output.WriteLine("Setup '" + name.Trim() + "' is now in use for " + entry.Id + ".");
            if (!restart)
            {
                ctx.Output.WriteLine("The machine gets it when it is built again: machine.poweroff, then machine.poweron (or machine.setup.load \"" + name.Trim() + "\" --restart).");
                return;
            }
            // Like the desktop app's Save + reboot: the machine runs with the setup afterwards,
            // also when it was powered off before (TODO item 17, 2026-11-22).
            ICommandResult off = _dispatcher.InvokeText("machine.poweroff", ctx);
            if (off.Success) _dispatcher.InvokeText("machine.poweron", ctx);
        }

        /// <summary>
        /// Shows the options of the selected machine, or gives one a new value.
        /// </summary>
        /// <param name="name">The option; empty lists them all.</param>
        /// <param name="value">The new value; empty shows the option.</param>
        /// <param name="restart">Build the machine again with it at once.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.option", Description = "Show the options of the selected machine, or change one: machine.option NAME VALUE. The change is in the running settings; machine.setup.save keeps it. The machine gets it when it is built again (add --restart), or at once for an option that needs no restart.")]
        public void Option(
            [Arg(Name = "name", Description = "The option. Omit to list every option with its value.", Required = false)] string name,
            [Arg(Name = "value", Description = "The new value. Omit to show the option and what it can be.", Required = false)] string value,
            [Opt(Name = "restart", Description = "Build the machine again with the new value now and power it on (machine.poweroff, then machine.poweron), also when it was powered off.")] bool restart,
            ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            if (_session.Current is not MachineBase machine)
            {
                ctx.Output.WriteError(NoMachine);
                return;
            }
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machine.GetType());
            if (string.IsNullOrWhiteSpace(name))
            {
                ListOptions(ctx, options, _settings.RunningOptions(_session.Current, store, key, out List<string> _), key);
                return;
            }
            MachineOptionDescriptor? option = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Name, name.Trim(), StringComparison.OrdinalIgnoreCase)) option = options[i];
            }
            if (option == null)
            {
                ctx.Output.WriteError(key.MachineId + " has no option '" + name.Trim() + "'. machine.option lists them.");
                return;
            }
            if (string.IsNullOrWhiteSpace(value))
            {
                if (restart) ctx.Output.WriteError("Give the new value too: machine.option " + option.Name + " VALUE --restart.");
                else ShowOption(ctx, option, _settings.RunningOptions(_session.Current, store, key, out List<string> _));
                return;
            }
            SetOption(ctx, store, key, machine, option, value.Trim(), restart);
        }

        /// <summary>
        /// Saves the running settings and BIOS settings into the setup in use.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.save", Description = "Save the selected board's running settings, with the options given at the start, the network and the printer settings it runs with, into the setup in use (the Setups tab's Save over on the setup in use). BIOS settings are saved by themselves.")]
        public void Save(ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            _settings.FlushRunningNvram();
            List<string> taken = _settings.TakeRunning(_session.Current, store, key);
            if (store.SaveSetup(key, out string? problem))
            {
                ctx.Output.WriteLine("Saved into setup '" + store.CurrentSetupName(key) + "' of " + key.MachineId + ".");
                WriteTaken(ctx, taken);
            }
            else
            {
                ctx.Output.WriteError(problem ?? "The setup could not be saved.");
            }
        }

        /// <summary>
        /// Saves the running settings and BIOS settings as a new setup, and puts it in use.
        /// </summary>
        /// <param name="name">The new setup's name.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.saveas", Description = "Save the selected board's running settings, with the options given at the start, the network and the printer settings it runs with, and BIOS settings as a new setup, which is then the one in use.")]
        public void SaveAs(
            [Arg(Name = "name", Description = "The new setup's name (unique for this board).", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            _settings.FlushRunningNvram();
            List<string> taken = _settings.TakeRunning(_session.Current, store, key);
            if (store.SaveSetupAs(key, name, out string? problem))
            {
                ctx.Output.WriteLine("Saved as the new setup '" + name.Trim() + "' of " + key.MachineId + ", now in use.");
                WriteTaken(ctx, taken);
            }
            else
            {
                ctx.Output.WriteError(problem ?? "The setup could not be saved.");
            }
        }

        /// <summary>
        /// Renames a setup.
        /// </summary>
        /// <param name="oldName">The setup's name now.</param>
        /// <param name="newName">The new name.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.rename", Description = "Rename a setup of the selected board.")]
        public void Rename(
            [Arg(Name = "old", Description = "The setup's name now.", Required = true)] string oldName,
            [Arg(Name = "new", Description = "The new name (unique for this board).", Required = true)] string newName,
            ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            if (store.Setups.Rename(key, oldName, newName, out string? problem))
            {
                ctx.Output.WriteLine("Renamed '" + oldName.Trim() + "' to '" + newName.Trim() + "'.");
            }
            else
            {
                ctx.Output.WriteError(problem ?? "The setup could not be renamed.");
            }
        }

        /// <summary>
        /// Deletes a setup's folder; disk images are never touched.
        /// </summary>
        /// <param name="name">The setup's name.</param>
        /// <param name="ctx">Context.</param>
        [Command("machine.setup.delete", Description = "Delete a setup of the selected board (its folder with its settings and BIOS settings; disk images are never touched). The setup in use cannot be deleted. Cannot be undone.")]
        public void Delete(
            [Arg(Name = "name", Description = "The setup's name, as machine.setup.list shows it.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!TryBoard(ctx, out MachineConfigStore store, out MachineConfigKey key)) return;
            if (store.Setups.Delete(key, name, out string? problem))
            {
                ctx.Output.WriteLine("Deleted the setup '" + name.Trim() + "' of " + key.MachineId + ".");
            }
            else
            {
                ctx.Output.WriteError(problem ?? "The setup could not be deleted.");
            }
        }


        // Says what a save took from the running machine, and what it could not take.
        private void WriteTaken(ICommandContext ctx, List<string> taken)
        {
            for (int i = 0; i < taken.Count; i++) ctx.Output.WriteLine("  " + taken[i]);
            if (_session.Current == null) return;
            IReadOnlyList<string> others = _settings.GivenWithoutAnOption(_session.Current);
            for (int i = 0; i < others.Count; i++)
            {
                ctx.Output.WriteLine("  Not saved: " + others[i] + " (not an option of this machine; machine.option lists them)");
            }
        }

        private static void ListOptions(ICommandContext ctx, IReadOnlyList<MachineOptionDescriptor> options, Dictionary<string, string> values, MachineConfigKey key)
        {
            if (options.Count == 0)
            {
                ctx.Output.WriteLine(key.MachineId + " has no options.");
                return;
            }
            ctx.Output.WriteLine("Options of " + key.MachineId + " (machine.option NAME shows what one can be):");
            for (int i = 0; i < options.Count; i++) ctx.Output.WriteLine("  " + options[i].Name + " = " + ValueText(options[i], values));
        }

        private static void ShowOption(ICommandContext ctx, MachineOptionDescriptor option, Dictionary<string, string> values)
        {
            ctx.Output.WriteLine(option.Name + " = " + ValueText(option, values));
            if (option.Description.Length > 0) ctx.Output.WriteLine("  " + option.Description);
            if (option.Default.Length > 0) ctx.Output.WriteLine("  Default: " + option.Default);
            for (int i = 0; i < option.Values.Count; i++)
            {
                string meaning = i < option.ValueDescriptions.Count ? option.ValueDescriptions[i] : string.Empty;
                ctx.Output.WriteLine("  " + option.Values[i] + (meaning.Length > 0 ? "  " + meaning : string.Empty));
            }
        }

        // The value an option has: the one in the settings, or the default, which the settings leave out.
        private static string ValueText(MachineOptionDescriptor option, Dictionary<string, string> values)
        {
            if (values.TryGetValue(option.Name, out string? value) && value.Length > 0)
            {
                return value.Replace(MachineOptionParser.RepeatableSeparator.ToString(), ", ");
            }
            return option.Default.Length > 0 ? option.Default : "(not set)";
        }

        private void SetOption(ICommandContext ctx, MachineConfigStore store, MachineConfigKey key, MachineBase machine, MachineOptionDescriptor option, string value, bool restart)
        {
            Dictionary<string, string> one = new Dictionary<string, string> { [option.Name] = value };
            string[] args = MachineOptionParser.BuildArgs(machine.GetType(), one, out IReadOnlyList<string> errors);
            if (errors.Count > 0)
            {
                ctx.Output.WriteError(errors[0]);
                return;
            }
            bool now = !option.RequiresReset && !restart;
            if (now)
            {
                string? slowerBefore = machine.Cpu?.GeneratedCodeProblem;
                _settings.Apply(machine, args, out string? refused);
                if (refused == null && string.Equals(option.Name, HostNetworkOptions.Net, StringComparison.OrdinalIgnoreCase))
                {
                    refused = machine.Ethernet.HostNetworkProblem;
                }
                // A new line, also with the same words, means that this option asked for generated code.
                if (refused == null && !ReferenceEquals(machine.Cpu?.GeneratedCodeProblem, slowerBefore))
                {
                    refused = machine.Cpu?.GeneratedCodeProblem;
                }
                if (refused != null)
                {
                    ctx.Output.WriteError(refused);
                    return;
                }
            }
            // With the other options the machine runs with: it keeps them when it is built again.
            Dictionary<string, string> options = _settings.RunningOptions(_session.Current, store, key, out List<string> _);
            string before = ValueText(option, options);
            options[option.Name] = value;
            store.SetMachineOptions(key, options);
            _settings.ForgetGivenOptions();
            ctx.Output.WriteLine(option.Name + " = " + value + "   (was " + before + ")");
            ctx.Output.WriteLine("machine.setup.save keeps it in the setup.");
            if (restart)
            {
                ICommandResult off = _dispatcher.InvokeText("machine.poweroff", ctx);
                if (off.Success) _dispatcher.InvokeText("machine.poweron", ctx);
                return;
            }
            ctx.Output.WriteLine(now
                ? "The machine has it now."
                : "The machine gets it when it is built again: machine.poweroff, then machine.poweron (or add --restart).");
        }

        /// <summary>
        /// Gets the settings and the board of the selected machine, or says why there are none.
        /// </summary>
        private bool TryBoard(ICommandContext ctx, out MachineConfigStore store, out MachineConfigKey key)
        {
            store = null!;
            key = default;
            MachineCatalogueEntry? entry = _session.CurrentEntry;
            MachineConfigStore? have = _settings.Store;
            if (entry == null || have == null)
            {
                ctx.Output.WriteError(entry == null ? NoMachine : NoSettings);
                return false;
            }
            store = have;
            key = _session.Current != null ? MachineStartSettings.KeyFor(_session.Current, entry) : MachineStartSettings.KeyFor(entry);
            return true;
        }
    }
}
