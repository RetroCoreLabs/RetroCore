//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Chips
{
    /// <summary>
    /// Applied to a single value of a register-offset enum (see
    /// <see cref="ChipRegisterMapAttribute"/>) to declare per-bit decode
    /// metadata and access semantics for that register. Generic tooling reads
    /// this to render bit-level state — e.g. the Cli <c>chip.decode</c>
    /// command, host UI register inspectors.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both fields are optional. A register may declare just access semantics
    /// (no bit enum) when its bits have no fixed meaning, or just a bit enum
    /// (default access) when the read is harmless.
    /// </para>
    /// <para>
    /// Example:
    /// <code>
    /// public enum CrtcRegister
    /// {
    ///     [System.ComponentModel.Description("Video Control Register")]
    ///     [ChipRegisterBits(typeof(VideoControlBits), Access = RegisterAccess.ReadWrite)]
    ///     VideoControl = 8,
    /// }
    ///
    /// [Flags]
    /// public enum VideoControlBits : byte
    /// {
    ///     [System.ComponentModel.Description("Display enable — output active when set")]
    ///     DEN = 1 shl 0,
    ///     [System.ComponentModel.Description("Cursor blink rate: 0=solid, 1=blink")]
    ///     CB  = 1 shl 5,
    /// }
    /// </code>
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = false)]
    public sealed class ChipRegisterBitsAttribute : Attribute
    {
        /// <summary>
        /// Optional <see cref="FlagsAttribute"/>-decorated enum whose members
        /// represent individual bits inside the register. <see langword="null"/>
        /// when the register has no fixed bit layout.
        /// </summary>
        public Type? BitsEnum { get; }

        /// <summary>
        /// Access semantics. Tools honour this when deciding whether to read
        /// the register during bulk snapshots.
        /// </summary>
        public RegisterAccess Access { get; set; } = RegisterAccess.Unspecified;

        /// <summary>
        /// True on a write-only register whose debug read gives the value last written, so that tools can show it.
        /// </summary>
        /// <remarks>
        /// A program cannot read such a register back, but the chip keeps the value. Leave it false when the debug read at
        /// this address gives something else: a command register often shares its address with a status register, and then
        /// the debug read gives the status.
        /// </remarks>
        public bool DebugReadGivesWrittenValue { get; set; }

        /// <summary>
        /// Construct the attribute pointing at the bit-decode enum.
        /// </summary>
        /// <param name="bitsEnum">
        /// <see cref="FlagsAttribute"/>-decorated enum whose values are bit
        /// masks for the register. Pass <see langword="null"/> when only
        /// access semantics are declared.
        /// </param>
        public ChipRegisterBitsAttribute(Type? bitsEnum = null)
        {
            BitsEnum = bitsEnum;
        }
    }
}
