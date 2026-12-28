//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Abstractions.Symbols
{
    /// <summary>
    /// Optional mutation surface for in-memory <see cref="ISymbolProvider"/>
    /// implementations. Frozen / file-backed providers (VICE, stabs, a.out,
    /// nd100-ld) deliberately do NOT implement this — their symbol set is
    /// immutable for the lifetime of the load. The
    /// <c>MutableSymbolProvider</c> in <c>RetroCore.Debugger.Symbols</c>
    /// provides the canonical implementation; it powers the legacy
    /// <c>cpu.AddSymbol(address, name)</c> ergonomics on
    /// <c>RetroCore.CPU.Base.CpuBase</c>.
    /// </summary>
    /// <remarks>
    /// <para>This interface is the type-discipline seam: a consumer that
    /// wants to add a label can pattern-match <c>provider is IMutableSymbolProvider</c>
    /// without taking a dependency on the concrete <c>MutableSymbolProvider</c>
    /// class (which lives in a higher-tier package).</para>
    /// </remarks>
    public interface IMutableSymbolProvider : ISymbolProvider
    {
        /// <summary>Add a label at <paramref name="address"/>. Names already there stay.</summary>
        /// <param name="address">Address to label.</param>
        /// <param name="name">Label name. Case-sensitive, ordinal-compared.</param>
        void Add(uint address, string name);

        /// <summary>
        /// Add a symbol of a given kind at <paramref name="address"/>. Names already there stay;
        /// the same name again at the same address gets the new kind.
        /// </summary>
        /// <param name="address">Address of the symbol.</param>
        /// <param name="name">Symbol name. Case-sensitive, ordinal-compared.</param>
        /// <param name="kind">What the symbol is: a function, a variable, a label.</param>
        void Add(uint address, string name, SymbolKind kind);

        /// <summary>Remove every name at <paramref name="address"/>, if any.</summary>
        /// <param name="address">Address whose names should be cleared.</param>
        /// <returns><see langword="true"/> when an entry was removed; <see langword="false"/> when no label was present at the address.</returns>
        bool Remove(uint address);

        /// <summary>Drop every label held by this provider.</summary>
        void Clear();

        /// <summary>Number of symbols currently held. Two names at one address count as two.</summary>
        int Count { get; }
    }
}
