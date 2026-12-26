//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using RetroCore.CPU.MC6809;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Expansion;
using NUnit.Framework;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// The Becker port at $FF49/$FF4A on the Dragon 32 and the Dragon 64, driven by 6809 code running on the machine:
    /// the guest sends a byte, waits on the status bit the way NitrOS-9's dwread_becker.asm does, and stores the
    /// server's answer.
    /// </summary>
    [TestFixture]
    [Category("Dragon32")]
    [Category("Dragon64")]
    public class DragonBeckerPortTests
    {
        /// <summary>
        /// Every test here builds a Dragon, which holds no ROM bytes of its own: fail them with the
        /// standard text when a ROM file they need is not installed.
        /// </summary>
        [OneTimeSetUp]
        public void RequireRoms()
        {
            RetroCore.Testing.TestRoms.Require(typeof(Dragon32Machine));
            RetroCore.Testing.TestRoms.Require(typeof(Dragon64Machine));
        }

        // The machine's ConfigureFromArgs, so one guest run serves both Dragons.
        private delegate void ConfigureHandler(string[] args);

        private const ushort ProgramAddress = 0x4000;
        private const ushort ResultAddress = 0x4080;

        //   4000  1A 50        ORCC #$50      no interrupts while the test program runs
        //   4002  86 D2        LDA  #$D2
        //   4004  B7 FF 4A     STA  $FF4A     send one byte to the server
        //   4007  F6 FF 49     LDB  $FF49     wait for status bit 1 ...
        //   400A  C5 02        BITB #$02
        //   400C  27 F9        BEQ  $4007
        //   400E  B6 FF 4A     LDA  $FF4A     ... then read the byte
        //   4011  B7 40 80     STA  $4080
        //   4014  20 FE        BRA  *
        private static readonly byte[] Program =
        {
            0x1A, 0x50,
            0x86, 0xD2,
            0xB7, 0xFF, 0x4A,
            0xF6, 0xFF, 0x49,
            0xC5, 0x02,
            0x27, 0xF9,
            0xB6, 0xFF, 0x4A,
            0xB7, 0x40, 0x80,
            0x20, 0xFE,
        };

        [Test]
        public void Dragon64_GuestCode_SendsAndReceivesThroughFF49AndFF4A()
        {
            Dragon64Machine machine = new Dragon64Machine();
            RunGuest(machine, machine.Cpu6809, machine.Becker, machine.ConfigureFromArgs);
        }

        [Test]
        public void Dragon32_GuestCode_SendsAndReceivesThroughFF49AndFF4A()
        {
            Dragon32Machine machine = new Dragon32Machine();
            RunGuest(machine, machine.Cpu6809, machine.Becker, machine.ConfigureFromArgs);
        }

        private static void RunGuest(MachineBase machine, CpuMC6809 cpu, BeckerPort becker, ConfigureHandler configure)
        {
            using TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                Assert.That(becker.IsEnabled, Is.False, "the port is off until the option is given");
                configure(new[] { "--becker=127.0.0.1:" + port });
                Assert.That(becker.IsConnected, Is.True);
                using Socket server = listener.AcceptSocket();
                server.ReceiveTimeout = 2000;

                for (int i = 0; i < Program.Length; i++)
                {
                    machine.Bus.WriteMemory((uint)(ProgramAddress + i), Program[i]);
                }

                machine.Bus.WriteMemory(ResultAddress, 0x00);
                cpu.Registers.PC = ProgramAddress;

                // Run until the guest has sent its byte and is waiting on the status bit.
                machine.Run(200);
                byte[] request = new byte[1];
                Assert.That(server.Receive(request), Is.EqualTo(1));
                Assert.That(request[0], Is.EqualTo(0xD2), "the guest's STA $FF4A should reach the server");

                uint pc = cpu.Registers.PC;
                Assert.That(pc, Is.InRange(0x4007u, 0x400Du), "the guest should be in its status wait loop");
                Assert.That(machine.Bus.ReadMemory(ResultAddress), Is.EqualTo(0x00));

                server.Send(new byte[] { 0x5C });
                Stopwatch sw = Stopwatch.StartNew();
                while (machine.Bus.ReadMemory(ResultAddress) != 0x5C && sw.ElapsedMilliseconds < 2000)
                {
                    machine.Run(100);
                }

                Assert.That(machine.Bus.ReadMemory(ResultAddress), Is.EqualTo(0x5C), "the guest should read the server's byte from $FF4A");
                Assert.That(cpu.Registers.PC, Is.EqualTo(0x4014u));
            }
            finally
            {
                becker.Disconnect();
            }
        }
    }
}
