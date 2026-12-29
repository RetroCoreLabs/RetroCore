//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RetroCore.Desktop
{
    /// <summary>
    /// Tells whether a library is on this computer.
    /// </summary>
    /// <param name="fileName">
    /// The file name, for example <c>libfontconfig.so.1</c>.
    /// </param>
    /// <returns>
    /// True when the system can load it.
    /// </returns>
    public delegate bool SystemLibraryProbe(string fileName);

    /// <summary>
    /// The Linux system libraries the window cannot open without, and what to say when one is missing.
    /// </summary>
    /// <remarks>
    /// Without this check the program stopped with an exception about <c>libSkiaSharp</c>, a file that is
    /// inside the program and not the one that is missing (seen 2026-12-29 in a Debian image without
    /// <c>libfontconfig</c>).
    /// </remarks>
    public static class MissingLibraries
    {
        // File name, and the package that holds it in Debian and Ubuntu.
        private static readonly string[] s_linux =
        {
            "libfontconfig.so.1", "libfontconfig1",
            "libX11.so.6", "libx11-6",
            "libICE.so.6", "libice6",
            "libSM.so.6", "libsm6",
        };

        /// <summary>
        /// Loads a library to see whether it is there. It stays loaded: the window needs it in a moment.
        /// </summary>
        /// <param name="fileName">
        /// The file name.
        /// </param>
        /// <returns>
        /// True when it was found.
        /// </returns>
        public static bool IsThere(string fileName) => NativeLibrary.TryLoad(fileName, out _);

        /// <summary>
        /// Names the missing libraries of a Linux computer and the command that installs them.
        /// </summary>
        /// <param name="isThere">
        /// The check for one library.
        /// </param>
        /// <returns>
        /// The sentences to show, or an empty list when nothing is missing.
        /// </returns>
        public static IReadOnlyList<string> Problems(SystemLibraryProbe isThere)
        {
            List<string> problems = new List<string>();
            string packages = string.Empty;
            for (int i = 0; i < s_linux.Length; i += 2)
            {
                if (isThere(s_linux[i])) continue;
                problems.Add("The library " + s_linux[i] + " is not on this computer. The window needs it.");
                packages += " " + s_linux[i + 1];
            }
            if (problems.Count > 0)
            {
                problems.Add("Debian and Ubuntu: sudo apt install" + packages);
                problems.Add("retrocore-cli --console runs a machine in the terminal without them.");
            }
            return problems;
        }
    }
}
