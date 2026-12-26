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
    /// External interruption (interrupt key, external signals), restart interruption, SSM
    /// suppression, READ/WRITE DIRECT, STAP/STPX and the interruptible MVCL/CLCL.
    /// GA22-7000-4 pages 85-90, 73-74, 107, 110, 112-113, 127, 133-135; GA22-6821-8 page 16.
    /// </summary>
    [TestFixture]
    public sealed class S370ExternalAndRestartTests
    {
        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);

            // New PSWs, all BC, disabled: external at 88 -> 0x300, restart at 0 -> 0x400,
            // I/O at 120 -> 0x500, program at 104 -> 0x600.
            S370TestFixture.Load(_mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);
            S370TestFixture.Load(_mem, 0, 0, 0, 0, 0, 0, 0, 0x04, 0x00);
            S370TestFixture.Load(_mem, 120, 0, 0, 0, 0, 0, 0, 0x05, 0x00);
            S370TestFixture.Load(_mem, 104, 0, 0, 0, 0, 0, 0, 0x06, 0x00);
            S370TestFixture.Load(_mem, 0x100, 0x07, 0x00, 0x07, 0x00);   // NOPR, NOPR
        }

        [Test]
        public void Interrupt_key_in_BC_mode_puts_code_bit_9_in_the_old_PSW_at_24()
        {
            R.Psw = 0x0100000000000100ul;   // external mask (bit 7); CR0 bit 25 is one after reset
            _cpu.PressInterruptKey();
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 24);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0x0040));
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x100u), "no instruction ran");
            Assert.That(R.PC, Is.EqualTo(0x300u), "new PSW from 88");
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(0), "cleared by the interruption");
        }

        [Test]
        public void External_mask_off_leaves_the_request_pending()
        {
            R.Psw = 0xFE00000000000100ul;   // every system-mask bit but 7
            _cpu.PressInterruptKey();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x102u));
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(0x0040));
        }

        [Test]
        public void Interrupt_key_submask_CR0_bit_25_holds_it_until_set()
        {
            R.SetControl(0, 0x000000A0u);   // bit 25 off, bits 24 and 26 on
            R.Psw = 0x0100000000000100ul;
            _cpu.PressInterruptKey();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x102u), "masked by the submask");
            R.SetControl(0, 0x000000E0u);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void EC_mode_stores_the_code_at_134_and_zeros_at_132()
        {
            R.Psw = 0x0108000000000100ul;   // EC, external mask
            _mem[132] = 0xAA;
            _mem[133] = 0xBB;
            _cpu.RaiseExternalSignal(2);
            _cpu.ExecuteOne();
            Assert.That(_mem[132] << 8 | _mem[133], Is.EqualTo(0), "processor-address field zero in EC mode");
            Assert.That(_mem[134] << 8 | _mem[135], Is.EqualTo(0x0020), "external signal 2 is code bit 10");
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void BC_mode_leaves_132_unchanged()
        {
            R.Psw = 0x0100000000000100ul;
            _mem[132] = 0xAA;
            _cpu.PressInterruptKey();
            _cpu.ExecuteOne();
            Assert.That(_mem[132], Is.EqualTo(0xAA));
        }

        [Test]
        public void Concurrent_enabled_requests_share_one_code_and_a_masked_one_stays()
        {
            R.Psw = 0x0100000000000100ul;
            _cpu.PressInterruptKey();
            _cpu.RaiseExternalSignal(3);
            _cpu.RaiseExternalSignal(7);
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x0051), "key, signal 3 and signal 7 together");

            R.SetControl(0, 0x00000040u);   // only the interrupt-key submask
            R.Psw = 0x0100000000000100ul;
            _cpu.PressInterruptKey();
            _cpu.RaiseExternalSignal(4);
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 24)), Is.EqualTo(0x0040));
            Assert.That(_cpu.ExternalInterruptionsPending, Is.EqualTo(0x0008), "signal 4 still pending");
        }

        [Test]
        public void External_signal_outside_2_to_7_throws()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => _cpu.RaiseExternalSignal(1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _cpu.RaiseExternalSignal(8));
        }

        [Test]
        public void System360_uses_PSW_bit_7_alone_and_code_bits_24_to_31()
        {
            (S370Cpu cpu, byte[] mem) = S370TestFixture.Create(S370Model.System360);
            S370TestFixture.Load(mem, 88, 0, 0, 0, 0, 0, 0, 0x03, 0x00);
            cpu.Registers.Psw = 0x0100000000000100ul;
            cpu.RaiseExternalSignal(5);
            cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(mem, 24)), Is.EqualTo(0x0004), "signal 5 = PSW bit 29");
            Assert.That(cpu.Registers.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void External_is_taken_before_IO()
        {
            LateChannels ch = new LateChannels(0);
            _cpu.Channels = ch;
            R.Psw = 0xFF00000000000100ul;
            _cpu.PressInterruptKey();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u), "external first");
            Assert.That(ch.Taken, Is.False, "I/O still pending");
        }

        [Test]
        public void Interrupt_key_ends_a_stopped_wait_and_the_old_PSW_keeps_the_wait_bit()
        {
            S370TestFixture.Load(_mem, 0x200, 0x01, 0x02, 0, 0, 0, 0, 0x02, 0x40);  // ext mask, W, address 0x240
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);              // LPSW 0x200
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT), "nothing pending yet");
            _cpu.PressInterruptKey();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), _cpu.LastStopReason);
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 24);
            Assert.That(old & 0x0002000000000000ul, Is.Not.Zero, "current PSW stored as it was, wait bit on (page 85)");
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x240u));
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Masked_interrupt_key_does_not_end_the_wait()
        {
            S370TestFixture.Load(_mem, 0x200, 0x00, 0x02, 0, 0, 0, 0, 0x02, 0x40);
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            _cpu.PressInterruptKey();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT));
        }

        [Test]
        public void Restart_stores_the_old_PSW_at_8_with_a_zero_code_and_loads_0()
        {
            R.Psw = 0x0000123400000100ul;   // a nonzero code field must not survive
            _cpu.Restart();
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 8);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0));
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x100u));
            Assert.That(R.PC, Is.EqualTo(0x400u));
            Assert.That(_cpu.RestartPending, Is.False);
        }

        [Test]
        public void Restart_in_EC_mode_stores_no_codes()
        {
            R.Psw = 0x0008000000000100ul;
            for (uint a = 132; a < 144; a++) _mem[a] = 0x5A;
            _cpu.Restart();
            _cpu.ExecuteOne();
            for (uint a = 132; a < 144; a++) Assert.That(_mem[a], Is.EqualTo(0x5A), "location " + a);
            Assert.That(R.PC, Is.EqualTo(0x400u));
        }

        [Test]
        public void Restart_ends_a_disabled_wait()
        {
            S370TestFixture.Load(_mem, 0x200, 0x00, 0x02, 0, 0, 0, 0, 0x02, 0x40);
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT));
            _cpu.Restart();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x400u));
        }

        [Test]
        public void Restart_comes_after_an_enabled_external()
        {
            R.Psw = 0x0100000000000100ul;
            _cpu.PressInterruptKey();
            _cpu.Restart();
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u), "external first (page 89)");
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Address(S370TestFixture.ReadPsw(_mem, 8)), Is.EqualTo(0x300u), "then restart, before any instruction");
        }

        [Test]
        public void System360_has_no_restart()
        {
            (S370Cpu cpu, _) = S370TestFixture.Create(S370Model.System360);
            Assert.Throws<InvalidOperationException>(() => cpu.Restart());
        }

        [Test]
        public void SSM_with_CR0_bit_1_is_a_special_operation_exception()
        {
            R.SetControl(0, 0x400000E0u);
            R.Psw = 0x0000000000000100ul;
            _mem[0x700] = 0xFF;
            S370TestFixture.Load(_mem, 0x100, 0x80, 0x00, 0x07, 0x00);   // SSM 0x700
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 40);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0x0013));
            Assert.That(S370TestFixture.Ilc(old), Is.EqualTo(2));
            Assert.That(old >> 56, Is.EqualTo(0ul), "suppressed: system mask unchanged");
        }

        [Test]
        public void SSM_with_CR0_bit_1_on_is_suppressed_before_the_operand_access()
        {
            R.SetControl(0, 0x400000E0u);
            R.Psw = 0x0000000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x80, 0x00, 0xFF, 0xF0);   // SSM beyond storage
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(0x0013), "priority 5.C.4 before 6.B");
        }

        [Test]
        public void WRD_hands_the_operand_byte_and_I2_to_the_equipment()
        {
            Equipment eq = new Equipment();
            _cpu.DirectControl = eq;
            R.Psw = 0x0000000000000100ul;
            _mem[0x700] = 0x9A;
            S370TestFixture.Load(_mem, 0x100, 0x84, 0x3C, 0x07, 0x00);   // WRD 0x700,X'3C'
            _cpu.ExecuteOne();
            Assert.That(eq.Written, Is.EqualTo(0x9A));
            Assert.That(eq.Signal, Is.EqualTo(0x3C));
            Assert.That(R.PC, Is.EqualTo(0x104u));
        }

        [Test]
        public void RDD_stores_the_direct_in_byte()
        {
            Equipment eq = new Equipment { ToRead = 0x77 };
            _cpu.DirectControl = eq;
            R.Psw = 0x0000000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x85, 0x11, 0x07, 0x00);   // RDD 0x700,X'11'
            _cpu.ExecuteOne();
            Assert.That(_mem[0x700], Is.EqualTo(0x77));
            Assert.That(eq.Signal, Is.EqualTo(0x11));
        }

        [Test]
        public void RDD_with_nothing_attached_stores_zeros()
        {
            R.Psw = 0x0000000000000100ul;
            _mem[0x700] = 0xFF;
            S370TestFixture.Load(_mem, 0x100, 0x85, 0x11, 0x07, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_mem[0x700], Is.EqualTo(0), "no direct-in line active");
        }

        [Test]
        public void STAP_stores_the_processor_address_and_STPX_the_zero_prefix()
        {
            _cpu.CpuAddress = 0x0123;
            R.Psw = 0x0000000000000100ul;
            for (uint a = 0x700; a < 0x708; a++) _mem[a] = 0xEE;
            S370TestFixture.Load(_mem, 0x100, 0xB2, 0x12, 0x07, 0x00, 0xB2, 0x11, 0x07, 0x04);
            _cpu.ExecuteOne();
            _cpu.ExecuteOne();
            Assert.That(_mem[0x700] << 8 | _mem[0x701], Is.EqualTo(0x0123));
            Assert.That(_mem[0x702], Is.EqualTo(0xEE), "halfword only");
            Assert.That(S370TestFixture.ReadPsw(_mem, 0x700) & 0xFFFFFFFFul, Is.EqualTo(0ul), "prefix word");
        }

        [Test]
        public void STAP_odd_address_is_a_specification_exception()
        {
            R.Psw = 0x0000000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0xB2, 0x12, 0x07, 0x01);
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(6));
        }

        [Test]
        public void MVCL_interrupted_between_units_resumes_where_it_stopped()
        {
            // MVCL 2,4: 5000 bytes from 0x1000 to 0x4000, I/O interruption offered from the
            // second look onwards (first look is at the start of the step).
            LateChannels ch = new LateChannels(1);
            _cpu.Channels = ch;
            for (int k = 0; k < 5000; k++) _mem[0x1000 + k] = (byte)(k * 7 + 1);
            SetPair(2, 0xAA004000u, 5000);
            SetPair(4, 0xBB001000u, 0x00000000u | 5000);
            R.ConditionCode = 3;
            S370TestFixture.Load(_mem, 0x100, 0x0E, 0x24);
            R.Psw = 0xFF00000000000100ul;
            _cpu.ExecuteOne();

            ulong old = S370TestFixture.ReadPsw(_mem, 56);
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x100u), "old PSW designates the MVCL");
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x4800u), "one 2,048-byte unit done, bits 0-7 zero");
            Assert.That(R.GetGeneral(3), Is.EqualTo(5000u - 2048u));
            Assert.That(R.GetGeneral(4), Is.EqualTo(0x1800u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(5000u - 2048u));
            Assert.That(_mem[0x4800], Is.EqualTo(0), "second unit not moved yet");

            R.Psw = old;   // return from the interruption
            _cpu.ExecuteOne();
            for (int k = 0; k < 5000; k++) Assert.That(_mem[0x4000 + k], Is.EqualTo((byte)(k * 7 + 1)), "byte " + k);
            Assert.That(R.GetGeneral(3), Is.EqualTo(0u));
            Assert.That(R.ConditionCode, Is.EqualTo(0));
            Assert.That(R.PC, Is.EqualTo(0x102u));
        }

        [Test]
        public void MVCL_protection_in_the_second_unit_keeps_the_first_unit()
        {
            _cpu.StorageKeys.Set(8, 0x08);    // 0x4000: key 1
            _cpu.StorageKeys.Set(9, 0x10);    // 0x4800: key 2
            for (int k = 0; k < 3000; k++) _mem[0x1000 + k] = 0x42;
            SetPair(2, 0x4000u, 3000);
            SetPair(4, 0x1000u, 3000);
            S370TestFixture.Load(_mem, 0x100, 0x0E, 0x24);
            R.Psw = 0x0010000000000100ul;     // PSW key 1
            _cpu.ExecuteOne();
            Assert.That(S370TestFixture.Code(S370TestFixture.ReadPsw(_mem, 40)), Is.EqualTo(4));
            Assert.That(_mem[0x47FF], Is.EqualTo(0x42), "first unit moved");
            Assert.That(_mem[0x4800], Is.EqualTo(0));
            Assert.That(R.GetGeneral(3), Is.EqualTo(3000u - 2048u), "registers show the extent done");
        }

        [Test]
        public void CLCL_interrupted_between_units_resumes_and_finds_the_mismatch()
        {
            LateChannels ch = new LateChannels(1);
            _cpu.Channels = ch;
            for (int k = 0; k < 5000; k++)
            {
                _mem[0x1000 + k] = (byte)k;
                _mem[0x4000 + k] = (byte)k;
            }

            _mem[0x4000 + 4000] = 0xFF;      // second operand higher at byte 4000
            _mem[0x1000 + 4000] = 0x00;
            SetPair(2, 0x1000u, 5000);
            SetPair(4, 0x4000u, 5000);
            S370TestFixture.Load(_mem, 0x100, 0x0F, 0x24);
            R.Psw = 0xFF00000000000100ul;
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 56);
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x100u));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1800u));
            Assert.That(R.GetGeneral(5), Is.EqualTo(5000u - 2048u));

            R.Psw = old;
            _cpu.ExecuteOne();
            Assert.That(R.ConditionCode, Is.EqualTo(1));
            Assert.That(R.GetGeneral(2), Is.EqualTo(0x1000u + 4000u), "points at the mismatch");
            Assert.That(R.GetGeneral(3), Is.EqualTo(1000u));
        }

        private void SetPair(int even, uint address, uint count)
        {
            R.SetGeneral(even, address);
            R.SetGeneral(even + 1, count);
        }

        /// <summary>Direct-control equipment that records what it was given.</summary>
        private sealed class Equipment : IS370DirectControl
        {
            public byte ToRead { get; set; }

            public byte Written { get; private set; }

            public byte Signal { get; private set; }

            public byte ReadDirect(byte signalOut)
            {
                Signal = signalOut;
                return ToRead;
            }

            public void WriteDirect(byte data, byte signalOut)
            {
                Written = data;
                Signal = signalOut;
            }
        }

        /// <summary>One I/O interruption on channel 0, offered only after <c>skip</c> looks.</summary>
        private sealed class LateChannels : IS370Channels
        {
            public int StoreChannelId(int channel) => 3;

            private int _skip;

            public LateChannels(int skip) => _skip = skip;

            public bool Taken { get; private set; }

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = 0x0001;
                csw = 0;
                if (Taken || (enabledChannels & 0x80000000u) == 0) return false;
                if (_skip > 0)
                {
                    _skip--;
                    return false;
                }

                Taken = true;
                return true;
            }

            public int StartIo(ushort ioAddress, bool fastRelease) => 3;

            public int TestIo(ushort ioAddress, bool clear) => 3;

            public int HaltIo(ushort ioAddress, bool deviceOnly) => 3;

            public int TestChannel(int channel) => 3;
        }
    }
}
