//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// The standard screen of the SPARCstation 10 and 20: a TurboGX+ card (Sun 501-2253) in SBus slot 0,
    /// in place of the cgfourteen of the real boards, which is not built.
    /// </summary>
    [TestFixture]
    public class Sun4mScreenCardTests
    {
        private const string CardProm = "sunw,501-2253.bin";
        private const int SbusSpace = 0xE;
        private const uint FhcId = 0x0030_0000u;

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void TheCard_IsTheStandardScreen_AndEmptyTakesItOut(string model)
        {
            using Sun4mMediaFolder media = MadeUpMedia(withCardProm: true);
            Sun4mMachine machine = Build(model, media);

            Assert.That(machine.Display, Is.InstanceOf<SunCgSix>());
            Assert.That(machine.MissingScreenRom, Is.Null);
            Assert.That(Bus(machine).ReadPhysical32(0, SbusSpace), Is.EqualTo(0xFD03_CB96u), "the card's own PROM");
            Assert.That(Bus(machine).ReadPhysical32(FhcId, SbusSpace) >> 24, Is.EqualTo(0x61u), "FHC FBID");

            machine.ConfigureFromArgs(new[] { "--slot0=empty" });
            Assert.That(machine.Display, Is.Not.InstanceOf<SunCgSix>());
            Assert.Throws<NotSupportedException>(() => Bus(machine).ReadPhysical32(0, SbusSpace), "nothing answers in an empty slot");
            Assert.Throws<NotSupportedException>(() => Bus(machine).ReadPhysical32(FhcId, SbusSpace));

            machine.ConfigureFromArgs(new[] { "--slot0=turbogx+" });
            Assert.That(machine.Display, Is.InstanceOf<SunCgSix>());
            Assert.That(Bus(machine).ReadPhysical32(0, SbusSpace), Is.EqualTo(0xFD03_CB96u));
            Assert.That(Bus(machine).ReadPhysical32(FhcId, SbusSpace) >> 24, Is.EqualTo(0x61u));

            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--slot0=cgfourteen" }));
        }

        [TestCase("ss10")]
        [TestCase("ss20")]
        public void WithoutTheCardsRom_TheMachineSaysSo_AndOnlyWhileTheCardIsIn(string model)
        {
            using Sun4mMediaFolder media = MadeUpMedia(withCardProm: false);
            Sun4mMachine machine = Build(model, media);

            Assert.That(machine.MissingScreenRom, Does.Contain(CardProm));
            Assert.That(machine.HasMissingRequiredRoms, Is.False, "the machine still starts, on ttya");

            machine.ConfigureFromArgs(new[] { "--slot0=empty" });
            Assert.That(machine.MissingScreenRom, Is.Null);
        }

        /// <summary>
        /// A new SPARCstation 10 and 20 show their boot PROM's picture: it finds the card, runs the card's
        /// FCode and puts its console there. After L1-A, "ttya output" typed on the Sun keyboard sends the
        /// next ok to ttya, which proves that the prompt on the screen took what was typed.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <param name="prom">Its boot PROM.</param>
        [TestCase("ss10", "ss10_v2.25_rom")]
        [TestCase("ss20", "ss20_v2.25_rom")]
        public void ANewMachine_ShowsThePromsPicture(string model, string prom)
        {
            using Sun4mMediaFolder media = new Sun4mMediaFolder(prom, CardProm);
            Sun4mMachine machine = Build(model, media);
            StringBuilder ttya = new StringBuilder();
            machine.SccConsole.OnChannelATransmit += b => ttya.Append((char)b);

            RunSeconds(machine, 60);
            machine.KeyDown(HostKey.F11);
            RunSeconds(machine, 0.1);
            machine.KeyDown(HostKey.A);
            RunSeconds(machine, 0.1);
            machine.KeyUp(HostKey.A);
            machine.KeyUp(HostKey.F11);
            RunSeconds(machine, 2);
            FrameProof.AssertShowsSomething(machine.Display, model + "-turbogxplus-ok", 0.01, screenshot: model + "-turbogxplus-ok");

            ttya.Clear();
            const string Typed = "ttya output\r";
            for (int i = 0; i < Typed.Length; i++)
            {
                machine.TextInput(Typed[i]);
                RunSeconds(machine, 0.1);
            }
            RunSeconds(machine, 1);
            Assert.That(ttya.ToString(), Does.Contain("ok"), "ttya after the typed line");
        }

        [Test]
        public void ANewMachine_HoldsTheCardsItsSettingsShow()
        {
            using Sun4mMediaFolder media = MadeUpMedia(withCardProm: true);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4mLxMachine(), 0, 1);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4mSS4Machine(), 0);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4mSs5Machine(), 1, 2, 3);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4mSS10Machine(media.Path), 0, 1, 2, 3);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4mSS20Machine(media.Path), 0, 1, 2, 3);
        }

        /// <summary>
        /// Several screens at once: the boot PROM writes on the one the machine calls its first, and on
        /// no other.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <param name="prom">Its boot PROM.</param>
        /// <param name="cards">The slot options.</param>
        /// <param name="first">The name of the first screen.</param>
        [TestCase("lx", "lx.bin", "--slot0=empty", "GX (on board)")]
        [TestCase("lx", "lx.bin", "--slot1=cgthree", "cgthree (slot 1)")]
        [TestCase("lx", "lx.bin", "--slot0=turbogx+ --slot1=cgthree", "TurboGX+ (slot 0)")]
        [TestCase("ss4", "ss4.bin", "--slot0=cgthree", "cgthree (slot 0)")]
        [TestCase("ss5", "ss5.bin", "--slot3=cgthree", "TurboGX+ (slot 1)")]
        [TestCase("ss5", "ss5.bin", "--slot1=cgthree --slot2=turbogx+", "cgthree (slot 1)")]
        [TestCase("ss10", "ss10_v2.25_rom", "--slot3=cgthree", "TurboGX+ (slot 0)")]
        [TestCase("ss10", "ss10_v2.25_rom", "--slot0=empty --slot1=cgthree --slot2=turbogx+", "cgthree (slot 1)")]
        [TestCase("ss20", "ss20_v2.25_rom", "--slot3=cgthree", "TurboGX+ (slot 0)")]
        [TestCase("ss20", "ss20_v2.25_rom", "--slot0=empty --slot1=cgthree --slot2=turbogx+", "cgthree (slot 1)")]
        [Explicit("Runs the real PROM for a minute of machine time for each case, many minutes together; run by name.")]
        public void WithSeveralScreens_ThePromWritesOnTheFirst(string model, string prom, string cards, string first)
        {
            using Sun4mMediaFolder media = new Sun4mMediaFolder(prom);
            media.Copy("Sun4c", SunSbusScreenSlots.TurboGxPlusPromFile);
            media.Copy("Sun4c", SunSbusScreenSlots.CgThreePromFile);
            MachineBase machine = model switch
            {
                "lx" => new Sun4mLxMachine(),
                "ss4" => new Sun4mSS4Machine(),
                "ss5" => new Sun4mSs5Machine(),
                "ss10" => new Sun4mSS10Machine(media.Path),
                _ => new Sun4mSS20Machine(media.Path),
            };
            if (model is "lx" or "ss4" or "ss5")
            {
                Assert.That(((IDeferredRomMachine)machine).TryLoadRomFromDirectory(media.Path), Is.True);
            }
            ((IConfigurableMachine)machine).ConfigureFromArgs(cards.Split(' '));
            machine.Reset();
            IMultiDisplayMachine screens = (IMultiDisplayMachine)machine;

            RunSeconds(machine, 60);

            StringBuilder lit = new StringBuilder();
            string? drawnOn = null;
            for (int i = 0; i < screens.Displays.Count; i++)
            {
                int dots = SunScreenSlotCheck.DrawnDots(screens.Displays[i]);
                lit.Append(screens.ScreenName(i)).Append(": ").Append(dots).Append(" dots; ");
                if (dots < 5000) continue;
                drawnOn = drawnOn == null ? screens.ScreenName(i) : drawnOn + " and " + screens.ScreenName(i);
            }
            TestContext.Out.WriteLine(lit);
            Assert.That(drawnOn, Is.EqualTo(first), lit.ToString());
            Assert.That(screens.ScreenName(0), Is.EqualTo(first));
            Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(screens.Displays[0]));
        }

        private static Sun4mMachine Build(string model, Sun4mMediaFolder media)
        {
            return model == "ss10" ? new Sun4mSS10Machine(media.Path) : new Sun4mSS20Machine(media.Path);
        }

        private static void RunSeconds(MachineBase machine, double seconds)
        {
            long end = machine.DeviceScheduler!.CurrentTime.Nanoseconds + (long)(seconds * 1e9);
            while (machine.DeviceScheduler.CurrentTime.Nanoseconds < end)
            {
                machine.Run(100_000);
            }
        }

        private static RetroCore.SystemBus.SystemBus Bus(Sun4mMachine machine) => (RetroCore.SystemBus.SystemBus)machine.Bus;

        private static Sun4mMediaFolder MadeUpMedia(bool withCardProm)
        {
            Sun4mMediaFolder media = new Sun4mMediaFolder();
            media.Write("ss10_v2.25_rom", new byte[0x80000]);
            media.Write("ss20_v2.25_rom", new byte[0x80000]);
            if (withCardProm)
            {
                byte[] prom = new byte[SunSbusFramebuffer.TurboGxPlusPromSize];
                // The first four bytes of the real card PROM: FCode start, format, checksum.
                prom[0] = 0xFD;
                prom[1] = 0x03;
                prom[2] = 0xCB;
                prom[3] = 0x96;
                media.Write(CardProm, prom);
            }
            return media;
        }
    }
}
