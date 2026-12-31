// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System;
using System.Collections.Generic;
using RetroCore.CPU.Base;
using NUnit.Framework;
using RetroCore.Abstractions.Cpu;
using RetroCore.Debugger.Abstractions;
using RetroCore.Testing;

namespace RetroCore.CPU.SPARC.Tests;

/// <summary>
/// A CPU with windows on its memory, as the SuperSPARC machines give it, for the tests that run the
/// same program with and without generated code.
/// </summary>
/// <remarks>
/// The memory is one array of words, seen by the data window as cache lines. From
/// <see cref="Uncached"/> up no window opens, so each access goes through the path; from
/// <see cref="Limit"/> up every access faults. A store to a block the fetch window holds goes through
/// the path too and closes the window for it, as the caches do.
/// </remarks>
internal sealed class JitTestCpu : ISparcMemoryPath, ICallStackTracker, IDebuggerHost, IDisposable
{
    public const uint Uncached = 0x18000;
    public const uint Limit = 0x20000;

    /// <summary>
    /// From here up a second set of virtual addresses, for code only: 0x80000 + n is the memory at
    /// n XOR 0x2000.
    /// </summary>
    public const uint SecondCode = 0x80000;

    public readonly SPARCCpu Cpu;
    public readonly uint[] Words = GC.AllocateArray<uint>((int)(Limit / 4), pinned: true);
    public readonly InstructionWindow Fetch = new InstructionWindow(manyBlocks: true);
    public readonly DataWindow Data;
    public readonly List<(char Kind, uint A, uint B)> CallsSeen = new();
    public long PathAccesses;

    /// <summary>
    /// The instructions run, however they were run.
    /// </summary>
    public long Ran;

    public JitTestCpu(bool generated)
    {
        uint[] loadKeys = GC.AllocateArray<uint>(128, pinned: true);
        uint[] storeKeys = GC.AllocateArray<uint>(128, pinned: true);
        Array.Fill(loadKeys, 31u);
        Array.Fill(storeKeys, 31u);
        Data = new DataWindow(loadKeys, GC.AllocateArray<int>(128, pinned: true), storeKeys, GC.AllocateArray<int>(128, pinned: true), Words, pinned: true);
        Cpu = new SPARCCpu(new TestBus(0x100), CpuLevel.CY7C601);
        Cpu.Reset();
        ref CpuState state = ref Cpu.State;
        state.MemoryPath = this;
        state.FetchWindow = Fetch;
        state.DataWindow = Data;
        Cpu.CallStack = this;
        if (generated)
        {
            Cpu.Use(new CpuOptions { Jit = CpuJit.On });
            if (Cpu.Jit == null) Assert.Ignore("generated code runs only on x86-64 Windows and Linux");
            Cpu.Jit!.Meetings = 1;
        }
    }

    public void Start(uint pc, uint psr, uint tbr)
    {
        ref CpuState state = ref Cpu.State;
        state.PSR = psr;
        state.CWP = (int)(psr & 0x1F);
        RegisterAccess.UpdateWindowBase(ref state);
        RegisterAccess.SyncICCFromPSR(ref state);
        state.TBR = tbr;
        state.WIM = 0;
        state.PC = pc;
        state.NPC = pc + 4;
    }

    /// <summary>
    /// Runs a number of instructions, as generated code where there is some.
    /// </summary>
    public void Run(int count)
    {
        while (count > 0)
        {
            int ran = Cpu.RunAhead(count);
            if (ran == 0)
            {
                Cpu.ExecuteOne();
                ran = 1;
            }
            count -= ran;
            Ran += ran;
        }
    }

    /// <summary>
    /// A debugger client that only looks on comes or goes.
    /// </summary>
    /// <param name="comes">
    /// True when it comes.
    /// </param>
    public void Client(bool comes)
    {
        WantsRecentAddresses = comes;
        if (Cpu.Debugger == null) Cpu.Debugger = this;
        else Cpu.DebuggerNeedsChanged();
    }

    /// <summary>
    /// The list of the last instructions, the oldest first.
    /// </summary>
    public uint[] Recent()
    {
        uint[] all = new uint[CpuBase.PcHistoryCapacity];
        return all[..Cpu.CopyRecentPcs(all)];
    }

    public bool WantsRecentAddresses { get; private set; }

    /// <summary>
    /// The address of the one breakpoint, or null.
    /// </summary>
    public uint? StopAt;

    bool IDebuggerHost.HasBreakpoints => StopAt != null;

    bool IDebuggerHost.ShouldBreak(uint pc) => pc == StopAt;

    void IDebuggerHost.OnInstructionExecuted(uint pc, InstructionFlags flags)
    {
    }

    public void CloseWindows()
    {
        Fetch.Close();
        Data.Close();
        Array.Fill(Data.LoadKeys, 31u);
        Array.Fill(Data.StoreKeys, 31u);
    }

