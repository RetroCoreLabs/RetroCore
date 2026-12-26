//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Iced (https://github.com/icedland/iced, MIT): the x86-64 assembler used to write the code.
//   Windows VirtualAlloc / VirtualProtect / FlushInstructionCache (Win32 memory API): the code
//   is written into read-write pages, then the pages are made execute-read before the first call.
//

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Iced.Intel;
using NUnit.Framework;
using static Iced.Intel.AssemblerRegisters;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Measurements for the RISC-V JIT plan: what generated x86-64 machine code would gain, before
/// anything is built. Nothing here is used by the hart.
/// </summary>
/// <remarks>
/// <para>
/// The questions: what calling generated code from .NET costs (it is reached through an
/// unmanaged function pointer), how fast the code itself runs against a decoded run of the same
/// instructions, how long writing one block takes, how fast the boot's hottest loop runs, and
/// what leaving a block at an indirect jump costs. The code is written by hand with Iced for
/// the J1 test run (ADDI, ADD, SLLI, XOR repeated, 20 instructions, then a jump back), with the
/// four guest registers held in host registers for the whole block: the most any JIT could do
/// for this run. Every measurement checks its result against the decoded run, so code that
/// computes nothing is not timed.
/// </para>
/// <para>
/// Windows only (VirtualAlloc); elsewhere the tests fail and say so.
/// </para>
/// </remarks>
[TestFixture]
[Explicit("Timing measurements for the JIT plan, about ten seconds. Run by name: dotnet test --filter FullyQualifiedName~CpuRiscVNativeCodeTests")]
public unsafe class CpuRiscVNativeCodeTests
{
    private const int Instructions = 20;
    private const int Times = 1_000_000;
    private const uint MemCommitReserve = 0x3000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;
    private const uint PageExecuteRead = 0x20;

    // The boot loop's addresses: the code at the same page offset as in the boot (0x45E), its
    // exit, the Sv39 root table, and the two arrays it reads.
    private const uint LoopRootTable = 0x8000;
    private const uint LoopHead = 0x2045E;
    private const uint LoopExit = LoopHead + 0x4A;
    private const uint LoopArrayA = 0x10_0000;
    private const uint LoopArrayB = 0x40_0000;

    // The block-exit program: 64 blocks 256 bytes apart, the address they all stop at, and the
    // size of the target table (entries of guest PC, host code address).
    private const uint ExitBase = 0x1_0000;
    private const int ExitSpacing = 256;
    private const int ExitBlocks = 64;
    private const uint ExitStop = ExitBase + ExitBlocks * ExitSpacing;
    private const int TableEntries = 8192;
    private const ulong LcgMultiplier = 6364136223846793005ul;

    // ADDI x10, x10, 1 / ADD x11, x11, x10 / SLLI x12, x11, 1 / XOR x13, x12, x10, repeated.
    private static readonly uint[] s_words = { 0x00150513u, 0x00A585B3u, 0x00159613u, 0x00A646B3u };

    // The boot loop, word for word as RiscVBootSpeedTests listed it from physical 0x806AB45E on
    // 2026-10-31 (offset from the loop head, instruction; 16-bit words are C instructions).
    private static readonly (uint Offset, uint Word)[] s_bootLoop =
    {
        (0x00, 0x000EBE03u),   // ld     t3, 0(t4)
        (0x04, 0x639Cu),       // c.ld   a5, 0(a5)
        (0x06, 0x2885u),       // c.addiw a7, 1
        (0x08, 0x0EA1u),       // c.addi t4, 8
        (0x0A, 0x03C78833u),   // mul    a6, a5, t3
        (0x0E, 0x03C7B7B3u),   // mulhu  a5, a5, t3
        (0x12, 0x9342u),       // c.add  t1, a6
        (0x14, 0x01033833u),   // sltu   a6, t1, a6
        (0x18, 0x97BAu),       // c.add  a5, a4
        (0x1A, 0x97C2u),       // c.add  a5, a6
        (0x1C, 0x40E78E33u),   // sub    t3, a5, a4
        (0x20, 0x001E3E13u),   // sltiu  t3, t3, 1
        (0x24, 0x01C87833u),   // and    a6, a6, t3
        (0x28, 0x00E7B733u),   // sltu   a4, a5, a4
        (0x2C, 0x01076733u),   // or     a4, a4, a6
        (0x30, 0x9FBAu),       // c.add  t6, a4
        (0x32, 0x873Eu),       // c.mv   a4, a5
        (0x34, 0x011F6B63u),   // bltu   t5, a7, exit
        (0x38, 0x411F07BBu),   // subw   a5, t5, a7
        (0x3C, 0x02079813u),   // slli   a6, a5, 32
        (0x40, 0x01D85793u),   // srli   a5, a6, 29
        (0x44, 0x97B2u),       // c.add  a5, a2
        (0x46, 0xFAD8EDE3u),   // bltu   a7, a3, head
    };

    /// <summary>
    /// What one call costs: a managed function pointer to a C# method (how a decoded run calls each
    /// handler), and an unmanaged function pointer to generated code, with and without the
    /// transition the runtime makes around an unmanaged call.
    /// </summary>
    [Test]
    public void CallCost_ManagedPointer_AgainstGeneratedCode()
    {
        RequireWindows();
        const int Calls = 20_000_000;
        nint code = WriteCode(Return1(), out nuint size);
        try
        {
            CpuStateRiscV state = default;
            byte* at = (byte*)Unsafe.AsPointer(ref Unsafe.As<CpuStateRiscV, byte>(ref state));   // a local: it does not move
            delegate*<ref CpuStateRiscV, uint, void> managed = &Touch;
            delegate* unmanaged<byte*, int> native = (delegate* unmanaged<byte*, int>)code;
            delegate* unmanaged[SuppressGCTransition]<byte*, int> nativeNoTransition = (delegate* unmanaged[SuppressGCTransition]<byte*, int>)code;

            double[] ns = new double[3];
            long check = 0;
            for (int round = 0; round < 2; round++)   // the first round is the warm-up
            {
                Stopwatch clock = Stopwatch.StartNew();
                for (int i = 0; i < Calls; i++) managed(ref state, (uint)i);
                ns[0] = clock.Elapsed.TotalMilliseconds * 1e6 / Calls;

                clock.Restart();
                for (int i = 0; i < Calls; i++) check += native(at);
                ns[1] = clock.Elapsed.TotalMilliseconds * 1e6 / Calls;

                clock.Restart();
                for (int i = 0; i < Calls; i++) check += nativeNoTransition(at);
                ns[2] = clock.Elapsed.TotalMilliseconds * 1e6 / Calls;
            }

            TestContext.Out.WriteLine($"ns per call: managed function pointer {ns[0]:F2}, generated code {ns[1]:F2}, generated code without the GC transition {ns[2]:F2}");
            Assert.That(check, Is.EqualTo(4L * Calls), "the generated code returned 1 on every call");
            Assert.That(state.X10, Is.EqualTo((ulong)(Calls - 1)), "the managed call ran every time");
        }
        finally
        {
            FreeCode(code);
        }
    }

