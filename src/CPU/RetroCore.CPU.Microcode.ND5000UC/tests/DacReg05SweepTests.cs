//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Every B30 word that writes destination 229 (D,DAC,REG05), with its label, sources, address
    /// action and the words after it - the evidence for what that DAC register IS.
    /// </summary>
    /// <remarks>
    /// B31 cause 3 (ND5000UC BUGS.md, 2026-09-27): CPU-STAT's trap handler `entt $0xDC,$0x300`
    /// builds its frame at THA+256 (0x08001728) but the microword CPU never moves B there, so
    /// the `call` after it frames at old-B+0x18 and `rett` reads the trap frame at old-B+20 and
    /// resumes at P=0x000001A4. The functional ENTT (ND-05.009.4 section 13.10) commits
    /// B := THA+256. The only DAC write in the traced ENTT path is ENTT_STARTE+10 (0o14155):
    /// <c>A,BM00 B,X1 D,DAC,REG05</c> in the same tick as an ADACT that latches EA0 := 0x08001728.
    /// OperandRouter treats D,DAC,REG05 as a plain latch "[D]" that nothing reads. This sweep is
    /// the carve: which words write REG05, what their address unit was doing, and what follows.
    /// </remarks>
    [TestFixture]
    public class DacReg05SweepTests
    {
        private static Dictionary<int, string> LoadLabelsByAddress(string path)
        {
            var d = new Dictionary<int, string>();
            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int sp = line.IndexOf(' ');
                if (sp <= 0) continue;
                string name = line.Substring(0, sp);
                int star = line.IndexOf('*', sp);
                if (star < 0) continue;
                int start = star - 1;
                while (start > sp && line[start] >= '0' && line[start] <= '7') start--;
                string oct = line.Substring(start + 1, star - start - 1);
                if (oct.Length == 0) continue;
                int a = Convert.ToInt32(oct, 8);
                if (!d.ContainsKey(a)) d[a] = name;
            }
            return d;
        }

        private static string Nearest(Dictionary<int, string> labels, int a)
        {
            for (int k = 0; k < 64; k++)
            {
                if (labels.TryGetValue(a - k, out string? n)) return k == 0 ? n : $"{n}+{k}";
            }
            return "?";
        }

        private static string Render(Microword w)
        {
            string A = MicroMnemonics.TryLookup("A", w.AOp, out string a) ? a : $"A={w.AOp}";
            string B = MicroMnemonics.TryLookup("B", w.BOp, out string b) ? b : $"B={w.BOp}";
            string D = MicroMnemonics.TryLookup("D", w.Dest, out string dd) ? dd : $"D={w.Dest}";
            return $"{A} {B} {D} ADACT={w.Adact} AA={w.Aa} AB={w.Ab} SCAL={w.Scal} EASAVE={w.EaSave} MEMOP={w.MemOp} ORCON=0x{w.Orcon:X2} MARG=0x{w.Marg:X2} SEQ={w.SeqTrueType}/{w.SeqFalseType} TBC={w.Tbc}";
        }

        [Test]
        public void EveryWriterOfDacReg05_WithItsNeighbours()
        {
            string dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "MC");
            ControlStore cs = new ControlStore();
            cs.LoadImage(Path.Combine(dir, "MICRO-5800-B30.DATA"));
            Dictionary<int, string> labels = LoadLabelsByAddress(Path.Combine(dir, "MICRO-5800-B30.LABE"));

            int count = 0;
            for (int a = 0; a < ControlStore.WordCount; a++)
            {
                Microword w = new Microword(cs.Hi[a], cs.Lo[a]);
                if (w.Dest != 229) continue;
                count++;
                TestContext.Out.WriteLine($"@{Convert.ToString(a, 8).PadLeft(6, '0')} {Nearest(labels, a)}: {Render(w)}");
                for (int k = 1; k <= 3 && a + k < ControlStore.WordCount; k++)
                {
                    Microword n = new Microword(cs.Hi[a + k], cs.Lo[a + k]);
                    TestContext.Out.WriteLine($"    +{k} @{Convert.ToString(a + k, 8).PadLeft(6, '0')} {Nearest(labels, a + k)}: {Render(n)}");
                }
            }
            TestContext.Out.WriteLine($"D,DAC,REG05 writers in the B30 image: {count}");
            Assert.That(count, Is.GreaterThan(0), "the traced ENTT path executed one, so the image has at least one");
        }
    }
}
