//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// What ends the halt state after HLT, and what does not.
    /// </summary>
    /// <remarks>
    /// Source: Intel, MCS-80/85 Family User's Manual, January 1983. The 8085 leaves it for RESET or a
    /// valid interrupt (page 2-16), and valid means pending, enabled and, for RST 5.5, 6.5 and 7.5,
    /// not masked (figure 2-11, page 2-8). TRAP is always valid. The 8080 leaves it for RESET, or for
    /// INT while interrupts are enabled (page 4-13).
    /// </remarks>
    [TestFixture]
    public class Cpu8080HaltTests
    {
        private const ushort ProgramStart = 0x1000;
        private const ushort AfterHalt = ProgramStart + 1;
        private const ushort StackTop = 0xFF00;
        private const byte OpcodeHlt = 0x76;
        private const byte OpcodeRst7 = 0xFF;

        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST7_5, true, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, true, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, true, true)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST7_5, false, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, false, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, false, false)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.INTR, false, false)]
        [TestCase(Cpu8080.CpuType.Cpu8080, Intel8080Registers.InterruptPin.INTR, false, false)]
        public void InterruptThatIsMaskedOrSwitchedOff_DoesNotEndTheHalt(
            Cpu8080.CpuType cpuType, Intel8080Registers.InterruptPin pin, bool enabled, bool masked)
        {
            Cpu8080 cpu = BuildHaltedCpu(cpuType, enabled);
            cpu.Registers.SetInterruptMask(pin, masked);
            Raise(cpu, pin);

            cpu.ExecuteOne();

            Assert.That(IsHalted(cpu), Is.True, "still halted");
            Assert.That(cpu.Registers.IsInterruptPending(pin), Is.True, "and the interrupt still waits");
            Assert.That(cpu.Registers.SP, Is.EqualTo(StackTop), "nothing was pushed");
        }

        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.TRAP, false, 0x24)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST7_5, true, 0x3C)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST6_5, true, 0x34)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.RST5_5, true, 0x2C)]
        [TestCase(Cpu8080.CpuType.CPU8085, Intel8080Registers.InterruptPin.INTR, true, 0x38)]
        [TestCase(Cpu8080.CpuType.Cpu8080, Intel8080Registers.InterruptPin.INTR, true, 0x38)]
        public void ValidInterrupt_EndsTheHalt_AndReturnsToTheInstructionAfterIt(
            Cpu8080.CpuType cpuType, Intel8080Registers.InterruptPin pin, bool enabled, int vector)
        {
            Cpu8080 cpu = BuildHaltedCpu(cpuType, enabled);
            Raise(cpu, pin);

            // Takes the interrupt and runs the NOP at its vector.
            cpu.ExecuteOne();

            Assert.That(IsHalted(cpu), Is.False);
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(vector + 1)));
            Assert.That(cpu.StackPullWord(), Is.EqualTo(AfterHalt), "return address");
        }

        [Test]
        public void Reset_EndsTheHalt()
        {
            Cpu8080 cpu = BuildHaltedCpu(Cpu8080.CpuType.CPU8085, interruptsEnabled: false);

            cpu.Reset();

            Assert.That(IsHalted(cpu), Is.False);
            Assert.That(cpu.Registers.PC, Is.Zero);
        }

        [TestCase(Cpu8080.CpuType.CPU8085)]
        [TestCase(Cpu8080.CpuType.Cpu8080)]
        public void HaltedProcessor_RunsNothing_WhileTimeGoesOn(Cpu8080.CpuType cpuType)
        {
            Cpu8080 cpu = BuildHaltedCpu(cpuType, interruptsEnabled: true);
            long clocks = cpu.TotalCycles;
            long instructions = cpu.TotalInstructionsExecuted;

            for (int i = 0; i < 10; i++)
            {
                Assert.That(cpu.ExecuteOne(), Is.EqualTo(1), "one halt state, one clock");
            }

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)AfterHalt));
            Assert.That(cpu.TotalCycles - clocks, Is.EqualTo(10));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(instructions));
        }

        private static bool IsHalted(Cpu8080 cpu) => cpu.Registers.stopMode.HasFlag(StopMode.WAIT);

        private static void Raise(Cpu8080 cpu, Intel8080Registers.InterruptPin pin)
        {
            if (pin == Intel8080Registers.InterruptPin.INTR)
            {
                cpu.Set_INTR_Opcode(OpcodeRst7);
            }
            else
            {
                cpu.SetInterruptPending(pin);
            }
        }

        /// <summary>
        /// Builds a processor that has just run a HLT, in memory that is otherwise all NOPs.
        /// </summary>
        private static Cpu8080 BuildHaltedCpu(Cpu8080.CpuType cpuType, bool interruptsEnabled)
        {
            Cpu8080TestFixture.TestBus bus = new Cpu8080TestFixture.TestBus();
            bus.WriteMemory(ProgramStart, OpcodeHlt);
            Cpu8080 cpu = new Cpu8080(bus, cpuType);
            cpu.Reset();
            cpu.Registers.PC = ProgramStart;
            cpu.Registers.SP = StackTop;
            cpu.Registers.InterruptEnable = interruptsEnabled;
            cpu.ExecuteOne();
            Assert.That(IsHalted(cpu), Is.True, "HLT must halt it");
            return cpu;
        }
    }
}
