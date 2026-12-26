//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Debugger.Symbols.Internal
{
    /// <summary>
    /// Lexical-scope tracker. For a given PC, returns the indices of
    /// every Local / Parameter / Register / Global entry visible at that
    /// PC inside its containing function. Backs
    /// <see cref="FrozenSymbolTable.GetSymbolsInScope"/>.
    /// </summary>
    /// <remarks>
    /// <para>Data structure: a sorted array of scope regions, each
    /// carrying <c>(startPc, endPc, firstVarIndex, varCount)</c>. Variables
    /// belonging to a scope live in a packed slice of the global variable
    /// index array <c>[firstVarIndex .. firstVarIndex+varCount)</c>.
    /// Binary search on <c>startPc</c> finds the candidate; a linear
    /// walk through enclosing parent scopes catches nested-block locals.
    /// </para>
    /// <para>v1 (stabs source — N_LBRAC/N_RBRAC pairs) populates one
    /// scope per function plus nested blocks. v2 (DWARF DW_TAG_lexical_block)
    /// uses the same shape — only the reader differs.</para>
    /// </remarks>
    public sealed class ScopeTree
    {
        /// <summary>One scope region.</summary>
        public readonly struct Region
        {
            /// <summary>Inclusive lower bound of the scope's PC range.</summary>
            public uint StartPc { get; }
            /// <summary>Inclusive upper bound. Use <see cref="uint.MaxValue"/> for "function never ends here" markers.</summary>
            public uint EndPc { get; }
            /// <summary>Index into the variable-index array of the first variable belonging to this scope.</summary>
            public int FirstVarSlot { get; }
            /// <summary>Number of consecutive variable indices starting at <see cref="FirstVarSlot"/>.</summary>
            public int VarCount { get; }

            /// <summary>Construct a scope region.</summary>
            public Region(uint startPc, uint endPc, int firstVarSlot, int varCount)
            {
                StartPc = startPc;
                EndPc = endPc;
                FirstVarSlot = firstVarSlot;
                VarCount = varCount;
            }
        }

        // Sorted by StartPc ascending; ties broken by EndPc descending so
        // wider (outer) scopes come before narrower (inner) ones —
        // matches the stabs N_LBRAC nesting order.
        private readonly Region[] _regions;

        // Packed variable-index array: each region's [FirstVarSlot .. +VarCount)
        // slice points at indices into the FrozenSymbolTable.Entries array.
        private readonly int[] _varIndices;

        /// <summary>Construct from frozen sorted arrays.</summary>
        public ScopeTree(Region[] regions, int[] varIndices)
        {
            _regions = regions ?? throw new ArgumentNullException(nameof(regions));
            _varIndices = varIndices ?? throw new ArgumentNullException(nameof(varIndices));
        }

        /// <summary>Empty scope tree — used by providers without stabs N_LBRAC info (VICE labels, etc.).</summary>
        public static readonly ScopeTree Empty = new ScopeTree(Array.Empty<Region>(), Array.Empty<int>());

        /// <summary>Number of scope regions.</summary>
        public int Count => _regions.Length;

        /// <summary>
        /// Find every region containing <paramref name="pc"/> and accumulate
        /// their variable slices into <paramref name="output"/>. Caller
        /// owns the list — typically allocated per request and discarded.
        /// </summary>
        /// <remarks>
        /// Linear walk across the regions array — most functions have
        /// fewer than 10 scope regions in practice (function-body + a handful
        /// of nested blocks). For pathological cases (deeply-nested C++
        /// templates) consider a tree structure later; v1 keeps it
        /// simple.
        /// </remarks>
        public void CollectVisibleAt(uint pc, List<int> output)
        {
            Region[] regions = _regions;
            int[] varIndices = _varIndices;
            for (int i = 0; i < regions.Length; i++)
            {
                Region r = regions[i];
                if (r.StartPc <= pc && pc <= r.EndPc)
                {
                    int end = r.FirstVarSlot + r.VarCount;
                    for (int v = r.FirstVarSlot; v < end; v++)
                    {
                        output.Add(varIndices[v]);
                    }
                }
            }
        }

        /// <summary>The packed variable-index array — exposed for diagnostics and tests.</summary>
        public ReadOnlySpan<int> VarIndices => _varIndices;

        /// <summary>The scope-region array — exposed for diagnostics and tests.</summary>
        public ReadOnlySpan<Region> Regions => _regions;
    }
}
