//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Protocol.Tests.Enums
{
    /// <summary>
    /// Covers every enum not already exercised by <see cref="EnumWireFormatTests"/>.
    /// Written specifically to catch the parity gap identified in the TODO review.
    /// </summary>
    [TestFixture]
    public class RemainingEnumWireFormatTests
    {
        private static readonly JsonSerializerOptions s_options = DapJsonOptions.Default;

        // ── DapEvaluationContext ─────────────────────────────────────────
        [TestCase(DapEvaluationContext.Watch, "\"watch\"")]
        [TestCase(DapEvaluationContext.Repl, "\"repl\"")]
        [TestCase(DapEvaluationContext.Hover, "\"hover\"")]
        [TestCase(DapEvaluationContext.Clipboard, "\"clipboard\"")]
        [TestCase(DapEvaluationContext.Variables, "\"variables\"")]
        public void EvaluationContext_RoundTrip(DapEvaluationContext v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapVariableFilter ────────────────────────────────────────────
        [TestCase(DapVariableFilter.Indexed, "\"indexed\"")]
        [TestCase(DapVariableFilter.Named, "\"named\"")]
        public void VariableFilter_RoundTrip(DapVariableFilter v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapThreadEventReason ─────────────────────────────────────────
        [TestCase(DapThreadEventReason.Started, "\"started\"")]
        [TestCase(DapThreadEventReason.Exited, "\"exited\"")]
        public void ThreadEventReason_RoundTrip(DapThreadEventReason v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapModuleEventReason ─────────────────────────────────────────
        [TestCase(DapModuleEventReason.New, "\"new\"")]
        [TestCase(DapModuleEventReason.Changed, "\"changed\"")]
        [TestCase(DapModuleEventReason.Removed, "\"removed\"")]
        public void ModuleEventReason_RoundTrip(DapModuleEventReason v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapBreakpointEventReason ─────────────────────────────────────
        [TestCase(DapBreakpointEventReason.New, "\"new\"")]
        [TestCase(DapBreakpointEventReason.Changed, "\"changed\"")]
        [TestCase(DapBreakpointEventReason.Removed, "\"removed\"")]
        public void BreakpointEventReason_RoundTrip(DapBreakpointEventReason v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapPresentationHintKind ──────────────────────────────────────
        [TestCase(DapPresentationHintKind.Property, "\"property\"")]
        [TestCase(DapPresentationHintKind.Method, "\"method\"")]
        [TestCase(DapPresentationHintKind.Class, "\"class\"")]
        [TestCase(DapPresentationHintKind.Data, "\"data\"")]
        [TestCase(DapPresentationHintKind.Event, "\"event\"")]
        [TestCase(DapPresentationHintKind.BaseClass, "\"baseClass\"")]
        [TestCase(DapPresentationHintKind.InnerClass, "\"innerClass\"")]
        [TestCase(DapPresentationHintKind.Interface, "\"interface\"")]
        [TestCase(DapPresentationHintKind.MostDerivedClass, "\"mostDerivedClass\"")]
        [TestCase(DapPresentationHintKind.Virtual, "\"virtual\"")]
        [TestCase(DapPresentationHintKind.DataBreakpoint, "\"dataBreakpoint\"")]
        public void PresentationHintKind_RoundTrip(DapPresentationHintKind v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapVisibility ────────────────────────────────────────────────
        [TestCase(DapVisibility.Public, "\"public\"")]
        [TestCase(DapVisibility.Private, "\"private\"")]
        [TestCase(DapVisibility.Protected, "\"protected\"")]
        [TestCase(DapVisibility.Internal, "\"internal\"")]
        [TestCase(DapVisibility.Final, "\"final\"")]
        public void Visibility_RoundTrip(DapVisibility v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapScopeName ─────────────────────────────────────────────────
        [TestCase(DapScopeName.Arguments, "\"Arguments\"")]
        [TestCase(DapScopeName.Locals, "\"Locals\"")]
        [TestCase(DapScopeName.Registers, "\"Registers\"")]
        [TestCase(DapScopeName.Globals, "\"Globals\"")]
        public void ScopeName_RoundTrip(DapScopeName v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapInvalidatedArea ───────────────────────────────────────────
        [TestCase(DapInvalidatedArea.All, "\"all\"")]
        [TestCase(DapInvalidatedArea.Stacks, "\"stacks\"")]
        [TestCase(DapInvalidatedArea.Threads, "\"threads\"")]
        [TestCase(DapInvalidatedArea.Variables, "\"variables\"")]
        public void InvalidatedArea_RoundTrip(DapInvalidatedArea v, string expected)
            => AssertRoundTrip(v, expected);

        // ── DapPresentationHintAttribute — each single flag ──────────────
        [TestCase(DapPresentationHintAttribute.Static, "[\"static\"]")]
        [TestCase(DapPresentationHintAttribute.Constant, "[\"constant\"]")]
        [TestCase(DapPresentationHintAttribute.ReadOnly, "[\"readOnly\"]")]
        [TestCase(DapPresentationHintAttribute.RawString, "[\"rawString\"]")]
        [TestCase(DapPresentationHintAttribute.HasObjectId, "[\"hasObjectId\"]")]
        [TestCase(DapPresentationHintAttribute.CanHaveObjectId, "[\"canHaveObjectId\"]")]
        [TestCase(DapPresentationHintAttribute.HasSideEffects, "[\"hasSideEffects\"]")]
        [TestCase(DapPresentationHintAttribute.HasDataBreakpoint, "[\"hasDataBreakpoint\"]")]
        [TestCase(DapPresentationHintAttribute.CannotEvaluate, "[\"cannotEvaluate\"]")]
        public void PresentationHintAttribute_EachSingleFlag_RoundTrip(DapPresentationHintAttribute v, string expected)
        {
            string json = JsonSerializer.Serialize(v, s_options);
            Assert.That(json, Is.EqualTo(expected));
            DapPresentationHintAttribute rt = JsonSerializer.Deserialize<DapPresentationHintAttribute>(json, s_options);
            Assert.That(rt, Is.EqualTo(v));
        }

        private static void AssertRoundTrip<T>(T value, string expected) where T : struct, System.Enum
        {
            string json = JsonSerializer.Serialize(value, s_options);
            Assert.That(json, Is.EqualTo(expected));
            T rt = JsonSerializer.Deserialize<T>(json, s_options);
            Assert.That(rt, Is.EqualTo(value));
        }
    }
}
