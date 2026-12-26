//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Hosting.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// The debugger steps of the RISC-V course labs 0 to 10, sent as the DAP requests the host's
/// <c>break.set</c>, <c>cpu.continue</c>, <c>cpu.step</c>, <c>cpu.reg</c>, <c>mem.dump</c> and
/// <c>mem.write</c> commands send.
/// </summary>
/// <remarks>
/// Each test sets a breakpoint, runs to it, and then steps or continues straight from it
/// with the breakpoint still set, as the chapters tell the reader to. A debugger that stopped
/// again on the same instruction would fail every test here. From chapter 3 on, register and
/// memory values are read back through the debugger too, in the text the chapters show.
/// </remarks>
[TestFixture]
public class RiscVLabDebuggerTests
{
    // Enough instructions for any of the labs 0 to 3 to reach the power-off write.
    private const int RunLimit = 10_000;

    // Lab 4 waits for the timer; Lab 5 runs FreeRTOS for a second of guest time.
    private const int TimerRunLimit = 1_000_000;
    private const int RtosRunLimit = 20_000_000;

    // Lab 9: OpenSBI prints its banner and jumps to the kernel within this many instructions.
    private const int LinuxRunLimit = 200_000_000;

    [Test]
    public void Lab00_StopAtStart_ThenStepsThreeInstructions_WithTheBreakpointStillSet()
    {
        using Debugged d = Debugged.Load("00-registers", "registers-rv32.elf");
        d.BreakAt(0x8000_0000);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0000u));

        d.Step();
        Assert.That((uint)d.Machine.RiscVCpu.State.X10, Is.EqualTo(5u), "a0");
        d.Step();
        Assert.That((uint)d.Machine.RiscVCpu.State.X11, Is.EqualTo(0xFFFF_FFFDu), "a1");
        d.Step();
        Assert.That((uint)d.Machine.RiscVCpu.State.X12, Is.EqualTo(2u), "a2");
        Assert.That(d.Pc, Is.EqualTo(0x8000_000Cu));
    }

    [Test]
    public void Lab01_StopAtAdd3_ThenContinue_RunsToTheEnd()
    {
        using Debugged d = Debugged.Load("01-calls", "calls-rv32.elf");
        d.BreakAt(0x8000_0024);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0024u), "stopped at add3");
        Assert.That((uint)d.Machine.RiscVCpu.State.X10, Is.EqualTo(0xAu), "a0 = x");

        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True, "add3 runs once, so the program ends");
        Assert.That((uint)d.Machine.RiscVCpu.State.X10, Is.EqualTo(0x2Au), "main returns 42");
    }

    [Test]
    public void Lab02_StopAtTheHandler_ThenFiveStepsReturnAfterTheBadInstruction()
    {
        using Debugged d = Debugged.Load("02-traps", "traps-rv32.elf");
        d.BreakAt(0x8000_002C);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_002Cu), "stopped at the handler");

        for (int i = 0; i < 4; i++) d.Step();
        Assert.That(d.Machine.RiscVCpu.State.Csrs.Read(CPU.RiscV.CSRFile.MEPC), Is.EqualTo(0x8000_0014ul), "mepc after four steps");
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0014u), "mret returned to the instruction after the bad one");
    }

    [Test]
    public void Lab03_StopAtProduct_StepMul_Rv32()
    {
        using Debugged d = Debugged.Load("03-mc", "mc-rv32imc.elf");
        d.BreakAt(0x8000_001E);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_001Eu), "stopped at product");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x186A0   (32-bit)"));
        Assert.That(d.Reg("a1"), Is.EqualTo("0x186A0   (32-bit)"));
        Assert.That(d.Reg("ra"), Is.EqualTo("0x80000040   (32-bit)"));
        Assert.That(d.Dump(0x8000_001E, 6), Is.EqualTo(new byte[] { 0x33, 0x05, 0xB5, 0x02, 0x82, 0x80 }), "mul, then c.jr ra");
        List<DisassembledInstruction> lines = d.Disasm(0x8000_001E, 2);
        Assert.That(lines[0].Instruction, Is.EqualTo("mul a0, a0, a1"));
        Assert.That(lines[1].Address, Does.EndWith("80000022"), "the next instruction starts 4 bytes on");
        Assert.That(lines[1].Instruction, Is.EqualTo("c.jr zero, 0(ra)"));

        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0022u), "mul is 4 bytes");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x540BE400   (32-bit)"));
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0040u), "c.jr ra is 2 bytes and went back to main");

        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True, "product is called once, so the program ends");
        Assert.That(d.Dump(0x8000_0064, 12), Is.EqualTo(new byte[]
        {
            0x00, 0xE4, 0x0B, 0x54,   // 0x540BE400
            0xFD, 0xFF, 0xFF, 0xFF,   // -3
            0xFF, 0xFF, 0xFF, 0xFF,   // -1
        }), "results");
    }

    // cpu.reg pc answered "Cannot evaluate: pc"; only cpu.reg PC worked.
    [Test]
    public void Lab03_CpuReg_FindsARegister_WhateverTheCase()
    {
        using Debugged d = Debugged.Load("03-mc", "mc-rv32imc.elf");
        d.BreakAt(0x8000_001E);
        d.ContinueToStop();
        Assert.That(d.Reg("pc"), Is.EqualTo("0x8000001E   (32-bit)"));
        Assert.That(d.Reg("PC"), Is.EqualTo(d.Reg("pc")));
        Assert.That(d.Reg("A0"), Is.EqualTo(d.Reg("a0")));
    }

    [Test]
    public void Lab03_StopAtProduct_StepMul_Rv64()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64NuttxMachine(), "03-mc", "mc-rv64imc.elf");
        d.BreakAt(0x8000_0020);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0020u), "stopped at product");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x186A0   (64-bit)"));

        d.Step();
        Assert.That(d.Reg("a0"), Is.EqualTo("0x2540BE400   (64-bit)"));
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0044u), "back in main");

        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(d.Dump(0x8000_0070, 24), Is.EqualTo(new byte[]
        {
            0x00, 0xE4, 0x0B, 0x54, 0x02, 0x00, 0x00, 0x00,   // 0x2540BE400
            0xFD, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,   // -3
            0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,   // -1
        }), "results");
    }

    [Test]
    public void Lab03_Try_MemWriteDivideByZero()
    {
        using Debugged d = Debugged.Load("03-mc", "mc-rv32imc.elf");
        d.Write(0x8000_004A, new byte[] { 0x81, 0x45 });   // c.li a1, 0
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True, "no trap");
        Assert.That(d.Dump(0x8000_0068, 4), Is.EqualTo(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }), "-7 / 0 = all ones");
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x0   (32-bit)"));
    }

    [Test]
    public void Lab04_StopInTheHandler_ReadTheTimer_ThenReturn()
    {
        using Debugged d = Debugged.Load("04-timer", "timer-rv32.elf");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        d.BreakAt(0x8000_0070);
        d.ContinueToStop(TimerRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_0070u), "stopped at the handler");
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x80000007   (32-bit)"));
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x80000044   (32-bit)"));
        Assert.That(d.Reg("mip"), Is.EqualTo("0x80   (32-bit)"));
        Assert.That(d.Reg("mie"), Is.EqualTo("0x80   (32-bit)"));
        Assert.That(d.Reg("mstatus"), Is.EqualTo("0x1880   (32-bit)"));
        Assert.That(d.Dump(0x0200_4000, 8), Is.EqualTo(new byte[] { 0x1C, 0x27, 0, 0, 0, 0, 0, 0 }), "mtimecmp = 10012");
        Assert.That(d.Dump(0x0200_BFF8, 8), Is.EqualTo(new byte[] { 0x1D, 0x27, 0, 0, 0, 0, 0, 0 }), "mtime = 10013");

        d.BreakAt(0x8000_0094);
        d.ContinueToStop(TimerRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_0094u), "stopped at mret");
        Assert.That(console.ToString(), Is.EqualTo("1"));
        Assert.That(d.Reg("mip"), Is.EqualTo("0x0   (32-bit)"));
        Assert.That(d.Dump(0x0200_4000, 8), Is.EqualTo(new byte[] { 0x2C, 0x4E, 0, 0, 0, 0, 0, 0 }), "mtimecmp = 20012");

        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0044u), "mret went back after the wfi");
        Assert.That(d.Reg("mstatus"), Is.EqualTo("0x88   (32-bit)"));

        d.ContinueToStop(TimerRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_0070u), "the second tick");
        Assert.That(d.Reg("s0"), Is.EqualTo("0x1   (32-bit)"));
        Assert.That(d.Dump(0x0200_BFF8, 4), Is.EqualTo(new byte[] { 0x2D, 0x4E, 0, 0 }), "mtime = 20013");
    }

    [Test]
    public void Lab04_Try_MemWriteFiveTicks()
    {
        using Debugged d = Debugged.Load("04-timer", "timer-rv32.elf");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        d.Write(0x8000_0044, new byte[] { 0x93, 0x02, 0x50, 0x00 });   // li t0, 5
        d.Continue();
        d.Machine.Run(TimerRunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("12345\n"));
    }

    [Test]
    public void Lab05_FollowTheSwitches_FromTmrSvcToRx_AndOn()
    {
        Assert.That(File.Exists(RiscV32RtosMachine.DemoPath()), Is.True,
            "image missing: " + RiscV32RtosMachine.DemoPath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only freertos");
        using Debugged d = Debugged.Attach(new RiscV32RtosMachine());

        // Step 1: stop where FreeRTOS picks the next task.
        d.BreakAt(0x8000_1436);
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_1436u), "stopped at vTaskSwitchContext");
        Assert.That(d.Reg("mcause"), Is.EqualTo("0xB   (32-bit)"));
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x80001948   (32-bit)"));
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(0x8008_2E80u), "pxCurrentTCB");
        byte[] tcb = d.Dump(0x8008_2E80, 64);
        Assert.That(tcb[0] | (tcb[1] << 8) | (tcb[2] << 16) | (tcb[3] << 24), Is.EqualTo(unchecked((int)0x8008_2D94)), "saved sp");
        Assert.That(System.Text.Encoding.ASCII.GetString(tcb, 52, 8), Is.EqualTo("Tmr Svc\0"), "the name, at byte 52");

        // Step 2: the saved context on the timer task's stack.
        Assert.That(d.DumpWord(0x8008_2D94), Is.EqualTo(0x8000_194Cu), "word 0: where the task goes on");
        Assert.That(d.DumpWord(0x8008_2D94 + 4), Is.EqualTo(0x8000_1946u), "word 1: ra");
        Assert.That(d.DumpWord(0x8008_2D94 + 120), Is.EqualTo(0x1880u), "word 30: mstatus");

        // Step 3: stop at the mret that ends the switch.
        d.BreakAt(0x8000_212E);
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_212Eu), "stopped at mret");
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(0x8008_1280u), "pxCurrentTCB: Rx");
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8008_1280 + 52, 3)), Is.EqualTo("Rx\0"));
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x800001B6   (32-bit)"));
        Assert.That(d.Reg("sp"), Is.EqualTo("0x80081250   (32-bit)"));
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_01B6u), "Rx runs its first instruction");

        // The next switches, two stops each: who called, and who runs next.
        AssertSwitch(d, "0xB", "0x8000089C", 0x8008_1280u, 0x8008_2300u, "0x8000013A");
        AssertSwitch(d, "0xB", "0x800013A4", 0x8008_2300u, 0x8008_2B80u, "0x80000C94");
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8008_2300 + 52, 3)), Is.EqualTo("Tx\0"));
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8008_2B80 + 52, 5)), Is.EqualTo("IDLE\0"));

        // Only IDLE is ready now. Every 1 ms tick ends at the mret, so that breakpoint goes;
        // the next stop in vTaskSwitchContext is the tick that wakes Tx, one second in.
        d.ClearAt(0x8000_212E);
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_1436u), "stopped at vTaskSwitchContext");
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x80000007   (32-bit)"), "the timer, not an ecall");
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(0x8008_2B80u), "IDLE was running");
        Assert.That(d.Machine.Clint.Mtime, Is.InRange(10_130_000ul, 10_150_000ul), "about one second of mtime");
        d.BreakAt(0x8000_212E);
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_212Eu), "stopped at mret");
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(0x8008_2300u), "Tx runs next");
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x800013A8   (32-bit)"), "after its ecall in xTaskDelayUntil");
    }

    [Test]
    public void Lab05_Try_MemWriteTxPriorityThree()
    {
        Assert.That(File.Exists(RiscV32RtosMachine.DemoPath()), Is.True,
            "image missing: " + RiscV32RtosMachine.DemoPath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only freertos");
        using Debugged d = Debugged.Attach(new RiscV32RtosMachine());
        d.Write(0x8000_0288, new byte[] { 0x0D, 0x47 });   // c.li a4, 3
        d.BreakAt(0x8000_212E);
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(0x8008_2300u), "pxCurrentTCB: Tx");
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8008_2300 + 52, 3)), Is.EqualTo("Tx\0"));
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x8000013A   (32-bit)"));
    }

    [Test]
    public void Lab06_FollowTheModes_MToSToU_AndTheEcallBackIntoS()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "06-priv", "priv-rv64.elf");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // Step 1: the kernel's first instruction, after mret.
        d.BreakAt(0x8000_0058);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0058u), "stopped at kernel");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x1   (8-bit)"), "S-mode");
        Assert.That(d.Reg("medeleg"), Is.EqualTo("0x100   (64-bit)"));
        Assert.That(d.Reg("stvec"), Is.EqualTo("0x80000088   (64-bit)"));

        // Step 2: the user code, after sret.
        d.BreakAt(0x8000_0070);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0070u), "stopped at user");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x0   (8-bit)"), "U-mode");

        // Step 3: the first ecall lands in the kernel's handler.
        d.BreakAt(0x8000_0088);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0088u), "stopped at s_handler");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x1   (8-bit)"));
        Assert.That(d.Reg("scause"), Is.EqualTo("0x8   (64-bit)"));
        Assert.That(d.Reg("sepc"), Is.EqualTo("0x80000078   (64-bit)"));
        Assert.That(d.Reg("sstatus"), Is.EqualTo("0x200000000   (64-bit)"));
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x0   (64-bit)"), "M-mode saw nothing");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x55   (64-bit)"), "'U'");
        Assert.That(d.Reg("a7"), Is.EqualTo("0x1   (64-bit)"), "SYS_PUTC");

        // Step 4: eight steps run the handler; the last one is sret.
        for (int i = 0; i < 7; i++) d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_00A4u), "at sret");
        Assert.That(console.ToString(), Is.EqualTo("U"));
        Assert.That(d.Reg("sepc"), Is.EqualTo("0x8000007C   (64-bit)"));
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8000_007Cu), "back in U after the ecall");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x0   (8-bit)"));

        // Step 5: the second ecall, SYS_EXIT.
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0088u));
        Assert.That(d.Reg("sepc"), Is.EqualTo("0x80000080   (64-bit)"));
        Assert.That(d.Reg("a7"), Is.EqualTo("0x2   (64-bit)"));
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("U\n"));
    }

    [Test]
    public void Lab06_Try_MemWriteNoDelegation()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "06-priv", "priv-rv64.elf");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        d.Write(0x8000_001C, new byte[] { 0x93, 0x02, 0x00, 0x00 });   // li t0, 0
        d.BreakAt(0x8000_00C8);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_00C8u), "stopped at m_handler");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x3   (8-bit)"));
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x8   (64-bit)"));
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x80000078   (64-bit)"));
        Assert.That(d.Reg("scause"), Is.EqualTo("0x0   (64-bit)"));
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(console.ToString(), Is.EqualTo("M\n"));
    }

    [Test]
    public void Lab07_WalkByHand_ThenAskTheMmu_AndWatchThePageFault()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "07-paging", "paging-rv64.elf");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // Step 1: the kernel's first instruction, in S with paging on.
        d.BreakAt(0x8000_00D8);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_00D8u), "stopped at kernel");
        Assert.That(d.Reg("priv"), Is.EqualTo("0x1   (8-bit)"));
        Assert.That(d.Reg("satp"), Is.EqualTo("0x8000000000080002   (64-bit)"));
        ITableModel status = d.Mmu("mmu.status");
        Assert.That(TableText(status), Is.EqualTo(
            "satp=0x8000000000080002|Mode=Sv39|Root page table=0x80002000|Privilege=S|Loads and stores translated=yes|TLB entries=0 of 256"));

        // Step 2: the walk by hand, one PTE per level.
        Assert.That(d.Dump(0x8000_2008, 8), Is.EqualTo(new byte[] { 0x01, 0x0C, 0x00, 0x20, 0, 0, 0, 0 }), "root[1]");
        Assert.That(d.Dump(0x8000_3008, 8), Is.EqualTo(new byte[] { 0x01, 0x10, 0x00, 0x20, 0, 0, 0, 0 }), "level1[1]");
        Assert.That(d.Dump(0x8000_4008, 8), Is.EqualTo(new byte[] { 0x43, 0x04, 0x00, 0x20, 0, 0, 0, 0 }), "level0[1]");

        // Step 3: the MMU's answer, and the page through its virtual address.
        ITableModel translate = d.Mmu("mmu.translate", "0x40201000");
        Assert.That(TableText(translate), Is.EqualTo(
            "Logical=$40201000|Mapped=yes|Physical=$80001000|Kind=4 KiB page|Detail=leaf at level 0, V R A"));
        Assert.That(d.Dump(0x4020_1000, 8), Is.EqualTo(new byte[] { 0x88, 0x77, 0x66, 0x55, 0x44, 0x33, 0x22, 0x11 }), "VA 0x40201000");
        Assert.That(TableText(d.Mmu("mmu.translate", "0x40202000")), Does.StartWith("Logical=$40202000|Mapped=no|"));

        // Step 4: the load, and the TLB after it.
        d.BreakAt(0x8000_00E0);
        d.ContinueToStop();
        d.Step();
        Assert.That(d.Reg("a0"), Is.EqualTo("0x1122334455667788   (64-bit)"));
        ITableModel map = d.Mmu("mmu.map");
        Assert.That(TableText(map), Is.EqualTo(
            "$40201000-$40201FFF=$80001000=TLB=V R A|$80000000-$80000FFF=$80000000=TLB=V R W X A D"));

        // Step 5: the store faults into s_handler.
        d.BreakAt(0x8000_0118);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0118u), "stopped at s_handler");
        Assert.That(d.Reg("scause"), Is.EqualTo("0xF   (64-bit)"), "store page fault");
        Assert.That(d.Reg("sepc"), Is.EqualTo("0x800000E8   (64-bit)"));
        Assert.That(d.Reg("stval"), Is.EqualTo("0x40201008   (64-bit)"));
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x0   (64-bit)"));

        // Step 6: at the sret the PTE has W and the TLB was emptied by sfence.vma.
        d.BreakAt(0x8000_0134);
        d.ContinueToStop();
        Assert.That(d.Dump(0x8000_4008, 8), Is.EqualTo(new byte[] { 0x47, 0x04, 0x00, 0x20, 0, 0, 0, 0 }), "V R W A");
        Assert.That(TableText(d.Mmu("mmu.map")), Is.Empty,
            "sfence.vma emptied the TLB; the sret has not been fetched yet");

        // Step 7: the store goes through; the hart sets D.
        d.BreakAt(0x8000_00EC);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_00ECu), "stopped at after");
        Assert.That(d.Dump(0x8000_4008, 8), Is.EqualTo(new byte[] { 0xC7, 0x04, 0x00, 0x20, 0, 0, 0, 0 }), "V R W A D");
        Assert.That(d.Dump(0x4020_1008, 8), Is.EqualTo(new byte[] { 0x07, 0, 0, 0, 0, 0, 0, 0 }));
        Assert.That(d.Reg("s0"), Is.EqualTo("0x1   (64-bit)"), "one page fault");
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("7\n"));
    }

    [Test]
    public void Lab07_Try_MemWriteWritableLeaf()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "07-paging", "paging-rv64.elf");
        d.Write(0x8000_007C, new byte[] { 0x93, 0xE2, 0x72, 0x04 });   // ori t0, t0, 0x47
        d.BreakAt(0x8000_00EC);
        d.ContinueToStop();
        Assert.That(d.Reg("s0"), Is.EqualTo("0x0   (64-bit)"), "no page fault");
        Assert.That(d.Reg("scause"), Is.EqualTo("0x0   (64-bit)"));
        Assert.That(d.Dump(0x8000_4008, 8), Is.EqualTo(new byte[] { 0xC7, 0x04, 0x00, 0x20, 0, 0, 0, 0 }));
    }

    [Test]
    public void Lab08_WatchTheRequest_TheAnswer_AndTheInterrupt()
    {
        using Debugged d = Debugged.Load("08-virtio", "virtio-rv32.elf");
        d.MountLabDisk("08-virtio", "disk.img");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // Step 1: the request is in memory; the disk has not been told yet.
        d.BreakAt(0x8000_0164);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0164u), "stopped at notify");
        Assert.That(d.Reg("s2"), Is.EqualTo("0x74726976   (32-bit)"), "the magic value");
        Assert.That(d.Reg("s3"), Is.EqualTo("0x2   (32-bit)"), "a block device");
        Assert.That(d.Dump(0x1000_1070, 4), Is.EqualTo(new byte[] { 0x0F, 0, 0, 0 }), "device status");
        Assert.That(d.Dump(0x8000_4000, 16), Is.EqualTo(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 }), "header: read sector 1");
        Assert.That(d.Dump(0x8000_1000, 48), Is.EqualTo(new byte[]
        {
            0x00, 0x40, 0x00, 0x80, 0, 0, 0, 0, 0x10, 0, 0, 0, 0x01, 0x00, 0x01, 0x00,   // header, 16, NEXT, next 1
            0x00, 0x50, 0x00, 0x80, 0, 0, 0, 0, 0x00, 2, 0, 0, 0x03, 0x00, 0x02, 0x00,   // buffer, 512, NEXT WRITE, next 2
            0x10, 0x40, 0x00, 0x80, 0, 0, 0, 0, 0x01, 0, 0, 0, 0x02, 0x00, 0x00, 0x00,   // answer, 1, WRITE
        }), "the three descriptors");
        Assert.That(d.Dump(0x8000_2000, 6), Is.EqualTo(new byte[] { 0, 0, 1, 0, 0, 0 }), "avail: idx 1, ring[0] 0");
        Assert.That(d.Dump(0x8000_4010, 1), Is.EqualTo(new byte[] { 0xFF }), "no answer yet");
        Assert.That(d.Dump(0x8000_3000, 12), Is.EqualTo(new byte[12]), "used: empty");

        // Step 2: the notify; the disk answers and the hart traps.
        d.BreakAt(0x8000_01AC);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_01ACu), "stopped at m_trap");
        Assert.That(d.Reg("mcause"), Is.EqualTo("0x8000000B   (32-bit)"), "machine external interrupt");
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x80000168   (32-bit)"), "wait");
        Assert.That(d.Dump(0x8000_4010, 1), Is.EqualTo(new byte[] { 0x00 }), "answer 0: OK");
        Assert.That(d.Dump(0x8000_3000, 12), Is.EqualTo(new byte[] { 0, 0, 1, 0, 0, 0, 0, 0, 0x01, 0x02, 0, 0 }), "used: idx 1, id 0, len 513");
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8000_5000, 21)), Is.EqualTo("Hello from sector 1.\n"));
        Assert.That(d.Dump(0x1000_1060, 4), Is.EqualTo(new byte[] { 0x01, 0, 0, 0 }), "interrupt status: used buffer");
        // The debugger peeks: the claim register shows the source a claim would return, and
        // the handler's own claim below still gets it.
        Assert.That(d.Dump(0x0C20_0004, 4), Is.EqualTo(new byte[] { 0x01, 0, 0, 0 }), "claim register: source 1, not claimed");

        // Step 3: the handler, at its mret.
        d.BreakAt(0x8000_01C8);
        d.ContinueToStop();
        Assert.That(d.Reg("a1"), Is.EqualTo("0x1   (32-bit)"), "the claim: source 1");
        Assert.That(d.Reg("a2"), Is.EqualTo("0x1   (32-bit)"), "interrupt status");
        Assert.That(d.Dump(0x1000_1060, 4), Is.EqualTo(new byte[] { 0, 0, 0, 0 }), "acknowledged");
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("Hello from sector 1.\n"));
    }

    [Test]
    public void Lab08_Try_MemWriteSectorTwo()
    {
        using Debugged d = Debugged.Load("08-virtio", "virtio-rv32.elf");
        d.MountLabDisk("08-virtio", "disk.img");
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);
        d.Write(0x8000_00B8, new byte[] { 0x13, 0x03, 0x20, 0x00 });   // li t1, 2
        d.Continue();
        d.Machine.Run(RunLimit);
        Assert.That(d.Machine.PoweredOff, Is.True);
        Assert.That(console.ToString(), Is.EqualTo("And this is sector 2.\n"));
    }

    [Test]
    public void Lab09_FromTheBootRom_ThroughOpenSbi_ToTheKernelsFirstInstruction()
    {
        AssertLinuxImages();
        using Debugged d = Debugged.Attach(new RiscV64LinuxMachine());
        System.Text.StringBuilder console = new System.Text.StringBuilder();
        d.Machine.PrimaryConsole.OnByteOutput += b => console.Append((char)b);

        // Step 1: the boot ROM's five instructions.
        List<DisassembledInstruction> rom = d.Disasm(0x1000, 5);
        Assert.That(rom[0].Instruction, Does.StartWith("auipc"));
        Assert.That(d.Dump(0x1000, 32), Is.EqualTo(new byte[]
        {
            0x97, 0x02, 0x00, 0x00, 0x73, 0x25, 0x40, 0xF1, 0x83, 0xE5, 0xC2, 0x01, 0x83, 0xE2, 0x82, 0x01,
            0x67, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x00, 0xE0, 0x8F,
        }), "auipc, csrr, lwu, lwu, jr, then the entry 0x80000000 and the tree at 0x8FE00000");

        // Step 2: OpenSBI's first instruction.
        d.BreakAt(0x8000_0000);
        d.ContinueToStop();
        Assert.That(d.Reg("priv"), Is.EqualTo("0x3   (8-bit)"), "M-mode");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x0   (64-bit)"), "hart 0");
        Assert.That(d.Reg("a1"), Is.EqualTo("0x8FE00000   (64-bit)"), "the device tree");
        Assert.That(d.Dump(0x8FE0_0000, 4), Is.EqualTo(new byte[] { 0xD0, 0x0D, 0xFE, 0xED }), "the tree's magic, big-endian");
        Assert.That(d.Machine.DeviceTreeAddress, Is.EqualTo(0x8FE0_0000u));

        // Step 3: the mret that leaves OpenSBI.
        d.ClearAt(0x8000_0000);
        d.BreakAt(0x8001_0FA0);
        d.ContinueToStop(LinuxRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8001_0FA0u), "stopped at the mret in sbi_hart_switch_mode");
        Assert.That(d.Reg("mepc"), Is.EqualTo("0x80200000   (64-bit)"), "where mret goes");
        Assert.That((d.Machine.RiscVCpu.State.Csrs.Read(CSRFile.MSTATUS) >> 11) & 3, Is.EqualTo(1ul), "MPP = S");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x0   (64-bit)"));
        Assert.That(d.Reg("a1"), Is.EqualTo("0x82200000   (64-bit)"), "the tree's new place");
        Assert.That(d.Reg("medeleg"), Is.EqualTo("0xB109   (64-bit)"));
        Assert.That(d.Reg("mideleg"), Is.EqualTo("0x222   (64-bit)"));
        Assert.That(console.ToString(), Does.Contain("Domain0 Next Address        : 0x0000000080200000"));
        Assert.That(console.ToString(), Does.Contain("Domain0 Next Arg1           : 0x0000000082200000"));

        // Step 4: the kernel's first instruction.
        d.BreakAt(0x8020_0000);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8020_0000u));
        Assert.That(d.Reg("priv"), Is.EqualTo("0x1   (8-bit)"), "S-mode");
        Assert.That(d.Reg("a0"), Is.EqualTo("0x0   (64-bit)"), "hart 0");
        Assert.That(d.Reg("a1"), Is.EqualTo("0x82200000   (64-bit)"), "the device tree");
        Assert.That(d.Reg("satp"), Is.EqualTo("0x0   (64-bit)"), "no paging yet");
        Assert.That(d.Dump(0x8220_0000, 4), Is.EqualTo(new byte[] { 0xD0, 0x0D, 0xFE, 0xED }), "the tree, copied");
        Assert.That(d.Dump(0x8020_0000, 8), Is.EqualTo(new byte[] { 0x4D, 0x5A, 0x6F, 0x10, 0x60, 0x0D, 0x01, 0x00 }), "li s4, -13; j _start_kernel; nop");
        Assert.That(System.Text.Encoding.ASCII.GetString(d.Dump(0x8020_0030, 12)), Is.EqualTo("RISCV\0\0\0RSC\u0005"), "the Image header's two magic values");
        d.Step();
        d.Step();
        Assert.That(d.Pc, Is.EqualTo(0x8020_10D8u), "_start_kernel");
    }

    [Test]
    public void Lab09_Try_CompareTheTwoTrees()
    {
        AssertLinuxImages();
        using Debugged d = Debugged.Attach(new RiscV64LinuxMachine());
        d.BreakAt(0x8020_0000);
        d.ContinueToStop(LinuxRunLimit);
        Assert.That(d.Dump(0x8FE0_0004, 4), Is.EqualTo(new byte[] { 0x00, 0x00, 0x0B, 0x5E }), "the boot ROM's tree: 2910 bytes");
        Assert.That(d.Dump(0x8220_0004, 4), Is.EqualTo(new byte[] { 0x00, 0x00, 0x0F, 0x7E }), "OpenSBI's copy: 3966 bytes");
    }

    [Test]
    public void Lab10_WatchTheFlagsAndTheRounding_InTheFloatRegisters()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "10-float", "float-rv64.elf");

        // Step 1: stop at the first division; the FPU is on and frm is 0.
        d.BreakAt(0x8000_001C);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_001Cu), "stopped at third");
        Assert.That(d.Reg("ft0"), Is.EqualTo("0xFFFFFFFF3F800000   (64-bit)"), "1.0, NaN-boxed");
        Assert.That(d.Reg("ft1"), Is.EqualTo("0xFFFFFFFF40400000   (64-bit)"), "3.0");
        Assert.That(d.Reg("frm"), Is.EqualTo("0x0   (8-bit)"));
        Assert.That(d.Reg("fflags"), Is.EqualTo("0x0   (8-bit)"));

        // Step 2: one step runs fdiv.s.
        d.Step();
        Assert.That(d.Reg("fa0"), Is.EqualTo("0xFFFFFFFF3EAAAAAB   (64-bit)"), "1/3");
        Assert.That(d.Reg("fflags"), Is.EqualTo("0x1   (8-bit)"), "NX");
        Assert.That(d.Reg("fcsr"), Is.EqualTo("0x1   (32-bit)"));

        // Step 3: the other three sums, each stopped after its frflags.
        d.BreakAt(0x8000_0034);
        d.ContinueToStop();
        Assert.That(d.Reg("fa1"), Is.EqualTo("0xFFFFFFFF7F800000   (64-bit)"), "1/0 = infinity");
        Assert.That(d.Reg("fflags"), Is.EqualTo("0x8   (8-bit)"), "DZ");
        Assert.That(d.Reg("a1"), Is.EqualTo("0x8   (64-bit)"));
        d.BreakAt(0x8000_0044);
        d.ContinueToStop();
        Assert.That(d.Reg("fa2"), Is.EqualTo("0xFFFFFFFF7FC00000   (64-bit)"), "the canonical NaN");
        Assert.That(d.Reg("fflags"), Is.EqualTo("0x10   (8-bit)"), "NV");
        d.BreakAt(0x8000_0060);
        d.ContinueToStop();
        Assert.That(d.Reg("fa3"), Is.EqualTo("0x3FD5555555555555   (64-bit)"), "1/3 in double precision");
        Assert.That(d.Reg("fflags"), Is.EqualTo("0x1   (8-bit)"), "NX");

        // Step 4: the four conversions of 2.5.
        d.BreakAt(0x8000_0090);
        d.ContinueToStop();
        Assert.That(d.Pc, Is.EqualTo(0x8000_0090u), "stopped at done");
        Assert.That(d.Reg("fa4"), Is.EqualTo("0xFFFFFFFF40200000   (64-bit)"), "2.5");
        Assert.That(d.Reg("a4"), Is.EqualTo("0x2   (64-bit)"), "frm: nearest, ties to even");
        Assert.That(d.Reg("a5"), Is.EqualTo("0x3   (64-bit)"), "rup");
        Assert.That(d.Reg("a6"), Is.EqualTo("0x3   (64-bit)"), "rmm");
        Assert.That(d.Reg("a7"), Is.EqualTo("0x2   (64-bit)"), "rtz");
        Assert.That(d.Reg("s2"), Is.EqualTo("0x2   (64-bit)"), "rdn");
        Assert.That(d.Reg("fcsr"), Is.EqualTo("0x1   (32-bit)"));
        Assert.That(d.Reg("mstatus"), Is.EqualTo("0x8000000A00006000   (64-bit)"), "SD, UXL, SXL, FS Dirty");
    }

    [Test]
    public void Lab10_Try_MemWriteRoundUp()
    {
        using Debugged d = Debugged.LoadInto(new RiscV64Xv6Machine(), "10-float", "float-rv64.elf");
        d.Write(0x8000_0008, new byte[] { 0x73, 0xD0, 0x21, 0x00 });   // fsrmi 3
        d.BreakAt(0x8000_0090);
        d.ContinueToStop();
        Assert.That(d.Reg("frm"), Is.EqualTo("0x3   (8-bit)"));
        Assert.That(d.Reg("fa0"), Is.EqualTo("0xFFFFFFFF3EAAAAAB   (64-bit)"), "single 1/3 the same");
        Assert.That(d.Reg("fa3"), Is.EqualTo("0x3FD5555555555556   (64-bit)"), "double 1/3 one more");
        Assert.That(d.Reg("a4"), Is.EqualTo("0x3   (64-bit)"), "2.5 rounded up");
        Assert.That(d.Reg("fcsr"), Is.EqualTo("0x61   (32-bit)"));
    }

    /// <summary>
    /// Continues to the next stop in vTaskSwitchContext and then to the mret, and checks both.
    /// </summary>
    /// <param name="d">
    /// The debugged FreeRTOS machine, with both breakpoints set.
    /// </param>
    /// <param name="mcause">
    /// The cause the debugger shows at the first stop.
    /// </param>
    /// <param name="mepc">
    /// The mepc it shows there: the ecall.
    /// </param>
    /// <param name="fromTcb">
    /// pxCurrentTCB at the first stop: the task that stops.
    /// </param>
    /// <param name="toTcb">
    /// pxCurrentTCB at the mret: the task that runs next.
    /// </param>
    /// <param name="resume">
    /// The mepc at the mret: where that task goes on.
    /// </param>
    private static void AssertSwitch(Debugged d, string mcause, string mepc, uint fromTcb, uint toTcb, string resume)
    {
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_1436u), "stopped at vTaskSwitchContext");
        Assert.That(d.Reg("mcause"), Is.EqualTo(mcause + "   (32-bit)"));
        Assert.That(d.Reg("mepc"), Is.EqualTo(mepc + "   (32-bit)"));
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(fromTcb), "the task that stops");
        d.ContinueToStop(RtosRunLimit);
        Assert.That(d.Pc, Is.EqualTo(0x8000_212Eu), "stopped at mret");
        Assert.That(d.DumpWord(0x8008_0024), Is.EqualTo(toTcb), "the task that runs next");
        Assert.That(d.Reg("mepc"), Is.EqualTo(resume + "   (32-bit)"));
    }

    /// <summary>
    /// Fails, saying how to build them, when the OpenSBI or Linux image of riscv64-linux is
    /// not in the media root.
    /// </summary>
    private static void AssertLinuxImages()
    {
        Assert.That(File.Exists(RiscV64LinuxMachine.FirmwarePath()), Is.True,
            "image missing: " + RiscV64LinuxMachine.FirmwarePath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only opensbi");
        Assert.That(File.Exists(RiscV64LinuxMachine.KernelPath()), Is.True,
            "image missing: " + RiscV64LinuxMachine.KernelPath() + " - run src/eng/scripts/riscv/build-guests.ps1 -Only linux");
    }

    /// <summary>
    /// A command's table as one line: the cells of a row joined by "=", the rows by "|".
    /// </summary>
    /// <param name="table">
    /// The table an <c>mmu.*</c> command wrote.
    /// </param>
    /// <returns>
    /// The text, for one assert per table.
    /// </returns>
    private static string TableText(ITableModel table)
    {
        System.Text.StringBuilder text = new System.Text.StringBuilder();
        for (int row = 0; row < table.RowCount; row++)
        {
            if (row > 0) text.Append('|');
            for (int column = 0; column < table.Columns.Count; column++)
            {
                if (column > 0) text.Append('=');
                text.Append(table.Cell(row, column));
            }
        }
        return text.ToString();
    }

    /// <summary>
    /// A lab program on a RISC-V virt machine with a DAP session and client attached.
    /// </summary>
    private sealed class Debugged : System.IDisposable
    {
        private readonly DapDebugSession _session;
        private readonly InProcessTransport _transport;
        private readonly DapClient _client;

        // The breakpoints set so far: break.set adds to the list and sends all of them.
        private readonly List<InstructionBreakpoint> _breakpoints = new List<InstructionBreakpoint>();

        private Debugged(RiscVVirt machine)
        {
            Machine = machine;
            _session = new DapDebugSession();
            _session.Attach(machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        public RiscVVirt Machine { get; }

        public uint Pc => (uint)Machine.RiscVCpu.State.PC;

        // A lab program on riscv32-bare.
        public static Debugged Load(string folder, string file)
        {
            return LoadInto(new RiscV32BareMachine(), folder, file);
        }

        // A lab program on the given machine, in place of whatever it started with.
        public static Debugged LoadInto(RiscVVirt machine, string folder, string file)
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
            Assert.That(machine.TryLoadFile(path), Is.True, path);
            return new Debugged(machine);
        }

        // machine.mount vda: a disk image from a lab folder in the virtio disk slot, read only.
        public void MountLabDisk(string folder, string file)
        {
            string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "labs", folder, file);
            byte[] image = File.ReadAllBytes(path);
            Assert.That(Machine.Mount(RiscVVirt.DiskSlot, 0, new MemoryStream(image), file, true), Is.True, path);
        }

        // A machine that loaded its own program, such as riscv32-rtos.
        public static Debugged Attach(RiscVVirt machine)
        {
            return new Debugged(machine);
        }

        // break.set: one more instruction breakpoint; the ones set before stay.
        public void BreakAt(uint address)
        {
            _breakpoints.Add(new InstructionBreakpoint { InstructionReference = "0x" + address.ToString("X") });
            SetInstructionBreakpointsRequest args = new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>(_breakpoints),
            };
            Assert.That(_client.SendRequest(DapCommands.SetInstructionBreakpoints, args).Success, Is.True);
        }

        // break.clear --addr: drop one breakpoint and send the rest.
        public void ClearAt(uint address)
        {
            string reference = "0x" + address.ToString("X");
            for (int i = _breakpoints.Count - 1; i >= 0; i--)
            {
                if (_breakpoints[i].InstructionReference == reference) _breakpoints.RemoveAt(i);
            }
            SetInstructionBreakpointsRequest args = new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint>(_breakpoints),
            };
            Assert.That(_client.SendRequest(DapCommands.SetInstructionBreakpoints, args).Success, Is.True);
        }

        // cpu.continue: the DAP continue request. The host then runs the machine.
        public void Continue()
        {
            Assert.That(_client.SendRequest(DapCommands.Continue, new ContinueRequest { ThreadId = 1 }).Success, Is.True);
        }

        // cpu.continue, then run until the CPU stops on a breakpoint.
        public void ContinueToStop()
        {
            ContinueToStop(RunLimit);
        }

        // cpu.continue, then run up to a number of instructions until the CPU stops on a breakpoint.
        public void ContinueToStop(int limit)
        {
            Continue();
            const int Slice = 100_000;
            for (int ran = 0; ran < limit && Machine.Cpu.StopMode != StopMode.PAUSED && !Machine.PoweredOff; ran += Slice)
            {
                Machine.Run(System.Math.Min(Slice, limit - ran));
            }
            Assert.That(Machine.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped on the breakpoint");
        }

        // cpu.reg: the DAP evaluate request. The host prints "name = result   (type)".
        public string Reg(string name)
        {
            EvaluateRequest args = new EvaluateRequest
            {
                Expression = name,
                Context = Debugger.Dap.Protocol.Enums.DapEvaluationContext.Repl,
            };
            DapResponse response = _client.SendRequest(DapCommands.Evaluate, args);
            Assert.That(response.Success, Is.True, name);
            EvaluateResponseBody body = DapClient.DeserializeBody<EvaluateResponseBody>(response);
            return body.Result + "   (" + body.Type + ")";
        }

        // mem.dump: the DAP readMemory request.
        public byte[] Dump(uint address, int count)
        {
            ReadMemoryRequest args = new ReadMemoryRequest { MemoryReference = "0x" + address.ToString("X"), Count = count };
            DapResponse response = _client.SendRequest(DapCommands.ReadMemory, args);
            Assert.That(response.Success, Is.True, "readMemory 0x" + address.ToString("X"));
            ReadMemoryResponseBody body = DapClient.DeserializeBody<ReadMemoryResponseBody>(response);
            return System.Convert.FromBase64String(body.Data ?? "");
        }

        // mem.dump, read as one 32-bit word, lowest byte first.
        public uint DumpWord(uint address)
        {
            byte[] b = Dump(address, 4);
            return b[0] | ((uint)b[1] << 8) | ((uint)b[2] << 16) | ((uint)b[3] << 24);
        }

        // cpu.disasm --addr --count: the DAP disassemble request.
        public List<DisassembledInstruction> Disasm(uint address, int count)
        {
            DisassembleRequest args = new DisassembleRequest
            {
                MemoryReference = "0x" + address.ToString("X"),
                InstructionCount = count,
                ResolveSymbols = false,
            };
            DapResponse response = _client.SendRequest(DapCommands.Disassemble, args);
            Assert.That(response.Success, Is.True, "disassemble 0x" + address.ToString("X"));
            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(response);
            Assert.That(body.Instructions, Is.Not.Null);
            return body.Instructions;
        }

        // mmu.status, mmu.map, mmu.translate: the host's real command module, run against
        // this machine. Returns the table the command wrote.
        public ITableModel Mmu(string command, string argument = "")
        {
            MmuContext ctx = new MmuContext(Machine);
            MmuCommandModule module = new MmuCommandModule();
            if (command == "mmu.status") module.Status(ctx);
            else if (command == "mmu.map") module.Map(ctx);
            else if (command == "mmu.translate") module.Translate(argument, ctx);
            else Assert.Fail("no such command: " + command);
            Assert.That(ctx.Sink.Errors, Is.Empty, command);
            Assert.That(ctx.Sink.Tables.Count, Is.EqualTo(1), command + " writes one table");
            return ctx.Sink.Tables[0];
        }

        // mem.write: the DAP writeMemory request.
        public void Write(uint address, byte[] bytes)
        {
            WriteMemoryRequest args = new WriteMemoryRequest { MemoryReference = "0x" + address.ToString("X"), Data = System.Convert.ToBase64String(bytes) };
            Assert.That(_client.SendRequest(DapCommands.WriteMemory, args).Success, Is.True);
        }

        // cpu.step: the DAP stepIn request, which runs one instruction.
        public void Step()
        {
            uint before = Pc;
            Assert.That(_client.SendRequest(DapCommands.StepIn, new StepInRequest { ThreadId = 1 }).Success, Is.True);
            Assert.That(Pc, Is.Not.EqualTo(before), "the step moved the PC");
        }

        public void Dispose()
        {
            _client.Dispose();
            _session.Dispose();
        }
    }

    /// <summary>
    /// The smallest command context the <c>mmu.*</c> commands need: the attached machine as a
    /// session service, and a sink that keeps the tables.
    /// </summary>
    private sealed class MmuContext : ICommandContext, System.IServiceProvider
    {
        private readonly AttachedSession _session;

        public MmuContext(object machine)
        {
            _session = new AttachedSession(machine);
        }

        public event ContextChanged? HostChanged;

        public object? Host => null;

        public TableSink Sink { get; } = new TableSink();

        public ICommandOutputSink Output => Sink;

        public IDictionary<string, object?> State { get; } = new Dictionary<string, object?>();

        public System.IServiceProvider Services => this;

        public bool IsOnMachineThread => true;

        public void InvokeOnMachineThread(MachineThreadAction action)
        {
            action();
            _ = HostChanged;
        }

        public object? GetService(System.Type serviceType)
        {
            return serviceType == typeof(IMachineSession) ? _session : null;
        }
    }

    /// <summary>
    /// A session with one machine attached from the start.
    /// </summary>
    private sealed class AttachedSession : IMachineSession
    {
        public AttachedSession(object machine)
        {
            Current = machine;
        }

        public event MachineAttached? OnAttached;

        public event MachineDetached? OnDetached;

        public object? Current { get; }

        public MachineCatalogueEntry? CurrentEntry => null;

        public bool IsAttached => true;

        public void Attach(MachineCatalogueEntry entry)
        {
            _ = OnAttached;
            throw new System.NotSupportedException("the lab tests attach one machine");
        }

        public void Detach()
        {
            _ = OnDetached;
            throw new System.NotSupportedException("the lab tests attach one machine");
        }

        public void Switch(MachineCatalogueEntry entry)
        {
            throw new System.NotSupportedException("the lab tests attach one machine");
        }
    }

    /// <summary>
    /// Keeps the tables and errors a command writes.
    /// </summary>
    private sealed class TableSink : ICommandOutputSink
    {
        public List<string> Errors { get; } = new List<string>();

        public List<ITableModel> Tables { get; } = new List<ITableModel>();

        public void WriteText(string text)
        {
        }

        public void WriteLine(string line)
        {
        }

        public void WriteError(string message)
        {
            Errors.Add(message);
        }

        public void WriteTable(ITableModel table)
        {
            Tables.Add(table);
        }

        public void WriteTree(ITreeModel tree)
        {
        }

        public void WriteProgress(IProgressModel progress)
        {
        }
    }
}
