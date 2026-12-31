//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Machines.Amiga.Board;

namespace RetroCore.Machines.Amiga
{
    // What only the Amiga 3000 and 4000/030 have: the 68030 with its own crystal, and the fast memory of RAMSEY.
    public abstract partial class AmigaMachineBase
    {
        private const string ProcessorOption = "--cpu=";
        private const string ProcessorAsSold = "68ec030";
        private const string ProcessorWithMmu = "68030";
        private const string BoardMemoryName = "Fast RAM of the board";
        private const int MostBoardKilobytes = 16384;

        private byte[] _boardMemory = Array.Empty<byte>();

        private void ConnectFatGaryParts()
        {
            _cpu.AttachAccessClock(new FatGaryClock(DeviceScheduler!, _timing));
            CpuClockHz = _model.ProcessorHz;
            FitMmu(_model.HasMmuAndFloatingPoint);
            _hasFloatingPoint = _model.HasMmuAndFloatingPoint;
            ConnectNetworkCard();
            FitBoardMemory(MostBoardKilobytes);
        }

        // All options are looked at before anything is changed. True when the machine must start again.
        private bool TakeFatGaryOptions(string[] args)
        {
            bool hasMmu = _cpu.HasMmu;
            int kilobytes = _boardMemory.Length / 1024;
            bool hasFloatingPoint = _hasFloatingPoint;
            bool found = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (!_model.HasMmuAndFloatingPoint && args[i].StartsWith(ProcessorOption, StringComparison.Ordinal))
                {
                    string name = args[i].Substring(ProcessorOption.Length).Trim();
                    hasMmu = string.Equals(name, ProcessorWithMmu, StringComparison.OrdinalIgnoreCase);
                    if (!hasMmu && !string.Equals(name, ProcessorAsSold, StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("--cpu must be 68ec030 or 68030, not " + name, nameof(args));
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
            FitMmu(hasMmu);
            _hasFloatingPoint = hasFloatingPoint;
            if (kilobytes != _boardMemory.Length / 1024) FitBoardMemory(kilobytes);
            return true;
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
