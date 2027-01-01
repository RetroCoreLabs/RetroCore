//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.CPU.MC68K;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga
{
    // What only the Amiga 3000 and 4000 have: the processor with its own crystal, and the fast memory of RAMSEY.
    // The processor of the Amiga 4000 is on a card: Commodore's A3630 with the 68EC030 or the A3640 with the 68040, both at
    // 25 MHz (amiga-internals, machines/a4000).
    // The 68060 runs at 50 MHz, as on the card of the Amiga 4000T of 1995. That card was from another maker and had memory
    // of its own. ASSUMPTION: here the 68060 has only the memory of the board, which is no faster for it.
    // ASSUMPTION: a 68040 or 68060 reaches the board and its memory in the same number of clocks as the 68030. The A3640
    // turns the bus of the 68040 into that of the 68030; how many clocks that costs was not found.
    public abstract partial class AmigaMachineBase
    {
        private const string ProcessorOption = "--cpu=";
        private const string ProcessorAsSold = "68ec030";
        private const string ProcessorWithMmu = "68030";
        private const string Processor68040 = "68040";
        private const string Processor68060 = "68060";
        private const string BoardMemoryName = "Fast RAM of the board";
        private const int MostBoardKilobytes = 16384;

        private byte[] _boardMemory = Array.Empty<byte>();

        private void ConnectFatGaryParts()
        {
            ConnectFatGaryClock(_model.ProcessorHz);
            FitMmu(_model.HasMmuAndFloatingPoint);
            _hasFloatingPoint = _model.HasMmuAndFloatingPoint;
            ConnectNetworkCard();
            FitBoardMemory(MostBoardKilobytes);
        }

        // All options are looked at before anything is changed. True when the machine must start again.
        private bool TakeFatGaryOptions(string[] args)
        {
            bool hasMmu = _cpu.HasMmu;
            CpuLevel level = _cpu.State.CpuLevel;
            int kilobytes = _boardMemory.Length / 1024;
            bool hasFloatingPoint = _hasFloatingPoint;
            bool found = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (!_model.HasMmuAndFloatingPoint && args[i].StartsWith(ProcessorOption, StringComparison.Ordinal))
                {
                    string name = args[i].Substring(ProcessorOption.Length).Trim();
                    level = ProcessorNamed(name);
                    hasMmu = !string.Equals(name, ProcessorAsSold, StringComparison.OrdinalIgnoreCase);
                    found = true;
                }
                else if (args[i].StartsWith(FastMemoryOption, StringComparison.Ordinal))
                {
                    string size = args[i].Substring(FastMemoryOption.Length).Trim();
                    if (size != "0" && size != "1024" && size != "2048" && size != "4096" && size != "8192" && size != "16384")
                        throw new ArgumentException("--fastram must be 0, 1024, 2048, 4096, 8192 or 16384, not " + size, nameof(args));
                    kilobytes = int.Parse(size, CultureInfo.InvariantCulture);
                    found = true;
                }
                else if (!_model.HasMmuAndFloatingPoint) found |= ReadFloatingPointOption(args[i], ref hasFloatingPoint);
            }
            if (!found) return false;
            if (level != _cpu.State.CpuLevel) FitProcessor(level);
            FitMmu(hasMmu);
            _hasFloatingPoint = hasFloatingPoint;
            if (kilobytes != _boardMemory.Length / 1024) FitBoardMemory(kilobytes);
            return true;
        }

        private static CpuLevel ProcessorNamed(string name)
        {
            if (string.Equals(name, Processor68040, StringComparison.OrdinalIgnoreCase)) return CpuLevel.M68040;
            if (string.Equals(name, Processor68060, StringComparison.OrdinalIgnoreCase)) return CpuLevel.M68060;
            if (string.Equals(name, ProcessorWithMmu, StringComparison.OrdinalIgnoreCase) || string.Equals(name, ProcessorAsSold, StringComparison.OrdinalIgnoreCase))
                return CpuLevel.M68030;
            throw new ArgumentException("--cpu must be 68ec030, 68030, 68040 or 68060, not " + name, nameof(name));
        }

        // Another card in the processor slot. The new processor is as after power on; the machine resets it before it runs.
        private void FitProcessor(CpuLevel level)
        {
            _cpu.Replace(level);
            ConnectFatGaryClock(level == CpuLevel.M68060 ? FatGaryClock.FastProcessorHz : _model.ProcessorHz);
            SwitchFloatingPointOfThe68060Off();
        }

        private void ConnectFatGaryClock(int processorHz)
        {
            _cpu.AttachAccessClock(new FatGaryClock(DeviceScheduler!, _timing, processorHz));
            CpuClockHz = processorHz;
        }

        private void FitMmu(bool fitted)
        {
            _cpu.HasMmu = fitted;
            _board.Empty.WritesCanFail = fitted;
        }

        // It grows down from the end of its area.
        private void FitBoardMemory(int kilobytes)
        {
            if (_boardMemory.Length > 0) _board.Bus.RemoveFastMemory(FatGaryClock.EndOfFastMemory - (uint)_boardMemory.Length);
            _boardMemory = new byte[kilobytes * 1024];
            if (kilobytes == 0) return;
            _board.Bus.InstallFastMemory(FatGaryClock.EndOfFastMemory - (uint)_boardMemory.Length, FatGaryClock.EndOfFastMemory - 1, _boardMemory, false, BoardMemoryName);
        }
    }
}
