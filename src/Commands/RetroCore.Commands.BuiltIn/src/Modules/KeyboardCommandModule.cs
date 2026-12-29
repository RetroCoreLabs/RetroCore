//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>kb.*</c> commands — inject text, key chords, or files into the
    /// attached machine's keyboard from the CLI overlay. Cross-host: works
    /// against any runner that supplies an <see cref="IClipboardSource"/>
    /// + <see cref="PasteQueue"/> via the bootstrap's
    /// <c>ExtraServices</c>. The matrix-vs-latch decision is delegated
    /// to <see cref="MachineInputHelper.InjectBatch"/>.
    /// </summary>
    /// <remarks>
    /// <para>Two distinct delivery paths — pick by what you are sending:</para>
    ///  - TEXT (characters): <c>kb.queue</c>/<c>kb.type</c>, <c>kb.enter</c>, <c>kb.paste</c>, <c>kb.load</c> (a text file) — typewriter-style, routed via <see cref="MachineInputHelper"/> (matrix → <c>QueueChar</c>, latch → <see cref="PasteQueue"/>).
    ///  - KEY CHORDS (physical keys held together): <c>kb.keys</c>/<c>kb.chord</c> — driven straight through <see cref="IInputMachine.KeyDown"/> / <see cref="IInputMachine.KeyUp"/> so firmware hot-keys (CTRL+ALT+ESC, CTRL+ALT+DEL) reach the guest even when the host OS would intercept the live keystrokes.
    /// </remarks>
    [CommandModule(Name = "kb", Category = CommandCategories.Input, Description = "Keyboard injection — type text or paste the clipboard into the attached machine from the CLI overlay.")]
    public sealed class KeyboardCommandModule
    {
        private readonly IMachineSession? _session;
        private readonly PasteQueue? _pasteQueue;
        private readonly IClipboardSource? _clipboard;

        /// <summary>Parameterless ctor — used by the reflection discoverer when no host services are registered. Every command prints "no machine attached" in this mode.</summary>
        public KeyboardCommandModule()
        {
            _session = null;
            _pasteQueue = null;
            _clipboard = null;
        }

        /// <summary>Ctor — <paramref name="clipboard"/> is optional; when absent <c>kb.paste</c> reports unavailable.</summary>
        /// <param name="session">Shared machine session.</param>
        /// <param name="pasteQueue">Shared wall-clock paste queue used for latch machines.</param>
        /// <param name="clipboard">Host clipboard source; pass <see langword="null"/> on hosts without a clipboard (console runners).</param>
        public KeyboardCommandModule(IMachineSession session, PasteQueue pasteQueue, IClipboardSource clipboard)
        {
            _session = session;
            _pasteQueue = pasteQueue;
            _clipboard = clipboard;
        }

        /// <summary>Queue <paramref name="text"/> into the attached machine's keyboard buffer. Backslash escapes <c>\r</c> <c>\n</c> <c>\t</c> <c>\\</c> are decoded so multi-line BASIC programs type correctly.</summary>
        /// <param name="text">Text to queue. Wrap in quotes if it contains spaces. Embed <c>\r</c> for RETURN between BASIC lines.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("kb.queue",
            Description = "Queue a text string into the attached machine's keyboard buffer (typewriter-style injection). Supports \\r \\n \\t \\\\ escapes so multi-line programs queue correctly.",
            Aliases = new[] { "kb.type" })]
        public void Queue(
            [Arg(Name = "text", Description = "Text to queue (captures the rest of the line; no quoting needed). Embed \\r between BASIC lines.", Rest = true)] string text,
            ICommandContext ctx)
        {
            if (string.IsNullOrEmpty(text))
            {
                ctx.Output.WriteError("kb.queue requires a text argument.");
                return;
            }
            if (_session == null || _pasteQueue == null)
            {
                ctx.Output.WriteError("Host did not register the machine session / paste queue — kb.queue unavailable.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }
            string decoded = DecodeEscapes(text);
            string norm = decoded.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
            int sent = MachineInputHelper.InjectBatch(_session.Current, norm, _pasteQueue);
            ctx.Output.WriteLine("kb.queue: queued " + sent + " char(s) to " + (_session.CurrentEntry?.Id ?? "machine") + ".");
        }

        /// <summary>Queue a RETURN / ENTER key into the attached machine's keyboard (carriage return).</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("kb.enter", Description = "Queue a RETURN / ENTER keypress into the attached machine.", Aliases = new[] { "kb.return" })]
        public void Enter(ICommandContext ctx)
        {
            if (_session == null || _pasteQueue == null)
            {
                ctx.Output.WriteError("Host did not register the machine session / paste queue — kb.enter unavailable.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }

            // Carriage return is the RETURN/ENTER key for both latch (Apple II) and matrix machines
            // (the matrix maps '\r' to its Return cell).
            MachineInputHelper.InjectBatch(_session.Current, "\r", _pasteQueue);
            ctx.Output.WriteLine("kb.enter: queued RETURN to " + (_session.CurrentEntry?.Id ?? "machine") + ".");
        }

        /// <summary>
        /// Press a key CHORD (several keys held down at once, then released) on the attached
        /// machine — e.g. <c>kb.keys CTRL|ALT|ESC</c> for the Award AT BIOS SETUP combo, or
        /// <c>kb.keys CTRL|ALT|DEL</c> to reboot.
        /// </summary>
        /// <remarks>
        /// <para><b>Why this exists (and why it is separate from <c>kb.queue</c>).</b>
        /// <c>kb.queue</c> / <c>kb.type</c> deliver CHARACTERS (a 'C', a newline) the typewriter
        /// way. Many firmware hot-keys are not characters at all — they are physical keys held
        /// together (CTRL+ALT+ESC, CTRL+ALT+DEL, a SHIFT-boot). On a desktop host the OS grabs
        /// some of those combos before the emulator window ever sees them (Windows 11 swaps the
        /// active app on CTRL+ALT+ESC, eats CTRL+ALT+DEL entirely), so a user simply cannot press
        /// them on the guest. <c>kb.keys</c> sidesteps the host OS by injecting the chord
        /// programmatically straight into the machine's physical key path
        /// (<see cref="IInputMachine.KeyDown"/> / <see cref="IInputMachine.KeyUp"/>), which becomes
        /// make/break scan codes in the guest's keyboard controller.</para>
        ///
        /// <para><b>Press / release order.</b> Every key is pressed (KeyDown) left-to-right, then
        /// released (KeyUp) in REVERSE order — the natural make/break sequence real hardware sees
        /// (modifiers go down first and come up last, so the non-modifier key is "seen" while the
        /// modifiers are still held). There is no inter-key delay: the down events are queued
        /// back-to-back, which is correct for FIFO keyboard controllers (PC/AT 8042) where the
        /// guest drains the bytes in order.</para>
        ///
        /// <para><b>Separators.</b> Keys are split on <c>|</c>, <c>+</c>, or whitespace, so all of
        /// <c>CTRL|ALT|ESC</c>, <c>CTRL+ALT+ESC</c>, and <c>CTRL ALT ESC</c> mean the same thing.
        /// (A side effect: the literal <c>+</c> / <c>|</c> keys cannot be named with their symbol —
        /// use the names <c>OemPlus</c> / the relevant <see cref="HostKey"/> instead.)</para>
        ///
        /// <para><b>Accepted key names (case-insensitive)</b> — resolved by
        /// <see cref="TryResolveKey"/>:</para>
        ///  - modifiers: <c>CTRL</c>/<c>CONTROL</c>/<c>LCTRL</c>, <c>RCTRL</c>, <c>ALT</c>/<c>LALT</c>, <c>RALT</c>/<c>ALTGR</c>, <c>SHIFT</c>/<c>LSHIFT</c>, <c>RSHIFT</c>, <c>WIN</c>/<c>META</c>/<c>SUPER</c>, <c>RWIN</c>.
        ///  - editing / navigation: <c>ESC</c>, <c>ENTER</c>/<c>RETURN</c>/<c>CR</c>, <c>TAB</c>, <c>SPACE</c>, <c>DEL</c>, <c>INS</c>, <c>BKSP</c>/<c>BS</c>, <c>HOME</c>, <c>END</c>, <c>PGUP</c>, <c>PGDN</c>, <c>UP</c>/<c>DOWN</c>/<c>LEFT</c>/<c>RIGHT</c>, <c>BREAK</c>/<c>PAUSE</c>, <c>CAPS</c>, <c>NUMLOCK</c>, <c>SCROLL</c>, <c>PRTSC</c>/<c>SYSRQ</c>.
        ///  - letters <c>A</c>-<c>Z</c>, digits <c>0</c>-<c>9</c>, function keys <c>F1</c>-<c>F24</c>, or any exact <see cref="HostKey"/> enum name (e.g. <c>NumPad5</c>, <c>OemPlus</c>).
        ///
        /// <para><b>Validation.</b> Every token is resolved BEFORE any key is pressed; a single
        /// unknown name aborts the whole command, so a typo can never leave half a chord stuck
        /// down on the guest keyboard.</para>
        ///
        /// <para><b>Applicability.</b> Works on any machine implementing
        /// <see cref="IInputMachine"/>. Most reliable on FIFO-based keyboard controllers
        /// (PC/AT 8042). On a scanned-matrix keyboard the immediate down-then-up could in theory
        /// fall inside one scan window; the primary target (PC/AT BIOS hot-keys) is unaffected.</para>
        ///
        /// <para><b>Help-doc note.</b> The friendly-name table above is the single source of truth
        /// for what the parser accepts — keep it in sync with <see cref="TryResolveKey"/> if you
        /// add aliases, and prefer regenerating user help from this <c>&lt;remarks&gt;</c> block
        /// rather than hand-maintaining a second copy.</para>
        /// </remarks>
        /// <param name="keys">The key combination, e.g. <c>CTRL|ALT|ESC</c> (separators: <c>|</c> <c>+</c> or space).</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("kb.keys",
            Description = "Press a key chord (held together, then released), e.g. 'kb.keys CTRL|ALT|ESC'. Separate keys with | + or space. Drives the physical key path so it reaches BIOS/firmware hot-keys the host OS would swallow.",
            Aliases = new[] { "kb.chord" })]
        public void Keys(
            [Arg(Name = "keys", Description = "Key combination, e.g. CTRL|ALT|ESC (separators: | + or space).", Rest = true)] string keys,
            ICommandContext ctx)
        {
            // ── Guard rails (same shape as the other kb.* commands) ──────────────
            if (string.IsNullOrWhiteSpace(keys))
            {
                ctx.Output.WriteError("kb.keys requires a key combination, e.g. 'kb.keys CTRL|ALT|ESC'.");
                return;
            }
            if (_session == null)
            {
                // Degraded (parameterless-ctor) mode: no host services were registered.
                ctx.Output.WriteError("Host did not register the machine session — kb.keys unavailable.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }
            // The chord is delivered through the physical key-position path (NOT the text path),
            // so the machine must expose KeyDown/KeyUp. Latch-only machines (Apple I/II) AND
            // scanned-matrix machines (C64, AT, …) both implement IInputMachine, so this is the
            // one contract a chord needs.
            if (_session.Current is not IInputMachine input)
            {
                ctx.Output.WriteError("The attached machine does not accept key-position input (no IInputMachine).");
                return;
            }

            // ── Resolve EVERY token to a HostKey BEFORE pressing anything ─────────
            // Splitting on | + and whitespace lets "CTRL|ALT|ESC", "CTRL+ALT+ESC" and
            // "CTRL ALT ESC" all parse identically. Resolving up-front (rather than pressing
            // as we go) means a typo aborts cleanly with nothing held down on the guest.
            string[] tokens = keys.Split(new[] { '|', '+', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            List<HostKey> resolved = new List<HostKey>(tokens.Length);
            for (int i = 0; i < tokens.Length; i++)
            {
                if (!TryResolveKey(tokens[i], out HostKey hk))
                {
                    ctx.Output.WriteError("kb.keys: unknown key '" + tokens[i] + "'. Use CTRL ALT SHIFT ESC ENTER TAB DEL F1.. A-Z 0-9 or a HostKey name.");
                    return;
                }
                resolved.Add(hk);
            }
            if (resolved.Count == 0)
            {
                // Only reachable if the input was all separators (e.g. "|||"); keys was non-blank.
                ctx.Output.WriteError("kb.keys: no keys to press.");
                return;
            }

            // ── Drive the chord: press in order, release in REVERSE ───────────────
            // Down: first..last  →  Up: last..first. This keeps the modifiers (named first)
            // held while the action key (named last) is pressed and released, which is exactly
            // how a guest BIOS recognises e.g. CTRL+ALT held while ESC is tapped. `shown` builds
            // the human echo (canonical HostKey names joined with '+') for the result line.
            StringBuilder shown = new StringBuilder();
            for (int i = 0; i < resolved.Count; i++)
            {
                input.KeyDown(resolved[i]);
                if (i > 0) shown.Append('+');
                shown.Append(resolved[i].ToString());
            }
            for (int i = resolved.Count - 1; i >= 0; i--)
                input.KeyUp(resolved[i]);

            ctx.Output.WriteLine("kb.keys: pressed " + shown + " on " + (_session.CurrentEntry?.Id ?? "machine") + ".");
        }

        /// <summary>
        /// Type a text file into the attached machine's keyboard, the same way as
        /// <c>kb.type</c>. Only the keyboard: the machine's own file loader is not asked, so a
        /// program, snapshot, tape or disk is <c>machine.load</c>. A file that looks binary is
        /// refused rather than typed.
        /// </summary>
        /// <param name="path">Absolute or working-directory-relative path to the file.</param>
        /// <param name="ctx">Dispatch context.</param>
        [Command("kb.load", Description = "Type a text file into the attached machine's keyboard. Binary files are refused; to load a program, snapshot, tape or disk use machine.load.")]
        public void Load(
            [Arg(Name = "path", Description = "Path to the text file to type.")] string path,
            ICommandContext ctx)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                ctx.Output.WriteError("kb.load requires a path argument.");
                return;
            }
            if (_session == null || _pasteQueue == null)
            {
                ctx.Output.WriteError("Host did not register the machine session / paste queue — kb.load unavailable.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }
            if (!File.Exists(path))
            {
                ctx.Output.WriteError("File not found: " + path);
                return;
            }

            // Keyboard only: the machine's file loader is machine.load. Detect binary files first
            // so a program or ROM is never typed into the keyboard as garbage.
            if (FileLooksBinary(path))
            {
                ctx.Output.WriteError("'" + Path.GetFileName(path) + "' looks binary — refusing to type it through the keyboard. To load a program, snapshot, tape or disk use machine.load.");
                return;
            }
            string fileText;
            try { fileText = File.ReadAllText(path); }
            catch (Exception ex)
            {
                ctx.Output.WriteError("Could not read file: " + ex.Message);
                return;
            }
            string norm = fileText.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
            int sent = MachineInputHelper.InjectBatch(_session.Current, norm, _pasteQueue);
            ctx.Output.WriteLine("kb.load: typed " + sent + " char(s) from " + Path.GetFileName(path) + ".");
        }

        /// <summary>Paste the host clipboard into the attached machine's keyboard. Requires the host to have registered an <see cref="IClipboardSource"/>.</summary>
        /// <param name="ctx">Dispatch context.</param>
        [Command("kb.paste", Description = "Paste the host clipboard into the attached machine's keyboard.")]
        public void Paste(ICommandContext ctx)
        {
            if (_session == null || _pasteQueue == null)
            {
                ctx.Output.WriteError("Host did not register the machine session / paste queue — kb.paste unavailable.");
                return;
            }
            if (!_session.IsAttached || _session.Current == null)
            {
                ctx.Output.WriteError("No machine attached. Use 'machine.start <id>' first.");
                return;
            }
            if (_clipboard == null)
            {
                ctx.Output.WriteError("This host does not provide a clipboard (no IClipboardSource registered).");
                return;
            }
            if (!_clipboard.HasText)
            {
                ctx.Output.WriteError("Clipboard is empty.");
                return;
            }
            string clip = _clipboard.GetText();
            if (string.IsNullOrEmpty(clip))
            {
                ctx.Output.WriteError("Clipboard is empty.");
                return;
            }
            string norm = clip.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
            int sent = MachineInputHelper.InjectBatch(_session.Current, norm, _pasteQueue);
            ctx.Output.WriteLine("kb.paste: queued " + sent + " char(s) from clipboard.");
        }

        /// <summary>
        /// Resolve a single key token (from <c>kb.keys</c>) to a <see cref="HostKey"/>. Accepts
        /// friendly aliases (CTRL / ALT / ESC / ENTER / arrows / …), single letters A-Z and
        /// digits 0-9, function-key names F1-F24, and — as a fallback — any exact
        /// <see cref="HostKey"/> enum name (case-insensitive).
        /// </summary>
        /// <remarks>
        /// <para>Resolution order (first match wins):</para>
        ///  - the explicit alias <c>switch</c> below (friendly short names, with left/right
        ///    modifier disambiguation — bare <c>CTRL</c>/<c>ALT</c>/<c>SHIFT</c> mean the LEFT key).
        ///  - a single digit <c>0</c>-<c>9</c> → <see cref="HostKey.D0"/>..<c>D9</c> (handled
        ///    specially because the enum members are named <c>D0</c>.., not <c>"0"</c>).
        ///  - <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/> against the full
        ///    <see cref="HostKey"/> enum, which covers letters <c>A</c>-<c>Z</c>, <c>F1</c>-<c>F24</c>,
        ///    and every exact member name (<c>NumPad5</c>, <c>OemPlus</c>, <c>LeftAlt</c>, …).
        /// <para>This table IS the accepted-name contract surfaced in the <c>kb.keys</c>
        /// <c>&lt;remarks&gt;</c> help — when adding an alias, update both so generated help stays
        /// accurate.</para>
        /// </remarks>
        /// <param name="token">The key name to resolve (already trimmed of separators).</param>
        /// <param name="key">The resolved <see cref="HostKey"/> on success; <see cref="HostKey.None"/> otherwise.</param>
        /// <returns><see langword="true"/> when <paramref name="token"/> maps to a key.</returns>
        private static bool TryResolveKey(string token, out HostKey key)
        {
            key = HostKey.None;
            if (string.IsNullOrWhiteSpace(token)) return false;
            // Case-insensitive: upper-case once so every alias below can be a plain literal.
            string t = token.Trim().ToUpperInvariant();

            switch (t)
            {
                // ── Modifiers ────────────────────────────────────────────────────
                // A bare CTRL / ALT / SHIFT defaults to the LEFT key (what users expect for
                // a chord); the R* / RIGHT* / ALTGR aliases reach the right-hand keys.
                case "CTRL": case "CONTROL": case "LCTRL": case "LEFTCTRL": key = HostKey.LeftCtrl; return true;
                case "RCTRL": case "RIGHTCTRL": key = HostKey.RightCtrl; return true;
                case "ALT": case "LALT": case "LEFTALT": key = HostKey.LeftAlt; return true;
                case "RALT": case "RIGHTALT": case "ALTGR": key = HostKey.RightAlt; return true;
                case "SHIFT": case "LSHIFT": case "LEFTSHIFT": key = HostKey.LeftShift; return true;
                case "RSHIFT": case "RIGHTSHIFT": key = HostKey.RightShift; return true;
                case "WIN": case "LWIN": case "META": case "SUPER": key = HostKey.LWin; return true;
                case "RWIN": key = HostKey.RWin; return true;

                // ── Editing / navigation / named keys (with short aliases) ────────
                case "ESC": case "ESCAPE": key = HostKey.Escape; return true;
                case "ENTER": case "RETURN": case "CR": key = HostKey.Return; return true;
                case "TAB": key = HostKey.Tab; return true;
                case "SPACE": case "SPC": case "SPACEBAR": key = HostKey.Space; return true;
                case "DEL": case "DELETE": key = HostKey.Delete; return true;
                case "INS": case "INSERT": key = HostKey.Insert; return true;
                case "BKSP": case "BS": case "BACKSPACE": key = HostKey.Back; return true;
                case "HOME": key = HostKey.Home; return true;
                case "END": key = HostKey.End; return true;
                case "PGUP": case "PAGEUP": key = HostKey.PageUp; return true;
                case "PGDN": case "PAGEDOWN": key = HostKey.PageDown; return true;
                case "UP": key = HostKey.Up; return true;
                case "DOWN": key = HostKey.Down; return true;
                case "LEFT": key = HostKey.Left; return true;
                case "RIGHT": key = HostKey.Right; return true;
                case "BREAK": case "PAUSE": key = HostKey.Pause; return true;
                case "CAPS": case "CAPSLOCK": key = HostKey.CapsLock; return true;
                case "NUMLOCK": key = HostKey.NumLock; return true;
                case "SCROLL": case "SCROLLLOCK": key = HostKey.Scroll; return true;
                case "PRTSC": case "PRINTSCREEN": case "SYSRQ": key = HostKey.PrintScreen; return true;
            }

            // ── Single digit 0-9 → D0..D9 ────────────────────────────────────────
            // Special-cased because the enum members are named D0.. (a bare "0" is not a valid
            // enum name, and Enum.TryParse would otherwise treat "5" as the numeric enum VALUE 5).
            if (t.Length == 1 && t[0] >= '0' && t[0] <= '9')
            {
                key = (HostKey)((int)HostKey.D0 + (t[0] - '0'));
                return true;
            }

            // ── Fallback: any exact HostKey enum name ────────────────────────────
            // Covers letters A-Z, F1-F24, NumPad5, OemPlus, LeftAlt, … The extra
            // !int.TryParse guard rejects a pure-number token so a stray "5" can never be
            // coerced into the enum value 5 (HostKey.Clear) by Enum.TryParse's numeric path.
            if (Enum.TryParse(t, ignoreCase: true, out HostKey parsed)
                && !int.TryParse(t, out _)
                && parsed != HostKey.None)
            {
                key = parsed;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Decode C-style backslash escapes in a kb.queue argument. The CLI
        /// parser only handles <c>\"</c> and <c>\\</c> inside quoted
        /// strings; <c>\r</c> / <c>\n</c> / <c>\t</c> arrive here as two
        /// literal characters and need decoding so multi-line programs
        /// type correctly. An unknown <c>\x</c> passes through unchanged.
        /// </summary>
        /// <param name="text">Raw text from the CLI parser.</param>
        /// <returns>Text with escape sequences converted to their control chars.</returns>
        private static string DecodeEscapes(string text)
        {
            // Fast path — no backslash, no work to do, no allocation.
            if (text.IndexOf('\\') < 0) return text;

            StringBuilder sb = new StringBuilder(text.Length);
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
                        case '0': sb.Append('\0'); i += 2; continue;
                        default:
                            // Unknown escape — pass through verbatim so users
                            // aren't punished for clipboard text that contains
                            // stray backslashes.
                            sb.Append(c);
                            i++;
                            continue;
                    }
                }
                sb.Append(c);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Cheap heuristic: read the first 4 KB of <paramref name="path"/>
        /// and classify it as binary when either (a) a NUL byte appears
        /// (real text files don't contain NULs) or (b) more than 10% of
        /// the sampled bytes are outside the printable-ASCII + CR/LF/TAB
        /// range AND outside 0x80-0xFF (keeping extended-Latin printable
        /// chars valid). Good enough to reject ROM / .bin / .dsk files
        /// that get dropped on a machine with no specialised handler;
        /// keeps false positives on plain ASCII / UTF-8 / Latin-1 text
        /// negligible.
        /// </summary>
        /// <param name="path">Absolute path to the file to sample.</param>
        /// <returns><see langword="true"/> when the file looks binary.</returns>
        public static bool FileLooksBinary(string path)
        {
            const int SampleSize = 4096;
            byte[] buf = new byte[SampleSize];
            int read;
            try
            {
                using FileStream fs = File.OpenRead(path);
                read = fs.Read(buf, 0, buf.Length);
            }
            catch
            {
                return false;   // let the subsequent read-all-text surface the real error.
            }
            if (read == 0) return false;

            int suspicious = 0;
            for (int i = 0; i < read; i++)
            {
                byte b = buf[i];
                if (b == 0) return true;   // NULs are a dead giveaway.
                bool isPrintableAscii = b >= 0x20 && b <= 0x7E;
                bool isTextControl = b == 0x09 || b == 0x0A || b == 0x0D;
                bool isExtendedLatin = b >= 0x80;
                if (!isPrintableAscii && !isTextControl && !isExtendedLatin) suspicious++;
            }
            return suspicious * 10 > read;   // >10% suspicious → binary.
        }
    }
}
