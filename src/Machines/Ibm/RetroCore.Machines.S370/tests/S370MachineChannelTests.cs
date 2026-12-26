//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Machines.S370.Tests
{
    /// <summary>
    /// The machine's channels: a program starts I/O, waits enabled, and the device's ending
    /// arrives as an I/O interruption after the device's machine time (GA22-7000-4 pages 204,
    /// 227 and "I/O Interruption").
    /// </summary>
    [TestFixture]
    public class S370MachineChannelTests
    {
        /// <summary>
        /// PSW at 0 -> 0x200. CAW at 72 -> CCW 0x300 (no-op control, SLI, count 1).
        /// 0x200: SIO X'00C' / LPSW 0x220. 0x220: wait PSW with channel 0 enabled (BC mode
        /// bit 0). I/O new PSW at 120: disabled wait at 0x123.
        /// </summary>
        /// <returns>The image.</returns>
        private static byte[] Image()
        {
            byte[] image = new byte[0x308];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 72, 0x00, 0x00, 0x03, 0x00);
            Put(image, 120, 0x00, 0x02, 0x00, 0x00, 0x00, 0x00, 0x01, 0x23);
            Put(image, 0x200, 0x9C, 0x00, 0x00, 0x0C, 0x82, 0x00, 0x02, 0x20);
            Put(image, 0x220, 0x80, 0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00);
            Put(image, 0x300, 0x03, 0x00, 0x00, 0x00, 0x20, 0x00, 0x00, 0x01);
            return image;
        }

        [Test]
        public void With_no_channels_installed_SIO_answers_not_operational()
        {
            System370Machine m = new System370Machine();
            ((IProgramLoadable)m).LoadProgram(Image(), false);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void The_device_ending_interrupts_the_wait_after_its_machine_time()
        {
            // 500 microseconds at 1,000,000 instructions per second = 500 instructions. The rate is
            // set here: the default is now instructions-per-second=full, where machine time is the
            // host's clock, and then whether the device ended before the first look depended on how
            // long the host took (it failed once in a busy whole-project run).
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=1000000" });
            TimedDevice device = new TimedDevice(500_000);
            m.Channels.InstallChannel(0);
            m.Channels.Attach(0x00C, device);
            ((IProgramLoadable)m).LoadProgram(Image(), false);

            m.Run(100);
            Assert.That(device.Started, Is.True, "SIO reached the device");
            Assert.That(m.S370.Registers.WaitState, Is.True);
            Assert.That(m.S370.Registers.PC, Is.Not.EqualTo(0x123u), "no interruption before the time is up");

            m.Run(1000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u), "I/O new PSW taken");
            Assert.That(Read16(m, 58), Is.EqualTo((ushort)0x000C), "BC old PSW interruption code = I/O address");
            Assert.That(Read32(m, 64), Is.EqualTo(0x00000308u), "CSW: key 0, CCW address + 8");
            Assert.That(Read32(m, 68), Is.EqualTo(0x0C000000u), "CSW: channel end + device end, count 0");
        }

        [Test]
        public void The_instruction_rate_setting_changes_how_long_the_device_takes()
        {
            // 500 microseconds at 10,000,000 instructions per second = 5000 instructions.
            System370Machine m = new System370Machine();
            m.ConfigureFromArgs(new[] { "--instructions-per-second=10000000" });
            // The host paces the CPU by this clock; left at the old rate, the devices ran at the
            // new one and the machine got slower the higher the setting was.
            Assert.That(m.CpuClockHz, Is.EqualTo(10_000_000.0), "the CPU's clock follows the setting");
            m.Channels.InstallChannel(0);
            m.Channels.Attach(0x00C, new TimedDevice(500_000));
            ((IProgramLoadable)m).LoadProgram(Image(), false);
            m.Run(1100);
            Assert.That(m.S370.Registers.PC, Is.Not.EqualTo(0x123u));
            m.Run(5000);
            Assert.That(m.S370.Registers.PC, Is.EqualTo(0x123u));
        }

        [Test]
        public void STIDC_stores_the_channel_ID_word_at_168()
        {
            // STIDC X'000'(0) at 0x200: channel 0, a byte multiplexer -> ID word 0x10000000
            // (GA22-7000-4 page 206), CC 0. Channel 1 is not installed -> CC 3.
            System370Machine m = new System370Machine();
            m.Channels.InstallChannel(0);
            byte[] image = new byte[0x210];
            Put(image, 0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x02, 0x00);
            Put(image, 0x200, 0xB2, 0x03, 0x00, 0x00, 0xB2, 0x03, 0x01, 0x00);
            ((IProgramLoadable)m).LoadProgram(image, false);
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(0));
            Assert.That(Read32(m, 168), Is.EqualTo(0x10000000u));
            m.Run(1);
            Assert.That(m.S370.Registers.ConditionCode, Is.EqualTo(3));
        }

        [Test]
        public void A_bad_instruction_rate_is_refused()
        {
            System370Machine m = new System370Machine();
            Assert.Throws<System.ArgumentException>(() => m.ConfigureFromArgs(new[] { "instructions-per-second=10" }));
        }

        private static void Put(byte[] image, int at, params byte[] bytes) => bytes.CopyTo(image, at);

        private static ushort Read16(System370Machine m, int a) => (ushort)((m.MainStorage[a] << 8) | m.MainStorage[a + 1]);

        private static uint Read32(System370Machine m, int a) => ((uint)Read16(m, a) << 16) | Read16(m, a + 2);

        /// <summary>A device that accepts every command and ends after a fixed machine time.</summary>
        private sealed class TimedDevice : IS370Device
        {
            private readonly long _nanoseconds;

            public TimedDevice(long nanoseconds) => _nanoseconds = nanoseconds;

            public bool Started { get; private set; }

            public ushort DeviceType => 0x9999;

            public S370UnitStatus PendingStatus => S370UnitStatus.None;

            public bool Busy => false;

            public void ClearPendingStatus()
            {
            }

            public S370UnitStatus Select(byte command) => S370UnitStatus.None;

            public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
            {
                Started = true;
                nanoseconds = _nanoseconds;
                data.TryTakeByte(out _);
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
            }
        }
    }
}
