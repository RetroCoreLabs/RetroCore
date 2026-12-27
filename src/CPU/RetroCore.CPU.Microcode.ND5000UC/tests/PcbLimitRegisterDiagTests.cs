//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Reports which PCB field each IDU limit register is actually loaded from.
    /// </summary>
    /// <remarks>
    /// <para><b>The question (#51)</b></para>
    /// <c>Registers.IduLl</c> and <c>Registers.IduHl</c> are plain storage behind the
    /// <c>A,IDU,LL</c> / <c>A,IDU,HL</c> microword selectors, and <see cref="MmsUnit"/>
    /// SEPARATELY declares <c>PcbLowLimitOffset</c> (DPA+0x40), <c>PcbHighLimitOffset</c>
    /// (DPA+0x44) and <c>PcbTopOfStackOffset</c> (DPA+0x3C). Nothing in the engine wires the two
    /// together, so "are the IDU registers really HL/LL?" was open.
    ///
    /// <para><b>What the microcode says, and why it is not enough on its own</b></para>
    /// A raw-word decode of TRAPSET0 (<c>0o15060</c>..<c>0o15071</c> per MICRO-5800-B30.LABE)
    /// reads three PCB bytes and then writes two IDU registers:
    ///  - <c>015062</c> reads MARG <c>0x44</c> into SC4, <c>015065</c> writes SC4 to <c>D,IDU,LL</c>.
    ///  - <c>015063</c> reads MARG <c>0x3C</c> into SC5, <c>015066</c> writes SC5 to <c>D,IDU,HL</c>.
    ///  - <c>015061</c> reads MARG <c>0x40</c> into SC14 (no IDU register here).
    /// Taken literally that CROSSES the names MmsUnit uses. But a static read has to get the
    /// addressing convention exactly right (AA,DISP + AB,MARG, and the ORCON offset rule that does
    /// NOT apply here because OR_ENABLE is 0), and this document's history is largely a record of
    /// conventions applied wrongly. So the mapping is settled by EXECUTION instead: seed three
    /// distinct self-identifying values, run the context load, and read the registers back.
    ///
    /// <para><b>Reports, does not assert the mapping</b></para>
    /// Asserting a mapping here would bake in whichever answer the engine currently gives, which is
    /// the thing under question. It asserts only that the context load ran.
    /// </remarks>
    [TestFixture]
    public class PcbLimitRegisterDiagTests
    {
        /// <summary>Marks a PCB byte offset so the value that lands in a register names its source.</summary>
        private static uint Seed(uint pcbOffset) => 0xAA0000u | pcbOffset;

        [Test]
        public void ReportWhichPcbFieldFeedsEachIduLimitRegister()
        {
            Nd5000StartHarness h = Nd5000StartHarness.BuildStartMessage();

            // Seed a WINDOW around the three candidate fields, each value naming its own offset.
            // A window rather than three pokes: if the loader reads an offset I did not predict,
            // the value that appears still says which byte it came from.
            for (uint off = 0x30; off <= 0x50; off += 4)
            {
                h.Memory.Write(h.PcbBase + off, 4, Seed(off));
            }

            CpuND5000UC cpu = h.Run(3000);

            TestContext.Out.WriteLine($"PCB base = 0x{h.PcbBase:X4}; seeds are 0xAA00nn where nn = byte offset.");
            TestContext.Out.WriteLine($"    IduLl   = 0x{cpu.Regs.IduLl:X8}");
            TestContext.Out.WriteLine($"    IduHl   = 0x{cpu.Regs.IduHl:X8}");
            TestContext.Out.WriteLine($"    IduLimc = 0x{cpu.Regs.IduLimc:X8}");
            TestContext.Out.WriteLine($"    IduTe   = 0x{cpu.Regs.IduTe:X8}");
            TestContext.Out.WriteLine($"    IduSts  = 0x{cpu.Regs.IduSts:X8}");
            TestContext.Out.WriteLine(
                "MmsUnit names: 0x3C = pcb_tos, 0x40 = pcb_ll, 0x44 = pcb_hl."
                + " Whichever seed appears in which register IS the mapping.");

            Assert.That(cpu.Regs.P, Is.Not.EqualTo(0u), "the context load must have run");
        }
    }
}
