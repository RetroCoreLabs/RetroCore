//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Motorola.PIA.MC6821;

namespace RetroCore.Chips.Motorola.Tests.PIA
{
    /// <summary>
    /// The two sides of the MC6821 against the Motorola MC6821 data sheet: Internal Controls, Table 1, Figure 17 and
    /// Figure 18.
    /// </summary>
    [TestFixture]
    public sealed class MC6821PortTests
    {
        private const int ControlValues = 256;

        private MC6821PIA _pia = null!;
        private PortType _side;
        private uint _data;
        private uint _control;
        private ControlPin _c1;
        private ControlPin _c2;
        private string _c2Levels = string.Empty;
        private string _writes = string.Empty;
        private bool _irq;

        // A new PIA, with everything this side does written down.
        private void Start(PortType side)
        {
            bool a = side == PortType.PORT_A;
            _side = side;
            _data = a ? 0u : 2u;
            _control = _data + 1;
            _c1 = a ? ControlPin.CA1 : ControlPin.CB1;
            _c2 = a ? ControlPin.CA2 : ControlPin.CB2;
            _c2Levels = string.Empty;
            _writes = string.Empty;
            _irq = false;
            _pia = new MC6821PIA(0, 4);
            _pia.OnControlLine2Update += (port, high) => _c2Levels += port == side ? (high ? "H" : "L") : "?";
            _pia.OnPortWrite += (port, value) => _writes += port == side ? value.ToString("X2") + " " : string.Empty;
            _pia.OnInterrupt += active => _irq = active;
        }

        private string Case(int control) => $"{_side}, control {control:X2}";

        // Figure 18 says "transition" of the pin; this gives one.
        private void Edge(ControlPin pin, bool rising) => _pia.SetControlLine(pin, rising ? SignalEdge.LOW_HIGH : SignalEdge.HIGH_LOW);

        /// <summary>
        /// Each value of the control register with each edge of C1 and C2, alone: which flag comes, whether it
        /// interrupts, and that a read of the control register changes nothing (Figure 18).
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void EveryControlValue_WithEveryEdge([Values] PortType side)
        {
            for (int control = 0; control < ControlValues; control++)
            {
                for (int edge = 0; edge < 4; edge++)
                {
                    Start(side);
                    bool onC2 = edge >= 2;
                    bool rising = (edge & 1) != 0;
                    _pia.WriteByte(_control, (byte)control);
                    string before = _c2Levels;
                    Edge(onC2 ? _c2 : _c1, rising);

                    bool chosenEdge = (control & (onC2 ? 0x10 : 0x02)) != 0 == rising;
                    bool flag = chosenEdge && !(onC2 && (control & 0x20) != 0);
                    bool interrupt = flag && (control & (onC2 ? 0x08 : 0x01)) != 0;
                    int expected = (control & 0x3F) | (flag ? (onC2 ? 0x40 : 0x80) : 0);
                    string text = $"{Case(control)}, C{(onC2 ? 2 : 1)} {(rising ? "up" : "down")}";

                    Assert.That(_pia.PeekByte(_control), Is.EqualTo((byte)expected), text);
                    Assert.That(_pia.ReadByte(_control), Is.EqualTo((byte)expected), text);
                    Assert.That(_pia.ReadByte(_control), Is.EqualTo((byte)expected), text + ", read again");
                    Assert.That(_irq, Is.EqualTo(interrupt), text);
                    Assert.That(_c2Levels, Is.EqualTo(before), text + ": no strobe was out");

                    // "Automatically cleared by MPU Read of Output Register", and that needs bit 2.
                    _pia.PeekByte(_data);
                    Assert.That(_irq, Is.EqualTo(interrupt), text + ", a look");
                    _pia.ReadByte(_data);
                    bool cleared = (control & 0x04) != 0;
                    Assert.That(_pia.ReadByte(_control), Is.EqualTo((byte)(cleared ? control & 0x3F : expected)), text + ", data read");
                    Assert.That(_irq, Is.EqualTo(interrupt && !cleared), text + ", data read");
                }
            }
        }

