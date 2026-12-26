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
    /// Locks in the SymbolKind → DAP-wire-string mapping table from §5.2.5
    /// of the design doc. Every kind has a documented wire behaviour;
    /// regressions here would break libdap-compatible clients.
    /// </summary>
    [TestFixture]
    public class SymbolKindWireFormatterTests
    {
        // ── Kinds with their own wire string ──────────────────────────────
        [TestCase(SymbolKind.Function,       "function")]
        [TestCase(SymbolKind.GlobalVariable, "variable")]
        [TestCase(SymbolKind.StaticVariable, "variable")]
        [TestCase(SymbolKind.LocalVariable,  "local")]
        [TestCase(SymbolKind.Parameter,      "parameter")]
        [TestCase(SymbolKind.Register,       "register")]
        [TestCase(SymbolKind.Constant,       "constant")]
        [TestCase(SymbolKind.Label,          "label")]
        [TestCase(SymbolKind.Unknown,        "label")]
        public void TryGetWireType_RecognisedKind_ReturnsExpectedString(SymbolKind kind, string expected)
        {
            bool ok = SymbolKindWireFormatter.TryGetWireType(kind, out string wire);
            Assert.That(ok, Is.True, "kind should be recognised");
            Assert.That(wire, Is.EqualTo(expected));
        }

        // ── Kinds filtered from the wire ──────────────────────────────────
        [TestCase(SymbolKind.SourceFile)]
        [TestCase(SymbolKind.IncludedFile)]
        [TestCase(SymbolKind.LineMapping)]
        [TestCase(SymbolKind.ScopeBegin)]
        [TestCase(SymbolKind.ScopeEnd)]
        public void TryGetWireType_FilteredKind_ReturnsFalse(SymbolKind kind)
        {
            bool ok = SymbolKindWireFormatter.TryGetWireType(kind, out _);
            Assert.That(ok, Is.False);
        }

        [TestCase(SymbolKind.SourceFile)]
        [TestCase(SymbolKind.IncludedFile)]
        [TestCase(SymbolKind.LineMapping)]
        [TestCase(SymbolKind.ScopeBegin)]
        [TestCase(SymbolKind.ScopeEnd)]
        public void IsFilteredFromSymbolList_FilteredKind_ReturnsTrue(SymbolKind kind)
        {
            Assert.That(SymbolKindWireFormatter.IsFilteredFromSymbolList(kind), Is.True);
        }

        [TestCase(SymbolKind.Function)]
        [TestCase(SymbolKind.GlobalVariable)]
        [TestCase(SymbolKind.Parameter)]
        [TestCase(SymbolKind.Label)]
        public void IsFilteredFromSymbolList_VisibleKind_ReturnsFalse(SymbolKind kind)
        {
            Assert.That(SymbolKindWireFormatter.IsFilteredFromSymbolList(kind), Is.False);
        }

        // ── GetWireTypeOrLabel: fallback path ─────────────────────────────
        [TestCase(SymbolKind.SourceFile)]
        [TestCase(SymbolKind.LineMapping)]
        public void GetWireTypeOrLabel_FilteredKind_FallsBackToLabel(SymbolKind kind)
        {
            Assert.That(SymbolKindWireFormatter.GetWireTypeOrLabel(kind), Is.EqualTo("label"));
        }

        [Test]
        public void GetWireTypeOrLabel_Function_ReturnsFunction()
        {
            Assert.That(SymbolKindWireFormatter.GetWireTypeOrLabel(SymbolKind.Function), Is.EqualTo("function"));
        }
    }
}
