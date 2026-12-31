//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using MachineBus = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// With a debugger client connected the hart stays in generated code, and the list of the last instructions is the one
/// its own routine makes.
/// </summary>
/// <remarks>
/// Random programs over two pages, of 2-byte and 4-byte instructions: branches and jumps, also to themselves, loads and stores
/// that leave a block in the middle, stores into the program with FENCE.I behind them, traps. A second hart runs them one instruction at a time.
/// </remarks>
[TestFixture]
public sealed class CpuRiscVJitListTests : CpuRiscVTestFixture
{
    private const uint Handler = 0x100;
    private const uint Code = 0x1E00;
    private const int CodeBytes = 0x400;
    private const uint Data = 0x4000;

    [SetUp]
    public override void SetUp()
    {
        if (!RetroCore.NativeCode.ExecutableMemory.IsSupported) Assert.Fail("the JIT runs only on x86-64 Windows and Linux; this host is neither");
    }

    /// <summary>
    /// The list, the registers and the memory are the same after every stretch.
    /// </summary>
    /// <param name="batch">
    /// Which programs.
    /// </param>
    /// <param name="comesAndGoes">
    /// Whether the client comes and goes while the program runs.
    /// </param>
    [Test]
    public void RandomPrograms_WithAClient_GiveTheSameListOfInstructions([Range(0, 9)] int batch, [Values] bool comesAndGoes)
    {
        long generated = 0, all = 0;
        for (int i = 0; i < 8; i++)
        {
            int seed = (batch * 8) + i;
            Random random = new Random(seed);
            byte[] program = MakeProgram(random);
            using Side jit = new Side(program, jit: true);
            using Side single = new Side(program, jit: false);
            jit.Client(true);
            single.Client(true);
            for (int stretch = 0; stretch < 60; stretch++)
            {
                int count = random.Next(3) == 0 ? random.Next(1, 10) : random.Next(1, 800);
                for (int done = 0; done < count;) done += jit.Cpu.RunAhead(count - done);
                for (int k = 0; k < count; k++) single.Cpu.ExecuteOne();
                AssertSame(single, jit, $"program {seed}, after stretch {stretch} of {count}");
                all += count;
                if (!comesAndGoes || random.Next(4) != 0) continue;
                bool comes = !jit.WantsRecentAddresses;
                jit.Client(comes);
                single.Client(comes);
            }
            Assert.That(jit.Ram, Is.EqualTo(single.Ram), $"program {seed}: memory");
            generated += jit.Cpu.JitSteps;
        }
        // A test in which generated code did next to nothing would prove nothing.
        Assert.That(generated, Is.GreaterThan(all / 4), $"instructions run as generated code, of {all}");
    }

    /// <summary>
    /// A program that has given up and jumps to itself does not push out of the list what ran before.
    /// </summary>
    /// <param name="compressed">
    /// Whether the jump is the 2-byte one.
    /// </param>
    [Test]
    public void AJumpToItself_StandsInTheListOnce([Values] bool compressed)
    {
        byte[] program = new byte[CodeBytes];
        for (int i = 0; i < CodeBytes; i += 2) Put(program, i, 0x0001);                // C.NOP
        if (compressed) Put(program, 0x180, 0xA001);                                   // C.J 0
        else PutWord(program, 0x180, EncJ(0x6F, 0, 0));
        using Side jit = new Side(program, jit: true);
        jit.Client(true);
        for (int done = 0; done < 100_000;) done += jit.Cpu.RunAhead(100_000 - done);
        Assert.That(jit.Cpu.JitSteps, Is.GreaterThan(90_000));
        uint[] list = jit.Recent();
        // 0xC0 instructions before the jump, and the jump.
        Assert.That(list, Has.Length.EqualTo(0xC1));
        for (int i = 0; i < list.Length; i++) Assert.That(list[i], Is.EqualTo(Code + (uint)(i * 2)));
    }

    /// <summary>
    /// The hart says that the JIT is on while a client looks on, and waits while there is a breakpoint. The blocks made
    /// for a client are not used without one, and the other way round.
    /// </summary>
    [Test]
    public void AClient_LeavesTheJitOn_AndABreakpointDoesNot()
    {
        byte[] program = new byte[CodeBytes];
        for (int i = 0; i < CodeBytes; i += 2) Put(program, i, 0x0001);
        PutWord(program, 0x40, EncJ(0x6F, 0, -0x40));
        using Side jit = new Side(program, jit: true);
        jit.Run(1000);
        long made = jit.Cpu.JitBlocksMade;
        Assert.That(jit.Recent(), Is.Empty);

        jit.Client(true);
        jit.Run(1000);
        Assert.That(jit.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(jit.Cpu.JitBlocksMade, Is.GreaterThan(made));
        Assert.That(jit.Recent(), Has.Length.EqualTo(CpuBase.PcHistoryCapacity));

        jit.StopAt = Code + 0x20;
        jit.Cpu.DebuggerNeedsChanged();
        Assert.That(jit.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Waiting));
        long steps = jit.Cpu.JitSteps;
        for (int i = 0; i < 100 && jit.Cpu.StopMode == StopMode.NONE; i++) jit.Cpu.RunAhead(100);
        Assert.That(jit.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
        Assert.That(jit.Cpu.State.PC, Is.EqualTo((ulong)(Code + 0x20)));
        Assert.That(jit.Cpu.JitSteps, Is.EqualTo(steps));

        jit.StopAt = null;
        jit.Client(false);
        jit.Cpu.ClearStopMode();
        jit.Run(1000);
        Assert.That(jit.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.On));
        Assert.That(jit.Cpu.JitSteps, Is.GreaterThan(steps));
        uint[] before = jit.Recent();
        jit.Run(1001);
        Assert.That(jit.Recent(), Is.EqualTo(before), "nobody wants the list any more");
    }

