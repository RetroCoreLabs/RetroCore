//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: ND100FloppyLoadTests.cs
// PURPOSE: LOAD from the DMA floppy card (load code 1560): the CPU asks the card for one byte at
//          a time. Sources: the card's Z80 program, ROM 34300G, 1AE8H to 1C04H and 1F1CH to
//          1F7FH, and the drawing of card 3112, print B, sheets 2 and 3.
// ============================================================================

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100FloppyLoadTests
    {
        private const int FloppyBytes = 1_261_568; // 77 tracks, 2 sides, 8 sectors of 1024 bytes
        private const int LoadAddress = 0x400;     // 2000 octal
        private const ushort JumpToSelf = 0xA800;  // 124000 octal: JMP * + 0

        private readonly StringBuilder _console = new StringBuilder();
        private ND100Machine _machine = null!;

        [SetUp]
        public void SetUp()
        {
            Logger.SetLogLevel(Logger.LogLevel.Error);
            _console.Clear();
            _machine = new ND100Machine(MachineEnvironment.Test);
            _machine.ConnectionManager.OnActiveConsoleOutput += (int device, char c) => _console.Append((char)(c & 0x7F));
            _machine.CreateAndRegisterDevice("FX", 0);
        }

        // 100 words fit in the first 2048 bytes of the floppy; 3000 words need three more reads.
        // The third number is 1 for a byte in each byte, 2 for a character in each word.
        [TestCase(100, 1)]
        [TestCase(3000, 1)]
        [TestCase(100, 2)]
        [TestCase(3000, 2)]
        public void Load_PutsTheProgramInMemory_AndStartsIt(int words, int bytesForEach)
        {
            Attach(Bootstrap(words, bytesForEach));
            PressLoad("1560&");

            Registers regs = _machine.Dbg_Cpu.regs;
            for (int i = 0; i < 20_000_000 && regs.runState != Registers.STATE.RUN; i++) _machine.Run(0u, 1);
            uint startedAt = regs.PC;

            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN), "the machine runs after the load; the console says: " + _console);
            _machine.Run(0u, 1000);
            Assert.That(startedAt, Is.EqualTo(LoadAddress), "the start address is the number in front of the CR");
            Assert.That(regs.PC, Is.EqualTo(LoadAddress), "the program jumps to itself at the start address");
            for (int i = 0; i < words; i++)
            {
                Assert.That(_machine.mem.ReadMemoryW((uint)((LoadAddress + i) << 1)), Is.EqualTo(ProgramWord(i)), "word " + i);
            }
        }

        [Test]
        public void Load_FloppyWithNoBootstrap_PrintsLoadError50()
        {
            Attach(new byte[FloppyBytes]);
            PressLoad("1560&");
            RunUntilConsoleHas("LOAD-ERROR");

            Assert.That(_console.ToString(), Does.Contain("** LOAD-ERROR:    50 **"));
        }

        [Test]
        public void Load_NoFloppyInTheDrive_PrintsLoadError20()
        {
            PressLoad("1560&");
            RunUntilConsoleHas("LOAD-ERROR");

            Assert.That(_console.ToString(), Does.Contain("** LOAD-ERROR:    20 **"));
        }

        /// <summary>
        /// Load code 21560, "DMA-load" in ND-11.021.1: the first 1024 words of the floppy go to
        /// address 0, and the program starts there.
        /// </summary>
        [Test]
        public void BlockLoad_CopiesTheFirstBlockToAddressZero()
        {
            byte[] image = new byte[FloppyBytes];
            for (int i = 0; i < 1025; i++)
            {
                image[i * 2] = (byte)(ProgramWord(i) >> 8);
                image[(i * 2) + 1] = (byte)ProgramWord(i);
            }

            Attach(image);
            ushort after = _machine.mem.ReadMemoryW(1024 << 1);
            PressLoad("21560&");

            Registers regs = _machine.Dbg_Cpu.regs;
            for (int i = 0; i < 200 && regs.runState != Registers.STATE.RUN; i++) _machine.Run(0u, 100_000);

            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN), "the machine runs after the load; the console says: " + _console);
            for (int i = 0; i < 1024; i++)
            {
                Assert.That(_machine.mem.ReadMemoryW((uint)(i << 1)), Is.EqualTo(ProgramWord(i)), "word " + i);
            }

            Assert.That(_machine.mem.ReadMemoryW(1024 << 1), Is.EqualTo(after), "no more than 1024 words");
        }

        /// <summary>The CPU tries again for as long as the card reports an error (microcode MAS1).</summary>
        [Test]
        public void BlockLoad_NoFloppyInTheDrive_KeepsTrying()
        {
            PressLoad("21560&");
            _machine.Run(0u, 1_000_000);

            Assert.That(_machine.Dbg_Cpu.regs.runState, Is.Not.EqualTo(Registers.STATE.RUN));
        }

        [Test]
        public void BootFromDrive_Floppy_GoesThroughTheCard()
        {
            Attach(Bootstrap(3000, 1));
            Assert.That(_machine.BootFromDrive("FD0", out string problem), Is.True, problem);

            Registers regs = _machine.Dbg_Cpu.regs;
            Assert.That(_machine.mem.ReadMemoryW(LoadAddress << 1), Is.Not.EqualTo(JumpToSelf), "nothing is loaded before the machine runs");
            for (int i = 0; i < 200 && regs.runState != Registers.STATE.RUN; i++) _machine.Run(0u, 100_000);

            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN));
            Assert.That(_machine.mem.ReadMemoryW((LoadAddress + 2999) << 1), Is.EqualTo(ProgramWord(2999)));
        }

        /// <summary>The TPE test floppy starts through the button, as on a real machine.</summary>
        [Test]
        public void Load_TpeFloppy_ComesToItsPrompt()
        {
            const string ImageName = "Nd-210523I01-XX-01D.img";
            string image = Path.Combine(RetroCore.Testing.TestDataFiles.Folder("NdFloppies"), ImageName);
            if (!File.Exists(image)) Assert.Ignore("TPE floppy image '" + ImageName + "' not found in the test data folder.");

            Attach(File.ReadAllBytes(image));
            PressLoad("1560&");
            RunUntilConsoleHas("TPE>");

            Assert.That(_console.ToString(), Does.Contain("TPE>"));
        }

        private static ushort ProgramWord(int i) => i == 0 ? JumpToSelf : (ushort)(0x5000 ^ i);

        private static byte[] Bootstrap(int words, int bytesForEach)
        {
            MemoryStream program = new MemoryStream();
            program.Write(Encoding.ASCII.GetBytes("2000\r\n0!"));
            WriteWord(program, LoadAddress);
            WriteWord(program, (ushort)words);
            ushort sum = 0;
            for (int i = 0; i < words; i++)
            {
                WriteWord(program, ProgramWord(i));
                sum += ProgramWord(i);
            }

            WriteWord(program, sum);

            // No number: action 0, start. In the form with one character in each word the card
            // sends one character after the checksum, otherwise two.
            program.WriteByte(0);

            byte[] bytes = program.ToArray();
            byte[] image = new byte[FloppyBytes];
            for (int i = 0; i < bytes.Length; i++) image[(i * bytesForEach) + bytesForEach - 1] = bytes[i];
            return image;
        }

        private static void WriteWord(Stream stream, ushort word)
        {
            stream.WriteByte((byte)(word >> 8));
            stream.WriteByte((byte)word);
        }

        private void Attach(byte[] image) =>
            Assert.That(_machine.AttachDeviceFile("FD0", "load.img", image, loadBootStrap: false), Is.True, _machine.LastAttachError);

        private void PressLoad(string keys)
        {
            _machine.Dbg_Cpu.regs.runState = Registers.STATE.STOP;
            _machine.Run(0u, 10_000); // the operator console comes up
            for (int i = 0; i < keys.Length; i++)
            {
                _machine.SerialDataOutput(keys[i]);
                _machine.Run(0u, 10_000);
            }
        }

        private void RunUntilConsoleHas(string text)
        {
            for (int i = 0; i < 300 && !_console.ToString().Contains(text, StringComparison.Ordinal); i++) _machine.Run(0u, 100_000);
            _machine.Run(0u, 500_000); // the rest of the line
        }
    }
}
