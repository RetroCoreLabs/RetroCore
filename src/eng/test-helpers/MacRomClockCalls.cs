//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Chips.Apple.RTC;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Macintosh.Tests
{
    /// <summary>
    /// Has the ROM of a started Macintosh write and read its clock chip with the ROM's own routines:
    /// SetDateTime, ReadDateTime and WriteParam.
    /// </summary>
    /// <remarks>
    /// Two of the three read the chip back and compare: SetDateTime returns an error when the "Time
    /// written did not verify", WriteParam when the "Parameter RAM written did not verify" (Inside
    /// Macintosh, volume II, pages II-379 and II-382). This file is compiled into the tests of the
    /// compact Macintoshes and of the Macintosh IIci.
    /// </remarks>
    internal static class MacRomClockCalls
    {
        // Low memory: the copy of the parameter RAM, its volume byte, and the date and time in
        // seconds since 1904 (Inside Macintosh, volume II, pages II-369 and II-378).
        private const uint SysParam = 0x1F8;
        private const uint VolumeControl = SysParam + 16;
        private const uint Time = 0x20C;

        // Low memory: "Ticks since startup (long)".
        private const uint Ticks = 0x16A;

        // Where the parameter RAM keeps the volume byte: command z010aa01 with aa = 00.
        private const int VolumeInChip = 0x08;

        // Plain RAM, half way up the 128 KB of the smallest Macintosh.
        private const uint Program = 0x1_0000;
        private const uint SetResult = Program + 0x100;
        private const uint ReadResult = Program + 0x102;
        private const uint ParamResult = Program + 0x104;
        private const uint Done = Program + 0x106;
        private const uint ReadSeconds = Program + 0x108;

        // Any time will do, as long as its four bytes differ and none of them is all ones or zeros:
        // then a byte sent or taken one bit too early shows.
        private const uint Seconds = 0x9A3C_5B17;

        /// <summary>
        /// Runs the three calls and checks what they return and what the chip and low memory hold.
        /// </summary>
        /// <param name="machine">
        /// A Macintosh whose ROM has finished its start.
        /// </param>
        /// <param name="cpu">
        /// Its processor.
        /// </param>
        /// <param name="bus">
        /// Its bus.
        /// </param>
        /// <param name="clock">
        /// Its clock chip, counting by itself and not taking the time of the host.
        /// </param>
        public static void SetAndReadTheDateAndTheSettings(
            MachineBase machine, MC68KCpu cpu, ISystemBus bus, MacRTC clock)
        {
            byte volume = (byte)(clock.ReadPRAM(VolumeInChip) ^ 0x05);
            Write(cpu, bus, VolumeControl, volume);
            Write(cpu, bus, Done, 0);
            ushort[] program =
            {
                0x203C, High(Seconds), Low(Seconds),            // move.l #seconds,d0
                0xA03A,                                         // _SetDateTime
                0x33C0, High(SetResult), Low(SetResult),        // move.w d0,SetResult
                0x42B8, (ushort)Time,                           // clr.l  Time
                0x41F9, High(ReadSeconds), Low(ReadSeconds),    // lea    ReadSeconds,a0
                0xA039,                                         // _ReadDateTime
                0x33C0, High(ReadResult), Low(ReadResult),      // move.w d0,ReadResult
                0x41F8, (ushort)SysParam,                       // lea    SysParam,a0
                0x70FF,                                         // moveq  #-1,d0
                0xA038,                                         // _WriteParam
                0x33C0, High(ParamResult), Low(ParamResult),    // move.w d0,ParamResult
                0x13FC, 0x00A5, High(Done), Low(Done),          // move.b #$A5,Done
                0x60FE,                                         // bra.s  *
            };
            for (int i = 0; i < program.Length; i++)
            {
                Write(cpu, bus, Program + (uint)(i * 2), (byte)(program[i] >> 8));
                Write(cpu, bus, Program + (uint)(i * 2) + 1, (byte)program[i]);
            }
            cpu.State.PC = Program;

            for (int i = 0; i < 100 && Read(cpu, bus, Done, 1) != 0xA5; i++) machine.Run(10_000);

            Assert.That(Read(cpu, bus, Done, 1), Is.EqualTo(0xA5), "the program came to its end");
            Assert.That(Read(cpu, bus, SetResult, 2), Is.Zero, "SetDateTime: the time written did verify");
            Assert.That(Read(cpu, bus, ReadResult, 2), Is.Zero, "ReadDateTime");
            Assert.That(Read(cpu, bus, ParamResult, 2), Is.Zero, "WriteParam: the settings written did verify");
            // A second may pass between the calls.
            Assert.That(clock.Seconds, Is.InRange(Seconds, Seconds + 1), "the seconds in the chip");
            Assert.That(Read(cpu, bus, ReadSeconds, 4), Is.InRange(Seconds, Seconds + 1), "the seconds the ROM read");
            Assert.That(clock.ReadPRAM(VolumeInChip), Is.EqualTo(volume), "the volume in the chip");
        }

        /// <summary>
        /// Lets ten seconds of the machine's time pass and checks the three things that count it: the
        /// clock chip, the ROM's date and time, and the ROM's tick counter.
        /// </summary>
        /// <remarks>
        /// The ten seconds are the device scheduler's, which works them out from the clock of the
        /// processor and from nothing the chip or the ROM counts. The ROM adds one to the date and
        /// time at each one-second interrupt and one to the tick counter at each vertical retrace
        /// interrupt (Inside Macintosh, volume II, page II-198).
        /// </remarks>
        /// <param name="machine">
        /// A Macintosh whose ROM has finished its start.
        /// </param>
        /// <param name="cpu">
        /// Its processor.
        /// </param>
        /// <param name="bus">
        /// Its bus.
        /// </param>
        /// <param name="clock">
        /// Its clock chip.
        /// </param>
        public static void LetTenSecondsPass(MachineBase machine, MC68KCpu cpu, ISystemBus bus, MacRTC clock)
        {
            const long TenSeconds = 10_000_000_000;
            long start = machine.DeviceScheduler!.CurrentTime.Nanoseconds;
            uint chip = clock.Seconds;
            uint time = Read(cpu, bus, Time, 4);
            uint ticks = Read(cpu, bus, Ticks, 4);

            while (machine.DeviceScheduler.CurrentTime.Nanoseconds - start < TenSeconds) machine.Run(1_000);

            uint chipPassed = clock.Seconds - chip;
            uint timePassed = Read(cpu, bus, Time, 4) - time;
            uint ticksPassed = Read(cpu, bus, Ticks, 4) - ticks;
            TestContext.Out.WriteLine("In ten seconds: chip " + chipPassed + ", Time " + timePassed + ", Ticks " + ticksPassed);
            // The run ends up to a thousand instructions late, so one more of each can fall inside.
            Assert.Multiple(() =>
            {
                Assert.That(chipPassed, Is.InRange(10u, 11u), "seconds in the chip");
                Assert.That(timePassed, Is.InRange(10u, 11u), "seconds in Time");
                Assert.That(ticksPassed, Is.InRange(601u, 602u), "Ticks, 60.15 a second");
            });
        }

        /// <summary>
        /// Reads bytes of memory at an address as the processor sees it.
        /// </summary>
        /// <param name="cpu">
        /// The processor, which knows the memory map its MMU makes.
        /// </param>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="address">
        /// The address in the program's view.
        /// </param>
        /// <param name="count">
        /// How many bytes, 1 to 4, highest first.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        public static uint Read(MC68KCpu cpu, ISystemBus bus, uint address, int count)
        {
            uint value = 0;
            for (int i = 0; i < count; i++)
            {
                Assert.That(cpu.TryTranslateLogicalToPhysical(address + (uint)i, true, out uint physical), Is.True);
                value = (value << 8) | bus.ReadMemory(physical);
            }
            return value;
        }

        private static void Write(MC68KCpu cpu, ISystemBus bus, uint address, byte value)
        {
            Assert.That(cpu.TryTranslateLogicalToPhysical(address, false, out uint physical), Is.True);
            bus.WriteMemory(physical, value);
        }

        private static ushort High(uint value)
        {
            return (ushort)(value >> 16);
        }

        private static ushort Low(uint value)
        {
            return (ushort)value;
        }
    }
}
