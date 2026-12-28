//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.Intel8080;
using RetroCore.Machines.TdvFamily;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// HLT on the terminal: the processor stands still, the chips go on, and an interrupt starts it
    /// again. The firmware itself has no HLT; the test puts one in work RAM.
    /// </summary>
    [TestFixture]
    public class Tdv2200HaltTests
    {
        // In the 2 KB work RAM (5800-5FFF), with the stack just below the code.
        private const ushort Code = 0x5EFC;
        private const ushort AfterHalt = Code + 2;
        private const byte OpcodeDi = 0xF3;
        private const byte OpcodeEi = 0xFB;
        private const byte OpcodeHlt = 0x76;
        private const byte OpcodeInrA = 0x3C;

        // Enough for the firmware to have set up the display controller, which gives the 50 Hz interrupt.
        private const int BootInstructions = 6_000_000;

        [Test]
        public void HaltWithInterruptsOff_StandsStill_WhileTheChipsGoOn()
        {
            TDV2200Machine machine = BootedAt(OpcodeDi);
            machine.Run(2);
            Assert.That(IsHalted(machine), Is.True, "DI and HLT ran");
            long instructions = machine.Cpu.TotalInstructionsExecuted;
            long clocks = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            // Three frames of the 50 Hz display; each step of a halted processor is one clock.
            int threeFrames = (int)(machine.CurrentCpuHz * 3 / 50);
            machine.Run(threeFrames);

            Assert.That(machine.Intel8085.Registers.PC, Is.EqualTo((uint)AfterHalt), "no instruction ran");
            Assert.That(machine.Cpu.TotalInstructionsExecuted, Is.EqualTo(instructions), "and none was counted");
            Assert.That(machine.Cpu.TotalCycles - clocks, Is.EqualTo(threeFrames), "time went on");
            Assert.That(machine.DeviceScheduler!.CurrentTick - ticks, Is.EqualTo(threeFrames), "for the chips too");
            Assert.That(machine.Intel8085.Registers.IsInterruptPending(Intel8080Registers.InterruptPin.RST7_5), Is.True,
                "the display controller went on and asked for its frame interrupt");
        }

        [Test]
        public void HaltWithInterruptsOn_EndsAtTheNextInterrupt()
        {
            TDV2200Machine machine = BootedAt(OpcodeEi);
            ushort stack = machine.Intel8085.Registers.SP;
            machine.Run(2);
            Assert.That(IsHalted(machine), Is.True, "EI and HLT ran");

            int steps = 0;
            int twoFrames = (int)(machine.CurrentCpuHz * 2 / 50);
            while (IsHalted(machine))
            {
                machine.Run(1);
                Assert.That(++steps, Is.LessThan(twoFrames), "the frame interrupt never ended the halt");
            }

            TestContext.Out.WriteLine("halted for " + steps + " clocks");
            Assert.That(steps, Is.GreaterThan(1), "it did stand still");
            int returnAddress = machine.MemoryMap.PeekByte((uint)(stack - 2)) | (machine.MemoryMap.PeekByte((uint)(stack - 1)) << 8);
            Assert.That(returnAddress, Is.EqualTo(AfterHalt), "the handler returns to the instruction after HLT");
        }

        private static bool IsHalted(TDV2200Machine machine)
            => machine.Intel8085.Registers.stopMode.HasFlag(StopMode.WAIT);

        /// <summary>
        /// A started terminal about to run one instruction (DI or EI), HLT and INR A.
        /// </summary>
        private static TDV2200Machine BootedAt(byte first)
        {
            RetroCore.Testing.TestRoms.Require(typeof(TDV2200Machine));
            TDV2200Machine machine = new TDV2200Machine();
            // Nothing here changes the set-up, but the user's saved one must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.HaltTests", Guid.NewGuid().ToString("N"));
            machine.Cpu.ClockSpeed = 0;
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(BootInstructions);
            machine.MemoryMap.WriteByte(Code, first);
            machine.MemoryMap.WriteByte(Code + 1, OpcodeHlt);
            machine.MemoryMap.WriteByte(AfterHalt, OpcodeInrA);
            Intel8080Registers registers = machine.Intel8085.Registers;
            registers.InterruptPending = 0;
            registers.InterruptEnable = false;
            registers.SetInterruptMask(Intel8080Registers.InterruptPin.RST7_5, false);
            registers.SP = Code;
            registers.PC = Code;
            return machine;
        }
    }
}
