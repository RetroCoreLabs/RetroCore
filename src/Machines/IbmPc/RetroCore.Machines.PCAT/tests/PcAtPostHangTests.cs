//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Validates that the Award 286 POST completes to the boot / "PRESS F1" anchor within a
    /// bounded instruction budget, WITH a hard disk mounted (the start-at.bat configuration).
    /// Captures port-0x80 POST codes and the last screen so a hang is diagnosable. Also runs
    /// the no-HDD case to isolate whether hard-disk detection is what stalls POST.
    /// [Explicit] — needs the staged Award 286 ROM.
    /// </summary>
    [TestFixture]
    public class PcAtPostHangTests
    {
        private const string Rom =
            @"C:\Users\ronny\OneDrive\Documents\RetroCore\Machines\PCAT\ROMs\sweep_award286.rom";
        private const string ScratchDir =
            @"C:\Users\ronny\AppData\Local\Temp\claude\E--Dev-Repos-Ronny-RetroCore-Nuget\0a31fdab-f6d4-4ab7-816a-9e99e32fd23c\scratchpad";

        private static string ReadScreen(PcAt286Machine m)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 25; row++)
            {
                for (int col = 0; col < 80; col++)
                {
                    byte ch = m.Bus.ReadMemory(0xB8000u + (uint)((row * 80 + col) * 2));
                    sb.Append(ch >= 0x20 && ch < 0x7F ? (char)ch : ' ');
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        private (bool reached, string lastPost, int instr, string screen) BootAndTrace(bool withHdd, string tag)
        {

            PcAt286Machine m = PcAtTestBios.New286(Rom);
            if (withHdd) m.MountHardDisk(0, new byte[10 * 1024 * 1024], "hd10.img");

            List<string> post = new List<string>();
            List<string> ide = new List<string>();   // ring of recent IDE task-file accesses
            int irq14Asserts = 0, irq14Deasserts = 0;
            m.IdeChannel.OnInterruptChange += asserted => { if (asserted) irq14Asserts++; else irq14Deasserts++; };
            m.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (isWrite && port == 0x80)
                {
                    string line = $"{value:X2}";
                    if (post.Count == 0 || post[post.Count - 1] != line) post.Add(line);
                }
                if ((port >= 0x1F0 && port <= 0x1F7) || port == 0x3F6)
                {
                    var s = m.Cpu80x86.Registers.State;
                    string line = $"{(isWrite ? "OUT" : "IN ")} 0x{port:X3}={value:X2} @{s.CS:X4}:{s.IP:X4}";
                    if (ide.Count == 0 || ide[ide.Count - 1] != line) ide.Add(line);
                    if (ide.Count > 60) ide.RemoveAt(0);
                }
            };

            m.Reset();
            bool reached = false;
            long instr = 0;
            const long budget = 80_000_000;
            while (instr < budget && !reached)
            {
                instr += m.Run(2_000_000);
                if (m.RunState == MachineRunState.Halted) break;
                string scr = ReadScreen(m);
                if (scr.Contains("PRESS F1") || scr.Contains("Starting") || scr.Contains("Non-System")
                    || scr.Contains("A>") || scr.Contains("Current date"))
                    reached = true;
            }

            string screen = ReadScreen(m);
            var st = m.Cpu80x86.Registers.State;
            string spin = $"CPU spinning near {st.CS:X4}:{st.IP:X4} IF={st.IF}";
            string pics = $"master {m.MasterPic.GetDebugState()}\n         slave  {m.SlavePic.GetDebugState()}";
            TestContext.Out.WriteLine($"[PostHang:{tag}] {spin}\n         {pics}");
            string lastPost = post.Count > 0 ? post[post.Count - 1] : "(none)";

            try
            {
                Directory.CreateDirectory(ScratchDir);
                File.WriteAllText(Path.Combine(ScratchDir, $"pcat-posthang-{tag}.txt"),
                    $"withHdd={withHdd} reached={reached} instr={instr} lastPost=0x{lastPost}\n" +
                    $"POST codes: {string.Join(" ", post)}\n\n" +
                    $"last IDE task-file accesses:\n{string.Join("\n", ide)}\n\nSCREEN:\n{screen}\n");
            }
            catch (IOException) { }

            TestContext.Out.WriteLine($"[PostHang:{tag}] withHdd={withHdd} reached={reached} instr={instr:N0} " +
                                      $"lastPost=0x{lastPost} posts={post.Count} IRQ14 asserts={irq14Asserts} deasserts={irq14Deasserts}");
            return (reached, lastPost, (int)instr, screen);
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM")]
        public void Post_completes_without_hdd()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");
            var r = BootAndTrace(withHdd: false, "nohdd");
            Assert.That(r.reached, Is.True, $"POST did not reach a boot anchor (no HDD); last POST=0x{r.lastPost}. See scratch pcat-posthang-nohdd.txt");
        }

        [Test]
        [Explicit("needs the staged Award 286 ROM")]
        public void Post_completes_with_hdd()
        {
            if (!File.Exists(Rom)) Assert.Ignore("Award 286 ROM not staged.");
            var r = BootAndTrace(withHdd: true, "hdd");
            Assert.That(r.reached, Is.True, $"POST did not reach a boot anchor (HDD mounted); last POST=0x{r.lastPost}. See scratch pcat-posthang-hdd.txt");
        }
    }
}
