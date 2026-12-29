//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4c.Tests
{
    /// <summary>
    /// The framebuffer card in SBus slot 1: the <c>display</c> option, the cgsix card layout and the
    /// card's FCode PROM at card offset 0.
    /// </summary>
    /// <remarks>
    /// The cgsix layout comes from the TurboGX+ card PROM's own FCode (Sun 501-2253): RAMDAC at
    /// 0x200000, FHC at 0x300000, frame buffer at 0x800000, the PROM itself at 0 ("/prom 8000").
    /// The card PROM used here is made up; only its size and first bytes matter.
    /// </remarks>
    [TestFixture]
    public class Sun4cDisplayCardTests
    {
        private const uint Slot1 = 0xFA00_0000;
        private const int CardPromSize = 0x8000;
        private const string CardPromFile = "sunw,501-2253.bin";
        private const string CgThreePromFile = "sunw,501-1415.bin";

        // Share of the screen that must differ from the background after an OpenBoot 2.9 boot.
        // The banner, the probe lines and the Sun logo light about 2.8% of 1152x900 (measured
        // 2026-10-29), so 1% fails a black, blank or one-colour screen with room to spare.
        private const double BannerShare = 0.01;

        // Instructions run after typing at the ok prompt; the keyboard queue paces the keys, and
        // the PROM then draws the banner.
        private const int TypedInstructions = 100_000_000;

        // Instructions a key is held: some tenths of a second, as a finger does.
        private const int KeyInstructions = 5_000_000;

        // How long a boot runs, by the RAM the PROM tests. The 16 MB SS1 reaches its boot attempt
        // inside 300 million instructions. A 32 MB model spends about 650 million on the memory test
        // alone (32 one-megabyte calls of about 20 million each, measured 2026-10-29 on the SS2).
        private const int BootInstructions16MB = 300_000_000;
        private const int BootInstructions32MB = 1_500_000_000;

        // New lit frame buffer bytes that typing "banner" must add: the echoed command and the
        // three banner lines, which is far more than a cursor blink or a stray character.
        private const int BannerAgainBytes = 1000;

        // The end of a boot run whose PCs the report samples, and how often.
        private const int PcSampleWindow = 20_000_000;
        private const int PcSampleEvery = 97;

        // A host asks every graphics machine for its display. An exception there ended the whole program.
        [Test]
        public void WithEverySlotEmpty_TheHostGetsNoDisplay_AndNoException()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");
            m.ConfigureFromArgs(new[] { "--slot1=empty" });

            Assert.That(m.Display, Is.Null);
            Assert.That(((IMultiDisplayMachine)m).Displays, Is.Empty);
        }

        [Test]
        public void SlotOption_FitsACgSix_AtTheTurboGxPlusLayout()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");
            Assert.That(m.DisplayChip, Is.InstanceOf<SunCgThree>(), "the SS1+ model's own card");

            m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });

            SunCgSix cg6 = (SunCgSix)m.DisplayChip!;
            Assert.That(m.Display, Is.SameAs(cg6), "the host reads the new card through Display");
            Assert.That(cg6.StartAddress, Is.EqualTo(Slot1 + 0x20_0000u), "RAMDAC at card offset 0x200000 (FCode dac-map)");
            Assert.That(cg6.Vram.StartAddress, Is.EqualTo(Slot1 + 0x80_0000u), "frame buffer at 0x800000 (FCode fb-map)");

            // FHC at 0x300000: FBID 0x61 in the top byte, and the CPU field says SPARC (bit 9 clear).
            uint fhc = Phys(m).ReadPhysical32(Slot1 + 0x30_0000u, (int)Sun4cMemorySpace.OBIO);
            Assert.That(fhc >> 24, Is.EqualTo(0x61u), "FHC FBID");
            Assert.That(fhc & 0x200u, Is.EqualTo(0u), "FHC CPU field: SPARC, not MC68020");
        }

        [Test]
        public void SlotOption_Empty_KeepsTheModelsCard()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");
            object? before = m.DisplayChip;

            m.ConfigureFromArgs(new[] { "--slot1=" });

            Assert.That(m.DisplayChip, Is.SameAs(before));
        }

        [Test]
        public void SlotOption_UnknownCard_Throws()
        {
            Sun4cMachine m = new Sun4cMachine("ss1+");

            Assert.Throws<ArgumentException>(() => m.ConfigureFromArgs(new[] { "--slot1=cgfour" }));
        }

        [Test]
        public void CgThreeProm_FromTheMediaFolder_AnswersAtCardOffset0()
        {
            string root = NewMediaFolder(CardPromSize);
            byte[] prom = new byte[SunSbusFramebuffer.CgThreePromSize];
            prom[0] = 0xFD;
            prom[3] = 0xE6;
            File.WriteAllBytes(Path.Combine(root, "ROMs", CgThreePromFile), prom);
            try
            {
                Sun4cMachine m = new Sun4cMachine("ss1");
                m.TryLoadRomFromDirectory(root);

                Assert.That(Phys(m).ReadPhysical32(Slot1, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFD00_00E6u));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void CardProm_FromTheMediaFolder_AnswersAtCardOffset0_WhicheverComesFirst()
        {
            string root = NewMediaFolder(CardPromSize);
            try
            {
                // Media folder first, then the option fits the cgsix.
                Sun4cMachine first = new Sun4cMachine("ss1+");
                first.TryLoadRomFromDirectory(root);
                first.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
                Assert.That(Phys(first).ReadPhysical32(Slot1, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFD03_CB96u),
                    "FCode header at card offset 0");

                // The option first, then the media folder.
                Sun4cMachine second = new Sun4cMachine("ss1+");
                second.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
                second.TryLoadRomFromDirectory(root);
                Assert.That(Phys(second).ReadPhysical32(Slot1, (int)Sun4cMemorySpace.OBIO), Is.EqualTo(0xFD03_CB96u));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        public void CardProm_OfTheWrongSize_IsRefused()
        {
            string root = NewMediaFolder(CardPromSize / 2);
            try
            {
                Sun4cMachine m = new Sun4cMachine("ss1+");
                m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });

                Assert.Throws<InvalidDataException>(() => m.TryLoadRomFromDirectory(root));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        // The host opens on the text when the card in slot 1 cannot draw, and says which file is missing.
        [Test]
        public void MissingScreenRom_NamesTheFileOfTheFittedCard_WhenItIsNotThere()
        {
            string root = NewMediaFolder(CardPromSize);
            try
            {
                Sun4cMachine m = new Sun4cMachine("ss1+");
                m.TryLoadRomFromDirectory(root);
                Assert.That(m.MissingScreenRom, Does.Contain(CgThreePromFile));

                m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
                Assert.That(m.MissingScreenRom, Is.Null, "the folder has the cgsix PROM");

                Sun4cMachine without = new Sun4cMachine("ss1+");
                without.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
                Assert.That(without.MissingScreenRom, Does.Contain(CardPromFile));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [TestCase("ipc")]
        [TestCase("ipx")]
        public void MissingScreenRom_IsNull_WhenTheBoardHasAScreenOfItsOwn(string configId)
        {
            Assert.That(new Sun4cMachine(configId).MissingScreenRom, Is.Null);
        }

        [Test]
        public void SwappingTheCardBack_TakesTheCardPromOff()
        {
            string root = NewMediaFolder(CardPromSize);
            try
            {
                Sun4cMachine m = new Sun4cMachine("ss1+");
                m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });
                m.TryLoadRomFromDirectory(root);
                File.WriteAllBytes(Path.Combine(root, "ROMs", SunSbusScreenSlots.CgThreePromFile), new byte[SunSbusFramebuffer.CgThreePromSize]);

                m.ConfigureFromArgs(new[] { "--slot1=cgthree" });

                Assert.That(m.DisplayChip, Is.InstanceOf<SunCgThree>());
                Assert.That(m.Display, Is.SameAs(m.DisplayChip));
                Assert.That(Phys(m).ReadPhysical32(Slot1, (int)Sun4cMemorySpace.OBIO), Is.Not.EqualTo(0xFD03_CB96u),
                    "the cgsix card PROM went with the cgsix");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        // VSYNC_ is bit 8 of HCMISC, low during the vertical sync. The registers and their values for
        // 1152x900 are those of SunCgSixTests.Thc_Vsync_IsLowOnLinesTwoToFive_At1152x900.
        [TestCase("ipx", "")]
        [TestCase("ss2", "turbogx+")]
        [TestCase("ss2", "turbogx+ cgthree turbogx+")]
        public void CgSix_VerticalSync_ComesAndGoesWithTheMachinesTime(string configId, string cards)
        {
            Sun4cMachine m = new Sun4cMachine(configId);
            string[] fitted = cards.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < fitted.Length; i++)
            {
                m.ConfigureFromArgs(new[] { "--slot1=" + fitted[i] });
            }

            uint thc = (configId == "ipx" ? 0xFE00_0000u : Slot1) + 0x30_1000u;
            const int Obio = (int)Sun4cMemorySpace.OBIO;
            Phys(m).WritePhysical32(thc + 0x818, Obio, 0x0000_1000);
            Phys(m).WritePhysical32(thc + 0x818, Obio, 0x0000_008F);
            Phys(m).WritePhysical32(thc + 0x80C, Obio, 0x0001_0005);
            Phys(m).WritePhysical32(thc + 0x808, Obio, 0x0015_005D);
            Phys(m).WritePhysical32(thc + 0x810, Obio, 0x0024_03A8);

            // One picture is 15.2 ms; look every 10 microseconds for 16 ms. The sync is 4 lines, 65 microseconds.
            int low = 0;
            int high = 0;
            int clocks = (int)m.Config.CpuClockHz / 100_000;
            for (int i = 0; i < 1600; i++)
            {
                m.DeviceScheduler!.ProcessTicks(clocks);
                if ((Phys(m).ReadPhysical32(thc + 0x818, Obio) & 0x100) == 0) low++; else high++;
            }
            Assert.That(low, Is.InRange(5, 14));
            Assert.That(high, Is.GreaterThan(1500));
        }

        [Test]
        public void Ipx_HasItsGxOnTheBoardAtSlot3_AndSlot1Empty()
        {
            // The IPX boot PROM carries the GX driver (cg6.fth) and drives the THC at slot 3 +
            // 0x301000, so the GX sits on the board at slot 3 with no card PROM, and slot 1 is free.
            const uint Slot3 = 0xFE00_0000;
            string root = NewMediaFolder(CardPromSize);
            try
            {
                Sun4cMachine m = new Sun4cMachine("ipx");
                m.TryLoadRomFromDirectory(root);

                SunCgSix gx = (SunCgSix)m.OnboardDisplayChip!;
                Assert.That(m.DisplayChip, Is.SameAs(gx), "with slot 1 empty the host shows the on-board GX");
                Assert.That(m.Display, Is.SameAs(gx));
                Assert.That(gx.StartAddress, Is.EqualTo(Slot3 + 0x20_0000u), "RAMDAC");
                Assert.That(gx.Vram.StartAddress, Is.EqualTo(Slot3 + 0x80_0000u), "frame buffer");
                Assert.That(Phys(m).ReadPhysical32(Slot3 + 0x30_0000u, (int)Sun4cMemorySpace.OBIO) >> 24, Is.EqualTo(0x61u),
                    "FHC FBID at slot 3 + 0x300000");
                Assert.That(Phys(m).ReadPhysical32(Slot1, (int)Sun4cMemorySpace.OBIO), Is.Not.EqualTo(0xFD03_CB96u),
                    "no card in slot 1, so no card PROM there");
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Test]
        [Explicit("Boots the SS1+ PROM for 300 million instructions (about three minutes); run by name.")]
        public void SS1Plus_WithTheTurboGxPlus_RecognisesTheCard()
        {
            // The SS1+ PROM (ROM Rev. 1.3) reads the card PROM, so the card is no longer an
            // "Unknown device", but stops at FCode token 0xCA (external-token, card offset 0x25C)
            // with "Unimplemented FCode token": this TurboGX+ FCode needs a newer OpenBoot.
            BootReport r = Boot(new Sun4cMachine("ss1+"), "ss1plus", turboGxInSlot1: true, BootInstructions16MB);

            Assert.That(r.Fault, Is.Null, r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Unknown device in Sbus slot#1"), r.Text);
        }

        // The OpenBoot 2.9 PROMs find the card ("Probing ... at 1,0 cgsix"), run its FCode and draw
        // the banner and the Sun logo on it (2026-10-29: about 28,600 frame buffer bytes lit on each).
        // The FCode writes FBC MISC = 0x00229540 only, so this depends on buffer 0 being writable
        // after reset (SunCgSix.ResetFbc says why). On the IPX the PROM also finds its own GX at
        // slot 3, and still writes its console on the slot 1 card.
        [Explicit("Boots each OpenBoot 2.9 PROM to the end of its power-on test (300 million instructions with 16 MB, 1.5 billion with 32 MB; up to ten minutes each); run by name.")]
        [TestCase("ss1")]
        [TestCase("ss2")]
        [TestCase("ipx")]
        public void OpenBoot29_WithTheTurboGxPlus_DrawsOnTheCard(string model)
        {
            Sun4cMachine m = model switch
            {
                "ss1" => new Sun4cSS1Machine(),
                "ipx" => new Sun4cIPXMachine(),
                _ => new Sun4cMachine(),
            };
            BootReport r = Boot(m, model, turboGxInSlot1: true, model == "ss1" ? BootInstructions16MB : BootInstructions32MB);

            Assert.That(r.Fault, Is.Null, r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Unknown device in Sbus slot#1"), r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Level 15 Interrupt"), r.Text);
            // The frame the host shows (the card's own rendering through its colour map), saved as
            // a PNG and measured; it replaces the screenshot the README shows once it passes.
            FrameProof.AssertShowsSomething(m.Display, $"sun4c-{model}-openboot29-turbogxplus", BannerShare,
                screenshot: $"{model}-openboot29-turbogxplus");
        }

        [Test]
        public void ANewMachine_HoldsTheCardsItsSettingsShow()
        {
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4cMachine(), 1, 2, 3);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4cSS1Machine(), 1, 2, 3);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4cSS1PlusMachine(), 1, 2, 3);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4cIPCMachine(), 1, 2);
            SunScreenSlotCheck.TheStandardCardsAreThoseOfTheSettings(new Sun4cIPXMachine(), 1, 2);
        }

        /// <summary>
        /// Several screens at once: the boot PROM writes on the one the machine calls its first, and on
        /// no other.
        /// </summary>
        /// <param name="model">The model.</param>
        /// <param name="cards">The slot options.</param>
        /// <param name="first">The name of the first screen.</param>
        [TestCase("ss1", "--slot2=turbogx+", "cgthree (slot 1)")]
        [TestCase("ss1", "--slot1=empty --slot2=turbogx+ --slot3=cgthree", "TurboGX+ (slot 2)")]
        [TestCase("ss1+", "--slot1=empty --slot2=cgthree --slot3=cgthree", "cgthree (slot 2)")]
        [TestCase("ss2", "--slot2=turbogx+", "cgthree (slot 1)")]
        [TestCase("ss2", "--slot1=empty --slot2=turbogx+ --slot3=cgthree", "TurboGX+ (slot 2)")]
        [TestCase("ipc", "--slot2=cgthree", "cgthree (slot 2)")]
        [TestCase("ipx", "--slot1=cgthree --slot2=turbogx+", "cgthree (slot 1)")]
        [Explicit("Boots each PROM to the end of its power-on test (300 million instructions with 16 MB, 1.5 billion with 32 MB); run by name.")]
        public void WithSeveralScreens_ThePromWritesOnTheFirst(string model, string cards, string first)
        {
            Sun4cMachine m = model switch
            {
                "ss1" => new Sun4cSS1Machine(),
                "ss1+" => new Sun4cSS1PlusMachine(),
                "ipc" => new Sun4cIPCMachine(),
                "ipx" => new Sun4cIPXMachine(),
                _ => new Sun4cMachine(),
            };
            Assert.That(m.TryLoadRomFromDirectory(RetroCorePaths.GetMachineHome("Sun4c")), Is.True);
            m.ConfigureFromArgs(cards.Split(' '));
            m.Reset();
            IMultiDisplayMachine screens = m;

            long left = model is "ss2" or "ipx" ? BootInstructions32MB : BootInstructions16MB;
            while (left > 0)
            {
                left -= m.Run(1_000_000);
            }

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
            Assert.That(m.Display, Is.SameAs(screens.Displays[0]));
        }

        // The model as it is sold here: its own cgthree in slot 1, with the card's own PROM. The boot
        // PROM finds it, runs its FCode and draws the banner on it.
        [Explicit("Boots each PROM to the end of its power-on test (up to ten minutes each); run by name.")]
        [TestCase("ss1", BootInstructions16MB)]
        [TestCase("ss1plus", BootInstructions16MB)]
        [TestCase("ss2", BootInstructions32MB)]
        public void WithItsOwnCgThree_DrawsOnTheCard(string model, int instructions)
        {
            Sun4cMachine m = model switch
            {
                "ss1" => new Sun4cSS1Machine(),
                "ss1plus" => new Sun4cSS1PlusMachine(),
                _ => new Sun4cMachine(),
            };
            Assert.That(m.DisplayChip, Is.InstanceOf<SunCgThree>());
            Assert.That(File.Exists(Path.Combine(RetroCorePaths.GetMachineHome("Sun4c"), "ROMs", CgThreePromFile)), Is.True,
                $"ROM not installed: {CgThreePromFile}. {TestRoms.ClosingSentence}");

            BootReport r = Boot(m, $"{model}-cgthree", turboGxInSlot1: false, instructions);

            Assert.That(r.Fault, Is.Null, r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Unknown device in Sbus slot#1"), r.Text);
            FrameProof.AssertShowsSomething(m.Display, $"sun4c-{model}-cgthree", BannerShare, screenshot: $"{model}-cgthree");
        }

        [Test]
        [Explicit("Boots the IPC PROM for 300 million instructions (about three minutes); run by name.")]
        public void Ipc_WithSlot1Empty_DrawsOnItsOnBoardBwTwo()
        {
            Sun4cMachine m = new Sun4cIPCMachine();
            BootReport r = Boot(m, "ipc-onboard", turboGxInSlot1: false, BootInstructions16MB);

            Assert.That(r.Fault, Is.Null, r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Data Access Exception"), r.Text);
            Assert.That(r.Text, Does.Not.Contain("OBIO 0xF7201000"), "the PROM tests its sound chip");
            Assert.That(m.Display, Is.SameAs(m.OnboardDisplayChip), "with slot 1 empty the host shows the on-board bwtwo");
            FrameProof.AssertShowsSomething(m.Display, "sun4c-ipc-onboard-bwtwo", BannerShare, screenshot: "ipc-onboard-bwtwo");
            Assert.That(r.Text, Does.Not.Contain("OBIO 0xF8C0000"), "the PROM starts from its network chip");

            // Nobody answers on the network, and the PROM's loop (its offset 0x154D4) asks until it has
            // an address, without a limit. L1-A (F11 and A) stops it at its ">" prompt, so no frame
            // goes out any more; "n" and "banner" typed there draw the banner again.
            Assert.That(m.Ethernet.TxFrames, Is.GreaterThan(0L), "the PROM asks for its address");
            m.KeyDown(HostKey.F11);
            for (int i = 0; i < KeyInstructions; i++) m.Step();
            m.KeyDown(HostKey.A);
            for (int i = 0; i < KeyInstructions; i++) m.Step();
            m.KeyUp(HostKey.A);
            m.KeyUp(HostKey.F11);
            long framesAtTheStop = m.Ethernet.TxFrames;
            for (int i = 0; i < TypedInstructions; i++) m.Step();
            Type(m, "n\r");
            Type(m, "banner\r");
            Assert.That(m.Ethernet.TxFrames, Is.EqualTo(framesAtTheStop), "L1-A stops the network start");
            FrameProof.AssertShowsSomething(m.Display, "sun4c-ipc-prompt", BannerShare, screenshot: "ipc-prompt");
        }

        [Test]
        [Explicit("Boots the 32 MB IPX PROM for 1.5 billion instructions (about ten minutes); run by name.")]
        public void Ipx_WithSlot1Empty_DrawsOnItsOnBoardGx()
        {
            Sun4cMachine m = new Sun4cIPXMachine();
            BootReport r = Boot(m, "ipx-onboard", turboGxInSlot1: false, BootInstructions32MB);

            Assert.That(r.Fault, Is.Null, r.Text);
            Assert.That(r.Ttya, Does.Contain("at 3,0  cgsix"), r.Text);
            Assert.That(r.Ttya, Does.Not.Contain("Level 15 Interrupt"), r.Text);
            Assert.That(m.Display, Is.SameAs(m.OnboardDisplayChip), "with slot 1 empty the host shows the on-board GX");
            FrameProof.AssertShowsSomething(m.Display, "sun4c-ipx-openboot29-onboard-gx", BannerShare,
                screenshot: "ipx-openboot29-onboard-gx");

            // Its self-tests passed, so the PROM is starting from the network, where nobody answers.
            // L1-A (F11 and A) stops that, and "n" leaves the short ">" prompt for the "ok" prompt.
            m.KeyDown(HostKey.F11);
            for (int i = 0; i < KeyInstructions; i++) m.Step();
            m.KeyDown(HostKey.A);
            for (int i = 0; i < KeyInstructions; i++) m.Step();
            m.KeyUp(HostKey.A);
            m.KeyUp(HostKey.F11);
            for (int i = 0; i < TypedInstructions; i++) m.Step();
            Type(m, "n\r");

            // The console takes typed input: "banner" and Return on the Sun keyboard, through the
            // same TextInput the host uses, makes the PROM draw its banner again under the first.
            SunCgSix gx = (SunCgSix)m.OnboardDisplayChip!;
            int before = CountLit(gx.Vram);
            Type(m, "banner\r");
            int after = CountLit(gx.Vram);
            TestContext.Out.WriteLine($"typed \"banner\": lit frame buffer bytes {before:N0} -> {after:N0}");
            FrameProof.AssertShowsSomething(m.Display, "sun4c-ipx-openboot29-onboard-gx-typed-banner", BannerShare,
                screenshot: "ipx-openboot29-onboard-gx-typed-banner");
            Assert.That(after - before, Is.GreaterThanOrEqualTo(BannerAgainBytes),
                $"typing \"banner\" drew {after - before} new bytes; the console did not answer");
        }

        // Types a text on the Sun keyboard and runs on until the PROM has answered it. All at once, as a
        // host pastes it: more bytes than the serial chip's receive queue holds, so the keyboard waits.
        private static void Type(Sun4cMachine m, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                m.TextInput(text[i]);
            }
            for (int i = 0; i < TypedInstructions; i++) m.Step();
        }

        // Boots a model from reset, from the real PROMs in the folder the host loads them from (the
        // machine home; docs/PROM-IMAGES.md says where they come from), with the TurboGX+ in slot 1
        // or with the model's own display, and writes what happened to sun4c-TAG-cgsix-boot.txt and
        // the screens to PPM files in the test folder.
        private static BootReport Boot(Sun4cMachine m, string tag, bool turboGxInSlot1, int instructions)
        {
            string root = RetroCorePaths.GetMachineHome("Sun4c");
            if (turboGxInSlot1) m.ConfigureFromArgs(new[] { "--slot1=turbogx+" });

            // The PROMs are not kept in the repository. The model's own boot PROM is asked for
            // through the ROM lookup, which fails the test naming the file and the folder when it
            // is missing. The TurboGX+ card PROM is not a ROM slot of the machine (the machine
            // boots without it and only warns), so it is checked here by its full path.
            TestRoms.Require(m.GetType());
            if (turboGxInSlot1)
            {
                string cardProm = Path.Combine(root, "ROMs", CardPromFile);
                Assert.That(File.Exists(cardProm), Is.True,
                    $"ROM not installed. The TurboGX+ card PROM is not at {cardProm}. {TestRoms.ClosingSentence}");
            }
            Assert.That(m.TryLoadRomFromDirectory(root), Is.True,
                $"the ROM lookup found the {tag} PROM, but the machine's own loader did not find it under {root}");
            m.Reset();

            StringBuilder ttya = new StringBuilder();
            m.SccConsole.OnChannelATransmit += b => ttya.Append(b >= 0x20 && b < 0x7F ? ((char)b).ToString() : b == 0x0A ? "\n" : "");

            int Instructions = instructions;
            Exception? fault = null;
            int executed = 0;

            // The last card register accesses (slot 1 below the frame buffer; the card PROM is fast
            // memory and does not show here), with the instruction count and PC of each.
            const int AccessesKept = 300;
            string[] accesses = new string[AccessesKept];
            int accessCount = 0;
            SystemBus.MemoryMapper obio = Phys(m).GetSpaceMapper((int)Sun4cMemorySpace.OBIO);
            obio.DebuggingEnabled = true;
            bool sampling = false;
            int kbdSccReads = 0;
            long fbWrites = 0;
            int fbFirst = -1, fbLast = -1;
            obio.MemoryAccessed += (address, value, isWrite) =>
            {
                if (address >= Slot1 + 0x80_0000u && address < Slot1 + 0x90_0000u)
                {
                    if (!isWrite) return;
                    fbWrites++;
                    if (fbFirst < 0) fbFirst = executed;
                    fbLast = executed;
                    return;
                }
                // Keyboard SCC (SCC0, 0xF0000000) reads in the sampled window.
                if (sampling && !isWrite && address >= 0xF000_0000u && address < 0xF000_0008u) kbdSccReads++;
                if (address < Slot1 || address >= Slot1 + 0x80_0000u) return;
                accesses[accessCount % AccessesKept] =
                    $"  #{executed:N0}  PC 0x{m.Sparc.State.PC:X8}  {(isWrite ? "write" : "read ")} card+0x{address - Slot1:X6} = 0x{value:X2}";
                accessCount++;
            };
            // The last OBIO accesses nobody answered (they time out), recorded in front of the
            // machine's own handler, which still runs.
            System.Collections.Generic.Dictionary<uint, int> pcSamples = new System.Collections.Generic.Dictionary<uint, int>();
            System.Collections.Generic.Dictionary<uint, int> ipSamples = new System.Collections.Generic.Dictionary<uint, int>();
            int[] trapsByType = new int[256];
            const int UnmappedKept = 40;
            string[] unmapped = new string[UnmappedKept];
            int unmappedCount = 0;
            RetroCore.SystemBus.UnmappedAccessCallback? machineHandler = Phys(m).GetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.OBIO);
            Phys(m).SetSpaceUnmappedAccessHandler((int)Sun4cMemorySpace.OBIO, (physicalAddress, space, isRead) =>
            {
                unmapped[unmappedCount % UnmappedKept] =
                    $"  #{executed:N0}  PC 0x{m.Sparc.State.PC:X8}  {(isRead ? "read " : "write")} OBIO 0x{physicalAddress:X8}";
                unmappedCount++;
                machineHandler?.Invoke(physicalAddress, space, isRead);
            });
            try
            {
                for (; executed < Instructions - PcSampleWindow; executed++) m.Step();
                // Where the PROM spends the end of the run: the PC every PcSampleEvery instructions.
                // Also: the Forth instruction pointer (%g5, which the PROM's NEXT at 0xFFEF0018
                // fetches tokens through), and every entry into the trap table by trap type.
                sampling = true;
                uint trapPage = m.Sparc.State.TBR & 0xFFFF_F000u;
                for (; executed < Instructions; executed++)
                {
                    m.Step();
                    uint pc = m.Sparc.State.PC;
                    if ((pc & 0xFFFF_F000u) == trapPage && (pc & 0xFu) == 0)
                    {
                        trapsByType[(pc >> 4) & 0xFF]++;
                    }
                    if (executed % PcSampleEvery == 0)
                    {
                        pcSamples[pc] = pcSamples.TryGetValue(pc, out int n) ? n + 1 : 1;
                        uint ip = m.Sparc.Registers.G5;
                        ipSamples[ip] = ipSamples.TryGetValue(ip, out int k) ? k + 1 : 1;
                    }
                }
            }
            catch (Exception e)
            {
                fault = e;
            }

            // DisplayChip is the slot 1 card when one is fitted, else the on-board GX; the on-board
            // GX is reported on its own line only when it is not the one already counted.
            SunCgSix? onboard = m.OnboardDisplayChip as SunCgSix;
            if (ReferenceEquals(onboard, m.DisplayChip)) onboard = null;
            bool videoEnabled = m.DisplayChip switch
            {
                SunCgThree cgThree => cgThree.VideoEnabled,
                SunBwTwo bwTwo => bwTwo.VideoEnabled,
                _ => ((SunCgSix)m.DisplayChip!).IsVideoEnabled,
            };
            int lit = CountLit(VideoMemory(m));
            int onboardLit = onboard != null ? CountLit(onboard.Vram) : 0;
            string text = $"{tag}: executed {executed:N0}\nfault: {(fault == null ? "none" : fault.GetType().Name + ": " + fault.Message)}\n"
                          + $"PC 0x{m.Sparc.State.PC:X8}\nnon-zero frame buffer bytes: {lit:N0}\nvideo enabled: {videoEnabled}\n"
                          + (onboard != null ? $"on-board GX (slot 3): non-zero frame buffer bytes {onboardLit:N0}, video enabled {onboard.IsVideoEnabled}\n" : "")
                          + $"ttya:\n{ttya}\n";
            StringBuilder tail = new StringBuilder();
            int firstKept = accessCount > AccessesKept ? accessCount - AccessesKept : 0;
            for (int i = firstKept; i < accessCount; i++) tail.AppendLine(accesses[i % AccessesKept]);
            text += $"\nframe buffer byte writes: {fbWrites:N0} (first at #{fbFirst:N0}, last at #{fbLast:N0})\n";
            text += $"\nlast card register accesses ({accessCount:N0} in all):\n{tail}";
            StringBuilder timeouts = new StringBuilder();
            int firstTimeout = unmappedCount > UnmappedKept ? unmappedCount - UnmappedKept : 0;
            for (int i = firstTimeout; i < unmappedCount; i++) timeouts.AppendLine(unmapped[i % UnmappedKept]);
            text += $"\nlast OBIO accesses nobody answered ({unmappedCount:N0} in all):\n{timeouts}";
            text += $"\nPSR 0x{m.Sparc.State.PSR:X8} (PIL {(m.Sparc.State.PSR >> 8) & 0xF}, ET {(m.Sparc.State.PSR >> 5) & 1}), TBR 0x{m.Sparc.State.TBR:X8}\n";
            text += $"PCs over the last {PcSampleWindow:N0} instructions (every {PcSampleEvery}th), most first:\n";
            uint[] pcs = new uint[pcSamples.Count];
            int[] counts = new int[pcSamples.Count];
            pcSamples.Keys.CopyTo(pcs, 0);
            pcSamples.Values.CopyTo(counts, 0);
            Array.Sort(counts, pcs);
            for (int i = pcs.Length - 1; i >= 0 && i >= pcs.Length - 20; i--) text += $"  0x{pcs[i]:X8}  {counts[i]}\n";

            Sun4cCounterTimer ct = m.CounterTimer;
            uint Peek32(uint a) => (uint)(ct.PeekByte(a) << 24 | ct.PeekByte(a + 1) << 16 | ct.PeekByte(a + 2) << 8 | ct.PeekByte(a + 3));
            text += $"interrupt register 0x{m.InterruptRegister.Register:X2}, highest IPL {m.InterruptRegister.HighestIpl}, "
                    + $"level 14 line {ct.Level14Asserted}, level 10 line {ct.Level10Asserted}, "
                    + $"CPU PendingInterruptLevel {m.Sparc.PendingInterruptLevel}\n"
                    + $"counter 0 0x{Peek32(0xF300_0000):X8} limit 0 0x{Peek32(0xF300_0004):X8} counter 1 0x{Peek32(0xF300_0008):X8} limit 1 0x{Peek32(0xF300_000C):X8}\n";
            text += $"\nkeyboard SCC reads in that window: {kbdSccReads:N0}\ntrap table entries in that window by type:";
            for (int tt = 0; tt < 256; tt++) if (trapsByType[tt] != 0) text += $" 0x{tt:X2}x{trapsByType[tt]}";
            text += $"\nForth IP (%g5) over that window, most first:\n";
            uint[] ips = new uint[ipSamples.Count];
            int[] ipCounts = new int[ipSamples.Count];
            ipSamples.Keys.CopyTo(ips, 0);
            ipSamples.Values.CopyTo(ipCounts, 0);
            Array.Sort(ipCounts, ips);
            for (int i = ips.Length - 1; i >= 0 && i >= ips.Length - 25; i--) text += $"  0x{ips[i]:X8}  {ipCounts[i]}\n";

            // Where each of the busiest IPs really is (MMU translation) and the bytes around it,
            // so the Forth word can be named from its header rather than from a guessed mapping.
            text += "\nbytes around the busiest IPs (0x60 before, 0x20 after):\n";
            System.Collections.Generic.HashSet<uint> shown = new System.Collections.Generic.HashSet<uint>();
            for (int i = ips.Length - 1; i >= 0 && i >= ips.Length - 25; i--)
            {
                uint around = ips[i] & ~0x3Fu;
                if (!shown.Add(around)) continue;
                uint from = around - 0x60;
                bool ok = m.MmuChip.TranslateAtContext(from, RetroCore.Abstractions.Cpu.AccessKind.Read, 0x0B, -1,
                    out uint fromPa, out int fromSpace, out _);
                text += $"  IP 0x{ips[i]:X8}: VA 0x{from:X8} -> {(ok ? $"space {fromSpace} PA 0x{fromPa:X8}" : "no translation")}\n";
                if (!ok) continue;
                for (uint row = 0; row < 0xC0; row += 16)
                {
                    StringBuilder hex = new StringBuilder();
                    StringBuilder chars = new StringBuilder();
                    for (uint b = 0; b < 16; b++)
                    {
                        byte v = Phys(m).ReadPhysical(fromPa + row + b, fromSpace);
                        hex.Append($"{v:X2} ");
                        chars.Append(v >= 0x20 && v < 0x7F ? (char)v : '.');
                    }
                    text += $"    0x{from + row:X8}  {hex}{chars}\n";
                }
            }

            // The code around the three busiest PCs, read through the MMU in the current context.
            text += "\ncode around the busiest PCs:\n";
            for (int i = pcs.Length - 1; i >= 0 && i >= pcs.Length - 3; i--)
            {
                uint from = (pcs[i] & ~3u) - 0x20;
                for (uint va = from; va < from + 0x60; va += 4)
                {
                    if (!m.MmuChip.TranslateAtContext(va, RetroCore.Abstractions.Cpu.AccessKind.InstructionFetch, 0x09, -1,
                            out uint pa, out int space, out _))
                    {
                        text += $"  0x{va:X8}  (no translation)\n";
                        continue;
                    }
                    uint word = Phys(m).ReadPhysical32(pa, space);
                    text += $"  0x{va:X8}  {word:X8}  {RetroCore.CPU.SPARC.InstructionFormatter.Disassemble(va, word)}\n";
                }
                text += "\n";
            }
            obio.DebuggingEnabled = false;
            File.WriteAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, $"sun4c-{tag}-cgsix-boot.txt"), text);

            TestContext.Out.WriteLine(text);
            return new BootReport(text, ttya.ToString(), fault, lit, onboardLit);
        }

        // Frame buffer bytes that are not zero, over the visible 1152x900.
        private static int CountLit(IMemoryDevice videoMemory)
        {
            int lit = 0;
            uint size = Math.Min(1152 * 900, videoMemory.Size);
            for (uint i = 0; i < size; i++)
            {
                if (videoMemory.ReadByte(videoMemory.StartAddress + i) != 0) lit++;
            }
            return lit;
        }

        private static IMemoryDevice VideoMemory(Sun4cMachine m)
        {
            return m.DisplayChip switch
            {
                SunCgThree cgThree => cgThree.Vram,
                SunBwTwo bwTwo => bwTwo.Vram,
                _ => ((SunCgSix)m.DisplayChip!).Vram,
            };
        }

        private static SystemBus.SystemBus Phys(Sun4cMachine m) => (SystemBus.SystemBus)m.Bus;

        // A media folder with a ROMs folder holding a made-up cgsix card PROM of the given size.
        private static string NewMediaFolder(int cardPromSize)
        {
            string root = Path.Combine(Path.GetTempPath(), "sun4c-card-" + Guid.NewGuid().ToString("N"));
            string roms = Path.Combine(root, "ROMs");
            Directory.CreateDirectory(roms);
            byte[] prom = new byte[cardPromSize];
            prom[0] = 0xFD;
            prom[1] = 0x03;
            prom[2] = 0xCB;
            prom[3] = 0x96;
            File.WriteAllBytes(Path.Combine(roms, CardPromFile), prom);
            return root;
        }

        // What one boot did.
        private sealed class BootReport
        {
            public readonly string Text;
            public readonly string Ttya;
            public readonly Exception? Fault;
            public readonly int LitBytes;
            public readonly int OnboardLitBytes;

            public BootReport(string text, string ttya, Exception? fault, int litBytes, int onboardLitBytes)
            {
                Text = text;
                Ttya = ttya;
                Fault = fault;
                LitBytes = litBytes;
                OnboardLitBytes = onboardLitBytes;
            }
        }
    }
}
