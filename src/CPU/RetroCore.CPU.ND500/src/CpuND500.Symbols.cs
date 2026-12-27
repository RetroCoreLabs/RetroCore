//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500
{
    // Written for the move from the old repository (docs/ND-LEGACY-TO-NUGET-PORT-PLAN.md).
    //
    // The old CPU base class kept a list "address -> symbol" with a symbol type and an
    // "unresolved" mark, which the ND-500 program loader fills and the ND-500 disassembler reads
    // (a label in front of a line, and "; name (UNRESOLVED)" behind one). The CPU base class of
    // this repository has a symbol provider instead, which knows neither that type nor that mark.
    // The members below are the ones of the old base class that the copied ND-500 code calls,
    // word for word, with their comments. Not taken along, because nothing in the copied code
    // calls them: ClearSymbols, GetSymbolDomain, GetAllSymbols.

    /// <summary>
    /// Class to track KeyValue memory address=symbol
    /// Used by debugger/dissasembler/tracer to give more context
    /// </summary>
    public class OSSymbol
    {
        public uint Address { get; set; }
        public string Name { get; set; } = new string(String.Empty);

        public SymbolType SymType { get; set; } = SymbolType.Code;

        /// <summary>
        /// True if this symbol is an unresolved external reference (from a.out relocations)
        /// Used by disassembler to show UNRESOLVED comments
        /// </summary>
        public bool IsUnresolved { get; set; }
    }

    public partial class CpuND500
    {
        Dictionary<uint, OSSymbol> osSymbols = new Dictionary<uint, OSSymbol>();

        /// <summary>
        /// Current active domain for symbol lookup (used by multi-domain architectures like ND-500)
        /// Domain 0 = kernel, 1-255 = user domains
        /// Only one domain's symbols can be active at a time
        /// </summary>
        private byte symbolDomain = 0;

        /// <summary>
        /// Set the current active domain for symbol lookup
        /// Used by multi-domain architectures (like ND-500) where multiple programs
        /// can be loaded at the same virtual address in different domains
        /// Only one domain's symbols can be active at a time
        /// </summary>
        /// <param name="domain">Domain number (0-255, where 0 = kernel)</param>
        /// <exception cref="ArgumentException">If domain number is invalid</exception>
        public void SetSymbolDomain(byte domain)
        {
            symbolDomain = domain;
            Debug.WriteLine($"CPU: Symbol domain switched to {domain}");
        }

        // (In the old base class the symbol type had the default value Code. The base class here
        // has its own AddSymbol(address, name) for its symbol provider, so the type is always
        // given; every caller in the copied code gives it.)
        public void AddSymbol(uint address, string name, SymbolType symType)
        {
            AddSymbol(address, name, symType, isUnresolved: false);
        }

        /// <summary>
        /// Add a symbol with unresolved flag (for external references from a.out files)
        /// Uses zero-allocation patterns and optimized string merging
        /// </summary>
        public void AddSymbol(uint address, string name, SymbolType symType, bool isUnresolved)
        {
            OSSymbol s = new OSSymbol();
            s.Address = address;
            s.Name = name;
            s.SymType = symType;
            s.IsUnresolved = isUnresolved;

            //osSymbols.Add(s);
            if (!osSymbols.TryAdd(address, s))
            {
                // ok, symbol already exists, merge together with new
                OSSymbol old = osSymbols[address];

                // OPTIMIZATION: Use StringBuilder to avoid string allocation
                // Reuse across multiple merges by clearing
                System.Text.StringBuilder sb = new System.Text.StringBuilder(old.Name.Length + name.Length + 2);
                sb.Append(old.Name);
                sb.Append(", ");
                sb.Append(name);
                old.Name = sb.ToString();

                old.SymType |= s.SymType;
                old.IsUnresolved |= s.IsUnresolved;  // If either is unresolved, keep that flag
            }
        }

        /// <summary>
        /// Get unresolved symbol name at a specific address (for disassembly UNRESOLVED comments)
        /// Returns null if no unresolved symbol at this address
        /// High-performance O(1) lookup using dictionary TryGetValue
        /// </summary>
        public string GetUnresolvedSymbolNameAt(uint address)
        {
            if (osSymbols.TryGetValue(address, out OSSymbol symbol))
            {
                if (symbol.IsUnresolved)
                {
                    return symbol.Name;
                }
            }
            return null;
        }

        /// <summary>
        /// Returns a string with symbols for this address
        /// </summary>
        /// <param name="address"></param>
        /// <param name="symType"></param>
        /// <returns></returns>
        public string GetSymbols(uint address, SymbolType symType = SymbolType.Code)
        {
            string symname = "";
            OSSymbol symb;

            if (address == 0x4BC28)
            {
                // showregs, dying..
                Debug.WriteLine("Dying");
            }


            if (osSymbols.TryGetValue(address, out OSSymbol? sym))
            {
                if ((sym.SymType & symType) != 0)
                    return sym.Name;
            }

            /*

			foreach (var sym in osSymbols)
			{
				if ((sym.Address == address) && (sym.SymType == symType))
				{
					if (s.Length != 0) s += ",";
					s += sym.Name;
				}
			}
			*/
            return symname;
        }
    }
}