    /// <summary>
    /// How fast the block runs as generated code, against the decoded run of the same 21
    /// instructions: one call per pass through the block (as a JIT without chaining would run
    /// it), and every pass inside one call (as with chaining, no call at all).
    /// </summary>
    [Test]
    public void RunSpeed_DecodedRun_AgainstGeneratedCode()
    {
        RequireWindows();

        // The decoded run: the 20 instructions, then JAL x0 back to the first.
        RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.SystemBus();
        byte[] ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, CpuLevel.RV64GC);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        for (int i = 0; i < Instructions; i++) Put(ram, (uint)i * 4, s_words[i % s_words.Length]);
        Put(ram, Instructions * 4, 0x0000006Fu | Jump(-Instructions * 4));
        hart.State.PC = 0;
        for (int i = 0; i < Times; i++) hart.ExecuteBlock(1000);   // warm up: long enough for the runtime to finish optimising it
        ClearRegisters(ref hart.State);
        Stopwatch clock = Stopwatch.StartNew();
        long steps = 0;
        for (int i = 0; i < Times; i++) steps += hart.ExecuteBlock(1000);
        double decoded = clock.Elapsed.TotalMilliseconds * 1e6 / steps;
        Assert.That(steps, Is.EqualTo((long)Times * (Instructions + 1)));

