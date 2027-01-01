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
                WaitUntilNobodyHolds(path);
                // Nobody else may have it open for this to work.
                using FileStream alone = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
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
            System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    using FileStream alone = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
                    return;
                }
                catch (IOException error) when (HeldFile.IsHeldByAnother(error) && waited.ElapsedMilliseconds < 2000)
                {
                    System.Threading.Thread.Sleep(20);
                }
            }
        }
    }
}
