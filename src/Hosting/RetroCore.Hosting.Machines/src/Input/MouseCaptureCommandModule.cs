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
    /// <c>mouse.capture</c>: when the machine takes the mouse (<see cref="PointerCapture"/>). The
    /// words click, move and never are the program-wide choice; on and off are for the attached
    /// machine, for example <c>mouse.capture off</c> in the .ini of a machine whose software follows
    /// the free host pointer better.
    /// </summary>
    [CommandModule(Name = "mouse.capture", Category = CommandCategories.Input, Description = "When the machine takes the mouse: on a click in its picture, when the pointer moves into it, or never; Ctrl+Alt+G gives it back.")]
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
        /// Shows or sets when the machine takes the mouse.
        /// </summary>
        /// <param name="mode"><c>click</c>, <c>move</c>, <c>never</c>, <c>on</c>, <c>off</c>, or empty to show what is in force.</param>
        /// <param name="ctx">Context.</param>
        [Command("mouse.capture", Description = "When the machine takes the mouse. For the whole program, for this run (Settings, Machines keeps it): 'click' = on a click in the machine's picture (the default; the machine does not see that click), 'move' = as soon as the pointer moves into the picture, 'never' = the mouse stays free. For the running machine: 'on' (the default) or 'off'; it goes back to on when another machine is attached, so put the line in the machine's .ini to keep it. The mouse is taken only when both allow it: 'off' wins over click and move, 'never' wins over on. A machine without a mouse, or one that places its pointer at the host position, never takes it. Ctrl+Alt+G or another window in front gives the mouse back. Without a value: show what is in force.")]
        public void Capture(
            [Arg(Name = "mode", Description = "click, move or never (whole program); on or off (running machine); empty shows what is in force.", Required = false)] string? mode,
            ICommandContext ctx)
        {
            string wanted = (mode ?? string.Empty).Trim().ToLowerInvariant();
            if (MouseTakes.TryParse(wanted, out MouseTake take))
            {
                _capture.Take = take;
            }
            else if (wanted == "on" || wanted == "off")
            {
                _capture.Enabled = wanted == "on";
            }
            else if (wanted.Length != 0)
            {
                ctx.Output.WriteError("mouse.capture: '" + mode + "' is not click, move, never, on or off.");
                return;
            }
            ctx.Output.WriteLine("mouse.capture: " + MouseTakes.Word(_capture.Take)
                + ", " + (_capture.Enabled ? "on" : "off") + " for this machine"
                + (_capture.IsCaptured ? " (taken now; " + PointerCapture.ReleaseHint + ")" : string.Empty));
        }
    }
}
