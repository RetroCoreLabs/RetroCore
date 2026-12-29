//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace RetroCore.Common
{
    /// <summary>
    /// Finds a native library of the operating system that is installed under another name than the
    /// one the program's bindings ask for.
    /// </summary>
    /// <remarks>
    /// For the name "SDL2" .NET looks on Linux for <c>SDL2.so</c> and <c>libSDL2.so</c>. The library
    /// package of Debian and Ubuntu (<c>libsdl2-2.0-0</c>) holds only <c>libSDL2-2.0.so.0</c>, the
    /// name with the version; <c>libSDL2.so</c> comes with the package for programmers
    /// (<c>libsdl2-dev</c>). Measured 2026-12-29: with only the library package installed the program
    /// said that SDL2 was missing.
    /// </remarks>
    public static class SystemLibrary
    {
        /// <summary>
        /// Makes every native call of an assembly that names <paramref name="libraryName"/> try
        /// <paramref name="linuxFileName"/> too. Call it once, before the first native call.
        /// </summary>
        /// <param name="assembly">The assembly that holds the native calls.</param>
        /// <param name="libraryName">The name in its <c>DllImport</c> or <c>LibraryImport</c>.</param>
        /// <param name="linuxFileName">The name the library has in the Linux package.</param>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the assembly already has a resolver: .NET allows one.
        /// </exception>
        public static void AlsoTry(Assembly assembly, string libraryName, string linuxFileName)
        {
            NativeLibrary.SetDllImportResolver(assembly, (name, caller, searchPath) =>
            {
                // Zero hands the name back to .NET, which searches as usual and throws its own error.
                if (name != libraryName) return IntPtr.Zero;
                return TryLoad(caller, name, searchPath, linuxFileName, out IntPtr handle) ? handle : IntPtr.Zero;
            });
        }

        /// <summary>
        /// Loads a library by the usual name, or on Linux by the name with the version. The usual name
        /// comes first, so a library that lies beside the program is used before the system's.
        /// </summary>
        /// <param name="assembly">The assembly that asks.</param>
        /// <param name="libraryName">The usual name.</param>
        /// <param name="searchPath">Where to look, or null for the usual places.</param>
        /// <param name="linuxFileName">The name the library has in the Linux package.</param>
        /// <param name="handle">Gets the loaded library.</param>
        /// <returns>True when one of the names was found.</returns>
        public static bool TryLoad(Assembly assembly, string libraryName, DllImportSearchPath? searchPath, string linuxFileName, out IntPtr handle)
        {
            if (NativeLibrary.TryLoad(libraryName, assembly, searchPath, out handle)) return true;
            return OperatingSystem.IsLinux() && NativeLibrary.TryLoad(linuxFileName, assembly, searchPath, out handle);
        }
    }
}
