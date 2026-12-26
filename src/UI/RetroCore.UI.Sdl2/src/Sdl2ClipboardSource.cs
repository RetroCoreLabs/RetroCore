//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Abstractions;
using SDL2;

namespace RetroCore.UI.Sdl2
{
    /// <summary>
    /// SDL-backed implementation of <see cref="IClipboardSource"/>.
    /// Wraps <c>SDL_HasClipboardText</c> / <c>SDL_GetClipboardText</c> /
    /// <c>SDL_SetClipboardText</c>. Stateless — a single instance can
    /// be registered in the host's service container and shared by
    /// every command module that needs clipboard access.
    /// </summary>
    /// <remarks>
    /// SDL's <c>SDL_GetClipboardText</c> returns a non-null UTF-8 string
    /// even when the clipboard is empty (it returns <c>""</c>); we keep
    /// that behaviour to match the interface contract. Errors from the
    /// SDL layer surface as empty strings — callers consult
    /// <see cref="HasText"/> first when they care about the distinction.
    /// </remarks>
    public sealed class Sdl2ClipboardSource : IClipboardSource
    {
        /// <inheritdoc/>
        public bool HasText => SDL.SDL_HasClipboardText() == SDL.SDL_bool.SDL_TRUE;

        /// <inheritdoc/>
        public string GetText()
        {
            string? text = SDL.SDL_GetClipboardText();
            return text ?? string.Empty;
        }

        /// <inheritdoc/>
        public void SetText(string text)
        {
            if (text == null) text = string.Empty;
            SDL.SDL_SetClipboardText(text);
        }
    }
}
