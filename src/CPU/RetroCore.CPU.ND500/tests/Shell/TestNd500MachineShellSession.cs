//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Machines.ND500;
using RetroCore.Machines.ND500.Shell;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests.Shell
{
    /// <summary>
    /// ND500Machine.RunShellSession - the machine-level shell session behind the
    /// "ND500 --tcp=PORT" and "NDSHELL" commands.
    /// </summary>
    /// <remarks>
    /// The load-bearing property here is CONSOLE OWNERSHIP. The machine wires
    /// SintranEmulation.ConsoleIO to its own BlockingConsoleIO in the constructor so a DOM's
    /// terminal I/O reaches the machine's terminal window. A telnet session must take that over -
    /// otherwise a program run from the telnet prompt would print into the emulator window while
    /// the user stares at an idle socket - and must give it back afterwards, or the machine is left
    /// permanently talking to a dead connection.
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("Shell")]
    public class TestNd500MachineShellSession
    {
        private const int TimeoutMs = 5000;

        private ND500Machine _machine;

        [SetUp]
        public void Setup()
        {
            _machine = new ND500Machine(MachineEnvironment.Console);
        }

        [TearDown]
        public void TearDown()
        {
            _machine = null;
        }

        /// <summary>The SINTRAN console currently installed on the CPU.</summary>
        private IConsoleIO CurrentConsole
        {
            get
            {
                CpuND500 cpu = _machine.cpu as CpuND500;
                Assert.That(cpu, Is.Not.Null, "the ND-500 machine must expose a CpuND500");
                return cpu.SintranEmulation.ConsoleIO;
            }
        }

        [Test]
        [Description("A fresh machine defaults to the working directory as SINTRAN root and no telnet port")]
        public void NewMachine_HasNeutralShellDefaults()
        {
            Assert.That(_machine.SintranRoot, Is.EqualTo("."));
            Assert.That(_machine.TelnetPort, Is.EqualTo(0));
            Assert.That(_machine.ShellSessionActive, Is.False);
        }

        [Test]
        [Description("Setting the SINTRAN root ALSO points the MON file layer at it, not just the shell")]
        public void SintranRoot_AlsoSetsTheMonFileBaseDirectory()
        {
            // REGRESSION: --root= used to set ONLY the shell's root. The shell then listed the
            // right files while a RUNNING domain's MON 50B OPEN still resolved against the process
            // working directory. LED could be started but could not open its DDBTABLES-*:VTM
            // terminal table, and died with "VTM failes."
            CpuND500 cpu = _machine.cpu as CpuND500;
            Assert.That(cpu, Is.Not.Null, "the ND-500 machine must expose a CpuND500");

            string root = Path.Combine(Path.GetTempPath(), "nd500-root-test");

            _machine.SintranRoot = root;

            Assert.That(_machine.SintranRoot, Is.EqualTo(root), "the shell root must be what was set");
            Assert.That(cpu.SintranEmulation.FileBaseDirectory, Is.EqualTo(root),
                "MON's file base MUST follow the SINTRAN root - a running domain resolves its own " +
                "file opens against it, and the two must never point at different places");
        }

        [Test]
        [Description("An empty or null SINTRAN root falls back to the working directory rather than an empty path")]
        public void SintranRoot_EmptyValue_FallsBackToWorkingDirectory()
        {
            CpuND500 cpu = _machine.cpu as CpuND500;

            _machine.SintranRoot = "";

            Assert.That(_machine.SintranRoot, Is.EqualTo("."),
                "an empty root must become \".\" - an empty base would build paths with no directory at all");
            Assert.That(cpu.SintranEmulation.FileBaseDirectory, Is.EqualTo("."),
                "the MON file base must get the same fallback");
        }

        [Test]
        [Description("Building a machine shell points the MON file layer at the shell's root, whatever built it")]
        public void MachineShell_PointsMonFileBaseAtItsOwnRoot()
        {
            // The telnet host and the tests construct Nd500MachineShell directly, bypassing
            // ND500Machine.SintranRoot - so the shell itself must also do this wiring.
            CpuND500 cpu = _machine.cpu as CpuND500;
            string root = Path.Combine(Path.GetTempPath(), "nd500-shell-root-test");

            Nd500MachineShell shell = new Nd500MachineShell(new ConsoleShellTerminal(), root, cpu);

            Assert.That(shell.SintranRoot, Is.EqualTo(root));
            Assert.That(cpu.SintranEmulation.FileBaseDirectory, Is.EqualTo(root),
                "a shell built directly must still align MON's file base with its own root");
        }

        [Test]
        [Description("A telnet shell session TAKES the SINTRAN console for the duration and GIVES IT BACK when the session ends")]
        public void TelnetSession_TakesConsoleAndRestoresItAfterwards()
        {
            IConsoleIO machineConsole = CurrentConsole;
            Assert.That(machineConsole, Is.Not.Null, "the machine installs its own console at construction");

            // Port 0 is not usable here: the session must be told a real port. Bind one by asking
            // the OS for a free port through a throwaway listener, then release it.
            int port = FindFreePort();

            Thread session = new Thread(() => { _machine.RunShellSession(port); })
            {
                IsBackground = true,
                Name = "test.shellsession",
            };
            session.Start();

            // Connect as the telnet client.
            TcpClient client = ConnectWithRetry(port);
            try
            {
                client.ReceiveTimeout = TimeoutMs;
                NetworkStream stream = client.GetStream();

                // Once the session is live the console must have been swapped away from the
                // machine's own.
                SpinUntil(() => _machine.ShellSessionActive && !ReferenceEquals(CurrentConsole, machineConsole));

                Assert.That(_machine.ShellSessionActive, Is.True, "the session must report itself active");
                Assert.That(CurrentConsole, Is.Not.SameAs(machineConsole),
                    "a running DOM's terminal I/O must go to the telnet client, not the machine window");

                // Drain the negotiation + banner, then end the session the way a user would.
                DrainFor(stream, 300);
                byte[] exit = Encoding.ASCII.GetBytes("EXIT\r");
                stream.Write(exit, 0, exit.Length);
                stream.Flush();
            }
            finally
            {
                try { client.Close(); } catch (SocketException) { }
            }

            Assert.That(session.Join(TimeoutMs), Is.True, "EXIT must end the session");

            Assert.That(_machine.ShellSessionActive, Is.False, "the session must clear its active flag");
            Assert.That(CurrentConsole, Is.SameAs(machineConsole),
                "the machine's own console must be restored, or it is left talking to a dead socket");
        }

        [Test]
        [Description("A second session is refused while one is active, rather than two terminals racing for one CPU")]
        public void SecondSession_WhileOneIsActive_IsRefused()
        {
            int port = FindFreePort();

            Thread session = new Thread(() => { _machine.RunShellSession(port); })
            {
                IsBackground = true,
                Name = "test.shellsession",
            };
            session.Start();

            TcpClient client = ConnectWithRetry(port);
            try
            {
                SpinUntil(() => _machine.ShellSessionActive);
                Assert.That(_machine.ShellSessionActive, Is.True);

                // The reentrant call must return the failure code immediately, NOT block or start
                // a second shell against the same CPU.
                int rc = _machine.RunShellSession(FindFreePort());
                Assert.That(rc, Is.EqualTo(1), "a concurrent session must be refused");

                NetworkStream stream = client.GetStream();
                DrainFor(stream, 200);
                byte[] exit = Encoding.ASCII.GetBytes("EXIT\r");
                stream.Write(exit, 0, exit.Length);
                stream.Flush();
            }
            finally
            {
                try { client.Close(); } catch (SocketException) { }
            }

            Assert.That(session.Join(TimeoutMs), Is.True);
        }

        // ------------------------------------------------------------------ helpers ---

        /// <summary>Ask the OS for a free TCP port and release it again.</summary>
        private static int FindFreePort()
        {
            TcpListener probe = new TcpListener(System.Net.IPAddress.Loopback, 0);
            probe.Start();
            int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>
        /// Connect to the session's port, retrying while the listener is still coming up.
        /// </summary>
        /// <param name="port">Port the session listens on.</param>
        private static TcpClient ConnectWithRetry(int port)
        {
            int waited = 0;
            while (waited < TimeoutMs)
            {
                try
                {
                    return new TcpClient("127.0.0.1", port);
                }
                catch (SocketException)
                {
                    Thread.Sleep(25);
                    waited += 25;
                }
            }
            Assert.Fail($"could not connect to the shell session on port {port}");
            return null;
        }

        /// <summary>Read and discard whatever arrives within the given window.</summary>
        /// <param name="stream">Connected stream.</param>
        /// <param name="ms">How long to drain for.</param>
        private static void DrainFor(NetworkStream stream, int ms)
        {
            int waited = 0;
            byte[] buf = new byte[512];
            while (waited < ms)
            {
                if (stream.DataAvailable)
                {
                    stream.Read(buf, 0, buf.Length);
                }
                else
                {
                    Thread.Sleep(25);
                    waited += 25;
                }
            }
        }

        /// <summary>Spin briefly until a condition holds, so tests do not race the session thread.</summary>
        /// <param name="condition">Condition to await.</param>
        private static void SpinUntil(System.Func<bool> condition)
        {
            int waited = 0;
            while (!condition() && waited < TimeoutMs)
            {
                Thread.Sleep(10);
                waited += 10;
            }
        }
    }
}
