//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Host-supplied clipboard access. Lets cross-host command modules
    /// (the <c>kb.paste</c> family in <c>Cli.BuiltInCommands</c>, future
    /// editor-style commands) read and write the system clipboard
    /// without binding to a specific UI toolkit. Each host implements
    /// the interface in its own way:
    /// <list type="bullet">
    ///   <item><description>SDL3 host — wraps <c>SDL_GetClipboardText</c> / <c>SDL_SetClipboardText</c>.</description></item>
    ///   <item><description>Avalonia host — wraps <c>Application.Current.Clipboard</c>.</description></item>
    ///   <item><description>Console host — usually a no-op, returning <see langword="false"/> from <see cref="HasText"/>.</description></item>
    /// </list>
    /// </summary>
    /// <remarks>
    /// <para>
    /// Sync-only by design — every retro use case (paste a BASIC line,
    /// copy a register dump) is short and fits a synchronous call.
    /// Returning <see langword="async"/> would force every consumer to
    /// thread <c>Task</c> plumbing through commands that complete in
    /// microseconds.
    /// </para>
    /// <para>
    /// Text-only by design. Hosts that need image / multi-format
    /// clipboard can add a separate <c>IRichClipboardSource</c> later;
    /// retro emulation never needs more than text.
    /// </para>
    /// <para>
    /// Exception-free in the happy path. Implementations return
    /// <see langword="false"/> from <see cref="HasText"/> on missing /
    /// error and <see cref="GetText"/> returns <see cref="string.Empty"/>
    /// on miss. This matches SDL's behaviour and avoids forcing every
    /// caller to wrap clipboard access in <c>try</c>/<c>catch</c>.
    /// </para>
    /// </remarks>
    public interface IClipboardSource
    {
        /// <summary><see langword="true"/> when text is currently available on the clipboard.</summary>
        bool HasText { get; }

        /// <summary>Read the current clipboard text. Returns <see cref="string.Empty"/> when the clipboard is empty or unavailable.</summary>
        /// <returns>The clipboard text, or empty string on miss.</returns>
        string GetText();

        /// <summary>Write <paramref name="text"/> to the clipboard. Implementations may choose to no-op on failure rather than throw.</summary>
        /// <param name="text">Text to write.</param>
        void SetText(string text);
    }
}
