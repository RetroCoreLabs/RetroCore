//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Chips.GeneralInstruments;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Mockingboard in slot 4. The programs are the "Primary Routines" of its manual, appendix.
    /// </summary>
    [TestFixture]
    public class MockingboardTests
    {
        private const uint Left = 0xC400;
        private const uint Right = 0xC480;
        private const uint Orb = 0, Ora = 1, Ddrb = 2, Ddra = 3;
        private const uint T1Low = 4, T1High = 5, Acr = 11, Ifr = 13, Ier = 14;

        private static AppleIIPlusMachine Machine()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            machine.ConfigureFromArgs(new[] { "--slot4=mockingboard" });
            return machine;
        }

        private static MockingboardCard Card(AppleIIMachine machine) => (MockingboardCard)machine.Slots.CardInSlot(4)!;

        private static void Init(AppleIIMachine machine, uint via)
        {
            machine.Bus.WriteMemory(via + Ddra, 0xFF);
            machine.Bus.WriteMemory(via + Ddrb, 0x07);
            Command(machine, via, 0x00);    // RESET
        }

        // The manual's LATCH (7), WRITE (6) and RESET (0): the command, then "nothing" (4).
        private static void Command(AppleIIMachine machine, uint via, byte command)
        {
            machine.Bus.WriteMemory(via + Orb, command);
            machine.Bus.WriteMemory(via + Orb, 0x04);
        }

        private static void Set(AppleIIMachine machine, uint via, byte register, byte value)
        {
            machine.Bus.WriteMemory(via + Ora, register);
            Command(machine, via, 0x07);
            machine.Bus.WriteMemory(via + Ora, value);
            Command(machine, via, 0x06);
        }

        /// <summary>
        /// The first 6522 works the left sound chip and the second one the right.
        /// </summary>
        [Test]
        public void ThePrimaryRoutines_SetTheRegistersOfEachChip()
        {
            AppleIIPlusMachine machine = Machine();
            Init(machine, Left);
            Init(machine, Right);

            Set(machine, Left, 0, 145);
            Set(machine, Right, 0, 0x55);
            Set(machine, Right, 8, 0x0F);

            Assert.That(Card(machine).LeftSound.PeekIndirectRegister(0, 0), Is.EqualTo(145));
            Assert.That(Card(machine).LeftSound.PeekIndirectRegister(0, 8), Is.Zero);
            Assert.That(Card(machine).RightSound.PeekIndirectRegister(0, 0), Is.EqualTo(0x55));
            Assert.That(Card(machine).RightSound.PeekIndirectRegister(0, 8), Is.EqualTo(0x0F));

            Command(machine, Right, 0x00);
            Assert.That(Card(machine).RightSound.PeekIndirectRegister(0, 8), Is.Zero, "bit 2 of port B resets the chip");
        }

        /// <summary>
        /// With BC1 alone high the sound chip puts the chosen register on port A.
        /// </summary>
        [Test]
        public void ARegister_CanBeReadBack()
        {
            AppleIIPlusMachine machine = Machine();
            Init(machine, Left);
            Set(machine, Left, 7, 0x3E);
            machine.Bus.WriteMemory(Left + Ddra, 0x00);

            machine.Bus.WriteMemory(Left + Orb, 0x05);

            Assert.That(machine.Bus.ReadMemory(Left + Ora), Is.EqualTo(0x3E));
        }

        /// <summary>
        /// A tone on the first chip is heard on the left side only.
        /// </summary>
        [Test]
        public void ATone_IsHeardOnItsOwnSide()
        {
            AppleIIPlusMachine machine = Machine();
            Loop(machine);
            Init(machine, Left);
            Set(machine, Left, 0, 145);
            Set(machine, Left, 7, 0x3E);    // tone of voice A
            Set(machine, Left, 8, 0x0F);

            machine.Run(100_000);

            float[] sound = new float[2 * 4000];
            ((RetroCore.Machines.Base.IAudioMachine)machine).Mixer!.Render(sound, 0, 4000);
            float left = 0, right = 0;
            for (int i = 0; i < 4000; i++)
            {
                left = Math.Max(left, Math.Abs(sound[2 * i]));
                right = Math.Max(right, Math.Abs(sound[2 * i + 1]));
            }
            Assert.That(left, Is.GreaterThan(0.05f));
            Assert.That(right, Is.LessThan(0.001f));
        }

        /// <summary>
        /// The sound chips get the clock of the processor, so tone period 145 is 1,020,484 / (16 x 145) = 440 Hz.
        /// </summary>
        /// <remarks>
        /// The drawing of the card (B. Garber, revision 1, 13 January 2004) has Phi1 of the slot on the clock pin of
        /// both chips. 4000 samples at 44,100 a second are 90.7 ms, which is 39.9 waves of 440 Hz.
        /// </remarks>
        [Test]
        public void ATone_HasThePitchOfTheProcessorClock()
        {
            AppleIIPlusMachine machine = Machine();
            Loop(machine);
            Init(machine, Left);
            Set(machine, Left, 0, 145);
            Set(machine, Left, 7, 0x3E);    // tone of voice A
            Set(machine, Left, 8, 0x0F);

            machine.Run(400_000);

            float[] sound = new float[2 * 4000];
            ((RetroCore.Machines.Base.IAudioMachine)machine).Mixer!.Render(sound, 0, 4000);
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < 4000; i++)
            {
                low = Math.Min(low, sound[2 * i]);
                high = Math.Max(high, sound[2 * i]);
            }
            float middle = (low + high) / 2;
            int waves = 0;
            for (int i = 1; i < 4000; i++)
            {
                if (sound[2 * (i - 1)] < middle && sound[2 * i] >= middle) waves++;
            }
            Assert.That(waves, Is.InRange(39, 41));
        }

        /// <summary>
        /// A timer counts the clocks of the CPU: programs find the card by reading a timer twice. LDA absolute
        /// takes four clocks, so two of them read values four apart.
        /// </summary>
        [Test]
        public void ATimer_CountsTheClocksOfTheCpu()
        {
            AppleIIPlusMachine machine = Machine();
            Put(machine, 0xAD, 0x04, 0xC4, 0x85, 0x06, 0xAD, 0x04, 0xC4, 0x85, 0x07); // LDA $C404, STA 6, LDA $C404, STA 7
            machine.Bus.WriteMemory(Left + T1Low, 0xFF);
            machine.Bus.WriteMemory(Left + T1High, 0xFF);

            machine.Run(4);

            // LDA ends with the read, STA zero page takes 3 clocks, and the next LDA reads in its 4th.
            Assert.That((byte)(machine.Memory.MainRam[6] - machine.Memory.MainRam[7]), Is.EqualTo(7));
        }

        /// <summary>
        /// Each 6522 interrupts the CPU by itself, and one that is not served yet interrupts again at once.
        /// </summary>
        [Test]
        public void BothTimers_InterruptTheCpu()
        {
            AppleIIPlusMachine machine = Machine();
            Loop(machine);
            // The interrupt program, by way of $03FE: counts in 6 (left) or 7 (right), and serves that one only.
            byte[] service =
            {
                0x2C, 0x0D, 0xC4,       // BIT $C40D
                0x10, 0x06,             // BPL right
                0xE6, 0x06,             // INC 6
                0xAD, 0x04, 0xC4,       // LDA $C404
                0x40,                   // RTI
                0xE6, 0x07,             // right: INC 7
                0xAD, 0x84, 0xC4,       // LDA $C484
                0x40,                   // RTI
            };
            byte[] rom = new byte[0x0800];
            Array.Fill(rom, (byte)0xEA);
            service.CopyTo(rom, 0x100);
            rom[0x7FE] = 0x00;
            rom[0x7FF] = 0xF9;
            machine.LoadMonitorRom(rom);
            machine.Memory.MainRam[6] = machine.Memory.MainRam[7] = 0;

            for (uint via = Left; via <= Right; via += Right - Left)
            {
                machine.Bus.WriteMemory(via + Acr, 0x40);    // timer 1 goes on by itself
                machine.Bus.WriteMemory(via + T1Low, 0xE8);  // 1000 + 2 clocks
                machine.Bus.WriteMemory(via + T1High, 0x03);
                machine.Bus.WriteMemory(via + Ier, 0xC0);
            }
            machine.MOS6502.Registers.State.I = false;
            machine.Run(10_000);      // 30,000 clocks or a few more

            Assert.That(machine.Memory.MainRam[6], Is.InRange(28, 36));
            Assert.That(machine.Memory.MainRam[7], Is.InRange(28, 36));
        }

        /// <summary>
        /// The RESET key stops the timers, not the tone. Power off stops both.
        /// </summary>
        [Test]
        public void Reset_LeavesTheTone()
        {
            AppleIIPlusMachine machine = Machine();
            Init(machine, Left);
            Set(machine, Left, 8, 0x0F);
            machine.Bus.WriteMemory(Left + Ier, 0xC0);

            machine.Reset();
            Assert.That(machine.Bus.ReadMemory(Left + Ier), Is.EqualTo(0x80));
            Assert.That(Card(machine).LeftSound.PeekIndirectRegister(0, 8), Is.EqualTo(0x0F));

            machine.ColdReset();
            Assert.That(Card(machine).LeftSound.PeekIndirectRegister(0, 8), Is.Zero);
        }

        /// <summary>
        /// A card taken out is gone from the bus, the sound and the interrupt line.
        /// </summary>
        [Test]
        public void ACardTakenOut_LeavesNothingBehind()
        {
            AppleIIPlusMachine machine = Machine();
            machine.ConfigureFromArgs(new[] { "--slot4=empty" });

            Assert.That(machine.Slots.CardInSlot(4), Is.Null);
            machine.Bus.WriteMemory(Left + Ddra, 0xFF);
            Assert.That(machine.Bus.ReadMemory(Left + Ddra), Is.Not.EqualTo(0xFF));
        }

        /// <summary>
        /// A name that is no card, and slot 6, are refused.
        /// </summary>
        /// <param name="arg">
        /// The command line option that must be refused.
        /// </param>
        [TestCase("--slot4=nothing")]
        [TestCase("--slot6=mockingboard")]
        public void AWrongChoice_IsRefused(string arg)
        {
            Assert.Throws<ArgumentException>(() => new AppleIIPlusMachine().ConfigureFromArgs(new[] { arg }));
        }

        private static void Loop(AppleIIMachine machine) => Put(machine, 0x4C, 0x00, 0x03);

        // A program at $0300 that runs next.
        private static void Put(AppleIIMachine machine, params byte[] code)
        {
            code.CopyTo(machine.Memory.MainRam, 0x300);
            machine.MOS6502.Registers.State.PC = 0x300;
        }
    }
}
