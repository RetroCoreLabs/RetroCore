//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Microsoft, Win32 API: OpenThread, SuspendThread, GetThreadContext, ResumeThread, and the x64
//     CONTEXT structure (ContextFlags at byte 0x30, Rip at byte 0xF8, 1232 bytes, 16-byte aligned;
//     CONTEXT_CONTROL = CONTEXT_AMD64 | 0x1 = 0x00100001).
//

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using RetroCore.CPU.Base;
using RetroCore.CPU.RiscV;
using RetroCore.Debugger.Dap.Server;
using Iced.Intel;
using NUnit.Framework;
using RetroCore.NativeCode;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Where the time inside generated code goes on the desktop boot. The .NET profilers cannot see
/// into generated code (it shows as one frame), and the system's sampling profiler needs admin
/// rights; so this test samples the emulator's own thread itself: about every millisecond it
/// stops the thread, reads its instruction pointer and lets it go on, then maps each sample to
/// the block whose code holds it and to the x86 instruction there.
/// </summary>
[TestFixture]
[Explicit("Samples generated code over billions 9 to 28 of the desktop boot, about two minutes, Windows x64 only. Run by name.")]
public class RiscVJitSamplingTests
{
    private const uint ThreadSuspendResume = 0x0002;
    private const uint ThreadGetContext = 0x0008;
    private const uint ContextControl = 0x0010_0001;
    private const int ContextBytes = 1232;
    private const int ContextFlagsOffset = 0x30;
    private const int RipOffset = 0xF8;

    /// <summary>
    /// Runs the boot to 9 billion instructions with a debugger session attached and the JIT on,
    /// samples the thread up to 28 billion, and prints: the share of samples in generated code,
    /// in block bodies and in the chain entries and exits after them, the hottest blocks, and the
    /// hottest blocks' code with the samples on each x86 instruction.
    /// </summary>
    [Test]
    public unsafe void DesktopBoot_MiddleStretch_WhereTheGeneratedCodeSpendsItsTime()
    {
        Assume.That(OperatingSystem.IsWindows(), "the sampler uses the Win32 thread calls");
        RiscV64DebianDesktopMachine machine = RiscVBootSpeedTests.NewDesktop();
        using DapDebugSession session = new DapDebugSession();
        session.Attach(machine);
        CpuRiscV cpu = machine.RiscVCpu;
        cpu.Use(new CpuOptions { Jit = CpuJit.On });

        const long Billion = 1_000_000_000;
        long executed = 0;
        while (executed < 9 * Billion && !machine.PoweredOff) executed += machine.Run(1_000_000);

        ulong[] samples = new ulong[1 << 20];
        int count = 0;
        int dropped = 0;
        bool stop = false;
        long clearsSeen = cpu.JitCodeClears;
        uint target = GetCurrentThreadId();
        Thread sampler = new Thread(() =>
        {
            nint handle = OpenThread(ThreadSuspendResume | ThreadGetContext, false, target);
            if (handle == 0) return;
            byte* context = (byte*)NativeMemory.AlignedAlloc(ContextBytes, 16);
            try
            {
                while (!Volatile.Read(ref stop) && count < samples.Length)
                {
                    Thread.Sleep(1);
                    new Span<byte>(context, ContextBytes).Clear();
                    *(uint*)(context + ContextFlagsOffset) = ContextControl;
                    // Nothing between suspend and resume allocates: a garbage collection would
                    // wait on the stopped thread.
                    if (SuspendThread(handle) == uint.MaxValue) break;
                    bool ok = GetThreadContext(handle, context) != 0;
                    // A code clear writes the code pages again from their start, so a sample
                    // taken before it would be read as the code written there since: only the
                    // samples after the last clear are kept.
                    long clears = cpu.JitCodeClears;
                    ResumeThread(handle);
                    if (clears != clearsSeen)
                    {
                        dropped += count;
                        count = 0;
                        clearsSeen = clears;
                    }
                    if (ok) samples[count++] = *(ulong*)(context + RipOffset);
                }
            }
            finally
            {
                NativeMemory.AlignedFree(context);
                CloseHandle(handle);
            }
        });
        sampler.IsBackground = true;
        sampler.Priority = ThreadPriority.Highest;
        // The default Windows timer makes Sleep(1) last about 15 ms; ask for 1 ms while sampling.
        TimeBeginPeriod(1);
        Stopwatch watch = Stopwatch.StartNew();
        sampler.Start();
        while (executed < 28 * Billion && !machine.PoweredOff) executed += machine.Run(1_000_000);
        Volatile.Write(ref stop, true);
        sampler.Join();
        watch.Stop();
        TimeEndPeriod(1);
        TestContext.Out.WriteLine($"billions 9 to 28: {watch.Elapsed.TotalSeconds:F1} s, {count} samples since the last code clear ({dropped} before it dropped)");
        Report(cpu, samples, count);
        Assert.That(count, Is.GreaterThan(1000), "the sampler took too few samples");
    }

