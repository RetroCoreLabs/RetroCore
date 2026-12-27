//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.MOS.CIA.MOS6526;
using RetroCore.Machines.Amiga.Board;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Amiga
{
    // Paula's two sound pins, the filters behind them, and the mixer that all machines use.
    public abstract partial class AmigaMachineBase : IAudioMachine
    {
        private const int SoundSampleRate = 44100;

        private readonly SoundMixer _mixer = new SoundMixer(SoundSampleRate, bufferSize: 512);
        private readonly AmigaSoundFilter _soundFilter = new AmigaSoundFilter(SoundSampleRate);

        /// <inheritdoc/>
        public ISoundMixer Mixer => _mixer;

        private void ConnectSound()
        {
            _board.Paula.SoundState.OutputFilter = _soundFilter;
            _mixer.AddChip(_board.Paula);
            _board.CiaA.OnPortWrite += SwitchSoundFilter;
        }

        // Paula makes the sound on its own clock.
        private void RegisterSoundClocks()
        {
        }

        // The RESET line of the board. The CIA's pin is an input then and is pulled high.
        private void ResetSound() => _soundFilter.SwitchedFilterOn = false;

        // True when the option was for this part and the machine must start again.
        private bool TakeSoundOption(string option) => false;

        // Bit 1 of port A is the power light: low is bright, and puts the filter in (Hardware Reference
        // Manual, chapter 5, "Low-Pass Filter").
        private void SwitchSoundFilter(PortType port, byte pins)
        {
            if (port == PortType.PORT_A) _soundFilter.SwitchedFilterOn = (pins & 0x02) == 0;
        }
    }
}
