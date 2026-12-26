//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The Model B Econet client ROM is DNFS (DFS + NET), per BeebEm's Roms.cfg — NOT ANFS
    /// (ANFS 4.x is a Master-128 ROM that de-registers itself on a Model B). When the DNFS
    /// ROM is present it loads into sideways slot 11, the OS registers it, and it responds
    /// to <c>*HELP</c> with its NFS banner. Auto-skips when the DNFS ROM is absent.
    /// </summary>
    [TestFixture]
    public class BbcNfsRomTests
    {
        private const uint RomTypeTable = 0x02A1;
        private const int NfsSlot = 11;

        [Test]
        [Timeout(60_000)]
        public void Dnfs_LoadsRegistersAndRespondsToHelp_OnModelB()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms) { Assert.Ignore("OS/BASIC ROMs absent"); return; }

            bool nfsPresent = false;
            for (int i = 0; i < m.RomReport.Count; i++)
            {
                if (string.Equals(m.RomReport[i].Slot, "nfs", StringComparison.OrdinalIgnoreCase) && m.RomReport[i].IsSatisfied)
                {
                    nfsPresent = true;
                    break;
                }
            }
            if (!nfsPresent) { Assert.Ignore("DNFS/NFS ROM not present in ROMs/"); return; }

            m.Reset();
            for (int frame = 0; frame < 120; frame++) m.Run(40_000);

            // DNFS is physically in sideways slot 11 ("DFS,NET" title).
            m.Bus.WriteMemory(0xFE30, NfsSlot);   // ROMSEL = 11
            StringBuilder title = new StringBuilder();
            for (uint a = 0x8009; a < 0x8019; a++)
            {
                byte ch = m.Bus.ReadMemory(a);
                title.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
            }
            Assert.That(title.ToString(), Does.Contain("NET"), "DNFS (DFS,NET) image loaded into sideways slot 11");

            // The OS registered it (ROM-type table) — unlike ANFS, DNFS does NOT de-register.
            Assert.That(m.Bus.ReadMemory(RomTypeTable + NfsSlot), Is.Not.EqualTo(0),
                "the OS keeps DNFS registered at $02A1+11 (it does not self-de-register like Master ANFS on a Model B)");

            // Functional: it answers *HELP (service &09) with its NFS banner.
            IMatrixKeyboardMachine kb = m;
            const string cmd = "*HELP\r";
            for (int i = 0; i < cmd.Length; i++) kb.QueueChar(cmd[i]);
            for (int frame = 0; frame < 120; frame++) m.Run(40_000);

            StringBuilder help = new StringBuilder();
            for (uint a = 0x7C00; a <= 0x7FFF; a++)
            {
                byte ch = (byte)(m.Bus.ReadMemory(a) & 0x7F);
                help.Append(ch >= 0x20 ? (char)ch : ' ');
            }
            Assert.That(help.ToString(), Does.Contain("NFS").IgnoreCase,
                "DNFS responds to *HELP — the Model B Econet client is live");
        }
    }
}
