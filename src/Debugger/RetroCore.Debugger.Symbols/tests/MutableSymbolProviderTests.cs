//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests
{
    /// <summary>
    /// Tests the <see cref="MutableSymbolProvider"/> — the legacy-style
    /// <c>cpu.AddSymbol</c> ergonomics layer behind the modern
    /// <see cref="ISymbolProvider"/> interface.
    /// </summary>
    [TestFixture]
    public class MutableSymbolProviderTests
    {
        [Test]
        public void Empty_Provider_ReportsNoSymbols()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            Assert.That(p.HasSymbols, Is.False);
            Assert.That(p.Count, Is.EqualTo(0));
            Assert.That(p.EnumerateSymbols(), Is.Empty);
        }

        [Test]
        public void Add_ThenResolveExact_ReturnsTheEntry()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.HasSymbols, Is.True);
            Assert.That(p.Count, Is.EqualTo(1));

            Assert.That(p.TryResolveExactAddress(0xF800, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("SYSMAIN"));
            Assert.That(entry.Address, Is.EqualTo(0xF800u));
            Assert.That(entry.Kind, Is.EqualTo(SymbolKind.Label));
        }

        [Test]
        public void TryResolveExactAddress_MissingAddress_ReturnsFalse()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.TryResolveExactAddress(0xF801, out _), Is.False);
        }

        [Test]
        public void TryResolveAddress_NearestPreceding_FindsLowestMatch()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0x0100, "INIT");
            p.Add(0xF800, "SYSMAIN");
            p.Add(0xFA00, "RESET");

            // Inside the function body of SYSMAIN.
            Assert.That(p.TryResolveAddress(0xF812, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("SYSMAIN"));
            Assert.That(e.Address, Is.EqualTo(0xF800u));

            // Before the lowest symbol — no match.
            Assert.That(p.TryResolveAddress(0x0050, out _), Is.False);

            // Exactly on a symbol — exact match wins.
            Assert.That(p.TryResolveAddress(0xFA00, out e), Is.True);
            Assert.That(e.Name, Is.EqualTo("RESET"));
        }

        [Test]
        public void TryResolveName_Roundtrips()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.TryResolveName("SYSMAIN", out SymbolEntry e), Is.True);
            Assert.That(e.Address, Is.EqualTo(0xF800u));
        }

        [Test]
        public void TryResolveName_IsCaseSensitive_OrdinalCompare()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.TryResolveName("sysmain", out _), Is.False);
            Assert.That(p.TryResolveName("SYSMAIN", out _), Is.True);
        }

        [Test]
        public void Add_SameAddressTwice_KeepsBothNames_AndTheLastIsTheOneShown()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "OldName");
            p.Add(0xF800, "NewName");

            Assert.That(p.Count, Is.EqualTo(2));
            Assert.That(p.TryResolveExactAddress(0xF800, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("NewName"));

            // Both names lead to the address.
            Assert.That(p.TryResolveName("OldName", out SymbolEntry old), Is.True);
            Assert.That(old.Address, Is.EqualTo(0xF800u));
            Assert.That(p.TryResolveName("NewName", out _), Is.True);

            System.Collections.Generic.IReadOnlyList<SymbolEntry> all = p.GetSymbolsAt(0xF800);
            Assert.That(all.Count, Is.EqualTo(2));
            Assert.That(all[0].Name, Is.EqualTo("OldName"));
            Assert.That(all[1].Name, Is.EqualTo("NewName"));
            Assert.That(p.EnumerateSymbols().Count, Is.EqualTo(2));
            Assert.That(p.GetSymbolsAt(0xF801), Is.Empty);
        }

        [Test]
        public void Add_WithAKind_KeepsTheKind_AndAFunctionIsShownBeforeALaterVariable()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0x1000, "_main", SymbolKind.Function);
            p.Add(0x1000, "table", SymbolKind.GlobalVariable);

            Assert.That(p.TryResolveExactAddress(0x1000, out SymbolEntry exact), Is.True);
            Assert.That(exact.Name, Is.EqualTo("_main"));
            Assert.That(exact.Kind, Is.EqualTo(SymbolKind.Function));
            Assert.That(p.TryResolveAddress(0x1004, out SymbolEntry near), Is.True);
            Assert.That(near.Name, Is.EqualTo("_main"));
            Assert.That(p.TryResolveAddressName(0x1004, out ReadOnlySpan<char> name, out _), Is.True);
            Assert.That(name.ToString(), Is.EqualTo("_main"));
            Assert.That(p.TryResolveName("table", out SymbolEntry table), Is.True);
            Assert.That(table.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
        }

        [Test]
        public void Add_TheSameNameAgainAtTheSameAddress_IsOneSymbolWithTheNewKind()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0x1000, "START");
            p.Add(0x1000, "START", SymbolKind.Function);

            Assert.That(p.Count, Is.EqualTo(1));
            Assert.That(p.GetSymbolsAt(0x1000).Count, Is.EqualTo(1));
            Assert.That(p.GetSymbolsAt(0x1000)[0].Kind, Is.EqualTo(SymbolKind.Function));
        }

        [Test]
        public void Remove_TakesEveryNameAtTheAddress_AndLeavesTheOthers()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0x1000, "START");
            p.Add(0x1000, "BEGIN");
            p.Add(0x2000, "LOOP");

            Assert.That(p.Remove(0x1000), Is.True);

            Assert.That(p.Count, Is.EqualTo(1));
            Assert.That(p.TryResolveName("START", out _), Is.False);
            Assert.That(p.TryResolveName("BEGIN", out _), Is.False);
            Assert.That(p.TryResolveName("LOOP", out _), Is.True);
        }

        [Test]
        public void Remove_DropsBothIndices()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.Remove(0xF800), Is.True);
            Assert.That(p.Remove(0xF800), Is.False, "Second remove is a no-op.");

            Assert.That(p.TryResolveExactAddress(0xF800, out _), Is.False);
            Assert.That(p.TryResolveName("SYSMAIN", out _), Is.False);
            Assert.That(p.HasSymbols, Is.False);
        }

        [Test]
        public void Clear_EmptiesEverything()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0x0100, "INIT");
            p.Add(0xF800, "SYSMAIN");
            p.Clear();

            Assert.That(p.HasSymbols, Is.False);
            Assert.That(p.Count, Is.EqualTo(0));
            Assert.That(p.TryResolveExactAddress(0xF800, out _), Is.False);
            Assert.That(p.TryResolveName("INIT", out _), Is.False);
            Assert.That(p.EnumerateSymbols(), Is.Empty);
        }

        [Test]
        public void EnumerateSymbols_ReturnsEveryAdded()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            p.Add(0x0100, "INIT");
            p.Add(0xFA00, "RESET");

            System.Collections.Generic.IReadOnlyList<SymbolEntry> all = p.EnumerateSymbols();
            Assert.That(all.Count, Is.EqualTo(3));
            // The provider does not promise an order.
            bool sawSysMain = false, sawInit = false, sawReset = false;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Name == "SYSMAIN") sawSysMain = true;
                else if (all[i].Name == "INIT") sawInit = true;
                else if (all[i].Name == "RESET") sawReset = true;
            }
            Assert.That(sawSysMain && sawInit && sawReset, Is.True);
        }

        [Test]
        public void TryResolveAddressName_ReturnsSpanIntoOwnedString()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");

            bool ok = p.TryResolveAddressName(0xF812, out ReadOnlySpan<char> name, out uint baseAddr);
            Assert.That(ok, Is.True);
            Assert.That(name.ToString(), Is.EqualTo("SYSMAIN"));
            Assert.That(baseAddr, Is.EqualTo(0xF800u));
        }

        [Test]
        public void TryResolveAddressName_ExactMatch_OffsetIsZero()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.TryResolveAddressName(0xF800, out _, out uint baseAddr), Is.True);
            Assert.That(baseAddr, Is.EqualTo(0xF800u));
        }

        [Test]
        public void TryGetSourceLocation_AlwaysFalseForMutableProvider()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.TryGetSourceLocation(0xF800, out _), Is.False);
        }

        [Test]
        public void Methods_WithNullArguments_AreRejected()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            Assert.That(() => p.Add(0xF800, null!), Throws.ArgumentNullException);
            Assert.That(p.TryResolveName(null!, out _), Is.False);
        }

        [Test]
        public void EnumerateSourceFilesAndModules_AreEmptyForMutableProvider()
        {
            MutableSymbolProvider p = new MutableSymbolProvider();
            p.Add(0xF800, "SYSMAIN");
            Assert.That(p.EnumerateSourceFiles(), Is.Empty);
            Assert.That(p.EnumerateModules(), Is.Empty);
            Assert.That(p.TryGetSourceContent("anything"), Is.Null);
        }

        [Test]
        public void NearestPreceding_ScalesToLotsOfEntries()
        {
            // A modest-sized table — ensures the binary search code path
            // works, not just the n=3 case from earlier.
            MutableSymbolProvider p = new MutableSymbolProvider();
            for (uint a = 0x1000; a < 0x2000; a += 0x40)
            {
                p.Add(a, "L" + a.ToString("X4"));
            }
            Assert.That(p.Count, Is.EqualTo((0x2000 - 0x1000) / 0x40));

            // Pick a query address that lands between two entries.
            Assert.That(p.TryResolveAddress(0x1234, out SymbolEntry e), Is.True);
            Assert.That(e.Address, Is.EqualTo(0x1200u));
            Assert.That(e.Name, Is.EqualTo("L1200"));
        }
    }
}
