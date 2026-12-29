//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Dock.Model.Mvvm.Controls;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Hosting;
using RetroCore.Desktop.Controls;
using RetroCore.Desktop.Hosting;

namespace RetroCore.Desktop.ViewModels
{
    /// <summary>
    /// One serial port of the machine, shown as a VT100 terminal tab ("Terminal 1", "Terminal 2"
    /// ...) beside the main display.
    /// </summary>
    /// <remarks>
    /// <para>A Dock document in the same document dock as <see cref="DisplayPanelViewModel"/>,
    /// the same as <see cref="ScreenTabViewModel"/>, so it can be dragged out into a window of
    /// its own and docked back. The terminal itself (which ports get one, the renderer, its
    /// history) is the shared <c>Cli.Hosts.Console.ConsoleTerminals</c>; this only draws it.</para>
    /// <para>Unlike a screen tab it takes the keyboard: while this tab is in front, the shell
    /// points the engine's typed keys at <see cref="Port"/>, and they stop reaching the machine's
    /// own keyboard.</para>
    /// </remarks>
    public sealed class TerminalTabViewModel : Document
    {
        /// <summary>
        /// Gets the engine of the emulated terminal this tab shows, or <c>null</c> for a text terminal.
        /// </summary>
        public EmulationEngine? TerminalEngine { get; private init; }

        /// <summary>
        /// The surface drawing this terminal's frames.
        /// </summary>
        private readonly FrameSurfaceControl _surface;

        /// <summary>
        /// The console port this terminal shows.
        /// </summary>
        private readonly IMachineConsole _port;

        /// <summary>
        /// Creates the tab for one terminal and starts drawing it.
        /// </summary>
        /// <param name="id">
        /// A dock id unique within the layout.
        /// </param>
        /// <param name="title">
        /// The tab text, such as <c>Terminal 1 (ttya)</c>.
        /// </param>
        /// <param name="frames">
        /// The engine's frame hand-off for this terminal.
        /// </param>
        /// <param name="port">
        /// The console port the terminal shows and typed keys go to.
        /// </param>
        public TerminalTabViewModel(string id, string title, FrameBufferExchange frames, IMachineConsole port)
        {
            Id = id;
            Title = title;

            // The port belongs to the machine, so the user can move the tab but not close it, the
            // same rule as a screen tab. Pinning to an edge would hide the terminal.
            CanClose = false;
            CanFloat = true;
            CanPin = false;

            _port = port;
            _surface = new FrameSurfaceControl();
            _surface.SetSource(frames);
            _surface.StartRendering();
        }

        /// <summary>
        /// Builds one tab for each serial-port terminal the host has for the current machine, in
        /// port order: "Terminal N (port)", ids Terminal1, Terminal2, ...
        /// </summary>
        /// <param name="host">
        /// The host whose terminals (<see cref="RetroCoreHost.Terminals"/>) and published frames
        /// the tabs show.
        /// </param>
        /// <returns>
        /// The tabs; empty when the machine has no terminals.
        /// </returns>
        /// <remarks>
        /// A terminal the engine has not published yet gets no tab: the tab would have nothing to
        /// draw.
        /// </remarks>
        public static List<TerminalTabViewModel> ForHost(RetroCoreHost host)
        {
            RetroCore.Hosting.Machines.Console.ConsoleTerminals terminals = host.Terminals;
            int count = terminals.Count < host.Engine.TerminalDisplayCount
                ? terminals.Count
                : host.Engine.TerminalDisplayCount;

            List<TerminalTabViewModel> tabs = new List<TerminalTabViewModel>(count);
            for (int i = 0; i < count; i++)
            {
                FrameBufferExchange? frames = host.Engine.TerminalFrames(i);
                if (frames == null)
                {
                    continue;
                }

                TerminalTabViewModel tab = new TerminalTabViewModel("Terminal" + (i + 1), terminals.Title(i), frames, terminals.Port(i));
                tab.KeyBar.Show(host.Engine.CurrentMachine, tab.Port, null);
                tab.KeyBar.CommandRequested += line =>
                {
                    // In the engine's machine lock, so the key never meets a running CPU slice.
                    host.Engine.Invoke(() => host.RunCommand(line));
                    tab.KeyBar.Refresh();
                };
                tabs.Add(tab);
            }

            // The emulated terminal on the console comes last: it is a machine of its own, so it draws
            // from its own engine and takes the keys there.
            RetroCore.Hosting.Machines.Console.EmulatedConsoleTerminal emulated = host.EmulatedTerminal;
            EmulationEngine? engine = emulated.Engine;
            IMachineConsole? console = engine == null ? null : host.Console.FindPort(emulated.PortName);
            if (engine != null && console != null)
            {
                tabs.Add(new TerminalTabViewModel("EmulatedTerminal", emulated.TerminalName + " (" + emulated.PortName + ")", engine.Frames, console)
                {
                    TerminalEngine = engine,
                });
            }

            return tabs;
        }

        /// <summary>
        /// Gets the surface the view hosts.
        /// </summary>
        public FrameSurfaceControl Surface
        {
            get { return _surface; }
        }

        /// <summary>
        /// Gets the operator keys of this console, drawn under the terminal; hidden when it has none.
        /// </summary>
        public ConsoleKeyBar KeyBar { get; } = new ConsoleKeyBar();

        /// <summary>
        /// Gets the console port this terminal shows, and that typed keys go to while it is in front.
        /// </summary>
        public IMachineConsole Port
        {
            get { return _port; }
        }

        /// <summary>
        /// Stops drawing. Called when the machine goes away or the tabs are rebuilt.
        /// </summary>
        public void StopRendering()
        {
            _surface.StopRendering();
            KeyBar.Show(null, null, null);
        }
    }
}
