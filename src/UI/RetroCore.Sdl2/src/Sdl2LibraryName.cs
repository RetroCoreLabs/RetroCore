//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace SDL2
{
    /// <summary>
    /// Lets the bindings find SDL2 where only the library package is installed. In a file of its own,
    /// so the binding files stay as they came. See <see cref="SystemLibrary"/>.
    /// </summary>
    internal static class Sdl2LibraryName
    {
#pragma warning disable CA2255 // It must be in place before the first native call of any program that uses the bindings.
        [ModuleInitializer]
        internal static void Init() => SystemLibrary.AlsoTry(typeof(SDL).Assembly, "SDL2", "libSDL2-2.0.so.0");
#pragma warning restore CA2255
    }
}
