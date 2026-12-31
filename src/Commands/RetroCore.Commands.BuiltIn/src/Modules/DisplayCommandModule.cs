//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>display.*</c> commands — open, close, and query the host's graphics
    /// surface. Backed by <see cref="IDisplaySurface"/> injected at host
    /// startup; console hosts register <c>NullDisplaySurface</c> so
    /// <c>display.open</c> reports a clear error rather than silently
    /// succeeding.
    /// </summary>
    [CommandModule(Name = "display", Category = CommandCategories.ScreenAndSound, Description = "Open / close / query the host's graphics surface.")]
    public sealed class DisplayCommandModule
    {
        private readonly IDisplaySurface _surface;
        private readonly IMachineSession _session;

        /// <summary>
        /// OPTIONAL: the host's active-display selector. When the host supports switching which head of a
        /// multi-display machine its window paints (e.g. the SDL runner's <c>display.show</c>), it registers
        /// an <see cref="IActiveDisplayProvider"/> and <c>display.save</c> / <c>display.info</c> operate on
        /// the head actually being blitted. <see langword="null"/> on hosts without display switching, in
        /// which case those commands fall back to the primary display.
        /// </summary>
        private readonly IActiveDisplayProvider? _activeDisplay;

        /// <summary>Host's rendered-display provider — the surface actually on screen, machine-owned or not.</summary>
        private readonly RetroCore.Abstractions.Chips.IRenderedDisplayProvider? _rendered;

        /// <summary>Construct the module (host without display switching).</summary>
        /// <param name="surface">Host's display surface.</param>
        /// <param name="session">Host's machine session — supplies the attached machine to <see cref="IDisplaySurface.Open"/>.</param>
        public DisplayCommandModule(IDisplaySurface surface, IMachineSession session)
            : this(surface, session, null)
        {
        }

        /// <summary>
        /// Construct the module with the host's active-display selector. The reflection discoverer prefers
        /// this longer constructor whenever an <see cref="IActiveDisplayProvider"/> is registered, so
        /// <c>display.save</c> / <c>display.info</c> follow the head the window is currently painting.
        /// </summary>
        /// <param name="surface">Host's display surface.</param>
        /// <param name="session">Host's machine session.</param>
        /// <param name="activeDisplay">Host's active-display selector (which multi-display head is blitted).</param>
        public DisplayCommandModule(IDisplaySurface surface, IMachineSession session, IActiveDisplayProvider? activeDisplay)
            : this(surface, session, activeDisplay, null)
        {
        }

        /// <summary>
        /// Construct the module with the host's rendered-display provider as well, so the display
        /// commands can see a surface the MACHINE does not own.
        /// </summary>
        /// <param name="surface">Host's display surface.</param>
        /// <param name="session">Host's machine session.</param>
        /// <param name="activeDisplay">Host's active-display selector (which multi-display head is blitted).</param>
        /// <param name="rendered">Host's rendered-display provider (the surface actually on screen).</param>
        /// <remarks>
        /// A console-only machine (ACCP, CP/M, ND-100) is rendered through a host-supplied console
        /// surface. Without this, <c>display.save</c> refused with "no display (not
        /// IGraphicsMachine)" while the user was plainly looking at one.
        /// </remarks>
        public DisplayCommandModule(
            IDisplaySurface surface,
            IMachineSession session,
            IActiveDisplayProvider? activeDisplay,
            RetroCore.Abstractions.Chips.IRenderedDisplayProvider? rendered)
        {
            _surface = surface ?? throw new ArgumentNullException(nameof(surface));
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _activeDisplay = activeDisplay;
            _rendered = rendered;
        }

        /// <summary>
        /// Resolve the display chip the host is actually painting for the attached machine: the primary
        /// (<c>IGraphicsMachine.Display</c>) unless the host published an active head via
        /// <see cref="IActiveDisplayProvider"/> and the machine is an
        /// <see cref="RetroCore.Machines.Base.IMultiDisplayMachine"/>. The index is clamped
        /// so a stale value after a machine switch harmlessly falls back to the primary — the same rule the
        /// SDL render loop uses, so a saved BMP matches what is on screen.
        /// </summary>
        /// <param name="gm">The attached graphics machine.</param>
        /// <returns>The active display chip.</returns>
        private RetroCore.Abstractions.Chips.IDisplayChip? ResolveActiveDisplay(
            RetroCore.Machines.Base.IGraphicsMachine gm)
        {
            RetroCore.Abstractions.Chips.IDisplayChip? chip = gm.Display;
            if (_activeDisplay != null
                && gm is RetroCore.Machines.Base.IMultiDisplayMachine multi)
            {
                System.Collections.Generic.IReadOnlyList<RetroCore.Abstractions.Chips.IDisplayChip> heads = multi.Displays;
                int idx = _activeDisplay.ActiveDisplayIndex;
                if (idx > 0 && idx < heads.Count && heads[idx] != null)
                {
                    chip = heads[idx];
                }
            }
            return chip;
        }

        /// <summary>
        /// One-stop display report — the single command for everything about the
        /// current machine's display: machine, host surface, and the active
        /// display's resolution, colour depth, video mode, nominal refresh and LIVE
        /// measured FPS, frame counts, and supported modes.
        /// </summary>
        /// <param name="ctx">Context.</param>
        [Command("display.info", Description = "Everything about the current display in one view: machine, surface, resolution, colours, refresh, video mode, and live measured FPS.")]
        public void Info(ICommandContext ctx)
        {
            System.Globalization.CultureInfo ic = System.Globalization.CultureInfo.InvariantCulture;
            TableModel table = new TableModel("Field", "Value");

            object? current = _session.IsAttached ? _session.Current : null;
            table.AddRow("Machine", current != null ? current.GetType().Name
                : (_session.IsAttached ? "(attached)" : "(none attached)"));
            table.AddRow("Surface", _surface.IsAvailable
                ? (_surface.IsOpen ? "available, open" : "available, closed")
                : "unavailable");

            if (!(current is RetroCore.Machines.Base.IGraphicsMachine gm))
            {
                table.AddRow("Display", "(machine has no display — not IGraphicsMachine)");
                ctx.Output.WriteTable(table);
                return;
            }

            // Report the head the host is actually painting (active on a multi-display machine), not the primary.
            RetroCore.Abstractions.Chips.IDisplayChip? chip = ResolveActiveDisplay(gm);
            if (chip == null)
            {
                table.AddRow("Display", "(display chip is null)");
                ctx.Output.WriteTable(table);
                return;
            }

            RetroCore.Abstractions.Chips.DisplayCapabilities caps = chip.Capabilities;
            RetroCore.Abstractions.Chips.DisplayStatistics stats = chip.GetDisplayStatistics();

            table.AddRow("Display chip", chip.GetType().Name + " (" + caps.Type + ")");
            table.AddRow("Resolution", caps.Width > 0 && caps.Height > 0
                ? caps.Width.ToString(ic) + " × " + caps.Height.ToString(ic)
                : "(unknown)");
            table.AddRow("Scale factor", caps.ScaleFactor.ToString(ic) + "x");
            table.AddRow("Colour depth", caps.ColorDepth.ToString(ic) + " bpp");
            table.AddRow("Video mode", string.IsNullOrEmpty(caps.VideoMode) ? "(not set)" : caps.VideoMode);
            table.AddRow("Refresh (nominal)", caps.RefreshRate.ToString("0.##", ic) + " Hz");
            table.AddRow("FPS (measured)", stats.CurrentFPS.ToString("0.##", ic) + " fps");
            table.AddRow("Frames rendered", stats.FrameCount.ToString("N0", ic));
            table.AddRow("Dropped frames", stats.DroppedFrames.ToString("N0", ic));
            table.AddRow("Last frame time", stats.LastFrameTime.ToString("0.##", ic) + " ms");
            table.AddRow("Active", caps.IsActive ? "yes" : "no");
            ctx.Output.WriteTable(table);

            // Supported video modes (chips that have a fixed list, e.g. the ST
            // Shifter's Low/Med/High) — shown as a second table when present.
            if (caps.SupportedVideoModes != null && caps.SupportedVideoModes.Length > 0)
            {
                TableModel modes = new TableModel("#", "Supported video mode");
                for (int i = 0; i < caps.SupportedVideoModes.Length; i++)
                {
                    modes.AddRow((i + 1).ToString(ic), caps.SupportedVideoModes[i]);
                }
                ctx.Output.WriteTable(modes);
            }
        }

        /// <summary>
        /// Save the attached machine's current framebuffer (exactly what the host
        /// blits) to a 32-bpp BMP file. Diagnostic for "the screen looks wrong" —
        /// captures the real rendered pixels so they can be inspected by eye.
        /// </summary>
        /// <param name="path">Destination .bmp path.</param>
        /// <param name="ctx">Context.</param>
        [Command("display.save", Description = "Save the current framebuffer to a 32-bpp BMP file (what the host actually blits).", RequiresMachineThread = true)]
        public void Save(
            [Arg(Name = "path", Description = "Destination .bmp file path.")] string path,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("display.save: provide a destination path, e.g. display.save C:\\temp\\screen.bmp");
                return;
            }

            object? current = _session.IsAttached ? _session.Current : null;

            // Save the head the host is ACTUALLY blitting (e.g. the C128 VDC at index 1 after display.show 1),
            // not blindly the primary — otherwise a multi-display capture never matches what is on screen.
            RetroCore.Abstractions.Chips.IDisplayChip? chip = null;
            if (current is RetroCore.Machines.Base.IGraphicsMachine gm && gm.Display != null)
            {
                chip = ResolveActiveDisplay(gm);
            }
            else
            {
                // No framebuffer of its own — capture the host's stand-in surface (the console
                // renderer for a serial-only machine), which is what is on screen.
                chip = _rendered?.RenderedDisplay;
            }

            if (chip == null)
            {
                ctx.Output.WriteError("display.save: nothing is being rendered — the machine has no display and the host supplied no surface.");
                return;
            }
            uint[]? fb = chip.GetDisplayBuffer();
            RetroCore.Abstractions.Chips.DisplayCapabilities caps = chip.Capabilities;
            int w = caps.Width;
            int h = caps.Height;
            if (fb == null || w < 1 || h < 1 || fb.Length < w * h)
            {
                ctx.Output.WriteError($"display.save: no framebuffer (buffer={(fb?.Length ?? 0)}, {w}x{h}).");
                return;
            }

            try
            {
                WriteBmp(path, fb, w, h);
            }
            catch (Exception ex)
            {
                ctx.Output.WriteError("display.save failed: " + ex.Message);
                return;
            }
            ctx.Output.WriteLine($"Saved {w}x{h} framebuffer to {path}");
        }

        // Write an ARGB pixel buffer as a 32-bpp top-down BMP (BGRA byte order).
        private static void WriteBmp(string path, uint[] fb, int w, int h)
        {
            int dataSize = w * h * 4;
            int fileSize = 54 + dataSize;
            byte[] buf = new byte[fileSize];
            int p = 0;
            void U16(int v) { buf[p++] = (byte)v; buf[p++] = (byte)(v >> 8); }
            void U32(int v) { buf[p++] = (byte)v; buf[p++] = (byte)(v >> 8); buf[p++] = (byte)(v >> 16); buf[p++] = (byte)(v >> 24); }
            buf[p++] = (byte)'B'; buf[p++] = (byte)'M';
            U32(fileSize); U16(0); U16(0); U32(54);
            U32(40); U32(w); U32(-h); U16(1); U16(32);   // negative height = top-down
            U32(0); U32(dataSize); U32(2835); U32(2835); U32(0); U32(0);
            for (int i = 0; i < w * h; i++)
            {
                uint argb = fb[i];
                buf[p++] = (byte)argb;          // B
                buf[p++] = (byte)(argb >> 8);   // G
                buf[p++] = (byte)(argb >> 16);  // R
                buf[p++] = (byte)(argb >> 24);  // A
            }
            System.IO.File.WriteAllBytes(path, buf);
        }

        /// <summary>Open (or bring to front) the graphics surface for the attached machine.</summary>
        /// <param name="ctx">Context.</param>
        [Command("display.open", Description = "Open (or bring to front) the graphics surface for the attached machine.")]
        public void Open(ICommandContext ctx)
        {
            if (!_surface.IsAvailable)
            {
                ctx.Output.WriteError("No display surface available in this host. Launch a graphics-capable runner (graphicsmachinerun or avaloniamachinerun) to open a window.");
                return;
            }

            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }

            try { _surface.Open(_session.Current); }
            catch (Exception ex)
            {
                ctx.Output.WriteError("display.open failed: " + ex.Message);
                return;
            }
            ctx.Output.WriteLine("Display surface opened.");
        }

        /// <summary>Close (or hide) the graphics surface.</summary>
        /// <param name="ctx">Context.</param>
        [Command("display.close", Description = "Close (or hide) the graphics surface.")]
        public void Close(ICommandContext ctx)
        {
            if (!_surface.IsOpen)
            {
                ctx.Output.WriteLine("Display surface is already closed.");
                return;
            }

            try { _surface.Close(); }
            catch (Exception ex)
            {
                ctx.Output.WriteError("display.close failed: " + ex.Message);
                return;
            }
            ctx.Output.WriteLine("Display surface closed.");
        }

        /// <summary>Report the availability and open/closed state of the display surface.</summary>
        /// <param name="ctx">Context.</param>
        [Command("display.status", Description = "Report display surface state: availability, open/closed, machine native resolution + scale, current window size.")]
        public void Status(ICommandContext ctx)
        {
            TableModel table = new TableModel("Property", "Value");
            table.AddRow("available", _surface.IsAvailable ? "yes" : "no");
            table.AddRow("open", _surface.IsOpen ? "yes" : "no");
            table.AddRow("surface type", _surface.GetType().FullName ?? "(unknown)");
            table.AddRow("machine attached", _session.IsAttached ? "yes" : "no");

            // ── Framebuffer wiring diagnostic ───────────────────────────
            // The Sdl3 host's render loop only blits pixels when the
            // attached machine implements IGraphicsMachine and exposes a
            // non-null Display chip with IsActive = true and a video-
            // enable bit that's still asserted. If any of these are 'no',
            // the SDL3 window stays black even though the machine may be
            // executing fine.
            if (_session.IsAttached && _session.Current is object current)
            {
                bool isGraphics = current is RetroCore.Machines.Base.IGraphicsMachine;
                table.AddRow("IGraphicsMachine", isGraphics ? "yes" : "no");
                if (isGraphics)
                {
                    RetroCore.Abstractions.Chips.IDisplayChip? display = null;
                    try
                    {
                        display = ((RetroCore.Machines.Base.IGraphicsMachine)current).Display;
                    }
                    catch (System.Exception ex)
                    {
                        table.AddRow("Display getter", "threw: " + ex.GetType().Name + " — " + ex.Message);
                    }
                    if (display != null)
                    {
                        table.AddRow("Display chip", display.GetType().Name);
                        table.AddRow("Display.IsActive", display.Capabilities.IsActive ? "yes" : "no");
                        long frames = display.GetDisplayStatistics().FrameCount;
                        table.AddRow("Display.FrameCount", frames.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        // Probe the buffer — scan the FULL ARGB buffer (cheap,
                        // ~1M pixels for a 1152x900 framebuffer). Returning
                        // "0" means the whole window IS black; a non-zero
                        // count + a sample pixel address pinpoints where
                        // pixels actually live so we can verify the host's
                        // texture upload covers that region.
                        uint[]? buf = display.GetDisplayBuffer();
                        long probeNonBlack = 0;
                        int firstNonBlackIdx = -1;
                        uint firstNonBlackArgb = 0;
                        if (buf != null)
                        {
                            for (int i = 0; i < buf.Length; i++)
                            {
                                if ((buf[i] & 0x00FFFFFFu) != 0)
                                {
                                    if (firstNonBlackIdx < 0) { firstNonBlackIdx = i; firstNonBlackArgb = buf[i]; }
                                    probeNonBlack++;
                                }
                            }
                        }
                        table.AddRow("Display buffer pixels (total)",
                            (buf?.Length ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture));
                        table.AddRow("Display buffer non-black",
                            probeNonBlack.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        if (firstNonBlackIdx >= 0)
                        {
                            table.AddRow("First non-black pixel",
                                "idx=" + firstNonBlackIdx.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                                " ARGB=0x" + firstNonBlackArgb.ToString("X8", System.Globalization.CultureInfo.InvariantCulture));
                        }
                    }
                }
            }

            MachineCatalogueEntry? entry = _session.CurrentEntry;
            if (entry != null)
            {
                // Machine native framebuffer — what GetDisplayBuffer
                // produces, in raw pixels before the pixel-aspect
                // factors are applied.
                string nativeRes = entry.ScreenWidth > 0 && entry.ScreenHeight > 0
                    ? entry.ScreenWidth.ToString(System.Globalization.CultureInfo.InvariantCulture)
                      + "x" + entry.ScreenHeight.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "(no display)";
                table.AddRow("native resolution", nativeRes);

                // Pixel-aspect factors from the [Machine] attribute.
                // Tiki = 1x2 (lines doubled vertically); Dragon / Apple
                // = 2x2 (square pixels doubled on both axes).
                table.AddRow("pixel aspect", entry.XFactor + "x" + entry.YFactor);

                // Natural display size = native * aspect. This is the
                // window size the OnAttached hook sizes the window to.
                if (entry.ScreenWidth > 0 && entry.ScreenHeight > 0)
                {
                    int naturalW = entry.ScreenWidth * entry.XFactor;
                    int naturalH = entry.ScreenHeight * entry.YFactor;
                    table.AddRow("natural size",
                        naturalW.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        + "x" + naturalH.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            // Current actual window size — updated as the user drags
            // the window corner. Zero when the surface doesn't back a
            // resizable window (console runner).
            int ww = _surface.WindowWidth;
            int wh = _surface.WindowHeight;
            if (ww > 0 && wh > 0)
            {
                table.AddRow("window size",
                    ww.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "x" + wh.ToString(System.Globalization.CultureInfo.InvariantCulture));

                // Render scale = the actual integer multiplier the
                // blitter uses (nearest-neighbour, letter/pillarbox).
                // Also show the raw window-to-natural ratio so the user
                // can see when the window has headroom for the next
                // integer step without bumping to it yet.
                if (entry != null && entry.ScreenWidth > 0 && entry.ScreenHeight > 0)
                {
                    int naturalW = entry.ScreenWidth * entry.XFactor;
                    int naturalH = entry.ScreenHeight * entry.YFactor;
                    int integerScale = System.Math.Min(ww / naturalW, wh / naturalH);
                    if (integerScale < 1) integerScale = 1;
                    table.AddRow("render scale (integer)",
                        integerScale.ToString(System.Globalization.CultureInfo.InvariantCulture) + "x");

                    double scaleX = (double)ww / naturalW;
                    double scaleY = (double)wh / naturalH;
                    table.AddRow("window fit (ratio)",
                        scaleX.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                        + "x" + scaleY.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                }
            }

            ctx.Output.WriteTable(table);
        }
    }
}
