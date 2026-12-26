//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.TdvFamily
{
    /// <summary>
    /// The sounder in the ND-320 keyboard: the bell the terminal asks for when the host sends BEL,
    /// and the click the keyboard makes under each key when clicking is switched on.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the sound comes from</b></para>
    /// The terminal itself has no speaker. Both sounds belong to the keyboard unit and the terminal
    /// asks for them over the keyboard's serial line: operation 5 sounds the bell, operations 2 and
    /// 3 switch clicking on and off (see <see cref="TdvKeyboardBase"/>). Once clicking is on the
    /// keyboard clicks by itself under every key, without the terminal being told.
    /// <para><b>How it makes a sample</b></para>
    /// A commanded sounder, not a speaker bit: nothing toggles it from the bus, so it is asked for
    /// a tone of a given pitch and length and counts it out. It is registered with the scheduler at
    /// the audio sample rate, so one <see cref="Tick"/> is one sample, and every tick pushes a
    /// sample to the mixer, silence included, to keep the mixer's ring in step with emulated time.
    /// <para><b>The pitch and the lengths are chosen, not measured</b></para>
    /// The TDV-2215 documentation to hand does not give the sounder's frequency or how long a bell
    /// lasts, and there is no hardware here to measure. The values below are picked to sound like
    /// the terminal they stand for and are marked as such rather than dressed up as fact.
    /// </remarks>
    [Chip(0,
        Name = "ND-320 keyboard sounder",
        Description = "Bell and key click of the ND-320 keyboard, commanded by the terminal over the keyboard line",
        Manufacturer = "Tandberg",
        PartNumber = "129903",
        Year = 1982,
        Channels = 1,
        HasNoiseGenerator = false,
        HasEnvelopeGenerator = false)]
    public sealed class TdvBeeper : ChipBase, ISoundChip
    {
        /// <summary>
        /// Pitch of the bell in Hz. Chosen, not measured.
        /// </summary>
        public const int BellHz = 1000;

        /// <summary>
        /// Length of the bell in milliseconds. Chosen, not measured.
        /// </summary>
        public const int BellMilliseconds = 120;

        /// <summary>
        /// Pitch of the key click in Hz. Chosen, not measured.
        /// </summary>
        public const int ClickHz = 2400;

        /// <summary>
        /// Length of the key click in milliseconds. Short enough to be a tick under the key rather
        /// than a note. Chosen, not measured.
        /// </summary>
        public const int ClickMilliseconds = 3;

        private ISoundMixer? _mixer;
        private int _sampleRateHz = 44100;

        // How loud each sound is, as a fraction of full scale. The bell is the louder of the two
        // because it is meant to be heard across a room; the click sits under a finger.
        private float _bellLevel = 0.20f;
        private float _clickLevel = 0.08f;

        // The sound being counted out: samples left, samples in half a period of the square wave,
        // where in that half period we are, which way the wave is pointing, and how loud.
        private int _samplesLeft;
        private int _halfPeriodSamples;
        private int _phaseCounter;
        private bool _phaseHigh;
        private float _level;

        /// <summary>
        /// Creates the sounder.
        /// </summary>
        /// <param name="name">
        /// Chip name shown by the chip browser.
        /// </param>
        public TdvBeeper(string name = "ND-320 keyboard sounder")
        {
            Name = name;
        }

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState();

        /// <summary>
        /// True while the keyboard is clicking under each key, which the terminal switches with
        /// keyboard operations 2 and 3.
        /// </summary>
        public bool ClickEnabled { get; set; }

        /// <summary>
        /// True while a sound is being counted out.
        /// </summary>
        public bool Sounding => _samplesLeft > 0;

        /// <summary>
        /// Sounds the bell, the terminal's answer to BEL from the host.
        /// </summary>
        public void Bell()
        {
            Start(BellHz, BellMilliseconds, _bellLevel);
        }

        /// <summary>
        /// Clicks once under a key, if clicking is switched on. A click never cuts a bell short:
        /// the bell is what the person is meant to hear.
        /// </summary>
        public void Click()
        {
            if (!ClickEnabled || Sounding)
            {
                return;
            }
            Start(ClickHz, ClickMilliseconds, _clickLevel);
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0)
            {
                return;
            }
            _sampleRateHz = hz;
        }

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer)
        {
            _mixer = mixer;
            SoundState.RegisterWithSoundMixer(mixer);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The sounder pushes its samples as it makes them, so there is nothing to render on
        /// demand.
        /// </remarks>
        /// <param name="buffer">
        /// Unused.
        /// </param>
        /// <param name="offset">
        /// Unused.
        /// </param>
        /// <param name="length">
        /// Unused.
        /// </param>
        /// <returns>
        /// Zero.
        /// </returns>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <summary>
        /// Silences the sounder. Clicking stays as the terminal last set it, because a reset of the
        /// terminal re-sends the setting.
        /// </summary>
        public override void Reset()
        {
            _samplesLeft = 0;
            _phaseCounter = 0;
            _phaseHigh = false;
            _level = 0f;
        }

        /// <summary>
        /// One audio sample. Registered with the scheduler at the sample rate, so this runs once
        /// per sample of emulated time.
        /// </summary>
        public override void Tick()
        {
            float sample = 0f;
            if (_samplesLeft > 0)
            {
                _samplesLeft--;
                if (_halfPeriodSamples > 0 && ++_phaseCounter >= _halfPeriodSamples)
                {
                    _phaseCounter = 0;
                    _phaseHigh = !_phaseHigh;
                }
                sample = _phaseHigh ? _level : -_level;
            }
            _mixer?.PushSample(this, sample);
        }

        // Begins a tone: work out how many samples it lasts and how many make half a square-wave
        // period, then start it from silence so two sounds never run into each other mid-wave.
        private void Start(int frequencyHz, int milliseconds, float level)
        {
            if (frequencyHz <= 0 || milliseconds <= 0 || _sampleRateHz <= 0)
            {
                return;
            }
            _samplesLeft = (int)((long)_sampleRateHz * milliseconds / 1000);
            _halfPeriodSamples = _sampleRateHz / (frequencyHz * 2);
            if (_halfPeriodSamples < 1)
            {
                _halfPeriodSamples = 1;
            }
            _phaseCounter = 0;
            _phaseHigh = true;
            _level = level;
        }
    }
}