        /// <summary>
        /// What C2 does as an output, for each value of the control register: when the program writes the register,
        /// reads the data, writes the data, and at the active edge of C1 (Figure 18).
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void EveryControlValue_C2AsAnOutput([Values] PortType side)
        {
            bool a = side == PortType.PORT_A;
            for (int control = 0; control < 0x40; control++)
            {
                Start(side);
                _pia.WriteByte(_control, (byte)control);
                bool output = (control & 0x20) != 0;
                bool direct = (control & 0x10) != 0;
                bool bit3 = (control & 0x08) != 0;
                bool strobes = output && !direct && (control & 0x04) != 0;
                Assert.That(_c2Levels, Is.EqualTo(!output ? string.Empty : direct && !bit3 ? "L" : "H"), Case(control));

                string strobe = !strobes ? string.Empty : bit3 ? "LH" : "L";
                _c2Levels = string.Empty;
                _pia.PeekByte(_data);
                Assert.That(_c2Levels, Is.Empty, Case(control) + ": a look");
                if (a) _pia.WriteByte(_data, 0x5A);
                else _pia.ReadByte(_data);
                Assert.That(_c2Levels, Is.Empty, Case(control) + ": the access of the other side");
                if (a) _pia.ReadByte(_data);
                else _pia.WriteByte(_data, 0x5A);
                Assert.That(_c2Levels, Is.EqualTo(strobe), Case(control) + ": the access that strobes");

                _c2Levels = string.Empty;
                bool rising = (control & 0x02) != 0;
                Edge(_c1, !rising);
                Assert.That(_c2Levels, Is.Empty, Case(control) + ": the other edge of C1");
                Edge(_c1, rising);
                Assert.That(_c2Levels, Is.EqualTo(strobe == "L" ? "H" : string.Empty), Case(control) + ": the active edge of C1");
                Edge(_c1, rising);
                Assert.That(_c2Levels.Length, Is.LessThanOrEqualTo(1), Case(control) + ": C2 is high already");
            }
        }

        /// <summary>
        /// Port B: "CRB-b7 must first be cleared by a read of data" (Figure 18). Without it there is no new strobe.
        /// </summary>
        [Test]
        public void PortB_StrobesAgain_OnlyAfterTheFlagIsCleared()
        {
            Start(PortType.PORT_B);
            _pia.WriteByte(_control, 0x24);
            _pia.WriteByte(_data, 1);
            Edge(_c1, rising: false);
            Assert.That(_c2Levels, Is.EqualTo("HLH"));

            _pia.WriteByte(_data, 2);
            Assert.That(_c2Levels, Is.EqualTo("HLH"), "the flag still stands");
            _pia.ReadByte(_data);
            _pia.WriteByte(_data, 3);
            Assert.That(_c2Levels, Is.EqualTo("HLHL"));
        }

        /// <summary>
        /// Set and reset by the program: "CA2 goes low as MPU writes b3 = 0 into Control Register", high with b3 = 1
        /// (Figure 18). The same level again is no change.
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void C2_SetAndReset([Values] PortType side)
        {
            Start(side);
            byte[] words = { 0x30, 0x34, 0x3C, 0x3C, 0x38, 0x34, 0x04, 0x34 };
            for (int i = 0; i < words.Length; i++) _pia.WriteByte(_control, words[i]);

            Assert.That(_c2Levels, Is.EqualTo("LHLL"), "the last one because C2 was an input before it");
        }

        /// <summary>
        /// The flag of C2 is 0 while C2 is an output (Figure 18, bit 6).
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void MakingC2AnOutput_ClearsItsFlag([Values] PortType side)
        {
            Start(side);
            _pia.WriteByte(_control, 0x08);
            Edge(_c2, rising: false);
            Assert.That(_irq, Is.True);
            _pia.WriteByte(_control, 0x38);
            Assert.That(_pia.ReadByte(_control), Is.EqualTo((byte)0x38));
            Assert.That(_irq, Is.False);
        }

        /// <summary>
        /// "IRQ will occur on next (MPU generated) positive transition of b0 [b3] if active transition occurred while
        /// interrupt was disabled" (Figure 18, note 1).
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        /// <param name="onC2">
        /// True for C2 and bit 3, false for C1 and bit 0.
        /// </param>
        [Test]
        public void AnEarlierEdge_Interrupts_WhenTheProgramEnablesIt([Values] PortType side, [Values] bool onC2)
        {
            Start(side);
            Edge(onC2 ? _c2 : _c1, rising: false);
            Assert.That(_irq, Is.False);
            _pia.WriteByte(_control, onC2 ? (byte)0x01 : (byte)0x08);
            Assert.That(_irq, Is.False, "the enable bit of the other pin");
            _pia.WriteByte(_control, onC2 ? (byte)0x08 : (byte)0x01);
            Assert.That(_irq, Is.True);
            _pia.WriteByte(_control, 0);
            Assert.That(_irq, Is.False, "off again");
            Assert.That(_pia.ReadByte(_control), Is.EqualTo(onC2 ? (byte)0x40 : (byte)0x80), "the flag stays");
        }

