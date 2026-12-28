//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Abstractions.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// Tests the <see cref="FileTransport"/> byte source/sink — the cassette-LOAD / SAVE
    /// path. Read streams a file's bytes into a device; write appends device output to a file.
    /// </summary>
    [TestFixture]
    public class FileTransportTests
    {
        [Test]
        public void Read_StreamsFileBytesIntoDevice()
        {
            byte[] content = { 0x10, 0x00, 0x00, 0xFF, 0xA5, 0x5A, 0xDE, 0xAD };
            string path = Path.GetTempFileName();
            try
            {
                File.WriteAllBytes(path, content);
                FakeMachineConsole dev = new FakeMachineConsole();
                FileTransport t = new FileTransport(path, write: false);

                t.Attach(dev);
                bool fed = SpinUntil(() => dev.HostWriteLog.Count >= content.Length, 2000);
                t.Detach();

                Assert.That(fed, Is.True, "the reader thread should feed the whole file");
                Assert.That(dev.HostWriteLog.Count, Is.EqualTo(content.Length));
                for (int i = 0; i < content.Length; i++)
                    Assert.That(dev.HostWriteLog[i], Is.EqualTo(content[i]), $"byte {i}");
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void Write_AppendsDeviceOutputToFile()
        {
            string path = Path.GetTempFileName();
            try
            {
                FakeMachineConsole dev = new FakeMachineConsole();
                FileTransport t = new FileTransport(path, write: true);
                t.Attach(dev);

                byte[] outBytes = { 0x01, 0x02, 0x03, 0x7F };
                for (int i = 0; i < outBytes.Length; i++) dev.EmitFromMachine(outBytes[i]);
                t.Detach();   // flush + close

                byte[] written = File.ReadAllBytes(path);
                Assert.That(written.Length, Is.EqualTo(outBytes.Length));
                for (int i = 0; i < outBytes.Length; i++)
                    Assert.That(written[i], Is.EqualTo(outBytes[i]), $"byte {i}");
            }
            finally { File.Delete(path); }
        }

        [Test]
        public void Read_MissingFile_TransitionsToFailed()
        {
            FakeMachineConsole dev = new FakeMachineConsole();
            string missing = Path.Combine(Path.GetTempPath(), "filetransport-missing-" + Guid.NewGuid().ToString("N") + ".bin");
            FileTransport t = new FileTransport(missing, write: false);

            string reason = string.Empty;
            bool wasOpen = false;
            t.OnStateChanged += (state, why) =>
            {
                if (state == ConsoleTransportState.Failed) reason = why;
                if (state == ConsoleTransportState.Open) wasOpen = true;
            };
            t.Attach(dev);
            bool failed = t.State == ConsoleTransportState.Failed;
            t.Detach();

            Assert.That(failed, Is.True, "a missing source file must transition the transport to Failed");
            Assert.That(wasOpen, Is.False, "it is never said to be open");
            Assert.That(reason, Does.Contain(missing), "the reason names the file");
        }

        private static bool SpinUntil(Func<bool> condition, int timeoutMs)
        {
            int waited = 0;
            while (!condition() && waited < timeoutMs)
            {
                Thread.Sleep(5);
                waited += 5;
            }
            return condition();
        }
    }
}
