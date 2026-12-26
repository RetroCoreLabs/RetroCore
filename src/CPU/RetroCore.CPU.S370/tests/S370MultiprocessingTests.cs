//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.SystemBus;
using NUnit.Framework;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// The multiprocessing feature on one CPU: prefixing (GA22-7000-4 pages 95-96), SET PREFIX
    /// and STORE PREFIX (pages 109 and 113; the 4K-block test from GA22-7000-6 page 10-10),
    /// SIGNAL PROCESSOR (pages 97-100 and 110-111), emergency signal and external call (page
    /// 87), the stop function (pages 30-31), CPU reset and initial CPU reset (page 51), and the
    /// feature switched off (operation exception).
    /// </summary>
    [TestFixture]
    public sealed class S370MultiprocessingTests
    {
        /// <summary>Prefix the tests use: absolute 0x8000-0x8FFF holds this CPU's real 0-4095.</summary>
        private const uint TestPrefix = 0x8000;

        /// <summary>Where the test programs run: outside real block 0 and the prefix block.</summary>
        private const uint Code = 0x2000;

        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

            // Program new PSWs in both candidate blocks, disabled BC: absolute 104 -> 0x600,
            // absolute 0x8000+104 -> 0x700. Which one is fetched shows whether prefixing applied.
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
            S370TestFixture.Load(_mem, TestPrefix + 104, 0, 0, 0, 0, 0, 0, 0x07, 0x00);
        }

        // ------------------------------------------------------------------ SPX / STPX

        [Test]
        public void SPX_loads_bits_8_to_19_and_STPX_stores_them_with_zeros_elsewhere()
        {
            R.SetGeneral(5, 0x3000);
            S370TestFixture.Load(_mem, 0x3000, 0xFF, 0x00, 0x8A, 0xBC);         // bits 0-7 and 20-31 ignored
            S370TestFixture.Load(_mem, Code, 0xB2, 0x10, 0x50, 0x00,            // SPX  0(5)
                                             0xB2, 0x11, 0x50, 0x04);           // STPX 4(5)
            R.Psw = Code;
            Run(2);
            Assert.That(_cpu.Prefix, Is.EqualTo(TestPrefix));
            Assert.That(Word(0x3004), Is.EqualTo(TestPrefix), "STPX: zeros in bits 0-7 and 20-31");
            Assert.That(R.PC, Is.EqualTo(Code + 8u), "no interruption");
        }

        [Test]
        public void SPX_operand_off_a_word_boundary_is_a_specification_exception()
        {
            SetPrefixThenSpxAt(0x3002, TestPrefix);
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(6));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u), "suppressed");
        }

        [Test]
        public void SPX_in_the_problem_state_is_a_privileged_operation_exception()
        {
            R.SetGeneral(5, 0x3000);
            S370TestFixture.Load(_mem, 0x3000, 0x00, 0x00, 0x80, 0x00);
            S370TestFixture.Load(_mem, Code, 0xB2, 0x10, 0x50, 0x00);
            R.Psw = 0x0001000000000000ul | Code;   // problem state (bit 15)
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(2));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u));
        }

        [Test]
        public void SPX_to_a_block_outside_storage_is_an_addressing_exception()
        {
            SetPrefixThenSpxAt(0x3000, 0x00010000);   // storage is 64K
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(5));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u), "suppressed");
        }

        [Test]
        public void SPX_to_a_block_only_half_installed_is_an_addressing_exception()
        {
            // 38K of storage: the 4K block at 0x9000 has only its first 2K installed.
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370, 0x9800);
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
            SetPrefixThenSpxAt(0x3000, 0x9000);
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(5));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u));
        }

        [Test]
        public void SPX_operand_outside_storage_is_an_addressing_exception()
        {
            R.SetGeneral(5, 0x10000);
            S370TestFixture.Load(_mem, Code, 0xB2, 0x10, 0x50, 0x00);
            R.Psw = Code;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(5));
        }

        // ------------------------------------------------------------------ the exchange

        [Test]
        public void Prefix_exchanges_real_block_0_and_the_prefix_block_in_both_directions()
        {
            SetPrefix();
            R.SetGeneral(1, 0x11223344);
            R.SetGeneral(2, 0x55667788);
            R.SetGeneral(6, TestPrefix + 0x100);
            S370TestFixture.Load(_mem, TestPrefix + 0x200, 0xCA, 0xFE, 0xBA, 0xBE);
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x01, 0x00,    // ST 1,X'100'   real 0x100 -> absolute 0x8100
                                             0x50, 0x20, 0x60, 0x00,    // ST 2,0(6)     real 0x8100 -> absolute 0x100
                                             0x58, 0x30, 0x02, 0x00,    // L  3,X'200'   real 0x200 -> absolute 0x8200
                                             0x50, 0x10, 0x50, 0x00);   // ST 1,0(5)     real 0x3000 unchanged
            R.SetGeneral(5, 0x3000);
            R.Psw = Code;
            Run(4);
            Assert.That(Word(TestPrefix + 0x100), Is.EqualTo(0x11223344u), "real 0x100 is absolute 0x8100");
            Assert.That(Word(0x100), Is.EqualTo(0x55667788u), "real 0x8100 is absolute 0x100");
            Assert.That(R.GetGeneral(3), Is.EqualTo(0xCAFEBABEu));
            Assert.That(Word(0x3000), Is.EqualTo(0x11223344u), "other real addresses unchanged");
        }

        [Test]
        public void Operand_across_the_4K_boundary_splits_between_the_two_absolute_blocks()
        {
            SetPrefix();
            R.SetGeneral(1, 0x11223344);
            R.SetGeneral(6, 0xFFE);
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x60, 0x00);   // ST 1,0(6): real 0xFFE-0x1001
            R.Psw = Code;
            _cpu.ExecuteOne();
            Assert.That(_mem[TestPrefix + 0xFFE], Is.EqualTo(0x11));
            Assert.That(_mem[TestPrefix + 0xFFF], Is.EqualTo(0x22));
            Assert.That(_mem[0x1000], Is.EqualTo(0x33));
            Assert.That(_mem[0x1001], Is.EqualTo(0x44));
            Assert.That(_mem[0xFFE], Is.EqualTo(0), "absolute 0xFFE untouched");
        }

        [Test]
        public void Instructions_at_real_low_addresses_are_fetched_from_the_prefix_block()
        {
            SetPrefix();
            S370TestFixture.Load(_mem, TestPrefix + 0x400, 0x41, 0x70, 0x00, 0x05);   // LA 7,5
            S370TestFixture.Load(_mem, 0x400, 0x41, 0x70, 0x00, 0x09);                // LA 7,9 (absolute 0x400)
            R.Psw = 0x400;
            _cpu.ExecuteOne();
            Assert.That(R.GetGeneral(7), Is.EqualTo(5u));
        }

        [Test]
        public void Program_interruption_stores_and_fetches_PSWs_through_the_prefix()
        {
            SetPrefix();
            S370TestFixture.Load(_mem, Code, 0x00, 0x00);   // operation exception
            R.Psw = Code;
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, TestPrefix + 40);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(1), "old PSW at absolute prefix+40");
            Assert.That(S370TestFixture.ReadPsw(_mem, 40), Is.EqualTo(0ul), "absolute 40 untouched");
            Assert.That(R.PC, Is.EqualTo(0x700u), "new PSW from absolute prefix+104");
        }

        [Test]
        public void Supervisor_call_in_EC_mode_puts_its_code_at_the_prefixed_136()
        {
            SetPrefix();
            S370TestFixture.Load(_mem, TestPrefix + 96, 0, 0x08, 0, 0, 0, 0, 0x09, 0x00);   // EC new PSW -> 0x900
            S370TestFixture.Load(_mem, Code, 0x0A, 0x05);                                     // SVC 5
            R.Psw = 0x0008000000000000ul | Code;
            _cpu.ExecuteOne();
            Assert.That(Word(TestPrefix + 136), Is.EqualTo(0x00020005u), "ILC 1 (two bytes) and code 5 at prefix+136");
            Assert.That(Word(136), Is.EqualTo(0u));
            Assert.That(R.PC, Is.EqualTo(0x900u));
        }

        [Test]
        public void After_prefix_returns_to_zero_real_and_absolute_are_the_same_again()
        {
            SetPrefix();
            SetPrefixThenSpxAt(0x3000, 0);
            R.SetGeneral(1, 0x0BADF00D);
            S370TestFixture.Load(_mem, Code, 0x50, 0x10, 0x01, 0x00);   // ST 1,X'100'
            R.Psw = Code;
            _cpu.ExecuteOne();
            Assert.That(Word(0x100), Is.EqualTo(0x0BADF00Du));
        }

        [Test]
        public void Storage_keys_of_real_block_0_belong_to_the_prefix_block()
        {
            SetPrefix();
            R.SetGeneral(1, 0x60);         // key 3 (bits 24-27), fetch bit 0
            R.SetGeneral(2, 0x000);        // real block 0
            R.SetGeneral(4, TestPrefix);   // real 0x8000 = absolute block 0
            _cpu.StorageKeys.Set(0, 0x50); // absolute block 0: key 5 (7-bit layout, key << 3)
            S370TestFixture.Load(_mem, Code, 0x08, 0x12,    // SSK 1,2
                                             0x09, 0x34);   // ISK 3,4
            R.Psw = 0x0008000000000000ul | Code;   // EC, so ISK returns all seven bits
            Run(2);
            Assert.That(_cpu.StorageKeys.Get((int)(TestPrefix >> 11)), Is.EqualTo(0x30), "SSK set absolute block 0x8000");
            Assert.That(R.GetGeneral(3) & 0xFF, Is.EqualTo(0xA0u), "ISK of real 0x8000 read absolute block 0");
        }

        [Test]
        public void Translation_table_entries_are_fetched_through_the_prefix()
        {
            SetPrefix();
            R.SetControl(0, 0x008000E0u);   // 4K pages, 64K segments
            R.SetControl(1, 0x00000200u);   // segment table at real 0x200
            // Real tables live at absolute prefix+0x200 / prefix+0x300; absolute 0x200 holds an invalid entry.
            S370TestFixture.Load(_mem, TestPrefix + 0x200, 0xF0, 0x00, 0x03, 0x00);   // STE: length F, page table real 0x300
            S370TestFixture.Load(_mem, TestPrefix + 0x302, 0x00, 0x50);               // PTE page 1 -> real 0x5000
            S370TestFixture.Load(_mem, 0x200, 0x00, 0x00, 0x00, 0x01);                // invalid segment
            R.SetGeneral(8, 0x1000);
            S370TestFixture.Load(_mem, Code, 0xB1, 0x10, 0x82, 0x34);                 // LRA 1,X'234'(8)
            R.Psw = Code;
            _cpu.ExecuteOne();
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x5234u));
        }

        // ------------------------------------------------------------------ channels

        [Test]
        public void Nonzero_SPX_with_channels_that_do_not_apply_the_prefix_stops_not_modeled()
        {
            _cpu.Channels = new PlainChannels();
            SetPrefixThenSpxAt(0x3000, TestPrefix);
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u), "nothing changed");
        }

        [Test]
        public void Prefixing_channels_are_told_the_prefix_and_the_CSW_goes_to_the_prefixed_64()
        {
            PrefixingChannels ch = new PrefixingChannels();
            _cpu.Channels = ch;
            SetPrefix();
            Assert.That(ch.LastPrefix, Is.EqualTo(TestPrefix));

            S370TestFixture.Load(_mem, TestPrefix + 120, 0, 0, 0, 0, 0, 0, 0x05, 0x00);   // I/O new PSW -> 0x500
            ch.HasPending = true;
            R.Psw = 0x4000000000000000ul | Code;   // channel 1 enabled (BC bit 1)
            _cpu.ExecuteOne();
            Assert.That(Word(TestPrefix + 64), Is.EqualTo(0x11223344u), "CSW at prefix+64");
            Assert.That(Word(64), Is.EqualTo(0u));
            Assert.That(R.PC, Is.EqualTo(0x500u));
        }

        // ------------------------------------------------------------------ SIGP

        [Test]
        public void SIGP_to_a_CPU_that_is_not_installed_sets_CC_3_and_leaves_R1()
        {
            _cpu.CpuAddress = 3;
            R.SetGeneral(1, 0xDEADBEEF);
            R.SetGeneral(3, 4);
            Sigp(0x01);
            Assert.That(R.ConditionCode, Is.EqualTo(3));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0xDEADBEEFu));
        }

        [Test]
        public void SIGP_uses_only_bits_16_to_31_of_R3_as_the_CPU_address()
        {
            _cpu.CpuAddress = 3;
            R.SetGeneral(3, 0xFFFF0003);
            Sigp(0x01);
            Assert.That(R.ConditionCode, Is.EqualTo(0), "sense to itself, nothing to report");
        }

        [Test]
        public void SIGP_unassigned_and_IMPL_orders_store_invalid_order_status()
        {
            int[] orders = { 0x00, 0x0A, 0x0D, 0xFF };
            for (int n = 0; n < orders.Length; n++)
            {
                R.SetGeneral(1, 0xFFFFFFFF);
                Sigp(orders[n]);
                Assert.That(R.ConditionCode, Is.EqualTo(1), "order " + orders[n].ToString("X2"));
                Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000002u), "bit 30 only, bits 0-23 zero");
            }
        }

        [Test]
        public void SIGP_external_call_twice_refuses_the_second_and_sense_reports_it()
        {
            Sigp(0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_cpu.ExternalCallPending, Is.True);
            Sigp(0x02);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000080u), "external call pending, bit 24");
            Sigp(0x01);
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(1), Is.EqualTo(0x00000080u));
        }

        [Test]
        public void Emergency_signal_and_external_call_are_taken_by_priority_with_the_CPU_address_at_132()
        {
            _cpu.CpuAddress = 0x0102;
            R.SetGeneral(3, 0x0102);
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);   // external new PSW -> 0x300
            Sigp(0x02);
            Sigp(0x03);
            Assert.That(_cpu.EmergencySignalPending, Is.True);

            // Submasks are zero after reset (page 87): nothing taken yet.
            R.Psw = 0x0100000000000000ul | Code;
            S370TestFixture.Load(_mem, Code, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(Code + 2u));

            R.SetControl(0, 0x000060E0u);   // bits 17 and 18 on
            R.Psw = 0x0100000000000000ul | Code;
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x1201), "emergency signal first");
            Assert.That(_mem[132] << 8 | _mem[133], Is.EqualTo(0x0102));

            // EC mode for the external call: code at 134-135, address at 132-133.
            _mem[132] = 0;
            _mem[133] = 0;
            R.Psw = 0x0108000000000000ul | Code;
            _cpu.ExecuteOne();
            Assert.That(_mem[134] << 8 | _mem[135], Is.EqualTo(0x1202));
            Assert.That(_mem[132] << 8 | _mem[133], Is.EqualTo(0x0102));
            Assert.That(_cpu.ExternalCallPending, Is.False);
        }

        [Test]
        public void SIGP_stop_to_itself_stops_after_the_instruction_and_start_resumes()
        {
            S370TestFixture.Load(_mem, Code + 4, 0x07, 0x00);
            Sigp(0x05);
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(0));
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(Code + 4u), "stopped after the SIGP");
            _cpu.Start();
            Assert.That(_cpu.ExecuteOne(), Is.EqualTo(1));
            Assert.That(R.PC, Is.EqualTo(Code + 6u));
        }

        [Test]
        public void SIGP_restart_to_itself_takes_the_restart_interruption_next()
        {
            S370TestFixture.Load(_mem, 0, 0, 0, 0, 0, 0, 0, 0x04, 0x00);   // restart new PSW -> 0x400
            Sigp(0x06);
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 8)), Is.EqualTo(Code + 4u));
            Assert.That(R.PC, Is.EqualTo(0x400u));
        }

        [Test]
        public void SIGP_CPU_reset_to_itself_stops_and_keeps_PSW_and_registers()
        {
            R.SetGeneral(9, 0x12345678);
            Sigp(0x0C);
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.PC, Is.EqualTo(Code + 4u));
            Assert.That(R.GetGeneral(9), Is.EqualTo(0x12345678u));
        }

        [Test]
        public void SIGP_initial_CPU_reset_to_itself_clears_PSW_prefix_and_control_registers()
        {
            SetPrefix();
            R.SetGeneral(9, 0x12345678);
            R.SetControl(0, 0x00806000u);
            R.SetControl(2, 0);
            Sigp(0x0B);
            Assert.That(_cpu.Stopped, Is.True);
            Assert.That(R.Psw, Is.EqualTo(0ul));
            Assert.That(_cpu.Prefix, Is.EqualTo(0u));
            Assert.That(R.GetControl(0), Is.EqualTo(0x000000E0u));
            Assert.That(R.GetControl(2), Is.EqualTo(0xFFFFFFFFu));
            Assert.That(R.GetGeneral(9), Is.EqualTo(0x12345678u), "general registers kept");
        }

        [Test]
        public void SIGP_program_resets_with_channels_that_cannot_reset_stop_loudly_and_change_nothing()
        {
            int[] orders = { 0x07, 0x08 };
            for (int n = 0; n < orders.Length; n++)
            {
                SetUp();
                _cpu.Channels = new PlainChannels();
                R.SetGeneral(9, 0x12345678);
                R.State.ConditionCode = 2;
                Sigp(orders[n]);
                Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.CRASHED), "order " + orders[n].ToString("X2"));
                Assert.That(_cpu.LastStopReason, Does.Contain("IS370ChannelReset"));
                Assert.That(R.ConditionCode, Is.EqualTo(2), "nothing changed");
                Assert.That(R.PC, Is.EqualTo(Code + 4u), "PSW kept");
            }
        }

        // ------------------------------------------------------------------ feature off

        [Test]
        public void Without_the_multiprocessing_feature_SIGP_SPX_STPX_STAP_are_operation_exceptions()
        {
            byte[] memory = new byte[S370TestFixture.DefaultStorage];
            SystemBusType bus = new MachineBuilder().Memory().Ram(0, S370TestFixture.DefaultStorage - 1, memory, "main storage").Build();
            S370ModelProfile profile = S370ModelProfile.Resolve(S370Model.System370).Without(S370Facility.Multiprocessing);
            S370Cpu cpu = new S370Cpu(bus, profile, S370TestFixture.DefaultStorage, S370CpuIdentity.Generic);
            byte[][] programs =
            {
                new byte[] { 0xAE, 0x13, 0x00, 0x01 },   // SIGP
                new byte[] { 0xB2, 0x10, 0x30, 0x00 },   // SPX
                new byte[] { 0xB2, 0x11, 0x30, 0x00 },   // STPX
                new byte[] { 0xB2, 0x12, 0x30, 0x00 },   // STAP
            };
            for (int n = 0; n < programs.Length; n++)
            {
                memory[40 + 2] = 0;
                memory[40 + 3] = 0;
                S370TestFixture.Load(memory, Code, programs[n]);
                cpu.Registers.Psw = Code;
                cpu.ExecuteOne();
                Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(memory, 40)), Is.EqualTo(1), "program " + n);
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Run SPX at <see cref="Code"/> loading <see cref="TestPrefix"/>, then leave the PSW after it.</summary>
        private void SetPrefix()
        {
            SetPrefixThenSpxAt(0x3000, TestPrefix);
            Assert.That(_cpu.Prefix, Is.EqualTo(TestPrefix), "SPX setup");
        }

        /// <summary>Put <paramref name="value"/> at <paramref name="operand"/> and run SPX 0(5) with R5 = operand.</summary>
        /// <param name="operand">Operand address.</param>
        /// <param name="value">The word to load.</param>
        private void SetPrefixThenSpxAt(uint operand, uint value)
        {
            uint absolute = _cpu.RealToAbsolute(operand & ~3u);
            if (absolute + 4 <= _mem.Length)
            {
                S370TestFixture.Load(_mem, absolute + (operand & 3), (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
            }

            R.SetGeneral(5, operand);
            S370TestFixture.Load(_mem, Code, 0xB2, 0x10, 0x50, 0x00);
            R.Psw = Code;
            _cpu.ExecuteOne();
        }

        /// <summary>Run SIGP 1,3,order at <see cref="Code"/>.</summary>
        /// <param name="order">The order code.</param>
        private void Sigp(int order)
        {
            S370TestFixture.Load(_mem, Code, 0xAE, 0x13, 0x00, (byte)order);
            R.Psw = (R.Psw & 0xFFFFFFFFFF000000ul & ~0x0000000030000000ul) | ((ulong)(uint)R.State.ConditionCode << 28) | Code;
            _cpu.ExecuteOne();
        }

        private void Run(int steps)
        {
            for (int n = 0; n < steps; n++) _cpu.ExecuteOne();
        }

        private uint Word(uint address) =>
            ((uint)_mem[address] << 24) | ((uint)_mem[address + 1] << 16) | ((uint)_mem[address + 2] << 8) | _mem[address + 3];

        /// <summary>Channels with nothing attached and no part in prefixing.</summary>
        private sealed class PlainChannels : IS370Channels
        {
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

        /// <summary>Channels that take the prefix, with one interruption to hand over.</summary>
        private sealed class PrefixingChannels : IS370Channels, IS370ChannelPrefixing
        {
            public uint LastPrefix { get; private set; }

            public bool HasPending { get; set; }

            public void PrefixChanged(uint prefix) => LastPrefix = prefix;

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = 0x0109;
                csw = 0x1122334455667788ul;
                if (!HasPending || (enabledChannels & 0x40000000u) == 0) return false;
                HasPending = false;
                return true;
            }

            public int StartIo(ushort ioAddress, bool fastRelease) => 3;

            public int TestIo(ushort ioAddress, bool clear) => 3;

            public int HaltIo(ushort ioAddress, bool deviceOnly) => 3;

            public int TestChannel(int channel) => 3;

            public int StoreChannelId(int channel) => 3;
        }
    }
}
