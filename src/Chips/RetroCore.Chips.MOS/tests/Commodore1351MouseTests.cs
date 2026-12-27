//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Chips.MOS.Sound.SID;

namespace RetroCore.Chips.MOS.Tests
{
    /// <summary>
    /// The Commodore 1351 mouse by itself and behind the paddle switch and the SID: counters,
    /// the byte on the POT lines, buttons, movement counted out over several samples, the port it
    /// is plugged into, and joystick mode. Facts are from the "Commodore 1351 Mouse User's
    /// Guide", part 2 (see <see cref="Commodore1351Mouse"/>).
    /// </summary>
    [TestFixture]
    public class Commodore1351MouseTests
    {
        private const uint SidBase = 0xD400;
        private const uint PotXAddress = SidBase + 0x19;
        private const uint PotYAddress = SidBase + 0x1A;

        // CIA #1 registers, as offsets (the chip is mapped at 0 here).
        private const uint Pra = 0x0;
        private const uint Prb = 0x1;
        private const uint Ddra = 0x2;
        private const uint Ddrb = 0x3;

        private MOS6581 _sid = null!;
        private CommodorePaddleSwitch _paddles = null!;
        private int _linesChangedCount;

        /// <summary>A SID with the paddle switch in front of it, both ports empty.</summary>
        [SetUp]
        public void SetUp()
        {
            _sid = new MOS6581(SidBase);
            _paddles = new CommodorePaddleSwitch(_sid);
            _linesChangedCount = 0;
        }

        private void CountLinesChanged(Commodore1351Mouse mouse)
        {
            _linesChangedCount++;
        }

        private static void Run(Commodore1351Mouse mouse, int samples)
        {
            for (int i = 0; i < samples; i++)
            {
                mouse.Sample();
            }
        }

        // ── The byte on the POT lines ──

        /// <summary>A new mouse has both counters at 0 and shows $80 on both lines (our choice of start value).</summary>
        [Test]
        public void NewMouse_ShowsCounterZeroOnBothLines()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);

