//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base;
using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Hosting.Config
{
    /// <summary>
    /// The window app's settings as the <c>settings</c> console commands see them
    /// (<see cref="AppSettingsCommandModule"/>): the machine lists in its in-memory config
    /// (<see cref="RetroCoreConfigService"/>) and the speed choice in its in-memory preferences
    /// (<see cref="ThemeManager"/>).
    /// </summary>
    /// <remarks>
    /// The window app keeps these settings in memory and writes each file whole, so a command that
    /// wrote the files directly would be undone by its next save. Through this store a change goes
    /// into the same objects the menus change, and each change is saved at once, as the menus do
    /// (Ronny, 2026-12-04: the settings commands work in both programs).
    /// </remarks>
    public sealed class WindowAppSettingsStore : IAppSettingsStore
    {
        /// <summary>The machine lists.</summary>
        private readonly RetroCoreConfigService _config;

        /// <summary>The preferences (the speed choice).</summary>
        private readonly ThemeManager _preferences;

        /// <summary>The file paths, for the <c>settings</c> output.</summary>
        private readonly AppSettings _paths;

        /// <summary>
        /// Creates the store over the window app's in-memory settings.
        /// </summary>
        /// <param name="config">The machine lists.</param>
        /// <param name="preferences">The preferences.</param>
        public WindowAppSettingsStore(RetroCoreConfigService config, ThemeManager preferences)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _preferences = preferences ?? throw new ArgumentNullException(nameof(preferences));
            _paths = new AppSettings();
        }

        /// <inheritdoc />
        public string ConfigPath
        {
            get { return _paths.ConfigPath; }
        }

        /// <inheritdoc />
        public string PreferencesPath
        {
            get { return _paths.PreferencesPath; }
        }

        /// <inheritdoc />
        public MachineListSettings LoadMachineList()
        {
            return new MachineListSettings
            {
                LastMachineId = _config.Global.LastMachineId,
                FavouriteMachineIds = _config.GetFavouriteMachines(),
                RecentMachineIds = _config.GetRecentMachines(),
            };
        }

        /// <inheritdoc />
        public bool ToggleFavourite(string machineId)
        {
            return _config.ToggleFavouriteMachine(machineId);
        }

        /// <inheritdoc />
        public int SavedSpeedPercent()
        {
            return MachineBase.ClampSpeedPercent(_preferences.SpeedPercent);
        }

        /// <inheritdoc />
        public bool SavedFullSpeed()
        {
            return _preferences.FullSpeed;
        }

        /// <inheritdoc />
        public void SaveSpeed(int percent, bool fullSpeed)
        {
            _preferences.SpeedPercent = MachineBase.ClampSpeedPercent(percent);
            _preferences.FullSpeed = fullSpeed;
            _preferences.SavePreferences();
        }
    }
}
