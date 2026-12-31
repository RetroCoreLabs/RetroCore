//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The RESET key and the power switch. Source: Apple II Reference Manual (1979), pages 6 and 36, and
    /// Apple IIe Technical Reference Manual, pages 13 and 91-93.
    /// </summary>
    [TestFixture]
    public class AppleIIResetTests
    {
        // The Monitor ROM of these tests starts at $0300, where there is no program.
        private static AppleIIMachine WithResetVector(AppleIIModel model)
        {
            AppleIIMachine machine = AppleIIBasic.Create(model);
            byte[] monitor = new byte[0x0800];
            monitor[0x07FD] = 0x03;
            machine.LoadMonitorRom(monitor);
            machine.Reset();
            return machine;
        }

        private static void Press(AppleIIMachine machine, params HostKey[] keys)
        {
            IInputMachine input = machine;
            for (int i = 0; i < keys.Length; i++) input.KeyDown(keys[i]);
            for (int i = keys.Length - 1; i >= 0; i--) input.KeyUp(keys[i]);
        }

        private static string Screen(AppleIIMachine machine) => string.Join("\n", machine.ReadScreenText());

        /// <summary>A reset leaves memory alone; only switching the power off empties it.</summary>
        [Test]
        public void Reset_KeepsMemory_AndPowerOffClearsIt()
        {
            AppleIIMachine machine = WithResetVector(AppleIIModel.AppleIIe);
            machine.Memory.MainRam[0x0800] = 0x11;
            machine.Memory.AuxRam[0x0800] = 0x22;
            machine.Bus.ReadMemory(0xC083);
            machine.Bus.ReadMemory(0xC083);
            machine.Bus.WriteMemory(0xD000, 0x33);

            machine.Reset();

            Assert.That(machine.Memory.MainRam[0x0800], Is.EqualTo(0x11), "main memory");
            Assert.That(machine.Memory.AuxRam[0x0800], Is.EqualTo(0x22), "auxiliary memory");
            machine.Bus.ReadMemory(0xC080);
            Assert.That(machine.Bus.ReadMemory(0xD000), Is.EqualTo(0x33), "bank-switched memory");

            machine.ColdReset();

            Assert.That(machine.Memory.MainRam[0x0800], Is.Zero, "main memory after power off");
            Assert.That(machine.Memory.AuxRam[0x0800], Is.Zero, "auxiliary memory after power off");
            machine.Bus.ReadMemory(0xC080);
            Assert.That(machine.Bus.ReadMemory(0xD000), Is.Zero, "bank-switched memory after power off");
        }

        /// <summary>
        /// The RESET key of the ][ is wired straight to the processor (Reference Manual, page 6). The //e takes
        /// it only while CONTROL is down (Technical Reference Manual, page 13).
        /// </summary>
        [TestCase(AppleIIModel.AppleII, false, true)]
        [TestCase(AppleIIModel.AppleIIPlus, false, true)]
        [TestCase(AppleIIModel.AppleIIPlus, true, true)]
        [TestCase(AppleIIModel.AppleIIe, false, false)]
        [TestCase(AppleIIModel.AppleIIe, true, true)]
        [TestCase(AppleIIModel.AppleIIeEnhanced, false, false)]
        [TestCase(AppleIIModel.AppleIIeEnhanced, true, true)]
        public void ResetKey_StartsAtTheResetVector(AppleIIModel model, bool control, bool resets)
        {
            AppleIIMachine machine = WithResetVector(model);
            machine.MOS6502.Registers.State.PC = 0x1234;

            if (control) Press(machine, HostKey.LeftCtrl, HostKey.Pause);
            else Press(machine, HostKey.Pause);

            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(resets ? 0x0300 : 0x1234));
        }

        /// <summary>"You will be returned to the language you were using, with your program and variables intact."</summary>
        [TestCase(typeof(AppleIIPlusMachine))]
        [TestCase(typeof(AppleIIeMachine))]
        [TestCase(typeof(AppleIIeEnhancedMachine))]
        public void ResetKey_KeepsTheBasicProgram(Type model)
        {
            AppleIIMachine machine = AppleIIBasic.Start(model);
            AppleIIBasic.Type(machine, "10 GOTO 10\rRUN\r");

            Press(machine, HostKey.LeftCtrl, HostKey.Pause);
            machine.Run(3_000_000);
            AppleIIBasic.Type(machine, "HOME\rLIST\r");

            Assert.That(Screen(machine), Does.Contain("10  GOTO 10"));
            Assert.That(machine.Memory.MainRam[0x03F4], Is.EqualTo(machine.Memory.MainRam[0x03F3] ^ 0xA5),
                "the check byte of the reset vector (Technical Reference Manual, page 93)");
        }

        /// <summary>Open Apple with CONTROL and RESET forces a cold start: the program is gone (page 93).</summary>
        [Test]
        public void OpenAppleControlReset_ForcesAColdStart()
        {
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIeEnhancedMachine));
            AppleIIBasic.Type(machine, "10 GOTO 10\r");

            IInputMachine input = machine;
            input.KeyDown(HostKey.LeftAlt);
            Press(machine, HostKey.LeftCtrl, HostKey.Pause);
            machine.Run(20_000);
            input.KeyUp(HostKey.LeftAlt);
            machine.Run(3_000_000);

            Assert.That(Screen(machine), Does.Contain("Apple //e"));
            AppleIIBasic.Type(machine, "HOME\rLIST\r");
            Assert.That(Screen(machine), Does.Not.Contain("GOTO"));
        }

        /// <summary>
        /// "On the Apple IIe, you can't use the reset vector to return control to a program in bank-switched memory,
        /// as you could on the Apple II Plus" (Technical Reference Manual, page 81).
        /// </summary>
        [TestCase(AppleIIModel.AppleIIPlus, 0x5678)]
        [TestCase(AppleIIModel.AppleIIe, 0x0300)]
        public void ResetVector_ComesFromTheLanguageCardOnTheIIPlus(AppleIIModel model, int start)
        {
            AppleIIMachine machine = WithResetVector(model);
            Assert.That(machine.SoftSwitches.LcWriteRam, Is.True, "a new machine");
            machine.Bus.ReadMemory(0xC083);
            machine.Bus.ReadMemory(0xC083);
            machine.Bus.WriteMemory(0xFFFC, 0x78);
            machine.Bus.WriteMemory(0xFFFD, 0x56);

            Press(machine, HostKey.LeftCtrl, HostKey.Pause);
            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(start));

            machine.ColdReset();
            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(0x0300), "after power off");
        }

        /// <summary>
        /// A floppy is changed while the program runs on. Only the first one switches the machine off and on,
        /// for that puts the drive card in its slot, which nobody does with the power on; the machine then
        /// starts from the floppy (Technical Reference Manual, page 92).
        /// </summary>
        [Test]
        public void ChangingTheFloppy_LeavesTheProgramAlone()
        {
            AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
            if (!machine.LoadDisk(new byte[DiskIIGcr.DiskImageSize], prodosOrder: false))
            {
                Assert.Ignore(AppleIIFiles.Missing(AppleIIFiles.Rom("3410027A.bin and 3410028A.bin")));
            }
            Assert.That(machine.Memory.MainRam[0x03F4], Is.Zero, "the first floppy switches the machine off and on");

            // Nothing can be read from an empty floppy; the RESET key goes on to BASIC (page 92).
            machine.Run(1_000_000);
            Press(machine, HostKey.Pause);
            machine.Run(1_000_000);
            AppleIIBasic.Type(machine, "10 PRINT 6*7\r");
            uint pc = machine.MOS6502.Registers.State.PC;

            Assert.That(machine.LoadDisk(new byte[DiskIIGcr.DiskImageSize], prodosOrder: false), Is.True);

            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo(pc), "the program runs on");
            AppleIIBasic.Type(machine, "RUN\r");
            Assert.That(Screen(machine), Does.Contain("\n42"));
        }

        /// <summary>The RESET line stops the drive but moves no head: DOS remembers in memory where it stands.</summary>
        [Test]
        public void Reset_LeavesTheDriveHeadWhereItIs()
        {
            DiskIICard card = new DiskIICard(new byte[256]);
            for (byte reg = 1; reg < 8; reg += 2)
            {
                card.ReadIo(9, 0);       // motor on
            card.ReadIo(reg, 0);
                card.ReadIo((byte)(reg - 1), 0);
            }
            int halfTrack = card.HalfTrack;
            Assert.That(halfTrack, Is.GreaterThan(0));
            card.ReadIo(9, 0);

            card.Reset();

            Assert.That(card.HalfTrack, Is.EqualTo(halfTrack));
            Assert.That(card.MotorOn, Is.False);
        }

        /// <summary>The on-screen keyboards have the RESET key, and it sends the key the machine takes as RESET.</summary>
        [TestCase(AppleIIModel.AppleIIPlus)]
        [TestCase(AppleIIModel.AppleIIe)]
        public void OnScreenKeyboard_HasAWorkingResetKey(AppleIIModel model)
        {
            KeyboardLayout layout = ((IVirtualKeyboardMachine)AppleIIBasic.Create(model)).GetKeyboardLayout();
            for (int s = 0; s < layout.Sections.Count; s++)
            {
                KeyboardSection section = layout.Sections[s];
                for (int k = 0; k < section.Keys.Count; k++)
                {
                    KeyDefinition key = section.Keys[k];
                    // The key of the //e is printed "Reset", that of the ][+ "RESET".
                    if (key.Legends.Count == 0
                        || !string.Equals(key.Legends[0].Text, "RESET", System.StringComparison.OrdinalIgnoreCase)) continue;
                    Assert.That(key.Outputs.Count, Is.EqualTo(1));
                    Assert.That(key.Outputs[0].Key, Is.EqualTo(HostKey.Pause));
                    return;
                }
            }
            Assert.Fail("no RESET key");
        }
    }
}
