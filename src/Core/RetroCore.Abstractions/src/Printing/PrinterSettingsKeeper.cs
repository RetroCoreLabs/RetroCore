//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Printing
{
    /// <summary>
    /// Raised when saved printer settings could not be applied to a port.
    /// </summary>
    /// <param name="problem">
    /// What could not be done, in plain words.
    /// </param>
    public delegate void PrinterSettingsProblemHandler(string problem);

    /// <summary>
    /// Keeps the printer ports of a running machine set up from its saved printer settings: every
    /// port the machine has when it starts, and every port that comes later.
    /// </summary>
    /// <remarks>
    /// <para><b>Why later too.</b> Some ports are not there when the host applies the saved
    /// settings at start: an IEC printer comes back when the machine's saved device list is
    /// restored, after the settings; an IEC printer attached from the IEC Devices window or the
    /// CLI is a new printer; a serial port set to printer at run time puts its printer on the line
    /// then. The keeper listens to <see cref="IPrinterMachine.PrintersChanged"/> and gives each new
    /// port its saved settings (<see cref="PrinterPortSettings.ApplyToNewPorts"/>). A port already
    /// set up keeps what it has, so a <c>machine.print.setup</c> line typed at run time stays.</para>
    /// <para><b>Stopping.</b> <see cref="Detach"/> ends the print job in progress on every port,
    /// so a job that was printing when the machine is switched or rebooted still reaches its raw
    /// file and PDF folder.</para>
    /// <para>Front-end neutral: any host keeps one, attaches each machine it starts and detaches it
    /// when it stops. <see cref="Attach"/> and <see cref="Detach"/> run on the machine's thread
    /// (or with it paused); <see cref="Problem"/> is raised on the machine's thread.</para>
    /// </remarks>
    public sealed class PrinterSettingsKeeper
    {
        // ── Fields ──

        private PrinterModelCatalogue _catalogue = new PrinterModelCatalogue();
        private IPrinterPortMachine? _machine;
        private IPrinterMachine? _listened;
        private IReadOnlyList<PrinterPortSettings> _saved = new List<PrinterPortSettings>();
        private string _folder = string.Empty;
        private string _machineId = string.Empty;

        // ── Events ──

        /// <summary>
        /// Raised when a saved setting could not be applied to a port that came later.
        /// </summary>
        public event PrinterSettingsProblemHandler? Problem;

        // ── Properties ──

        /// <summary>
        /// Gets the machine the keeper looks after, or null.
        /// </summary>
        public IPrinterPortMachine? Machine => _machine;

        // ── Public methods ──

        /// <summary>
        /// Looks after a machine that just started: its ports get the saved settings now, and every
        /// port that comes later gets them when it comes. The machine looked after before is let go
        /// first (<see cref="Detach"/>).
        /// </summary>
        /// <param name="machine">
        /// The machine; one without printer ports is only let go of.
        /// </param>
        /// <param name="saved">
        /// The machine's saved printer settings, or null when none were saved.
        /// </param>
        /// <param name="catalogue">
        /// The printer models (read after the machine is built, so its own models are in it).
        /// </param>
        /// <param name="problems">
        /// Gets what could not be applied now, in plain words.
        /// </param>
        public void Attach(object machine, IReadOnlyList<PrinterPortSettings>? saved, PrinterModelCatalogue catalogue, List<string> problems)
        {
            Detach();
            if (machine is not IPrinterPortMachine ports)
            {
                return;
            }
            _machine = ports;
            _catalogue = catalogue;
            _saved = saved ?? new List<PrinterPortSettings>();
            _folder = PrinterPortSettings.MachineFolderOf(machine.GetType());
            _machineId = PrinterPortSettings.MachineIdOf(machine.GetType());
            PrinterPortSettings.ApplyToNewPorts(ports, _saved, _folder, _machineId, _catalogue, problems);
            if (machine is IPrinterMachine listened)
            {
                _listened = listened;
                _listened.PrintersChanged += OnPrintersChanged;
            }
        }

        /// <summary>
        /// Lets the machine go: no more listening, and the print job in progress on every port ends
        /// so its outputs get all of it.
        /// </summary>
        public void Detach()
        {
            if (_listened != null)
            {
                _listened.PrintersChanged -= OnPrintersChanged;
                _listened = null;
            }
            if (_machine != null)
            {
                IReadOnlyList<PortPrinter> ports = _machine.PrinterPorts;
                for (int i = 0; i < ports.Count; i++)
                {
                    ports[i].Flush();
                }
                _machine = null;
            }
            _saved = new List<PrinterPortSettings>();
        }

        // ── Private methods ──

        // The machine's printer list changed: a port that came gets its saved settings.
        private void OnPrintersChanged()
        {
            if (_machine == null)
            {
                return;
            }
            List<string> problems = new List<string>();
            PrinterPortSettings.ApplyToNewPorts(_machine, _saved, _folder, _machineId, _catalogue, problems);
            for (int i = 0; i < problems.Count; i++)
            {
                Problem?.Invoke(problems[i]);
            }
        }
    }
}
