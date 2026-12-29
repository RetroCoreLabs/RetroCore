//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Hosting;

namespace RetroCore.Desktop.Hosting
{
    /// <summary>
    /// Avalonia implementation of the three host-control contracts behind the <c>host.*</c>
    /// commands: key injection, the command overlay, and window capture.
    /// </summary>
    /// <remarks>
    /// <para>The commands live in <c>RetroCore.Hosting.Machines</c> so every UI can have them; only
    /// these mechanics are per-host. Until this existed the Avalonia UI registered the commands but
    /// answered "not supported here" to all ten of them.</para>
    /// <para>Each contract maps onto what this UI actually has, rather than imitating SDL:
    /// keys go into the engine's input queue, the "overlay" is the dockable console panel (the
    /// place where typing edits the CLI instead of reaching the machine), and capture renders the
    /// surface the host is painting.</para>
    /// </remarks>
    public sealed class AvaloniaHostControl : IHostKeyInjector, IHostOverlay, IHostScreenshot
    {
        private readonly EmulationEngine _engine;
        private readonly IRenderedDisplayProvider _rendered;
        private Func<bool>? _isOverlayOpen;
        private Action<bool>? _setOverlayOpen;

        private string? _lastResult;

        /// <summary>Wire the adapter to the engine.</summary>
        /// <param name="engine">Engine owning the input queue and the rendered surface.</param>
        /// <remarks>
        /// The overlay accessors are bound separately: this object has to exist before the command
        /// stack is built, and the console panel it drives does not exist until the main window's
        /// view model has been constructed.
        /// </remarks>
        public AvaloniaHostControl(EmulationEngine engine)
        {
            _engine = engine ?? throw new ArgumentNullException(nameof(engine));
            _rendered = engine;
        }

        /// <summary>Bind the console-panel visibility once the main window exists.</summary>
        /// <param name="isOverlayOpen">Reads whether the console panel is shown.</param>
        /// <param name="setOverlayOpen">Shows or hides the console panel.</param>
        public void BindOverlay(Func<bool> isOverlayOpen, Action<bool> setOverlayOpen)
        {
            _isOverlayOpen = isOverlayOpen ?? throw new ArgumentNullException(nameof(isOverlayOpen));
            _setOverlayOpen = setOverlayOpen ?? throw new ArgumentNullException(nameof(setOverlayOpen));
        }

        // ── IHostOverlay ────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsOpen => _isOverlayOpen != null && _isOverlayOpen();

        /// <inheritdoc/>
        public void Open() => _setOverlayOpen?.Invoke(true);

        /// <inheritdoc/>
        public void Close() => _setOverlayOpen?.Invoke(false);

        // ── IHostKeyInjector ────────────────────────────────────────────────

        /// <inheritdoc/>
        /// <remarks>
        /// Key names are the <see cref="HostKey"/> member names (case-insensitive), which is this
        /// host's own vocabulary — SDL names are SDL's.
        /// </remarks>
        public bool TryPressKey(string keyName)
        {
            if (!TryResolve(keyName, out HostKey key)) return false;
            _engine.Input.TryEnqueue(HostInputEvent.KeyDown(key));
            _engine.Input.TryEnqueue(HostInputEvent.KeyUp(key));
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyDown(string keyName)
        {
            if (!TryResolve(keyName, out HostKey key)) return false;
            _engine.Input.TryEnqueue(HostInputEvent.KeyDown(key));
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyUp(string keyName)
        {
            if (!TryResolve(keyName, out HostKey key)) return false;
            _engine.Input.TryEnqueue(HostInputEvent.KeyUp(key));
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Sent as text-input events, which is the layout-correct path: the machine (or the console
        /// port, for a machine with no keyboard) receives the composed character rather than a
        /// guessed scan code.
        /// </remarks>
        public int TypeText(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;

            string decoded = DecodeEscapes(text);
            int typed = 0;
            for (int i = 0; i < decoded.Length; i++)
            {
                char c = decoded[i];

                // Count only what the ring actually ACCEPTED. TryEnqueue returns false when the
                // queue is full, and counting attempts instead would have host.type cheerfully
                // report "5 keystrokes" for characters the machine never saw — the command's whole
                // job is to tell the caller what got through.
                bool accepted;
                if (c == '\r' || c == '\n')
                {
                    accepted = _engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Enter));
                    _engine.Input.TryEnqueue(HostInputEvent.KeyUp(HostKey.Enter));
                }
                else if (c == '\t')
                {
                    accepted = _engine.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.Tab));
                    _engine.Input.TryEnqueue(HostInputEvent.KeyUp(HostKey.Tab));
                }
                else
                {
                    accepted = _engine.Input.TryEnqueue(HostInputEvent.Text(c));
                }

                // A full ring will still be full for everything after this, so stop rather than
                // spin through the rest of the string discarding it.
                if (!accepted) break;

                typed++;
            }

            return typed;
        }

