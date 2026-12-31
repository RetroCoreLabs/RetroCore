//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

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
    /// Latched modifiers highlight. A key with a colour of its own keeps it in every window theme, and
    /// its print is dark or light after that colour; a key without one follows the theme.
    /// </remarks>
    public sealed class VirtualKeyboardControl : UserControl
    {
        // Device pixels per key-unit. Keys with print on their front need room for it.
        private const double PlainKeyUnit = 46.0;
        private const double FrontPrintKeyUnit = 56.0;

        /// <summary>Device pixels per key-unit.</summary>
        private double KeyUnit = PlainKeyUnit;

        // The look of the keyboard shown, or null when it is not known.
        private KeyboardLook? _look;
        private bool _hasFrontPrint;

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

        // The round tops, which change colour together with their key.
        private readonly Dictionary<Button, Path> _tops = new Dictionary<Button, Path>();

        // The moulded caps, which change colour as a whole.
        private readonly Dictionary<Button, KeyCap> _caps = new Dictionary<Button, KeyCap>();

        /// <summary>
        /// Makes an empty keyboard.
        /// </summary>
        public VirtualKeyboardControl()
        {
            // A light veil over the key under the pointer, stronger while the button is down. It works on
            // every key colour, where the theme's own colour for this would hide the key's.
            Styles.Add(VeilStyle(null, 0));
            Styles.Add(VeilStyle(":pointerover", 0.15));
            Styles.Add(VeilStyle(":pressed", 0.35));
        }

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
            _tops.Clear();
            _caps.Clear();
            _look = layout.Look;
            _hasFrontPrint = _look != null && HasFrontPrint(layout);
            KeyUnit = _hasFrontPrint ? FrontPrintKeyUnit : PlainKeyUnit;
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
            double margin = _look != null ? KeyboardCase.Margin : PlateMargin;
            if (_look != null) KeyboardCase.Draw(canvas, layout, _look, KeyUnit, new Size(maxX, maxY));
            Content = new Border { Padding = new Thickness(margin), CornerRadius = new CornerRadius(_look != null ? 10 : 6), Child = canvas };
            LayPlate((Border)Content, layout);

            NaturalWidth = maxX + (2 * margin);
            NaturalHeight = maxY + (2 * margin);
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
                if (pc.Modifiers != RetroCore.Abstractions.Input.KeyModifiers.None)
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
            Button button = new Button
            {
                Width = width,
                MinWidth = 0,   // the style sheet gives buttons a minimum width, wider than a key
                Height = height,
                Padding = new Thickness(0),
                Content = face,
                Focusable = false,
                Tag = key,
                // Only the face: the key's outline is drawn on it, so a click beside an L-shaped key
                // goes to the key that is really there.
                Template = s_keyTemplate,
            };

            Geometry outline = KeyShapes.Cap(width, height, key.Shape, KeyUnit);
            Rect area = KeyShapes.PrintArea(width, height, key.Shape, KeyUnit);
            Rect front = default;
            if (_look != null && key.Shape?.TopColor == null)
            {
                Thickness slopes = SlopesOf(_look, height);
                _caps[button] = new KeyCap(face, key, width, height, KeyUnit, slopes);
                if (_hasFrontPrint) front = new Rect(area.Left + slopes.Left, area.Bottom - slopes.Bottom, area.Width - slopes.Left - slopes.Right, slopes.Bottom - 1);
                area = area.Deflate(slopes);
            }
            else
            {
                Path cap = new Path { Data = outline, Stroke = CapEdgeBrush, StrokeThickness = 1 };
                cap.Classes.Add(CapClass);
                cap[!Shape.FillProperty] = button[!TemplatedControl.BackgroundProperty];
                face.Children.Add(cap);
            }

            if (key.Shape?.TopColor != null)
            {
                area = AddRoundTop(face, button, key.Shape, area);
            }

            // On-key indicator lamp (e.g. a CAPS LOCK key with a built-in LED): a small
            // dot in the top-right of the keycap unless the layout says where, lit live from machine state.
            Rect lamp = default;
            if (key.Indicator != null && key.Indicator.Placement == IndicatorPlacement.OnKey)
            {
                lamp = AddOnKeyLed(face, key.Indicator, width, height);
            }

            // AboveKey / BelowKey legends are drawn OUTSIDE the keycap (in the
            // row gaps) by SetLayout; the layout skips them.
            KeyPrintLayout prints = new KeyPrintLayout(key, area, front, lamp, _look, FontFamily);
            for (int i = 0; i < prints.Prints.Count; i++)
            {
                AddPrint(face, button, prints.Prints[i]);
            }

            Path veil = new Path { Data = outline, Fill = Brushes.White, IsHitTestVisible = false };
            veil.Classes.Add(VeilClass);
            face.Children.Add(veil);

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
            RestoreBaseBackground(button, key);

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
        /// Draws one print on a key face at the place the layout found for it.
        /// </summary>
        /// <param name="face">
        /// The key face canvas.
        /// </param>
        /// <param name="button">
        /// The key, whose text colour is used for print without a colour of its own.
        /// </param>
        /// <param name="print">
        /// The print.
        /// </param>
        private void AddPrint(Canvas face, Button button, KeyPrintLayout.Print print)
        {
            // Machine-supplied glyph (e.g. a C64 PETSCII graphic from the character
            // ROM) — draw the 8x8 bitmap instead of text.
            IBrush? own = ResolveLegendBrush(print.Legend);
            Control drawn;
            if (print.IsGlyph || print.IsSymbols)
            {
                Path shape = new Path { Data = print.IsGlyph ? GlyphShape(print.Legend.Glyph!) : KeyShapes.Symbols(print.Text, print.Size) };
                if (own != null) shape.Fill = own;
                else shape[!Shape.FillProperty] = button[!TemplatedControl.ForegroundProperty];
                drawn = shape;
            }
            else
            {
                TextBlock text = new TextBlock
                {
                    Text = print.Text,
                    FontFamily = print.Face.FontFamily,   // the font it was measured with
                    FontWeight = print.Face.Weight,
                    FontSize = print.Size,
                    TextAlignment = print.AtLeft ? TextAlignment.Left : TextAlignment.Center,
                    LineHeight = KeyPrintLayout.Print.LineHeight(print.Size),
                    ClipToBounds = false,   // the lines are close together; letters with a tail reach below the block
                };
                if (print.Narrowing < 1)
                {
                    text.RenderTransform = new ScaleTransform(print.Narrowing, 1);
                    text.RenderTransformOrigin = RelativePoint.TopLeft;
                }
                if (own != null) text.Foreground = own;
                drawn = text;
            }
            drawn.IsHitTestVisible = false;
            drawn.UseLayoutRounding = false;   // rounding to whole pixels would move it off its measured place
            Canvas.SetLeft(drawn, print.Origin.X);
            Canvas.SetTop(drawn, print.Origin.Y);
            face.Children.Add(drawn);
            if (print.HasStroke)
            {
                Rect ink = print.Ink;
                Path stroke = new Path
                {
                    Data = new LineGeometry(ink.BottomLeft, ink.TopRight),
                    StrokeThickness = System.Math.Max(0.9, print.Size / 14),
                    IsHitTestVisible = false,
                };
                stroke.Classes.Add(StrokeClass);
                if (own != null) stroke.Stroke = own;
                else stroke[!Shape.StrokeProperty] = button[!TemplatedControl.ForegroundProperty];
                face.Children.Add(stroke);
            }
        }

        /// <summary>
        /// The style class of the stroke through a zero.
        /// </summary>
        internal const string StrokeClass = "keystroke";

        // Draws the round top of a key and returns the part of it that print fits on.
        private Rect AddRoundTop(Canvas face, Button button, KeyShape shape, Rect area)
        {
            const double Rim = 2.5;
            Rect top = area.Deflate(Rim);
            // Round at the ends: a circle on a key as wide as it is high, longer on a wide key.
            double radius = System.Math.Min(top.Width, top.Height) / 2;
            Path drawn = new Path { Data = new RectangleGeometry(top, radius, radius), IsHitTestVisible = false };
            drawn.Classes.Add(CapClass);
            if (shape.TopEdgeColor != null)
            {
                drawn.Stroke = new SolidColorBrush(Color.Parse(shape.TopEdgeColor));
                drawn.StrokeThickness = 1;
            }
            face.Children.Add(drawn);
            _tops[button] = drawn;
            return top.Deflate(new Thickness(radius * 0.15, radius * 0.15));
        }

        // The class of a key's outline and round top, and of the veil over it.
        internal const string CapClass = "keycap";
        private const string VeilClass = "keyveil";

        // A crisp dark edge, so that keys of one colour stand apart (as RetroTerm draws its keyboards).
        private static readonly IBrush CapEdgeBrush = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));

        // Room between the outermost keys and the edge of the plate.
        private const double PlateMargin = 10.0;

        // The plate behind keys that have colours of their own: light, so that dark keys stand out too.
        private static readonly IBrush LightPlateBrush = new SolidColorBrush(Color.FromRgb(0xF1, 0xEF, 0xEA));

        // The ZX Spectrum prints white and coloured words beside its keys, which need a dark plate.
        private static readonly IBrush DarkPlateBrush = new SolidColorBrush(Color.FromRgb(0x1C, 0x1C, 0x1E));

        // A keyboard whose keys follow the window theme lies on the window itself.
        private void LayPlate(Border plate, KeyboardLayout layout)
        {
            bool coloured = false;
            bool printBesideKeys = false;
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    if (keys[k].ColorKey != null && keys[k].ColorKey!.StartsWith('#')) coloured = true;
                    for (int i = 0; i < keys[k].Legends.Count; i++)
                    {
                        LegendPosition position = keys[k].Legends[i].Position;
                        if (position == LegendPosition.AboveKey || position == LegendPosition.BelowKey) printBesideKeys = true;
                    }
                }
            }
            ClearValue(ForegroundProperty);
            if (_look != null)
            {
                plate.Background = new SolidColorBrush(Color.Parse(_look.CaseColor));
                Foreground = PrintOn(new SolidColorBrush(Color.Parse(_look.LampStripColor ?? _look.PanelColor ?? _look.CaseColor)));
                return;
            }
            if (!coloured) return;
            plate.Background = printBesideKeys ? DarkPlateBrush : LightPlateBrush;
            // Print beside the keys, such as the names of lamps, has to be read on the plate.
            Foreground = printBesideKeys ? LightPrintBrush : DarkPrintBrush;
        }

        // How much of a moulded key's sides is seen from above; most of its front, and little of its back.
        private Thickness SlopesOf(KeyboardLook look, double height)
        {
            if (look.CapStyle == KeyCapStyle.Flat) return new Thickness(1.5, 1, 1.5, System.Math.Min(3.5, height * 0.1));
            double front = _hasFrontPrint ? 16 : 9;
            return new Thickness(5, 1.5, 6, System.Math.Min(front, height * 0.32));
        }

        private static bool HasFrontPrint(KeyboardLayout layout)
        {
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                IReadOnlyList<KeyDefinition> keys = layout.Sections[s].Keys;
                for (int k = 0; k < keys.Count; k++)
                {
                    for (int i = 0; i < keys[k].Legends.Count; i++) if (KeyPrintLayout.IsFrontPrint(keys[k].Legends[i])) return true;
                }
            }
            return false;
        }

        private static readonly FuncControlTemplate<Button> s_keyTemplate = new FuncControlTemplate<Button>(BuildKeyTemplate);

        private static Control BuildKeyTemplate(Button button, INameScope scope)
        {
            ContentPresenter presenter = new ContentPresenter { Name = "PART_KeyFace" };
            presenter[!ContentPresenter.ContentProperty] = button[!ContentControl.ContentProperty];
            return presenter;
        }

        private static Style VeilStyle(string? state, double opacity)
        {
            Style style = new Style(state == null ? AnyVeil : x => x.OfType<Button>().Class(state).Descendant().OfType<Path>().Class(VeilClass));
            style.Setters.Add(new Setter(OpacityProperty, opacity));
            return style;
        }

        private static Selector AnyVeil(Selector? x) => x.OfType<Path>().Class(VeilClass);

        /// <summary>Print on a dark key (light grey) when neither an explicit colour nor a modifier applies.</summary>
        private static readonly IBrush LightPrintBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC));

        // Print on a light key.
        private static readonly IBrush DarkPrintBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
        private static readonly IBrush SymbolShiftBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x50, 0x50)); // red
        private static readonly IBrush ExtendedBrush = new SolidColorBrush(Color.FromRgb(0x5B, 0xC8, 0x5B));    // green
        private static readonly IBrush GraphBrush = new SolidColorBrush(Color.FromRgb(0x50, 0xC0, 0xC0));        // cyan

        /// <summary>
        /// Resolves a legend's brush: its explicit <see cref="KeyLegend.ColorArgb"/> when set,
        /// otherwise a colour derived from its <see cref="KeyLegend.Modifier"/> (ZX Symbol-Shift =
        /// red, Extended = green, Graph = cyan), or <c>null</c> for the text colour of what it is printed on.
        /// </summary>
        private static IBrush? ResolveLegendBrush(KeyLegend legend)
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
                default: return null;
            }
        }

        /// <summary>BBC-style red function keycap.</summary>
        private static readonly IBrush FunctionKeyBrush = new SolidColorBrush(Color.FromRgb(0xC2, 0x33, 0x2B));

        // A key that is not on the photograph of the real keyboard.
        private static readonly IBrush UnknownKeyBrush = new SolidColorBrush(Color.FromRgb(0x4A, 0x4A, 0x4C));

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
        private void RestoreBaseBackground(Button button, KeyDefinition? key)
        {
            // In a case of its own colour, a key without one (it is not on the photograph) is dark grey.
            IBrush? bg = BaseBackgroundFor(key) ?? (_look != null ? UnknownKeyBrush : null);
            if (bg != null)
            {
                SetCapColour(button, bg);
            }
            else
            {
                button.ClearValue(TemplatedControl.BackgroundProperty);
                button.ClearValue(TemplatedControl.ForegroundProperty);
            }

            if (key?.Shape?.TopColor != null && _tops.TryGetValue(button, out Path? top))
            {
                IBrush topBrush = new SolidColorBrush(Color.Parse(key.Shape.TopColor));
                top.Fill = topBrush;
                button.Foreground = PrintOn(topBrush);
            }
        }

        // Paints the whole key in one colour, with print that can be read on it.
        private void SetCapColour(Button button, IBrush colour)
        {
            button.Background = colour;
            button.Foreground = PrintOn(colour);
            if (_tops.TryGetValue(button, out Path? top)) top.Fill = colour;
            if (_caps.TryGetValue(button, out KeyCap? cap)) cap.Paint(((ISolidColorBrush)colour).Color);
        }

        // Dark print on a light key, light print on a dark one.
        private static IBrush PrintOn(IBrush key)
        {
            // Of the two prints, the one with the larger contrast (WCAG 2 relative luminance) wins at
            // about this luminance.
            const double Middle = 0.18;
            return key is ISolidColorBrush solid && Luminance(solid.Color) > Middle ? DarkPrintBrush : LightPrintBrush;
        }

        private static double Luminance(Color colour) =>
            (0.2126 * Linear(colour.R)) + (0.7152 * Linear(colour.G)) + (0.0722 * Linear(colour.B));

        private static double Linear(byte part)
        {
            double value = part / 255.0;
            return value <= 0.04045 ? value / 12.92 : System.Math.Pow((value + 0.055) / 1.055, 2.4);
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
        private double AddOuterLegend(Canvas canvas, KeyLegend legend, double capLeft, double capWidth, double refY, bool above, int stackIndex)
        {
            const double LineHeight = 11.0;
            const double FontHeight = 8.5;
            // Let long labels (CAPS LOCK, TRUE VIDEO, GRAPHICS…) overhang into the
            // neighbouring gap rather than truncate — they sit OUTSIDE the keycap,
            // exactly as the real ZX overlay prints them in the row gaps. Labels as wide as the
            // key and its gap get narrower letters, or they would run into those of the next key.
            const double Overhang = 16.0;
            double y = above
                ? refY - LineHeight - (stackIndex * LineHeight)
                : refY + 1.0 + (stackIndex * LineHeight);

            // Print beside the keys without a colour of its own is in the window's text colour.
            IBrush? own = ResolveLegendBrush(legend);
            if (KeyShapes.IsSymbols(legend.Text))
            {
                Geometry symbols = KeyShapes.Symbols(legend.Text, FontHeight);
                Path drawn = new Path { Data = symbols, Fill = own };
                if (own == null) drawn[!Shape.FillProperty] = this[!ForegroundProperty];
                Canvas.SetLeft(drawn, capLeft + (capWidth / 2) - symbols.Bounds.Center.X);
                Canvas.SetTop(drawn, y + (LineHeight / 2) - symbols.Bounds.Center.Y);
                canvas.Children.Add(drawn);
                return y + LineHeight;
            }
            TextBlock text = new TextBlock
            {
                Text = legend.Text,
                FontFamily = FontFamily,   // the font it is measured with
                FontSize = FontHeight,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
                Width = capWidth + (Overhang * 2.0),
            };
            double narrowing = KeyPrintLayout.NarrowingFor(legend.Text, FontHeight, new Typeface(FontFamily, FontStyle.Normal, _look != null && _look.Lettering == KeyLettering.PlainBold ? FontWeight.SemiBold : FontWeight.Normal), capWidth + KeyInset - 2);
            if (narrowing < 1) text.RenderTransform = new ScaleTransform(narrowing, 1);
            if (own != null) text.Foreground = own;
            if (_look != null && _look.Lettering == KeyLettering.PlainBold) text.FontWeight = FontWeight.SemiBold;
            if (legend.ColorArgb == 0xFF000000)
            {
                // Black print stands in a white field.
                text.Background = Brushes.White;
                text.Padding = new Thickness(2, 0);
                text.Width = double.NaN;
                text.Measure(Size.Infinity);
                Canvas.SetLeft(text, capLeft + ((capWidth - text.DesiredSize.Width) / 2));
                Canvas.SetTop(text, y - 1);
                canvas.Children.Add(text);
                return y + LineHeight;
            }

            Canvas.SetLeft(text, capLeft - Overhang);
            Canvas.SetTop(text, y);
            canvas.Children.Add(text);
            return y + LineHeight;
        }

        /// <summary>
        /// Makes the shape of an 8x8 1bpp glyph legend (a character-ROM graphic): one small square for
        /// each filled pixel.
        /// </summary>
        /// <param name="glyph">The 8 rows, the leftmost pixel in the highest bit.</param>
        /// <returns>The shape.</returns>
        private static Geometry GlyphShape(byte[] glyph)
        {
            const double Pixel = KeyPrintLayout.GlyphSize / 8;            // each glyph pixel, in device pixels
            StreamGeometry shape = new StreamGeometry();
            using StreamGeometryContext context = shape.Open();
            for (int row = 0; row < 8; row++)
            {
                byte bits = glyph[row];
                for (int col = 0; col < 8; col++)
                {
                    if ((bits & (0x80 >> col)) == 0) continue;
                    context.BeginFigure(new Point(col * Pixel, row * Pixel), isFilled: true);
                    context.LineTo(new Point((col + 1) * Pixel, row * Pixel));
                    context.LineTo(new Point((col + 1) * Pixel, (row + 1) * Pixel));
                    context.LineTo(new Point(col * Pixel, (row + 1) * Pixel));
                    context.EndFigure(isClosed: true);
                }
            }
            return shape;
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
                    SetCapColour(entry.Value, LatchedBrush);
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
                    SetCapColour(entry.Value, PressedBrush);
                }
                else if (entry.Key.IsModifier && controller != null && controller.IsModifierLatched(entry.Key.LatchModifier))
                {
                    // Releasing a key that is also a latched modifier — keep the latch colour.
                    SetCapColour(entry.Value, LatchedBrush);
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
                    SetCapColour(_hostKeyButtons[i].Value, PressedBrush);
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
            };
            Canvas.SetLeft(label, x + Diameter + 4.0);
            Canvas.SetTop(label, y);
            canvas.Children.Add(label);

            _ledVisuals[indicator.Id] = new LedVisual(lamp, on, off);
            return y + Diameter + 2.0;
        }

        /// <summary>
        /// Draws an on-key indicator lamp (a small dot) where the layout puts it, or in the top-right of
        /// a keycap face, and registers it for live updates.
        /// </summary>
        /// <param name="face">The keycap face canvas.</param>
        /// <param name="indicator">The lamp definition.</param>
        /// <param name="width">Keycap width in pixels.</param>
        /// <param name="height">Keycap height in pixels.</param>
        /// <returns>The rectangle the lamp covers.</returns>
        private Rect AddOnKeyLed(Canvas face, KeyboardIndicator indicator, double width, double height)
        {
            const double Diameter = 7.0;
            IBrush off = new SolidColorBrush(Color.FromUInt32(indicator.OffColorArgb));
            IBrush on = new SolidColorBrush(Color.FromUInt32(indicator.OnColorArgb));

            Ellipse lamp = new Ellipse { Width = Diameter, Height = Diameter, Fill = off, IsHitTestVisible = false };
            double left = double.IsNaN(indicator.OnKeyX) ? width - Diameter - 3.0 : (indicator.OnKeyX * width) - (Diameter / 2);
            double top = double.IsNaN(indicator.OnKeyY) ? 3.0 : (indicator.OnKeyY * height) - (Diameter / 2);
            Canvas.SetLeft(lamp, left);
            Canvas.SetTop(lamp, top);
            face.Children.Add(lamp);

            _ledVisuals[indicator.Id] = new LedVisual(lamp, on, off);
            return new Rect(left, top, Diameter, Diameter);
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
