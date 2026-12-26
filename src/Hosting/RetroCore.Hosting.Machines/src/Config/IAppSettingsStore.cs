//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Where the <c>settings</c> commands (<see cref="AppSettingsCommandModule"/>) read and change
    /// the program-wide settings both RetroCore programs share: the machine used last, the
    /// favourites, the recent list and the saved speed choice.
    /// </summary>
    /// <remarks>
    /// retrocore-cli gives the files themselves (<see cref="AppSettings"/>). The window app keeps
    /// these settings in memory while it runs and writes them whole, so it gives its in-memory
    /// settings instead: a change made by a command is then in what it saves next, not undone by it.
    /// </remarks>
    public interface IAppSettingsStore
    {
        /// <summary>Gets the path of config.json (the machine lists), for the <c>settings</c> output.</summary>
        string ConfigPath { get; }

        /// <summary>Gets the path of preferences.txt (the speed choice and the other choices).</summary>
        string PreferencesPath { get; }

        /// <summary>
        /// Gets the machine used last, the favourites and the recent list.
        /// </summary>
        /// <returns>The lists.</returns>
        MachineListSettings LoadMachineList();

        /// <summary>
        /// Stars a machine, or takes the star off when it has one.
        /// </summary>
        /// <param name="machineId">The machine's id.</param>
        /// <returns>True when the machine is now a favourite.</returns>
        bool ToggleFavourite(string machineId);

        /// <summary>
        /// Gets the saved speed in percent, held to 10-1000, or 0 when none is saved.
        /// </summary>
        /// <returns>The percentage, or 0.</returns>
        int SavedSpeedPercent();

        /// <summary>
        /// Gets whether full speed is the saved choice.
        /// </summary>
        /// <returns>True when it is.</returns>
        bool SavedFullSpeed();

        /// <summary>
        /// Saves the speed choice for the next start.
        /// </summary>
        /// <param name="percent">The speed in percent, held to 10-1000.</param>
        /// <param name="fullSpeed">Whether to run as fast as the PC can.</param>
        void SaveSpeed(int percent, bool fullSpeed);
    }
}
