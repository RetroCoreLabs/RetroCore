//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Phase 2 (2026-09-06) — CPU shutdown (a fault raised while delivering #DF, the
    /// "triple fault") is wired to the PC/AT board's CPU reset line, the same path
    /// the 8042 command 0xFE and the port-92h fast reset use. MEASURED before this:
    /// pcat386 / pcat486 with the Bochs rombios raised #UD 85,788 times at one EIP
    /// with IDTR limit 0 and spun forever. Now the CPU shuts down, the board resets
    /// it to FFFF:0000 in real mode, and it runs again. No BIOS is needed for these
    /// tests: the code that faults is planted in low RAM.
    /// </summary>
    [TestFixture]
    public class PcAtCpuShutdownResetTests
    {
        private const uint CodeLinear = 0x00000500u;   // 0000:0500 — low RAM, below the IVT-free zone

        /// <summary>
        /// A 286 in real mode with IDTR limit 0 executes INT 3: vector 3 is past the
        /// IDT limit → #GP → (also out of range) #DF → (out of range) shutdown. The
        /// board pulses reset from inside that one ExecuteOne, so after Run(1) the CPU
        /// sits at the x86 reset vector in real mode with the shutdown flag clear, and
        /// a further Run retires instructions again.
        /// </summary>
        [Test]
        public void TripleFault_286_ResetsCpuToResetVector_AndRunsAgain()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            s.CS = 0x0000;
            s.IP = 0x0500;
            s.SS = 0x0000;
            s.SP = 0x0FF0;
            s.IdtrLimit = 0;                      // no vector is reachable
            machine.Bus.WriteMemory(CodeLinear, 0xCC);   // INT 3

            long executed = machine.Run(1);

            Assert.That(executed, Is.EqualTo(1));
            Assert.That(s.Shutdown, Is.False, "the board reset the CPU out of shutdown");
            Assert.That(s.CS, Is.EqualTo((ushort)0xFFFF), "reset vector CS");
            Assert.That(s.EIP, Is.EqualTo(0u), "reset vector EIP");
            Assert.That((s.CR0 & 0x1u), Is.EqualTo(0u), "real mode after reset");
            Assert.That(s.IdtrLimit, Is.EqualTo((ushort)0x3FF), "IDTR back at its reset value");
            Assert.That(machine.RunState, Is.Not.EqualTo(MachineRunState.Halted), "the machine is not halted by a triple fault");

            long before = s.TotalInstructionsExecuted;
            machine.Run(100);
            Assert.That(s.TotalInstructionsExecuted, Is.GreaterThan(before), "the CPU executes again after the reset");
        }

        /// <summary>
        /// A 386 in protected mode with IDTR limit 0 executes UD2 (0F 0B): #UD → #GP →
        /// #DF → shutdown → board reset. Same outcome as the real-mode case: back at
        /// FFFF:0000 in real mode, and running.
        /// </summary>
        [Test]
        public void TripleFault_386_ProtectedMode_ResetsCpuToResetVector()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            // Flat real-mode-shaped shadows are enough: CS base 0, limit 64 KB, SS the same.
            s.CS = 0x0008;
            s.EIP = 0x0500;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF;
            s.CsAccess = 0x9A;
            s.SS = 0x0010;
            s.SP = 0x0FF0;
            s.SsBase = 0;
            s.SsLimit = 0xFFFF;
            s.SsAccess = 0x93;
            s.IdtrLimit = 0;
            s.CR0 |= 0x1u;
            machine.Cpu80x86.OnCr0Changed();
            machine.Bus.WriteMemory(CodeLinear, 0x0F);
            machine.Bus.WriteMemory(CodeLinear + 1, 0x0B);

            machine.Run(1);

            Assert.That(s.Shutdown, Is.False);
            Assert.That(s.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(s.EIP, Is.EqualTo(0u));
            Assert.That((s.CR0 & 0x1u), Is.EqualTo(0u), "real mode after reset");

            long before = s.TotalInstructionsExecuted;
            machine.Run(100);
            Assert.That(s.TotalInstructionsExecuted, Is.GreaterThan(before));
        }

        /// <summary>
        /// CLI then HLT in protected mode stops the CPU and leaves it stopped: the board
        /// resets only on a shutdown cycle, never on a halt (Intel 80286 Programmer's
        /// Reference Manual, 11.6). An operating system that halts at the end of its
        /// shutdown must stay halted, not restart through the BIOS.
        /// </summary>
        [Test]
        public void ProtectedMode_CliHlt_StaysHalted_NoReset()
        {
            PcAt386Machine machine = new PcAt386Machine();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            s.CS = 0x0008;
            s.EIP = 0x0500;
            s.CsBase = 0;
            s.CsLimit = 0xFFFF;
            s.CsAccess = 0x9A;
            s.SS = 0x0010;
            s.SP = 0x0FF0;
            s.SsBase = 0;
            s.SsLimit = 0xFFFF;
            s.SsAccess = 0x93;
            s.CR0 |= 0x1u;
            machine.Cpu80x86.OnCr0Changed();
            machine.Bus.WriteMemory(CodeLinear, 0xFA);       // CLI
            machine.Bus.WriteMemory(CodeLinear + 1, 0xF4);   // HLT

            machine.Run(10);

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Halted), "the machine stops on CLI; HLT");
            Assert.That(s.CS, Is.EqualTo((ushort)0x0008), "no reset: CS is still the protected-mode selector");
            Assert.That((s.CR0 & 0x1u), Is.EqualTo(1u), "no reset: still in protected mode");
            Assert.That(s.EIP, Is.EqualTo(0x0502u), "stopped after the HLT");
        }

        /// <summary>
        /// Port 92h bit 0 on the CS4031 board: only a 0 to 1 change asks for a CPU reset, and the
        /// reset arrives about 16 bus clocks later, so the CPU can halt first (CS4031 data sheet
        /// p.55). Index 07h is 00h after power-on: bus clock = CLK2 / 20, so 16 bus clocks are
        /// 160 CPU clocks. A halted CPU spends one clock per step.
        /// </summary>
        [Test]
        public void Cs4031_Port92Bit0Rise_ResetsAfter16BusClocks_EvenWhileHalted_AndOnlyOnTheRise()
        {
            PcAt486Cs4031Machine machine = AmiCs4031Setup.NewBoard();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;

            ParkHalted(ref s);
            machine.Bus.WriteIO(0x92, 0x01);
            machine.Run(100);
            Assert.That(s.CS, Is.EqualTo((ushort)0x1234), "100 clocks after the rise the reset has not arrived");
            Assert.That(machine.RunState, Is.Not.EqualTo(MachineRunState.Halted), "a halted CPU waits for the reset on its way");
            machine.Run(59);
            Assert.That(s.CS, Is.EqualTo((ushort)0x1234), "159 clocks after the rise the reset has still not arrived");
            machine.Run(1);
            Assert.That(s.CS, Is.EqualTo((ushort)0xFFFF), "the reset reached the halted CPU at clock 160 (reset vector, as in the tests above)");
            Assert.That(s.EIP, Is.EqualTo(0u));

            // Bit 0 is still 1: writing 1 again is no rise, so no reset.
            ParkHalted(ref s);
            machine.Bus.WriteIO(0x92, 0x01);
            machine.Run(400);
            Assert.That(s.CS, Is.EqualTo((ushort)0x1234), "writing 1 over 1 does not reset");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Halted));

            // 0 then 1 is a rise again.
            machine.Bus.WriteIO(0x92, 0x00);
            machine.Bus.WriteIO(0x92, 0x01);
            machine.Run(160);
            Assert.That(s.CS, Is.EqualTo((ushort)0xFFFF), "0 then 1 resets, 160 clocks later");
            Assert.That(s.EIP, Is.EqualTo(0u));
        }

        // Halts the CPU with interrupts off at a recognisable address.
        private static void ParkHalted(ref CpuState8086 s)
        {
            s.CS = 0x1234;
            s.IP = 0x0010;
            s.IF = false;
            s.Halted = true;
        }

        /// <summary>
        /// The shutdown flag forced from outside (no CPU callback fires): the run loop
        /// itself notices a shut-down CPU and gives it the same board reset, so a host
        /// or a debugger that sets the flag gets the AT behaviour too.
        /// </summary>
        [Test]
        public void ForcedShutdownFlag_RunLoopResetsCpu()
        {
            PcAt286Machine machine = new PcAt286Machine();
            machine.Reset();
            ref CpuState8086 s = ref machine.Cpu80x86.Registers.State;
            s.CS = 0x1234;
            s.IP = 0x0010;
            s.Shutdown = true;

            machine.Run(1);

            Assert.That(s.Shutdown, Is.False, "the run loop reset the shut-down CPU");
            Assert.That(s.CS, Is.EqualTo((ushort)0xFFFF));
            Assert.That(s.IP, Is.EqualTo((ushort)0x0000));

            long before = s.TotalInstructionsExecuted;
            machine.Run(50);
            Assert.That(s.TotalInstructionsExecuted, Is.GreaterThan(before));
        }
    }
}
