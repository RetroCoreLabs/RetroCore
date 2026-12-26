//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.MacClassic.Sound
{
    /// <summary>
    /// The sound output of the Macintosh 128K, 512K, Plus and SE: one 8-bit sample per scan line
    /// from the sound buffer in RAM, turned into a pulse whose width is the sample, integrated to
    /// a voltage, attenuated by the VIA's three volume bits and switched by the VIA's sound-enable
    /// bit, then driven to the speaker.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The facts, from Apple's documents (the full list is in
    /// <c>docs/hardware/MAC-COMPACT-SOUND-SPEC-NOTES.md</c>):
    /// </para>
    ///  - The board reads one 16-bit word of the sound buffer at the start of every horizontal
    ///    blanking interval, 370 per frame at 60.147 Hz, so the sample rate is 15,667,200 / 704 =
    ///    22,254.5 Hz (Guide to the Macintosh Family Hardware, 2nd edition, chapter 13 p. 430-431;
    ///    Inside Macintosh III p. III-21).
    ///  - The high byte of the word is the sample, an unsigned value whose rest level is $80;
    ///    the low byte is the 400K drive's speed value and is not sound (Guide ch. 13 p. 430;
    ///    Inside Macintosh II p. II-224; the ROM's own beep ends by filling the buffer with $80).
    ///  - The general logic makes one pulse per line whose width is proportional to the sample,
    ///    and the analogue stage integrates the pulse train into a smoothly varying waveform
    ///    (Guide ch. 13 p. 430-431; ch. 2 p. 71). Here the pulse is taken as integrated over its
    ///    own line: the line's output level is the sample's fraction of full scale, centred on the
    ///    $80 rest level.
    ///  - Volume is VIA port A bits 2-0, 7 the loudest (Guide Table 4-2 p. 160, ch. 13 p. 431).
    ///    On the 128K/512K board the three bits close analogue switches that add resistors to a
    ///    summing node: 470 kΩ always, plus 470 kΩ (bit 0), 150 kΩ (bit 1) and 68 kΩ (bit 2)
    ///    (Apple 128K/512K logic board schematic). The eight gains below are the conductances
    ///    that network gives, relative to all three closed. No Apple text gives the law and the
    ///    levels have not been measured on a machine; see BUGS.md.
    ///  - Sound enable is VIA port B bit 7: 0 = sound on, 1 = off (Guide Table 4-11 p. 168;
    ///    Inside Macintosh III p. III-21). VIA timer 1 can toggle that pin, which is how the Sound
    ///    Driver makes its square-wave beeps (Inside Macintosh III p. III-22), so the machine
    ///    samples the pin's level at every line rather than the register the ROM wrote.
    ///  - The SE has only the main buffer and its own custom logic doing the same fetch and pulse
    ///    (Guide ch. 13 p. 429, 431); the machine decides which buffer to read.
    /// <para>
    /// Timing is the machine's: every call gives the scheduler tick the line began at, and the
    /// shared <see cref="AudioResampler"/> turns the stepped line levels into host-rate samples
    /// pushed into the mixer, so the pitch is set by the machine's scan-line clock and not by the
    /// host. The speaker drive level is a listening level, not a measured voltage.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Macintosh sound output",
        Description = "One 8-bit sample per scan line from the sound buffer, pulse-width modulated, integrated, attenuated by the VIA's three volume bits and switched by VIA PB7",
        Manufacturer = "Apple",
        PartNumber = "N/A",
        Year = 1984,
        Channels = 1,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = false)]
    public sealed class MacCompactSound : IChip, ISoundChip
    {
        /// <summary>
        /// Lines in one frame, which is also the number of samples in the sound buffer.
        /// </summary>
        public const int SamplesPerFrame = 370;

        /// <summary>
        /// The sample value that is silence: the ROM's own beep ends by filling the buffer with it.
        /// </summary>
        public const byte RestLevel = 0x80;

        /// <summary>
        /// The speaker drive: a full-scale sample at volume 7 reaches this level in the mixer. A
        /// listening level chosen for the host, not a voltage measured on a machine.
        /// </summary>
        public const float OutputScale = 0.6f;

        // The summing network on the 128K/512K logic board, in kΩ: one resistor always in, and
        // one per volume bit added by a CD4016 analogue switch. Bit 2 is the most significant.
        private const float AlwaysKOhm = 470f;
        private const float Bit0KOhm = 470f;
        private const float Bit1KOhm = 150f;
        private const float Bit2KOhm = 68f;

        // Gain for each 3-bit volume value, relative to volume 7: the conductance into the
        // summing node with the switches that value closes, over the conductance with all closed.
        private static readonly float[] s_volumeGain = BuildVolumeGains();

        private readonly SoundChipState _state = new SoundChipState();
        private readonly AudioResampler _resampler;

        private int _volume;
        private bool _soundOff = true;
        private byte _lastSample = RestLevel;
        private float _level;
        private long _scanLines;

        /// <summary>
        /// Creates the sound output.
        /// </summary>
        /// <param name="tickHz">
        /// The machine's scheduler tick rate in Hz: the ticks given to <see cref="ScanLine"/> and
        /// <see cref="SetVolume"/> count at this rate.
        /// </param>
        public MacCompactSound(long tickHz)
        {
            _resampler = new AudioResampler(tickHz, 44_100, PushSample);
        }

        /// <summary>
        /// Friendly identifier for diagnostics and the Cli chip browser.
        /// </summary>
        public string Name => "Macintosh sound output";

        /// <summary>
        /// Chip-family identifier.
        /// </summary>
        public string ChipType => "Sound";

        /// <summary>
        /// Whether the output is enabled on the host side; the machine's own enable is VIA PB7.
        /// </summary>
        public bool IsEnabled { get; set; } = true;

        /// <inheritdoc/>
        public SoundChipState SoundState => _state;

        /// <summary>
        /// The 3-bit volume the VIA's port A holds, 7 the loudest.
        /// </summary>
        public int Volume => _volume;

        /// <summary>
        /// True while VIA PB7 is high, which switches the sound off.
        /// </summary>
        public bool SoundOff => _soundOff;

        /// <summary>
        /// The sample byte of the last line read from the buffer.
        /// </summary>
        public byte LastSample => _lastSample;

        /// <summary>
        /// The level the output holds right now, in the mixer's units.
        /// </summary>
        public float Level => _level;

        /// <summary>
        /// Lines taken since the last reset.
        /// </summary>
        public long ScanLines => _scanLines;

        /// <summary>
        /// The gain a 3-bit volume value gives, relative to volume 7.
        /// </summary>
        /// <param name="volume">
        /// The value, 0 to 7; other bits are ignored.
        /// </param>
        /// <returns>
        /// The gain, 1.0 at volume 7.
        /// </returns>
        public static float VolumeGain(int volume)
        {
            return s_volumeGain[volume & 7];
        }

        /// <summary>
        /// The board read one word of the sound buffer at the start of a line: the previous
        /// line's level lasted until now, and this line's level comes from the new sample.
        /// </summary>
        /// <param name="sample">
        /// The high byte of the word, the sound sample.
        /// </param>
        /// <param name="soundOff">
        /// The level on VIA PB7 at this line: true switches the sound off.
        /// </param>
        /// <param name="tick">
        /// The scheduler tick the line began at.
        /// </param>
        public void ScanLine(byte sample, bool soundOff, long tick)
        {
            _resampler.AdvanceTo(tick, _level);
            _lastSample = sample;
            _soundOff = soundOff;
            _scanLines++;
            _level = ComputeLevel();
        }

        /// <summary>
        /// The ROM or the System wrote the VIA's port A: the three low bits are the volume.
        /// </summary>
        /// <param name="volume">
        /// The 3-bit value; other bits are ignored.
        /// </param>
        /// <param name="tick">
        /// The scheduler tick of the write; the old volume lasted until then.
        /// </param>
        public void SetVolume(int volume, long tick)
        {
            _resampler.AdvanceTo(tick, _level);
            _volume = volume & 7;
            _level = ComputeLevel();
        }

        /// <summary>
        /// Power-on state: PB7 is an input pin after a VIA reset, pulled up, so the sound is off,
        /// and the buffer holds nothing yet.
        /// </summary>
        public void Reset()
        {
            _volume = 0;
            _soundOff = true;
            _lastSample = RestLevel;
            _level = 0f;
            _scanLines = 0;
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            _resampler.SetSampleRate(hz);
        }

        /// <summary>
        /// Pull rendering is not used: the output pushes its samples into the mixer as machine
        /// time passes. Always returns 0 frames.
        /// </summary>
        /// <param name="buffer">
        /// Not used.
        /// </param>
        /// <param name="offset">
        /// Not used.
        /// </param>
        /// <param name="length">
        /// Not used.
        /// </param>
        /// <returns>
        /// Zero.
        /// </returns>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _state.RegisterWithSoundMixer(mixer);
        }

        // The level of the current line: the integrated pulse, centred on the rest level, through
        // the volume network and the enable switch, at the speaker drive level.
        private float ComputeLevel()
        {
            if (_soundOff) return 0f;
            float centred = (_lastSample - RestLevel) / 128f;
            return centred * s_volumeGain[_volume] * OutputScale;
        }

        private void PushSample(float sample)
        {
            if (!IsEnabled || _state.Muted) return;
            ISoundMixer? mixer = _state.Mixer;
            if (mixer == null) return;
            mixer.PushSample(this, sample);
        }

        private static float[] BuildVolumeGains()
        {
            float[] gains = new float[8];
            float full = Conductance(7);
            for (int volume = 0; volume < 8; volume++)
            {
                gains[volume] = Conductance(volume) / full;
            }
            return gains;
        }

        // Conductance into the summing node, in 1/kΩ, for the switches a volume value closes.
        private static float Conductance(int volume)
        {
            float g = 1f / AlwaysKOhm;
            if ((volume & 1) != 0) g += 1f / Bit0KOhm;
            if ((volume & 2) != 0) g += 1f / Bit1KOhm;
            if ((volume & 4) != 0) g += 1f / Bit2KOhm;
            return g;
        }
    }
}
