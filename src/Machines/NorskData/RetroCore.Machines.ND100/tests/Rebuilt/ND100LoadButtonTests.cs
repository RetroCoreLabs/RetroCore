//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;
using NUnit.Framework;
using RetroCore.CPU.ND100;
using RetroCore.Buses.NDBus.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The ND-100's own way to boot from a disk: the operator types the load code and "&amp;" at the
    /// operator console, and the CPU reads the first 1024 words of the disk into memory from
    /// address 0 through the disk card's I/O ports and starts at address 0.
    /// </summary>
    [TestFixture]
    [NonParallelizable] // makes a whole machine
    public sealed class ND100LoadButtonTests
    {
        private const int BootWords = 1024;     // the load reads 2000 octal words
        private const ushort JumpToSelf = 0xA800; // 124000 octal: JMP * + 0

        [TestCase("SMD", "BD0", "21540", TestName = "Load_ReadsTheFirstBlock_FromTheSmdDisk")]
        [TestCase("HD", "HD0", "20500", TestName = "Load_ReadsTheFirstBlock_FromTheWinchesterDisk")]
        public void Load_ReadsTheFirstBlock(string card, string drive, string loadCode)
        {
            ND100Machine machine = new ND100Machine(MachineEnvironment.Test);
            StringBuilder console = new StringBuilder();
            machine.ConnectionManager.OnActiveConsoleOutput += (int device, char c) => console.Append((char)(c & 0x7F));
            machine.CreateAndRegisterDevice(card, 0);

            // Word 0 jumps to itself, so the loaded words stay as they are. The others hold their
            // own number with a pattern on top, so a word in the wrong place shows.
            byte[] image = new byte[78643200];
            for (int i = 0; i < BootWords; i++)
            {
                ushort word = i == 0 ? JumpToSelf : (ushort)(0x5000 ^ i);
                image[i * 2] = (byte)(word >> 8);
                image[(i * 2) + 1] = (byte)word;
            }

            Assert.That(machine.AttachDeviceFile(drive, "boot.img", image, loadBootStrap: false), Is.True, machine.LastAttachError);

            Registers regs = machine.Dbg_Cpu.regs;
            regs.runState = Registers.STATE.STOP;
            machine.Run(0u, 10_000); // the operator console comes up
            string code = loadCode + "&";
            for (int i = 0; i < code.Length; i++)
            {
                machine.SerialDataOutput(code[i]);
                machine.Run(0u, 10_000);
            }

            for (int i = 0; i < 200 && regs.runState != Registers.STATE.RUN; i++) machine.Run(0u, 100_000);

            Assert.That(regs.runState, Is.EqualTo(Registers.STATE.RUN), "the machine runs after the load; the console says: " + console);
            for (int i = 0; i < BootWords; i++)
            {
                ushort expected = i == 0 ? JumpToSelf : (ushort)(0x5000 ^ i);
                Assert.That(machine.mem.ReadMemoryW((uint)(i << 1)), Is.EqualTo(expected), "word " + i);
            }
        }
    }
}
