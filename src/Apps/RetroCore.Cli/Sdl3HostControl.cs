//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;
using RetroCore.UI.Sdl3;
using System.Runtime.InteropServices;

using SDL3;

namespace RetroCore.Cli
{
    /// <summary>
    /// SDL3 implementation of the three host-control contracts the shared
    /// <c>HostDebugCommandModule</c> drives: key injection, the command overlay, and window
    /// capture.
    /// </summary>
    /// <remarks>
    /// The command definitions moved into <c>RetroCore.Hosting.Machines</c> so every UI can have
    /// them; the SDL-specific mechanics stayed here. Key injection pushes real
    /// <c>SDL_EVENT_KEY_DOWN</c> / <c>SDL_EVENT_KEY_UP</c> / <c>SDL_EVENT_TEXT_INPUT</c> events into the SDL queue, so
    /// an injected key is indistinguishable from a physical one and reaches firmware hot-keys the
    /// host OS would otherwise swallow.
    /// </remarks>
    public sealed class Sdl3HostControl : IHostKeyInjector, IHostOverlay, IHostScreenshot
    {
        // The window number of a text event pushed here. SDL counts its windows up from 1.
        private const uint InjectedText = uint.MaxValue;

        private readonly HostDebugBridge _bridge;
        private readonly Sdl3OverlayState _overlay;

        /// <summary>Wire the adapter to the host's screenshot bridge and overlay state.</summary>
        /// <param name="bridge">Screenshot bridge serviced on the SDL render thread.</param>
        /// <param name="overlay">The command overlay.</param>
        public Sdl3HostControl(HostDebugBridge bridge, Sdl3OverlayState overlay)
        {
            _bridge = bridge;
            _overlay = overlay;
        }

        // -- IHostOverlay ----------------------------------------------------

        /// <inheritdoc/>
        public bool IsOpen => _overlay.IsOpen;

        /// <inheritdoc/>
        public void Open() => _overlay.Open();

        /// <inheritdoc/>
        public void Close() => _overlay.Close();

        // -- IHostScreenshot -------------------------------------------------

        /// <inheritdoc/>
        public string? LastResult => _bridge.LastResult;

        /// <inheritdoc/>
        public void RequestCapture(string path) => _bridge.RequestScreenshot(path);

        // -- IHostKeyInjector ------------------------------------------------

