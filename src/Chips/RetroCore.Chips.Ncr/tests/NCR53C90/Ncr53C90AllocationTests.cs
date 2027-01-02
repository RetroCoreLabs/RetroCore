//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using RetroCore.Chips.Ncr.SCSI.NCR53C90;

namespace RetroCore.Chips.Ncr.Tests
{
    /// <summary>
    /// The chip takes no memory from the heap while it runs.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class Ncr53C90AllocationTests
    {
        [Test]
        public void AWholeCommandWithDataOut_AllocatesNothing()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.AddPhaseOut(Ncr53C90Bench.PhaseMessageOut, 1);
            b.AddPhaseOut(Ncr53C90Bench.PhaseCommand, 6);
            b.AddPhaseOut(Ncr53C90Bench.PhaseDataOut, 32);
            b.AddPhase(Ncr53C90Bench.PhaseStatus, 0x00);
            b.AddPhase(Ncr53C90Bench.PhaseMessageIn, 0x00);
            b.Device.DisconnectAtEnd = true;
            b.Device.Received.Capacity = 64;
            b.Device.ReceivedInfo.Capacity = 64;
            b.DmaOut.EnsureCapacity(64);
            for (int i = 0; i < 5; i++)
            {
                Round(b);
            }

            long allocated = BytesOfRounds(b, 50);
            Assert.That(allocated, Is.EqualTo(0), "bytes taken from the heap in 50 commands");
        }

        [Test]
        public void SelectionTimeouts_ClockByClock_AllocateNothing()
        {
            Ncr53C90Bench b = new Ncr53C90Bench();
            b.Command(CommandCode.SelectWithoutATN);
            b.RunToInterrupt();
            b.Rd(Ncr53C90Bench.RegInterrupt);

            long allocated = BytesOfTimeouts(b, 5);
            Assert.That(allocated, Is.EqualTo(0), "bytes taken from the heap in five time-outs");
        }

        // Both readings stand inside one method that is not merged into the test. The fast build otherwise makes the
        // object that carries the result to the assertion between the two readings, and its 24 bytes count as the chip's.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long BytesOfRounds(Ncr53C90Bench b, int rounds)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < rounds; i++)
            {
                Round(b);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long BytesOfTimeouts(Ncr53C90Bench b, int timeouts)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < timeouts; i++)
            {
                b.Command(CommandCode.SelectWithoutATN);
                b.RunToInterrupt();
                b.Rd(Ncr53C90Bench.RegInterrupt);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }

        private static void Round(Ncr53C90Bench b)
        {
            b.Device.Received.Clear();
            b.Device.ReceivedInfo.Clear();
            b.Device.PlayTarget();
            b.Wr(Ncr53C90Bench.RegFifo, 0xC0);
            b.Wr(Ncr53C90Bench.RegFifo, 0x0A);
            for (int i = 0; i < 5; i++)
            {
                b.Wr(Ncr53C90Bench.RegFifo, 0);
            }

            b.Command(CommandCode.SelectWithATN);
            b.RunToInterrupt();
            byte selected = b.Rd(Ncr53C90Bench.RegInterrupt);

            for (int i = 0; i < 32; i++)
            {
                b.DmaOut.Enqueue((byte)i);
            }

            b.SetCount(32);
            b.Command(CommandCode.TransferInfo, dma: true);
            b.RunToInterrupt();
            byte moved = b.Rd(Ncr53C90Bench.RegInterrupt);

            b.Command(CommandCode.InitiatorCommandComplete);
            b.RunToInterrupt();
            byte complete = b.Rd(Ncr53C90Bench.RegInterrupt);
            b.Rd(Ncr53C90Bench.RegFifo);
            b.Rd(Ncr53C90Bench.RegFifo);

            b.Command(CommandCode.MessageAccepted);
            b.RunToInterrupt();
            byte gone = b.Rd(Ncr53C90Bench.RegInterrupt);
            if (selected != 0x18 || moved != 0x10 || complete != 0x08 || gone != 0x20 || b.Device.Received.Count != 39)
            {
                throw new InvalidOperationException("the round did not run as planned");
            }
        }
    }
}
