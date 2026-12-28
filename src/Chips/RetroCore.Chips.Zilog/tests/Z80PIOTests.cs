//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.Chips.Zilog.Tests
{
    /// <summary>
    /// Functional tests for <see cref="Z80PIO"/> — port mapping, address decode,
    /// mode switches, data read / write paths, vector latch, and interrupt events.
    /// Full MAME parity is validated at the machine integration level.
    /// </summary>
    [TestFixture]
    public class Z80PIOTests
    {
        [Test]
        public void Construct_StartsInKnownState()
        {
            Z80PIO pio = new Z80PIO(startPort: 0x00, name: "PIO0");
            Assert.That(pio.StartPort, Is.EqualTo(0x00u));
            Assert.That(pio.EndPort, Is.EqualTo(0x03u));
            Assert.That(pio.Name, Is.EqualTo("PIO0"));
        }

        [Test]
        public void IsMappedPort_CoversFourConsecutivePorts()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            Assert.That(pio.IsMappedPort(0x00), Is.True);
            Assert.That(pio.IsMappedPort(0x01), Is.True);
            Assert.That(pio.IsMappedPort(0x02), Is.True);
            Assert.That(pio.IsMappedPort(0x03), Is.True);
            Assert.That(pio.IsMappedPort(0x04), Is.False);
        }

        [Test]
        public void OutputMode_WriteData_FiresOutputEventWithValue()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            byte? lastPort = null;
            byte? lastPins = null;
            pio.OnPortOutput += (portIndex, pins) => { lastPort = portIndex; lastPins = pins; };

            // Set port A to output mode (control word: mode 0 << 6 | 0x0F = 0x0F).
            pio.Write(0x02, 0x0F);
            // Now write data byte to port A.
            pio.Write(0x00, 0xA5);

            Assert.That(lastPort, Is.EqualTo((byte)0));
            Assert.That(lastPins, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void OutputMode_ReadData_ReturnsLatchedOutput()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            pio.Write(0x02, 0x0F);       // port A = output
            pio.Write(0x00, 0x3C);       // write output latch
            byte readBack = pio.Read(0x00);
            Assert.That(readBack, Is.EqualTo((byte)0x3C));
        }

        [Test]
        public void InputMode_ReadData_ReturnsLatchedInput()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            // Port B = input (mode 1). Control write on port B (addr 0x03).
            pio.Write(0x03, 0x4F);       // mode 1 << 6 | 0x0F
            pio.SetPortBInput(0x96);
            byte readBack = pio.Read(0x01);
            Assert.That(readBack, Is.EqualTo((byte)0x96));
        }

        [Test]
        public void InputMode_LivePinCallback_OverridesLatch()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            pio.Write(0x02, 0x4F);       // port A = input
            pio.SetPortAInput(0x11);
            pio.ReadPortAPins = () => 0x77;
            byte readBack = pio.Read(0x00);
            Assert.That(readBack, Is.EqualTo((byte)0x77));
        }

        [Test]
        public void VectorLatch_AcceptsEvenByte()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            // Port A control; even byte (bit0=0) = interrupt vector.
            pio.Write(0x02, 0x40);
            // No direct vector readback API, but ControlRead should reflect upper ICW bits.
            // The real verification below: after enabling interrupts, AcknowledgeInterrupt
            // should hand back our vector.
            pio.Write(0x02, 0x0F);       // mode output
            pio.Write(0x02, 0x87);       // ICW: enable interrupts (bit7=1), control byte 0x07 = ICW write, mask NOT follows

            // Force an interrupt via strobe in output mode (after data write readies port).
            pio.Write(0x00, 0x11);
            pio.StrobeA(false);
            pio.StrobeA(true);           // rising edge → interrupt

            byte? vec = pio.AcknowledgeInterrupt();
            Assert.That(vec, Is.EqualTo((byte)0x40));
        }

        [Test]
        public void InterruptEvent_FiresWhenAssertedAndCleared()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            int assertCount = 0;
            int clearCount = 0;
            pio.OnInterrupt += (_, level) => { if (level != 0) assertCount++; else clearCount++; };

            pio.Write(0x02, 0x40);        // vector = 0x40
            pio.Write(0x02, 0x0F);        // port A = output
            pio.Write(0x02, 0x87);        // enable IE

            pio.Write(0x00, 0x11);        // output data → RDY high
            pio.StrobeA(false);
            pio.StrobeA(true);            // rising edge under RDY → IP set

            Assert.That(assertCount, Is.GreaterThanOrEqualTo(1), "Interrupt should be asserted on strobe.");

            pio.AcknowledgeInterrupt();
            pio.ReturnFromInterrupt();

            Assert.That(clearCount, Is.GreaterThanOrEqualTo(1), "Interrupt should be cleared after RETI.");
        }

        [Test]
        public void AcknowledgeInterrupt_WithoutPending_ReturnsNull()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            Assert.That(pio.AcknowledgeInterrupt(), Is.Null);
        }

        [Test]
        public void AlternateRegisterMap_SwapsDataControlDecoding()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0", PioRegisterMap.Alternate);
            byte? lastPort = null;
            byte? lastPins = null;
            pio.OnPortOutput += (portIndex, pins) => { lastPort = portIndex; lastPins = pins; };

            // Alternate: bit0 picks data/control, bit1 picks A/B.
            // Port A control lives at offset 1, port A data at offset 0.
            pio.Write(0x01, 0x0F);        // control → port A = output mode
            pio.Write(0x00, 0xC3);        // data → triggers output event on port A
            Assert.That(lastPort, Is.EqualTo((byte)0));
            Assert.That(lastPins, Is.EqualTo((byte)0xC3));
        }

        [Test]
        public void Reset_RestoresPortsToInputMode()
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            int outputCalls = 0;
            pio.OnPortOutput += (_, __) => outputCalls++;

            pio.Write(0x02, 0x0F);        // port A output
            pio.Write(0x00, 0x55);        // output → fires event
            int before = outputCalls;

            pio.Reset();
            // After reset, port A is input mode; data write just latches, no output event.
            pio.Write(0x00, 0xAA);
            Assert.That(outputCalls, Is.EqualTo(before));
        }

        /// <summary>
        /// A look by the debugger shows the data and control registers in every mode, and does not
        /// move the RDY line or ask the part on the pins.
        /// </summary>
        /// <param name="modeWord">The control word that sets the mode of port A.</param>
        [TestCase(0x0F)]    // output
        [TestCase(0x4F)]    // input
        [TestCase(0x8F)]    // both ways
        [TestCase(0xCF)]    // bit by bit
        public void PeekPort_GivesTheRegister_AndChangesNothing(byte modeWord)
        {
            Z80PIO pio = new Z80PIO(0x00, "PIO0");
            pio.Write(0x03, 0x0F);              // port B: output, so its RDY line is up
            pio.Write(0x02, modeWord);
            if (modeWord == 0xCF) pio.Write(0x02, 0xF0);   // bits 4-7 are inputs
            pio.Write(0x00, 0x3C);
            pio.SetPortAInput(0x96);
            int events = 0;
            pio.OnReady += (port, ready) => events++;
            pio.OnPortOutput += (port, pins) => events++;
            pio.OnInterrupt += (reserved, level) => events++;
            IIODevice device = pio;

            byte data = device.PeekPort(0x00);
            byte control = device.PeekPort(0x02);
            Assert.That(events, Is.Zero, "a peek moves no line");
            Assert.That(data, Is.EqualTo(device.ReadPort(0x00)), "data");
            Assert.That(control, Is.EqualTo(device.ReadPort(0x02)), "control");

            pio.ReadPortAPins = () => { events++; return 0x11; };
            events = 0;
            device.PeekPort(0x00);
            Assert.That(events, Is.Zero, "a peek does not ask the part on the pins");
        }
    }
}
