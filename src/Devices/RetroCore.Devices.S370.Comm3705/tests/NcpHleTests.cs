//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Scheduling;
using RetroCore.SystemBus;
using NUnit.Framework;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Comm3705.NcpHle;
using RetroCore.Devices.S370.CommLines;
using RetroCore.Devices.S370.Display3270;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Devices.S370.Comm3705.Tests
{
    /// <summary>
    /// The high-level emulation of NCP through the real channel subsystem: its channel commands
    /// and the SNA answers of its NCPs and of the switched 3274 behind them (GA27-3136-5 for the
    /// formats; README of this package for what the emulation chooses).
    /// </summary>
    [TestFixture]
    public class NcpHleTests
    {
        private const byte CE = 0x08;
        private const byte DE = 0x04;
        private const byte UC = 0x02;
        private const byte UE = 0x01;
        private const byte SM = 0x40;
        private const byte Attention = 0x80;

        // Subarea 7 and 8 with MAXSUBA 31: the subarea is the top 5 bits, so 7 is X'3800'.
        private const ushort LocalNcp = 0x3800;
        private const ushort RemoteNcp = 0x4000;
        private const ushort Sscp = 0x0801;
        private const ushort SwitchedLink = 0x4001;
        private const ushort ClusterPu = 0x4010;
        private const ushort FirstLu = 0x4011;

        [Test]
        public void NoOperation_EndsAtOnce_WithChannelEndAndDeviceEnd()
        {
            Rig rig = new Rig();
            Assert.That(rig.Start(0x03, 0x2000, 0x20, 1), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE));
        }

        [Test]
        public void UnknownCommand_UnitCheck_AndSenseIsCommandReject()
        {
            Rig rig = new Rig();
            Assert.That(rig.Start(0x0C, 0x2000, 0x20, 1), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE | UC));
            ulong csw = rig.Run(0x04, 0x2000, 0x20, 1);
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(rig.Memory[0x2000], Is.EqualTo(NcpHleController.SenseCommandReject));
        }

        [Test]
        public void WriteIpl_TakesEveryByte_AndEndsWithChannelEndAndDeviceEnd()
        {
            Rig rig = new Rig();
            ulong csw = rig.Run(0x05, 0x2000, 0x00, 300);
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE));
            Assert.That(Rig.Residual(csw), Is.EqualTo(0));
            Assert.That(rig.Hle.IplBytes, Is.EqualTo(300));
        }

        [TestCase(0x93)]
        [TestCase(0x31)]
        [TestCase(0x51)]
        [TestCase(0x32)]
        [TestCase(0x52)]
        public void NcpCommands_EndAtOnce_AndMoveNoData(int command)
        {
            Rig rig = new Rig();
            Assert.That(rig.Start((byte)command, 0x2000, 0x20, 1), Is.EqualTo(1));
            Assert.That(rig.CswUnit, Is.EqualTo(CE | DE));
        }

        [Test]
        public void Read_WithNothingWaiting_UnitException_NoData()
        {
            Rig rig = new Rig();
            ulong csw = rig.Run(0x02, 0x3000, 0x20, 500);
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE | UE));
            Assert.That(Rig.Residual(csw), Is.EqualTo(500));
        }

        [Test]
        public void ActpuToTheLocalNcp_Attention_ThenReadGivesThePadAndTheResponseWithTheName()
        {
            Rig rig = new Rig();
            ulong csw = rig.WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);

            // Status modifier on the Write: a PIU waits, so VTAM's write program skips its NOP and
            // goes on to read (STATMOD=YES, GC30-3008-5 page 3-21).
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE | SM));
            Assert.That(rig.AttentionCame(), Is.True, "Attention when the response waits");
            byte[] piu = rig.ReadPiu();

            // FID1, DAF the SSCP, OAF the NCP, the same sequence number, DCF 3 + 10.
            Assert.That(piu[0] & 0xF0, Is.EqualTo(0x10));
            Assert.That((piu[2] << 8) | piu[3], Is.EqualTo(Sscp));
            Assert.That((piu[4] << 8) | piu[5], Is.EqualTo(LocalNcp));
            Assert.That((piu[6] << 8) | piu[7], Is.EqualTo(1));
            Assert.That((piu[8] << 8) | piu[9], Is.EqualTo(13));

            // RH: response, SC, FI, only in chain; DR1 kept. RU: X'11', X'02', "N07     " in EBCDIC.
            Assert.That(piu[10], Is.EqualTo(0xEB));
            Assert.That(piu[11], Is.EqualTo(0x80));
            Assert.That(piu[13], Is.EqualTo(0x11));
            Assert.That(piu[14], Is.EqualTo(0x02));
            Assert.That(piu.AsSpan(15, 8).ToArray(), Is.EqualTo(new byte[] { 0xD5, 0xF0, 0xF7, 0x40, 0x40, 0x40, 0x40, 0x40 }));
            Assert.That(rig.Hle.Network.LocalActive, Is.True);
        }

        [Test]
        public void Write_WithAPiuWaiting_StatusModifier_WithoutOne_None()
        {
            // STATMOD=YES (GC30-3008-5 page 3-21): status modifier on the Write when a PIU waits,
            // so the host's write program skips its NOP and goes on to read.
            Rig rig = new Rig();
            ulong csw = rig.WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE | SM), "the response to ACTPU waits");
            rig.AttentionCame();
            rig.ReadPiu();

            // A response with exception response asked for: nothing comes back, nothing waits.
            csw = rig.WritePiu(LocalNcp, Sscp, 2, 0x6B, 0x90, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            Assert.That(Rig.Unit(csw) & SM, Is.EqualTo(0), "nothing waits");
        }

        [Test]
        public void Read_ThatEmptiesTheQueue_UnitException_OtherwiseNot()
        {
            Rig rig = new Rig();
            rig.WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.WritePiu(RemoteNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.AttentionCame();
            ulong first = rig.Run(0x02, 0x3000, 0x20, 500);
            Assert.That(Rig.Unit(first), Is.EqualTo(CE | DE), "another PIU waits: no unit exception");
            ulong second = rig.Run(0x02, 0x3000, 0x20, 500);
            Assert.That(Rig.Unit(second), Is.EqualTo(CE | DE | UE), "the queue is now empty");
        }

        [Test]
        public void Read_PadByteZero_IsThePadLength()
        {
            Rig rig = new Rig();
            rig.WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.AttentionCame();
            rig.Memory[0x3000] = 0xEE;
            rig.Run(0x02, 0x3000, 0x20, 500);
            Assert.That(rig.Memory[0x3000], Is.EqualTo(28));
        }

        [Test]
        public void StartDataTraffic_ToAnActiveNcp_PositiveResponse()
        {
            // VTAM sends SDT on its session with each NCP after ACTPU; a negative answer stops it
            // (IST606I in a TK5 run).
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.WritePiu(LocalNcp, Sscp, 2, 0x6B, 0x80, 0x00, 0xA0);
            byte[] response = rig.ReadPiu();
            Assert.That(response[10] & 0x84, Is.EqualTo(0x80), "a response, no sense");
            Assert.That(response[11] & 0x10, Is.EqualTo(0), "positive");
            Assert.That(response[13], Is.EqualTo(0xA0));
        }

        [Test]
        public void AnotherSessionControlRequest_NegativeResponse_FunctionNotSupported()
        {
            // CLEAR (X'A1') on the SSCP-PU session of an NCP is not built: X'1003', not a quiet yes.
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.WritePiu(LocalNcp, Sscp, 2, 0x6B, 0x80, 0x00, 0xA1);
            byte[] response = rig.ReadPiu();
            Assert.That(response[10] & 0x84, Is.EqualTo(0x84), "a response with sense");
            Assert.That(response[11] & 0x10, Is.EqualTo(0x10), "negative");
            Assert.That((response[13] << 8) | response[14], Is.EqualTo(0x1003));
        }

        [Test]
        public void Read_GivesTheBufferPadFirst()
        {
            Rig rig = new Rig();
            rig.WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.AttentionCame();
            for (int i = 0; i < 64; i++) rig.Memory[0x3000 + i] = 0xEE;
            ulong csw = rig.Run(0x02, 0x3000, 0x20, 500);
            // Unit exception: this read emptied the queue, which ends VTAM's chain of reads.
            Assert.That(Rig.Unit(csw), Is.EqualTo(CE | DE | UE));
            Assert.That(Rig.Residual(csw), Is.EqualTo(500 - 28 - 23));

            // Pad byte 0 holds the pad length; the rest of the pad is zeros.
            Assert.That(rig.Memory[0x3000], Is.EqualTo(28), "pad byte 0, the pad length");
            for (int i = 1; i < 28; i++) Assert.That(rig.Memory[0x3000 + i], Is.EqualTo(0), "pad byte " + i);
            Assert.That(rig.Memory[0x3000 + 28], Is.EqualTo(0x1C));
        }

        [Test]
        public void RequestBeforeActpu_NegativeResponse_PuNotActive()
        {
            Rig rig = new Rig();
            rig.WritePiu(LocalNcp, Sscp, 1, 0x0B, 0x80, 0x00, 0x01, 0x02, 0x0A, 0x38, 0x01);
            rig.AttentionCame();
            byte[] piu = rig.ReadPiu();
            Assert.That(piu[10] & 0x84, Is.EqualTo(0x84), "a response with sense data");
            Assert.That(piu.AsSpan(13, 4).ToArray(), Is.EqualTo(new byte[] { 0x80, 0x08, 0x00, 0x00 }));
            Assert.That(piu.AsSpan(17, 3).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x0A }));
        }

        [Test]
        public void RequestForAnotherSubarea_NegativeResponse_UnrecognizedDestination()
        {
            Rig rig = new Rig();
            rig.WritePiu(0x6000, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.AttentionCame();
            byte[] piu = rig.ReadPiu();
            Assert.That(piu.AsSpan(13, 4).ToArray(), Is.EqualTo(new byte[] { 0x80, 0x04, 0x00, 0x00 }));
        }

        [Test]
        public void UnknownNsRequest_NegativeResponse_FunctionNotSupported()
        {
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.WritePiu(LocalNcp, Sscp, 2, 0x0B, 0x80, 0x00, 0x01, 0x02, 0x77, 0x38, 0x01);
            rig.AttentionCame();
            byte[] piu = rig.ReadPiu();
            Assert.That(piu.AsSpan(13, 4).ToArray(), Is.EqualTo(new byte[] { 0x10, 0x03, 0x00, 0x00 }));
            Assert.That(rig.Hle.Network.LastProblem, Does.Contain("X'010277'"));
        }

        [Test]
        public void ExceptionResponseOnly_PositiveAnswerSendsNothing()
        {
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.WritePiu(LocalNcp, Sscp, 3, 0x0B, 0x90, 0x00, 0x01, 0x02, 0x0A, 0x38, 0x01);
            Assert.That(rig.Hle.Network.Waiting, Is.EqualTo(0));
        }

        [Test]
        public void ActlinkAndConnectIn_ThenADisplayIsSwitchedOn_RequestContactWithTheXid()
        {
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.Ns(RemoteNcp, 0x16, SwitchedLink, 0x00);
            rig.Hle.Network.Cluster.Units[0].StationConnected(new Screen());
            byte[] piu = rig.PassAndRead();

            // REQCONT from the remote NCP to its SSCP: X'010284', the link, then the 3274's XID
            // information field: X'02', X'00', block X'017' and IDNUM 00017.
            Assert.That((piu[2] << 8) | piu[3], Is.EqualTo(Sscp));
            Assert.That((piu[4] << 8) | piu[5], Is.EqualTo(RemoteNcp));
            Assert.That(piu.AsSpan(13).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x84, 0x40, 0x01, 0x02, 0x00, 0x01, 0x70, 0x00, 0x17 }));
        }

        [Test]
        public void ADisplayWithNoLinkAcceptingCalls_DoesNotDialIn()
        {
            Rig rig = new Rig();
            rig.ActivateBoth();
            rig.Hle.Network.Cluster.Units[0].StationConnected(new Screen());
            rig.Tick(NcpHleController.PollNanoseconds);
            Assert.That(rig.Hle.Network.Waiting, Is.EqualTo(0));
        }

        [Test]
        public void DialledIn_ContactAnaActpuActlu_GoToThe3274AndItsAnswersComeBackAsFid1()
        {
            Rig rig = new Rig();
            rig.DialIn();

            // ACTPU to the 3274's PU: the 3274 answers (GA23-0061-2 page 5-7); FID1 back, OAF the PU.
            rig.WritePiu(ClusterPu, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x01, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            byte[] piu = rig.PassAndRead();
            Assert.That(piu[0] & 0xF0, Is.EqualTo(0x10));
            Assert.That((piu[2] << 8) | piu[3], Is.EqualTo(Sscp));
            Assert.That((piu[4] << 8) | piu[5], Is.EqualTo(ClusterPu));
            Assert.That(piu[13], Is.EqualTo(0x11));
            Assert.That(rig.Hle.Network.Cluster.PhysicalUnitActive, Is.True);

            // ACTLU to the first LU network address of the ANA: local address 2 of the 3274.
            rig.WritePiu(FirstLu, Sscp, 1, 0x6B, 0x80, 0x00, 0x0D, 0x01, 0x01);
            piu = rig.PassAndRead();
            Assert.That((piu[4] << 8) | piu[5], Is.EqualTo(FirstLu));
            Assert.That(piu[13], Is.EqualTo(0x0D));
            Assert.That(rig.Hle.Network.Cluster.Units[0].Active, Is.True);
        }

        [Test]
        public void SscpData_ReachesTheDisplay()
        {
            Rig rig = new Rig();
            Screen screen = rig.DialIn();
            rig.WritePiu(ClusterPu, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x01, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
            rig.PassAndRead();
            rig.WritePiu(FirstLu, Sscp, 1, 0x6B, 0x80, 0x00, 0x0D, 0x01, 0x01);
            rig.PassAndRead();

            // SSCP-LU data "HI" (EBCDIC C8 C9), FMD, DR1: the display shows it, the response comes back.
            int before = screen.Records.Count;
            rig.WritePiu(FirstLu, Sscp, 2, 0x03, 0x80, 0x00, 0xC8, 0xC9);
            byte[] piu = rig.PassAndRead();
            Assert.That(piu[10] & 0x84, Is.EqualTo(0x80), "positive response");
            Assert.That(screen.Records.Count, Is.GreaterThan(before), "the screen was sent to the client");
            Assert.That(rig.Hle.Network.Cluster.Units[0].Screen.GetByte(0), Is.EqualTo(0xC8));
        }

        [Test]
        public void ContactOfAStationNobodyIsOn_ContactedWithError()
        {
            Rig rig = new Rig();
            rig.ActivateBoth();

            // CONTACT on the local NCP of an address in the remote NCP's subarea: the remote NCP's
            // link station, which answers (CONTACTED status 01). A station in the local subarea
            // (a leased station of the host's definition) has nobody on it: status 03.
            rig.Ns(LocalNcp, 0x01, RemoteNcp, 0x00);
            byte[] first = rig.ReadPiu();
            Assert.That(first.AsSpan(13).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x80, 0x40, 0x00, 0x01 }));
            rig.Ns(LocalNcp, 0x01, 0x380A, 0x00);
            byte[] second = rig.ReadPiu();
            Assert.That(second.AsSpan(13).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x80, 0x38, 0x0A, 0x03 }));
        }

        [Test]
        public void LastDisplayGoes_Inoperative()
        {
            Rig rig = new Rig();
            Screen screen = rig.DialIn();
            rig.Hle.Network.Cluster.Units[0].StationDisconnected(screen);
            byte[] piu = rig.PassAndRead();
            Assert.That(piu.AsSpan(13).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x81, 0x40, 0x10, 0x01 }));
        }

        /// <summary>A TN3270 client as the 3274 unit sees it: it keeps every record.</summary>
        private sealed class Screen : IDisplayStationLink
        {
            public List<byte[]> Records { get; } = new List<byte[]>();

            public void SendRecord(ReadOnlySpan<byte> record) => Records.Add(record.ToArray());
        }

        /// <summary>A host with the real channel subsystem and an emulated 3705 at 660: N07 in subarea 7, N08 in 8.</summary>
        private sealed class Rig
        {
            public const ushort Address = 0x660;

            public Rig()
            {
                Memory = new byte[256 * 1024];
                SystemBusType bus = new MachineBuilder().Memory().Ram(0, (uint)Memory.Length - 1, Memory, "main storage").Build();
                S370Cpu cpu = new S370Cpu(bus, S370Model.System370, (uint)Memory.Length);
                Channels = new S370ChannelSubsystem(bus, cpu);
                Channels.InstallChannel(6, S370ChannelType.BlockMultiplexer);
                Hle = new NcpHleController(new NcpHleSettings { LocalName = "N07", RemoteName = "N08", LocalSubarea = 7, RemoteSubarea = 8, TerminalId = 0x17, Units = 2 });
                Channels.Attach(Address, Hle);
            }

            public byte[] Memory { get; }

            public S370ChannelSubsystem Channels { get; }

            public NcpHleController Hle { get; }

            public long Now { get; private set; }

            public byte CswUnit => Memory[68];

            public static byte Unit(ulong csw) => (byte)(csw >> 24);

            public static int Residual(ulong csw) => (int)(csw & 0xFFFF);

            public void Tick(long nanoseconds = 10_000)
            {
                Now += nanoseconds;
                SchedulerTick tick = new SchedulerTick(Now, 0);
                Hle.Clock(tick);
                Channels.Clock(tick);
            }

            /// <summary>One CCW at 100, START I/O.</summary>
            public int Start(byte command, uint data, byte flags, ushort count)
            {
                Put32(0x100, ((uint)command << 24) | data);
                Put32(0x104, ((uint)flags << 24) | count);
                Put32(72, 0x100);
                return Channels.StartIo(Address, false);
            }

            /// <summary>One CCW to its end: the CSW of its interruption.</summary>
            public ulong Run(byte command, uint data, byte flags, ushort count)
            {
                int cc = Start(command, data, flags, count);
                if (cc == 1) return ((ulong)Memory[68] << 24) | ((ulong)Memory[70] << 8) | Memory[71];
                Assert.That(cc, Is.EqualTo(0), "START I/O");
                for (int i = 0; i < 2000; i++)
                {
                    if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort a, out ulong csw) && a == Address) return csw;
                    Tick();
                }

                throw new TimeoutException("no interruption");
            }

            /// <summary>Tick until an interruption: whether it is Attention alone.</summary>
            public bool AttentionCame()
            {
                for (int i = 0; i < 2000; i++)
                {
                    if (Channels.TryTakeInterruption(0xFFFFFFFFu, out ushort a, out ulong csw) && a == Address) return Unit(csw) == Attention;
                    Tick();
                }

                return false;
            }

            /// <summary>Write one FID1 PIU: TH, then RH and unit given as bytes.</summary>
            public ulong WritePiu(ushort daf, ushort oaf, ushort snf, params byte[] rhAndRu)
            {
                int at = 0x1000;
                Memory[at] = 0x1C;
                Memory[at + 1] = 0;
                Put16(at + 2, daf);
                Put16(at + 4, oaf);
                Put16(at + 6, snf);
                Put16(at + 8, (ushort)rhAndRu.Length);
                rhAndRu.CopyTo(Memory, at + 10);
                return Run(0x01, 0x1000, 0x00, (ushort)(10 + rhAndRu.Length));
            }

            /// <summary>An NS(c) request with a definite response to an NCP; its response is read.</summary>
            public void Ns(ushort ncp, byte code, ushort target, byte more)
            {
                WritePiu(ncp, Sscp, 9, 0x0B, 0x80, 0x00, 0x01, 0x02, code, (byte)(target >> 8), (byte)target, more);
                byte[] response = ReadPiu();
                Assert.That(response[10] & 0x84, Is.EqualTo(0x80), "positive response to X'0102" + code.ToString("X2") + "'");
            }

            /// <summary>Read the next PIU (without the pad).</summary>
            public byte[] ReadPiu()
            {
                ulong csw = Run(0x02, 0x3000, 0x20, 1000);
                // Unit exception may come with the data (the queue is now empty); a PIU came when
                // more than the pad moved.
                int moved = 1000 - Residual(csw) - 28;
                Assert.That(moved, Is.GreaterThan(0), "a PIU was waiting");
                byte[] piu = new byte[moved];
                Array.Copy(Memory, 0x3000 + 28, piu, 0, moved);
                return piu;
            }

            /// <summary>Let the boundary function pass once, then read the next PIU.</summary>
            public byte[] PassAndRead()
            {
                Tick(NcpHleController.PollNanoseconds);
                Assert.That(AttentionCame(), Is.True, "Attention for what waits");
                return ReadPiu();
            }

            /// <summary>ACTPU to both NCPs, their responses read.</summary>
            public void ActivateBoth()
            {
                WritePiu(LocalNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
                ReadPiu();
                WritePiu(RemoteNcp, Sscp, 1, 0x6B, 0x80, 0x00, 0x11, 0x02, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01);
                ReadPiu();
            }

            /// <summary>Both NCPs active, the switched link accepting calls, a display on, REQCONT, ANA, CONTACT and CONTACTED.</summary>
            public Screen DialIn()
            {
                ActivateBoth();
                Ns(RemoteNcp, 0x16, SwitchedLink, 0x00);
                Screen screen = new Screen();
                Hle.Network.Cluster.Units[0].StationConnected(screen);
                byte[] reqcont = PassAndRead();
                Assert.That(reqcont[15], Is.EqualTo(0x84), "REQCONT");
                WritePiu(RemoteNcp, Sscp, 10, 0x0B, 0x80, 0x00, 0x01, 0x02, 0x19, (byte)(ClusterPu >> 8), (byte)(ClusterPu & 0xFF), 0x02, 0x80,
                    (byte)(FirstLu >> 8), (byte)(FirstLu & 0xFF), (byte)((FirstLu + 1) >> 8), (byte)((FirstLu + 1) & 0xFF));
                ReadPiu();
                Ns(RemoteNcp, 0x01, ClusterPu, 0x00);
                byte[] contacted = ReadPiu();
                Assert.That(contacted.AsSpan(13).ToArray(), Is.EqualTo(new byte[] { 0x01, 0x02, 0x80, (byte)(ClusterPu >> 8), (byte)(ClusterPu & 0xFF), 0x01 }));
                return screen;
            }

            private void Put16(int at, ushort v)
            {
                Memory[at] = (byte)(v >> 8);
                Memory[at + 1] = (byte)v;
            }

            private void Put32(int at, uint v)
            {
                Put16(at, (ushort)(v >> 16));
                Put16(at + 2, (ushort)v);
            }
        }
    }
}
