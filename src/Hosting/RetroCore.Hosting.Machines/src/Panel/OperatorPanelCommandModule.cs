//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Machines.OperatorPanel;

namespace RetroCore.Hosting.Machines.Panel
{
    /// <summary>
    /// <c>panel.*</c>: the operator panel of the attached machine (<see cref="IOperatorPanelMachine"/>):
    /// keys, lamps, lamp rows and switches, the same in retrocore-cli, the window app and MCP.
    /// </summary>
    /// <remarks>
    /// <para>The window app's strip and drawn panel run <c>panel.press</c> and <c>panel.set</c> for
    /// every click, so a click, a typed command, a script line and an MCP call all go the same way.</para>
    /// <para>Every command asks for the machine thread: a key press or a switch change changes the
    /// machine, and the lamps are read where the machine runs.</para>
    /// </remarks>
    [CommandModule(Name = "panel", Category = CommandCategories.ScreenAndSound, Description = "Operator panel: list, show and read the attached machine's panel (keys, lamps, lamp rows, switches), press a key, set a switch.")]
    public sealed class OperatorPanelCommandModule
    {
        /// <summary>Brightness from which a lamp shows as fully on in the text panel (two thirds).</summary>
        private const int BrightOn = 43690;

        /// <summary>Open the drawn operator panel in a host that has one (the window app).</summary>
        /// <param name="ctx">Context.</param>
        [Command("panel.window", Description = "Show the drawn operator panel of the attached machine: its tab comes to the front, or its window opens (window app only; retrocore-cli prints it with panel.show). Put it in a start-up script to have the panel in front with the machine.")]
        public void Window(ICommandContext ctx)
        {
            OperatorPanelWindowOpener? opener = ctx.Services?.GetService(typeof(OperatorPanelWindowOpener)) as OperatorPanelWindowOpener;
            if (opener == null)
            {
                ctx.Output.WriteError("panel: this program has no drawn panel; panel.show prints the panel as text.");
                return;
            }

            string? answer = opener.Open();
            if (answer == null) ctx.Output.WriteError("panel: the drawn panel could not be opened.");
            else ctx.Output.WriteLine(answer);
        }

        /// <summary>List the panel's keys and lamps.</summary>
        /// <param name="ctx">Context.</param>
        [Command("panel.keys", Description = "List the operator panel keys of the attached machine (name, what it does, the argument it takes), its lamps (lit or not) and its switches.", RequiresMachineThread = true)]
        public void Keys(ICommandContext ctx)
        {
            IReadOnlyList<OperatorPanelElement> list = OperatorPanels.Of(ctx.Host);
            if (list.Count == 0)
            {
                ctx.Output.WriteLine(ctx.Host == null
                    ? "panel: no machine is attached."
                    : "panel: this machine has no operator panel keys.");
                return;
            }

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < list.Count; i++)
            {
                sb.Clear();
                if (list[i] is OperatorKey key)
                {
                    sb.Append("  key  ").Append(key.Name);
                    if (key.TakesArgument) sb.Append(" <").Append(key.ArgumentName).Append('>');
                    sb.Append("  [").Append(key.Label).Append("]  ").Append(key.Help);
                }
                else if (list[i] is OperatorLamp lamp)
                {
                    sb.Append("  lamp ").Append(lamp.Name).Append("  [").Append(lamp.Label).Append("]  ")
                        .Append(lamp.IsLit ? "lit" : "off").Append("  ").Append(lamp.Help);
                }
                else if (list[i] is OperatorSwitch sw)
                {
                    sb.Append("  ").Append(sw.Kind).Append(' ').Append(sw.Name).Append("  [").Append(sw.Label).Append("]  = ")
                        .Append(sw.Format(sw.Value)).Append("  ").Append(sw.Help).Append(" Values: ").Append(sw.ValuesHelp);
                }
                else
                {
                    // A lamp row, or a kind this host does not know yet: named, panel.show draws it.
                    sb.Append("  ").Append(list[i] is OperatorLampRow ? "lamps " : string.Empty).Append(list[i].Name)
                        .Append("  [").Append(list[i].Label).Append("]  ").Append(list[i].Help);
                }

                string? inactive = list[i].InactiveReason;
                if (inactive != null) sb.Append("  (no effect now: ").Append(inactive).Append(')');
                ctx.Output.WriteLine(sb.ToString());
            }
        }

