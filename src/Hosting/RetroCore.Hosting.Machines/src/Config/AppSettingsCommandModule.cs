//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;

using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.CommandLine;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// The <c>settings</c> commands: show and change the program-wide settings both RetroCore
    /// programs share: the machine used last, the favourites, the recent list and the saved speed
    /// choice. In the window app the same settings are also on the Settings page, the gallery's star
    /// and Machine &gt; Speed.
    /// </summary>
    /// <remarks>
    /// Both programs register it, each with its own <see cref="IAppSettingsStore"/>: retrocore-cli
    /// gives the files (<see cref="AppSettings"/>); the window app gives its in-memory settings,
    /// because it writes them whole and a command that wrote the files directly would be undone by
    /// its next save. The constructor takes the store, so the bootstrap's scan (which only builds
    /// modules it can fill) never adds it to a host by itself. A percentage is read by the same
    /// reader as <c>--speed</c> (<see cref="OptionValues.TryPercent"/>).
    /// </remarks>
    [CommandModule(Name = ModuleName, Category = CommandCategories.Program, Description = "Settings shared with the window app: the machine used last, the favourites, the recent list and the saved speed choice.")]
    public sealed class AppSettingsCommandModule
    {
        /// <summary>The module's name.</summary>
        public const string ModuleName = "settings";

        /// <summary>Where the settings are read and changed.</summary>
        private readonly IAppSettingsStore _settings;

        /// <summary>
        /// Creates the module over a program's settings.
        /// </summary>
        /// <param name="settings">The files (retrocore-cli) or the in-memory settings (the window app).</param>
        public AppSettingsCommandModule(IAppSettingsStore settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        /// <summary>
        /// Shows the shared settings.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("settings", Description = "Show the settings shared with the window app: the machine used last, the favourites, the recent list and the saved speed choice, and the files they are in (config.json and preferences.txt at the top of the data folder).")]
        public void Show(ICommandContext ctx)
        {
            MachineListSettings list = _settings.LoadMachineList();
            ctx.Output.WriteLine(ModuleName + ": Machine used last: " + (string.IsNullOrEmpty(list.LastMachineId) ? "none" : list.LastMachineId));
            ctx.Output.WriteLine(ModuleName + ": Favourites: " + Join(list.FavouriteMachineIds));
            ctx.Output.WriteLine(ModuleName + ": Recent: " + Join(list.RecentMachineIds));
            int percent = _settings.SavedSpeedPercent();
            ctx.Output.WriteLine(ModuleName + ": Saved speed: " + (_settings.SavedFullSpeed() ? "full speed" : (percent == 0 ? "100 %" : percent.ToString(CultureInfo.InvariantCulture) + " %"))
                + " (used at start when --speed and --full-speed are not given)");
            ctx.Output.WriteLine(ModuleName + ": Files: " + _settings.ConfigPath + ", " + _settings.PreferencesPath);
        }

        /// <summary>
        /// Stars or unstars a machine.
        /// </summary>
        /// <param name="machineId">The machine's id.</param>
        /// <param name="ctx">Context.</param>
        [Command("settings.favourite", Description = "Star a machine, or take the star off when it has one: the same favourites as the window app's gallery. Example: settings.favourite c64")]
        public void Favourite(
            [Arg(Name = "id", Description = "The machine's id ('machine.list' shows them).", Required = true)] string machineId,
            ICommandContext ctx)
        {
            bool starred = _settings.ToggleFavourite(machineId.Trim());
            ctx.Output.WriteLine(ModuleName + ": " + machineId.Trim() + (starred ? " is a favourite." : " is no longer a favourite."));
        }

        /// <summary>
        /// Saves the speed choice for the next start.
        /// </summary>
        /// <param name="value">A percentage, "full" or "normal".</param>
        /// <param name="ctx">Context.</param>
        [Command("settings.speed", Description = "Save the speed choice for the next start of either program: a percentage of the rated clock (10-1000), 'full' (as fast as the PC can) or 'normal' (100 %). The same choice as the window app's Machine > Speed. It does not change the running machine; 'machine.speed' does that.")]
        public void Speed(
            [Arg(Name = "value", Description = "A percentage such as 150, 'full' or 'normal'.", Required = true)] string value,
            ICommandContext ctx)
        {
            string v = value.Trim();
            int percent = _settings.SavedSpeedPercent();
            if (percent == 0) percent = RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent;
            if (string.Equals(v, "full", StringComparison.OrdinalIgnoreCase))
            {
                _settings.SaveSpeed(percent, true);
                ctx.Output.WriteLine(ModuleName + ": Saved: full speed.");
            }
            else if (string.Equals(v, "normal", StringComparison.OrdinalIgnoreCase))
            {
                _settings.SaveSpeed(RetroCore.Machines.Base.MachineBase.DefaultSpeedPercent, false);
                ctx.Output.WriteLine(ModuleName + ": Saved: 100 %.");
            }
            else if (OptionValues.TryPercent(v, RetroCore.Machines.Base.MachineBase.MinSpeedPercent,
                RetroCore.Machines.Base.MachineBase.MaxSpeedPercent, out int held, out string? error))
            {
                _settings.SaveSpeed(held, false);
                ctx.Output.WriteLine(ModuleName + ": Saved: " + held.ToString(CultureInfo.InvariantCulture) + " %.");
            }
            else
            {
                ctx.Output.WriteError(ModuleName + ".speed: " + error + " Or 'full' or 'normal'.");
            }
        }

        /// <summary>Joins ids for a line, or "none".</summary>
        private static string Join(string[]? ids)
        {
            return ids == null || ids.Length == 0 ? "none" : string.Join(", ", ids);
        }
    }
}
