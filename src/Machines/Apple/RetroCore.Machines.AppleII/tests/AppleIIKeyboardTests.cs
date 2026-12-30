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
            AppleIIMachine machine = new AppleIIMachine(model);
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
            AppleIIMachine machine = new AppleIIMachine(model);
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
            AppleIIMachine machine = new AppleIIMachine(model);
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
            AppleIIMachine machine = new AppleIIMachine(AppleIIModel.AppleIIe);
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

        private static bool IsAnyKeyDown(AppleIIMachine machine) => (machine.Bus.ReadMemory(0xC010) & 0x80) != 0;
    }
}
