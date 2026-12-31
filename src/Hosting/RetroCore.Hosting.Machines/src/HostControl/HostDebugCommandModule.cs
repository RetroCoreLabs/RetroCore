//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;

namespace RetroCore.Hosting.Machines.HostControl
{
    /// <summary>
    /// <c>host.*</c> — drive the HOST window itself: inject keystrokes ahead of any per-machine
    /// mapping, open / close the command overlay, and capture the window to an image.
    /// </summary>
    /// <remarks>
    /// <para>These commands used to live inside the SDL3 demo app and called SDL directly, so no
    /// other UI could have them. They now depend only on <see cref="IHostKeyInjector"/>,
    /// <see cref="IHostOverlay"/> and <see cref="IHostScreenshot"/>, which each UI implements over
    /// its own windowing stack.</para>
    /// <para>A host that registers none of the three still gets the module, and every command says
    /// plainly that this host does not provide that facility — better than the command silently
    /// not existing.</para>
    /// </remarks>
    [CommandModule(Name = "host", Category = CommandCategories.Program, Description = "Drive the host window: inject keys, toggle the command overlay, capture a screenshot.")]
    public sealed class HostDebugCommandModule
    {
        private readonly IHostKeyInjector? _keys;
        private readonly IHostOverlay? _overlay;
        private readonly IHostScreenshot? _screenshot;

        /// <summary>Degraded ctor — used when the host registers no host-control services.</summary>
        public HostDebugCommandModule()
        {
            _keys = null;
            _overlay = null;
            _screenshot = null;
        }

        /// <summary>Construct with whichever host-control services this UI provides.</summary>
        /// <param name="keys">Host-level key injector.</param>
        /// <param name="overlay">Host command overlay / console panel.</param>
        /// <param name="screenshot">Host window capture.</param>
        public HostDebugCommandModule(IHostKeyInjector keys, IHostOverlay overlay, IHostScreenshot screenshot)
        {
            _keys = keys;
            _overlay = overlay;
            _screenshot = screenshot;
        }

