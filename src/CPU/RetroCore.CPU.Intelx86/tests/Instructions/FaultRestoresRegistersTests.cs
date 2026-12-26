//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Intelx86.Translation;
using NUnit.Framework;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// When the memory write of a read-modify-write instruction faults, the registers and
    /// flags are as they were before the instruction, so the restarted instruction computes
    /// the same result.
    /// </summary>
    /// <remarks>
    /// i486 Programmer's Reference Manual (1992), section 9.2, Instruction Restart (486prm.txt
    /// lines 9986-9988): "if the exception is a fault, the processor registers are restored to
    /// the state they held before execution of the instruction began. This permits instruction
    /// restart." Each test writes through a read-only data segment, which is #GP(0) on the
    /// write after the read has succeeded. Found 2026-11-10 comparing the core with the manual.
    /// </remarks>
    [TestFixture]
    public class FaultRestoresRegistersTests
    {
        [Test]
        public void Xadd_WriteFaults_RegisterUnchanged()
        {
            // xadd [0],al: AL would get the old memory byte before the write.
            var (cpu, bus) = MakeReadOnlyDs(0x0F, 0xC0, 0x05);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = 0x05;
            bus.Memory[0x40000] = 0x01;

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0u, "XADD to a read-only segment");
            Assert.That(s.EAX & 0xFF, Is.EqualTo(0x05u), "AL restored");
            Assert.That(bus.Memory[0x40000], Is.EqualTo((byte)0x01), "memory unchanged");
        }

        [Test]
        public void Adc_WriteFaults_CarryUnchanged()
        {
            // adc [0],al with CF set: 01 + 01 + 1 = 03 clears CF before the write.
            var (cpu, bus) = MakeReadOnlyDs(0x10, 0x05);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = 0x01;
            s.CF = true;
            bus.Memory[0x40000] = 0x01;

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0u, "ADC to a read-only segment");
            Assert.That(s.CF, Is.True, "CF restored, so the restarted ADC adds the carry again");
        }

        [Test]
        public void XchgWithMemory_WriteFaults_RegisterUnchanged()
        {
            // xchg [0],al
            var (cpu, bus) = MakeReadOnlyDs(0x86, 0x05);
            ref CpuState8086 s = ref cpu.Registers.State;
            s.EAX = 0x05;
            bus.Memory[0x40000] = 0x01;

            cpu.ExecuteOne();

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0u, "XCHG with a read-only segment");
            Assert.That(s.EAX & 0xFF, Is.EqualTo(0x05u), "AL restored");
        }

        [Test]
        public void RepMovsb_ThirdWriteFaults_KeepsTheTwoRepetitionsDone()
        {
            // "If the instruction has a repeat prefix, transfer takes place at the end of the
            // current iteration with the registers set to execute the next iteration" (486prm.txt
            // lines 9979-9981): the two finished repetitions stay done, and the restart carries
            // on with the third. ES = 18h is a writable data segment at 40000 with limit 67, so
            // the writes to 66 and 67 work and the one to 68 is #GP(0).
            var (cpu, bus) = LtrTests.Make(0x92, 0x0000);
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 0, 0x18);
            bus.Memory[0x5000] = 0xF3;   // rep movsb
            bus.Memory[0x5001] = 0xA4;
            s.ESI = 0x100;
            s.EDI = 0x66;
            s.ECX = 4;
            bus.Memory[0x100] = 0x11;
            bus.Memory[0x101] = 0x22;
            bus.Memory[0x102] = 0x33;

            RepTestRun.RunWhole(cpu);

            LtrTests.AssertFault(cpu, bus, 0x2000u, 0u, "REP MOVSB past the ES limit");
            Assert.That(s.ECX, Is.EqualTo(2u), "two repetitions done");
            Assert.That(s.ESI, Is.EqualTo(0x102u), "source index after two");
            Assert.That(s.EDI, Is.EqualTo(0x68u), "destination index after two");
            Assert.That(bus.Memory[0x40066], Is.EqualTo((byte)0x11));
            Assert.That(bus.Memory[0x40067], Is.EqualTo((byte)0x22));
        }

        // Protected mode at ring 0 (LtrTests.Make) with DS = 18h, a read-only byte-granular data
        // segment at 40000 (limit 67), and the given code at 5000 (16-bit code, 32-bit segment:
        // the ModRM forms use 32-bit addressing, so 05 is disp32 = 0).
        private static (Cpu8086 cpu, TestBus bus) MakeReadOnlyDs(params byte[] code)
        {
            var (cpu, bus) = LtrTests.Make(0x90, 0x0000);
            ref CpuState8086 s = ref cpu.Registers.State;
            SegmentLoader.Load(ref s, 3, 0x18);
            int i = 0;
            for (; i < code.Length; i++)
            {
                bus.Memory[0x5000 + i] = code[i];
            }
            // disp32 = 0
            bus.Memory[0x5000 + i + 0] = 0x00;
            bus.Memory[0x5000 + i + 1] = 0x00;
            bus.Memory[0x5000 + i + 2] = 0x00;
            bus.Memory[0x5000 + i + 3] = 0x00;
            return (cpu, bus);
        }
    }
}
