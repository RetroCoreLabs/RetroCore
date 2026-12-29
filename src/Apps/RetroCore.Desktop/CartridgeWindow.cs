//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using RetroCore.Machines.Base;
using RetroCore.Media.Catalogue;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows the machine's cartridge slot and the cartridge in it, and inserts and ejects cartridges:
    /// bundled built-ins or an image from a file.
    /// </summary>
    /// <remarks>
    /// Three cards, top to bottom:
    ///  - Inserted cartridge: its name, where it came from, an Eject button, and the details the
    ///    machine reports about it (hardware type, size, banks, socket, ROM header and so on).
    ///  - Insert: "Insert from file…" with the accepted file types, and one row per built-in.
    ///  - Slot: what the machine declares about the slot (file types, hot-swap, reset).
    ///
    /// Everything shown comes from the shared <see cref="CartridgeInspection.Describe"/>, read on the
    /// emulation thread; this window only lays it out. Cartridges are deliberately separate from the
    /// Storage window, which handles only disk and tape media: a cartridge remaps the machine's
    /// hardware, not just its media. This replaces the legacy Cartridge Information window.
    /// </remarks>
    public sealed class CartridgeWindow : Window
    {
        /// <summary>
        /// The attached machine, or <c>null</c> when none.
        /// </summary>
        private readonly MachineBase? _machine;

        /// <summary>
        /// The machine's cartridge capability, or <c>null</c> when it has no slot.
        /// </summary>
        private readonly ICartridgeMachine? _cart;

        /// <summary>
        /// Runs work exclusively with the emulation tick, so reads and the insert-and-reboot never
        /// race the CPU thread. Falls back to a direct call when not supplied.
        /// </summary>
        private readonly System.Action<System.Action>? _runExclusive;

        /// <summary>
        /// The content container, rebuilt after every insert or eject.
        /// </summary>
        private readonly StackPanel _body;

        /// <summary>
        /// Raised after a file cartridge is inserted or the slot is emptied, so the host can persist it.
        /// </summary>
        /// <param name="insertedFilePath">
        /// The inserted cartridge image path, or <c>null</c> when ejected or a built-in was inserted
        /// (built-ins have no file path to persist).
        /// </param>
        public delegate void CartridgeChanged(string? insertedFilePath);

        /// <summary>
        /// Invoked after each insert or eject so the host can persist the new state.
        /// </summary>
        public event CartridgeChanged? MediaChanged;

        /// <summary>
        /// Builds the cartridge window for the given machine.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or <c>null</c> when none is attached.
        /// </param>
        /// <param name="runExclusive">
        /// Runs work serialized with the emulation tick (typically <c>EmulationEngine.Invoke</c>), or
        /// <c>null</c> to run it directly.
        /// </param>
        public CartridgeWindow(MachineBase? machine, System.Action<System.Action>? runExclusive = null)
        {
            _machine = machine;
            _cart = machine as ICartridgeMachine;
            _runExclusive = runExclusive;

            Title = "Cartridge";
            Width = 560;
            Height = 560;
            MinWidth = 420;
            MinHeight = 320;
            Background = Themes.ThemeBrushes.WindowBackground;

            _body = new StackPanel { Margin = new Thickness(16) };
            Content = new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };

            Build();
        }

        /// <summary>
        /// Gets the report the window shows now; refreshed after every insert or eject.
        /// </summary>
        public CartridgeReport Report { get; private set; } = null!;

        /// <summary>
        /// Rebuilds the window content from the machine's current cartridge state.
        /// </summary>
        private void Build()
        {
            CartridgeReport report = null!;
            MachineBase? machine = _machine;
            RunExclusive(() => report = CartridgeInspection.Describe(machine));
            Report = report;

            _body.Children.Clear();

            if (!report.HasSlot)
            {
                _body.Children.Add(UiParts.Card(new TextBlock
                {
                    Text = _machine == null
                        ? "No machine is attached."
                        : "The current machine has no cartridge slot.",
                    Foreground = Themes.ThemeBrushes.SecondaryText,
                    TextWrapping = TextWrapping.Wrap,
                }));
                return;
            }

            _body.Children.Add(BuildInsertedCard(report.Current));
            _body.Children.Add(BuildInsertCard());

            StackPanel slot = new StackPanel();
            slot.Children.Add(UiParts.SectionTitle("Slot"));
            slot.Children.Add(UiParts.DetailGrid(report.Slot));
            _body.Children.Add(UiParts.Card(slot));
        }

        /// <summary>
        /// Builds the card for the inserted cartridge: name, source, Eject, and its details.
        /// </summary>
        /// <param name="current">
        /// The inserted cartridge, or <c>null</c> when the slot is empty.
        /// </param>
        /// <returns>
        /// The card.
        /// </returns>
        private Border BuildInsertedCard(CartridgeInfo? current)
        {
            StackPanel panel = new StackPanel();
            panel.Children.Add(UiParts.SectionTitle("Inserted cartridge"));

            StackPanel identity = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(new TextBlock
            {
                Text = current == null ? "Slot is empty" : current.Name,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                Foreground = current == null ? Themes.ThemeBrushes.SecondaryText : Themes.ThemeBrushes.Accent,
                TextWrapping = TextWrapping.Wrap,
            });
            if (current != null)
            {
                identity.Children.Add(UiParts.Caption(current.IsBuiltIn ? "Built-in cartridge" : "Loaded from a file"));
            }

            Button eject = new Button
            {
                Content = "Eject",
                IsEnabled = current != null,
                VerticalAlignment = VerticalAlignment.Center,
            };
            eject.Click += OnEjectClicked;

            Grid header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            Grid.SetColumn(identity, 0);
            StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            AddCartridgeButtons(buttons);
            buttons.Children.Add(eject);
            Grid.SetColumn(buttons, 1);
            header.Children.Add(identity);
            header.Children.Add(buttons);
            panel.Children.Add(header);

            if (current != null && current.Details.Count > 0)
            {
                Grid details = UiParts.DetailGrid(current.Details);
                details.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(details);
            }
            return UiParts.Card(panel);
        }

        /// <summary>
        /// Adds one button for each button the inserted cartridge itself has, such as Freeze. The command
        /// <c>machine.cartridge.press</c> does the same.
        /// </summary>
        /// <param name="row">
        /// The row they go in.
        /// </param>
        private void AddCartridgeButtons(StackPanel row)
        {
            if (_machine is not ICartridgeButtonMachine machine)
            {
                return;
            }
            IReadOnlyList<string> names = System.Array.Empty<string>();
            RunExclusive(() => names = machine.CartridgeButtons);
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i];
                Button button = new Button { Content = name, VerticalAlignment = VerticalAlignment.Center };
                button.Click += (_, _) => RunExclusive(() => machine.PressCartridgeButton(name));
                row.Children.Add(button);
            }
        }

        /// <summary>
        /// Builds the card that inserts a cartridge from a file or a built-in.
        /// </summary>
        /// <returns>
        /// The card.
        /// </returns>
        private Border BuildInsertCard()
        {
            StackPanel panel = new StackPanel { Spacing = 6 };
            panel.Children.Add(UiParts.SectionTitle("Insert"));

            Button fromFile = new Button { Content = "Insert from file…", VerticalAlignment = VerticalAlignment.Center };
            fromFile.Click += OnInsertFromFileClicked;
            string? types = CartridgeInspection.FindDetail(Report.Slot, "File types");
            StackPanel fileRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            fileRow.Children.Add(fromFile);
            if (!string.IsNullOrEmpty(types))
            {
                fileRow.Children.Add(UiParts.Caption(types));
            }
            panel.Children.Add(fileRow);

            IReadOnlyList<CartridgeDescriptor> builtIns = _cart!.BuiltInCartridges;
            for (int i = 0; i < builtIns.Count; i++)
            {
                panel.Children.Add(BuildBuiltInRow(builtIns[i]));
            }
            return UiParts.Card(panel);
        }

        /// <summary>
        /// Builds one built-in cartridge row with an Insert button.
        /// </summary>
        /// <param name="descriptor">
        /// The built-in cartridge to show.
        /// </param>
        /// <returns>
        /// The row.
        /// </returns>
        private Grid BuildBuiltInRow(CartridgeDescriptor descriptor)
        {
            StackPanel text = new StackPanel { Spacing = 2 };
            text.Children.Add(new TextBlock
            {
                Text = descriptor.DisplayName,
                FontWeight = FontWeight.SemiBold,
                Foreground = Themes.ThemeBrushes.PrimaryText,
            });
            text.Children.Add(new TextBlock
            {
                Text = descriptor.Description,
                Foreground = Themes.ThemeBrushes.SecondaryText,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            });

            Button insert = new Button
            {
                Content = "Insert",
                VerticalAlignment = VerticalAlignment.Center,
                Tag = descriptor.Id,
            };
            insert.Click += OnInsertBuiltInClicked;

            Grid grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 12,
                Margin = new Thickness(0, 6, 0, 0),
            };
            Grid.SetColumn(text, 0);
            Grid.SetColumn(insert, 1);
            grid.Children.Add(text);
            grid.Children.Add(insert);
            return grid;
        }

        /// <summary>
        /// Inserts the built-in cartridge whose Insert button was clicked.
        /// </summary>
        /// <param name="sender">
        /// The Insert button; its <c>Tag</c> carries the built-in id.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnInsertBuiltInClicked(object? sender, RoutedEventArgs e)
        {
            if (_cart != null && sender is Button button && button.Tag is string id)
            {
                ICartridgeMachine cart = _cart;
                RunExclusive(() => cart.InsertBuiltInCartridge(id));
                Build();
            }
        }

        /// <summary>
        /// Opens a file picker and inserts the chosen cartridge image.
        /// </summary>
        /// <param name="sender">
        /// The "Insert from file…" button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnInsertFromFileClicked(object? sender, RoutedEventArgs e)
        {
            if (_cart == null)
            {
                return;
            }

            // Same picker as the Storage window: this computer, and the machine's online
            // archive when it declares one, offering only the cartridge types this port takes.
            ICartridgeMachine cart = _cart;
            MediaPickerWindow picker = MediaPickerWindow.ForMachine(cart.GetType(), MediaPickRequest.ForCartridge(cart));
            picker.Picked += path =>
            {
                string toInsert = picker.Service.PrepareForMount(path, RetroCore.Abstractions.Machines.MachineMediaType.Cartridges, true);
                bool ok = false;
                RunExclusive(() => ok = cart.InsertCartridgeFromFile(toInsert));
                if (ok)
                {
                    picker.Service.RememberMounted(toInsert);
                    MediaChanged?.Invoke(toInsert);
                }
                Build();
            };
            picker.Show(this);
        }

        /// <summary>
        /// Ejects the current cartridge.
        /// </summary>
        /// <param name="sender">
        /// The Eject button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnEjectClicked(object? sender, RoutedEventArgs e)
        {
            if (_cart != null)
            {
                ICartridgeMachine cart = _cart;
                bool ok = false;
                RunExclusive(() => ok = cart.EjectCartridge());
                if (ok)
                {
                    MediaChanged?.Invoke(null);
                }
                Build();
            }
        }

        /// <summary>
        /// Runs work serialized with the emulation tick when possible.
        /// </summary>
        /// <param name="action">
        /// The read, or the insert or eject (which also reboots the machine).
        /// </param>
        private void RunExclusive(System.Action action)
        {
            if (_runExclusive != null)
            {
                _runExclusive(action);
            }
            else
            {
                action();
            }
        }
    }
}
