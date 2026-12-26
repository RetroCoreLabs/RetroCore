//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// The keyboard's sounder and the board's cursor shape: the bell the host asks for with BEL,
    /// the click under each key, and the block cursor the setup menu can select.
    /// </summary>
    /// <remarks>
    /// Both sounds belong to the keyboard unit, not the terminal, and the terminal asks for them
    /// over the keyboard line: operation 5 is the bell, operations 2 and 3 switch clicking. The
    /// cursor shape is the board's BKCUR latch, control port 2 bit 2.
    /// </remarks>
    [TestFixture]
    public class Tdv2215SounderAndCursorTests
    {
        /// <summary>
        /// Keyboard command byte for operation <paramref name="operation"/>: group 2, and the
        /// operation number less one in the low nibble (see <c>TdvKeyboard.ProcessCommand</c>).
        /// </summary>
        /// <param name="operation">
        /// The operation number the firmware uses.
        /// </param>
        /// <returns>
        /// The byte the terminal writes to the keyboard ACIA.
        /// </returns>
        private static byte Command(int operation) => (byte)(0x20 | ((operation - 1) & 0x0F));

        private static TDV2215Machine Booted()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(6_000_000);
            return machine;
        }

        /// <summary>
        /// Runs the sounder for a stretch of emulated time and reports the loudest sample it made,
        /// which is zero when it stayed silent.
        /// </summary>
        private static float LoudestSample(TdvBeeper beeper, int samples)
        {
            float loudest = 0f;
            for (int i = 0; i < samples; i++)
            {
                beeper.Tick();
                float level = beeper.Sounding ? 1f : 0f;
                if (level > loudest) loudest = level;
            }
            return loudest;
        }

        [Test]
        public void BellCommand_SoundsTheBell()
        {
            TdvBeeper beeper = new TdvBeeper();
            beeper.SetSampleRate(44_100);
            Assert.That(beeper.Sounding, Is.False, "silent until asked");

            beeper.Bell();

            Assert.That(beeper.Sounding, Is.True, "the bell sounds");
            Assert.That(LoudestSample(beeper, 44_100 * TdvBeeper.BellMilliseconds / 1000), Is.EqualTo(1f));
            Assert.That(beeper.Sounding, Is.False, "and stops when it has run its length");
        }

        [Test]
        public void Click_OnlySoundsWhenTheTerminalHasSwitchedItOn()
        {
            TdvBeeper beeper = new TdvBeeper();
            beeper.SetSampleRate(44_100);

            beeper.Click();
            Assert.That(beeper.Sounding, Is.False, "clicking is off until the terminal asks for it");

            beeper.ClickEnabled = true;
            beeper.Click();
            Assert.That(beeper.Sounding, Is.True, "and clicks once it is on");
        }

        [Test]
        public void KeyboardOperation5_RingsTheBell()
        {
            TDV2215Machine machine = Booted();
            Assert.That(machine.Beeper.Sounding, Is.False);

            machine.Keyboard.ProcessCommand(Command(5));

            Assert.That(machine.Beeper.Sounding, Is.True, "operation 5 is the bell");
        }

        [Test]
        public void KeyboardOperations2And3_SwitchTheClick_AndAKeyThenClicks()
        {
            TDV2215Machine machine = Booted();
            Assert.That(machine.Beeper.ClickEnabled, Is.False, "the keyboard starts quiet");

            machine.Keyboard.ProcessCommand(Command(2));
            Assert.That(machine.Beeper.ClickEnabled, Is.True, "operation 2 switches clicking on");

            machine.KeyDown(HostKey.A);
            Assert.That(machine.Beeper.Sounding, Is.True, "a key clicks while clicking is on");

            machine.Keyboard.ProcessCommand(Command(3));
            Assert.That(machine.Beeper.ClickEnabled, Is.False, "operation 3 switches it off again");
        }

        [Test]
        public void TheMachineOffersItsSounderToAHost()
        {
            TDV2215Machine machine = Booted();
            Assert.That(machine, Is.InstanceOf<Base.IAudioMachine>(), "a host must be able to find the audio");
            Assert.That(machine.Mixer, Is.Not.Null);
            Assert.That(machine.Mixer.GetChips(), Does.Contain(machine.Beeper), "the sounder is in the mixer");
        }

        [Test]
        public void Cursor_IsALineUntilBkcurIsSet_AndABlockAfterIt()
        {
            TDV2215Machine machine = Booted();
            // Put a character under the cursor so a block has something to invert.
            machine.Display.WriteCharacter(0, (byte)'A');

            // 0xF2 is what the firmware itself loads into control port 2 at boot: CEN set, VOF
            // clear, BKCUR clear, /BAC /SELDOM /DISSEL high. The line cursor blinks, so it is
            // measured in the phase it shows in.
            machine.Ports.WritePort(0x60, 0xF2);   // BKCUR clear: the line cursor
            Assert.That(machine.Ports.Bkcur, Is.False);
            Assert.That(machine.Ports.Cen, Is.True);
            while (machine.Display.BlinkPhase) machine.Run(10_000);
            int lineRowsLit = CursorRowsLit(machine);

            machine.Ports.WritePort(0x60, 0xF6);   // BKCUR set: the block cursor
            Assert.That(machine.Ports.Bkcur, Is.True);
            int blockRowsLit = CursorRowsLit(machine);

            Assert.That(blockRowsLit, Is.GreaterThan(lineRowsLit),
                "a block cursor covers more of the cell than the line under it");
            Assert.That(blockRowsLit, Is.EqualTo(TdvDisplay.PixelHeight / 25), "the block covers every scan line of the cell");
        }

        /// <summary>
        /// How many scan lines of the cursor's cell have any foreground in them.
        /// </summary>
        private static int CursorRowsLit(TDV2215Machine machine)
        {
            uint[] pixels = machine.Display.GetDisplayBuffer() ?? new uint[TdvDisplay.PixelWidth * TdvDisplay.PixelHeight];
            int scans = TdvDisplay.PixelHeight / 25;
            int lit = 0;
            for (int scan = 0; scan < scans; scan++)
            {
                int y = scan;
                for (int x = 0; x < 8; x++)
                {
                    if (pixels[y * TdvDisplay.PixelWidth + x] != TdvDisplay.BackgroundColour)
                    {
                        lit++;
                        break;
                    }
                }
            }
            return lit;
        }
    }
}
