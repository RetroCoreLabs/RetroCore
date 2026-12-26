//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions.Symbols;
using RetroCore.Debugger.Symbols.Readers.Vice;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests.Readers.Vice
{
    /// <summary>
    /// <see cref="ViceLabelProvider"/> wraps a <see cref="FrozenSymbolTable"/>
    /// and adds the <see cref="ISymbolProvider"/> identity + module list.
    /// Verifies the wrapper delegates correctly and the module/source
    /// enumeration is sane.
    /// </summary>
    [TestFixture]
    public class ViceLabelProviderTests
    {
        private const string Sample = @"
add_label C:$1000 .main
add_label C:$1020 .loop
chrout = $ffd2
zeropage = 0
";

        [Test]
        public void LoadFromString_LabelsResolveByNameAndAddress()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            Assert.That(p.HasSymbols, Is.True);
            Assert.That(p.Name, Is.EqualTo("VICE labels"));

            Assert.That(p.TryResolveName("main", out SymbolEntry main), Is.True);
            Assert.That(main.Address, Is.EqualTo(0x1000u));

            // Nearest-preceding: addr 0x1010 is inside main's range until 0x1020.
            Assert.That(p.TryResolveAddress(0x1010u, out SymbolEntry near), Is.True);
            Assert.That(near.Name, Is.EqualTo("main"));

            // Exact: 0x1020 must match loop, not main.
            Assert.That(p.TryResolveExactAddress(0x1020u, out SymbolEntry exact), Is.True);
            Assert.That(exact.Name, Is.EqualTo("loop"));
        }

        [Test]
        public void HotPath_TryResolveAddressName_ReturnsSpan()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            Assert.That(p.TryResolveAddressName(0x1010u, out System.ReadOnlySpan<char> name, out uint baseAddr), Is.True);
            Assert.That(name.ToString(), Is.EqualTo("main"));
            Assert.That(baseAddr, Is.EqualTo(0x1000u));
        }

        [Test]
        public void EnumerateModules_ReturnsSingleEntryWhenLabelsLoaded()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            IReadOnlyList<SymbolModule> modules = p.EnumerateModules();
            Assert.That(modules, Has.Count.EqualTo(1));
            Assert.That(modules[0].Name, Is.EqualTo("test.lbl"));
            Assert.That(modules[0].SymbolStatus, Is.EqualTo("loaded"));
        }

        [Test]
        public void EnumerateSourceFiles_ViceHasNoSources_ReturnsEmpty()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            Assert.That(p.EnumerateSourceFiles(), Is.Empty, "VICE labels carry no source info");
        }

        [Test]
        public void GetInlineFrames_AlwaysEmpty()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            Assert.That(p.GetInlineFrames(0x1010u), Is.Empty);
        }

        [Test]
        public void FindAddress_NoSourceInfo_NoMatch()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString(Sample, "test.lbl");
            AddressLookupResult r = p.FindAddress("anything.asm", 1);
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.None), "VICE has no source-line info");
        }

        [Test]
        public void Empty_NoSymbols_NoOpProvider()
        {
            Assert.That(ViceLabelProvider.Empty.HasSymbols, Is.False);
            Assert.That(ViceLabelProvider.Empty.TryResolveName("anything", out _), Is.False);
            Assert.That(ViceLabelProvider.Empty.EnumerateSymbols(), Is.Empty);
            Assert.That(ViceLabelProvider.Empty.EnumerateModules(), Is.Empty);
        }

        [Test]
        public void EmptyContent_ProvidesNoModules()
        {
            ViceLabelProvider p = ViceLabelProvider.LoadFromString("; just a comment\n", "empty.lbl");
            Assert.That(p.HasSymbols, Is.False);
            Assert.That(p.EnumerateModules(), Is.Empty);
        }
    }
}
