//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.CPU.MOS6502;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Smoke tests for the Apple II machine — proves the complete NuGet stack
    /// (<c>Abstractions</c> + <c>Common</c> + <c>CPU.Base</c> + <c>CPU.MOS6502</c>
    /// + <c>Machines.Base</c> + <c>Machines.AppleII</c>) composes correctly and
    /// a real 6502 program runs end-to-end.
    /// </summary>
    [TestFixture]
    public class AppleIIMachineTests
    {
        [Test]
        public void Construct_DefaultCpuIsNMOS_BusAndCpuWired()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            Assert.That(machine.MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.NMOS));
            Assert.That(machine.Bus, Is.Not.Null);
            Assert.That(machine.Ram, Is.Not.Null);
            Assert.That(machine.Cpu, Is.SameAs(machine.MOS6502));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Construct_CMOSVariant_IsRecorded()
        {
            AppleIIMachine machine = new AppleIIeEnhancedMachine();
            Assert.That(machine.MOS6502.CpuLevel, Is.EqualTo(CpuLevel6502.CMOS_65C02));
        }

        [Test]
        public void Rom_IsWriteProtected()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            // Writes via the bus into the ROM range are silently dropped — the
            // backing value must be unchanged regardless of what the auto-load
            // left in the ROM. (Older versions of this test asserted ==0 but
            // that only worked when no ROM file was present on disk.)
            byte beforeD000 = machine.Ram.Memory[0xD000];
            byte beforeFFFF = machine.Ram.Memory[0xFFFF];

            machine.Bus.WriteMemory(0xD000, (byte)(beforeD000 ^ 0xFF));
            Assert.That(machine.Ram.Memory[0xD000], Is.EqualTo(beforeD000));

            machine.Bus.WriteMemory(0xFFFF, (byte)(beforeFFFF ^ 0xFF));
            Assert.That(machine.Ram.Memory[0xFFFF], Is.EqualTo(beforeFFFF));

            // But the LoadMonitorRom / LoadSystemRom helpers write directly to
            // InternalRom and bypass the ROM guard.
            byte[] monitor = new byte[0x0800];
            Array.Fill(monitor, (byte)0xAB);
            machine.LoadMonitorRom(monitor);
            Assert.That(machine.Ram.Memory[0xF800], Is.EqualTo((byte)0xAB));
            Assert.That(machine.Ram.Memory[0xFFFF], Is.EqualTo((byte)0xAB));
        }

        [Test]
        public void Ram_IsReadWrite()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            machine.Bus.WriteMemory(0x0300, 0x42);
            Assert.That(machine.Bus.ReadMemory(0x0300), Is.EqualTo((byte)0x42));

            machine.Bus.WriteMemory(0xBFFF, 0x55);
            Assert.That(machine.Bus.ReadMemory(0xBFFF), Is.EqualTo((byte)0x55));
        }

        [Test]
        public void Reset_ReadsPCFromMonitorResetVector()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            // Build a minimal Monitor ROM whose $FFFC/$FFFD points at $FA00.
            byte[] monitor = new byte[0x0800];
            // Offset $03FC within Monitor ROM = $FFFC in the address space.
            monitor[0x07FC] = 0x00;   // $FFFC low byte  = $00
            monitor[0x07FD] = 0xFA;   // $FFFD high byte = $FA
            machine.LoadMonitorRom(monitor);

            machine.Reset();

            Assert.That(machine.MOS6502.Registers.State.PC, Is.EqualTo((ushort)0xFA00));
            Assert.That(machine.MOS6502.Registers.State.SP, Is.EqualTo((byte)0xFD));
            Assert.That(machine.MOS6502.Registers.State.I, Is.True, "Reset sets I so IRQs are masked until the boot ROM clears it.");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Run_RetiresInstructions_FromRamProgram()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            // Monitor ROM vectors reset to $0300 so RAM program runs.
            byte[] monitor = new byte[0x0800];
            monitor[0x07FC] = 0x00;
            monitor[0x07FD] = 0x03;
            machine.LoadMonitorRom(monitor);

            machine.Reset();    // Zeroes RAM before the program is loaded, so load
                                // the program AFTER Reset.

            // RAM program at $0300:
            //   LDA #$42
            //   STA $10
            //   LDX #$AA
            //   NOP
            machine.Bus.WriteMemory(0x0300, 0xA9);  // LDA #
            machine.Bus.WriteMemory(0x0301, 0x42);
            machine.Bus.WriteMemory(0x0302, 0x85);  // STA zp
            machine.Bus.WriteMemory(0x0303, 0x10);
            machine.Bus.WriteMemory(0x0304, 0xA2);  // LDX #
            machine.Bus.WriteMemory(0x0305, 0xAA);
            machine.Bus.WriteMemory(0x0306, 0xEA);  // NOP

            long executed = machine.Run(4);

            Assert.That(executed, Is.EqualTo(4L));
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(machine.MOS6502.Registers.X, Is.EqualTo((byte)0xAA));
            Assert.That(machine.Ram.Memory[0x0010], Is.EqualTo((byte)0x42));
            Assert.That(machine.MOS6502.Registers.PC, Is.EqualTo(0x0307u), "PC should point past the NOP.");
        }

        [Test]
        public void Run_HaltsOnJAM_AndEntersHaltedState()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();

            byte[] monitor = new byte[0x0800];
            monitor[0x07FC] = 0x00;
            monitor[0x07FD] = 0x03;
            machine.LoadMonitorRom(monitor);

            machine.Reset();
            // $0300: JAM ($02) — halts the CPU. Written AFTER Reset so it survives.
            machine.Bus.WriteMemory(0x0300, 0x02);

            long executed = machine.Run(100);

            Assert.That(executed, Is.EqualTo(1L), "CPU halts after retiring the JAM opcode.");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Halted));
        }

        [Test]
        public void Run_ZeroMax_Noop()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            long executed = machine.Run(0);
            Assert.That(executed, Is.EqualTo(0L));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void LoadMonitorRom_WrongSize_Throws()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            Assert.Throws<ArgumentException>(() => machine.LoadMonitorRom(new byte[100]));
        }

        [Test]
        public void LoadSystemRom_LoadsInto_D000()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            byte beforeF800 = machine.Ram.Memory[0xF800];  // whatever auto-load put there — may or may not be 0x00.

            byte[] system = new byte[0x2800];
            Array.Fill(system, (byte)0x5A);
            machine.LoadSystemRom(system);

            Assert.That(machine.Ram.Memory[0xD000], Is.EqualTo((byte)0x5A));
            Assert.That(machine.Ram.Memory[0xF7FF], Is.EqualTo((byte)0x5A));
            // Monitor region ($F800+) must stay untouched.
            Assert.That(machine.Ram.Memory[0xF800], Is.EqualTo(beforeF800));
        }

        /// <summary>
        /// The Apple II text cursor is screen code <c>$60</c> — a SPACE
        /// (<c>$20</c>) with the FLASH attribute (bit 6) set. In primary
        /// character mode the video hardware masks <c>$40-$7F</c> with
        /// <c>$3F</c> before the character-ROM lookup, so <c>$60</c> maps to
        /// ROM glyph <c>$20</c> (a blank space) and the cursor is a solid
        /// blinking block. A real Apple IIe video ROM stores the backtick at
        /// ROM index <c>$60</c>, so WITHOUT the mask the cursor wrongly renders
        /// as a "`" and leaves backtick residue while editing. This test
        /// renders the cursor cell and asserts every pixel in the 7×8 cell is
        /// the SAME colour (a uniform block), never a glyph shape.
        /// </summary>
        [Test]
        public void Cursor_ScreenCode60_RendersAsUniformBlock_NotBacktick()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            machine.Reset();

            // Place the flashing-space cursor ($60) at row 0, column 0 — that
            // cell occupies framebuffer pixels x = 0..6, y = 0..7. Fill the rest
            // of the row with normal spaces ($A0) so nothing bleeds in.
            for (int col = 0; col < 40; col++)
            {
                machine.Bus.WriteMemory((uint)(0x0400 + col), 0xA0);
            }
            machine.Bus.WriteMemory(0x0400, 0x60);

            // Render a frame and read back the 560×192 ARGB buffer (a dot is two wide).
            machine.Video.RenderFrame();
            uint[]? fb = machine.Video.GetDisplayBuffer();
            Assert.That(fb, Is.Not.Null);

            // The cursor cell must be a uniform block: every pixel identical
            // (all background or all foreground depending on the flash phase).
            uint first = fb![0];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 7; x++)
                {
                    uint px = fb[y * 560 + (x * 2)];
                    Assert.That(px, Is.EqualTo(first),
                        $"Cursor cell pixel ({x},{y}) differs — the $60 cursor is rendering a glyph (backtick) instead of a solid block.");
                }
            }

            // Sanity: a normal letter ('A' = $C1) at column 1 must NOT be a
            // uniform block — otherwise the test would pass on a blank screen.
            machine.Bus.WriteMemory(0x0401, 0xC1);
            machine.Video.RenderFrame();
            fb = machine.Video.GetDisplayBuffer();
            bool letterHasVariation = false;
            uint letterFirst = fb![14];  // column 1 starts at dot 7.
            for (int y = 0; y < 8 && !letterHasVariation; y++)
            {
                for (int x = 7; x < 14; x++)
                {
                    if (fb[y * 560 + (x * 2)] != letterFirst) { letterHasVariation = true; break; }
                }
            }
            Assert.That(letterHasVariation, Is.True, "The 'A' glyph should not be a uniform block — renderer sanity check.");
        }

        /// <summary>
        /// The AppleII <c>[MachineRom]</c> manifest must resolve a real system ROM
        /// from the machine's <c>ROMs</c> folder via the generic <see cref="RomManager"/>.
        /// A 12 KB BASIC+Monitor image satisfies the required "system" slot; the
        /// optional "video" slot is missing but NOT critical.
        /// </summary>
        [Test]
        public void RomManifest_SystemPresent_Resolves_VideoOptionalMissing()
        {
            string root = Path.Combine(Path.GetTempPath(), "RetroCore-AppleII-Rom-" + Guid.NewGuid().ToString("N"));
            string romsDir = Path.Combine(root, "ROMs");
            Directory.CreateDirectory(romsDir);
            try
            {
                // 12 KB (0x3000) is one of the accepted system-ROM sizes.
                File.WriteAllBytes(Path.Combine(romsDir, "apple.rom"), new byte[0x3000]);

                IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(AppleIIPlusMachine), null, root);

                RomSlotResult system = FindSlot(report, "system");
                RomSlotResult video = FindSlot(report, "video");

                Assert.That(system.State, Is.EqualTo(RomSlotState.Resolved));
                Assert.That(system.IsSatisfied, Is.True);
                Assert.That(system.IsCritical, Is.False);
                Assert.That(Path.GetFileName(system.ResolvedPath), Is.EqualTo("apple.rom"));

                Assert.That(video.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(video.Required, Is.False);
                Assert.That(video.IsCritical, Is.False, "the video character ROM is optional");
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }

        /// <summary>
        /// With an empty <c>ROMs</c> folder the required "system" slot is missing
        /// and critical — the host start-gate refuses to boot in this state.
        /// </summary>
        [Test]
        public void RomManifest_NoSystemRom_IsCritical()
        {
            string root = Path.Combine(Path.GetTempPath(), "RetroCore-AppleII-Rom-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "ROMs"));
            try
            {
                IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(AppleIIPlusMachine), null, root);

                RomSlotResult system = FindSlot(report, "system");
                Assert.That(system.State, Is.EqualTo(RomSlotState.Missing));
                Assert.That(system.IsCritical, Is.True);
            }
            finally
            {
                try { Directory.Delete(root, recursive: true); } catch { }
            }
        }

        private static RomSlotResult FindSlot(IReadOnlyList<RomSlotResult> report, string slot)
        {
            for (int i = 0; i < report.Count; i++)
            {
                if (string.Equals(report[i].Slot, slot, StringComparison.OrdinalIgnoreCase)) return report[i];
            }
            throw new AssertionException($"slot '{slot}' not found in report");
        }

        [Test]
        public void GetDeviceName_ReturnsChipName()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            // The new canonical SystemBus returns the chip's Name property,
            // not the legacy conceptual region labels. Keyboard owns
            // $C000-$C01F (first-installed), soft switches own $C020-$C0FF,
            // and the memory map chip owns everything else.
            Assert.That(machine.Bus.GetDeviceName(0x0000), Is.EqualTo("AppleIIMemoryMap"));
            Assert.That(machine.Bus.GetDeviceName(0xBFFF), Is.EqualTo("AppleIIMemoryMap"));
            Assert.That(machine.Bus.GetDeviceName(0xC000), Is.EqualTo("AppleIIKeyboard"));
            Assert.That(machine.Bus.GetDeviceName(0xC020), Is.EqualTo("AppleIISoftSwitches"));
            Assert.That(machine.Bus.GetDeviceName(0xD000), Is.EqualTo("AppleIIMemoryMap"));
            Assert.That(machine.Bus.GetDeviceName(0xF800), Is.EqualTo("AppleIIMemoryMap"));
        }

        /// <summary>Bus traces are timed by the scheduler, which counts the CPU's cycles.</summary>
        [Test]
        public void TraceClock_CountsTheCpusCycles()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            ulong clock = machine.DebugBuses.Clock!();
            long cycles = machine.Cpu.TotalCycles;

            machine.Run(1000);

            Assert.That(machine.Cpu.TotalCycles, Is.GreaterThan(cycles));
            Assert.That(machine.DebugBuses.Clock() - clock, Is.EqualTo((ulong)(machine.Cpu.TotalCycles - cycles)));
        }
    }
}