        /// <inheritdoc/>
        public bool TryPressKey(string keyName)
        {
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.Keycode keycode)) return false;
            PushKey(keycode, down: true);
            PushKey(keycode, down: false);
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyDown(string keyName)
        {
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.Keycode keycode)) return false;
            PushKey(keycode, down: true);
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyUp(string keyName)
        {
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.Keycode keycode)) return false;
            PushKey(keycode, down: false);
            return true;
        }

        /// <inheritdoc/>
        public int TypeText(string text)
        {
            if (string.IsNullOrEmpty(text) || !WindowReady()) return 0;
            string decoded = DecodeEscapes(text);
            int typed = 0;
            for (int i = 0; i < decoded.Length; i++)
            {
                if (TypeChar(decoded[i])) typed++;
            }
            return typed;
        }

        /// <summary>
        /// Tells whether SDL's video part is started, so there is a window whose event queue a key can
        /// go into.
        /// </summary>
        /// <remarks>
        /// retrocore-cli starts SDL only when it opens a window (the machine decides, or --window); with
        /// no window the keys are refused here rather than handed to an SDL that was never started.
        /// </remarks>
        /// <returns>
        /// True when SDL's video part is started.
        /// </returns>
        private static bool WindowReady()
        {
            return SDL.WasInit(SDL.InitFlags.Video) != 0;
        }

        /// <summary>Resolve an SDL key name to its keycode, rejecting the unknown sentinel.</summary>
        /// <param name="name">SDL key name.</param>
        /// <param name="keycode">Resolved keycode on success.</param>
        /// <returns><see langword="true"/> when the name mapped to a real key.</returns>
        private static bool TryResolveKey(string name, out SDL.Keycode keycode)
        {
            keycode = SDL.GetKeyFromName(name);
            return keycode != SDL.Keycode.Unknown;
        }

        /// <summary>Push a single synthesised keyboard event into the SDL event queue.</summary>
        /// <param name="keycode">The key's SDL keycode.</param>
        /// <param name="down"><see langword="true"/> for KEYDOWN, <see langword="false"/> for KEYUP.</param>
        private static void PushKey(SDL.Keycode keycode, bool down)
        {
            SDL.Event ev = default;
            ev.Key.Type = down ? SDL.EventType.KeyDown : SDL.EventType.KeyUp;
            ev.Key.Down = down;
            ev.Key.Scancode = SDL.GetScancodeFromKey(keycode, out _);
            ev.Key.Key = keycode;
            ev.Key.Mod = SDL.Keymod.None;
            SDL.PushEvent(ref ev);
        }

        /// <summary>
        /// Inject the event sequence for one character. A real SDL keystroke for
        /// a printable glyph emits <em>both</em> a <c>SDL_EVENT_KEY_DOWN</c> and a
        /// separate <c>SDL_EVENT_TEXT_INPUT</c> (the overlay editor and typewriter /
        /// matrix machine paths consume the latter; the Sun-3 Matrix-mode
        /// keyboard consumes the former), so we push both. Control characters
        /// (Return / Tab) emit no TEXTINPUT, matching real SDL. Returns
        /// <see langword="false"/> for characters with no simple SDL key mapping.
        /// </summary>
        /// <param name="c">The character to type.</param>
        /// <returns><see langword="true"/> when at least one key event was injected.</returns>
        private static bool TypeChar(char c)
        {
            // Control characters map to named keys — no TEXTINPUT for these.
            if (c == '\r' || c == '\n') { PushNamed("Return"); return true; }
            if (c == '\t') { PushNamed("Tab"); return true; }

            // Uppercase letters: bracket the lowercase key with Left Shift so the
            // guest sees a shifted make/break exactly like a real keyboard, and
            // emit the uppercase glyph as the TEXTINPUT payload.
            if (c >= 'A' && c <= 'Z')
            {
                SDL.Keycode shift = SDL.GetKeyFromName("Left Shift");
                SDL.Keycode letter = SDL.GetKeyFromName(char.ToLowerInvariant(c).ToString());
                if (letter == SDL.Keycode.Unknown) return false;
                if (shift != SDL.Keycode.Unknown) PushKey(shift, down: true);
                PushKey(letter, down: true);
                PushText(c.ToString());
                PushKey(letter, down: false);
                if (shift != SDL.Keycode.Unknown) PushKey(shift, down: false);
                return true;
            }

            // Space, lowercase letters, digits, and any other char SDL can name
            // directly (most ASCII punctuation has a single-char SDL key name).
            string keyName = c == ' ' ? "Space" : c.ToString();
            SDL.Keycode kc = SDL.GetKeyFromName(keyName);
            if (kc == SDL.Keycode.Unknown) return false;
            PushKey(kc, down: true);
            PushText(c.ToString());
            PushKey(kc, down: false);
            return true;
        }

        /// <summary>
        /// Push a synthesised text event carrying <paramref name="s"/>. This is the event the overlay
        /// line editor and the typewriter / matrix machine input paths read.
        /// </summary>
        /// <remarks>
        /// SDL3 passes the text as a pointer that must be good until the event is read, so the memory
        /// is made here and freed by <see cref="TextOf"/>.
        /// </remarks>
        /// <param name="s">The text payload (normally a single character).</param>
        private static void PushText(string s)
        {
            SDL.Event ev = default;
            ev.Text.Type = SDL.EventType.TextInput;
            ev.Text.WindowID = InjectedText;
            ev.Text.Text = Marshal.StringToCoTaskMemUTF8(s);
            if (!SDL.PushEvent(ref ev)) Marshal.FreeCoTaskMem(ev.Text.Text);
        }

        /// <summary>
        /// Reads the text of a text event, and frees it when it was pushed here.
        /// </summary>
        /// <param name="e">The event, read once.</param>
        /// <returns>The text.</returns>
        public static string TextOf(in SDL.Event e)
        {
            string text = Marshal.PtrToStringUTF8(e.Text.Text) ?? string.Empty;
            if (e.Text.WindowID == InjectedText) Marshal.FreeCoTaskMem(e.Text.Text);
            return text;
        }

        /// <summary>Press (down+up) the key resolved from an SDL key name; no-op if the name is unknown.</summary>
        /// <param name="name">SDL key name.</param>
        private static void PushNamed(string name)
        {
            SDL.Keycode kc = SDL.GetKeyFromName(name);
            if (kc == SDL.Keycode.Unknown) return;
            PushKey(kc, down: true);
            PushKey(kc, down: false);
        }

        /// <summary>Decode C-style <c>\r</c> <c>\n</c> <c>\t</c> <c>\\</c> escapes in a host.type argument.</summary>
        /// <param name="text">Raw text from the CLI parser.</param>
        /// <returns>Text with escape sequences converted to their control chars.</returns>
        private static string DecodeEscapes(string text)
        {
            if (text.IndexOf('\\') < 0) return text;

            System.Text.StringBuilder sb = new System.Text.StringBuilder(text.Length);
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    char next = text[i + 1];
                    switch (next)
                    {
                        case 'r': sb.Append('\r'); i += 2; continue;
                        case 'n': sb.Append('\n'); i += 2; continue;
                        case 't': sb.Append('\t'); i += 2; continue;
                        case '\\': sb.Append('\\'); i += 2; continue;
                        case '"': sb.Append('"'); i += 2; continue;
                        default: sb.Append(c); i++; continue;
                    }
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }
    }
}
