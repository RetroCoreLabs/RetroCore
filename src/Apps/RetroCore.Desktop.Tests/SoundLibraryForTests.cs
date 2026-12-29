//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.Desktop.Audio;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Loads the sound library before the first test, from this test program's own output folder.
    /// </summary>
    /// <remarks>
    /// The first PortAudio call of the process unpacks the library into the cache folder of the data
    /// root. Any test that starts a machine with sound makes that call, and most run on the user's own
    /// data root, so the file landed there. Once loaded it stays loaded for the whole process.
    /// </remarks>
    [SetUpFixture]
    public sealed class SoundLibraryForTests
    {
        /// <summary>The data root the library is unpacked under.</summary>
        internal static string Root => Path.Combine(AppContext.BaseDirectory, "SoundLibrary");

        /// <summary>Unpack and load the library.</summary>
        [OneTimeSetUp]
        public void LoadFromTheOutputFolder()
        {
            // The binding itself used to unpack here; PortAudioLibraryTests checks that it does not.
            File.Delete(Path.Combine(AppContext.BaseDirectory, "libportaudio.so"));
            using RetroCorePaths.FoldersScope folders = RetroCorePaths.UseFoldersUntilDisposed(Root, Root);
            PortAudioLibrary.Prepare();
            try
            {
                _ = PortAudioSharp.PortAudio.Version;
            }
            catch (DllNotFoundException ex)
            {
                // A computer without a sound library runs the other tests all the same.
                TestContext.Progress.WriteLine("No sound library: " + ex.Message);
            }
        }
    }
}
