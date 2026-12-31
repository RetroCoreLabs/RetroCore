// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// Random programs run by two CPUs, one with generated code and one without: after every stretch
/// all that a program can see and all that the machine counts is the same.
/// </summary>
/// <remarks>
/// The programs hold everything generated code does itself and much that it leaves to the CPU's
/// routines, trap handlers that go on behind the instruction, stores into the program, interrupts and
/// windows that close at any moment.
/// </remarks>
[TestFixture]
public class JitSideBySideTests
{
    private const uint Code = 0x1000;
    private const int CodeWords = 256;
    private const uint Traps = 0x10000;
    private const uint Cached = 0x8000;

    [Test]
    public void RandomPrograms_AreTheSame([Range(0, 39)] int batch)
    {
        long byGeneratedCode = 0, all = 0;
        for (int i = 0; i < 25; i++)
        {
            int seed = (batch * 25) + i;
            (long generated, long ran) = RunBoth(seed);
            byGeneratedCode += generated;
            all += ran;
        }
        // A test in which generated code did next to nothing would prove nothing.
        Assert.That(byGeneratedCode, Is.GreaterThan(all / 4), $"instructions run as generated code, of {all}");
    }

    /// <summary>
    /// The same with a debugger client that looks on, and with one that comes and goes while the program runs: the CPU
    /// stays in generated code, and the list of the last instructions is the one its own routine makes, after every stretch.
    /// </summary>
    /// <param name="batch">
    /// Which programs.
    /// </param>
    /// <param name="comesAndGoes">
    /// Whether the client comes and goes.
    /// </param>
    [Test]
    public void RandomPrograms_WithAClient_GiveTheSameListOfInstructions([Range(0, 39)] int batch, [Values] bool comesAndGoes)
    {
        long byGeneratedCode = 0, all = 0;
        for (int i = 0; i < 25; i++)
        {
            int seed = 10_000 + (batch * 25) + i;
            using JitTestCpu with = new JitTestCpu(generated: true) { Opens = (seed & 1) != 0 };
            (long generated, long ran) = RunBoth(seed, with, client: true, comesAndGoes);
            byGeneratedCode += generated;
            all += ran;
        }
        Assert.That(byGeneratedCode, Is.GreaterThan(all / 4), $"instructions run as generated code, of {all}");
    }

    /// <summary>
    /// A computer that gives no memory for code: the CPU says so by staying at false, and runs the same
    /// programs to the same end with its own routines. The kinds are those the code memory gives on Linux
    /// and Windows, and the runtime when it has no memory.
    /// </summary>
    /// <param name="kind">
    /// The exception of the refusal.
    /// </param>
    [TestCase(typeof(InvalidOperationException))]
    [TestCase(typeof(OutOfMemoryException))]
    [TestCase(typeof(System.IO.IOException))]
    [TestCase(typeof(System.ComponentModel.Win32Exception))]
    public void WithoutMemoryForCode_ProgramsAreTheSame(Type kind)
    {
        int asked = 0;
        for (int seed = 0; seed < 10; seed++)
        {
            using JitTestCpu refused = new JitTestCpu(generated: false);
            refused.Cpu.CodeMemory = _ =>
            {
                asked++;
                throw (Exception)Activator.CreateInstance(kind, "refused by the test")!;
            };
            refused.Cpu.Use(new CpuOptions { Jit = CpuJit.On });
            Assert.That(refused.Cpu.RunsAs.Jit, Is.EqualTo(CpuJitState.Off));
            (long generated, long ran) = RunBoth(seed, refused);
            Assert.That(ran, Is.GreaterThan(0));
            Assert.That(generated, Is.Zero);
            refused.Cpu.Use(new CpuOptions { Jit = CpuJit.Off });
        }
        // Where no generated code is made at all, nobody asks for memory.
        Assert.That(asked, Is.EqualTo(RetroCore.NativeCode.ExecutableMemory.IsSupported ? 10 : 0), "the memory was asked for");
    }

    private static (long Generated, long Ran) RunBoth(int seed)
    {
        using JitTestCpu generated = new JitTestCpu(generated: true) { Opens = (seed & 1) != 0 };
        return RunBoth(seed, generated);
    }

