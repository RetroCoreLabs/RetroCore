//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Abstractions.Controllers;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>controller.*</c> commands: the game pads the program sees, and the virtual pads a script,
    /// a test or MCP plugs in, presses and moves instead of a pad on the desk.
    /// </summary>
    /// <remarks>
    /// <para>A virtual pad goes into the same pad inbox as a real pad (see
    /// <see cref="VirtualGamepads"/>), so it reaches a machine through the same router and the same
    /// <c>machine.controller.setup PORT source=padN</c> settings. These commands do not touch the
    /// machine; the router hands the new state to the machine's ports at its next frame.</para>
    /// <para>Pads are named as in the settings: <c>pad1</c> is the first pad plugged in, real or
    /// virtual. A command takes <c>2</c> or <c>pad2</c>.</para>
    /// </remarks>
    [CommandModule(Name = "controller", Category = CommandCategories.Input, Description = "Game pads: list them, and plug in, press and move virtual pads (for scripts, tests and MCP).")]
    public sealed class ControllerCommandModule
    {
        // ── Fields ──

        private readonly VirtualGamepads? _virtual;

        // ── Constants ──

        // What to say when the program gave the module no pad inbox.
        private const string NoInbox = "This program has no game pad inbox, so it has no virtual pads.";

        // The button names, for the help text.
        private const string ButtonNames =
            "a b x y (the bottom, right, left and top face buttons), face (all four), lb rb (shoulders),\n" +
            "lt rt (triggers, pulled all the way), back start guide, ls rs (sticks pressed in),\n" +
            "dup ddown dleft dright (the d-pad); join several with +, for example a+dup";

        // ── Constructors ──

        /// <summary>
        /// Builds the module with no pad inbox; every virtual pad command says so. Used by the
        /// reflection discoverer when the host registers nothing.
        /// </summary>
        public ControllerCommandModule()
        {
            _virtual = null;
        }

        /// <summary>
        /// Builds the module on the program's virtual pads.
        /// </summary>
        /// <param name="virtualPads">
        /// The virtual pads, writing into the program's pad inbox; null for none.
        /// </param>
        public ControllerCommandModule(VirtualGamepads? virtualPads)
        {
            _virtual = virtualPads;
        }

        // ── Public methods ──

        /// <summary>
        /// Lists every game pad plugged in now, real and virtual, with its pad number.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.pads", Description = "List the game pads plugged in now (real and virtual), as pad1, pad2, ... the way machine.controller.setup source=padN names them.")]
        public void Pads(ICommandContext ctx)
        {
            if (_virtual == null)
            {
                ctx.Output.WriteLine(NoInbox);
                return;
            }
            GamepadInbox inbox = _virtual.Inbox;
            int slots = inbox.SlotCount;
            int shown = 0;
            for (int pad = 0; pad < slots; pad++)
            {
                if (!inbox.TryRead(pad, out GamepadState state))
                {
                    continue;
                }
                bool isVirtual = inbox.IsVirtual(pad);
                ctx.Output.WriteLine(PadName(pad) + "  " + inbox.NameOf(pad) + "  (" + (isVirtual ? "virtual" : "real") + ")  " + StateText(state));
                shown++;
            }
            if (shown == 0)
            {
                ctx.Output.WriteLine("No game pad is plugged in. controller.virtual.plug plugs in a virtual one.");
            }
        }

        /// <summary>
        /// Plugs in a virtual pad, let go and centred.
        /// </summary>
        /// <param name="name">
        /// The name shown for it; empty gives "Virtual pad N".
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.plug",
            Description = "Plug in a virtual game pad. It gets the lowest free pad number, like a real pad, and drives a port set to source=padN.",
            DetailedHelp =
                "controller.virtual.plug [NAME]\n" +
                "Plugs in a virtual pad, let go and centred, and says its pad number. It goes into the same\n" +
                "pad inbox as a real pad, so a port reads it through the usual settings, for example\n" +
                "  machine.controller.setup control2 source=pad1\n" +
                "Then: controller.virtual.press / .release / .stick / .trigger / .state / .unplug.")]
        public void Plug(
            [Arg(Name = "name", Description = "The name shown for the pad (optional).", Required = false, Rest = true)] string name,
            ICommandContext ctx)
        {
            if (_virtual == null)
            {
                ctx.Output.WriteError(NoInbox);
                return;
            }
            int pad = _virtual.Plug(name);
            ctx.Output.WriteLine(PadName(pad) + ": " + _virtual.Inbox.NameOf(pad) + " plugged in. A port uses it with source=" + PadName(pad) + ".");
        }

        /// <summary>
        /// Unplugs a virtual pad, or all of them.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>), or <c>all</c>.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.unplug", Description = "Unplug a virtual game pad (PAD, e.g. pad1), or all of them (all). A port it drove reads let go.")]
        public void Unplug(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1, or all.")] string pad,
            ICommandContext ctx)
        {
            if (_virtual == null)
            {
                ctx.Output.WriteError(NoInbox);
                return;
            }
            if (string.Equals((pad ?? string.Empty).Trim(), "all", StringComparison.OrdinalIgnoreCase))
            {
                int count = _virtual.Count;
                _virtual.UnplugAll();
                ctx.Output.WriteLine(count.ToString(CultureInfo.InvariantCulture) + " virtual pad(s) unplugged.");
                return;
            }
            if (!TryVirtualPad(pad, ctx, out int number))
            {
                return;
            }
            _virtual.Unplug(number);
            ctx.Output.WriteLine(PadName(number) + " unplugged.");
        }

        /// <summary>
        /// Presses buttons of a virtual pad and keeps them down.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>).
        /// </param>
        /// <param name="buttons">
        /// Button names joined with <c>+</c>.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.press",
            Description = "Press buttons of a virtual pad and keep them down until controller.virtual.release.",
            DetailedHelp =
                "controller.virtual.press PAD BUTTONS\n" +
                "Buttons: " + ButtonNames + ".\n" +
                "Example: controller.virtual.press pad1 a+dup   (fire with the south button, d-pad up)")]
        public void Press(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1.")] string pad,
            [Arg(Name = "buttons", Description = "Button names joined with +, e.g. a+dup.")] string buttons,
            ICommandContext ctx)
        {
            if (!TryVirtualPad(pad, ctx, out int number) || !TryButtons(buttons, ctx, out GamepadButtons b))
            {
                return;
            }
            _virtual!.Press(number, b);
            WriteState(number, ctx);
        }

        /// <summary>
        /// Lets buttons of a virtual pad go, or everything.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>).
        /// </param>
        /// <param name="buttons">
        /// Button names joined with <c>+</c>; empty or <c>all</c> lets everything go and centres
        /// both sticks.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.release",
            Description = "Let buttons of a virtual pad go; with no buttons (or all) let everything go and centre both sticks.",
            DetailedHelp =
                "controller.virtual.release PAD [BUTTONS|all]\n" +
                "Buttons: " + ButtonNames + ".")]
        public void Release(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1.")] string pad,
            [Arg(Name = "buttons", Description = "Button names joined with +; empty or all lets everything go.", Required = false)] string buttons,
            ICommandContext ctx)
        {
            if (!TryVirtualPad(pad, ctx, out int number))
            {
                return;
            }
            string text = (buttons ?? string.Empty).Trim();
            if (text.Length == 0 || string.Equals(text, "all", StringComparison.OrdinalIgnoreCase))
            {
                _virtual!.ReleaseAll(number);
            }
            else
            {
                if (!TryButtons(text, ctx, out GamepadButtons b))
                {
                    return;
                }
                _virtual!.Release(number, b);
            }
            WriteState(number, ctx);
        }

        /// <summary>
        /// Puts a stick of a virtual pad at a position.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>).
        /// </param>
        /// <param name="stick">
        /// <c>left</c> or <c>right</c>.
        /// </param>
        /// <param name="x">
        /// Across: -32768 to 32767, or <c>min</c>, <c>centre</c>, <c>max</c>.
        /// </param>
        /// <param name="y">
        /// Up and down: -32768 (up) to 32767 (down), or <c>min</c>, <c>centre</c>, <c>max</c>.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.stick",
            Description = "Put a stick of a virtual pad at a position: X across (negative left), Y up and down (negative UP), -32768 to 32767.",
            DetailedHelp =
                "controller.virtual.stick PAD left|right X Y\n" +
                "X: -32768 is full left, 0 the middle, 32767 full right.\n" +
                "Y: -32768 is full UP, 0 the middle, 32767 full DOWN (the one sign rule of the controller code).\n" +
                "min, centre (or center) and max may be written instead of the numbers.\n" +
                "A stick closes a joystick switch past the dead zone (8000); an analog port takes the position.\n" +
                "Examples: controller.virtual.stick pad1 left 0 min      (up)\n" +
                "          controller.virtual.stick pad1 left max centre (right)")]
        public void Stick(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1.")] string pad,
            [Arg(Name = "stick", Description = "left or right.")] string stick,
            [Arg(Name = "x", Description = "Across, -32768 (left) to 32767 (right), or min/centre/max.")] string x,
            [Arg(Name = "y", Description = "Up and down, -32768 (up) to 32767 (down), or min/centre/max.")] string y,
            ICommandContext ctx)
        {
            if (!TryVirtualPad(pad, ctx, out int number) || !TrySide(stick, "stick", ctx, out GamepadSide side))
            {
                return;
            }
            if (!TryAxis(x, -32768, ctx, out short ax) || !TryAxis(y, -32768, ctx, out short ay))
            {
                return;
            }
            _virtual!.SetStick(number, side, ax, ay);
            WriteState(number, ctx);
        }

        /// <summary>
        /// Pulls a trigger of a virtual pad to a position.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>).
        /// </param>
        /// <param name="trigger">
        /// <c>left</c> or <c>right</c>.
        /// </param>
        /// <param name="value">
        /// 0 (out) to 32767 (all the way in), or <c>min</c>, <c>max</c>.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.trigger",
            Description = "Pull a trigger of a virtual pad: 0 (out) to 32767 (all the way in). From half way it also counts as the lt / rt button.")]
        public void Trigger(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1.")] string pad,
            [Arg(Name = "trigger", Description = "left or right.")] string trigger,
            [Arg(Name = "value", Description = "0 to 32767, or min/max.")] string value,
            ICommandContext ctx)
        {
            if (!TryVirtualPad(pad, ctx, out int number) || !TrySide(trigger, "trigger", ctx, out GamepadSide side))
            {
                return;
            }
            if (!TryAxis(value, 0, ctx, out short v))
            {
                return;
            }
            if (v < 0)
            {
                ctx.Output.WriteError("A trigger goes from 0 to 32767.");
                return;
            }
            _virtual!.SetTrigger(number, side, v);
            WriteState(number, ctx);
        }

        /// <summary>
        /// Shows what a virtual pad is doing, or every virtual pad.
        /// </summary>
        /// <param name="pad">
        /// The pad (<c>2</c> or <c>pad2</c>), or empty for all.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("controller.virtual.state", Description = "Show what a virtual pad is doing (buttons down, sticks, triggers); with no pad, every virtual pad.")]
        public void State(
            [Arg(Name = "pad", Description = "The pad: 1 or pad1; empty for all.", Required = false)] string pad,
            ICommandContext ctx)
        {
            if (_virtual == null)
            {
                ctx.Output.WriteError(NoInbox);
                return;
            }
            if (!string.IsNullOrWhiteSpace(pad))
            {
                if (TryVirtualPad(pad, ctx, out int number))
                {
                    WriteState(number, ctx);
                }
                return;
            }
            List<int> numbers = new List<int>();
            _virtual.PadNumbers(numbers);
            if (numbers.Count == 0)
            {
                ctx.Output.WriteLine("No virtual pad is plugged in. controller.virtual.plug plugs one in.");
                return;
            }
            for (int i = 0; i < numbers.Count; i++)
            {
                WriteState(numbers[i], ctx);
            }
        }

        // ── Private methods ──

        // "pad1" for pad number 0.
        private static string PadName(int pad)
        {
            return "pad" + (pad + 1).ToString(CultureInfo.InvariantCulture);
        }

        // A pad's buttons, sticks and triggers in one line.
        private static string StateText(in GamepadState state)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("buttons=").Append(ControllerPortSettings.ButtonsText(state.Buttons));
            sb.Append(" left=").Append(state.LeftX.ToString(CultureInfo.InvariantCulture)).Append(',').Append(state.LeftY.ToString(CultureInfo.InvariantCulture));
            sb.Append(" right=").Append(state.RightX.ToString(CultureInfo.InvariantCulture)).Append(',').Append(state.RightY.ToString(CultureInfo.InvariantCulture));
            sb.Append(" lt=").Append(state.LeftTrigger.ToString(CultureInfo.InvariantCulture));
            sb.Append(" rt=").Append(state.RightTrigger.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        // Writes one virtual pad's state line.
        private void WriteState(int number, ICommandContext ctx)
        {
            if (_virtual != null && _virtual.TryGetState(number, out GamepadState state))
            {
                ctx.Output.WriteLine(PadName(number) + "  " + StateText(state));
            }
        }

        // Reads "2" or "pad2" as a pad number counted from 0, and checks a virtual pad has it.
        private bool TryVirtualPad(string? text, ICommandContext ctx, out int number)
        {
            number = -1;
            if (_virtual == null)
            {
                ctx.Output.WriteError(NoInbox);
                return false;
            }
            string t = (text ?? string.Empty).Trim();
            if (t.StartsWith("pad", StringComparison.OrdinalIgnoreCase))
            {
                t = t.Substring(3);
            }
            if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int shown) || shown < 1)
            {
                ctx.Output.WriteError("Write the pad as a number or as padN, for example 1 or pad1 (controller.pads lists them).");
                return false;
            }
            number = shown - 1;
            if (!_virtual.TryGetState(number, out _))
            {
                ctx.Output.WriteError(_virtual.Inbox.IsVirtual(number) || !_virtual.Inbox.TryRead(number, out _)
                    ? PadName(number) + " is not plugged in. controller.virtual.plug plugs in a virtual pad."
                    : PadName(number) + " is a real pad; only a virtual pad can be pressed from a command.");
                return false;
            }
            return true;
        }

        // Reads button names joined with +.
        private static bool TryButtons(string text, ICommandContext ctx, out GamepadButtons buttons)
        {
            if (!ControllerPortSettings.TryParseButtons(text, out buttons) || buttons == GamepadButtons.None)
            {
                ctx.Output.WriteError("Unknown button in '" + text + "'. Buttons: " + ButtonNames.Replace("\n", " ") + ".");
                return false;
            }
            return true;
        }

        // Reads left or right.
        private static bool TrySide(string? text, string what, ICommandContext ctx, out GamepadSide side)
        {
            string t = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (t == "left" || t == "l")
            {
                side = GamepadSide.Left;
                return true;
            }
            if (t == "right" || t == "r")
            {
                side = GamepadSide.Right;
                return true;
            }
            side = GamepadSide.Left;
            ctx.Output.WriteError("Write the " + what + " as left or right.");
            return false;
        }

        // Reads an axis value: a number from -32768 to 32767, or min / centre / max.
        private static bool TryAxis(string? text, short min, ICommandContext ctx, out short value)
        {
            string t = (text ?? string.Empty).Trim().ToLowerInvariant();
            switch (t)
            {
                case "min":
                    value = min;
                    return true;
                case "centre":
                case "center":
                case "middle":
                    value = 0;
                    return true;
                case "max":
                    value = 32767;
                    return true;
            }
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= -32768 && n <= 32767)
            {
                value = (short)n;
                return true;
            }
            value = 0;
            ctx.Output.WriteError("'" + text + "' is not a position: write a number from -32768 to 32767, or min, centre or max.");
            return false;
        }
    }
}
