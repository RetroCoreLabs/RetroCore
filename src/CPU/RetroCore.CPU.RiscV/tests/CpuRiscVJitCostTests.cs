//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// Step J1 of the RISC-V JIT plan: what one compiled block costs to make.
/// </summary>
/// <remarks>
/// Each block has the shape J2 would make: per instruction, store the PC values as constants,
/// call the existing handler through its function pointer with the instruction word as a
/// constant, reset x0, and leave when a trap is pending. The time covers building the IL and the
/// first call, which is when the runtime compiles it (a dynamic method is compiled once, fully
/// optimised). Each block's result is checked, so a block that does nothing is not timed.
/// </remarks>
[TestFixture]
[Explicit("Timing measurement for the JIT plan, a few seconds. Run by name: dotnet test --filter FullyQualifiedName~CpuRiscVJitCostTests")]
public class CpuRiscVJitCostTests
{
    private const int Blocks = 300;

    private delegate int CompiledRun(ref CpuStateRiscV s);

    [TestCase(5)]
    [TestCase(20)]
    [TestCase(32)]
    public unsafe void BuildAndFirstCall_PerBlock(int instructions)
    {
        RiscVInstructionset set = RiscVInstructionset.For(Xlen.Rv64, CpuLevel.RV64GC.ToExtensions());
        // ADDI x10, x10, 1 / ADD x11, x11, x10 / SLLI x12, x11, 1 / XOR x13, x12, x10, repeated.
        uint[] words = { 0x00150513u, 0x00A585B3u, 0x00159613u, 0x00A646B3u };
        double[] micros = new double[Blocks];
        CpuRiscV cpu = new CpuRiscV(new TestBus(), CpuLevel.RV64GC);
        cpu.Reset();

        for (int b = 0; b < Blocks; b++)
        {
            cpu.State.X10 = 0;
            Stopwatch clock = Stopwatch.StartNew();
            CompiledRun run = Build(set, words, instructions, (ulong)b * 0x100);
            int steps = run(ref cpu.State);
            clock.Stop();
            micros[b] = clock.Elapsed.TotalMilliseconds * 1000.0;

            Assert.That(steps, Is.EqualTo(instructions));
            Assert.That(cpu.State.X10, Is.EqualTo((ulong)((instructions + 3) / 4)), "ADDI ran once per group of four");
        }

        Array.Sort(micros);
        TestContext.Out.WriteLine($"{instructions} instructions: median {micros[Blocks / 2]:F0} us, 90th percentile {micros[Blocks * 9 / 10]:F0} us, first {micros[0]:F0} us fastest; {Blocks} blocks");
    }

    /// <summary>
    /// How fast a block runs once made, against the same instructions as a decoded run: 20
    /// instructions, a million times each way. The compiled blocks add no counters, which the
    /// decoded run does per instruction, so they are favoured slightly.
    /// </summary>
    [Test]
    public void RunSpeed_DecodedRun_AgainstCompiledBlocks()
    {
        const int Instructions = 20;
        const int Times = 1_000_000;
        uint[] words = { 0x00150513u, 0x00A585B3u, 0x00159613u, 0x00A646B3u };
        RiscVInstructionset set = RiscVInstructionset.For(Xlen.Rv64, CpuLevel.RV64GC.ToExtensions());

        // The decoded run: the 20 instructions, then JAL x0 back to the first.
        RetroCore.SystemBus.SystemBus bus = new RetroCore.SystemBus.SystemBus();
        byte[] ram = new byte[0x1_0000];
        bus.InstallFastMemory(0, (uint)ram.Length - 1, ram, false, "RAM");
        CpuRiscV hart = new CpuRiscV(bus, CpuLevel.RV64GC);
        hart.Reset();
        hart.DirectRam = bus.OpenDirectWindow(0);
        for (int i = 0; i < Instructions; i++) Put(ram, (uint)i * 4, words[i % words.Length]);
        Put(ram, Instructions * 4, 0x0000006Fu | Jump(-Instructions * 4));
        hart.State.PC = 0;
        for (int i = 0; i < Times; i++) hart.ExecuteBlock(1000);   // warm up: long enough for the runtime to finish optimising it
        Stopwatch clock = Stopwatch.StartNew();
        long steps = 0;
        for (int i = 0; i < Times; i++) steps += hart.ExecuteBlock(1000);
        clock.Stop();
        double decoded = clock.Elapsed.TotalMilliseconds * 1e6 / steps;

        CpuRiscV cpu = new CpuRiscV(new TestBus(), CpuLevel.RV64GC);
        cpu.Reset();
        double[] compiled = new double[2];
        for (int k = 0; k < 2; k++)
        {
            CompiledRun run = Build(set, words, Instructions, 0, byName: k == 1);
            for (int i = 0; i < Times; i++) run(ref cpu.State);
            clock.Restart();
            for (int i = 0; i < Times; i++) run(ref cpu.State);
            clock.Stop();
            compiled[k] = clock.Elapsed.TotalMilliseconds * 1e6 / ((long)Times * Instructions);
        }

        TestContext.Out.WriteLine($"ns per instruction: decoded run {decoded:F2} (21-instruction run with the jump), compiled with pointer calls {compiled[0]:F2}, compiled with calls by name {compiled[1]:F2}");
        Assert.That(steps, Is.EqualTo((long)Times * (Instructions + 1)));
    }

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

