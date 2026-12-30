//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.MC68K;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.Amiga.Expansion;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;

namespace RetroCore.Machines.Amiga
{
    // A processor card in the trapdoor of the Amiga 1200: the Blizzard 1230 IV, with a 68030 at 50 MHz and its own memory.
    public abstract partial class AmigaMachineBase
    {
        private const string ProcessorCardOption = "--cpucard=";
        private const string NoProcessorCard = "none";
        private const string BlizzardPrefix = "blizzard1230-";
        private const string BlizzardSlot = "blizzard1230";

        private Blizzard1230Card? _blizzard;
        private Blizzard1230Registers? _blizzardRegisters;
        private RomSlotResult? _blizzardRom;
        private int _blizzardMegabytes;

        // The key 2 at the start switches the card off until the next reset.
        private bool _isCardOff;
        private bool _isCardLeaving;

        internal Blizzard1230Card? Blizzard => _isCardOff ? null : _blizzard;

        private static int MegabytesOfProcessorCard(string value)
        {
            if (string.Equals(value, NoProcessorCard, StringComparison.OrdinalIgnoreCase)) return 0;
            for (int megabytes = 1; megabytes <= 128; megabytes *= 2)
            {
                if (string.Equals(value, BlizzardPrefix + megabytes, StringComparison.OrdinalIgnoreCase)) return megabytes;
            }
            throw new ArgumentException("--cpucard must be none or blizzard1230-1, -2, -4, -8, -16, -32, -64 or -128, not " + value);
        }

        // Without its ROM the card would have a processor and no memory, so it is not fitted then.
        private RomSlotResult BlizzardRom()
        {
            RomSlotResult rom = FindRom(BlizzardSlot, RomVariantCatalogue.DefaultChoice);
            if (!rom.IsSatisfied) throw new ArgumentException("The Blizzard 1230 IV needs its ROM. Put blizzard-1230-iv.rom in the ROMs folder.");
            return rom;
        }

        private void FitProcessorCard(int megabytes, RomSlotResult rom)
        {
            RemoveProcessorCard();
            if (_blizzardRegisters == null)
            {
                _blizzardRegisters = new Blizzard1230Registers(_cpu);
                _blizzardRegisters.OnKickstartInMemory += () => _blizzard!.PutKickstartInMemory();
                _blizzardRegisters.OnCardOff += AskForTheCardOff;
                _board.Bus.AttachMemoryDevice(_blizzardRegisters);
            }
            _blizzard = new Blizzard1230Card(_board.Bus, _board.Rom, rom.Data, megabytes);
            _blizzardRom = rom;
            _blizzardMegabytes = megabytes;
            PlugIn();
            ReportRoms();
        }

        private void RemoveProcessorCard()
        {
            if (_blizzard == null) return;
            if (!_isCardOff) PullOut();
            _blizzard = null;
            _blizzardRom = null;
            _blizzardMegabytes = 0;
            _isCardOff = false;
            ReportRoms();
        }

        private void PlugIn()
        {
            Blizzard1230Card card = _blizzard!;
            _isCardOff = false;
            card.Fit();
            _blizzardRegisters!.IsEnabled = true;
            _cpu.Replace(CpuLevel.M68030);
            _cpu.AttachAccessClock(new Blizzard1230Clock(DeviceScheduler!, _timing, card));
            CpuClockHz = Blizzard1230Clock.ProcessorHz;
        }

        // The 68EC020 of the board takes over.
        private void PullOut()
        {
            _blizzard!.TakeOut();
            _blizzardRegisters!.IsEnabled = false;
            _cpu.Replace(_model.Processor, _model.AddressMask);
            _cpu.AttachAccessClock(new CpuAccessClock(DeviceScheduler!, _timing));
            CpuClockHz = DeviceScheduler!.CpuClockSpeed;
        }

        // The instruction that writes the register must end first. The machine looks at this mark after each one.
        private void AskForTheCardOff()
        {
            _isCardLeaving = true;
            _cpu.State.ResetPending = 1;
        }

        // The other processor starts with the two addresses the card's program has left at the start of the memory.
        private bool SwitchCardOff()
        {
            if (!_isCardLeaving) return false;
            _isCardLeaving = false;
            PullOut();
            _isCardOff = true;
            ResetExpansion();
            _timing.Reset();
            _cpu.Reset();
            _cpu.PendingInterruptLevel = _board.Paula.InterruptLevel;
            return true;
        }

        // ASSUMPTION: a reset brings a card back that key 2 has switched off. Its manual tells to hold the key at each start.
        private void SwitchCardOn()
        {
            _isCardLeaving = false;
            if (_isCardOff) PlugIn();
        }

        // What sits in the trapdoor: the memory cards or the processor card, never both.
        private IAutoconfigCard[] TrapdoorCards() => Blizzard is { } card ? new IAutoconfigCard[] { card } : _fastMemory;
    }
}
