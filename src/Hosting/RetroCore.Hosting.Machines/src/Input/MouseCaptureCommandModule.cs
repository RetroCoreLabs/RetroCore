//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Input
{
    /// <summary>
    /// <c>mouse.capture</c>: whether moving into the machine's picture captures the mouse
    /// (<see cref="PointerCapture"/>). Put in a machine's .ini, for example <c>mouse.capture off</c>
    /// for a machine whose software follows the free host pointer better without it.
    /// </summary>
    [CommandModule(Name = "mouse.capture", Description = "Mouse capture: the mouse is captured when the pointer moves into the machine's picture; Ctrl+Alt+End releases it.")]
    public sealed class MouseCaptureCommandModule
    {
        private readonly PointerCapture _capture;

        /// <summary>
        /// Initializes a new instance of the <see cref="MouseCaptureCommandModule"/> class.
        /// </summary>
        /// <param name="capture">The shared capture both hosts use.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="capture"/> is null.</exception>
        public MouseCaptureCommandModule(PointerCapture capture)
        {
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        }

        /// <summary>
        /// Shows or sets mouse capture for the attached machine.
        /// </summary>
        /// <param name="mode"><c>on</c>, <c>off</c>, or empty to show the setting.</param>
        /// <param name="ctx">Context.</param>
        [Command("mouse.capture", Description = "mouse.capture on|off: with on (the default) the mouse is captured as soon as the pointer moves into the machine's picture, for every machine that takes a mouse and does not place its pointer at the host position; Ctrl+Alt+End or leaving the window releases it. Off leaves the host pointer free. Without a value: show the setting. Goes back to on when another machine is attached; put the line in the machine's .ini to keep it.")]
        public void Capture(
            [Arg(Name = "mode", Description = "on or off; empty shows the setting.", Required = false)] string? mode,
            ICommandContext ctx)
        {
            string wanted = (mode ?? string.Empty).Trim().ToLowerInvariant();
            if (wanted.Length == 0)
            {
                ctx.Output.WriteLine("mouse.capture: " + (_capture.Enabled ? "on" : "off")
                    + (_capture.IsCaptured ? " (captured now; " + PointerCapture.ReleaseHint + ")" : string.Empty));
                return;
            }
            if (wanted != "on" && wanted != "off")
            {
                ctx.Output.WriteError("mouse.capture: '" + mode + "' is not on or off.");
                return;
            }
            _capture.Enabled = wanted == "on";
            ctx.Output.WriteLine("mouse.capture: " + wanted + ".");
        }
    }
}
