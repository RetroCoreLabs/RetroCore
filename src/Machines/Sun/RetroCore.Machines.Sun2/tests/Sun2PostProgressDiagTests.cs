//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.Machines.Sun2.Tests
{
    /// <summary>
    /// How far does the boot PROM's POST actually get?
    ///
    /// <para>Baseline before the FC=3 control space existed, measured on this port: POST
    /// reached only 71 distinct PCs in <c>0xEF00E8</c>..<c>0xEF0CB4</c>, failed the IDPROM
    /// machine-type compare at <c>0xEF01D4</c>, and spun for ever in the PROM's LED-blink
    /// error loop at <c>0xEF0C42</c>. The diagnostic register read back <c>0x0000</c>,
    /// proving every <c>MOVES</c> the PROM issued had landed on flat RAM instead of a
    /// register.</para>
    ///
    /// <para>This reports the same numbers so the effect of wiring control space is
    /// visible rather than assumed.</para>
    /// </summary>
    [TestFixture]
    [Category("Diagnostic")]
    [Explicit("Investigation tools, not regression checks: they run POST to completion "
        + "(~21 million instructions each) and would add roughly nine minutes to every ordinary "
        + "run of this suite. Not [Ignore]d — they are real and still work; run one by name, e.g. "
        + "--filter ReportDiagnosticCheckpointProgress, when the machine misbehaves again.")]
    public class Sun2PostProgressDiagTests
    {
        /// <summary>
        /// The machine holds no PROM bytes of its own: fails the tests of this fixture with the
        /// standard text (which file, which folders were searched) when the Sun-2/120 boot PROM
        /// is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Sun2Machine));
        }

        [Test]
        public void ReportHowFarPostGets()
        {
            Sun2Machine machine = new Sun2Machine();
            machine.Reset();

            HashSet<uint> seen = new HashSet<uint>();
            uint low = uint.MaxValue;
            uint high = 0;

            const int Steps = 2_000_000;
            for (int i = 0; i < Steps; i++)
            {
                uint pc = (uint)machine.Cpu68010.State.PC;
                if (seen.Add(pc))
                {
                    if (pc < low) low = pc;
                    if (pc > high) high = pc;
                }

                try
                {
                    machine.Run(1);
                }
                catch (System.Exception ex)
                {
                    TestContext.Out.WriteLine("THREW at step " + i + ", PC=0x" + pc.ToString("X8")
                        + ": " + ex.GetType().Name + " " + ex.Message);
                    break;
                }
            }

            // Characterise the stall: which PCs dominate the tail? A handful of addresses taking
            // nearly all the steps is a spin loop, and the addresses name the routine.
            System.Collections.Generic.Dictionary<uint, int> tail = new System.Collections.Generic.Dictionary<uint, int>();
            for (int i = 0; i < 200_000; i++)
            {
                uint pc = (uint)machine.Cpu68010.State.PC;
                tail.TryGetValue(pc, out int n);
                tail[pc] = n + 1;
                try { machine.Run(1); }
                catch { break; }
            }

            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>> top =
                new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<uint, int>>(tail);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));

            TestContext.Out.WriteLine("tail spin: " + tail.Count + " distinct PCs over 200k steps; hottest:");
            for (int i = 0; i < top.Count && i < 8; i++)
            {
                TestContext.Out.WriteLine("   0x" + top[i].Key.ToString("X8") + "  " + top[i].Value + " hits");
            }

            // The spin loop compares a MOVES read (via SFC) against a normal read of the same
            // address and never finds them equal. Report the state that decides which spaces
            // those two reads land in.
            ref RetroCore.CPU.MC68K.CpuState st = ref machine.Cpu68010.State;
            TestContext.Out.WriteLine("SFC=" + st.SFC + "  DFC=" + st.DFC
                + "  A5=0x" + st.A5.ToString("X8")
                + "  D0=0x" + st.D0.ToString("X8")
                + "  D2=0x" + st.D2.ToString("X8")
                + "  D3=0x" + st.D3.ToString("X8"));

            // Did the PROM's PTE writes actually reach the MMU? POST writes them with MOVES.L
            // under DFC=3 to $0000 and $0800; the pagemap wrapper claims both (sel <= 3, bit 3
            // clear), so if the MMU still reads back empty the writes are being lost somewhere
            // between the wrapper and Sun2MMU.
            uint stallVa = 0x00007FFF;
            uint pte = 0;
            for (int b = 0; b < 4; b++)
            {
                pte = (pte << 8) | machine.Mmu.ReadPagemapByte(stallVa, b);
            }

            TestContext.Out.WriteLine("segmap[VA 0x7FFF] = 0x" + machine.Mmu.ReadSegmap(stallVa).ToString("X2"));
            TestContext.Out.WriteLine("pagemap[VA 0x7FFF] = 0x" + pte.ToString("X8")
                + "   (0x00000000 means the PROM's PTE writes never reached the MMU)");
            TestContext.Out.WriteLine("segmap[VA 0x0000] = 0x" + machine.Mmu.ReadSegmap(0).ToString("X2"));

            // The PTE says OBIO. Where does the MMU actually send a normal supervisor-DATA read
            // of that VA, and what does the bus return there? That is the exact read the PROM
            // compares its own image against.
            bool ok = machine.Mmu.Translate(
                stallVa,
                RetroCore.Abstractions.Cpu.AccessKind.Read,
                5,
                out uint pa, out int space, out RetroCore.Abstractions.Cpu.TranslationFault fault);

            TestContext.Out.WriteLine("MMU FC=5 VA 0x7FFF -> ok=" + ok
                + " pa=0x" + pa.ToString("X8") + " space=" + space + " fault=" + fault);
            TestContext.Out.WriteLine("   (PROM base is 0x" + 0x00EF0000.ToString("X8")
                + " in the 0xEF window; OBIO space = 1)");

            // What map did POST actually build? Reading it back needs no legacy baseline and
            // shows whether the PROM programmed a plausible layout or only touched one entry.
            TestContext.Out.WriteLine("--- page map POST built ---");
            uint[] probes = { 0x000000, 0x000800, 0x001000, 0x004000, 0x007FFF,
                              0x008000, 0x00F800, 0x010000, 0x0EF000 };
            for (int i = 0; i < probes.Length; i++)
            {
                uint va = probes[i];
                uint entry = 0;
                for (int b = 0; b < 4; b++)
                {
                    entry = (entry << 8) | machine.Mmu.ReadPagemapByte(va, b);
                }

                bool t = machine.Mmu.Translate(
                    va,
                    RetroCore.Abstractions.Cpu.AccessKind.Read,
                    5,
                    out uint ppa, out int pspace,
                    out RetroCore.Abstractions.Cpu.TranslationFault pfault);

                TestContext.Out.WriteLine("  VA 0x" + va.ToString("X6")
                    + "  seg=0x" + machine.Mmu.ReadSegmap(va).ToString("X2")
                    + "  pte=0x" + entry.ToString("X8")
                    + "  -> ok=" + t + " pa=0x" + ppa.ToString("X6") + " space=" + pspace
                    + (pfault == RetroCore.Abstractions.Cpu.TranslationFault.None
                        ? string.Empty : " fault=" + pfault));
            }

            TestContext.Out.WriteLine("distinct PCs : " + seen.Count);
            TestContext.Out.WriteLine("PC range     : 0x" + low.ToString("X8") + " .. 0x" + high.ToString("X8"));
            TestContext.Out.WriteLine("final PC     : 0x" + ((uint)machine.Cpu68010.State.PC).ToString("X8"));
            TestContext.Out.WriteLine("DIAG register: 0x" + machine.DiagRegister.Value.ToString("X4")
                + "   (0x0000 means no FC=3 write ever reached a register)");
            TestContext.Out.WriteLine("boot state   : " + machine.SystemEnable.BootState
                + "   (false means the PROM left boot state, which it only does after POST progresses)");
            TestContext.Out.WriteLine("IDPROM type  : 0x" + machine.Idprom.MachineType_Id.ToString("X2"));

            Assert.Pass("Report written to the test output.");
        }
    }
}
