//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.Debugger.Symbols.Tests
{
    /// <summary>
    /// Tests <see cref="CallStackTracker"/>: push / pop, mismatched
    /// return PCs, name resolution through an attached
    /// <see cref="Abstractions.Symbols.ISymbolProvider"/>, and the
    /// STEP-OUT target accessor.
    /// </summary>
    [TestFixture]
    public class CallStackTrackerTests
    {
        [Test]
        public void Empty_Depth_And_NoStepOutTarget()
        {
            CallStackTracker t = new CallStackTracker();
            Assert.That(t.Depth, Is.EqualTo(0));
            Assert.That(t.GetStepOutTarget(), Is.Null);
            Assert.That(t.GetFrames(), Is.Empty);
            Assert.That(t.GetFramesDetailed(), Is.Empty);
        }

        [Test]
        public void OnCall_PushesFrame_OnReturn_PopsIt()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(callerPc: 0x0100, targetPc: 0xF800, returnPc: 0x0103);
            Assert.That(t.Depth, Is.EqualTo(1));
            Assert.That(t.GetStepOutTarget(), Is.EqualTo((uint)0x0103));

            t.OnReturn(0x0103);
            Assert.That(t.Depth, Is.EqualTo(0));
            Assert.That(t.GetStepOutTarget(), Is.Null);
        }

        [Test]
        public void NestedCalls_PopOnlyTopFrame()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            t.OnCall(0xF810, 0xF900, 0xF813);
            Assert.That(t.Depth, Is.EqualTo(2));
            Assert.That(t.GetStepOutTarget(), Is.EqualTo((uint)0xF813));

            t.OnReturn(0xF813);
            Assert.That(t.Depth, Is.EqualTo(1));
            Assert.That(t.GetStepOutTarget(), Is.EqualTo((uint)0x0103));
        }

        [Test]
        public void OnReturn_NonMatching_FallsBackToPopTop()
        {
            // Guest stack manipulation: returned to an address we never recorded.
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);

            t.OnReturn(0x0999);     // unmatched
            Assert.That(t.Depth, Is.EqualTo(0), "Unmatched OnReturn still pops the top frame.");
        }

        [Test]
        public void OnReturn_MatchingDeeperFrame_PopsEverythingAbove()
        {
            // longjmp / multi-level unwind scenario.
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            t.OnCall(0xF810, 0xF900, 0xF813);
            t.OnCall(0xF910, 0xFA00, 0xF913);
            Assert.That(t.Depth, Is.EqualTo(3));

            // Pretend we longjmp'd straight back to the outermost return.
            t.OnReturn(0x0103);
            Assert.That(t.Depth, Is.EqualTo(0), "Match in the deepest frame unwinds everything above it.");
        }

        [Test]
        public void OnReturn_OnEmptyStack_Noop()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnReturn(0x0103);   // would otherwise IndexOutOfRange
            Assert.That(t.Depth, Is.EqualTo(0));
        }

        [Test]
        public void Clear_DropsEverything()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            t.OnCall(0xF810, 0xF900, 0xF813);
            t.Clear();
            Assert.That(t.Depth, Is.EqualTo(0));
        }

        [Test]
        public void GetFrames_ReturnsCallerPcs_ShallowestFirst()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            t.OnCall(0xF810, 0xF900, 0xF813);

            IReadOnlyList<uint> frames = t.GetFrames();
            Assert.That(frames.Count, Is.EqualTo(2));
            Assert.That(frames[0], Is.EqualTo((uint)0x0100));
            Assert.That(frames[1], Is.EqualTo((uint)0xF810));
        }

        [Test]
        public void OnCall_WithSymbolProvider_ResolvesFunctionNameFromCallerPc()
        {
            // FunctionName now reflects the *enclosing* function the call
            // originated from — resolve via callerPc, not targetPc. Frame[0]'s
            // call originated inside MAIN at $0100; frame[1]'s call originated
            // inside SYSMAIN at $F810.
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0x0100, "MAIN");
            sp.Add(0xF800, "SYSMAIN");
            sp.Add(0xF900, "PRINT");

            CallStackTracker t = new CallStackTracker(sp);
            t.OnCall(0x0100, 0xF800, 0x0103);   // MAIN -> SYSMAIN
            t.OnCall(0xF810, 0xF900, 0xF813);   // SYSMAIN -> PRINT (callerPc lives inside SYSMAIN's body)

            IReadOnlyList<CallStackFrame> frames = t.GetFramesDetailed();
            Assert.That(frames.Count, Is.EqualTo(2));
            Assert.That(frames[0].FunctionName, Is.EqualTo("MAIN"),
                "Frame[0]'s call site is inside MAIN — that's the enclosing function name.");
            Assert.That(frames[1].FunctionName, Is.EqualTo("SYSMAIN"),
                "Frame[1]'s call site is inside SYSMAIN — that's the enclosing function name.");
        }

        [Test]
        public void OnCall_WithoutSymbolProvider_FunctionNameIsNull()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            IReadOnlyList<CallStackFrame> frames = t.GetFramesDetailed();
            Assert.That(frames[0].FunctionName, Is.Null);
        }

        [Test]
        public void SetSymbolProvider_DoesNotRenameExistingFrames()
        {
            CallStackTracker t = new CallStackTracker();
            t.OnCall(0x0100, 0xF800, 0x0103);
            Assert.That(t.GetFramesDetailed()[0].FunctionName, Is.Null);

            // Add a symbol that matches the caller-PC of the next push so the
            // new-semantics resolve picks it up (caller-side, not target-side).
            MutableSymbolProvider sp = new MutableSymbolProvider();
            sp.Add(0xF800, "SYSMAIN");
            t.SetSymbolProvider(sp);

            // Frame pushed before the swap keeps its (null) name.
            Assert.That(t.GetFramesDetailed()[0].FunctionName, Is.Null);

            // New frames pick up the name — callerPc $F810 resolves to
            // SYSMAIN (nearest-preceding $F800).
            t.OnCall(0xF810, 0xF900, 0xF813);
            Assert.That(t.GetFramesDetailed()[1].FunctionName, Is.EqualTo("SYSMAIN"));
        }

        [Test]
        public void Frame_ToString_FormatsRichly()
        {
            CallStackFrame f = new CallStackFrame(callerPc: 0x0100, targetPc: 0xF800, returnPc: 0x0103, functionName: "SYSMAIN");
            string s = f.ToString();
            Assert.That(s, Does.Contain("SYSMAIN"));
            Assert.That(s, Does.Contain("$0100"));
            Assert.That(s, Does.Contain("$F800"));
            Assert.That(s, Does.Contain("$0103"));
        }
    }
}
