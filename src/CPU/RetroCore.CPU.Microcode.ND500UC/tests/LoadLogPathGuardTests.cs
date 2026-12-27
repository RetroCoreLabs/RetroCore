//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Trace facility, Piece 1: the load log must never SILENTLY clobber an earlier capture on the
    /// same path. Two arming sites (the LOADLOG_EARLY arm and the PLACE-DOMAIN arm) default to the
    /// same ND500UC_LOADLOG path, and the second open with append:false used to truncate the first
    /// with no trace - a whole session's earlier evidence came back byte-identical to the late one.
    /// StartLoadLog now moves the earlier file aside to "&lt;name&gt;.NN&lt;ext&gt;" and keeps the
    /// REQUESTED path for the newest capture, so the harness that reads back ND500UC_LOADLOG still
    /// finds the latest there. See memory one-log-path-two-writers.
    /// </summary>
    [TestFixture]
    public sealed class LoadLogPathGuardTests
    {
        [Test]
        public void ReArmOnSamePath_PreservesEarlierCapture_AndKeepsLatestAtRequestedPath()
        {
            // A per-test unique path so a repeated collision counter does not carry across runs.
            string path = Path.Combine(Path.GetTempPath(),
                "nd500uc-loadlog-guard-" + System.Guid.NewGuid().ToString("N") + ".txt");
            string preserved = Path.Combine(
                Path.GetDirectoryName(path)!,
                Path.GetFileNameWithoutExtension(path) + ".2" + Path.GetExtension(path));

            try
            {
                CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());

                // First arm: opens the path fresh, no collision.
                cpu.StartLoadLog(path);
                Assert.That(cpu.LastLoadLogPreservedPath, Is.Null, "first arm must not collide");
                cpu.StopLoadLog();
                Assert.That(File.Exists(path), Is.True, "first capture must exist on disk");

                // Second arm on the SAME path: the earlier file must be preserved, not truncated,
                // and the requested path must still be the newest capture.
                cpu.StartLoadLog(path);
                Assert.That(cpu.LastLoadLogPreservedPath, Is.EqualTo(preserved),
                    "the earlier capture must be moved aside to the .2 suffix");
                Assert.That(File.Exists(preserved), Is.True, "the preserved earlier capture must exist");
                cpu.StopLoadLog();
                Assert.That(File.Exists(path), Is.True, "the requested path must hold the latest capture");

                // The latest capture names where the earlier one went, so it is never a mystery.
                string latest = File.ReadAllText(path);
                Assert.That(latest, Does.Contain(preserved),
                    "the latest capture's header must point at the preserved earlier file");
            }
            finally
            {
                // Best-effort cleanup of both files.
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                try { if (File.Exists(preserved)) File.Delete(preserved); } catch { }
            }
        }
    }
}
