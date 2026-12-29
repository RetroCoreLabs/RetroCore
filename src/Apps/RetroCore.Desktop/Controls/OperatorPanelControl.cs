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
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Desktop.Controls
{
    /// <summary>
    /// Raised when the user clicks something on the drawn operator panel.
    /// </summary>
    /// <param name="commandLine">The shared command that does what the click means, such as <c>panel.press start</c> or <c>panel.set rate process</c>.</param>
    public delegate void OperatorPanelCommandRequested(string commandLine);

    /// <summary>
    /// Draws a machine's whole operator panel from its layout (<see cref="OperatorPanelLayout"/>):
    /// lamps, lamp rows with roller legends, keys, toggle switches, rotary switches and dials.
    /// </summary>
    /// <remarks>
    /// <para>The panel is drawn to look like the original (Ronny 2026-12-02): a light grey face,
    /// darker grey section boxes with white labels, blue-green keys with START green and STOP,
    /// INTERRUPT and POWER OFF red, black knobs, chrome toggles, and lamps in their lit colour
    /// (warm white, TEST amber; the lit colour is inferred, research 11.2). These are hardware
    /// colours and are NOT themed. No picture of the original is shipped.</para>
    /// <para>The control only draws and reports clicks: every click becomes a named shared command
    /// (<see cref="CommandRequested"/>), so a click does what <c>panel.press</c> or
    /// <c>panel.set</c> does in retrocore-cli or over MCP. A left click on a rotary turns it one
    /// position on, a right click one position back.</para>
    /// <para>Lamp brightness comes from <see cref="Update"/> with the machine's snapshot; between
    /// snapshots nothing is read from the machine except switch positions (plain field reads).</para>
    /// </remarks>
    public sealed partial class OperatorPanelControl : Control
    {
        /// <summary>Lamp pitch in a row.</summary>
        private const double Pitch = 16;

        /// <summary>Lamp diameter.</summary>
        private const double LampSize = 11;

        /// <summary>Gap between groups in a row.</summary>
        private const double GroupGap = 6;

        /// <summary>Key size.</summary>
        private const double KeyWidth = 64;

        /// <summary>Key height.</summary>
        private const double KeyHeight = 44;

        // Hardware colours, deliberately not themed (retrocore-avalonia-ui skill, "What must NOT be
        // themed"): a panel looks the same in every theme. From the research colour notes (11.2).
        private static readonly Color FaceColour = Color.FromRgb(0xBF, 0xBD, 0xB5);
        private static readonly Color SectionColour = Color.FromRgb(0x8E, 0x8F, 0x8A);
        private static readonly Color LabelColour = Colors.White;
        private static readonly Color LampOff = Color.FromRgb(0x3A, 0x3A, 0x3D);
        private static readonly Color LampWarmWhite = Color.FromRgb(0xFF, 0xE6, 0x9A);
        private static readonly Color LampAmber = Color.FromRgb(0xFF, 0xB0, 0x20);
        private static readonly Color LampRed = Color.FromRgb(0xE8, 0x40, 0x30);
        private static readonly Color LampGreen = Color.FromRgb(0x50, 0xE0, 0x60);
        private static readonly Color KeyBlueGreen = Color.FromRgb(0x2E, 0x8C, 0x88);
        private static readonly Color KeyGreen = Color.FromRgb(0x3C, 0x9A, 0x4A);
        private static readonly Color KeyRed = Color.FromRgb(0xC0, 0x3A, 0x2C);
        private static readonly Color KeyGrey = Color.FromRgb(0xCC, 0xCC, 0xC6);
        private static readonly Color KeyCream = Color.FromRgb(0xEE, 0xE7, 0xD0);
        private static readonly Color KnobColour = Color.FromRgb(0x16, 0x16, 0x16);
        private static readonly Color ChromeColour = Color.FromRgb(0xDE, 0xDF, 0xE2);
        private static readonly Color SlotColour = Color.FromRgb(0x2A, 0x2A, 0x2A);
        private static readonly Color LegendPaper = Color.FromRgb(0xF4, 0xF2, 0xEA);

        /// <summary>The cursor over a part that works now.</summary>
        private static readonly Cursor HandCursor = new Cursor(StandardCursorType.Hand);

        /// <summary>The element the pointer is over, or null.</summary>
        private OperatorPanelElement? _hovered;

        /// <summary>Where each clickable part is, in panel units.</summary>
        private readonly List<HitArea> _hits = new List<HitArea>();

        /// <summary>The legends laid out (<see cref="LayoutOf"/>).</summary>
        private readonly Dictionary<(string, double, Color), TextLayout> _texts = new Dictionary<(string, double, Color), TextLayout>();

        /// <summary>The elements drawn.</summary>
        private IReadOnlyList<OperatorPanelElement> _elements = Array.Empty<OperatorPanelElement>();

        /// <summary>The layout drawn, or null.</summary>
        private OperatorPanelLayout? _layout;

        /// <summary>The newest snapshot, or null before the first.</summary>
        private OperatorPanelSnapshot? _snapshot;

        /// <summary>The panel values being watched, to count this control in and out.</summary>
        private OperatorPanelValues? _watched;

        /// <summary>Raised for a click, with the command that does it.</summary>
        public event OperatorPanelCommandRequested? CommandRequested;

        /// <summary>
        /// Gets the layout drawn, or null when the machine has none.
        /// </summary>
        public OperatorPanelLayout? Layout => _layout;

        /// <summary>
        /// Gets the elements drawn.
        /// </summary>
        public IReadOnlyList<OperatorPanelElement> Elements => _elements;

        /// <summary>
        /// Gets the last command a click asked for (for tests).
        /// </summary>
        public string? LastCommand { get; private set; }

        /// <summary>Show a machine's panel, or nothing for a machine without a drawn layout.</summary>
        /// <param name="machine">The machine, or null.</param>
        public void ShowMachine(object? machine)
        {
            IOperatorPanelLiveMachine? live = machine as IOperatorPanelLiveMachine;
            IReadOnlyList<OperatorPanelElement> elements = OperatorPanels.Of(machine);
            OperatorPanelLayout? layout = live?.PanelLayout;

            // Before the early return: a panel that left the window (its tab went behind, was
            // floated or docked back) stopped watching, and must watch the same machine again.
            SetWatched(live?.PanelValues);
            if (ReferenceEquals(elements, _elements) && ReferenceEquals(layout, _layout)) return;
            _elements = elements;
            _layout = layout;
            _snapshot = null;
            Hover(null);
            InvalidateMeasure();
            InvalidateVisual();
        }

        /// <summary>Draw a new snapshot of the lamps.</summary>
        /// <param name="snapshot">The snapshot.</param>
        public void Update(OperatorPanelSnapshot snapshot)
        {
            _snapshot = snapshot;
            InvalidateVisual();
        }

        /// <summary>Stop counting this control as a watcher (call when the window closes).</summary>
        public void Detach()
        {
            SetWatched(null);
        }

        /// <summary>
        /// The brightness a lamp of a row (or a single lamp, index 0) is drawn with now, 0 to 65535.
        /// For tests.
        /// </summary>
        /// <param name="name">The element's name.</param>
        /// <param name="lamp">The lamp's index in the row.</param>
        /// <returns>The brightness; -1 when there is no such lamp or it is a dark lamp.</returns>
        public int DrawnBrightness(string name, int lamp)
        {
            OperatorPanelElement? e = FindElement(name);
            if (e is OperatorLampRow row)
            {
                if (lamp < 0 || lamp >= row.LampCount || row.LampBits[lamp] < 0) return -1;
                return _snapshot == null ? 0 : _snapshot.BrightnessOf(row.Source, row.LampBits[lamp]);
            }

            if (e is OperatorLamp l) return LampBrightness(l);
            return -1;
        }

        /// <summary>
        /// Click an element as the mouse does (for tests and keyboard use).
        /// </summary>
        /// <param name="name">The element's name.</param>
        /// <param name="part">For a row of toggles, the switch index from the left; otherwise ignored.</param>
        /// <param name="back">True for a right click (a rotary turns back).</param>
        /// <returns>The command asked for, or null when the element does nothing on a click.</returns>
        public string? Click(string name, int part, bool back)
        {
            OperatorPanelElement? e = FindElement(name);
            return e == null ? null : Activate(e, part, back);
        }

        /// <inheritdoc/>
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            _hits.Clear();
            OperatorPanelLayout? layout = _layout;
            if (layout == null) return;
            double scale = Math.Min(Bounds.Width / layout.Width, Bounds.Height / layout.Height);
            if (scale <= 0 || double.IsNaN(scale)) return;
            using (context.PushTransform(Matrix.CreateScale(scale, scale)))
            {
                if (layout.IsOriginal)
                {
                    DrawOriginal(context, layout);
                    return;
                }

                context.FillRectangle(new SolidColorBrush(FaceColour), new Rect(0, 0, layout.Width, layout.Height), 6);
                for (int i = 0; i < layout.Sections.Length; i++) DrawSection(context, layout.Sections[i]);
                for (int i = 0; i < _elements.Count; i++)
                {
                    OperatorPanelElement e = _elements[i];
                    if (e.X < 0 || e.Y < 0) continue;
                    switch (e)
                    {
                        case OperatorLampRow row: DrawLampRow(context, row); break;
                        case OperatorLamp lamp: DrawLamp(context, lamp); break;
                        case OperatorKey key: DrawKey(context, key); break;
                        case OperatorToggleRow toggles: DrawToggleRow(context, toggles); break;
                        case OperatorToggle toggle: DrawToggle(context, toggle); break;
                        case OperatorRotary rotary: DrawRotary(context, rotary); break;
                    }
                }
            }
        }

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size availableSize)
        {
            if (_layout == null) return new Size(0, 0);
            double w = double.IsInfinity(availableSize.Width) ? _layout.Width : availableSize.Width;
            double h = double.IsInfinity(availableSize.Height) ? _layout.Height : availableSize.Height;
            double scale = Math.Min(w / _layout.Width, h / _layout.Height);
            return new Size(_layout.Width * scale, _layout.Height * scale);
        }

        /// <inheritdoc/>
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (_layout == null) return;
            double scale = Math.Min(Bounds.Width / _layout.Width, Bounds.Height / _layout.Height);
            if (scale <= 0) return;
            Point p = e.GetPosition(this);
            Point q = new Point(p.X / scale, p.Y / scale);
            bool back = e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (_hits[i].Area.Contains(q))
                {
                    Activate(_hits[i].Element, _hits[i].Part, back);
                    e.Handled = true;
                    return;
                }
            }
        }

        /// <inheritdoc/>
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            SetWatched(null);
        }

        /// <inheritdoc/>
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_layout == null) return;
            double scale = Math.Min(Bounds.Width / _layout.Width, Bounds.Height / _layout.Height);
            if (scale <= 0) return;
            Point p = e.GetPosition(this);
            Hover(ElementAt(new Point(p.X / scale, p.Y / scale)));
        }

        /// <inheritdoc/>
        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            Hover(null);
        }

        /// <summary>
        /// Show that the pointer is over an element (tests call it through <see cref="HoverForTests"/>):
        /// the hand cursor and an outline when it works now; its tooltip says what it does, or why
        /// it does nothing.
        /// </summary>
        /// <param name="element">The element, or null for none.</param>
        private void Hover(OperatorPanelElement? element)
        {
            string? why = element?.InactiveReason;
            Cursor = element != null && why == null ? HandCursor : null;
            string? tip = element == null ? null : why == null ? element.Help : "No effect now: " + why;
            if (!string.Equals(tip, ToolTip.GetTip(this) as string, StringComparison.Ordinal)) ToolTip.SetTip(this, tip);
            if (ReferenceEquals(element, _hovered)) return;
            _hovered = element;
            InvalidateVisual();
        }

        /// <summary>Put the pointer over an element by name (for tests).</summary>
        /// <param name="name">The element's name.</param>
        public void HoverForTests(string name)
        {
            Hover(FindElement(name));
        }

        /// <summary>The clickable element at a place, the one drawn last first.</summary>
        /// <param name="q">The place, in panel units.</param>
        /// <returns>The element, or null.</returns>
        private OperatorPanelElement? ElementAt(Point q)
        {
            for (int i = _hits.Count - 1; i >= 0; i--)
            {
                if (_hits[i].Area.Contains(q)) return _hits[i].Element;
            }

            return null;
        }

        /// <summary>A face colour, moved towards the section grey for an element that has no effect now.</summary>
        /// <param name="colour">The colour.</param>
        /// <param name="dim">True when it has no effect.</param>
        /// <returns>The colour to draw.</returns>
        private static Color Dim(Color colour, bool dim) => dim ? Mix(colour, SectionColour, 0.55) : colour;

        /// <summary>A legend colour; dimmed less than the face, so it stays readable.</summary>
        /// <param name="colour">The colour.</param>
        /// <param name="dim">True when it has no effect.</param>
        /// <returns>The colour to draw.</returns>
        private static Color Ink(Color colour, bool dim) => dim ? Mix(colour, SectionColour, 0.40) : colour;

        /// <summary>A colour part of the way to another.</summary>
        /// <param name="from">The first colour.</param>
        /// <param name="to">The second.</param>
        /// <param name="part">0 to 1.</param>
        /// <returns>The mix.</returns>
        private static Color Mix(Color from, Color to, double part)
        {
            return Color.FromRgb((byte)(from.R + ((to.R - from.R) * part)), (byte)(from.G + ((to.G - from.G) * part)), (byte)(from.B + ((to.B - from.B) * part)));
        }

        /// <summary>The width of a row of lamps or switches.</summary>
        /// <param name="count">Lamps or switches.</param>
        /// <param name="group">Group size, 0 for none.</param>
        /// <returns>The width.</returns>
        private static double RowWidth(int count, int group)
        {
            int gaps = group > 0 ? (count - 1) / group : 0;
            return (count * Pitch) + (gaps * GroupGap);
        }

        /// <summary>The left edge of lamp or switch i in a row.</summary>
        /// <param name="x">Row left edge.</param>
        /// <param name="i">Index.</param>
        /// <param name="group">Group size, 0 for none.</param>
        /// <returns>The left edge.</returns>
        private static double RowX(double x, int i, int group) => x + (i * Pitch) + (group > 0 ? (i / group) * GroupGap : 0);

        /// <summary>The colour of a lit lamp, the same wherever a lamp is drawn.</summary>
        /// <param name="colour">The lamp's colour.</param>
        /// <returns>The brush.</returns>
        internal static IBrush LitLampBrush(OperatorLampColour colour) => LampBrush(colour, ushort.MaxValue);

        /// <summary>A lamp colour blended from off to lit by brightness.</summary>
        /// <param name="colour">The lit colour.</param>
        /// <param name="brightness">0 to 65535.</param>
        /// <returns>The brush.</returns>
        private static IBrush LampBrush(OperatorLampColour colour, int brightness)
        {
            Color on = colour == OperatorLampColour.Amber ? LampAmber : colour == OperatorLampColour.Red ? LampRed
                : colour == OperatorLampColour.Green ? LampGreen : LampWarmWhite;
            double f = brightness / 65535.0;
            byte Mix(byte a, byte b) => (byte)(a + ((b - a) * f));
            return new SolidColorBrush(Color.FromRgb(Mix(LampOff.R, on.R), Mix(LampOff.G, on.G), Mix(LampOff.B, on.B)));
        }

        /// <summary>Draw text.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="text">The text.</param>
        /// <param name="x">Left edge, or centre when centred.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="size">Font size.</param>
        /// <param name="colour">Colour.</param>
        /// <param name="centred">True to centre on x.</param>
        private void Text(DrawingContext ctx, string text, double x, double y, double size, Color colour, bool centred)
        {
            TextLayout line = LayoutOf(text, size, colour);
            line.Draw(ctx, new Point(centred ? x - (line.Width / 2) : x, y));
        }

        /// <summary>
        /// A piece of text laid out, kept from picture to picture: laying out the few hundred legends
        /// of a panel again for every one of its 30 pictures a second took the window thread nearly
        /// all its time.
        /// </summary>
        /// <param name="text">The text, one line.</param>
        /// <param name="size">Font size.</param>
        /// <param name="colour">Colour.</param>
        /// <returns>The text, ready to draw.</returns>
        private TextLayout LayoutOf(string text, double size, Color colour)
        {
            (string, double, Color) key = (text, size, colour);
            if (_texts.TryGetValue(key, out TextLayout? line)) return line;
            line = new TextLayout(text, Typeface.Default, size, new SolidColorBrush(colour));
            _texts.Add(key, line);
            return line;
        }

        /// <summary>Draw a section box with its title.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="s">The section.</param>
        private void DrawSection(DrawingContext ctx, OperatorPanelSection s)
        {
            ctx.FillRectangle(new SolidColorBrush(SectionColour), new Rect(s.X, s.Y, s.Width, s.Height), 4);
            ctx.DrawRectangle(new Pen(new SolidColorBrush(LabelColour), 1), new Rect(s.X + 0.5, s.Y + 0.5, s.Width - 1, s.Height - 1), 4);
            if (s.Title.Length > 0) Text(ctx, s.Title, s.X + 8, s.Y + 4, 10, LabelColour, false);
        }

        /// <summary>Count this control as a watcher of new values, and out of old ones.</summary>
        /// <param name="values">The values to watch, or null.</param>
        private void SetWatched(OperatorPanelValues? values)
        {
            if (ReferenceEquals(values, _watched)) return;
            _watched?.RemoveWatcher();
            _watched = values;
            _watched?.AddWatcher();
        }

        /// <summary>Find an element by name.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The element or null.</returns>
        private OperatorPanelElement? FindElement(string name)
        {
            for (int i = 0; i < _elements.Count; i++)
            {
                if (string.Equals(_elements[i].Name, name, StringComparison.OrdinalIgnoreCase)) return _elements[i];
            }

            return null;
        }

        /// <summary>Find a switch by name.</summary>
        /// <param name="name">The name.</param>
        /// <returns>The switch or null.</returns>
        private OperatorSwitch? FindSwitch(string? name) => name == null ? null : FindElement(name) as OperatorSwitch;

        /// <summary>The brightness of a single lamp.</summary>
        /// <param name="lamp">The lamp.</param>
        /// <returns>0 to 65535.</returns>
        private int LampBrightness(OperatorLamp lamp)
        {
            if (lamp.Source >= 0 && _snapshot != null) return _snapshot.BrightnessOf(lamp.Source, lamp.Bit);
            return lamp.IsLit ? 65535 : 0;
        }

        /// <summary>Turn a click into its command and raise it.</summary>
        /// <param name="e">The element.</param>
        /// <param name="part">The switch index in a row.</param>
        /// <param name="back">True to turn a rotary back.</param>
        /// <returns>The command, or null.</returns>
        private string? Activate(OperatorPanelElement e, int part, bool back)
        {
            // Drawn dimmed: it has no effect now, so a click does nothing.
            if (e.InactiveReason != null) return null;
            string? line = null;
            switch (e)
            {
                case OperatorKey key:
                    if (!key.TakesArgument) line = "panel.press " + key.Name;
                    break;
                case OperatorToggleRow row:
                    if (part >= 0 && part < row.Bits)
                    {
                        ulong v = row.Value ^ (1ul << (row.Bits - 1 - part));
                        line = "panel.set " + row.Name + " " + row.Format(v);
                    }

                    break;
                case OperatorToggle toggle:
                    line = "panel.set " + toggle.Name + " " + (toggle.Value != 0 ? "off" : "on");
                    break;
                case OperatorRotary rot:
                {
                    int next = rot.NextPosition(back);
                    line = "panel.set " + rot.Name + " " + rot.Positions[next].Name;
                    break;
                }
            }

            if (line == null) return null;
            LastCommand = line;
            OperatorPanelCommandRequested? h = CommandRequested;
            if (h != null) h(line);
            return line;
        }

        /// <summary>Draw a row of lamps, with its label and roller legend.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="row">The row.</param>
        private void DrawLampRow(DrawingContext ctx, OperatorLampRow row)
        {
            Text(ctx, row.Label, row.X, row.Y - 14, 9, LabelColour, false);
            double w = RowWidth(row.LampCount, row.GroupSize);
            ctx.FillRectangle(new SolidColorBrush(SlotColour), new Rect(row.X - 3, row.Y - 2, w + 4, LampSize + 4), 3);
            for (int i = 0; i < row.LampCount; i++)
            {
                int bit = row.LampBits[i];
                int b = bit < 0 || _snapshot == null ? 0 : _snapshot.BrightnessOf(row.Source, bit);
                double lx = RowX(row.X, i, row.GroupSize);
                ctx.DrawEllipse(LampBrush(row.Colour, b), null, new Rect(lx, row.Y, LampSize, LampSize));
            }

            OperatorSwitch? roller = FindSwitch(row.Roller);
            if (row.Legends != null && roller != null)
            {
                ulong pos = roller.Value;
                string legend = pos < (ulong)row.Legends.Length ? row.Legends[(int)pos] : string.Empty;

                // Roller legend strips are white with black text on the real panels.
                ctx.FillRectangle(new SolidColorBrush(LegendPaper), new Rect(row.X - 3, row.Y + LampSize + 4, w + 4, 13));
                Text(ctx, legend, row.X, row.Y + LampSize + 4, 9, Colors.Black, false);
            }
        }

        /// <summary>Draw a single lamp with its label under it.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="lamp">The lamp.</param>
        private void DrawLamp(DrawingContext ctx, OperatorLamp lamp)
        {
            ctx.DrawEllipse(new SolidColorBrush(SlotColour), null, new Rect(lamp.X + 16, lamp.Y, 18, 18));
            ctx.DrawEllipse(LampBrush(lamp.Colour, LampBrightness(lamp)), null, new Rect(lamp.X + 18, lamp.Y + 2, 14, 14));
            Text(ctx, lamp.Label, lamp.X + 25, lamp.Y + 20, 9, LabelColour, true);
        }

        /// <summary>Draw a key; a key with a lamp lights up.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="key">The key.</param>
        private void DrawKey(DrawingContext ctx, OperatorKey key)
        {
            Color c = KeyColour(key);
            bool dim = key.InactiveReason != null;
            bool light = c == KeyGrey || c == KeyCream || c == Colors.White;
            Color ink = Ink(light ? Colors.Black : Colors.White, dim);
            c = Dim(c, dim);
            Rect r = new Rect(key.X, key.Y, KeyWidth, KeyHeight);
            ctx.FillRectangle(new SolidColorBrush(c), r, 3);
            ctx.DrawRectangle(new Pen(new SolidColorBrush(SlotColour), 1.5), r, 3);
            if (ReferenceEquals(_hovered, key) && !dim) ctx.DrawRectangle(new Pen(new SolidColorBrush(LabelColour), 1.5), r.Inflate(2), 4);
            int space = key.Label.IndexOf(' ');
            if (space < 0)
            {
                Text(ctx, key.Label, key.X + (KeyWidth / 2), key.Y + 15, 9, ink, true);
            }
            else
            {
                Text(ctx, key.Label.Substring(0, space), key.X + (KeyWidth / 2), key.Y + 9, 9, ink, true);
                Text(ctx, key.Label.Substring(space + 1), key.X + (KeyWidth / 2), key.Y + 21, 9, ink, true);
            }

            _hits.Add(new HitArea(r, key, -1));
        }

        /// <summary>The colour of a key cap: white while its own lamp is lit.</summary>
        /// <param name="key">The key.</param>
        /// <returns>The colour.</returns>
        private Color KeyColour(OperatorKey key)
        {
            Color c = key.Colour switch
            {
                OperatorKeyColour.Green => KeyGreen,
                OperatorKeyColour.Red => KeyRed,
                OperatorKeyColour.Grey => KeyGrey,
                OperatorKeyColour.Cream => KeyCream,
                OperatorKeyColour.Blue => KeyBlue,
                _ => KeyBlueGreen,
            };
            if (key.LampSource >= 0 && _snapshot != null && _snapshot.BrightnessOf(key.LampSource, key.LampBit) > 0) c = Colors.White;
            return c;
        }

        /// <summary>Draw a row of toggles; down is 1.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="row">The row.</param>
        private void DrawToggleRow(DrawingContext ctx, OperatorToggleRow row)
        {
            Text(ctx, row.Label, row.X, row.Y - 26, 9, LabelColour, false);
            ulong v = row.Value;
            bool dim = row.InactiveReason != null;
            for (int i = 0; i < row.Bits; i++)
            {
                double x = RowX(row.X, i, row.GroupSize);
                if (row.GroupSize > 0 && i % row.GroupSize == 0)
                {
                    Text(ctx, (row.FirstNumber + i).ToString(CultureInfo.InvariantCulture), x, row.Y - 13, 8, LabelColour, false);
                }

                bool on = ((v >> (row.Bits - 1 - i)) & 1) != 0;
                DrawBat(ctx, x + 2, row.Y, on, dim);
                _hits.Add(new HitArea(new Rect(x, row.Y - 2, Pitch, 36), row, i));
            }
        }

        /// <summary>Draw one toggle with its two position names.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="toggle">The toggle.</param>
        private void DrawToggle(DrawingContext ctx, OperatorToggle toggle)
        {
            bool dim = toggle.InactiveReason != null;
            Color ink = Ink(LabelColour, dim);
            Text(ctx, toggle.Label, toggle.X + 20, toggle.Y - 14, 8, ink, true);
            Text(ctx, toggle.OffLabel, toggle.X + 20, toggle.Y - 2, 7, ink, true);
            DrawBat(ctx, toggle.X + 14, toggle.Y + 10, toggle.Value != 0, dim);
            Text(ctx, toggle.OnLabel, toggle.X + 20, toggle.Y + 44, 7, Ink(LabelColour, dim || toggle.OnRefusal != null), true);
            _hits.Add(new HitArea(new Rect(toggle.X, toggle.Y - 14, 40, 70), toggle, -1));
        }

        /// <summary>Draw a chrome bat lever in its slot.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="x">Left edge.</param>
        /// <param name="y">Top edge.</param>
        /// <param name="down">True when down (1).</param>
        /// <param name="dim">True when the switch has no effect now.</param>
        private static void DrawBat(DrawingContext ctx, double x, double y, bool down, bool dim)
        {
            IBrush slot = new SolidColorBrush(Dim(SlotColour, dim));
            ctx.FillRectangle(slot, new Rect(x, y, 12, 32), 3);
            IBrush chrome = new SolidColorBrush(Dim(ChromeColour, dim));
            ctx.DrawEllipse(chrome, new Pen(slot, 1), new Rect(x + 1, down ? y + 19 : y + 1, 10, 12));
        }

        /// <summary>Draw a rotary: a dial, a roller knob, or a pointer knob with its position names.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="rot">The rotary.</param>
        private void DrawRotary(DrawingContext ctx, OperatorRotary rot)
        {
            int pos = (int)Math.Min(rot.Value, (ulong)(rot.Positions.Length - 1));
            bool dim = rot.InactiveReason != null;
            Color ink = Ink(LabelColour, dim);
            IBrush knob = new SolidColorBrush(Dim(KnobColour, dim));
            IBrush white = new SolidColorBrush(ink);
            if (rot.IsDial)
            {
                // A load-unit dial: a black knob in a silver ring, the digit in the window.
                Text(ctx, rot.Label, rot.X + 20, rot.Y - 14, 8, ink, true);
                ctx.DrawEllipse(new SolidColorBrush(ChromeColour), null, new Rect(rot.X, rot.Y, 40, 40));
                ctx.DrawEllipse(knob, null, new Rect(rot.X + 6, rot.Y + 6, 28, 28));
                Text(ctx, rot.Positions[pos].Label, rot.X + 20, rot.Y + 12, 12, LabelColour, true);
                _hits.Add(new HitArea(new Rect(rot.X, rot.Y - 14, 40, 56), rot, -1));
                return;
            }

            bool roller = IsRoller(rot.Name);
            if (roller)
            {
                // A roller select knob: small, beside its row; the legend is on the row's strip.
                ctx.DrawEllipse(knob, null, new Rect(rot.X, rot.Y, 26, 26));
                Pointer(ctx, rot.X + 13, rot.Y + 13, 11, pos, rot.Positions.Length);
                Text(ctx, rot.Positions[pos].Label, rot.X + 32, rot.Y + 6, 10, LabelColour, false);
                _hits.Add(new HitArea(new Rect(rot.X, rot.Y, 60, 26), rot, -1));
                return;
            }

            // A pointer knob with the position names listed under it, the chosen one marked.
            Text(ctx, rot.Label, rot.X + 50, rot.Y - 14, 9, ink, true);
            ctx.DrawEllipse(knob, null, new Rect(rot.X + 32, rot.Y, 36, 36));
            Pointer(ctx, rot.X + 50, rot.Y + 18, 16, pos, rot.Positions.Length);
            for (int i = 0; i < rot.Positions.Length; i++)
            {
                double ty = rot.Y + 40 + (i * 11);
                if (i == pos) ctx.FillRectangle(white, new Rect(rot.X + 2, ty + 1, 96, 10));
                Text(ctx, rot.Positions[i].Label, rot.X + 50, ty, 8, i == pos ? Colors.Black : Ink(LabelColour, dim || rot.Positions[i].Refusal != null), true);
            }

            _hits.Add(new HitArea(new Rect(rot.X, rot.Y - 14, 100, 54 + (rot.Positions.Length * 11)), rot, -1));
        }

        /// <summary>Draw a knob's white pointer for a position.</summary>
        /// <param name="ctx">The context.</param>
        /// <param name="cx">Centre x.</param>
        /// <param name="cy">Centre y.</param>
        /// <param name="r">Length.</param>
        /// <param name="pos">Position.</param>
        /// <param name="count">Positions.</param>
        private static void Pointer(DrawingContext ctx, double cx, double cy, double r, int pos, int count)
        {
            // Positions spread over 270 degrees, the first at lower left.
            double a = (-225.0 + (270.0 * pos / Math.Max(1, count - 1))) * Math.PI / 180.0;
            ctx.DrawLine(new Pen(new SolidColorBrush(LabelColour), 2.5), new Point(cx, cy), new Point(cx + (r * Math.Cos(a)), cy + (r * Math.Sin(a))));
        }

        /// <summary>True when a lamp row names this rotary as its roller.</summary>
        /// <param name="name">The rotary's name.</param>
        /// <returns>True for a roller select.</returns>
        private bool IsRoller(string name)
        {
            for (int i = 0; i < _elements.Count; i++)
            {
                if (_elements[i] is OperatorLampRow row && string.Equals(row.Roller, name, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>A clickable part of the panel.</summary>
        private readonly struct HitArea
        {
            /// <summary>Make one.</summary>
            /// <param name="area">Where, in panel units.</param>
            /// <param name="element">The element.</param>
            /// <param name="part">The switch index in a row, or -1.</param>
            public HitArea(Rect area, OperatorPanelElement element, int part)
            {
                Area = area;
                Element = element;
                Part = part;
            }

            /// <summary>Gets where.</summary>
            public Rect Area { get; }

            /// <summary>Gets the element.</summary>
            public OperatorPanelElement Element { get; }

            /// <summary>Gets the part.</summary>
            public int Part { get; }
        }
    }
}
