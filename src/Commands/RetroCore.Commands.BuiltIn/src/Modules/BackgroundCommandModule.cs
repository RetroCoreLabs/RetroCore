//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// Shared toggle for whether the attached machine's framebuffer
    /// renders half-visible behind the CLI overlay. Only consulted when
    /// the overlay is open — when closed, the framebuffer always renders
    /// fully regardless of this flag. Useful when the overlay output
    /// matters more than the machine screen, or when a flashing /
    /// scrolling framebuffer makes overlay text hard to read.
    /// </summary>
    /// <remarks>
    /// Hosts register one instance via
    /// <c>CliBootstrapOptions.ExtraServices</c> and read
    /// <see cref="Visible"/> from their render loop. The host's overlay
    /// renderer should also bind a keyboard shortcut (the SDL2 host uses
    /// <c>End</c>) to toggle <see cref="Visible"/> for fast access.
    /// </remarks>
    public sealed class BackgroundVisibilityState
    {
        /// <summary>When <see langword="true"/> (default) the framebuffer renders half-visible behind the overlay. When <see langword="false"/> the framebuffer is hidden and the overlay runs on a plain dark surface. Only takes effect when the overlay is open.</summary>
        public bool Visible { get; set; } = true;
    }

    /// <summary>
    /// <c>bg.*</c> commands — control the visibility of the attached
    /// machine's framebuffer (the "background" behind the CLI overlay).
    /// Always available — no machine-capability gate. When the runner
    /// supplies a <see cref="BackgroundVisibilityState"/> via
    /// <c>ExtraServices</c>, the commands flip its <see cref="BackgroundVisibilityState.Visible"/>
    /// flag; otherwise they print an error.
    /// </summary>
    [CommandModule(Name = "bg", Category = CommandCategories.ScreenAndSound, Description = "Machine display behind the overlay — half-visible (default) or hidden.")]
    public sealed class BackgroundCommandModule
    {
        private readonly BackgroundVisibilityState? _state;

        /// <summary>Parameterless ctor — used by the reflection discoverer when no <see cref="BackgroundVisibilityState"/> is registered. Commands print "host does not support" in this mode.</summary>
        public BackgroundCommandModule() { _state = null; }

        /// <summary>Ctor — injected with the shared visibility state when the host registers one.</summary>
        /// <param name="state">Shared state the render loop reads each frame.</param>
        public BackgroundCommandModule(BackgroundVisibilityState state)
        {
            _state = state;
        }

        /// <summary>Show the machine display behind the overlay (half-visible).</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bg.on", Description = "Show the machine display half-visible behind the overlay (default).")]
        public void On(ICommandContext ctx)
        {
            if (_state == null) { ctx.Output.WriteError("This host does not support background-display toggling."); return; }
            _state.Visible = true;
            ctx.Output.WriteLine("Machine display behind overlay: half-visible.");
        }

        /// <summary>Hide the machine display while the overlay is open.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bg.off", Description = "Hide the machine display while the overlay is open.")]
        public void Off(ICommandContext ctx)
        {
            if (_state == null) { ctx.Output.WriteError("This host does not support background-display toggling."); return; }
            _state.Visible = false;
            ctx.Output.WriteLine("Machine display behind overlay: hidden.");
        }

        /// <summary>Toggle between half-visible and hidden.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bg.toggle", Description = "Toggle the machine display behind the overlay between half-visible and hidden.")]
        public void Toggle(ICommandContext ctx)
        {
            if (_state == null) { ctx.Output.WriteError("This host does not support background-display toggling."); return; }
            _state.Visible = !_state.Visible;
            ctx.Output.WriteLine("Machine display behind overlay: "
                + (_state.Visible ? "half-visible" : "hidden") + ".");
        }

        /// <summary>Report whether the machine display is currently half-visible or hidden behind the overlay.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("bg.status", Description = "Report whether the machine display is half-visible or hidden behind the overlay.")]
        public void Status(ICommandContext ctx)
        {
            if (_state == null) { ctx.Output.WriteLine("Machine display behind overlay: (host does not support toggling)."); return; }
            ctx.Output.WriteLine("Machine display behind overlay: "
                + (_state.Visible ? "half-visible" : "hidden") + ".");
        }
    }
}
