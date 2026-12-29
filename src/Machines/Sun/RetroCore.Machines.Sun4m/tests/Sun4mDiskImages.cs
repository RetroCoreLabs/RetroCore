//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The SunOS disk images of the Sun-4m; <see cref="SunDiskImages"/> says where they are kept and
    /// that a test mounts only copies.
    /// </summary>
    internal static class Sun4mDiskImages
    {
        /// <summary>
        /// SunOS 4.1.4 on the LX, configured, saved while it was running: a boot repairs it.
        /// </summary>
        public const string LxConfigured = "LX_SunOS-4-1-4_configured.img";

        /// <summary>
        /// The same SunOS, halted by root: a boot finds nothing to repair.
        /// </summary>
        public const string LxClean = "LX_SunOS-4-1-4_clean.img";

        /// <summary>
        /// SunOS 4.1.4 with SunView, halted by root.
        /// </summary>
        public const string LxSunView = "SunOS-4-1-4_sunview.img";

        /// <summary>
        /// The folder the images are kept in, whether it is there or not.
        /// </summary>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string Folder() => SunDiskImages.Folder(typeof(Sun4mLxMachine));

        /// <summary>
        /// Gives the full path of a kept image, and fails the test when it is not there.
        /// </summary>
        /// <param name="fileName">
        /// The image's file name.
        /// </param>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string Require(string fileName) => SunDiskImages.Require(typeof(Sun4mLxMachine), fileName);
    }
}
