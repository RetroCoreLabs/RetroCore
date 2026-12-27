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
    /// <c>W SWAP &lt;mem&gt;,&lt;register&gt;</c> - LINKER-B01's first-time test at
    /// B003597F: <c>w swap $0xB0048FD4,r1</c> then <c>w test r1 / if = go</c>.
    /// The microword lane read the cell (1), wrote 1 back and then 0, and W1
    /// stayed 0, so the "already initialised" branch skipped the init that
    /// stores the global pointer LINKER later dereferences (2026-09-06).
    /// ND-05.009.4 ch.10.8: the two operands exchange values.
    /// </summary>
    [TestFixture]
    public sealed class SwapRegisterOperandTests
    {
        private const uint Cell = 0x2000;

        [Test]
        public void WSwap_MemoryWithRegister_ExchangesBoth()
        {
            // 52 C4 <abs32> D0 = W SWAP <absolute>, R1
            byte[] code = { 0x52, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xD0 };
            OracleState seed = new OracleState { B = 0x3000 };
            seed.X[0] = 0x00000000;
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(Cell, 4, 0x00000001) };
            string diag = "";
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] memAfter,
                microInspect: cpu => diag = $"swapShape={cpu.Prefetch.SwapShape} redirects={cpu.Regs.OrMemRegisterRedirects} "
                    + $"memWrites={cpu.Regs.MemoryWrites} w2016={cpu.ExecCount[0x40E]} w2017={cpu.ExecCount[0x40F]} entry241={cpu.ExecCount[0xA1]}");
            TestContext.Out.WriteLine($"W1={final.X[0]:X8} mem={memAfter[0]:X8} {diag}");
            Assert.That(final.X[0], Is.EqualTo(1u), "W1 receives the old memory value");
            Assert.That(memAfter[0], Is.EqualTo(0u), "memory receives the old W1");
        }

        [Test]
        public void WSwap_RegisterNonZero_MemoryGetsIt()
        {
            byte[] code = { 0x52, 0xC4, 0x00, 0x00, 0x20, 0x00, 0xD1 };   // ..., R2
            OracleState seed = new OracleState { B = 0x3000 };
            seed.X[1] = 0x12345678;
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(Cell, 4, 0xAABBCCDD) };
            OracleState final = OracleRunner.RunMicroOnly(code, seed, mem, mem, out uint[] memAfter);
            TestContext.Out.WriteLine($"W2={final.X[1]:X8} mem={memAfter[0]:X8}");
            Assert.That(final.X[1], Is.EqualTo(0xAABBCCDDu), "W2 receives the old memory value");
            Assert.That(memAfter[0], Is.EqualTo(0x12345678u), "memory receives the old W2");
        }
    }
}