        /// <summary>
        /// Port A: "the actual pin is read" in both directions, and the pull-up "remains connected even in the input
        /// mode" (Port A-B Hardware Characteristics, Figure 17).
        /// </summary>
        [Test]
        public void PortA_ReadsItsPins()
        {
            for (int outside = 0; outside < 256; outside += 15)
            {
                for (int direction = 0; direction < 256; direction += 17)
                {
                    for (int latch = 0; latch < 256; latch += 51)
                    {
                        Start(PortType.PORT_A);
                        _pia.WriteByte(_data, (byte)direction);
                        _pia.WriteByte(_control, 0x04);
                        _pia.WriteByte(_data, (byte)latch);
                        byte own = (byte)(latch | (~direction & 0xFF));
                        Assert.That(_pia.ReadByte(_data), Is.EqualTo(own), "nothing connected");

                        _pia.OnPortRead += (PortType port, ref byte pins) => pins = (byte)outside;
                        Assert.That(_pia.ReadByte(_data), Is.EqualTo((byte)(own & outside)), "a device can pull a pin down");
                    }
                }
            }
        }

        /// <summary>
        /// Port B: an output is read from the register, an input from the pin (Port A-B Hardware Characteristics,
        /// Figure 17). An input "will float high or low" with nothing on it; it reads 0 here, our choice.
        /// </summary>
        [Test]
        public void PortB_ReadsItsRegister_AndTheInputs()
        {
            for (int outside = 0; outside < 256; outside += 15)
            {
                for (int direction = 0; direction < 256; direction += 17)
                {
                    for (int latch = 0; latch < 256; latch += 51)
                    {
                        Start(PortType.PORT_B);
                        _pia.WriteByte(_data, (byte)direction);
                        _pia.WriteByte(_control, 0x04);
                        _pia.WriteByte(_data, (byte)latch);
                        Assert.That(_pia.ReadByte(_data), Is.EqualTo((byte)(latch & direction)), "nothing connected");

                        _pia.OnPortRead += (PortType port, ref byte pins) => pins = (byte)outside;
                        Assert.That(_pia.ReadByte(_data), Is.EqualTo((byte)((latch & direction) | (outside & ~direction))));
                    }
                }
            }
        }

        /// <summary>
        /// Table 1: bit 2 chooses between the direction and the output register. A new direction puts other bits of
        /// the output register on the pins, so what is connected hears of it.
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void DirectionAndOutput_ShareAnAddress([Values] PortType side)
        {
            Start(side);
            _pia.WriteByte(_control, 0x04);
            _pia.WriteByte(_data, 0xA5);
            _pia.WriteByte(_control, 0x00);
            _pia.WriteByte(_data, 0x0F);
            Assert.That(_pia.ReadByte(_data), Is.EqualTo((byte)0x0F), "the direction");
            _pia.WriteByte(_data, 0xF0);
            _pia.WriteByte(_control, 0x04);
            _pia.WriteByte(_data, 0x3C);
            Assert.That(_writes, Is.EqualTo("00 05 A0 30 "));
            Assert.That(_pia.GetDataDirection(side), Is.EqualTo((byte)0xF0));
            Assert.That(_pia.PeekIndirectRegister(0, (int)_data + 1), Is.EqualTo((byte)0x3C), "the output register keeps all bits");
        }

        /// <summary>
        /// "A RESET has the effect of zeroing all PIA registers" (Initialization).
        /// </summary>
        /// <param name="side">
        /// The side of the PIA.
        /// </param>
        [Test]
        public void Reset_ClearsAll([Values] PortType side)
        {
            Start(side);
            _pia.WriteByte(_data, 0xFF);
            _pia.WriteByte(_control, 0x0D);
            _pia.WriteByte(_data, 0xFF);
            Edge(_c1, rising: false);
            Edge(_c2, rising: false);
            Assert.That(_pia.ReadByte(_control), Is.EqualTo((byte)0xCD));
            Assert.That(_irq, Is.True);

            _pia.Reset();
            Assert.That(_pia.ReadByte(_control), Is.Zero);
            Assert.That(_pia.ReadByte(_data), Is.Zero);
            Assert.That(_pia.PeekIndirectRegister(0, (int)_data + 1), Is.Zero);
            Assert.That(_irq, Is.False);
            Assert.That(_writes, Does.EndWith("FF 00 "), "the pins are inputs again");
        }
    }
}
