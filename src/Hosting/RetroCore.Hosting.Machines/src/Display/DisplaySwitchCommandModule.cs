//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Display
{
    /// <summary>
    /// <c>display.*</c> commands — choose WHICH screen of a multi-display machine the single SDL window
    /// paints. A machine like the Commodore 128 drives the VIC-IIe (40-column, index 0) and the VDC
    /// (80-column, index 1) at the same time; CP/M renders on the VDC, so you must switch to index 1 to
    /// see it. Single-display machines only ever have index 0.
    /// </summary>
    /// <remarks>
    /// The chosen index lives in the host's <see cref="DisplaySelectionState"/>, which the render loop
    /// reads each frame; this module only sets it (and lists what is available). The render loop clamps
    /// an out-of-range index back to the primary, so switching machines can never hang the window.
    /// </remarks>
    [CommandModule(Name = "display-switch", Category = CommandCategories.ScreenAndSound, Description = "Choose which screen of a multi-display machine (e.g. C128 VIC 40-col vs VDC 80-col) the window shows.")]
    public sealed class DisplaySwitchCommandModule
    {
        /// <summary>Host state holding the index of the display the window paints.</summary>
        private readonly DisplaySelectionState _selection;

        /// <summary>The host's machine session, used to enumerate the attached machine's displays.</summary>
        private readonly IMachineSession _session;

        /// <summary>Ctor injected by the Cli reflection discoverer from the host's <c>ExtraServices</c>.</summary>
        /// <param name="selection">Host display-selection state (shared with the render loop).</param>
        /// <param name="session">The host's machine session.</param>
        public DisplaySwitchCommandModule(DisplaySelectionState selection, IMachineSession session)
        {
            _selection = selection;
            _session = session;
        }

        /// <summary>List the attached machine's displays and mark the one currently shown.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("display.list", Description = "List the attached machine's displays (index + resolution) and mark the one currently shown.")]
        public void List(ICommandContext ctx)
        {
            IReadOnlyList<IDisplayChip>? displays = GetDisplays();
            if (displays == null || displays.Count == 0)
            {
                ctx.Output.WriteLine("No machine display attached.");
                return;
            }
            int active = ClampIndex(_selection.ActiveIndex, displays.Count);
            for (int i = 0; i < displays.Count; i++)
            {
                ctx.Output.WriteLine(FormatRow(i, displays[i], i == active, displays.Count));
            }
            if (displays.Count == 1)
            {
                ctx.Output.WriteLine("(This machine has a single display; there is nothing to switch to.)");
            }
        }

        /// <summary>Show the display at the given index.</summary>
        /// <param name="index">Zero-based display index (0 = primary, 1 = second head, ...).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("display.show", Description = "Show the display at INDEX (0 = primary; on the C128, 1 = VDC 80-column where CP/M draws).")]
        public void Show(
            [Arg(Name = "index", Description = "Zero-based display index. Run display.list to see them.", Required = true)] int index,
            ICommandContext ctx)
        {
            IReadOnlyList<IDisplayChip>? displays = GetDisplays();
            if (displays == null || displays.Count == 0)
            {
                ctx.Output.WriteError("No machine display attached.");
                return;
            }
            if (index < 0 || index >= displays.Count)
            {
                ctx.Output.WriteError("Display index " + index + " out of range — this machine has "
                    + displays.Count + " display(s) (0.." + (displays.Count - 1) + "). Run display.list.");
                return;
            }
            _selection.ActiveIndex = index;
            ctx.Output.WriteLine("Now showing " + FormatRow(index, displays[index], true, displays.Count).TrimStart());
        }

        /// <summary>Cycle to the next display (wraps back to the primary).</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("display.next", Description = "Switch to the next display, wrapping back to the primary after the last.")]
        public void Next(ICommandContext ctx)
        {
            IReadOnlyList<IDisplayChip>? displays = GetDisplays();
            if (displays == null || displays.Count <= 1)
            {
                ctx.Output.WriteLine("This machine has a single display; nothing to switch to.");
                return;
            }
            int next = ClampIndex(_selection.ActiveIndex, displays.Count) + 1;
            if (next >= displays.Count)
            {
                next = 0;
            }
            _selection.ActiveIndex = next;
            ctx.Output.WriteLine("Now showing " + FormatRow(next, displays[next], true, displays.Count).TrimStart());
        }

        /// <summary>
        /// The attached machine's displays: the full list for a multi-display machine, a single-element
        /// list for a plain graphics machine, or <c>null</c> when nothing graphical is attached.
        /// </summary>
        /// <returns>The display list, or <c>null</c>.</returns>
        private IReadOnlyList<IDisplayChip>? GetDisplays()
        {
            if (!_session.IsAttached)
            {
                return null;
            }
            object? machine = _session.Current;
            if (machine is IMultiDisplayMachine multi)
            {
                return multi.Displays;
            }
            if (machine is IGraphicsMachine gm)
            {
                return new IDisplayChip[] { gm.Display };
            }
            return null;
        }

        /// <summary>Clamp an index into <c>[0, count)</c> so a stale value falls back to the primary.</summary>
        /// <param name="index">The candidate index.</param>
        /// <param name="count">The number of displays.</param>
        /// <returns>A valid index.</returns>
        private static int ClampIndex(int index, int count)
        {
            if (index < 0 || index >= count)
            {
                return 0;
            }
            return index;
        }

        /// <summary>Format one display row: index, resolution, primary/active markers.</summary>
        /// <param name="index">The display index.</param>
        /// <param name="display">The display chip.</param>
        /// <param name="active">Whether this display is the one currently shown.</param>
        /// <param name="count">Total display count (to label the primary).</param>
        /// <returns>The formatted row.</returns>
        private static string FormatRow(int index, IDisplayChip display, bool active, int count)
        {
            int w = display.Capabilities.Width;
            int h = display.Capabilities.Height;
            string role = index == 0 ? (count > 1 ? "primary" : "display") : "secondary";
            return (active ? " * " : "   ") + "#" + index + "  " + w + "x" + h + "  (" + role + ")";
        }
    }
}
