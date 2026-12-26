//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;
using RetroCore.UI.Sdl2;
using SDL2;

namespace RetroCore.Cli
{
    /// <summary>
    /// SDL2 implementation of the three host-control contracts the shared
    /// <c>HostDebugCommandModule</c> drives: key injection, the command overlay, and window
    /// capture.
    /// </summary>
    /// <remarks>
    /// The command definitions moved into <c>RetroCore.Hosting.Machines</c> so every UI can have
    /// them; the SDL-specific mechanics stayed here. Key injection pushes real
    /// <c>SDL_KEYDOWN</c> / <c>SDL_KEYUP</c> / <c>SDL_TEXTINPUT</c> events into the SDL queue, so
    /// an injected key is indistinguishable from a physical one and reaches firmware hot-keys the
    /// host OS would otherwise swallow.
    /// </remarks>
    public sealed class Sdl2HostControl : IHostKeyInjector, IHostOverlay, IHostScreenshot
    {
        private readonly HostDebugBridge _bridge;
        private readonly Sdl2OverlayState _overlay;

        /// <summary>Wire the adapter to the host's screenshot bridge and overlay state.</summary>
        /// <param name="bridge">Screenshot bridge serviced on the SDL render thread.</param>
        /// <param name="overlay">The SDL2 command overlay.</param>
        public Sdl2HostControl(HostDebugBridge bridge, Sdl2OverlayState overlay)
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
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.SDL_Keycode keycode)) return false;
            PushKey(keycode, down: true);
            PushKey(keycode, down: false);
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyDown(string keyName)
        {
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.SDL_Keycode keycode)) return false;
            PushKey(keycode, down: true);
            return true;
        }

        /// <inheritdoc/>
        public bool TryKeyUp(string keyName)
        {
            if (!WindowReady() || !TryResolveKey(keyName, out SDL.SDL_Keycode keycode)) return false;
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
            return (SDL.SDL_WasInit(SDL.SDL_INIT_VIDEO) & SDL.SDL_INIT_VIDEO) != 0;
        }

        /// <summary>Resolve an SDL key name to its keycode, rejecting the unknown sentinel.</summary>
        /// <param name="name">SDL key name.</param>
        /// <param name="keycode">Resolved keycode on success.</param>
        /// <returns><see langword="true"/> when the name mapped to a real key.</returns>
        private static bool TryResolveKey(string name, out SDL.SDL_Keycode keycode)
        {
            keycode = SDL.SDL_GetKeyFromName(name);
            return keycode != SDL.SDL_Keycode.SDLK_UNKNOWN;
        }

        /// <summary>Push a single synthesised keyboard event into the SDL event queue.</summary>
        /// <param name="keycode">The key's SDL keycode.</param>
        /// <param name="down"><see langword="true"/> for KEYDOWN, <see langword="false"/> for KEYUP.</param>
        private static void PushKey(SDL.SDL_Keycode keycode, bool down)
        {
            SDL.SDL_Event ev = default;
            ev.key.type = down ? SDL.SDL_EventType.SDL_KEYDOWN : SDL.SDL_EventType.SDL_KEYUP;
            ev.key.timestamp = 0;
            ev.key.windowID = 0;
            ev.key.state = down ? SDL.SDL_PRESSED : SDL.SDL_RELEASED;
            ev.key.repeat = 0;
            ev.key.keysym.scancode = SDL.SDL_GetScancodeFromKey(keycode);
            ev.key.keysym.sym = keycode;
            ev.key.keysym.mod = SDL.SDL_Keymod.KMOD_NONE;
            SDL.SDL_PushEvent(ref ev);
        }

        /// <summary>
        /// Inject the event sequence for one character. A real SDL keystroke for
        /// a printable glyph emits <em>both</em> a <c>SDL_KEYDOWN</c> and a
        /// separate <c>SDL_TEXTINPUT</c> (the overlay editor and typewriter /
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
                SDL.SDL_Keycode shift = SDL.SDL_GetKeyFromName("Left Shift");
                SDL.SDL_Keycode letter = SDL.SDL_GetKeyFromName(char.ToLowerInvariant(c).ToString());
                if (letter == SDL.SDL_Keycode.SDLK_UNKNOWN) return false;
                if (shift != SDL.SDL_Keycode.SDLK_UNKNOWN) PushKey(shift, down: true);
                PushKey(letter, down: true);
                PushText(c.ToString());
                PushKey(letter, down: false);
                if (shift != SDL.SDL_Keycode.SDLK_UNKNOWN) PushKey(shift, down: false);
                return true;
            }

            // Space, lowercase letters, digits, and any other char SDL can name
            // directly (most ASCII punctuation has a single-char SDL key name).
            string keyName = c == ' ' ? "Space" : c.ToString();
            SDL.SDL_Keycode kc = SDL.SDL_GetKeyFromName(keyName);
            if (kc == SDL.SDL_Keycode.SDLK_UNKNOWN) return false;
            PushKey(kc, down: true);
            PushText(c.ToString());
            PushKey(kc, down: false);
            return true;
        }

        /// <summary>
        /// Push a synthesised <c>SDL_TEXTINPUT</c> event carrying the UTF-8
        /// encoding of <paramref name="s"/> (truncated to the event's fixed
        /// 32-byte buffer, NUL-terminated). This is the event the overlay line
        /// editor and the typewriter / matrix machine input paths read.
        /// </summary>
        /// <param name="s">The text payload (normally a single character).</param>
        private static void PushText(string s)
        {
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(s);
            int n = utf8.Length;
            if (n > SDL.SDL_TEXTINPUTEVENT_TEXT_SIZE - 1) n = SDL.SDL_TEXTINPUTEVENT_TEXT_SIZE - 1;

            SDL.SDL_Event ev = default;
            ev.text.type = SDL.SDL_EventType.SDL_TEXTINPUT;
            ev.text.timestamp = 0;
            ev.text.windowID = 0;
            unsafe
            {
                for (int i = 0; i < n; i++) ev.text.text[i] = utf8[i];
                ev.text.text[n] = 0;
            }
            SDL.SDL_PushEvent(ref ev);
        }

        /// <summary>Press (down+up) the key resolved from an SDL key name; no-op if the name is unknown.</summary>
        /// <param name="name">SDL key name.</param>
        private static void PushNamed(string name)
        {
            SDL.SDL_Keycode kc = SDL.SDL_GetKeyFromName(name);
            if (kc == SDL.SDL_Keycode.SDLK_UNKNOWN) return;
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
