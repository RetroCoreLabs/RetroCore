//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// What a port is connected to, as a window edits it and a config file stores it, and the
    /// <c>console.attach</c> spec it produces.
    /// </summary>
    /// <remarks>
    /// The point of the model is that the window and the CLI cannot drift apart, so every test
    /// here ends by handing the produced spec to the CLI's own validator.
    /// </remarks>
    [TestFixture]
    public class PortBindingTests
    {
        [Test]
        public void ANewBinding_IsConnectedToNothing()
        {
            PortBinding binding = new PortBinding();
            Assert.That(binding.IsConnected, Is.False);
            Assert.That(binding.ToSpec(), Is.Empty);
            Assert.That(binding.Validate(out string? error), Is.True);
            Assert.That(error, Is.Null);
        }

        [Test]
        public void AnOrdinarySerialLine_ReadsLikeItAlwaysDid()
        {
            PortBinding binding = new PortBinding
            {
                Kind = PortBinding.KindSerial,
                Device = "COM7",
                Baud = 19200,
            };

            // 8N1 with no flow control is the default, so the spec carries neither: exactly what
            // was written before either field existed.
            Assert.That(binding.ToSpec(), Is.EqualTo("serial:COM7:19200"));
            Assert.That(binding.Validate(out _), Is.True);
        }

        [Test]
        public void ANorskDataLine_CarriesItsFormat()
        {
            PortBinding binding = new PortBinding
            {
                Kind = PortBinding.KindSerial,
                Device = "COM11",
                Baud = 9600,
                DataBits = 7,
                Parity = "Even",
                StopBits = "One",
            };

            Assert.That(binding.ToSpec(), Is.EqualTo("serial:COM11:9600:7E1"));
            Assert.That(binding.Validate(out _), Is.True);
        }

        [Test]
        public void FlowControl_IsTheFifthField_AndOnlyAppearsWhenThereIsSome()
        {
            PortBinding binding = new PortBinding
            {
                Kind = PortBinding.KindSerial,
                Device = "COM11",
                Baud = 9600,
                DataBits = 7,
                Parity = "Even",
                StopBits = "One",
                Flow = "rtscts",
            };

            Assert.That(binding.ToSpec(), Is.EqualTo("serial:COM11:9600:7E1:rtscts"));
            Assert.That(binding.Validate(out string? error), Is.True, error);

            binding.Flow = "none";
            Assert.That(binding.ToSpec(), Is.EqualTo("serial:COM11:9600:7E1"), "no flow control is not written out");
        }

        [Test]
        public void EveryFlowWord_TheGrammarAccepts()
        {
            string[] words = { "none", "rtscts", "xonxoff", "dtr" };
            for (int i = 0; i < words.Length; i++)
            {
                PortBinding binding = new PortBinding
                {
                    Kind = PortBinding.KindSerial,
                    Device = "COM7",
                    Baud = 9600,
                    DataBits = 7,
                    Parity = "Even",
                    StopBits = "One",
                    Flow = words[i],
                };
                Assert.That(binding.Validate(out string? error), Is.True, words[i] + ": " + error);
            }
        }

        [Test]
        public void AFlowWordThatIsNotOneOfThem_IsRefusedWithTheCliWording()
        {
            PortBinding binding = new PortBinding
            {
                Kind = PortBinding.KindSerial,
                Device = "COM7",
                Baud = 9600,
                DataBits = 7,
                Parity = "Even",
                StopBits = "One",
                Flow = "handshake",
            };

            Assert.That(binding.Validate(out string? error), Is.False);
            Assert.That(error, Does.Contain("flow control"));
        }

        [Test]
        public void TcpClientAndServer_AndTheRawSwitch()
        {
            PortBinding client = new PortBinding { Kind = PortBinding.KindTcpClient, Host = "localhost", TcpPort = 9000 };
            Assert.That(client.ToSpec(), Is.EqualTo("tcp:client:localhost:9000"));
            Assert.That(client.Validate(out _), Is.True);

            client.Raw = true;
            Assert.That(client.ToSpec(), Is.EqualTo("tcp:client:localhost:9000:raw"));
            Assert.That(client.Validate(out _), Is.True);

            PortBinding server = new PortBinding { Kind = PortBinding.KindTcpServer, TcpPort = 2323 };
            Assert.That(server.ToSpec(), Is.EqualTo("tcp:server:2323"));
            Assert.That(server.Validate(out _), Is.True);
        }

        [Test]
        public void TheOtherKinds_ProduceTheSpecsTheCliKnows()
        {
            Assert.That(new PortBinding { Kind = PortBinding.KindModem }.ToSpec(), Is.EqualTo("modem"));
            Assert.That(new PortBinding { Kind = PortBinding.KindNull }.ToSpec(), Is.EqualTo("null"));
            Assert.That(new PortBinding { Kind = PortBinding.KindStdio }.ToSpec(), Is.EqualTo("stdio"));
            Assert.That(new PortBinding { Kind = PortBinding.KindFile, Path = "tape.bin" }.ToSpec(), Is.EqualTo("file:tape.bin"));
            Assert.That(new PortBinding { Kind = PortBinding.KindFileWrite, Path = "out.txt" }.ToSpec(), Is.EqualTo("file-write:out.txt"));
        }

        [Test]
        public void EveryKindTheWindowOffers_IsOneTheGrammarAccepts()
        {
            for (int i = 0; i < PortBinding.AllKinds.Length; i++)
            {
                PortBinding binding = new PortBinding
                {
                    Kind = PortBinding.AllKinds[i],
                    Device = "COM7",
                    Host = "localhost",
                    TcpPort = 9000,
                    Path = "file.bin",
                };
                Assert.That(binding.Validate(out string? error), Is.True, PortBinding.AllKinds[i] + ": " + error);
            }
        }

        [Test]
        public void FieldsOfAnotherKind_AreIgnoredRatherThanCleared()
        {
            // Switching a port to TCP and back must not lose which serial port it had.
            PortBinding binding = new PortBinding
            {
                Kind = PortBinding.KindTcpClient,
                Host = "localhost",
                TcpPort = 9000,
                Device = "COM11",
                Baud = 9600,
            };

            Assert.That(binding.ToSpec(), Is.EqualTo("tcp:client:localhost:9000"));
            binding.Kind = PortBinding.KindSerial;
            Assert.That(binding.ToSpec(), Is.EqualTo("serial:COM11:9600"), "the serial settings were still there");
        }
    }
}
