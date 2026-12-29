//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Desktop.Hosting;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Machines.Base.Help;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The main window's help: one window that shows the help of a machine.
    /// </summary>
    public partial class MainWindow
    {
        /// <summary>
        /// Gets or sets a value indicating whether a machine's help may open by itself at its first start. Off
        /// in a run something else drives (<see cref="MachineHelpAtStart.IsAllowed"/>) and in the tests; a test
        /// of this rule turns it on.
        /// </summary>
        public bool MayShowHelpAtStart { get; set; } = !RetroCoreHost.SuppressBackgroundServices && MachineHelpAtStart.IsAllowed(Program.StartupLog.Options);

        /// <summary>Gets the open help window, for the tests, or null.</summary>
        public MachineHelpWindow? HelpWindowForTests => _machineHelpWindow;

        /// <summary>
        /// Opens the help of the machine that runs, or of the one chosen in the machine list.
        /// </summary>
        public void OpenMachineHelp()
        {
            OpenHelpOf(string.Empty, null);
        }

        /// <summary>
        /// Opens the help of a machine, or brings the help window to the front with it.
        /// </summary>
        /// <param name="machineId">The catalogue id, or empty for the machine that runs or is chosen.</param>
        /// <param name="chapter">The chapter, or null for the first one.</param>
        private void OpenHelpOf(string machineId, MachineHelpChapter? chapter)
        {
            string? id = machineId.Length > 0 ? machineId : _host.Session.CurrentEntry?.Id ?? _chosenMachineId;
            MachineCatalogueEntry? entry = id == null ? null : _host.Catalogue.FindById(id);
            Type? type = entry == null ? null : MachineTypes.Find(entry);
            if (type == null)
            {
                SetStatus("Choose a machine in the list first. Each machine has its own help.");
                return;
            }

            if (_machineHelpWindow == null)
            {
                _machineHelpWindow = new MachineHelpWindow(_config.Global.HelpAtStartOff);
                _machineHelpWindow.OnNotAgainChanged += _config.SetHelpAtStartOff;
                _machineHelpWindow.Closed += OnMachineHelpClosed;
                ShowHelpText(entry!.Id, type, chapter);
                _machineHelpWindow.Show(this);
                return;
            }

            ShowHelpText(entry!.Id, type, chapter);
            _machineHelpWindow.Activate();
        }

        private void ShowHelpText(string machineId, Type type, MachineHelpChapter? chapter)
        {
            MachineHelp help = new MachineHelp(type, _host.Engine.CurrentMachine);
            if (!_machineHelpWindow!.ShowHelp(machineId, help, chapter))
            {
                SetStatus(help.Name + " has no help chapter \"" + chapter!.Title + "\".");
            }
        }

        /// <summary>
        /// Opens a machine's help the first time the machine is started, when it has written help.
        /// </summary>
        /// <param name="machineId">The catalogue id of the machine that started.</param>
        private void ShowHelpAtFirstStart(string machineId)
        {
            MachineCatalogueEntry? entry = _host.Catalogue.FindById(machineId);
            if (entry != null) ShowHelpAtFirstStart(entry);
        }

        /// <summary>
        /// The same for a machine of the catalogue. Public for the test of a machine without written help:
        /// no machine in the list is without.
        /// </summary>
        /// <param name="entry">The machine that started.</param>
        public void ShowHelpAtFirstStart(MachineCatalogueEntry entry)
        {
            if (!MayShowHelpAtStart || !MachineHelpText.Has(MachineTypes.Find(entry))) return;
            if (_config.TakeHelpAtStart(entry.Id)) OpenHelpOf(entry.Id, null);
        }

        private void OnMachineHelpClosed(object? sender, EventArgs e)
        {
            _machineHelpWindow = null;
            _display.Focus();
        }

        #region IShellWindow (ui.help.*)

        /// <inheritdoc/>
        string? RetroCore.Hosting.Machines.Shell.IShellWindow.OpenHelp(string machineId, string chapterKey)
        {
            OnUi(() => OpenHelpOf(machineId, MachineHelpChapters.Find(chapterKey)));
            return "ui: the help window is asked for; 'ui.state' tells what it shows.";
        }

        /// <inheritdoc/>
        string? RetroCore.Hosting.Machines.Shell.IShellWindow.CloseHelp()
        {
            OnUi(() => _machineHelpWindow?.Close());
            return "ui: the help window is closed.";
        }

        /// <inheritdoc/>
        string? RetroCore.Hosting.Machines.Shell.IShellWindow.SetHelpAtStart(bool on)
        {
            OnUi(() =>
            {
                _config.SetHelpAtStartOff(!on);
                _machineHelpWindow?.SetNotAgain(!on);
            });
            return on
                ? "ui: a machine's help opens by itself the first time the machine is started."
                : "ui: no machine's help opens by itself.";
        }

        #endregion
    }
}
