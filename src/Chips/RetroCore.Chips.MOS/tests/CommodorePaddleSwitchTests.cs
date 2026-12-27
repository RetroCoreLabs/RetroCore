//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.Sound.SID;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The SID's paddle registers $19 / $1A and the switch that connects one control port's
    /// paddle lines to them (CIA #1 port A bit 6 = port 1, bit 7 = port 2; C64 schematic 251138
    /// sheet 2 and the Programmer's Reference Guide p.322).
    /// </summary>
    [TestFixture]
    public class CommodorePaddleSwitchTests
    {
        private const uint SidBase = 0xD400;
        private const uint PotXAddress = SidBase + 0x19;
        private const uint PotYAddress = SidBase + 0x1A;

        /// <summary>With nothing connected both registers read $FF, also after a write to them and a reset.</summary>
        [Test]
        public void Sid_PotRegisters_ReadFF_WhenNothingIsConnected()
        {
            MOS6581 sid = new MOS6581(SidBase);
            sid.Reset();

            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0xFF));
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0xFF));

            // Read-only registers: a write must not show up in a read.
            sid.WriteByte(PotXAddress, 0x12);
            sid.WriteByte(PotYAddress, 0x34);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0xFF), "a write to POTX is not read back");
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0xFF), "a write to POTY is not read back");
        }

        /// <summary>What the machine sets is what the two registers (and their mirrors, and the debugger read) return; a chip reset keeps it.</summary>
        [Test]
        public void Sid_PotRegisters_ReadWhatTheMachineSet()
        {
            MOS6581 sid = new MOS6581(SidBase);
            sid.Reset();

            sid.SetPotInputs(0x40, 0x9C);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x40));
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0x9C));
            Assert.That(sid.ReadByte(PotXAddress + 0x20), Is.EqualTo(0x40), "the register mirrors every 32 bytes");
            Assert.That(sid.PeekByte(PotYAddress), Is.EqualTo(0x9C), "the debugger read agrees");
            Assert.That(sid.PotX, Is.EqualTo(0x40));
            Assert.That(sid.PotY, Is.EqualTo(0x9C));

            sid.Reset();
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x40), "the outside lines are not changed by a chip reset");
        }

        /// <summary>Bit 6 alone connects control port 1, bit 7 alone control port 2.</summary>
        [Test]
        public void Switch_Bit6SelectsPort1_Bit7SelectsPort2()
        {
            MOS6581 sid = new MOS6581(SidBase);
            CommodorePaddleSwitch paddles = new CommodorePaddleSwitch(sid);
            paddles.SetPort(1, 0x11, 0x22);
            paddles.SetPort(2, 0x33, 0x44);

            // The value the GEOS 1351 driver writes to $DC00 (input/mse1351.s): bit 6 only.
            paddles.SetSelectLines(0x40);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x11), "bit 6: port 1 POT X");
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0x22), "bit 6: port 1 POT Y");

            paddles.SetSelectLines(0x80);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x33), "bit 7: port 2 POT X");
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0x44), "bit 7: port 2 POT Y");

            // The other six bits of port A (keyboard columns) do not matter.
            paddles.SetSelectLines(0x40 | 0x3F);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x11));
        }

        /// <summary>Neither bit: open pins, $FF. Both bits: the lower value of the two ports (our choice, see the class).</summary>
        [Test]
        public void Switch_NeitherPortReadsFF_BothPortsReadTheLowerValue()
        {
            MOS6581 sid = new MOS6581(SidBase);
            CommodorePaddleSwitch paddles = new CommodorePaddleSwitch(sid);
            paddles.SetPort(1, 0x11, 0x99);
            paddles.SetPort(2, 0x33, 0x44);

            paddles.SetSelectLines(0x00);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0xFF));
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0xFF));

            paddles.SetSelectLines(0xC0);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x11));
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0x44));
        }

        /// <summary>
        /// After a reset CIA #1 port A is all inputs, pulled high, so both ports are connected: a
        /// paddle in port 1 with port 2 empty reads as itself.
        /// </summary>
        [Test]
        public void Switch_StartsWithBothPortsConnected_AndAnEmptyPortChangesNothing()
        {
            MOS6581 sid = new MOS6581(SidBase);
            CommodorePaddleSwitch paddles = new CommodorePaddleSwitch(sid);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0xFF), "both ports empty");

            paddles.SetPort(1, 0x50, 0x60);
            Assert.That(sid.ReadByte(PotXAddress), Is.EqualTo(0x50));
            Assert.That(sid.ReadByte(PotYAddress), Is.EqualTo(0x60));
            Assert.That(paddles.PotX(1), Is.EqualTo(0x50));
            Assert.That(paddles.PotY(2), Is.EqualTo(CommodorePaddleSwitch.NotConnected));
        }

        /// <summary>Only ports 1 and 2 exist.</summary>
        [Test]
        public void Switch_RejectsAPortThatDoesNotExist()
        {
            CommodorePaddleSwitch paddles = new CommodorePaddleSwitch(new MOS6581(SidBase));
            Assert.That(() => paddles.SetPort(0, 1, 1), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => paddles.PotX(3), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
        }
    }
}
