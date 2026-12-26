//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using SDL2;

namespace RetroCore.Tools.GraphicsMachineRunner
{
    /// <summary>
    /// Isolated helper that decodes the UTF-8 payload of an <c>SDL_TextInputEvent</c>
    /// into a single Unicode codepoint. SDL stores the typed characters in a
    /// <c>fixed byte[32]</c> inline buffer, which requires an <c>unsafe</c>
    /// context to read — confined to this one method so the rest of the
    /// runner stays fully managed.
    /// </summary>
    internal static class SdlTextInput
    {
        /// <summary>
        /// Decode the first Unicode codepoint from <paramref name="ev"/>.
        /// Returns <c>0</c> when the buffer is empty, negative on malformed
        /// UTF-8. 4-byte (supplementary-plane) sequences are clamped to
        /// <c>0x10000</c> so the caller can drop them with a single bounds
        /// check — no retro machine needs them.
        /// </summary>
        public static int DecodeFirstCodepoint(ref SDL.SDL_TextInputEvent ev)
        {
            unsafe
            {
                fixed (byte* p = ev.text)
                {
                    int b0 = p[0];
                    if (b0 == 0) return 0;
                    if (b0 < 0x80) return b0;
                    if ((b0 & 0xE0) == 0xC0 && p[1] != 0)
                    {
                        return ((b0 & 0x1F) << 6) | (p[1] & 0x3F);
                    }
                    if ((b0 & 0xF0) == 0xE0 && p[1] != 0 && p[2] != 0)
                    {
                        return ((b0 & 0x0F) << 12) | ((p[1] & 0x3F) << 6) | (p[2] & 0x3F);
                    }
                    // 4-byte sequence — out of our range; clamp so caller drops it.
                    return 0x10000;
                }
            }
        }
    }
}