        /// <summary>Inject a full key press (down then up) at the host level.</summary>
        /// <param name="name">Host key name.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.key", Description = "Inject a key press (down+up) at the host level, exactly as a physical key.")]
        public void Key(
            [Arg(Name = "name", Description = "Host key name, e.g. a / Return / Escape / Left / F12 / Space.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!RequireKeys(ctx)) return;
            if (!_keys!.TryPressKey(name))
            {
                ctx.Output.WriteError("Unknown host key name: " + name);
                return;
            }
            ctx.Output.WriteLine("host.key: pressed " + name + OverlayHint());
        }

        /// <summary>Press and hold a key. Pair with <c>host.keyup</c> for modifiers.</summary>
        /// <param name="name">Host key name to hold.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.keydown", Description = "Inject a key-DOWN only (hold). Use with host.keyup to bracket modifiers.")]
        public void KeyDown(
            [Arg(Name = "name", Description = "Host key name to press and hold.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!RequireKeys(ctx)) return;
            if (!_keys!.TryKeyDown(name))
            {
                ctx.Output.WriteError("Unknown host key name: " + name);
                return;
            }
            ctx.Output.WriteLine("host.keydown: holding " + name + OverlayHint());
        }

        /// <summary>Release a key previously held.</summary>
        /// <param name="name">Host key name to release.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.keyup", Description = "Inject a key-UP only (release a key previously held with host.keydown).")]
        public void KeyUp(
            [Arg(Name = "name", Description = "Host key name to release.", Required = true)] string name,
            ICommandContext ctx)
        {
            if (!RequireKeys(ctx)) return;
            if (!_keys!.TryKeyUp(name))
            {
                ctx.Output.WriteError("Unknown host key name: " + name);
                return;
            }
            ctx.Output.WriteLine("host.keyup: released " + name);
        }

        /// <summary>Type a string as individual host keystrokes.</summary>
        /// <param name="text">Text to type; the host resolves any escape sequences.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.type", Description = "Type a string as host-level keystrokes.")]
        public void Type(
            [Arg(Name = "text", Description = "Text to type.", Required = true)] string text,
            ICommandContext ctx)
        {
            if (!RequireKeys(ctx)) return;
            int typed = _keys!.TypeText(text);
            ctx.Output.WriteLine("host.type: injected " + typed.ToString(CultureInfo.InvariantCulture) + " keystroke(s)" + OverlayHint());
        }

        /// <summary>Open the host command overlay.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.overlay.show", Description = "Open the host command overlay (keys then edit the CLI, not the machine).")]
        public void OverlayShow(ICommandContext ctx)
        {
            if (!RequireOverlay(ctx)) return;
            _overlay!.Open();
            ctx.Output.WriteLine("host.overlay: open.");
        }

        /// <summary>Close the host command overlay.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.overlay.hide", Description = "Close the host command overlay (keys reach the machine again).")]
        public void OverlayHide(ICommandContext ctx)
        {
            if (!RequireOverlay(ctx)) return;
            _overlay!.Close();
            ctx.Output.WriteLine("host.overlay: closed.");
        }

        /// <summary>Toggle the host command overlay.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.overlay.toggle", Description = "Toggle the host command overlay open / closed.")]
        public void OverlayToggle(ICommandContext ctx)
        {
            if (!RequireOverlay(ctx)) return;
            if (_overlay!.IsOpen) _overlay.Close();
            else _overlay.Open();
            ctx.Output.WriteLine("host.overlay: " + (_overlay.IsOpen ? "open" : "closed") + ".");
        }

        /// <summary>Report whether the overlay is open.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.overlay.status", Description = "Report whether the host command overlay is open or closed.")]
        public void OverlayStatus(ICommandContext ctx)
        {
            if (!RequireOverlay(ctx)) return;
            ctx.Output.WriteLine("host.overlay: " + (_overlay!.IsOpen ? "open (keys edit the CLI)" : "closed (keys reach the machine)") + ".");
        }

        /// <summary>Queue a capture of the next rendered frame.</summary>
        /// <param name="path">Destination image path.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.screenshot", Description = "Capture the host window to an image on the next rendered frame.")]
        public void Screenshot(
            [Arg(Name = "path", Description = "Destination image path.", Required = true)] string path,
            ICommandContext ctx)
        {
            if (!RequireScreenshot(ctx)) return;
            _screenshot!.RequestCapture(path);
            ctx.Output.WriteLine("host.screenshot: queued -> " + path + " (check host.screenshot.status).");
        }

        /// <summary>Report the outcome of the last capture.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("host.screenshot.status", Description = "Report the outcome of the most recent host.screenshot.")]
        public void ScreenshotStatus(ICommandContext ctx)
        {
            if (!RequireScreenshot(ctx)) return;
            string? result = _screenshot!.LastResult;
            ctx.Output.WriteLine(result ?? "host.screenshot: nothing captured yet.");
        }

        /// <summary>Warn when the overlay is open, because injected keys go to the CLI, not the machine.</summary>
        /// <returns>A hint string, or empty when the overlay is closed or absent.</returns>
        private string OverlayHint()
        {
            if (_overlay != null && _overlay.IsOpen) return " (overlay is OPEN — the key went to the CLI, not the machine).";
            return string.Empty;
        }

        /// <summary>Report plainly when this host injects no keys.</summary>
        /// <param name="ctx">Dispatch context.</param>
        /// <returns><see langword="true"/> when a key injector is available.</returns>
        private bool RequireKeys(ICommandContext ctx)
        {
            if (_keys != null) return true;
            ctx.Output.WriteError("This host does not support host-level key injection. Use the kb.* commands to reach the machine keyboard.");
            return false;
        }

        /// <summary>Report plainly when this host has no overlay.</summary>
        /// <param name="ctx">Dispatch context.</param>
        /// <returns><see langword="true"/> when an overlay is available.</returns>
        private bool RequireOverlay(ICommandContext ctx)
        {
            if (_overlay != null) return true;
            ctx.Output.WriteError("This host has no command overlay.");
            return false;
        }

        /// <summary>Report plainly when this host cannot capture its window.</summary>
        /// <param name="ctx">Dispatch context.</param>
        /// <returns><see langword="true"/> when screenshot capture is available.</returns>
        private bool RequireScreenshot(ICommandContext ctx)
        {
            if (_screenshot != null) return true;
            ctx.Output.WriteError("This host does not support window capture. Use display.save to write the machine framebuffer instead.");
            return false;
        }
    }
}
