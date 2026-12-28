//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// A media folder of its own for one test, holding only the ROMs the test names, so that what
    /// else is in the user's data folder does not change the test.
    /// </summary>
    internal sealed class Sun4mMediaFolder : IDisposable
    {
        /// <summary>
        /// Makes the folder and copies boot PROMs into it from the Sun-4m data folder. A missing
        /// one fails the test.
        /// </summary>
        /// <param name="bootProms">File names in the Sun-4m ROMs folder.</param>
        public Sun4mMediaFolder(params string[] bootProms)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sun4m-media-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "ROMs"));
            for (int i = 0; i < bootProms.Length; i++)
            {
                Copy("Sun4m", bootProms[i]);
            }
        }

        /// <summary>The media folder, which holds the ROMs folder.</summary>
        public string Path { get; }

        /// <summary>
        /// Copies a ROM from the data folder of a Sun machine.
        /// </summary>
        /// <param name="machineFolder">The machine's folder name: Sun4m or Sun4c.</param>
        /// <param name="file">The ROM's file name.</param>
        public void Copy(string machineFolder, string file)
        {
            string source = System.IO.Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.ResolveUserDataRoot(), "Machines", machineFolder, "ROMs", file);
            Assert.That(File.Exists(source), Is.True, $"{file} not in the data folder: {source}");
            File.Copy(source, System.IO.Path.Combine(Path, "ROMs", file));
        }

        /// <summary>
        /// Writes a made-up ROM.
        /// </summary>
        /// <param name="file">The file name.</param>
        /// <param name="image">The contents.</param>
        public void Write(string file, byte[] image) => File.WriteAllBytes(System.IO.Path.Combine(Path, "ROMs", file), image);

        /// <summary>Removes the folder.</summary>
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
