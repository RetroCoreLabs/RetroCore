//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Validates that <see cref="MacIIciMachine"/> wires the installed
    /// MacintoshIIci.symmap as the CPU's <see cref="ISymbolProvider"/>,
    /// applies the 0x40000000 ROM base offset, and exposes the
    /// well-known Apple ROM symbol names to DAP consumers.
    /// </summary>
    /// <remarks>
    /// The symbol list is Apple's and is not kept in the source code. The machine reads it from
    /// its data folder (<see cref="MacIIciMachine.RomSymbolFilePath"/>), and these tests need the
    /// real file there: when it is not installed every test here FAILS, naming the folder and the
    /// file. What the machine does without the file is tested in
    /// <see cref="MacIIciSymbolFileTests"/>, in a temporary data folder.
    /// </remarks>
    [TestFixture]
    public class MacIIciSymbolProviderTests
    {
        /// <summary>
        /// Fails the test, with the folder and the file name, when the Mac IIci ROM symbol list
        /// is not installed where the machine reads it.
        /// </summary>
        [SetUp]
        public void RequireTheInstalledSymbolList()
        {
            string path = MacIIciMachine.RomSymbolFilePath;
            if (!System.IO.File.Exists(path))
            {
                Assert.Fail("Symbol list not installed. Wanted: " + MacIIciMachine.RomSymbolFileName
                    + " in: " + System.IO.Path.GetDirectoryName(path)
                    + ". Put the file there to run this test.");
            }
        }

        [Test]
        public void SymbolProvider_IsAttached_ToCpu_AfterConstruction()
        {
            MacIIciMachine machine = new MacIIciMachine();
            ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;
            Assert.That(sp, Is.Not.Null, "MacIIci ctor must wire a symbol provider into _cpu.SymbolProvider.");
            Assert.That(sp!.HasSymbols, Is.True, "The installed MacintoshIIci.symmap should load 2000+ symbols.");
            Assert.That(sp.EnumerateSymbols().Count, Is.GreaterThan(1000), "Mac IIci ROM has well over 1000 symbols.");
        }

        [Test]
        public void SymbolProvider_ResolvesKnownTestManagerHandlers_AtRomAbsoluteAddresses()
        {
            // The MacRom reader's baseAddress=0x40000000 promotes ROM-relative
            // offsets (e.g. 0x1240 for GOOFYDOEJECT) to the CPU-visible
            // absolute address (0x40001240). This is how the DAP layer sees
            // the PC and what the host's IDE displays.
            MacIIciMachine machine = new MacIIciMachine();
            ISymbolProvider sp = machine.Cpu68030.SymbolProvider!;

            Assert.That(sp.TryResolveName("GOOFYDOEJECT", out SymbolEntry e1), Is.True);
            Assert.That(e1.Address, Is.EqualTo(0x40001240u), "GOOFYDOEJECT @ 0x1240 ROM-rel → 0x40001240 absolute.");

            Assert.That(sp.TryResolveName("GOTM", out SymbolEntry e2), Is.True);
            Assert.That(e2.Address, Is.EqualTo(0x40043910u));

            Assert.That(sp.TryResolveName("STARTTESTFLAGS", out SymbolEntry e3), Is.True);
            Assert.That(e3.Address, Is.EqualTo(0x40000908u));
        }

        [Test]
        public void SymbolProvider_ResolvesArbitraryRomPc_ToNearestPrecedingSymbol()
        {
            // Sanity: the DAP "render frame name" path calls TryResolveAddress
            // on whatever PC the CPU is at. Pick a known TM handler and
            // offset by a few bytes — should resolve to the same symbol +
            // an offset (the DAP frame name renderer adds "+0xNN").
            MacIIciMachine machine = new MacIIciMachine();
            ISymbolProvider sp = machine.Cpu68030.SymbolProvider!;

            uint pc = 0x40001244u; // GOOFYDOEJECT (0x40001240) + 4
            Assert.That(sp.TryResolveAddress(pc, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("GOOFYDOEJECT"));
            Assert.That(entry.Address, Is.EqualTo(0x40001240u));
        }

        [Test]
        public void SymbolProvider_EnumeratesOneModule_WithLoadedStatus()
        {
            MacIIciMachine machine = new MacIIciMachine();
            ISymbolProvider sp = machine.Cpu68030.SymbolProvider!;

            var modules = sp.EnumerateModules();
            Assert.That(modules, Has.Count.EqualTo(1));
            Assert.That(modules[0].Name, Is.EqualTo("MacintoshIIci ROM"));
            Assert.That(modules[0].SymbolStatus, Is.EqualTo("loaded"));
        }
    }
}
