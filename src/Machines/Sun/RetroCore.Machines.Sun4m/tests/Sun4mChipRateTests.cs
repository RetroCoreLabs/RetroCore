//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Mostek;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Ethernet;
using RetroCore.Chips.Sun.SCSI;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.CPU.SPARC;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun4m.Tests
{
    /// <summary>
    /// Every timed chip of every Sun-4m board does what its document says in the processor's own
    /// time, measured through the machine's run loop.
    /// </summary>
    /// <remarks>
    /// The SS10 and SS20 gave the chips one clock per instruction whatever the processor said. The
    /// LX, Classic, SS4 and SS5 gave them the right clocks but left the waits on the boot PROM out of
    /// the processor's count, and a host sizes a frame by that count.
    /// </remarks>
    [TestFixture]
    public class Sun4mChipRateTests
    {
        private static readonly string[] Boards = { "lx", "classic", "ss5", "ss4", "ss10", "ss20", "openbios" };
        private static readonly string[] SunBoards = { "lx", "classic", "ss5", "ss4", "ss10", "ss20" };
        private static readonly string[] MouseBoards = { "lx", "classic", "ss5", "ss4" };
        private static readonly string[] DisplayBoards = { "lx", "ss10", "ss20", "openbios" };
        private static readonly string[] DbriBoards = { "lx", "ss10", "ss20" };

        [TestCaseSource(nameof(Boards))]
        public void SchedulerTicks_AreTheProcessorsClocks(string board)
        {
            MachineBase machine = CreateLoop(board);
            // The SuperSPARC and microSPARC-II have no cycle table here, so each instruction takes one
            // clock and a loop that counts instructions would look right. The microSPARC's table has
            // instructions of more than one clock.
            ((SPARCCpu)machine.Cpu).Timing = SparcTimingModel.MicroSparc;
            long cycles = machine.Cpu.TotalCycles;
            long ticks = machine.DeviceScheduler!.CurrentTick;

            long executed = machine.Run(3000);

            long clocks = machine.Cpu.TotalCycles - cycles;
            Assert.That(clocks, Is.GreaterThan(executed * 5), "a multiply is in the loop");
            Assert.That(machine.DeviceScheduler.CurrentTick - ticks, Is.EqualTo(clocks));
        }

        [TestCaseSource(nameof(Boards))]
        public void Breakpoint_StopsTheChipsWithTheProcessor(string board)
        {
            MachineBase machine = CreateLoop(board);
            machine.Run(99);
            long ticks = machine.DeviceScheduler!.CurrentTick;
            machine.Cpu.Debugger = new SunChipRates.OneBreakpoint(((SPARCCpu)machine.Cpu).State.PC);

            long executed = machine.Run(1000);

            Assert.That(executed, Is.Zero, "nothing ran");
            Assert.That(machine.DeviceScheduler.CurrentTick, Is.EqualTo(ticks), "time stands still");
        }

        [TestCaseSource(nameof(Boards))]
        public void SerialPortsChip_CountsAtItsFourPointNineMegahertzClock(string board)
        {
            MachineBase machine = CreateLoop(board);
            Z8530SCC scc = machine is Sun4mMachine general ? general.SccConsole
                : machine is Sun4mMicroSparc2Machine ss5 ? ss5.SccConsole : ((Sun4mMicroSparcMachine)machine).SccConsole;

            Assert.That(SunChipRates.SerialZeroCounts(machine, scc, Slavio(board).SccSerial), Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(Boards))]
        public void KeyboardAndMouseChip_CountsAtItsFourPointNineMegahertzClock(string board)
        {
            MachineBase machine = CreateLoop(board);
            Z8530SCC scc = KeyboardChip(machine);

            Assert.That(SunChipRates.SerialZeroCounts(machine, scc, Slavio(board).SccKeyboard), Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(MouseBoards))]
        public void Mouse_SendsTwentyFourPacketsASecond(string board)
        {
            MachineBase machine = CreateLoop(board);
            SunSerialMouse mouse = machine is Sun4mMicroSparc2Machine ss5 ? ss5.Mouse : ((Sun4mMicroSparcMachine)machine).Mouse;

            Assert.That(SunChipRates.MousePackets(machine, mouse), Is.InRange(23, 25));
        }

        // The counters count 500 ns steps in bits 30:9 of the limit (NCR89C105, counter/timers).
        [Test]
        public void CounterTimer_ReachesAOneMillisecondLimitAThousandTimesASecond(
            [ValueSource(nameof(Boards))] string board, [Values(0, 1)] int channel)
        {
            MachineBase machine = CreateLoop(board);
            SlavioTimer timer = machine is Sun4mMachine general ? general.Timer
                : machine is Sun4mMicroSparc2Machine ss5 ? ss5.Timer : ((Sun4mMicroSparcMachine)machine).Timer;
            timer.WriteChannelRegister(channel, 0, 2000u << 9);
            if (channel == 1) timer.WriteChannelRegister(channel, 12, 1);   // the processor counter's start bit

            int reached = 0;
            long end = machine.Cpu.TotalCycles + (long)(machine.CpuClockHz / 10);
            while (machine.Cpu.TotalCycles < end)
            {
                machine.Run(16);
                if ((timer.ReadChannelRegister(channel, 0, peek: true) & SlavioTimer.TimerReached) == 0) continue;
                reached++;
                timer.ReadChannelRegister(channel, 0);                      // takes the limit bit back
            }

            Assert.That(reached, Is.InRange(99, 101));
        }

        [TestCaseSource(nameof(Boards))]
        public void ClockChip_MovesOneSecondInAMachineSecond(string board)
        {
            MachineBase machine = CreateLoop(board);
            Mostek48T08 clock = Chip<Mostek48T08>(machine);
            const uint Seconds = 0x1FF9;
            int before = FromBcd(clock.Read(Seconds));

            SunChipRates.RunSeconds(machine, 2.5);

            Assert.That((FromBcd(clock.Read(Seconds)) - before + 60) % 60, Is.EqualTo(2));
        }

        [TestCaseSource(nameof(SunBoards))]
        public void NetworkChip_LooksForWorkEverySixteenHundredMicroseconds(string board)
        {
            MachineBase machine = CreateLoop(board);

            int polls = SunChipRates.NetworkPolls(machine, Chip<SunLance>(machine), Dma2(board).Lance);

            Assert.That(polls, Is.InRange(SunChipRates.NetworkPollsPerSecond - 1, SunChipRates.NetworkPollsPerSecond + 1));
        }

        [TestCaseSource(nameof(Boards))]
        public void ScsiChip_GivesAnEmptyTargetUpAfterItsOwnClocks(string board)
        {
            MachineBase machine = CreateLoop(board);
            SunESPBoard esp = Chip<SunESPBoard>(machine);

            double seconds = SunChipRates.SelectionTimeout(machine, esp, out long clocks);

            double expected = clocks / (double)esp.ClockHz;
            Assert.That(seconds, Is.InRange(expected, expected * 1.005));
        }

        [TestCaseSource(nameof(SunBoards))]
        public void FloppyController_EndsItsFirstPollingLoopInTime(string board)
        {
            // Up to 250 us at 250 Kbps (82077AA data sheet, section 8.1); the model takes all of it.
            MachineBase machine = CreateLoop(board);
            Intel82077AA controller = Chip<Intel82077AA>(machine);

            double seconds = SunChipRates.FloppyPollingLoop(machine, controller,
                Slavio(board).Floppy + Intel82077AA.RegisterDor, Intel82077AA.DOR_NOT_RESET);

            Assert.That(seconds, Is.InRange(250e-6, 260e-6));
        }

        // NCR89C100 pages 3-44, 3-45: DSS clocks of data setup, DSW clocks of strobe, and three
        // clocks to the next byte.
        [TestCaseSource(nameof(SunBoards))]
        public void ParallelPort_SendsAtTheSbusClock(string board)
        {
            const int Setup = 97;
            const int Strobe = 100;
            const int Bytes = 101;
            double sbusClockHz = board switch
            {
                "ss5" => 21_250_000.0,
                "ss4" => 22_000_000.0,                      // clock-frequency 014fb180 of its sbus node
                "ss10" => 20_000_000.0,                     // clock-frequency 01312d00 of its sbus node
                _ => 25_000_000.0,
            };
            MachineBase machine = CreateLoop(board);
            Dma2ParallelPort port = Chip<Dma2ParallelPort>(machine);
            uint at = Dma2(board).ParallelPort;
            int sent = 0;
            bool last = false;
            long first = 0;
            long end = 0;
            port.DvmaRead = ReadZero;
            port.OnOutputsChanged += (data, strobe) =>
            {
                if (strobe && !last)
                {
                    sent++;
                    if (sent == 1) first = machine.Cpu.TotalCycles;
                    end = machine.Cpu.TotalCycles;
                }

                last = strobe;
            };
            Write(port, at + 0x10, 2, (Strobe << 8) | Setup);                   // P_HCR
            Write(port, at + 0x12, 2, 0);                                       // P_OCR: no handshake
            Write(port, at + 0x15, 1, 0);                                       // P_TCR
            Write(port, at + 0x04, 4, 0x1000);                                  // P_ADDR
            Write(port, at + 0x08, 4, Bytes);                                   // P_BCNT
            Write(port, at, 4, Dma2ParallelPort.P_EN_CNT | Dma2ParallelPort.P_EN_DMA);

            SunChipRates.RunSeconds(machine, 0.002);

            Assert.That(sent, Is.EqualTo(Bytes));
            double expected = (Bytes - 1) * (Setup + Strobe + 3) * machine.CpuClockHz / sbusClockHz;
            Assert.That(end - first, Is.InRange(expected * 0.99, expected * 1.01));
        }

        [TestCaseSource(nameof(DisplayBoards))]
        public void Picture_IsRefreshedSixtySixTimesASecond(string board)
        {
            MachineBase machine = CreateLoop(board);

            Assert.That(SunChipRates.Pictures(machine, ((IGraphicsMachine)machine).Display), Is.InRange(65, 67));
        }

        [TestCaseSource(nameof(DbriBoards))]
        public void SoundAndIsdnChip_MovesEightThousandFramesASecond(string board)
        {
            // CHI frames of 125 us, with the chip as the bus master (CHICM 6 in the CHI command).
            MachineBase machine = CreateLoop(board);
            SunDbri dbri = Chip<SunDbri>(machine);
            StartChiFrames(dbri);
            long before = dbri.ChiFrames;

            SunChipRates.RunSeconds(machine, 0.1);

            Assert.That(dbri.ChiFrames - before, Is.InRange(799, 801));
        }

        private static T Chip<T>(MachineBase machine) where T : class
        {
            T? chip = SunChipRates.Find<T>(machine);
            Assert.That(chip, Is.Not.Null, typeof(T).Name);
            return chip!;
        }

        private static MachineBase CreateLoop(string board)
        {
            byte[] prom = LoopProm();
            return board switch
            {
                "lx" => new Sun4mLxMachine(prom),
                "classic" => new Sun4mClassicMachine(prom),
                "ss5" => new Sun4mSs5Machine(prom),
                "ss4" => new Sun4mSS4Machine(prom),
                _ => new Sun4mMachine(board, prom),
            };
        }

        private static Sun4mDma2Addresses Dma2(string board) =>
            Array.IndexOf(MouseBoards, board) >= 0 ? Sun4mDma2Addresses.SlotFour : Sun4mDma2Addresses.Ss10Ss20SlotF;

        private static int FromBcd(byte value) => ((value >> 4) * 10) + (value & 0x0F);

        private static Z8530SCC KeyboardChip(MachineBase machine)
        {
            if (machine is Sun4mMachine general) return general.SccKeyboard;
            Z8530SCC console = machine is Sun4mMicroSparc2Machine ss5 ? ss5.SccConsole : ((Sun4mMicroSparcMachine)machine).SccConsole;
            Z8530SCC? keyboard = SunChipRates.Find(machine, console);
            Assert.That(keyboard, Is.Not.Null, "the second Z8530");
            return keyboard!;
        }

        /// <summary>
        /// A boot PROM with a loop that multiplies and branches back, so the processor counts time
        /// and touches no chip.
        /// </summary>
        private static byte[] LoopProm()
        {
            uint[] words = { 0x8050_0000u, 0x10BF_FFFFu, 0x0100_0000u };    // umul %g0,%g0,%g0 ; ba .-4 ; nop
            byte[] prom = new byte[0x1000];
            for (int i = 0; i < words.Length; i++)
            {
                prom[4 * i] = (byte)(words[i] >> 24);
                prom[(4 * i) + 1] = (byte)(words[i] >> 16);
                prom[(4 * i) + 2] = (byte)(words[i] >> 8);
                prom[(4 * i) + 3] = (byte)words[i];
            }

            return prom;
        }

        private static bool ReadZero(uint address, out byte value)
        {
            value = 0;
            return true;
        }

        private static Sun4mSlavioAddresses Slavio(string board) =>
            Array.IndexOf(MouseBoards, board) >= 0 ? Sun4mSlavioAddresses.SlotFour : Sun4mSlavioAddresses.Ss10Ss20Obio;

        /// <summary>
        /// Gives the DBRI a command queue that makes it the master of its codec bus, and starts it.
        /// </summary>
        private static void StartChiFrames(SunDbri dbri)
        {
            const uint Queue = 0x1000;
            dbri.DvmaReadWord = (uint address, out uint value) =>
            {
                value = address == Queue ? 0x9006_0000u     // CHI command, CHICM 6
                    : 0u;                                    // WAIT, for value 0
                return true;
            };
            dbri.DvmaWriteWord = (address, value) => true;
            Write(dbri, dbri.StartAddress, 4, SunDbri.Reg0C | SunDbri.Reg0G);
            Write(dbri, dbri.StartAddress + 0x20, 4, Queue);
        }

        private static void Write(IMemoryDevice chip, uint address, int bytes, uint value)
        {
            for (int i = bytes - 1; i >= 0; i--) chip.WriteByte(address++, (byte)(value >> (8 * i)));
        }
    }
}
