//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.MCS51.Tests
{
    /// <summary>
    /// The interrupt system (pages 3-24 and 3-25): sampling and polling, the hardware LCALL,
    /// the vectors, two priority levels, what blocks the call, RETI, and which flags hardware
    /// clears. Program memory is NOPs unless a test writes a program.
    /// </summary>
    [TestFixture]
    public class Mcs51InterruptTests : Mcs51TestFixture
    {
        /// <summary>
        /// A flag set by an instruction is seen by the polling cycle of the NEXT instruction (it
        /// was not set yet when the S5P2 sample of its own last cycle was taken); then the
        /// hardware LCALL runs as a 2-cycle step, pushes the PC (low byte first), clears TF0 and
        /// jumps to 000Bh.
        /// </summary>
        [Test]
        public void TimerFlag_VectorsAfterOneMoreInstruction()
        {
            LoadAt(0x0100, 0xD2, 0x8D, 0x00, 0x00); // SETB TF0; NOP; NOP
            S.PC = 0x0100;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            S.SP = 0x30;
            Step(); // SETB TF0
            Assert.That(S.PendingVector, Is.EqualTo(0));
            Step(); // NOP: its polling cycle chooses timer 0
            Assert.That(S.PC, Is.EqualTo(0x0103));
            Assert.That(S.PendingVector, Is.EqualTo(0x000B));

            Assert.That(Step(), Is.EqualTo(2)); // the hardware LCALL
            Assert.That(S.PC, Is.EqualTo(0x000B));
            Assert.That(S.SP, Is.EqualTo(0x32));
            Assert.That(S.Ram[0x31], Is.EqualTo(0x03));
            Assert.That(S.Ram[0x32], Is.EqualTo(0x01));
            Assert.That(S.TCON & Mcs51Sfr.TconTF0, Is.EqualTo(0), "hardware clears TF0");
            Assert.That(S.InterruptInProgress, Is.EqualTo(1), "low-level in progress");
        }

        /// <summary>
        /// The five vectors: 0003h, 000Bh, 0013h, 001Bh, 0023h.
        /// </summary>
        [TestCase(Mcs51Sfr.IeEX0, (byte)0x02, 0, (ushort)0x0003)]
        [TestCase(Mcs51Sfr.IeET0, (byte)0x20, 0, (ushort)0x000B)]
        [TestCase(Mcs51Sfr.IeEX1, (byte)0x08, 0, (ushort)0x0013)]
        [TestCase(Mcs51Sfr.IeET1, (byte)0x80, 0, (ushort)0x001B)]
        [TestCase(Mcs51Sfr.IeES, (byte)0x00, Mcs51Sfr.SconRI, (ushort)0x0023)]
        public void Vectors(byte enable, byte tcon, byte scon, ushort vector)
        {
            S.IE = (byte)(Mcs51Sfr.IeEA | enable);
            S.TCON = (byte)(tcon | Mcs51Sfr.TconIT0 | Mcs51Sfr.TconIT1); // edge mode: the flags stay as set
            S.SCON = scon;
            Step();
            Step();
            Assert.That(S.PC, Is.EqualTo(vector));
        }

        /// <summary>
        /// EA = 0 masks everything.
        /// </summary>
        [Test]
        public void EaClear_MasksAll()
        {
            S.IE = Mcs51Sfr.IeET0;
            S.TCON = Mcs51Sfr.TconTF0;
            Steps(4);
            Assert.That(S.PC, Is.EqualTo(4));
        }

        /// <summary>
        /// Within a level, IE0 comes before TF0 (page 3-24).
        /// </summary>
        [Test]
        public void SameLevel_PollingOrder()
        {
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeEX0 | Mcs51Sfr.IeET0;
            S.TCON = Mcs51Sfr.TconTF0 | Mcs51Sfr.TconIE0 | Mcs51Sfr.TconIT0;
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x0003));
        }

        /// <summary>
        /// A high-priority request wins over a low one with a higher place in the order.
        /// </summary>
        [Test]
        public void HighPriority_WinsOverPollingOrder()
        {
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeEX0 | Mcs51Sfr.IeET0;
            S.IP = 0x02; // PT0
            S.TCON = Mcs51Sfr.TconTF0 | Mcs51Sfr.TconIE0 | Mcs51Sfr.TconIT0;
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x000B));
            Assert.That(S.InterruptInProgress, Is.EqualTo(2));
        }

        /// <summary>
        /// A low-priority routine is interrupted by a high-priority request but not by another
        /// low one (page 3-24).
        /// </summary>
        [Test]
        public void Nesting_HighInterruptsLow_LowDoesNot()
        {
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeEX0 | Mcs51Sfr.IeET0 | Mcs51Sfr.IeET1;
            S.IP = 0x08; // PT1 high
            S.TCON = Mcs51Sfr.TconIE0 | Mcs51Sfr.TconIT0 | Mcs51Sfr.TconIT1;
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x0003));

            // A low request (TF0) while the low routine runs: ignored.
            S.TCON |= Mcs51Sfr.TconTF0;
            Steps(3);
            Assert.That(S.PC, Is.EqualTo(0x0006));

            // A high request (TF1): taken.
            S.TCON |= Mcs51Sfr.TconTF1;
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x001B));
            Assert.That(S.InterruptInProgress, Is.EqualTo(3));
        }

        /// <summary>
        /// RETI clears the in-progress flag of the routine it ends, and the polling cycle at the end
        /// of RETI is blocked, so one instruction of the interrupted program runs first (page 2-65).
        /// </summary>
        [Test]
        public void Reti_RunsOneInstructionBeforeNextInterrupt()
        {
            LoadAt(0x000B, 0x32); // RETI at the timer 0 vector
            LoadAt(0x0200, 0x00, 0x00, 0x00);
            S.PC = 0x0200;
            S.SP = 0x30;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0 | Mcs51Sfr.IeET1;
            S.TCON = Mcs51Sfr.TconTF0;
            Steps(2); // NOP, LCALL
            Assert.That(S.PC, Is.EqualTo(0x000B));

            S.TCON |= Mcs51Sfr.TconTF1; // pending while the routine runs (same level: waits)
            Assert.That(Step(), Is.EqualTo(2)); // RETI
            Assert.That(S.PC, Is.EqualTo(0x0201));
            Assert.That(S.InterruptInProgress, Is.EqualTo(0));
            Assert.That(S.PendingVector, Is.EqualTo(0), "RETI's own polling cycle is blocked");

            Step(); // one instruction of the main program
            Assert.That(S.PC, Is.EqualTo(0x0202));
            Step(); // LCALL to timer 1
            Assert.That(S.PC, Is.EqualTo(0x001B));
        }

        /// <summary>
        /// RET does not clear the in-progress flag (page 3-24: only RETI tells the hardware).
        /// </summary>
        [Test]
        public void Ret_DoesNotEndInterrupt()
        {
            LoadAt(0x000B, 0x22); // RET at the vector
            S.SP = 0x30;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            S.TCON = Mcs51Sfr.TconTF0;
            Steps(3);
            Assert.That(S.PC, Is.EqualTo(0x0001));
            Assert.That(S.InterruptInProgress, Is.EqualTo(1));
        }

        /// <summary>
        /// An instruction that writes IP blocks the polling cycle at its end (page 3-24), so the
        /// call comes one instruction later.
        /// </summary>
        [Test]
        public void WriteToIp_BlocksThatPollingCycle()
        {
            Load(0x75, Mcs51Sfr.IP, 0x00, 0x00, 0x00); // MOV IP,#0; NOP
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            S.TCON = Mcs51Sfr.TconTF0;
            Step();
            Assert.That(S.PendingVector, Is.EqualTo(0));
            Step();
            Assert.That(S.PendingVector, Is.EqualTo(0x000B));
        }

        /// <summary>
        /// The call is taken only at the end of an instruction: a multi-cycle instruction always
        /// finishes first.
        /// </summary>
        [Test]
        public void Request_DuringLongInstruction_WaitsForTheEnd()
        {
            Load(0xA4, 0x00); // MUL AB (4 cycles)
            S.TMOD = 0x01;
            S.TCON = Mcs51Sfr.TconTR0;
            S.TH0 = 0xFF;
            S.TL0 = 0xFE; // overflows in the 2nd cycle of MUL
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            S.ACC = 3;
            S.B = 5;
            Step();
            Assert.That(S.ACC, Is.EqualTo(15));
            Assert.That(S.PC, Is.EqualTo(0x0001));
            Assert.That(S.PendingVector, Is.EqualTo(0x000B));
        }

        /// <summary>
        /// Hardware never clears RI or TI (page 3-25).
        /// </summary>
        [Test]
        public void SerialFlags_NotClearedByHardware()
        {
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeES;
            S.SCON = Mcs51Sfr.SconTI;
            Steps(2);
            Assert.That(S.PC, Is.EqualTo(0x0023));
            Assert.That(S.SCON & Mcs51Sfr.SconTI, Is.Not.EqualTo(0));
        }

        /// <summary>
        /// Edge-triggered INT0: a high-to-low pin sets IE0; the call clears it.
        /// </summary>
        [Test]
        public void ExternalEdge_SetsAndHardwareClears()
        {
            S.TCON = Mcs51Sfr.TconIT0;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeEX0;
            Cpu.SetPortInput(3, 0xFB); // P3.2 low
            Step();
            Assert.That(S.TCON & Mcs51Sfr.TconIE0, Is.Not.EqualTo(0));
            Step();
            Step(); // the LCALL
            Assert.That(S.PC, Is.EqualTo(0x0003));
            Assert.That(S.TCON & Mcs51Sfr.TconIE0, Is.EqualTo(0));
            Steps(3); // pin stays low: no new edge
            Assert.That(S.TCON & Mcs51Sfr.TconIE0, Is.EqualTo(0));
        }

        /// <summary>
        /// Level-triggered INT0: IE0 is the inverted pin, latched every cycle; the call does not
        /// clear it.
        /// </summary>
        [Test]
        public void ExternalLevel_FollowsPin()
        {
            Cpu.SetPortInput(3, 0xFB);
            Step();
            Assert.That(S.TCON & Mcs51Sfr.TconIE0, Is.Not.EqualTo(0));
            Cpu.SetPortInput(3, 0xFF);
            Step();
            Assert.That(S.TCON & Mcs51Sfr.TconIE0, Is.EqualTo(0));
        }

        /// <summary>
        /// The call is reported to the call-stack tracker as a call from the interrupted address.
        /// </summary>
        [Test]
        public void InterruptCall_ReportedToCallStack()
        {
            RecordingTracker tracker = new RecordingTracker();
            Cpu.CallStack = tracker;
            S.IE = Mcs51Sfr.IeEA | Mcs51Sfr.IeET0;
            S.TCON = Mcs51Sfr.TconTF0;
            Steps(2);
            Assert.That(tracker.Calls, Is.EqualTo(1));
            Assert.That(tracker.LastTarget, Is.EqualTo(0x000Bu));
            Assert.That(tracker.LastReturn, Is.EqualTo(0x0001u));
        }
    }
}