    private static unsafe void AssertSame(Side single, Side jit, string when)
    {
        fixed (ulong* expected = &single.Cpu.State.X0, given = &jit.Cpu.State.X0)
        {
            for (int r = 0; r < 32; r++)
            {
                if (expected[r] != given[r]) Assert.Fail($"{when}: x{r} is {given[r]:X}, not {expected[r]:X}");
            }
        }
        if (single.Cpu.State.PC != jit.Cpu.State.PC) Assert.Fail($"{when}: PC is {jit.Cpu.State.PC:X}, not {single.Cpu.State.PC:X}");
        uint[] ran = single.Recent(), noted = jit.Recent();
        if (ran.AsSpan().SequenceEqual(noted)) return;
        int at = ran.AsSpan().CommonPrefixLength(noted);
        Assert.Fail($"{when}: the list has {noted.Length} and not {ran.Length}, or differs at {at}: {(at < noted.Length ? noted[at] : 0):X8}, not {(at < ran.Length ? ran[at] : 0):X8}");
    }

    // x5 is the data, x6 the program, x7 an address where no chip answers, x31 the trap handler. The others are free.
    private static byte[] MakeProgram(Random random)
    {
        byte[] code = new byte[CodeBytes];
        List<int> starts = new List<int>();
        for (int at = 0; at < CodeBytes - 4;)
        {
            starts.Add(at);
            at += random.Next(2) == 0 ? 2 : 4;
        }
        starts.Add(CodeBytes - 4);
        for (int i = 0; i + 1 < starts.Count; i++)
        {
            int at = starts[i];
            // Mostly forward, so that a program gets on.
            int target = random.Next(5) switch
            {
                0 => starts[random.Next(starts.Count)],
                1 when random.Next(20) == 0 => at,
                _ => starts[Math.Min(starts.Count - 1, i + random.Next(1, 20))],
            };
            // A store into the program, a byte 0. A program has to do FENCE.I before it runs what it changed (Volume I,
            // "Zifencei"), so that comes next.
            if (i + 2 < starts.Count && starts[i + 1] - at == 4 && starts[i + 2] - starts[i + 1] == 4 && random.Next(30) == 0)
            {
                PutWord(code, at, EncS(0x23, 0, 6, 0, random.Next(CodeBytes)));
                PutWord(code, starts[++i], 0x0000_100F);
                continue;
            }
            if (starts[i + 1] - at == 2) Put(code, at, ShortInstruction(random, target - at));
            else PutWord(code, at, Instruction(random, target - at));
        }
        PutWord(code, CodeBytes - 4, EncJ(0x6F, 0, 4 - CodeBytes));
        return code;
    }

    private static uint Free(Random random) => (uint)random.Next(8, 30);

    private static uint Instruction(Random random, int displacement)
    {
        uint rd = Free(random), rs1 = Free(random), rs2 = Free(random);
        switch (random.Next(16))
        {
            case 0: case 1:
                return EncB(0x63, (uint)new[] { 0, 1, 4, 5, 6, 7 }[random.Next(6)], rs1, rs2, displacement);
            case 2:
                return EncJ(0x6F, random.Next(2) == 0 ? 0 : rd, displacement);
            case 3: case 4: case 5:
                return EncI(0x03, rd, (uint)random.Next(7), 5, random.Next(-256, 2047));
            case 6: case 7:
                return EncS(0x23, (uint)random.Next(4), 5, rs2, random.Next(-256, 2047));
            case 8:
                return random.Next(3) == 0 ? EncI(0x03, rd, 2, 7, 0) : EncR(0x33, rd, 0, rs1, rs2, 0x20);
            case 9:
                return random.Next(3) == 0 ? 0x0000_0073u : EncI(0x13, rd, 7, rs1, 0x55);   // ECALL
            case 10:
                return EncR(0x33, rd, (uint)random.Next(8), rs1, rs2, 1);
            case 11:
                return EncI(0x73, rd, 2, 0, 0x100);                                       // CSRR rd, sstatus
            default:
                return EncI(0x13, rd, 0, rs1, random.Next(-2048, 2048));
        }
    }

