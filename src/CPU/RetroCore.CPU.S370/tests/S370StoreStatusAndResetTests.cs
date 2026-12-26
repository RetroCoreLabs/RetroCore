//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// Store status (GA22-7000-4 page 54), SIGNAL PROCESSOR stop-and-store-status, program reset
    /// and initial program reset to the CPU itself (pages 51 and 97-98), and machine checks
    /// (page 172: this core has no source of one).
    /// </summary>
    [TestFixture]
    public sealed class S370StoreStatusAndResetTests
    {
        private const uint Code = 0x2000;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
        }

        [Test]
        public void SIGP_stop_and_store_status_stops_then_stores_every_field_at_its_absolute_address()
        {
            for (int n = 0; n < 16; n++) R.SetGeneral(n, 0x01010101u * (uint)n);
            R.SetControl(5, 0xCAFEF00Du);
            R.State.FPR0 = 0x4110000000000000ul;
            R.State.FPR6 = 0xC220000000000001ul;
            R.State.Prefix = 0x8000;                              // the save area is absolute: not moved
            Sigp(0x09);
            Assert.That(_cpu.Stopped, Is.False, "the stop comes at the end of the SIGP, not inside it");
            _cpu.ExecuteOne();
            Assert.That(_cpu.Stopped, Is.True);

            Assert.That(Double(256), Is.EqualTo(0x0000000000000000ul | Code + 4), "PSW, BC: ILC and code zero, CC 0");
            Assert.That(Word(264), Is.EqualTo(0x8000u), "prefix");
            Assert.That(Double(352), Is.EqualTo(0x4110000000000000ul));
            Assert.That(Double(376), Is.EqualTo(0xC220000000000001ul));
            for (int n = 0; n < 16; n++)
            {
                // Register 3 holds the CPU address the SIGP was sent to (0).
                uint expected = n == 3 ? 0u : 0x01010101u * (uint)n;
                Assert.That(Word(384 + (uint)(4 * n)), Is.EqualTo(expected), "GR" + n);
            }

            Assert.That(Word(448), Is.EqualTo(0x000000E0u), "CR0");
            Assert.That(Word(448 + 20), Is.EqualTo(0xCAFEF00Du), "CR5");
            Assert.That(Double(216), Is.EqualTo(0ul), "CPU timer");
            Assert.That(Double(224), Is.EqualTo(0ul), "clock comparator");
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x04040404u), "registers unchanged");
        }

        [Test]
        public void Store_status_leaves_the_model_dependent_word_268_alone()
        {
            S370TestFixture.Load(_mem, 268, 0xAA, 0xBB, 0xCC, 0xDD);
            Sigp(0x09);
            _cpu.ExecuteOne();
            Assert.That(Word(268), Is.EqualTo(0xAABBCCDDu));
        }

        [Test]
        public void Store_status_in_EC_mode_stores_the_PSW_as_it_is()
        {
            R.Psw = 0x0308000000000000ul;                         // EC, I/O and external masks
            Sigp(0x09);
            _cpu.ExecuteOne();
            Assert.That(Double(256), Is.EqualTo(0x0308000000000000ul | Code + 4));
        }

        [Test]
        public void Operator_store_status_works_only_in_the_stopped_state()
        {
            R.SetGeneral(1, 0x11111111);
            Assert.That(_cpu.StoreStatus(), Is.False, "operating: no effect");
            Assert.That(Word(388), Is.EqualTo(0u));
            _cpu.CpuReset();
            Assert.That(_cpu.StoreStatus(), Is.True);
            Assert.That(Word(388), Is.EqualTo(0x11111111u));
        }

        [Test]
        public void System360_has_no_store_status()
        {
            (S370Cpu cpu, _) = S370TestFixture.Create(S370Model.System360);
            Assert.That(cpu.StoreStatusInstalled, Is.False);
            Assert.Throws<InvalidOperationException>(() => cpu.StoreStatus());
        }

        [Test]
        public void SIGP_program_reset_resets_the_channels_then_the_CPU_keeping_PSW_and_registers()
        {
            ResettableChannels channels = new ResettableChannels();
            _cpu.Channels = channels;
            R.SetGeneral(9, 0x12345678);
            Sigp(0x08);
            Assert.That(channels.Resets, Is.EqualTo(1), "I/O system reset");
            Assert.That(_cpu.Stopped, Is.True, "CPU reset");
            Assert.That(R.PC, Is.EqualTo(Code + 4), "PSW kept");
            Assert.That(R.GetGeneral(9), Is.EqualTo(0x12345678u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
        }

        [Test]
        public void SIGP_initial_program_reset_resets_the_channels_and_clears_PSW_and_control_registers()
        {
            ResettableChannels channels = new ResettableChannels();
            _cpu.Channels = channels;
            R.SetControl(0, 0);
            Sigp(0x07);
            Assert.That(channels.Resets, Is.EqualTo(1));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(0u));
            Assert.That(R.GetControl(0), Is.EqualTo(0x000000E0u));
        }

        [Test]
        public void Program_reset_with_no_channels_attached_resets_the_CPU()
        {
            Sigp(0x08);
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.STOP));
        }

        [Test]
        public void Wait_enabled_only_for_machine_checks_stops_because_nothing_can_end_it()
        {
            // PSW bit 13 on, wait bit on, nothing else enabled: no machine-check source exists.
            S370TestFixture.Load(_mem, 0x400, 0x00, 0x06, 0x00, 0x00, 0x00, 0x00, 0x30, 0x00);
            S370TestFixture.Load(_mem, Code, 0x82, 0x00, 0x04, 0x00);   // LPSW 0x400
            R.Psw = Code;
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT));
            Assert.That(_cpu.MachineCheckSources, Does.StartWith("none"));
        }

        private void Sigp(int order)
        {
            S370TestFixture.Load(_mem, Code, 0xAE, 0x13, 0x00, (byte)order);   // SIGP 1,3,order
            R.SetGeneral(3, _cpu.CpuAddress);
            R.Psw = (R.Psw & 0xFFFFFFFFFF000000ul) | Code;
            _cpu.ExecuteOne();
        }

        private uint Word(uint address) =>
            ((uint)_mem[address] << 24) | ((uint)_mem[address + 1] << 16) | ((uint)_mem[address + 2] << 8) | _mem[address + 3];

        private ulong Double(uint address) => ((ulong)Word(address) << 32) | Word(address + 4);

        /// <summary>Channels that count I/O system resets.</summary>
        private sealed class ResettableChannels : IS370Channels, IS370ChannelReset
        {
            public int Resets { get; private set; }

            public void IoSystemReset() => Resets++;

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = 0;
                csw = 0;
                return false;
            }

            public int StartIo(ushort ioAddress, bool fastRelease) => 3;

            public int TestIo(ushort ioAddress, bool clear) => 3;

            public int HaltIo(ushort ioAddress, bool deviceOnly) => 3;

            public int TestChannel(int channel) => 3;

            public int StoreChannelId(int channel) => 3;
        }
    }
}
