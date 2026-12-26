//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Hosting.Machines.Bootstrap
{
    /// <summary>
    /// String-token conventions the Cli host bootstrap publishes into
    /// <see cref="ICommandContext.State"/> on every machine attach so
    /// <c>[CommandModule(RequireCapabilities = new[] { ... })]</c> can gate
    /// activation on chip / CPU / family presence without inventing new
    /// attribute fields. Together with the typed
    /// <see cref="IMachineAttachmentInfo"/> service used by command
    /// handlers, this gives us "lightweight string gating + strongly-typed
    /// lookup" without growing the attribute surface.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three token prefixes are published by <see cref="PublishToState"/>:
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>chip:TYPE-NAME</c> — for every chip CLR type present (concrete class) AND every <c>RetroCore.*</c> interface implemented by any chip (e.g., <c>chip:Sid</c>, <c>chip:ISoundChip</c>, <c>chip:IDisplayChip</c>).</description></item>
    ///   <item><description><c>cpu:TYPE-NAME</c> — for the active CPU type AND every CPU base class up the chain (so <c>cpu:CpuMC68K</c> matches when the active CPU is <c>CpuMC68030</c>).</description></item>
    ///   <item><description><c>family:FAMILY</c> — case-insensitive match against <c>[Machine].Family</c>.</description></item>
    /// </list>
    /// <para>
    /// Two earlier formats — <c>chip-part:PART-NUMBER</c> and
    /// <c>machine:TYPE-NAME</c> — were removed in the Phase-2 audit polish
    /// pass after the inventory found zero <c>RequireCapabilities</c>
    /// consumers for either. The typed lookups
    /// (<see cref="IMachineAttachmentInfo.ChipPartNumbers"/> and
    /// <see cref="IMachineAttachmentInfo.MachineType"/>) are unaffected and
    /// still available to command handlers that need them.
    /// </para>
    /// <para>
    /// Gating modules choose the right token:
    /// <code>
    /// // category-level — works for SID, AY-3-8910, POKEY, YM2149, ...
    /// [CommandModule(RequireCapabilities = new[] { "chip:ISoundChip" })]
    ///
    /// // specific chip
    /// [CommandModule(RequireCapabilities = new[] { "chip:Sid" })]
    ///
    /// // CPU family
    /// [CommandModule(RequireCapabilities = new[] { "cpu:CpuMC68K" })]
    ///
    /// // machine family (case-insensitive)
    /// [CommandModule(RequireCapabilities = new[] { "family:Sun" })]
    /// </code>
    /// </para>
    /// <para>
    /// Token names use the simple type name (e.g., <c>ISoundChip</c>, not
    /// <c>RetroCore.Abstractions.Chips.ISoundChip</c>) so
    /// they read cleanly in source. Collisions across namespaces are
    /// possible in theory; in practice the
    /// <c>RetroCore.*</c> namespace family is uniform enough
    /// that simple names are unambiguous.
    /// </para>
    /// <para>
    /// To gate a module on a specific machine class, prefer the typed
    /// <c>RequireContextType = typeof(MyMachine)</c> field on
    /// <c>[CommandModule]</c> over a string token — same surface, compile-time
    /// safety.
    /// </para>
    /// </remarks>
    public static class CapabilityTokens
    {
        /// <summary>Token prefix for chip CLR type / interface presence.</summary>
        public const string ChipPrefix = "chip:";

        /// <summary>Token prefix for active CPU CLR type.</summary>
        public const string CpuPrefix = "cpu:";

        /// <summary>Token prefix for attached machine's <c>[Machine].Family</c>.</summary>
        public const string FamilyPrefix = "family:";

        /// <summary>
        /// Compute the chip-presence token for a given CLR type. Use this
        /// in a module attribute: <c>"chip:" + nameof(ISoundChip)</c> →
        /// <c>"chip:ISoundChip"</c>. Helper purely for type-safety —
        /// modules can also write the literal string directly.
        /// </summary>
        /// <param name="chipTypeOrInterface">Chip CLR type or interface.</param>
        public static string Chip(Type chipTypeOrInterface)
        {
            if (chipTypeOrInterface == null) throw new ArgumentNullException(nameof(chipTypeOrInterface));
            return ChipPrefix + chipTypeOrInterface.Name;
        }

        /// <summary>Compute the CPU-presence token for a CLR type.</summary>
        /// <param name="cpuType">CPU CLR type (concrete class or base class).</param>
        public static string Cpu(Type cpuType)
        {
            if (cpuType == null) throw new ArgumentNullException(nameof(cpuType));
            return CpuPrefix + cpuType.Name;
        }

        /// <summary>Compute the machine-family token for a family string.</summary>
        /// <param name="family"><c>[Machine].Family</c> value.</param>
        public static string Family(string family)
        {
            if (family == null) throw new ArgumentNullException(nameof(family));
            return FamilyPrefix + family;
        }

        /// <summary>
        /// Refresh every capability token under <paramref name="state"/>
        /// from a current <see cref="IMachineAttachmentInfo"/> snapshot.
        /// Removes stale tokens first (so detaching a machine clears its
        /// previous capability set), then publishes the new set with each
        /// token value set to <see langword="true"/>.
        /// </summary>
        /// <param name="state">Context state dictionary to mutate.</param>
        /// <param name="info">Attachment snapshot; pass an emptied instance to clear.</param>
        public static void PublishToState(IDictionary<string, object?> state, IMachineAttachmentInfo info)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (info == null) throw new ArgumentNullException(nameof(info));

            // 1. Remove every token we own — chip:*, cpu:*, family:*.
            //    Snapshot the keys first so we can delete while iterating.
            List<string> stale = new List<string>();
            foreach (string key in state.Keys)
            {
                if (IsOwnedToken(key)) stale.Add(key);
            }
            for (int i = 0; i < stale.Count; i++) state.Remove(stale[i]);

            // 2. Publish the current snapshot.
            foreach (Type chipType in info.ChipTypes)
            {
                state[ChipPrefix + chipType.Name] = true;
            }
            foreach (Type iface in info.ChipInterfaces)
            {
                state[ChipPrefix + iface.Name] = true;
            }
            if (info.CpuType != null)
            {
                // Walk the inheritance chain so a module gated on the family
                // base class (e.g., "cpu:CpuMC68K") activates for every
                // subclass.
                Type? t = info.CpuType;
                while (t != null && t != typeof(object))
                {
                    state[CpuPrefix + t.Name] = true;
                    t = t.BaseType;
                }
            }
            if (!string.IsNullOrEmpty(info.MachineFamily))
            {
                state[FamilyPrefix + info.MachineFamily!] = true;
            }
        }

        /// <summary>
        /// Returns <see langword="true"/> when the supplied state key was
        /// published by this class (so the bootstrap can clear it on detach
        /// / republish without touching foreign keys).
        /// </summary>
        /// <param name="key">State dictionary key to test.</param>
        private static bool IsOwnedToken(string key)
        {
            return key.StartsWith(ChipPrefix, StringComparison.Ordinal)
                || key.StartsWith(CpuPrefix, StringComparison.Ordinal)
                || key.StartsWith(FamilyPrefix, StringComparison.Ordinal);
        }
    }
}
