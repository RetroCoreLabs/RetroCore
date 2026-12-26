//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Abstractions.Symbols;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests
{
    /// <summary>
    /// End-to-end checks: a <see cref="CpuBase"/> derivative installs a
    /// <see cref="MutableSymbolProvider"/> + <see cref="CallStackTracker"/>,
    /// the legacy-shaped <c>cpu.AddSymbol</c> forward writes through, and
    /// the call-stack tracker resolves names from the same provider.
    /// </summary>
    [TestFixture]
    public class CpuBaseSymbolWiringTests
    {
        private sealed class StubCpu : CpuBase
        {
            public StubCpu() : base(new RetroCore.SystemBus.SystemBus()) { }
            public override void Reset() => CallStack?.Clear();
        }

        [Test]
        public void AddSymbol_WithoutProvider_ThrowsInvalidOperation()
        {
            StubCpu cpu = new StubCpu();
            Assert.That(() => cpu.AddSymbol(0xF800, "SYSMAIN"),
                Throws.InvalidOperationException);
        }

        [Test]
        public void AddSymbol_WithMutableProvider_ForwardsToIt()
        {
            StubCpu cpu = new StubCpu();
            MutableSymbolProvider sp = new MutableSymbolProvider();
            cpu.SymbolProvider = sp;

            cpu.AddSymbol(0xF800, "SYSMAIN");

            Assert.That(sp.Count, Is.EqualTo(1));
            Assert.That(sp.TryResolveExactAddress(0xF800, out SymbolEntry e), Is.True);
            Assert.That(e.Name, Is.EqualTo("SYSMAIN"));
        }

        [Test]
        public void AddSymbol_WithImmutableProvider_Throws()
        {
            // Any non-IMutableSymbolProvider rejects the legacy forward.
            StubCpu cpu = new StubCpu();
            cpu.SymbolProvider = RetroCore.Debugger.Symbols.Readers.Vice.ViceLabelProvider.Empty;
            Assert.That(() => cpu.AddSymbol(0xF800, "SYSMAIN"),
                Throws.InvalidOperationException);
        }

        [Test]
        public void CallStack_CanBeAttachedAndUsesAttachedSymbolProviderForNames()
        {
            StubCpu cpu = new StubCpu();
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x0100, "MAIN");      // the enclosing function the call originated from
            sp.Add(0xF800, "SYSMAIN");   // the call target — present so it's clear both exist
            cpu.SymbolProvider = sp;
            cpu.CallStack = new CallStackTracker(sp);

            cpu.CallStack.OnCall(callerPc: 0x0100, targetPc: 0xF800, returnPc: 0x0103);

            CallStackTracker tracker = (CallStackTracker)cpu.CallStack;
            Assert.That(tracker.GetFramesDetailed()[0].FunctionName, Is.EqualTo("MAIN"),
                "FunctionName labels the enclosing function (resolves callerPc), not the call target.");
        }

        [Test]
        public void Reset_ClearsCallStack_WhenStubOverrideCallsBaseSensibly()
        {
            StubCpu cpu = new StubCpu();
            cpu.CallStack = new CallStackTracker();
            cpu.CallStack.OnCall(0x0100, 0xF800, 0x0103);
            Assert.That(cpu.CallStack.Depth, Is.EqualTo(1));

            cpu.Reset();
            Assert.That(cpu.CallStack.Depth, Is.EqualTo(0));
        }

        [Test]
        public void AddSymbol_NullName_Rejected()
        {
            StubCpu cpu = new StubCpu();
            cpu.SymbolProvider = new MutableSymbolProvider();
            Assert.That(() => cpu.AddSymbol(0xF800, null!), Throws.ArgumentNullException);
        }
    }
}
