//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>Multi-instruction execution tests — Fibonacci, simple loops.</summary>
[TestFixture]
public class CpuRiscVExecutionTests : CpuRiscVTestFixture
{
    [Test]
    public void FibonacciIterative_ComputesF10()
    {
        // x10 = a, x11 = b, x12 = tmp, x13 = i, x14 = n (= 10)
        // Pseudocode:
        //   a = 0; b = 1; i = 0;
        //   while (i < n) { tmp = a + b; a = b; b = tmp; i++; }
        //   result in x10 after the loop = F(10) = 55
        // Encode by hand at addresses 0..28:
        const uint OPI = 0b0010011;
        const uint OP = 0b0110011;
        const uint BR = 0b1100011;
        uint addiX10_0 = EncI(OPI, 10, 0b000, 0, 0);       // 00: addi x10, x0, 0
        uint addiX11_1 = EncI(OPI, 11, 0b000, 0, 1);       // 04: addi x11, x0, 1
        uint addiX13_0 = EncI(OPI, 13, 0b000, 0, 0);       // 08: addi x13, x0, 0
        uint addiX14_10 = EncI(OPI, 14, 0b000, 0, 10);     // 0C: addi x14, x0, 10
        uint addX12_10_11 = EncR(OP, 12, 0b000, 10, 11, 0); // 10: add x12, x10, x11
        uint addiX10_X11 = EncI(OPI, 10, 0b000, 11, 0);    // 14: addi x10, x11, 0
        uint addiX11_X12 = EncI(OPI, 11, 0b000, 12, 0);    // 18: addi x11, x12, 0
        uint addiX13_X13_1 = EncI(OPI, 13, 0b000, 13, 1);  // 1C: addi x13, x13, 1
        uint bltLoop = EncB(BR, 0b100, 13, 14, -16);       // 20: blt x13, x14, -16  → 0x10

        _bus.WriteMemory32(0x00, addiX10_0);
        _bus.WriteMemory32(0x04, addiX11_1);
        _bus.WriteMemory32(0x08, addiX13_0);
        _bus.WriteMemory32(0x0C, addiX14_10);
        _bus.WriteMemory32(0x10, addX12_10_11);
        _bus.WriteMemory32(0x14, addiX10_X11);
        _bus.WriteMemory32(0x18, addiX11_X12);
        _bus.WriteMemory32(0x1C, addiX13_X13_1);
        _bus.WriteMemory32(0x20, bltLoop);
        // Sentinel: after the loop exits PC = 0x24. Put an EBREAK there so we can detect "done".

        _cpu.Registers.State.PC = 0;
        for (int i = 0; i < 100; i++)
        {
            if (_cpu.Registers.State.PC >= 0x24) break;
            _cpu.ExecuteOne();
        }
        Assert.That(GetX(10), Is.EqualTo(55u), "F(10) = 55 (Fibonacci iterative).");
    }

    [Test]
    public void TightAddiLoop_RetiresExpectedInstructions()
    {
        // 16 ADDI instructions back-to-back.
        uint addi = EncI(0b0010011, 1, 0b000, 1, 1);
        for (uint a = 0; a < 64; a += 4) _bus.WriteMemory32(a, addi);
        _cpu.Registers.State.PC = 0;
        for (int i = 0; i < 16; i++) _cpu.ExecuteOne();
        Assert.That(GetX(1), Is.EqualTo(16u));
    }

    [Test]
    public void Jal_Return_FunctionCall()
    {
        // JAL ra, +8 ; halt-sentinel at 0x04 ; ADDI x10,x10,42 ; JALR x0,0(ra) ; ECALL
        const uint OPI = 0b0010011;
        _bus.WriteMemory32(0x00, EncJ(0b1101111, 1, 8));             // jal ra, +8
        _bus.WriteMemory32(0x04, 0x73u);                              // ecall — sentinel; never executed
        _bus.WriteMemory32(0x08, EncI(OPI, 10, 0b000, 10, 42));      // function body
        _bus.WriteMemory32(0x0C, EncI(0b1100111, 0, 0b000, 1, 0));   // jalr x0, 0(ra) → return to ra (= 4)
        // After return PC = 4, hits ECALL → trap to mtvec=0 (default). Stop the harness explicitly:
        _cpu.Registers.State.PC = 0;
        _cpu.ExecuteOne();   // JAL
        _cpu.ExecuteOne();   // ADDI (+42)
        _cpu.ExecuteOne();   // JALR
        Assert.That(GetX(10), Is.EqualTo(42u));
        Assert.That(_cpu.Registers.State.PC, Is.EqualTo(4u));
    }
}
