using Dock.Model.Mvvm.Controls;

using RetroCore.Hosting.Abstractions;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// Dockable panel that hosts the embedded command console.
    /// </summary>
    /// <remarks>
    /// Same MVVM boundary as <see cref="DisplayPanelViewModel"/>: the view model owns the
    /// <see cref="ConsoleControl"/> instance and exposes it for the view to host; the console's own
    /// scrollback / line-editing internals are untouched. Command wiring (<c>CommandEntered</c>,
    /// <c>Completer</c>) is still attached by the shell, which owns the command dispatcher.
    ///
    /// Hidden-by-default behaviour is handled at the dock-layout level (the console tool is shown /
    /// hidden by the shell's <c>ToggleConsole</c> command via the factory), not by a property here.
    /// </remarks>
    public sealed class ConsolePanelViewModel : Tool
    {
        /// <summary>The embedded command console (its scrollback / editing internals are untouched).</summary>
        private readonly ConsoleControl _console;

        /// <summary>Backing field for <see cref="MachineText"/>.</summary>
        private string _machineText = NoMachineText;

        /// <summary>The line shown while no machine is attached.</summary>
        private const string NoMachineText = "No machine attached";

        /// <summary>
        /// Creates the console panel and its console control.
        /// </summary>
        public ConsolePanelViewModel()
        {
            Id = "Console";
            Title = "Console";
            CanClose = true;
            CanFloat = true;
            CanPin = true;

            _console = new ConsoleControl();
        }

        /// <summary>
        /// Gets the hosted console control so the view can present it and the shell can attach the
        /// shared command dispatcher and feed output into it.
        /// </summary>
        public ConsoleControl Console
        {
            get { return _console; }
        }

        /// <summary>
        /// Gets the line at the top of the console that names the machine the commands act on.
        /// </summary>
        /// <value>
        /// For example "Machine: 486 board, C and T CS4031 + AMI BIOS (pcat486-cs4031)".
        /// </value>
        /// <remarks>
        /// Read from the machine session (the one record of which machine is attached, the same
        /// one every command acts on) by <see cref="ShowMachine"/>, never from the output lines.
        /// The output only says what a command typed in this console printed: a machine attached
        /// over MCP, whose output goes to the MCP client, left "Attached: Tandberg TDV 2215" at
        /// the top of the console for hours while the 486 board ran (11 November 2026).
        /// </remarks>
        public string MachineText
        {
            get { return _machineText; }
            private set { SetProperty(ref _machineText, value); }
        }

        /// <summary>
        /// Shows the machine the session has attached now.
        /// </summary>
        /// <remarks>
        /// Call on the UI thread, at start and every time a machine is attached or detached by
        /// any route.
        /// </remarks>
        /// <param name="session">
        /// The machine session the commands act on.
        /// </param>
        public void ShowMachine(IMachineSession session)
        {
            MachineCatalogueEntry? entry = session.CurrentEntry;
            if (!session.IsAttached)
            {
                MachineText = NoMachineText;
            }
            else if (entry != null)
            {
                MachineText = "Machine: " + entry.DisplayName + " (" + entry.Id + ")";
            }
            else
            {
                MachineText = "Machine: " + (session.Current?.GetType().Name ?? "unknown");
            }
        }
    }
}
