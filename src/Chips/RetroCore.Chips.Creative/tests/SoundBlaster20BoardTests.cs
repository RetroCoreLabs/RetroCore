//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.CPU.MCS51;

namespace RetroCore.Chips.Creative.Tests
{
    /// <summary>
    /// The wiring between the 8051 and the PC side of the Sound Blaster 2.0, tested with small
    /// 8051 programs written for each test (not Creative's program): the reset latch, the two
    /// mailboxes and their flags, the status bits, the interrupt and DMA request flip-flops, the
    /// DAC and the mute pin, and the parts that must fail loudly. The wiring is the Snark Barker
    /// board file's (see the sources in SoundBlaster20.cs).
    /// </summary>
    [TestFixture]
    public class SoundBlaster20BoardTests
    {
        private const uint Base = 0x220;

        // ── Tests ──

        /// <summary>
        /// Holding the reset port at 1 for 3 microseconds and then 0 restarts the 8051 at 0000h;
        /// its MOVX write sets bit 7 of base + Eh, base + Ah gives the byte, and the read clears
        /// the bit again.
        /// </summary>
        [Test]
        public void Reset_ThenTheDspsByte_ShowsAtReadData_AndTheReadClearsDataAvailable()
        {
            // MOV A,#AAh / MOVX @R0,A / SJMP $
            (SoundBlaster20 card, TestSlot slot) = Fit(0x74, 0xAA, 0xF2, 0x80, 0xFE);
            Run(card, 10);
            slot.In(Base + 0xA);   // empty the mailbox the program filled after the power-on reset
            Assert.That(slot.In(Base + 0xE) & 0x80, Is.EqualTo(0), "no byte waits after the read");

            slot.Out(Base + 0x6, 1);
            Run(card, 3);
            Assert.That(card.DspInReset, Is.True);
            slot.Out(Base + 0x6, 0);
            Run(card, 10);

            Assert.That(slot.In(Base + 0xE), Is.EqualTo(0xFF), "DAV_PC in bit 7, bits 0-6 not driven");
            Assert.That(slot.In(Base + 0xA), Is.EqualTo(0xAA));
            Assert.That(slot.In(Base + 0xE), Is.EqualTo(0x7F));
        }

        /// <summary>
        /// A reset pulse shorter than two 8051 machine cycles fails loudly (MCS-51 User's Manual,
        /// page 3-26).
        /// </summary>
        [Test]
        public void ResetPulseShorterThanTwoMachineCycles_FailsLoudly()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit(0x80, 0xFE);
            slot.Out(Base + 0x6, 1);
            Run(card, 1);
            Assert.Throws<SoundBlaster20NotModeledException>(() => slot.Out(Base + 0x6, 0));
        }

        /// <summary>
        /// Base + Ch bit 7 is DSP_BUSY OR DAV_DSP: high after reset (P3.3 high), low once the
        /// program clears P3.3, high again the moment the PC writes, low once the program has
        /// taken the byte with MOVX. The byte reaches P1 (the DAC), and the program's answer comes
        /// back at base + Ah.
        /// </summary>
        [Test]
        public void WriteBufferStatus_IsBusyOrByteNotTaken_AndTheByteReachesTheDsp()
        {
            // 0: CLR P3.3 / 2: JNB P2.7,2 / 5: MOVX A,@R0 / 6: MOV P1,A / 8: INC A / 9: MOVX @R0,A / A: SJMP 2
            (SoundBlaster20 card, TestSlot slot) = Fit(0xC2, 0xB3, 0x30, 0xA7, 0xFD, 0xE2, 0xF5, 0x90, 0x04, 0xF2, 0x80, 0xF6);
            Assert.That(slot.In(Base + 0xC) & 0x80, Is.EqualTo(0x80), "busy straight after reset: P3.3 is high");
            Run(card, 5);
            Assert.That(slot.In(Base + 0xC), Is.EqualTo(0x7F), "ready: not busy, nothing waiting");

            slot.Out(Base + 0xC, 0x5A);
            Assert.That(slot.In(Base + 0xC) & 0x80, Is.EqualTo(0x80), "the byte is not taken yet");
            Run(card, 10);

            Assert.That(slot.In(Base + 0xC) & 0x80, Is.EqualTo(0), "the program took the byte");
            Assert.That(card.Dac.LastCode, Is.EqualTo(0x5A), "P1 drives the DAC");
            Assert.That(slot.In(Base + 0xA), Is.EqualTo(0x5B));
        }

