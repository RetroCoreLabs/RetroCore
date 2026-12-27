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
    /// <c>A1 =: &lt;absolute&gt;</c> (opcode 0x28, entry 000012B) - LINKER-B01's
    /// B0041C09 `28 C4 B004DB90` and CAT-CAT5's stop both sat on word 000012B
    /// with the engine parked: the activate handler caught an engine
    /// exception there and every later activate re-ran the same word once
    /// (2026-09-06). This runs that instruction on the bench.
    /// </summary>
    [TestFixture]
    public sealed class FloatStoreAbsoluteTests
    {
        [Test]
        public void A1StoreAbsolute_RunsAndWritesTheFloat()
        {
            byte[] code = { 0x28, 0xC4, 0x00, 0x00, 0x20, 0x00 };
            OracleState seed = new OracleState { B = 0x3000 };
            seed.A[0] = 0x40800000;                         // some float bits in A1
            OracleRunner.MemCell[] mem = { new OracleRunner.MemCell(0x2000, 4, 0) };
            string err = "";
            OracleState final = new OracleState();
            uint[] memAfter = System.Array.Empty<uint>();
            try
            {
                final = OracleRunner.RunMicroOnly(code, seed, mem, mem, out memAfter);
            }
            catch (System.Exception ex)
            {
                err = ex.GetType().Name + ": " + ex.Message;
            }
            TestContext.Out.WriteLine(err.Length > 0 ? "THREW " + err : $"mem=0x{memAfter[0]:X8}");
            Assert.That(err, Is.Empty, "the F store must execute, not throw");
            Assert.That(memAfter[0], Is.EqualTo(0x40800000u), "memory receives A1");
        }
    }
}