        /// <summary>Press one key.</summary>
        /// <param name="key">The key's name.</param>
        /// <param name="argument">The key's argument, when it takes one.</param>
        /// <param name="ctx">Context.</param>
        [Command("panel.press", Description = "Press an operator panel key of the attached machine: panel.press <key> [argument], such as panel.press load or panel.press request 009. panel.keys lists the keys.", RequiresMachineThread = true)]
        public void Press(
            [Arg(Name = "key", Description = "The key's name, as panel.keys lists it.", Required = true)] string key,
            [Arg(Name = "argument", Description = "The key's argument, for a key that takes one (such as a device address).")] string? argument,
            ICommandContext ctx)
        {
            if (ctx.Host == null)
            {
                ctx.Output.WriteError("panel: no machine is attached.");
                return;
            }

            OperatorKey? k = OperatorPanels.FindKey(ctx.Host, key);
            if (k == null)
            {
                ctx.Output.WriteError("panel: this machine has no key named '" + key + "'. panel.keys lists the keys.");
                return;
            }

            try
            {
                ctx.Output.WriteLine(k.Press(argument));
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
        }

        /// <summary>Set one switch.</summary>
        /// <param name="name">The switch's name.</param>
        /// <param name="value">The new value.</param>
        /// <param name="ctx">Context.</param>
        [Command("panel.set", Description = "Set an operator panel switch of the attached machine: panel.set <switch> <value>. A toggle takes on or off, a row of toggles a hex number, a rotary switch a position name. A position the machine cannot honour is refused and the switch stays where it was. panel.keys lists the switches.", RequiresMachineThread = true)]
        public void Set(
            [Arg(Name = "switch", Description = "The switch's name, as panel.keys lists it.", Required = true)] string name,
            [Arg(Name = "value", Description = "The new value: on/off, a hex number, or a position name.", Required = true)] string value,
            ICommandContext ctx)
        {
            if (ctx.Host == null)
            {
                ctx.Output.WriteError("panel: no machine is attached.");
                return;
            }

            OperatorSwitch? sw = OperatorPanels.FindSwitch(ctx.Host, name);
            if (sw == null)
            {
                ctx.Output.WriteError("panel: this machine has no switch named '" + name + "'. panel.keys lists the switches.");
                return;
            }

            try
            {
                ctx.Output.WriteLine(sw.Set(value));
            }
            catch (ArgumentException ex)
            {
                ctx.Output.WriteError(ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                ctx.Output.WriteError("panel: " + sw.Name + " stays at " + sw.Format(sw.Value) + ". " + ex.Message);
            }
        }

        /// <summary>Print the panel as text.</summary>
        /// <param name="ctx">Context.</param>
        [Command("panel.show", Description = "Show the attached machine's operator panel as text: lamps (# on, + glowing part of the time, . off), lamp rows grouped as on the panel with their value in hex, switches with their position, keys.", RequiresMachineThread = true)]
        public void Show(ICommandContext ctx)
        {
            IReadOnlyList<OperatorPanelElement> list = OperatorPanels.Of(ctx.Host);
            if (list.Count == 0)
            {
                ctx.Output.WriteLine(ctx.Host == null ? "panel: no machine is attached." : "panel: this machine has no operator panel.");
                return;
            }

            OperatorPanelSnapshot? snap = Capture(ctx.Host);
            IOperatorPanelLiveMachine? live = ctx.Host as IOperatorPanelLiveMachine;
            if (live != null && live.PanelLayout != null)
            {
                ctx.Output.WriteLine(live.PanelLayout.Title + (snap != null ? "  (" + snap.Samples.ToString(System.Globalization.CultureInfo.InvariantCulture) + " samples)" : string.Empty));
            }

            StringBuilder sb = new StringBuilder();
            string? group = null;
            for (int i = 0; i < list.Count; i++)
            {
                OperatorPanelElement e = list[i];
                if (e.Group != null && !string.Equals(e.Group, group, StringComparison.Ordinal))
                {
                    group = e.Group;
                    ctx.Output.WriteLine("[" + group + "]");
                }

                sb.Clear();
                if (e is OperatorLampRow row)
                {
                    sb.Append("  ").Append(row.Label).Append(": ");
                    AppendRow(sb, row, snap);
                    if (snap != null) sb.Append("  = ").Append(RowValue(row, snap).ToString("X", System.Globalization.CultureInfo.InvariantCulture));
                    if (row.Roller != null && row.Legends != null)
                    {
                        OperatorSwitch? roller = OperatorPanels.FindSwitch(ctx.Host, row.Roller);
                        if (roller != null && roller.Value < (ulong)row.Legends.Length) sb.Append("  (").Append(row.Legends[(int)roller.Value]).Append(')');
                    }
                }
                else if (e is OperatorLamp lamp)
                {
                    sb.Append("  lamp ").Append(Glyph(LampBrightness(lamp, snap))).Append(' ').Append(lamp.Label);
                }
                else if (e is OperatorSwitch sw)
                {
                    sb.Append("  ").Append(sw.Kind).Append(' ').Append(sw.Label).Append(" = ").Append(sw.Format(sw.Value));
                    if (sw is OperatorRotary rot && sw.Value < (ulong)rot.Positions.Length) sb.Append(" (").Append(rot.Positions[(int)sw.Value].Label).Append(')');
                }
                else if (e is OperatorKey key)
                {
                    sb.Append("  key [").Append(key.Label).Append(']');
                    if (key.LampSource >= 0 && snap != null) sb.Append(' ').Append(Glyph(snap.BrightnessOf(key.LampSource, key.LampBit)));
                }
                else
                {
                    sb.Append("  ").Append(e.Name).Append(" [").Append(e.Label).Append(']');
                }

                ctx.Output.WriteLine(sb.ToString());
            }
        }

        /// <summary>Print every element and its state as JSON.</summary>
        /// <param name="ctx">Context.</param>
        [Command("panel.read", Description = "Read the attached machine's operator panel as JSON: every element with its kind, name, label and state (an element that has no effect now also has inactive: why; lamps: lit and brightness 0-65535; lamp rows: value and brightness per lamp; switches: value and text). For tests, scripts and MCP.", RequiresMachineThread = true)]
        public void Read(ICommandContext ctx)
        {
            IReadOnlyList<OperatorPanelElement> list = OperatorPanels.Of(ctx.Host);
            OperatorPanelSnapshot? snap = Capture(ctx.Host);
            IOperatorPanelLiveMachine? live = ctx.Host as IOperatorPanelLiveMachine;
            using System.IO.MemoryStream ms = new System.IO.MemoryStream();
            using (System.Text.Json.Utf8JsonWriter w = new System.Text.Json.Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("panel", live?.PanelLayout?.Title ?? string.Empty);
                w.WriteNumber("samples", snap?.Samples ?? 0);
                w.WriteStartArray("elements");
                for (int i = 0; i < list.Count; i++) WriteElement(w, list[i], snap);
                w.WriteEndArray();
                w.WriteEndObject();
            }

            ctx.Output.WriteLine(Encoding.UTF8.GetString(ms.ToArray()));
        }

        /// <summary>A snapshot of a live panel's values, or null for a panel without values.</summary>
        /// <param name="host">The machine.</param>
        /// <returns>The snapshot or null.</returns>
        private static OperatorPanelSnapshot? Capture(object? host)
        {
            if (host is not IOperatorPanelLiveMachine live) return null;
            OperatorPanelSnapshot snap = new OperatorPanelSnapshot(live.PanelValues.Sources);
            live.CapturePanel(snap);
            return snap;
        }

        /// <summary>The brightness of a single lamp: from its value bit, or full / none from IsLit.</summary>
        /// <param name="lamp">The lamp.</param>
        /// <param name="snap">The snapshot, or null.</param>
        /// <returns>0 to 65535.</returns>
        private static int LampBrightness(OperatorLamp lamp, OperatorPanelSnapshot? snap)
        {
            if (lamp.Source >= 0 && snap != null) return snap.BrightnessOf(lamp.Source, lamp.Bit);
            return lamp.IsLit ? 65535 : 0;
        }

        /// <summary>The text mark of a brightness.</summary>
        /// <param name="brightness">0 to 65535.</param>
        /// <returns># fully on, + glowing, . off.</returns>
        private static char Glyph(int brightness) => brightness >= BrightOn ? '#' : brightness > 0 ? '+' : '.';

        /// <summary>Append a row's lamps, with a space between groups.</summary>
        /// <param name="sb">The text.</param>
        /// <param name="row">The row.</param>
        /// <param name="snap">The snapshot, or null (all dark).</param>
        private static void AppendRow(StringBuilder sb, OperatorLampRow row, OperatorPanelSnapshot? snap)
        {
            for (int i = 0; i < row.LampCount; i++)
            {
                if (i > 0 && row.GroupSize > 0 && i % row.GroupSize == 0) sb.Append(' ');
                int bit = row.LampBits[i];
                sb.Append(bit < 0 || snap == null ? (bit < 0 ? '-' : '.') : Glyph(snap.BrightnessOf(row.Source, bit)));
            }
        }

        /// <summary>The value a row shows: the bits its lamps carry, the leftmost highest.</summary>
        /// <param name="row">The row.</param>
        /// <param name="snap">The snapshot.</param>
        /// <returns>The value.</returns>
        private static ulong RowValue(OperatorLampRow row, OperatorPanelSnapshot snap)
        {
            ulong v = 0;
            ulong source = snap.Values[row.Source];
            for (int i = 0; i < row.LampCount; i++)
            {
                int bit = row.LampBits[i];
                if (bit < 0) continue;
                v = (v << 1) | ((source >> bit) & 1);
            }

            return v;
        }

        /// <summary>Write one element as a JSON object.</summary>
        /// <param name="w">The writer.</param>
        /// <param name="e">The element.</param>
        /// <param name="snap">The snapshot, or null.</param>
        private static void WriteElement(System.Text.Json.Utf8JsonWriter w, OperatorPanelElement e, OperatorPanelSnapshot? snap)
        {
            w.WriteStartObject();
            w.WriteString("name", e.Name);
            w.WriteString("label", e.Label);
            if (e.Group != null) w.WriteString("group", e.Group);
            string? inactive = e.InactiveReason;
            if (inactive != null) w.WriteString("inactive", inactive);
            if (e is OperatorKey key)
            {
                w.WriteString("kind", "key");
                if (key.TakesArgument) w.WriteString("argument", key.ArgumentName);
                if (key.LampSource >= 0 && snap != null) w.WriteNumber("brightness", snap.BrightnessOf(key.LampSource, key.LampBit));
            }
            else if (e is OperatorLamp lamp)
            {
                int b = LampBrightness(lamp, snap);
                w.WriteString("kind", "lamp");
                w.WriteBoolean("lit", b >= BrightOn);
                w.WriteNumber("brightness", b);
            }
            else if (e is OperatorLampRow row)
            {
                w.WriteString("kind", "lamps");
                w.WriteNumber("count", row.LampCount);
                if (row.Roller != null) w.WriteString("roller", row.Roller);
                if (snap != null)
                {
                    w.WriteString("value", RowValue(row, snap).ToString("X", System.Globalization.CultureInfo.InvariantCulture));
                    w.WriteStartArray("brightness");
                    for (int i = 0; i < row.LampCount; i++) w.WriteNumberValue(row.LampBits[i] < 0 ? -1 : snap.BrightnessOf(row.Source, row.LampBits[i]));
                    w.WriteEndArray();
                }
            }
            else if (e is OperatorSwitch sw)
            {
                ulong v = sw.Value;
                w.WriteString("kind", sw.Kind);
                w.WriteNumber("value", v);
                w.WriteString("text", sw.Format(v));
                w.WriteBoolean("normal", v == sw.NormalValue);
            }
            else
            {
                w.WriteString("kind", "unknown");
            }

            w.WriteEndObject();
        }
    }
}