    // The handler of each test word as a method, for a call by name the JIT can inline.
    private static MethodInfo HandlerOf(uint word)
    {
        const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Static;
        Type type = typeof(Instructions);
        switch (word)
        {
            case 0x00150513u: return type.GetMethod("OpADDI", Flags)!.MakeGenericMethod(typeof(Rv64));
            case 0x00A585B3u: return type.GetMethod("OpADD", Flags)!.MakeGenericMethod(typeof(Rv64));
            case 0x00159613u: return type.GetMethod("OpSLLI", Flags)!.MakeGenericMethod(typeof(Rv64));
            default: return type.GetMethod("OpXOR", Flags)!;
        }
    }

    private static unsafe CompiledRun Build(RiscVInstructionset set, uint[] words, int instructions, ulong startPc, bool byName = false)
    {
        Type state = typeof(CpuStateRiscV);
        FieldInfo pcField = state.GetField(nameof(CpuStateRiscV.PC))!;
        FieldInfo instrPcField = state.GetField(nameof(CpuStateRiscV.InstrPc))!;
        FieldInfo x0Field = state.GetField(nameof(CpuStateRiscV.X0))!;
        FieldInfo trapField = state.GetField(nameof(CpuStateRiscV.TrapPending))!;
        Type[] handlerArgs = { state.MakeByRefType(), typeof(uint) };

        DynamicMethod method = new DynamicMethod("Run" + startPc.ToString("X"), typeof(int), new[] { state.MakeByRefType() }, state.Module, skipVisibility: true);
        ILGenerator il = method.GetILGenerator();
        Label trapped = il.DefineLabel();
        LocalBuilder done = il.DeclareLocal(typeof(int));
        for (int i = 0; i < instructions; i++)
        {
            uint word = words[i % words.Length];
            ulong pc = startPc + (ulong)i * 4;
            ref DecodeEntry e = ref RiscVInstructionset.Lookup(set.L1, word);
            Assert.That(word & e.Mask, Is.EqualTo(e.Match), "test word decodes");

            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I8, (long)pc); il.Emit(OpCodes.Stfld, instrPcField);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I8, (long)(pc + 4)); il.Emit(OpCodes.Stfld, pcField);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I4, unchecked((int)word));
            if (byName)
            {
                il.Emit(OpCodes.Call, HandlerOf(word));
            }
            else
            {
                il.Emit(OpCodes.Ldc_I8, (long)(nint)e.Exec); il.Emit(OpCodes.Conv_I);
                il.EmitCalli(OpCodes.Calli, CallingConventions.Standard, typeof(void), handlerArgs, null);
            }
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldc_I8, 0L); il.Emit(OpCodes.Stfld, x0Field);
            il.Emit(OpCodes.Ldc_I4, i + 1); il.Emit(OpCodes.Stloc, done);
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, trapField); il.Emit(OpCodes.Brtrue, trapped);
        }
        il.MarkLabel(trapped);
        il.Emit(OpCodes.Ldloc, done);
        il.Emit(OpCodes.Ret);
        return (CompiledRun)method.CreateDelegate(typeof(CompiledRun));
    }
}
