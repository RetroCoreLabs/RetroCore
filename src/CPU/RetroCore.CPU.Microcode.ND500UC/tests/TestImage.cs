//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Shared access to the real CONT-STORE-10611 control-store image, read from the test data
    /// folder (area Nd500Microcode; byte-identical to the NDMicroAsm round-trip source).
    /// </summary>
    public static class TestImage
    {
        /// <summary>
        /// Full path to the PACKED18 image in the test data folder; fails the test when it is not there.
        /// </summary>
        public static string Path =>
            RetroCore.Testing.TestDataFiles.Require("Nd500Microcode", "CONT-STORE-10611.DATA");

        /// <summary>
        /// Loads a fresh control store from the image (fresh per call - tests mutate
        /// engine state, never share stores).
        /// </summary>
        /// <returns>
        /// The loaded control store.
        /// </returns>
        public static ControlStore LoadStore()
        {
            ControlStore cs = new ControlStore();
            cs.LoadImage(Path);
            return cs;
        }
    }
}