        CpuRiscV cpu = new CpuRiscV(new TestBus(), CpuLevel.RV64GC);
        cpu.Reset();
        nint perCall = WriteCode(Block(loop: false), out _);
        nint looped = WriteCode(Block(loop: true), out _);
        try
        {
            delegate* unmanaged[SuppressGCTransition]<byte*, int, int> once = (delegate* unmanaged[SuppressGCTransition]<byte*, int, int>)perCall;
            delegate* unmanaged[SuppressGCTransition]<byte*, int, int> many = (delegate* unmanaged[SuppressGCTransition]<byte*, int, int>)looped;
            double native;
            double nativeLooped;
            // The state holds references (the CSR file, the bus), so it is reached as bytes, pinned for the calls.
            fixed (byte* s = &Unsafe.As<CpuStateRiscV, byte>(ref cpu.State))
            {
                for (int i = 0; i < Times; i++) once(s, 1);
                ClearRegisters(ref cpu.State);
                long nativeSteps = 0;
                clock.Restart();
                for (int i = 0; i < Times; i++) nativeSteps += once(s, 1);
                native = clock.Elapsed.TotalMilliseconds * 1e6 / nativeSteps;
                Assert.That(nativeSteps, Is.EqualTo(steps), "one call per pass ran every instruction");
                AssertSameRegisters(ref cpu.State, ref hart.State, "one call per pass");

                many(s, Times);
                ClearRegisters(ref cpu.State);
                clock.Restart();
                long loopedSteps = many(s, Times);
                nativeLooped = clock.Elapsed.TotalMilliseconds * 1e6 / loopedSteps;
                Assert.That(loopedSteps, Is.EqualTo(steps), "every pass in one call ran every instruction");
                AssertSameRegisters(ref cpu.State, ref hart.State, "every pass in one call");
            }

            TestContext.Out.WriteLine($"ns per instruction: decoded run {decoded:F2}; generated code, one call per pass {native:F2} ({decoded / native:F1}x); generated code, every pass in one call {nativeLooped:F2} ({decoded / nativeLooped:F1}x)");
        }
        finally
        {
            FreeCode(perCall);
            FreeCode(looped);
        }
    }

    /// <summary>
    /// How long writing one block takes: assembling the 21 instructions with Iced, and copying the
    /// bytes into a fresh page and making it executable. The second is what a JIT does per page
    /// of code, not per block, so it is timed on its own.
    /// </summary>
    [Test]
    public void WriteCost_PerBlock()
    {
        RequireWindows();
        const int Blocks = 300;
        double[] assemble = new double[Blocks];
        double[] install = new double[Blocks];
        for (int b = 0; b < Blocks; b++)
        {
            Stopwatch clock = Stopwatch.StartNew();
            byte[] bytes = Block(loop: false);
            assemble[b] = clock.Elapsed.TotalMilliseconds * 1000.0;
            clock.Restart();
            nint code = WriteCode(bytes, out _);
            install[b] = clock.Elapsed.TotalMilliseconds * 1000.0;
            FreeCode(code);
            Assert.That(bytes.Length, Is.GreaterThan(Instructions * 3), "the block holds the instructions");
        }

        Array.Sort(assemble);
        Array.Sort(install);
        TestContext.Out.WriteLine($"us per block of {Instructions + 1} instructions: assemble median {assemble[Blocks / 2]:F1} (90th percentile {assemble[Blocks * 9 / 10]:F1}, first {assemble[Blocks - 1]:F0} slowest); new executable page median {install[Blocks / 2]:F1}");
    }

    /// <summary>
    /// The hottest loop of the Debian desktop boot (the two hottest decoded runs, a multi-word
    /// multiply with carries at physical 0x806AB45E, 23 instructions with two loads), run in
    /// S-mode with Sv39 paging and PMP on: the decoded runs against hand-written x86-64 shaped as a
    /// JIT would make it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The generated code keeps the eleven guest registers the loop uses in host registers, checks
    /// each load inline against a 256-entry table of page to host-address offsets (a miss, or a
    /// misaligned address, leaves the block with the exact PC and step count), stops when its step
    /// budget would run out, and is called with a budget of 500, as the machine hands out about
    /// 526 per run. On a miss the C# side fills the entry and single-steps the hart back to the loop
    /// head; the hart state is shared, so both sides run the same machine. The table entry is filled
    /// knowing the test maps every page to itself; a real JIT fills it from the page walk and the
    /// PMP check. The counters a JIT keeps per call (minstret, mcycle) are added by the C# side after
    /// each call.
    /// </para>
    /// <para>
    /// The final registers and the step count must be the same both ways.
    /// </para>
    /// </remarks>
    [Test]
    public void BootLoop_DecodedRun_AgainstGeneratedCode()
    {
        RequireWindows();
        const int Iterations = 200_000;
        const int Passes = 10;
        const int Budget = 500;

        RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.SystemBus();
        byte[] ram = new byte[16 * 1024 * 1024];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, Xlen.Rv64, CpuLevel.RV64GC.ToExtensions() | IsaExtensions.S);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        Put(ram, LoopRootTable, 0xCFu);                                     // V R W X A D: gigapage 0 -> PA 0
        csrs.Write(CSRFile.SATP, (8ul << 60) | (LoopRootTable >> 12));
        hart.State.PrivMode = CpuStateRiscV.PRIV_S;

        for (int i = 0; i < s_bootLoop.Length; i++)
        {
            uint at = LoopHead + s_bootLoop[i].Offset;
            uint word = s_bootLoop[i].Word;
            ram[at] = (byte)word;
            ram[at + 1] = (byte)(word >> 8);
            if ((word & 3u) == 3u)
            {
                ram[at + 2] = (byte)(word >> 16);
                ram[at + 3] = (byte)(word >> 24);
            }
        }
        Put(ram, LoopExit, 0x0000006Fu);                                    // JAL x0, 0: never run, the test stops there
        ulong seed = 0x9E37_79B9_7F4A_7C15ul;
        for (uint at = LoopArrayA; at < LoopArrayB + (Iterations + 1) * 8; at += 8)
        {
            seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17;
            for (int b = 0; b < 8; b++) ram[at + b] = (byte)(seed >> (8 * b));
        }

        // The decoded runs, as RiscVVirt.Run drives them.
        double decoded = 0;
        long decodedSteps = 0;
        ulong[] want = new ulong[32];
        for (int round = 0; round < 2; round++)   // the first round is the warm-up
        {
            Stopwatch clock = Stopwatch.StartNew();
            decodedSteps = 0;
            for (int p = 0; p < Passes; p++)
            {
                StartLoop(ref hart.State, Iterations);
                long calls = 0;
                while (hart.State.PC != LoopExit)
                {
                    decodedSteps += hart.ExecuteBlock(Budget);
                    if (++calls > 4L * Iterations * 23) Assert.Fail($"decoded runs did not leave the loop: pc=0x{hart.State.PC:X}, a7={hart.State.X17}, mcause=0x{csrs.Mcause:X}, scause=0x{csrs.Scause:X}");
                }
            }
            decoded = clock.Elapsed.TotalMilliseconds * 1e6 / decodedSteps;
        }
        for (int r = 0; r < 32; r++) want[r] = Unsafe.Add(ref hart.State.X0, r);
        Assert.That(decodedSteps, Is.EqualTo((long)Passes * Iterations * 23), "23 instructions per iteration");

        nint code = WriteCode(BootLoop(), out _);
        nint table = Marshal.AllocHGlobal(256 * 16);
        try
        {
            delegate* unmanaged[SuppressGCTransition]<byte*, long*, long, ulong*, long> loop = (delegate* unmanaged[SuppressGCTransition]<byte*, long*, long, ulong*, long>)code;
            long* tlb = (long*)table;
            ulong miss = 0;
            long nativeSteps = 0;
            long misses = 0;
            double native = 0;
            fixed (byte* ramBase = ram)
            fixed (byte* s = &Unsafe.As<CpuStateRiscV, byte>(ref hart.State))
            {
                for (int round = 0; round < 2; round++)   // the first round is the warm-up
                {
                    Stopwatch clock = Stopwatch.StartNew();
                    nativeSteps = 0;
                    misses = 0;
                    for (int p = 0; p < Passes; p++)
                    {
                        for (int e = 0; e < 256; e++) tlb[2 * e] = -1;   // every pass starts with an empty table
                        StartLoop(ref hart.State, Iterations);
                        long calls = 0;
                        while (hart.State.PC != LoopExit)
                        {
                            if (++calls > 4L * Iterations * 23) Assert.Fail($"generated code did not leave the loop: pc=0x{hart.State.PC:X}, a7={hart.State.X17}, misses={misses}");
                            miss = ulong.MaxValue;   // only a missed load writes it; a budget exit also leaves at the head
                            long steps = loop(s, tlb, Budget, &miss);
                            csrs.Minstret += csrs.InstretStep * (ulong)steps;
                            csrs.Mcycle += csrs.CycleStep * (ulong)steps;
                            nativeSteps += steps;
                            if (miss == ulong.MaxValue) continue;
                            // A load missed the table: fill the entry for its page, step back to the loop head.
                            misses++;
                            int slot = (int)((miss >> 12) & 255);
                            tlb[2 * slot] = (long)(miss & ~0xFFFul);
                            tlb[2 * slot + 1] = (long)ramBase;
                            int stepped = 0;
                            while (hart.State.PC != LoopHead && hart.State.PC != LoopExit)
                            {
                                nativeSteps += hart.ExecuteOne();
                                if (++stepped > 100) Assert.Fail($"single steps after a miss did not reach the loop head: pc=0x{hart.State.PC:X}, miss=0x{miss:X}, scause=0x{csrs.Scause:X}");
                            }
                        }
                    }
                    native = clock.Elapsed.TotalMilliseconds * 1e6 / nativeSteps;
                }
            }

            Assert.That(nativeSteps, Is.EqualTo(decodedSteps), "the same number of instructions both ways");
            for (int r = 0; r < 32; r++) Assert.That(Unsafe.Add(ref hart.State.X0, r), Is.EqualTo(want[r]), $"x{r} the same both ways");
            TestContext.Out.WriteLine($"boot loop, ns per instruction: decoded runs {decoded:F2}; generated code {native:F2} ({decoded / native:F1}x); {misses} table misses in the last {Passes} passes of {Iterations} iterations");
        }
        finally
        {
            FreeCode(code);
            Marshal.FreeHGlobal(table);
        }
    }

    /// <summary>
    /// What leaving a block costs. Over the boot, blocks that run through direct branches inside a
    /// page average 55 instructions and 95% of them end at an indirect jump or a return. This runs
    /// 64 blocks of real RISC-V code, each ending in a JALR to the next, three ways: the decoded
    /// runs; one generated function per block that goes back to C# at every JALR (C# checks for an
    /// interrupt, looks the target up and calls the next block); and generated blocks that keep the
    /// guest registers in host registers from block to block and look the JALR target up
    /// themselves, going back to C# only when the step budget runs out.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each block is W instructions of ALU work (W is 8, then 48), a counter that ends the run, and
    /// six instructions that pick the next block and jump to it: an LCG step (MUL, ADDI), the
    /// block number from it, then SLLI, ADD and JALR. The next block is either the following one
    /// in a fixed cycle (the host can predict the jump) or picked from the top bits of the LCG (it
    /// cannot). From the two block lengths, the time per block splits into a cost per instruction
    /// and a cost per block exit.
    /// </para>
    /// <para>
    /// Both generated forms look the target up in the same kind of table: 8192 entries of guest PC
    /// and host address, indexed by PC bits 13:1, filled by C# on a miss. The table is keyed on the
    /// virtual PC, which a real JIT may do only if it empties the table when the mapping changes
    /// (SATP writes, SFENCE.VMA). The generated blocks also read the hart's trap-pending byte at
    /// the start of each block, as a real one would read an interrupt-request flag. The hart runs in
    /// S-mode with Sv39 and PMP on. Registers, PC and step count must be the same all three ways.
    /// </para>
    /// </remarks>
    [Test]
    public void BlockExit_ReturnToCSharp_AgainstLookupInGeneratedCode()
    {
        RequireWindows();
        int[] works = { 8, 48 };
        string[] ways = { "decoded runs", "back to C# at every JALR", "target looked up in generated code" };
        for (int order = 0; order < 2; order++)
        {
            bool random = order == 1;
            double[] perBlock = new double[works.Length * 3];
            for (int w = 0; w < works.Length; w++)
            {
                MeasureExits(works[w], random, perBlock.AsSpan(w * 3, 3));
            }
            TestContext.Out.WriteLine(random ? "next block picked from the LCG (unpredictable jumps):" : "next block in a fixed cycle (predictable jumps):");
            int shortLength = works[0] + 8;
            int longLength = works[1] + 8;
            for (int way = 0; way < 3; way++)
            {
                double t1 = perBlock[way];
                double t2 = perBlock[3 + way];
                double perInstruction = (t2 - t1) / (longLength - shortLength);
                double perExit = t1 - shortLength * perInstruction;
                TestContext.Out.WriteLine($"  {ways[way]}: ns per block of {shortLength} instructions {t1:F2}, of {longLength} {t2:F2}; so {perInstruction:F2} ns per instruction and {perExit:F2} ns per block exit");
            }
        }
    }

    // Sets the registers the boot loop reads on entry, as the code before it in the kernel does,
    // and puts the hart at the loop head; the loop then runs count times and leaves at LoopExit.
    private static void StartLoop(ref CpuStateRiscV s, int count)
    {
        for (int r = 1; r < 32; r++) Unsafe.Add(ref s.X0, r) = 0;
        s.X29 = LoopArrayA;                          // t4: walks array A upward
        s.X12 = LoopArrayB;                          // a2: base of array B, walked downward through a5
        s.X15 = LoopArrayB + (ulong)count * 8;       // a5: B's element for the first iteration
        s.X30 = (ulong)count;                        // t5
        s.X13 = (ulong)count;                        // a3: the loop bound
        s.PC = LoopHead;
    }

    // The boot loop as x86-64, shaped as a JIT would make it. Windows x64: rcx = state bytes,
    // rdx = the page table (256 entries of page tag, host offset), r8 = step budget, r9 = where a
    // missed load's address goes. Returns the guest instructions run; PC is stored on every exit.
    // Guest to host: t4 r8, a5 r9, a7 r10, t3 r11, a6 r12, t1 r13, a4 r14, t6 r15, t5 rsi, a3 rdi,
    // a2 rbx; rbp = table; rax and rdx are free for the checks and MULHU (rdx:rax).
    private static byte[] BootLoop()
    {
        CpuStateRiscV p = default;
        int pc = Offset(ref p, ref p.PC);
        AssemblerRegister64[] host = { r8, r9, r10, r11, r12, r13, r14, r15, rsi, rdi, rbx };
        int[] guest = { 29, 15, 17, 28, 16, 6, 14, 31, 30, 13, 12 };

        Assembler a = new Assembler(64);
        Label top = a.CreateLabel(), missA = a.CreateLabel(), missB = a.CreateLabel();
        Label takenExit = a.CreateLabel(), fallExit = a.CreateLabel(), budgetExit = a.CreateLabel(), store = a.CreateLabel();
        a.push(rbx); a.push(rbp); a.push(rsi); a.push(rdi); a.push(r12); a.push(r13); a.push(r14); a.push(r15);
        a.sub(rsp, 32);
        a.mov(__qword_ptr[rsp], r8);         // budget left
        a.mov(__qword_ptr[rsp + 16], r8);    // budget at entry
        a.mov(__qword_ptr[rsp + 8], r9);     // where a miss address goes
        a.mov(rbp, rdx);
        for (int i = 0; i < host.Length; i++) a.mov(host[i], __qword_ptr[rcx + Offset(ref p, ref Unsafe.Add(ref p.X0, guest[i]))]);

        a.Label(ref top);
        TableLoad(a, r11, r8, missA);        // ld t3, 0(t4)
        TableLoad(a, r9, r9, missB);         // c.ld a5, 0(a5)
        a.add(r10d, 1); a.movsxd(r10, r10d); // c.addiw a7, a7, 1
        a.add(r8, 8);                        // c.addi t4, t4, 8
        a.mov(r12, r9); a.imul(r12, r11);    // mul a6, a5, t3
        a.mov(rax, r9); a.mul(r11); a.mov(r9, rdx);              // mulhu a5, a5, t3
        a.add(r13, r12);                     // c.add t1, t1, a6
        a.cmp(r13, r12); a.setb(al); a.movzx(r12d, al);          // sltu a6, t1, a6
        a.add(r9, r14);                      // c.add a5, a5, a4
        a.add(r9, r12);                      // c.add a5, a5, a6
        a.mov(r11, r9); a.sub(r11, r14);     // sub t3, a5, a4
        a.test(r11, r11); a.sete(al); a.movzx(r11d, al);         // sltiu t3, t3, 1
        a.and(r12, r11);                     // and a6, a6, t3
        a.cmp(r9, r14); a.setb(al); a.movzx(r14d, al);           // sltu a4, a5, a4
        a.or(r14, r12);                      // or a4, a4, a6
        a.add(r15, r14);                     // c.add t6, t6, a4
        a.mov(r14, r9);                      // c.mv a4, a5
        a.cmp(rsi, r10); a.jb(takenExit);    // bltu t5, a7, exit
        a.mov(r9d, esi); a.sub(r9d, r10d); a.movsxd(r9, r9d);    // subw a5, t5, a7
        a.mov(r12, r9); a.shl(r12, 32);      // slli a6, a5, 32
        a.mov(r9, r12); a.shr(r9, 29);       // srli a5, a6, 29
        a.add(r9, rbx);                      // c.add a5, a5, a2
        a.cmp(r10, rdi); a.jae(fallExit);    // bltu a7, a3, head (not taken: leave)
        a.sub(__qword_ptr[rsp], 23);         // a whole iteration ran
        a.cmp(__qword_ptr[rsp], 23);
        a.jl(budgetExit);                    // not room for another
        a.jmp(top);

        Exit(a, missA, LoopHead, 0, r8, store);           // nothing of this iteration ran
        Exit(a, missB, LoopHead + 4, 1, r9, store);       // the first load ran
        Exit(a, takenExit, LoopExit, 18, null, store);
        Exit(a, fallExit, LoopExit, 23, null, store);
        Exit(a, budgetExit, LoopHead, 0, null, store);

        a.Label(ref store);
        for (int i = 0; i < host.Length; i++) a.mov(__qword_ptr[rcx + Offset(ref p, ref Unsafe.Add(ref p.X0, guest[i]))], host[i]);
        a.add(rsp, 32);
        a.pop(r15); a.pop(r14); a.pop(r13); a.pop(r12); a.pop(rdi); a.pop(rsi); a.pop(rbp); a.pop(rbx);
        a.ret();
        return Assemble(a);

        // Leaves with PC, and the steps (budget used plus those of this iteration) in rax.
        void Exit(Assembler x, Label at, uint guestPc, int extra, AssemblerRegister64? missed, Label common)
        {
            x.Label(ref at);
            if (missed is AssemblerRegister64 m)
            {
                x.mov(rax, __qword_ptr[rsp + 8]);
                x.mov(__qword_ptr[rax], m);
            }
            x.mov(__qword_ptr[rcx + pc], (int)guestPc);
            x.mov(rax, __qword_ptr[rsp + 16]);
            x.sub(rax, __qword_ptr[rsp]);
            x.add(rax, extra);
            x.jmp(common);
        }
    }

    // An aligned 8-byte load through the page table: the page tag keeps the address's low three
    // bits, so a misaligned address never matches and leaves through miss, as does an unknown page.
    private static void TableLoad(Assembler a, AssemblerRegister64 into, AssemblerRegister64 address, Label miss)
    {
        a.mov(rax, address);
        a.shr(rax, 12);
        a.movzx(eax, al);
        a.shl(eax, 4);
        a.mov(rdx, address);
        a.and(rdx, unchecked((int)0xFFFF_F007));
        a.cmp(__qword_ptr[rbp + rax], rdx);
        a.jne(miss);
        a.mov(rax, __qword_ptr[rbp + rax + 8]);
        a.mov(into, __qword_ptr[address + rax]);
    }

    // Runs the block-exit program with blocks of work + 8 instructions the three ways and writes
    // the ns per block of each into perBlock, checking all three end the same.
    private static void MeasureExits(int work, bool random, Span<double> perBlock)
    {
        const int Blocks = 500_000;
        const int Budget = 500;
        int length = work + 8;
        long wantSteps = (long)(Blocks - 1) * length + work + 3;   // the last block leaves after its counter: work, ADDI, BNE, JAL

        byte[] ram = new byte[16 * 1024 * 1024];
        CpuRiscV hart = PagedHart(ram);
        CSRFile csrs = hart.State.Csrs;
        for (int b = 0; b < ExitBlocks; b++) WriteExitBlock(ram, b, work, random);
        Put(ram, ExitStop, 0x0000006Fu);                                    // JAL x0, 0: never run, the runs stop there

        // The decoded runs, as RiscVVirt.Run drives them.
        long steps = 0;
        for (int round = 0; round < 2; round++)   // the first round is the warm-up
        {
            StartExits(ref hart.State, random, Blocks);
            Stopwatch clock = Stopwatch.StartNew();
            steps = 0;
            long calls = 0;
            while (hart.State.PC != ExitStop)
            {
                steps += hart.ExecuteBlock(Budget);
                if (++calls > 2 * wantSteps) Assert.Fail($"decoded runs did not stop: pc=0x{hart.State.PC:X}, scause=0x{csrs.Scause:X}");
            }
            perBlock[0] = clock.Elapsed.TotalMilliseconds * 1e6 / Blocks;
        }
        Assert.That(steps, Is.EqualTo(wantSteps), "decoded runs: step count");
        ulong[] want = new ulong[32];
        for (int r = 0; r < 32; r++) want[r] = Unsafe.Add(ref hart.State.X0, r);

        nint returning = WriteCode(ExitBlocksReturning(work, random, out int[] returningAt), out _);
        nint chained = WriteCode(ExitBlocksChained(work, random, out int chainedEntry, out int[] chainedAt), out _);
        nint tableMemory = Marshal.AllocHGlobal(TableEntries * 16);
        try
        {
            long* table = (long*)tableMemory;
            delegate* unmanaged[SuppressGCTransition]<byte*, long*, long, long> enter = (delegate* unmanaged[SuppressGCTransition]<byte*, long*, long, long>)(chained + chainedEntry);
            fixed (byte* s = &Unsafe.As<CpuStateRiscV, byte>(ref hart.State))
            {
                // One function per block; C# runs blocks while a whole one fits in the budget.
                for (int round = 0; round < 2; round++)
                {
                    ClearTable(table);
                    StartExits(ref hart.State, random, Blocks);
                    Stopwatch clock = Stopwatch.StartNew();
                    steps = 0;
                    long calls = 0;
                    while (hart.State.PC != ExitStop)
                    {
                        long left = Budget;
                        while (left >= length)
                        {
                            if ((csrs.Mip & csrs.Mie) != 0) break;
                            ulong pc = hart.State.PC;
                            if (pc == ExitStop) break;
                            long* entry = table + 2 * (int)((pc >> 1) & (TableEntries - 1));
                            if ((ulong)entry[0] != pc) Fill(entry, pc, returning, returningAt);
                            left -= ((delegate* unmanaged[SuppressGCTransition]<byte*, long>)(nint)entry[1])(s);
                        }
                        long used = Budget - left;
                        csrs.Minstret += csrs.InstretStep * (ulong)used;
                        csrs.Mcycle += csrs.CycleStep * (ulong)used;
                        steps += used;
                        if (++calls > 2 * wantSteps) Assert.Fail($"blocks returning to C# did not stop: pc=0x{hart.State.PC:X}");
                    }
                    perBlock[1] = clock.Elapsed.TotalMilliseconds * 1e6 / Blocks;
                }
                AssertSameExits(ref hart.State, want, steps, wantSteps, "back to C# at every JALR");

                // The chained blocks; C# only makes sure the first block of each call is in the table.
                for (int round = 0; round < 2; round++)
                {
                    ClearTable(table);
                    StartExits(ref hart.State, random, Blocks);
                    Stopwatch clock = Stopwatch.StartNew();
                    steps = 0;
                    long calls = 0;
                    while (hart.State.PC != ExitStop)
                    {
                        ulong pc = hart.State.PC;
                        long* entry = table + 2 * (int)((pc >> 1) & (TableEntries - 1));
                        if ((ulong)entry[0] != pc) Fill(entry, pc, chained, chainedAt);
                        long used = enter(s, table, Budget);
                        csrs.Minstret += csrs.InstretStep * (ulong)used;
                        csrs.Mcycle += csrs.CycleStep * (ulong)used;
                        steps += used;
                        if (++calls > 2 * wantSteps) Assert.Fail($"chained blocks did not stop: pc=0x{hart.State.PC:X}");
                    }
                    perBlock[2] = clock.Elapsed.TotalMilliseconds * 1e6 / Blocks;
                }
                AssertSameExits(ref hart.State, want, steps, wantSteps, "target looked up in generated code");
            }
        }
        finally
        {
            FreeCode(returning);
            FreeCode(chained);
            Marshal.FreeHGlobal(tableMemory);
        }
    }

    // A hart in S-mode with Sv39 on (one gigapage mapping the first GiB to itself) and PMP
    // allowing everything, over ram at physical 0.
    private static CpuRiscV PagedHart(byte[] ram)
    {
        RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.SystemBus();
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, Xlen.Rv64, CpuLevel.RV64GC.ToExtensions() | IsaExtensions.S);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        CSRFile csrs = hart.State.Csrs;
        csrs.Write(CSRFile.PMPADDR0, 0x003F_FFFF_FFFF_FFFFul);
        csrs.Write(CSRFile.PMPCFG0, (ulong)(CSRFile.PMP_A_NAPOT | CSRFile.PMP_R | CSRFile.PMP_W | CSRFile.PMP_X));
        Put(ram, LoopRootTable, 0xCFu);                                     // V R W X A D: gigapage 0 -> PA 0
        csrs.Write(CSRFile.SATP, (8ul << 60) | (LoopRootTable >> 12));
        hart.State.PrivMode = CpuStateRiscV.PRIV_S;
        return hart;
    }

    // Block b of the exit program. x10..x13 do the work, x20 counts the blocks down, x9 is the
    // LCG (x18 its multiplier, 1 for the fixed cycle), x19 the base of the blocks, x5 the target.
    private static void WriteExitBlock(byte[] ram, int b, int work, bool random)
    {
        uint at = ExitBase + (uint)(b * ExitSpacing);
        for (int i = 0; i < work; i++, at += 4) Put(ram, at, s_words[i % s_words.Length]);
        Put(ram, at, IType(0x13u, 20, 0u, 20, -1)); at += 4;                      // addi x20, x20, -1
        Put(ram, at, BType(1u, 20, 0, 8)); at += 4;                               // bne  x20, x0, +8
        Put(ram, at, 0x0000006Fu | Jump((int)(ExitStop - at))); at += 4;          // jal  x0, stop
        Put(ram, at, RType(1u, 18, 9, 0u, 9, 0x33u)); at += 4;                    // mul  x9, x9, x18
        Put(ram, at, IType(0x13u, 9, 0u, 9, 1)); at += 4;                         // addi x9, x9, 1
        Put(ram, at, random ? IType(0x13u, 5, 5u, 9, 58)                          // srli x5, x9, 58
                            : IType(0x13u, 5, 7u, 9, 63)); at += 4;               // andi x5, x9, 63
        Put(ram, at, IType(0x13u, 5, 1u, 5, 8)); at += 4;                         // slli x5, x5, 8
        Put(ram, at, RType(0u, 19, 5, 0u, 5, 0x33u)); at += 4;                    // add  x5, x5, x19
        Put(ram, at, IType(0x67u, 0, 0u, 5, 0));                                  // jalr x0, 0(x5)
    }

    private static void StartExits(ref CpuStateRiscV s, bool random, int blocks)
    {
        for (int r = 1; r < 32; r++) Unsafe.Add(ref s.X0, r) = 0;
        s.X18 = random ? LcgMultiplier : 1ul;
        s.X19 = ExitBase;
        s.X20 = (ulong)blocks;
        s.PC = ExitBase;
    }

    private static void AssertSameExits(ref CpuStateRiscV s, ulong[] want, long steps, long wantSteps, string how)
    {
        Assert.That(steps, Is.EqualTo(wantSteps), $"{how}: step count");
        Assert.That(s.PC, Is.EqualTo((ulong)ExitStop), $"{how}: pc");
        for (int r = 0; r < 32; r++) Assert.That(Unsafe.Add(ref s.X0, r), Is.EqualTo(want[r]), $"{how}: x{r} the same as the decoded runs");
    }

    private static void ClearTable(long* table)
    {
        for (int e = 0; e < TableEntries; e++) table[2 * e] = -1;
    }

    // Fills a table entry for the block starting at pc with its host code address.
    private static void Fill(long* entry, ulong pc, nint code, int[] blockAt)
    {
        ulong offset = pc - ExitBase;
        Assert.That(offset % ExitSpacing, Is.EqualTo(0ul), $"a jump target that is not a block start: 0x{pc:X}");
        Assert.That(offset / ExitSpacing, Is.LessThan((ulong)ExitBlocks), $"a jump target past the blocks: 0x{pc:X}");
        entry[0] = (long)pc;
        entry[1] = code + blockAt[(int)(offset / ExitSpacing)];
    }

    // The exit program as one x86-64 function per block. Windows x64: rcx = state bytes. Each
    // loads the guest registers it uses, runs the block, stores the ones it wrote and PC, and
    // returns the instructions run. Guest to host: x10..x13 r8..r11, x9 r12, x18 r13, x19 r14,
    // x20 r15, x5 rsi; rdx holds the jump target.
    private static byte[] ExitBlocksReturning(int work, bool random, out int[] blockAt)
    {
        CpuStateRiscV p = default;
        Assembler a = new Assembler(64);
        Label[] starts = new Label[ExitBlocks];
        for (int b = 0; b < ExitBlocks; b++)
        {
            starts[b] = a.CreateLabel();
            Label next = a.CreateLabel();
            a.Label(ref starts[b]);
            a.push(r12); a.push(r13); a.push(r14); a.push(r15); a.push(rsi);
            LoadExitRegisters(a, ref p);
            a.mov(rsi, __qword_ptr[rcx + Offset(ref p, ref p.X5)]);
            ExitWork(a, work);
            a.sub(r15, 1);                                      // addi x20, x20, -1
            a.jnz(next);                                        // bne x20, x0, +8
            a.mov(edx, (int)ExitStop);                          // jal x0, stop
            StoreExitRegisters(a, ref p);
            a.mov(eax, work + 3);
            a.pop(rsi); a.pop(r15); a.pop(r14); a.pop(r13); a.pop(r12);
            a.ret();
            a.Label(ref next);
            ExitDispatch(a, random);
            StoreExitRegisters(a, ref p);
            a.mov(eax, work + 8);
            a.pop(rsi); a.pop(r15); a.pop(r14); a.pop(r13); a.pop(r12);
            a.ret();
        }
        return Assemble(a, starts, out blockAt);
    }

    // The exit program as one x86-64 function whose blocks jump to each other. Windows x64: rcx =
    // state bytes, rdx = the target table, r8 = step budget; returns the instructions run. The
    // guest registers stay in the host registers of ExitBlocksReturning from block to block; rdi
    // is the budget left, rbx the budget at entry, rbp the table. Each block first checks the
    // trap-pending byte and that it fits in the budget, and leaves before running if not; a JALR
    // whose target is not in the table leaves with PC at the target.
    private static byte[] ExitBlocksChained(int work, bool random, out int entryAt, out int[] blockAt)
    {
        CpuStateRiscV p = default;
        int trapPending = (int)Unsafe.ByteOffset(ref Unsafe.As<CpuStateRiscV, byte>(ref p), ref p.TrapPending);
        int length = work + 8;
        Assembler a = new Assembler(64);
        Label entry = a.CreateLabel(), leave = a.CreateLabel();
        Label[] starts = new Label[ExitBlocks + 1];
        a.Label(ref entry);
        a.push(rbx); a.push(rbp); a.push(rsi); a.push(rdi); a.push(r12); a.push(r13); a.push(r14); a.push(r15);
        a.mov(rbp, rdx);
        a.mov(rdi, r8);
        a.mov(rbx, r8);
        LoadExitRegisters(a, ref p);
        a.mov(rsi, __qword_ptr[rcx + Offset(ref p, ref p.X5)]);
        a.mov(rdx, __qword_ptr[rcx + Offset(ref p, ref p.PC)]);
        ExitLookup(a, leave);

        for (int b = 0; b < ExitBlocks; b++)
        {
            starts[b] = a.CreateLabel();
            Label next = a.CreateLabel(), notYet = a.CreateLabel();
            a.Label(ref starts[b]);
            a.cmp(__byte_ptr[rcx + trapPending], 0);
            a.jne(notYet);
            a.cmp(rdi, length);
            a.jl(notYet);
            ExitWork(a, work);
            a.sub(r15, 1);                                      // addi x20, x20, -1
            a.jnz(next);                                        // bne x20, x0, +8
            a.sub(rdi, work + 3);                               // jal x0, stop
            a.mov(edx, (int)ExitStop);
            a.jmp(leave);
            a.Label(ref next);
            ExitDispatch(a, random);
            a.sub(rdi, length);
            ExitLookup(a, leave);
            a.Label(ref notYet);
            a.mov(edx, (int)(ExitBase + b * ExitSpacing));
            a.jmp(leave);
        }

        a.Label(ref leave);
        StoreExitRegisters(a, ref p);
        a.mov(rax, rbx);
        a.sub(rax, rdi);
        a.pop(r15); a.pop(r14); a.pop(r13); a.pop(r12); a.pop(rdi); a.pop(rsi); a.pop(rbp); a.pop(rbx);
        a.ret();

        starts[ExitBlocks] = entry;
        byte[] bytes = Assemble(a, starts, out int[] at);
        entryAt = at[ExitBlocks];
        blockAt = at;
        return bytes;
    }

    private static void LoadExitRegisters(Assembler a, ref CpuStateRiscV p)
    {
        a.mov(r8, __qword_ptr[rcx + Offset(ref p, ref p.X10)]);
        a.mov(r9, __qword_ptr[rcx + Offset(ref p, ref p.X11)]);
        a.mov(r10, __qword_ptr[rcx + Offset(ref p, ref p.X12)]);
        a.mov(r11, __qword_ptr[rcx + Offset(ref p, ref p.X13)]);
        a.mov(r12, __qword_ptr[rcx + Offset(ref p, ref p.X9)]);
        a.mov(r13, __qword_ptr[rcx + Offset(ref p, ref p.X18)]);
        a.mov(r14, __qword_ptr[rcx + Offset(ref p, ref p.X19)]);
        a.mov(r15, __qword_ptr[rcx + Offset(ref p, ref p.X20)]);
    }

    // Stores the registers the blocks write, and PC from rdx.
    private static void StoreExitRegisters(Assembler a, ref CpuStateRiscV p)
    {
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X10)], r8);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X11)], r9);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X12)], r10);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X13)], r11);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X9)], r12);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X20)], r15);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.X5)], rsi);
        a.mov(__qword_ptr[rcx + Offset(ref p, ref p.PC)], rdx);
    }

    // The block's work: ADDI x10 / ADD x11 / SLLI x12 / XOR x13, repeated.
    private static void ExitWork(Assembler a, int work)
    {
        for (int i = 0; i < work; i++)
        {
            switch (i % 4)
            {
                case 0: a.add(r8, 1); break;                     // addi x10, x10, 1
                case 1: a.add(r9, r8); break;                    // add  x11, x11, x10
                case 2: a.mov(r10, r9); a.shl(r10, 1); break;    // slli x12, x11, 1
                default: a.mov(r11, r10); a.xor(r11, r8); break; // xor  x13, x12, x10
            }
        }
    }

    // MUL, ADDI, SRLI or ANDI, SLLI, ADD: x5 in rsi, and the JALR target (bit 0 cleared) in rdx.
    private static void ExitDispatch(Assembler a, bool random)
    {
        a.imul(r12, r13);                                       // mul  x9, x9, x18
        a.add(r12, 1);                                          // addi x9, x9, 1
        a.mov(rsi, r12);
        if (random) a.shr(rsi, 58);                             // srli x5, x9, 58
        else a.and(rsi, 63);                                    // andi x5, x9, 63
        a.shl(rsi, 8);                                          // slli x5, x5, 8
        a.add(rsi, r14);                                        // add  x5, x5, x19
        a.mov(rdx, rsi);                                        // jalr x0, 0(x5)
        a.and(rdx, -2);
    }

    // Jumps to the host code for the guest PC in rdx, or to leave when the table does not hold it.
    private static void ExitLookup(Assembler a, Label leave)
    {
        a.mov(rax, rdx);
        a.shr(rax, 1);
        a.and(eax, TableEntries - 1);
        a.shl(eax, 4);
        a.cmp(__qword_ptr[rbp + rax], rdx);
        a.jne(leave);
        a.jmp(__qword_ptr[rbp + rax + 8]);
    }

    private static uint IType(uint opcode, int rd, uint funct3, int rs1, int imm)
        => opcode | ((uint)rd << 7) | (funct3 << 12) | ((uint)rs1 << 15) | ((uint)imm << 20);

    private static uint RType(uint funct7, int rs2, int rs1, uint funct3, int rd, uint opcode)
        => opcode | ((uint)rd << 7) | (funct3 << 12) | ((uint)rs1 << 15) | ((uint)rs2 << 20) | (funct7 << 25);

    private static uint BType(uint funct3, int rs1, int rs2, int offset)
    {
        uint imm = (uint)offset;
        return 0x63u | (((imm >> 11) & 1u) << 7) | (((imm >> 1) & 0xFu) << 8) | (funct3 << 12) | ((uint)rs1 << 15)
             | ((uint)rs2 << 20) | (((imm >> 5) & 0x3Fu) << 25) | (((imm >> 12) & 1u) << 31);
    }

    // The block as x86-64 code: x10..x13 in r8..r11 for the whole block, loaded on entry and
    // stored on exit, then PC set to the jump's target (0) and the instruction count added.
    // Windows x64: rcx = state, edx = passes; the passes are run in a loop when loop is true.
    // Returns the number of guest instructions run in eax.
    private static byte[] Block(bool loop)
    {
        CpuStateRiscV probe = default;
        int x10 = Offset(ref probe, ref probe.X10);
        int x11 = Offset(ref probe, ref probe.X11);
        int x12 = Offset(ref probe, ref probe.X12);
        int x13 = Offset(ref probe, ref probe.X13);
        int pc = Offset(ref probe, ref probe.PC);
        int count = Offset(ref probe, ref Unsafe.As<long, ulong>(ref probe.TotalInstructionsExecuted));

        Assembler a = new Assembler(64);
        a.mov(r8, __qword_ptr[rcx + x10]);
        a.mov(r9, __qword_ptr[rcx + x11]);
        a.mov(r10, __qword_ptr[rcx + x12]);
        a.mov(r11, __qword_ptr[rcx + x13]);
        a.mov(eax, edx);
        a.imul(eax, eax, Instructions + 1);
        Label top = a.CreateLabel();
        a.Label(ref top);
        for (int i = 0; i < Instructions; i++)
        {
            switch (i % 4)
            {
                case 0: a.add(r8, 1); break;                     // ADDI x10, x10, 1
                case 1: a.add(r9, r8); break;                    // ADD  x11, x11, x10
                case 2: a.mov(r10, r9); a.shl(r10, 1); break;    // SLLI x12, x11, 1
                default: a.mov(r11, r10); a.xor(r11, r8); break; // XOR  x13, x12, x10
            }
        }
        if (loop)
        {
            a.dec(edx);
            a.jnz(top);
        }
        a.mov(__qword_ptr[rcx + x10], r8);
        a.mov(__qword_ptr[rcx + x11], r9);
        a.mov(__qword_ptr[rcx + x12], r10);
        a.mov(__qword_ptr[rcx + x13], r11);
        a.mov(__qword_ptr[rcx + pc], 0);
        a.movsxd(rdx, eax);
        a.add(__qword_ptr[rcx + count], rdx);
        a.ret();
        return Assemble(a);
    }

    // mov eax, 1 / ret: the smallest code that proves it ran.
    private static byte[] Return1()
    {
        Assembler a = new Assembler(64);
        a.mov(eax, 1);
        a.ret();
        return Assemble(a);
    }

    private static byte[] Assemble(Assembler a)
    {
        MemoryStream stream = new MemoryStream();
        a.Assemble(new StreamCodeWriter(stream), 0);
        return stream.ToArray();
    }

    // Assembles at address 0 and gives the offset of each label in the bytes.
    private static byte[] Assemble(Assembler a, Label[] labels, out int[] offsets)
    {
        MemoryStream stream = new MemoryStream();
        AssemblerResult result = a.Assemble(new StreamCodeWriter(stream), 0, BlockEncoderOptions.ReturnNewInstructionOffsets);
        offsets = new int[labels.Length];
        for (int i = 0; i < labels.Length; i++) offsets[i] = (int)result.GetLabelRIP(labels[i]);
        return stream.ToArray();
    }

    // Stand-in for a handler: a C# method reached through a managed function pointer.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Touch(ref CpuStateRiscV s, uint value) => s.X10 = value;

    private static int Offset(ref CpuStateRiscV s, ref ulong field) => (int)Unsafe.ByteOffset(ref Unsafe.As<CpuStateRiscV, byte>(ref s), ref Unsafe.As<ulong, byte>(ref field));

    private static void ClearRegisters(ref CpuStateRiscV s)
    {
        s.X10 = 0;
        s.X11 = 0;
        s.X12 = 0;
        s.X13 = 0;
    }

    private static void AssertSameRegisters(ref CpuStateRiscV generated, ref CpuStateRiscV decoded, string how)
    {
        Assert.That(generated.X10, Is.EqualTo(decoded.X10), $"x10, {how}");
        Assert.That(generated.X11, Is.EqualTo(decoded.X11), $"x11, {how}");
        Assert.That(generated.X12, Is.EqualTo(decoded.X12), $"x12, {how}");
        Assert.That(generated.X13, Is.EqualTo(decoded.X13), $"x13, {how}");
        Assert.That(generated.PC, Is.EqualTo(decoded.PC), $"pc, {how}");
    }

    private static void RequireWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.Fail("these measurements allocate executable memory with VirtualAlloc, which is Windows only");
    }

    // Copies code into fresh read-write pages, then makes them execute-read.
    private static nint WriteCode(byte[] bytes, out nuint size)
    {
        size = (nuint)((bytes.Length + 4095) & ~4095);
        nint page = VirtualAlloc(0, size, MemCommitReserve, PageReadWrite);
        Assert.That(page, Is.Not.EqualTo((nint)0), "VirtualAlloc");
        Marshal.Copy(bytes, 0, page, bytes.Length);
        Assert.That(VirtualProtect(page, size, PageExecuteRead, out _), Is.True, "VirtualProtect");
        Assert.That(FlushInstructionCache(GetCurrentProcess(), page, size), Is.True, "FlushInstructionCache");
        return page;
    }

    private static void FreeCode(nint page) => Assert.That(VirtualFree(page, 0, MemRelease), Is.True, "VirtualFree");

    // The J-type immediate field of a jump by offset bytes.
    private static uint Jump(int offset)
    {
        uint imm = (uint)offset;
        return (((imm >> 20) & 1u) << 31) | (((imm >> 1) & 0x3FFu) << 21) | (((imm >> 11) & 1u) << 20) | (((imm >> 12) & 0xFFu) << 12);
    }

    private static void Put(byte[] ram, uint address, uint word)
    {
        ram[address] = (byte)word;
        ram[address + 1] = (byte)(word >> 8);
        ram[address + 2] = (byte)(word >> 16);
        ram[address + 3] = (byte)(word >> 24);
    }

    [DllImport("kernel32", SetLastError = true)]
    private static extern nint VirtualAlloc(nint address, nuint size, uint allocationType, uint protect);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualProtect(nint address, nuint size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFree(nint address, nuint size, uint freeType);

    [DllImport("kernel32", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlushInstructionCache(nint process, nint address, nuint size);

    [DllImport("kernel32")]
    private static extern nint GetCurrentProcess();
}
