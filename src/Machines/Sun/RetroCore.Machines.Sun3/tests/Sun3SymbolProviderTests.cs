//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Validates that <see cref="Sun3Machine"/> wires the embedded
    /// SunOS 4.1.1 vmunix symbol table as the CPU's
    /// <see cref="ISymbolProvider"/>. With this in place, DAP stack
    /// frames, symbolList responses, and boot exploration trace lines
    /// resolve real SunOS kernel function names instead of raw hex PCs.
    /// </summary>
    [TestFixture]
    public class Sun3SymbolProviderTests
    {
        [Test]
        public void SymbolProvider_IsAttached_ToCpu_AfterConstruction()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            ISymbolProvider? sp = machine.M68K.SymbolProvider;
            Assert.That(sp, Is.Not.Null, "Sun3 ctor must wire a symbol provider into _cpu.SymbolProvider.");
            Assert.That(sp!.HasSymbols, Is.True, "Embedded sun3-sunos4.1.1.nm should load 5000+ symbols.");
            Assert.That(sp.EnumerateSymbols().Count, Is.GreaterThan(5000), "SunOS 4.1.1 kernel has 5981 symbols.");
        }

        [Test]
        public void SymbolProvider_ResolvesKnownKernelSymbols_AtAbsoluteAddresses()
        {
            // The .nm file holds absolute kernel addresses — text section
            // starts at 0x0E004000 (PROM-mapped virtual). No baseAddress
            // offset is applied at load time.
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            ISymbolProvider sp = machine.M68K.SymbolProvider!;

            Assert.That(sp.TryResolveName("_start", out SymbolEntry e1), Is.True);
            Assert.That(e1.Address, Is.EqualTo(0x0e004000u));
            Assert.That(e1.Kind, Is.EqualTo(SymbolKind.Function));

            Assert.That(sp.TryResolveName("_main", out SymbolEntry e2), Is.True);
            Assert.That(e2.Address, Is.EqualTo(0x0e0276d8u));

            Assert.That(sp.TryResolveName("_trap", out SymbolEntry e3), Is.True);
            Assert.That(e3.Address, Is.EqualTo(0x0e09fd00u));
        }

        [Test]
        public void SymbolProvider_ResolvesArbitraryKernelPc_ToNearestPrecedingSymbol()
        {
            // This is the path DAP HandleStackTrace takes — pick an
            // address inside a function that isn't at a compilation-unit
            // boundary (where BSD nm emits both the function and a .o
            // file marker at the same address — alphabetical tiebreak
            // makes the .o marker win the nearest-preceding lookup).
            //
            // _kmem_avail @ 0x0e0276a2 is mid-file (no .o marker collides).
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            ISymbolProvider sp = machine.M68K.SymbolProvider!;

            uint pc = 0x0e0276a6u; // _kmem_avail (0x0e0276a2) + 4
            Assert.That(sp.TryResolveAddress(pc, out SymbolEntry entry), Is.True);
            Assert.That(entry.Name, Is.EqualTo("_kmem_avail"));
            Assert.That(entry.Address, Is.EqualTo(0x0e0276a2u));
        }

        [Test]
        public void SymbolProvider_EnumeratesOneModule_WithLoadedStatus()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            ISymbolProvider sp = machine.M68K.SymbolProvider!;

            var modules = sp.EnumerateModules();
            Assert.That(modules, Has.Count.EqualTo(1));
            Assert.That(modules[0].Name, Is.EqualTo("SunOS 4.1.1 vmunix (Sun-3)"));
            Assert.That(modules[0].SymbolStatus, Is.EqualTo("loaded"));
        }
    }
}
