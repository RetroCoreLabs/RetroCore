//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace RetroCore.Machines.Coco.Tests
{
    /// <summary>
    /// The Becker port at $FF41/$FF42 on the CoCo 1 and the CoCo 2, driven by 6809 code running on the machine: the
    /// guest sends a byte, waits on the status bit the way NitrOS-9's dwread_becker.asm does, and stores the server's
    /// answer.
    /// </summary>
    /// <remarks>
    /// No ROM is needed: the program is written into RAM and the PC is set to it. The program sits at $1000, inside the
    /// 16 KB of the CoCo 1.
    /// </remarks>
    [TestFixture]
    [Category("Coco")]
    [Category("Becker")]
    public class Coco12BeckerPortTests
    {
        private const ushort ProgramAddress = 0x1000;
        private const ushort ResultAddress = 0x1080;

        //   1000  1A 50        ORCC #$50      no interrupts while the test program runs
        //   1002  86 D2        LDA  #$D2
        //   1004  B7 FF 42     STA  $FF42     send one byte to the server
        //   1007  F6 FF 41     LDB  $FF41     wait for status bit 1 ...
        //   100A  C5 02        BITB #$02
        //   100C  27 F9        BEQ  $1007
        //   100E  B6 FF 42     LDA  $FF42     ... then read the byte
        //   1011  B7 10 80     STA  $1080
        //   1014  20 FE        BRA  *
        private static readonly byte[] Program =
        {
            0x1A, 0x50,
            0x86, 0xD2,
            0xB7, 0xFF, 0x42,
            0xF6, 0xFF, 0x41,
            0xC5, 0x02,
            0x27, 0xF9,
            0xB6, 0xFF, 0x42,
            0xB7, 0x10, 0x80,
            0x20, 0xFE,
        };

        [Test]
        public void Coco1_GuestCode_SendsAndReceivesThroughFF41AndFF42()
        {
            RunGuest(new Coco1Machine());
        }

        [Test]
        public void Coco2_GuestCode_SendsAndReceivesThroughFF41AndFF42()
        {
            RunGuest(new Coco2Machine());
        }

        private static void RunGuest(Coco12MachineBase machine)
        {
            using TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;

            try
            {
                Assert.That(machine.Becker.IsEnabled, Is.False, "the port is off until the option is given");
                machine.ConfigureFromArgs(new[] { "--becker=127.0.0.1:" + port });
                Assert.That(machine.Becker.IsConnected, Is.True);
                using Socket server = listener.AcceptSocket();
                server.ReceiveTimeout = 2000;

                for (int i = 0; i < Program.Length; i++)
                {
                    machine.Bus.WriteMemory((uint)(ProgramAddress + i), Program[i]);
                }

                machine.Bus.WriteMemory(ResultAddress, 0x00);
                machine.Cpu6809.Registers.PC = ProgramAddress;

                // Run until the guest has sent its byte and is waiting on the status bit.
                machine.Run(200);
                byte[] request = new byte[1];
                Assert.That(server.Receive(request), Is.EqualTo(1));
                Assert.That(request[0], Is.EqualTo(0xD2), "the guest's STA $FF42 should reach the server");

                uint pc = machine.Cpu6809.Registers.PC;
                Assert.That(pc, Is.InRange(0x1007u, 0x100Du), "the guest should be in its status wait loop");
                Assert.That(machine.Bus.ReadMemory(ResultAddress), Is.EqualTo(0x00));

                server.Send(new byte[] { 0x5C });
                Stopwatch sw = Stopwatch.StartNew();
                while (machine.Bus.ReadMemory(ResultAddress) != 0x5C && sw.ElapsedMilliseconds < 2000)
                {
                    machine.Run(100);
                }

                Assert.That(machine.Bus.ReadMemory(ResultAddress), Is.EqualTo(0x5C), "the guest should read the server's byte from $FF42");
                Assert.That(machine.Cpu6809.Registers.PC, Is.EqualTo(0x1014u));
            }
            finally
            {
                machine.Becker.Disconnect();
            }
        }
    }
}