    private static (long Generated, long Ran) RunBoth(int seed, JitTestCpu generated, bool client = false, bool comesAndGoes = false)
    {
        Random random = new Random(seed);
        using JitTestCpu plain = new JitTestCpu(generated: false);
        MakeMemory(random, plain.Words);
        plain.Words.CopyTo(generated.Words, 0);
        uint[] registers = new uint[136];
        for (int r = 0; r < registers.Length; r++) registers[r] = Value(random);
        registers[1] = Cached;
        registers[2] = JitTestCpu.Uncached;
        registers[3] = JitTestCpu.Limit;
        registers[4] = Code;
        registers[5] = Cached + 0x1000;
        uint psr = (uint)random.Next(8) | CpuState.PSR_ET | (random.Next(2) == 0 ? CpuState.PSR_S : 0) | ((uint)random.Next(16) << 20) | ((uint)random.Next(16) << 8);
        uint wim = random.Next(3) == 0 ? 1u << random.Next(8) : 0;
        Prepare(plain, registers, psr, wim);
        Prepare(generated, registers, psr, wim);

        // A source of its own, so that the programs are those of the same seed without a client.
        Random clients = new Random(seed);
        if (client)
        {
            plain.Client(true);
            generated.Client(true);
        }

        int level = 0;
        for (int stretch = 0; stretch < 60; stretch++)
        {
            int count = random.Next(4) == 0 ? random.Next(1, 8) : random.Next(1, 400);
            string? refused = RunOrRefuse(plain, count);
            Assert.That(RunOrRefuse(generated, count), Is.EqualTo(refused), $"program {seed}, stretch {stretch}");
            JitTestCpu.AssertSame(plain, generated, $"program {seed}, after stretch {stretch} of {count}");
            if (refused != null || plain.Cpu.State.HaltedFlag != 0) break;
            if (comesAndGoes && clients.Next(4) == 0)
            {
                bool comes = !plain.WantsRecentAddresses;
                plain.Client(comes);
                generated.Client(comes);
            }
            switch (random.Next(9))
            {
                case 8:
                    // Closed by its marks only, as after a change of the page tables: the keys stay.
                    plain.Data.Close();
                    generated.Data.Close();
                    break;
                case 0:
                    plain.CloseWindows();
                    generated.CloseWindows();
                    break;
                case 1:
                    level = random.Next(1, 16);
                    plain.Cpu.RaiseInterrupt(level);
                    generated.Cpu.RaiseInterrupt(level);
                    break;
                case 2:
                    plain.Cpu.ClearInterrupt();
                    generated.Cpu.ClearInterrupt();
                    break;
                default:
                    break;
            }
        }
        return (generated.Cpu.JitInstructions, generated.Ran);
    }

    // A program that runs into its own data can meet a state register the CPU does not have, which its
    // routine refuses with an exception; then both CPUs must refuse it, in the same place.
    private static string? RunOrRefuse(JitTestCpu test, int count)
    {
        try
        {
            test.Run(count);
            return null;
        }
        catch (InvalidOperationException refused)
        {
            return refused.Message;
        }
    }

    private static unsafe void Prepare(JitTestCpu test, uint[] registers, uint psr, uint wim)
    {
        test.Start(Code, psr, Traps);
        for (int r = 0; r < registers.Length; r++) test.Cpu.State.RegFile[r] = registers[r];
        test.Cpu.State.RegFile[0] = 0;
        test.Cpu.State.WIM = wim;
    }

    // Values at the edges of the carries and overflows come more often.
    private static uint Value(Random random) => random.Next(4) switch
    {
        0 => (uint)random.Next(-3, 4),
        1 => 0x8000_0000u + (uint)random.Next(-2, 3),
        2 => 0x7FFF_FFFFu - (uint)random.Next(3),
        _ => (uint)random.NextInt64(1L << 32),
    };

    private static void MakeMemory(Random random, uint[] words)
    {
        for (int i = 0; i < words.Length; i++) words[i] = Value(random);
        for (int i = 0; i < CodeWords; i++) words[(Code / 4) + i] = Instruction(random, i);
        words[(Code / 4) + CodeWords - 2] = Branch(8, false, -(CodeWords - 2));
        words[(Code / 4) + CodeWords - 1] = Nop;
        // Every trap handler goes on behind the instruction: JMPL %l2,%g0; RETT %l2+4.
        for (int trap = 0; trap < 256; trap++)
        {
            int at = (int)(Traps / 4) + (trap * 4);
            words[at] = 0x81C4_8000;
            words[at + 1] = 0x81CC_A004;
            words[at + 2] = Nop;
            words[at + 3] = Nop;
        }
    }

