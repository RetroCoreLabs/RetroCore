//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.CPU.Z80;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Rom;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The ZX Spectrum +2 (Amstrad, 1986): the board of the 128 with its own ROMs and two joystick sockets.
    /// </summary>
    /// <remarks>
    /// Sources of the expected values: "Spectrum +2 Service Manual" (Amstrad), "ZX Spectrum +2" manual (Amstrad 1986)
    /// and the comp.sys.sinclair FAQ, "128K ZX Spectrum Reference". The tests that need the two ROM files of the +2
    /// are left out cleanly when the files are not there.
    /// </remarks>
    [TestFixture]
    public sealed class ZXSpectrumPlus2Tests
    {
        private const string NoRoms = "+2 ROMs (plus2-0.rom + plus2-1.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.";

        /// <summary>
        /// The machine of the list is a +2: 128 KB, the sound chip, and the clock of the service manual, page 2
        /// ("Z80A running at 3.54690 MHz").
        /// </summary>
        [Test]
        public void TheMachineOfTheList_IsAPlus2()
        {
            ZXSpectrumPlus2Machine m = new ZXSpectrumPlus2Machine();

            Assert.That(m.Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus2));
            Assert.That(m.Config.RamSizeKB, Is.EqualTo(128));
            Assert.That(m.Config.HasAy, Is.True);
            Assert.That(m.Config.HasResetButton, Is.True);
            Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
            Assert.That(m.CpuClockHz, Is.EqualTo(3_546_900));
            Assert.That(m.Mixer.ChipCount, Is.EqualTo(2), "beeper and sound chip");
            Assert.That(new ZXSpectrumMachine("+2").Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus2));
        }

        /// <summary>
        /// One scheduler tick is one T-state of the processor, and the ULA asks for an interrupt every 70908 T-states:
        /// 228 T-states a line, 311 lines (comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "The ZX
        /// Spectrum 128K / +2").
        /// </summary>
        [Test]
        public void TheChipsRunFromTheScheduler_AndAFrameIs70908TStates()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+2");
            m.Bus.WriteMemory(0x9000, 0x18);   // JR to itself
            m.Bus.WriteMemory(0x9001, 0xFE);
            m.Z80.Registers.PC = 0x9000;

            List<long> interrupts = new List<long>();
            m.Ula.OnInterruptRaised += () => interrupts.Add(m.DeviceScheduler!.CurrentTick);
            long cycles0 = m.Cpu.TotalCycles;
            long ticks0 = m.DeviceScheduler!.CurrentTick;
            while (m.Cpu.TotalCycles - cycles0 < 3_546_900) m.Run(1000);

            Assert.That(m.DeviceScheduler.CurrentTick - ticks0, Is.EqualTo(m.Cpu.TotalCycles - cycles0), "ticks and T-states");
            Assert.That(interrupts, Has.Count.EqualTo(50).Or.Count.EqualTo(51), "3546900 / 70908 is 50.02 frames a second");
            for (int i = 1; i < interrupts.Count; i++)
            {
                Assert.That(interrupts[i] - interrupts[i - 1], Is.EqualTo(228 * 311), "frame " + i);
            }
        }

        /// <summary>
        /// Port <c>$7FFD</c> switches the memory at <c>$C000</c> as on the 128: "The eight RAM pages (0-7) are mapped
        /// into the top 16K", "RAM page 5 is also mapped into the range 4000h-7FFFh, and RAM page 2 is mapped to range
        /// 8000h-BFFFh" ("ZX Spectrum +2" manual, page 166).
        /// </summary>
        [Test]
        public void ThePagingPort_SwitchesTheBankAtC000()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+2");

            for (byte bank = 0; bank < 8; bank++)
            {
                m.Bus.WriteIO(0x7FFD, bank);
                m.Bus.WriteMemory(0xC000, (byte)(0xA0 + bank));
            }
            for (byte bank = 0; bank < 8; bank++)
            {
                m.Bus.WriteIO(0x7FFD, bank);
                Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA0 + bank), "bank " + bank);
            }
            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(0xA5), "bank 5 is also at $4000");
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0xA2), "bank 2 is also at $8000");
        }

        /// <summary>
        /// The +2 starts with its two sockets, and they read as the manual says (page 139): IN 61438 "reads the
        /// half-row 0 to 6 (and JOYSTICK 1)", IN 63486 "reads the half-row 1 to 5 (and JOYSTICK 2)"; "For JOYSTICK 1,
        /// bit 0 is fire, bit 1 is up, bit 2 is down, bit 3 is right and bit 4 is left. For JOYSTICK 2, bit 0 is left,
        /// bit 1 is right, bit 2 is down, bit 3 is up and bit 4 is fire." A bit is 0 when the switch is closed.
        /// </summary>
        [Test]
        public void TheTwoSockets_AreThereAtTheStart_AndReadAsTheManualSays()
        {
            ZXSpectrumMachine m = new ZXSpectrumPlus2Machine();
            IReadOnlyList<ControllerPort> ports = m.ControllerPorts.Ports;

            Assert.That(m.JoystickDevice.Interface, Is.EqualTo(ZXSpectrumJoystickInterface.Sinclair));
            Assert.That(ports, Has.Count.EqualTo(2));
            Assert.That(ports[0].Id, Is.EqualTo("sinclair1"));
            Assert.That(ports[1].Id, Is.EqualTo("sinclair2"));

            (ControllerDirections Direction, bool Fire, int Bit1, int Bit2)[] switches =
            {
                (ControllerDirections.None, true, 0, 4),
                (ControllerDirections.Up, false, 1, 3),
                (ControllerDirections.Down, false, 2, 2),
                (ControllerDirections.Right, false, 3, 1),
                (ControllerDirections.Left, false, 4, 0),
            };
            for (int i = 0; i < switches.Length; i++)
            {
                ControllerPortState held = new ControllerPortState(switches[i].Direction, switches[i].Fire ? 1 : 0, 0, 0);
                ControllerPortState free = new ControllerPortState(ControllerDirections.None, 0, 0, 0);

                ports[0].Set(held);
                Assert.That(m.Bus.ReadIO(61438) & 0x1F, Is.EqualTo(0x1F & ~(1 << switches[i].Bit1)), "JOYSTICK 1, " + switches[i].Direction);
                Assert.That(m.Bus.ReadIO(63486) & 0x1F, Is.EqualTo(0x1F), "JOYSTICK 1 is not in the half-row 1 to 5");
                ports[0].Set(free);

                ports[1].Set(held);
                Assert.That(m.Bus.ReadIO(63486) & 0x1F, Is.EqualTo(0x1F & ~(1 << switches[i].Bit2)), "JOYSTICK 2, " + switches[i].Direction);
                Assert.That(m.Bus.ReadIO(61438) & 0x1F, Is.EqualTo(0x1F), "JOYSTICK 2 is not in the half-row 0 to 6");
                ports[1].Set(free);
            }
        }

        /// <summary>
        /// The joystick setting of the +2 has the sockets as its default, so a host that sends every default leaves
        /// them plugged in; the other machines keep the Kempston.
        /// </summary>
        [Test]
        public void TheJoystickSetting_StartsWithTheSockets_OnThePlus2Only()
        {
            Assert.That(JoystickDefault(typeof(ZXSpectrumPlus2Machine)), Is.EqualTo("sinclair"));
            Assert.That(JoystickDefault(typeof(ZXSpectrum128Machine)), Is.EqualTo("kempston"));
            Assert.That(JoystickDefault(typeof(ZXSpectrum16KMachine)), Is.EqualTo("kempston"));

            ZXSpectrumMachine m = new ZXSpectrumPlus2Machine();
            m.ConfigureFromArgs(new[] { "--joystick=" + JoystickDefault(typeof(ZXSpectrumPlus2Machine)) });
            Assert.That(m.JoystickDevice.Interface, Is.EqualTo(ZXSpectrumJoystickInterface.Sinclair));
            m.ConfigureFromArgs(new[] { "--joystick=kempston" });
            Assert.That(m.JoystickDevice.Interface, Is.EqualTo(ZXSpectrumJoystickInterface.Kempston), "a Kempston can still be plugged in");
        }

        /// <summary>
        /// The +2 starts in its menu, with the four lines of the manual (page 15): Tape Loader, 128 BASIC, Calculator
        /// and 48 BASIC.
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void WithItsRoms_ThePlus2StartsInItsMenu()
        {
            if (!ZXSpectrumRoms.HasPlus2Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+2");
            string screen = RunToTheMenu(m);

            Assert.That(screen, Does.Contain("Tape Loader"));
            Assert.That(screen, Does.Contain("128 BASIC"));
            Assert.That(screen, Does.Contain("Calculator"));
            Assert.That(screen, Does.Contain("48 BASIC"));
        }

        /// <summary>
        /// "48 BASIC" of the menu gives the 48 BASIC of the +2, whose line on the screen is "© 1982 Amstrad" (manual,
        /// page 29), and the extra memory can then not be used (same page): a write to the paging port changes nothing.
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void WithItsRoms_48BasicOfTheMenu_Works()
        {
            if (!ZXSpectrumRoms.HasPlus2Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine("+2");
            RunToTheMenu(m);

            // The fourth line of the menu: cursor down is CAPS SHIFT and 6.
            for (int i = 0; i < 3; i++) ZXTestKeys.CapsKey(m, HostKey.D6);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            for (int i = 0; i < 12; i++) m.Run(250_000);

            string screen = string.Join("\n", m.ReadScreenText());
            TestContext.Out.WriteLine("port $7FFD = $" + m.CaptureState().Port7FFD.ToString("X2") + "\n" + screen);
            Assert.That(screen, Does.Contain("1982 Amstrad"));

            byte before = m.Bus.ReadMemory(0xC000);
            m.Bus.WriteMemory(0xC000, (byte)(before ^ 0xFF));
            m.Bus.WriteIO(0x7FFD, 0x01);
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo((byte)(before ^ 0xFF)), "the paging is locked in 48 BASIC");
            m.Bus.WriteMemory(0xC000, before);
        }

        // The setting "joystick" as the host reads it for a machine class.
        private static string JoystickDefault(System.Type machine)
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            string? found = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name != "joystick") continue;
                Assert.That(found, Is.Null, "the setting is listed once");
                found = options[i].Default;
            }
            Assert.That(found, Is.Not.Null, "the machine has the setting");
            return found!;
        }

        // Runs from power-on until the menu is drawn, and gives the screen as text.
        private static string RunToTheMenu(ZXSpectrumMachine m)
        {
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);
            return string.Join("\n", m.ReadScreenText());
        }
    }
}