    // The C forms of ADDI, MV, ADD, J, BEQZ and BNEZ (Volume I, "C Extension").
    private static uint ShortInstruction(Random random, int d)
    {
        uint rd = Free(random), rs2 = Free(random), low = (uint)random.Next(8);
        switch (random.Next(8))
        {
            case 0:
                if (d < -2048 || d > 2046) break;
                return 0xA001u | ((uint)(d >> 11 & 1) << 12) | ((uint)(d >> 4 & 1) << 11) | ((uint)(d >> 8 & 3) << 9) | ((uint)(d >> 10 & 1) << 8)
                    | ((uint)(d >> 6 & 1) << 7) | ((uint)(d >> 7 & 1) << 6) | ((uint)(d >> 1 & 7) << 3) | ((uint)(d >> 5 & 1) << 2);
            case 1: case 2:
                if (d < -256 || d > 254) break;
                return (random.Next(2) == 0 ? 0xC001u : 0xE001u) | ((uint)(d >> 8 & 1) << 12) | ((uint)(d >> 3 & 3) << 10) | (low << 7)
                    | ((uint)(d >> 6 & 3) << 5) | ((uint)(d >> 1 & 3) << 3) | ((uint)(d >> 5 & 1) << 2);
            case 3:
                return 0x8002u | (rd << 7) | (rs2 << 2);
            case 4:
                return 0x9002u | (rd << 7) | (rs2 << 2);
        }
        return 0x0001u | (rd << 7) | ((uint)random.Next(1, 32) << 2);
    }

    private static void Put(byte[] memory, int at, uint half)
    {
        memory[at] = (byte)half;
        memory[at + 1] = (byte)(half >> 8);
    }

    private static void PutWord(byte[] memory, int at, uint word)
    {
        Put(memory, at, word & 0xFFFF);
        Put(memory, at + 2, word >> 16);
    }

    // One hart with its memory and its debugger.
    private sealed class Side : IDebuggerHost, IDisposable
    {
        public readonly CpuRiscV Cpu;
        public readonly byte[] Ram = new byte[0x1_0000];
        public uint? StopAt;

        public Side(byte[] program, bool jit)
        {
            MachineBus bus = new MachineBus();
            bus.InstallFastMemory(0, (uint)Ram.Length - 1, Ram, false, "RAM");
            Cpu = new CpuRiscV(bus, CpuLevel.RV64GC);
            Cpu.Reset();
            Cpu.DirectRam = bus.OpenDirectWindow(0);
            program.CopyTo(Ram, (int)Code);
            // The handler goes on behind the instruction, 4 bytes long: CSRR x30,mepc; ADDI x30,x30,4; CSRW mepc,x30; MRET.
            PutWord(Ram, (int)Handler, EncI(0x73, 30, 2, 0, 0x341));
            PutWord(Ram, (int)Handler + 4, EncI(0x13, 30, 0, 30, 4));
            PutWord(Ram, (int)Handler + 8, EncI(0x73, 0, 1, 30, 0x341));
            PutWord(Ram, (int)Handler + 12, 0x3020_0073);
            // CSRW mtvec,x31, run once from here.
            PutWord(Ram, 0x200, EncI(0x73, 0, 1, 31, 0x305));
            Cpu.State.X31 = Handler;
            Cpu.State.X5 = Data;
            Cpu.State.X6 = Code;
            Cpu.State.X7 = 0x100_0000;
            for (uint r = 8; r < 30; r++) System.Runtime.CompilerServices.Unsafe.Add(ref Cpu.State.X0, (int)r) = r * 0x1234_5678_9ABCul;
            Cpu.State.PC = 0x200;
            Cpu.ExecuteOne();
            Cpu.State.PC = Code;
            if (!jit) return;
            Cpu.Use(new CpuOptions { Jit = CpuJit.On });
            Cpu.JitThreshold = 1;
        }

        public bool WantsRecentAddresses { get; private set; }

        public bool HasBreakpoints => StopAt != null;

        public bool ShouldBreak(uint pc) => pc == StopAt;

        public void OnInstructionExecuted(uint pc, InstructionFlags flags)
        {
        }

        public void Client(bool comes)
        {
            WantsRecentAddresses = comes;
            if (Cpu.Debugger == null) Cpu.Debugger = this;
            else Cpu.DebuggerNeedsChanged();
        }

        public void Run(int count)
        {
            for (int done = 0; done < count;) done += Cpu.RunAhead(count - done);
        }

        public uint[] Recent()
        {
            uint[] all = new uint[CpuBase.PcHistoryCapacity];
            return all[..Cpu.CopyRecentPcs(all)];
        }

        public void Dispose() => Cpu.Use(new CpuOptions { Jit = CpuJit.Off });
    }
}