    internal const uint Nop = 0x0100_0000;

    internal static uint Branch(int condition, bool annul, int words) => (annul ? 1u << 29 : 0) | ((uint)condition << 25) | (2u << 22) | ((uint)words & 0x3F_FFFF);

    internal static uint Format3(uint op, uint op3, int rd, int rs1, int rs2) => (op << 30) | ((uint)rd << 25) | (op3 << 19) | ((uint)rs1 << 14) | (uint)rs2;

    internal static uint Format3Immediate(uint op, uint op3, int rd, int rs1, int simm13) => (op << 30) | ((uint)rd << 25) | (op3 << 19) | ((uint)rs1 << 14) | (1u << 13) | ((uint)simm13 & 0x1FFF);

    private static readonly uint[] s_arithmetic =
    {
        0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x0A, 0x0B, 0x0C,
        0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x1A, 0x1B, 0x1C,
        0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x00, 0x02, 0x14, 0x14,
    };

    // Not %g1 to %g5: those stay the addresses the loads, stores and jumps use.
    private static int Destination(Random random) => random.Next(16) == 0 ? 0 : random.Next(6, 32);

    private static uint Instruction(Random random, int index)
    {
        int kind = random.Next(100);
        if (kind < 40)
        {
            uint op3 = s_arithmetic[random.Next(s_arithmetic.Length)];
            int rs1 = random.Next(32);
            return random.Next(2) == 0
                ? Format3(2, op3, Destination(random), rs1, random.Next(32))
                : Format3Immediate(2, op3, Destination(random), rs1, random.Next(3) == 0 ? random.Next(-4096, 4096) : random.Next(-2, 3));
        }
        if (kind < 65)
        {
            // Loads and stores, most of them aligned and in the cached part.
            uint op3 = (uint)random.Next(0, 11);
            if (op3 == 8) op3 = random.Next(2) == 0 ? 0x0Du : 0x0Fu;
            int size = (op3 & 3) switch { 0 => 4, 1 => 1, 2 => 2, _ => 8 };
            int offset = random.Next(-128, 512) * 4;
            offset = random.Next(12) == 0 ? offset + random.Next(4) : offset & -size;
            int address = random.Next(20) switch { 0 => 2, 1 => 3, 2 => 4, < 11 => 5, _ => 1 };
            return Format3Immediate(3, op3, Destination(random), address, offset);
        }
        if (kind < 85)
        {
            // Mostly forward, so that a program gets on.
            int to = random.Next(4) == 0 ? random.Next(CodeWords - 2) : Math.Min(CodeWords - 2, index + random.Next(1, 24));
            return Branch(random.Next(16), random.Next(2) == 0, to - index);
        }
        if (kind < 88) return (1u << 30) | ((uint)(random.Next(CodeWords - 2) - index) & 0x3FFF_FFFF);
        if (kind < 90)
        {
            return random.Next(4) switch
            {
                0 => Format3Immediate(2, 0x38, 0, 15, 8),                                    // retl
                1 => Format3Immediate(2, 0x38, 0, 15, 12),
                2 => Format3Immediate(2, 0x38, 15, 4, random.Next(CodeWords - 2) * 4),       // call through %g4
                _ => Format3Immediate(2, 0x38, Destination(random), 4, (random.Next(CodeWords - 2) * 4) + (random.Next(4) == 0 ? 2 : 0)),
            };
        }
        if (kind < 95) return Format3Immediate(2, random.Next(2) == 0 ? 0x3Cu : 0x3Du, Destination(random), random.Next(32), random.Next(-64, 64));
        if (kind < 98) return (uint)Destination(random) << 25 | (4u << 22) | (uint)random.Next(1 << 22);
        return random.Next(5) switch
        {
            0 => Format3(2, 0x28, Destination(random), 0, 0),                                // rd %y
            1 => Format3(2, 0x30, 0, random.Next(32), random.Next(32)),                      // wr %y
            2 => Format3(2, 0x3A, random.Next(16), 0, 0) | (1u << 13),                       // Ticc
            3 => Format3Immediate(2, 0x3B, 0, 4, 0),                                         // flush
            _ => Format3(2, 0x29, Destination(random), 0, 0),                                // rd %psr
        };
    }
}
