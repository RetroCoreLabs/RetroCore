//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Internal;
using RetroCore.Debugger.Symbols.Readers.Nm;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Internal
{
    /// <summary>
    /// End-to-end test of the builder + frozen table: feed in a small
    /// symbol set + line table + scope, freeze, exercise every lookup
    /// surface. Acts as the integration baseline for D4/D5 readers.
    /// </summary>
    [TestFixture]
    public class FrozenSymbolTableTests
    {
        private static FrozenSymbolTable BuildSampleTable()
        {
            SymbolTableBuilder b = new SymbolTableBuilder();

            // main function at 0x1000, lines 10-20 in main.c
            int mainIdx = b.AddSymbol(new SymbolEntry(
                name: "main",
                address: 0x1000u,
                endAddress: 0x1040u,
                kind: SymbolKind.Function,
                attributes: SymbolAttributes.None,
                binding: SymbolBinding.Global,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.None,
                typeString: null,
                scopeFunctionName: null,
                sourcePath: "main.c",
                line: 10,
                moduleId: 0u));

            // foo function at 0x2000
            b.AddSymbol(new SymbolEntry(
                name: "foo",
                address: 0x2000u,
                endAddress: 0x2020u,
                kind: SymbolKind.Function,
                attributes: SymbolAttributes.None,
                binding: SymbolBinding.Global,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.None,
                typeString: null,
                scopeFunctionName: null,
                sourcePath: "main.c",
                line: 25,
                moduleId: 0u));

            // local int x in main
            int xIdx = b.AddSymbol(new SymbolEntry(
                name: "x",
                address: 0u,
                endAddress: 0u,
                kind: SymbolKind.LocalVariable,
                attributes: SymbolAttributes.None,
                binding: SymbolBinding.Local,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.BRegister(-1),
                typeString: "int",
                scopeFunctionName: "main",
                sourcePath: "main.c",
                line: 11,
                moduleId: 0u));

            // parameter argc in main
            int argcIdx = b.AddSymbol(new SymbolEntry(
                name: "argc",
                address: 0u,
                endAddress: 0u,
                kind: SymbolKind.Parameter,
                attributes: SymbolAttributes.None,
                binding: SymbolBinding.Local,
                visibility: SymbolVisibility.Default,
                storage: StorageLocation.BRegister(2),
                typeString: "int",
                scopeFunctionName: "main",
                sourcePath: "main.c",
                line: 10,
                moduleId: 0u));

            // Source-line table for main.c
            b.AddSourceLine("main.c", 10, 0x1000u);
            b.AddSourceLine("main.c", 11, 0x1010u);
            b.AddSourceLine("main.c", 12, 0x1018u);
            b.AddSourceLine("main.c", 15, 0x1024u);
            b.AddSourceLine("main.c", 25, 0x2000u);

            // Scope: main covers 0x1000-0x103f, x + argc visible inside.
            b.AddScope(0x1000u, 0x103Fu, new[] { argcIdx, xIdx });

            return b.Freeze();
        }

        [Test]
        public void TryResolveAddress_InMain_ReturnsMain()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryResolveAddress(0x1018u, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("main"));
        }

        [Test]
        public void TryResolveAddress_InFoo_ReturnsFoo()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryResolveAddress(0x2010u, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("foo"));
        }

        [Test]
        public void TryResolveExactAddress_OnlyMatchesEntryPoint()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryResolveExactAddress(0x1000u, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("main"));
            Assert.That(t.TryResolveExactAddress(0x1018u, out _), Is.False);
        }

        [Test]
        public void TryResolveName_KnownName_ReturnsEntry()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryResolveName("foo", out SymbolEntry e), Is.True);
            Assert.That(e.Address, Is.EqualTo(0x2000u));
        }

        [Test]
        public void TryGetSourceLocation_ResolvesViaNearestSymbol()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryGetSourceLocation(0x1018u, out SourceLocation loc), Is.True);
            Assert.That(loc.Path, Is.EqualTo("main.c"));
            Assert.That(loc.Line, Is.GreaterThan(0));
        }

        /// <summary>
        /// The line comes from the line table, not from where the function begins.
        /// </summary>
        /// <param name="address">
        /// The address looked up.
        /// </param>
        /// <param name="expected">
        /// The line of the last row at or below it.
        /// </param>
        [TestCase(0x1000u, 10)]
        [TestCase(0x1017u, 11)]
        [TestCase(0x1018u, 12)]
        [TestCase(0x1023u, 12)]
        [TestCase(0x1024u, 15)]
        [TestCase(0x2004u, 25)]
        public void SourceLine_IsTheLineOfTheInstruction(uint address, int expected)
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryGetSourceLocation(address, out SourceLocation loc), Is.True);
            Assert.That(loc.Line, Is.EqualTo(expected));
            Assert.That(t.TryGetSourceLine(address, out _, out int line), Is.True);
            Assert.That(line, Is.EqualTo(expected));
        }

        /// <summary>
        /// A function without lines, for example from an assembler library, does not get the last
        /// line of the function in front of it.
        /// </summary>
        [Test]
        public void SourceLine_OfAFunctionWithoutLines_IsNotThatOfTheFunctionBefore()
        {
            SymbolTableBuilder b = new SymbolTableBuilder();
            b.AddSymbol(Function("main", 0x1000u));
            b.AddSourceLine("main.c", 7, 0x1000u);
            b.AddSymbol(Function("mul16", 0x1100u));
            FrozenSymbolTable t = b.Freeze();

            Assert.That(t.TryGetSourceLocation(0x10FFu, out SourceLocation inMain), Is.True);
            Assert.That(inMain.Line, Is.EqualTo(7));
            Assert.That(t.TryGetSourceLocation(0x1104u, out _), Is.False);
        }

        /// <summary>
        /// The editor's full path finds the file that the compiler wrote down with a shorter path.
        /// </summary>
        /// <param name="asked">
        /// The path the editor sends.
        /// </param>
        /// <param name="expected">
        /// The address found, 0 for none.
        /// </param>
        [TestCase("src/a/main.c", 0x100u)]
        [TestCase("/home/me/prog/src/a/main.c", 0x100u)]
        [TestCase("D:\\prog\\SRC\\B\\Main.c", 0x200u)]
        [TestCase("/home/me/prog/util.c", 0x300u)]
        [TestCase("/home/me/prog/notutil.c", 0u)]
        [TestCase("main.c", 0u)]
        [TestCase("/other/main.c", 0u)]
        public void FindAddress_FindsTheFileByTheEndOfItsPath(string asked, uint expected)
        {
            SymbolTableBuilder b = new SymbolTableBuilder();
            b.AddSourceLine("src/a/main.c", 5, 0x100u);
            b.AddSourceLine("src/b/main.c", 5, 0x200u);
            b.AddSourceLine("./util.c", 5, 0x300u);
            FrozenSymbolTable t = b.Freeze();

            AddressLookupResult r = t.FindAddress(asked, 5);
            Assert.That(r.MatchKind, Is.EqualTo(expected == 0 ? SymbolMatchKind.None : SymbolMatchKind.Exact));
            Assert.That(r.Address, Is.EqualTo(expected));
        }

        private static SymbolEntry Function(string name, uint address)
        {
            return new SymbolEntry(name, address, 0u, SymbolKind.Function, SymbolAttributes.None, SymbolBinding.Global,
                SymbolVisibility.Default, default, null, null, null, 0, 0u);
        }

        [Test]
        public void FindAddress_ExactLine_ReturnsExactMatch()
        {
            FrozenSymbolTable t = BuildSampleTable();
            AddressLookupResult r = t.FindAddress("main.c", 12);
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.Exact));
            Assert.That(r.Address, Is.EqualTo(0x1018u));
            Assert.That(r.ResolvedLine, Is.EqualTo(12));
            Assert.That(r.LineDiff, Is.EqualTo(0));
        }

        [Test]
        public void FindAddress_NearestLine_ReturnsNonZeroDiff()
        {
            FrozenSymbolTable t = BuildSampleTable();
            AddressLookupResult r = t.FindAddress("main.c", 13);
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.Nearest));
            Assert.That(r.Address, Is.EqualTo(0x1024u));
            Assert.That(r.ResolvedLine, Is.EqualTo(15));
            Assert.That(r.LineDiff, Is.EqualTo(2));
        }

        [Test]
        public void FindAddress_UnknownFile_NoMatch()
        {
            FrozenSymbolTable t = BuildSampleTable();
            AddressLookupResult r = t.FindAddress("nope.c", 1);
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.None));
        }

        [Test]
        public void GetSymbolsInScope_InsideMain_ReturnsLocalsAndParams()
        {
            FrozenSymbolTable t = BuildSampleTable();
            IReadOnlyList<SymbolEntry> all = t.GetSymbolsInScope(0x1010u, SymbolScopeFilter.Locals | SymbolScopeFilter.Parameters);
            Assert.That(all, Has.Count.EqualTo(2));
        }

        [Test]
        public void GetSymbolsInScope_FilterToParamsOnly_ReturnsParamOnly()
        {
            FrozenSymbolTable t = BuildSampleTable();
            IReadOnlyList<SymbolEntry> args = t.GetSymbolsInScope(0x1010u, SymbolScopeFilter.Parameters);
            Assert.That(args, Has.Count.EqualTo(1));
            Assert.That(args[0].Name, Is.EqualTo("argc"));
        }

        [Test]
        public void GetSymbolsInScope_OutsideAnyFunction_ReturnsEmpty()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.GetSymbolsInScope(0x5000u, SymbolScopeFilter.All), Is.Empty);
        }

        [Test]
        public void GetExecutableLines_OverFunctionBody_ReturnsAllLines()
        {
            FrozenSymbolTable t = BuildSampleTable();
            IReadOnlyList<SourceLineRef> lines = t.GetExecutableLines("main.c", 10, 15);
            Assert.That(lines, Has.Count.EqualTo(4)); // 10, 11, 12, 15
        }

        [Test]
        public void Empty_AllLookupsAreNoOp()
        {
            FrozenSymbolTable t = FrozenSymbolTable.Empty;
            Assert.That(t.HasSymbols, Is.False);
            Assert.That(t.TryResolveAddress(0x1000u, out _), Is.False);
            Assert.That(t.TryResolveName("main", out _), Is.False);
            Assert.That(t.FindAddress("any.c", 1).MatchKind, Is.EqualTo(SymbolMatchKind.None));
            Assert.That(t.EnumerateSymbols(), Is.Empty);
        }

        [Test]
        public void GetSymbolsAt_GivesEveryNameAtTheAddress_AndNoNeighbours()
        {
            NmSymbolProvider p = NmSymbolReader.LoadFromString(
                "00000ffe T before\n00001000 T _main\n00001000 t init_main.o\n00001000 T alias\n00001002 T after\n", "test");

            IReadOnlyList<SymbolEntry> all = p.GetSymbolsAt(0x1000u);
            Assert.That(all, Has.Count.EqualTo(3));
            for (int i = 0; i < all.Count; i++) Assert.That(all[i].Address, Is.EqualTo(0x1000u));
            Assert.That(p.GetSymbolsAt(0x0FFEu), Has.Count.EqualTo(1));
            Assert.That(p.GetSymbolsAt(0x1002u), Has.Count.EqualTo(1));
            Assert.That(p.GetSymbolsAt(0x1001u), Is.Empty);
            Assert.That(FrozenSymbolTable.Empty.GetSymbolsAt(0u), Is.Empty);
        }

        // ── Hot-path: zero-allocation lookups ────────────────────────────

        [Test]
        public void TryResolveAddressName_ReturnsSpanOverOwnedString()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryResolveAddressName(0x1020u, out System.ReadOnlySpan<char> name, out uint baseAddr), Is.True);
            Assert.That(name.ToString(), Is.EqualTo("main"));
            Assert.That(baseAddr, Is.EqualTo(0x1000u));
        }

        [Test]
        public void TryGetSourceLine_ReturnsSpanOverOwnedString()
        {
            FrozenSymbolTable t = BuildSampleTable();
            Assert.That(t.TryGetSourceLine(0x1018u, out System.ReadOnlySpan<char> path, out int line), Is.True);
            Assert.That(path.ToString(), Is.EqualTo("main.c"));
            Assert.That(line, Is.GreaterThan(0));
        }

        [Test]
        public void TryResolveAddressName_NoMatch_EmptySpan()
        {
            FrozenSymbolTable t = FrozenSymbolTable.Empty;
            Assert.That(t.TryResolveAddressName(0x1000u, out System.ReadOnlySpan<char> name, out uint baseAddr), Is.False);
            Assert.That(name.IsEmpty, Is.True);
            Assert.That(baseAddr, Is.EqualTo(0u));
        }
    }
}
