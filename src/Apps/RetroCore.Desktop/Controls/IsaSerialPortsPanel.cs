//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;

using RetroCore.Buses.Isa;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The serial ports of the cards in a machine's card list, for the Ports page of the machine
    /// settings window: every serial port of every card in the list, with what it is connected to.
    /// </summary>
    /// <remarks>
    /// <para>Each port is drawn with the machine's own serial connection setting
    /// (<see cref="IIsaCardMachine.SerialConnectionOptionName"/>), so it offers what the machine
    /// takes. The card list itself is <see cref="IsaCardsPanel"/>, which draws this panel again
    /// whenever a card or a jumper changes.</para>
    /// <para>Control names, for tests and automation: a port's dropdown is
    /// <c>isa-slotN-portM</c> and its title <c>isa-slotN-portM-title</c>; the line shown when no
    /// card has a serial port is <c>isa-no-ports</c>.</para>
    /// </remarks>
    public sealed class IsaSerialPortsPanel : StackPanel
    {
        // ── Fields ──

        /// <summary>The machine with the slots.</summary>
        private readonly IIsaCardMachine _cardMachine;

        /// <summary>The setting whose choices a serial port offers, or null when the machine has none.</summary>
        private readonly MachineOptionDescriptor? _connectionOption;

        /// <summary>The port panels, one per port; rebuilt on every change.</summary>
        private readonly StackPanel _portsPanel = new StackPanel { Spacing = 8 };

        /// <summary>The port editors shown now, so their values survive a rebuild.</summary>
        private readonly List<PortEditor> _portEditors = new List<PortEditor>();

        /// <summary>The card list the ports belong to; set by <see cref="Rebuild"/>.</summary>
        private IsaCardSetup? _setup;

        // ── Delegates ──

        /// <summary>
        /// Told that the user changed what a serial port is connected to.
        /// </summary>
        public delegate void PortsChangedHandler();

        // ── Events ──

        /// <summary>
        /// Raised when the user changes what a serial port is connected to; the port's setting is
        /// already in the card list.
        /// </summary>
        public event PortsChangedHandler? PortsChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds the panel; it shows nothing until <see cref="Rebuild"/> gives it a card list.
        /// </summary>
        /// <param name="cardMachine">
        /// The machine with the slots.
        /// </param>
        /// <param name="connectionOption">
        /// The machine's serial connection setting, or null when it has none.
        /// </param>
        public IsaSerialPortsPanel(IIsaCardMachine cardMachine, MachineOptionDescriptor? connectionOption)
        {
            _cardMachine = cardMachine ?? throw new ArgumentNullException(nameof(cardMachine));
            _connectionOption = connectionOption;
            Spacing = 8;
            Children.Add(new TextBlock
            {
                Text = "Every serial port of every card in the list, with what it is connected to.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            Children.Add(_portsPanel);
        }

        // ── Public methods ──

        /// <summary>
        /// Draws the ports of a card list again.
        /// </summary>
        /// <param name="setup">
        /// The card list.
        /// </param>
        public void Rebuild(IsaCardSetup setup)
        {
            _setup = setup ?? throw new ArgumentNullException(nameof(setup));
            _portEditors.Clear();
            _portsPanel.Children.Clear();
            List<IsaPlannedSerialPort> ports = setup.SerialPorts(_cardMachine.CardCatalogue, _cardMachine.GetCardForPlanning);
            if (ports.Count == 0)
            {
                _portsPanel.Children.Add(new TextBlock
                {
                    Name = "isa-no-ports",
                    Text = "No card in the list has a serial port.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                });
            }
            for (int i = 0; i < ports.Count; i++)
            {
                _portsPanel.Children.Add(BuildPort(ports[i]));
            }
        }

        /// <summary>
        /// Puts what the port editors show into the card list; a port left at the machine's
        /// default is stored as not set, so the list names only real changes.
        /// </summary>
        public void Capture()
        {
            if (_setup == null)
            {
                return;
            }
            string fallback = _cardMachine.DefaultSerialConnection;
            for (int i = 0; i < _portEditors.Count; i++)
            {
                PortEditor editor = _portEditors[i];
                string text = editor.Reader();
                _setup.SetPortConnection(editor.Slot, editor.Port,
                    text.Length == 0 || string.Equals(text, fallback, StringComparison.OrdinalIgnoreCase) ? null : text);
            }
        }

        /// <summary>
        /// Checks every port the same way as the machine's own setting for it, so a telnet server
        /// with no port number is not saved.
        /// </summary>
        /// <param name="machineType">
        /// The machine class whose option declarations check the value.
        /// </param>
        /// <returns>
        /// The first problem in plain words, naming the port; null when every port is valid.
        /// </returns>
        public string? FindError(Type machineType)
        {
            if (_connectionOption == null)
            {
                return null;
            }
            for (int i = 0; i < _portEditors.Count; i++)
            {
                PortEditor editor = _portEditors[i];
                Dictionary<string, string> one = new Dictionary<string, string> { [_connectionOption.Name] = editor.Reader() };
                MachineOptionParser.BuildArgs(machineType, one, out IReadOnlyList<string> portErrors);
                if (portErrors.Count > 0)
                {
                    return editor.GuestName + " (slot " + editor.Slot + ", serial port " + editor.Port + "): " + portErrors[0];
                }
            }
            return null;
        }

        // ── Private methods ──

        /// <summary>
        /// One serial port: which slot, card and guest name it is, and what it is connected to.
        /// </summary>
        private Border BuildPort(IsaPlannedSerialPort port)
        {
            string prefix = "isa-slot" + port.Slot.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "-port" + port.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock
            {
                Name = prefix + "-title",
                Text = port.GuestName + " — slot " + port.Slot + ", " + port.CardName + ", serial port " + port.Number,
                Foreground = Themes.ThemeBrushes.Accent,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
            });
            if (_connectionOption == null)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "This machine has no setting for what a serial port is connected to.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                });
            }
            else
            {
                string current = port.Connection ?? _cardMachine.DefaultSerialConnection;
                panel.Children.Add(MachineOptionEditors.BuildChoice(_connectionOption, current, prefix, OnPortEdited, out MachineOptionEditors.ValueReader reader));
                _portEditors.Add(new PortEditor(port.Slot, port.Number, port.GuestName, reader));
            }
            return new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Child = panel,
            };
        }

        /// <summary>
        /// A port editor changed: keep its value in the list and tell the card list.
        /// </summary>
        private void OnPortEdited()
        {
            Capture();
            PortsChanged?.Invoke();
        }

        // ── Nested types ──

        /// <summary>
        /// One serial port editor shown, and the port it sets.
        /// </summary>
        private sealed class PortEditor
        {
            public PortEditor(int slot, int port, string guestName, MachineOptionEditors.ValueReader reader)
            {
                Slot = slot;
                Port = port;
                GuestName = guestName;
                Reader = reader;
            }

            /// <summary>
            /// The slot of the card the port is on.
            /// </summary>
            public int Slot { get; }

            /// <summary>
            /// The port's number on its card, from 1.
            /// </summary>
            public int Port { get; }

            /// <summary>
            /// The port's name in the guest (COM1).
            /// </summary>
            public string GuestName { get; }

            /// <summary>
            /// Reads the port's setting from its editor.
            /// </summary>
            public MachineOptionEditors.ValueReader Reader { get; }
        }
    }
}
