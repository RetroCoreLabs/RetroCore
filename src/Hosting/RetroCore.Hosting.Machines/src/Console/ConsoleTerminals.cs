//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Chips.Terminal;
using RetroCore.Chips.Terminal.Renderers;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// One VT100 terminal per serial port of the attached machine, for a host to show as
    /// "Terminal 1", "Terminal 2" and so on beside the machine's own screen.
    /// </summary>
    /// <remarks>
    /// <para>This is the shared half of the terminal tabs: it decides which ports get a terminal,
    /// names them, and owns the renderers. A front end only draws each <see cref="Surface"/> and
    /// sends keys to the matching <see cref="Port"/> while that terminal is in front.</para>
    /// <para>Every console port of an <see cref="IConsoleHost"/> machine gets a terminal, except
    /// the port the host already shows as its main display (a serial-only machine such as CP/M
    /// or the ND-100, where <see cref="ConsoleAutoAttach"/> puts the primary port in the main
    /// window). Showing that port twice would only split the user's typing between two views of
    /// one stream.</para>
    /// <para>The renderers attach to the history-buffered ports of <see cref="MachineBase"/>, so a
    /// terminal opened after boot still replays what the port printed before it existed. A port
    /// may feed a terminal and a TCP or serial transport at the same time; the terminal only
    /// listens, it takes nothing away from a transport.</para>
    /// </remarks>
    public sealed class ConsoleTerminals
    {
        /// <summary>The terminal width in characters, the same as the main console renderer.</summary>
        private const int Columns = 80;

        /// <summary>The terminal height in lines, the same as the main console renderer.</summary>
        private const int Rows = 24;

        /// <summary>One renderer per terminal, in tab order.</summary>
        private readonly List<Vt100Renderer> _renderers = new List<Vt100Renderer>();

        /// <summary>The port behind each terminal, index-aligned with <see cref="_renderers"/>.</summary>
        private readonly List<IMachineConsole> _ports = new List<IMachineConsole>();

        /// <summary>The tab text of each terminal, index-aligned with <see cref="_renderers"/>.</summary>
        private readonly List<string> _titles = new List<string>();

        /// <summary>The host's line in the first terminal, so it is not written twice.</summary>
        private string? _said;

        /// <summary>
        /// Gets the number of terminals for the attached machine.
        /// </summary>
        public int Count
        {
            get { return _renderers.Count; }
        }

        /// <summary>
        /// Makes one terminal for every console port of the machine, apart from the port already
        /// shown as the main display.
        /// </summary>
        /// <param name="machine">
        /// The machine that was just attached. A machine without console ports gets no terminals.
        /// </param>
        /// <param name="mainDisplayPort">
        /// The port the host already shows as its main display, or <see langword="null"/> when the
        /// main display is the machine's own screen.
        /// </param>
        /// <returns>
        /// The number of terminals made.
        /// </returns>
        /// <remarks>
        /// Any terminals of a previous machine are taken down first.
        /// </remarks>
        public int Attach(object machine, IMachineConsole? mainDisplayPort)
        {
            Detach();
            if (machine is not IConsoleHost host)
            {
                return 0;
            }

            IReadOnlyList<IMachineConsole> ports = PortsOf(machine, host);
            for (int i = 0; i < ports.Count; i++)
            {
                IMachineConsole port = ports[i];
                if (port == null || ReferenceEquals(port, mainDisplayPort))
                {
                    continue;
                }

                Vt100Renderer renderer = new Vt100Renderer(Columns, Rows);
                renderer.Attach(port);
                _renderers.Add(renderer);
                _ports.Add(port);
                _titles.Add(BuildTitle(_renderers.Count, port));
            }

            // A machine whose operator panel is its main display has its first console in a tab here
            // instead of in the main window, so the line naming the machine is written here too
            // (ConsoleAutoAttach.AttachRenderer says why a silent console needs one).
            if (mainDisplayPort == null && _renderers.Count > 0
                && RetroCore.Abstractions.Machines.OperatorPanel.OperatorPanels.IsMainDisplay(machine))
            {
                ConsoleAutoAttach.WriteHostLine(_renderers[0].Display, ConsoleAutoAttach.BuildMachineLabel(machine));
            }

            return _renderers.Count;
        }

        /// <summary>
        /// Gets a value indicating whether the terminals are still those of the machine's ports: an
        /// option or a command can add, take away or replace a port after the machine attached.
        /// </summary>
        /// <param name="machine">The attached machine.</param>
        /// <param name="mainDisplayPort">The port the host shows as its main display, or null.</param>
        /// <returns>True when every port has its terminal and no terminal is left over.</returns>
        public bool Matches(object machine, IMachineConsole? mainDisplayPort)
        {
            int at = 0;
            if (machine is IConsoleHost host)
            {
                IReadOnlyList<IMachineConsole> ports = PortsOf(machine, host);
                for (int i = 0; i < ports.Count; i++)
                {
                    if (ports[i] == null || ReferenceEquals(ports[i], mainDisplayPort)) continue;
                    if (at >= _ports.Count || !ReferenceEquals(_ports[at], ports[i])) return false;
                    at++;
                }
            }

            return at == _ports.Count;
        }

        /// <summary>
        /// Takes down every terminal, so none of them listens to a port any more.
        /// </summary>
        public void Detach()
        {
            for (int i = 0; i < _renderers.Count; i++)
            {
                _renderers[i].Detach();
            }

            _renderers.Clear();
            _ports.Clear();
            _titles.Clear();
            _said = null;
        }

        /// <summary>
        /// Writes a line from the host into the first terminal, unless it is there already.
        /// </summary>
        /// <remarks>
        /// Only the terminal's picture gets it; the machine's own output is untouched. The tabs are
        /// built again after every option change, so the same line would otherwise come twice.
        /// </remarks>
        /// <param name="text">
        /// The line; nothing is written for null, or when the machine has no terminal.
        /// </param>
        public void SayOnce(string? text)
        {
            if (text == null || _renderers.Count == 0 || string.Equals(text, _said, StringComparison.Ordinal))
            {
                return;
            }
            _said = text;
            ConsoleAutoAttach.WriteHostLine(_renderers[0].Display, text);
        }

        /// <summary>
        /// Gets the screen of one terminal, to publish and draw.
        /// </summary>
        /// <param name="index">
        /// Zero-based terminal index in the range 0..<see cref="Count"/>-1.
        /// </param>
        /// <returns>
        /// The terminal's surface.
        /// </returns>
        public IDisplayChip Surface(int index)
        {
            return _renderers[index].Surface;
        }

        /// <summary>
        /// Gets the terminal emulator behind one terminal, for host settings such as its colours.
        /// </summary>
        /// <param name="index">
        /// Zero-based terminal index in the range 0..<see cref="Count"/>-1.
        /// </param>
        /// <returns>
        /// The terminal display.
        /// </returns>
        public TerminalDisplay Display(int index)
        {
            return _renderers[index].Display;
        }

        /// <summary>
        /// Gets the console port one terminal shows, and that typed keys go to while it is in front.
        /// </summary>
        /// <param name="index">
        /// Zero-based terminal index in the range 0..<see cref="Count"/>-1.
        /// </param>
        /// <returns>
        /// The console port.
        /// </returns>
        public IMachineConsole Port(int index)
        {
            return _ports[index];
        }

        /// <summary>
        /// Gets the tab text of one terminal, such as <c>Terminal 1 (ttya)</c>.
        /// </summary>
        /// <param name="index">
        /// Zero-based terminal index in the range 0..<see cref="Count"/>-1.
        /// </param>
        /// <returns>
        /// The terminal's title.
        /// </returns>
        public string Title(int index)
        {
            return _titles[index];
        }

        /// <summary>
        /// Builds the tab text for a terminal.
        /// </summary>
        /// <param name="number">
        /// The terminal's number, counting from 1.
        /// </param>
        /// <param name="port">
        /// The port; its <see cref="IMachineConsole.Name"/> may be empty.
        /// </param>
        /// <returns>
        /// The port's <see cref="IConsoleDisplayName.DisplayName"/> when the machine gives one
        /// (<c>COM1</c> on the PC/AT); otherwise <c>Terminal N (port)</c>, or <c>Terminal N</c> when
        /// the port has no name.
        /// </returns>
        private static string BuildTitle(int number, IMachineConsole port)
        {
            if (port is IConsoleDisplayName named && !string.IsNullOrEmpty(named.DisplayName))
            {
                return named.DisplayName;
            }

            string? portName = port.Name;
            string title = "Terminal " + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return string.IsNullOrEmpty(portName) ? title : title + " (" + portName + ")";
        }

        /// <summary>
        /// The ports to make terminals for: the history-buffered view of <see cref="MachineBase"/>
        /// when it has one, else the machine's own list.
        /// </summary>
        /// <param name="machine">
        /// The attached machine.
        /// </param>
        /// <param name="host">
        /// The same machine as a console host.
        /// </param>
        /// <returns>
        /// The ports, in the machine's own order.
        /// </returns>
        /// <remarks>
        /// Same rule as <see cref="ConsoleAutoAttach"/>: a renderer on the raw port would miss the
        /// TX history ring and open blank.
        /// </remarks>
        private static IReadOnlyList<IMachineConsole> PortsOf(object machine, IConsoleHost host)
        {
            if (machine is MachineBase machineBase && machineBase.ConsolePorts.Count > 0)
            {
                return machineBase.ConsolePorts;
            }

            return host.Consoles;
        }
    }
}
