// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.PowerPC.Tests;

/// <summary>
/// Integration tests that execute multi-instruction PPC code sequences.
/// </summary>
[TestFixture]
public class IntegrationTests
{
    private TestBus _bus = null!;
    private PowerPCCpu _cpu = null!;

    [SetUp]
    public void SetUp()
    {
        _bus = new TestBus(0x100000);
        _cpu = new PowerPCCpu(_bus);
    }

    private void LoadProgram(uint baseAddr, uint[] code)
    {
        for (int i = 0; i < code.Length; i++)
            _bus.WriteInstruction(baseAddr + (uint)(i * 4), code[i]);
        _cpu.State.PC = baseAddr;
    }

    private void Run(int maxInstructions)
    {
        for (int i = 0; i < maxInstructions && _cpu.State.HaltedFlag == 0; i++)
            _cpu.ExecuteOne();
    }

    // ── Simple loop: sum 1 to 10 ──────────────────────────────────────────

    [Test]
    public void SumLoop_1_to_10()
    {
        // r3 = sum = 0
        // r4 = i = 1
        // r5 = limit = 10
        // loop: add r3, r3, r4    ; sum += i
        //       addi r4, r4, 1    ; i++
        //       cmpwi r4, 11      ; i <= 10?
        //       blt loop          ; branch if less
        //       (done: r3 = 55)

        uint baseAddr = 0x1000;
        uint[] code = {
            PPCEncoder.D(14, 3, 0, 0),           // li r3, 0     (sum)
            PPCEncoder.D(14, 4, 0, 1),           // li r4, 1     (i)
            // loop at 0x1008:
            PPCEncoder.XO(31, 3, 3, 4, 0, 266),  // add r3, r3, r4
            PPCEncoder.D(14, 4, 4, 1),           // addi r4, r4, 1
            PPCEncoder.D(11, 0, 4, 11),          // cmpwi r4, 11 (BF=0 in bits 6-8)
            PPCEncoder.B(16, 12, 0, unchecked((int)0xFFF4), 0, 0), // blt loop (-12)
        };
        LoadProgram(baseAddr, code);
        Run(50);

        Assert.That(_cpu.State.GPR3, Is.EqualTo(55u)); // 1+2+...+10 = 55
        Assert.That(_cpu.State.GPR4, Is.EqualTo(11u));  // Loop ended at i=11
    }

    // ── Function call with BL/BLR ─────────────────────────────────────────

    [Test]
    public void FunctionCall_BL_BLR()
    {
        // 0x1000: li r3, 42
        // 0x1004: bl 0x1010        ; call func, LR = 0x1008
        // 0x1008: addi r3, r3, 1   ; return here, r3 = 142+1 = 143
        // 0x100C: b 0x101C         ; skip to end
        // 0x1010: addi r3, r3, 100 ; func: r3 += 100
        // 0x1014: blr              ; return to LR (0x1008)
        // 0x1018: ...end reached via b from 0x100C

        uint baseAddr = 0x1000;
        uint[] code = {
            PPCEncoder.D(14, 3, 0, 42),           // 0x1000: li r3, 42
            PPCEncoder.I(18, 0x0C, 0, 1),         // 0x1004: bl +12 → 0x1010
            PPCEncoder.D(14, 3, 3, 1),            // 0x1008: addi r3, r3, 1
            PPCEncoder.I(18, 0x0C, 0, 0),         // 0x100C: b +12 → 0x1018 (end)
            PPCEncoder.D(14, 3, 3, 100),          // 0x1010: addi r3, r3, 100 (func)
            PPCEncoder.XL(19, 20, 0, 0, 16, 0),  // 0x1014: blr
        };
        LoadProgram(baseAddr, code);
        Run(10);

        Assert.That(_cpu.State.GPR3, Is.EqualTo(143u)); // 42+100+1
        Assert.That(_cpu.State.LR, Is.EqualTo(0x1008u)); // LR set by bl
    }

    // ── Stack frame setup/teardown ────────────────────────────────────────