    public bool Read(uint virtualAddress, AccessKind kind, int asi, int sizeBytes, out uint value, out TranslationFault fault)
    {
        PathAccesses++;
        value = 0;
        fault = TranslationFault.None;
        if (virtualAddress >= SecondCode && virtualAddress < SecondCode + Uncached && kind == AccessKind.InstructionFetch)
        {
            uint at = (virtualAddress - SecondCode) ^ 0x2000;
            value = Words[at >> 2];
            Fetch.Open(virtualAddress, (uint)asi & 1, Words, (int)(at >> 5) * 8);
            return true;
        }
        if (virtualAddress >= Limit)
        {
            fault = TranslationFault.PageFault;
            return false;
        }
        uint word = Words[virtualAddress >> 2];
        value = sizeBytes == 4 ? word : (word >> ((4 - sizeBytes - (int)(virtualAddress & 3)) * 8)) & ((1u << (sizeBytes * 8)) - 1);
        if (virtualAddress >= Uncached) return true;
        int place = (int)(virtualAddress >> 5) & 127;
        if (kind == AccessKind.InstructionFetch)
        {
            Fetch.Open(virtualAddress, (uint)asi & 1, Words, (int)(virtualAddress >> 5) * 8);
            // Stores to a block that is fetched come here from now on.
            if (Data.StoreKeys[place] >> 5 == virtualAddress >> 5) Data.StoreKeys[place] = 31;
        }
        else
        {
            Data.LoadKeys[place] = (virtualAddress & ~31u) | (uint)asi;
            Data.LoadLines[place] = (int)(virtualAddress >> 5);
            Data.LoadsOpen = true;
        }
        return true;
    }

    public bool Write(uint virtualAddress, int asi, int sizeBytes, uint value, out TranslationFault fault)
    {
        PathAccesses++;
        fault = TranslationFault.None;
        if (virtualAddress >= Limit)
        {
            fault = TranslationFault.PageFault;
            return false;
        }
        int shift = (4 - sizeBytes - (int)(virtualAddress & 3)) * 8;
        uint mask = sizeBytes == 4 ? ~0u : ((1u << (sizeBytes * 8)) - 1) << shift;
        ref uint word = ref Words[virtualAddress >> 2];
        word = (word & ~mask) | ((value << shift) & mask);
        if (virtualAddress >= Uncached) return true;
        int place = (int)(virtualAddress >> 5) & 127;
        if (Fetch.Keys[place] >> 5 == virtualAddress >> 5)
        {
            Fetch.Close(place);
            return true;
        }
        Data.StoreKeys[place] = (virtualAddress & ~31u) | (uint)asi;
        Data.StoreLines[place] = (int)(virtualAddress >> 5);
        Data.StoresOpen = true;
        return true;
    }

    /// <summary>
    /// Whether generated code may open the fetch window itself.
    /// </summary>
    public bool Opens;

    public bool TryOpenFetchWindow(uint virtualAddress, int asi)
    {
        bool cached = virtualAddress < Uncached || (virtualAddress >= SecondCode && virtualAddress < SecondCode + Uncached);
        if (!Opens || !cached || !Read(virtualAddress, AccessKind.InstructionFetch, asi, 4, out _, out _)) return false;
        // Read was this fetch, and the CPU takes it from the window once more.
        Fetch.Fetches--;
        return true;
    }

    public void UpdateCachesForDebugger(uint virtualAddress, uint physicalAddress, int space, byte value) => throw new NotSupportedException("no test writes through the debugger");

    /// <summary>
    /// What the tracker does at a call, or null.
    /// </summary>
    public Action? AtACall;

    void ICallStackTracker.OnCall(uint callerPc, uint targetPc, uint returnPc)
    {
        CallsSeen.Add(('C', callerPc, targetPc));
        AtACall?.Invoke();
    }

    void ICallStackTracker.OnReturn(uint toPc) => CallsSeen.Add(('R', toPc, 0));

    int ICallStackTracker.Depth => CallsSeen.Count;

    void ICallStackTracker.Clear() => CallsSeen.Clear();

    IReadOnlyList<uint> ICallStackTracker.GetFrames() => Array.Empty<uint>();

    uint? ICallStackTracker.GetStepOutTarget() => null;

    /// <summary>
    /// Everything a program can see, and everything the machine counts, must be the same in both.
    /// </summary>
    public static void AssertSame(JitTestCpu plain, JitTestCpu generated, string when)
    {
        SparcCpuComparison.AssertSame(plain.Cpu, generated.Cpu, when);
        (string, uint, uint)[] fields =
        {
            ("accesses through the path", (uint)plain.PathAccesses, (uint)generated.PathAccesses),
            ("calls and returns", (uint)plain.CallsSeen.Count, (uint)generated.CallsSeen.Count),
        };
        for (int i = 0; i < fields.Length; i++)
        {
            if (fields[i].Item2 != fields[i].Item3) Assert.Fail($"{when}: {fields[i].Item1} is {fields[i].Item3:X8}, not {fields[i].Item2:X8} (PC {plain.Cpu.State.PC:X8})");
        }
        if (!plain.Words.AsSpan().SequenceEqual(generated.Words)) Assert.Fail($"{when}: memory differs from word {plain.Words.AsSpan().CommonPrefixLength(generated.Words)}");
        if (!plain.Fetch.Keys.AsSpan().SequenceEqual(generated.Fetch.Keys)) Assert.Fail($"{when}: the fetch window differs");
        for (int i = 0; i < plain.CallsSeen.Count; i++)
        {
            if (plain.CallsSeen[i] != generated.CallsSeen[i]) Assert.Fail($"{when}: call or return {i} is {generated.CallsSeen[i]}, not {plain.CallsSeen[i]}");
        }
        uint[] ran = plain.Recent(), noted = generated.Recent();
        if (!ran.AsSpan().SequenceEqual(noted))
        {
            int at = ran.AsSpan().CommonPrefixLength(noted);
            Assert.Fail($"{when}: the list of the last instructions has {noted.Length} and not {ran.Length}, or differs at {at}: {(at < noted.Length ? noted[at] : 0):X8}, not {(at < ran.Length ? ran[at] : 0):X8}");
        }
        plain.CallsSeen.Clear();
        generated.CallsSeen.Clear();
    }

    public void Dispose() => Cpu.Use(new CpuOptions { Jit = CpuJit.Off });
}
