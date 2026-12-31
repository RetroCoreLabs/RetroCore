//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.InteropServices;
using System.Text;
using SDL3;

namespace RetroCore.Tools.GraphicsMachineRunner
{
    /// <summary>
    /// Reads the first character of an SDL text event, which holds the typed text as UTF-8.
    /// </summary>
    internal static class SdlTextInput
    {
        /// <summary>
        /// Decode the first Unicode codepoint from <paramref name="ev"/>.
        /// Returns <c>0</c> when there is no text. Malformed UTF-8 gives U+FFFD.
        /// Supplementary-plane characters come back as they are, above
        /// <c>0xFFFF</c>, so the caller can drop them with a single bounds
        /// check — no retro machine needs them.
        /// </summary>
        public static int DecodeFirstCodepoint(in SDL.TextInputEvent ev)
        {
            string text = Marshal.PtrToStringUTF8(ev.Text) ?? string.Empty;
            if (text.Length == 0) return 0;
            Rune.DecodeFromUtf16(text, out Rune first, out _);
            return first.Value;
        }
    }
}
