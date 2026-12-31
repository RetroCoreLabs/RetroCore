//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Videoterm. Sources: Videx drawing V8010 and the "Videoterm Installation and Operation Manual".
    /// </summary>
    [TestFixture]
    public class VideotermCardTests
    {
        private const uint Lit = 0xFFFFFFFF;
        private const uint Black = 0xFF000000;

        // What ROM 2.4 gives the 6845: its table at $C8A1. 80 characters by 24 rows of 9 lines, 50 pictures a second.
        private static readonly byte[] s_crtc = { 0x7A, 0x50, 0x5E, 0x2F, 0x22, 0x00, 0x18, 0x1D, 0x00, 0x08, 0xE0, 0x08, 0x00, 0x00, 0x00, 0x00 };

        // A character ROM of our own: line 0 of every character is its code, line 1 is $01.
        private static VideotermCard PlugIn(AppleIIMachine machine, byte[]? more)
        {
            byte[] rom = new byte[VideotermCard.RomSize];
            for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i ^ (i >> 8));
            byte[] characters = new byte[VideotermCard.CharacterRomSize];
            for (int i = 0; i < characters.Length; i += 16)
            {
                characters[i] = (byte)(i >> 4);
                characters[i + 1] = 0x01;
            }
            VideotermCard card = new VideotermCard(rom, characters, more);
            machine.InstallCard(3, card);
            for (int i = 0; i < s_crtc.Length; i++)
            {
                machine.Bus.WriteMemory(0xC0B0, (byte)i);
                machine.Bus.WriteMemory(0xC0B1, s_crtc[i]);
            }
            return card;
        }

        private static uint[] Picture(AppleIIMachine machine, VideotermCard card)
        {
            machine.Run(60_000);
            return card.GetDisplayBuffer()!;
        }

        /// <summary>
        /// A character is nine dots wide, bit 7 of the ROM on the left, and the ninth dot is the eighth again.
        /// </summary>
        [Test]
        public void ACharacter_HasNineDots()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            VideotermCard card = PlugIn(machine, null);
            machine.Bus.ReadMemory(0xC300);             // the card has $C800 now
            machine.Bus.WriteMemory(0xCC01, 0x41);

            uint[] picture = Picture(machine, card);

            Assert.That(picture.AsSpan(9, 9).ToArray(),
                Is.EqualTo(new[] { Black, Lit, Black, Black, Black, Black, Black, Lit, Lit }), "line 0: $41");
            Assert.That(picture.AsSpan(720 + 9, 9).ToArray(),
                Is.EqualTo(new[] { Black, Black, Black, Black, Black, Black, Black, Lit, Lit }), "line 1: $01");
        }

        /// <summary>A reference to $C0B0, $C0B4, $C0B8 or $C0BC puts 512 bytes of the RAM at $CC00: manual, page 5-13.</summary>
        [Test]
        public void TheRam_IsSeenInFourParts()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            PlugIn(machine, null);
            machine.Bus.ReadMemory(0xC300);
            for (uint part = 0; part < 4; part++)
            {
                machine.Bus.ReadMemory(0xC0B0 + (part * 4));
                machine.Bus.WriteMemory(0xCC00, (byte)(0x10 + part));
                machine.Bus.WriteMemory(0xCDFF, (byte)(0x20 + part));
            }
            for (uint part = 0; part < 4; part++)
            {
                machine.Bus.ReadMemory(0xC0B0 + (part * 4));
                Assert.That(machine.Bus.ReadMemory(0xCC00), Is.EqualTo(0x10 + part));
                Assert.That(machine.Bus.ReadMemory(0xCDFF), Is.EqualTo(0x20 + part));
            }
        }

        /// <summary>The ROM is at $C800, and its last page is the card's page.</summary>
        [Test]
        public void TheRom_IsInTwoPlaces()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            VideotermCard card = PlugIn(machine, null);

            Assert.That(machine.Bus.ReadMemory(0xC305), Is.EqualTo(card.ExpansionRom![0x305]));
            Assert.That(machine.Bus.ReadMemory(0xC812), Is.EqualTo(card.ExpansionRom[0x012]));
        }

        /// <summary>Codes from $80 come from the second character ROM. An empty socket gives lit dots.</summary>
        [Test]
        public void TheSecondCharacterRom_HasTheUpperCodes()
        {
            byte[] more = new byte[VideotermCard.CharacterRomSize];
            more[0x410] = 0x80;
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            VideotermCard card = PlugIn(machine, more);
            machine.Bus.ReadMemory(0xC300);
            machine.Bus.WriteMemory(0xCC01, 0xC1);
            Assert.That(Picture(machine, card).AsSpan(9, 9).ToArray(),
                Is.EqualTo(new[] { Lit, Black, Black, Black, Black, Black, Black, Black, Black }));

            card = PlugIn(machine, null);
            machine.Bus.ReadMemory(0xC300);
            machine.Bus.WriteMemory(0xCC01, 0xC1);
            Assert.That(Picture(machine, card).AsSpan(9, 9).ToArray(), Is.All.EqualTo(Lit));
        }

        /// <summary>The monitor shows the card with annunciator 0 on and text mode, and else the computer.</summary>
        [Test]
        public void TheVideoSwitch_FollowsTheAnnunciator()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            PlugIn(machine, null);
            machine.Bus.ReadMemory(0xC051);
            Assert.That(((IGraphicsMachine)machine).Display.Capabilities.Width, Is.EqualTo(560));

            machine.Bus.ReadMemory(0xC059);
            Assert.That(((IGraphicsMachine)machine).Display.Capabilities.Width, Is.EqualTo(720));

            machine.Bus.ReadMemory(0xC050);
            Assert.That(((IGraphicsMachine)machine).Display.Capabilities.Width, Is.EqualTo(560), "graphics");
            machine.Bus.ReadMemory(0xC051);
            machine.Bus.ReadMemory(0xC058);
            Assert.That(((IGraphicsMachine)machine).Display.Capabilities.Width, Is.EqualTo(560));
        }

        /// <summary>A //e has 80 columns of its own and no use for the card.</summary>
        [Test]
        public void TheCard_IsForSlot3OfAII()
        {
            Assert.Throws<ArgumentException>(() => new AppleIIPlusMachine().ConfigureFromArgs(new[] { "--slot4=videoterm" }));
            Assert.Throws<ArgumentException>(() => new AppleIIeMachine().ConfigureFromArgs(new[] { "--slot3=videoterm" }));
        }

        /// <summary>The real ROM: <c>PR#3</c> turns the 80 columns on, and reset turns them off.</summary>
        [Test]
        public void Basic_WritesIn80Columns()
        {
            string rom = AppleIIFiles.Rom("Videx Videoterm ROM 2.4.bin");
            if (!File.Exists(rom)) Assert.Ignore(AppleIIFiles.Missing(rom));
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            machine.ConfigureFromArgs(new[] { "--slot3=videoterm" });
            machine.Run(2_000_000);

            AppleIIBasic.Type(machine, "PR#3\rFOR I=1 TO 60:PRINT \"X\";:NEXT\r");
            string[] screen = machine.ReadScreenText();
            Assert.That(screen, Has.Length.EqualTo(24));
            Assert.That(screen, Has.Some.StartsWith(new string('X', 60)));

            machine.Reset();
            machine.Run(2_000_000);
            Assert.That(machine.ReadScreenText()[0].Length, Is.EqualTo(40));
        }
    }
}
