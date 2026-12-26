//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests
{
    /// <summary>
    /// Struct-shape locks for the Wave D2 types: every constructor wires
    /// fields the way the design specifies, default values match the
    /// design defaults (Global / Default / None / 0), and `default(T)`
    /// equals the canonical "empty" instance.
    /// </summary>
    [TestFixture]
    public class SymbolEntryStructTests
    {
        // ── SymbolEntry ────────────────────────────────────────────────────

        [Test]
        public void SymbolEntry_Ctor_AllFieldsWiredCorrectly()
        {
            SymbolEntry e = new SymbolEntry(
                name: "main",
                address: 0x1000,
                endAddress: 0x1040,
                kind: SymbolKind.Function,
                attributes: SymbolAttributes.Inlined | SymbolAttributes.External,
                binding: SymbolBinding.Weak,
                visibility: SymbolVisibility.Hidden,
                storage: StorageLocation.Absolute(),
                typeString: "int(*)(void)",
                scopeFunctionName: null,
                sourcePath: "main.c",
                line: 42,
                moduleId: 7u);

            Assert.That(e.Name, Is.EqualTo("main"));
            Assert.That(e.Address, Is.EqualTo(0x1000u));
            Assert.That(e.EndAddress, Is.EqualTo(0x1040u));
            Assert.That(e.Kind, Is.EqualTo(SymbolKind.Function));
            Assert.That(e.Attributes, Is.EqualTo(SymbolAttributes.Inlined | SymbolAttributes.External));
            Assert.That(e.Binding, Is.EqualTo(SymbolBinding.Weak));
            Assert.That(e.Visibility, Is.EqualTo(SymbolVisibility.Hidden));
            Assert.That(e.Storage.Kind, Is.EqualTo(StorageLocationKind.Absolute));
            Assert.That(e.TypeString, Is.EqualTo("int(*)(void)"));
            Assert.That(e.SourcePath, Is.EqualTo("main.c"));
            Assert.That(e.Line, Is.EqualTo(42));
            Assert.That(e.ModuleId, Is.EqualTo(7u));
        }

        [Test]
        public void SymbolEntry_Default_HasZeroValues()
        {
            SymbolEntry e = default;
            Assert.That(e.Name, Is.Null);
            Assert.That(e.Address, Is.EqualTo(0u));
            Assert.That(e.Kind, Is.EqualTo(SymbolKind.Unknown));
            Assert.That(e.Attributes, Is.EqualTo(SymbolAttributes.None));
            Assert.That(e.Binding, Is.EqualTo(SymbolBinding.Global), "Global is the design default for non-ELF readers");
            Assert.That(e.Visibility, Is.EqualTo(SymbolVisibility.Default));
            Assert.That(e.Line, Is.EqualTo(0));
        }

        // ── SymbolAttributes composition ──────────────────────────────────

        [Test]
        public void SymbolAttributes_FlagsCompose_AllBitsIndependent()
        {
            SymbolAttributes a = SymbolAttributes.Inlined
                               | SymbolAttributes.Indirect
                               | SymbolAttributes.ThreadLocal
                               | SymbolAttributes.Common
                               | SymbolAttributes.Artificial
                               | SymbolAttributes.Undefined
                               | SymbolAttributes.Absolute
                               | SymbolAttributes.External;
            Assert.That((a & SymbolAttributes.Inlined),     Is.EqualTo(SymbolAttributes.Inlined));
            Assert.That((a & SymbolAttributes.Indirect),    Is.EqualTo(SymbolAttributes.Indirect));
            Assert.That((a & SymbolAttributes.ThreadLocal), Is.EqualTo(SymbolAttributes.ThreadLocal));
            Assert.That((a & SymbolAttributes.Common),      Is.EqualTo(SymbolAttributes.Common));
            Assert.That((a & SymbolAttributes.Artificial),  Is.EqualTo(SymbolAttributes.Artificial));
            Assert.That((a & SymbolAttributes.Undefined),   Is.EqualTo(SymbolAttributes.Undefined));
            Assert.That((a & SymbolAttributes.Absolute),    Is.EqualTo(SymbolAttributes.Absolute));
            Assert.That((a & SymbolAttributes.External),    Is.EqualTo(SymbolAttributes.External));
        }

        [Test]
        public void SymbolAttributes_None_IsZero()
        {
            Assert.That((uint)SymbolAttributes.None, Is.EqualTo(0u));
        }

        // ── StorageLocation factory helpers ───────────────────────────────

        [Test]
        public void StorageLocation_None_IsDefault()
        {
            StorageLocation s = StorageLocation.None;
            Assert.That(s.Kind, Is.EqualTo(StorageLocationKind.None));
            Assert.That(s.Offset, Is.EqualTo(0));
            Assert.That(s.StorageRegister, Is.Null);
        }

        [Test]
        public void StorageLocation_BRegister_SetsKindAndOffset()
        {
            StorageLocation s = StorageLocation.BRegister(-2);
            Assert.That(s.Kind, Is.EqualTo(StorageLocationKind.BRegisterOffset));
            Assert.That(s.Offset, Is.EqualTo(-2));
            Assert.That(s.StorageRegister, Is.Null);
        }

        [Test]
        public void StorageLocation_InRegister_SetsRegisterName()
        {
            StorageLocation s = StorageLocation.InRegister("R3");
            Assert.That(s.Kind, Is.EqualTo(StorageLocationKind.Register));
            Assert.That(s.Offset, Is.EqualTo(0));
            Assert.That(s.StorageRegister, Is.EqualTo("R3"));
        }

        // ── AddressLookupResult ───────────────────────────────────────────

        [Test]
        public void AddressLookupResult_NoMatch_IsDefault()
        {
            AddressLookupResult r = AddressLookupResult.NoMatch;
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.None));
            Assert.That(r.Address, Is.EqualTo(0u));
            Assert.That(r.ResolvedLine, Is.EqualTo(0));
            Assert.That(r.LineDiff, Is.EqualTo(0));
        }

        [Test]
        public void AddressLookupResult_NearestMatch_CarriesResolvedLineAndDiff()
        {
            AddressLookupResult r = new AddressLookupResult(SymbolMatchKind.Nearest, 0x2000u, 45, 3);
            Assert.That(r.MatchKind, Is.EqualTo(SymbolMatchKind.Nearest));
            Assert.That(r.Address, Is.EqualTo(0x2000u));
            Assert.That(r.ResolvedLine, Is.EqualTo(45));
            Assert.That(r.LineDiff, Is.EqualTo(3));
        }

        // ── SourceFileEntry, SourceLineRef, InlineFrame, SymbolModule ─────

        [Test]
        public void SourceFileEntry_Ctor_WiresAllFields()
        {
            SourceFileEntry e = new SourceFileEntry("main.c", "/src/main.c", 0, "stabs");
            Assert.That(e.Name, Is.EqualTo("main.c"));
            Assert.That(e.Path, Is.EqualTo("/src/main.c"));
            Assert.That(e.SourceReference, Is.EqualTo(0));
            Assert.That(e.Origin, Is.EqualTo("stabs"));
        }

        [Test]
        public void SourceLineRef_Ctor_WiresAllFields()
        {
            SourceLineRef r = new SourceLineRef(42, 5, 0, 0);
            Assert.That(r.Line, Is.EqualTo(42));
            Assert.That(r.Column, Is.EqualTo(5));
            Assert.That(r.EndLine, Is.EqualTo(0));
            Assert.That(r.EndColumn, Is.EqualTo(0));
        }

        [Test]
        public void InlineFrame_Ctor_WiresAllFields()
        {
            InlineFrame f = new InlineFrame("memcpy", "string.h", 12, 3);
            Assert.That(f.FunctionName, Is.EqualTo("memcpy"));
            Assert.That(f.SourcePath, Is.EqualTo("string.h"));
            Assert.That(f.Line, Is.EqualTo(12));
            Assert.That(f.Column, Is.EqualTo(3));
        }

        [Test]
        public void SymbolModule_Ctor_WiresAllFields()
        {
            SymbolModule m = new SymbolModule(1u, "main.a.out", "/bin/main", "/bin/main.map", "loaded");
            Assert.That(m.Id, Is.EqualTo(1u));
            Assert.That(m.Name, Is.EqualTo("main.a.out"));
            Assert.That(m.Path, Is.EqualTo("/bin/main"));
            Assert.That(m.SymbolFilePath, Is.EqualTo("/bin/main.map"));
            Assert.That(m.SymbolStatus, Is.EqualTo("loaded"));
        }

        // ── SymbolScopeFilter composition ─────────────────────────────────

        [Test]
        public void SymbolScopeFilter_All_HasEveryBit()
        {
            SymbolScopeFilter f = SymbolScopeFilter.All;
            Assert.That(f & SymbolScopeFilter.Locals,     Is.EqualTo(SymbolScopeFilter.Locals));
            Assert.That(f & SymbolScopeFilter.Parameters, Is.EqualTo(SymbolScopeFilter.Parameters));
            Assert.That(f & SymbolScopeFilter.Globals,    Is.EqualTo(SymbolScopeFilter.Globals));
            Assert.That(f & SymbolScopeFilter.Registers,  Is.EqualTo(SymbolScopeFilter.Registers));
        }
    }
}
