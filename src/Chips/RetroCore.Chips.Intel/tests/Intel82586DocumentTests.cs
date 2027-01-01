//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel.Tests
{
    /// <summary>
    /// The 82586 against Intel's data sheet and reference manual, each test with its place in them.
    /// </summary>
    [TestFixture]
    [Category("Ethernet")]
    public class Intel82586DocumentTests
    {
        private const uint Iscp = 0x13_0000;
        private const uint Base = 0x12_0000;
        private const ushort ScbOffset = 0x0100;
        private const uint Scb = Base + ScbOffset;
        private const ushort Block = 0x1000;
        private const ushort Frame = 0x2000;
        private const ushort Buffer = 0x3000;
        private const ushort DumpArea = 0x6000;
        private const uint Data = 0x14_0000;
        private const int Descriptors = 0x40;
        private const int BufferStep = 0x1000;
        private const int MostReads = 200_000;

        private static readonly byte[] s_ram = new byte[1 << 24];
        private static readonly byte[] s_station = [0x08, 0x00, 0x20, 0x01, 0x02, 0x03];
        private static readonly byte[] s_broadcast = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        private readonly List<(uint Address, ushort Value)> _writes = [];
        private readonly List<uint> _reads = [];
        private readonly List<bool> _interrupt = [];
        private readonly List<byte[]> _cable = [];
        private Intel82586 _chip = null!;

        [SetUp]
        public void SetUp()
        {
            Array.Clear(s_ram);
            _cable.Clear();
            _chip = new Intel82586
            {
                DmaRead = address =>
                {
                    _reads.Add(address);
                    if (_reads.Count > MostReads) throw new InvalidOperationException("The chip does not stop reading.");
                    return Word(address);
                },
                DmaWrite = (address, value) =>
                {
                    _writes.Add((address, value));
                    Put(address, value);
                },
            };
            _chip.OnInterrupt += level => _interrupt.Add(level);
            _chip.OnPacketTransmit += (packet, length) => _cable.Add(packet.AsSpan(0, length).ToArray());
            Put(0xFF_FFFC, unchecked((ushort)Iscp));
            Put(0xFF_FFFE, (ushort)(Iscp >> 16));
            Put(Iscp, 0x0001);
            Put(Iscp + 2, ScbOffset);
            Put(Iscp + 4, unchecked((ushort)Base));
            Put(Iscp + 6, (ushort)(Base >> 16));
            ForgetPast();
        }

        // ---- Initialization ----

        [Test]
        public void Initialization_ReadsTheThreeTablesInOrder()
        {
            _chip.SignalCA();

            // RM 3.1.3: SYSBUS at FFFFF6H, the ISCP address at FFFFFCH, then the ISCP.
            uint[] expected = [0xFF_FFF6, 0xFF_FFFC, 0xFF_FFFE, Iscp + 2, Iscp + 4, Iscp + 6];
            Assert.That(_reads.GetRange(0, expected.Length), Is.EqualTo(expected));
        }

        [Test]
        public void Initialization_EndsWithCxCnaAndOneInterrupt()
        {
            Put(Scb + R.SCB_COMMAND, 0x1234);
            _chip.SignalCA();

            Assert.That(Word(Scb + R.SCB_STATUS), Is.EqualTo(0xA000), "CX and CNA, both units idle");
            Assert.That(Word(Scb + R.SCB_COMMAND), Is.Zero);
            Assert.That(_interrupt, Is.EqualTo(new[] { true }));
        }

        [Test]
        public void Initialization_ClearsTheByteBusyOnly()
        {
            // RM 3.1.2: the other byte of the word is not changed.
            Put(Iscp, 0xA501);
            _chip.SignalCA();
            Assert.That(Word(Iscp), Is.EqualTo(0xA500));
        }

        [Test]
        public void Initialization_HappensOnceForEachReset()
        {
            Initialize();
            Put(Iscp, 0x0001);
            _chip.SignalCA();
            Assert.That(Word(Iscp), Is.EqualTo(1), "the second channel attention reads the SCB");

            _chip.SignalReset(true);
            _chip.SignalReset(false);
            _chip.SignalCA();
            Assert.That(Word(Iscp), Is.Zero);
        }

        [Test]
        public void Initialization_OnAnEightBitBus_TakesOddAddresses()
        {
            // RM 3.1.2: only a 16-bit bus asks for even addresses.
            s_ram[0xFF_FFF6] = 1;
            Put(Iscp + 2, ScbOffset + 1);
            _chip.SignalCA();
            Assert.That(s_ram[Scb + 1], Is.Zero);
            Assert.That(s_ram[Scb + 2], Is.EqualTo(0xA0));
            Assert.That(s_ram[Scb], Is.Zero, "the byte before it is not touched");
        }

        [Test]
        public void ResetPin_High_LetsNoChannelAttentionIn()
        {
            _chip.SignalReset(true);
            _chip.SignalCA();
            _chip.SignalReset(false);
            Assert.That(_reads, Is.Empty);
            Assert.That(Word(Iscp), Is.EqualTo(1));
        }

        [Test]
        public void ResetPin_TakesTheInterruptAway()
        {
            _chip.SignalCA();
            _chip.SignalReset(true);
            Assert.That(_interrupt, Is.EqualTo(new[] { true, false }));
        }

        // ---- The SCB and the interrupt ----

        [Test]
        public void Acknowledge_ClearsOnlyItsOwnEvent_AndTheRestAsksAgain()
        {
            _chip.SignalCA();
            ForgetPast();
            Control(R.ACK_CX);

            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA));
            Assert.That(Word(Scb + R.SCB_COMMAND), Is.Zero, "the chip clears the command word (RM 2.3)");
            Assert.That(_interrupt, Is.EqualTo(new[] { false, true }), "INT goes low and high again (RM 2.6.3)");

            Control(R.ACK_CNA);
            Assert.That(Word(Scb), Is.Zero);
            Assert.That(_interrupt, Is.EqualTo(new[] { false, true, false }));
        }

        [Test]
        public void StatusIsWrittenWhileTheInterruptIsLow()
        {
            _chip.SignalCA();
            ForgetPast();
            bool high = true;
            bool highAtWrite = false;
            _chip.OnInterrupt += level => high = level;
            _chip.DmaWrite = (address, value) =>
            {
                if (address == Scb) highAtWrite |= high;
                Put(address, value);
            };
            Control(R.ACK_CX);
            Assert.That(highAtWrite, Is.False, "RM 2.6.1");
            Assert.That(high, Is.True);
        }

        [TestCase(0x0500)]
        [TestCase(0x0600)]
        [TestCase(0x0700)]
        [TestCase(0x0050)]
        [TestCase(0x0060)]
        [TestCase(0x0070)]
        public void ReservedControlCommands_DoNothing(int command)
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_EL);
            MakeReceiveArea(1, 1, 128);
            Control((ushort)command);
            Assert.That(Word(Scb), Is.Zero);
            Assert.That(BlockStatus(0), Is.Zero);
        }

        [Test]
        public void SoftwareReset_IgnoresTheRestAndGivesNoInterrupt()
        {
            Initialize();
            StartReceiver(1, 1, 128);
            MakeBlock(0, R.CMD_NOP | R.CB_EL | R.CB_I);
            ushort before = Word(Scb);
            ForgetPast();

            // RM 2.3.2
            Control(R.SCB_RESET | R.CUC_START);
            Assert.That(Word(Scb + R.SCB_COMMAND), Is.Zero);
            Assert.That(Word(Scb), Is.EqualTo(before));
            Assert.That(BlockStatus(0), Is.Zero);
            Assert.That(_interrupt, Is.Empty);

            Put(Iscp, 1);
            _chip.SignalCA();
            Assert.That(Word(Iscp), Is.Zero, "the next channel attention is the first one again");
        }

        // ---- The command unit ----

        [Test]
        public void CommandList_RunsToTheBlockWithEl()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP);
            MakeBlock(1, R.CMD_NOP);
            MakeBlock(2, R.CMD_NOP | R.CB_EL);
            MakeBlock(3, R.CMD_NOP);
            StartCommands();

            Assert.That(BlockStatus(0), Is.EqualTo(0xA000));
            Assert.That(BlockStatus(1), Is.EqualTo(0xA000));
            Assert.That(BlockStatus(2), Is.EqualTo(0xA000));
            Assert.That(BlockStatus(3), Is.Zero);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA), "CNA without CX, for I was not set (RM table 2.1)");
        }

        [Test]
        public void CommandBlock_IsBusyFirst_AndThenChangesInOneWrite()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_EL);
            ForgetPast();
            StartCommands();

            List<ushort> states = [];
            for (int i = 0; i < _writes.Count; i++)
            {
                if (_writes[i].Address == Base + Block) states.Add(_writes[i].Value);
            }

            Assert.That(states, Is.EqualTo(new ushort[] { 0x4000, 0xA000 }), "RM 2.4.2");
        }

        [Test]
        public void CommandWithI_SetsCx_AndTheListGoesOn()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_I);
            MakeBlock(1, R.CMD_NOP | R.CB_EL);
            ForgetPast();
            StartCommands();
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CX | R.SCB_CNA));
            Assert.That(_interrupt, Is.EqualTo(new[] { true, false, true }), "a new edge for the second event");
        }

        [Test]
        public void CommandWithS_Suspends_AndResumeGoesOn()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_S);
            MakeBlock(1, R.CMD_NOP | R.CB_EL);
            StartCommands();
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA | R.CUS_SUSPENDED));
            Assert.That(BlockStatus(1), Is.Zero);

            Control(R.ACK_CNA | R.CUC_RESUME);
            Assert.That(BlockStatus(1), Is.EqualTo(0xA000));
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA | R.CUS_IDLE));
        }

        [Test]
        public void ElCountsBeforeS()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_S | R.CB_EL);
            StartCommands();
            Assert.That(Word(Scb) & R.CUS_MASK, Is.EqualTo(R.CUS_IDLE), "RM table 2.1");
        }

        [TestCase(R.CUC_RESUME)]
        [TestCase(R.CUC_SUSPEND)]
        [TestCase(R.CUC_ABORT)]
        public void AnIdleCommandUnit_TakesOnlyStart(ushort command)
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP | R.CB_EL);
            Put(Scb + R.SCB_CBL_OFFSET, Block);
            Control(command);
            Assert.That(Word(Scb), Is.Zero);
            Assert.That(BlockStatus(0), Is.Zero);
        }

        [Test]
        public void ARingOfCommands_GoesOnUntilAbort()
        {
            Initialize();
            for (int i = 0; i < 5; i++) MakeBlock(i, R.CMD_NOP);
            Put(Base + Block + (4 * Descriptors) + R.CB_LINK_OFFSET, Block + Descriptors);
            StartCommands();
            for (int i = 0; i < 5; i++) Assert.That(BlockStatus(i), Is.EqualTo(0xA000), $"block {i}");
            Assert.That(Word(Scb) & R.CUS_MASK, Is.EqualTo(R.CUS_ACTIVE));

            Put(Base + Block + (3 * Descriptors), 0);
            _chip.Tick();
            Assert.That(BlockStatus(3), Is.EqualTo(0xA000), "the list goes round");

            Control(R.CUC_ABORT);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA | R.CUS_IDLE));
        }

        [Test]
        public void ARingOfCommands_CanBeSuspendedAndResumed()
        {
            Initialize();
            MakeBlock(0, R.CMD_NOP);
            Put(Base + Block + R.CB_LINK_OFFSET, Block);
            StartCommands();
            Control(R.CUC_SUSPEND);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_CNA | R.CUS_SUSPENDED));

            Put(Base + Block, 0);
            _chip.Tick();
            Assert.That(BlockStatus(0), Is.Zero);
            Control(R.ACK_CNA | R.CUC_RESUME);
            Assert.That(BlockStatus(0), Is.EqualTo(0xA000));
        }

        // ---- The commands ----

        [Test]
        public void TimeDomainReflectometer_SaysTheCableIsGood()
        {
            Initialize();
            RunCommand(R.CMD_TDR);
            Assert.That(Word(Base + Block + R.CB_PARAMETERS), Is.EqualTo(0x87FF), "RM 4.6");
        }

        [Test]
        public void Dump_AfterReset_ShowsTheStandardValues()
        {
            Initialize();
            byte[] area = Dump();

            // DS table 2 in the places of DS figure 19.
            byte[] setup = [0x00, 0x08, 0x3F, 0x26, 0x08, 96, 0x00, 0xFA, 0x00, 0x00, 64, 0xFF];
            Assert.That(area[..12], Is.EqualTo(setup));
            Assert.That(area[0x0C..0x12], Is.EqualTo(s_broadcast), "the individual address (RM 4.2)");
            Assert.That(area[0x14..0x1C], Is.All.EqualTo(0xFF), "both CRC registers");
            Assert.That(area[0x24..0x2C], Is.All.Zero, "the hash table");
            Assert.That(At(area, 0x22), Is.EqualTo(0x903F));
            Assert.That(At(area, 0x2E), Is.EqualTo(0xFC00));
            Assert.That(At(area, 0x3E), Is.EqualTo(6));
            Assert.That(At(area, 0x60), Is.EqualTo(R.CB_EL | R.CMD_DUMP));
            Assert.That(At(area, 0x64), Is.EqualTo(Block));
            Assert.That(At(area, 0x68), Is.EqualTo(ScbOffset));
            Assert.That(At(area, 0x80), Is.EqualTo(0x20), "END OF CBL");
            Assert.That(At(area, 0x82), Is.EqualTo(0x0280), "no events, receive unit idle");
            Assert.That(At(area, 0x92), Is.EqualTo(Block + 8));
            Assert.That(At(area, 0xA4), Is.EqualTo(0xC000));
        }

        [Test]
        public void Dump_Writes170Bytes()
        {
            Initialize();
            s_ram.AsSpan((int)Base + DumpArea, 256).Fill(0x5A);
            _ = Dump();
            Assert.That(s_ram[Base + DumpArea + 169], Is.Zero);
            Assert.That(s_ram[Base + DumpArea + 170], Is.EqualTo(0x5A));
        }

        [Test]
        public void Dump_ShowsWhatHappened()
        {
            Initialize();
            SetStation(s_station);
            StartReceiver(2, 3, 128);
            Assert.That(Receive(MakeFrame(s_station, 60)), Is.True);
            RunTransmit(s_broadcast, 0x0800, [1, 2, 3, 4]);
            byte[] area = Dump();

            Assert.That(At(area, 0x12), Is.EqualTo(0x2000), "TX OK");
            Assert.That(BitConverter.ToUInt32(area, 0x14), Is.Zero, "zeros after a good transmission (DS page 1-22)");
            Assert.That(BitConverter.ToUInt32(area, 0x18), Is.EqualTo(0xC704DD7B), "DS page 1-23");
            Assert.That(At(area, 0x22), Is.EqualTo(0xB03F), "RCV OK");
            Assert.That(At(area, 0x40), Is.EqualTo(128));
            Assert.That(At(area, 0x44), Is.EqualTo((Data + BufferStep) & 0xFFFF));
            Assert.That(At(area, 0x4A), Is.EqualTo(Buffer + Descriptors));
            Assert.That(At(area, 0x4C), Is.EqualTo(Buffer));
            Assert.That(At(area, 0x4E), Is.EqualTo(128 - 46));
            Assert.That(At(area, 0x52), Is.EqualTo(Frame + Descriptors));
            Assert.That(At(area, 0x94), Is.EqualTo(14));
            Assert.That(At(area, 0x9A), Is.EqualTo(Frame + Descriptors + 8));
            Assert.That(At(area, 0x7E), Is.EqualTo(0x0200), "the last frame descriptor is set up");
        }

        [TestCase(0, 4, TestName = "Configure_CountUnder4_Is4")]
        [TestCase(5, 4, TestName = "Configure_OddCount_LeavesTheLastByteOut")]
        [TestCase(10, 10, TestName = "Configure_Count10")]
        [TestCase(15, 12, TestName = "Configure_CountOver12_Is12")]
        public void Configure_TakesAsManyBytesAsItsCountSays(int count, int taken)
        {
            Initialize();
            byte[] bytes = [(byte)count, 0x0C, 0xC0, 0x35, 0x11, 0x50, 0x34, 0x72, 0x60, 0x21, 0x50, 0x00];
            Configure(bytes);
            byte[] area = Dump();

            Assert.That(area[1], Is.EqualTo(0x0C), "FIFO limit");
            Assert.That(area[2], Is.EqualTo(0xFF), "SRDY and SAV-BF");
            Assert.That(area[3], Is.EqualTo(0x35));
            Assert.That(area[4], Is.EqualTo(taken > 4 ? 0x19 : 0x08));
            Assert.That(area[5], Is.EqualTo(taken > 5 ? 0x50 : 96));
            Assert.That(area[9], Is.EqualTo(taken > 9 ? 0x21 : 0x00));
            Assert.That(area[10], Is.EqualTo(taken > 10 ? 0x50 : 64));
            Assert.That(area[0x3E], Is.EqualTo(5), "address length");
            Assert.That(At(area, 0x7E) & 0x0400, Is.Not.Zero, "SAV BF");
            Assert.That(At(area, 0xA4), Is.EqualTo(0xC001), "SRDY");
        }

        [Test]
        public void IndividualAddressSetup_TakesAsManyBytesAsAnAddressHas()
        {
            Initialize();
            Configure([4, 8, 0, 0x22]);
            SetStation([1, 2, 3, 4, 5, 6]);
            Assert.That(_chip.MacAddress[..3].ToArray(), Is.EqualTo(new byte[] { 1, 2, 0xFF }));
        }

        // ---- Transmit ----

        [Test]
        public void Transmit_PutsItsOwnAddressBetweenDestinationAndLength()
        {
            Initialize();
            SetStation(s_station);
            RunTransmit(s_broadcast, 0x0008, [0x11, 0x22, 0x33]);

            byte[] expected = [.. s_broadcast, .. s_station, 0x08, 0x00, 0x11, 0x22, 0x33];
            Assert.That(_cable, Has.Count.EqualTo(1));
            Assert.That(_cable[0], Is.EqualTo(expected));
            Assert.That(BlockStatus(0), Is.EqualTo(0xA000));
        }

        [Test]
        public void Transmit_JoinsTheBuffersOfAFrame()
        {
            Initialize();
            SetStation(s_station);
            MakeTransmit(s_broadcast, 0, Buffer);
            MakeTransmitBuffer(0, [1, 2, 3], false);
            MakeTransmitBuffer(1, [], false);
            MakeTransmitBuffer(2, [4, 5], true);
            MakeTransmitBuffer(3, [6], true);
            StartCommands();
            Assert.That(_cable[0][14..], Is.EqualTo(new byte[] { 1, 2, 3, 4, 5 }));
        }

        [Test]
        public void Transmit_WithoutBuffers_SendsTheHeaderOnly()
        {
            Initialize();
            MakeTransmit(s_broadcast, 0, R.OFFSET_NONE);
            StartCommands();
            Assert.That(_cable[0], Has.Length.EqualTo(14));
            Assert.That(_cable[0][6..12], Is.EqualTo(s_broadcast), "no IA-SETUP: the source is the broadcast address (RM 4.2)");
        }

        [Test]
        public void Transmit_AListWithoutEnd_IsAnUnderrun()
        {
            Initialize();
            MakeTransmit(s_broadcast, 0, Buffer);
            MakeTransmitBuffer(0, [1, 2], false);
            Put(Base + Buffer + R.TBD_NEXT_BD_OFFSET, R.OFFSET_NONE);
            StartCommands();
            Assert.That(BlockStatus(0), Is.EqualTo(R.CB_C | R.TRANSMIT_DMA_UNDERRUN));
            Assert.That(_cable, Is.Empty);
        }

        [Test]
        public void Transmit_ARingOfBuffers_Ends()
        {
            Initialize();
            MakeTransmit(s_broadcast, 0, Buffer);
            MakeTransmitBuffer(0, [], false);
            Put(Base + Buffer + R.TBD_NEXT_BD_OFFSET, Buffer);
            StartCommands();
            Assert.That(BlockStatus(0), Is.EqualTo(R.CB_C | R.TRANSMIT_DMA_UNDERRUN));
        }

        [Test]
        public void Transmit_WithAddressesInTheBuffers_SendsThemAsTheyAre()
        {
            Initialize();
            SetStation(s_station);
            Configure([4, 8, 0, 0x2E]);
            byte[] frame = MakeFrame(s_broadcast, 30);
            MakeTransmit([9, 9, 9, 9, 9, 9], 0x9999, Buffer);
            MakeTransmitBuffer(0, frame, true);
            StartCommands();
            Assert.That(_cable[0], Is.EqualTo(frame));
        }

        [Test]
        public void Transmit_WithAddressesInTheBuffers_NeedsAWholeAddressInTheFirst()
        {
            Initialize();
            Configure([4, 8, 0, 0x2E]);
            MakeTransmit(s_broadcast, 0, Buffer);
            MakeTransmitBuffer(0, [1, 2, 3, 4, 5], false);
            MakeTransmitBuffer(1, new byte[40], true);
            StartCommands();
            Assert.That(BlockStatus(0), Is.EqualTo(0x8100), "RM 4.5, note 3");
            Assert.That(_cable, Is.Empty);
        }

        [Test]
        public void Transmit_ABigFrame_Grows()
        {
            Initialize();
            byte[] data = new byte[9000];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 7);
            RunTransmit(s_broadcast, 0, data);
            Assert.That(_cable[0][14..], Is.EqualTo(data));
        }

        [Test]
        public void Transmit_WithoutCrcInsertion_NeedsAGoodCrcFromTheProgram()
        {
            Initialize();
            SetStation(s_station);
            Configure(Filter(0x10));
            byte[] frame = [.. s_broadcast, .. s_station, 0, 0, 1, 2, 3, 4];
            byte[] withCrc = [.. frame, .. Crc32(frame)];
            RunTransmit(s_broadcast, 0, withCrc[14..]);
            Assert.That(_cable, Has.Count.EqualTo(1));
            Assert.That(_cable[0], Is.EqualTo(frame));

            RunTransmit(s_broadcast, 0, [1, 2, 3, 4, 5, 6, 7, 8]);
            Assert.That(_cable, Has.Count.EqualTo(1), "no station takes a frame with a bad check sequence");
        }

        // ---- Loopback ----

        [Test]
        public void InternalLoopback_BringsTheFrameBack_AndNotToTheCable()
        {
            Initialize();
            SetStation(s_station);
            Configure([4, 8, 0, 0x66]);
            StartReceiver(2, 2, 256);
            byte[] data = new byte[50];
            data[49] = 0x77;
            RunTransmit(s_station, 0x0008, data);

            Assert.That(_cable, Is.Empty);
            Assert.That(FrameStatus(0), Is.EqualTo(0xA000));
            Assert.That(s_ram[Data + 49], Is.EqualTo(0x77));
        }

        [TestCase(0, true)]
        [TestCase(1, false)]
        public void ExternalLoopback_TakesFramesOf18Bytes(int dataLength, bool comesBack)
        {
            Initialize();
            SetStation(s_station);
            // RM 3.2: 18 bytes with the check sequence; the shortest frame is set to 6.
            Configure([12, 8, 0, 0xA6, 0, 96, 0, 0xF2, 0, 0, 6, 0]);
            StartReceiver(2, 2, 256);
            RunTransmit(s_station, 0, new byte[dataLength]);
            Assert.That(_cable, Has.Count.EqualTo(1));
            Assert.That(FrameStatus(0), Is.EqualTo(comesBack ? 0xA000 : 0x4000));
        }

        [Test]
        public void FrontEndLoopback_KeepsFramesFromTheCable()
        {
            Initialize();
            _chip.FrontEndLoopback = true;
            RunTransmit(s_broadcast, 0, [1]);
            Assert.That(_cable, Is.Empty);
            Assert.That(BlockStatus(0), Is.EqualTo(0xA000));
        }

        [Test]
        public void ABadCheckSequence_IsCounted_AndTheFrameThrownAway()
        {
            Initialize();
            SetStation(s_station);
            byte[] setup = Filter(0x10);
            setup[3] = 0x66;
            Configure(setup);
            StartReceiver(2, 2, 256);
            RunTransmit(s_station, 0, new byte[60]);
            Assert.That(Word(Scb + R.SCB_CRCERRS), Is.EqualTo(1));
            Assert.That(FrameStatus(0), Is.EqualTo(0x4000), "the descriptor waits for the next frame");

            setup[2] = 0x80;
            Configure(setup);
            RunTransmit(s_station, 0, new byte[60]);
            Assert.That(Word(Scb + R.SCB_CRCERRS), Is.EqualTo(2));
            Assert.That(FrameStatus(0), Is.EqualTo(0x8800), "Save-Bad Frame: kept, with S11 and without OK");
        }

        // ---- Receive ----

        [Test]
        public void Receive_FillsTheDescriptorAndTheBuffers()
        {
            Initialize();
            SetStation(s_station);
            StartReceiver(2, 4, 20);
            Assert.That(FrameStatus(0), Is.EqualTo(0x4000), "busy from the start (RM 2.5.2)");
            byte[] frame = MakeFrame(s_station, 65);
            Assert.That(Receive(frame), Is.True);

            uint descriptor = Base + Frame;
            Assert.That(FrameStatus(0), Is.EqualTo(0xA000));
            Assert.That(s_ram.AsSpan((int)descriptor + 8, 14).ToArray(), Is.EqualTo(frame[..14]));
            Assert.That(Word(descriptor + R.FD_RBD_OFFSET), Is.EqualTo(Buffer));
            Assert.That(BufferStatus(0), Is.EqualTo(0x4014));
            Assert.That(BufferStatus(1), Is.EqualTo(0x4014));
            Assert.That(BufferStatus(2), Is.EqualTo(0xC00B), "the last one: EOF, F and 11 bytes");
            Assert.That(BufferStatus(3), Is.Zero);
            Assert.That(s_ram.AsSpan((int)Data, 20).ToArray(), Is.EqualTo(frame[14..34]));
            Assert.That(s_ram.AsSpan((int)Data + (2 * BufferStep), 11).ToArray(), Is.EqualTo(frame[54..]));
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_FR | R.RUS_READY));

            uint next = descriptor + Descriptors;
            Assert.That(Word(next), Is.EqualTo(0x4000));
            Assert.That(Word(next + R.FD_RBD_OFFSET), Is.EqualTo(Buffer + (3 * Descriptors)), "the head of the free buffers");
        }

        [Test]
        public void Receive_ADescriptorWithS_Suspends()
        {
            Initialize();
            StartReceiver(3, 3, 128);
            Put(Base + Frame + R.FD_COMMAND, R.FD_S);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_FR | R.SCB_RNR | R.RUS_SUSPENDED));

            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.False);
            Assert.That(Word(Scb + R.SCB_RSCERRS), Is.Zero, "only NO RESOURCES counts (DS page 1-11)");
            Control(R.RUC_RESUME);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
            Assert.That(FrameStatus(1), Is.EqualTo(0xA000));
        }

        [Test]
        public void Receive_AfterTheLastDescriptor_CountsLostFrames()
        {
            Initialize();
            StartReceiver(1, 3, 128);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_FR | R.SCB_RNR | R.RUS_NO_RESOURCES));
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.False);
            Assert.That(Receive(MakeFrame(s_station, 60)), Is.False);
            Assert.That(Word(Scb + R.SCB_RSCERRS), Is.EqualTo(1), "a frame for another station is no lost frame");

            Put(Scb + R.SCB_RSCERRS, 0xFFFF);
            Receive(MakeFrame(s_broadcast, 60));
            Assert.That(Word(Scb + R.SCB_RSCERRS), Is.EqualTo(0xFFFF), "the counter stays at its end (RM 2.3.1)");

            Control(R.RUC_RESUME);
            Assert.That(Word(Scb) & R.RUS_MASK, Is.EqualTo(R.RUS_NO_RESOURCES), "RESUME is for SUSPENDED only");
        }

        [Test]
        public void Receive_TheLastBufferUsed_EndsTheReceiver()
        {
            Initialize();
            StartReceiver(3, 1, 128);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_FR | R.SCB_RNR | R.RUS_NO_RESOURCES));
        }

        [Test]
        public void Receive_MoreThanTheBuffersHold_IsLost()
        {
            Initialize();
            StartReceiver(2, 2, 20);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.False);
            Assert.That(Word(Scb), Is.EqualTo(R.SCB_RNR | R.RUS_NO_RESOURCES));
            Assert.That(FrameStatus(0) & R.FD_C, Is.Zero);
            Assert.That(Word(Scb + R.SCB_RSCERRS), Is.EqualTo(1));
        }

        [Test]
        public void Receive_MoreThanTheBuffersHold_IsKeptWithSaveBadFrame()
        {
            Initialize();
            Configure([4, 8, 0x80, 0x26]);
            StartReceiver(2, 2, 20);
            Receive(MakeFrame(s_broadcast, 60));
            Assert.That(FrameStatus(0), Is.EqualTo(0x8200), "S9: ran out of buffers");
            Assert.That(BufferStatus(1), Is.EqualTo(0xC014));
        }

        [Test]
        public void Receive_ExactlyWhatTheBuffersHold_Fits()
        {
            Initialize();
            StartReceiver(2, 2, 23);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
            Assert.That(BufferStatus(1), Is.EqualTo(0xC017));
        }

        [TestCase(59, false)]
        [TestCase(60, true)]
        public void Receive_TheShortestFrameIs64BytesWithItsCheckSequence(int length, bool taken)
        {
            Initialize();
            StartReceiver(2, 2, 128);
            Assert.That(Receive(MakeFrame(s_broadcast, length)), Is.EqualTo(taken));
            Assert.That(FrameStatus(0), Is.EqualTo(taken ? 0xA000 : 0x4000));
        }

        [Test]
        public void Receive_AShortFrame_IsKeptWithSaveBadFrame()
        {
            Initialize();
            Configure([4, 8, 0x80, 0x26]);
            StartReceiver(2, 2, 128);
            Receive(MakeFrame(s_broadcast, 30));
            Assert.That(FrameStatus(0), Is.EqualTo(0x8080), "S7: too short");
        }

        [Test]
        public void Receive_WithAddressesInTheBuffers_PutsTheWholeFrameThere()
        {
            Initialize();
            Configure([4, 8, 0, 0x2E]);
            StartReceiver(2, 2, 128);
            byte[] frame = MakeFrame(s_broadcast, 60);
            Assert.That(Receive(frame), Is.True);
            Assert.That(s_ram.AsSpan((int)Data, 60).ToArray(), Is.EqualTo(frame));
            Assert.That(s_ram.AsSpan((int)Base + Frame + 8, 14).ToArray(), Is.All.Zero);
        }

        [Test]
        public void Receive_AddressesOfTwoBytes_StandWithoutGaps()
        {
            Initialize();
            Configure([4, 8, 0, 0x22]);
            SetStation([0x12, 0x34]);
            StartReceiver(2, 2, 128);
            byte[] frame = MakeFrame([0x12, 0x34, 0xA0, 0xA1, 0x05, 0x06], 60);
            Assert.That(Receive(frame), Is.True);
            Assert.That(s_ram.AsSpan((int)Base + Frame + 8, 6).ToArray(), Is.EqualTo(frame[..6]));
            Assert.That(s_ram.AsSpan((int)Data, 54).ToArray(), Is.EqualTo(frame[6..]));
        }

        [Test]
        public void Receive_ABufferAtAnAddressAbove64K_Works()
        {
            Initialize();
            StartReceiver(1, 1, 128);
            Put(Base + Buffer + R.RBD_BUFFER_ADDRESS, 0x8000);
            Put(Base + Buffer + R.RBD_BUFFER_ADDRESS + 2, 0xFFAB);
            byte[] frame = MakeFrame(s_broadcast, 60);
            Receive(frame);
            Assert.That(s_ram.AsSpan(0xAB_8000, 46).ToArray(), Is.EqualTo(frame[14..]), "24 address bits");
        }

        // ---- Which frames are for this station ----

        [Test]
        public void AddressCheck_AfterReset_TakesBroadcastOnly()
        {
            Initialize();
            StartReceiver(3, 3, 128);
            Assert.That(Receive(MakeFrame([0, 0, 0, 0, 0, 0], 60)), Is.False);
            Assert.That(Receive(MakeFrame([1, 0, 0x5E, 0, 0, 1], 60)), Is.False);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.True);
        }

        [TestCase(0x02, false)]
        [TestCase(0x03, true)]
        public void AddressCheck_BroadcastDisable_LosesToPromiscuous(int filter, bool taken)
        {
            Initialize();
            SetStation(s_station);
            Configure(Filter((byte)filter));
            StartReceiver(3, 3, 128);
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.EqualTo(taken));
            Assert.That(Receive(MakeFrame(s_station, 60)), Is.True);
        }

        [Test]
        public void AddressCheck_Promiscuous_TakesAll()
        {
            Initialize();
            Configure(Filter(0x01));
            StartReceiver(3, 3, 128);
            Assert.That(Receive(MakeFrame([2, 4, 6, 8, 10, 12], 60)), Is.True);
        }

        [Test]
        public void MulticastSetup_LetsTheAddressesOfTheListIn()
        {
            byte[] first = [0x01, 0x00, 0x5E, 0x00, 0x00, 0x01];
            byte[] second = [0xAB, 0x00, 0x03, 0x00, 0x00, 0x00];
            byte[] other = AddressWith(bit => bit != HashBit(first) && bit != HashBit(second));
            byte[] twin = AddressWith(bit => bit == HashBit(first));
            Initialize();
            SetMulticast([.. first, .. second], 12);
            StartReceiver(6, 6, 128);

            Assert.That(Receive(MakeFrame(first, 60)), Is.True);
            Assert.That(Receive(MakeFrame(second, 60)), Is.True);
            Assert.That(Receive(MakeFrame(other, 60)), Is.False);
            Assert.That(Receive(MakeFrame(twin, 60)), Is.True, "the filter knows 64 groups, not addresses (DS page 1-18)");
            byte[] single = AddressWith(bit => bit == HashBit(first), 0x02);
            Assert.That(Receive(MakeFrame(single, 60)), Is.False, "the same bit, but not a multicast address");

            byte[] area = Dump();
            ulong expected = (1UL << HashBit(first)) | (1UL << HashBit(second));
            Assert.That(BitConverter.ToUInt64(area, 0x24), Is.EqualTo(expected));
        }

        [Test]
        public void MulticastSetup_ReplacesTheOldList()
        {
            byte[] group = [0x01, 0x00, 0x5E, 0x00, 0x00, 0x01];
            Initialize();
            SetMulticast(group, 6);
            SetMulticast(group, 0);
            StartReceiver(3, 3, 128);
            Assert.That(Receive(MakeFrame(group, 60)), Is.False, "a count of 0 lets none in");
        }

        [Test]
        public void MulticastSetup_LeavesAPartOfAnAddressOut()
        {
            byte[] group = [0x01, 0x00, 0x5E, 0x00, 0x00, 0x01];
            Initialize();
            SetMulticast([.. group, .. group], 11);
            byte[] area = Dump();
            Assert.That(BitConverter.ToUInt64(area, 0x24), Is.EqualTo(1UL << HashBit(group)));
        }

        // ---- A board that stops the chip ----

        [Test]
        public void BusInhibited_StopsAllWork()
        {
            Initialize();
            StartReceiver(2, 2, 128);
            MakeBlock(0, R.CMD_NOP | R.CB_EL | R.CB_I);
            ForgetPast();
            _chip.BusInhibited = true;
            StartCommands();
            Assert.That(Receive(MakeFrame(s_broadcast, 60)), Is.False);
            Assert.That(_reads, Is.Empty);
            Assert.That(_writes, Is.Empty);
            Assert.That(_interrupt, Is.Empty);
        }

        [Test]
        public void BusInhibited_InTheMiddleOfACommand_LeavesItBusy()
        {
            Initialize();
            MakeTransmit(s_broadcast, 0, Buffer);
            MakeTransmitBuffer(0, [1, 2, 3, 4], true);
            _chip.DmaRead = address =>
            {
                if (address == Data) _chip.BusInhibited = true;
                return Word(address);
            };
            StartCommands();
            Assert.That(BlockStatus(0), Is.EqualTo(0x4000));
            Assert.That(_cable, Is.Empty);
        }

        // ---- The check sequence ----

        [Test]
        public void CheckSequences_AreTheWellKnownOnes()
        {
            // The check values of CRC-32 and of the X.25 CRC for the text 123456789.
            byte[] frame = [.. Encoding.ASCII.GetBytes("123456789"), 0, 0, 0, 0];
            Intel82586Crc.Append(frame, 9, ccitt: false);
            Assert.That(BitConverter.ToUInt32(frame, 9), Is.EqualTo(0xCBF43926));
            Assert.That(Intel82586Crc.Compute(frame, ccitt: false), Is.EqualTo(0xC704DD7B));
            Assert.That(Intel82586Crc.IsGood(0xC704DD7B, ccitt: false), Is.True);

            Span<byte> shortFrame = frame.AsSpan(0, 11);
            Intel82586Crc.Append(shortFrame, 9, ccitt: true);
            Assert.That(BitConverter.ToUInt16(frame, 9), Is.EqualTo(0x906E));
            Assert.That(Intel82586Crc.Compute(shortFrame, ccitt: true), Is.EqualTo(0x1D0F));
            Assert.That(Intel82586Crc.IsGood(0x1D0F, ccitt: true), Is.True);
        }

        [Test]
        public void ShortCheckSequence_WorksForSendingAndReceiving()
        {
            Initialize();
            SetStation(s_station);
            Configure(Filter(0x20));
            StartReceiver(2, 2, 128);
            Assert.That(Receive(MakeFrame(s_station, 62)), Is.True);
            Assert.That(BufferStatus(0), Is.EqualTo(0xC000 | 48));
            RunTransmit(s_broadcast, 0, [1, 2, 3]);
            Assert.That(_cable[0], Has.Length.EqualTo(17));
        }

        // ---- Helpers ----

        private static ushort Word(uint address) => (ushort)(s_ram[address] | (s_ram[address + 1] << 8));

        private static void Put(uint address, int value)
        {
            s_ram[address] = (byte)value;
            s_ram[address + 1] = (byte)(value >> 8);
        }

        private static void PutBytes(uint address, ReadOnlySpan<byte> bytes) => bytes.CopyTo(s_ram.AsSpan((int)address));

        private static int At(byte[] area, int offset) => area[offset] | (area[offset + 1] << 8);

        private static ushort BlockStatus(int block) => Word(Base + Block + (uint)(block * Descriptors));

        private static ushort FrameStatus(int frame) => Word(Base + Frame + (uint)(frame * Descriptors));

        private static ushort BufferStatus(int buffer) => Word(Base + Buffer + (uint)(buffer * Descriptors));

        private static byte[] MakeFrame(ReadOnlySpan<byte> destination, int length)
        {
            byte[] frame = new byte[length];
            for (int i = 0; i < length; i++) frame[i] = (byte)(0x30 + i);
            destination.CopyTo(frame);
            return frame;
        }

        private static byte[] Filter(byte value) => [12, 8, 0, 0x26, 0, 96, 0, 0xF2, value, 0, 64, 0];

        // The CRC as the usual shift to the right, so it does not share code with the chip.
        private static uint RightShiftCrc(ReadOnlySpan<byte> bytes)
        {
            uint crc = uint.MaxValue;
            for (int i = 0; i < bytes.Length; i++)
            {
                crc ^= bytes[i];
                for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320 : 0);
            }

            return crc;
        }

        private static byte[] Crc32(ReadOnlySpan<byte> bytes) => BitConverter.GetBytes(~RightShiftCrc(bytes));

        // Bits 2 to 7 of the register that shifts to the left are bits 29 to 24, turned round, of this one.
        private static int HashBit(ReadOnlySpan<byte> address)
        {
            uint crc = RightShiftCrc(address);
            int result = 0;
            for (int bit = 2; bit <= 7; bit++) result |= (int)((crc >> (31 - bit)) & 1) << (bit - 2);
            return result;
        }

        private static byte[] AddressWith(Predicate<int> wanted, byte firstByte = 0x03)
        {
            for (int i = 0; i < 65536; i++)
            {
                byte[] address = [firstByte, 0x11, 0x22, 0x33, (byte)(i >> 8), (byte)i];
                if (wanted(HashBit(address))) return address;
            }

            throw new InvalidOperationException("No such address.");
        }

        private void ForgetPast()
        {
            _reads.Clear();
            _writes.Clear();
            _interrupt.Clear();
        }

        private void Initialize()
        {
            _chip.SignalCA();
            Control(R.SCB_EVENTS);
            ForgetPast();
        }

        private void Control(ushort command)
        {
            Put(Scb + R.SCB_COMMAND, command);
            _chip.SignalCA();
        }

        private static void MakeBlock(int index, int command)
        {
            uint block = Base + Block + (uint)(index * Descriptors);
            Put(block, 0);
            Put(block + R.CB_COMMAND, command);
            Put(block + R.CB_LINK_OFFSET, Block + ((index + 1) * Descriptors));
        }

        private void StartCommands()
        {
            Put(Scb + R.SCB_CBL_OFFSET, Block);
            Control(R.CUC_START);
        }

        private void RunCommand(int command, params byte[] parameters)
        {
            MakeBlock(0, command | R.CB_EL);
            PutBytes(Base + Block + R.CB_PARAMETERS, parameters);
            StartCommands();
            Assert.That(BlockStatus(0), Is.EqualTo(0xA000));
            Control(R.ACK_CNA | R.ACK_CX);
        }

        private void SetStation(byte[] address) => RunCommand(R.CMD_IA_SETUP, address);

        private void Configure(byte[] bytes) => RunCommand(R.CMD_CONFIGURE, bytes);

        private void SetMulticast(byte[] list, int count) => RunCommand(R.CMD_MC_SETUP, [(byte)count, 0, .. list]);

        private byte[] Dump()
        {
            RunCommand(R.CMD_DUMP, DumpArea & 0xFF, DumpArea >> 8);
            return s_ram.AsSpan((int)Base + DumpArea, 170).ToArray();
        }

        private static void MakeTransmit(byte[] destination, int length, ushort buffers)
        {
            MakeBlock(0, R.CMD_TRANSMIT | R.CB_EL);
            Put(Base + Block + R.TRANSMIT_TBD_OFFSET, buffers);
            PutBytes(Base + Block + R.TRANSMIT_DESTINATION_ADDRESS, destination);
            Put(Base + Block + R.TRANSMIT_LENGTH_FIELD, length);
        }

        private static void MakeTransmitBuffer(int index, byte[] data, bool last)
        {
            uint descriptor = Base + Buffer + (uint)(index * Descriptors);
            uint buffer = Data + (uint)(index * BufferStep);
            Put(descriptor, data.Length | (last ? R.TBD_EOF : 0));
            Put(descriptor + R.TBD_NEXT_BD_OFFSET, Buffer + ((index + 1) * Descriptors));
            Put(descriptor + R.TBD_BUFFER_ADDRESS, (int)buffer);
            Put(descriptor + R.TBD_BUFFER_ADDRESS + 2, (int)(buffer >> 16));
            PutBytes(buffer, data);
        }

        // The buffers are apart from those of the receiver.
        private void RunTransmit(byte[] destination, int length, byte[] data)
        {
            const ushort descriptor = 0x5000;
            const uint buffer = 0x18_0000;
            MakeTransmit(destination, length, descriptor);
            Put(Base + descriptor, data.Length | R.TBD_EOF);
            Put(Base + descriptor + R.TBD_BUFFER_ADDRESS, unchecked((ushort)buffer));
            Put(Base + descriptor + R.TBD_BUFFER_ADDRESS + 2, (int)(buffer >> 16));
            PutBytes(buffer, data);
            StartCommands();
        }

        private static void MakeReceiveArea(int frames, int buffers, int size)
        {
            for (int i = 0; i < frames; i++)
            {
                uint descriptor = Base + Frame + (uint)(i * Descriptors);
                bool last = i == frames - 1;
                Put(descriptor, 0);
                Put(descriptor + R.FD_COMMAND, last ? R.FD_EL : 0);
                Put(descriptor + R.FD_LINK_OFFSET, last ? R.OFFSET_NONE : Frame + ((i + 1) * Descriptors));
                Put(descriptor + R.FD_RBD_OFFSET, i == 0 ? Buffer : R.OFFSET_NONE);
            }

            for (int i = 0; i < buffers; i++)
            {
                uint descriptor = Base + Buffer + (uint)(i * Descriptors);
                uint buffer = Data + (uint)(i * BufferStep);
                bool last = i == buffers - 1;
                Put(descriptor, 0);
                Put(descriptor + R.RBD_NEXT_BD_OFFSET, last ? R.OFFSET_NONE : Buffer + ((i + 1) * Descriptors));
                Put(descriptor + R.RBD_BUFFER_ADDRESS, (int)buffer);
                Put(descriptor + R.RBD_BUFFER_ADDRESS + 2, (int)(buffer >> 16));
                Put(descriptor + R.RBD_EL_SIZE, size | (last ? R.RBD_EL : 0));
            }

            Put(Scb + R.SCB_RFA_OFFSET, Frame);
        }

        private void StartReceiver(int frames, int buffers, int size)
        {
            MakeReceiveArea(frames, buffers, size);
            Control(R.RUC_START);
        }

        private bool Receive(byte[] frame) => _chip.ReceivePacket(frame, 0, frame.Length);
    }
}
