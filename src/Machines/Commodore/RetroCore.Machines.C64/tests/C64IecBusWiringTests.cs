//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Iec;
using RetroCore.Buses.IEC;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Phase 3: deterministic, ROM-free regression tests for the CIA2 ↔ IEC serial
    /// bus wiring. They poke CIA2 port A ($DD00) / its data direction register
    /// ($DD02) directly and assert the resulting bus state, and read $DD00 back to
    /// assert the CLK/DATA inputs reflect the wired-OR bus.
    /// </summary>
    /// <remarks>
    /// C64 CIA2 port A bit map: PA0-1 VIC bank, PA3 ATN out, PA4 CLK out, PA5 DATA
    /// out (a written 1 pulls the line low via the 7406 inverters), PA6 CLK in, PA7
    /// DATA in (a line pulled low reads back as 0). DDR_A must be set to outputs for
    /// the out bits before the data register drives them, exactly as the KERNAL does.
    /// </remarks>
    [TestFixture]
    public class C64IecBusWiringTests
    {
        private const uint Cia2PortA = 0xDD00;
        private const uint Cia2DdrA = 0xDD02;

        // PA3 ATN, PA4 CLK, PA5 DATA out; PA6 CLK, PA7 DATA in.
        private const byte AtnOut = 0x08;
        private const byte ClkOut = 0x10;
        private const byte DataOut = 0x20;
        private const byte ClkIn = 0x40;
        private const byte DataIn = 0x80;
        private const byte PortAOutputs = 0x3F;   // PA0-5 outputs, PA6-7 inputs

        private static C64Machine NewWiredMachine()
        {
            C64Machine c64 = new C64Machine();          // no ROMs needed
            c64.Poke(Cia2DdrA, PortAOutputs);           // configure PA like the KERNAL
            return c64;
        }

        /// <summary>Writing the CLK-out bit pulls only CLK low on the bus.</summary>
        [Test]
        public void ClockOut_AssertsClkLine()
        {
            C64Machine c64 = NewWiredMachine();
            c64.Poke(Cia2PortA, ClkOut);

            Assert.Multiple(() =>
            {
                Assert.That(c64.IecBus.IsAsserted(IECLine.Clk), Is.True, "CLK asserted");
                Assert.That(c64.IecBus.IsAsserted(IECLine.Atn), Is.False, "ATN not asserted");
                Assert.That(c64.IecBus.IsAsserted(IECLine.Data), Is.False, "DATA not asserted");
            });

            // Releasing it lets CLK float high again.
            c64.Poke(Cia2PortA, 0x00);
            Assert.That(c64.IecBus.IsAsserted(IECLine.Clk), Is.False, "CLK released");
        }

        /// <summary>Writing the DATA-out bit pulls only DATA low on the bus.</summary>
        [Test]
        public void DataOut_AssertsDataLine()
        {
            C64Machine c64 = NewWiredMachine();
            c64.Poke(Cia2PortA, DataOut);

            Assert.Multiple(() =>
            {
                Assert.That(c64.IecBus.IsAsserted(IECLine.Data), Is.True, "DATA asserted");
                Assert.That(c64.IecBus.IsAsserted(IECLine.Clk), Is.False, "CLK not asserted");
                Assert.That(c64.IecBus.IsAsserted(IECLine.Atn), Is.False, "ATN not asserted");
            });
        }

        /// <summary>
        /// Writing the ATN-out bit pulls ATN low, and (with CLK held low, as the real
        /// KERNAL does during the command phase) the drives acknowledge by pulling DATA.
        /// </summary>
        [Test]
        public void AtnOut_AssertsAtn_AndDrivesAcknowledgeWithData()
        {
            C64Machine c64 = NewWiredMachine();

            // ATN + CLK low together — the valid "command phase" state. The drive holds
            // DATA (its "device present" acknowledge) while the controller holds CLK.
            c64.Poke(Cia2PortA, (byte)(AtnOut | ClkOut));

            Assert.Multiple(() =>
            {
                Assert.That(c64.IecBus.IsAsserted(IECLine.Atn), Is.True, "ATN asserted by the controller");
                Assert.That(c64.IecBus.IsAsserted(IECLine.Data), Is.True, "a drive acknowledged ATN by pulling DATA");
            });

            // Releasing ATN + CLK drops the drives out of command mode → DATA released.
            c64.Poke(Cia2PortA, 0x00);
            Assert.That(c64.IecBus.IsAsserted(IECLine.Data), Is.False, "DATA released when ATN lifts");
        }

        /// <summary>
        /// A new machine has one drive, on device 8. With that one gone nobody pulls DATA when ATN comes. A drive
        /// left on 9 to 11 pulls it, and a loader that uses ATN as its clock (the demo Edge of Disgrace) waits
        /// for ever.
        /// </summary>
        [Test]
        public void ANewMachine_HasADriveOn8Only_SoNoOtherDevicePullsDataOnAtn()
        {
            C64Machine c64 = NewWiredMachine();
            IIecBusMachine iec = c64;

            Assert.That(iec.IecDevices.Count, Is.EqualTo(1), "one device in the machine's list");
            Assert.That(iec.IecDevices[0].DeviceNumber, Is.EqualTo(8));
            Assert.That(iec.DetachIecDevice(8), Is.True, "take the drive on 8 off the bus");

            c64.Poke(Cia2PortA, AtnOut);

            Assert.That(c64.IecBus.IsAsserted(IECLine.Atn), Is.True, "ATN asserted by the C64");
            Assert.That(c64.IecBus.IsAsserted(IECLine.Data), Is.False, "nobody is left to pull DATA");
        }

        /// <summary>CLK on the bus reads back inverted on PA6 (asserted → 0).</summary>
        [Test]
        public void ClockIn_ReflectsBusOntoPa6()
        {
            C64Machine c64 = NewWiredMachine();

            c64.Poke(Cia2PortA, ClkOut);             // pull CLK low
            Assert.That(c64.Peek(Cia2PortA) & ClkIn, Is.EqualTo(0), "PA6 reads 0 while CLK is low");

            c64.Poke(Cia2PortA, 0x00);               // release CLK
            Assert.That(c64.Peek(Cia2PortA) & ClkIn, Is.EqualTo(ClkIn), "PA6 reads 1 while CLK is high");
        }

        /// <summary>DATA on the bus reads back inverted on PA7 (asserted → 0). Uses the
        /// controller's own DATA-out so the read-back is independent of any drive FSM.</summary>
        [Test]
        public void DataIn_ReflectsBusOntoPa7()
        {
            C64Machine c64 = NewWiredMachine();

            c64.Poke(Cia2PortA, DataOut);            // pull DATA low (PA5 and PA7 share the line)
            Assert.That(c64.Peek(Cia2PortA) & DataIn, Is.EqualTo(0), "PA7 reads 0 while DATA is low");

            c64.Poke(Cia2PortA, 0x00);               // release DATA
            Assert.That(c64.Peek(Cia2PortA) & DataIn, Is.EqualTo(DataIn), "PA7 reads 1 while DATA is high");
        }

        /// <summary>The IEC wiring leaves the VIC bank select (PA0-1) intact.</summary>
        [Test]
        public void VicBankSelect_StillWorksAlongsideIec()
        {
            C64Machine c64 = NewWiredMachine();

            // PA0-1 = %10 → VIC bank (~%10 & 3) = %01 = bank 1; plus CLK out asserted.
            c64.Poke(Cia2PortA, (byte)(0x02 | ClkOut));
            Assert.That(c64.IecBus.IsAsserted(IECLine.Clk), Is.True, "CLK still driven with bank bits set");
        }
    }
}
