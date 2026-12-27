//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Runs the REAL B30 ACCP handshake routines (ACCP_READ at 016371, ACCP_WRITE at
    /// 016402) unmodified against the Access Module seam - the microcode's own spin
    /// loops, buffer reads/writes and RETURN paths, driven from the ACCP side.
    /// </summary>
    [TestFixture]
    public class AccpRoutineTests
    {
        private const int AccpRead = 0x1CF9;   // octal 016371
        private const int AccpWrite = 0x1D02;  // octal 016402
        private const int ParkAddress = 0x3F00; // unused CS word replaced by a stop word

        /// <summary>
        /// Loads B30 and plants a STOP word at <see cref="ParkAddress"/> as the return
        /// target for a routine invoked with a pre-loaded stack.
        /// </summary>
        private static CpuND5000UC CreateWithB30()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            // Stop word: STOP bit + D,NONE, sequencing irrelevant.
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 83, 76, 24);
            Bits128.Insert(ref hi, ref lo, 43, 43, 1);
            cpu.Cs.WriteWord(ParkAddress, hi, lo);
            return cpu;
        }

        /// <summary>
        /// ACCP_READ spins on AFLAG bit 9 (AOBF) while no data is present, then reads AOB
        /// into SC13 and Q (auto-clearing AOBF) and returns via the stack.
        /// </summary>
        [Test]
        public void AccpRead_SpinsUntilAobDelivered_ThenReadsAndReturns()
        {
            CpuND5000UC cpu = CreateWithB30();
            cpu.State.Mpc = AccpRead;
            cpu.State.Stack1 = ParkAddress;

            // No AOB data: the routine must spin inside the wait loop (016372-016373).
            cpu.Run(50);
            Assert.That(cpu.State.Stopped, Is.Zero, "must still spin with AOBF clear");
            Assert.That(cpu.State.Mpc, Is.InRange(0x1CFA, 0x1CFB), "spinning in ACCP_READ1");

            // ACCP delivers a message word: the loop exits, AOB lands in SC13 and Q.
            cpu.Regs.Access.DeliverAob(0x4711, trap: false);
            cpu.Run(50);

            Assert.That(cpu.State.Stopped, Is.Not.Zero, "returned to the parked stop word");
            Assert.That(cpu.Regs.Wrf[22], Is.EqualTo(0x4711u), "SC13 := AOB (016374)");
            Assert.That(cpu.Regs.Q, Is.EqualTo(0x4711u), "Q,F loads Q from the F bus");
            Assert.That(cpu.Regs.Access.AobFull, Is.Zero, "reading AOB auto-clears AOBF");
        }

        /// <summary>
        /// ACCP_WRITE spins on AFLAG bit 10 (AIBF) while the previous word is unconsumed,
        /// then writes SC12 to AIB (setting AIBF, raising the seam event) and returns via
        /// DUMMY_2/DUMMY_1.
        /// </summary>
        [Test]
        public void AccpWrite_WaitsForBufferFree_ThenWritesAibAndReturns()
        {
            CpuND5000UC cpu = CreateWithB30();
            cpu.State.Mpc = AccpWrite;
            cpu.State.Stack1 = ParkAddress;
            cpu.Regs.Wrf[21] = 0x2242; // SC12 = the word to send

            List<uint> sent = new List<uint>();
            cpu.Regs.Access.OnAibWritten += value => sent.Add(value);

            // Previous AIB word still unconsumed: the routine must spin (016403-016404).
            cpu.Regs.Access.AibFull = 1;
            cpu.Run(50);
            Assert.That(cpu.State.Stopped, Is.Zero, "must still spin with AIBF set");
            Assert.That(sent, Is.Empty);

            // ACCP consumes the old word: the write goes through and the routine returns.
            cpu.Regs.Access.AibFull = 0;
            cpu.Run(50);

            Assert.That(cpu.State.Stopped, Is.Not.Zero, "returned via DUMMY_2/DUMMY_1");
            Assert.That(sent, Is.EqualTo(new[] { 0x2242u }), "one AIB write observed");
            Assert.That(cpu.Regs.Access.Aib, Is.EqualTo(0x2242u));
            Assert.That(cpu.Regs.Access.AibFull, Is.Not.Zero, "write sets AIBF");
        }
    }
}
