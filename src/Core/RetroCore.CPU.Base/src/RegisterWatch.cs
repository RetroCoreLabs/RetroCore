//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Base
{
    /// <summary>
    /// How a <see cref="RegisterWatch"/> decides whether to fire.
    /// </summary>
    /// <remarks>
    /// A bit-watch is NOT a separate mode — it is just a <see cref="ValueMatch"/>
    /// (or an <see cref="AnyChange"/>) with a non-all-ones <see cref="RegisterWatch.Mask"/>.
    /// One comparison path therefore covers value, masked-value, and single-bit watches.
    /// </remarks>
    public enum RegisterWatchMode
    {
        /// <summary>
        /// Fire whenever the masked register value differs from the previous masked value.
        /// </summary>
        AnyChange,

        /// <summary>
        /// Fire on the edge into the state where the masked register value satisfies
        /// <see cref="RegisterWatch.Op"/> against <see cref="RegisterWatch.Target"/>.
        /// </summary>
        ValueMatch,
    }

    /// <summary>
    /// The use of a register that a <see cref="RegisterWatch"/> waits for.
    /// </summary>
    [System.Flags]
    public enum RegisterWatchAccess
    {
        /// <summary>
        /// Not a use: the watch looks at the value between instructions.
        /// </summary>
        None = 0,

        /// <summary>
        /// An instruction read the register.
        /// </summary>
        Read = 1,

        /// <summary>
        /// An instruction wrote the register, also when it wrote the value that was there.
        /// </summary>
        Write = 2,
    }

    /// <summary>
    /// Comparison operator applied by a <see cref="RegisterWatchMode.ValueMatch"/> watch.
    /// </summary>
    public enum RegisterWatchOp
    {
        /// <summary>Masked value equals the target.</summary>
        Eq,

        /// <summary>Masked value differs from the target.</summary>
        Ne,

        /// <summary>Masked value is strictly less than the target (unsigned).</summary>
        Lt,

        /// <summary>Masked value is strictly greater than the target (unsigned).</summary>
        Gt,

        /// <summary>Masked value is less than or equal to the target (unsigned).</summary>
        Le,

        /// <summary>Masked value is greater than or equal to the target (unsigned).</summary>
        Ge,
    }

    /// <summary>
    /// Named delegate that reads the current value of a single architectural register
    /// out of a CPU's <see cref="RegistersBase"/> container and widens it to 64 bits.
    /// </summary>
    /// <remarks>
    /// Built once (and cached) by <see cref="RegistersBase.TryBuildLiveAccessor"/> when a
    /// watch is armed — never allocated on the execute hot path. The compiled accessor
    /// avoids the per-call boxing a reflective <c>PropertyInfo.GetValue</c> would incur,
    /// which matters because the watch is sampled on EVERY instruction while a debugger
    /// runs the CPU at full speed waiting for the trigger.
    ///
    /// Named delegate (not <see cref="System.Func{T,TResult}"/>) per the RetroCore
    /// "no bare Func/Action" rule — see DOCS/CSharp_Coding_Standards.md §4.
    /// </remarks>
    /// <param name="registers">The CPU register container to read from.</param>
    /// <returns>The current register value, zero-extended into a <see cref="ulong"/>.</returns>
    public delegate ulong RegisterReadAccessor(RegistersBase registers);

    /// <summary>
    /// One armed register watchpoint: break when a CPU register changes, matches a value,
    /// or has a specific bit flip — sampled at each instruction boundary.
    /// </summary>
    /// <remarks>
    /// Mutable struct (not <c>readonly</c>) because <see cref="LastValue"/>,
    /// <see cref="Primed"/>, and <see cref="WasMatched"/> are updated in place each
    /// evaluation via <c>ref</c> into the owning array — exactly like <c>CpuState</c>.
    /// Every watch carries a <see cref="Mask"/>; plain value-match and any-change are the
    /// mask-all-ones special cases, and a bit watch is just <c>Mask = 1UL &lt;&lt; bit</c>.
    /// </remarks>
    public struct RegisterWatch
    {
        /// <summary>Stable identifier assigned by <see cref="CpuBase.ArmRegisterWatch"/>; reported as the hit id.</summary>
        public int Id;

        /// <summary>Compiled accessor that reads the watched register's current value.</summary>
        public RegisterReadAccessor Read;

        /// <summary>Human-readable register name (e.g. <c>"USP"</c>) for hit reporting and listing.</summary>
        public string RegisterName;

        /// <summary>Whether this watch fires on any change or on a value match.</summary>
        public RegisterWatchMode Mode;

        /// <summary>Comparison operator for <see cref="RegisterWatchMode.ValueMatch"/>.</summary>
        public RegisterWatchOp Op;

        /// <summary>Target value compared against the masked register value (value-match only).</summary>
        public ulong Target;

        /// <summary>Bit mask applied to both the current and previous value before comparison. Default is all-ones.</summary>
        public ulong Mask;

        /// <summary>Previous masked register value, updated every evaluation.</summary>
        public ulong LastValue;

        /// <summary>False until the first evaluation (or arm-time priming) captures the baseline in <see cref="LastValue"/>.</summary>
        public bool Primed;

        /// <summary>
        /// The use waited for. With <see cref="RegisterWatchAccess.None"/> the value decides; otherwise
        /// <see cref="Mode"/>, <see cref="Op"/>, <see cref="Target"/> and <see cref="Mask"/> have no meaning.
        /// </summary>
        public RegisterWatchAccess Access;

        /// <summary>
        /// The bit of the register in <see cref="CpuBase.RegisterUseBit"/>, filled in by <see cref="CpuBase.ArmRegisterWatch"/>.
        /// </summary>
        internal uint UseBit;

        /// <summary>Whether the value-match condition held at the previous evaluation — drives edge-only firing.</summary>
        public bool WasMatched;
    }
}
