//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Chips.Zilog.SIO;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// The printer line runs at the printer speed chosen in set-up, measured on the real TDV 2200/9 S
    /// firmware in emulated time (CPU cycles), one printed byte after another.
    /// </summary>
    /// <remarks>
    /// <para>U93 0B0D-0B1C: the printer speed field 5F0B indexes the divisor table at 0B2B (through 0B20)
    /// and the value goes to 8253 counter 2 (control B6h, mode 3), whose output clocks the printer ACIA.
    /// The table holds 2304, 1536, 1047, 856, 576, 384, 192, 96, 48, 24, 12, 6 for 50 to 19200 baud,
    /// so index 7 is 1200 baud and index 10 is 9600 baud with the 8253 at 1.8432 MHz.</para>
    /// <para>U93 0AEF-0B0A: the format comes from the table at 0B43 by ((5F08 shifted left twice) OR
    /// 5F0A) AND 7, and the control byte written to the ACIA is kept in 5E11. Its CR1-CR0 = 01 is the
    /// divide by 16; its word select bits CR4-CR2 give the character length (MC6850 data sheet, Word
    /// Select): 101 is 8 bits, no parity, 1 stop (10 bit times); the other values used in the table
    /// (000, 001, 110, 111) are 11 bit times.</para>
    /// <para>The bytes reach the printer through CSI 5 i (printer relay, U93 3BC6), sent from the host
    /// faster than the printer takes them. Only once the last host byte is in is the printer line the
    /// only limit, so the gaps are measured from there. While the host still sends at 19200 baud the
    /// firmware needs 4100 to 5900 CPU cycles for each printed byte (measured 2026-12-27; one byte lasts
    /// 4224 on a 9600 baud line): three host interrupts and the 50 Hz tick in one byte time made it
    /// write a byte 1524 cycles after the line had gone idle.</para>
    /// </remarks>
    [TestFixture]
    public class Tdv2200PrinterSpeedTests
    {
        // The set-up field the firmware reads the printer speed from, and the RAM byte it keeps the
        // printer ACIA control byte in (U93 0B0A).
        private const ushort PrinterSpeedField = 0x5F0B;
        private const ushort PrinterControlCopy = 0x5E11;

        // Bytes relayed to the printer. The host sends them in 25 ms, in which a 9600 baud printer line
        // carries about 22, so about as many are left to measure.
        private const int RelayBytes = 48;
        // Bytes that leave the line after the last host byte came in before the first gap counts: the
        // one on the line at that moment, and the one after it, which may have been written late.
        private const int BytesAlreadyUnderWay = 2;
        private const int FewestGapsMeasured = 20;

        private static readonly string s_nvramScratch =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.PrinterSpeedTests", Guid.NewGuid().ToString("N"));

        [OneTimeTearDown]
        public void RemoveScratch()
        {
            Tdv2200SpecRig.RemoveFolder(s_nvramScratch);
        }

        // Records the scheduler tick (CPU cycle) of every byte the printer ACIA puts on the line. The
        // ACIA raises OnTransmitData when the last stop bit of a byte has gone.
        private sealed class LineClock
        {
            private readonly TDV2200Machine _machine;

            public readonly long[] Ticks = new long[RelayBytes + 8];

            public int Count;

            public LineClock(TDV2200Machine machine)
            {
                _machine = machine;
            }

            public void OnByte(byte value)
            {
                if (Count < Ticks.Length)
                {
                    Ticks[Count] = _machine.DeviceScheduler!.CurrentTick;
                }
                Count++;
            }
        }

        [TestCase(7, 1200)]
        [TestCase(10, 9600)]
        public void PrintedBytes_LeaveAtThePrinterSpeedChosenInSetup(int speedIndex, int baud)
        {
            Tdv2200SpecRig rig = Tdv2200SpecRig.Boot(SetupWithPrinterSpeed(speedIndex), s_nvramScratch);
            TDV2200Machine machine = rig.Machine;
            Assert.That(machine.MemoryMap.PeekByte(PrinterSpeedField), Is.EqualTo((byte)speedIndex),
                "the set-up gave the firmware the printer speed asked for");

            byte control = machine.MemoryMap.PeekByte(PrinterControlCopy);
            Assert.That(control & 0x03, Is.EqualTo(0x01), "printer ACIA divides by 16");
            int bitsPerByte = ((control >> 2) & 0x07) == 0x05 ? 10 : 11;
            TestContext.Out.WriteLine("printer ACIA control " + control.ToString("X2") + ": " + bitsPerByte + " bit times a byte");

            // Clear, Extended Control on, as the relay test does; then the relay.
            rig.SendFromHost(new byte[] { 0x19, 0x1B, (byte)'Q', 0x1B, (byte)'[', (byte)'6', (byte)'6', (byte)'h' });
            rig.RunUntilQuiet();
            rig.SendFromHost(new byte[] { 0x1B, (byte)'[', (byte)'5', (byte)'i' });

            LineClock clock = new LineClock(machine);
            int firstMeasured = -1;
            machine.PrinterAcia.OnTransmitData += clock.OnByte;
            try
            {
                // Hand the host line the bytes as fast as it takes them.
                for (int i = 0; i < RelayBytes; i++)
                {
                    int tries = 0;
                    while (!rig.Line.TryWriteByte((byte)('A' + (i % 26))))
                    {
                        machine.Run(200);
                        Assert.That(++tries, Is.LessThan(1_000_000), "the host line never took byte " + i);
                    }
                }

                // Run until every byte is on the printer line, with a deadline in instructions.
                long ran = 0;
                while (clock.Count < RelayBytes && ran < 200_000_000)
                {
                    ran += machine.Run(200);
                    // The port refills the chip's queue up to 8 bytes before each run, so an empty
                    // queue means the last host byte is in.
                    if (firstMeasured < 0 && machine.Sio.PendingReceiveCount(CHANNEL.A) == 0)
                    {
                        firstMeasured = clock.Count + BytesAlreadyUnderWay;
                    }
                }
            }
            finally
            {
                machine.PrinterAcia.OnTransmitData -= clock.OnByte;
            }

            Assert.That(clock.Count, Is.EqualTo(RelayBytes), "every relayed byte reached the printer");

            Assert.That(firstMeasured, Is.InRange(0, RelayBytes - FewestGapsMeasured), "enough bytes left after the last host byte came in");

            // The shortest and the longest gap between two bytes when only the printer line decides.
            long shortest = long.MaxValue;
            long longest = 0;
            for (int i = firstMeasured; i < RelayBytes; i++)
            {
                long gap = clock.Ticks[i] - clock.Ticks[i - 1];
                shortest = Math.Min(shortest, gap);
                longest = Math.Max(longest, gap);
            }

            double cpuHz = machine.CurrentCpuHz;
            double measuredSeconds = shortest / cpuHz;
            double expectedSeconds = bitsPerByte / (double)baud;
            TestContext.Out.WriteLine("gap " + shortest + " to " + longest + " cycles = " + (measuredSeconds * 1000.0).ToString("F3")
                + " ms a byte; " + baud + " baud wants " + (expectedSeconds * 1000.0).ToString("F3") + " ms");

            // Every gap is one character time; within 2 percent (the ACIA starts a byte at the next
            // bit-time boundary, so a gap can be up to one bit time long).
            Assert.That(measuredSeconds, Is.EqualTo(expectedSeconds).Within(2).Percent, "shortest gap");
            Assert.That(longest / cpuHz, Is.EqualTo(expectedSeconds).Within(1.0 / baud + expectedSeconds * 0.02), "longest gap");
        }

        // The factory set-up with the printer speed field set. U93 10E0 unpacks each set-up byte through
        // its mask (9200: E8 for bytes 0..2): a set mask bit ends a field, bit 7 ends the last one, so E8
        // gives four fields, bit 7, bit 6, bits 5-4 and bits 3-0. Bytes 0, 1, 2 fill 5F00..5F0B, so the
        // printer speed 5F0B is bits 3-0 of byte 2 (the test checks 5F0B after boot). The host speed 5F07
        // is bits 3-0 of byte 1: 0Bh in the factory set-up, 19200 baud, faster than both speeds tested.
        private static byte[] SetupWithPrinterSpeed(int speedIndex)
        {
            byte[] setup = new byte[11];
            Array.Copy(TDV2200Machine.FactoryParameters, setup, 11);
            setup[PrinterSpeedSetupByte] = (byte)((setup[PrinterSpeedSetupByte] & ~PrinterSpeedSetupMask)
                | ((speedIndex << PrinterSpeedSetupShift) & PrinterSpeedSetupMask));
            return setup;
        }

        // Where the printer speed sits in the packed set-up bytes.
        private const int PrinterSpeedSetupByte = 2;
        private const int PrinterSpeedSetupMask = 0x0F;
        private const int PrinterSpeedSetupShift = 0;
    }
}
