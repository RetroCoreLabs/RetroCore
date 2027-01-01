//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Threading.Tasks;

using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests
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
            // MOV AL, 0xB0, two bytes each: the last one ends at the top, and the next address is 0.
            TestBus bus = new TestBus();
            System.Array.Fill(bus.Memory, (byte)0xB0);
            Cpu8086 cpu = new Cpu8086(bus, CpuLevel.Intel80386);
            Task<Dictionary<uint, string>> lines = Task.Run(() => cpu.DebuggerDisassembler!.Disassemble(0xFFFFFFF0u, uint.MaxValue));
            Assert.That(lines.Wait(10000), Is.True, "it does not end");
            Assert.That(lines.Result, Is.Not.Empty);
            foreach (uint address in lines.Result.Keys) Assert.That(address, Is.GreaterThanOrEqualTo(0xFFFFFFF0u));
        }
    }
}
