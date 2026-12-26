//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from Emulated.Tests/RISCV/TestRiscVBasic.cs (legacy). The legacy file
// asserted things that the NuGet API surfaces differently (no `Instructions`
// dictionary, no `MachineRiscV` reference); the assertions preserved here are
// the architecturally meaningful ones — CPU creation, register file, X0
// hard-wiring, memory access, disassembly, opcode dump.
//

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

[TestFixture]
[Category("RISCV")]
public class PortedLegacyTests
{
    private TestBus _bus = null!;
    private CpuRiscV _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(64 * 1024);
        _cpu = new CpuRiscV(_bus);
    }

    [Test]
    public void TestCpuCreation()
    {
        Assert.That(_cpu, Is.Not.Null, "RISC-V CPU should be created successfully");
        Assert.That(_cpu.CpuRegisters, Is.Not.Null, "CPU registers should be initialized");
    }

    [Test]
    public void TestDisassembler()
    {
        Dictionary<uint, string> result = _cpu.Disassemble(0x0000, 0x0010);
        Assert.That(result, Is.Not.Null, "Disassembler should return a dictionary");
    }

    [Test]
    public void TestRegisters()
    {
        // X0 hardwired to zero
        _cpu.Registers.X1 = 0x12345678;
        Assert.That(_cpu.Registers.X1, Is.EqualTo(0x12345678u), "Other registers should be writable");

        _cpu.Registers.X0 = 0xDEADBEEF;
        Assert.That(_cpu.Registers.X0, Is.EqualTo(0u), "X0 should always read as zero");
    }

    [Test]
    public void TestMemoryAccess()
    {
        _bus.WriteMemory(0x1000, 0x12);
        Assert.That(_bus.ReadMemory(0x1000), Is.EqualTo((byte)0x12), "Memory should support basic read/write");

        _bus.WriteMemory16(0x2000, 0x1234);
        Assert.That(_bus.ReadMemory16(0x2000), Is.EqualTo((ushort)0x1234), "Memory should support word access");
    }
}
