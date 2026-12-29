//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun.Tests
{
    /// <summary>
    /// The DBRI's long pipes (T5900FC data sheet, pages 24 to 27 and 39 to 49) with the CS4215 (DS76F2) on
    /// the concentration highway: a list of buffers in memory played and recorded.
    /// </summary>
    [TestFixture]
    public sealed class SunDbriSoundTests
    {
        private const uint RegBase = 0x5001_0000u;
        private const uint IdBase = 0x5000_1000u;
        private const uint Cmd = 0xFF02_1000u;
        private const uint Q = 0xFF02_3000u;
        private const uint Td = 0xFF03_0000u;
        private const uint Data = 0xFF04_0000u;

        // Pipe 4 sends, pipe 5 receives. SDP: EOL interrupts (bit 17), underrun or no report (18), D for the
        // sending one (12), most significant bit first (11), pointer (10), clear (7).
        private const uint PlayPipe = 4;
        private const uint RecordPipe = 5;
        private const uint PlaySdp = 0x5006_1C80u | PlayPipe;
        private const uint RecordSdp = 0x5002_0C80u | RecordPipe;

        private const uint F = 1u << 31;
        private const uint B = 1u << 15;
        private const uint M = 1u << 14;

        // Pages 45 to 47: the bytes come out in the order of memory over a list of buffers that begin on odd
        // addresses, each descriptor gets TBC, and XCMP comes for a buffer with F and B only.
        [Test]
        public void AList_IsPlayed_ByteForByte()
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.Transmit(0, Data + 1, 5, F | B, 1);
            rig.Transmit(1, Data + 0x101, 200, 0, 2);
            rig.Transmit(2, Data + 0x203, 7, F | B, -1);
            List<short> wanted = new List<short>();
            for (int i = 0; i < 212; i++)
            {
                uint at = i < 5 ? Data + 1 + (uint)i : i < 205 ? Data + 0x101 + (uint)(i - 5) : Data + 0x203 + (uint)(i - 205);
                byte code = (byte)((i * 37) + 11);
                rig.PutByte(at, code);
                wanted.Add(G711.FromMuLaw(code));
            }
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));

            for (int i = 0; i < wanted.Count; i++)
            {
                rig.Dbri.Tick();
                Assert.That(rig.Codec.LeftSample, Is.EqualTo(wanted[i]), $"sample {i}");
                Assert.That(rig.Codec.RightSample, Is.EqualTo(wanted[i]), "mono drives both converters");
            }
            // Page 40: after the end of the list the last byte is repeated.
            rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.EqualTo(wanted[^1]));

            Assert.That(rig.Word(Td + 12), Is.EqualTo(1u));
            Assert.That(rig.Word(Td + 0x1C), Is.EqualTo(1u));
            Assert.That(rig.Word(Td + 0x2C), Is.EqualTo(1u));
            Assert.That(rig.Interrupts(), Is.EqualTo(new[]
            {
                Word(PlayPipe, 0x8, 0),
                Word(PlayPipe, 0x5, (Td + 0x28) & 0xFFFFFu),
                Word(PlayPipe, 0x8, 0),
            }));
        }

        // Page 27: CDP reads the pointer again after a NULL; before that it does nothing.
        [Test]
        public void AListMadeLonger_GoesOnWithACdp()
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.Transmit(0, Data, 100, F | B, -1);
            rig.Transmit(1, Data + 0x100, 3, F | B, -1);
            for (uint i = 0; i < 0x103; i++) rig.PutByte(Data + i, (byte)(0x80 + (i % 100)));
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));
            // The pipe holds 80 bytes, so the list has not ended yet.
            rig.Commands(0x6000_0000u | PlayPipe);
            for (int i = 0; i < 110; i++) rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.EqualTo(G711.FromMuLaw(0x80 + 99)));

            rig.Put(Td + 8, Td + 0x10);
            rig.Dbri.Tick();
            Assert.That(rig.Word(Td + 0x1C), Is.EqualTo(0u), "nothing is read again without a CDP");
            rig.Commands(0x6000_0000u | PlayPipe);
            rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.EqualTo(G711.FromMuLaw((byte)(0x80 + (0x100 % 100)))));
            Assert.That(rig.Word(Td + 0x1C), Is.EqualTo(1u));
        }

        // Page 26: an SDP with P, C and a NULL pointer stops at once, and one without C at the end of the
        // current frame.
        [TestCase(true)]
        [TestCase(false)]
        public void AnSdpWithANullPointer_Stops(bool clear)
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.Transmit(0, Data, 200, F, 1);
            rig.Transmit(1, Data + 0x200, 50, F, -1);
            for (uint i = 0; i < 0x300; i++) rig.PutByte(Data + i, (byte)(i < 0x200 ? 0x90 : 0xA0));
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));
            for (int i = 0; i < 10; i++) rig.Dbri.Tick();

            rig.Commands(clear ? PlaySdp : PlaySdp & ~0x80u, 0u);
            rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.EqualTo(clear ? G711.FromMuLaw(0xFF) : G711.FromMuLaw(0x90)));
            for (int i = 0; i < 300; i++) rig.Dbri.Tick();
            Assert.That(rig.Word(Td + 12), Is.EqualTo(clear ? 0u : 1u), "status of the buffer that was playing");
            Assert.That(rig.Word(Td + 0x1C), Is.EqualTo(0u), "the next buffer is not played");
            Assert.That(rig.Interrupts(), Is.EqualTo(new[] { Word(PlayPipe, 0x5, 0) }), "EOL with field 0 (page 40)");
        }

        // Page 39: MINT when the descriptor is read. Page 19: BO turns the bytes of a word round.
        [Test]
        public void TheMarkerInterrupt_AndTheByteOrder()
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.WriteRegister(0x04, SunDbri.Reg1BO);
            rig.Transmit(0, Data, 4, F | M, -1);
            rig.Put(Data, 0x8182_8384u);
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));
            Assert.That(rig.Interrupts()[0], Is.EqualTo(Word(PlayPipe, 0x2, Td & 0xFFFFFu)));
            byte[] order = { 0x84, 0x83, 0x82, 0x81 };
            for (int i = 0; i < 4; i++)
            {
                rig.Dbri.Tick();
                Assert.That(rig.Codec.LeftSample, Is.EqualTo(G711.FromMuLaw(order[i])));
            }
        }

        // 16-bit stereo at 48 kHz (control register 2: DFR 6, stereo): 4 bytes in every frame, left first,
        // and the scheduler gives 48,000 frames in a second.
        [Test]
        public void SixteenBitStereo_At48kHz_HasItsOwnFrameRate()
        {
            Rig rig = new Rig(format: 0x34, serial: 0x16);
            rig.Transmit(0, Data, 4000, F | B, -1);
            for (uint i = 0; i < 1000; i++) rig.Put(Data + (i * 4), ((i * 7) << 16) | (0xFFFF - (i * 3)));
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 32));
            rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.EqualTo(0));
            Assert.That(rig.Codec.RightSample, Is.EqualTo(-1));
            for (int i = 1; i < 1000; i++)
            {
                rig.Dbri.Tick();
                Assert.That(rig.Codec.LeftSample, Is.EqualTo((short)(i * 7)));
                Assert.That(rig.Codec.RightSample, Is.EqualTo((short)(0xFFFF - (i * 3))));
            }

            Assert.That(FramesInASecond(rig.Dbri), Is.EqualTo(48000).Within(1));
        }

        // 11.025 kHz comes from the other crystal, 16.9344 MHz (page 18), which the 24.576 MHz clock of the
        // scheduler does not divide: the frames still keep their number.
        [Test]
        public void AFrameRateOfTheOtherCrystal_KeepsItsNumberOfFrames()
        {
            Rig rig = new Rig(format: 0x09, serial: 0x26);
            rig.Run(PlaySdp, 0, rig.OutputSlot(PlayPipe, 8));
            Assert.That(FramesInASecond(rig.Dbri), Is.EqualTo(11025).Within(1));
        }

        // Pages 47, 48: what the codec records goes into the buffers; a full one gets F, C and its count, and
        // BRDY. After the end of the list bytes are lost, and the next buffer filled says so (OVRN, page 49).
        [Test]
        public void ARecording_FillsTheBuffers()
        {
            Rig rig = new Rig(format: 0x34, serial: 0x16);
            rig.Codec.LineInput.AudioInput = new Ramp(48000);
            rig.Receive(0, Data, 400, B, 1);
            rig.Receive(1, Data + 0x400, 400, B, -1);
            rig.Run(RecordSdp, Td, rig.InputSlot(RecordPipe, 32));
            for (int i = 0; i < 200; i++) rig.Dbri.Tick();

            Assert.That(rig.Word(Td), Is.EqualTo(F | (1u << 30) | (400u << 16)));
            Assert.That(rig.Word(Td + 0x10), Is.EqualTo(F | (1u << 30) | (400u << 16)));
            Assert.That(rig.Interrupts(), Is.EqualTo(new[]
            {
                Word(RecordPipe, 0x1, Td & 0xFFFFFu),
                Word(RecordPipe, 0x1, (Td + 0x10) & 0xFFFFFu),
                Word(RecordPipe, 0x5, (Td + 0x18) & 0xFFFFFu),
            }));
            // Equal rates, so each sample comes out as it went in: the ramp goes up by 5 for every frame.
            int before = Left(rig.Word(Data + 60 * 4));
            for (uint i = 61; i < 200; i++)
            {
                uint word = rig.Word(i < 100 ? Data + (i * 4) : Data + 0x400 + ((i - 100) * 4));
                Assert.That(Left(word), Is.EqualTo(before + 5), $"frame {i}");
                Assert.That((short)word, Is.EqualTo((short)Left(word)), "the recording feeds both channels");
                before = Left(word);
            }

            for (int i = 0; i < 10; i++) rig.Dbri.Tick();
            rig.Receive(2, Data + 0x800, 8, 0, -1);
            rig.Put(Td + 0x18, Td + 0x20);
            rig.Commands(0x6000_0000u | RecordPipe);
            for (int i = 0; i < 2; i++) rig.Dbri.Tick();
            Assert.That(rig.Word(Td + 0x20), Is.EqualTo(F | (1u << 30) | (8u << 16) | 0x8u));
        }

        // Page 57: a buffer nothing answers for stops the DBRI's own bus work; the machine goes on.
        [Test]
        public void ABufferThatIsNotThere_SetsMrrAndD()
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.Transmit(0, 0x1234_0000u, 100, F, -1);
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));
            rig.Dbri.Tick();
            Assert.That(rig.Dbri.Reg1 & SunDbri.Reg1MRR, Is.Not.Zero);
            Assert.That(rig.Dbri.Reg0 & SunDbri.Reg0D, Is.Not.Zero);
        }

        // A ring of empty descriptors may not hold the emulator.
        [Test]
        public void ARingOfEmptyBuffers_DoesNotHoldTheEmulator()
        {
            Rig rig = new Rig(format: 0x01, serial: 0x16);
            rig.Transmit(0, Data, 0, 0, 0);
            rig.Run(PlaySdp, Td, rig.OutputSlot(PlayPipe, 8));
            int before = rig.Reads;
            rig.Dbri.Tick();
            Assert.That(rig.Codec.LeftSample, Is.Zero);
            Assert.That(rig.Reads - before, Is.LessThan(1000), "the ring is left alone until the next frame");
        }

        private static int Left(uint word) => (short)(word >> 16);

        private static uint Word(uint channel, uint code, uint field) => 0x8000_0000u | (channel << 24) | (code << 20) | field;

        // One second on the scheduler's clock, in the sleeps the chip asks for.
        private static long FramesInASecond(SunDbri dbri)
        {
            dbri.AttachWake(() => { }, SunDbri.SchedulerClockHz);
            // The first frame still comes at the end of a wait of 125 us.
            dbri.Clock(new SchedulerTick(0, 0, dbri.ClocksUntilWork() + 1));
            long before = dbri.ChiFrames;
            long clocks = 0;
            while (clocks < (long)SunDbri.SchedulerClockHz)
            {
                long sleep = dbri.ClocksUntilWork() + 1;
                clocks += sleep;
                dbri.Clock(new SchedulerTick(0, clocks, sleep));
            }
            return dbri.ChiFrames - before;
        }

        // A recording that goes up by 5 of 32768 for every sample.
        private sealed class Ramp : IAudioInputSource
        {
            private int _next;

            public Ramp(int rate)
            {
                SampleRate = rate;
            }

            public int SampleRate { get; }

            public bool TryRead(out float sample)
            {
                sample = _next * 5 / 32768f;
                _next++;
                return true;
            }
        }

        // A DBRI and a codec in data mode, with a memory of words.
        private sealed class Rig
        {
            private readonly Dictionary<uint, uint> _memory = new Dictionary<uint, uint>();

            public Rig(byte format, byte serial)
            {
                Dbri = new SunDbri(RegBase, IdBase)
                {
                    DvmaReadWord = (uint address, out uint value) =>
                    {
                        Reads++;
                        return _memory.TryGetValue(address, out value) || address >= 0xFF00_0000u;
                    },
                    DvmaWriteWord = (address, value) =>
                    {
                        _memory[address] = value;
                        return true;
                    },
                };
                Codec = new Cs4215Codec();
                byte[] control = new byte[256];
                byte[] registers = { 0x04, format, serial, 0x00 };
                for (int bit = 0; bit < 32; bit++) control[bit] = (byte)((registers[bit / 8] >> (7 - (bit % 8))) & 1);
                Codec.ExchangeFrame(256, control, new byte[256]);
                Codec.SetPins(dataMode: true, resetLow: false, powerDown: false);
                // The calibration is over before the test begins.
                for (int i = 0; i < Cs4215Codec.CalibrationFrames; i++) Codec.ExchangeFrame(128, new byte[128], new byte[128]);
                Dbri.ChiDevice = Codec;
                WriteRegister(0x00, SunDbri.Reg0C | SunDbri.Reg0G);
            }

            public SunDbri Dbri { get; }

            /// <summary>The words the DBRI has read from memory.</summary>
            public int Reads { get; private set; }

            public Cs4215Codec Codec { get; }

            public uint Word(uint address) => _memory.TryGetValue(address, out uint value) ? value : 0u;

            public void Put(uint address, params uint[] words)
            {
                for (int i = 0; i < words.Length; i++) _memory[address + ((uint)i * 4)] = words[i];
            }

            public void PutByte(uint address, byte value)
            {
                int shift = (3 - (int)(address & 3)) * 8;
                _memory[address & ~3u] = (Word(address & ~3u) & ~(0xFFu << shift)) | ((uint)value << shift);
            }

            // Table 33: flags and count, buffer, next descriptor, status. A next of -1 is NULL.
            public void Transmit(int index, uint buffer, uint count, uint flags, int next)
                => Put(Td + ((uint)index * 16), flags | (count << 16), buffer, next < 0 ? 0u : Td + ((uint)next * 16), 0u);

            // Table 35: the flags and the size are in the fourth word.
            public void Receive(int index, uint buffer, uint size, uint flags, int next)
                => Put(Td + ((uint)index * 16), 0u, buffer, next < 0 ? 0u : Td + ((uint)next * 16), flags | size);

            public uint[] OutputSlot(uint pipe, uint bits) => new[] { 0x7001_8200u | pipe, 0u, (bits << 24) | (128u << 14) | 0x10u };

            public uint[] InputSlot(uint pipe, uint bits) => new[] { 0x7002_C000u | pipe, (bits << 24) | 0x10u, 0u };

            // The anchor, the interrupt queue, the pipe, its time slot, CDM with XEN and REN, CHI slave.
            public void Run(uint sdp, uint descriptor, uint[] slot)
            {
                Commands(0x3000_0000u, Q, 0x7003_C210u, 0x0000_1C10u, 0x0000_1C10u, sdp, descriptor,
                    slot[0], slot[1], slot[2], 0xE000_0007u, 0x9001_0000u);
            }

            public void Commands(params uint[] words)
            {
                Put(Cmd, words);
                Put(Cmd + ((uint)words.Length * 4), 0u);
                WriteRegister(0x20, Cmd);
            }

            public uint[] Interrupts()
            {
                List<uint> words = new List<uint>();
                for (uint at = Q + 4; Word(at) != 0; at += 4) words.Add(Word(at));
                return words.ToArray();
            }

            public void WriteRegister(uint offset, uint value)
            {
                for (int i = 0; i < 4; i++) Dbri.WriteByte(RegBase + offset + (uint)i, (byte)(value >> ((3 - i) * 8)));
            }
        }
    }
}
