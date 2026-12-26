//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Machines.Base;
using RetroCore.Desktop.Controls;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Shows the attached machine's own "About this machine" page.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the text comes from</b></para>
    /// The machine's own package, not this window. Prose is a markdown document embedded in the
    /// machine assembly, and the rest — its options, its media folders, its named keys — is
    /// generated from what the machine already declares. See <see cref="MachineAboutPage"/>.
    ///
    /// <para><b>Why the text is selectable and monospaced</b></para>
    /// People copy things out of help pages — a port number, a key combination, a folder name —
    /// and a page that cannot be copied from invites retyping mistakes. Monospace because the
    /// generated sections are aligned columns.
    /// </remarks>
    public sealed class MachineAboutWindow : Window
    {
        /// <summary>Dim (secondary) text colour.</summary>
        private static IBrush DimBrush => Themes.ThemeBrushes.SecondaryText;

        /// <summary>Accent colour for the machine name.</summary>
        private static IBrush AccentBrush => Themes.ThemeBrushes.Accent;

        /// <summary>
        /// Builds the window for a machine.
        /// </summary>
        /// <param name="machine">
        /// The attached machine, or <see langword="null"/> when none is running.
        /// </param>
        /// <param name="displayName">
        /// The machine's display name, used for the window title.
        /// </param>
        public MachineAboutWindow(MachineBase? machine, string displayName)
        {
            Title = "About " + (string.IsNullOrWhiteSpace(displayName) ? "this machine" : displayName);
            Width = 720;
            Height = 640;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            DockPanel root = new DockPanel { Margin = new Thickness(16) };

            TextBlock heading = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(displayName) ? "This machine" : displayName,
                Foreground = AccentBrush,
                FontSize = 20,
                FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 0, 0, 10),
            };
            DockPanel.SetDock(heading, global::Avalonia.Controls.Dock.Top);
            root.Children.Add(heading);

            Button close = new Button
            {
                Content = "Close",
                Padding = new Thickness(16, 4),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0),
            };
            close.Click += OnCloseClicked;
            DockPanel.SetDock(close, global::Avalonia.Controls.Dock.Bottom);
            root.Children.Add(close);

            string page = machine == null
                ? "No machine is running. Start one from the Machine menu, and its own notes will appear here."
                : MachineAboutPage.Build(machine);

            if (string.IsNullOrWhiteSpace(page))
            {
                page = "This machine does not describe itself yet.";
            }

            SelectableTextBlock body = new SelectableTextBlock
            {
                Text = page,
                FontFamily = UiParts.MonoFont,
                FontSize = 12,
                Foreground = DimBrush,
                TextWrapping = TextWrapping.Wrap,
            };

            ScrollViewer scroller = new ScrollViewer
            {
                Content = body,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            };
            root.Children.Add(scroller);

            Content = root;
        }

        /// <summary>
        /// Closes the window.
        /// </summary>
        /// <param name="sender">
        /// The Close button.
        /// </param>
        /// <param name="e">
        /// Event data.
        /// </param>
        private void OnCloseClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            Close();
        }
    }
}
