//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// Probe for the type-conversion grid's ->D cells (2026-09-02): BY DCONV
    /// (0xFD4D -> 000405B `ORB TYP,BY ... EX,CTF DOUBLE JMP 2772`, then the
    /// two collect words 002772B/002773B) delivered A2 = 0 for +127 while the
    /// functional gives 0x41FF0000. Prints the microword path, the FPU result
    /// registers, the two collect words as decoded, and EVERY write to the AM
    /// register bank (via <see cref="Prefetch500.RegisterWriteTrace"/>), so the
    /// reason is read, not guessed.
    /// </summary>
    [TestFixture]
    public class ConvertToDoubleProbeTests
    {
        /// <summary>BY DCONV +127 into D2, micro alone, with the CS path, the FPU
        /// state, the decoded collect words and the AM write trail.</summary>
        [Test]
        public void Probe_ByDconv_Path()
        {
            OracleState s = new OracleState { L = 0x00051111, B = 0x6000, R = 0x6800 };
            s.X[0] = 0x7F;
            s.A[1] = 0x55555555;
            s.E[1] = 0x55555555;
            string fpu = "";
            string path = "";
            System.Text.StringBuilder writes = new System.Text.StringBuilder();
            Prefetch500.RegisterWriteTrace = m => writes.Append(m).Append('\n');
            OracleState r;
            try
            {
                r = OracleRunner.RunMicroOnly(new byte[] { 0xFD, 0x4D, 0xD0, 0xD1 }, s, null, null, out _,
                    microInspect: cpu =>
                    {
                        fpu = $"Fpu.Result=0x{cpu.Regs.Fpu.Result:X8} ResultLeast=0x{cpu.Regs.Fpu.ResultLeast:X8} Am[1]=0x{cpu.Regs.Am[1]:X8} Al[1]=0x{cpu.Regs.Al[1]:X8}";
                        for (int a = 0x5FA; a <= 0x5FB; a++)
                        {
                            Microword w = cpu.Cache.Words[a];
                            fpu += $"\n  {System.Convert.ToString(a, 8)}B: BSelect=0x{w.BSelect:X} OrD={w.OrD} OrMem={w.OrMem} Typ={w.Typ} MemWr={w.MemWr} ExUnit={w.ExUnit} XRes={w.XRes} AaCtl={w.AaCtl}";
                        }
                        ushort[] ring = cpu.CsRing();
                        System.Text.StringBuilder sb = new System.Text.StringBuilder();
                        for (int i = 0; i < ring.Length; i++)
                        {
                            sb.Append(System.Convert.ToString(ring[i], 8)).Append(' ');
                        }
                        path = sb.ToString();
                    },
                    budgetOverride: 512);
            }
            finally
            {
                Prefetch500.RegisterWriteTrace = null;
            }
            TestContext.Out.WriteLine("CS path: " + path);
            TestContext.Out.WriteLine(fpu);
            TestContext.Out.WriteLine("AM writes:\n" + writes);
            TestContext.Out.WriteLine($"result A2=0x{r.A[1]:X8} E2=0x{r.E[1]:X8}");
            Assert.That(r.A[1], Is.EqualTo(0x41FF0000u), "BY DCONV +127 -> D2 most = 127.0");
            Assert.That(r.E[1], Is.EqualTo(0u), "BY DCONV +127 -> D2 least = 0");
        }
    }
}
