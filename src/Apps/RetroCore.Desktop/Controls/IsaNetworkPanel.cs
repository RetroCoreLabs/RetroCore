//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;
using RetroCore.Buses.Isa;
using RetroCore.Machines.Base.Network;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The network cards in a machine's card list, for the Ports page of the machine settings
    /// window: for each one what its network is, and nothing at all when no slot has a network card.
    /// </summary>
    /// <remarks>
    /// <para>Each card is drawn with the machine's own network settings (<c>net</c>,
    /// <c>net-device</c>, <c>net-forward</c>), so it offers what the machine takes. The adapter is
    /// shown for pcap only, the port forwards for the built-in NAT only.</para>
    /// <para>Control names, for tests and automation: <c>isa-slotN-net</c>,
    /// <c>isa-slotN-net-device</c> and <c>isa-slotN-net-forward-...</c>, and the title
    /// <c>isa-slotN-net-title</c>.</para>
    /// </remarks>
    public sealed class IsaNetworkPanel : StackPanel
    {
        // ── Fields ──

        /// <summary>The machine with the slots.</summary>
        private readonly IIsaCardMachine _cardMachine;

        /// <summary>The machine's network settings by the names of a card's; null where it has none.</summary>
        private readonly MachineOptionDescriptor?[] _options;

        /// <summary>The cards shown now.</summary>
        private readonly List<CardEditor> _editors = new List<CardEditor>();

        /// <summary>The card list; set by <see cref="Rebuild"/>.</summary>
        private IsaCardSetup? _setup;

        // ── Delegates ──

        /// <summary>
        /// Told that the user changed a card's network.
        /// </summary>
        public delegate void NetworkChangedHandler();

        // ── Events ──

        /// <summary>
        /// Raised when the user changes what a card's network is; it is already in the card list.
        /// </summary>
        public event NetworkChangedHandler? NetworkChanged;

        // ── Constructors ──

        /// <summary>
        /// Builds the panel; it shows nothing until <see cref="Rebuild"/> gives it a card list.
        /// </summary>
        /// <param name="cardMachine">
        /// The machine with the slots.
        /// </param>
        /// <param name="options">
        /// All the machine's settings; the network ones are taken from them.
        /// </param>
        public IsaNetworkPanel(IIsaCardMachine cardMachine, IReadOnlyList<MachineOptionDescriptor> options)
        {
            _cardMachine = cardMachine ?? throw new ArgumentNullException(nameof(cardMachine));
            if (options == null) throw new ArgumentNullException(nameof(options));
            _options = new MachineOptionDescriptor?[IsaCardSetup.NetworkSettingNames.Count];
            for (int n = 0; n < _options.Length; n++)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].Name == IsaCardSetup.NetworkSettingNames[n]) _options[n] = options[i];
                }
            }
            Spacing = 8;
        }

        // ── Public methods ──

        /// <summary>
        /// Draws the network cards of a card list again.
        /// </summary>
        /// <param name="setup">
        /// The card list.
        /// </param>
        public void Rebuild(IsaCardSetup setup)
        {
            _setup = setup ?? throw new ArgumentNullException(nameof(setup));
            _editors.Clear();
            Children.Clear();
            for (int slot = 1; slot <= setup.SlotCount; slot++)
            {
                IsaCardInfo? info = setup.IsEmpty(slot) ? null : _cardMachine.CardCatalogue.Find(setup.CardIn(slot));
                if (info != null && info.Identity.IsNetworkCard)
                {
                    Children.Add(BuildCard(setup, slot, info));
                }
            }
        }

        /// <summary>
        /// Puts what the editors show into the card list; a card with no network is stored as not
        /// set, so the list names only real changes.
        /// </summary>
        public void Capture()
        {
            if (_setup == null)
            {
                return;
            }
            for (int i = 0; i < _editors.Count; i++)
            {
                CardEditor editor = _editors[i];
                for (int n = 0; n < editor.Readers.Length; n++)
                {
                    MachineOptionEditors.ValueReader? reader = editor.Readers[n];
                    if (reader == null) continue;
                    string value = reader();
                    _setup.SetNetworkSetting(editor.Slot, IsaCardSetup.NetworkSettingNames[n],
                        string.Equals(value, _options[n]!.Default, StringComparison.OrdinalIgnoreCase) ? null : value);
                }
                // Port forwards are for the built-in NAT only; hidden rows of another network are
                // not kept, they would stop the machine from starting.
                if (_setup.NetworkSetting(editor.Slot, HostNetworkOptions.Net) != HostNetworkOptions.Nat)
                {
                    _setup.SetNetworkSetting(editor.Slot, HostNetworkOptions.NetForward, null);
                }
            }
        }

        /// <summary>
        /// Checks every card's network settings as the machine does when it is given them.
        /// </summary>
        /// <returns>
        /// The first problem in plain words, naming the card; null when all are valid.
        /// </returns>
        public string? FindError()
        {
            if (_setup == null)
            {
                return null;
            }
            Capture();
            for (int i = 0; i < _editors.Count; i++)
            {
                int slot = _editors[i].Slot;
                CardNetworkSettings settings = new CardNetworkSettings(
                    _setup.NetworkSetting(slot, HostNetworkOptions.Net),
                    _setup.NetworkSetting(slot, HostNetworkOptions.NetDevice),
                    _setup.NetworkSetting(slot, HostNetworkOptions.NetForward));
                if (!settings.Check(out string error))
                {
                    return _editors[i].Title + ": " + error;
                }
            }
            return null;
        }

        // ── Private methods ──

        /// <summary>
        /// One network card: which slot and card it is, and its settings.
        /// </summary>
        private Border BuildCard(IsaCardSetup setup, int slot, IsaCardInfo info)
        {
            string prefix = "isa-slot" + slot.ToString(CultureInfo.InvariantCulture) + "-";
            string title = "Network — slot " + slot.ToString(CultureInfo.InvariantCulture) + ", " + IsaCardSetup.CardName(info);
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(new TextBlock
            {
                Name = prefix + "net-title",
                Text = title,
                Foreground = Themes.ThemeBrushes.Accent,
                FontWeight = FontWeight.Bold,
                TextWrapping = TextWrapping.Wrap,
            });

            CardEditor editor = new CardEditor(slot, title, _options.Length);
            Control?[] rows = new Control?[_options.Length];
            ComboBox? network = null;
            for (int n = 0; n < _options.Length; n++)
            {
                MachineOptionDescriptor? option = _options[n];
                if (option == null) continue;
                string current = setup.NetworkSetting(slot, option.Name) ?? option.Default;
                string name = prefix + option.Name;
                Control control;
                if (option.Name == HostNetworkOptions.Net)
                {
                    network = BuildNetworkChoice(option, current, name);
                    ComboBox picked = network;
                    editor.Readers[n] = () => OptionChoiceCombo.ReadValue(picked);
                    control = network;
                }
                else
                {
                    control = MachineOptionEditors.Build(option, current, name, out MachineOptionEditors.ValueReader reader);
                    editor.Readers[n] = reader;
                }
                StackPanel row = new StackPanel { Spacing = 4 };
                row.Children.Add(control);
                row.Children.Add(new TextBlock
                {
                    Text = option.Description,
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                });
                rows[n] = row;
                panel.Children.Add(row);
            }
            if (network != null)
            {
                ShowRowsFor(rows, OptionChoiceCombo.ReadValue(network));
                network.SelectionChanged += (_, _) =>
                {
                    ShowRowsFor(rows, OptionChoiceCombo.ReadValue(network));
                    Capture();
                    NetworkChanged?.Invoke();
                };
            }
            _editors.Add(editor);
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

        // The networks the machine offers, and the saved one when it is not among them (a link
        // such as tcp:HOST:PORT), so opening and saving the window never changes it.
        private static ComboBox BuildNetworkChoice(MachineOptionDescriptor option, string current, string name)
        {
            List<OptionChoiceCombo.OptionChoice> choices = new List<OptionChoiceCombo.OptionChoice>(option.Values.Count + 1);
            bool known = false;
            for (int i = 0; i < option.Values.Count; i++)
            {
                choices.Add(new OptionChoiceCombo.OptionChoice(option.Values[i], option.ValueDescriptions[i], option.ValueLabels[i]));
                known |= string.Equals(option.Values[i], current, StringComparison.OrdinalIgnoreCase);
            }
            if (!known)
            {
                choices.Add(new OptionChoiceCombo.OptionChoice(current, "Saved setting."));
            }
            ComboBox combo = OptionChoiceCombo.BuildFromChoices(choices, current);
            combo.Name = name;
            return combo;
        }

        // The adapter is for pcap, the port forwards are for the built-in NAT.
        private void ShowRowsFor(Control?[] rows, string net)
        {
            for (int n = 0; n < rows.Length; n++)
            {
                if (rows[n] == null) continue;
                string name = _options[n]!.Name;
                rows[n]!.IsVisible = name == HostNetworkOptions.Net
                    || (name == HostNetworkOptions.NetDevice && net == HostNetworkOptions.Pcap)
                    || (name == HostNetworkOptions.NetForward && net == HostNetworkOptions.Nat);
            }
        }

        // ── Nested types ──

        /// <summary>
        /// One network card shown.
        /// </summary>
        private sealed class CardEditor
        {
            public CardEditor(int slot, string title, int settings)
            {
                Slot = slot;
                Title = title;
                Readers = new MachineOptionEditors.ValueReader?[settings];
            }

            public int Slot { get; }

            public string Title { get; }

            /// <summary>
            /// Reads each setting from its editor, in the order of the setting names.
            /// </summary>
            public MachineOptionEditors.ValueReader?[] Readers { get; }
        }
    }
}
