//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// One analog input of the CS4215 (line or microphone), which the host feeds with recorded sound.
    /// </summary>
    /// <remarks>
    /// The codec takes one sample for every frame. The recording has its own rate; it goes through the
    /// low-pass of <see cref="BandLimitedConverter"/>, as the codec's own converters have one, so tones
    /// above half the codec's rate do not come back as other tones. The recording is mono and feeds both
    /// channels.
    /// </remarks>
    public sealed class Cs4215Input : IAudioInputPort
    {
        private IAudioInputSource? _source;
        private BandLimitedConverter? _converter;
        private double _converterOutputHz;
        private int _converterInputHz;
        private bool _moreDue;
        private float _level;

        /// <summary>
        /// Builds the input with nothing plugged in.
        /// </summary>
        /// <param name="name">
        /// The name a person reads in the list of sound inputs.
        /// </param>
        public Cs4215Input(string name)
        {
            AudioInputName = name;
        }

        /// <inheritdoc/>
        public string AudioInputName { get; }

        /// <inheritdoc/>
        public IAudioInputSource? AudioInput
        {
            get => _source;
            set
            {
                _source = value;
                _converter = null;
                _level = 0f;
            }
        }

        /// <summary>
        /// The level at the input for the next frame.
        /// </summary>
        /// <param name="frameRateHz">
        /// The codec's frame rate.
        /// </param>
        /// <returns>
        /// The level, -1 to +1; 0 with nothing plugged in.
        /// </returns>
        public float NextSample(double frameRateHz)
        {
            IAudioInputSource? source = _source;
            if (source == null)
            {
                return 0f;
            }
            int sourceHz = source.SampleRate;
            if (_converter == null || _converterOutputHz != frameRateHz || _converterInputHz != sourceHz)
            {
                _converter = new BandLimitedConverter(sourceHz, frameRateHz, 1);
                _converterOutputHz = frameRateHz;
                _converterInputHz = sourceHz;
                _moreDue = false;
            }
            while (!_moreDue)
            {
                // With no sample waiting the level stays: the recording lags (IAudioInputSource).
                if (source.TryRead(out float sample))
                {
                    _level = sample;
                }
                _converter.Put(0, _level);
                _moreDue = _converter.Advance();
            }
            float value = _converter.Output(0);
            _moreDue = _converter.AdvanceOutput();
            return value;
        }
    }
}
