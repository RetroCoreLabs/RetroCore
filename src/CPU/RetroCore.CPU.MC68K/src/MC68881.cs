// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// FPU coprocessor type: 68881, 68882, or integrated 68040 FPU.
    /// </summary>
    public enum FpuType
    {
        /// <summary>No FPU present.</summary>
        None = 0,

        /// <summary>Motorola 68881 Floating-Point Coprocessor.</summary>
        MC68881 = 1,

        /// <summary>Motorola 68882 Floating-Point Coprocessor.</summary>
        MC68882 = 2,

        /// <summary>68040 integrated FPU (set automatically for M68040 CPU level).</summary>
        Integrated68040 = 3
    }

    /// <summary>
    /// Motorola 68881/68882 Floating-Point Coprocessor.
    /// Attaches to an MC68KCpu instance to enable FPU instruction execution.
    ///
    /// The 68881 and 68882 are instruction-set identical. The ONLY behavioral difference
    /// is FSAVE/FRESTORE frame formats:
    ///   68881: Version 0x1F, IDLE frame = 28 bytes (header 0x1F180000)
    ///   68882: Version 0x40, IDLE frame = 60 bytes (header 0x40380000)
    ///   68040: Version 0x41, IDLE frame = 4 bytes  (header 0x41000000)
    ///
    /// Usage:
    ///   var fpu = new MC68881(FpuType.MC68882);
    ///   fpu.AttachTo(cpu);
    /// </summary>
    public class MC68881
    {
        /// <summary>The type of FPU (68881, 68882, or integrated 68040).</summary>
        public FpuType Type { get; }

        /// <summary>
        /// FSAVE version byte for this FPU type.
        /// Software (e.g., Mac OS context switcher) reads this to identify the FPU.
        /// </summary>
        public byte VersionByte
        {
            get
            {
                switch (Type)
                {
                    case FpuType.MC68881: return 0x1F;
                    case FpuType.MC68882: return 0x40;
                    case FpuType.Integrated68040: return 0x41;
                    default: return 0;
                }
            }
        }

        /// <summary>
        /// FSAVE IDLE frame size (bytes after header) for this FPU type.
        /// </summary>
        public byte IdleFrameSize
        {
            get
            {
                switch (Type)
                {
                    case FpuType.MC68881: return 0x18;    // 24 bytes → 28 total
                    case FpuType.MC68882: return 0x38;    // 56 bytes → 60 total
                    case FpuType.Integrated68040: return 0x00; // 0 bytes → 4 total
                    default: return 0;
                }
            }
        }

        /// <summary>
        /// Total IDLE frame size in bytes (including 4-byte header).
        /// </summary>
        public int IdleFrameTotalSize => IdleFrameSize + 4;

        /// <summary>
        /// Create a new FPU coprocessor instance.
        /// </summary>
        public MC68881(FpuType type = FpuType.MC68881)
        {
            Type = type;
        }

        /// <summary>
        /// Attach this FPU to a CPU instance. Enables FPU instructions and
        /// configures FSAVE/FRESTORE frame format.
        /// Resets the FPU state (all FP registers to NaN, control registers to 0).
        /// </summary>
        public void AttachTo(MC68KCpu cpu)
        {
            ref CpuState state = ref cpu.State;
            state.Fpu.FpuEnabled = 1;
            state.Fpu.FpuType = (int)Type;
            state.Fpu.FsaveVersionByte = VersionByte;
            state.Fpu.FsaveIdleFrameSize = IdleFrameSize;
            ResetFpu(ref state);
        }

        /// <summary>
        /// Detach the FPU from a CPU instance. Disables FPU instructions.
        /// </summary>
        public void DetachFrom(MC68KCpu cpu)
        {
            cpu.State.Fpu.FpuEnabled = 0;
            cpu.State.Fpu.FpuType = 0;
        }

        /// <summary>
        /// Reset the FPU to power-on state.
        /// Per 68881 manual: all FP registers set to NaN, FPCR/FPSR/FPIAR zeroed.
        /// </summary>
        public static void ResetFpu(ref CpuState state)
        {
            // All FP registers initialize to NaN (NOT zero)
            double nan = double.NaN;
            state.Fpu.FP0 = nan;
            state.Fpu.FP1 = nan;
            state.Fpu.FP2 = nan;
            state.Fpu.FP3 = nan;
            state.Fpu.FP4 = nan;
            state.Fpu.FP5 = nan;
            state.Fpu.FP6 = nan;
            state.Fpu.FP7 = nan;

            // Control registers zeroed
            state.Fpu.FPCR = 0;
            state.Fpu.FPSR = 0;
            state.Fpu.FPIAR = 0;
            state.Fpu.HasState = 0;
            state.Fpu.HandedOver = 0;
        }
    }
}
