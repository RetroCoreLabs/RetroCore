//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Chips.Sinclair.Tests
{
    /// <summary>
    /// What changes while the beam draws: the moment of every fetch, of every border output and of the frame.
    /// </summary>
    [TestFixture]
    public class UlaBeamTests
    {
        private const byte Idle = 0xFF;

        private static uint Colour(int colour) => UlaPalette.Argb(colour, false);

        /// <summary>
        /// The four fetches of a group and the four idle T-states after them, in both families. Source: Sinclair Wiki,
        /// "Floating bus": bitmap, attribute, next bitmap, next attribute, starting at 14338 on the 48K and at 14364 on
        /// the 128K.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="first">
        /// T-state of the first fetch.
        /// </param>
        /// <param name="lineLength">
        /// T-states in a line.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 14338, 224)]
        [TestCase(UlaVariant.Ula128K, 14364, 228)]
        public void TheFetches_ComeInTheirTStates(UlaVariant variant, int first, int lineLength)
        {
            Ula ula = new Ula(variant);
            byte[] ram = ula.ScreenRam;
            for (int i = 0; i < UlaConstants.BitmapBytes; i++) ram[i] = (byte)(i % 127);
            for (int i = 0; i < UlaConstants.AttributeBytes; i++) ram[UlaConstants.AttributeOffset + i] = (byte)(128 + (i % 127));

            for (int t = 0; t < ula.TStatesPerFrame; t++)
            {
                ula.Tick();
                int since = t - first;
                int line = since < 0 ? -1 : since / lineLength;
                int inLine = since < 0 ? 0 : since % lineLength;
                byte expected = Idle;
                if (line >= 0 && line < 192 && inLine < 128 && inLine % 8 < 4)
                {
                    int cell = (inLine / 8 * 2) + (inLine % 8 / 2);
                    bool attribute = inLine % 2 == 1;
                    expected = attribute
                        ? ram[UlaConstants.AttributeOffset + (line / 8 * 32) + cell]
                        : ram[UlaConstants.RowOffset(line) + cell];
                }
                if (ula.FloatingBus != expected) Assert.Fail($"T-state {t}: {ula.FloatingBus} instead of {expected}");
            }
        }

        /// <summary>
        /// The FAQ: an OUT that ends at one of four T-states changes the border exactly at the place of byte 16384. Seen in
        /// the line above it, where that place is border.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="firstEnd">
        /// The first of the four T-states.
        /// </param>
        /// <param name="lineLength">
        /// T-states in a line.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 14339, 224)]
        [TestCase(UlaVariant.Ula128K, 14365, 228)]
        public void AnOut_ChangesTheBorderAtThePlaceTheFaqGives(UlaVariant variant, int firstEnd, int lineLength)
        {
            for (int offset = -1; offset <= 4; offset++)
            {
                Ula ula = new Ula(variant);
                ula.SetBorderColour(1);
                UlaTestBeam.OutThatEndsAt(ula, firstEnd + offset - lineLength, 2);
                UlaTestBeam.FinishFrame(ula);

                int x = offset < 0 ? -8 : offset > 3 ? 8 : 0;
                Assert.That(UlaTestBeam.Pixel(ula, x - 1, -1), Is.EqualTo(Colour(1)), $"left of the change, offset {offset}");
                Assert.That(UlaTestBeam.Pixel(ula, x, -1), Is.EqualTo(Colour(2)), $"first changed pixel, offset {offset}");
            }
        }

        /// <summary>
        /// Two colours inside 8 pixels: only the later one is seen, because the border cannot change inside them.
        /// </summary>
        [Test]
        public void TheBorder_ChangesOnlyBetweenGroupsOf8Pixels()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.SetBorderColour(1);
            int end = 14339 - 224;
            UlaTestBeam.OutThatEndsAt(ula, end, 2);
            UlaTestBeam.OutThatEndsAt(ula, end + 2, 3);
            UlaTestBeam.OutThatEndsAt(ula, end + 4, 4);
            UlaTestBeam.FinishFrame(ula);

            for (int x = -20; x < 0; x++) Assert.That(UlaTestBeam.Pixel(ula, x, -1), Is.EqualTo(Colour(1)), $"x {x}");
            for (int x = 0; x < 8; x++) Assert.That(UlaTestBeam.Pixel(ula, x, -1), Is.EqualTo(Colour(3)), $"x {x}");
            for (int x = 8; x < 276; x++) Assert.That(UlaTestBeam.Pixel(ula, x, -1), Is.EqualTo(Colour(4)), $"x {x}");
        }

        /// <summary>
        /// A new colour in every line gives a stripe for every line, beside the picture too.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="pictureStart">
        /// T-state of the first fetch.
        /// </param>
        /// <param name="lineLength">
        /// T-states in a line.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 14338, 224)]
        [TestCase(UlaVariant.Ula128K, 14364, 228)]
        public void ANewBorderColourInEveryLine_GivesStripes(UlaVariant variant, int pictureStart, int lineLength)
        {
            Ula ula = new Ula(variant);
            for (int y = -20; y < 212; y++)
            {
                // In the part of the line in which the beam goes back, before the left border of line y.
                UlaTestBeam.RunThrough(ula, pictureStart + (y * lineLength) - 40);
                ula.WritePort(0x00FE, (byte)((y + 20) % 8));
            }
            UlaTestBeam.FinishFrame(ula);

            for (int y = -20; y < 212; y++)
            {
                uint expected = Colour((y + 20) % 8);
                Assert.That(UlaTestBeam.Pixel(ula, -20, y), Is.EqualTo(expected), $"left, line {y}");
                Assert.That(UlaTestBeam.Pixel(ula, -1, y), Is.EqualTo(expected), $"left at the picture, line {y}");
                Assert.That(UlaTestBeam.Pixel(ula, 256, y), Is.EqualTo(expected), $"right at the picture, line {y}");
                Assert.That(UlaTestBeam.Pixel(ula, 275, y), Is.EqualTo(expected), $"right, line {y}");
            }
        }

        /// <summary>
        /// Multicolour: an attribute byte changed between two lines gives each line of a cell its own colours.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="pictureStart">
        /// T-state of the first fetch.
        /// </param>
        /// <param name="lineLength">
        /// T-states in a line.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 14338, 224)]
        [TestCase(UlaVariant.Ula128K, 14364, 228)]
        public void AnAttributeChangedBetweenLines_ColoursEachLine(UlaVariant variant, int pictureStart, int lineLength)
        {
            Ula ula = new Ula(variant);
            for (int y = 0; y < 8; y++)
            {
                UlaTestBeam.RunThrough(ula, pictureStart + (y * lineLength) - 20);
                ula.Write(0x5800 + 31, (byte)((7 - y) << 3));
            }
            UlaTestBeam.FinishFrame(ula);

            for (int y = 0; y < 8; y++)
            {
                Assert.That(UlaTestBeam.Pixel(ula, 255, y), Is.EqualTo(Colour(7 - y)), $"line {y}");
                Assert.That(UlaTestBeam.Pixel(ula, 247, y), Is.EqualTo(Colour(0)), $"the cell beside it, line {y}");
            }
        }

        /// <summary>
        /// A byte of the picture memory counts as it is when the ULA fetches it: a write in the T-state before the fetch is
        /// seen in this line, one in the T-state of the fetch only in the next line.
        /// </summary>
        /// <param name="address">
        /// Address of the byte.
        /// </param>
        /// <param name="fetch">
        /// T-state of its fetch.
        /// </param>
        /// <param name="x">
        /// A pixel that it changes.
        /// </param>
        [TestCase(0x5800u, 14339, 0)]
        [TestCase(0x5801u, 14341, 8)]
        [TestCase(0x5802u, 14347, 16)]
        public void AnAttributeCounts_WhenItIsFetched(uint address, int fetch, int x)
        {
            for (int late = 0; late <= 1; late++)
            {
                Ula ula = new Ula(UlaVariant.Ula48K);
                UlaTestBeam.RunThrough(ula, fetch - 1 + late);
                ula.Write(address, 2 << 3);
                UlaTestBeam.FinishFrame(ula);
                Assert.That(UlaTestBeam.Pixel(ula, x, 0), Is.EqualTo(Colour(late == 0 ? 2 : 0)), $"line 0, late {late}");
                Assert.That(UlaTestBeam.Pixel(ula, x, 1), Is.EqualTo(Colour(2)), $"line 1, late {late}");
            }
        }

        /// <summary>
        /// A line of the bitmap that is written after the beam has passed it is seen one frame later.
        /// </summary>
        [Test]
        public void ABitmapByteBehindTheBeam_IsSeenInTheNextFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.Write(0x5800, 7);
            UlaTestBeam.RunThrough(ula, 14338 + 224);
            ula.Write(0x4000, 0xFF);
            UlaTestBeam.FinishFrame(ula);
            Assert.That(UlaTestBeam.Pixel(ula, 0, 0), Is.EqualTo(Colour(0)));
            UlaTestBeam.FinishFrame(ula);
            Assert.That(UlaTestBeam.Pixel(ula, 0, 0), Is.EqualTo(Colour(7)));
        }

        /// <summary>
        /// The screen switch of the 128K in the middle of line 100: the cells fetched before it come from bank 5, the
        /// others from bank 7.
        /// </summary>
        [Test]
        public void TheScreenSwitch_CountsInTheMiddleOfAPicture()
        {
            Ula ula = new Ula(UlaVariant.Ula128K);
            byte[] bank7 = new byte[0x4000];
            ula.ScreenRam.AsSpan(UlaConstants.AttributeOffset, UlaConstants.AttributeBytes).Fill(1 << 3);
            bank7.AsSpan(UlaConstants.AttributeOffset, UlaConstants.AttributeBytes).Fill(2 << 3);

            // The attribute of cell 15 is fetched 3 T-states after the start of group 7.
            UlaTestBeam.RunThrough(ula, 14364 + (100 * 228) + (7 * 8) + 3);
            ula.SetScreenSource(bank7, 0);
            UlaTestBeam.FinishFrame(ula);

            Assert.That(UlaTestBeam.Pixel(ula, 255, 99), Is.EqualTo(Colour(1)), "line above");
            Assert.That(UlaTestBeam.Pixel(ula, 127, 100), Is.EqualTo(Colour(1)), "cell 15");
            Assert.That(UlaTestBeam.Pixel(ula, 128, 100), Is.EqualTo(Colour(2)), "cell 16");
            Assert.That(UlaTestBeam.Pixel(ula, 0, 101), Is.EqualTo(Colour(2)), "line below");
        }

        /// <summary>
        /// One interrupt for each frame, 69888 or 70908 T-states apart, each 32 T-states long.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        /// <param name="frame">
        /// T-states in a frame.
        /// </param>
        [TestCase(UlaVariant.Ula48K, 224 * 312)]
        [TestCase(UlaVariant.Ula128K, 228 * 311)]
        public void TheInterrupt_ComesOnceInAFrame(UlaVariant variant, int frame)
        {
            Ula ula = new Ula(variant);
            int now = 0;
            int raised = 0;
            int ended = 0;
            ula.OnInterruptRaised += () =>
            {
                raised++;
                Assert.That(now, Is.EqualTo(raised * frame));
            };
            ula.OnInterruptEnded += () =>
            {
                ended++;
                Assert.That(now, Is.EqualTo((ended * frame) + 32));
            };
            for (now = 1; now <= (4 * frame) + 40; now++) ula.Tick();
            Assert.That(raised, Is.EqualTo(4));
            Assert.That(ended, Is.EqualTo(4));
        }

        /// <summary>
        /// A call for many clocks does the same as as many calls for one: same picture, same events, same moment.
        /// </summary>
        /// <param name="variant">
        /// Which ULA.
        /// </param>
        [TestCase(UlaVariant.Ula48K)]
        [TestCase(UlaVariant.Ula128K)]
        public void ABatchOfClocks_EqualsSingleClocks(UlaVariant variant)
        {
            Random random = new Random(48);
            Ula single = new Ula(variant);
            Ula batch = new Ula(variant);
            int singleEvents = 0;
            int batchEvents = 0;
            single.OnInterruptRaised += () => singleEvents++;
            single.OnInterruptEnded += () => singleEvents += 1000;
            batch.OnInterruptRaised += () => batchEvents++;
            batch.OnInterruptEnded += () => batchEvents += 1000;

            long done = 0;
            while (done < 5L * single.TStatesPerFrame)
            {
                int clocks = random.Next(0, 400);
                for (int i = 0; i < clocks; i++) single.Tick();
                batch.Clock(new SchedulerTick(0, done, clocks));
                done += clocks;

                uint address = 0x4000 + (uint)random.Next(UlaConstants.DisplayBytes);
                byte value = (byte)random.Next(256);
                single.Write(address, value);
                batch.Write(address, value);
                single.WritePort(0x00FE, value);
                batch.WritePort(0x00FE, value);

                Assert.That(batch.FrameTState, Is.EqualTo(single.FrameTState));
                Assert.That(batch.FloatingBus, Is.EqualTo(single.FloatingBus));
                Assert.That(batchEvents, Is.EqualTo(singleEvents));
                if (!batch.GetDisplayBuffer().AsSpan().SequenceEqual(single.GetDisplayBuffer())) Assert.Fail($"picture at clock {done}");
            }
        }

        /// <summary>
        /// The picture that the host has does not change while the beam draws the next one.
        /// </summary>
        [Test]
        public void TheHostsPicture_StaysStillDuringAFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.SetBorderColour(1);
            UlaTestBeam.FinishFrame(ula);
            uint[] picture = ula.GetDisplayBuffer()!;
            uint[] copy = (uint[])picture.Clone();

            ula.SetBorderColour(2);
            for (int t = 1; t < ula.TStatesPerFrame; t++) ula.Tick();
            Assert.That(ula.GetDisplayBuffer(), Is.SameAs(picture));
            Assert.That(picture.AsSpan().SequenceEqual(copy), Is.True);

            ula.Tick();
            Assert.That(UlaTestBeam.Pixel(ula, -1, -1), Is.EqualTo(Colour(2)));
        }

        /// <summary>
        /// Ten frames with writes to the port and to the picture memory take no memory from the host.
        /// </summary>
        [Test]
        public void Running_AllocatesNothing()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            RunWithWrites(ula, 2);
            long before = GC.GetAllocatedBytesForCurrentThread();
            RunWithWrites(ula, 10);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }

        private static void RunWithWrites(Ula ula, int frames)
        {
            int end = frames * ula.TStatesPerFrame;
            for (int t = 0; t < end; t++)
            {
                ula.Tick();
                if (t % 97 != 0) continue;
                ula.WritePort(0x00FE, (byte)t);
                ula.Write(0x4000 + ((uint)t % UlaConstants.DisplayBytes), (byte)(t >> 3));
            }
        }

        /// <summary>
        /// A reset in the middle of a frame gives a black picture and a new frame of full length.
        /// </summary>
        [Test]
        public void AReset_StartsANewFrame()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.SetBorderColour(5);
            UlaTestBeam.FinishFrame(ula);
            UlaTestBeam.RunThrough(ula, 30_000);
            ula.Reset();
            Assert.That(UlaTestBeam.Pixel(ula, -1, -1), Is.EqualTo(Colour(0)));
            Assert.That(ula.FrameTState, Is.Zero);

            int raised = 0;
            ula.OnInterruptRaised += () => raised++;
            for (int t = 1; t < ula.TStatesPerFrame; t++) ula.Tick();
            Assert.That(raised, Is.Zero);
            ula.Tick();
            Assert.That(raised, Is.EqualTo(1));
        }

        /// <summary>
        /// A reset while the INT line is low lets go of it.
        /// </summary>
        [Test]
        public void AReset_EndsTheInterrupt()
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            int ended = 0;
            ula.OnInterruptEnded += () => ended++;
            UlaTestBeam.FinishFrame(ula);
            ula.Reset();
            Assert.That(ended, Is.EqualTo(1));
            for (int t = 0; t < 100; t++) ula.Tick();
            Assert.That(ended, Is.EqualTo(1));
        }

        /// <summary>
        /// Every border width up to the 48 pixels of the chip is filled to its edges.
        /// </summary>
        /// <param name="border">
        /// Border in pixels.
        /// </param>
        [TestCase(0)]
        [TestCase(3)]
        [TestCase(8)]
        [TestCase(48)]
        public void EveryBorderWidth_IsFilled(int border)
        {
            Ula ula = new Ula(UlaVariant.Ula128K, border: border);
            ula.SetBorderColour(6);
            ula.ScreenRam.AsSpan(UlaConstants.AttributeOffset, UlaConstants.AttributeBytes).Fill(6 << 3);
            UlaTestBeam.FinishFrame(ula);
            Assert.That(ula.GetDisplayBuffer(), Has.Length.EqualTo((256 + (border * 2)) * (192 + (border * 2))));
            Assert.That(ula.GetDisplayBuffer().AsSpan().IndexOfAnyExcept(Colour(6)), Is.EqualTo(-1));
        }

        /// <summary>
        /// The chip makes no border wider than 48 pixels.
        /// </summary>
        /// <param name="border">
        /// Border in pixels.
        /// </param>
        [TestCase(-1)]
        [TestCase(49)]
        public void ABorderTheChipDoesNotMake_IsRefused(int border)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new Ula(UlaVariant.Ula48K, border: border));
        }

        /// <summary>
        /// Bit 6 of port $FE with no tape follows bit 4 of the last write, whatever bit 3 is: the table for Issue 3 in the
        /// FAQ, "Port 0xfe".
        /// </summary>
        /// <param name="written">
        /// Value written.
        /// </param>
        /// <param name="expected">
        /// Value read.
        /// </param>
        [TestCase(0x18, 0xFF)]
        [TestCase(0x10, 0xFF)]
        [TestCase(0x08, 0xBF)]
        [TestCase(0x00, 0xBF)]
        public void WithoutATape_Bit6FollowsTheLoudspeakerBit(byte written, byte expected)
        {
            Ula ula = new Ula(UlaVariant.Ula48K);
            ula.WritePort(0x00FE, written);
            Assert.That(ula.ReadPort(0x00FE), Is.EqualTo(expected));
            Assert.That(ula.PeekPort(0x00FE), Is.EqualTo(expected));
        }
    }
}