        // ── IHostScreenshot ─────────────────────────────────────────────────

        /// <inheritdoc/>
        public string? LastResult => _lastResult;

        /// <inheritdoc/>
        /// <remarks>
        /// Captures the surface the host is painting — which for a machine with no framebuffer of
        /// its own is the console renderer, so a serial-only machine can be captured too. The write
        /// is marshalled onto the UI thread because the bitmap types are not thread-safe.
        /// </remarks>
        public void RequestCapture(string path)
        {
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    _lastResult = Capture(path);
                }
                catch (Exception ex)
                {
                    _lastResult = "host.screenshot failed: " + ex.Message;
                }
            });
        }

        /// <summary>Write the rendered surface to a PNG.</summary>
        /// <param name="path">Destination file.</param>
        /// <returns>A human-readable outcome line.</returns>
        private string Capture(string path)
        {
            IDisplayChip? chip = _rendered.RenderedDisplay;
            if (chip == null) return "host.screenshot: nothing is being rendered.";

            uint[]? frame = chip.GetDisplayBuffer();
            DisplayCapabilities caps = chip.Capabilities;
            int w = caps.Width;
            int h = caps.Height;
            if (frame == null || w < 1 || h < 1 || frame.Length < w * h)
            {
                return "host.screenshot: no framebuffer to capture.";
            }

            // "using" also keeps the picture alive until the file is written: without it the garbage
            // collector may free its memory while the PNG is made, and the program ends.
            using WriteableBitmap bitmap = new WriteableBitmap(
                new PixelSize(w, h),
                new Vector(96, 96),
                global::Avalonia.Platform.PixelFormat.Bgra8888,
                global::Avalonia.Platform.AlphaFormat.Opaque);

            using (global::Avalonia.Platform.ILockedFramebuffer buffer = bitmap.Lock())
            {
                unsafe
                {
                    for (int y = 0; y < h; y++)
                    {
                        byte* row = (byte*)buffer.Address + (y * buffer.RowBytes);
                        for (int x = 0; x < w; x++)
                        {
                            uint argb = frame[(y * w) + x];
                            byte* px = row + (x * 4);
                            px[0] = (byte)(argb & 0xFF);          // B
                            px[1] = (byte)((argb >> 8) & 0xFF);   // G
                            px[2] = (byte)((argb >> 16) & 0xFF);  // R
                            px[3] = 0xFF;                          // A — opaque
                        }
                    }
                }
            }

            bitmap.Save(path, PngBitmapEncoderOptions.Default);

            return "host.screenshot: saved " + w.ToString(CultureInfo.InvariantCulture) + "x"
                + h.ToString(CultureInfo.InvariantCulture) + " to " + path;
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        /// <summary>Resolve a host key name to its <see cref="HostKey"/>.</summary>
        /// <param name="name">Key name, e.g. <c>A</c>, <c>Enter</c>, <c>F12</c>.</param>
        /// <param name="key">The resolved key.</param>
        /// <returns><see langword="true"/> when the name named a real key.</returns>
        private static bool TryResolve(string name, out HostKey key)
        {
            key = HostKey.None;
            if (string.IsNullOrWhiteSpace(name)) return false;
            return Enum.TryParse(name, ignoreCase: true, out key) && key != HostKey.None;
        }

        /// <summary>Decode the C-style escapes a command line can carry.</summary>
        /// <param name="text">Raw text from the CLI parser.</param>
        /// <returns>Text with escape sequences turned into control characters.</returns>
        private static string DecodeEscapes(string text)
        {
            if (text.IndexOf('\\') < 0) return text;

            System.Text.StringBuilder sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c != '\\' || i + 1 >= text.Length)
                {
                    sb.Append(c);
                    continue;
                }

                char next = text[++i];
                switch (next)
                {
                    case 'r': sb.Append('\r'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case '\\': sb.Append('\\'); break;
                    default: sb.Append('\\').Append(next); break;
                }
            }

            return sb.ToString();
        }
    }
}
