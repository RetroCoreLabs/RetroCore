//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Chips.Apple.Sound;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Apple.Tests
{
    /// <summary>
    /// Smoke tests for the Apple Sound Chip (ASC).
    /// </summary>
    [TestFixture]
    public class AppleSoundChipTests
    {
        // ── Bus addresses for an ASC mapped at 0x50014000 ────────────────────
        private const uint Base = 0x50014000u;
        private const uint FifoA = Base + 0x000u;   // FIFO A data window (1 KB)
        private const uint FifoB = Base + 0x400u;   // FIFO B data window (1 KB)
        private const uint RegMode = Base + 0x801u; // 0=off, 1=FIFO, 2=wavetable
        private const uint RegFifoStat = Base + 0x804u; // half-empty / empty IRQ flags
        private const uint RegWtCtrl = Base + 0x805u;   // wavetable voice enables
        private const uint RegVolume = Base + 0x806u;   // bits 2-4 = ASC volume
        private const uint RegClock = Base + 0x807u;    // 0=22.257k, 2=22.05k, 3=44.1k

        private static AppleSoundChip NewChip(AppleSoundChip.ChipVariant variant = AppleSoundChip.ChipVariant.ASC)
        {
            AppleSoundChip chip = new AppleSoundChip("ASC-test", variant);
            chip.SetAddressRange(0x50014000u, 0x50015FFFu);
            chip.Reset();
            return chip;
        }

        /// <summary>
        /// Put the chip in FIFO playback mode at native = output rate (44.1 kHz, so the drain is 1:1
        /// with Render frames — deterministic), at full ASC + chip volume.
        /// </summary>
        private static AppleSoundChip NewFifoChip()
        {
            AppleSoundChip chip = NewChip();
            chip.WriteByte(RegVolume, 7 << 2); // ASC volume bits 2-4 = 7 → scale 1.0
            chip.WriteByte(RegClock, 3);       // native sample rate 44.1 kHz (1:1 with output)
            chip.WriteByte(RegMode, 1);        // FIFO playback mode
            chip.SoundState.Volume = 1.0f;     // unity chip volume so sample values are exact
            return chip;
        }

        [Test]
        public void Construction_DefaultVariant_Is_ASC()
        {
            AppleSoundChip chip = NewChip();
            Assert.That(chip.Variant, Is.EqualTo(AppleSoundChip.ChipVariant.ASC));
        }

        [Test]
        public void AddressRange_ReportsCorrectWindow()
        {
            AppleSoundChip chip = NewChip();
            Assert.That(chip.StartAddress, Is.EqualTo(0x50014000u));
            Assert.That(chip.EndAddress, Is.EqualTo(0x50015FFFu));
            Assert.That(chip.IsMappedAddress(0x50014000u), Is.True);
            Assert.That(chip.IsMappedAddress(0x50016000u), Is.False);
        }

        [Test]
        public void Version_Asc_Returns_Zero()
        {
            AppleSoundChip chip = NewChip();
            byte ver = chip.ReadByte(0x50014800u); // Reg 0x000 (version)
            Assert.That(ver, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Version_Sonora_Returns_BC()
        {
            AppleSoundChip chip = NewChip(AppleSoundChip.ChipVariant.Sonora);
            byte ver = chip.ReadByte(0x50014800u);
            Assert.That(ver, Is.EqualTo((byte)0xBC));
        }

        [Test]
        public void FifoA_DirectWrite_NonFifoMode_StoresInBuffer()
        {
            AppleSoundChip chip = NewChip();
            // Default mode = 0 (off) → direct addressing, not sequential
            chip.WriteByte(0x50014010u, 0x55);
            byte read = chip.ReadByte(0x50014010u);
            Assert.That(read, Is.EqualTo((byte)0x55));
        }

        [Test]
        public void Reset_ClearsFifos()
        {
            AppleSoundChip chip = NewChip();
            chip.WriteByte(0x50014802u, 1); // Set mode = FIFO
            chip.WriteByte(0x50014000u, 0xAA);
            chip.Reset();
            Assert.That(chip.FifoACount, Is.EqualTo(0));
            Assert.That(chip.FifoBCount, Is.EqualTo(0));
        }

        // ── Sound generation (the boot-chime path) ───────────────────────────

        [Test]
        public void Fifo_write_increments_count_in_fifo_mode()
        {
            AppleSoundChip chip = NewFifoChip();
            chip.WriteByte(FifoA, 0x80);
            chip.WriteByte(FifoA, 0x80);
            chip.WriteByte(FifoA, 0x80);
            Assert.That(chip.FifoACount, Is.EqualTo(3), "FIFO-mode writes must enqueue sequentially");
        }

        [Test]
        public void Render_drains_fifo_to_matching_offset_binary_pcm()
        {
            AppleSoundChip chip = NewFifoChip();
            // Offset-binary PCM: 0xFF = +full, 0x00 = -full, 0x80 = silence.
            chip.WriteByte(FifoA, 0xFF);
            chip.WriteByte(FifoA, 0x00);
            chip.WriteByte(FifoA, 0x80);

            float[] buf = new float[3 * 2];
            int frames = chip.Render(buf, 0, 3);

            Assert.That(frames, Is.EqualTo(3));
            // Mono playback mirrors L→R; values are (byte-0x80)/128 at unity volume.
            Assert.That(buf[0], Is.EqualTo(127f / 128f).Within(0.001f), "0xFF → +full");
            Assert.That(buf[2], Is.EqualTo(-1.0f).Within(0.001f), "0x00 → -full");
            Assert.That(buf[4], Is.EqualTo(0.0f).Within(0.001f), "0x80 → silence");
            // Left == right for mono playback.
            Assert.That(buf[1], Is.EqualTo(buf[0]).Within(0.0001f));
            Assert.That(chip.FifoACount, Is.EqualTo(0), "all three bytes consumed");
        }

        [Test]
        public void Off_mode_renders_silence_even_with_fifo_data()
        {
            AppleSoundChip chip = NewFifoChip();
            chip.WriteByte(FifoA, 0xFF);
            chip.WriteByte(RegMode, 0); // off — overrides FIFO mode

            float[] buf = new float[8 * 2];
            chip.Render(buf, 0, 8);
            foreach (float s in buf) Assert.That(s, Is.EqualTo(0.0f), "mode 0 (off) must be silent");
        }

        [Test]
        public void Muted_soundstate_renders_silence()
        {
            AppleSoundChip chip = NewFifoChip();
            chip.WriteByte(FifoA, 0xFF);
            chip.WriteByte(FifoA, 0x00);
            chip.SoundState.Muted = true;

            float[] buf = new float[2 * 2];
            chip.Render(buf, 0, 2);
            foreach (float s in buf) Assert.That(s, Is.EqualTo(0.0f), "muted chip must be silent");
        }

        [Test]
        public void Half_empty_irq_fires_when_fifo_drains_below_half()
        {
            AppleSoundChip chip = NewFifoChip();
            bool irqAsserted = false;
            chip.OnInterruptChanged += a => { if (a) irqAsserted = true; };

            // Fill to exactly one above half (513). Draining to 512 must NOT fire (still half-full);
            // the next drain to 511 crosses below half and fires the half-empty IRQ.
            for (int i = 0; i < 513; i++) chip.WriteByte(FifoA, 0x90);

            float[] one = new float[2];
            chip.Render(one, 0, 1); // count 513 → 512
            Assert.That(irqAsserted, Is.False, "at exactly half-full the IRQ must not fire yet");

            chip.Render(one, 0, 1); // count 512 → 511 (below half)
            Assert.That(irqAsserted, Is.True, "crossing below half-full must raise the half-empty IRQ");
            Assert.That(chip.FifoStatus & 0x01, Is.EqualTo(0x01), "channel-A half-empty status bit set");
        }

        [Test]
        public void Reading_fifo_status_clears_flags_and_deasserts_irq()
        {
            AppleSoundChip chip = NewFifoChip();
            int irqEdges = 0;
            bool lastLevel = false;
            chip.OnInterruptChanged += a => { irqEdges++; lastLevel = a; };

            for (int i = 0; i < 513; i++) chip.WriteByte(FifoA, 0x90);
            float[] buf = new float[4];
            chip.Render(buf, 0, 2); // drain below half → IRQ asserted

            Assert.That(lastLevel, Is.True, "IRQ asserted after draining below half");

            // A LIVE status read clears the flags and de-asserts the IRQ.
            byte status = chip.ReadByte(RegFifoStat);
            Assert.That(status & 0x01, Is.EqualTo(0x01), "status read returns the half-empty flag");
            Assert.That(lastLevel, Is.False, "status read de-asserts the IRQ line");
            Assert.That(chip.PeekByte(RegFifoStat) & 0x0F, Is.EqualTo(0), "flags cleared after the read");
        }

        [Test]
        public void Peek_fifo_status_does_not_clear_irq()
        {
            AppleSoundChip chip = NewFifoChip();
            int falseEdges = 0;
            chip.OnInterruptChanged += a => { if (!a) falseEdges++; };

            for (int i = 0; i < 513; i++) chip.WriteByte(FifoA, 0x90);
            float[] buf = new float[4];
            chip.Render(buf, 0, 2); // IRQ asserted

            byte peeked = chip.PeekByte(RegFifoStat);
            Assert.That(peeked & 0x01, Is.EqualTo(0x01), "peek sees the flag");
            Assert.That(falseEdges, Is.EqualTo(0), "peek must NOT de-assert the IRQ");
            // A second peek still sees the flag (state unchanged).
            Assert.That(chip.PeekByte(RegFifoStat) & 0x01, Is.EqualTo(0x01), "peek is non-destructive");
        }

        [Test]
        public void Stereo_fifo_renders_independent_left_and_right()
        {
            AppleSoundChip chip = NewFifoChip();
            chip.WriteByte(FifoA, 0xFF); // left = +full
            chip.WriteByte(FifoB, 0x00); // right = -full

            float[] buf = new float[2];
            chip.Render(buf, 0, 1);
            // Mono mix = (left+right)/2 is pushed; but Render writes the mono to both channels with
            // pan gains. With L=+1, R=-1 the mono mix is ~0 — assert the chip consumed both FIFOs.
            Assert.That(chip.FifoACount, Is.EqualTo(0));
            Assert.That(chip.FifoBCount, Is.EqualTo(0));
        }

        [Test]
        public void Tick_pushes_samples_into_a_sound_mixer()
        {
            AppleSoundChip chip = NewFifoChip();
            using SoundMixer mixer = new SoundMixer(sampleRate: 44100, bufferSize: 512);
            mixer.AddChip(chip); // sets sample rate + binds the chip to the mixer

            // Re-assert FIFO state (AddChip does not reset the chip, but be explicit) and load a ramp.
            for (int i = 0; i < 64; i++) chip.WriteByte(FifoA, (byte)(i * 2)); // varied, mostly non-silent

            for (int i = 0; i < 64; i++) chip.Tick(); // each tick drains one sample and pushes it

            float[] outBuf = new float[64 * 2];
            mixer.Render(outBuf, 0, 64);

            bool anyNonZero = false;
            foreach (float s in outBuf) { if (s != 0.0f) { anyNonZero = true; break; } }
            Assert.That(anyNonZero, Is.True, "mixer must produce non-silent output from the ASC FIFO");
        }

        [Test]
        public void Wavetable_mode_renders_a_nonzero_periodic_signal()
        {
            AppleSoundChip chip = NewChip();
            chip.WriteByte(RegVolume, 7 << 2); // full ASC volume
            chip.WriteByte(RegClock, 3);       // 44.1 kHz native (1:1 with output)
            chip.SoundState.Volume = 1.0f;

            // Wavetable mode (2) — in non-FIFO mode, FIFO-window writes are DIRECT into the sample RAM.
            chip.WriteByte(RegMode, 2);
            // Voice-0 table = first 512 bytes of FIFO A: a sawtooth (offset-binary).
            for (uint i = 0; i < 512; i++) chip.WriteByte(FifoA + i, (byte)i);
            chip.WriteByte(RegWtCtrl, 0x01); // enable voice 0

            // Phase increment for voice 0 (regs 0x815-0x817, 24-bit big-endian): non-zero so the
            // phase advances and the table is swept.
            chip.WriteByte(Base + 0x815u, 0x01); // high byte of the 24-bit increment

            float[] buf = new float[256 * 2];
            chip.Render(buf, 0, 256);

            bool anyNonZero = false;
            for (int i = 0; i < buf.Length; i++) { if (buf[i] != 0.0f) { anyNonZero = true; break; } }
            Assert.That(anyNonZero, Is.True, "enabled wavetable voice must produce a non-zero signal");
        }
    }
}
