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
    // A processor card in the trapdoor of the Amiga 1200: a Blizzard 1230 IV or 1230 III, with a 68030 at 50 MHz and its own memory.
    public abstract partial class AmigaMachineBase
    {
        private const string ProcessorCardOption = "--cpucard=";
        private const string NoProcessorCard = "none";
        private const string BlizzardPrefix = "blizzard1230-";
        private const string BlizzardSlot = "blizzard1230";
        private const string BlizzardMk3Prefix = "blizzard1230iii-";
        private const string BlizzardMk3Slot = "blizzard1230iii";

        private BlizzardCard? _blizzard;
        private Blizzard1230Registers? _blizzardRegisters;
        private RomSlotResult? _blizzardRom;
        private ProcessorCardChoice _processorCard;

        // The key 2 at the start switches the card off, and an ordinary reset leaves it so. Power off brings it back, and so
        // does the reset with the three keys when they are held for more than 10 seconds (phase5, "Blizzard 1230-IV
        // Turbo Board User's Manual").
        private const int SecondsToTheCard = 10;
        private bool _isCardOff;
        private bool _isCardLeaving;
        private bool _isCardComing;
        private long _resetHeldAt;

        internal BlizzardCard? Blizzard => _isCardOff ? null : _blizzard;

        // Which card, and how much memory is on it. No memory means no card.
        private readonly record struct ProcessorCardChoice(bool IsMk3, int Megabytes)
        {
            public bool IsFitted => Megabytes != 0;
        }

        private static ProcessorCardChoice ReadProcessorCard(string value)
        {
            if (string.Equals(value, NoProcessorCard, StringComparison.OrdinalIgnoreCase)) return default;
            for (int megabytes = 1; megabytes <= 128; megabytes *= 2)
            {
                if (string.Equals(value, BlizzardPrefix + megabytes, StringComparison.OrdinalIgnoreCase)) return new ProcessorCardChoice(false, megabytes);
                if (megabytes >= 4 && megabytes <= Blizzard1230Mk3Card.MostMegabytes
                    && string.Equals(value, BlizzardMk3Prefix + megabytes, StringComparison.OrdinalIgnoreCase)) return new ProcessorCardChoice(true, megabytes);
            }
            throw new ArgumentException("--cpucard must be none, blizzard1230-1, -2, -4, -8, -16, -32, -64 or -128, or blizzard1230iii-4, -8, -16 or -32, not " + value);
        }

        // Without its ROM the 1230 IV would have a processor and no memory, so it is not fitted then. The 1230 III has a
        // program of RetroCore in the place of a missing ROM.
        private RomSlotResult BlizzardRom(ProcessorCardChoice card)
        {
            if (card.IsMk3) return FindRom(BlizzardMk3Slot, RomVariantCatalogue.DefaultChoice);
            RomSlotResult rom = FindRom(BlizzardSlot, RomVariantCatalogue.DefaultChoice);
            if (!rom.IsSatisfied) throw new ArgumentException("The Blizzard 1230 IV needs its ROM. Put blizzard-1230-iv.rom in the ROMs folder.");
            return rom;
        }

        private void FitProcessorCard(ProcessorCardChoice card, RomSlotResult rom)
        {
            RemoveProcessorCard();
            if (_blizzardRegisters == null)
            {
                _blizzardRegisters = new Blizzard1230Registers(_cpu);
                _blizzardRegisters.OnKickstartInMemory += () => _blizzard!.PutKickstartInMemory();
                _blizzardRegisters.OnCardOff += AskForTheCardOff;
                _board.Bus.AttachMemoryDevice(_blizzardRegisters);
            }
            _blizzard = card.IsMk3
                ? new Blizzard1230Mk3Card(_board.Bus, _board.Rom, rom.IsSatisfied ? rom.Data : Array.Empty<byte>(), card.Megabytes)
                : new Blizzard1230Card(_board.Bus, _board.Rom, rom.Data, card.Megabytes);
            _blizzardRom = rom;
            _processorCard = card;
            PlugIn();
            ReportRoms();
        }

        private void RemoveProcessorCard()
        {
            if (_blizzard == null) return;
            if (!_isCardOff) PullOut();
            _blizzard = null;
            _blizzardRom = null;
            _processorCard = default;
            _isCardOff = false;
            ReportRoms();
        }

        private void PlugIn()
        {
            BlizzardCard card = _blizzard!;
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

        // The processor cannot be changed in the middle of an instruction. The machine looks at this mark after each one.
        private void AskForTheCardOff()
        {
            if (!_blizzard!.CanBeSwitchedOff) return;
            _isCardLeaving = true;
            _cpu.State.ResetPending = 1;
        }

        private void AskForTheCardOn()
        {
            if (!_isCardOff || DeviceScheduler!.CurrentTick - _resetHeldAt <= SecondsToTheCard * DeviceScheduler.CpuClockSpeed) return;
            _isCardComing = true;
            _cpu.State.ResetPending = 1;
        }

        // False when it was not the card that asked.
        private bool ChangeProcessor()
        {
            if (_isCardComing)
            {
                _isCardComing = false;
                PlugIn();
                Reset();
                return true;
            }
            if (!_isCardLeaving) return false;
            _isCardLeaving = false;
            PullOut();
            _isCardOff = true;
            ResetExpansion();
            _timing.Reset();
            // This processor starts with the two addresses that the card's program has left at the start of the memory.
            _cpu.Reset();
            _cpu.PendingInterruptLevel = _board.Paula.InterruptLevel;
            return true;
        }

        private void PowerOnProcessorCard()
        {
            _isCardLeaving = false;
            _isCardComing = false;
            _blizzard?.PowerOff();
            if (_isCardOff) PlugIn();
        }

        // What sits in the trapdoor: the memory cards or the processor card, never both.
        private IAutoconfigCard[] TrapdoorCards() => Blizzard is { } card ? new IAutoconfigCard[] { card } : _fastMemory;
    }
}
