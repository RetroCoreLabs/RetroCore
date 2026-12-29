//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Session;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Console
{
    /// <summary>
    /// A complete emulated terminal, such as the TDV 2200, on a console port of the running machine:
    /// its own processor, firmware, screen and keyboard, with a <see cref="ConsoleCable"/> between.
    /// </summary>
    /// <remarks>
    /// <para>The terminal is a machine from the catalogue and runs on an <see cref="EmulationEngine"/>
    /// of its own, at its own speed: pausing the computer or running it at full speed does not touch
    /// the terminal, as with two machines on a desk.</para>
    /// <para>The plain text screen of <see cref="ConsoleAutoAttach"/> stays on the port as well.
    /// <see cref="InFront"/> says which of the two the program shows and gives the keys to.</para>
    /// <para>One lock order: the computer's engine first, then the terminal's. The terminal's thread
    /// never asks for the computer's lock.</para>
    /// </remarks>
    public sealed class EmulatedConsoleTerminal : IRenderedDisplayProvider, IDisposable
    {
        /// <summary>The catalogue tag of a machine that is a terminal.</summary>
        public const string TerminalTag = "terminal";

        /// <summary>The word for the plain text screen, in the command and in the settings.</summary>
        public const string TextScreen = "text";

        private const string SetupFolderPrefix = "console-terminal-";

        private readonly EmulationEngine _computerEngine;
        private readonly ConsoleAutoAttach _text;
        private readonly ICommandOutputSink _output;
        private readonly object _gate = new object();

        private IConsoleTerminalChoice? _choice;
        private EmulationEngine? _engine;
        private MachineBase? _terminal;
        private string _lineName = string.Empty;
        private volatile bool _inFront;

        /// <summary>Creates the terminal's holder; no terminal is connected yet.</summary>
        /// <param name="computerEngine">The engine that runs the computer.</param>
        /// <param name="text">The plain text screen of the computer's console.</param>
        /// <param name="output">Where a terminal that could not be made at the machine's start is reported.</param>
        /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
        public EmulatedConsoleTerminal(EmulationEngine computerEngine, ConsoleAutoAttach text, ICommandOutputSink output)
        {
            _computerEngine = computerEngine ?? throw new ArgumentNullException(nameof(computerEngine));
            _text = text ?? throw new ArgumentNullException(nameof(text));
            _output = output ?? throw new ArgumentNullException(nameof(output));
            _text.OnConsoleShown += () => InFront = false;
        }

        /// <summary>Raised when a terminal is connected, disconnected, or put in front or behind.</summary>
        public event EmulatedTerminalChanged? OnChanged;

        /// <summary>Told that the terminal changed. May come on any thread.</summary>
        public delegate void EmulatedTerminalChanged();

        /// <summary>Gets or sets the list of machines the terminals are found in.</summary>
        public IMachineCatalogue? Catalogue { get; set; }

        /// <summary>
        /// Gets the engine that runs the terminal, or null when none is connected. Its frames are the
        /// terminal's screen and its input queue is the terminal's keyboard.
        /// </summary>
        public EmulationEngine? Engine => _engine;

        /// <summary>Gets the terminal, or null when none is connected.</summary>
        public MachineBase? Terminal => _terminal;

        /// <summary>Gets the machine id of the connected terminal, or an empty text.</summary>
        public string TerminalId { get; private set; } = string.Empty;

        /// <summary>Gets the terminal's name for people, or an empty text.</summary>
        public string TerminalName { get; private set; } = string.Empty;

        /// <summary>Gets the computer's console port the terminal is on, or an empty text.</summary>
        public string PortName { get; private set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the program shows the terminal and gives it the keys,
        /// instead of the plain text screen. Always false without a terminal.
        /// </summary>
        public bool InFront
        {
            get => _inFront;
            set
            {
                bool wanted = value && _engine != null;
                if (wanted == _inFront) return;
                _inFront = wanted;
                OnChanged?.Invoke();
            }
        }

        /// <summary>
        /// Gets the screen the user sees: a copy of the terminal's when it is in front, otherwise the computer's.
        /// </summary>
        public IDisplayChip? RenderedDisplay
        {
            get
            {
                EmulationEngine? engine = _engine;
                if (!_inFront || engine == null) return ((IRenderedDisplayProvider)_computerEngine).RenderedDisplay;

                // The terminal runs on while the caller reads, so it gets a copy made between two runs.
                IDisplayChip? copy = null;
                engine.Invoke(() =>
                {
                    IDisplayChip? screen = engine.ActiveDisplay;
                    uint[]? pixels = screen?.GetDisplayBuffer();
                    if (screen != null && pixels != null) copy = new ScreenCopy(screen, pixels);
                });
                return copy;
            }
        }

        /// <summary>Finds every terminal in the catalogue.</summary>
        /// <returns>The terminals, in the catalogue's order.</returns>
        public IReadOnlyList<MachineCatalogueEntry> FindTerminals()
        {
            List<MachineCatalogueEntry> found = new List<MachineCatalogueEntry>();
            IReadOnlyList<MachineCatalogueEntry>? all = Catalogue?.Entries;
            for (int i = 0; all != null && i < all.Count; i++)
            {
                if (IsTerminal(all[i])) found.Add(all[i]);
            }
            return found;
        }

        /// <summary>
        /// Makes a terminal, plugs it into a console port of the running machine and puts it in front.
        /// The same terminal on the same port is only put in front.
        /// </summary>
        /// <param name="terminalId">The terminal's machine id, such as <c>tdv2200</c>.</param>
        /// <param name="portName">The console port, or null or empty for the machine's first console.</param>
        /// <param name="problem">Why it did not work, or an empty text.</param>
        /// <returns>True when the terminal is connected. When false, what was there before is unchanged.</returns>
        public bool TryConnect(string terminalId, string? portName, out string problem)
        {
            problem = string.Empty;
            MachineCatalogueEntry? entry = Catalogue?.FindById(terminalId);
            if (entry == null || !IsTerminal(entry))
            {
                problem = "'" + terminalId + "' is not a terminal. Terminals: " + ListOfIds() + ".";
                return false;
            }

            bool connected = false;
            string why = string.Empty;

            // The computer stands still meanwhile, so nothing it prints is missed or shown twice.
            _computerEngine.Invoke(() =>
            {
                lock (_gate) connected = Connect(entry, portName, out why);
            });
            problem = why;
            if (connected) OnChanged?.Invoke();
            return connected;
        }

        /// <summary>Takes the terminal away, if there is one, after saving its set-up memory.</summary>
        /// <returns>True when a terminal was connected.</returns>
        public bool Disconnect()
        {
            bool had;
            lock (_gate) had = TakeAway();
            if (had) OnChanged?.Invoke();
            return had;
        }

        /// <summary>Connects the terminal a machine's settings ask for, now and whenever they change.</summary>
        /// <param name="machine">The machine that was just attached to the computer's engine.</param>
        public void OnMachineAttached(object machine)
        {
            _choice = machine as IConsoleTerminalChoice;
            if (_choice == null) return;

            _choice.OnConsoleTerminalChanged += FollowChoice;
            if (_choice.ConsoleTerminal.Length > 0) FollowChoice(_choice.ConsoleTerminal);
        }

        /// <summary>Takes the terminal away because its computer is leaving.</summary>
        public void OnMachineDetached()
        {
            if (_choice != null) _choice.OnConsoleTerminalChanged -= FollowChoice;
            _choice = null;
            Disconnect();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            OnMachineDetached();
        }

        private void FollowChoice(string terminalId)
        {
            if (terminalId.Length == 0)
            {
                Disconnect();
            }
            else if (!TryConnect(terminalId, null, out string problem))
            {
                _output.WriteError("[console] The console stays on the text screen. " + problem);
            }
        }

        private bool Connect(MachineCatalogueEntry entry, string? portName, out string problem)
        {
            problem = string.Empty;
            IMachineConsole? port = _text.FindPort(portName);
            if (port == null)
            {
                problem = string.IsNullOrEmpty(portName)
                    ? "The machine has no console port."
                    : "The machine has no console port '" + portName + "'. console.list shows them.";
                return false;
            }

            if (_engine != null
                && string.Equals(TerminalId, entry.Id, StringComparison.OrdinalIgnoreCase)
                && string.Equals(PortName, port.Name, StringComparison.OrdinalIgnoreCase))
            {
                _inFront = true;
                return true;
            }

            object made;
            try
            {
                made = MachineSession.CreateMachine(entry);
            }
            catch (Exception ex)
            {
                problem = "The " + entry.DisplayName + " could not be made: " + (ex.InnerException ?? ex).Message;
                return false;
            }

            if (made is not MachineBase terminal || made is not IConsoleHost line || made is not IGraphicsMachine || made is not IInputMachine)
            {
                (made as IDisposable)?.Dispose();
                problem = "The " + entry.DisplayName + " has no line, screen or keyboard to use here.";
                return false;
            }

            if (terminal.HasMissingRequiredRoms)
            {
                problem = MissingRoms(entry, terminal);
                (made as IDisposable)?.Dispose();
                return false;
            }

            GiveSetupMemory(terminal, entry);
            EmulationEngine engine = new EmulationEngine { TextInputModeSource = _computerEngine.TextInputModeSource };

            // The engine makes the terminal's line known, so the cable can only go in after this.
            engine.AttachMachine(terminal);
            string lineName = line.PrimaryConsole.Name;
            if (!terminal.CharacterDevices.Attach(lineName, new ConsoleCable(port, line.PrimaryConsole as ISerialPort), "cable"))
            {
                engine.Dispose();
                (made as IDisposable)?.Dispose();
                problem = "The " + entry.DisplayName + " has no line '" + lineName + "' to put the cable in.";
                return false;
            }
            TakeAway();
            engine.Start();
            engine.SetAutoRun(true);

            _lineName = lineName;
            _terminal = terminal;
            _engine = engine;
            TerminalId = entry.Id;
            TerminalName = entry.DisplayName;
            PortName = port.Name;
            _inFront = true;
            return true;
        }

        // The console terminal is another unit than the user's own terminal of that kind, so it has a
        // set-up memory of its own, kept with the computer's. Until something is saved there it is a
        // copy of the user's own, switched online: a terminal in local mode shows nothing of its host.
        private void GiveSetupMemory(MachineBase terminal, MachineCatalogueEntry entry)
        {
            MachineBase? computer = _computerEngine.CurrentMachine;
            bool saved = false;
            if (computer != null && !MachineBase.NoBatteryInThisProcess)
            {
                terminal.NvramDirectoryOverride = Path.Combine(computer.NvramDirectory, SetupFolderPrefix + entry.Id);
                saved = terminal.LoadNonVolatileMemory() > 0;
            }

            if (!saved && terminal is IHostLineTerminal hostLine) hostLine.SwitchOnline();

            // The firmware reads its set-up memory when it starts.
            terminal.Reset();
        }

        private bool TakeAway()
        {
            EmulationEngine? engine = _engine;
            MachineBase? terminal = _terminal;
            if (engine == null || terminal == null) return false;

            _inFront = false;
            _engine = null;
            _terminal = null;
            TerminalId = string.Empty;
            TerminalName = string.Empty;
            PortName = string.Empty;

            engine.Stop();
            terminal.CharacterDevices.Detach(_lineName);
            terminal.SaveNonVolatileMemory(false);
            engine.Dispose();
            (terminal as IDisposable)?.Dispose();
            return true;
        }

        private static bool IsTerminal(MachineCatalogueEntry entry)
        {
            for (int i = 0; i < entry.Tags.Count; i++)
            {
                if (string.Equals(entry.Tags[i], TerminalTag, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private string ListOfIds()
        {
            IReadOnlyList<MachineCatalogueEntry> terminals = FindTerminals();
            if (terminals.Count == 0) return "none in this program";

            StringBuilder text = new StringBuilder();
            for (int i = 0; i < terminals.Count; i++)
            {
                if (i > 0) text.Append(", ");
                text.Append(terminals[i].Id);
            }
            return text.ToString();
        }

        private static string MissingRoms(MachineCatalogueEntry entry, MachineBase terminal)
        {
            StringBuilder text = new StringBuilder("The ").Append(entry.DisplayName).Append(" has no firmware; missing in its ROMs folder:");
            IReadOnlyList<RomSlotResult> report = terminal.RomReport;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].IsCritical) text.Append(' ').Append(report[i].Slot).Append(" (").Append(report[i].Description).Append(')');
            }
            return text.ToString();
        }

        /// <summary>One picture of the terminal's screen, for a reader on another thread.</summary>
        private sealed class ScreenCopy : IDisplayChip
        {
            private readonly uint[] _pixels;
            private readonly DisplayStatistics _statistics;

            public ScreenCopy(IDisplayChip screen, uint[] pixels)
            {
                Name = screen.Name;
                ChipType = screen.ChipType;
                Capabilities = screen.Capabilities;
                _statistics = screen.GetDisplayStatistics();
                _pixels = (uint[])pixels.Clone();
            }

            public string Name { get; }

            public string ChipType { get; }

            public bool IsEnabled { get; set; } = true;

            public DisplayCapabilities Capabilities { get; }

            public bool HasNewFrame => true;

            public uint[]? GetDisplayBuffer() => _pixels;

            public DisplayStatistics GetDisplayStatistics() => _statistics;

            public void SetActive(bool active)
            {
            }

            public void Reset()
            {
            }
        }
    }
}
