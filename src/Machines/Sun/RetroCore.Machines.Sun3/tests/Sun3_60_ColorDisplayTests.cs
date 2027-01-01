//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Sun;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun3.Devices;
using RetroCore.Machines.Sun3.Tests.Fixtures;
using NUnit.Framework;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// The two places for a screen on a Sun-3/60: the memory the screens answer at, the EEPROM's console
    /// byte, the screens the host is told to show and, with the real v3.0.1 PROM, what the PROM draws.
    /// </summary>
    [TestFixture]
    public class Sun3_60_ColorDisplayTests
    {
        /// <summary>EEPROM eed_console offset (EE_CONSOLE in Sun3Machine).</summary>
        private const uint EeConsolePa = 0x0004_0000 + 0x01F;

        /// <summary>Enable register NOTBOOT bit: set once the PROM leaves boot mode.</summary>
        private const int NotBoot = 0x80;

        /// <summary>P4 register VIDEO bit (p4reg.h P4_REG_VIDEO).</summary>
        private const int P4Video = 0x20;

        /// <summary>Instruction budget for PROM POST + banner (bwtwo boot test uses 100 M).</summary>
        private const long BootBudget = 100_000_000;

        private static byte ReadEepromConsole(Sun3Machine machine)
            => machine.M68K.State.PhysicalBus!.ReadPhysical(EeConsolePa, Sun3Machine.SpaceObio);

        [Test]
        public void Default_IsBwTwo_DisplayIsTheBwTwo()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");

            Assert.That(machine.Screens.Card, Is.EqualTo(Sun3P4Card.Empty));
            Assert.That(machine.Screens.Screens, Is.EqualTo(new object[] { machine.Screens.BuiltIn }));
            Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Screens.BuiltIn));
            Assert.That(machine.Screens.CgFour, Is.Null, "no colour card is built until one is asked for");
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x00), "EED_CONS_BW");
        }

        [Test]
        public void BuiltInScreenOff_TheCgFourIsTheConsole()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });

            Assert.That(machine.Screens.Card, Is.EqualTo(Sun3P4Card.CgFour));
            Assert.That(machine.Screens.Screens.Count, Is.EqualTo(1));
            Assert.That(machine.Screens.CgFour, Is.Not.Null);
            Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Screens.CgFour),
                "the host must be shown the CG4, not the bwtwo");
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x12), "EED_CONS_COLOR");

            var bus = machine.M68K.State.PhysicalBus!;
            // P4 register of the CG4 at 0xFF300000: type 0x41 (COLOR8P1 | 1152x900).
            Assert.That(bus.ReadPhysical(0xFF30_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0x41));
            // Legacy CG4 region is one 0x700000-byte window from 0xFF200000: holes read 0.
            Assert.That(bus.ReadPhysical(0xFF50_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0x00));
            Assert.That(bus.ReadPhysical(0xFF8F_FFFFu, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0x00));
            // 0xFF000000 is unmapped: the bwtwo is out of the slot, so the PROM's bwtwo probe bus-errors.
            Assert.That(() => bus.ReadPhysical(0xFF00_0000u, Sun3Machine.SpaceObmem), Throws.Exception,
                "PA 0xFF000000 must bus-error with the CG4 installed");
            Assert.That(machine.Screens.BuiltIn.IsEnabled, Is.False);
        }

        [Test]
        public void CgSix_PutsCgSixAtTheP4Base()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgsix" });

            Assert.That(machine.Screens.Card, Is.EqualTo(Sun3P4Card.CgSix));
            Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Screens.CgSix));
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x20), "EED_CONS_P4");

            var bus = machine.M68K.State.PhysicalBus!;
            // FHC at base + 0x300000: FBID byte 0x61 (FASTCOLOR | 1152x900).
            Assert.That(bus.ReadPhysical(0xFF30_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0x61));
            // The holes between the registers read 0xFF; below the card there is nothing.
            Assert.That(bus.ReadPhysical(0xFF50_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0xFF));
            Assert.That(() => bus.ReadPhysical(0xFF00_0000u, Sun3Machine.SpaceObmem), Throws.Exception);
        }

        /// <summary>
        /// The built-in screen and a card together: each has its own memory and its own tab, the PROM's
        /// console stays on the built-in one, and the P4 register is that of the card.
        /// </summary>
        [TestCase("cgfour", 0x41, "CG4 (P4)")]
        [TestCase("cgsix", 0x61, "CG6 (P4)")]
        [TestCase("cgeight", 0x45, "CG8 (P4)")]
        public void BuiltInScreenAndCard_StandSideBySide(string card, int type, string name)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--p4=" + card });

            IMultiDisplayMachine screens = machine;
            Assert.That(screens.Displays.Count, Is.EqualTo(2));
            Assert.That(screens.Displays[0], Is.SameAs(machine.Screens.BuiltIn));
            Assert.That(screens.ScreenName(0), Is.EqualTo("Built-in screen"));
            Assert.That(screens.ScreenName(1), Is.EqualTo(name));
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x00), "EED_CONS_BW");

            var bus = machine.M68K.State.PhysicalBus!;
            bus.WritePhysical(0xFF00_0000u, Sun3Machine.SpaceObmem, 0xA5);
            bus.WritePhysical(0xFF80_0000u, Sun3Machine.SpaceObmem, 0x3C);
            Assert.That(bus.ReadPhysical(0xFF00_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0xA5));
            Assert.That(bus.ReadPhysical(0xFF80_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)0x3C));
            Assert.That(bus.ReadPhysical(0xFF30_0000u, Sun3Machine.SpaceObmem), Is.EqualTo((byte)type));
        }

        /// <summary>
        /// The console byte that software set stays while its screen is there, and comes back with it.
        /// </summary>
        [Test]
        public void TheConsoleSoftwareChose_IsKeptWhileItsScreenIsThere()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--p4=cgfour" });
            machine.M68K.State.PhysicalBus!.WritePhysical(EeConsolePa, Sun3Machine.SpaceObio, 0x12);

            machine.Reset();
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x12), "the CG4 is there");
            machine.ConfigureFromArgs(new[] { "--p4=empty" });
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x00), "only the built-in screen is there");
            machine.Reset();
            machine.ConfigureFromArgs(new[] { "--p4=cgfour" });
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x12), "the CG4 is back");
        }

        [TestCase("--screen=both")]
        [TestCase("--p4=cgtwo")]
        public void AnUnknownValue_IsRefused(string argument)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            Assert.That(() => machine.ConfigureFromArgs(new[] { argument }), Throws.ArgumentException);
            Assert.That(machine.Screens.Screens.Count, Is.EqualTo(1));
        }

        /// <summary>
        /// The option of older versions is not read: the machine keeps its standard screen.
        /// </summary>
        [Test]
        public void TheOldDisplayOption_IsNotRead()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--display=cgsix" });
            Assert.That(machine.Screens.Screens, Is.EqualTo(new object[] { machine.Screens.BuiltIn }));
        }

        /// <summary>
        /// Without any screen the host is told so, and the console is serial port A.
        /// </summary>
        [Test]
        public void NoScreenAtAll_TheConsoleIsSerialPortA()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off" });
            Assert.That(machine.HasScreen, Is.False);
            Assert.That(((IGraphicsMachine)machine).Display, Is.Null);
            Assert.That(ReadEepromConsole(machine), Is.EqualTo((byte)0x10), "EED_CONS_TTYA");
        }

        // The CPU sees one video interrupt; that of one screen must not end with the other's.
        [Test]
        public void TheVideoInterrupt_IsSharedByTheScreens()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--p4=cgfour" });
            var bus = machine.M68K.State.PhysicalBus!;
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB);
            bus.WritePhysical(0xFF30_0003u, Sun3Machine.SpaceObmem, 0x22);   // video and interrupt on
            machine.Screens.CgFour!.Tick();
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplVideo));
            machine.Screens.BuiltIn.Tick();
            bus.WritePhysical(0xFF30_0003u, Sun3Machine.SpaceObmem, 0x26);
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplVideo), "the built-in screen still asks");

            // That one ends when EN.INT4 is turned off (Architecture Manual 2.0, interrupt register).
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB);
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(0));

            machine.Screens.CgFour!.Tick();
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplVideo));
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB);
            machine.InterruptRegister.WriteByte(Sun3InterruptRegister.OBIO_BASE, Sun3InterruptRegister.IREG_INTS_ENAB | Sun3InterruptRegister.IREG_VIDEO_ENAB);
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(Sun3InterruptRegister.IplVideo), "the card still asks");
            bus.WritePhysical(0xFF30_0003u, Sun3Machine.SpaceObmem, 0x26);
            Assert.That(machine.InterruptRegister.LastIplDriven, Is.EqualTo(0));
        }

        [Test]
        public void EveryScreenValue_HasAPlainDescription()
        {
            // The settings window shows these under each value; nobody who has not owned a Sun can
            // choose from a bare "cgsix".
            IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(typeof(Sun3Machine));
            int found = 0;
            for (int i = 0; i < options.Count; i++)
            {
                MachineOptionDescriptor option = options[i];
                Assert.That(option.Name, Is.Not.EqualTo("display"));
                if (option.Name != Sun3Screens.BuiltInOption && option.Name != Sun3Screens.CardOption) continue;
                found++;
                Assert.That(option.Values, Does.Contain(option.Default));
                for (int v = 0; v < option.Values.Count; v++)
                {
                    Assert.That(option.ValueDescriptions[v], Is.Not.Empty, option.Name + "=" + option.Values[v]);
                }
            }
            Assert.That(found, Is.EqualTo(2));
        }

        [Test]
        public void ColorThenBw_PutsTheBwTwoBack()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });
            machine.ConfigureFromArgs(new[] { "--screen=on", "--p4=empty" });

            Assert.That(machine.Screens.Card, Is.EqualTo(Sun3P4Card.Empty));
            Assert.That(((IGraphicsMachine)machine).Display, Is.SameAs(machine.Screens.BuiltIn));
            Assert.That(machine.Screens.CgFour!.IsEnabled, Is.False);
            var bus = machine.M68K.State.PhysicalBus!;
            Assert.That(() => bus.ReadPhysical(0xFF30_0000u, Sun3Machine.SpaceObmem), Throws.Exception,
                "with the bwtwo back, 0xFF300000 (the P4 slot register) is not decoded");
        }

        /// <summary>
        /// Cold boot the v3.0.1 PROM with only a CG4. The PROM must leave boot
        /// mode, find the CG4 through its P4 register, program the Bt458, switch the
        /// card's own video on (P4 register VIDEO bit) and draw the banner text into
        /// the overlay plane with the enable plane set, so the host is shown a
        /// screen with text on a background.
        /// </summary>
        /// <remarks>
        /// The System Enable register ends at 0xA0, not the 0xA8 of a bwtwo boot:
        /// measured, the PROM does not set the Enable VIDEO bit with a CG4 (that bit
        /// drives the on-board bwtwo video); the CG4 is switched on through its P4
        /// register instead (control byte 0x28 measured).
        ///
        /// Colours: the PROM's own Bt458 writes (read mask 0xFF, command 0x73,
        /// overlay colours 0 yellow, 1 white, 2 cyan, 3 black; the palette RAM
        /// gets only the ramp R = i, G = i + 0x55, B = i + 0xAA) and its planes
        /// (every enable bit set, colour plane all zero, text and the Sun logo as
        /// overlay-plane 1 bits) give black text on white through the Bt458
        /// select with the enable plane on OL0 and the overlay plane on OL1.
        /// The logo is the 64x64 original Sun logo, drawn at (64, 122) in the
        /// overlay plane, so on this PROM it is BLACK like the text: no palette
        /// entry or overlay colour the PROM writes holds Sun Blue (0x6441B4),
        /// which the OpenBoot PROMs of later machines use for the logo.
        /// </remarks>
        [Test]
        [Timeout(180000)]
        public void Sun3_60_Prom_Color_PaintsTheCgFour()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgfour" });

            long retired = RunUntilBooted(machine);
            SunCgFourCounts counts = CountCgFour(machine);
            WriteScreen(machine, "Sun3_60_color_cg4.png");

            TestContext.Out.WriteLine("instructions      : " + retired.ToString("N0"));
            TestContext.Out.WriteLine("Enable register   : 0x" + machine.EnableRegister.Register.ToString("X2"));
            TestContext.Out.WriteLine("PC                : 0x" + machine.M68K.State.PC.ToString("X8"));
            TestContext.Out.WriteLine("P4 control byte   : 0x" + machine.Screens.CgFour!.P4ControlByte.ToString("X2"));
            TestContext.Out.WriteLine("overlay non-zero  : " + counts.Overlay.ToString("N0"));
            TestContext.Out.WriteLine("enable non-zero   : " + counts.Enable.ToString("N0"));
            TestContext.Out.WriteLine("color non-zero    : " + counts.Color.ToString("N0"));
            TestContext.Out.WriteLine("screen colours    : " + counts.DistinctPixels);

            Assert.That(machine.M68K.State.HaltedFlag, Is.EqualTo(0), "CPU must not double-fault");
            Assert.That(machine.EnableRegister.Register & NotBoot, Is.EqualTo(NotBoot),
                "PROM must leave boot mode inside the budget");
            Assert.That(machine.Screens.CgFour.P4ControlByte & P4Video, Is.EqualTo(P4Video),
                "PROM must leave the CG4 video on");
            Assert.That(counts.Overlay, Is.GreaterThan(0), "the PROM must draw text into the CG4 overlay plane");
            Assert.That(counts.Enable, Is.GreaterThan(0), "the PROM must set the CG4 enable plane");
            Assert.That(counts.DistinctPixels, Is.GreaterThan(1),
                "the CG4 screen must show more than one colour (text on a background)");

            // The PROM's Bt458 set-up, as measured from its register writes.
            SunCgFour cg4 = machine.Screens.CgFour;
            Assert.That(cg4.Bt458ReadMask, Is.EqualTo((byte)0xFF), "read mask");
            Assert.That(cg4.Bt458BlinkMask, Is.EqualTo((byte)0x00), "blink mask");
            Assert.That(cg4.Bt458Command, Is.EqualTo((byte)0x73), "command: palette RAM on, OL0 and OL1 on");
            Assert.That(cg4.GetOverlayColor(1), Is.EqualTo(White), "overlay colour 1");
            Assert.That(cg4.GetOverlayColor(3), Is.EqualTo(Black), "overlay colour 3");

            uint[] screen = cg4.GetDisplayBuffer()!;
            int white = 0, black = 0, other = 0;
            for (int i = 0; i < screen.Length; i++)
            {
                if (screen[i] == White) white++;
                else if (screen[i] == Black) black++;
                else other++;
            }
            TestContext.Out.WriteLine("white/black/other : " + white + " / " + black + " / " + other);
            Assert.That(other, Is.EqualTo(0), "the PROM screen is only black and white");
            Assert.That(white, Is.GreaterThan(black), "white background");
            Assert.That(screen[0], Is.EqualTo(White), "top-left corner is background");

            // The Sun logo, pixel for pixel, in the text colour.
            Assert.That(LogoDotsWrong(screen), Is.EqualTo(0), "Sun logo pixels at (64, 122)");
        }

        private const uint White = 0xFFFFFFFFu;
        private const uint Black = 0xFF000000u;
        private const int LogoX = 64;
        private const int LogoY = 122;

        /// <summary>
        /// The original 64x64 Sun logo, one row per word, leftmost pixel in
        /// bit 63; a set bit is logo. Taken from the pixel-exact copy in the
        /// mdehling/sun-fb-logos collection (sun-logo-blue.png), which matches
        /// what the v3.0.1 PROM draws into the CG4 overlay plane bit for bit.
        /// </summary>
        private static readonly ulong[] SunLogo =
        {
            0x00000003C0000000UL, 0x0000000FF0000000UL, 0x0000001FF8000000UL, 0x0000003FFC000000UL,
            0x0000003FFE000000UL, 0x0000007FFF000000UL, 0x0000007EFF800000UL, 0x0000027F7FC00000UL,
            0x0000073FBFE00000UL, 0x00000FBFDFF00000UL, 0x00001FDFEFF80000UL, 0x00002FEFF7FC0000UL,
            0x000077F7FBFE0000UL, 0x0000FBFBFDFF0000UL, 0x0001FDFDFEFF0000UL, 0x0001FEFEFF7EC000UL,
            0x0006FF7F7FBDE000UL, 0x000F7FBFBFDBF000UL, 0x001FBFDFDFE7F800UL, 0x003FDFEFEFEFF400UL,
            0x007FAFF7F7DFEE00UL, 0x00FF77FBF3BFDF00UL, 0x01FEFBFDF97FBF80UL, 0x03FDFDFFF8FF7F00UL,
            0x07FBF8FFF9FEFE00UL, 0x0FF7F07FF3FDFCE0UL, 0x1FEFE73FF7FBFBF8UL, 0x3FDFDFDFEFF7F7FCUL,
            0x7FBFBFE79FEFEFFEUL, 0x7F7F7FE01FDFDFFEUL, 0xFEFEFFF03FBFBFFFUL, 0xFDFDFFF03F7F7FFFUL,
            0xFFFBFBF03FFEFF7FUL, 0xFFF7F7F03FFDFEFFUL, 0x7FEFEFE01FFBFDFEUL, 0x7FDFDFE79FF7FBFEUL,
            0x3FBFBFDFEFEFF7FCUL, 0x0E7F7FBFF39FEFF8UL, 0x00FEFF3FF83FDFF0UL, 0x01FDFE7FFC7FBFE0UL,
            0x03FBFC7FFEFF7FC0UL, 0x01F7FA7EFF7EFF80UL, 0x00EFF73F7FBDFF00UL, 0x005FEFBFBFDBFE00UL,
            0x003FDFDFDFE7FC00UL, 0x001FAFEFEFF7F800UL, 0x000F77F7F7FBF000UL, 0x0006FBFBFBFDE000UL,
            0x0001FDFDFDFEC000UL, 0x0001FEFEFEFF0000UL, 0x0000FF7F7F7F0000UL, 0x00007FBFBFBE0000UL,
            0x00003FDFDFDC0000UL, 0x00001FEFEFE80000UL, 0x00000FF7F7F00000UL, 0x000007FBFBE00000UL,
            0x000003FDF9C00000UL, 0x000001FEFC800000UL, 0x000000FFFC000000UL, 0x0000007FFC000000UL,
            0x0000003FF8000000UL, 0x0000001FF8000000UL, 0x0000000FF0000000UL, 0x00000003C0000000UL,
        };

        /// <summary>
        /// Cold boot the v3.0.1 PROM with only a CG6 (eed_console = EED_CONS_P4). Reports what the PROM did with the
        /// CG6 and requires it to leave boot mode and paint its banner.
        /// </summary>
        /// <remarks>
        /// The PROM draws everything through the CG6 FBC (rectangle fills and FONT
        /// writes) after waiting for sixteen THC vertical syncs, so this needs both
        /// the THC raster counters and the FBC drawing engine.
        /// </remarks>
        [Test]
        [Timeout(180000)]
        public void Sun3_60_Prom_CgSix_PaintsTheCgSix()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgsix" });

            long retired = RunUntilBooted(machine);
            int vram = CountNonZero(machine.Screens.CgSix!.Vram);
            uint[]? pixels = machine.Screens.CgSix.GetDisplayBuffer();
            int colours = pixels == null ? 0 : CountDistinctUpTo(pixels, 16);
            WriteScreen(machine, "Sun3_60_cgsix.png");

            TestContext.Out.WriteLine("instructions      : " + retired.ToString("N0"));
            TestContext.Out.WriteLine("Enable register   : 0x" + machine.EnableRegister.Register.ToString("X2"));
            TestContext.Out.WriteLine("PC                : 0x" + machine.M68K.State.PC.ToString("X8"));
            TestContext.Out.WriteLine("CG6 VRAM non-zero : " + vram.ToString("N0"));
            TestContext.Out.WriteLine("screen colours    : " + colours);

            Assert.That(machine.M68K.State.HaltedFlag, Is.EqualTo(0), "CPU must not double-fault");
            Assert.That(machine.EnableRegister.Register & NotBoot, Is.EqualTo(NotBoot),
                "PROM must leave boot mode inside the budget");
            Assert.That(vram, Is.GreaterThan(0), "the PROM must write the CG6 VRAM");
            Assert.That(colours, Is.GreaterThan(1), "the CG6 screen must show text on a background");

            uint[] screen = pixels!;
            int other = 0;
            for (int i = 0; i < screen.Length; i++)
            {
                if (screen[i] != White && screen[i] != Black) other++;
            }
            Assert.That(other, Is.EqualTo(0), "the PROM screen is only black and white");
            Assert.That(screen[0], Is.EqualTo(White), "top-left corner is background");

            // The PROM draws the logo through FBC FONT writes: pixel for pixel the same
            // logo, at the same place, as on the CG4.
            Assert.That(LogoDotsWrong(screen), Is.EqualTo(0), "Sun logo pixels at (64, 122)");
        }

        /// <summary>
        /// Cold boot with both screens: the PROM writes on the one its EEPROM names, and the other stays
        /// without text. The byte 0x12 is what an owner sets with the monitor's q command.
        /// </summary>
        [TestCase(0x00)]
        [TestCase(0x12)]
        [Timeout(180000)]
        public void Sun3_60_Prom_WithBothScreens_WritesOnTheOneTheEepromNames(int console)
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--p4=cgfour" });
            machine.M68K.State.PhysicalBus!.WritePhysical(EeConsolePa, Sun3Machine.SpaceObio, (byte)console);
            machine.Reset();

            RunUntilBooted(machine);
            WriteScreen(machine, $"Sun3_60_two_screens_{console:x2}.png");
            Assert.That(machine.M68K.State.HaltedFlag, Is.EqualTo(0), "CPU must not double-fault");
            int onBuiltIn = LogoDotsWrong(machine.Screens.BuiltIn.GetDisplayBuffer()!);
            int onCard = LogoDotsWrong(machine.Screens.CgFour!.GetDisplayBuffer()!);
            TestContext.Out.WriteLine($"logo dots wrong: built-in {onBuiltIn}, card {onCard}");
            Assert.That(console == 0 ? onBuiltIn : onCard, Is.EqualTo(0), "the Sun logo");
            Assert.That(console == 0 ? onCard : onBuiltIn, Is.GreaterThan(500), "no Sun logo");
        }

        /// <summary>
        /// Cold boot with a CG8 alone.
        /// </summary>
        [Test]
        [Timeout(180000)]
        public void Sun3_60_Prom_CgEight_PaintsTheCgEight()
        {
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.ConfigureFromArgs(new[] { "--screen=off", "--p4=cgeight" });

            RunUntilBooted(machine);
            WriteScreen(machine, "Sun3_60_cgeight.png");
            Assert.That(machine.M68K.State.HaltedFlag, Is.EqualTo(0), "CPU must not double-fault");
            uint[] screen = machine.Screens.CgEight!.GetDisplayBuffer()!;
            TestContext.Out.WriteLine($"control {machine.Screens.CgEight.P4ControlByte:x2} colours {CountDistinctUpTo(screen, 16)}");
            Assert.That(LogoDotsWrong(screen), Is.EqualTo(0), "the Sun logo");
        }

        private static int LogoDotsWrong(uint[] screen)
        {
            int wrong = 0;
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    bool set = ((SunLogo[y] >> (63 - x)) & 1UL) != 0;
                    if (screen[(LogoY + y) * 1152 + LogoX + x] != (set ? Black : White)) wrong++;
                }
            }
            return wrong;
        }

        private struct SunCgFourCounts
        {
            public int Overlay;
            public int Enable;
            public int Color;
            public int DistinctPixels;
        }

        private static SunCgFourCounts CountCgFour(Sun3Machine machine)
        {
            var cg4 = machine.Screens.CgFour!;
            SunCgFourCounts c = default;
            c.Overlay = CountNonZero(cg4.Overlay);
            c.Enable = CountNonZero(cg4.Enable);
            c.Color = CountNonZero(cg4.Color);
            uint[]? pixels = cg4.GetDisplayBuffer();
            c.DistinctPixels = pixels == null ? 0 : CountDistinctUpTo(pixels, 16);
            return c;
        }

        private static int CountNonZero(IMemoryDevice device)
        {
            int n = 0;
            uint end = device.EndAddress;
            for (uint a = device.StartAddress; a <= end; a++)
            {
                if (device.ReadByte(a) != 0) n++;
                if (a == uint.MaxValue) break;
            }
            return n;
        }

        private static int CountDistinctUpTo(uint[] pixels, int max)
        {
            uint[] seen = new uint[max];
            int count = 0;
            for (int i = 0; i < pixels.Length && count < max; i++)
            {
                uint p = pixels[i];
                bool found = false;
                for (int j = 0; j < count; j++)
                {
                    if (seen[j] == p) { found = true; break; }
                }
                if (!found) seen[count++] = p;
            }
            return count;
        }

        private static long RunUntilBooted(Sun3Machine machine)
        {
            const int batch = 4096;
            long retired = 0;
            while (retired < BootBudget)
            {
                long n = machine.Run(batch);
                retired += n;
                if (n == 0) break;
                if (machine.M68K.State.HaltedFlag != 0) break;
                // Run on past Enable=0xA8 so the banner is on the screen, as the
                // bwtwo console test does.
                if ((machine.EnableRegister.Register & NotBoot) != 0 && retired > 50_000_000) break;
            }
            return retired;
        }

        private static void WriteScreen(Sun3Machine machine, string fileName)
        {
            uint[]? pixels = ((IGraphicsMachine)machine).Display.GetDisplayBuffer();
            if (pixels != null)
            {
                Sun3ScreenPng.Write(Path.Combine(TestContext.CurrentContext.TestDirectory, fileName), pixels, 1152, 900);
            }
        }
    }
}
