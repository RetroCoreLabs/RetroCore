//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Debugger.Abstractions;
using NUnit.Framework;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Control-flow + literal instruction tests: CALL / RETLW / GOTO and the 2-level
    /// hardware return stack, the PCL computed-jump extra cycle, and the literal ALU
    /// ops (MOVLW / IORLW / ANDLW / XORLW). Also verifies the call-stack tracker is
    /// notified on CALL / RETLW (DAP readiness).
    /// </summary>
    [TestFixture]
    public class Pic16C5xControlTests : Pic16C5xTestFixture
    {
        // ── CALL / RETLW / GOTO ──────────────────────────────────────────────

        [Test]
        public void CALL_PushesReturn_Jumps_TwoCycles()
        {
            LoadProg(EncLit(CALL, 0x50));
            int cyc = Step();
            Assert.That(PC, Is.EqualTo(0x50u));
            Assert.That(cyc, Is.EqualTo(2));
            Assert.That(cpu.Registers.STK1, Is.EqualTo((ushort)0x001)); // return address = 0x000 + 1
        }

        [Test]
        public void RETLW_LoadsLiteral_PopsStack_TwoCycles()
        {
            cpu.Registers.STK1 = 0x42;
            LoadProg(EncLit(RETLW, 0xAA));
            int cyc = Step();
            Assert.That(W, Is.EqualTo((byte)0xAA));
            Assert.That(PC, Is.EqualTo(0x42u));
            Assert.That(cyc, Is.EqualTo(2));
        }

        [Test]
        public void GOTO_Jumps_TwoCycles()
        {
            // GOTO carries a 9-bit address, so it cannot use the 8-bit literal encoder.
            LoadProg((ushort)(GOTO | (0x123 & 0x1FF)));
            int cyc = Step();
            Assert.That(PC, Is.EqualTo(0x123u));
            Assert.That(cyc, Is.EqualTo(2));
        }

        [Test]
        public void Stack_TwoLevel_DeepestPushWins()
        {
            // Three nested CALLs onto a 2-deep stack: the first return address (0x001)
            // is overwritten; the top two (0x021, 0x011) survive. A RET then pops 0x021.
            ushort[] prog = new ushort[0x40];
            prog[0x00] = EncLit(CALL, 0x10);
            prog[0x10] = EncLit(CALL, 0x20);
            prog[0x20] = EncLit(CALL, 0x30);
            prog[0x30] = EncLit(RETLW, 0x00);
            cpu.LoadProgram(prog);
            cpu.Registers.PC = 0;

            Step(); // CALL 0x10 — push 0x001, PC=0x10
            Step(); // CALL 0x20 — push 0x011, PC=0x20
            Step(); // CALL 0x30 — push 0x021, PC=0x30 (0x001 dropped)
            Step(); // RETLW    — pop 0x021

            Assert.That(PC, Is.EqualTo(0x021u));
            Assert.That(cpu.Registers.STK1, Is.EqualTo((ushort)0x011)); // pulled up
        }

        [Test]
        public void CallStackTracker_NotifiedOnCallAndReturn()
        {
            RecordingTracker tracker = new RecordingTracker();
            cpu.CallStack = tracker;

            ushort[] prog = new ushort[0x40];
            prog[0x00] = EncLit(CALL, 0x10);
            prog[0x10] = EncLit(RETLW, 0x00);
            cpu.LoadProgram(prog);
            cpu.Registers.PC = 0;

            Step(); // CALL 0x10
            Assert.That(tracker.Calls, Has.Count.EqualTo(1));
            Assert.That(tracker.Calls[0].caller, Is.EqualTo(0x000u));
            Assert.That(tracker.Calls[0].target, Is.EqualTo(0x010u));
            Assert.That(tracker.Calls[0].ret, Is.EqualTo(0x001u));

            Step(); // RETLW
            Assert.That(tracker.Returns, Has.Count.EqualTo(1));
            Assert.That(tracker.Returns[0], Is.EqualTo(0x001u));
        }

        // ── PCL computed jump (write to file register 2) ─────────────────────

        [Test]
        public void WriteToPCL_ComputedJump_ExtraCycle()
        {
            W = 0x40;
            LoadProg(EncF(MOVWF, 0x02)); // MOVWF PCL
            int cyc = Step();
            Assert.That(PC, Is.EqualTo(0x40u));
            Assert.That(cyc, Is.EqualTo(2)); // 1 (MOVWF) + 1 (PCL write penalty)
        }

        // ── Literal ALU ops (Z only; W destination) ──────────────────────────

        [Test]
        public void MOVLW_LoadsLiteral_NoFlags()
        {
            LoadProg(EncLit(MOVLW, 0x7E));
            int cyc = Step();
            Assert.That(W, Is.EqualTo((byte)0x7E));
            Assert.That(cyc, Is.EqualTo(1));
        }

        [Test]
        public void IORLW_OrsLiteral()
        {
            W = 0xF0;
            LoadProg(EncLit(IORLW, 0x0F));
            Step();
            Assert.That(W, Is.EqualTo((byte)0xFF));
            Assert.That(Z, Is.False);
        }

        [Test]
        public void ANDLW_AndsLiteral_Zero()
        {
            W = 0xF0;
            LoadProg(EncLit(ANDLW, 0x0F));
            Step();
            Assert.That(W, Is.EqualTo((byte)0x00));
            Assert.That(Z, Is.True);
        }

        [Test]
        public void XORLW_XorsLiteral()
        {
            W = 0xFF;
            LoadProg(EncLit(XORLW, 0x0F));
            Step();
            Assert.That(W, Is.EqualTo((byte)0xF0));
            Assert.That(Z, Is.False);
        }

        /// <summary>
        /// Minimal recording <see cref="ICallStackTracker"/> for the DAP-readiness assertion.
        /// </summary>
        private sealed class RecordingTracker : ICallStackTracker
        {
            public readonly List<(uint caller, uint target, uint ret)> Calls = new List<(uint, uint, uint)>();
            public readonly List<uint> Returns = new List<uint>();

            public int Depth => Calls.Count - Returns.Count;
            public void OnCall(uint callerPc, uint targetPc, uint returnPc) => Calls.Add((callerPc, targetPc, returnPc));
            public void OnReturn(uint toPc) => Returns.Add(toPc);
            public void Clear() { Calls.Clear(); Returns.Clear(); }
            public IReadOnlyList<uint> GetFrames() => new List<uint>();
            public uint? GetStepOutTarget() => null;
        }
    }
}
