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
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Machines;

using RetroCore.Buses.Isa;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The Cards page of the machine settings window, for a machine with ISA slots: one dropdown per
    /// slot with every card the machine can build, under it one dropdown per jumper with its real
    /// choices (default setting picked), the problems with each slot, and the list as an
    /// <c>.ini</c> line.
    /// </summary>
    /// <remarks>
    /// <para>Clashes and other problems show under the slot in plain words but never stop a save
    /// (ISA design, phase 2, decision D4). All the text comes from the shared card list model
    /// (<see cref="IsaCardSetup"/>), the same text the <c>isa.slots</c> command prints.</para>
    /// <para>The serial ports of the cards are on the Ports page: this panel owns that page's
    /// <see cref="SerialPorts"/> panel and draws it again whenever a card or a jumper changes.</para>
    /// <para>Control names, for tests and automation: a slot is <c>isa-slotN</c>, its card dropdown
    /// <c>isa-slotN-card</c>, a jumper <c>isa-slotN-JUMPER</c>, the slot's warnings
    /// <c>isa-slotN-warning</c>, what the jumpers do not say <c>isa-slotN-details</c>, the
    /// problems of a saved list <c>isa-problems</c>, the Default cards button
    /// <c>isa-default-cards</c>, and the .ini line <c>isa-ini-line</c>.</para>
    /// </remarks>
    public sealed class IsaCardsPanel : StackPanel
    {
        // ── Fields ──

        /// <summary>The machine with the slots.</summary>
        private readonly IIsaCardMachine _cardMachine;

        /// <summary>The machine's id, for the .ini line.</summary>
        private readonly string _machineId;

        /// <summary>The slots, one bordered panel each; rebuilt on every change.</summary>
        private readonly StackPanel _slotsPanel = new StackPanel { Spacing = 8 };

        /// <summary>The card list as a line of an .ini startup script.</summary>
        private readonly SelectableTextBlock _iniLine = new SelectableTextBlock
        {
            Name = "isa-ini-line",
            FontFamily = UiParts.MonoFont,
            TextWrapping = TextWrapping.Wrap,
        };

        /// <summary>The card list being edited.</summary>
        private IsaCardSetup _setup;

        // ── Constructors ──

        /// <summary>
        /// Builds the page, starting from the saved card list, or from the cards the machine has now
        /// when none was saved.
        /// </summary>
        /// <param name="cardMachine">
        /// The machine, for its slots, the cards it can build, and the cards it has now.
        /// </param>
        /// <param name="savedCards">
        /// The saved card list, or null when none was saved.
        /// </param>
        /// <param name="savedCardsVersion">
        /// The version the card list was saved in (<see cref="IsaCardSetup.CurrentListVersion"/>),
        /// or 0 for a list saved before 2026-11-18.
        /// </param>
        /// <param name="machineId">
        /// The machine's id, used in the .ini line.
        /// </param>
        /// <param name="connectionOption">
        /// The machine's serial connection setting, which every serial port of a card offers; null
        /// when the machine has none.
        /// </param>
        /// <param name="options">
        /// All the machine's settings, for the network settings a network card offers.
        /// </param>
        public IsaCardsPanel(
            IIsaCardMachine cardMachine,
            IReadOnlyList<IsaSlotEntry>? savedCards,
            int savedCardsVersion,
            string machineId,
            MachineOptionDescriptor? connectionOption,
            IReadOnlyList<MachineOptionDescriptor> options)
        {
            _cardMachine = cardMachine ?? throw new ArgumentNullException(nameof(cardMachine));
            _machineId = machineId ?? throw new ArgumentNullException(nameof(machineId));
            SerialPorts = new IsaSerialPortsPanel(cardMachine, connectionOption);
            SerialPorts.PortsChanged += UpdateIniLine;
            Network = new IsaNetworkPanel(cardMachine, options);
            Network.NetworkChanged += UpdateIniLine;
            Spacing = 12;

            List<string> problems = new List<string>();
            _setup = savedCards == null ? cardMachine.CurrentCardSetup() : IsaCardSetup.FromEntries(cardMachine, savedCards, savedCardsVersion, problems);
            // Moves start from the list as it opens: a card the machine put in last must not take
            // the settings of the first card taken out here (decision D5).
            _setup.ForgetMoves();

            Children.Add(new TextBlock
            {
                Text = "Any card may go in any slot. A clash, or a card that does not fit its slot, is shown under the slot, and the list is saved anyway.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            if (problems.Count > 0)
            {
                // What the saved list held that could not be read; that part is left out.
                Children.Add(new TextBlock
                {
                    Name = "isa-problems",
                    Text = string.Join("\n", problems),
                    Foreground = Themes.ThemeBrushes.Error,
                    TextWrapping = TextWrapping.Wrap,
                });
            }
            Button defaults = new Button { Name = "isa-default-cards", Content = "Default cards" };
            defaults.Click += (_, _) =>
            {
                _setup = cardMachine.DefaultCardSetup();
                _setup.ForgetMoves();
                Rebuild(false);
            };
            Children.Add(defaults);
            Children.Add(_slotsPanel);
            Children.Add(new TextBlock
            {
                Text = "The same cards, as a line of a startup script:",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
            });
            Children.Add(_iniLine);

            Rebuild(false);
        }

        // ── Properties ──

        /// <summary>
        /// Gets the serial ports of the cards in the list, for the Ports page.
        /// </summary>
        public IsaSerialPortsPanel SerialPorts { get; }

        /// <summary>
        /// Gets the network cards in the list with their settings, for the Ports page.
        /// </summary>
        public IsaNetworkPanel Network { get; }

        // ── Public methods ──

        /// <summary>
        /// Gets the card list as the settings file keeps it, with what the serial port editors show.
        /// </summary>
        /// <returns>
        /// One entry per fitted slot (<see cref="IsaCardSetup.ToEntries"/>).
        /// </returns>
        public List<IsaSlotEntry> ToEntries()
        {
            SerialPorts.Capture();
            Network.Capture();
            return _setup.ToEntries(_cardMachine.CardCatalogue);
        }

        /// <summary>
        /// Gets the card list as start arguments, with what the serial port editors show: the list
        /// version first, then one argument per slot.
        /// </summary>
        /// <returns>
        /// For example <c>--isa-list=4 --isa1=serial --isa2=empty ...</c>, one argument per entry.
        /// </returns>
        public List<string> ToArgs()
        {
            SerialPorts.Capture();
            Network.Capture();
            string[] cards = _setup.ToArgs(_cardMachine.CardCatalogue);
            List<string> args = new List<string>(cards.Length + 1) { IsaCardSetup.ListVersionArg() };
            args.AddRange(cards);
            return args;
        }

        // ── Private methods ──

        /// <summary>
        /// Draws the slots, the serial ports and the .ini line again from <see cref="_setup"/>.
        /// </summary>
        /// <param name="keepPorts">
        /// True to put what the serial port editors show now into the list first (a card or a
        /// jumper changed); false when the list was replaced as a whole.
        /// </param>
        private void Rebuild(bool keepPorts)
        {
            if (keepPorts)
            {
                SerialPorts.Capture();
                Network.Capture();
            }
            IsaCardCatalogue catalogue = _cardMachine.CardCatalogue;
            List<IsaSetupWarning> warnings = _setup.FindWarnings(catalogue, _cardMachine.GetCardForPlanning);

            _slotsPanel.Children.Clear();
            for (int slot = 1; slot <= _setup.SlotCount; slot++)
            {
                _slotsPanel.Children.Add(BuildSlot(_setup, slot, catalogue, warnings));
            }

            SerialPorts.Rebuild(_setup);
            Network.Rebuild(_setup);
            UpdateIniLine();
        }

        /// <summary>
        /// One slot: its number and width, a dropdown of every card the machine can build, the
        /// card's jumpers as dropdowns of their real choices, and the warnings about the slot.
        /// </summary>
        private Border BuildSlot(IsaCardSetup setup, int slot, IsaCardCatalogue catalogue, List<IsaSetupWarning> warnings)
        {
            string prefix = "isa-slot" + slot.ToString(System.Globalization.CultureInfo.InvariantCulture);
            IsaSlotWidth width = setup.SlotWidth(slot);
            StackPanel panel = new StackPanel { Spacing = 6 };

            ComboBox card = new ComboBox
            {
                Name = prefix + "-card",
                MinWidth = 380,
                MaxWidth = 560,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<OptionChoiceCombo.OptionChoice>(OptionChoiceCombo.BuildItem, true),
            };
            card.Items.Add(new OptionChoiceCombo.OptionChoice("", "No card in this slot.", "(empty)"));
            int selected = setup.IsEmpty(slot) ? 0 : -1;
            for (int i = 0; i < catalogue.Count; i++)
            {
                IsaCardInfo info = catalogue[i];
                // Every card is offered in every slot (decision D4); one that does not fit says so.
                string fits = info.FitsSlot(width) ? "." : ", which does not fit an 8-bit slot.";
                card.Items.Add(new OptionChoiceCombo.OptionChoice(info.Identity.Id, (int)info.Identity.Width + "-bit card" + fits, IsaCardSetup.CardName(info)));
                if (selected < 0 && string.Equals(info.Identity.Id, setup.CardIn(slot), StringComparison.OrdinalIgnoreCase))
                {
                    selected = card.Items.Count - 1;
                }
            }
            if (selected < 0)
            {
                card.Items.Add(new OptionChoiceCombo.OptionChoice(setup.CardIn(slot), "This machine cannot build this card.", setup.CardIn(slot)));
                selected = card.Items.Count - 1;
            }
            card.SelectedIndex = selected;
            card.SelectionChanged += (_, _) =>
            {
                string id = OptionChoiceCombo.ReadValue(card);
                // The port editors are read before the card changes, so a card taken out keeps
                // what its ports were last set to and a card moved to another slot takes it
                // along (decision D5). Reading them after would write the old card's ports into
                // the slot's new card.
                SerialPorts.Capture();
                Network.Capture();
                if (id.Length == 0)
                {
                    setup.ClearSlot(slot);
                }
                else
                {
                    setup.SetCard(slot, id);
                }
                Rebuild(false);
            };

            StackPanel header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            header.Children.Add(new TextBlock
            {
                Text = "Slot " + slot + " (" + (int)width + "-bit)",
                Foreground = Themes.ThemeBrushes.Accent,
                FontWeight = FontWeight.Bold,
                MinWidth = 110,
                VerticalAlignment = VerticalAlignment.Center,
            });
            header.Children.Add(card);
            panel.Children.Add(header);

            IsaCardInfo? fitted = setup.IsEmpty(slot) ? null : catalogue.Find(setup.CardIn(slot));
            if (fitted != null)
            {
                IsaJumperSettings settings = setup.SettingsIn(slot, catalogue)!;
                for (int j = 0; j < fitted.Jumpers.Length; j++)
                {
                    IsaJumperAttribute jumper = fitted.Jumpers[j];
                    string machineDefault = IsaCardSetup.MachineDefaultJumper(_cardMachine.DefaultCardSetup(), catalogue, slot, fitted.Identity.Id, jumper);
                    panel.Children.Add(BuildJumper(setup, slot, prefix, jumper, settings.Get(jumper.Name), machineDefault));
                }
                // What the jumpers do not say, for example an NE2000's station address.
                string details = _cardMachine.CardDetails(setup, slot);
                if (details.Length > 0)
                {
                    panel.Children.Add(new TextBlock
                    {
                        Name = prefix + "-details",
                        Text = details,
                        Foreground = Themes.ThemeBrushes.SecondaryText,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(118, 0, 0, 0),
                    });
                }
            }

            List<string> about = new List<string>();
            for (int w = 0; w < warnings.Count; w++)
            {
                if (warnings[w].IsAbout(slot))
                {
                    about.Add(warnings[w].Text);
                }
            }
            panel.Children.Add(new TextBlock
            {
                Name = prefix + "-warning",
                Text = string.Join("\n", about),
                Foreground = Themes.ThemeBrushes.Warning,
                TextWrapping = TextWrapping.Wrap,
                IsVisible = about.Count > 0,
            });

            return new Border
            {
                Name = prefix,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Thickness(1),
                Child = panel,
            };
        }

        /// <summary>
        /// One jumper: its label and a dropdown of its real choices, hexadecimal ones shown with an
        /// h (<c>300h</c>), the card's factory setting and the machine's default marked; picking
        /// one changes the list.
        /// </summary>
        /// <remarks>
        /// The factory setting is the card's own; the machine's default is what its default card
        /// list sets (the PC/AT fits its NE2000 on IRQ 2, the card's factory setting is IRQ 3), see
        /// <see cref="IsaCardSetup.MachineDefaultJumper"/>.
        /// </remarks>
        private Control BuildJumper(IsaCardSetup setup, int slot, string prefix, IsaJumperAttribute jumper, string current, string machineDefault)
        {
            ComboBox combo = new ComboBox
            {
                Name = prefix + "-" + jumper.Name,
                MinWidth = 220,
                MaxWidth = 560,
                ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<OptionChoiceCombo.OptionChoice>(OptionChoiceCombo.BuildItem, true),
            };
            string[] choices = jumper.GetChoices();
            int selected = 0;
            for (int i = 0; i < choices.Length; i++)
            {
                bool isFactory = string.Equals(choices[i], jumper.Default, StringComparison.OrdinalIgnoreCase);
                bool isMachineDefault = string.Equals(choices[i], machineDefault, StringComparison.OrdinalIgnoreCase);
                string about = isFactory && isMachineDefault ? "Factory setting, and this machine's default."
                    : isFactory ? "Factory setting."
                    : isMachineDefault ? "This machine's default."
                    : "";
                combo.Items.Add(new OptionChoiceCombo.OptionChoice(choices[i], about, IsaCardSetup.ChoiceText(jumper, choices[i])));
                if (string.Equals(choices[i], current, StringComparison.OrdinalIgnoreCase))
                {
                    selected = i;
                }
            }
            combo.SelectedIndex = selected;
            string name = jumper.Name;
            combo.SelectionChanged += (_, _) =>
            {
                setup.SetJumper(slot, name, OptionChoiceCombo.ReadValue(combo));
                Rebuild(true);
            };

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(118, 0, 0, 0) };
            row.Children.Add(new TextBlock
            {
                Text = jumper.Label,
                MinWidth = 110,
                VerticalAlignment = VerticalAlignment.Center,
            });
            row.Children.Add(combo);
            return row;
        }

        /// <summary>
        /// Shows the card list as a line of an .ini startup script.
        /// </summary>
        private void UpdateIniLine()
        {
            _iniLine.Text = _setup.ToIniLine(_machineId, _cardMachine.CardCatalogue);
        }
    }
}
