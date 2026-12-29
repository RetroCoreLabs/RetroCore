//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The symbol words of the old ND-100 debugger: <c>ADDSYM</c>, <c>CLEARSYM</c> and
    /// <c>LISTSYM</c>. The ND-100 reads and shows numbers in octal: 1000 is 512.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100SymbolCommandTests
    {
        private const string Header = "Idx  Name                 Type         Value      Desc";
        private const string Rule = "---  ----                 ----         -----      ----";

        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
        }

        private void AddThree()
        {
            _run.RunText("symbol.add 1000 START");
            _run.RunText("symbol.add 2000 LOOP");
            _run.RunText("symbol.add 3000 AVERYLONGSYMBOLNAMEOVERTWENTY");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();
        }

        // ── ADDSYM ───────────────────────────────────────────────

        [Test]
        public void AddSym_GivesTheAddressTheName()
        {
            _run.RunText("symbol.add 1000 START");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Symbols at 00000001000 : START" }));
            ISymbolProvider symbols = _machine.cpu.SymbolProvider!;
            Assert.That(symbols.TryResolveExactAddress(512, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("START"));
            Assert.That(symbols.EnumerateSymbols().Count, Is.EqualTo(1));
        }

        [Test]
        public void AddSym_WithoutAName_OrWithAnAddressThatIsNoNumber_IsAnError_AndAddsNothing()
        {
            _run.RunText("symbol.add 100");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Usage: symbol.add <address> <symbol>" }));

            _run.Clear();
            _run.RunText("symbol.add");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "Usage: symbol.add <address> <symbol>" }));

            _run.Clear();
            _run.RunText("symbol.add FOO BAR");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "'FOO' is not a valid value for <address>" }));
            Assert.That(_run.Lines, Is.Empty);

            ISymbolProvider? symbols = _machine.cpu.SymbolProvider;
            Assert.That(symbols == null || symbols.EnumerateSymbols().Count == 0, Is.True);
        }

        [Test]
        public void AddSym_ASecondNameAtTheAddress_IsAddedToTheFirst()
        {
            _run.RunText("symbol.add 1000 START");
            _run.Clear();

            _run.RunText("symbol.add 1000 BEGIN");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Symbols at 00000001000 : START, BEGIN" }));

            _run.Clear();
            _run.RunText("symbol.list 1007");
            Assert.That(_run.Lines[2], Is.EqualTo("Total symbols: 2"), "both names of the nearest address");
            Assert.That(_run.Lines[6], Is.EqualTo("0    START                LABEL        00000001000 0"));
            Assert.That(_run.Lines[7], Is.EqualTo("1    BEGIN                LABEL        00000001000 0"));
        }

        [Test]
        public void AddSym_WithAKind_IsShownInTheList_AndAnUnknownKindIsAnError()
        {
            _run.RunText("symbol.add 1000 START --kind function");
            _run.RunText("symbol.add 2000 TABLE --kind variable");
            Assert.That(_run.Errors, Is.Empty);
            _run.Clear();

            _run.RunText("symbol.list");
            Assert.That(_run.Lines[5], Is.EqualTo("0    START                FUNCTION     00000001000 0"));
            Assert.That(_run.Lines[6], Is.EqualTo("1    TABLE                VARIABLE     00000002000 0"));

            _run.Clear();
            _run.RunText("symbol.add 3000 OTHER --kind thing");
            Assert.That(_run.Errors, Is.EqualTo(new[] { "symbol.add: 'thing' is not a kind of symbol; use function, variable or label" }));
            Assert.That(_machine.cpu.SymbolProvider!.EnumerateSymbols().Count, Is.EqualTo(2));
        }

        // ── LOADKSYM ─────────────────────────────────────────────

        [Test]
        public void LoadKernelSym_ReadsHexAddresses_KeepsTheKind_AndTellsWhatIsLeftOut()
        {
            string file = Path.Combine(TestContext.CurrentContext.WorkDirectory, "nd100-kernel-" + Guid.NewGuid().ToString("N") + ".txt");
            // Code, data, uninitialised data, a second name at the first address, one name local
            // to its file, and two lines that are no symbol with an address.
            File.WriteAllLines(file, new[]
            {
                "00001000 T _start",
                "00002000 D table",
                "00002400 B buffer",
                "00001000 T _stext",
                "00001200 t helper",
                "         U printk",
                "not a symbol line",
            });
            try
            {
                _run.RunText("symbol.load --kernel " + file);
            }
            finally
            {
                File.Delete(file);
            }

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "Loading kernel symbols from file: '" + file + "'",
                "Added 4 symbols",
                "1 names local to one file left out",
            }));
            Assert.That(_run.Errors, Is.EqualTo(new[]
            {
                "symbol.load: 2 lines not added: not 'address letter name' with an address of eight hex digits, or a name with no address",
            }));
            ISymbolProvider symbols = _machine.cpu.SymbolProvider!;
            Assert.That(symbols.GetSymbolsAt(0x1000).Count, Is.EqualTo(2));
            Assert.That(symbols.TryResolveName("_start", out SymbolEntry start), Is.True);
            Assert.That(start.Address, Is.EqualTo(0x1000u));
            Assert.That(start.Kind, Is.EqualTo(SymbolKind.Function));
            Assert.That(symbols.TryResolveName("table", out SymbolEntry table), Is.True);
            Assert.That(table.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
            Assert.That(symbols.TryResolveName("buffer", out SymbolEntry buffer), Is.True);
            Assert.That(buffer.Kind, Is.EqualTo(SymbolKind.GlobalVariable));
            Assert.That(symbols.TryResolveName("helper", out _), Is.False);
        }

        // ── CLEARSYM ─────────────────────────────────────────────

        [Test]
        public void ClearSym_ForgetsAllSymbols_AndSaysNothing()
        {
            AddThree();

            _run.RunText("symbol.clear");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.Empty);
            Assert.That(_machine.cpu.SymbolProvider!.EnumerateSymbols().Count, Is.EqualTo(0));
        }

        [Test]
        public void ClearSym_OnAMachineWithNoSymbols_IsNoError()
        {
            _run.RunText("symbol.clear");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.Empty);
        }

        // ── LISTSYM ──────────────────────────────────────────────

        [Test]
        public void ListSym_WithNoSymbols_SaysSo()
        {
            _run.RunText("symbol.list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "=== SYMBOL TABLE ===", "(no symbols)", string.Empty }));
        }

        [Test]
        public void ListSym_ListsAllSymbols_AndCutsALongNameAtTwentyLetters()
        {
            AddThree();

            _run.RunText("symbol.list");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "=== SYMBOL TABLE ===",
                "Total symbols: 3",
                string.Empty,
                Header,
                Rule,
                "0    START                LABEL        00000001000 0",
                "1    LOOP                 LABEL        00000002000 0",
                "2    AVERYLONGSYMBOLNAMEO LABEL        00000003000 0",
                string.Empty,
            }));
        }

        [Test]
        public void ListSym_WithAnAddress_ShowsTheSymbolThere()
        {
            AddThree();

            _run.RunText("symbol.list 2000");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "=== SYMBOL TABLE ===",
                "Total symbols: 1",
                string.Empty,
                Header,
                Rule,
                "0    LOOP                 LABEL        00000002000 0",
                string.Empty,
            }));
        }

        [Test]
        public void ListSym_WithAnAddressBetweenSymbols_ShowsTheNearestBelowAndAbove()
        {
            AddThree();
            _run.RunText("symbol.add 2700 NEARER");
            _run.RunText("symbol.add 2100 CLOSER");
            _run.Clear();

            _run.RunText("symbol.list 2500");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "No symbol exactly at 00000002500; nearest:",
                "=== SYMBOL TABLE ===",
                "Total symbols: 2",
                string.Empty,
                Header,
                Rule,
                "0    CLOSER               LABEL        00000002100 0",
                "1    NEARER               LABEL        00000002700 0",
                string.Empty,
            }));
        }

        [Test]
        public void ListSym_WithAnAddressBelowAllSymbols_ShowsOnlyTheOneAbove()
        {
            AddThree();

            _run.RunText("symbol.list 7");

            Assert.That(_run.Lines[0], Is.EqualTo("No symbol exactly at 00000000007; nearest:"));
            Assert.That(_run.Lines[2], Is.EqualTo("Total symbols: 1"));
            Assert.That(_run.Lines[6], Is.EqualTo("0    START                LABEL        00000001000 0"));
            Assert.That(_run.Lines.Count, Is.EqualTo(8));
        }

        [Test]
        public void ListSym_WithAPartOfAName_ShowsTheNamesThatHoldIt_BigOrSmallLetters()
        {
            AddThree();

            _run.RunText("symbol.list oo");

            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "=== SYMBOL TABLE ===",
                "Total symbols: 1",
                string.Empty,
                Header,
                Rule,
                "0    LOOP                 LABEL        00000002000 0",
                string.Empty,
            }));
        }

        [Test]
        public void ListSym_ANameThatStartsWithADigit_IsANameNotAnAddress()
        {
            // With numbers shown in hex, "5B" alone can be read as a number, so only the rule
            // "an address is all digits, or starts with $ or 0x" keeps it a part of a name.
            Numeric.NumericPresentation saved = Numeric.currentNumericPresentation;
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Hex;
            try
            {
                _run.RunText("symbol.add 0x200 5BIT");
                Assert.That(_run.Errors, Is.Empty);
                _run.Clear();

                _run.RunText("symbol.list 5B");

                Assert.That(_run.Lines[1], Is.EqualTo("Total symbols: 1"));
                Assert.That(_run.Lines[5], Does.StartWith("0    5BIT                 LABEL        "));
            }
            finally
            {
                Numeric.currentNumericPresentation = saved;
            }
        }

        [Test]
        public void ListSym_WithATextNoNameHolds_SaysHowManyAreLoaded()
        {
            AddThree();

            _run.RunText("symbol.list zz");

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[] { "No symbols matching 'zz' (of 3 loaded)", string.Empty }));
        }
    }
}
