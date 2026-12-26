//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The four arrow keys pressed the way the desktop host presses them (a physical key down
    /// through <see cref="IInputMachine"/>) must reach the Dragon 32 the same way, both for a
    /// game that reads PIA0 itself and for BASIC's own keyboard routine.
    /// </summary>
    /// <remarks>
    /// Matrix reference: http://archive.worldofdragon.org/index.php?title=Keyboard
    /// (row PA5 holds X Y Z Up Down Left Right Space on columns PB0 to PB7).
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Keyboard")]
    public class DragonArrowKeyScanTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
        }

        // One emulated video field of MC6809 instructions, the cadence the other Dragon tests use.
        private const int FrameInstructions = 17_000;

        /// <summary>
        /// A game-style read: strobe one column on $FF02 and read the rows on $FF00, then strobe
        /// every column at once. Only the arrow's own column may show row PA5 low.
        /// </summary>
        /// <param name="key">The arrow pressed.</param>
        /// <param name="column">Its matrix column on PIA0 port B.</param>
        [TestCase(HostKey.Up, 3)]
        [TestCase(HostKey.Down, 4)]
        [TestCase(HostKey.Left, 5)]
        [TestCase(HostKey.Right, 6)]
        public void Arrow_GameStyleScan_ReadsRowFiveInItsColumn(HostKey key, int column)
        {
            Dragon32Machine machine = BootBasic();
            IInputMachine input = machine;
            input.KeyDown(key);

            for (int col = 0; col < 8; col++)
            {
                machine.Bus.WriteMemory(0xFF02, (byte)~(1 << col));
                byte rows = machine.Bus.ReadMemory(0xFF00);
                bool rowFiveLow = (rows & 0x20) == 0;
                Assert.That(rowFiveLow, Is.EqualTo(col == column),
                    key.ToString() + ": column " + col.ToString() + " read $" + rows.ToString("X2"));
                Assert.That(rows & 0x5F, Is.EqualTo(0x5F),
                    key.ToString() + ": column " + col.ToString() + " pulled another row low, read $" + rows.ToString("X2"));
            }

            machine.Bus.WriteMemory(0xFF02, 0x00);
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x7F, Is.EqualTo(0x5F),
                key.ToString() + ": all columns strobed");

            // Held across several fields of the running program, the press must still be there.
            Frames(machine, 5);
            machine.Bus.WriteMemory(0xFF02, (byte)~(1 << column));
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x20, Is.EqualTo(0),
                key.ToString() + ": still held after five fields");

            input.KeyUp(key);
            Frames(machine, 5);
            machine.Bus.WriteMemory(0xFF02, (byte)~(1 << column));
            Assert.That(machine.Bus.ReadMemory(0xFF00) & 0x20, Is.EqualTo(0x20),
                key.ToString() + ": released");
        }

        /// <summary>
        /// BASIC's keyboard routine (INKEY$) returns the Dragon codes for the four arrows:
        /// Up 94, Down 10, Left 8, Right 9.
        /// </summary>
        [Test]
        public void Arrows_ThroughBasicInkey_ReturnTheirCodes()
        {
            Dragon32Machine machine = BootBasic();
            TypeLine(machine, "10 A$=INKEY$:IF A$=\"\" THEN 10");
            TypeLine(machine, "20 PRINT ASC(A$);:GOTO 10");
            TypeLine(machine, "RUN");
            Frames(machine, 20);

            HostKey[] keys = { HostKey.Up, HostKey.Down, HostKey.Left, HostKey.Right };
            IInputMachine input = machine;
            for (int k = 0; k < keys.Length; k++)
            {
                input.KeyDown(keys[k]);
                Frames(machine, 3);
                input.KeyUp(keys[k]);
                Frames(machine, 10);
            }

            string screen = Screen(machine);
            Assert.That(screen.Contains(" 94  10  8  9 "), Is.True, "screen:\n" + screen);
        }

        private static Dragon32Machine BootBasic()
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ColdReset();
            Frames(machine, 150);
            return machine;
        }

        private static string Screen(Dragon32Machine machine)
        {
            StringBuilder sb = new StringBuilder();
            for (int row = 0; row < 16; row++)
            {
                for (int c = 0; c < 32; c++)
                {
                    // Text screen at $0400; the low six bits are the character, $00-$1F stand for $40-$5F.
                    int ch = machine.Bus.ReadMemory((uint)(0x400 + (row * 32) + c)) & 0x3F;
                    if (ch < 0x20)
                    {
                        ch += 0x40;
                    }

                    sb.Append((char)ch);
                }

                sb.Append('\n');
            }

            return sb.ToString();
        }

        private static void TypeLine(Dragon32Machine machine, string text)
        {
            machine.Keyboard.QueueText(text);
            int wait = 0;
            while (machine.Keyboard.QueuedCount > 0 && wait < 2000)
            {
                Frames(machine, 1);
                wait++;
            }

            Frames(machine, 2);
            machine.Keyboard.KeyDown(HostKey.Return);
            Frames(machine, 5);
            machine.Keyboard.KeyUp(HostKey.Return);
            Frames(machine, 3);
        }

        private static void Frames(Dragon32Machine machine, int count)
        {
            for (int f = 0; f < count; f++)
            {
                machine.Run(FrameInstructions);
            }
        }
    }
}
