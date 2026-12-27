//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

using RetroCore.Abstractions.Input;
using RetroCore.Hosting.VirtualKeyboard;
using RetroCore.Desktop.Themes;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Renders a <see cref="KeyboardLayout"/> as clickable keys laid out on a key-unit grid.
    /// </summary>
    /// <remarks>
    /// Sections are placed at their origin; each key sits at (origin + row/column) × key-unit and is
    /// sized in key-units, so the same layout scales to any size. Each key shows all its legends at
    /// their positions (centre, top, corners, front) — enough for dual-legend keys today and the
    /// C64/ZX multi-legend keys later. Clicks go to a <see cref="VirtualKeyboardController"/>; key
    /// buttons are non-focusable so they never steal keyboard focus from the machine display.
    /// Latched modifiers highlight. Per-machine colour theming (keyed by category / colour token) is
    /// a later layer and does not change the layout.
    /// </remarks>
    public sealed class VirtualKeyboardControl : UserControl
    {
        /// <summary>Device pixels per key-unit.</summary>
        private const double KeyUnit = 42.0;

        /// <summary>Inset in pixels between a key's grid cell and its drawn button.</summary>
        private const double KeyInset = 3.0;

        /// <summary>Highlight brush painted on a latched modifier key.</summary>
        private static readonly IBrush LatchedBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));

        /// <summary>Highlight brush painted on a key while its physical counterpart is held down.</summary>
        private static readonly IBrush PressedBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));

        /// <summary>The controller key clicks are sent to, or <c>null</c> until set.</summary>
        private VirtualKeyboardController? _controller;

        /// <summary>Modifier keys mapped to their button, so highlighting can be refreshed after a press.</summary>
        private readonly List<KeyValuePair<KeyDefinition, Button>> _modifierButtons = new List<KeyValuePair<KeyDefinition, Button>>();

        /// <summary>Every matrix-backed key mapped to its button, for press highlighting by matrix cell.</summary>
        private readonly List<KeyValuePair<KeyDefinition, Button>> _cellButtons = new List<KeyValuePair<KeyDefinition, Button>>();

        /// <summary>Keys with a host-key output (e.g. the non-matrix RESTORE), for press highlighting by host key.</summary>
        private readonly List<KeyValuePair<HostKey, Button>> _hostKeyButtons = new List<KeyValuePair<HostKey, Button>>();

        // Every key button with its hover text (key name and PC keys), shown only while
        // ThemeManager.KeyNamesOnHover is on.
        private readonly List<KeyValuePair<Button, string>> _keyTips = new List<KeyValuePair<Button, string>>();

        /// <summary>Indicator lamp (LED) shapes by id, so the host can light/dim them from live machine state.</summary>
        private readonly Dictionary<string, LedVisual> _ledVisuals = new Dictionary<string, LedVisual>();

        /// <summary>
        /// Raised after a key is pressed, carrying its primary legend (for a status / diagnostic display).
        /// </summary>
        public event VirtualKeyPressedHandler? KeyPressed;

        /// <summary>
        /// Sets the controller that virtual key presses are sent to.
        /// </summary>
        /// <param name="controller">
        /// The virtual keyboard controller.
        /// </param>
        public void SetController(VirtualKeyboardController controller)
        {
            _controller = controller;
        }

        /// <summary>
        /// Follows Keyboard > "Show key names on hover" while the keyboard is on screen.
        /// </summary>
        /// <param name="e">
        /// The attach details.
        /// </param>
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            ThemeManager.Instance.KeyNamesOnHoverChanged += OnKeyNamesOnHoverChanged;
            OnKeyNamesOnHoverChanged(ThemeManager.Instance.KeyNamesOnHover);
        }

        /// <summary>
        /// Stops following the hover choice once the keyboard is off screen.
        /// </summary>
        /// <param name="e">
        /// The detach details.
        /// </param>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            ThemeManager.Instance.KeyNamesOnHoverChanged -= OnKeyNamesOnHoverChanged;
            base.OnDetachedFromVisualTree(e);
        }

        /// <summary>
        /// Puts the hover text on every key, or takes it off.
        /// </summary>
        /// <param name="show">
        /// True to show each key's name and PC keys on hover.
        /// </param>
        private void OnKeyNamesOnHoverChanged(bool show)
        {
            for (int i = 0; i < _keyTips.Count; i++)
            {
                ToolTip.SetTip(_keyTips[i].Key, show ? _keyTips[i].Value : null);
            }
        }

        /// <summary>
        /// Builds the key buttons for the given layout.
        /// </summary>
        /// <param name="layout">
        /// The keyboard layout to render.
        /// </param>
        public void SetLayout(KeyboardLayout layout)
        {
            _modifierButtons.Clear();
            _cellButtons.Clear();
            _hostKeyButtons.Clear();
            _keyTips.Clear();
            _ledVisuals.Clear();

            Canvas canvas = new Canvas();
            double maxX = 0;
            double maxY = 0;

            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    if (key.Category == KeyCategory.Spacer)
                    {
                        continue;
                    }

                    double left = (section.OriginColumn + key.Column) * KeyUnit;
                    double top = (section.OriginRow + key.Row) * KeyUnit;
                    double width = key.Width * KeyUnit;
                    double height = key.Height * KeyUnit;

                    double capLeft = left + KeyInset / 2.0;
                    double capTop = top + KeyInset / 2.0;
                    double capW = width - KeyInset;
                    double capH = height - KeyInset;

                    Control visual = BuildKeyVisual(key, capW, capH);
                    Canvas.SetLeft(visual, capLeft);
                    Canvas.SetTop(visual, capTop);
                    canvas.Children.Add(visual);

                    // Legends in the gaps ABOVE / BELOW the keycap (ZX Spectrum
                    // extended-mode tokens + number-row colour / edit labels).
                    // Multiple stack away from the cap.
                    int aboveStack = 0;
                    int belowStack = 0;
                    for (int li = 0; li < key.Legends.Count; li++)
                    {
                        KeyLegend lg = key.Legends[li];
                        if (lg.Position == LegendPosition.AboveKey)
                        {
                            AddOuterLegend(canvas, lg, capLeft, capW, capTop, above: true, stackIndex: aboveStack++);
                        }
                        else if (lg.Position == LegendPosition.BelowKey)
                        {
                            double bottom = AddOuterLegend(canvas, lg, capLeft, capW, capTop + capH, above: false, stackIndex: belowStack++);
                            if (bottom > maxY) maxY = bottom;
                        }
                    }

                    if (left + width > maxX)
                    {
                        maxX = left + width;
                    }

                    if (top + height > maxY)
                    {
                        maxY = top + height;
                    }
                }
            }

            // Standalone indicator lamps (cassette / caps-lock / shift-lock on the BBC):
            // a small round LED plus its label, positioned by the indicator's row/column.
            for (int i = 0; i < layout.Indicators.Count; i++)
            {
                KeyboardIndicator ind = layout.Indicators[i];
                if (ind.Placement != IndicatorPlacement.Standalone)
                {
                    continue;
                }

                double lx = ind.Column * KeyUnit;
                double ly = ind.Row * KeyUnit;
                double bottom = AddStandaloneLed(canvas, ind, lx, ly);
                if (bottom > maxY) maxY = bottom;
                if (lx + 90.0 > maxX) maxX = lx + 90.0;   // reserve room for the label
            }

            canvas.Width = maxX;
            canvas.Height = maxY;
            Content = new Border { Padding = new Thickness(6), Child = canvas };

            NaturalWidth = maxX + 12.0;     // + border padding (6 each side)
            NaturalHeight = maxY + 12.0;
        }

        /// <summary>The keyboard's natural pixel width at 1:1 scale (for sizing the host window).</summary>
        public double NaturalWidth { get; private set; }

        /// <summary>The keyboard's natural pixel height at 1:1 scale (for sizing the host window).</summary>
        public double NaturalHeight { get; private set; }

        /// <summary>
        /// Builds the button visual for one key, including all its legends.
        /// </summary>
        /// <param name="key">
        /// The key to render.
        /// </param>
        /// <param name="width">
        /// Button width in pixels.
        /// </param>
        /// <param name="height">
        /// Button height in pixels.
        /// </param>
        /// <returns>
        /// The key button.
        /// </returns>
        /// <summary>
        /// Builds the hover text for a key: its name on the machine's keyboard and the PC keys that press it.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// The text, or <c>null</c> when the layout gives neither a name nor PC keys.
        /// </returns>
        private static string? KeyToolTip(KeyDefinition key)
        {
            bool hasId = !string.IsNullOrEmpty(key.Id);
            if (!hasId && key.PcKeys.Count == 0)
            {
                return null;
            }
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            if (hasId)
            {
                text.Append("Key ").Append(key.Id);
            }
            for (int i = 0; i < key.PcKeys.Count; i++)
            {
                PcKey pc = key.PcKeys[i];
                text.Append(i == 0 ? (hasId ? "\nPC: " : "PC: ") : ", ");
                if (pc.Modifiers != KeyModifiers.None)
                {
                    text.Append(pc.Modifiers.ToString().Replace(", ", "+")).Append('+');
                }
                text.Append(pc.Key.ToString());
            }
            return text.ToString();
        }

        private Button BuildKeyVisual(KeyDefinition key, double width, double height)
        {
            Canvas face = new Canvas { Width = width, Height = height };

            // Nudge the centre legend away from crowded edges: lift letters up off
            // their bottom PETSCII graphics, and push digits down below the shifted
            // symbol (!"#$) printed along the top.
            bool hasTop = false;
            bool hasBottomGlyph = false;
            for (int i = 0; i < key.Legends.Count; i++)
            {
                KeyLegend l = key.Legends[i];
                if (l.Position == LegendPosition.Top) hasTop = true;
                if (l.Glyph != null && (l.Position == LegendPosition.BottomLeft || l.Position == LegendPosition.BottomRight)) hasBottomGlyph = true;
            }
            double centreNudge = 0.0;
            if (hasBottomGlyph) centreNudge -= 6.0;
            if (hasTop) centreNudge += 5.0;

            for (int i = 0; i < key.Legends.Count; i++)
            {
                // AboveKey / BelowKey legends are drawn OUTSIDE the keycap (in the
                // row gaps) by SetLayout — skip them here.
                LegendPosition p = key.Legends[i].Position;
                if (p == LegendPosition.AboveKey || p == LegendPosition.BelowKey) continue;
                AddLegend(face, key.Legends[i], width, height, centreNudge);
            }

            // On-key indicator lamp (e.g. a CAPS LOCK key with a built-in LED): a small
            // dot in the top-right of the keycap, lit live from machine state.
            if (key.Indicator != null && key.Indicator.Placement == IndicatorPlacement.OnKey)
            {
                AddOnKeyLed(face, key.Indicator, width);
            }

            Button button = new Button
            {
                Width = width,
                MinWidth = 0,   // the style sheet gives buttons a minimum width, wider than a key
                Height = height,
                Padding = new Thickness(0),
                Content = face,
                Focusable = false,
                Tag = key,
            };
            button.Click += OnKeyButtonClick;

            // Hovering a key shows its name on the machine's own keyboard (such as the 4580
            // position A49) and the PC keys that press it, so a key can be named exactly when
            // checking or reporting the key map (Ronny, 2026-12-19). Only while Keyboard > "Show key
            // names on hover" is ticked (ThemeManager.KeyNamesOnHover, off by default).
            string? tip = KeyToolTip(key);
            if (tip != null)
            {
                _keyTips.Add(new KeyValuePair<Button, string>(button, tip));
                if (ThemeManager.Instance.KeyNamesOnHover)
                {
                    ToolTip.SetTip(button, tip);
                }
            }

            // Apply the base keycap colour (red f-keys, dark BREAK) so the layout's
            // colour tokens actually paint — the theme default stays for untokened keys.
            IBrush? baseBg = BaseBackgroundFor(key);
            if (baseBg != null)
            {
                button.Background = baseBg;
            }

            if (key.IsModifier)
            {
                _modifierButtons.Add(new KeyValuePair<KeyDefinition, Button>(key, button));
            }

            if (key.MatrixColumn >= 0 && key.MatrixRow >= 0)
            {
                _cellButtons.Add(new KeyValuePair<KeyDefinition, Button>(key, button));
            }

            // Index by the first host-key output too, so non-matrix keys (RESTORE)
            // can be highlighted when their physical key is pressed.
            for (int i = 0; i < key.Outputs.Count; i++)
            {
                if (key.Outputs[i].Kind == KeyOutputKind.HostKey)
                {
                    _hostKeyButtons.Add(new KeyValuePair<HostKey, Button>(key.Outputs[i].Key, button));
                    break;
                }
            }

            return button;
        }

        /// <summary>
        /// Adds one legend text block to a key face at its position.
        /// </summary>
        /// <param name="face">
        /// The key face canvas.
        /// </param>
        /// <param name="legend">
        /// The legend to add.
        /// </param>
        /// <param name="width">
        /// Face width in pixels.
        /// </param>
        /// <param name="height">
        /// Face height in pixels.
        /// </param>
        private static void AddLegend(Canvas face, KeyLegend legend, double width, double height, double centreNudge = 0.0)
        {
            // Machine-supplied glyph (e.g. a C64 PETSCII graphic from the character
            // ROM) — draw the 8x8 bitmap instead of text.
            if (legend.Glyph != null && legend.Glyph.Length >= 8)
            {
                AddGlyph(face, legend, width, height);
                return;
            }

            bool small = legend.Style != LegendStyle.Normal || legend.Position != LegendPosition.Center;
            // Two-line centre labels (RUN/STOP, SHIFT LOCK) use a slightly smaller
            // font and a higher start so both lines stay centred on the keycap.
            bool multiLine = legend.Text.IndexOf('\n') >= 0;
            TextBlock text = new TextBlock
            {
                Text = legend.Text,
                FontSize = small ? 9 : (multiLine ? 11 : 15),
                TextAlignment = TextAlignment.Center,
                LineHeight = multiLine ? 12 : double.NaN,
                Foreground = ResolveLegendBrush(legend),
            };

            // Position the legend on the keycap.
            switch (legend.Position)
            {
                case LegendPosition.Center:
                    text.Width = width;
                    Canvas.SetLeft(text, 0);
                    Canvas.SetTop(text, height / 2.0 - (multiLine ? 12.0 : (small ? 6 : 10)) + centreNudge);
                    break;

                case LegendPosition.Top:
                    text.Width = width;
                    Canvas.SetLeft(text, 0);
                    Canvas.SetTop(text, 2);
                    break;

                case LegendPosition.Bottom:
                case LegendPosition.Front:
                    text.Width = width;
                    Canvas.SetLeft(text, 0);
                    Canvas.SetTop(text, height - 12);
                    break;

                case LegendPosition.TopLeft:
                    Canvas.SetLeft(text, 3);
                    Canvas.SetTop(text, 2);
                    break;

                case LegendPosition.TopRight:
                    Canvas.SetRight(text, 3);
                    Canvas.SetTop(text, 2);
                    break;

                case LegendPosition.BottomLeft:
                    Canvas.SetLeft(text, 3);
                    Canvas.SetBottom(text, 2);
                    break;

                case LegendPosition.BottomRight:
                    Canvas.SetRight(text, 3);
                    Canvas.SetBottom(text, 2);
                    break;
            }

            face.Children.Add(text);
        }

        /// <summary>Default legend colour (light grey) when neither an explicit colour nor a modifier applies.</summary>
        private static readonly IBrush DefaultLegendBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC));
        private static readonly IBrush SymbolShiftBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x50, 0x50)); // red
        private static readonly IBrush ExtendedBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0xC8, 0x5B));    // green
        private static readonly IBrush GraphBrush = new SolidColorBrush(Color.FromRgb(0x50, 0xC0, 0xC0));        // cyan

        /// <summary>
        /// Resolves a legend's brush: its explicit <see cref="KeyLegend.ColorArgb"/> when set,
        /// otherwise a colour derived from its <see cref="KeyLegend.Modifier"/> (ZX Symbol-Shift =
        /// red, Extended = green, Graph = cyan), falling back to the default light grey.
        /// </summary>
        private static IBrush ResolveLegendBrush(KeyLegend legend)
        {
            if (legend.ColorArgb != 0)
            {
                return new SolidColorBrush(Color.FromUInt32(legend.ColorArgb));
            }

            switch (legend.Modifier)
            {
                case KeyModifier.SymbolShift: return SymbolShiftBrush;
                case KeyModifier.Extended: return ExtendedBrush;
                case KeyModifier.Graph: return GraphBrush;
                default: return DefaultLegendBrush;
            }
        }

        /// <summary>BBC-style red function keycap.</summary>
        private static readonly IBrush FunctionKeyBrush = new SolidColorBrush(Color.FromRgb(0xC2, 0x33, 0x2B));

        /// <summary>Dark BREAK / system keycap.</summary>
        private static readonly IBrush BreakKeyBrush = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14));

        /// <summary>
        /// Resolves a key's BASE keycap background from its <see cref="KeyDefinition.ColorKey"/>
        /// theme token ("function" = red, "break" = near-black) or its own colour (#RRGGBB), or <c>null</c> for the theme default.
        /// </summary>
        /// <param name="key">The key, or <c>null</c>.</param>
        /// <returns>A keycap brush, or <c>null</c> to use the theme default.</returns>
        private static IBrush? BaseBackgroundFor(KeyDefinition? key)
        {
            if (key == null) return null;
            if (key.ColorKey == "function") return FunctionKeyBrush;
            if (key.ColorKey == "break") return BreakKeyBrush;
            if (key.ColorKey != null && key.ColorKey.StartsWith('#')) return new SolidColorBrush(Color.Parse(key.ColorKey));
            return null;
        }

        /// <summary>
        /// Restores a button to its base keycap background (the colour token) or, when it has none,
        /// clears the local value so the theme default returns. Used wherever a highlight is removed,
        /// so a coloured key (red f-key) does not lose its colour after being pressed.
        /// </summary>
        /// <param name="button">The key button.</param>
        /// <param name="key">The key definition (its <see cref="KeyDefinition.ColorKey"/> drives the colour).</param>
        private static void RestoreBaseBackground(Button button, KeyDefinition? key)
        {
            IBrush? bg = BaseBackgroundFor(key);
            if (bg != null)
            {
                button.Background = bg;
            }
            else
            {
                button.ClearValue(Avalonia.Controls.Primitives.TemplatedControl.BackgroundProperty);
            }
        }

        /// <summary>
        /// Draws an <see cref="LegendPosition.AboveKey"/> / <see cref="LegendPosition.BelowKey"/>
        /// legend in the row gap outside the keycap, centred on the key, stacking away from the cap.
        /// </summary>
        /// <param name="canvas">The outer layout canvas.</param>
        /// <param name="legend">The legend.</param>
        /// <param name="capLeft">Keycap left edge (px).</param>
        /// <param name="capWidth">Keycap width (px).</param>
        /// <param name="refY">Keycap top edge (above) or bottom edge (below), in px.</param>
        /// <param name="above"><see langword="true"/> for the gap above the cap, <see langword="false"/> for below.</param>
        /// <param name="stackIndex">0 = nearest the cap; each step moves one line further away.</param>
        /// <returns>The bottom Y of the drawn label (for canvas-height tracking).</returns>
        private static double AddOuterLegend(Canvas canvas, KeyLegend legend, double capLeft, double capWidth, double refY, bool above, int stackIndex)
        {
            const double LineHeight = 11.0;
            // Let long labels (CAPS LOCK, TRUE VIDEO, GRAPHICS…) overhang into the
            // neighbouring gap rather than truncate — they sit OUTSIDE the keycap,
            // exactly as the real ZX overlay prints them in the row gaps.
            const double Overhang = 16.0;
            TextBlock text = new TextBlock
            {
                Text = legend.Text,
                FontSize = 8.5,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                Width = capWidth + (Overhang * 2.0),
                Foreground = ResolveLegendBrush(legend),
            };

            double y = above
                ? refY - LineHeight - (stackIndex * LineHeight)
                : refY + 1.0 + (stackIndex * LineHeight);

            Canvas.SetLeft(text, capLeft - Overhang);
            Canvas.SetTop(text, y);
            canvas.Children.Add(text);
            return y + LineHeight;
        }

        /// <summary>
        /// Draws an 8x8 1bpp glyph legend (a character-ROM graphic) as a small grid
        /// of filled pixels, positioned on the keycap front by the legend position.
        /// </summary>
        /// <param name="face">The keycap face canvas.</param>
        /// <param name="legend">The glyph legend (its <see cref="KeyLegend.Glyph"/> holds 8 rows).</param>
        /// <param name="width">Keycap width in pixels.</param>
        /// <param name="height">Keycap height in pixels.</param>
        private static void AddGlyph(Canvas face, KeyLegend legend, double width, double height)
        {
            const double Pixel = 1.5;            // each glyph pixel, in device pixels
            const double GlyphSize = 8 * Pixel;  // 12 px
            byte[] glyph = legend.Glyph!;

            Canvas grid = new Canvas { Width = GlyphSize, Height = GlyphSize };
            for (int row = 0; row < 8; row++)
            {
                byte bits = glyph[row];
                for (int col = 0; col < 8; col++)
                {
                    if ((bits & (0x80 >> col)) == 0) continue;
                    Rectangle px = new Rectangle { Width = Pixel, Height = Pixel, Fill = Brushes.Gainsboro };
                    Canvas.SetLeft(px, col * Pixel);
                    Canvas.SetTop(px, row * Pixel);
                    grid.Children.Add(px);
                }
            }

            // Keycap front: Shift graphic on the left, Commodore (C=) graphic on the right.
            const double Margin = 3.0;
            if (legend.Position == LegendPosition.BottomRight || legend.Position == LegendPosition.TopRight)
            {
                Canvas.SetRight(grid, Margin);
            }
            else
            {
                Canvas.SetLeft(grid, Margin);
            }
            if (legend.Position == LegendPosition.TopLeft || legend.Position == LegendPosition.TopRight)
            {
                Canvas.SetTop(grid, Margin);
            }
            else
            {
                Canvas.SetBottom(grid, Margin);
            }

            face.Children.Add(grid);
        }

        /// <summary>
        /// Sends the clicked key to the controller and refreshes modifier highlighting.
        /// </summary>
        /// <param name="sender">
        /// The clicked key button.
        /// </param>
        /// <param name="e">
        /// Routed event data.
        /// </param>
        private void OnKeyButtonClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            VirtualKeyboardController? controller = _controller;
            if (controller == null || sender is not Button button || button.Tag is not KeyDefinition key)
            {
                return;
            }

            controller.Press(key);
            KeyPressed?.Invoke(PrimaryLabel(key));
            RefreshModifierHighlights();
        }

        /// <summary>
        /// Repaints every modifier key to reflect its latched state.
        /// </summary>
        /// <remarks>
        /// Public so the shell can refresh the highlight when a physical modifier key changes the
        /// latched state outside a click on this control.
        /// </remarks>
        public void RefreshModifierHighlights()
        {
            VirtualKeyboardController? controller = _controller;
            if (controller == null)
            {
                return;
            }

            for (int i = 0; i < _modifierButtons.Count; i++)
            {
                KeyValuePair<KeyDefinition, Button> entry = _modifierButtons[i];
                if (controller.IsModifierLatched(entry.Key.LatchModifier))
                {
                    entry.Value.Background = LatchedBrush;
                }
                else
                {
                    // Restore the key's base colour (red f-key, dark BREAK) or the theme
                    // default. Background = null would remove the keycap entirely.
                    RestoreBaseBackground(entry.Value, entry.Key);
                }
            }
        }

        /// <summary>
        /// Highlights (or clears) the on-screen key at the given matrix cell while its
        /// physical counterpart is held — so the virtual keyboard mirrors PC typing.
        /// </summary>
        /// <param name="matrixRow">Matrix row of the key.</param>
        /// <param name="matrixColumn">Matrix column of the key.</param>
        /// <param name="active"><see langword="true"/> to light the key, <see langword="false"/> to release it.</param>
        public void SetCellActive(int matrixRow, int matrixColumn, bool active)
        {
            VirtualKeyboardController? controller = _controller;
            for (int i = 0; i < _cellButtons.Count; i++)
            {
                KeyValuePair<KeyDefinition, Button> entry = _cellButtons[i];
                if (entry.Key.MatrixRow != matrixRow || entry.Key.MatrixColumn != matrixColumn)
                {
                    continue;
                }

                if (active)
                {
                    entry.Value.Background = PressedBrush;
                }
                else if (entry.Key.IsModifier && controller != null && controller.IsModifierLatched(entry.Key.LatchModifier))
                {
                    // Releasing a key that is also a latched modifier — keep the latch colour.
                    entry.Value.Background = LatchedBrush;
                }
                else
                {
                    // Clear THIS key only — never touch other keys' highlights (a held
                    // physical modifier must stay lit while another key is pressed).
                    RestoreBaseBackground(entry.Value, entry.Key);
                }
            }
        }

        /// <summary>
        /// Highlights (or clears) a key by its host-key output — for non-matrix keys
        /// such as RESTORE that have no matrix cell.
        /// </summary>
        /// <param name="hostKey">The host key the on-screen key emits.</param>
        /// <param name="active"><see langword="true"/> to light, <see langword="false"/> to release.</param>
        public void SetHostKeyActive(HostKey hostKey, bool active)
        {
            for (int i = 0; i < _hostKeyButtons.Count; i++)
            {
                if (_hostKeyButtons[i].Key != hostKey)
                {
                    continue;
                }

                if (active)
                {
                    _hostKeyButtons[i].Value.Background = PressedBrush;
                }
                else
                {
                    Button b = _hostKeyButtons[i].Value;
                    RestoreBaseBackground(b, b.Tag as KeyDefinition);
                }
            }
        }

        /// <summary>
        /// Sets an indicator lamp's lit/unlit state (the host polls the machine and calls this).
        /// </summary>
        /// <param name="id">The indicator id (matches a <see cref="KeyboardIndicator.Id"/> in the layout).</param>
        /// <param name="on"><see langword="true"/> to light the lamp.</param>
        public void SetIndicatorState(string id, bool on)
        {
            if (_ledVisuals.TryGetValue(id, out LedVisual led))
            {
                led.Shape.Fill = on ? led.On : led.Off;
            }
        }

        /// <summary>
        /// Draws a standalone indicator lamp (a round LED plus its label) on the layout canvas
        /// and registers it for live updates.
        /// </summary>
        /// <param name="canvas">The outer layout canvas.</param>
        /// <param name="indicator">The lamp definition.</param>
        /// <param name="x">Left position in pixels.</param>
        /// <param name="y">Top position in pixels.</param>
        /// <returns>The bottom Y of the drawn lamp (for canvas-height tracking).</returns>
        private double AddStandaloneLed(Canvas canvas, KeyboardIndicator indicator, double x, double y)
        {
            const double Diameter = 11.0;
            IBrush off = new SolidColorBrush(Color.FromUInt32(indicator.OffColorArgb));
            IBrush on = new SolidColorBrush(Color.FromUInt32(indicator.OnColorArgb));

            Ellipse lamp = new Ellipse
            {
                Width = Diameter,
                Height = Diameter,
                Fill = off,
                Stroke = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10)),
                StrokeThickness = 1.0,
            };
            Canvas.SetLeft(lamp, x);
            Canvas.SetTop(lamp, y + 1.0);
            canvas.Children.Add(lamp);

            TextBlock label = new TextBlock
            {
                Text = indicator.Label,
                FontSize = 8.5,
                Foreground = DefaultLegendBrush,
            };
            Canvas.SetLeft(label, x + Diameter + 4.0);
            Canvas.SetTop(label, y);
            canvas.Children.Add(label);

            _ledVisuals[indicator.Id] = new LedVisual(lamp, on, off);
            return y + Diameter + 2.0;
        }

        /// <summary>
        /// Draws an on-key indicator lamp (a small dot) in the top-right of a keycap face and
        /// registers it for live updates.
        /// </summary>
        /// <param name="face">The keycap face canvas.</param>
        /// <param name="indicator">The lamp definition.</param>
        /// <param name="width">Keycap width in pixels.</param>
        private void AddOnKeyLed(Canvas face, KeyboardIndicator indicator, double width)
        {
            const double Diameter = 7.0;
            IBrush off = new SolidColorBrush(Color.FromUInt32(indicator.OffColorArgb));
            IBrush on = new SolidColorBrush(Color.FromUInt32(indicator.OnColorArgb));

            Ellipse lamp = new Ellipse { Width = Diameter, Height = Diameter, Fill = off };
            Canvas.SetLeft(lamp, width - Diameter - 3.0);
            Canvas.SetTop(lamp, 3.0);
            face.Children.Add(lamp);

            _ledVisuals[indicator.Id] = new LedVisual(lamp, on, off);
        }

        /// <summary>
        /// Returns the key's centre legend text, or the first legend, or an empty string.
        /// </summary>
        /// <param name="key">
        /// The key.
        /// </param>
        /// <returns>
        /// A short label for diagnostics.
        /// </returns>
        private static string PrimaryLabel(KeyDefinition key)
        {
            for (int i = 0; i < key.Legends.Count; i++)
            {
                if (key.Legends[i].Position == LegendPosition.Center)
                {
                    return key.Legends[i].Text;
                }
            }

            return key.Legends.Count > 0 ? key.Legends[0].Text : string.Empty;
        }

        /// <summary>An indicator lamp's shape plus its lit / unlit brushes.</summary>
        private readonly struct LedVisual
        {
            /// <summary>The drawn lamp shape.</summary>
            public readonly Ellipse Shape;

            /// <summary>The lit brush.</summary>
            public readonly IBrush On;

            /// <summary>The unlit brush.</summary>
            public readonly IBrush Off;

            /// <summary>Initializes the lamp visual.</summary>
            /// <param name="shape">The lamp shape.</param>
            /// <param name="on">The lit brush.</param>
            /// <param name="off">The unlit brush.</param>
            public LedVisual(Ellipse shape, IBrush on, IBrush off)
            {
                Shape = shape;
                On = on;
                Off = off;
            }
        }
    }

    /// <summary>
    /// Notifies that a virtual key with the given label was pressed.
    /// </summary>
    /// <param name="label">
    /// The pressed key's primary label.
    /// </param>
    public delegate void VirtualKeyPressedHandler(string label);
}
