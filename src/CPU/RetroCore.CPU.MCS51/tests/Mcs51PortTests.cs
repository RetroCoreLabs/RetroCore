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
    /// Port latches against port pins (page 3-9): a plain read of a port reads the pins, a
    /// read-modify-write instruction reads the latch, and an external memory access writes FFh
    /// to the P0 latch.
    /// </summary>
    [TestFixture]
    public class Mcs51PortTests : Mcs51TestFixture
    {
        /// <summary>
        /// After reset all four latches are FFh (page 3-26).
        /// </summary>
        [Test]
        public void Reset_LatchesAreFF()
        {
            for (int port = 0; port < 4; port++)
            {
                Assert.That(Cpu.GetPortLatch(port), Is.EqualTo(0xFF), "P" + port);
            }
        }

        /// <summary>
        /// MOV A,P1 reads the pins: a pin the board pulls low reads 0 with the latch at 1.
        /// </summary>
        [Test]
        public void PlainRead_ReadsPins()
        {
            Load(0xE5, Mcs51Sfr.P1);
            Cpu.SetPortInput(1, 0x0F);
            Step();
            Assert.That(S.ACC, Is.EqualTo(0x0F));
            Assert.That(Cpu.GetPortLatch(1), Is.EqualTo(0xFF));
            Assert.That(Cpu.GetPortPins(1), Is.EqualTo(0x0F));
        }

        /// <summary>
        /// ANL P1,#0FFh is read-modify-write: it reads the latch (FFh), not the pins (0Fh), and
        /// writes FFh back.
        /// </summary>
        [Test]
        public void ReadModifyWrite_ReadsLatch()
        {
            Load(0x53, Mcs51Sfr.P1, 0xFF);
            Cpu.SetPortInput(1, 0x0F);
            Step();
            Assert.That(Cpu.GetPortLatch(1), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// CPL P1.7 reads the latch bit, not the pin.
        /// </summary>
        [Test]
        public void ComplementBit_ReadsLatch()
        {
            Load(0xB2, 0x97); // CPL P1.7
            Cpu.SetPortInput(1, 0x7F); // pin 7 held low
            Step();
            Assert.That(Cpu.GetPortLatch(1), Is.EqualTo(0x7F)); // latch was 1, now 0
        }

        /// <summary>
        /// JB P1.7 reads the pin.
        /// </summary>
        [Test]
        public void JumpOnBit_ReadsPin()
        {
            Load(0x20, 0x97, 0x10);
            Cpu.SetPortInput(1, 0x7F);
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0003));
        }

        /// <summary>
        /// A pin the board marks as not modeled fails loudly on a bit read of that pin (JB P2.5),
        /// while a bit read of a modeled neighbour (JB P2.7) still works.
        /// </summary>
        [Test]
        public void PinNotModeled_BitReadOfThatPinThrows_NeighbourStillReads()
        {
            Load(0x20, 0xA7, 0x10,   // JB P2.7,+10h
                 0x20, 0xA5, 0x10);  // JB P2.5,+10h
            Cpu.SetPortInput(2, 0x7F);
            Cpu.SetPortPinsNotModeled(2, 0x20, "the microphone comparator");
            Step();
            Assert.That(S.PC, Is.EqualTo(0x0003), "P2.7 is low, so JB does not jump");
            Mcs51NotModeledException ex = Assert.Throws<Mcs51NotModeledException>(() => Step())!;
            Assert.That(ex.Message, Does.Contain("microphone comparator"));
        }

        /// <summary>
        /// A plain read of the whole port (MOV A,P2) fails when any of its pins is not modeled; a
        /// read-modify-write (ORL P2,#00h) reads the latch and is not affected (page 3-9).
        /// </summary>
        [Test]
        public void PinNotModeled_WholePortReadThrows_LatchReadDoesNot()
        {
            Load(0x43, Mcs51Sfr.P2, 0x00,  // ORL P2,#00h
                 0xE5, Mcs51Sfr.P2);       // MOV A,P2
            Cpu.SetPortPinsNotModeled(2, 0x20, "the microphone comparator");
            Step();
            Assert.That(Cpu.GetPortLatch(2), Is.EqualTo(0xFF));
            Assert.Throws<Mcs51NotModeledException>(() => Step());
            Cpu.SetPortPinsNotModeled(2, 0x00, string.Empty);
            S.PC = 3;
            Step();
            Assert.That(S.ACC, Is.EqualTo(0xFF), "with the mark cleared the read works again");
        }

        /// <summary>
        /// A latch write raises <see cref="Mcs51Cpu.PortLatchChanged"/> once, only when the value changes.
        /// </summary>
        [Test]
        public void LatchWrite_RaisesEventOnChange()
        {
            int count = 0;
            int lastPort = -1;
            byte lastValue = 0;
            Cpu.PortLatchChanged += (port, latch) =>
            {
                count++;
                lastPort = port;
                lastValue = latch;
            };
            Load(0x75, Mcs51Sfr.P2, 0x55, 0x75, Mcs51Sfr.P2, 0x55);
            Steps(2);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(lastPort, Is.EqualTo(2));
            Assert.That(lastValue, Is.EqualTo(0x55));
        }

        /// <summary>
        /// "During any access to external memory, the CPU writes 0FFH to the Port 0 latch" (page 3-9).
        /// </summary>
        [Test]
        public void ExternalDataAccess_WritesFFToP0()
        {
            Load(0x75, Mcs51Sfr.P0, 0x12, 0xE0); // MOV P0,#12h; MOVX A,@DPTR
            Step();
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0x12));
            Step();
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// A fetch above the internal ROM (4 KB on the 8051) is external and writes FFh to P0.
        /// </summary>
        [Test]
        public void ExternalFetch_WritesFFToP0()
        {
            LoadAt(0x0FFD, 0x75, Mcs51Sfr.P0, 0x12, 0x00); // MOV P0,#12h at 0FFDh; NOP at 1000h
            S.PC = 0x0FFD;
            Step();
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0x12));
            Step();
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// With EA tied low every fetch is external.
        /// </summary>
        [Test]
        public void ExternalAccessPinLow_EveryFetchExternal()
        {
            Cpu.ExternalAccessPinLow = true;
            Load(0x75, Mcs51Sfr.P0, 0x12, 0x00);
            Step();
            // The MOV's own operand fetches came before its write, so the latch holds 12h ...
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0x12));
            Step();
            // ... and the next fetch is external.
            Assert.That(Cpu.GetPortLatch(0), Is.EqualTo(0xFF));
        }
    }
}
