//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Host-scoped toggle for whether layout-correct text input
    /// (<c>SDL_TEXTINPUT</c> on the SDL host, <c>TextInput</c> on
    /// Avalonia, etc.) reaches the attached machine when the overlay
    /// is closed. The overlay itself always consumes text input while
    /// open — this toggle only affects pass-through to the machine.
    /// </summary>
    /// <remarks>
    /// <para>Two values:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///       <c>text</c> / <c>ascii</c> (default) — text events are
    ///       forwarded to the machine's <c>IInputMachine.TextInput</c>
    ///       path. Nordic å/æ/ø, AltGr-composed symbols reach the
    ///       keyboard exactly as typed. The host suppresses KEYDOWN for
    ///       char-producing keys to prevent double-typing.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       <c>matrix</c> — text events do NOT reach the machine. Only
    ///       physical KEYDOWN / KEYUP translates to the machine's
    ///       key-position input path. Right choice for games that bind
    ///       to physical key positions.
    ///     </description>
    ///   </item>
    /// </list>
    /// <para>This is the ONLY keyboard-mode knob. Machines do not track
    /// their own keyboard-mode field; their <c>TextInput</c> always
    /// delivers, their <c>KeyDown</c> always emits. The host toggle
    /// decides which path the live SDL events take.</para>
    /// </remarks>
    public sealed class InputModeState
    {
        /// <summary>Whether text-input events propagate to the attached machine when the overlay is closed. Defaults to <see langword="true"/> (text mode).</summary>
        public bool TextInputEnabled { get; set; } = true;

        /// <summary><c>"text"</c> / <c>"matrix"</c> — mirrors <see cref="TextInputEnabled"/>.</summary>
        public string ModeLabel => TextInputEnabled ? "text" : "matrix";
    }

    /// <summary>
    /// <c>input.*</c> commands — flip the host-scoped <see cref="InputModeState"/>.
    /// </summary>
    [CommandModule(Name = "input", Category = CommandCategories.Input, Description = "Host input routing — toggle between text (layout-correct chars to machine) and matrix (physical keys only) modes.")]
    public sealed class InputCommandModule
    {
        private readonly InputModeState? _state;

        /// <summary>Parameterless ctor — used when no <see cref="InputModeState"/> is registered.</summary>
        public InputCommandModule() { _state = null; }

        /// <summary>Ctor — injected with the host-scoped mode state when the host registers one.</summary>
        /// <param name="state">Shared state the event loop reads each frame.</param>
        public InputCommandModule(InputModeState state)
        {
            _state = state;
        }

        /// <summary>Set the input mode.</summary>
        /// <param name="mode">Target mode — <c>text</c> / <c>ascii</c> or <c>matrix</c>, case-insensitive.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("input.mode", Description = "Switch input routing: 'text' / 'ascii' (layout-correct chars to machine) or 'matrix' (physical keys only).")]
        public void SetMode(
            [Arg(Name = "mode", Description = "text | ascii | matrix")] string mode,
            ICommandContext ctx)
        {
            if (_state == null)
            {
                ctx.Output.WriteError("This host does not expose an input-mode toggle.");
                return;
            }
            if (string.IsNullOrWhiteSpace(mode))
            {
                ctx.Output.WriteError("input.mode requires an argument: 'text' / 'ascii' or 'matrix'.");
                return;
            }

            if (mode.Equals("text", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("ascii", StringComparison.OrdinalIgnoreCase))
            {
                _state.TextInputEnabled = true;
                ctx.Output.WriteLine("Input mode: text — layout-correct characters (Nordic / AltGr) reach the machine keyboard via TextInput; KEYDOWN is suppressed for char-producing keys.");
            }
            else if (mode.Equals("matrix", StringComparison.OrdinalIgnoreCase))
            {
                _state.TextInputEnabled = false;
                ctx.Output.WriteLine("Input mode: matrix — only physical KEYDOWN / KEYUP reach the machine. Text input suppressed.");
            }
            else
            {
                ctx.Output.WriteError("Unknown mode '" + mode + "'. Use 'text' / 'ascii' or 'matrix'.");
            }
        }

        /// <summary>Show the current input mode.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("input.status", Description = "Show the current input routing mode.")]
        public void Status(ICommandContext ctx)
        {
            if (_state == null)
            {
                ctx.Output.WriteLine("Input mode: (host does not expose a toggle).");
                return;
            }
            ctx.Output.WriteLine("Input mode: " + _state.ModeLabel
                + " (text input " + (_state.TextInputEnabled ? "enabled" : "disabled") + " for the attached machine).");
        }
    }
}
