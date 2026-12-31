//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Commodore.Paula
{
    // One sound channel of Paula: the state machine of the Amiga Hardware Reference Manual, chapter 5,
    // figure 5-8 "Audio State Diagram". The names in the comments are the figure's. All times are in
    // colour clocks since power-on. Where the figure is silent the comment says so.
    internal sealed class PaulaChannel
    {
        public const long Never = long.MaxValue;

        private enum State
        {
            // 000: nothing plays; the converter keeps its last value (chapter 5, "Using Direct (Non-DMA)
            // Audio Output").
            Idle,

            // 001: the DMA was turned on, the first word is on its way and will be thrown away.
            FirstWord,

            // 101: waiting for the first word that is played.
            SecondWord,

            // 010: the high byte is at the converter.
            HighByte,

            // 011: the low byte is at the converter.
            LowByte,
        }

        // The channel whose volume or period this one can set; null for channel 3.
        private readonly PaulaChannel? _next;

        private State _state;
        private int _wordsLeft;
        private ushort _data;
        private ushort _playing;
        private int _volume;

        // intreq2: the length counter was loaded again. The interrupt for it waits until the word that
        // came with it is taken.
        private bool _passBegan;

        // A channel the processor feeds looks at its interrupt one clock before the low byte ends (not in
        // the Commodore manuals; the figure has it at the end).
        private long _lookAt = Never;
        private bool _looked;
        private bool _sawInterrupt;

        private long _periodEnd = Never;
        private long _dataAt = Never;

        public PaulaChannel(PaulaChannel? next)
        {
            _next = next;
        }

        // AUDxLEN: words. 0 counts 65536 words (not in the Commodore manuals).
        public ushort Length { get; set; }

        // AUDxPER: colour clocks a sample lasts, taken when the next sample starts. 0 counts 65536 (not
        // in the Commodore manuals).
        public ushort Period { get; set; }

        // AUDxVOL, 0 to 64. Bit 6 alone means full, so 65 to 127 are 64 too (appendix A, AUDxVOL).
        public ushort Volume
        {
            get => (ushort)_volume;
            set
            {
                int volume = value & 0x7F;
                _volume = volume > 64 ? 64 : volume;
            }
        }

        // AUDxDAT: the word that is played next.
        public ushort Data => _data;

        // AUDxDR and AUDxDSR: a word is wanted, and the pointer goes back to the start after it.
        public bool WantsWord { get; private set; }

        public bool WantsRestart { get; private set; }

        // The sample at the converter times the volume, -8192 to 8128. All states but 010 have the low byte
        // there: a channel only ever stops after it.
        public int Output => (sbyte)(_state == State.HighByte ? _playing >> 8 : _playing) * _volume;

        // The first clock at which something happens without help from outside.
        public long NextEvent
        {
            get
            {
                long next = _dataAt < _periodEnd ? _dataAt : _periodEnd;
                return next < _lookAt ? next : _lookAt;
            }
        }

        public void Reset()
        {
            _state = State.Idle;
            _wordsLeft = 0;
            _data = 0;
            _playing = 0;
            _volume = 0;
            _passBegan = false;
            _periodEnd = Never;
            _dataAt = Never;
            _lookAt = Never;
            _looked = false;
            Length = 0;
            Period = 0;
            WantsWord = false;
            WantsRestart = false;
        }

        // AUDxDAT, from the processor or from Agnus. The state machine sees it at the given clock.
        public void WriteData(ushort value, long seenAt)
        {
            _data = value;
            _dataAt = seenAt;
        }

        // Agnus has taken the request.
        public void RequestSent()
        {
            WantsWord = false;
            WantsRestart = false;
        }

        // One step of the state machine. True when the channel asks for its interrupt (AUDxIR).
        public bool Step(long now, bool dmaOn, bool setsVolume, bool setsPeriod, bool interruptPending)
        {
            bool data = _dataAt <= now;
            if (data) _dataAt = Never;

            switch (_state)
            {
                case State.Idle:
                    if (dmaOn)
                    {
                        _wordsLeft = Length;
                        WantsWord = true;
                        WantsRestart = true;
                        _state = State.FirstWord;
                        // Still owed when the channel stopped (not in the Commodore manuals).
                        return PassInterrupt();
                    }
                    if (!data || interruptPending) return false;
                    TakeWord(setsVolume);
                    StartSample(now, State.HighByte);
                    return true;

                case State.FirstWord:
                    if (!dmaOn) return Stop();
                    if (!data) return false;
                    // The request for the first word that is played "has already gone out" when this state
                    // ends (chapter 5, "The Audio State Machine"; the figure does not show it).
                    AskForWord();
                    if (_wordsLeft != 1) CountWord();
                    _state = State.SecondWord;
                    return true;

                case State.SecondWord:
                    if (!dmaOn) return Stop();
                    if (!data) return false;
                    TakeWord(setsVolume);
                    if (setsVolume || !setsPeriod) AskForWord();
                    StartSample(now, State.HighByte);
                    return false;

                default:
                    if (data && dmaOn)
                    {
                        if (_wordsLeft == 1)
                        {
                            _wordsLeft = Length;
                            _passBegan = true;
                        }
                        else
                        {
                            CountWord();
                        }
                    }
                    if (now >= _lookAt)
                    {
                        _lookAt = Never;
                        _looked = true;
                        _sawInterrupt = interruptPending;
                    }
                    if (now < _periodEnd) return false;
                    return _state == State.HighByte
                        ? HighByteDone(now, dmaOn, setsPeriod)
                        : LowByteDone(now, dmaOn, setsVolume, setsPeriod, interruptPending);
            }
        }

        // 010 to 011. Only a channel that sets the period of the next one does more than go on.
        private bool HighByteDone(long now, bool dmaOn, bool setsPeriod)
        {
            StartSample(now, State.LowByte);
            _looked = false;
            _lookAt = dmaOn ? Never : _periodEnd - 1;
            if (!setsPeriod) return false;
            if (_next != null) _next.Period = _data;
            if (!dmaOn) return true;
            AskForWord();
            return PassInterrupt();
        }

        // 011 to 010, or to 000 when the processor did not clear the interrupt in time.
        private bool LowByteDone(long now, bool dmaOn, bool setsVolume, bool setsPeriod, bool interruptPending)
        {
            _lookAt = Never;
            if (!dmaOn && (_looked ? _sawInterrupt : interruptPending)) return Stop();
            TakeWord(setsVolume);
            StartSample(now, State.HighByte);
            // napnav: a channel that only sets the period asks at the other change.
            if (setsPeriod && !setsVolume) return false;
            if (!dmaOn) return true;
            AskForWord();
            return PassInterrupt();
        }

        private bool PassInterrupt()
        {
            bool began = _passBegan;
            _passBegan = false;
            return began;
        }

        // Always false: stopping asks for no interrupt.
        private bool Stop()
        {
            _state = State.Idle;
            _periodEnd = Never;
            return false;
        }

        private void StartSample(long now, State state)
        {
            _state = state;
            _periodEnd = now + (Period == 0 ? 0x10000 : Period);
        }

        // pbufld1: the word goes to the converter's buffer, or to the volume of the next channel.
        private void TakeWord(bool setsVolume)
        {
            if (!setsVolume) _playing = _data;
            else if (_next != null) _next.Volume = _data;
        }

        private void AskForWord()
        {
            WantsWord = true;
            // dmasen: true while the length counter is at its last word.
            if (_wordsLeft == 1) WantsRestart = true;
        }

        private void CountWord() => _wordsLeft = (_wordsLeft - 1) & 0xFFFF;
    }
}
