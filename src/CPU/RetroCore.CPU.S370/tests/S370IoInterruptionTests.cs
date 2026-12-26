//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.S370.Tests
{
    /// <summary>
    /// I/O interruptions and their masks (GA22-7000-4 "Input/Output Interruption", page 88),
    /// with a stand-in channel set holding one pending interruption.
    /// </summary>
    [TestFixture]
    public sealed class S370IoInterruptionTests
    {
        private S370Cpu _cpu = null!;
        private byte[] _mem = null!;
        private PendingChannels _channels = null!;

        private S370Registers R => _cpu.Registers;

        [SetUp]
        public void SetUp()
        {
            (_cpu, _mem) = S370TestFixture.Create(S370Model.System370);
            _channels = new PendingChannels();
            _cpu.Channels = _channels;

            // I/O new PSW at 120: BC, disabled, instruction address 0x300.
            S370TestFixture.Load(_mem, 120, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00);
            S370TestFixture.Load(_mem, 0x100, 0x07, 0x00);   // NOPR
        }

        [Test]
        public void BC_mode_channel_mask_on_takes_the_interruption()
        {
            // Channel 1 is PSW bit 1 (0x40). Device 1-09.
            R.Psw = 0x4000000000000100ul;
            _channels.Pending(0x0109, 0x1122334455667788ul);
            _cpu.ExecuteOne();
            ulong old = S370TestFixture.ReadPsw(_mem, 56);
            Assert.That(S370TestFixture.Code(old), Is.EqualTo(0x0109), "I/O address in the old PSW");
            Assert.That(S370TestFixture.Address(old), Is.EqualTo(0x100u), "no instruction ran");
            Assert.That(R.PC, Is.EqualTo(0x300u));
            Assert.That(S370TestFixture.ReadPsw(_mem, 64), Is.EqualTo(0x1122334455667788ul), "CSW at 64");
        }

        [Test]
        public void BC_mode_channel_mask_off_runs_the_instruction()
        {
            R.Psw = 0xBF00000000000100ul;   // every mask but channel 1
            _channels.Pending(0x0109, 0);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x102u));
            Assert.That(_channels.HasPending, Is.True);
        }

        [Test]
        public void BC_mode_channel_7_needs_the_IO_mask_and_its_control_register_2_bit()
        {
            R.SetControl(2, 0x80000000u >> 7);
            R.Psw = 0x0000000000000100ul;          // I/O mask (bit 6) off
            _channels.Pending(0x0701, 0);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x102u), "masked");
            R.Psw = 0x0200000000000102ul;          // I/O mask on
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void EC_mode_stores_the_IO_address_at_186_and_leaves_184_alone()
        {
            R.SetControl(2, 0x80000000u);          // channel 0
            R.Psw = 0x0208000000000100ul;          // EC, I/O mask
            _mem[184] = 0xAA;
            _mem[185] = 0xBB;
            _channels.Pending(0x0009, 0);
            _cpu.ExecuteOne();
            Assert.That(_mem[184], Is.EqualTo(0xAA));
            Assert.That(_mem[185], Is.EqualTo(0));
            Assert.That(_mem[186] << 8 | _mem[187], Is.EqualTo(0x0009));
            Assert.That(R.PC, Is.EqualTo(0x300u));
        }

        [Test]
        public void Enabled_wait_idles_until_the_interruption_arrives()
        {
            // LPSW of a BC wait PSW with channel 0 enabled: the CPU must not stop.
            S370TestFixture.Load(_mem, 0x200, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);  // mask 80, W (bit 14)
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);                          // LPSW 0x200
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE));
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x000u), "still waiting, nothing ran");
            _channels.Pending(0x0001, 0);
            _cpu.ExecuteOne();
            Assert.That(R.PC, Is.EqualTo(0x300u));
            Assert.That(R.State.WaitState, Is.False);
        }

        [Test]
        public void Disabled_wait_still_stops()
        {
            S370TestFixture.Load(_mem, 0x200, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            S370TestFixture.Load(_mem, 0x100, 0x82, 0x00, 0x02, 0x00);
            R.Psw = 0x0000000000000100ul;
            _cpu.ExecuteOne();
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.WAIT));
        }

        [TestCase(0x9C, "SIO")]
        [TestCase(0x9D, "TIO")]
        [TestCase(0x9E, "HIO")]
        public void IO_instruction_passes_operand_bits_16_to_31_and_sets_the_channels_answer(int opcode, string call)
        {
            // SIO X'190'(0): channel 1, device 90 (operand address bits 16-31). Supervisor state.
            R.Psw = 0x0000000000000100ul;
            _channels.Answer = 2;
            S370TestFixture.Load(_mem, 0x100, (byte)opcode, 0x00, 0x01, 0x90);
            _cpu.ExecuteOne();
            Assert.That(_channels.LastCall, Is.EqualTo(call));
            Assert.That(_channels.LastAddress, Is.EqualTo((ushort)0x0190));
            Assert.That(_channels.LastFlag, Is.False);
            Assert.That(R.ConditionCode, Is.EqualTo(2));
        }

        [Test]
        public void Bit_15_selects_the_fast_release_form_on_System_370()
        {
            R.Psw = 0x0000000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x9C, 0x01, 0x01, 0x90);
            _cpu.ExecuteOne();
            Assert.That(_channels.LastFlag, Is.True);
        }

        [Test]
        public void TCH_passes_operand_bits_16_to_23_as_the_channel()
        {
            R.Psw = 0x0000000000000100ul;
            _channels.Answer = 1;
            S370TestFixture.Load(_mem, 0x100, 0x9F, 0x00, 0x03, 0x00);
            _cpu.ExecuteOne();
            Assert.That(_channels.LastCall, Is.EqualTo("TCH"));
            Assert.That(_channels.LastAddress, Is.EqualTo((ushort)3));
            Assert.That(R.ConditionCode, Is.EqualTo(1));
        }

        [Test]
        public void With_no_channels_attached_every_IO_address_is_not_operational()
        {
            _cpu.Channels = null;
            R.Psw = 0x0000000000000100ul;
            S370TestFixture.Load(_mem, 0x100, 0x9C, 0x00, 0x01, 0x90);
            _cpu.ExecuteOne();
            Assert.That(R.ConditionCode, Is.EqualTo(3));
        }

        /// <summary>A channel set with at most one pending interruption.</summary>
        private sealed class PendingChannels : IS370Channels
        {
            public int StoreChannelId(int channel) => 3;

            private ushort _address;
            private ulong _csw;

            public bool HasPending { get; private set; }

            public void Pending(ushort address, ulong csw)
            {
                _address = address;
                _csw = csw;
                HasPending = true;
            }

            public ushort LastAddress { get; private set; }

            public bool LastFlag { get; private set; }

            public string LastCall { get; private set; } = "";

            public int Answer { get; set; }

            public int StartIo(ushort ioAddress, bool fastRelease) => Record("SIO", ioAddress, fastRelease);

            public int TestIo(ushort ioAddress, bool clear) => Record("TIO", ioAddress, clear);

            public int HaltIo(ushort ioAddress, bool deviceOnly) => Record("HIO", ioAddress, deviceOnly);

            public int TestChannel(int channel) => Record("TCH", (ushort)channel, false);

            private int Record(string call, ushort address, bool flag)
            {
                LastCall = call;
                LastAddress = address;
                LastFlag = flag;
                return Answer;
            }

            public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
            {
                ioAddress = _address;
                csw = _csw;
                if (!HasPending || (enabledChannels & (0x80000000u >> (_address >> 8))) == 0) return false;
                HasPending = false;
                return true;
            }
        }
    }
}
