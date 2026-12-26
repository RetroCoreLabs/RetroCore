//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;

namespace RetroCore.Debugger.Symbols.Benchmarks
{
    /// <summary>
    /// Entry point. Run with <c>dotnet run -c Release --project
    /// src/Debugger/RetroCore.Debugger.Symbols/benchmarks/
    /// RetroCore.Debugger.Symbols.Benchmarks.csproj</c>.
    /// </summary>
    public static class Program
    {
        /// <summary>Main entry — forwards CLI args to BenchmarkDotNet.</summary>
        public static void Main(string[] args)
        {
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
        }
    }

    /// <summary>
    /// Baseline benchmarks for the Bucket-1 hot-path lookups. Wave D9
    /// will lock the numbers into <c>perf-history.jsonl</c> alongside the
    /// CPU perf gates.
    /// </summary>
    [MemoryDiagnoser]
    public class SymbolLookupBenchmarks
    {
        private FrozenSymbolTable _table = null!;
        private uint _queryPc;

        /// <summary>Symbol count to populate the table with — vary to see scaling.</summary>
        [Params(100, 1000, 10000)]
        public int SymbolCount { get; set; }

        /// <summary>Build a table with <see cref="SymbolCount"/> functions, all in main.c.</summary>
        [GlobalSetup]
        public void Setup()
        {
            SymbolTableBuilder b = new SymbolTableBuilder();
            for (int i = 0; i < SymbolCount; i++)
            {
                uint addr = 0x1000u + (uint)i * 0x40u;
                b.AddSymbol(new SymbolEntry(
                    name: "func_" + i.ToString(),
                    address: addr,
                    endAddress: addr + 0x40u,
                    kind: SymbolKind.Function,
                    attributes: SymbolAttributes.None,
                    binding: SymbolBinding.Global,
                    visibility: SymbolVisibility.Default,
                    storage: StorageLocation.None,
                    typeString: null,
                    scopeFunctionName: null,
                    sourcePath: "main.c",
                    line: i + 10,
                    moduleId: 0u));
                b.AddSourceLine("main.c", i + 10, addr);
            }
            _table = b.Freeze();
            _queryPc = 0x1000u + (uint)(SymbolCount / 2) * 0x40u + 8u;
        }

        /// <summary>Cold-path PC → entry lookup. Returns the full SymbolEntry struct (~80 bytes stack copy).</summary>
        [Benchmark]
        public bool TryResolveAddress()
            => _table.TryResolveAddress(_queryPc, out _);

        /// <summary>Hot-path PC → name+base lookup. Allocation-free; returns spans into provider-owned strings.</summary>
        [Benchmark]
        public bool TryResolveAddressName()
            => _table.TryResolveAddressName(_queryPc, out _, out _);

        /// <summary>Hot-path PC → (file, line) lookup. Allocation-free.</summary>
        [Benchmark]
        public bool TryGetSourceLine()
            => _table.TryGetSourceLine(_queryPc, out _, out _);

        /// <summary>
        /// Tracer-shaped per-instruction cost: both hot-path resolvers
        /// fired once each, results combined into a sink so the JIT
        /// doesn't optimise them away. Represents the realistic
        /// per-traced-instruction overhead the <c>DisassemblyTracer</c>
        /// pays when both <c>AddressNameLookup</c> and
        /// <c>SourceLineLookup</c> are wired from an
        /// <c>ISymbolProvider</c>.
        /// </summary>
        [Benchmark]
        public int TracerCombinedLookup()
        {
            int sink = 0;
            if (_table.TryResolveAddressName(_queryPc, out System.ReadOnlySpan<char> name, out uint baseAddr))
            {
                sink += name.Length + (int)(_queryPc - baseAddr);
            }
            if (_table.TryGetSourceLine(_queryPc, out System.ReadOnlySpan<char> path, out int line))
            {
                sink += path.Length + line;
            }
            return sink;
        }
    }
}
