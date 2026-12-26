//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Models, power-on reset values, the PSW layout, register metadata and main storage.
    /// </summary>
    [TestFixture]
    public class S370StateAndResetTests
    {
        /// <summary>
        /// Build a core on 64 KB of storage.
        /// </summary>
        /// <param name="model">
        /// The model.
        /// </param>
        /// <returns>
        /// The core.
        /// </returns>
        private static S370Cpu NewCpu(S370Model model) => S370TestFixture.Create(model).Cpu;

        [Test]
        public void System370_power_on_sets_control_registers_from_GA22_7000_4_page_37()
        {
            S370Cpu cpu = NewCpu(S370Model.System370);
            CpuStateS370 s = cpu.Registers.State;

            Assert.That(s.CR0, Is.EqualTo(0x000000E0u), "CR0 bits 24-26 are one");
            Assert.That(s.CR2, Is.EqualTo(0xFFFFFFFFu), "CR2 channel masks are all one");
            Assert.That(s.CR14, Is.EqualTo(0xC2000000u), "CR14 bits 0, 1 and 6 are one");
            Assert.That(s.CR15, Is.EqualTo(0x00000200u), "CR15 bit 22 is one: MCEL address 512");
            uint[] zero = { s.CR1, s.CR3, s.CR4, s.CR5, s.CR6, s.CR7, s.CR8, s.CR9, s.CR10, s.CR11, s.CR12, s.CR13 };
            for (int i = 0; i < zero.Length; i++) Assert.That(zero[i], Is.EqualTo(0u), "other control registers are zero");
            Assert.That(cpu.Registers.Psw, Is.EqualTo(0UL), "initial CPU reset sets the PSW to zero");
            Assert.That(s.Prefix, Is.EqualTo(0u));
            Assert.That(s.CpuTimer, Is.EqualTo(0UL));
            Assert.That(s.ClockComparator, Is.EqualTo(0UL));
        }

        [Test]
        public void System360_power_on_has_no_control_registers_set()
        {
            S370Cpu cpu = NewCpu(S370Model.System360);
            Assert.That(cpu.Model.HasControlRegisters, Is.False);
            Assert.That(cpu.Registers.State.CR0, Is.EqualTo(0u));
            Assert.That(cpu.Registers.State.CR14, Is.EqualTo(0u));
            Assert.That(cpu.Registers.Psw, Is.EqualTo(0UL));
        }

        [Test]
        public void Reset_clears_registers_a_program_changed()
        {
            S370Cpu cpu = NewCpu(S370Model.System370);
            cpu.Registers.SetGeneral(5, 0xDEADBEEF);
            cpu.Registers.SetFloating(6, 0x4110000000000000UL);
            cpu.Registers.SetControl(0, 0x12345678);
            cpu.Registers.Psw = 0xFFFFFFFFFFFFFFFFUL;

            cpu.Reset();

            Assert.That(cpu.Registers.GetGeneral(5), Is.EqualTo(0u));
            Assert.That(cpu.Registers.GetFloating(6), Is.EqualTo(0UL));
            Assert.That(cpu.Registers.GetControl(0), Is.EqualTo(0x000000E0u));
            Assert.That(cpu.Registers.Psw, Is.EqualTo(0UL));
        }

        [Test]
        public void Models_have_the_expected_instruction_groups()
        {
            S370ModelProfile s360 = S370ModelProfile.Resolve(S370Model.System360);
            S370ModelProfile s370 = S370ModelProfile.Resolve(S370Model.System370);

            Assert.That(s360.Has(S370Facility.Standard | S370Facility.Decimal | S370Facility.FloatingPoint), Is.True);
            Assert.That(s360.Has(S370Facility.System370Standard), Is.False);
            Assert.That(s360.Has(S370Facility.CompareAndSwap), Is.False);
            Assert.That(s370.Has(S370Facility.System370Standard | S370Facility.ControlRegisters | S370Facility.CompareAndSwap), Is.True);
            Assert.That(s360.HasInstructionTiming, Is.False, "the architecture manual gives no times");
            Assert.That(s370.HasInstructionTiming, Is.False, "the architecture manual gives no times");
        }

        [Test]
        public void Psw_fields_sit_at_the_bits_of_GA22_6821_8_figure_14()
        {
            S370Registers r = NewCpu(S370Model.System360).Registers;

            // One field at a time, so a field in the wrong place cannot hide behind another.
            r.Psw = 0; r.SystemMask = 0xA5; Assert.That(r.Psw, Is.EqualTo(0xA500000000000000UL), "system mask bits 0-7");
            r.Psw = 0; r.ProtectionKey = 0x9; Assert.That(r.Psw, Is.EqualTo(0x0090000000000000UL), "key bits 8-11");
            r.Psw = 0; r.PswBit12 = true; Assert.That(r.Psw, Is.EqualTo(0x0008000000000000UL), "bit 12");
            r.Psw = 0; r.MachineCheckMask = true; Assert.That(r.Psw, Is.EqualTo(0x0004000000000000UL), "bit 13");
            r.Psw = 0; r.WaitState = true; Assert.That(r.Psw, Is.EqualTo(0x0002000000000000UL), "bit 14");
            r.Psw = 0; r.ProblemState = true; Assert.That(r.Psw, Is.EqualTo(0x0001000000000000UL), "bit 15");
            r.Psw = 0; r.InterruptionCode = 0x1234; Assert.That(r.Psw, Is.EqualTo(0x0000123400000000UL), "interruption code bits 16-31");
            r.Psw = 0; r.InstructionLengthCode = 3; Assert.That(r.Psw, Is.EqualTo(0x00000000C0000000UL), "ILC bits 32-33");
            r.Psw = 0; r.ConditionCode = 2; Assert.That(r.Psw, Is.EqualTo(0x0000000020000000UL), "CC bits 34-35");
            r.Psw = 0; r.ProgramMask = 0xF; Assert.That(r.Psw, Is.EqualTo(0x000000000F000000UL), "program mask bits 36-39");
            r.Psw = 0; r.PC = 0x123456; Assert.That(r.Psw, Is.EqualTo(0x0000000000123456UL), "instruction address bits 40-63");
        }

        [Test]
        public void Psw_written_whole_comes_back_unchanged()
        {
            S370Registers r = NewCpu(S370Model.System370).Registers;
            ulong[] samples = { 0x0000000000000000UL, 0xFFFFFFFFFFFFFFFFUL, 0xFF06000000001000UL, 0x000E0000E2345678UL };
            for (int i = 0; i < samples.Length; i++)
            {
                r.Psw = samples[i];
                Assert.That(r.Psw, Is.EqualTo(samples[i]), "PSW " + samples[i].ToString("X16"));
            }
        }

        [Test]
        public void General_register_accessors_reach_the_numbered_field()
        {
            S370Registers r = NewCpu(S370Model.System360).Registers;
            for (int i = 0; i < 16; i++) r.SetGeneral(i, (uint)(0x01010101 * (i + 1)));
            Assert.That(r.State.GPR0, Is.EqualTo(0x01010101u));
            Assert.That(r.State.GPR12, Is.EqualTo(0x0D0D0D0Du));
            Assert.That(r.State.GPR15, Is.EqualTo(0x10101010u));
            Assert.That(r.R7, Is.EqualTo(0x08080808u), "the R7 property reads GPR7");
        }

        [Test]
        public void Floating_register_numbers_0_2_4_6_reach_their_fields()
        {
            S370Registers r = NewCpu(S370Model.System360).Registers;
            r.SetFloating(0, 1); r.SetFloating(2, 2); r.SetFloating(4, 3); r.SetFloating(6, 4);
            Assert.That(r.State.FPR0, Is.EqualTo(1UL));
            Assert.That(r.State.FPR2, Is.EqualTo(2UL));
            Assert.That(r.State.FPR4, Is.EqualTo(3UL));
            Assert.That(r.State.FPR6, Is.EqualTo(4UL));
        }

        [Test]
        public void Storage_size_must_be_whole_2048_byte_blocks_up_to_16_MiB()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => S370TestFixture.Create(S370Model.System370, 1024));
            Assert.Throws<ArgumentOutOfRangeException>(() => S370TestFixture.Create(S370Model.System370, 4096 + 2));
            Assert.That(S370TestFixture.Create(S370Model.System370, 2048).Cpu.StorageSize, Is.EqualTo(2048u));
        }

        [Test]
        public void Storage_through_the_bus_is_big_endian()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System370, 4096);
            cpu.SystemBus.WriteMemory32(0x100, 0x12345678);
            Assert.That(mem[0x100], Is.EqualTo(0x12), "lowest address holds the most significant byte");
            Assert.That(mem[0x103], Is.EqualTo(0x78));
            Assert.That(cpu.SystemBus.ReadMemory16(0x102), Is.EqualTo(0x5678));
        }

        [Test]
        public void IsInStorage_stops_at_the_installed_size()
        {
            S370Cpu cpu = S370TestFixture.Create(S370Model.System370, 4096).Cpu;
            Assert.That(cpu.IsInStorage(4095, 1), Is.True, "last byte");
            Assert.That(cpu.IsInStorage(4096, 1), Is.False, "first byte past the end");
            Assert.That(cpu.IsInStorage(4092, 4), Is.True, "last fullword");
            Assert.That(cpu.IsInStorage(4093, 4), Is.False, "fullword running past the end");
        }

        [Test]
        public void Cpu_is_a_CpuBase_with_its_registers_and_disassembler()
        {
            S370Cpu cpu = NewCpu(S370Model.System370);
            Assert.That(cpu, Is.InstanceOf<RetroCore.CPU.Base.CpuBase>());
            Assert.That(cpu.CpuRegisters, Is.SameAs(cpu.Registers));
            Assert.That(cpu.DebuggerDisassembler, Is.SameAs(cpu.Disassembler));
            Assert.That(cpu.AddressMask, Is.EqualTo(0x00FFFFFFu));
        }

        [Test]
        public void Shared_register_view_finds_every_described_register()
        {
            S370Registers r = NewCpu(S370Model.System370).Registers;
            r.SetGeneral(12, 0x00001000);
            r.PC = 0x123456;
            RetroCore.CPU.Base.Registers.RegisterInfo info = r.GetRegisterInfo();

            // IA + CCPM + PSW + 8 PSW parts + 16 general + 4 floating + FPC + 16 control = 48, plus the
            // 12 additional floating-point registers F1, F3, F5, F7-F15 (described always, usable
            // only with the binary floating-point group) = 60, plus the shared base class's own
            // "Flags" text register (RegistersBase, flags as letters) = 61.
            Assert.That(info.Registers.Count, Is.EqualTo(61));
            string[] names = { "IA", "CCPM", "PSW", "R0", "R12", "R15", "F0", "F1", "F6", "F15", "FPC", "CR0", "CR15", "ILC", "INTCODE" };
            for (int i = 0; i < names.Length; i++)
            {
                Assert.That(info.GetRegisterByName(names[i]), Is.Not.Null, "register " + names[i] + " not found");
            }
        }
    }
}
