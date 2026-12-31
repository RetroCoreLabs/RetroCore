//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Paula
{
    // The four sound channels of Paula and their way to the mixer. PaulaChannel holds what one channel
    // does; here are the clock, the registers and the two outputs.
    public sealed partial class Paula8364 : ISoundChip
    {
        // The PAL colour clock (Amiga Hardware Reference Manual, chapter 5, "Specifying the Period Value").
        private const long SoundClockHz = 3_546_895;

        // The finished samples go to the mixer at least this often, also when nothing changes: about 12 of
        // them. It is the most a silent Paula does.
        private const int HandOverClocks = 1000;

        // Two channels at volume 64 and sample -128 on one output give a full -1.
        private const float FullOutput = 2 * 128 * 64;

        // INTREQ bit of channel 0; the others follow.
        private const int FirstSoundInterrupt = 7;

        // Registers of a channel, from the start of its group of 16 bytes (appendix B).
        private const int LengthRegister = 0x4;
        private const int PeriodRegister = 0x6;
        private const int VolumeRegister = 0x8;
        private const int DataRegister = 0xA;

        private readonly PaulaChannel[] _channels = CreateChannels();
        private AudioResampler? _soundOutput;
        private long _soundOutputStart;
        private long _soundClock;
        private long _soundDue;
        private int _soundInterrupts;
        private float _soundLeft;
        private float _soundRight;

        /// <inheritdoc/>
        public SoundChipState SoundState { get; } = new SoundChipState { Stereo = true };

        /// <inheritdoc/>
        public bool SoundWantsWord(int channel, out bool restart)
        {
            PaulaChannel asked = _channels[channel];
            bool wanted = asked.WantsWord;
            restart = asked.WantsRestart;
            asked.RequestSent();
            return wanted;
        }

        /// <inheritdoc/>
        public void SetSampleRate(int hz)
        {
            if (hz <= 0) return;
            _wake?.Invoke();
            if (_soundOutput == null)
            {
                _soundOutput = new AudioResampler(SoundClockHz, hz, PushSound);
                _soundOutputStart = _soundClock;
                return;
            }
            _soundOutput.SetSampleRate(hz);
        }

        /// <summary>
        /// Not used: the chip pushes its samples to the mixer as time passes.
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
        /// 0.
        /// </returns>
        public int Render(float[] buffer, int offset, int length) => 0;

        /// <inheritdoc/>
        public void RegisterWithSoundMixer(ISoundMixer mixer) => SoundState.RegisterWithSoundMixer(mixer);

        private static PaulaChannel[] CreateChannels()
        {
            PaulaChannel[] channels = new PaulaChannel[4];
            // ADKCON lets each channel work on the next one, so the last is made first.
            for (int i = 3; i >= 0; i--) channels[i] = new PaulaChannel(i == 3 ? null : channels[i + 1]);
            return channels;
        }

        private void ResetSound()
        {
            for (int i = 0; i < _channels.Length; i++) _channels[i].Reset();
            _soundInterrupts = 0;
            _soundDue = 0;
            SoundChanged();
        }

        private void TickSound()
        {
            _soundClock++;
            if (_soundClock >= _soundDue) MoveChannels();
        }

        private void MoveChannels()
        {
            if (_soundInterrupts != 0)
            {
                int requests = _soundInterrupts;
                _soundInterrupts = 0;
                Request(requests);
            }

            long next = _soundClock + HandOverClocks;
            for (int i = 0; i < _channels.Length; i++)
            {
                PaulaChannel channel = _channels[i];
                int interrupt = 1 << (FirstSoundInterrupt + i);
                bool asks = channel.Step(
                    _soundClock,
                    (_dmaControl & 0x200) != 0 && (_dmaControl & (1 << i)) != 0,
                    (_diskAudioControl & (0x01 << i)) != 0,
                    (_diskAudioControl & (0x10 << i)) != 0,
                    (_requested & interrupt) != 0);
                if (asks) _soundInterrupts |= interrupt;
                if (channel.NextEvent < next) next = channel.NextEvent;
            }
            // The interrupt circuit has the request one clock after the channel made it (not in the
            // Commodore manuals).
            if (_soundInterrupts != 0) next = _soundClock + 1;
            _soundDue = next;
            SoundChanged();
        }

        // Hands over the sound up to now with the old levels, and takes the new ones.
        private void SoundChanged()
        {
            _soundOutput?.AdvanceTo(_soundClock - _soundOutputStart, _soundLeft, _soundRight);
            // Channels 0 and 3 left, 1 and 2 right: chapter 5, "Deciding Which Channel to Use", in the second
            // edition (1989), and appendix E in all. The third edition (1991) turns chapter 5 round, but
            // owners of an A500 hear 0 and 3 on the left. The board (schematic 312511, sheet 4) does not
            // cross Paula's two outputs.
            _soundLeft = (Heard(0) + Heard(3)) / FullOutput;
            _soundRight = (Heard(1) + Heard(2)) / FullOutput;
        }

        // A channel that sets the volume or period of another makes no sound, also channel 3, which has no
        // other (chapter 5, "Modulating Sound", table 5-5).
        private int Heard(int channel) => (_diskAudioControl & (0x11 << channel)) != 0 ? 0 : _channels[channel].Output;

        private void PushSound(float left, float right)
        {
            if (SoundState.Muted || !SoundState.Enabled) return;
            SoundState.Mixer?.PushSample(this, left, right);
        }

        // Gets DMACON and ADKCON too, after their bits have changed.
        private ushort PeekSoundRegister(int offset)
        {
            if (offset < AmigaRegister.AUD0LCH || offset > AmigaRegister.AUD3DAT) return 0;
            PaulaChannel channel = _channels[(offset - AmigaRegister.AUD0LCH) >> 4];
            switch (offset & 0xF)
            {
                case LengthRegister: return channel.Length;
                case PeriodRegister: return channel.Period;
                case VolumeRegister: return channel.Volume;
                case DataRegister: return channel.Data;
                default: return 0;
            }
        }

        // Gets DMACON and ADKCON too, after their bits have changed.
        private void WriteSoundRegister(int offset, ushort value)
        {
            if (offset == AmigaRegister.DMACON || offset == AmigaRegister.ADKCON)
            {
                _soundDue = 0;
                return;
            }
            if (offset < AmigaRegister.AUD0LCH || offset > AmigaRegister.AUD3DAT) return;

            int number = (offset - AmigaRegister.AUD0LCH) >> 4;
            PaulaChannel channel = _channels[number];
            switch (offset & 0xF)
            {
                case LengthRegister: channel.Length = value; break;
                case PeriodRegister: channel.Period = value; break;
                case VolumeRegister:
                    _wake?.Invoke();
                    channel.Volume = value;
                    SoundChanged();
                    break;
                case DataRegister:
                    _wake?.Invoke();
                    // A word from Agnus is seen one clock later than one from the processor (not in the
                    // Commodore manuals).
                    bool dma = (_dmaControl & 0x200) != 0 && (_dmaControl & (1 << number)) != 0;
                    channel.WriteData(value, _soundClock + (dma ? 2 : 1));
                    if (channel.NextEvent < _soundDue) _soundDue = channel.NextEvent;
                    break;
            }
        }
    }
}
