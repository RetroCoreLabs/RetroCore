//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Machines.Amiga.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The keyboard as the program sees it at CIA-A. Amiga Hardware Reference Manual, appendix G.
    /// </summary>
    [TestFixture]
    public sealed class AmigaKeyboardTests
    {
        private const int BranchToSelf = 0x60FE;
        private const byte KeyA = 0x20;
        private const byte KeyB = 0x35;

        private static Amiga500Machine Ready(out KeyboardReader reader)
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            return machine;
        }

        [Test]
        public void PowerUp_SendsOneBitsUntilAnswered_ThenTheListOfHeldKeys()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            KeyboardReader reader = new KeyboardReader(machine);
            machine.PressKey(KeyB);
            machine.PressKey(0x63);
            // The self-test, 116 milliseconds, then eight single bits, each after 143 milliseconds.
            Assert.That(reader.NextWithoutAnswer(1250), Is.EqualTo(KeyboardReader.NoCode));
            Assert.That(reader.Next(20), Is.EqualTo(0xFF), "eight 1 bits");
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
            Assert.That(reader.Next(), Is.EqualTo(KeyB));
            Assert.That(reader.Next(), Is.EqualTo(0x63));
            Assert.That(reader.Next(), Is.EqualTo(0xFE));
            Assert.That(reader.Next(), Is.EqualTo(KeyboardReader.NoCode));
        }

        /// <summary>
        /// The ROM of the keyboard's processor, 6570-036: self-test, then a wait of 13 x 16501 clocks of 1.5 MHz.
        /// </summary>
        [Test]
        public void PowerUp_TheFirstSingleBitComesAfter259Milliseconds_TheNextOnes143Apart()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            List<long> falls = Falls(machine);
            TestRom.RunClocks(machine, 258 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(falls, Is.Empty);
            TestRom.RunClocks(machine, 300 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(falls, Has.Count.EqualTo(3));
            Assert.That(falls[0], Is.EqualTo(258.98 * 7093.79).Within(150));
            for (int i = 1; i < 3; i++) Assert.That(falls[i] - falls[i - 1], Is.EqualTo(143.009 * 7093.79).Within(20));
        }

        /// <summary>
        /// The end of a pulse sets a latch in the keyboard's processor, whether a bit was sent or not. The
        /// Blizzard 1230 IV gives such a pulse before it looks for the key "2".
        /// </summary>
        [Test]
        public void PowerUp_APulseBeforeTheFirstBit_IsAnswered_OnceTheSelfTestIsOver()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            KeyboardReader reader = new KeyboardReader(machine);
            machine.PressKey(0x02);
            TestRom.RunClocks(machine, 100 * KeyboardReader.ClocksPerMillisecond);
            reader.Answer();
            Assert.That(reader.NextWithoutAnswer(30), Is.EqualTo(KeyboardReader.NoCode), "in the self-test");
            reader.Answer();
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
            Assert.That(reader.Next(), Is.EqualTo(0x02));
            Assert.That(reader.Next(), Is.EqualTo(0xFE));
        }

        [Test]
        public void PowerUp_APulseThatOutlastsTheSelfTest_IsAnswered()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            KeyboardReader reader = new KeyboardReader(machine);
            TestRom.RunClocks(machine, 110 * KeyboardReader.ClocksPerMillisecond);
            reader.Answer(10 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
        }

        [Test]
        public void Key_SendsItsCode_AndTheCodeWithBit7WhenItGoesUp()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.KeyDown(HostKey.B);
            Assert.That(reader.Next(), Is.EqualTo(KeyB));
            Assert.That(reader.RawByte, Is.EqualTo(0x95), "levels on the wire: turned and upside down");
            machine.KeyDown(HostKey.B);
            Assert.That(reader.Next(), Is.EqualTo(KeyboardReader.NoCode), "the keyboard does not repeat");
            machine.KeyUp(HostKey.B);
            Assert.That(reader.Next(), Is.EqualTo(KeyB | 0x80));
        }

        [Test]
        public void Bits_Take75Microseconds_WithTheClockLowFor19()
        {
            Amiga500Machine machine = Ready(out KeyboardReader _);
            List<long> falls = new List<long>();
            List<long> rises = new List<long>();
            machine.Keyboard.OnClockLine += level => (level ? rises : falls).Add(machine.DeviceScheduler!.CurrentTick);
            machine.PressKey(KeyB);
            TestRom.RunClocks(machine, 2 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(falls, Has.Count.EqualTo(8));
            Assert.That(rises, Has.Count.EqualTo(8));
            // The keyboard's processor runs at 1.5 MHz: 29 and 113 clocks of it are 137.1 and 534.4 of the 68000.
            for (int i = 0; i < 8; i++) Assert.That(rises[i] - falls[i], Is.EqualTo(137.1).Within(5));
            for (int i = 1; i < 8; i++) Assert.That(falls[i] - falls[i - 1], Is.EqualTo(534.4).Within(5));
        }

        [Test]
        public void NextCode_Begins116MicrosecondsAfterTheEndOfTheAnswer()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.PressKey(KeyA);
            machine.PressKey(KeyB);
            Assert.That(reader.NextWithoutAnswer(), Is.EqualTo(KeyA));
            List<long> falls = Falls(machine);
            reader.Answer();
            long end = machine.DeviceScheduler!.CurrentTick;
            Assert.That(falls, Is.Empty, "the beginning of the pulse does not count");
            TestRom.RunClocks(machine, KeyboardReader.ClocksPerMillisecond);
            Assert.That(falls, Has.Count.EqualTo(8));
            Assert.That(falls[0] - end, Is.EqualTo(116 * 7.09379).Within(20));
        }

        [Test]
        public void NextCode_WaitsForTheAnswer_WhichMayBeOneMicrosecond()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.PressKey(KeyA);
            machine.PressKey(KeyB);
            Assert.That(reader.NextWithoutAnswer(), Is.EqualTo(KeyA));
            machine.PressKey(0x33);
            Assert.That(reader.NextWithoutAnswer(100), Is.EqualTo(KeyboardReader.NoCode));
            reader.Answer(8);
            Assert.That(reader.Next(), Is.EqualTo(KeyB));
            Assert.That(reader.Next(), Is.EqualTo(0x33));
        }

        [Test]
        public void NoAnswer_SingleBitsUntilItComes_ThenF9AndTheCodeAgain()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            List<long> falls = new List<long>();
            machine.PressKey(KeyB);
            Assert.That(reader.NextWithoutAnswer(), Is.EqualTo(KeyB));
            machine.Keyboard.OnClockLine += level => { if (!level) falls.Add(machine.DeviceScheduler!.CurrentTick); };
            TestRom.RunClocks(machine, 500 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(falls, Has.Count.EqualTo(3), "one bit after each 143 milliseconds");
            Assert.That(falls[2] - falls[1], Is.EqualTo(143.009 * 7093.79).Within(20));
            reader.Answer();
            Assert.That(reader.NextWithoutAnswer(1), Is.Not.EqualTo(KeyboardReader.NoCode), "the answer ends the byte the single bits had begun");
            Assert.That(reader.Next(), Is.EqualTo(0xF9));
            Assert.That(reader.Next(), Is.EqualTo(KeyB));
            machine.ReleaseKey(KeyB);
            Assert.That(reader.Next(), Is.EqualTo(KeyB | 0x80));
        }

        [Test]
        public void Buffer_HoldsTenCodes_ThenTellsThatOneWasLost()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            // One on the wire, ten that wait, one too many.
            for (byte code = 0x10; code < 0x1C; code++) machine.PressKey(code);
            for (byte code = 0x10; code < 0x1B; code++) Assert.That(reader.Next(), Is.EqualTo(code));
            Assert.That(reader.Next(), Is.EqualTo(0xFA));
            Assert.That(reader.Next(), Is.EqualTo(KeyboardReader.NoCode));
        }

        [Test]
        public void CapsLock_SendsOnlyWhenPushed_AndTellsTheLight()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.KeyDown(HostKey.CapsLock);
            Assert.That(reader.Next(), Is.EqualTo(0x62));
            Assert.That(machine.CapsLockLight, Is.True);
            machine.KeyUp(HostKey.CapsLock);
            Assert.That(reader.Next(), Is.EqualTo(KeyboardReader.NoCode));
            machine.KeyDown(HostKey.CapsLock);
            Assert.That(reader.Next(), Is.EqualTo(0xE2));
            Assert.That(machine.CapsLockLight, Is.False);
        }

        [Test]
        public void CtrlAndBothAmigaKeys_HoldTheMachineInReset_UntilOneIsLetGo()
        {
            // Counts in D7 for as long as the processor runs.
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x7E00, 0x5287, 0x60FC));
            KeyboardReader reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            machine.Bus.WriteMemory16(0x4000, 0x1234);
            machine.KeyDown(HostKey.LeftCtrl);
            machine.KeyDown(HostKey.LWin);
            machine.KeyDown(HostKey.RWin);
            uint count = machine.Processor.State.D7;
            long tick = machine.DeviceScheduler!.CurrentTick;
            TestRom.RunClocks(machine, 1000 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(machine.Processor.State.D7, Is.EqualTo(count), "the processor stands still");
            Assert.That(machine.DeviceScheduler.CurrentTick - tick, Is.GreaterThan(7_000_000), "time goes on");
            Assert.That(machine.Bus.ReadMemory(0xBFE201), Is.Zero, "the CIAs are reset");

            machine.KeyUp(HostKey.RWin);
            machine.Run(1);
            Assert.That(machine.Processor.State.PC, Is.EqualTo(TestRom.Code + 2), "from the start of the ROM");
            Assert.That(machine.Processor.State.D7, Is.Zero);
            Assert.That(reader.Next(1300), Is.EqualTo(0xFF));
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
            Assert.That(reader.Next(), Is.EqualTo(0x63), "still held");
            Assert.That(reader.Next(), Is.EqualTo(0x66), "still held");
            Assert.That(reader.Next(), Is.EqualTo(0xFE));
            machine.Bus.WriteMemory(0xBFE201, 0x03);
            machine.Bus.WriteMemory(0xBFE001, 0x02);
            Assert.That(machine.Bus.ReadMemory16(0x4000), Is.EqualTo(0x1234), "memory is kept");
        }

        [Test]
        public void ResetByATypedCode_LetsTheMachineGoAgain()
        {
            // On the on-screen keyboard Ctrl and one Amiga key stay down and the other one is tapped: the
            // key goes down in the middle of an instruction.
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.PressKey(0x63);
            machine.PressKey(0x66);
            Assert.That(reader.Next(), Is.EqualTo(0x63));
            Assert.That(reader.Next(), Is.EqualTo(0x66));
            machine.SendKeyCode(0x67);
            TestRom.RunClocks(machine, 100 * KeyboardReader.ClocksPerMillisecond);
            Assert.That(machine.Processor.State.HaltedFlag, Is.Zero);
            Assert.That(machine.Processor.State.PC, Is.EqualTo(TestRom.Code));
            Assert.That(reader.Next(1300), Is.EqualTo(0xFF));
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
        }

        [Test]
        public void ResetInstruction_DoesNotReachTheKeyboard_PowerOffDoes()
        {
            // RESET, then a branch to itself.
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(0x4E71, 0x4E70, BranchToSelf));
            KeyboardReader reader = new KeyboardReader(machine);
            reader.PassPowerUp();
            machine.Processor.State.PC = TestRom.Code;
            machine.Run(3);
            machine.PressKey(KeyA);
            Assert.That(reader.Next(), Is.EqualTo(KeyA));
            machine.ColdReset();
            Assert.That(reader.Next(1300), Is.EqualTo(0xFF));
            Assert.That(reader.Next(), Is.EqualTo(0xFD));
        }

        [Test]
        public void Machine_TakesKeys_Codes_AndPointer()
        {
            Amiga500Machine machine = new Amiga500Machine(0, TestRom.With(BranchToSelf));
            Assert.That(machine, Is.InstanceOf<IInputMachine>());
            Assert.That(machine, Is.InstanceOf<IKeyCodeMachine>());
            Assert.That(machine, Is.InstanceOf<IPointerInputMachine>());
        }

        [Test]
        public void TextInput_PressesShiftAroundTheKey()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.TextInput('a');
            machine.TextInput('A');
            int[] expected = { KeyA, KeyA | 0x80, 0x60, KeyA, KeyA | 0x80, 0xE0 };
            for (int i = 0; i < expected.Length; i++) Assert.That(reader.Next(), Is.EqualTo(expected[i]), "code " + i);
        }

        [Test]
        public void TextInput_WhileTheUserHoldsShiftAndAltGr_TypesTheCharacterItself()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.KeyDown(HostKey.LeftShift);
            machine.KeyDown(HostKey.RightAlt);
            machine.TextInput('/');
            int[] expected = { 0x60, 0x65, 0xE0, 0xE5, 0x3A, 0xBA, 0x60, 0x65 };
            for (int i = 0; i < expected.Length; i++) Assert.That(reader.Next(), Is.EqualTo(expected[i]), "code " + i);
        }

        [Test]
        public void PasteQueue_DeliversEveryCharacter_InOrder()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            string text = "";
            for (char c = ' '; c <= '~'; c++) text += c;
            text += "\r\t";
            PasteQueue paste = new PasteQueue(0, 8);
            MachineInputHelper.InjectBatch(machine, text, paste);
            // All at once: the machine, not the pace of the host, keeps them.
            while (paste.PendingCount > 0) paste.Tick(machine);
            bool shift = false;
            for (int i = 0; i < text.Length; i++)
            {
                AsciiHostKeyMap.TryMap(text[i], out HostKey key, out bool wantShift);
                AmigaKeyMap.TryGetCode(key, out byte wanted);
                int code = reader.Next(100);
                while ((code & 0x80) != 0 || code == 0x60)
                {
                    if ((code & 0x7F) == 0x60) shift = code == 0x60;
                    code = reader.Next(100);
                }
                Assert.That(code, Is.EqualTo(wanted), "character " + text[i]);
                Assert.That(shift, Is.EqualTo(wantShift), "Shift for character " + text[i]);
            }
        }

        [Test]
        public void TypedText_WaitsForAProgramThatDoesNotAnswer()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            string text = "abcdefghij";
            for (int i = 0; i < text.Length; i++) machine.TextInput(text[i]);
            // A second is long enough for all twenty codes, twice what the keyboard can hold.
            TestRom.RunClocks(machine, 1000 * KeyboardReader.ClocksPerMillisecond);
            reader.Answer();
            Assert.That(reader.NextWithoutAnswer(1), Is.Not.EqualTo(KeyboardReader.NoCode), "from before");
            Assert.That(reader.Next(), Is.EqualTo(0xF9));
            for (int i = 0; i < text.Length; i++)
            {
                AsciiHostKeyMap.TryMap(text[i], out HostKey key, out _);
                AmigaKeyMap.TryGetCode(key, out byte wanted);
                Assert.That(reader.Next(100), Is.EqualTo(wanted));
                Assert.That(reader.Next(100), Is.EqualTo(wanted | 0x80));
            }
        }

        [Test]
        public void SendKeyCode_HoldsTheKeyForOnePicture()
        {
            Amiga500Machine machine = Ready(out KeyboardReader reader);
            machine.SendKeyCode(0x5A);
            Assert.That(reader.Next(), Is.EqualTo(0x5A));
            Assert.That(machine.Keyboard.IsDown(0x5A), Is.True);
            Assert.That(reader.Next(15), Is.EqualTo(KeyboardReader.NoCode));
            Assert.That(reader.Next(10), Is.EqualTo(0xDA));
        }

        [Test]
        public void OneCallForManyClocks_IsTheSameAsManyCalls()
        {
            AmigaKeyboard awake = new AmigaKeyboard();
            AmigaKeyboard sleeping = new AmigaKeyboard();
            List<(long, bool)> a = Record(awake, out long[] now);
            List<(long, bool)> b = Record(sleeping, out long[] then);
            for (long clock = 1; clock <= 2_000_000; clock++)
            {
                now[0] = clock;
                awake.Clock(new SchedulerTick(0, 0, 1));
            }
            long at = 0;
            while (at < 2_000_000)
            {
                long clocks = sleeping.ClocksUntilWork() + 1;
                at += clocks;
                then[0] = at;
                if (at <= 2_000_000) sleeping.Clock(new SchedulerTick(0, 0, clocks));
            }
            Assert.That(a, Has.Count.GreaterThan(20));
            Assert.That(b, Is.EqualTo(a));
        }

        private static List<long> Falls(Amiga500Machine machine)
        {
            List<long> falls = new List<long>();
            machine.Keyboard.OnClockLine += level => { if (!level) falls.Add(machine.DeviceScheduler!.CurrentTick); };
            return falls;
        }

        private static List<(long, bool)> Record(AmigaKeyboard keyboard, out long[] now)
        {
            List<(long, bool)> seen = new List<(long, bool)>();
            long[] clock = new long[1];
            now = clock;
            keyboard.OnClockLine += level => seen.Add((clock[0], level));
            keyboard.OnDataLine += level => seen.Add((clock[0], level));
            return seen;
        }
    }
}
