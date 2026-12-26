//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// Regression: reading the disc catalogue (<c>*CAT</c>) must still work AFTER a
    /// reset / power-cycle, not just on the first boot. The WD1770 schedules its /DRQ on
    /// a monotonic emulated-ns clock; if a reset rewinds that clock the next DRQ never
    /// comes due and DFS hangs forever.
    /// </summary>
    [TestFixture]
    public class BbcResetFloppyTests
    {
        private static string ExilePath() => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RetroCore", "Machines", "BBCMicro", "Media", "Disks", "Disc040-ExileR.ssd");

        private static bool TryBootWithDisc(out BBCMicroMachine m)
        {
            m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return false; }
            string path = ExilePath();
            if (!File.Exists(path)) { Assert.Ignore("Exile disc not present"); return false; }

            byte[]? dfs = null;
            for (int i = 0; i < m.RomReport.Count; i++)
                if (string.Equals(m.RomReport[i].Slot, "dfs", StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied)
                    dfs = m.RomReport[i].Data;
            bool modelBDfs = false;
            if (dfs != null)
                for (int i = 0; i < dfs.Length - 1; i++)
                    if (dfs[i] == 0x84 && dfs[i + 1] == 0xFE) { modelBDfs = true; break; }
            if (!modelBDfs) { Assert.Ignore("Model B 1770 DFS not present"); return false; }

            m.Reset();
            Assert.That(m.MountDisk(0, Path.GetFileName(path), File.ReadAllBytes(path)), Is.True);
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);
            return true;
        }

        private static bool StarCatShowsExile(BBCMicroMachine m)
        {
            IMatrixKeyboardMachine kb = m;
            const string Cmd = "*DISC\r*CAT\r";
            for (int i = 0; i < Cmd.Length; i++) kb.QueueChar(Cmd[i]);

            for (int frame = 0; frame < 400; frame++)
            {
                m.Run(40_000);
                if (ScanMode7Text(m).Contains("EXILE")) return true;
            }
            return false;
        }

        [Test]
        [Timeout(120_000)]
        public void StarCat_StillWorks_AfterColdReset()
        {
            if (!TryBootWithDisc(out BBCMicroMachine m)) return;

            Assert.That(StarCatShowsExile(m), Is.True, "*CAT must read the catalogue on the first boot");

            // Power-cycle (the host "power cycle" / CTRL-BREAK path).
            m.ColdReset();
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);

            Assert.That(StarCatShowsExile(m), Is.True, "*CAT must STILL read the catalogue after a power-cycle");
        }

        [Test]
        [Timeout(120_000)]
        public void StarCat_StillWorks_AfterSoftBreak()
        {
            if (!TryBootWithDisc(out BBCMicroMachine m)) return;

            Assert.That(StarCatShowsExile(m), Is.True, "*CAT must read the catalogue on the first boot");

            IInputMachine input = m;
            input.KeyDown(HostKey.Pause);   // plain BREAK (soft)
            input.KeyUp(HostKey.Pause);
            for (int frame = 0; frame < 60; frame++) m.Run(40_000);

            Assert.That(StarCatShowsExile(m), Is.True, "*CAT must STILL read the catalogue after a soft BREAK");
        }

        private static string ScanMode7Text(BBCMicroMachine m)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (uint addr = 0x7C00; addr <= 0x7FFF; addr++)
            {
                byte code = (byte)(m.Bus.ReadMemory(addr) & 0x7F);
                sb.Append(code >= 0x20 ? (char)code : ' ');
            }
            return sb.ToString();
        }
    }
}
