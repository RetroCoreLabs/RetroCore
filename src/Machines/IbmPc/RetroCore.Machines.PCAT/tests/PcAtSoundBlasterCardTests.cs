//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Chips.Creative;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The Sound Blaster 2.0 (card sb20) in the PC/AT card list: what happens without its DSP
    /// program, and the clash with the adlib setting at ports 388h-389h.
    /// </summary>
    [TestFixture]
    public class PcAtSoundBlasterCardTests
    {
        /// <summary>
        /// When the DSP program cannot be found the slot is left empty, and the problem names the
        /// file, the shared ROM folder and the script that builds it.
        /// </summary>
        [Test]
        public void WithoutItsDspProgram_TheSlotIsLeftEmpty_AndTheProblemSaysWhatIsMissing()
        {
            PcAt486Machine machine = new PcAt486Machine();
            string missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid().ToString("N"), SoundBlaster20.DspRomFile);
            machine.ConfigureFromArgs(new[] { "--rom:sb20.dsp=" + missing, "--isa3=sb20" });
            IReadOnlyList<string> problems = machine.CardSetupProblems();
            bool empty = machine.Isa.CardIn(3) == null;
            machine.Dispose();

            Assert.That(empty, Is.True);
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.StartWith("Slot 3 (Sound Blaster 2.0"));
            Assert.That(problems[0], Does.Contain(SoundBlaster20.DspRomFile));
            Assert.That(problems[0], Does.Contain("IsaCards"));
            Assert.That(problems[0], Does.Contain("build-sb-dsp-rom.ps1"));
            Assert.That(problems[0], Does.EndWith("The slot is left empty."));
        }

        /// <summary>
        /// The card details for a Sound Blaster in a slot say the DSP program is missing, with the
        /// file name, the shared ROM folder and the command that builds it, when the --rom:
        /// setting names a file that is not there.
        /// </summary>
        [Test]
        public void CardDetails_WithoutTheDspProgram_SaysItIsMissing_AndHowToMakeIt()
        {
            PcAt486Machine machine = new PcAt486Machine();
            string missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-such-folder-" + Guid.NewGuid().ToString("N"), SoundBlaster20.DspRomFile);
            machine.ConfigureFromArgs(new[] { "--rom:sb20.dsp=" + missing });
            IsaCardSetup setup = machine.DefaultCardSetup();
            setup.SetCard(4, SoundBlaster20.CardId);
            string details = machine.CardDetails(setup, 4);
            machine.Dispose();

            Assert.That(details, Does.StartWith("DSP program missing: "));
            Assert.That(details, Does.Contain(SoundBlaster20.DspRomFile));
            Assert.That(details, Does.Contain("IsaCards"));
            Assert.That(details, Does.Contain("--rom:sb20.dsp=PATH"));
            Assert.That(details, Does.Contain("pwsh src/eng/scripts/build-sb-dsp-rom.ps1"));
        }

        /// <summary>
        /// The card details for a Sound Blaster in a slot say the DSP program was found, and where,
        /// when the --rom: setting names the real file. Needs sbv202.bin in the shared ROM folder
        /// (built by src/eng/scripts/build-sb-dsp-rom.ps1); it is not shipped.
        /// </summary>
        [Test]
        public void CardDetails_WithTheDspProgram_SaysItWasFound_AndWhere()
        {
            string real = System.IO.Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachinesRoot(),
                IsaCardRoms.SharedFolderName, RetroCore.Abstractions.Paths.RetroCorePaths.RomsSubfolder, "sb20", SoundBlaster20.DspRomFile);
            Assert.That(System.IO.File.Exists(real), Is.True, "this test needs the DSP program at " + real);
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--rom:sb20.dsp=" + real });
            IsaCardSetup setup = machine.DefaultCardSetup();
            setup.SetCard(4, SoundBlaster20.CardId);
            string details = machine.CardDetails(setup, 4);
            machine.Dispose();

            Assert.That(details, Does.StartWith("DSP program found: "));
            Assert.That(details, Does.Contain(SoundBlaster20.DspRomFile));
        }

        /// <summary>
        /// With the older adlib setting on and a Sound Blaster in the card list, only one of the
        /// two is fitted: both would answer at 388h-389h. Since 2026-11-18 the adlib setting is a
        /// card in a slot of the list (the highest free one, 4), so the rule of any card list holds:
        /// the card in the lower slot (the Sound Blaster in 3) is fitted and the AdLib card in
        /// slot 4 is left out (until then the AdLib card went in first and the Sound Blaster was
        /// left out).
        /// </summary>
        [Test]
        public void WithTheAdLibSettingOn_TheCardInTheHigherSlotIsLeftOut()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--adlib=true", "--isa3=sb20" });
            IReadOnlyList<string> problems = machine.CardSetupProblems();
            bool soundBlasterIn3 = machine.Isa.CardIn(3) is SoundBlaster20;
            bool empty = machine.Isa.CardIn(4) == null;
            machine.Dispose();

            Assert.That(soundBlasterIn3, Is.True);
            Assert.That(empty, Is.True);
            Assert.That(problems.Count, Is.EqualTo(1));
            Assert.That(problems[0], Does.Contain("388h-389h"));
        }
    }

    /// <summary>
    /// The Sound Blaster 2.0 running Creative's real DSP 2.02 program in a PC/AT: the reset and
    /// version command through the machine's ports, and an 8-bit DMA block from memory through
    /// the 8237's channel 1 onto the DAC, ending with IRQ 7 at the 8259.
    /// </summary>
    /// <remarks>
    /// Needs sbv202.bin, built by src/eng/scripts/build-sb-dsp-rom.ps1, where the machine looks
    /// for it (the shared PC card ROM folder, machines folder\IsaCards\ROMs, or a folder under
    /// it). [Explicit] because of that file; it FAILS with the machine's own problem text when
    /// the file is missing. The PC side follows Creative's "Sound Blaster Series Hardware
    /// Programming Guide", chapter 2, and the 8237 is programmed as in PcAtDmaPeripheralTests.
    /// </remarks>
    [TestFixture]
    [Explicit("Needs Creative's DSP program sbv202.bin, built by src/eng/scripts/build-sb-dsp-rom.ps1.")]
    public class PcAtSoundBlasterDspProgramTests
    {
        private const ushort Base = 0x220;

        /// <summary>
        /// Reset gives AAh, E1h gives 2 and 2 (DSP 2.02), all through the machine's I/O bus.
        /// </summary>
        [Test]
        public void ResetAndVersion_ThroughTheMachinesPorts()
        {
            PcAt486Machine machine = Fit();
            try
            {
                ResetDsp(machine);
                WriteDsp(machine, 0xE1);
                Assert.That(ReadDsp(machine), Is.EqualTo(2));
                Assert.That(ReadDsp(machine), Is.EqualTo(2));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// Windows 95's driver resets the DSP with OUT 1, two INs of the reset port, XOR AL,AL,
        /// OUT 0 (MSSBLST.VXD) run by the CPU on the 486 CS4031 board with its ISA timing
        /// (index 06h = 24h, 07h = 0Ah, the data sheet's normal ISA timing at 25 MHz): the DSP
        /// sees a reset long enough for its 8051 and answers AAh. Before the board charged its
        /// ISA cycles this sometimes stopped with "the DSP reset was held for 1 machine cycle(s)".
        /// </summary>
        /// <param name="startClock">
        /// CPU clocks run (devices clocked) before the sequence, so the reset falls at different
        /// places against the card's 1 MHz machine cycle.
        /// </param>
        [TestCase(0)]
        [TestCase(7)]
        [TestCase(13)]
        [TestCase(19)]
        public void DriverResetSequence_OnTheCs4031Board_ResetsTheDsp(int startClock)
        {
            PcAt486Cs4031Machine machine = new PcAt486Cs4031Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { "--isa3=sb20" });
                Assert.That(machine.Isa.CardIn(3), Is.Not.Null, string.Join(" ", machine.CardSetupProblems()));
                WriteChipset(machine, 0x05, 0x05);
                WriteChipset(machine, 0x06, 0x24);
                WriteChipset(machine, 0x07, 0x0A);
                WriteChipset(machine, 0x12, 0x02);   // bank 0, 1M deep chips from 0: code in DRAM
                byte[] code = { 0xB0, 0x01, 0xEE, 0xEC, 0xEC, 0x30, 0xC0, 0xEE };
                for (int i = 0; i < code.Length; i++)
                {
                    machine.Bus.WriteMemory(0x2000u + (uint)i, code[i]);
                }
                machine.DeviceScheduler!.ProcessTicks(startClock);
                machine.Cpu80x86.Registers.State.CS = 0x0000;
                machine.Cpu80x86.Registers.State.EIP = 0x2000;
                machine.Cpu80x86.Registers.State.EDX = Base + 0x6;
                for (int i = 0; i < 6; i++)
                {
                    int cycles = machine.Cpu80x86.ExecuteOne();
                    machine.DeviceScheduler!.ProcessTicks(cycles);
                }
                Assert.That(ReadDsp(machine), Is.EqualTo(0xAA), "the DSP's answer to a reset");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// 16 bytes at physical 12340h, channel 1 set to single mode, memory to card; speaker on,
        /// 10 kHz, command 14h: every byte reaches the DAC in order, and the end of the block
        /// raises IRQ 7 at the first 8259.
        /// </summary>
        [Test]
        public void DmaBlock_ThroughThe8237_PlaysOnTheDac_AndRaisesIrq7()
        {
            PcAt486Machine machine = Fit();
            try
            {
                SoundBlaster20 card = machine.SoundBlasterCard(0)!;
                InitInterruptControllers(machine);
                byte[] block = new byte[16];
                for (int i = 0; i < block.Length; i++)
                {
                    block[i] = (byte)(0x11 * (i + 1) - 0x08);
                    machine.Bus.WriteMemory((uint)(0x12340 + i), block[i]);
                }
                // 8237A: mask channel 1, clear the flip-flop, mode 49h (single, increment, read),
                // address 2340h, page 01h, count 15, unmask.
                machine.Bus.WriteIO(0x0A, 0x05);
                machine.Bus.WriteIO(0x0C, 0x00);
                machine.Bus.WriteIO(0x0B, 0x49);
                machine.Bus.WriteIO(0x02, 0x40);
                machine.Bus.WriteIO(0x02, 0x23);
                machine.Bus.WriteIO(0x83, 0x01);
                machine.Bus.WriteIO(0x03, (byte)(block.Length - 1));
                machine.Bus.WriteIO(0x03, 0x00);
                machine.Bus.WriteIO(0x0A, 0x01);

                ResetDsp(machine);
                WriteDsp(machine, 0xD1);
                WriteDsp(machine, 0x40);
                WriteDsp(machine, 0x9C);
                WriteDsp(machine, 0x14);
                WriteDsp(machine, (byte)(block.Length - 1));
                WriteDsp(machine, 0x00);

                List<byte> played = new List<byte>();
                byte last = card.Dac.LastCode;
                bool irq = false;
                for (int t = 0; t < 5_000 && !irq; t++)
                {
                    RunMicroseconds(machine, 1);
                    if (card.Dac.LastCode != last)
                    {
                        last = card.Dac.LastCode;
                        played.Add(last);
                    }
                    irq = card.InterruptAsserted;
                }

                Assert.That(irq, Is.True, "the end of the block interrupts");
                Assert.That(played, Is.EqualTo(block), "each byte on the DAC, in order");
                // OCW3 0Ah: read the interrupt request register (8259A data sheet).
                machine.Bus.WriteIO(0x20, 0x0A);
                Assert.That(machine.Bus.ReadIO(0x20) & 0x80, Is.EqualTo(0x80), "IRQ 7 requested at the 8259");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// With the Sound Blaster in a slot the older adlib setting is left out, with a problem in
        /// plain words that says why (since 2026-11-18; until then it was refused).
        /// </summary>
        [Test]
        public void WithTheSoundBlasterFitted_TheAdLibSettingIsLeftOut()
        {
            PcAt486Machine machine = Fit();
            try
            {
                machine.ConfigureFromArgs(new[] { "--adlib=true" });
                IReadOnlyList<string> problems = machine.CardSetupProblems();
                Assert.That(problems.Count, Is.EqualTo(1));
                Assert.That(problems[0], Does.Contain("adlib=true was left out").And.Contain("388h-389h"));
                Assert.That(machine.AdLibFitted, Is.False);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The Sound Blaster's joystick port (JP1 on) makes the machine list joystick A and B, the
        /// host's pads drive it through the shared game port code, and 201h answers with what the
        /// joysticks show. With JP1 off the machine lists no joystick.
        /// </summary>
        [Test]
        public void JoystickPort_ListsJoysticksAAndB_AndTheHostDrivesIt()
        {
            PcAt486Machine machine = Fit();
            try
            {
                Assert.That(machine.ControllerPorts.Ports.Count, Is.EqualTo(2));
                Assert.That(machine.ControllerPorts.Ports[0].Info.Id, Is.EqualTo("joystickA"));

                RetroCore.Abstractions.Controllers.GamepadInbox pads = new RetroCore.Abstractions.Controllers.GamepadInbox();
                RetroCore.Abstractions.Controllers.ControllerRouter router = new RetroCore.Abstractions.Controllers.ControllerRouter(pads);
                router.Attach(machine);
                pads.Connect(10, "pad 1");
                pads.Publish(10, new RetroCore.Abstractions.Controllers.GamepadState(
                    RetroCore.Abstractions.Controllers.GamepadButtons.South, short.MaxValue, short.MinValue, 0, 0, 0, 0));
                router.Update();

                SoundBlaster20 card = (SoundBlaster20)machine.Isa.CardIn(3)!;
                Assert.That(card.GamePort.Resistance(0), Is.EqualTo(100_000), "A X full right");
                Assert.That(card.GamePort.Resistance(1), Is.EqualTo(0), "A Y full up");
                Assert.That(machine.Bus.ReadIO(0x201) & 0xF0, Is.EqualTo(0xE0), "A #1 down");
            }
            finally
            {
                machine.Dispose();
            }

            PcAt486Machine off = new PcAt486Machine();
            try
            {
                off.ConfigureFromArgs(new[] { "--isa3=sb20,joystick=off" });
                Assert.That(off.Isa.CardIn(3), Is.Not.Null, string.Join(" ", off.CardSetupProblems()));
                Assert.That(off.ControllerPorts.Ports.Count, Is.EqualTo(0));
                Assert.That(off.Bus.ReadIO(0x201), Is.EqualTo((byte)0xFF), "nothing answers");
            }
            finally
            {
                off.Dispose();
            }
        }

        // A PC/AT with the Sound Blaster in slot 3; fails with the machine's problem text when
        // the card could not be fitted.
        private static PcAt486Machine Fit()
        {
            PcAt486Machine machine = new PcAt486Machine();
            machine.ConfigureFromArgs(new[] { "--isa3=sb20" });
            if (machine.Isa.CardIn(3) == null)
            {
                string problems = string.Join(" ", machine.CardSetupProblems());
                machine.Dispose();
                Assert.Fail("The Sound Blaster was not fitted: " + problems);
            }
            return machine;
        }

        // The two 8259s set up as the AT BIOS does, all lines unmasked.
        private static void InitInterruptControllers(PcAt486Machine machine)
        {
            machine.Bus.WriteIO(0x20, 0x11);
            machine.Bus.WriteIO(0x21, 0x08);
            machine.Bus.WriteIO(0x21, 0x04);
            machine.Bus.WriteIO(0x21, 0x01);
            machine.Bus.WriteIO(0x21, 0x00);
            machine.Bus.WriteIO(0xA0, 0x11);
            machine.Bus.WriteIO(0xA1, 0x70);
            machine.Bus.WriteIO(0xA1, 0x02);
            machine.Bus.WriteIO(0xA1, 0x01);
            machine.Bus.WriteIO(0xA1, 0x00);
        }

        private static void WriteChipset(PcAt486Cs4031Machine machine, byte index, byte value)
        {
            machine.Bus.WriteIO(0x22, index);
            machine.Bus.WriteIO(0x23, value);
        }

        private static void ResetDsp(PcAt486Machine machine)
        {
            machine.Bus.WriteIO(Base + 0x6, 1);
            RunMicroseconds(machine, 3);
            machine.Bus.WriteIO(Base + 0x6, 0);
            Assert.That(ReadDsp(machine), Is.EqualTo(0xAA), "the DSP's answer to a reset");
        }

        private static void WriteDsp(PcAt486Machine machine, byte value)
        {
            int waited = 0;
            while ((machine.Bus.ReadIO((ushort)(Base + 0xC)) & 0x80) != 0)
            {
                Assert.That(waited++, Is.LessThan(100_000), "the DSP stayed busy");
                RunMicroseconds(machine, 1);
            }
            machine.Bus.WriteIO(Base + 0xC, value);
        }

        private static byte ReadDsp(PcAtMachineBase machine)
        {
            int waited = 0;
            while ((machine.Bus.ReadIO((ushort)(Base + 0xE)) & 0x80) == 0)
            {
                Assert.That(waited++, Is.LessThan(100_000), "no byte from the DSP");
                RunMicroseconds(machine, 1);
            }
            return machine.Bus.ReadIO((ushort)(Base + 0xA));
        }

        // Machine time without running the CPU: the scheduler clocks the devices.
        private static void RunMicroseconds(PcAtMachineBase machine, int microseconds)
        {
            int cycles = (int)(machine.CpuClockHz * microseconds / 1_000_000.0);
            machine.DeviceScheduler!.ProcessTicks(cycles);
        }
    }
}
