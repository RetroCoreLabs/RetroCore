//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Named RISC-V presets. Each one is nothing more than a set of <see cref="IsaExtensions"/> flags.
/// </summary>
/// <remarks>
/// A preset that names an extension this CPU does not implement yet (A, C, F, D) makes the
/// <see cref="CpuRiscV"/> constructor throw; it is never quietly reduced to a smaller set.
/// </remarks>
public enum CpuLevel
{
    /// <summary>
    /// RV32I with Zicsr, Zifencei, Zicntr and Zihpm. No optional extensions.
    /// </summary>
    RV32I_MAFD_None = 0,

    /// <summary>
    /// RV32I plus M.
    /// </summary>
    RV32IM = 1,

    /// <summary>
    /// RV32IMA.
    /// </summary>
    RV32IMA = 2,

    /// <summary>
    /// RV32IMAC, the common embedded target.
    /// </summary>
    RV32IMAC = 3,

    /// <summary>
    /// RV32GC: IMAFD, Zicsr, Zifencei and C.
    /// </summary>
    RV32GC = 4,

    /// <summary>
    /// RV64I with Zicsr, Zifencei, Zicntr and Zihpm. No optional extensions.
    /// </summary>
    RV64I = 5,

    /// <summary>
    /// RV64I plus M.
    /// </summary>
    RV64IM = 6,

    /// <summary>
    /// RV64IMAC.
    /// </summary>
    RV64IMAC = 7,

    /// <summary>
    /// RV64GC, the Linux target: IMAFD, Zicsr, Zifencei and C.
    /// </summary>
    RV64GC = 8,
}

/// <summary>
/// Maps a <see cref="CpuLevel"/> onto its <see cref="IsaExtensions"/> flags.
/// </summary>
public static class CpuLevelExtensions
{
    // Zicsr is always present; these are the unprivileged extensions every preset carries.
    private const IsaExtensions Base = IsaExtensions.Zifencei | IsaExtensions.Zicntr | IsaExtensions.Zihpm;

    /// <summary>
    /// The extension flags a preset stands for.
    /// </summary>
    /// <param name="level">
    /// The preset.
    /// </param>
    /// <returns>
    /// Its flags, including ones not implemented yet.
    /// </returns>
    public static IsaExtensions ToExtensions(this CpuLevel level) => level switch
    {
        CpuLevel.RV32I_MAFD_None => Base,
        CpuLevel.RV32IM => Base | IsaExtensions.M,
        CpuLevel.RV32IMA => Base | IsaExtensions.M | IsaExtensions.A,
        CpuLevel.RV32IMAC => Base | IsaExtensions.M | IsaExtensions.A | IsaExtensions.C,
        CpuLevel.RV32GC => Base | IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C,
        CpuLevel.RV64I => Base,
        CpuLevel.RV64IM => Base | IsaExtensions.M,
        CpuLevel.RV64IMAC => Base | IsaExtensions.M | IsaExtensions.A | IsaExtensions.C,
        CpuLevel.RV64GC => Base | IsaExtensions.M | IsaExtensions.A | IsaExtensions.F | IsaExtensions.D | IsaExtensions.C,
        _ => throw new System.ArgumentOutOfRangeException(nameof(level), level, "Unknown RISC-V preset."),
    };

    /// <summary>
    /// The register width a preset stands for.
    /// </summary>
    /// <param name="level">
    /// The preset.
    /// </param>
    /// <returns>
    /// <see cref="Xlen.Rv32"/> for the RV32 presets, <see cref="Xlen.Rv64"/> for the RV64 ones.
    /// </returns>
    public static Xlen ToXlen(this CpuLevel level) => level switch
    {
        CpuLevel.RV32I_MAFD_None or CpuLevel.RV32IM or CpuLevel.RV32IMA or CpuLevel.RV32IMAC or CpuLevel.RV32GC => Xlen.Rv32,
        CpuLevel.RV64I or CpuLevel.RV64IM or CpuLevel.RV64IMAC or CpuLevel.RV64GC => Xlen.Rv64,
        _ => throw new System.ArgumentOutOfRangeException(nameof(level), level, "Unknown RISC-V preset."),
    };
}