    // Maps the samples to blocks by code address: a sample belongs to the block with the
    // greatest code start at or below it, when it lies before the next block's start.
    private static void Report(CpuRiscV cpu, ulong[] samples, int count)
    {
        ReadOnlySpan<JitBlock> entries = cpu.JitBlockEntries;
        int n = 0;
        for (int i = 0; i < entries.Length; i++) if (entries[i].Code != 0) n++;
        ulong[] starts = new ulong[n];
        int[] index = new int[n];
        n = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i].Code == 0) continue;
            starts[n] = (ulong)entries[i].Code;
            index[n] = i;
            n++;
        }
        Array.Sort(starts, index);

        // Samples past the last known start by more than this are not in any block we know of
        // (managed code, the runtime, or a block whose entry was taken over since).
        const ulong MaxBlockCode = 128 * 1024;
        int[] perBlock = new int[n];
        int inCode = 0, inBody = 0, inCheck = 0, inTail = 0, inPagesOnly = 0;
        // Where each block's chain entry check ends: X64Block.WriteChainEntry's jump into the body,
        // the first unconditional JMP after the chain entry. Samples from the chain entry to there
        // are the check (the stop byte, the page and the guest bytes), samples after it the exits.
        ulong[] checkEnd = new ulong[n];
        for (int b = 0; b < n; b++)
        {
            ulong chain = (ulong)entries[index[b]].ChainEntry;
            ulong end = b + 1 < n && starts[b + 1] - starts[b] < MaxBlockCode ? starts[b + 1] : starts[b] + MaxBlockCode;
            checkEnd[b] = chain == 0 || chain >= end ? 0 : ChainCheckEnd(chain, end);
        }
        (nint pagesStart, int pagesUsed) = cpu.JitCodePages;
        ulong pagesEnd = (ulong)pagesStart + (ulong)pagesUsed;
        System.Collections.Generic.Dictionary<string, int> outside = new System.Collections.Generic.Dictionary<string, int>();
        System.Collections.Generic.Dictionary<string, int> shapes = new System.Collections.Generic.Dictionary<string, int>();
        // A snapshot of this process names the .NET methods (the method compiled at an address).
        using Microsoft.Diagnostics.Runtime.DataTarget target = Microsoft.Diagnostics.Runtime.DataTarget.CreateSnapshotAndAttach(Environment.ProcessId);
        using Microsoft.Diagnostics.Runtime.ClrRuntime runtime = target.ClrVersions[0].CreateRuntime();
        for (int s = 0; s < count; s++)
        {
            ulong rip = samples[s];
            bool inPages = rip >= (ulong)pagesStart && rip < pagesEnd;
            int b = Array.BinarySearch(starts, rip);
            if (b < 0) b = ~b - 1;
            ulong end = b < 0 ? 0 : b + 1 < n ? starts[b + 1] : starts[b] + MaxBlockCode;
            if (!inPages)
            {
                string module = ModuleOf(rip);
                if (module == "other") module = ManagedMethodOf(runtime, rip);
                Add(outside, module);
                continue;
            }
            if (b < 0 || rip >= end || rip - starts[b] >= MaxBlockCode)
            {
                inPagesOnly++;
                continue;
            }
            Add(shapes, ShapeAt(rip));
            inCode++;
            perBlock[b]++;
            ulong chain = (ulong)entries[index[b]].ChainEntry;
            if (chain != 0 && samples[s] >= chain)
            {
                if (samples[s] < checkEnd[b]) inCheck++;
                else inTail++;
            }
            else
            {
                inBody++;
            }
        }
        TestContext.Out.WriteLine($"in generated code: {Percent(inCode, count)} of samples; of those, block bodies {Percent(inBody, inCode)}, chain entries and exits {Percent(inCheck + inTail, inCode)}");
        TestContext.Out.WriteLine($"  of generated code: chain entry checks (stop byte, page, guest bytes) {Percent(inCheck, inCode)}, exits {Percent(inTail, inCode)}");
        TestContext.Out.WriteLine($"in the code pages but in no block the cache holds now: {Percent(inPagesOnly, count)}");
        TestContext.Out.WriteLine("outside the code pages, by module ('other' is .NET's own compiled code or memory no module owns):");
        PrintTop(outside, count, 15);
        TestContext.Out.WriteLine("generated code by the x86 instruction about to run, numbers left out (a stall shows on the instruction after the slow one):");
        PrintTop(shapes, inCode, 30);

        int[] order = new int[n];
        int[] keys = new int[n];
        for (int i = 0; i < n; i++)
        {
            order[i] = i;
            keys[i] = -perBlock[i];
        }
        Array.Sort(keys, order);
        int shown = n < 25 ? n : 25;
        int cumulative = 0;
        for (int k = 0; k < shown; k++)
        {
            int b = order[k];
            ref readonly JitBlock e = ref entries[index[b]];
            cumulative += perBlock[b];
            TestContext.Out.WriteLine($"block {k + 1}: pc 0x{e.Pc:X} mode 0x{e.Context:X}, {e.Instructions} instructions, {e.ByteCount} guest bytes, {Percent(perBlock[b], inCode)} of generated-code samples ({Percent(cumulative, inCode)} so far)");
        }

        // The code of the hottest blocks, each x86 instruction with its samples. A sample is the
        // instruction about to run when the thread stopped, so a slow instruction's time often
        // shows on the one after it.
        for (int k = 0; k < 4 && k < n; k++)
        {
            int b = order[k];
            ulong start = starts[b];
            ulong end = b + 1 < n && starts[b + 1] - start < MaxBlockCode ? starts[b + 1] : start + 4096;
            PrintCode(entries[index[b]], start, end, samples, count);
        }
    }

    private static unsafe void PrintCode(in JitBlock block, ulong start, ulong end, ulong[] samples, int count)
    {
        int length = (int)(end - start);
        byte[] code = new byte[length];
        Marshal.Copy((nint)start, code, 0, length);
        int[] hits = new int[length + 1];
        int total = 0;
        for (int s = 0; s < count; s++)
        {
            if (samples[s] < start || samples[s] >= end) continue;
            hits[(int)(samples[s] - start)]++;
            total++;
        }
        TestContext.Out.WriteLine($"--- code of the block at pc 0x{block.Pc:X} ({length} bytes, chain entry at +0x{(block.ChainEntry == 0 ? 0 : (ulong)block.ChainEntry - start):X}), {total} samples");
        Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(code), start);
        NasmFormatter formatter = new NasmFormatter();
        StringOutput output = new StringOutput();
        while (decoder.IP < end)
        {
            ulong at = decoder.IP;
            decoder.Decode(out Instruction instruction);
            if (instruction.IsInvalid) break;
            output.Reset();
            formatter.Format(instruction, output);
            int h = hits[(int)(at - start)];
            TestContext.Out.WriteLine($"{(h == 0 ? "" : h.ToString()),7}  +{at - start:X4}  {output.ToStringAndReset()}");
        }
    }

    private static string Percent(int part, int whole) => whole == 0 ? "0%" : $"{100.0 * part / whole:F1}%";

    private static void Add(System.Collections.Generic.Dictionary<string, int> counts, string key)
    {
        counts.TryGetValue(key, out int c);
        counts[key] = c + 1;
    }

    private static void PrintTop(System.Collections.Generic.Dictionary<string, int> counts, int whole, int top)
    {
        string[] keys = new string[counts.Count];
        int[] values = new int[counts.Count];
        int i = 0;
        System.Collections.Generic.Dictionary<string, int>.Enumerator e = counts.GetEnumerator();
        while (e.MoveNext())
        {
            keys[i] = e.Current.Key;
            values[i] = -e.Current.Value;
            i++;
        }
        Array.Sort(values, keys);
        for (int k = 0; k < keys.Length && k < top; k++) TestContext.Out.WriteLine($"  {Percent(-values[k], whole),6}  {keys[k]}");
    }

    // The file name of the module holding address, or "other".
    private static string ModuleOf(ulong address)
    {
        if (!GetModuleHandleExW(0x4 | 0x2, (nint)address, out nint module) || module == 0) return "other";
        char[] name = new char[520];
        int length = GetModuleFileNameW(module, name, name.Length);
        return length <= 0 ? "a module" : Path.GetFileName(new string(name, 0, length));
    }

    // The .NET method whose compiled code holds address, or "other".
    private static string ManagedMethodOf(Microsoft.Diagnostics.Runtime.ClrRuntime runtime, ulong address)
    {
        Microsoft.Diagnostics.Runtime.ClrMethod? method = runtime.GetMethodByInstructionPointer(address);
        if (method == null) return "other (no module, no .NET method)";
        string type = method.Type?.Name ?? "?";
        int dot = type.LastIndexOf('.');
        return (dot >= 0 ? type.Substring(dot + 1) : type) + "." + method.Name;
    }

    // The address after the first unconditional JMP from chain onward, before end: the end of the
    // chain entry's check. 0 when there is none before end.
    private static ulong ChainCheckEnd(ulong chain, ulong end)
    {
        // A block's guest bytes lie in one 4 KiB page, so its check (23 bytes of code per 8 guest
        // bytes at most) is under 16 KiB.
        if (end - chain > 16384) end = chain + 16384;
        byte[] code = new byte[(int)(end - chain)];
        Marshal.Copy((nint)chain, code, 0, code.Length);
        Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(code), chain);
        while (decoder.IP < end)
        {
            decoder.Decode(out Instruction instruction);
            if (instruction.IsInvalid) return 0;
            if (instruction.Mnemonic == Mnemonic.Jmp) return instruction.NextIP;
        }
        return 0;
    }

    // The x86 instruction at address, formatted, with every number replaced by #.
    private static unsafe string ShapeAt(ulong address)
    {
        byte[] code = new byte[15];
        Marshal.Copy((nint)address, code, 0, code.Length);
        Decoder decoder = Decoder.Create(64, new ByteArrayCodeReader(code), address);
        decoder.Decode(out Instruction instruction);
        StringOutput output = new StringOutput();
        new NasmFormatter().Format(instruction, output);
        string text = output.ToStringAndReset();
        System.Text.StringBuilder shape = new System.Text.StringBuilder(text.Length);
        bool inNumber = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            // A number starts with a digit not inside a register name (r10, r8d keep theirs).
            bool digit = inNumber
                ? char.IsDigit(c) || (c >= 'A' && c <= 'F') || c == 'h'
                : char.IsDigit(c) && (i == 0 || !char.IsLetter(text[i - 1]));
            if (digit)
            {
                if (!inNumber) shape.Append('#');
                inNumber = true;
                continue;
            }
            inNumber = false;
            shape.Append(c);
        }
        return shape.ToString();
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileNameW(nint module, [Out] char[] name, int size);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenThread(uint access, bool inherit, uint threadId);

    // The three calls made while the emulator thread is stopped skip the switch back into the
    // runtime's managed mode (SuppressGCTransition): that switch waits whenever the runtime is
    // stopping every thread (a garbage collection, a method being recompiled), and the runtime
    // then waits for the emulator thread, which this thread holds stopped - both wait forever.
    // Seen 2026-11-02: one sampling run hung that way after 9 billion instructions.
    [DllImport("kernel32.dll")]
    [SuppressGCTransition]
    private static extern uint SuspendThread(nint thread);

    [DllImport("kernel32.dll")]
    [SuppressGCTransition]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll")]
    [SuppressGCTransition]
    private static extern unsafe int GetThreadContext(nint thread, byte* context);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);
}