    [Test]
    public void StackFrame_STWU_LWZ()
    {
        // Typical PPC function prologue/epilogue:
        //   stwu r1, -16(r1)    ; create stack frame
        //   stw  r3, 8(r1)      ; save r3 to stack
        //   li   r3, 99         ; use r3 for something
        //   lwz  r3, 8(r1)      ; restore r3
        //   addi r1, r1, 16     ; destroy stack frame
        //   (r3 should be back to original, r1 back to original)

        _cpu.State.PC = 0x1000;
        _cpu.State.GPR1 = 0x8000;  // Stack pointer
        _cpu.State.GPR3 = 0xDEAD;  // Value to preserve

        uint[] code = {
            PPCEncoder.D(37, 1, 1, unchecked((ushort)(-16 & 0xFFFF))), // stwu r1, -16(r1)
            PPCEncoder.D(36, 3, 1, 8),                                  // stw r3, 8(r1)
            PPCEncoder.D(14, 3, 0, 99),                                 // li r3, 99
            PPCEncoder.D(32, 3, 1, 8),                                  // lwz r3, 8(r1)
            PPCEncoder.D(14, 1, 1, 16),                                 // addi r1, r1, 16
        };
        LoadProgram(0x1000, code);
        Run(5);

        Assert.That(_cpu.State.GPR3, Is.EqualTo(0xDEADu));  // Restored
        Assert.That(_cpu.State.GPR1, Is.EqualTo(0x8000u));   // Stack pointer restored
    }

    // ── LWARX/STWCX. atomic ──────────────────────────────────────────────

    [Test]
    public void Atomic_CompareAndSwap_Loop()
    {
        // Simulate atomic increment of memory[0x2000]:
        //   loop: lwarx r4, 0, r3      ; load and reserve
        //         addi  r4, r4, 1       ; increment
        //         stwcx. r4, 0, r3     ; store conditional
        //         bne   loop            ; retry if failed

        _bus.WriteMemory32(0x2000, 42);
        _cpu.State.PC = 0x1000;
        _cpu.State.GPR3 = 0x2000;

        uint[] code = {
            PPCEncoder.X(31, 4, 0, 3, 20),       // lwarx r4, r0, r3
            PPCEncoder.D(14, 4, 4, 1),             // addi r4, r4, 1
            PPCEncoder.X(31, 4, 0, 3, 150, 1),    // stwcx. r4, r0, r3
            PPCEncoder.B(16, 4, 2, unchecked((int)0xFFF4), 0, 0), // bne loop (-12)
        };
        LoadProgram(0x1000, code);
        Run(10);

        Assert.That(_bus.ReadMemory32(0x2000), Is.EqualTo(43u)); // Incremented
        Assert.That(_cpu.State.GPR4, Is.EqualTo(43u));
    }

    // ── Tracing test ──────────────────────────────────────────────────────

    [Test]
    public void Tracing_CapturesOutput()
    {
        var lines = new List<string>();
        _cpu.OnTraceLine += line => lines.Add(line);
        _cpu.Tracer = _cpu.CreateDisassemblyTracer();
        _cpu.TracingEnabled = true;

        _cpu.State.PC = 0x1000;
        _bus.WriteInstruction(0x1000, PPCEncoder.D(14, 3, 0, 42)); // li r3, 42
        _bus.WriteInstruction(0x1004, PPCEncoder.D(14, 4, 0, 99)); // li r4, 99
        _cpu.ExecuteOne();
        _cpu.ExecuteOne();

        Assert.That(lines.Count, Is.EqualTo(2));
        Assert.That(lines[0], Does.Contain("li r3,42"));
        Assert.That(lines[1], Does.Contain("li r4,99"));
    }

    // ── Register dump ─────────────────────────────────────────────────────

    [Test]
    public void DumpRegisters_ContainsKeyInfo()
    {
        _cpu.State.GPR3 = 0xDEADBEEF;
        _cpu.State.LR = 0x1234;
        string dump = _cpu.DumpRegisters();
        Assert.That(dump, Does.Contain("DEADBEEF"));
        Assert.That(dump, Does.Contain("LR=00001234"));
    }
}
