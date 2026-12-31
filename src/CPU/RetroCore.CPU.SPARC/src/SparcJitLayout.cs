//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Where generated code finds things: distances from the CPU state (rbx) and from the context (rbp).
/// </summary>
/// <remarks>
/// The windows' arrays are pinned and so is the context, so their distances never change. An x86
/// memory operand holds a distance of 32 bits; <see cref="TryCreate"/> refuses arrays further away,
/// and the CPU then runs without generated code.
/// </remarks>
internal sealed unsafe class SparcJitLayout
{
    // From the CPU state.
    public int RegisterFile;
    public int CWP;
    public int WIM;
    public int Y;

    // From the context.
    public int ExitAt;
    public int ExitNext;
    public int ExitNotInWindow;
    public int ExitSlotNotInWindow;
    public int Transfer;
    public int NotRun;
    public int LoadSpace;
    public int StoreSpace;
    public int FetchKeys;
    public int FetchTranslations;
    public int LoadKeys;
    public int LoadLines;
    public int StoreKeys;
    public int StoreLines;
    public int DataWords;

    /// <summary>
    /// Works the distances out.
    /// </summary>
    /// <param name="state">
    /// The CPU state.
    /// </param>
    /// <param name="context">
    /// The context, in memory that does not move.
    /// </param>
    /// <param name="fetch">
    /// The fetch window; it must hold many blocks.
    /// </param>
    /// <param name="data">
    /// The data window; its arrays must be pinned.
    /// </param>
    /// <param name="layout">
    /// The distances.
    /// </param>
    /// <returns>
    /// False when an array is too far from the context for a 32-bit distance.
    /// </returns>
    public static bool TryCreate(ref CpuState state, byte[] context, InstructionWindow fetch, DataWindow data, out SparcJitLayout layout)
    {
        layout = new SparcJitLayout();
        ref byte start = ref Unsafe.As<CpuState, byte>(ref state);
        layout.RegisterFile = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<uint, byte>(ref state.RegFile[0]));
        layout.CWP = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<int, byte>(ref state.CWP));
        layout.WIM = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<uint, byte>(ref state.WIM));
        layout.Y = (int)Unsafe.ByteOffset(ref start, ref Unsafe.As<uint, byte>(ref state.Y));

        layout.ExitAt = Of(nameof(SparcJitContext.ExitAt));
        layout.ExitNext = Of(nameof(SparcJitContext.ExitNext));
        layout.ExitNotInWindow = Of(nameof(SparcJitContext.ExitNotInWindow));
        layout.ExitSlotNotInWindow = Of(nameof(SparcJitContext.ExitSlotNotInWindow));
        layout.Transfer = Of(nameof(SparcJitContext.Transfer));
        layout.NotRun = Of(nameof(SparcJitContext.NotRun));
        layout.LoadSpace = Of(nameof(SparcJitContext.LoadSpace));
        layout.StoreSpace = Of(nameof(SparcJitContext.StoreSpace));

        nint from = Marshal.UnsafeAddrOfPinnedArrayElement(context, 0);
        return Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(fetch.Keys, 0), fetch.Keys.Length * 4, out layout.FetchKeys)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(fetch.Translations, 0), fetch.Translations.Length * 8, out layout.FetchTranslations)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(data.LoadKeys, 0), data.LoadKeys.Length * 4, out layout.LoadKeys)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(data.LoadLines, 0), data.LoadLines.Length * 4, out layout.LoadLines)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(data.StoreKeys, 0), data.StoreKeys.Length * 4, out layout.StoreKeys)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(data.StoreLines, 0), data.StoreLines.Length * 4, out layout.StoreLines)
            && Reaches(from, Marshal.UnsafeAddrOfPinnedArrayElement(data.Words, 0), data.Words.Length * 4, out layout.DataWords);
    }

    /// <summary>
    /// The distance of a field from the start of the context.
    /// </summary>
    /// <param name="field">
    /// The name of a field of <see cref="SparcJitContext"/>.
    /// </param>
    /// <returns>
    /// The bytes.
    /// </returns>
    public static int Of(string field) => (int)Marshal.OffsetOf<SparcJitContext>(field);

    private static bool Reaches(nint from, nint array, int bytes, out int distance)
    {
        long far = array - from;
        distance = unchecked((int)far);
        return far >= int.MinValue && far + bytes <= int.MaxValue;
    }
}
