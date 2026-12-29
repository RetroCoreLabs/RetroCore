//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>mouse.*</c> commands — drive the attached machine's pointer from the CLI so mouse motion and clicks
    /// can be SCRIPTED (regression-tested) without the SDL GUI. Works against any machine that implements
    /// <see cref="IPointerInputMachine"/> (the Mac IIci/MacClassic ADB mouse, the Atari ST IKBD mouse, …); the
    /// same relative-delta + button-state surface the SDL host forwards on <c>SDL_MOUSEMOTION</c> /
    /// <c>SDL_MOUSEBUTTON</c>.
    /// </summary>
    /// <remarks>
    /// The module holds the current button state so a script can press a button, move (drag), then release —
    /// e.g. <c>mouse.down 1 ; mouse.move 10 0 ; mouse.up 1</c>. <see cref="IPointerInputMachine.MovePointer"/>
    /// takes RELATIVE deltas and the current button levels; the machine accumulates them exactly as it does for
    /// live host motion. <see cref="IPointerInputMachine.MovePointer"/> is called directly (the SDL host does
    /// the same from its event loop); the delta accumulation is additive, so cross-thread use is benign.
    /// </remarks>
    [CommandModule(Name = "mouse", Category = CommandCategories.Input, Description = "Mouse injection — move the pointer and press/release buttons on the attached machine (scriptable; IPointerInputMachine).")]
    public sealed class MouseCommandModule
    {
        private readonly IMachineSession? _session;

        // Current held-button levels, carried between commands so a script can press → drag → release.
        private bool _button1;
        private bool _button2;
        private bool _button3;

        /// <summary>Parameterless ctor — used by the reflection discoverer when no host services are registered. Every command then prints "no machine attached".</summary>
        public MouseCommandModule()
        {
            _session = null;
        }

        /// <summary>Ctor — injected with the shared machine session when the host registers one.</summary>
        /// <param name="session">Shared machine session whose <c>Current</c> is the attached machine.</param>
        public MouseCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>Move the pointer by a relative delta, keeping the current button state.</summary>
        /// <param name="dx">Horizontal delta (right positive).</param>
        /// <param name="dy">Vertical delta (down positive).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("mouse.move", Description = "Move the pointer by a relative delta (dx dy), keeping the current button state. Negative values move left/up.")]
        public void Move(
            [Arg(Name = "dx", Description = "Horizontal delta (right positive, left negative).")] int dx,
            [Arg(Name = "dy", Description = "Vertical delta (down positive, up negative).")] int dy,
            ICommandContext ctx)
        {
            if (!TryGetPointer(ctx, out IPointerInputMachine pm))
            {
                return;
            }
            pm.MoveThreeButtonPointer(dx, dy, _button1, _button2, _button3);
            ctx.Output.WriteLine($"mouse.move: dx={dx} dy={dy} (button1={_button1} button2={_button2} button3={_button3}).");
        }

        /// <summary>Press (hold down) a mouse button without moving.</summary>
        /// <param name="button">Button number — 1 = left (default), 2 = right, 3 = middle.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("mouse.down", Description = "Press (hold) a mouse button: 1 = left (default), 2 = right, 3 = middle. Pair with mouse.up to release.")]
        public void Down(
            [Arg(Name = "button", Description = "1 = left (default), 2 = right, 3 = middle.", Required = false)] string? button,
            ICommandContext ctx)
        {
            if (!TryParseButton(button, "mouse.down", ctx, out int b)) { return; }
            SetButtonAndSend(b, true, "mouse.down", ctx);
        }

        /// <summary>Release a mouse button without moving.</summary>
        /// <param name="button">Button number — 1 = left (default), 2 = right, 3 = middle.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("mouse.up", Description = "Release a mouse button: 1 = left (default), 2 = right, 3 = middle.")]
        public void Up(
            [Arg(Name = "button", Description = "1 = left (default), 2 = right, 3 = middle.", Required = false)] string? button,
            ICommandContext ctx)
        {
            if (!TryParseButton(button, "mouse.up", ctx, out int b)) { return; }
            SetButtonAndSend(b, false, "mouse.up", ctx);
        }

        /// <summary>Click a mouse button at the current position (press then release).</summary>
        /// <param name="button">Button number — 1 = left (default), 2 = right, 3 = middle.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("mouse.click", Description = "Click a mouse button at the current position (press then release): 1 = left (default), 2 = right, 3 = middle.")]
        public void Click(
            [Arg(Name = "button", Description = "1 = left (default), 2 = right, 3 = middle.", Required = false)] string? button,
            ICommandContext ctx)
        {
            if (!TryParseButton(button, "mouse.click", ctx, out int b)) { return; }
            if (!TryGetPointer(ctx, out IPointerInputMachine pm))
            {
                return;
            }
            // Press then release at the current position (no motion). Each transition is one MovePointer.
            ApplyButton(b, true);
            pm.MoveThreeButtonPointer(0, 0, _button1, _button2, _button3);
            ApplyButton(b, false);
            pm.MoveThreeButtonPointer(0, 0, _button1, _button2, _button3);
            ctx.Output.WriteLine($"mouse.click: button {b} clicked (press+release).");
        }

        /// <summary>
        /// Place the pointer at an absolute guest-screen position.
        /// </summary>
        /// <param name="x">
        /// Horizontal position in guest pixels, 0 at the left edge.
        /// </param>
        /// <param name="y">
        /// Vertical position in guest pixels, 0 at the top edge.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        /// <remarks>
        /// Needs absolute mode switched on first with <c>mouse.absolute on</c>, and needs the
        /// guest far enough through its boot to own its pointer. Both refusals are reported
        /// rather than thrown, because both are ordinary states rather than errors.
        /// </remarks>
        [Command("mouse.moveto", Description = "Place the pointer at an absolute guest-screen position (x y). Requires 'mouse.absolute on'.")]
        public void MoveTo(
            [Arg(Name = "x", Description = "Horizontal position in guest pixels, 0 at the left edge.")] int x,
            [Arg(Name = "y", Description = "Vertical position in guest pixels, 0 at the top edge.")] int y,
            ICommandContext ctx)
        {
            if (!TryGetAbsolutePointer(ctx, out IAbsolutePointerMachine apm))
            {
                return;
            }

            if (!apm.AbsolutePointerEnabled)
            {
                ctx.Output.WriteLine("mouse.moveto: absolute mode is off — turn it on with 'mouse.absolute on'.");
                return;
            }

            if (apm.MovePointerAbsolute(x, y, _button1, _button2))
            {
                ctx.Output.WriteLine($"mouse.moveto: x={x} y={y} (button1={_button1} button2={_button2} button3={_button3}).");
            }
            else
            {
                ctx.Output.WriteLine($"mouse.moveto: x={x} y={y} not delivered — the guest does not own its pointer yet (still booting?), or the position repeats the last one.");
            }
        }

        /// <summary>
        /// Turn absolute pointer delivery on or off, or report it.
        /// </summary>
        /// <param name="state">
        /// "on", "off", or omitted to report the current setting.
        /// </param>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        /// <remarks>
        /// Absolute mode writes the guest's own pointer position instead of feeding its mouse
        /// hardware, so the guest pointer lands on exactly the pixel asked for with no guest
        /// acceleration curve and no drift. Buttons keep going through the real hardware either
        /// way. Leave it OFF for a grabbed or full-screen host, and for programs that read the
        /// mouse hardware directly — those need the relative path.
        /// </remarks>
        [Command("mouse.absolute", Description = "Turn absolute pointer delivery on/off, or report it. On: the guest pointer lands exactly where mouse.moveto puts it, with no guest acceleration or drift. Off (default): motion feeds the guest's real mouse hardware.")]
        public void Absolute(
            [Arg(Name = "state", Description = "'on' or 'off'. Omit to report the current setting.", Required = false)] string? state,
            ICommandContext ctx)
        {
            if (!TryGetAbsolutePointer(ctx, out IAbsolutePointerMachine apm))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(state))
            {
                ctx.Output.WriteLine($"mouse.absolute: {(apm.AbsolutePointerEnabled ? "on" : "off")} "
                    + $"(guest screen {apm.PointerScreenWidth}x{apm.PointerScreenHeight}).");
                return;
            }

            string wanted = state.Trim().ToLowerInvariant();
            if (wanted != "on" && wanted != "off")
            {
                ctx.Output.WriteLine($"mouse.absolute: '{state}' is not 'on' or 'off'.");
                return;
            }

            apm.AbsolutePointerEnabled = wanted == "on";
            ctx.Output.WriteLine($"mouse.absolute: {wanted} "
                + $"(guest screen {apm.PointerScreenWidth}x{apm.PointerScreenHeight}).");
        }

        /// <summary>Show the current held-button state.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("mouse.status", Description = "Show the current held mouse-button state and whether the attached machine accepts pointer input.")]
        public void Status(ICommandContext ctx)
        {
            if (_session == null || !_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteLine("mouse: no machine attached.");
                return;
            }
            if (_session.Current is not IPointerInputMachine)
            {
                ctx.Output.WriteLine($"mouse: attached machine '{_session.CurrentEntry?.Id ?? "?"}' does not accept pointer input (no IPointerInputMachine).");
                return;
            }
            string absolute = _session.Current is IAbsolutePointerMachine apm
                ? (apm.AbsolutePointerSupported
                    ? $"absolute={(apm.AbsolutePointerEnabled ? "on" : "off")} screen={apm.PointerScreenWidth}x{apm.PointerScreenHeight}"
                    : "absolute=unsupported")
                : "absolute=unsupported";
            ctx.Output.WriteLine($"mouse: button1={(_button1 ? "down" : "up")} button2={(_button2 ? "down" : "up")} button3={(_button3 ? "down" : "up")} (pointer input supported, {absolute}).");
        }

        /// <summary>
        /// Resolve the attached machine as an absolute-pointer machine, reporting why not.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context, used to report the reason.
        /// </param>
        /// <param name="machine">
        /// The resolved machine on success.
        /// </param>
        /// <returns>
        /// <see langword="true"/> when the attached machine can place its pointer absolutely.
        /// </returns>
        private bool TryGetAbsolutePointer(ICommandContext ctx, out IAbsolutePointerMachine machine)
        {
            machine = null!;
            if (_session == null || !_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteLine("mouse: no machine attached.");
                return false;
            }
            if (_session.Current is not IAbsolutePointerMachine apm || !apm.AbsolutePointerSupported)
            {
                ctx.Output.WriteLine($"mouse: attached machine '{_session.CurrentEntry?.Id ?? "?"}' cannot place its pointer absolutely (no IAbsolutePointerMachine).");
                return false;
            }
            machine = apm;
            return true;
        }

        /// <summary>Apply a button level to the held-button state (no I/O).</summary>
        /// <param name="button">1 = left, 2 = right, 3 = middle.</param>
        /// <param name="pressed">New held level.</param>
        private void ApplyButton(int button, bool pressed)
        {
            if (button == 1) { _button1 = pressed; }
            else if (button == 2) { _button2 = pressed; }
            else if (button == 3) { _button3 = pressed; }
        }

        /// <summary>Validate the button, apply the level, and push the new state (no motion) to the machine.</summary>
        /// <param name="button">1 = left, 2 = right, 3 = middle.</param>
        /// <param name="pressed">New held level.</param>
        /// <param name="cmd">Command name for the echo line.</param>
        /// <param name="ctx">Dispatch context.</param>
        private void SetButtonAndSend(int button, bool pressed, string cmd, ICommandContext ctx)
        {
            if (!TryGetPointer(ctx, out IPointerInputMachine pm))
            {
                return;
            }
            ApplyButton(button, pressed);
            pm.MoveThreeButtonPointer(0, 0, _button1, _button2, _button3);
            ctx.Output.WriteLine($"{cmd}: button {button} {(pressed ? "down" : "up")} (button1={_button1} button2={_button2} button3={_button3}).");
        }

        /// <summary>
        /// Parse the optional button argument: a missing/empty value defaults to the left button (1). The CLI
        /// binder passes a missing <c>Required=false</c> argument as <see langword="null"/> for a reference
        /// type, which is why the button is taken as a string rather than an int.
        /// </summary>
        /// <param name="arg">Raw button argument (<see langword="null"/>/empty = default).</param>
        /// <param name="cmd">Command name for the error line.</param>
        /// <param name="ctx">Dispatch context for error output.</param>
        /// <param name="button">The parsed button (1, 2 or 3) on success.</param>
        /// <returns><see langword="true"/> when the argument is a valid button (or omitted).</returns>
        private static bool TryParseButton(string? arg, string cmd, ICommandContext ctx, out int button)
        {
            if (string.IsNullOrWhiteSpace(arg))
            {
                button = 1; // omitted → left button
                return true;
            }
            if (arg == "1") { button = 1; return true; }
            if (arg == "2") { button = 2; return true; }
            if (arg == "3") { button = 3; return true; }
            button = 0;
            ctx.Output.WriteError($"{cmd}: button must be 1 (left), 2 (right) or 3 (middle).");
            return false;
        }

        /// <summary>Resolve the attached machine as an <see cref="IPointerInputMachine"/>, or print why it cannot.</summary>
        /// <param name="ctx">Dispatch context for error output.</param>
        /// <param name="pm">The resolved pointer machine on success.</param>
        /// <returns><see langword="true"/> when a pointer-capable machine is attached.</returns>
        private bool TryGetPointer(ICommandContext ctx, out IPointerInputMachine pm)
        {
            pm = null!;
            if (_session == null)
            {
                ctx.Output.WriteError("Host did not register the machine session — mouse.* unavailable.");
                return false;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return false;
            }
            if (_session.Current is not IPointerInputMachine pointer)
            {
                ctx.Output.WriteError($"Attached machine '{_session.CurrentEntry?.Id ?? "?"}' does not accept pointer input (no IPointerInputMachine).");
                return false;
            }
            pm = pointer;
            return true;
        }
    }
}
