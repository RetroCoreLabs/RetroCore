//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base;
using RetroCore.Machines.Dragon.Cassette;
using RetroCore.Machines.Dragon.Keyboard;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The "quick-load" machine option and the quick tape block read.
    /// </summary>
    /// <remarks>
    /// Tapes are built in the tests from the cassette format at
    /// https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation: a leader of $55 bytes, then blocks of
    /// $55, $3C, block type, length, data, checksum (the byte sum of type, length and data) and $55. A file is a name block
    /// (type 0: eight name characters, file type, ASCII flag, gap flag, exec address, load address), data blocks (type 1)
    /// and an end block (type $FF, length 0). The ROM routine and RAM names are from the Dragon ROM disassembly,
    /// https://github.com/prime6809/DragonRom (CasBitIn at $BDA5, RAM names in defs/romdefs.asm).
    /// </remarks>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Cassette")]
    public class DragonQuickLoadTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        // One emulated video field of MC6809 instructions, the same cadence the other Dragon boot tests use.
        private const int FrameInstructions = 17_000;

        private const ushort CasBitInDragon32 = 0xBDA5;
        private const ushort LoadAddress = 0x3000;

        /// <summary>
        /// The option is declared on both machines, OFF by default, so the CLI and the per-machine config window list it.
        /// </summary>
        [Test]
        public void QuickLoadOption_IsListed_AndOffByDefault()
        {
            Type[] machines = { typeof(Dragon32Machine), typeof(Dragon64Machine) };
            for (int m = 0; m < machines.Length; m++)
            {
                IReadOnlyList<MachineOptionDescriptor> options = MachineOptionParser.GetOptions(machines[m]);
                MachineOptionDescriptor? quick = null;
                for (int i = 0; i < options.Count; i++)
                {
                    if (options[i].Name == "quick-load")
                    {
                        quick = options[i];
                    }
                }

                Assert.That(quick, Is.Not.Null, machines[m].Name + " does not list quick-load");
                Assert.That(quick!.Kind, Is.EqualTo(MachineOptionKind.Bool), machines[m].Name);
                Assert.That(quick.Default, Is.EqualTo("false"), machines[m].Name);
            }

            Dragon32Machine d32 = new Dragon32Machine();
            Assert.That(d32.QuickLoad, Is.False, "Dragon 32 must start with quick load off");
            d32.ConfigureFromArgs(new[] { "--quick-load=true" });
            Assert.That(d32.QuickLoad, Is.True, "--quick-load=true must turn it on");
            d32.ConfigureFromArgs(new[] { "--quick-load=false" });
            Assert.That(d32.QuickLoad, Is.False, "--quick-load=false must turn it off");

            Dragon64Machine d64 = new Dragon64Machine();
            Assert.That(d64.QuickLoad, Is.False, "Dragon 64 must start with quick load off");
            d64.ConfigureFromArgs(new[] { "--quick-load=true" });
            Assert.That(d64.QuickLoad, Is.True, "--quick-load=true must turn it on");
        }

        /// <summary>
        /// CasBitIn done by quick load leaves the machine exactly as the ROM routine leaves it: every register, all
        /// 32 KB of RAM (CasTemp, the BSR return addresses below the stack pointer) and the tape position, call after
        /// call, for both values of CasPhaseFlag.
        /// </summary>
        /// <remarks>
        /// Two machines with the same tape are put at the CasBitIn entry ($BDA5) with the same state; one runs the ROM
        /// instructions until the routine returns, the other takes the quick path. 200 calls each.
        /// </remarks>
        [Test]
        public void BitIn_LeavesSameStateAsRom()
        {
            byte[] program = new byte[300];
            for (int i = 0; i < program.Length; i++)
            {
                program[i] = (byte)((i * 13) + 1);
            }

            byte[] tape = MachineCodeTape("BITS", program, LoadAddress);
            byte[] phases = { 0x00, 0xA0 };
            for (int p = 0; p < phases.Length; p++)
            {
                Dragon32Machine rom = MachineWithTapeMotorOn(tape, false);
                Dragon32Machine quick = MachineWithTapeMotorOn(tape, true);
                rom.Bus.WriteMemory(0x84, phases[p]);
                quick.Bus.WriteMemory(0x84, phases[p]);

                for (int call = 0; call < 200; call++)
                {
                    CallBitIn(rom, false);
                    CallBitIn(quick, true);
                    string where = "phase $" + phases[p].ToString("X2") + " call " + call.ToString() + ": ";
                    Assert.That(quick.Cpu6809.Registers.B, Is.EqualTo(rom.Cpu6809.Registers.B), where + "B");
                    Assert.That(quick.Cpu6809.Registers.A, Is.EqualTo(rom.Cpu6809.Registers.A), where + "A");
                    Assert.That(quick.Cpu6809.Registers.X, Is.EqualTo(rom.Cpu6809.Registers.X), where + "X");
                    Assert.That(quick.Cpu6809.Registers.S, Is.EqualTo(rom.Cpu6809.Registers.S), where + "S");
                    Assert.That(quick.Cpu6809.Registers.PC, Is.EqualTo(rom.Cpu6809.Registers.PC), where + "PC");
                    Assert.That(quick.Cpu6809.Registers.CalculateFlagsToByte(), Is.EqualTo(rom.Cpu6809.Registers.CalculateFlagsToByte()), where + "CC");
                    Assert.That(quick.Cassette.Position, Is.EqualTo(rom.Cassette.Position), where + "tape position");
                    for (uint address = 0; address < 0x8000; address++)
                    {
                        byte expected = rom.Bus.ReadMemory(address);
                        byte actual = quick.Bus.ReadMemory(address);
                        if (expected != actual)
                        {
                            Assert.Fail(where + "RAM $" + address.ToString("X4") + " is $" + actual.ToString("X2")
                                + ", the ROM left $" + expected.ToString("X2"));
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Puts the CPU at the CasBitIn entry with interrupts masked, called from $1234 with S = $7000, and runs until
        /// the routine returns: one Run step for quick load, ROM instructions otherwise.
        /// </summary>
        private static void CallBitIn(Dragon32Machine machine, bool quick)
        {
            machine.Bus.WriteMemory(0x7000, 0x12);
            machine.Bus.WriteMemory(0x7001, 0x34);
            machine.Cpu6809.Registers.S = 0x7000;
            machine.Cpu6809.Registers.SetFlagsFromByte((byte)(machine.Cpu6809.Registers.CalculateFlagsToByte() | 0x50));
            machine.Cpu6809.Registers.PC = CasBitInDragon32;
            if (quick)
            {
                machine.Run(1);
                return;
            }

            int steps = 0;
            while (machine.Cpu6809.Registers.PC != 0x1234 && steps < 10000)
            {
                machine.Run(1);
                steps++;
            }
        }

        /// <summary>
        /// A booted Dragon 32 with the tape attached, the motor relay on (PIA1 control register A bit 3) and the half
        /// second passed that the ROM waits for the motor before it calls CasBitIn.
        /// </summary>
        private static Dragon32Machine MachineWithTapeMotorOn(byte[] tape, bool quickLoad)
        {
            Dragon32Machine machine = BootedDragon32(quickLoad);
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(tape), "bits.cas", true), Is.True);
            machine.Bus.WriteMemory(0xFF21, (byte)(machine.Bus.ReadMemory(0xFF21) | 0x08));
            Assert.That(machine.Cassette.MotorRunning, Is.True, "motor relay");

            // BRA to itself with interrupts masked, 3 cycles each.
            machine.Bus.WriteMemory(0x4000, 0x20);
            machine.Bus.WriteMemory(0x4001, 0xFE);
            machine.Cpu6809.Registers.SetFlagsFromByte((byte)(machine.Cpu6809.Registers.CalculateFlagsToByte() | 0x50));
            machine.Cpu6809.Registers.PC = 0x4000;
            machine.Run(150_000);
            Assert.That(machine.Cassette.Position, Is.GreaterThan(0), "the tape gives its signal");
            return machine;
        }

        /// <summary>
        /// A machine-code file built from the format loads with CLOADM to the same bytes with quick load on and off, and
        /// in fewer emulated cycles with it on.
        /// </summary>
        [Test]
        public void Cloadm_SmallTape_SameBytesBothWays_FasterWithQuickLoad()
        {
            byte[] program = new byte[2000];
            for (int i = 0; i < program.Length; i++)
            {
                program[i] = (byte)((i * 7) + 3);
            }

            byte[] tape = MachineCodeTape("QUICK", program, LoadAddress);

            long slow = LoadWithCloadm(tape, false, program);
            long quick = LoadWithCloadm(tape, true, program);
            TestContext.Out.WriteLine("CLOADM cycles: quick load off " + slow.ToString() + ", on " + quick.ToString());
            Assert.That(quick, Is.LessThan(slow / 2), "quick load must take far fewer emulated cycles");
        }

        /// <summary>
        /// A tape file whose leaders were cut short loads: the half second the ROM waits for the motor does not eat into
        /// the leader, although the tape moves in machine time.
        /// </summary>
        /// <param name="leaderLength">
        /// The bytes of $55 before the name block and before the data. The ROM writes 128. Its search for the leader ($BDED)
        /// counts to 96 ($60), one for each pair of bits, so it takes 24 bytes; with 16 it does not find the block.
        /// </param>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        [TestCase(25, false)]
        [TestCase(32, false)]
        [TestCase(25, true)]
        [TestCase(32, true)]
        public void Cloadm_ShortLeaders_Loads(int leaderLength, bool quickLoad)
        {
            byte[] program = { 0x12, 0x34, 0x56, 0x78, 0x9A };
            LoadWithCloadm(MachineCodeTape("SHORT", program, LoadAddress, leaderLength), quickLoad, program);
        }

        /// <summary>
        /// The Dragon 64 loads a machine-code file with CLOADM, with quick load on and off.
        /// </summary>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void Dragon64_Cloadm_Loads(bool quickLoad)
        {
            byte[] program = new byte[300];
            for (int i = 0; i < program.Length; i++)
            {
                program[i] = (byte)((i * 7) + 3);
            }

            Dragon64Machine machine = new Dragon64Machine();
            machine.Cpu6809.TurboMode = true;
            machine.QuickLoad = quickLoad;
            machine.ColdReset();
            RunFrames(machine, 150);
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(MachineCodeTape("D64", program, LoadAddress)), "d64.cas", true), Is.True);
            TypeText(machine, machine.Keyboard, "CLOADM\r");
            for (int frame = 0; frame < 1000 && (machine.Cassette.MotorRunning || machine.Bus.ReadMemory(LoadAddress) != program[0]); frame++)
            {
                RunFrames(machine, 1);
            }

            for (int i = 0; i < program.Length; i++)
            {
                Assert.That(machine.Bus.ReadMemory((uint)(LoadAddress + i)), Is.EqualTo(program[i]), "byte " + i.ToString());
            }

            Assert.That(machine.Bus.ReadMemory(0x81), Is.EqualTo(0), "CasIOErrorCode after the load");
        }

        /// <summary>
        /// Juxtaposition reaches its title in far fewer emulated cycles with quick load on.
        /// </summary>
        /// <remarks>
        /// The tape is not in the repository; its path comes from DRAGON_JUXTAPOSITION_CAS and the test skips without it.
        /// </remarks>
        [Test]
        public void Juxtaposition_TitleSoonerWithQuickLoad()
        {
            byte[]? image = JuxtapositionTape();
            if (image == null)
            {
                return;
            }

            long slow = LoadJuxtaposition(image, false, new byte[0x8000]);
            long quick = LoadJuxtaposition(image, true, new byte[0x8000]);
            TestContext.Out.WriteLine("Juxtaposition title reached: quick load off " + slow.ToString() + " cycles, on "
                + quick.ToString() + " cycles");
            Assert.That(quick, Is.LessThan(slow / 2), "quick load must reach the title in far fewer emulated cycles");
        }

        /// <summary>
        /// Juxtaposition loads to the same memory with quick load on and off.
        /// </summary>
        /// <remarks>
        /// Memory is taken at the instruction that stops the motor after the last block. It must not be taken later:
        /// a few thousand instructions after that stop the game's loader at $0351 moves $1C00-$7FFE up one byte
        /// (LDX #$8000 ; LDA -2,X ; STA ,-X ; CMPX #$1C00 ; BHI), so a copy taken at a frame boundary catches that move
        /// part way through, at a different point with quick load on and off. That once looked like a data byte
        /// ($0A at $71A8) stored twice by the tape read.
        /// </remarks>
        [Test]
        public void Juxtaposition_SameMemoryBothWays()
        {
            byte[]? image = JuxtapositionTape();
            if (image == null)
            {
                return;
            }

            byte[] slowRam = new byte[0x8000];
            byte[] quickRam = new byte[0x8000];
            LoadJuxtaposition(image, false, slowRam);
            LoadJuxtaposition(image, true, quickRam);

            // Compared from $0400 up: the program and its picture. Below $0400 are the ROM's work bytes, the BASIC timer
            // and the stack, which follow how long the load took.
            int differ = 0;
            string first = "";
            for (int a = 0x0400; a < slowRam.Length; a++)
            {
                if (slowRam[a] != quickRam[a])
                {
                    if (differ < 16)
                    {
                        first += " $" + a.ToString("X4") + ":" + slowRam[a].ToString("X2") + "/" + quickRam[a].ToString("X2");
                    }

                    differ++;
                }
            }

            Assert.That(differ, Is.EqualTo(0), "memory after the load differs (off/on):" + first);
        }

        /// <summary>
        /// Loads Juxtaposition and returns the emulated cycles from CLOADM to the motor stop after the last block, when
        /// the full title picture shows.
        /// </summary>
        /// <param name="image">
        /// The tape file.
        /// </param>
        /// <param name="quickLoad">
        /// The quick-load setting.
        /// </param>
        /// <param name="ramAtTitle">
        /// Receives $0000-$7FFF at the motor stop after the last block.
        /// </param>
        private static long LoadJuxtaposition(byte[] image, bool quickLoad, byte[] ramAtTitle)
        {
            int tapeEnd = EndOfLastBlock(image);
            Assert.That(tapeEnd, Is.GreaterThan(0), "no end-of-file block on the tape");

            Dragon32Machine machine = BootedDragon32(quickLoad);
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(image), "ju-cas.cas", true), Is.True);
            long start = machine.DeviceScheduler!.CurrentTick;
            TypeText(machine, "CLOADM\r");

            // Near the end of the tape the CPU goes one instruction at a time, so the memory is taken at the instruction
            // that stops the motor and not some way into what the program does next.
            long executed = 0;
            while (executed < 12000L * FrameInstructions)
            {
                bool nearEnd = machine.Cassette.MotorRunning && machine.Cassette.Position >= tapeEnd - 64;
                executed += machine.Run(nearEnd ? 1 : 1000);
                if (!machine.Cassette.MotorRunning && machine.Cassette.Position >= tapeEnd)
                {
                    Assert.That(TitleShown(machine), Is.True, "title picture not in video RAM when the tape stopped (quick load "
                        + quickLoad.ToString() + ")");
                    for (int a = 0; a < ramAtTitle.Length; a++)
                    {
                        ramAtTitle[a] = machine.Bus.ReadMemory((uint)a);
                    }

                    return machine.DeviceScheduler.CurrentTick - start;
                }
            }

            Assert.Fail("Juxtaposition tape not read to its end (quick load " + quickLoad.ToString() + ")");
            return 0;
        }

        /// <summary>
        /// The tape offset just past the checksum of the last end-of-file block ($55, $3C, $FF, length 0, checksum).
        /// </summary>
        /// <returns>
        /// The offset, or -1 when the tape has no end-of-file block.
        /// </returns>
        private static int EndOfLastBlock(byte[] image)
        {
            for (int i = image.Length - 5; i >= 0; i--)
            {
                if (image[i] == 0x55 && image[i + 1] == 0x3C && image[i + 2] == 0xFF && image[i + 3] == 0x00)
                {
                    return i + 5;
                }
            }

            return -1;
        }

        private static byte[]? JuxtapositionTape()
        {
            string? tape = Environment.GetEnvironmentVariable("DRAGON_JUXTAPOSITION_CAS");
            if (string.IsNullOrEmpty(tape) || !File.Exists(tape))
            {
                Assert.Ignore("Juxtaposition tape not found: set DRAGON_JUXTAPOSITION_CAS to the path of ju-cas.cas.");
                return null;
            }

            return File.ReadAllBytes(tape);
        }

        /// <summary>
        /// True when the five reference lines of the title picture are all in video RAM at $0400.
        /// </summary>
        /// <remarks>
        /// The lines and bytes are the reference used by Dragon32JuxtapositionScreenTests: the top of the "JUXTA" logo,
        /// the "POSITION" logo, the "BARONS OF CETI V" box, "By John F." and "(c) 1985".
        /// </remarks>
        private static bool TitleShown(Dragon32Machine machine)
        {
            int[] lines = { 12, 30, 70, 165, 186 };
            string[] bytes =
            {
                "00000DFC00000000003D5557F5557F57D5FF55FFFFF0000000000000DFC00000",
                "00000DF0EAAAC000FFFFC1403F003FF3FFFF3FE007FFFF003AAB0EAC37C00000",
                "00000DFFFFFFFFD7D5D7D7F775F557F7F555D7F7F7F55775FFFFFFFF7FC00000",
                "00000355555555570FFD5D7D77D7D5D575F557575FD5FFF3CD555555575D75D6",
                "04100000000000030000000C0000000D777D777577755D577D5D800000000000",
            };
            for (int line = 0; line < lines.Length; line++)
            {
                for (int i = 0; i < 32; i++)
                {
                    byte expected = Convert.ToByte(bytes[line].Substring(i * 2, 2), 16);
                    if (machine.Bus.ReadMemory((uint)(0x0400 + (lines[line] * 32) + i)) != expected)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Loads a tape with CLOADM and returns the emulated cycles until the program is in memory and the motor is off.
        /// </summary>
        private static long LoadWithCloadm(byte[] tape, bool quickLoad, byte[] program)
        {
            Dragon32Machine machine = BootedDragon32(quickLoad);
            Assert.That(machine.Storage.Mount("tape", 0, new MemoryStream(tape), "quick.cas", true), Is.True);
            TypeText(machine, "CLOADM\r");
            long start = machine.DeviceScheduler!.CurrentTick;

            for (int frame = 0; frame < 3000; frame++)
            {
                machine.Run(FrameInstructions);
                if (machine.Cassette.MotorRunning)
                {
                    continue;
                }

                bool loaded = true;
                for (int i = 0; i < program.Length && loaded; i++)
                {
                    loaded = machine.Bus.ReadMemory((uint)(LoadAddress + i)) == program[i];
                }

                if (loaded)
                {
                    Assert.That(machine.Bus.ReadMemory(0x81), Is.EqualTo(0), "CasIOErrorCode after the load");
                    return machine.DeviceScheduler.CurrentTick - start;
                }
            }

            Assert.Fail("CLOADM did not load the program (quick load " + quickLoad.ToString() + ")");
            return 0;
        }

        private static Dragon32Machine BootedDragon32(bool quickLoad)
        {
            Dragon32Machine machine = new Dragon32Machine();
            machine.Cpu6809.TurboMode = true;
            machine.ConfigureFromArgs(new[] { "--quick-load=" + (quickLoad ? "true" : "false") });
            machine.ColdReset();
            RunFrames(machine, 150);
            return machine;
        }

        /// <summary>
        /// One block as it sits on tape: $55, $3C, type, length, data, checksum plus the given error, $55.
        /// </summary>
        private static byte[] Block(byte type, byte[] data, int checksumError)
        {
            byte[] block = new byte[data.Length + 6];
            block[0] = 0x55;
            block[1] = 0x3C;
            block[2] = type;
            block[3] = (byte)data.Length;
            int sum = type + data.Length;
            for (int i = 0; i < data.Length; i++)
            {
                block[4 + i] = data[i];
                sum += data[i];
            }

            block[4 + data.Length] = (byte)(sum + checksumError);
            block[5 + data.Length] = 0x55;
            return block;
        }

        /// <summary>
        /// A machine-code file: leader, name block, leader, data blocks of up to 255 bytes, end block.
        /// </summary>
        private static byte[] MachineCodeTape(string name, byte[] program, ushort load, int leaderLength = 128)
        {
            MemoryStream tape = new MemoryStream();
            byte[] leader = new byte[leaderLength];
            Array.Fill(leader, (byte)0x55);

            byte[] nameBlock = new byte[15];
            for (int i = 0; i < 8; i++)
            {
                nameBlock[i] = i < name.Length ? (byte)name[i] : (byte)' ';
            }

            nameBlock[8] = 2;      // machine code
            nameBlock[9] = 0;      // binary
            nameBlock[10] = 0;     // no gaps
            nameBlock[11] = (byte)(load >> 8);
            nameBlock[12] = (byte)load;
            nameBlock[13] = (byte)(load >> 8);
            nameBlock[14] = (byte)load;

            tape.Write(leader);
            tape.Write(Block(0, nameBlock, 0));
            tape.Write(leader);
            int offset = 0;
            while (offset < program.Length)
            {
                int length = Math.Min(255, program.Length - offset);
                tape.Write(Block(1, program.AsSpan(offset, length).ToArray(), 0));
                offset += length;
            }

            tape.Write(Block(0xFF, Array.Empty<byte>(), 0));
            return tape.ToArray();
        }

        /// <summary>
        /// Types text through the keyboard matrix, the same way the Juxtaposition screen test does.
        /// </summary>
        private static void TypeText(Dragon32Machine machine, string text) => TypeText(machine, machine.Keyboard, text);

        private static void TypeText(MachineBase machine, DragonKeyboardMatrix keyboard, string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\r')
                {
                    int wait = 0;
                    while (keyboard.QueuedCount > 0 && wait < 500)
                    {
                        RunFrames(machine, 1);
                        wait++;
                    }

                    RunFrames(machine, 2);
                    keyboard.KeyDown(HostKey.Return);
                    RunFrames(machine, 5);
                    keyboard.KeyUp(HostKey.Return);
                    RunFrames(machine, 3);
                    continue;
                }

                keyboard.QueueChar(text[i]);
                RunFrames(machine, 3);
            }
        }

        private static void RunFrames(MachineBase machine, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                machine.Run(FrameInstructions);
            }
        }
    }
}
