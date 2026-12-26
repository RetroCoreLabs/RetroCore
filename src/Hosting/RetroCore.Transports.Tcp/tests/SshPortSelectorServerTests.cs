//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using NUnit.Framework;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace RetroCore.Transports.Tcp.Tests
{
    /// <summary>
    /// The SSH side of the shared serial server (FxSsh 1.4.0), driven by a real SSH client
    /// (SSH.NET 2026.0.1, test only): the login lets in the right password or key and nothing else,
    /// the host key is made once and kept, old algorithms are refused, and after the login the
    /// client gets the same shared-port menu as a telnet client.
    /// </summary>
    /// <remarks>
    /// Every test keeps its host key and key files in its own temporary folder, never in the
    /// user's settings folder, and stops its server. The SSH port is a free one picked by the
    /// server (port 0).
    /// </remarks>
    [TestFixture]
    public class SshPortSelectorServerTests
    {
        private const string User = "lab";
        private const string Password = "pdp11-and-nd100";

        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "retrocore-ssh-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            try { Directory.Delete(_folder, true); }
            catch (IOException) { /* a file still open on a slow machine; the folder is in the temp folder */ }
        }

        [Test]
        [Timeout(30000)]
        public void RightPassword_LogsIn_GetsTheSharedPortMenu_BytesFlow_AndLeavingFreesThePort()
        {
            FakeCharacterDeviceRegistry reg = NewRegistry(out FakeMachineConsole com1);
            SshPortSelectorServer server = Started(reg, NewOptions());
            try
            {
                using SshClient client = new SshClient("127.0.0.1", server.Port, User, Password);
                client.Connect();
                Assert.That(client.IsConnected, Is.True, "the right user name and password log in");

                using ShellStream shell = client.CreateShellStream("vt100", 80, 24, 0, 0, 4096);
                string? menu = shell.Expect(new Regex("> $"), TimeSpan.FromSeconds(8));
                Assert.That(menu, Does.Contain("RetroCore shared serial ports"), "the same menu as telnet");
                Assert.That(menu, Does.Contain("serial0").And.Contain("free"), "the shared port is listed as free");

                shell.Write("1\r");
                shell.Flush();
                Assert.That(SpinUntil(() => reg.IsBusy("serial0"), 6000), Is.True, "picking the port attaches it");
                List<SharedPortEntry> ports = server.SnapshotPorts();
                Assert.That(ports[0].Holder, Is.EqualTo("ssh login " + User), "the port list says who holds it");

                shell.Write("AB");
                shell.Flush();
                Assert.That(SpinUntil(() => Has(com1, (byte)'A') && Has(com1, (byte)'B'), 6000), Is.True, "typed bytes reach the port");

                com1.EmitFromMachine((byte)'X');
                com1.EmitFromMachine((byte)'Y');
                string? got = shell.Expect(new Regex("XY"), TimeSpan.FromSeconds(8));
                Assert.That(got, Does.Contain("XY"), "the port's output reaches the client");

                client.Disconnect();
                Assert.That(SpinUntil(() => !reg.IsBusy("serial0"), 6000), Is.True, "leaving frees the port");
                Assert.That(server.ActiveBindingCount, Is.EqualTo(0));
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        [Timeout(30000)]
        public void WrongPassword_OrWrongUser_IsRefused()
        {
            FakeCharacterDeviceRegistry reg = NewRegistry(out _);
            SshPortSelectorServer server = Started(reg, NewOptions());
            try
            {
                using (SshClient wrongPassword = new SshClient("127.0.0.1", server.Port, User, Password + "x"))
                {
                    Assert.That(() => wrongPassword.Connect(), Throws.InstanceOf<SshAuthenticationException>(), "a wrong password is refused");
                }
                using (SshClient wrongUser = new SshClient("127.0.0.1", server.Port, "root", Password))
                {
                    Assert.That(() => wrongUser.Connect(), Throws.InstanceOf<SshAuthenticationException>(), "the right password for another user name is refused");
                }
                using (SshClient empty = new SshClient("127.0.0.1", server.Port, User, string.Empty))
                {
                    Assert.That(() => empty.Connect(), Throws.InstanceOf<SshAuthenticationException>(), "an empty password is refused");
                }
                Assert.That(reg.IsBusy("serial0"), Is.False);
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        [Timeout(30000)]
        public void HostKey_IsMadeOnce_AndIsTheSameAfterARestart()
        {
            SharedSerialServerOptions options = NewOptions();
            Assert.That(File.Exists(options.SshHostKeyFile), Is.False);

            FakeCharacterDeviceRegistry reg = NewRegistry(out _);
            SshPortSelectorServer first = Started(reg, options);
            string firstSeen;
            try
            {
                firstSeen = HostKeyOf(first);
            }
            finally
            {
                first.Stop();
            }
            Assert.That(File.Exists(options.SshHostKeyFile), Is.True, "the key is kept in the file");
            string keptText = File.ReadAllText(options.SshHostKeyFile);

            SshPortSelectorServer second = Started(reg, options);
            try
            {
                string secondSeen = HostKeyOf(second);
                Assert.That(secondSeen, Is.EqualTo(firstSeen), "a client sees the same host key after the server starts again");
                Assert.That(File.ReadAllText(options.SshHostKeyFile), Is.EqualTo(keptText), "the file is not made again");
                Assert.That(second.HostKeyFingerprint, Is.EqualTo("SHA256:" + secondSeen.TrimEnd('=')),
                    "the fingerprint the server shows is the one the client sees");
            }
            finally
            {
                second.Stop();
            }
        }

        [Test]
        public void HostKeyFile_ThatIsNotAKey_IsLeftAlone_AndTheServerDoesNotStart()
        {
            SharedSerialServerOptions options = NewOptions();
            File.WriteAllText(options.SshHostKeyFile, "not a key");
            SshPortSelectorServer server = new SshPortSelectorServer(NewRegistry(out _), 0, options, new SharedPortTable());
            Assert.That(server.Start(out string? problem), Is.False);
            Assert.That(problem, Does.Contain(options.SshHostKeyFile));
            Assert.That(File.ReadAllText(options.SshHostKeyFile), Is.EqualTo("not a key"), "a new key would make every client refuse the server");
        }

        [TestCase("", Password, "")]
        [TestCase(User, "", "")]
        public void WithoutALogin_TheServerDoesNotStart(string user, string password, string keyFile)
        {
            SharedSerialServerOptions options = NewOptions();
            options.SshUser = user;
            options.SshPassword = password;
            options.SshKeyFile = keyFile;
            SshPortSelectorServer server = new SshPortSelectorServer(NewRegistry(out _), 0, options, new SharedPortTable());
            Assert.That(server.Start(out string? problem), Is.False, "it never takes just any login");
            Assert.That(problem, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        [Timeout(30000)]
        public void KeyFromTheKeyFile_LogsIn_AndAKeyNotInIt_IsRefused()
        {
            using ECDsa allowed = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using ECDsa other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            SharedSerialServerOptions options = NewOptions();
            options.SshPassword = string.Empty;   // key login only
            options.SshKeyFile = Path.Combine(_folder, "authorized_keys");
            File.WriteAllText(options.SshKeyFile,
                "# keys that may log in\n"
                + SshHostKeyFile.Algorithm + " " + Convert.ToBase64String(SshHostKeyFile.PublicKeyBlob(allowed)) + " lab@bench\n");

            SshPortSelectorServer server = Started(NewRegistry(out _), options);
            try
            {
                using (SshClient withKey = new SshClient("127.0.0.1", server.Port, User, KeyOf(allowed)))
                {
                    withKey.Connect();
                    Assert.That(withKey.IsConnected, Is.True, "a key in the key file logs in");
                    withKey.Disconnect();
                }
                using (SshClient otherKey = new SshClient("127.0.0.1", server.Port, User, KeyOf(other)))
                {
                    Assert.That(() => otherKey.Connect(), Throws.InstanceOf<SshAuthenticationException>(), "a key not in the file is refused");
                }
                using (SshClient password = new SshClient("127.0.0.1", server.Port, User, Password))
                {
                    Assert.That(() => password.Connect(), Throws.InstanceOf<SshAuthenticationException>(), "password login is off when no password is set");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        [Test]
        [Timeout(30000)]
        public void AClientOfferingOnlySha1_CannotConnect()
        {
            SshPortSelectorServer server = Started(NewRegistry(out _), NewOptions());
            try
            {
                ConnectionInfo info = new ConnectionInfo("127.0.0.1", server.Port, User, new PasswordAuthenticationMethod(User, Password));
                int kept = KeepOnly(info.KeyExchangeAlgorithms, "sha1");
                Assert.That(kept, Is.GreaterThan(0), "the test client still knows a SHA-1 key exchange to offer");
                using SshClient client = new SshClient(info);
                Assert.That(() => client.Connect(), Throws.InstanceOf<SshConnectionException>(),
                    "the server offers no SHA-1 key exchange, so there is nothing to agree on");
            }
            finally
            {
                server.Stop();
            }
        }

        private SharedSerialServerOptions NewOptions()
        {
            return new SharedSerialServerOptions
            {
                SshUser = User,
                SshPassword = Password,
                SshHostKeyFile = Path.Combine(_folder, "ssh-host-key.pem"),
            };
        }

        private static FakeCharacterDeviceRegistry NewRegistry(out FakeMachineConsole first)
        {
            FakeCharacterDeviceRegistry reg = new FakeCharacterDeviceRegistry();
            first = new FakeMachineConsole("serial0");
            reg.Add(first);
            reg.Add(new FakeMachineConsole("serial1"));
            return reg;
        }

        private static SshPortSelectorServer Started(FakeCharacterDeviceRegistry reg, SharedSerialServerOptions options)
        {
            SshPortSelectorServer server = new SshPortSelectorServer(reg, 0, options, new SharedPortTable());
            Assert.That(server.Start(out string? problem), Is.True, problem);
            Assert.That(server.Port, Is.GreaterThan(0));
            return server;
        }

        // Logs in and gives the SHA-256 fingerprint of the host key the client was shown.
        private static string HostKeyOf(SshPortSelectorServer server)
        {
            string seen = string.Empty;
            using SshClient client = new SshClient("127.0.0.1", server.Port, User, Password);
            client.HostKeyReceived += (sender, e) => seen = e.FingerPrintSHA256;
            client.Connect();
            client.Disconnect();
            Assert.That(seen, Is.Not.Empty);
            return seen;
        }

        private static PrivateKeyFile KeyOf(ECDsa key)
        {
            return new PrivateKeyFile(new MemoryStream(Encoding.ASCII.GetBytes(key.ExportECPrivateKeyPem())));
        }

        // Removes every algorithm whose name does not contain the text; gives how many are left.
        private static int KeepOnly<T>(IDictionary<string, T> algorithms, string text)
        {
            List<string> names = new List<string>(algorithms.Keys);
            for (int i = 0; i < names.Count; i++)
            {
                if (!names[i].Contains(text, StringComparison.Ordinal)) algorithms.Remove(names[i]);
            }
            return algorithms.Count;
        }

        private static bool Has(FakeMachineConsole dev, byte b)
        {
            IReadOnlyList<byte> log = dev.HostWriteLog;
            for (int i = 0; i < log.Count; i++) if (log[i] == b) return true;
            return false;
        }

        private static bool SpinUntil(Func<bool> cond, int ms)
        {
            int w = 0;
            while (!cond() && w < ms) { Thread.Sleep(20); w += 20; }
            return cond();
        }
    }
}
