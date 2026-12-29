//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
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
                new BPUN().LoadBPUN(path);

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
    }
}
