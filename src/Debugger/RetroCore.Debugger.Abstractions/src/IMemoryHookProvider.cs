//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions
{
    /// <summary>
    /// Optional CPU extension point for machines that want to intercept execution
    /// at specific program counters — the classic CP/M BDOS call intercept at PC=0x0005,
    /// or a ROM monitor trap.
    ///
    /// The CPU checks <see cref="HasHooks"/> as a fast path gate; when no provider is
    /// attached the CPU's ExecuteOneCycle does not call <see cref="RunHook"/> at all
    /// (zero overhead). When a provider is attached, the CPU calls <see cref="RunHook"/>
    /// at each instruction-boundary fetch and acts on the returned <see cref="MemoryHookInfo"/>.
    /// </summary>
    public interface IMemoryHookProvider
    {
        /// <summary>
        /// Fast-path gate. True if any hook is registered at any address — lets the CPU
        /// skip the per-instruction <see cref="RunHook"/> call when the list is empty.
        /// Implementations should keep this O(1).
        /// </summary>
        bool HasHooks { get; }

        /// <summary>
        /// Ask the provider whether the current PC has a registered hook and, if so,
        /// invoke it. Returns <see cref="MemoryHookInfo.NoHookFound"/> when no hook
        /// matches — the CPU then continues normal execution at this PC.
        /// </summary>
        /// <param name="programCounter">Current CPU PC (about to be fetched).</param>
        MemoryHookInfo RunHook(uint programCounter);
    }
}
