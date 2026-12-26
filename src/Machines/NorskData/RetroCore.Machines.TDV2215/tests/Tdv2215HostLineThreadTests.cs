//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Text;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Bytes from the host line arrive on a transport's own thread (the COM port reader, a socket)
    /// while the firmware runs on the emulation thread. On the live terminal at 115200 baud that
    /// produced stray "?" characters inside words and lost text: the SIO's pending receive queue was
    /// not safe for two threads. The port now queues what the other thread writes and the machine
    /// thread delivers it to the SIO in Run(). This feeds known lines from a second thread while
    /// the machine runs and checks that every line reaches the screen intact and in order.
    /// </summary>
    [TestFixture]
    public class Tdv2215HostLineThreadTests
    {
        private const string Line = "abcdefghijklmnopqrstuvwxyz0123456789";
        private const int Lines = 12;

        [Test]
        public void LinesFromAnotherThread_ArriveIntact()
        {
            TDV2215Machine machine = TestMachine.New();
            machine.ProgramFactorySetupMemory();
            machine.Reset();
            machine.Run(3_000_000);
            // The port every transport gets: it queues, and Run() delivers on the machine thread.
            IMachineConsole line = ((IConsoleHost)machine).PrimaryConsole;
            Assert.That(line, Is.InstanceOf<IQueuedInputConsole>(), "the host line port must queue for the machine thread");

            StringBuilder outBytes = new StringBuilder();
            line.OnByteOutput += b => outBytes.Append(b.ToString("X2")).Append(' ');
            int sent = 0;
            Thread producer = new Thread(() =>
            {
                string text = Line + "\r\n";
                for (int r = 0; r < Lines; r++)
                {
                    for (int i = 0; i < text.Length; i++)
                    {
                        while (!line.TryWriteByte((byte)text[i]))
                        {
                            Thread.Sleep(1);
                        }
                        Interlocked.Increment(ref sent);
                        // Roughly a byte per character time at 115200 baud, with jitter.
                        Thread.SpinWait(2000);
                    }
                }
            });
            producer.IsBackground = true;
            producer.Start();

            // Run the machine in small slices while the producer pushes, then let it drain. A
            // wall-clock guard: the unsynchronised queue could stall the producer for good.
            Stopwatch clock = Stopwatch.StartNew();
            while (producer.IsAlive && clock.ElapsedMilliseconds < 60_000)
            {
                machine.Run(20_000);
            }
            Assert.That(producer.IsAlive, Is.False, "the producer thread never finished: the receive path hung");
            machine.Run(8_000_000);

            StringBuilder screen = new StringBuilder();
            for (int row = 0; row < Lines; row++)
            {
                screen.Append(row.ToString("D2")).Append(": ").Append(machine.Display.GetRowText(row).TrimEnd('.')).Append('\n');
            }
            TestContext.Out.WriteLine("sent " + sent + " bytes; screen:\n" + screen);
            TestContext.Out.WriteLine("terminal sent to host: " + outBytes);
            StringBuilder ram = new StringBuilder();
            for (uint a = 0x5D79; a <= 0x5D9C; a++)
            {
                ram.Append(machine.MemoryMap.PeekByte(a).ToString("X2")).Append(' ');
            }
            TestContext.Out.WriteLine("firmware host RX ring 0x5D79..0x5D9C: " + ram);
            TestContext.Out.WriteLine("SIO A RR0 = 0x" + ((Abstractions.Chips.IIODevice)machine.Sio).PeekPort(0x01).ToString("X2")
                + "  pending in the SIO ring: " + machine.Sio.PendingReceiveCount(Chips.Zilog.SIO.CHANNEL.A));

            for (int row = 0; row < Lines; row++)
            {
                Assert.That(machine.Display.GetRowText(row).TrimEnd('.'), Is.EqualTo(Line),
                    "row " + row + " was mangled or lost between the transport thread and the SIO:\n" + screen);
            }
        }
    }
}