            Assert.That(mouse.CountX, Is.EqualTo(0));
            Assert.That(mouse.CountY, Is.EqualTo(0));
            Assert.That(mouse.PotX, Is.EqualTo(0x80));
            Assert.That(mouse.PotY, Is.EqualTo(0x80));
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x80), "the SID shows the mouse at once");
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0x80));
            Assert.That(mouse.LineMask, Is.EqualTo(0xFF), "no button held: no line pulled low");
        }

        /// <summary>
        /// Manual 2.3: bits 6 to 1 hold the position modulo 64 and bit 0 is the noise bit. Each
        /// count moves bits 6-1 on by one, 64 counts come back to the same byte, and bit 0 reads
        /// 0 (our choice).
        /// </summary>
        [Test]
        public void PotValue_Bits6To1CountModulo64_Bit0IsZero()
        {
            for (int count = 0; count < 64; count++)
            {
                byte value = Commodore1351Mouse.PotValue(count);
                byte next = Commodore1351Mouse.PotValue(count + 1);
                Assert.That(value & 0x01, Is.EqualTo(0), "noise bit at count " + count);
                Assert.That(value, Is.EqualTo(0x40 + 2 * ((count + 32) % 64)), "byte at count " + count);
                Assert.That(value, Is.InRange(0x40, 0xBE), "range at count " + count);
                Assert.That(((next >> 1) - (value >> 1)) & 0x3F, Is.EqualTo(1), "one count is one step of bits 6-1, at count " + count);
            }
            Assert.That(Commodore1351Mouse.PotValue(64), Is.EqualTo(Commodore1351Mouse.PotValue(0)), "64 counts wrap");
            Assert.That(Commodore1351Mouse.PotValue(-1), Is.EqualTo(Commodore1351Mouse.PotValue(63)), "one count back from 0 is 63");
            Assert.That(Commodore1351Mouse.PotValue(0), Is.EqualTo(0x80), "counter 0: low 7 bits are 0");
            Assert.That(Commodore1351Mouse.PotValue(31), Is.EqualTo(0xBE), "the highest byte");
            Assert.That(Commodore1351Mouse.PotValue(32), Is.EqualTo(0x40), "the lowest byte");
            Assert.That(Commodore1351Mouse.PotValue(63), Is.EqualTo(0x7E));
        }

        // ── Movement ──

        /// <summary>Right counts X up, left counts it down, one count for every two samples by default.</summary>
        [Test]
        public void MoveRightAndLeft_CountsXUpAndDown()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);

            mouse.Move(5, 0, false, false);
            Assert.That(mouse.CountX, Is.EqualTo(0), "nothing moves before a sample");
            Assert.That(mouse.PendingX, Is.EqualTo(5));

            Run(mouse, 1);
            Assert.That(mouse.CountX, Is.EqualTo(0), "first sample of two: no count yet");
            Run(mouse, 1);
            Assert.That(mouse.CountX, Is.EqualTo(1), "second sample: one count");
            Run(mouse, 8);
            Assert.That(mouse.CountX, Is.EqualTo(5));
            Assert.That(mouse.PendingX, Is.EqualTo(0));
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x8A));
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0x80), "Y did not move");

            Run(mouse, 20);
            Assert.That(mouse.CountX, Is.EqualTo(5), "no movement waiting: the counter stays");

            mouse.Move(-7, 0, false, false);
            Run(mouse, 14);
            Assert.That(mouse.CountX, Is.EqualTo(62), "5 - 7 wraps below 0 to 62");
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x7C));
        }

        /// <summary>
        /// The host counts down the screen as positive; the mouse counts Y up when it is pushed
        /// away from the user (inferred from the drivers, see the class). So host "up" (negative)
        /// counts Y up.
        /// </summary>
        [Test]
        public void MoveUpOnTheHost_CountsYUp_MoveDown_CountsYDown()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);

            mouse.Move(0, -3, false, false);          // host up = away from the user
            Assert.That(mouse.PendingY, Is.EqualTo(3));
            Run(mouse, 6);
            Assert.That(mouse.CountY, Is.EqualTo(3));
            Assert.That(mouse.CountX, Is.EqualTo(0));
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0x86));

            mouse.Move(0, 4, false, false);           // host down = towards the user
            Run(mouse, 8);
            Assert.That(mouse.CountY, Is.EqualTo(63), "3 - 4 wraps to 63");
        }

        /// <summary>
        /// A movement larger than a driver can follow in one read (31 counts) is counted out
        /// over the following samples: no window of 62 samples holds more than 31 counts, and
        /// after enough samples every count has arrived.
        /// </summary>
        [Test]
        public void LargeMovement_IsSpreadOverSamples_AndNotLost()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.Move(200, -150, false, false);

            int totalX = 0;
            int totalY = 0;
            for (int window = 0; window < 8; window++)
            {
                int beforeX = mouse.PendingX;
                int beforeY = mouse.PendingY;
                Run(mouse, 62);
                int movedX = beforeX - mouse.PendingX;
                int movedY = beforeY - mouse.PendingY;
                Assert.That(movedX, Is.LessThanOrEqualTo(Commodore1351Mouse.MaxCountsPerRead), "X counts in window " + window);
                Assert.That(movedY, Is.LessThanOrEqualTo(Commodore1351Mouse.MaxCountsPerRead), "Y counts in window " + window);
                totalX += movedX;
                totalY += movedY;
            }

            Assert.That(totalX, Is.EqualTo(200), "every X count arrived");
            Assert.That(totalY, Is.EqualTo(150), "every Y count arrived");
            Assert.That(mouse.PendingX, Is.EqualTo(0));
            Assert.That(mouse.PendingY, Is.EqualTo(0));
            Assert.That(mouse.CountX, Is.EqualTo(200 % 64));
            Assert.That(mouse.CountY, Is.EqualTo(150 % 64));
        }

        /// <summary>Movement in the other direction takes waiting movement back instead of queueing behind it.</summary>
        [Test]
        public void MovementBack_CancelsWaitingMovement()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.Move(100, 0, false, false);
            mouse.Move(-100, 0, false, false);
            Run(mouse, 100);
            Assert.That(mouse.CountX, Is.EqualTo(0));
        }

        /// <summary>More than <see cref="Commodore1351Mouse.MaxPendingCounts"/> waiting counts are dropped (our choice).</summary>
        [Test]
        public void WaitingMovement_IsLimited()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.Move(5000, 5000, false, false);
            Assert.That(mouse.PendingX, Is.EqualTo(Commodore1351Mouse.MaxPendingCounts));
            Assert.That(mouse.PendingY, Is.EqualTo(-Commodore1351Mouse.MaxPendingCounts));

            mouse.Move(int.MaxValue, int.MinValue, false, false);
            Assert.That(mouse.PendingX, Is.EqualTo(Commodore1351Mouse.MaxPendingCounts), "no overflow");
            Assert.That(mouse.PendingY, Is.EqualTo(Commodore1351Mouse.MaxPendingCounts), "no overflow");
        }

        /// <summary>The top speed is a setting: with 1 the counter moves on every sample; 0 is refused.</summary>
        [Test]
        public void SamplesPerCount_SetsTheTopSpeed()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            Assert.That(mouse.SamplesPerCount, Is.EqualTo(2));

            mouse.SamplesPerCount = 1;
            mouse.Move(10, 0, false, false);
            Run(mouse, 10);
            Assert.That(mouse.CountX, Is.EqualTo(10));

            mouse.SamplesPerCount = 5;
            mouse.Move(2, 0, false, false);
            Run(mouse, 10);
            Assert.That(mouse.CountX, Is.EqualTo(12));

            Assert.That(() => mouse.SamplesPerCount = 0, Throws.InstanceOf<System.ArgumentOutOfRangeException>());
        }

        /// <summary>The scheduler's call stands for <c>tick.Clocks</c> samples.</summary>
        [Test]
        public void Clock_RunsOneSampleForEachClock()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.Move(20, 0, false, false);

            mouse.Clock(new SchedulerTick(0, 0));
            mouse.Clock(new SchedulerTick(0, 0));
            Assert.That(mouse.CountX, Is.EqualTo(1), "two calls of one clock: one count");

            mouse.Clock(new SchedulerTick(0, 0, 10));
            Assert.That(mouse.CountX, Is.EqualTo(6), "one call of ten clocks: five counts more");
        }

        // ── Buttons ──

        /// <summary>
        /// Manual 2.3: the left button is the FIRE line (bit 4), the right button the UP line
        /// (bit 0). They show at once, and the machine is told once for each change.
        /// </summary>
        [Test]
        public void Buttons_PullFireAndUpLow_AndReportEachChangeOnce()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.LinesChanged += CountLinesChanged;

            mouse.Move(0, 0, true, false);
            Assert.That(mouse.LeftButton, Is.True);
            Assert.That(mouse.LineMask, Is.EqualTo(0xEF), "left: bit 4 low");
            Assert.That(_linesChangedCount, Is.EqualTo(1));

            mouse.Move(3, 3, true, false);
            Assert.That(_linesChangedCount, Is.EqualTo(1), "same buttons: no report");

            mouse.Move(0, 0, true, true);
            Assert.That(mouse.RightButton, Is.True);
            Assert.That(mouse.LineMask, Is.EqualTo(0xEE), "left and right: bits 4 and 0 low");
            Assert.That(_linesChangedCount, Is.EqualTo(2));

            mouse.Move(0, 0, false, true);
            Assert.That(mouse.LineMask, Is.EqualTo(0xFE), "right only: bit 0 low");

            mouse.Move(0, 0, false, false);
            Assert.That(mouse.LineMask, Is.EqualTo(0xFF));
            Assert.That(_linesChangedCount, Is.EqualTo(4));

            Run(mouse, 50);
            Assert.That(_linesChangedCount, Is.EqualTo(4), "movement alone never changes a line in proportional mode");
        }

        /// <summary>
        /// The mouse lines reach CIA #1 on the port the mouse is in: control port 1 is port B
        /// ($DC01), control port 2 is port A ($DC00); a joystick in the same port still works.
        /// </summary>
        [Test]
        public void DriveControlPorts_PutsTheButtonsOnTheCiaPortOfTheMouse()
        {
            MOS6526 cia = new MOS6526("CIA1");
            cia.SetAddressRange(0x0000, 0x000F);
            cia.Reset();
            cia.WriteByte(Ddra, 0x00);
            cia.WriteByte(Ddrb, 0x00);
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            ControllerPortState idle = default;

            mouse.Move(0, 0, true, false);
            mouse.DriveControlPorts(cia, idle, idle);
            Assert.That(cia.ReadByte(Prb), Is.EqualTo(0xEF), "mouse in port 1: left button on $DC01 bit 4");
            Assert.That(cia.ReadByte(Pra), Is.EqualTo(0xFF), "port 2 untouched");

            mouse.Move(0, 0, false, true);
            mouse.DriveControlPorts(cia, idle, idle);
            Assert.That(cia.ReadByte(Prb), Is.EqualTo(0xFE), "right button on $DC01 bit 0");

            mouse.Port = 2;
            mouse.DriveControlPorts(cia, idle, idle);
            Assert.That(cia.ReadByte(Prb), Is.EqualTo(0xFF), "mouse moved to port 2: port 1 free");
            Assert.That(cia.ReadByte(Pra), Is.EqualTo(0xFE), "right button on $DC00 bit 0");

            ControllerPortState stickLeft = new ControllerPortState(ControllerDirections.Left, 0, short.MinValue, 0);
            mouse.DriveControlPorts(cia, stickLeft, stickLeft);
            Assert.That(cia.ReadByte(Prb), Is.EqualTo(0xFB), "joystick in port 1: left, bit 2");
            Assert.That(cia.ReadByte(Pra), Is.EqualTo(0xFA), "joystick and mouse share port 2: bits 2 and 0");

            mouse.Port = 0;
            mouse.DriveControlPorts(cia, idle, idle);
            Assert.That(cia.ReadByte(Pra), Is.EqualTo(0xFF), "unplugged: the held button is gone");
        }

        // ── The port it is plugged into ──

        /// <summary>
        /// The chip-level path of the GEOS driver: with CIA #1 port A selecting control port 1
        /// ($40) the SID registers show a mouse in port 1; selecting port 2 ($80) they read $FF.
        /// </summary>
        [Test]
        public void MouseInPort1_ShowsOnTheSidOnlyWhenPort1IsSelected()
        {
            MOS6526 cia = new MOS6526("CIA1");
            cia.SetAddressRange(0x0000, 0x000F);
            cia.Reset();
            cia.OnPortWrite += (port, value) =>
            {
                if (port == PortType.PORT_A)
                {
                    _paddles.SetSelectLines(value);
                }
            };
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.Move(9, -4, false, false);
            Run(mouse, 18);

            cia.WriteByte(Ddra, 0xFF);        // GEOS: LoadB cia1base+2, $ff
            cia.WriteByte(Pra, 0x40);         // GEOS: LoadB cia1base+0, $40
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x92), "port 1 selected: X counter 9");
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0x88), "port 1 selected: Y counter 4");

            cia.WriteByte(Pra, 0x80);
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0xFF), "port 2 selected: the mouse is not there");
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0xFF));

            cia.WriteByte(Pra, 0x00);
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0xFF), "no port selected");
        }

        /// <summary>The same with the mouse in control port 2: $80 shows it, $40 does not.</summary>
        [Test]
        public void MouseInPort2_ShowsOnTheSidOnlyWhenPort2IsSelected()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 2);
            mouse.Move(3, 0, false, false);
            Run(mouse, 6);

            _paddles.SetSelectLines(0x80);
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x86));
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0x80));

            _paddles.SetSelectLines(0x40);
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0xFF));
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0xFF));
        }

        /// <summary>
        /// Moving the plug: the port it leaves reads "nothing connected", the new one shows the
        /// counters, the machine is told; 0 unplugs it; only 0, 1 and 2 exist.
        /// </summary>
        [Test]
        public void Port_CanBeChanged_AndUnplugged()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles);
            mouse.LinesChanged += CountLinesChanged;
            Assert.That(mouse.Port, Is.EqualTo(0));
            Assert.That(_paddles.PotX(1), Is.EqualTo(0xFF), "not plugged in: port 1 empty");
            Assert.That(_paddles.PotX(2), Is.EqualTo(0xFF), "not plugged in: port 2 empty");

            mouse.Move(2, 0, false, false);
            Run(mouse, 4);
            Assert.That(mouse.CountX, Is.EqualTo(2), "an unplugged mouse still counts");

            mouse.Port = 1;
            Assert.That(_paddles.PotX(1), Is.EqualTo(0x84));
            Assert.That(_paddles.PotY(1), Is.EqualTo(0x80));
            Assert.That(_linesChangedCount, Is.EqualTo(1));

            mouse.Port = 2;
            Assert.That(_paddles.PotX(1), Is.EqualTo(0xFF));
            Assert.That(_paddles.PotY(1), Is.EqualTo(0xFF));
            Assert.That(_paddles.PotX(2), Is.EqualTo(0x84));

            mouse.Port = 0;
            Assert.That(_paddles.PotX(2), Is.EqualTo(0xFF));
            Assert.That(_linesChangedCount, Is.EqualTo(3));

            Assert.That(() => mouse.Port = 3, Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new Commodore1351Mouse(_paddles, -1), Throws.InstanceOf<System.ArgumentOutOfRangeException>());
            Assert.That(() => new Commodore1351Mouse(null!, 1), Throws.InstanceOf<System.ArgumentNullException>());
        }

        // ── Joystick mode ──

        /// <summary>
        /// Manual 2.2: movement pulls the joystick line of its direction low for 20 ms (39
        /// samples), the left button is FIRE, the right button is on POT X (below $80 held, $80
        /// or more not held) and not on the UP line; the counters do not move and POT Y is open.
        /// </summary>
        [Test]
        public void JoystickMode_MovementPulsesDirectionLines_RightButtonIsOnPotX()
        {
            Commodore1351Mouse mouse = new Commodore1351Mouse(_paddles, 1);
            mouse.JoystickMode = true;
            mouse.LinesChanged += CountLinesChanged;
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0xFF), "right button up: $80 or more (manual), $FF here (our choice)");
            Assert.That(_sid.ReadByte(PotYAddress), Is.EqualTo(0xFF), "POT Y is unused in joystick mode");

            mouse.Move(1, 0, false, false);           // one count to the right
            Run(mouse, 2);
            Assert.That(mouse.LineMask, Is.EqualTo(0xF7), "RIGHT (bit 3) low");
            Assert.That(mouse.CountX, Is.EqualTo(0), "the counter does not move in joystick mode");
            Run(mouse, Commodore1351Mouse.JoystickHoldSamples - 1);
            Assert.That(mouse.LineMask, Is.EqualTo(0xF7), "still low on the last sample of the 20 ms");
            Run(mouse, 1);
            Assert.That(mouse.LineMask, Is.EqualTo(0xFF), "released after 20 ms");
            Assert.That(_linesChangedCount, Is.EqualTo(2), "one report down, one up");

            mouse.Move(-1, -1, false, false);         // left and away from the user
            Run(mouse, 2);
            Assert.That(mouse.LineMask, Is.EqualTo(0xFA), "LEFT (bit 2) and UP (bit 0) low");
            mouse.Move(0, 1, false, false);           // towards the user
            Run(mouse, 2);
            Assert.That(mouse.LineMask, Is.EqualTo(0xF9), "DOWN (bit 1) takes over from UP");
            Run(mouse, 60);
            Assert.That(mouse.LineMask, Is.EqualTo(0xFF));

            mouse.Move(0, 0, true, true);
            Assert.That(mouse.LineMask, Is.EqualTo(0xEF), "left button is FIRE; the right button pulls no joystick line");
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x00), "right button held: below $80 (manual), $00 here (our choice)");
            mouse.Move(0, 0, false, false);
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0xFF));

            mouse.JoystickMode = false;
            Assert.That(_sid.ReadByte(PotXAddress), Is.EqualTo(0x80), "back in proportional mode: the counter byte");
        }
    }
}
