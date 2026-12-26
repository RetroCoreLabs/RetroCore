//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// The <c>.ini</c> page of the machine settings window: every setting the window shows, as the
    /// lines of a startup script, read-only, with a button that copies them.
    /// </summary>
    /// <remarks>
    /// <para>The window writes the text (<see cref="SetText"/>) each time the page is opened, from
    /// what the other pages show at that moment, so it is the script that starts this machine the
    /// way the window would save it.</para>
    /// <para>Control names, for tests and automation: the text <c>ini-text</c> (a selectable text block) and the copy button
    /// <c>ini-copy</c>.</para>
    /// </remarks>
    public sealed class MachineIniPanel : DockPanel
    {
        // ── Fields ──

        /// <summary>
        /// The script: text that can be selected but not edited (not a text box, which would read
        /// as a setting to type into, and the settings window has no free text boxes for structured
        /// settings).
        /// </summary>
        private readonly SelectableTextBlock _text = new SelectableTextBlock
        {
            Name = "ini-text",
            TextWrapping = TextWrapping.Wrap,
            FontFamily = UiParts.MonoFont,
            Foreground = Themes.ThemeBrushes.PrimaryText,
        };

        // ── Constructors ──

        /// <summary>
        /// Builds the page with no text.
        /// </summary>
        public MachineIniPanel()
        {
            Button copy = new Button { Name = "ini-copy", Content = "Copy" };
            copy.Click += (_, _) => CopyToClipboard();

            StackPanel top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new Avalonia.Thickness(0, 0, 0, 8) };
            top.Children.Add(copy);
            top.Children.Add(new TextBlock
            {
                Text = "The settings on the other pages, as the lines of a startup script (.ini). Put them in a machine's .ini file to start it this way.",
                Foreground = Themes.ThemeBrushes.SecondaryText,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                MaxWidth = 560,
            });
            SetDock(top, global::Avalonia.Controls.Dock.Top);
            Children.Add(top);
            Children.Add(new Border
            {
                Background = Themes.ThemeBrushes.SectionBackground,
                BorderBrush = Themes.ThemeBrushes.Border,
                BorderThickness = new Avalonia.Thickness(1),
                CornerRadius = new Avalonia.CornerRadius(6),
                Padding = new Avalonia.Thickness(10),
                Child = new ScrollViewer
                {
                    Content = _text,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                },
            });
        }

        // ── Properties ──

        /// <summary>
        /// Gets the text shown.
        /// </summary>
        public string Text => _text.Text ?? "";

        // ── Public methods ──

        /// <summary>
        /// Shows a script.
        /// </summary>
        /// <param name="text">
        /// The lines, separated by a line feed.
        /// </param>
        public void SetText(string text)
        {
            _text.Text = text ?? "";
        }

        // ── Private methods ──

        /// <summary>
        /// Puts the whole text on the host's clipboard.
        /// </summary>
        private void CopyToClipboard()
        {
            IClipboard? clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null)
            {
                // Fire-and-forget: the clipboard API is async and there is nothing useful to do
                // with the result, but the exception must not escape onto the UI thread.
                _ = clipboard.SetTextAsync(Text);
            }
        }
    }
}
