//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    [TestFixture]
    public class MachineConsoleTests
    {
        [Test]
        public void EmitByteToHost_SubscriberObservesEachByte()
        {
            MachineConsole c = new MachineConsole("test");
            int count = 0;
            byte last = 0;
            c.OnByteOutput += b => { count++; last = b; };

            c.EmitByteToHost(0x41);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(last, Is.EqualTo((byte)0x41));
            Assert.That(c.PendingOutputCount, Is.EqualTo(0));
        }

        [Test]
        public void EmitBytesToHost_WithBulkSubscriber_RaisesOnceNoPerByte()
        {
            MachineConsole c = new MachineConsole("test");
            int bulkCount = 0;
            int singleCount = 0;
            int totalBytes = 0;
            c.OnBytesOutput += data => { bulkCount++; totalBytes += data.Length; };
            c.OnByteOutput += _ => { singleCount++; };

            byte[] payload = new byte[10];
            for (int i = 0; i < payload.Length; i++) payload[i] = (byte)('A' + i);
            c.EmitBytesToHost(payload);

            Assert.That(bulkCount, Is.EqualTo(1));
            Assert.That(totalBytes, Is.EqualTo(10));
            Assert.That(singleCount, Is.EqualTo(0));
        }

        [Test]
        public void EmitBytesToHost_WithoutBulkSubscriber_FallsBackToPerByte()
        {
            MachineConsole c = new MachineConsole("test");
            int singleCount = 0;
            c.OnByteOutput += _ => { singleCount++; };

            byte[] payload = new byte[10];
            c.EmitBytesToHost(payload);

            Assert.That(singleCount, Is.EqualTo(10));
        }

        [Test]
        public void TryWriteByte_FillsExactCapacityThenReturnsFalse()
        {
            const int Capacity = 8192;
            MachineConsole c = new MachineConsole("test", bufferSize: Capacity);

            for (int i = 0; i < Capacity; i++)
            {
                Assert.That(c.TryWriteByte((byte)(i & 0xFF)), Is.True, "fill " + i);
            }

            Assert.That(c.TryWriteByte(0xFF), Is.False, "should refuse byte beyond capacity");
            Assert.That(c.PendingInputCount, Is.EqualTo(Capacity));
            Assert.That(c.CanAcceptInput, Is.False);
        }

        [Test]
        public void TryDequeueInput_FifoOrder()
        {
            MachineConsole c = new MachineConsole("test", bufferSize: 64);
            for (int i = 0; i < 32; i++) Assert.That(c.TryWriteByte((byte)i), Is.True);

            for (int i = 0; i < 32; i++)
            {
                Assert.That(c.TryDequeueInput(out byte b), Is.True);
                Assert.That(b, Is.EqualTo((byte)i));
            }
            Assert.That(c.TryDequeueInput(out _), Is.False);
        }

        [Test]
        public void ConcurrentProducerConsumer_AllBytesAccountedFor()
        {
            const int Iterations = 100_000;
            MachineConsole c = new MachineConsole("test", bufferSize: 1024);

            long produced = 0;
            long consumed = 0;
            ulong producedChecksum = 0;
            ulong consumedChecksum = 0;

            Thread producer = new Thread(() =>
            {
                int i = 0;
                while (i < Iterations)
                {
                    byte b = (byte)(i & 0xFF);
                    if (c.TryWriteByte(b))
                    {
                        producedChecksum += b;
                        produced++;
                        i++;
                    }
                    else
                    {
                        Thread.SpinWait(50);
                    }
                }
            });

            Thread consumer = new Thread(() =>
            {
                int i = 0;
                while (i < Iterations)
                {
                    if (c.TryDequeueInput(out byte b))
                    {
                        consumedChecksum += b;
                        consumed++;
                        i++;
                    }
                    else
                    {
                        Thread.SpinWait(50);
                    }
                }
            });

            producer.Start();
            consumer.Start();
            producer.Join();
            consumer.Join();

            Assert.That(produced, Is.EqualTo(Iterations));
            Assert.That(consumed, Is.EqualTo(Iterations));
            Assert.That(consumedChecksum, Is.EqualTo(producedChecksum));
        }

        [Test]
        public void Properties_ReflectNameAndKind()
        {
            MachineConsole c = new MachineConsole("uart0", ConsoleKind.Serial, baudRate: 9600);
            Assert.That(c.Name, Is.EqualTo("uart0"));
            Assert.That(c.Kind, Is.EqualTo(ConsoleKind.Serial));
            Assert.That(c.BaudRate, Is.EqualTo(9600));
            Assert.That(c.Encoding.WebName, Is.EqualTo("utf-8"));
        }
    }
}
