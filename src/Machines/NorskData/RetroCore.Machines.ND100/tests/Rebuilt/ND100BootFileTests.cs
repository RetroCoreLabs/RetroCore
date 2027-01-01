//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.ND100.Utilities.FileLoader;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>Reading a boot file from disk.</summary>
    [TestFixture]
    public sealed class ND100BootFileTests
    {
        [Test]
        public void TheFile_IsClosedAfterReading()
        {
            string path = Path.Combine(Path.GetTempPath(), "retrocore-nd-bootfile-" + Path.GetRandomFileName() + ".bpun");
            File.WriteAllBytes(path, new byte[64]);
            try
            {
                // The virus scanner may hold a file that was just written. Wait for it here, so that
                // a file that is held below is held by the loader.
                WaitUntilNobodyHolds(path);
                new BPUN().LoadBPUN(path);

                // The scanner may come back after the loader. It lets go in a moment; a loader that keeps the
                // file does not, and then this fails after two seconds.
                // Nobody else may have it open for this to work. The open that is tried again is this
                // one: a look first and a second open after it leaves a moment for the scanner to come
                // back in between, and the look itself is an open and close the scanner may answer.
                using FileStream alone = OpenAlone(path, FileAccess.ReadWrite);
                Assert.That(alone.Length, Is.EqualTo(64));
            }
            finally
            {
                System.GC.Collect();
                System.GC.WaitForPendingFinalizers();
                File.Delete(path);
            }
        }

        private static void WaitUntilNobodyHolds(string path)
        {
            using FileStream alone = OpenAlone(path, FileAccess.Read);
        }

        /// <summary>
        /// Opens the file with nobody else allowed in. While another program holds it, the open is
        /// tried again for up to two seconds; after that the error of the last try goes on unchanged.
        /// </summary>
        private static FileStream OpenAlone(string path, FileAccess access)
        {
            System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return new FileStream(path, FileMode.Open, access, FileShare.None);
                }
                catch (IOException error) when (HeldFile.IsHeldByAnother(error) && waited.ElapsedMilliseconds < 2000)
                {
                    System.Threading.Thread.Sleep(20);
                }
            }
        }
    }
}
