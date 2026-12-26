//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The 486 board on the CS4031 chipset (<see cref="PcAt486Cs4031Machine"/>) with its AMI BIOS:
    /// the memory map at power-up, and a diagnostic POST run.
    /// </summary>
    [TestFixture]
    public class PcAtCs4031BoardTests
    {
        private const string AmiCs4031 = AmiCs4031Setup.Bios;

        /// <summary>
        /// At power-up the DRAM is off (data sheet p.62): address 0 reads the empty ISA bus, and
        /// the reset vector at FFFFFFF0 and F000:FFF0 is the BIOS ROM.
        /// </summary>
        [Test]
        public void PowerUp_DramOff_ResetVectorIsTheRom()
        {
            byte[] rom = File.ReadAllBytes(PcAtTestBios.PathOf(AmiCs4031));
            // Named, not left to the machine folder: its roms.override.json can choose another BIOS.
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);

            Assert.That(machine.Bus.ReadMemory(0x00000000u), Is.EqualTo((byte)0xFF));
            Assert.That(machine.Bus.ReadMemory(0xFFFFFFF0u), Is.EqualTo(rom[0xFFF0]));
            Assert.That(machine.Bus.ReadMemory(0x000FFFF0u), Is.EqualTo(rom[0xFFF0]));
            for (uint a = 0xF0000; a < 0x100000; a += 0x101)
            {
                Assert.That(machine.Bus.ReadMemory(a), Is.EqualTo(rom[a - 0xF0000]), "F000 segment byte " + a.ToString("X5"));
            }
            Assert.That(machine.ExtendedRamKb, Is.EqualTo(15 * 1024), "16 MB of SIMMs: 15 MB above the first");
        }

        /// <summary>
        /// The ram option puts new SIMMs in and rewrites the CMOS size; ext-ram is refused.
        /// </summary>
        [Test]
        public void RamOption_ChangesTheSimms()
        {
            // Named, not left to the machine folder: its roms.override.json can choose another BIOS.
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);

            machine.ConfigureFromArgs(new[] { "--ram=4" });

            Assert.That(machine.ExtendedRamKb, Is.EqualTo(3 * 1024));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ram=3" }));
            Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--ext-ram=1024" }));
        }

        /// <summary>
        /// Run the AMI BIOS from power-up and write down its POST codes and screens, to see how
        /// far it gets on the modelled chipset.
        /// </summary>
        [Test]
        [Explicit("diagnostic; runs the CS4031 board's AMI BIOS for up to 300 million instructions")]
        public void Diagnose_Cs4031Board_Post()
        {
            string logPath = Path.Combine(Path.GetTempPath(), "retrocore-cs4031-post.txt");
            StringBuilder log = new StringBuilder();
            // Named, not left to the machine folder: its roms.override.json can choose another BIOS.
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);
            long executed = 0;
            byte lastCode = 0;
            int codes = 0;
            machine.PostPort.OnPostCode += (code, sequence) =>
            {
                if (code != lastCode && codes < 4000)
                {
                    log.Append("POST ").Append(code.ToString("X2")).Append(" @").Append(executed).Append(' ')
                       .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                       .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X4")).Append('\n');
                    codes++;
                }
                lastCode = code;
            };
            string lastScreen = string.Empty;
            Exception? failure = null;
            try
            {
                // One instruction at a time until the CPU first runs outside the BIOS (below
                // C0000): the last 300 addresses, with the registers, say how it got there.
                const int RingSize = 300;
                string[] ring = new string[RingSize];
                int ringNext = 0;
                for (int step = 0; step < 60_000_000; step++)
                {
                    uint pc = machine.Cpu80x86.LinearPC;
                    // The BIOS runs a timing loop from RAM early on (1000:0000); the stop is the
                    // first run below 1000h (the vector table and BIOS data area hold no code), where it
                    // was seen to go wrong.
                    if (pc < 0x1000)
                    {
                        log.Append("==== first instruction outside the ROM at step ").Append(step).Append(", the ").Append(RingSize).Append(" before it:").Append((char)10);
                        for (int r = 0; r < RingSize; r++)
                        {
                            string? line = ring[(ringNext + r) % RingSize];
                            if (line != null)
                            {
                                log.Append(line);
                            }
                        }
                        log.Append(Describe(machine));
                        log.Append("RAM 10000:");
                        for (uint m = 0x10000; m < 0x10008; m++)
                        {
                            log.Append(' ').Append(machine.Bus.ReadMemory(m).ToString("X2"));
                        }
                        log.Append("  107CC:");
                        for (uint m = 0x107CC; m < 0x107D4; m++)
                        {
                            log.Append(' ').Append(machine.Bus.ReadMemory(m).ToString("X2"));
                        }
                        log.Append((char)10).Append("chipset:");
                        for (int i = 0; i < 0x20; i++)
                        {
                            log.Append(' ').Append(machine.Chipset!.PeekRegister(i).ToString("X2"));
                        }
                        log.Append((char)10).Append("==== then, each instruction outside 10000-10FFF (first 200):").Append((char)10);
                        int shown = 0;
                        for (int more = 0; more < 200_000 && shown < 200; more++)
                        {
                            executed += machine.Run(1);
                            uint next = machine.Cpu80x86.LinearPC;
                            if (next < 0x10000 || next > 0x10FFF)
                            {
                                log.Append(Describe(machine));
                                shown++;
                            }
                        }
                        break;
                    }
                    ring[ringNext] = Describe(machine);
                    ringNext = (ringNext + 1) % RingSize;
                    executed += machine.Run(1);
                }
                for (int chunk = 0; chunk < 300; chunk++)
                {
                    executed += machine.Run(1_000_000);
                    if (chunk % 5 == 4)
                    {
                        string screen = AmiCs4031Setup.ReadScreen(machine);
                        if (screen != lastScreen)
                        {
                            log.Append("---- screen after ").Append(executed).Append(" instructions, CS:EIP=")
                               .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                               .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8")).Append('\n')
                               .Append(screen);
                            lastScreen = screen;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                failure = e;
                log.Append("==== stopped after ").Append(executed).Append(" instructions: ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append('\n');
            }
            if (failure == null)
            {
                // Where the BIOS sits: one instruction at a time, the linear address of each.
                log.Append("==== last instructions, one at a time:\n");
                for (int step = 0; step < 400; step++)
                {
                    uint pc = machine.Cpu80x86.LinearPC;
                    log.Append(pc.ToString("X8")).Append(' ')
                       .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                       .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X4"))
                       .Append(" AX=").Append(machine.Cpu80x86.Registers.State.AX.ToString("X4"))
                       .Append(" CX=").Append(machine.Cpu80x86.Registers.State.CX.ToString("X4"))
                       .Append(" DX=").Append(machine.Cpu80x86.Registers.State.DX.ToString("X4"))
                       .Append(" SP=").Append(machine.Cpu80x86.Registers.State.ESP.ToString("X4")).Append('\n');
                    machine.Run(1);
                }
            }
            log.Append("==== chipset registers:");
            Cs4031Chipset? chip = machine.Chipset;
            if (chip != null)
            {
                for (int i = 0; i < 0x20; i++)
                {
                    if ((i & 7) == 0)
                    {
                        log.Append('\n').Append(i.ToString("X2")).Append(':');
                    }
                    log.Append(' ').Append(chip.PeekRegister(i).ToString("X2"));
                }
            }
            log.Append('\n');
            File.WriteAllText(logPath, log.ToString());
            TestContext.Out.WriteLine("log: " + logPath);
            Assert.That(failure, Is.Null, "the run stopped: " + failure?.Message);
        }

        /// <summary>
        /// Opens the AMI BIOS setup from a blank CMOS and prints the main menu and the ADVANCED
        /// CMOS SETUP page, where the boot order (C: or A: first) is set.
        /// </summary>
        /// <remarks>
        /// Written 2026-11-09: after MS-DOS 6.22 Setup made its partition and restarted, the BIOS
        /// read the hard disk before the floppy and stopped at "NO ROM BASIC". This shows which
        /// boot order the BIOS's own defaults hold.
        /// </remarks>
        [Test]
        [Explicit("diagnostic BIOS setup, runs for a minute")]
        public void Diagnose_AmiBios_AdvancedCmosSetup()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.Reset();
            string screen = AmiCs4031Setup.RunUntil(machine, "Press <F1> to RESUME", 200);
            Assert.That(screen.Contains("Press <F1> to RESUME"), Is.True, "the blank-CMOS prompt. Screen:\n" + screen);
            screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.F1, "AMIBIOS SETUP PROGRAM", 100);
            TestContext.Progress.WriteLine("main menu:\n" + screen);
            screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.Down, "AMIBIOS SETUP PROGRAM", 5);
            TestContext.Progress.WriteLine("after Down:\n" + screen);
            screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.Return, "Any other Key to Continue", 50);
            TestContext.Progress.WriteLine("after Enter:\n" + screen);
            screen = AmiCs4031Setup.PressAndRunUntil(machine, RetroCore.Abstractions.Input.HostKey.Return, "Boot", 50);
            TestContext.Progress.WriteLine("advanced CMOS setup:\n" + screen);
            Assert.That(screen.Contains("Boot"), Is.True, "the advanced page. Screen:\n" + screen);

            // Which field does each Down reach? PgDn after every Down shows the field that
            // changed (then PgUp puts it back).
            string before = screen;
            for (int i = 1; i <= 14; i++)
            {
                AmiCs4031Setup.Press(machine, RetroCore.Abstractions.Input.HostKey.Down);
                string changed = AmiCs4031Setup.Press(machine, RetroCore.Abstractions.Input.HostKey.PageDown);
                string[] a = before.Split('\n');
                string[] b = changed.Split('\n');
                for (int l = 0; l < a.Length && l < b.Length; l++)
                {
                    if (a[l] != b[l])
                    {
                        TestContext.Progress.WriteLine(i + " Downs, PgDn changed: " + b[l].Trim());
                    }
                }
                AmiCs4031Setup.Press(machine, RetroCore.Abstractions.Input.HostKey.PageUp);
            }
        }

        /// <summary>
        /// The AMI BIOS counts every megabyte of the SIMMs on its POST screen, and the log shows
        /// the DRAM register writes (10h-17h) and the size probes it made.
        /// </summary>
        /// <remarks>
        /// <para>Written 2026-11-09: with 16 MB as four banks of 1M chips the BIOS counted
        /// "007808 KB OK" and the QNX demo stopped at "Not enough memory (7808K detected)". The
        /// log showed why: the BIOS sizes only banks 0 and 1 (index 13h, the type of banks 2 and
        /// 3, is only ever written 00). 16 MB is now one bank of 4M chips. The count is the
        /// memory less the 384 KB between 640K and 1M.</para>
        /// </remarks>
        /// <param name="megabytes">
        /// The ram option: how much DRAM is on the SIMMs.
        /// </param>
        /// <param name="count">
        /// The memory count the BIOS shows for it.
        /// </param>
        [TestCase(16, "016000 KB OK")]
        [TestCase(32, "032384 KB OK")]
        [Explicit("BIOS POST, runs for a minute")]
        public void AmiBios_CountsEveryMegabyteOfTheSimms(int megabytes, string count)
        {
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);
            machine.ConfigureFromArgs(new[] { "--ram=" + megabytes });
            // Every write to a DRAM register (index 10h-17h through ports 22h/23h), in order, with
            // where the BIOS was.
            StringBuilder writes = new StringBuilder();
            int index = -1;
            int lines = 0;
            int probes = 0;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                if (!isWrite || lines > 3000) return;
                if (port == 0x22)
                {
                    index = value;
                }
                else if (port == 0x23 && index >= 0x10 && index <= 0x17)
                {
                    RetroCore.CPU.Intelx86.CpuState8086 st = machine.Cpu80x86.Registers.State;
                    writes.Append("reg ").Append(index.ToString("X2")).Append(" <= ").Append(value.ToString("X2"))
                          .Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X4"))
                          .Append(" EAX=").Append(st.EAX.ToString("X8")).Append(" EDI=").Append(st.EDI.ToString("X8")).Append('\n');
                    lines++;
                    probes = 0;
                }
            };
            // The first 60 memory accesses at or above 1 MB after each DRAM register write: the
            // BIOS's size probes, with their values.
            machine.Bus.MemoryAccessed += (uint address, int space, byte value, bool isWrite, string deviceName, RetroCore.Abstractions.Memory.MemoryAccessType accessType) =>
            {
                if (address < 0x100000 || address >= 0xFFF00000u || probes >= 60 || lines > 3000) return;
                writes.Append("    ").Append(isWrite ? "W " : "R ").Append(address.ToString("X8")).Append(isWrite ? " <= " : " => ")
                      .Append(value.ToString("X2")).Append(' ').Append(deviceName).Append('\n');
                probes++;
            };
            string screen = AmiCs4031Setup.RunUntil(machine, "Press <F1> to RESUME", 200);
            TestContext.Progress.WriteLine(writes.ToString());
            TestContext.Progress.WriteLine(screen);
            StringBuilder regs = new StringBuilder("DRAM registers 10h-1Bh:");
            for (int i = 0x10; i <= 0x1B; i++)
            {
                regs.Append(' ').Append(i.ToString("X2")).Append('=').Append(machine.Chipset!.PeekRegister(i).ToString("X2"));
            }
            TestContext.Progress.WriteLine(regs.ToString());
            TestContext.Progress.WriteLine("installed: " + machine.Chipset!.InstalledBytes + " bytes; CMOS 17h/18h = "
                + machine.Rtc.ReadRegisterDirect(0x17).ToString("X2") + " " + machine.Rtc.ReadRegisterDirect(0x18).ToString("X2")
                + ", 30h/31h = " + machine.Rtc.ReadRegisterDirect(0x30).ToString("X2") + " " + machine.Rtc.ReadRegisterDirect(0x31).ToString("X2"));
            Assert.That(screen.Contains(count), Is.True, "the BIOS must count all " + megabytes + " MB. Screen:\n" + screen);
        }

        /// <summary>
        /// The AMI BIOS runs its whole power-on test on the CS4031 board and stops at the prompt a
        /// real board with a fresh CMOS shows; F1 opens its setup program.
        /// </summary>
        /// <remarks>
        /// Until 2026-11-09 it stopped at POST code 13h: its speed check times 1000 DIV r16 against
        /// 1000 DIV r8 with timer channel 2, and with the chips moved one tick per instruction the
        /// two loops took the same time and it divided by the difference, 0. Since the chips move
        /// by each instruction's clock count it counts the memory and reaches this prompt. The
        /// CMOS checksum message is right for a CMOS that starts blank, as with a flat battery.
        /// </remarks>
        [Test]
        [Explicit("BIOS POST, runs for minutes")]
        public void AmiBios_PostsToTheF1Prompt_AndF1OpensSetup()
        {
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);
            string screen = string.Empty;
            long executed = 0;
            bool prompt = false;
            for (int chunk = 0; chunk < 200 && !prompt; chunk++)
            {
                executed += machine.Run(1_000_000);
                screen = AmiCs4031Setup.ReadScreen(machine);
                prompt = screen.Contains("Press <F1> to RESUME");
            }
            TestContext.Progress.WriteLine("prompt after " + executed + " instructions:\n" + screen);
            // The ISA timing the BIOS sets, which times every port access (Cs4031Chipset.IsaIoAccessClocks):
            // 05h = 05h, the default 0.5 BUSCLK command delays; 06h = 24h, "normal ISA timing" (data
            // sheet p.32); 07h = 0Ah, CLK2/6, the 25 MHz setting (seen 2026-11-18).
            Assert.That(machine.Chipset!.PeekRegister(0x05), Is.EqualTo((byte)0x05), "ISA command delays");
            Assert.That(machine.Chipset!.PeekRegister(0x06), Is.EqualTo((byte)0x24), "ISA wait states");
            Assert.That(machine.Chipset!.PeekRegister(0x07), Is.EqualTo((byte)0x0A), "ISA clock");
            Assert.That(prompt, Is.True, "the AMI BIOS must reach its F1 prompt. Screen:\n" + screen);
            Assert.That(screen.Contains("AMIBIOS (C)1992 American Megatrends Inc."), Is.True, "the AMI banner. Screen:\n" + screen);
            Assert.That(screen.Contains("KB OK"), Is.True, "the memory count. Screen:\n" + screen);

            RetroCore.Machines.Base.IInputMachine input = machine;
            input.KeyDown(RetroCore.Abstractions.Input.HostKey.F1);
            machine.Run(200_000);
            input.KeyUp(RetroCore.Abstractions.Input.HostKey.F1);
            string after = string.Empty;
            for (int chunk = 0; chunk < 100; chunk++)
            {
                machine.Run(1_000_000);
                after = AmiCs4031Setup.ReadScreen(machine);
                if (after.Contains("AMIBIOS SETUP PROGRAM")) break;
            }
            TestContext.Progress.WriteLine("after F1:\n" + after);
            // On a blank CMOS the AMI BIOS answers F1 with its setup program (seen 2026-11-09: the
            // main menu, STANDARD CMOS SETUP first, and the ESC / F10 help line at the bottom).
            Assert.That(after.Contains("AMIBIOS SETUP PROGRAM - BIOS SETUP UTILITIES"), Is.True, "F1 must open the setup program. Screen:\n" + after);
            Assert.That(after.Contains("STANDARD CMOS SETUP"), Is.True, "the setup main menu. Screen:\n" + after);
        }

        /// <summary>
        /// The AMI BIOS, with PC DOS 3.30 in drive A: F1 at the blank-CMOS prompt, F10 in setup to
        /// write the CMOS and leave, and the BIOS boots DOS from the floppy.
        /// </summary>
        /// <remarks>
        /// What a person does with a new board: the first start finds a blank CMOS, setup writes
        /// one, and the next start boots. In setup: Enter past the warning page into STANDARD CMOS
        /// SETUP, eight Downs to Floppy Drive A:, PgDn to 360 KB, ESC, F10, Y, Enter. First passed
        /// 2026-11-09, after the 486 reset value of CR0 was fixed (before it, the BIOS named the
        /// CPU "80386DX").
        /// </remarks>
        [Test]
        [Explicit("BIOS POST and a DOS boot, runs for minutes; needs pcdos330.img in the PC/AT Disks folder")]
        public void AmiBios_SetupWritesTheCmos_AndBootsDosFromTheFloppy()
        {
            string image = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", "pcdos330.img");
            Assert.That(File.Exists(image), Is.True, "The PC DOS 3.30 floppy image must be at " + image);
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), "pcdos330.img"), Is.True, "mount the DOS floppy in A:");

            string screen = AmiCs4031Setup.SetDrivesAndRestart(machine, "360", 0, "Enter new date", 300);
            TestContext.Progress.WriteLine("after Enter:\n" + screen);

            // The restart shows the configuration the BIOS found. "80486SX" with no numeric
            // processor is what our CPU is: it has no x87 unit (BUGS.md "x86 CPU, 486 model").
            Assert.That(screen.Contains("Floppy Drive A:    : 360 KB"), Is.True, "the CMOS now names the 360 KB drive. Screen:\n" + screen);
            Assert.That(screen.Contains("Main Processor     : 80486"), Is.True, "the BIOS sees a 486. Screen:\n" + screen);
            Assert.That(screen.Contains("Enter new date"), Is.True, "DOS starts from the floppy and asks for the date. Screen:\n" + screen);
        }

        /// <summary>
        /// The AMI BIOS boots MINIX 2.0.4 from the 1.44 MB floppy in A: to <c>login:</c>.
        /// </summary>
        /// <remarks>
        /// Setup sets drive A to 1.44 MB, as for the DOS test. On the 486 with the Bochs BIOS this
        /// floppy does not boot, because that BIOS never sets the floppy data rate (BUGS.md);
        /// this run says whether the board's own BIOS does. MINIX's boot monitor waits at its
        /// menu with no time-out, so = is pressed once, as in PcAtMinixBootTests.
        /// </remarks>
        [Test]
        [Explicit("BIOS POST and an OS boot, runs for minutes; needs the MINIX floppy image in the PC/AT Disks folder")]
        public void AmiBios_BootsMinixFromThe144Floppy_ToLogin()
        {
            const string name = "minix-2.0.4-1440kB.img";
            string image = Path.Combine(RetroCore.Abstractions.Paths.RetroCorePaths.GetMachineMediaRoot(typeof(PcAt386Machine)), "Disks", name);
            Assert.That(File.Exists(image), Is.True, "The MINIX floppy image must be at " + image);
            PcAt486Cs4031Machine machine = PcAtTestBios.Use(new PcAt486Cs4031Machine(), AmiCs4031);
            Assert.That(machine.MountFloppy(0, File.ReadAllBytes(image), name), Is.True, "mount the MINIX floppy in A:");

            string screen = AmiCs4031Setup.SetDrivesAndRestart(machine, "1.44", 0, "Start Minix", 300);
            TestContext.Progress.WriteLine("after the restart:\n" + screen);
            Assert.That(screen.Contains("Start Minix"), Is.True, "the MINIX boot monitor menu. Screen:\n" + screen);

            ((RetroCore.Machines.Base.IInputMachine)machine).TextInput('=');
            screen = AmiCs4031Setup.RunUntil(machine, "login:", 2000);
            TestContext.Progress.WriteLine("after =:\n" + screen);
            Assert.That(screen.Contains("login:"), Is.True, "MINIX reaches its login prompt. Screen:\n" + screen);
        }

        private static string Describe(PcAt486Cs4031Machine m)
        {
            RetroCore.CPU.Intelx86.CpuState8086 st = m.Cpu80x86.Registers.State;
            return m.Cpu80x86.LinearPC.ToString("X8") + " " + st.CS.ToString("X4") + ":" + st.EIP.ToString("X4")
                + " AX=" + st.EAX.ToString("X8") + " BX=" + st.EBX.ToString("X8") + " CX=" + st.ECX.ToString("X8")
                + " DX=" + st.EDX.ToString("X8") + " SI=" + st.ESI.ToString("X4") + " DI=" + st.EDI.ToString("X4")
                + " SP=" + st.ESP.ToString("X4") + " SS=" + st.SS.ToString("X4") + " DS=" + st.DS.ToString("X4")
                + " ES=" + st.ES.ToString("X4") + (char)10;
        }

        /// <summary>
        /// Powers the board on with the VGA BIOS the machine folder offers first and writes down
        /// whether the VGA BIOS ran, which display ports it wrote, and what text memory holds.
        /// </summary>
        /// <remarks>
        /// Written 2026-11-11 when IBM's own VGA BIOS (IBM-VGA.rom, 1986-10-27) was put ahead of
        /// the LGPL one: the blank-CMOS prompt never appeared in text memory. The log goes to
        /// retrocore-cs4031-vga.txt in the temp folder.
        /// </remarks>
        [Test]
        [Explicit("diagnostic; runs the CS4031 board's power-on for 60 million instructions")]
        public void Diagnose_Cs4031Board_VgaBiosStart()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            StringBuilder log = new StringBuilder();
            for (int i = 0; i < machine.RomReport.Count; i++)
            {
                log.Append("ROM slot ").Append(machine.RomReport[i].Slot).Append(": ")
                    .Append(machine.RomReport[i].IsSatisfied ? machine.RomReport[i].Data.Length + " bytes" : "not satisfied").Append('\n');
            }
            int[] portCount = new int[0x10000];
            StringBuilder firstWrites = new StringBuilder();
            int firstWriteCount = 0;
            long total = 0;
            // The monitor-sense test: every Input Status 0 read, every PEL mask and DAC index
            // write, and the three colour values after each DAC index write.
            StringBuilder sense = new StringBuilder();
            int senseLines = 0;
            int dacDataAfterIndex = 3;
            machine.Bus.IOAccessed += (ushort port, byte value, bool isWrite, string dev) =>
            {
                bool senseTrace = (!isWrite && port == 0x3C2) || (isWrite && (port == 0x3C6 || port == 0x3C8))
                    || (isWrite && port == 0x3C9 && dacDataAfterIndex < 3);
                if (isWrite && port == 0x3C8)
                {
                    dacDataAfterIndex = 0;
                }
                else if (isWrite && port == 0x3C9 && dacDataAfterIndex < 3)
                {
                    dacDataAfterIndex++;
                }
                if (senseTrace && senseLines < 600)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 ss = ref machine.Cpu80x86.Registers.State;
                    senseLines++;
                    sense.Append(isWrite ? "OUT " : "IN  ").Append(port.ToString("X4")).Append(isWrite ? " <= " : " => ").Append(value.ToString("X2"))
                        .Append(" @").Append(ss.CS.ToString("X4")).Append(':').Append(ss.EIP.ToString("X4"))
                        .Append(" instr ").Append(total).Append('\n');
                }
                if (!isWrite)
                {
                    return;
                }
                bool display = (port >= 0x3B0 && port <= 0x3DF) || port == 0x46E8 || port == 0x46E9 || port == 0x102 || port == 0x4AE8 || port == 0x4AE9;
                if (!display)
                {
                    return;
                }
                portCount[port]++;
                if (firstWriteCount < 400)
                {
                    ref RetroCore.CPU.Intelx86.CpuState8086 st = ref machine.Cpu80x86.Registers.State;
                    firstWriteCount++;
                    firstWrites.Append("OUT ").Append(port.ToString("X4")).Append(" <= ").Append(value.ToString("X2"))
                        .Append(" @").Append(st.CS.ToString("X4")).Append(':').Append(st.EIP.ToString("X4"))
                        .Append(" instr ").Append(total).Append('\n');
                }
            };
            machine.Reset();
            // Run in steps of 1000 instructions and note the first step that ends outside the
            // BIOS (F000), the VGA BIOS (C000), the option-ROM area (E000) and the block of DIV
            // instructions the AMI BIOS builds at 1000:0000 to time the CPU.
            long firstStrayStep = -1;
            string firstStray = string.Empty;
            for (long step = 0; step < 60_000; step++)
            {
                total += machine.Run(1000);
                ushort cs = machine.Cpu80x86.Registers.State.CS;
                if (firstStrayStep < 0 && cs != 0xF000 && cs != 0xC000 && cs != 0xE000 && cs != 0x1000)
                {
                    firstStrayStep = step;
                    firstStray = cs.ToString("X4") + ":" + machine.Cpu80x86.Registers.State.EIP.ToString("X8");
                }
            }
            log.Append("first 1000-instruction step ending outside F000/C000/E000/1000: ").Append(firstStrayStep)
                .Append(" at ").Append(firstStray).Append('\n');
            if (firstStrayStep > 0)
            {
                // The power-on is the same every time: run a fresh board to just before that
                // step and keep the last 60000 instructions it executes.
                PcAt486Cs4031Machine again = AmiCs4031Setup.NewBoard();
                again.Reset();
                for (long step = 0; step < firstStrayStep - 59; step++)
                {
                    again.Run(1000);
                }
                RetroCore.CPU.Base.CpuBase cpu = again.Cpu80x86;
                cpu.Tracer = cpu.CreateDisassemblyTracer();
                cpu.TracingEnabled = true;
                cpu.EnableTraceRingBuffer(60000);
                again.Run(60000);
                System.Collections.Generic.IReadOnlyList<RetroCore.CPU.Base.ExecutionTrace> ring = cpu.GetTraceRingSnapshot();
                log.Append("last instructions up to that step:\n");
                for (int i = 0; i < ring.Count; i++)
                {
                    log.Append(ring[i].Text).Append('\n');
                }
                cpu.TracingEnabled = false;
                cpu.DisableTraceRingBuffer();
            }
            log.Append("after ").Append(total).Append(" instructions, CS:EIP ")
                .Append(machine.Cpu80x86.Registers.State.CS.ToString("X4")).Append(':')
                .Append(machine.Cpu80x86.Registers.State.EIP.ToString("X8")).Append('\n');
            log.Append("INT 10h vector ").Append(ReadWord(machine, 0x42).ToString("X4")).Append(':').Append(ReadWord(machine, 0x40).ToString("X4"))
                .Append("  BIOS mode 40:49 = ").Append(machine.Bus.ReadMemory(0x449).ToString("X2"))
                .Append("  CRTC 40:63 = ").Append(ReadWord(machine, 0x463).ToString("X4"))
                .Append("  graphics ").Append(machine.Video.IsGraphicsMode).Append('\n');
            log.Append("equipment 40:10 = ").Append(ReadWord(machine, 0x410).ToString("X4"))
                .Append("  EGA/VGA info 40:87 = ").Append(machine.Bus.ReadMemory(0x487).ToString("X2"))
                .Append("  40:88 = ").Append(machine.Bus.ReadMemory(0x488).ToString("X2"))
                .Append("  40:89 = ").Append(machine.Bus.ReadMemory(0x489).ToString("X2"))
                .Append("  CMOS 14h = ").Append(machine.Rtc.ReadRegisterDirect(0x14).ToString("X2")).Append('\n');
            log.Append("display port writes (port: count):");
            for (int port = 0; port < portCount.Length; port++)
            {
                if (portCount[port] != 0)
                {
                    log.Append(' ').Append(port.ToString("X4")).Append(':').Append(portCount[port]);
                }
            }
            log.Append('\n').Append("text at B8000:\n").Append(AmiCs4031Setup.ReadScreen(machine));
            log.Append("first display port writes:\n").Append(firstWrites);
            log.Append("monitor-sense trace:\n").Append(sense);
            string path = Path.Combine(Path.GetTempPath(), "retrocore-cs4031-vga.txt");
            File.WriteAllText(path, log.ToString());
            TestContext.Out.WriteLine("log: " + path);
        }

        private static ushort ReadWord(PcAt486Cs4031Machine machine, uint address)
        {
            return (ushort)(machine.Bus.ReadMemory(address) | (machine.Bus.ReadMemory(address + 1) << 8));
        }
    }
}