        /// <summary>
        /// The odd port of each pair does the same as the even one (A0 is not decoded), and the
        /// window at 380h reaches the same functions.
        /// </summary>
        [Test]
        public void OddPortsAndThe380hWindow_ReachTheSameFunctions()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit(0xC2, 0xB3, 0x30, 0xA7, 0xFD, 0xE2, 0xF5, 0x90, 0x04, 0xF2, 0x80, 0xF6);
            Run(card, 5);
            slot.Out(Base + 0xD, 0x10);
            Run(card, 10);
            Assert.That(slot.In(0x38F) & 0x80, Is.EqualTo(0x80), "data waits, seen at 38Fh");
            Assert.That(slot.In(0x38B), Is.EqualTo(0x11), "read at 38Bh");
        }

        /// <summary>
        /// A rising edge of IREQUEST# (P3.2) raises the jumpered IRQ line; a read of base + Eh
        /// lowers it.
        /// </summary>
        [Test]
        public void IrequestRisingEdge_RaisesTheIrq_AndReadingDataAvailableClearsIt()
        {
            // CLR P3.2 / SETB P3.2 / SJMP $
            (SoundBlaster20 card, TestSlot slot) = Fit(0xC2, 0xB2, 0xD2, 0xB2, 0x80, 0xFE);
            Run(card, 1);
            Assert.That(slot.Irq(7), Is.False, "the falling edge does nothing");
            Run(card, 1);
            Assert.That(slot.Irq(7), Is.True, "IRQ 7, the factory jumper");
            Assert.That(card.InterruptAsserted, Is.True);

            slot.In(Base + 0xE);

            Assert.That(slot.Irq(7), Is.False);
        }

        /// <summary>
        /// With DMA_EN# (P3.4) low a rising edge of DREQUEST (P3.5) drives DRQ1; the DMA write
        /// cycle fills the mailbox, clears the request, and the program plays the byte on the DAC.
        /// </summary>
        [Test]
        public void DmaRequestWithDmaEnabled_DrivesDrq1_AndTheDmaByteReachesTheDac()
        {
            // 0: CLR P3.4 / 2: CLR P3.5 / 4: SETB P3.5 / 6: CLR P3.5 / 8: JNB P2.7,8 / B: MOVX A,@R0 / C: MOV P1,A / E: SJMP 4
            (SoundBlaster20 card, TestSlot slot) = Fit(0xC2, 0xB4, 0xC2, 0xB5, 0xD2, 0xB5, 0xC2, 0xB5, 0x30, 0xA7, 0xFD, 0xE2, 0xF5, 0x90, 0x80, 0xF4);
            Run(card, 6);
            Assert.That(slot.Drq(SoundBlaster20.DmaChannel), Is.True);
            Assert.That(slot.Dma[SoundBlaster20.DmaChannel], Is.SameAs(card));

            card.DmaWrite(0x33);
            Assert.That(slot.Drq(SoundBlaster20.DmaChannel), Is.False, "the acknowledge clears the request");
            Run(card, 10);

            Assert.That(card.Dac.LastCode, Is.EqualTo(0x33));
            Assert.That(slot.DmaRequestEdges[SoundBlaster20.DmaChannel], Is.EqualTo(2), "the program asked again");
        }

        /// <summary>
        /// With DMA_EN# high the request flip-flop does not reach DRQ1 and a DMA cycle is not
        /// seen by the card.
        /// </summary>
        [Test]
        public void DmaRequestWithDmaDisabled_DoesNotReachTheBus()
        {
            // CLR P3.5 / SETB P3.5 (a rising edge with DMA_EN# still high) / SJMP $
            (SoundBlaster20 card, TestSlot slot) = Fit(0xC2, 0xB5, 0xD2, 0xB5, 0x80, 0xFE);
            Run(card, 4);
            Assert.That(slot.Drq(SoundBlaster20.DmaChannel), Is.False);

            card.DmaWrite(0x44);

            Assert.That(card.ToDspLatch, Is.Not.EqualTo(0x44));
            Assert.That(card.DmaRead(), Is.EqualTo(0xFF), "nothing drives the bus");
        }

        /// <summary>
        /// P2.0 (MUTE_EN) is high after reset, so the DAC is muted; the program clearing it unmutes.
        /// </summary>
        [Test]
        public void MutePin_IsOnAfterReset_AndTheProgramTurnsItOff()
        {
            // SJMP +0 (two machine cycles) / CLR P2.0 / SJMP $
            (SoundBlaster20 card, TestSlot slot) = Fit(0x80, 0x00, 0xC2, 0xA0, 0x80, 0xFE);
            Run(card, 1);
            Assert.That(card.Dac.Muted, Is.True);
            Run(card, 2);
            Assert.That(card.Dac.Muted, Is.False);
        }

        /// <summary>
        /// The microphone comparator on P2.5 is high while the DAC's output is above the recorded
        /// level and low otherwise: the program puts 90h on the DAC (+0.125 of full scale) and
        /// sends P2 to the PC.
        /// </summary>
        [Test]
        public void MicrophoneComparator_IsHigh_WhileTheDacIsAboveTheInput()
        {
            // MOV P1,#90h / MOV A,P2 / MOVX @R0,A / SJMP $
            byte[] program = { 0x75, 0x90, 0x90, 0xE5, 0xA0, 0xF2, 0x80, 0xFE };
            (SoundBlaster20 below, TestSlot belowSlot) = Fit(program);
            below.MicrophoneLevel = 0.0f;
            Run(below, 10);
            Assert.That(belowSlot.In(Base + 0xA) & 0x20, Is.EqualTo(0x20), "input 0 is below the DAC's +0.125");

            (SoundBlaster20 above, TestSlot aboveSlot) = Fit(program);
            above.MicrophoneLevel = 0.5f;
            Run(above, 10);
            Assert.That(aboveSlot.In(Base + 0xA) & 0x20, Is.EqualTo(0x00), "input 0.5 is above the DAC's +0.125");
        }

        /// <summary>
        /// A byte given to MIDI IN reaches the 8051's serial port as a frame at 31.25 kbaud: the
        /// program sets the port up as Creative's does (mode 1, timer 1 reload FEh, SMOD), waits
        /// for RI and sends SBUF to the PC.
        /// </summary>
        [Test]
        public void MidiIn_ReachesTheSerialPort_At31250Baud()
        {
            // MOV PCON,#80h / MOV SCON,#50h / MOV TH1,#FEh / MOV TL1,#FEh / MOV TMOD,#20h /
            // SETB TR1 / JNB RI,$ / MOV A,SBUF / MOVX @R0,A / SJMP $
            (SoundBlaster20 card, TestSlot slot) = Fit(0x75, 0x87, 0x80, 0x75, 0x98, 0x50, 0x75, 0x8D, 0xFE,
                0x75, 0x8B, 0xFE, 0x75, 0x89, 0x20, 0xD2, 0x8E, 0x30, 0x98, 0xFD, 0xE5, 0x99, 0xF2, 0x80, 0xFE);
            Run(card, 50);
            card.MidiIn(0x93);
            Assert.That(card.MidiInPending, Is.EqualTo(1));
            // Ten bits of 32 microseconds each, and a little for the program.
            Run(card, 10 * 32 + 20);
            Assert.That(card.MidiInPending, Is.EqualTo(0));
            Assert.That(slot.In(Base + 0xE) & 0x80, Is.EqualTo(0x80), "the program has sent the byte to the PC");
            Assert.That(slot.In(Base + 0xA), Is.EqualTo(0x93));
        }

        /// <summary>
        /// A byte the program writes to SBUF comes out as a MIDI OUT byte.
        /// </summary>
        [Test]
        public void SerialPortByte_GoesOutOnMidiOut()
        {
            // MOV PCON,#80h / MOV SCON,#50h / MOV TH1,#FEh / MOV TL1,#FEh / MOV TMOD,#20h /
            // SETB TR1 / MOV SBUF,#C5h / SJMP $
            (SoundBlaster20 card, _) = Fit(0x75, 0x87, 0x80, 0x75, 0x98, 0x50, 0x75, 0x8D, 0xFE,
                0x75, 0x8B, 0xFE, 0x75, 0x89, 0x20, 0xD2, 0x8E, 0x75, 0x99, 0xC5, 0x80, 0xFE);
            System.Collections.Generic.List<byte> sent = new System.Collections.Generic.List<byte>();
            card.MidiByteSent += sent.Add;
            Run(card, 20 + 10 * 32 + 40);
            Assert.That(sent, Is.EqualTo(new byte[] { 0xC5 }));
        }

        /// <summary>
        /// The C/MS sockets are empty as the card leaves the factory (User Reference Manual 1.5,
        /// sections 4.3 and 9.5): a write there changes nothing on the card, and every port nothing
        /// answers reads FFh.
        /// </summary>
        [Test]
        public void EmptyCmsSockets_TakeNothing_AndUnansweredPortsReadFF()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit(0x80, 0xFE);
            for (int offset = 0; offset <= 5; offset++)
            {
                slot.Out((ushort)(Base + offset), 0x5A);
            }
            for (int offset = 0; offset <= 7; offset++)
            {
                Assert.That(slot.In((ushort)(Base + offset)), Is.EqualTo(0xFF), "base + " + offset.ToString("X") + "h");
            }
            Assert.That(card.DspInReset, Is.False, "the C/MS writes did not reach the reset latch");
            Assert.That(card.InterruptAsserted, Is.False);
        }

        /// <summary>
        /// The FM chip answers at base + 8h and 388h: both reach the same YM3812.
        /// </summary>
        [Test]
        public void FmChip_AnswersAtBasePlus8_AndAt388h()
        {
            (SoundBlaster20 card, TestSlot slot) = Fit(0x80, 0xFE);
            Assert.That(slot.In(0x388), Is.EqualTo(card.Fm.ReadStatus()));
            Assert.That(slot.In(Base + 0x8), Is.EqualTo(card.Fm.ReadStatus()));
        }

        /// <summary>
        /// The card claims its 16 ports, the window at 380h, the jumpered IRQ and DMA 1, and is
        /// clocked once per 8051 machine cycle.
        /// </summary>
        [Test]
        public void Resources_AndClock_FollowTheJumpers()
        {
            SoundBlaster20 card = new SoundBlaster20();
            IsaJumperSettings settings = IsaJumperSettings.Defaults(typeof(SoundBlaster20));
            settings.Set(SoundBlaster20.IoJumper, "240");
            settings.Set(SoundBlaster20.IrqJumper, "5");
            IsaResources resources = card.GetResources(settings);

            Assert.That(resources.CoversPorts(0x240, 0x24F), Is.True);
            Assert.That(resources.CoversPorts(0x380, 0x38F), Is.True);
            Assert.That(resources.CoversPorts(0x220, 0x220), Is.False);
            Assert.That(resources.HasDma(1), Is.True);
            Assert.That(SoundBlaster20.IrqLine(IsaJumperSettings.Defaults(typeof(SoundBlaster20))), Is.EqualTo(7), "factory IRQ 7");

            TestSlot slot = new TestSlot();
            card.Install(slot, settings, Rom(0x80, 0xFE));
            Assert.That(slot.Clocks[0].Value, Is.EqualTo(1_000_000.0), "12 MHz crystal, 12 periods a machine cycle");
            Assert.That(slot.Sounds.Contains(card.Dac) && slot.Sounds.Contains(card.Fm), Is.True);
        }

        /// <summary>
        /// Without its DSP program the card refuses to go in, and says which file it wanted.
        /// </summary>
        [Test]
        public void Install_WithoutTheDspProgram_Refuses()
        {
            SoundBlaster20 card = new SoundBlaster20();
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() =>
                card.Install(new TestSlot(), IsaJumperSettings.Defaults(typeof(SoundBlaster20)), IsaCardRoms.Empty))!;
            Assert.That(ex.Message, Does.Contain(SoundBlaster20.DspRomFile));
        }

        // ── Helpers ──

        // A 4 KB ROM with the program at 0000h and FFh after it.
        internal static IsaCardRoms Rom(params byte[] program)
        {
            byte[] image = new byte[SoundBlaster20.DspRomSize];
            Array.Fill(image, (byte)0xFF);
            Array.Copy(program, image, program.Length);
            IsaCardRoms roms = new IsaCardRoms();
            roms.Add(SoundBlaster20.DspRomSlot, image);
            return roms;
        }

        // The card with a program, fitted at the factory jumpers in a test slot.
        internal static (SoundBlaster20 Card, TestSlot Slot) Fit(params byte[] program)
        {
            SoundBlaster20 card = new SoundBlaster20();
            TestSlot slot = new TestSlot();
            card.Install(slot, IsaJumperSettings.Defaults(typeof(SoundBlaster20)), Rom(program));
            return (card, slot);
        }

        // Machine cycles of the 8051 (microseconds).
        internal static void Run(SoundBlaster20 card, int machineCycles)
        {
            SchedulerTick tick = default;
            for (int i = 0; i < machineCycles; i++)
            {
                card.Clock(in tick);
            }
        }
    }
}
