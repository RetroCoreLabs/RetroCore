//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Tools.GraphicsMachineRunner
{
    /// <summary>
    /// Turns the key number of SDL2 into that of SDL3. This program's window is an SDL2 window; the
    /// key table it shares with retrocore-cli (<c>Sdl2KeyTranslation</c>) takes SDL3 keys.
    /// </summary>
    internal static class Sdl2KeyNumbers
    {
        /// <summary>
        /// The SDL3 key of an SDL2 key.
        /// </summary>
        /// <remarks>
        /// SDL3 kept the number of every key in the table, compared key by key in the two bindings.
        /// <c>Sdl2KeyNumbersTests</c> holds that: a key whose number changes needs a row of its own here.
        /// </remarks>
        /// <param name="key">SDL2 keycode from <c>e.key.keysym.sym</c>.</param>
        /// <returns>The same key as SDL3 numbers it.</returns>
        public static global::SDL3.SDL.Keycode ToSdl3(global::SDL2.SDL.SDL_Keycode key)
        {
            return (global::SDL3.SDL.Keycode)(uint)key;
        }
    }
}
