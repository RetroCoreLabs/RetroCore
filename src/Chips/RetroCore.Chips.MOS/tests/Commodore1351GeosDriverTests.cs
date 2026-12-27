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
    /// The 1351 mouse read by the arithmetic of the real GEOS driver: the routines
    /// <c>_UpdateMouse</c> and <c>CountDelta</c> of <c>input/mse1351.s</c> (GEOS source, "GEOS by
    /// Berkeley Softworks, reverse engineered by Maciej Witkowiak, Michael Steil") are ported
    /// line for line into <see cref="GeosMouseDriver"/>, and the mouse is read through the paddle
    /// switch and the SID as the driver reads it.
    /// </summary>
    /// <remarks>
    /// The driver does NOT move the pointer by the number of counts it reads: it looks the count
    /// up in its speed table <c>deltaTab</c> (1 count = 1 pixel, 2 = 1, 3 = 2 ... 31 = 90, 32 =
    /// 100). So "the pointer moved as far as the mouse" cannot be asserted. What is asserted: the
    /// counts the driver reads in every interrupt are the counts the mouse moved, with the right
    /// sign, across the modulo-64 wrap and for fast movement, and the pointer moved by the table
    /// value of those counts in the right screen direction.
    /// </remarks>
    [TestFixture]
    public class Commodore1351GeosDriverTests
    {
        private const uint SidBase = 0xD400;

        // Samples of 512 clock cycles between two GEOS interrupts on a 50 Hz machine: one screen
        // frame is 312 lines of 63 cycles = 19656 cycles = 38.4 samples.
        private const int SamplesPerFrame = 38;

        private MOS6581 _sid = null!;
        private CommodorePaddleSwitch _paddles = null!;
        private Commodore1351Mouse _mouse = null!;
        private GeosMouseDriver _geos = null!;

        /// <summary>A new mouse in control port 1 (the port the GEOS driver reads) and a driver that has not read it yet.</summary>
        [SetUp]
        public void SetUp()
        {
            _sid = new MOS6581(SidBase);
            _paddles = new CommodorePaddleSwitch(_sid);
            _mouse = new Commodore1351Mouse(_paddles, 1);
            _geos = new GeosMouseDriver();
            _geos.MouseXPos = 300;
            _geos.MouseYPos = 100;
        }

        /// <summary>
        /// The driver starts with its saved bytes mseX and mseY at 0 and a new mouse shows $80
        /// (low 7 bits 0), so the first read sees no movement and the pointer stays where
        /// MouseInit put it (8, 8).
        /// </summary>
        [Test]
        public void FirstRead_OfANewMouse_DoesNotMoveThePointer()
        {
            _geos.MouseXPos = 8;        // _MouseInit: LoadW mouseXPos, 8
            _geos.MouseYPos = 8;        // _MouseInit: LoadB mouseYPos, 8
            Interrupt();
            Assert.That(_geos.LastCountsX, Is.EqualTo(0));
            Assert.That(_geos.LastCountsY, Is.EqualTo(0));
            Assert.That(_geos.MouseXPos, Is.EqualTo(8));
            Assert.That(_geos.MouseYPos, Is.EqualTo(8));
        }

        // One GEOS interrupt: the driver's reads, done as the driver does them.
        private void Interrupt()
        {
            // UM_1: "lda cia1base+1" with both data direction registers 0: control port 1 on $DC01.
            byte dc01 = _mouse.LineMask;
            // UM_2: "LoadB cia1base+2, $ff / LoadB cia1base+0, $40": port A pins = $40.
            _paddles.SetSelectLines(0x40);
            byte potX = _sid.ReadByte(SidBase + 0x19);     // lda sidbase+$19
            byte potY = _sid.ReadByte(SidBase + 0x1A);     // lda sidbase+$1a
            _geos.UpdateMouse(dc01, potX, potY);
        }

        private void RunFrame(int samples)
        {
            for (int i = 0; i < samples; i++)
            {
                _mouse.Sample();
            }
            Interrupt();
        }

        // ── What the driver's arithmetic can tell apart ──

        /// <summary>
        /// CountDelta reads +1 to +31 counts and -1 to -32 counts with the right sign; +32 counts
        /// is read as -32 and -33 as +31. This is the limit the mouse keeps to
        /// (<see cref="Commodore1351Mouse.MaxCountsPerRead"/>).
        /// </summary>
        [Test]
        public void CountDelta_FollowsUpTo31CountsForwardAnd32Back()
        {
            for (int start = 0; start < 64; start++)
            {
                for (int moved = -32; moved <= 31; moved++)
                {
                    byte old = Commodore1351Mouse.PotValue(start);
                    GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(start + moved), ref old, out _, out int counts);
                    Assert.That(counts, Is.EqualTo(moved), "from counter " + start + " moved " + moved);
                }
            }

            byte from = Commodore1351Mouse.PotValue(10);
            GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(10 + 32), ref from, out _, out int tooFarForward);
            Assert.That(tooFarForward, Is.EqualTo(-32), "+32 counts is read as -32");

            from = Commodore1351Mouse.PotValue(10);
            GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(10 - 33), ref from, out _, out int tooFarBack);
            Assert.That(tooFarBack, Is.EqualTo(31), "-33 counts is read as +31");
        }

        /// <summary>The value the driver returns is its speed table: 1, 1, 2, 2, 3, 4 ... 100 pixels, negative backwards.</summary>
        [Test]
        public void CountDelta_ReturnsTheSpeedTableValue()
        {
            byte old = Commodore1351Mouse.PotValue(0);
            byte a = GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(1), ref old, out byte x, out _);
            Assert.That(a, Is.EqualTo(1));
            Assert.That(x, Is.EqualTo(0));
            Assert.That(old, Is.EqualTo(Commodore1351Mouse.PotValue(1)), "the new byte is kept as the old one");

            old = Commodore1351Mouse.PotValue(0);
            a = GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(31), ref old, out x, out _);
            Assert.That(a, Is.EqualTo(0x5A), "31 counts forward: 90 pixels");

            old = Commodore1351Mouse.PotValue(0);
            a = GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(-32), ref old, out x, out _);
            Assert.That(a, Is.EqualTo(0x9C), "32 counts back: -100 pixels");
            Assert.That(x, Is.EqualTo(0xFF));

            old = Commodore1351Mouse.PotValue(5);
            a = GeosMouseDriver.CountDelta(Commodore1351Mouse.PotValue(5), ref old, out x, out int counts);
            Assert.That(a, Is.EqualTo(0));
            Assert.That(counts, Is.EqualTo(0));
        }

        // ── The mouse read by the driver ──

        /// <summary>
        /// A slow movement to the right, one count for each interrupt, for 150 interrupts (more
        /// than twice round the 6-bit counter): the driver reads +1 every time and the pointer
        /// goes 150 pixels to the right.
        /// </summary>
        [Test]
        public void SlowMovementRight_AcrossTheWrap_MovesThePointerRightByTheSameAmount()
        {
            for (int i = 0; i < 150; i++)
            {
                _mouse.Move(1, 0, false, false);
                RunFrame(SamplesPerFrame);
                Assert.That(_geos.LastCountsX, Is.EqualTo(1), "interrupt " + i);
                Assert.That(_geos.LastCountsY, Is.EqualTo(0), "interrupt " + i);
            }
            Assert.That(_geos.MouseXPos, Is.EqualTo(300 + 150));
            Assert.That(_geos.MouseYPos, Is.EqualTo(100));
        }

        /// <summary>The same to the left: -1 every time, 150 pixels to the left.</summary>
        [Test]
        public void SlowMovementLeft_AcrossTheWrap_MovesThePointerLeft()
        {
            for (int i = 0; i < 150; i++)
            {
                _mouse.Move(-1, 0, false, false);
                RunFrame(SamplesPerFrame);
                Assert.That(_geos.LastCountsX, Is.EqualTo(-1), "interrupt " + i);
            }
            Assert.That(_geos.MouseXPos, Is.EqualTo(300 - 150));
        }

        /// <summary>
        /// Pushing the mouse away from the user (host: up, negative) moves the GEOS pointer up
        /// the screen (mouseYPos gets smaller); pulling it back moves the pointer down.
        /// </summary>
        [Test]
        public void MovementAway_MovesThePointerUp_MovementBack_MovesItDown()
        {
            for (int i = 0; i < 40; i++)
            {
                _mouse.Move(0, -1, false, false);
                RunFrame(SamplesPerFrame);
                Assert.That(_geos.LastCountsY, Is.EqualTo(1), "interrupt " + i);
            }
            Assert.That(_geos.MouseYPos, Is.EqualTo(60), "40 counts away: 40 pixels up");
            Assert.That(_geos.MouseXPos, Is.EqualTo(300));

            for (int i = 0; i < 90; i++)
            {
                _mouse.Move(0, 1, false, false);
                RunFrame(SamplesPerFrame);
                Assert.That(_geos.LastCountsY, Is.EqualTo(-1), "interrupt " + i);
            }
            Assert.That(_geos.MouseYPos, Is.EqualTo(150), "90 counts back: 90 pixels down");
        }

        /// <summary>
        /// A fast movement, far more than the driver can follow in one read, in all four
        /// directions: in every interrupt the driver reads exactly the counts the mouse counted
        /// since the last one, never with the wrong sign, and at the end every count given has
        /// been read.
        /// </summary>
        /// <param name="deltaX">Host movement to the right.</param>
        /// <param name="deltaY">Host movement down.</param>
        [TestCase(300, 0)]
        [TestCase(-300, 0)]
        [TestCase(0, 300)]
        [TestCase(0, -300)]
        [TestCase(500, -417)]
        [TestCase(-64, 64)]
        public void FastMovement_IsReadCompletelyAndWithTheRightSign(int deltaX, int deltaY)
        {
            _mouse.Move(deltaX, deltaY, false, false);

            int readX = 0;
            int readY = 0;
            int pointerX = 300;
            for (int frame = 0; frame < 40; frame++)
            {
                int waitingX = _mouse.PendingX;
                int waitingY = _mouse.PendingY;
                RunFrame(SamplesPerFrame);
                int countedX = waitingX - _mouse.PendingX;
                int countedY = waitingY - _mouse.PendingY;

                Assert.That(_geos.LastCountsX, Is.EqualTo(countedX), "X counts read in frame " + frame);
                Assert.That(_geos.LastCountsY, Is.EqualTo(countedY), "Y counts read in frame " + frame);
                readX += _geos.LastCountsX;
                readY += _geos.LastCountsY;

                // The pointer moves by the driver's speed table, in the direction of the counts.
                pointerX += GeosMouseDriver.Pixels(countedX);
                Assert.That(_geos.MouseXPos, Is.EqualTo(pointerX & 0xFFFF), "pointer X (16 bits) after frame " + frame);
            }

            Assert.That(_mouse.PendingX, Is.EqualTo(0));
            Assert.That(_mouse.PendingY, Is.EqualTo(0));
            Assert.That(readX, Is.EqualTo(deltaX), "every X count was read");
            Assert.That(readY, Is.EqualTo(-deltaY), "every Y count was read (the counter counts up for host up)");
        }

        /// <summary>
        /// The longest gap between two reads that is still safe at the default speed is 62
        /// samples (31.7 ms): 31 counts, read as +31.
        /// </summary>
        [Test]
        public void ReadsEvery62Samples_AreStillReadRight()
        {
            _mouse.Move(124, 0, false, false);
            for (int read = 0; read < 4; read++)
            {
                RunFrame(62);
                Assert.That(_geos.LastCountsX, Is.EqualTo(31), "read " + read);
            }
            Assert.That(_mouse.PendingX, Is.EqualTo(0));
        }

        /// <summary>
        /// Past that the driver misreads, as it does with a real mouse moved too fast: 32 counts
        /// in one gap (64 samples) come out as -32. This is why the mouse keeps to its speed.
        /// </summary>
        [Test]
        public void ReadsEvery64Samples_AtTopSpeed_AreMisreadByTheDriver()
        {
            _mouse.Move(64, 0, false, false);
            RunFrame(64);
            Assert.That(_geos.LastCountsX, Is.EqualTo(-32));
        }

        /// <summary>
        /// Many movements of mixed size and direction, some given between interrupts and some
        /// while earlier ones are still being counted out (numbers from a fixed formula, so the
        /// run is the same every time): the sum the driver reads is the sum given.
        /// </summary>
        [Test]
        public void MixedMovements_SumReadEqualsSumGiven()
        {
            uint seed = 12345;
            int givenX = 0;
            int givenY = 0;
            int readX = 0;
            int readY = 0;
            for (int frame = 0; frame < 600; frame++)
            {
                if (frame < 500)
                {
                    seed = seed * 1103515245u + 12345u;
                    int dx = (int)((seed >> 16) % 61) - 30;
                    seed = seed * 1103515245u + 12345u;
                    int dy = (int)((seed >> 16) % 61) - 30;
                    _mouse.Move(dx, dy, false, false);
                    givenX += dx;
                    givenY += dy;
                }
                RunFrame(SamplesPerFrame);
                readX += _geos.LastCountsX;
                readY += _geos.LastCountsY;
            }
            Assert.That(_mouse.PendingX, Is.EqualTo(0), "everything was counted out");
            Assert.That(_mouse.PendingY, Is.EqualTo(0));
            Assert.That(readX, Is.EqualTo(givenX));
            Assert.That(readY, Is.EqualTo(-givenY));
        }

        /// <summary>
        /// The driver takes the button from $DC01 bit 4 and stores it shifted to bit 7 in
        /// mouseData: $00 while the left button is held, $80 when it is up. The right button
        /// (the UP line, bit 0) is not looked at.
        /// </summary>
        [Test]
        public void LeftButton_IsTheButtonTheDriverReads()
        {
            // The driver's saved button byte tmpFire starts at 0, so its first read with the
            // button up is itself a change: mouseData becomes $80.
            Interrupt();
            Assert.That(_geos.MouseData, Is.EqualTo(0x80), "first read, left up");
            Assert.That(_geos.PressFlagSet, Is.True);

            _geos.PressFlagSet = false;
            _mouse.Move(0, 0, true, false);
            Interrupt();
            Assert.That(_geos.MouseData, Is.EqualTo(0x00), "left held");
            Assert.That(_geos.PressFlagSet, Is.True);

            _geos.PressFlagSet = false;
            Interrupt();
            Assert.That(_geos.PressFlagSet, Is.False, "no change: no new press flag");

            _mouse.Move(0, 0, false, true);
            Interrupt();
            Assert.That(_geos.MouseData, Is.EqualTo(0x80), "left up (right held changes nothing)");
            Assert.That(_geos.PressFlagSet, Is.True);
        }

        /// <summary>
        /// The arithmetic of the GEOS 1351 driver, <c>input/mse1351.s</c>, ported one
        /// instruction at a time. Every step names its label and instructions. Not ported: the
        /// direction byte <c>inputData</c> (the <c>r1L</c> lines of UM_3 to UM_9), which does not
        /// move the pointer, and the saving and restoring of the CIA registers.
        /// </summary>
        private sealed class GeosMouseDriver
        {
            // deltaTab: the driver's speed table, pixels for 1 to 32 counts.
            private static readonly byte[] s_deltaTab =
            {
                0x01, 0x01, 0x02, 0x02, 0x03, 0x04, 0x06, 0x08,
                0x09, 0x0b, 0x0d, 0x0f, 0x11, 0x13, 0x15, 0x19,
                0x1d, 0x20, 0x23, 0x26, 0x29, 0x2c, 0x2f, 0x32,
                0x35, 0x38, 0x3c, 0x41, 0x4b, 0x50, 0x5a, 0x64,
            };

            // tmpFire, mseX, mseY: ".byte 0" each.
            private byte _tmpFire;
            private byte _mseX;
            private byte _mseY;

            /// <summary>mouseXPos, 16 bits.</summary>
            public int MouseXPos;

            /// <summary>mouseYPos, 8 bits.</summary>
            public int MouseYPos;

            /// <summary>mouseData.</summary>
            public byte MouseData;

            /// <summary>True when the driver set MOUSE_BIT in pressFlag.</summary>
            public bool PressFlagSet;

            /// <summary>Not in the driver: the counts CountDelta read for X in the last call, for the test.</summary>
            public int LastCountsX;

            /// <summary>Not in the driver: the counts CountDelta read for Y in the last call, for the test.</summary>
            public int LastCountsY;

            /// <summary>Not in the driver: the table value for a number of counts, with its sign.</summary>
            public static int Pixels(int counts)
            {
                if (counts == 0) return 0;
                return counts > 0 ? s_deltaTab[counts - 1] : -s_deltaTab[-counts - 1];
            }

            /// <summary>_UpdateMouse from label UM_1, given the three bytes it reads.</summary>
            public void UpdateMouse(byte dc01, byte d419, byte d41a)
            {
                // UM_1: lda cia1base+1 / and #$10 / cmp tmpFire / beq UM_2
                byte a = (byte)(dc01 & 0x10);
                if (a != _tmpFire)
                {
                    _tmpFire = a;                       // sta tmpFire
                    MouseData = (byte)(a << 3);         // asl / asl / asl / sta mouseData
                    PressFlagSet = true;                // smbf MOUSE_BIT, pressFlag
                }

                // UM_2 ... UM_3: lda sidbase+$19 / ldy mseX / jsr CountDelta / sty mseX
                byte y = _mseX;
                a = CountDelta(d419, ref y, out byte x, out LastCountsX);
                _mseX = y;

                // UM_5: add mouseXPos+0 / sta mouseXPos+0 / txa / adc mouseXPos+1 / sta mouseXPos+1
                int low = a + (MouseXPos & 0xFF);
                int high = x + ((MouseXPos >> 8) & 0xFF) + (low >> 8);
                MouseXPos = ((high & 0xFF) << 8) | (low & 0xFF);

                // lda sidbase+$1a / ldy mseY / jsr CountDelta / sty mseY
                y = _mseY;
                a = CountDelta(d41a, ref y, out x, out LastCountsY);
                _mseY = y;

                // UM_7: sec / eor #$ff / adc mouseYPos / sta mouseYPos / php
                int sum = (a ^ 0xFF) + MouseYPos + 1;
                int carry = sum >> 8;
                MouseYPos = sum & 0xFF;

                // CmpBI mouseYPos, 199 / bcc UM_8 / LoadB mouseYPos, 199
                if (MouseYPos >= 199)
                {
                    MouseYPos = 199;
                }

                // UM_8: plp / txa / eor #$ff / adc #0 / cmp #$ff / bne UM_9 / LoadB mouseYPos, 0
                int top = ((x ^ 0xFF) + carry) & 0xFF;
                if (top == 0xFF)
                {
                    MouseYPos = 0;
                }
            }

            /// <summary>
            /// CountDelta: A = the new POT byte, Y = the old one. Returns A = the pointer
            /// movement (table value, two's complement), X = its high byte ($00 or $FF), Y = the
            /// byte to keep as the old one.
            /// </summary>
            public static byte CountDelta(byte a, ref byte y, out byte x, out int counts)
            {
                byte r0L = y;                           // sty r0L
                byte r0H = a;                           // sta r0H
                x = 0;                                  // ldx #0
                a = (byte)((a - r0L) & 0x7F);           // sec / sbc r0L / and #$7f
                if (a < 0x40)                           // cmp #$40 / bcs deltaNegative
                {
                    a >>= 1;                            // lsr
                    if (a == 0)                         // beq deltaZero
                    {
                        counts = 0;
                        return 0;                       // deltaZero: lda #0 / rts (Y is still the old byte)
                    }
                    counts = a;
                    a = s_deltaTab[a - 1];              // tay / lda deltaTab-1,y
                    y = r0H;                            // ldy r0H
                    return a;                           // rts
                }

                // deltaNegative:
                a |= 0xC0;                              // ora #$c0
                if (a == 0xFF)                          // cmp #$ff / beq deltaZero
                {
                    counts = 0;
                    return 0;
                }
                a = (byte)(0x80 | (a >> 1));            // sec / ror
                a ^= 0xFF;                              // eor #$ff
                counts = -(a + 1);
                a = s_deltaTab[a];                      // tay / lda deltaTab,y
                a ^= 0xFF;                              // eor #$ff
                a = (byte)(a + 1);                      // clc / adc #1
                x = 0xFF;                               // ldx #$ff
                y = r0H;                                // ldy r0H
                return a;                               // rts
            }
        }
    }
}
