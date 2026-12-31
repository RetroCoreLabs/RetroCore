//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.InteropServices;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Why generated code went back to the CPU's loop.
/// </summary>
internal enum SparcJitExit
{
    /// <summary>The instruction at PC is one the CPU's own routine has to run.</summary>
    Instruction = 0,

    /// <summary>The fetch window does not hold the block at PC.</summary>
    NotInWindow = 1,

    /// <summary>There is no code (yet) for the block at PC.</summary>
    NoCode = 2,

    /// <summary>The instructions allowed are used up.</summary>
    Budget = 3,
}

/// <summary>
/// What generated code and the CPU's loop hand each other on the way in and out. Generated code
/// finds it through rbp, and the cache windows' arrays at a fixed distance from it.
/// </summary>
/// <remarks>
/// While generated code runs, the counters, the condition codes and the window pointers are in
/// registers (<see cref="SparcBlockTranslator"/> lists them); the entry code loads them from here and
/// the exit code writes them back.
/// </remarks>
[StructLayout(LayoutKind.Sequential)]
internal struct SparcJitContext
{
    /// <summary>
    /// The most instructions one call runs. Each can be one call or return, so the log below has a
    /// place for each and generated code need not look whether it is full.
    /// </summary>
    public const int MostInstructions = 4096;

    /// <summary>The bytes from the start of this structure to the call log, which lies behind it.</summary>
    public const int LogOffset = 256;

    /// <summary>The bytes of the structure and the log.</summary>
    public const int Bytes = LogOffset + (MostInstructions * 8);

    /// <summary>In: the most instructions to run. Out: how many of them are left.</summary>
    public long Budget;

    /// <summary>Loads taken from the data window.</summary>
    public long Loads;

    /// <summary>Stores done in the data window.</summary>
    public long Stores;

    /// <summary>Annulled delay slots: each counts as one instruction but is not fetched.</summary>
    public long AnnulledSlots;

    /// <summary>The bytes of the call log used: 8 for each call and return.</summary>
    public long LogBytes;

    /// <summary>The host address of r8 of the current window.</summary>
    public long OutsAndLocals;

    /// <summary>The host address of r24 of the current window.</summary>
    public long Ins;

    /// <summary>In: the host address to go to.</summary>
    public long Start;

    /// <summary>The shared code that ends a call with PC in edi, nPC in esi and the reason in eax.</summary>
    public long ExitAt;

    /// <summary>The shared code that ends a call with PC in edi and nPC the address after it.</summary>
    public long ExitNext;

    /// <summary>The shared code that ends a call because the block at edi is not in the window.</summary>
    public long ExitNotInWindow;

    /// <summary>The shared code that ends a call before the delay slot at esi, with nPC in edi.</summary>
    public long ExitSlotNotInWindow;

    /// <summary>The shared code that goes to the block of the address in edi.</summary>
    public long Transfer;

    /// <summary>
    /// The condition codes as x86 holds them: LAHF's byte in bits 15:8, SETO's in bits 7:0.
    /// </summary>
    public uint Flags;

    /// <summary>Out: PC.</summary>
    public uint PC;

    /// <summary>Out: nPC.</summary>
    public uint NPC;

    /// <summary>Out: a <see cref="SparcJitExit"/>.</summary>
    public int Reason;

    /// <summary>
    /// The address space of loads, or a value no key of the window has while loads may not use it.
    /// </summary>
    public uint LoadSpace;

    /// <summary>As <see cref="LoadSpace"/>, for stores.</summary>
    public uint StoreSpace;

    /// <summary>
    /// Out, from code that notes its instructions (<see cref="SparcBlockTranslator.Notes"/>): how many of them were noted
    /// and then not run. The loop sets it to 0 before each call.
    /// </summary>
    public int NotRun;

    /// <summary>What the mode adds to a fetch window key: 4 in supervisor mode, 0 in user mode.</summary>
    public uint FetchMode;
}

/// <summary>
/// One block of eight instructions, generated code finds it through the fetch window's
/// <see cref="RetroCore.Abstractions.Cpu.InstructionWindow.Translations"/>.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct SparcJitBlock
{
    /// <summary>The entry for a delay slot in the block's first word, with nPC in edi.</summary>
    public const int SlotEntry = 8;

    /// <summary>
    /// The host address of the code for each word, and at <see cref="SlotEntry"/>; where there is
    /// none, the address of shared code that goes back to the loop.
    /// </summary>
    public fixed long Entries[9];

    /// <summary>The key in the fetch window: virtual address and mode.</summary>
    public uint Key;

    /// <summary>How often the loop has met the block without code.</summary>
    public int Met;

    /// <summary>Whether the block has been translated.</summary>
    public int Translated;

    /// <summary>The instruction words, compared before the block is used again.</summary>
    public fixed uint Words[8];
}
