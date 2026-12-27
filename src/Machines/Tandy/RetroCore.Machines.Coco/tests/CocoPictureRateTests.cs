//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Testing;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The American Color Computers make 60 pictures a second.
    /// </summary>
    [TestFixture]
    public sealed class CocoPictureRateTests
    {
        /// <summary>CoCo 2: the MC6847's field of 262 lines, 60.05 a second.</summary>
        [Test]
        public void Coco2_Makes60PicturesASecond()
        {
            TestRoms.Require(typeof(Coco2Machine));
            Coco2Machine machine = new Coco2Machine();
            Assert.That(PictureRateCheck.PicturesPerSecond(machine, machine.Vdg), Is.EqualTo(60.05).Within(0.3));
        }

        /// <summary>CoCo 3: the field sync that BASIC's clock counts comes from the VDG here too.</summary>
        [Test]
        public void Coco3_Has60FieldSyncsASecond()
        {
            TestRoms.Require(typeof(Coco3Machine));
            Coco3Machine machine = new Coco3Machine();
            Assert.That(PictureRateCheck.PicturesPerSecond(machine, machine.Vdg), Is.EqualTo(60.05).Within(0.3));
        }

        /// <summary>
        /// CoCo 3: its own display says when a picture is done, 60 times a second and evenly, in the
        /// CoCo 1 and 2 modes and in the GIME's own. A host that reads the picture in between, which is
        /// when it is drawn, does not make it say so once more.
        /// </summary>
        /// <param name="gimeMode">True for the GIME's own video modes.</param>
        [TestCase(false)]
        [TestCase(true)]
        public void Coco3_DisplaySaysWhenAPictureIsDone(bool gimeMode)
        {
            const int Seconds = 5;
            TestRoms.Require(typeof(Coco3Machine));
            Coco3Machine machine = new Coco3Machine();
            machine.Cpu.TurboMode = true;

            // One second for BASIC to start. It chooses the CoCo 2 modes; bit 7 of $FF90 is that choice.
            RunCycles(machine, 1, null);
            if (gimeMode) machine.Bus.WriteMemory(0xFF90, 0x4C);

            IDisplayChip display = machine.GimeVideo;
            int pictures = 0;
            long last = 0;
            long shortest = long.MaxValue;
            long longest = 0;
            display.PictureDone += () =>
            {
                long now = machine.DeviceScheduler!.CurrentTick;
                if (pictures > 0)
                {
                    shortest = Math.Min(shortest, now - last);
                    longest = Math.Max(longest, now - last);
                }
                last = now;
                pictures++;
            };
            RunCycles(machine, Seconds, display);

            Assert.That(pictures, Is.InRange((60 * Seconds) - 1, (60 * Seconds) + 2));
            Assert.That(longest - shortest, Is.LessThan(100), "cycles between the shortest and the longest picture");
            Assert.That(machine.GimeVideo.GetDisplayBuffer(), gimeMode ? Is.Not.SameAs(machine.Vdg.GetDisplayBuffer()) : Is.SameAs(machine.Vdg.GetDisplayBuffer()));
        }

        /// <summary>Runs the machine for some of its seconds.</summary>
        /// <param name="machine">The machine.</param>
        /// <param name="seconds">How long.</param>
        /// <param name="read">A display to read the picture of between two runs, or null.</param>
        private static void RunCycles(Coco3Machine machine, int seconds, IDisplayChip? read)
        {
            long end = machine.Cpu.TotalCycles + ((long)machine.CpuClockHz * seconds);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(1000);
                read?.GetDisplayBuffer();
            }
        }
    }
}
