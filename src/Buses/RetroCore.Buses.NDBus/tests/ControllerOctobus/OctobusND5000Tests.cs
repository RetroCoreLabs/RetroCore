//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using OctobusCommandCode = RetroCore.Buses.NDBus.NDBusOctobus.OctobusCommandCode;
using OctobusKickNumber = RetroCore.Buses.NDBus.NDBusOctobus.OctobusKickNumber;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    /// <summary>
    /// Comprehensive tests for the octobus fabric, the ND-5000 access-module
    /// station (OctobusND5000Station) and the full ND-100 &lt;-&gt; ND-5000 path
    /// through NDBusOctobus.
    ///
    /// Protocol references (all NPL/manual-verified, see the driver comments):
    /// - ND-05.020.01 EN "ND-5000 Hardware Description" ch. 5 + Appendix 2
    /// - PH-P2-OPPSTART.NPL CH5CPUPRESENT / OCSTART
    /// - MP-P2-N500.NPL XKICK500 / XRS5CPU / 5OMBREAD
    /// - MICRO-5800-B30 microcode (ACCP_READ/ACCP_WRITE/TRAP_OMESS)
    ///
    /// Frame format used throughout (software format, ND-05.020.01 App. 2 §2.5):
    ///   bit 15 = C, bit 14 = B, bits 13-8 = dest/source station,
    ///   bit 7 = E, bit 6 = K, bit 5 = M, bit 4 = S, bits 3-0 = number/data
    /// </summary>
    [TestFixture]
    public class OctobusND5000Tests
    {
        #region Frame constants

        private const ushort C = 0x8000;   // Control bit (CBIT, bit 15)
        private const ushort B = 0x4000;   // Broadcast bit (bit 14)
        private const ushort E = 0x0080;   // Emergency bit (EBIT, bit 7)
        private const ushort K = 0x0040;   // Kick bit (bit 6)
        private const ushort M = 0x0020;   // Multibyte bit (bit 5)
        private const ushort S = 0x0010;   // Start bit (bit 4)

        /// <summary>ND-5000 CPU station 70 octal = 56 decimal</summary>
        private const byte Samson = OctobusND5000Station.DefaultStationNumber;

        /// <summary>Build a frame with the destination in bits 13-8</summary>
        private static ushort Frame(ushort flags, byte station, byte info)
        {
            return (ushort)(flags | ((station & 0x3F) << 8) | info);
        }

        #endregion

        #region Mock CPU

        /// <summary>
        /// Minimal IND500Cpu implementation for octobus tests.
        /// WriteTag is the CPU -> station path (emulator convention:
        /// the payload is the word the microcode writes to AIB).
        /// </summary>
        private sealed class MockND500Cpu : IND500Cpu
        {
            public int ResetCount;

            public RegistersBase CpuRegisters => null!;

            public event Action<ushort>? TagWritten;

            public void Reset()
            {
                ResetCount++;
            }

            public uint ReadRegister(IND500Cpu.ND500Register register) => 0;

            public void WriteRegister(IND500Cpu.ND500Register register, uint value)
            {
            }

            public void WriteTag(ushort tagValue)
            {
                TagWritten?.Invoke(tagValue);
            }

            public void SetMpmMemory(RAM mpmMemory, uint mpmSize)
            {
            }

            public byte ReadMpmByte(uint offset) => 0;

            public void WriteMpmByte(uint offset, byte value)
            {
            }

            public uint ReadMpmWord32(uint offset) => 0;

            public void WriteMpmWord32(uint offset, uint value)
            {
            }
        }

        #endregion

        #region Setup

        [SetUp]
        public void Setup()
        {
            Numeric.currentNumericPresentation = Numeric.NumericPresentation.Octal;
            Logger.SetLogLevel(Logger.LogLevel.Error);
            Logger.SetDestination(Logger.LogDestination.Console);
        }

        #endregion

        #region Station type enum (octal fix)

        [Test]
        public void StationType_ValuesAreDecimalEquivalentsOfOctal()
        {
            // Station table in ND-05.020.01 page 329 is OCTAL.
            // ND-5000 CPUs: 70-76 octal = 56-62 decimal. 70 decimal would not
            // even fit the 6-bit wire field (max 63) - that was the old bug.
            Assert.That((int)OctobusStationType.ND120_CPU, Is.EqualTo(1));
            Assert.That((int)OctobusStationType.SCSI, Is.EqualTo(8));            // 10 octal
            Assert.That((int)OctobusStationType.MatraVME, Is.EqualTo(12));       // 14 octal
            Assert.That((int)OctobusStationType.MultifunctionComm, Is.EqualTo(14)); // 16 octal
            Assert.That((int)OctobusStationType.Hyperchannel, Is.EqualTo(16));   // 20 octal
            Assert.That((int)OctobusStationType.FDDI, Is.EqualTo(17));           // 21 octal
            Assert.That((int)OctobusStationType.FPS5000, Is.EqualTo(20));        // 24 octal
            Assert.That((int)OctobusStationType.GraphicController, Is.EqualTo(24)); // 30 octal
            Assert.That((int)OctobusStationType.ND5000_CPU, Is.EqualTo(56));     // 70 octal
            Assert.That((int)OctobusStationType.ND5000_CPU, Is.LessThanOrEqualTo(63),
                "Station numbers must fit the 6-bit wire field");
        }

        [Test]
        public void CommandCodes_MatchNplSymbols()
        {
            // CM* values from N5000-SYMBOLS.SYMB.TXT (octal in source)
            Assert.That((byte)OctobusCommandCode.MasterClear, Is.EqualTo(0x21), "CMMAC = 041B");
            Assert.That((byte)OctobusCommandCode.ContinueAccp, Is.EqualTo(0x22), "CMACO = 042B");
            Assert.That((byte)OctobusCommandCode.CpuReset, Is.EqualTo(0x39), "CMCPU = 071B");
            Assert.That((byte)OctobusCommandCode.EnableKick, Is.EqualTo(0x31), "CMENK = 061B");

            // Cross-check with the hardware manual emergency codes:
            // EBIT | CMMAC = 241B (master clear), EBIT | 044B = 244B (terminate)
            Assert.That((byte)(E | (byte)OctobusCommandCode.MasterClear), Is.EqualTo(0xA1), "241 octal");
            Assert.That((byte)(E | (byte)OctobusCommandCode.ContinueAccp), Is.EqualTo(0xA2), "242 octal");
            Assert.That((byte)(E | (byte)OctobusCommandCode.TerminateAccp), Is.EqualTo(0xA4), "244 octal");

            // Kick numbers: NPL symbols vs manual kick table vs microcode dispatch
            Assert.That((byte)OctobusKickNumber.N100Kick, Is.EqualTo(1));
            Assert.That((byte)OctobusKickNumber.ClearKick, Is.EqualTo(3));
            Assert.That((byte)OctobusKickNumber.IdleKick, Is.EqualTo(6));
        }

        #endregion

        #region ParseCommand (frame layout)

        [Test]
        public void ParseCommand_DecodesOnBusFrameFormat()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);

            // The four values from the old "trace" table, restored to their full
            // 16-bit frames (the trace dropped two trailing octal zeros):
            // 140400B = 0xC100: C=1, B=1, dest=1
            var r1 = octobus.ParseCommand(0xC100);
            Assert.That(r1.destination, Is.EqualTo(1));
            Assert.That(r1.controlFlag, Is.True);
            Assert.That(r1.broadcastFlag, Is.True);

            // 142400B = 0xC500: C=1, B=1, dest=5
            var r2 = octobus.ParseCommand(0xC500);
            Assert.That(r2.destination, Is.EqualTo(5));
            Assert.That(r2.controlFlag, Is.True);
            Assert.That(r2.broadcastFlag, Is.True);

            // 045000B = 0x4A00: C=0, B=1, dest=10
            var r3 = octobus.ParseCommand(0x4A00);
            Assert.That(r3.destination, Is.EqualTo(10));
            Assert.That(r3.controlFlag, Is.False);
            Assert.That(r3.broadcastFlag, Is.True);

            // 007400B = 0x0F00: C=0, B=0, dest=15
            var r4 = octobus.ParseCommand(0x0F00);
            Assert.That(r4.destination, Is.EqualTo(15));
            Assert.That(r4.controlFlag, Is.False);
            Assert.That(r4.broadcastFlag, Is.False);
        }

        [Test]
        public void ParseCommand_Cmmacle_FrameDecodesAsEmergency()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);

            // CH5CPUPRESENT frame: A SH 10(octal) BONE CBIT BONE EBIT \/ CMMACLE
            // for SAMSON station 70B = 56 decimal
            ushort frame = Frame(C | E, Samson, (byte)OctobusCommandCode.MasterClear);

            var r = octobus.ParseCommand(frame);
            Assert.That(r.destination, Is.EqualTo(Samson));
            Assert.That(r.controlFlag, Is.True);
            Assert.That(r.dataByte, Is.EqualTo(0xA1), "info byte = EBIT|CMMAC = 241 octal");
        }

        #endregion

        #region OctobusFabric

        [Test]
        public void Fabric_RejectsIllegalStationNumbers()
        {
            var fabric = new OctobusFabric();

            // Station 0 and 63 (77B) are illegal/reserved
            Assert.That(fabric.RegisterStation(new OctobusSimpleStation(0, OctobusStationType.Unknown)), Is.False);
            Assert.That(fabric.RegisterStation(new OctobusSimpleStation(63, OctobusStationType.Unknown)), Is.False);

            // Valid station registers fine
            Assert.That(fabric.RegisterStation(new OctobusSimpleStation(8, OctobusStationType.SCSI)), Is.True);

            // Duplicate registration at the same number is rejected
            Assert.That(fabric.RegisterStation(new OctobusSimpleStation(8, OctobusStationType.SCSI)), Is.False);

            Assert.That(fabric.StationCount, Is.EqualTo(1));
        }

        [Test]
        public void Fabric_UnicastDeliversWithSourceRewrite()
        {
            var fabric = new OctobusFabric();
            var samson = new OctobusND5000Station();
            samson.EnableKicks();
            fabric.RegisterStation(samson);

            // Send a kick from station 1 to the SAMSON station
            ushort frame = Frame(C | K, Samson, 5);
            fabric.SendFrame(1, frame);

            // The station must see the SOURCE (1) in bits 13-8, not the dest
            ushort aob = samson.MicroReadAob();
            Assert.That((aob >> 8) & 0x3F, Is.EqualTo(1),
                "Receive-format frame carries the source station in bits 13-8");
            Assert.That(aob & 0x3F, Is.EqualTo(5), "Kick number preserved");
        }

        [Test]
        public void Fabric_UnregisteredStation_TimesOut()
        {
            var fabric = new OctobusFabric();
            ushort[]? responses = fabric.SendFrame(1, Frame(C, 42, 0));
            Assert.That(responses, Is.Null, "No station = Ack 00 timeout = null");
        }

        [Test]
        public void Fabric_BroadcastSkipsSender()
        {
            var fabric = new OctobusFabric();
            var s10 = new OctobusSimpleStation(10, OctobusStationType.SCSI);
            var s11 = new OctobusSimpleStation(11, OctobusStationType.SCSI);
            fabric.RegisterStation(s10);
            fabric.RegisterStation(s11);

            // Broadcast ident-shaped frame from station 10: only station 11 answers
            ushort[]? responses = fabric.SendFrame(10, (ushort)(C | B));
            Assert.That(responses, Is.Not.Null);
            Assert.That(responses!.Length, Is.EqualTo(1), "Sender must not receive its own broadcast");
            Assert.That((responses[0] >> 8) & 0x3F, Is.EqualTo(11));
        }

        [Test]
        public void Fabric_GetRegisteredStations_AscendingOrder()
        {
            var fabric = new OctobusFabric();
            fabric.RegisterStation(new OctobusSimpleStation(20, OctobusStationType.FPS5000));
            fabric.RegisterStation(new OctobusSimpleStation(8, OctobusStationType.SCSI));
            fabric.RegisterStation(new OctobusSimpleStation(56, OctobusStationType.ND5000_CPU));

            List<byte> stations = fabric.GetRegisteredStations();
            Assert.That(stations.Count, Is.EqualTo(3));
            Assert.That(stations[0], Is.EqualTo(8));
            Assert.That(stations[1], Is.EqualTo(20));
            Assert.That(stations[2], Is.EqualTo(56));
        }

        #endregion

        #region ND-5000 station: emergencies

        [Test]
        public void Emergency_MasterClear_ResetsCpu()
        {
            var station = new OctobusND5000Station();
            var cpu = new MockND500Cpu();
            station.AttachCpu(cpu);

            bool masterCleared = false;
            station.MasterCleared += () => masterCleared = true;

            // CMMACLE frame as CH5CPUPRESENT sends it (241B info byte)
            station.HandleFrame(Frame(C | E, 1, (byte)(E | (byte)OctobusCommandCode.MasterClear)), 1);

            Assert.That(cpu.ResetCount, Is.EqualTo(1), "Master clear must reset the ND-5000 CPU");
            Assert.That(masterCleared, Is.True);
            Assert.That(station.KicksEnabled, Is.False, "Master clear puts ACCP back in test/init mode");
        }

        [Test]
        public void Emergency_TerminateAndContinue_ControlIdleLoop()
        {
            var station = new OctobusND5000Station();

            // 244B terminate -> ACCP idle loop (ch. 5.3.9 ACCP timeout recovery)
            station.HandleFrame(Frame(C | E, 1, 0xA4), 1);
            Assert.That(station.AccpIdle, Is.True);

            // While idle, normal traffic is ignored
            station.EnableKicks(); // (EnableKicks state change itself is allowed by the emulator)
            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(station.Aobf, Is.False, "Idle ACCP must ignore kicks");

            // 242B continue (CMACONT) -> leaves idle loop
            station.HandleFrame(Frame(C | E, 1, 0xA2), 1);
            Assert.That(station.AccpIdle, Is.False);
        }

        #endregion

        #region ND-5000 station: kicks

        [Test]
        public void Kick_DeliveredToAobWithAtrapAndOmess()
        {
            var station = new OctobusND5000Station();
            station.EnableKicks();

            int receivedKick = -1;
            station.KickReceived += n => receivedKick = n;

            // N100KICK = kick 1: "activate ND-5000 process"
            station.HandleFrame(Frame(C | K, 1, (byte)OctobusKickNumber.N100Kick), 1);

            Assert.That(receivedKick, Is.EqualTo(1));
            Assert.That(station.Aobf, Is.True, "AOBF set when ACCP loads AOB");
            Assert.That(station.Atrap, Is.True, "ATRAP set for asynchronous messages");
            Assert.That(station.Omess, Is.True, "OMESS set for octobus traffic");

            // Microprogram reads AOB (ACCP_READ): flags auto-clear (page 108)
            ushort aob = station.MicroReadAob();
            Assert.That(aob & 0x3F, Is.EqualTo(1));
            Assert.That(station.Aobf, Is.False, "AOBF auto-cleared on AOB read");
            Assert.That(station.Atrap, Is.False, "ATRAP auto-cleared on AOB read");
        }

        [Test]
        public void Kick_BroadcastIsRejected()
        {
            // "Broadcast is not allowed for KICK messages" (ND-05.020.01 page 336)
            var station = new OctobusND5000Station();
            station.EnableKicks();

            station.HandleFrame(Frame(C | B | K, 1, 3), 1);
            Assert.That(station.Aobf, Is.False, "Broadcast kick must be ignored");
        }

        [Test]
        public void Kick_IgnoredInTestInitMode()
        {
            // DISKICK mode: "Octobus messages ... received in this mode are ignored"
            var station = new OctobusND5000Station();

            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(station.Aobf, Is.False, "Kicks must be ignored before ENABLE KICKS");
        }

        [Test]
        public void Kick_QueuedWhileAobFull()
        {
            // The hardware AOB is a single register; the ACCP firmware queues.
            var station = new OctobusND5000Station();
            station.EnableKicks();

            station.HandleFrame(Frame(C | K, 1, 1), 1);
            station.HandleFrame(Frame(C | K, 1, 4), 1);

            ushort first = station.MicroReadAob();
            Assert.That(first & 0x3F, Is.EqualTo(1));
            Assert.That(station.Aobf, Is.True, "Second kick reloads AOB after first read");

            ushort second = station.MicroReadAob();
            Assert.That(second & 0x3F, Is.EqualTo(4));
            Assert.That(station.Aobf, Is.False);
        }

        #endregion

        #region ND-5000 station: microprogram side

        [Test]
        public void MicroReadAFlags_ReflectsBufferStates()
        {
            // AFLAG bit layout INFERRED from MICRO-5800-B30:
            // bit 9 (BM11) = AOB has data, bit 10 (BM12) = AIB busy
            var station = new OctobusND5000Station();
            station.EnableKicks();

            Assert.That(station.MicroReadAFlags(), Is.EqualTo(0));

            station.HandleFrame(Frame(C | K, 1, 1), 1);
            Assert.That(station.MicroReadAFlags() & (1 << 9), Is.Not.EqualTo(0),
                "Bit 9 = AOB data available (ACCP_READ wait loop)");

            station.MicroReadAob();
            Assert.That(station.MicroReadAFlags(), Is.EqualTo(0));
        }

        [Test]
        public void MicroCommand1_ReturnsSystemParameters()
        {
            // Chapter 5.3.7 command 1: three 16-bit transfers via AOB, no ATRAP
            var station = new OctobusND5000Station();
            station.SystemParameters[0] = 0x1111;
            station.SystemParameters[1] = 0x2222;
            station.SystemParameters[2] = 0x3333;

            station.MicroSetAccpTrap(true);
            station.MicroWriteAib(1);

            Assert.That(station.Atrap, Is.False,
                "ATRAP is not set when the microprogram asks for data (ch. 5.3.1)");
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x1111));
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x2222));
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x3333));
            Assert.That(station.Aobf, Is.False);
        }

        [Test]
        public void MicroCommand2_ReturnsAstsAndBadapStatus()
        {
            var station = new OctobusND5000Station();
            station.AccpStatus = 0x0403;
            station.BadapStatus = 0x1F00; // slot number in bits 12-8

            station.MicroSetAccpTrap(true);
            station.MicroWriteAib(2);

            Assert.That(station.MicroReadAob(), Is.EqualTo(0x0403));
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x1F00));
        }

        [Test]
        public void MicroCommand3_ReturnsCpuTypeAndModel()
        {
            var station = new OctobusND5000Station();
            station.CpuTypeAndModel = 0x38; // type 3 (bits 6-4), model 8 (bits 3-0)

            station.MicroSetAccpTrap(true);
            station.MicroWriteAib(3);

            Assert.That(station.MicroReadAob(), Is.EqualTo(0x38));
        }

        #endregion

        #region ND-5000 station: multibyte messages

        [Test]
        public void Multibyte_Omd3_ConsumedByAccp()
        {
            // SOMB(OMD 3) -> source OMD -> byte count -> body -> EOMB(OMD 3)
            var station = new OctobusND5000Station();
            station.EnableKicks();

            station.HandleFrame(Frame(C | M | S, 1, 3), 1);  // SOMB, OMD=3
            station.HandleFrame(Frame(0, 1, 4), 1);          // source OMD
            station.HandleFrame(Frame(0, 1, 2), 1);          // body length
            station.HandleFrame(Frame(0, 1, 0xAB), 1);       // body byte 1
            station.HandleFrame(Frame(0, 1, 0xCD), 1);       // body byte 2
            station.HandleFrame(Frame(C | M, 1, 3), 1);      // EOMB, OMD=3

            Assert.That(station.Aobf, Is.False, "OMD 3 message must NOT reach the microprogram");
            Assert.That(station.LastAccpMessage, Is.Not.Null);
            Assert.That(station.LastAccpMessage!.Length, Is.EqualTo(4));
            Assert.That(station.LastAccpMessage[2], Is.EqualTo(0xAB));
            Assert.That(station.LastAccpMessage[3], Is.EqualTo(0xCD));
        }

        [Test]
        public void Multibyte_OmdAbove3_ForwardedToMicroprogram()
        {
            // "Kicks, idents and multibyte messages to OMD number other than
            //  0 and 3 are written directly to the microprogram via AOB" (5.3.1)
            var station = new OctobusND5000Station();
            station.EnableKicks();

            station.HandleFrame(Frame(C | M | S, 1, 5), 1); // SOMB, OMD=5

            Assert.That(station.Aobf, Is.True);
            Assert.That(station.Omess, Is.True);
            ushort aob = station.MicroReadAob();
            Assert.That(aob & 0x0F, Is.EqualTo(5), "OMD number preserved");
        }

        [Test]
        public void Multibyte_XRS5CPU_CmCpuRes_ResetsCpuOnly()
        {
            // Replays the carved XRS5CPU routine (MP-P2-N500.NPL:3328-3341):
            //   5STATION -> MOCTSTATION; OMDACCP(=3) -> MOCTOMD; broadcast=0;
            //   MMSGLENGTH=1 (1 payload byte); CMCPURES SHZ 10 -> MCOMMAND;
            //   CALL MBSEND
            // On the wire (App. 2 §2.9): SOMB(OMD 3), source OMD, byte count,
            // body = command byte CMCPURES (071B), EOMB(OMD 3).
            var station = new OctobusND5000Station();
            var cpu = new MockND500Cpu();
            station.AttachCpu(cpu);
            station.EnableKicks(); // running system state when SINTRAN resets a CPU

            station.HandleFrame(Frame(C | M | S, 1, 3), 1);  // SOMB, OMD=3 (ACCP)
            station.HandleFrame(Frame(0, 1, 1), 1);          // source OMD (N100IDENT=1)
            station.HandleFrame(Frame(0, 1, 1), 1);          // body length = 1 byte
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.CpuReset), 1); // CMCPURES = 071B
            station.HandleFrame(Frame(C | M, 1, 3), 1);      // EOMB, OMD=3

            // CPURES resets the ND-5000 CPU, NOT the ACCP (ch. 5.3.49):
            Assert.That(cpu.ResetCount, Is.EqualTo(1), "CMCPURES multibyte must reset the CPU");
            // CORRECTED 2026-09-18, MEASURED ON THE REAL ND-324716 FIRMWARE (state matrix, ND5000UC
            // docs/REAL-ACCP-COMMAND-STATE-MATRIX-2026-09-18.md): CPURES clears the kicks-enabled
            // cell 0x1143B6 (0001 -> 0000) together with the running cell. The old expectation
            // "ACCP state must survive a CPU reset" came from the manual's wording, not the card.
            Assert.That(station.KicksEnabled, Is.False, "the real firmware clears kicks-enabled on CPURES");
            Assert.That(station.Aobf, Is.False, "OMD 3 traffic never reaches the microprogram");
        }

        [Test]
        public void Multibyte_CON5IDENT_CmSysPar_RoundTripsToMicroCommand1()
        {
            // Replays CON5IDENT (MP-P2-N500.NPL:3600-3634): the LOAD SYSTEM
            // PARAMETERS handshake. SINTRAN sends CMSYSPAR + host ident + its
            // receive-OMD number; the microprogram fetches the parameters with
            // micro-command 1 right after starting at CS address 0 (SYS_READ
            // at CS 017111 in MICRO-5800-B30).
            var station = new OctobusND5000Station();

            // The LIVE message shape (ND5000UC run675, 2026-09-09):
            //   IN omd=8 [08 07 0E 01 08 00 00 00 00]
            // = source OMD, count 7, then the command BYTE 0x0E and THREE words. Seven
            // bytes cannot hold "a 16-bit MCOMMAND word + three words" (that needs
            // eight), which is how the 2026-08 reading of CON5IDENT (MCOMMAND =
            // CMSYSPAR<<8 | N100IDENT, parameters from the 5th byte) was refuted.
            // Word 1 = N100IDENT<<8 | 5OMDNO: the ND-100's octobus STATION in the high
            // byte (GIVEINT's frame takes it, raw 025440: & 0x3F00, no shift) and its
            // receive OMD in the low byte. Here ident 1, OMD 5 -> 0x0105.
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);  // SOMB, OMD=3
            station.HandleFrame(Frame(0, 1, 1), 1);          // source OMD
            station.HandleFrame(Frame(0, 1, 7), 1);          // body length = 7 bytes (command + 3 words)
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1); // CMSYSPAR = 016B
            station.HandleFrame(Frame(0, 1, 0x01), 1);       // word 1 high = N100IDENT = 1
            station.HandleFrame(Frame(0, 1, 0x05), 1);       // word 1 low = 5OMDNO = 5
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // word 2 high
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // word 2 low
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // word 3 high
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // word 3 low
            station.HandleFrame(Frame(C | M, 1, 3), 1);      // EOMB, OMD=3

            // Microprogram side: ACCPTRAP + command 1 in AIB (SYS_READ sequence)
            station.MicroSetAccpTrap(true);
            station.MicroWriteAib(1);

            Assert.That(station.MicroReadAob(), Is.EqualTo(0x0105),
                "Word 1 = N100IDENT<<8 | 5OMDNO - what the microcode's SYS_READ lands in srf 'SYSPAR'");
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x0000), "Word 2 = 0 always");
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x0000), "Word 3 = 0 always");
            Assert.That(station.Atrap, Is.False, "Command replies never set ATRAP");
            Assert.That(station.LSysparWord1, Is.EqualTo(0x0105),
                "the station captures word 1 for the GIVEINT answer-interrupt word");
        }

        [Test]
        public void Cmsyspar_AliveAck_SetsCpuPresentViaMFACK()
        {
            // Carve [CARVE-ANSWER-OCTOBUS-CPU-PRESENCE-2026-07-18.md]: @nd-500 runs
            // CON5IDENT, which sends CMSYSPAR to the SAMSON then WAITS (GO I5OMBR) for a
            // multibyte ACK whose command/ETYPE word high byte = MFACK(0). That Ack sets
            // CPUAVAILABLE.5ALIVE in 5OMBREAD (MP-P2-N500.NPL:3470); without it the
            // ND-500 monitor prints "No ND-500(0) CPU found". This proves the station
            // now sends that Ack, on the reply-to OMD (5OMDNO = the CMSYSPAR S5 high
            // byte = body[4]), from the SAMSON station.
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);                 // SAMSON station 70B on the fabric; card = station 1
            var station = octobus.ND5000Station!;

            const byte replyOmd = 5;                // 5OMDNO carried in the S5 high byte

            // CON5IDENT CMSYSPAR on OMD 3 (same layout as the round-trip test above).
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);  // SOMB, OMD 3
            station.HandleFrame(Frame(0, 1, 1), 1);          // source OMD
            station.HandleFrame(Frame(0, 1, 8), 1);          // byte count
            station.HandleFrame(Frame(0, 1, (byte)OctobusCommandCode.SystemParameter), 1); // CMSYSPAR 016B
            station.HandleFrame(Frame(0, 1, 0x01), 1);       // N100IDENT
            station.HandleFrame(Frame(0, 1, replyOmd), 1);   // S5 high = 5OMDNO = reply-to OMD
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // S5 low
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // S6 high
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // S6 low
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // S7 high
            station.HandleFrame(Frame(0, 1, 0x00), 1);       // S7 low
            station.HandleFrame(Frame(C | M, 1, 3), 1);      // EOMB, OMD 3

            // Drain the ACK multibyte the station sent to the ND-100 (station 1). It is
            // released through the card's inbound-latency queue, so pump Clock().
            var frames = new List<ushort>();
            int idle = 0, guard = 0;
            while (idle < 100 && guard++ < 20000)
            {
                if ((octobus.Read(2) & 0x0008) != 0) { frames.Add(octobus.Read(0)); idle = 0; }
                else { octobus.Clock(); idle++; }
            }

            // Envelope: SOMB, srcOMD, count, payload(ETYPE hi/lo), EOMB.
            Assert.That(frames.Count, Is.GreaterThanOrEqualTo(5), "SOMB + srcOMD + count + payload + EOMB");

            ushort somb = frames[0];
            Assert.That(somb & 0x8000, Is.EqualTo(0x8000), "SOMB C bit set");
            Assert.That(somb & 0x0030, Is.EqualTo(0x0030), "SOMB = M+S");
            // CORRECTED 2026-09-18, MEASURED ON THE REAL ND-324716 FIRMWARE
            // (AccpNd500MonStartupHandshakeTests): the ACCP answers CMSYSPAR on the message's
            // SOURCE-OMD byte like every other command, NOT on the 5OMDNO carried in S5. This test
            // sends source OMD 1 and S5 = 5, so the ack must come back on OMD 1. Answering on S5
            // is what left the ND-500 monitor waiting until "ND-5000 timeout: ACCP was terminated".
            const int sourceOmd = 1;
            Assert.That(somb & 0x000F, Is.EqualTo(sourceOmd), "ACK sent on the message's source OMD, as the real firmware does");
            Assert.That((somb >> 8) & 0x3F, Is.EqualTo((int)OctobusND5000Station.DefaultStationNumber),
                "ACK source station = SAMSON 70B (5OMBREAD checks FN5DEST..LN5DEST)");

            // Wire body = [srcOMD, count, payload...]; ETYPE is the first payload word,
            // so frames[3] low byte = ETYPE high byte, which MUST be MFACK(0).
            Assert.That(frames[3] & 0x00FF, Is.EqualTo(0x00),
                "command/ETYPE word high byte = MFACK(0) - the sole 5ALIVE trigger");

            ushort eomb = frames[frames.Count - 1];
            Assert.That(eomb & 0x0030, Is.EqualTo(0x0020), "EOMB = M set, S clear");
            Assert.That(eomb & 0x000F, Is.EqualTo(sourceOmd), "EOMB on the same OMD as the SOMB");
        }

        [Test]
        public void AccpCommand_GenericMessack_RepliesOnSrcOmd()
        {
            // Carve [CARVE-ANSWER-OCTOBUS-ACCP-SELFTEST-CSLOAD-2026-07-18.md]: the ACCP
            // command library answers EVERY OMD-3 command with a canned Messack (status
            // 0) on the command's srcOMD. This is the general rule the RTEST (060B)
            // self-test poll, the CS-load acks and the CMALI alive-check all rely on.
            // Here we send a plain RTEST (CMRSE = 060B = 0x30) with srcOMD = 4 and assert
            // the station Messacks on OMD 4.
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);
            var station = octobus.ND5000Station!;

            const byte srcOmd = 4;
            station.HandleFrame(Frame(C | M | S, 1, 3), 1);  // SOMB, OMD 3
            station.HandleFrame(Frame(0, 1, srcOmd), 1);     // source OMD = 4
            station.HandleFrame(Frame(0, 1, 1), 1);          // byte count
            station.HandleFrame(Frame(0, 1, 0x30), 1);       // command = 060B = CMRSE (RTEST)
            station.HandleFrame(Frame(C | M, 1, 3), 1);      // EOMB, OMD 3

            var frames = new List<ushort>();
            int idle = 0, guard = 0;
            while (idle < 100 && guard++ < 20000)
            {
                if ((octobus.Read(2) & 0x0008) != 0) { frames.Add(octobus.Read(0)); idle = 0; }
                else { octobus.Clock(); idle++; }
            }

            Assert.That(frames.Count, Is.GreaterThanOrEqualTo(5), "SOMB + srcOMD + count + payload + EOMB");
            ushort somb = frames[0];
            Assert.That(somb & 0x8030, Is.EqualTo(0x8030), "SOMB = C+M+S");
            Assert.That(somb & 0x000F, Is.EqualTo(srcOmd), "Messack sent on the command's srcOMD");
            Assert.That((somb >> 8) & 0x3F, Is.EqualTo((int)OctobusND5000Station.DefaultStationNumber),
                "Messack source = SAMSON 70B");
            Assert.That(frames[3] & 0x00FF, Is.EqualTo(0x00), "Messack status/ETYPE high byte = MFACK(0) = OK");
        }

        #endregion

        #region Full path: ND-100 card <-> ND-5000 station

        [Test]
        public void AttachCpu_RegistersSamsonStation()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();

            octobus.AttachCpu(cpu);

            Assert.That(octobus.HasStation(Samson), Is.True,
                "ND-5000 station 70 octal (56 decimal) must be on the fabric");
            Assert.That(octobus.ND5000Station, Is.Not.Null);
            Assert.That(octobus.HasND5000Cpu, Is.True);
            Assert.That(octobus.HasStation(NDBusOctobus.ND100StationNumber), Is.True,
                "ND-100 adapter must be on the fabric as station 1");
        }

        [Test]
        public void Cmmacle_ViaIoxWrite_ResetsCpu()
        {
            // The full CH5CPUPRESENT sequence: master clear + continue via +5
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);

            // A SH 10 BONE CBIT BONE EBIT \/ CMMACLE for station 70B
            ushort masterClear = Frame(C | E, Samson, (byte)OctobusCommandCode.MasterClear);
            octobus.Write(5, masterClear);

            Assert.That(cpu.ResetCount, Is.EqualTo(1), "CMMACLE frame must reset the SAMSON CPU");

            // Continue ACCP frame
            ushort continueAccp = Frame(C | E, Samson, (byte)OctobusCommandCode.ContinueAccp);
            octobus.Write(5, continueAccp);
            Assert.That(octobus.ND5000Station!.AccpIdle, Is.False);
        }

        [Test]
        public void KickFromNd100_ReachesStationViaIoxWrite()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);
            octobus.ND5000Station!.EnableKicks();

            int kick = -1;
            octobus.ND5000Station.KickReceived += n => kick = n;

            // XKICK500-style kick: C=1, K=1, kick number 1 (N100KICK)
            octobus.Write(5, Frame(C | K, Samson, (byte)OctobusKickNumber.N100Kick));

            Assert.That(kick, Is.EqualTo(1));
            Assert.That(octobus.ND5000Station.Aobf, Is.True);
            Assert.That(octobus.ND5000Station.Omess, Is.True);
        }

        [Test]
        public void TalkBack_MicroWriteAib_LandsInNd100ReceiveFifo()
        {
            // ND-5000 -> ND-100: microcode writes AIB, ACCP forwards to octobus,
            // frame arrives at station 1 = this card's receive FIFO + interrupt
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);
            octobus.ND5000Station!.EnableKicks();

            // Enable input interrupt so the talk-back raises level 13
            octobus.Write(3, 0x0001);

            // Microcode sends a frame to station 1 (the ND-120), e.g. a kick
            ushort frame = Frame(C | K, NDBusOctobus.ND100StationNumber, 5);
            octobus.ND5000Station.MicroWriteAib(frame);

            Assert.That(octobus.ND5000Station.Aibf, Is.False,
                "ACCP consumes AIB immediately when forwarding to octobus");

            // Inbound frames now arrive with bus latency - clock the card until the
            // talk-back frame lands in the receive FIFO (raising level 13).
            Assert.That(PumpInbound(octobus), Is.True, "talk-back frame reached the FIFO");

            // The receive status (+2) station field is the card's OWN station number
            // (static thumbwheel readback = the ND-100 = station 1), NOT the source
            // of the received frame [carve 2026-07-18 §Q1/Q3, ram:d704]. The SAMSON
            // source station is carried in the frame itself (+0, checked below).
            ushort status = octobus.Read(2);
            Assert.That((status >> 8) & 0x3F, Is.EqualTo(NDBusOctobus.ND100StationNumber),
                "+2 station field = OWN station (1), not the source");
            Assert.That(status & 0x0008, Is.Not.EqualTo(0), "ReadyForTransfer set");

            // Input interrupt must have fired (level 13) and IDENT returns 40B -
            // LIVE-VERIFIED 2026-07-15 by TPE OCTOBUS B00 LIST-OCTOBUS-DEVICES
            // and CONFIGURATION D05 ("Expected identcodes: 40B and 41B"). The
            // earlier ITB13-derived 37B made both diagnostics report ident
            // errors; the ITB13 slot-index interpretation is an open question.
            // (Interrupts are EVENT-latched; IDENT clears the request FF.)
            ushort ident = octobus.IDENT(13);
            Assert.That(ident, Is.EqualTo(0x20), "Input controller ident 40 octal");

            // The frame itself is in the FIFO, with source in bits 13-8
            ushort received = octobus.Read(0);
            Assert.That((received >> 8) & 0x3F, Is.EqualTo(Samson));
            Assert.That(received & 0x3F, Is.EqualTo(5), "Kick number intact");
        }

        [Test]
        public void TalkBack_ViaCpuTagWrittenEvent()
        {
            // Same as above but through the IND500Cpu.TagWritten hookup
            // (the NDBusND500IF AttachCpu pattern)
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);
            octobus.ND5000Station!.EnableKicks();

            cpu.WriteTag(Frame(C | K, NDBusOctobus.ND100StationNumber, 3));

            Assert.That(PumpInbound(octobus), Is.True, "talk-back frame reached the FIFO (bus latency)");
            ushort received = octobus.Read(0);
            Assert.That((received >> 8) & 0x3F, Is.EqualTo(Samson));
            Assert.That(received & 0x3F, Is.EqualTo(3));
        }

        [Test]
        public void AibWrite_WithAccpTrap_IsCommandNotOctobusData()
        {
            // ACCPTRAP set: AIB word is an ACCP command even with kicks enabled
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);
            var station = octobus.ND5000Station!;
            station.EnableKicks();
            station.SystemParameters[0] = 0x4242;

            station.MicroSetAccpTrap(true);
            station.MicroWriteAib(1);

            // Nothing must arrive at the ND-100 side
            ushort status = octobus.Read(2);
            Assert.That(status & 0x0008, Is.EqualTo(0), "No octobus frame sent in command mode");

            // The answer is in AOB
            Assert.That(station.MicroReadAob(), Is.EqualTo(0x4242));
        }

        [Test]
        public void Reset_KeepsStationsOnFabric()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            var cpu = new MockND500Cpu();
            octobus.AttachCpu(cpu);

            int stationsBefore = octobus.StationCount;
            octobus.Reset();

            Assert.That(octobus.StationCount, Is.EqualTo(stationsBefore),
                "Controller reset must not tear stations off the bus");
            Assert.That(octobus.HasStation(Samson), Is.True);
        }

        #endregion

        #region OMD-0 Octobus Test Protocol responder

        // The station must ANSWER Test Protocol requests (TPE OCTOBUS B00
        // tests 4-6). Request/reply formats fully byte-verified from the TPE
        // disassembly: NDInsight SINTRAN\ND5000\OCTOBUS-TEST-PROTOCOL-RE.md
        // sections 1 + 3.4 + 3.6.
        //
        // Reply payload header (words, big-endian bytes on the wire):
        //   [0]=0x71C7 magic, [1]=request cmd + 1, [2]=responder station,
        //   [3]=status (0=Ok, 1=illegal register function, 2=illegal cmd code)
        // then command-specific words (echoed patterns, station list, ...).

        /// <summary>Send one OMD-0 Test Protocol request from the ND-100 card (IOX +5 per frame).</summary>
        private static void SendOmd0Request(NDBusOctobus octobus, byte dest, byte[] payload)
        {
            octobus.Write(5, Frame(C | M | S, dest, 0));       // SOMB, OMD 0
            octobus.Write(5, Frame(0, dest, 0));               // source OMD = 0 (reply to OMD 0)
            octobus.Write(5, Frame(0, dest, (byte)payload.Length)); // payload byte count
            for (int i = 0; i < payload.Length; i++)
                octobus.Write(5, Frame(0, dest, payload[i]));
            octobus.Write(5, Frame(C | M, dest, 0));           // EOMB, OMD 0
        }

        /// <summary>Build a request payload from big-endian words (magic + cmd + params).</summary>
        private static byte[] RequestPayload(params ushort[] words)
        {
            byte[] payload = new byte[words.Length * 2];
            for (int i = 0; i < words.Length; i++)
            {
                payload[i * 2] = (byte)(words[i] >> 8);
                payload[i * 2 + 1] = (byte)words[i];
            }
            return payload;
        }

        /// <summary>
        /// Drain the card's receive FIFO (the busy-retry pump refills it while
        /// reading, exactly like the sender's hardware retry) and parse the
        /// reply envelope. Verifies every frame carries the responder's station
        /// in bits 13-8 (byte-verified requirement, TPE decoder @ ram:d3ae) and
        /// returns the reply payload as big-endian words.
        /// </summary>
        // A station's reply now reaches the ND-100 card with bus/ACCP LATENCY:
        // inbound frames are queued and released one per device Clock() tick
        // (NDBusOctobus._inboundDelay - the fix for the synchronous-reply
        // interrupt-timing bug, "No answer from Octobus station 10"). These unit
        // tests have no CPU driving the clock, so they pump Clock() themselves.

        /// <summary>Clock the card until a frame is ready in the FIFO (RFT bit 3), or the budget runs out.</summary>
        private static bool PumpInbound(NDBusOctobus octobus, int maxTicks = 400)
        {
            for (int i = 0; i < maxTicks; i++)
            {
                if ((octobus.Read(2) & 0x0008) != 0)
                    return true;
                octobus.Clock();
            }
            return (octobus.Read(2) & 0x0008) != 0;
        }

        private static ushort[] ReadOmd0Reply(NDBusOctobus octobus, byte expectedSource)
        {
            var frames = new List<ushort>();
            // Drain the reply, pumping the device clock to release latency-queued
            // frames as they become ready. Stop after a run of idle ticks with no
            // new frame (the whole reply has landed and been read).
            int idle = 0;
            int guard = 0;
            while (idle < 100 && guard++ < 20000)
            {
                if ((octobus.Read(2) & 0x0008) != 0)   // ReadyForTransfer (bit 3)
                {
                    frames.Add(octobus.Read(0));
                    idle = 0;
                }
                else
                {
                    octobus.Clock();
                    idle++;
                }
            }

            Assert.That(frames.Count, Is.GreaterThanOrEqualTo(4), "Reply envelope needs SOMB + srcOMD + count + EOMB");

            for (int i = 0; i < frames.Count; i++)
            {
                Assert.That((frames[i] >> 8) & 0x3F, Is.EqualTo(expectedSource),
                    $"Frame {i}: source station must be in bits 13-8 of EVERY reply frame");
            }

            Assert.That(frames[0] & (C | M | S | 0x000F), Is.EqualTo(C | M | S), "SOMB for OMD 0");
            Assert.That(frames[1] & 0xFF, Is.EqualTo(0), "Reply source OMD must be 0");

            int count = frames[2] & 0xFF;
            Assert.That(frames.Count, Is.EqualTo(3 + count + 1), "count data frames + EOMB");
            Assert.That(frames[3 + count] & (C | M | S | 0x000F), Is.EqualTo(C | M), "EOMB for OMD 0");
            Assert.That(count % 2, Is.EqualTo(0), "Reply payload is whole big-endian words");

            ushort[] words = new ushort[count / 2];
            for (int w = 0; w < words.Length; w++)
            {
                words[w] = (ushort)(((frames[3 + w * 2] & 0xFF) << 8) | (frames[4 + w * 2] & 0xFF));
            }
            return words;
        }

        private static NDBusOctobus CreateBusWithND5000()
        {
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new MockND500Cpu());
            return octobus;
        }

        [Test]
        public void TestProtocol_IdentifyYourself_HeaderOnlySingleReply()
        {
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x0000));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            // Header only (8 bytes) - TPE test 4 also requires EXACTLY ONE reply
            Assert.That(reply.Length, Is.EqualTo(4));
            Assert.That(reply[0], Is.EqualTo(0x71C7), "magic");
            Assert.That(reply[1], Is.EqualTo(0x0001), "response code = cmd + 1");
            Assert.That(reply[2], Is.EqualTo((ushort)Samson), "responder station word");
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");

            Assert.That(octobus.Read(2) & 0x0008, Is.EqualTo(0), "exactly ONE reply message");
        }

        [Test]
        public void TestProtocol_GetPresentStations_ComputedFromFabric()
        {
            // 132-byte reply = 136 frames - MUST flow through the busy-retry
            // model (16-word receive FIFO) without losing a single frame
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x000A));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            Assert.That(reply.Length, Is.EqualTo(66), "66 words = 132 bytes");
            Assert.That(reply[1], Is.EqualTo(0x000B));
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");

            // word[3+j] == 1 EXACTLY for the stations on the fabric: station 1
            // (this ND-100 card), station 10 (the SCSI test station the card
            // registers in its constructor) and the SAMSON station
            for (int j = 1; j <= 62; j++)
            {
                ushort expected = (j == NDBusOctobus.ND100StationNumber || j == 10 || j == Samson)
                    ? (ushort)1 : (ushort)0;
                Assert.That(reply[3 + j], Is.EqualTo(expected), $"present word for station {j}");
            }
        }

        [Test]
        public void TestProtocol_EchoSingleWord_EchoesPatternNumberAndPattern()
        {
            // Live-captured request: 71 C7 00 0C 00 01 FF FF
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x000C, 0x0001, 0xFFFF));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            Assert.That(reply.Length, Is.EqualTo(6), "12-byte reply");
            Assert.That(reply[1], Is.EqualTo(0x000D));
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");
            Assert.That(reply[4], Is.EqualTo(0x0001), "pattern number echoed");
            Assert.That(reply[5], Is.EqualTo(0xFFFF), "pattern echoed");
        }

        [Test]
        public void TestProtocol_EchoMultiWord_EchoesStringNumberLengthAndWords()
        {
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(
                0x71C7, 0x000E, 0x0007, 0x0003, 0xAAAA, 0x5555, 0x1234));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            Assert.That(reply.Length, Is.EqualTo(9), "12 + 2N bytes, N=3");
            Assert.That(reply[1], Is.EqualTo(0x000F));
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");
            Assert.That(reply[4], Is.EqualTo(0x0007), "string number echoed");
            Assert.That(reply[5], Is.EqualTo(0x0003), "word count echoed");
            Assert.That(reply[6], Is.EqualTo(0xAAAA));
            Assert.That(reply[7], Is.EqualTo(0x5555));
            Assert.That(reply[8], Is.EqualTo(0x1234));
        }

        [Test]
        public void TestProtocol_GetModuleType_ReportsAccp()
        {
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x001A));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            Assert.That(reply.Length, Is.EqualTo(5), "10-byte reply");
            Assert.That(reply[1], Is.EqualTo(0x001B));
            Assert.That(reply[4], Is.EqualTo(3), "module type 3 = ACCP");
        }

        [Test]
        public void TestProtocol_WriteThenReadRegister_IsStateful()
        {
            var octobus = CreateBusWithND5000();

            // Write register function 5, content 0x0042 -> header-only ack
            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x0012, 0x0005, 0x0042));
            ushort[] ack = ReadOmd0Reply(octobus, Samson);
            Assert.That(ack.Length, Is.EqualTo(4), "write-register reply is header only");
            Assert.That(ack[1], Is.EqualTo(0x0013));
            Assert.That(ack[3], Is.EqualTo(0), "status Ok");

            // Illegal register function -> status 1 (protocol reject)
            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x0012, 0x0004, 0x0000));
            ushort[] reject = ReadOmd0Reply(octobus, Samson);
            Assert.That(reject[3], Is.EqualTo(1), "status 1 = Illegal Octobus register function");
        }

        [Test]
        public void TestProtocol_UnknownCommand_RejectedWithStatus2()
        {
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x71C7, 0x0042));
            ushort[] reply = ReadOmd0Reply(octobus, Samson);

            Assert.That(reply.Length, Is.EqualTo(4));
            Assert.That(reply[1], Is.EqualTo(0x0043), "unknown command still echoed as cmd + 1");
            Assert.That(reply[3], Is.EqualTo(2), "status 2 = Illegal Test Protocol command code");
        }

        [Test]
        public void TestProtocol_WrongMagic_NoReply()
        {
            // A message whose payload does not start 71 C7 is not a Test
            // Protocol message - the station must stay silent (asker times out)
            var octobus = CreateBusWithND5000();

            SendOmd0Request(octobus, Samson, RequestPayload(0x1234, 0x0000));

            var stray = new List<ushort>();
            while ((octobus.Read(2) & 0x0008) != 0)
                stray.Add(octobus.Read(0));
            string strayDump = "";
            for (int i = 0; i < stray.Count; i++)
                strayDump += $"0x{stray[i]:X4} ";
            Assert.That(stray.Count, Is.EqualTo(0), $"no reply frames, but got: {strayDump}");
        }

        // EVERY station on the bus must serve OMD-0, not just the SAMSON access
        // module: live TPE run 2026-07-17 failed tests 4-5 with "No answer from
        // Octobus station number: 10D" because the SCSI test station (registered
        // by the card constructor) acked presence but was protocol-mute. The
        // responder therefore lives in OctobusStationBase.

        [Test]
        public void TestProtocol_SimpleStation_AnswersIdentify()
        {
            // Station 10 = the OctobusSimpleStation the card registers itself -
            // exactly the station the live TPE run interrogated
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new MockND500Cpu());   // leave loopback mode

            SendOmd0Request(octobus, 10, RequestPayload(0x71C7, 0x0000));
            ushort[] reply = ReadOmd0Reply(octobus, 10);

            Assert.That(reply.Length, Is.EqualTo(4));
            Assert.That(reply[0], Is.EqualTo(0x71C7), "magic");
            Assert.That(reply[1], Is.EqualTo(0x0001), "response code = cmd + 1");
            Assert.That(reply[2], Is.EqualTo(10), "responder station word");
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");

            Assert.That(octobus.Read(2) & 0x0008, Is.EqualTo(0), "exactly ONE reply message");
        }

        [Test]
        public void TestProtocol_SimpleStation_AnswersEchoSingleWord()
        {
            // TPE test 5 echoes single words against every present station
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new MockND500Cpu());

            SendOmd0Request(octobus, 10, RequestPayload(0x71C7, 0x000C, 0x0007, 0xA5A5));
            ushort[] reply = ReadOmd0Reply(octobus, 10);

            Assert.That(reply.Length, Is.EqualTo(6));
            Assert.That(reply[1], Is.EqualTo(0x000D));
            Assert.That(reply[2], Is.EqualTo(10), "responder station word");
            Assert.That(reply[3], Is.EqualTo(0), "status Ok");
            Assert.That(reply[4], Is.EqualTo(0x0007), "pattern number echoed");
            Assert.That(reply[5], Is.EqualTo(0xA5A5), "pattern echoed");
        }

        [Test]
        public void TestProtocol_SimpleStation_AnswersGetPresentStations()
        {
            // TPE test 4 also asks every present station for ITS view of the bus
            var octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.AttachCpu(new MockND500Cpu());

            SendOmd0Request(octobus, 10, RequestPayload(0x71C7, 0x000A));
            ushort[] reply = ReadOmd0Reply(octobus, 10);

            Assert.That(reply.Length, Is.EqualTo(66), "66 words = 132 bytes");
            Assert.That(reply[2], Is.EqualTo(10), "responder station word");
            for (int j = 1; j <= 62; j++)
            {
                ushort expected = (j == NDBusOctobus.ND100StationNumber || j == 10 || j == Samson)
                    ? (ushort)1 : (ushort)0;
                Assert.That(reply[3 + j], Is.EqualTo(expected), $"present word for station {j}");
            }
        }

        #endregion

        #region X5ACT self-discovery: latch-on-repeat (#56)

        [Test]
        public void X5actSniff_LatchOnRepeat_PicksRepeatingDoorbellNotFirstOneShot()
        {
            // #56 (2026-08-23): the REAL X5ACT doorbell TOGGLES 0xFFFF->0 repeatedly (measured 271x in
            // a live SEMICS run) whereas a spurious 0xFFFF->0 (the known 0x800000 -> base 0x7FFFF6 trap)
            // fires ONCE. With ND5000_SNIFF_REPEAT=3 the self-discovery must IGNORE the one-shot spurious
            // write and latch the address seen 0xFFFF->0 >= 3 times. This is the robust config-independent
            // fix for "the sniff latched noise" (OctobusND5000Station.OnMpmActivationWrite).
            const uint start = 0x420000, size = 0x800000;
            const uint spurious = 0x00800000; // one-shot trap  -> ext 0x7FFFF6
            const uint doorbell = 0x00B90800; // real, repeats  -> ext 0x00B907F6

            string prev = Environment.GetEnvironmentVariable("ND5000_SNIFF_REPEAT");
            try
            {
                Environment.SetEnvironmentVariable("ND5000_SNIFF_REPEAT", "3");

                var station = new OctobusND5000Station();
                station.AttachSharedMemory(new RAM(start, size, "mpm"), start, size);

                // one-shot spurious 0xFFFF->0: must NOT latch
                station.OnMpmActivationWrite(spurious, wasMinusOne: true);
                Assert.That(station.ExtBlockBase, Is.EqualTo(0u),
                    "a single 0xFFFF->0 must not latch the mailbox base under latch-on-repeat");

                // doorbell toggles: 1st and 2nd below threshold, 3rd latches
                station.OnMpmActivationWrite(doorbell, wasMinusOne: true);
                Assert.That(station.ExtBlockBase, Is.EqualTo(0u), "1st doorbell toggle: below threshold");
                station.OnMpmActivationWrite(doorbell, wasMinusOne: true);
                Assert.That(station.ExtBlockBase, Is.EqualTo(0u), "2nd doorbell toggle: below threshold");
                station.OnMpmActivationWrite(doorbell, wasMinusOne: true);
                Assert.That(station.ExtBlockBase, Is.EqualTo(doorbell - 0x0A),
                    "3rd toggle reaches threshold -> latch ext base = X5ACT - 0x0A (the repeating cell)");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ND5000_SNIFF_REPEAT", prev);
            }
        }

        [Test]
        public void X5actSniff_Default_LatchesFirstWrite_NoRegression()
        {
            // Default (no ND5000_SNIFF_REPEAT env): the historic first-latch behaviour other harnesses
            // rely on is UNCHANGED - the FIRST 0xFFFF->0 latches immediately. Guards the opt-in fix
            // against becoming a silent regression.
            const uint start = 0x420000, size = 0x800000;
            const uint firstWrite = 0x00B90800;

            string prev = Environment.GetEnvironmentVariable("ND5000_SNIFF_REPEAT");
            try
            {
                Environment.SetEnvironmentVariable("ND5000_SNIFF_REPEAT", null);

                var station = new OctobusND5000Station();
                station.AttachSharedMemory(new RAM(start, size, "mpm"), start, size);

                station.OnMpmActivationWrite(firstWrite, wasMinusOne: true);
                Assert.That(station.ExtBlockBase, Is.EqualTo(firstWrite - 0x0A),
                    "default behaviour latches the FIRST 0xFFFF->0 (no regression)");
            }
            finally
            {
                Environment.SetEnvironmentVariable("ND5000_SNIFF_REPEAT", prev);
            }
        }

        #endregion
    }
}
