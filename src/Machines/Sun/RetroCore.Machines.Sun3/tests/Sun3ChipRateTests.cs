//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Buses.SCSI;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base;
using RetroCore.Machines.Sun3.Tests.Fixtures;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Every timed chip of the Sun-3 does what its document says in one second of the machine's
    /// own time, measured through <see cref="Sun3Machine.Run"/>.
    /// </summary>
    /// <remarks>
    /// The run loop used to give the chips one clock per instruction, while their rates were worked
    /// out for processor clocks. An instruction takes 4 clocks or more, so every chip ran several
    /// times slow. <see cref="Sun3RtcRateTests"/> calls the scheduler itself and could not see it.
    /// </remarks>
    [TestFixture]
    public class Sun3ChipRateTests
    {
        private const uint LoopEntry = 0x0FEF_0100;

        /// <summary>Channel A control port of the console chip, at OBIO 0x20000: A2 picks channel A, A1 clear is the control port.</summary>
        private const uint ConsoleControlA = 0x0002_0000 + 4;

        private const uint RtcBase = 0x0006_0000;

        [TestCase("60")]
        [TestCase("260")]
        public void SchedulerTicks_AreTheProcessorsClocks(string variant)
        {
            Sun3Machine machine = CreateLoop(variant);
            long cycles = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            RunOneSecond(machine);

            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(machine.Cpu.TotalCycles - cycles));
        }

        [Test]
        public void ProcessorClock_IsTheVariants()
        {
            // 25 MHz: Sun Field Engineer Handbook, Volume I, December 1990, page CPU-43 (jumper J200).
            Assert.That(CreateLoop("260").CpuClockHz, Is.EqualTo(25_000_000.0));
        }

        [Test]
        public void Breakpoint_StopsTheChipsWithTheProcessor()
        {
            Sun3Machine machine = CreateLoop("60");
            machine.Run(100);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            machine.Cpu.Debugger = new OneBreakpoint(LoopEntry);

            long executed = machine.Run(1000);

            Assert.Multiple(() =>
            {
                Assert.That(executed, Is.Zero, "nothing ran");
                Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
                Assert.That(machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticks), "time stands still");
            });
        }

        [TestCase("60")]
        [TestCase("260")]
        public void SerialChip_CountsAtItsFourPointNineMegahertzClock(string variant)
        {
            // Sun-3 Architecture Manual, Revision 2.0 (May 1985), section 5.10, page 29: the serial
            // chips run on 4.9152 MHz. A generator reaches zero every time constant + 2 clocks.
            Sun3Machine machine = CreateLoop(variant);
            StartBaudRateGenerator(machine.SccConsole, ConsoleControlA, 49_152 - 2);

            Assert.That(CountZeroCounts(machine, machine.SccConsole, ConsoleControlA), Is.InRange(99, 101));
        }

        [TestCase("60")]
        [TestCase("260")]
        public void ClockChip_InterruptsOneHundredTimesASecond(string variant)
        {
            Sun3Machine machine = CreateLoop(variant);
            int raised = 0;
            machine.Rtc.OnInterrupt += asserted =>
            {
                if (asserted) raised++;
            };
            machine.Rtc.Write(RtcBase + 0x10, 0x02);                // 1/100 s interrupt
            machine.Rtc.Write(RtcBase + 0x11, 0x10 | 0x08 | 0x04);  // interrupts on, running, 24 hours

            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                if (machine.Rtc.InterruptPending) machine.Rtc.ReadByte(RtcBase + 0x10);
            }

            Assert.That(raised, Is.InRange(99, 101));
        }

        [Test]
        public void NetworkChip_LooksForWorkEverySixteenHundredMicroseconds()
        {
            // Am7990 Technical Manual, CSR0 bit 3: with no demand the chip polls its transmit ring
            // every 1.6 ms, so 625 times a second.
            Sun3Machine machine = CreateLoop("60");
            int polls = 0;
            machine.Lance.Chip.DmaIn = address =>
            {
                if (address == 0x2002) polls++;                     // the ring's first descriptor
                return address == 0x1000 + 10 * 2 ? (ushort)0x2000  // transmit ring address, low word
                    : (ushort)0;
            };
            machine.Lance.Chip.DmaOut = (address, data) => { };
            WriteNetworkRegister(machine, 1, 0x1000);               // initialization block at 0x1000
            WriteNetworkRegister(machine, 2, 0);
            WriteNetworkRegister(machine, 0, 0x0003);               // initialize and start
            RunOneSecond(machine);
            int start = polls;

            RunOneSecond(machine);

            Assert.That(polls - start, Is.InRange(624, 626));
        }

        [Test]
        public void Mouse_SendsTwentyFourPacketsASecond()
        {
            // 1200 baud, 10 bits a byte, 5 bytes a packet.
            Sun3Machine machine = CreateLoop("60");
            int packets = 0;
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            machine.Mouse.AccumulateDeltas(1, 0);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                if (machine.Mouse.HasPendingState) continue;
                packets++;
                machine.Mouse.AccumulateDeltas(1, 0);
            }

            Assert.That(packets, Is.InRange(23, 25));
        }

        [Test]
        public void Picture_IsRefreshedSixtySixTimesASecond()
        {
            // 1152 x 900 at 66 Hz: Sun Field Engineer Handbook, Volume I, December 1990, monitor pages.
            Sun3Machine machine = CreateLoop("60");
            long before = machine.Screens.BuiltIn.GetDisplayStatistics().FrameCount;

            RunOneSecond(machine);

            Assert.That(machine.Screens.BuiltIn.GetDisplayStatistics().FrameCount - before, Is.InRange(65, 67));
        }

        [Test]
        public void ScsiCard_TakesOnePointFiveMegabytesASecond()
        {
            // NCR 5380 SCSI Interface Chip Design Manual (May 1985), "Maximum Transfer Rate".
            Sun3Machine machine = Sun3TestFixtureFactory.Create("60");
            machine.Reset();
            DataInTimer timer = new DataInTimer(machine);
            machine.Scsi.Bus.AttachMonitor(timer);
            string disk = Path.Combine(TestContext.CurrentContext.WorkDirectory, "sun3-rate-" + Guid.NewGuid().ToString("N") + ".img");
            File.WriteAllBytes(disk, new byte[1024 * 1024]);
            Assert.That(machine.MountFile("scsi", 0, disk, readOnly: true), Is.True);

            // The PROM's own start reads block 0 of the disk after its self test.
            for (int i = 0; i < 12_000 && timer.BlockClocks.Count == 0; i++) machine.Run(10_000);
            machine.Unmount("scsi", 0);
            File.Delete(disk);

            Assert.That(timer.BlockClocks.Count, Is.GreaterThan(0), "the PROM reads block 0");
            double expected = 511 * machine.CpuClockHz / 1_500_000.0;
            Assert.That(timer.BlockClocks[0], Is.InRange(expected * 0.99, expected * 1.01));
        }

        /// <summary>
        /// A machine that only counts time.
        /// </summary>
        private static Sun3Machine CreateLoop(string variant)
        {
            return new Sun3Machine(variant, LoopProm(LoopEntry));
        }

        private static void WriteNetworkRegister(Sun3Machine machine, byte register, ushort value)
        {
            const uint Lance = 0x0012_0000;
            machine.Lance.Write(Lance + 2, 0);
            machine.Lance.Write(Lance + 3, register);
            machine.Lance.Write(Lance + 0, (byte)(value >> 8));
            machine.Lance.Write(Lance + 1, (byte)value);
        }

        /// <summary>
        /// A boot PROM whose reset vectors point at one instruction that branches to itself, so the
        /// processor counts time and touches no chip.
        /// </summary>
        /// <param name="entry">
        /// The address the reset vector gives, inside the PROM.
        /// </param>
        /// <returns>
        /// The PROM bytes.
        /// </returns>
        private static byte[] LoopProm(uint entry)
        {
            byte[] prom = new byte[0x8000];
            prom[2] = 0x10;                       // stack pointer 0x00001000
            prom[4] = (byte)(entry >> 24);
            prom[5] = (byte)(entry >> 16);
            prom[6] = (byte)(entry >> 8);
            prom[7] = (byte)entry;
            int at = (int)(entry & 0xFFFF);
            prom[at] = 0x60;                      // BRA.S to itself
            prom[at + 1] = 0xFE;
            return prom;
        }

        /// <summary>
        /// Starts channel A's baud rate generator with the zero count interrupt and nothing else.
        /// </summary>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="control">
        /// The address of channel A's control port.
        /// </param>
        /// <param name="timeConstant">
        /// The generator's time constant.
        /// </param>
        private static void StartBaudRateGenerator(Z8530SCC scc, uint control, ushort timeConstant)
        {
            WriteSccRegister(scc, control, 12, (byte)timeConstant);
            WriteSccRegister(scc, control, 13, (byte)(timeConstant >> 8));
            WriteSccRegister(scc, control, 14, 0x01);   // generator on
            WriteSccRegister(scc, control, 15, 0x02);   // zero count interrupt
            WriteSccRegister(scc, control, 1, 0x01);    // external and status interrupts
            WriteSccRegister(scc, control, 9, 0x08);    // master interrupt enable
        }

        private static void WriteSccRegister(Z8530SCC scc, uint control, byte register, byte value)
        {
            // Registers 8 and up need the "point high" command, 1 in bits 5-3 of register 0.
            scc.WriteByte(control, (byte)((register & 7) | (register >= 8 ? 0x08 : 0)));
            scc.WriteByte(control, value);
        }

        /// <summary>
        /// Counts the generator's zero counts in one second of machine time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        /// <param name="scc">
        /// The serial chip.
        /// </param>
        /// <param name="control">
        /// The address of channel A's control port.
        /// </param>
        /// <returns>
        /// The number of zero counts.
        /// </returns>
        private static int CountZeroCounts(MachineBase machine, Z8530SCC scc, uint control)
        {
            int zeroCounts = 0;
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                if (!scc.HasPendingInterrupt) continue;
                zeroCounts++;
                scc.WriteByte(control, 0x10);           // reset external and status interrupts
            }

            return zeroCounts;
        }

        /// <summary>
        /// Runs the machine for one second of its own time.
        /// </summary>
        /// <param name="machine">
        /// The machine.
        /// </param>
        private static void RunOneSecond(MachineBase machine)
        {
            long end = machine.Cpu.TotalCycles + (long)machine.CpuClockHz;
            while (machine.Cpu.TotalCycles < end) machine.Run(16);
        }

        /// <summary>
        /// Notes when each byte of a DATA IN phase is taken, in machine clocks.
        /// </summary>
        private sealed class DataInTimer : IScsiBusMonitor
        {
            private readonly MachineBase _machine;
            private long _first;
            private int _bytes;

            public DataInTimer(MachineBase machine)
            {
                _machine = machine;
            }

            /// <summary>Clocks from the first to the last byte of each 512-byte block.</summary>
            public List<long> BlockClocks { get; } = new List<long>();

            /// <inheritdoc/>
            public void OnBusEdge(SCSIControl previous, SCSIControl current, byte data)
            {
                if (((uint)current & 7u) != (uint)SCSIControl.PhaseDataIn || (current & SCSIControl.Busy) == 0)
                {
                    _bytes = 0;
                    return;
                }

                bool taken = (current & SCSIControl.Acknowledge) != 0 && (previous & SCSIControl.Acknowledge) == 0;
                if (!taken) return;
                long now = _machine.DeviceScheduler!.CurrentTick;
                if (_bytes == 0) _first = now;
                _bytes++;
                if (_bytes != 512) return;
                BlockClocks.Add(now - _first);
                _bytes = 0;
            }
        }

        /// <summary>
        /// A debugger with one breakpoint.
        /// </summary>
        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            /// <inheritdoc/>
            public bool HasBreakpoints => true;

            /// <inheritdoc/>
            public bool ShouldBreak(uint pc) => pc == _address;

            /// <inheritdoc/>
            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
