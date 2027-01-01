//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading.Tasks;

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests
{
    /// <summary>A listing that reaches the top of the address space ends there.</summary>
    [TestFixture]
    public class DisassemblyAtTheTopTests
    {
        /// <summary>
        /// After the last address comes address 0, which is below any end address: the listing went round and round,
        /// and a debugger that looked at a machine standing near the top hung the program.
        /// </summary>
        [Test]
        public void AListingOverTheTop_Ends()
        {
            CpuRiscV cpu = new CpuRiscV(new TestBus(0x10000), CpuLevel.RV32I_MAFD_None);
            Task<Dictionary<uint, string>> lines = Task.Run(() => cpu.DebuggerDisassembler!.Disassemble(0xFFFFFFF0u, uint.MaxValue));
            Assert.That(lines.Wait(10000), Is.True, "it does not end");
            Assert.That(lines.Result, Is.Not.Empty);
            foreach (uint address in lines.Result.Keys) Assert.That(address, Is.GreaterThanOrEqualTo(0xFFFFFFF0u));
        }
    }
}
