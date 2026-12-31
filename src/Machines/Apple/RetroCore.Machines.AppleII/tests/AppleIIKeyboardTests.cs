//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The keyboard and the addresses of the built-in I/O. Source: Apple II Reference Manual (1979), pages 6, 7
    /// and 98; Apple IIe Technical Reference Manual, pages 12-15 and 187.
    /// </summary>
    [TestFixture]
    public class AppleIIKeyboardTests
    {
        /// <summary>
        /// The board of a ][ selects its I/O in groups of sixteen addresses, so each address of a group does the
        /// same (Reference Manual, page 98).
        /// </summary>
        [TestCase(AppleIIModel.AppleII)]
        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIJPlus)]
        public void II_EveryAddressOfAGroup_DoesTheSame(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            for (uint n = 0; n < 16; n++)
            {
                machine.Keyboard.SetKeyboardInput((byte)'A');
                Assert.That(machine.Bus.ReadMemory(0xC000 + n), Is.EqualTo('A' | 0x80), "$C00" + n.ToString("X"));
                if ((n & 1) == 0) machine.Bus.ReadMemory(0xC010 + n);
                else machine.Bus.WriteMemory(0xC010 + n, 0);
                Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo((byte)'A'), "strobe after $C01" + n.ToString("X"));

                bool cone = machine.Speaker.ConeUp;
                machine.Bus.ReadMemory(0xC030 + n);
                Assert.That(machine.Speaker.ConeUp, Is.Not.EqualTo(cone), "read of $C03" + n.ToString("X"));
                machine.Bus.WriteMemory(0xC030 + n, 0);
                Assert.That(machine.Speaker.ConeUp, Is.EqualTo(cone), "write to $C03" + n.ToString("X"));
            }
        }

        /// <summary>
        /// The game inputs come from one chip with three address lines, so $C068-$C06F are $C060-$C067 again
        /// (Reference Manual, page 99; Technical Reference Manual, page 190).
        /// </summary>
        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIe)]
        public void GameInputs_AreThereTwice(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            machine.SoftSwitches.SetButton(1, true);
            machine.Bus.ReadMemory(0xC070);      // starts the paddle timers
            Assert.That(machine.Bus.ReadMemory(0xC06A) & 0x80, Is.EqualTo(0x80), "button 1");
            Assert.That(machine.Bus.ReadMemory(0xC06B) & 0x80, Is.Zero, "button 2");
            Assert.That(machine.Bus.ReadMemory(0xC06C) & 0x80, Is.EqualTo(0x80), "paddle 0");
        }

        /// <summary>
        /// Bit 7 of $C010 is 1 while a key is down, on a //e only (Technical Reference Manual, page 12). The
        /// ][ has nothing there but the strobe (Reference Manual, page 6).
        /// </summary>
        [TestCase(AppleIIModel.AppleIIe, true)]
        [TestCase(AppleIIModel.AppleIIPlus, false)]
        public void AnyKeyDown_IsSetWhileAKeyIsDown(AppleIIModel model, bool shown)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            IInputMachine input = machine;

            input.KeyDown(HostKey.A);
            input.KeyDown(HostKey.S);
            input.KeyUp(HostKey.A);
            Assert.That(IsAnyKeyDown(machine), Is.EqualTo(shown), "S is still down");
            input.KeyUp(HostKey.S);
            Assert.That(IsAnyKeyDown(machine), Is.False, "all keys up");

            input.KeyDown(HostKey.F5);
            Assert.That(IsAnyKeyDown(machine), Is.False, "a key the Apple does not have");
        }

        /// <summary>A pasted or typed character has no end of its own; its key goes up by itself.</summary>
        [Test]
        public void AnyKeyDown_EndsAfterATypedCharacter()
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIe);
            ((IInputMachine)machine).TextInput('a');
            Assert.That(IsAnyKeyDown(machine), Is.True);

            // JMP $0300, three cycles each: a tenth of a second.
            machine.Bus.WriteMemory(0x0300, 0x4C);
            machine.Bus.WriteMemory(0x0301, 0x00);
            machine.Bus.WriteMemory(0x0302, 0x03);
            machine.MOS6502.Registers.State.PC = 0x0300;
            machine.Cpu.TurboMode = true;
            machine.Run((int)(AppleIIClock.CpuHz / 30));

            Assert.That(IsAnyKeyDown(machine), Is.False);
        }

        /// <summary>
        /// CONTROL on a //e: Table 2-3 of the Technical Reference Manual, pages 14 and 15. The columns "Control"
        /// and "Both" give the same for each of these keys.
        /// </summary>
        [TestCase(HostKey.D2, 0x00)]
        [TestCase(HostKey.D6, 0x1E)]
        [TestCase(HostKey.OemMinus, 0x1F)]
        [TestCase(HostKey.Oem4, 0x1B)]
        [TestCase(HostKey.Oem5, 0x1C)]
        [TestCase(HostKey.Oem6, 0x1D)]
        [TestCase(HostKey.G, 0x07)]
        public void IIe_Control_GivesTheControlCodes(HostKey key, int code)
        {
            for (int column = 0; column < 2; column++)
            {
                bool shift = column == 1;
                AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIe);
                IInputMachine input = machine;
                input.KeyDown(HostKey.LeftCtrl);
                if (shift) input.KeyDown(HostKey.LeftShift);
                input.KeyDown(key);
                Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(code | 0x80), "shift " + shift);
            }
        }

        /// <summary>The other keys give the same with CONTROL as without (the same table).</summary>
        [TestCase(HostKey.D3, false, '3')]
        [TestCase(HostKey.D3, true, '#')]
        [TestCase(HostKey.OemComma, false, ',')]
        [TestCase(HostKey.OemPlus, true, '+')]
        [TestCase(HostKey.Oem7, false, '\'')]
        public void IIe_Control_LeavesTheOtherKeysAlone(HostKey key, bool shift, char character)
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIe);
            IInputMachine input = machine;
            input.KeyDown(HostKey.LeftCtrl);
            if (shift) input.KeyDown(HostKey.LeftShift);
            input.KeyDown(key);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(character | 0x80));
        }

        /// <summary>
        /// The on-screen keyboard sends the character of its key while CONTROL is down. A letter is not taken
        /// that way: its key has come already.
        /// </summary>
        [Test]
        public void IIe_Control_WorksFromTheOnScreenKeyboard()
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIe);
            IInputMachine input = machine;
            input.KeyDown(HostKey.LeftCtrl);
            input.TextInput(']');
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0x9D));
            input.TextInput('g');
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(0x9D));
        }

        /// <summary>
        /// The ][ has ^, ] and @ on the letters N, M and P (Reference Manual, Table 2, page 7). CONTROL changes no
        /// other key but the letters.
        /// </summary>
        [TestCase(HostKey.N, true, false, 0xDE)]
        [TestCase(HostKey.N, true, true, 0x9E)]
        [TestCase(HostKey.M, true, false, 0xDD)]
        [TestCase(HostKey.M, true, true, 0x9D)]
        [TestCase(HostKey.P, true, false, 0xC0)]
        [TestCase(HostKey.P, true, true, 0x80)]
        [TestCase(HostKey.P, false, true, 0x90)]
        [TestCase(HostKey.G, true, true, 0x87)]
        [TestCase(HostKey.D6, false, true, 0xB6)]
        public void II_ShiftAndControl_FollowItsTable(HostKey key, bool shift, bool control, int code)
        {
            AppleIIMachine machine = AppleIIBasic.Create(AppleIIModel.AppleIIPlus);
            IInputMachine input = machine;
            if (control) input.KeyDown(HostKey.LeftCtrl);
            if (shift) input.KeyDown(HostKey.LeftShift);
            input.KeyDown(key);
            Assert.That(machine.Bus.ReadMemory(0xC000), Is.EqualTo(code));
        }

        private static bool IsAnyKeyDown(AppleIIMachine machine) => (machine.Bus.ReadMemory(0xC010) & 0x80) != 0;
    }
}
