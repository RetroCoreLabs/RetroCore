//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.CPU.Base;
using RetroCore.CPU.Z80;
using RetroCore.SystemBus;

namespace RetroCore.Machines.TDV2200
{
    using SystemBus = RetroCore.SystemBus.SystemBus;
    /// <summary>
    /// The TD720 graphics board of the TDV 2200/9 S: its own Z80 running the real firmware (U61 +
    /// U53, "TD720 FW067 V1.4", Digital Engineering 1984) on its own bus, with the picture memory,
    /// the display chip and its end of the link to the main board.
    /// </summary>
    /// <remarks>
    /// <para><b>What is fitted</b></para>
    /// Parts:
    ///  - <see cref="Td720Memory"/>: ROM, four picture banks behind the window at C000, work RAM.
    ///  - <see cref="Td720Ports"/>: control latch 00, status 20, link data 40, inputs 60, port C0.
    ///  - A 6845-type display chip at E0 (address) and E1 (data). The firmware loads registers 0-13
    ///    from 0E55 (31 characters a line, 24 shown, 4 scan lines a row, 85 rows shown) and register
    ///    2 from one of three timing sets; it reads registers 16/17 (light pen) at 0DB0.
    /// <para><b>Two inputs from outside the board, not known yet</b></para>
    /// The Z80 clock and the NMI. The NMI handler (0D3E) only counts two timers down, and the
    /// firmware cannot start without it: 1BB2 waits for the NMI to count F048 to zero. At 0DF3 it
    /// counts 49-cycle loop passes over two NMI periods and picks its timing set by the count
    /// (below 838h, below 875h, else), so the two are tied: count = 2 times Z80 clock / (49 times
    /// NMI rate). Which signal drives the NMI and what crystal clocks the Z80 is a question for the
    /// board itself, so both come in from the owner: the clock as a constructor argument, the NMI
    /// through <see cref="PulseNmi"/>. The board makes no NMI of its own.
    /// </remarks>
    public sealed class Td720GraphicsBoard : IChipHost
    {
        private readonly SystemBus _bus;
        private readonly CpuZ80 _cpu;
        private readonly Td720Memory _memory;
        private readonly Td720Ports _ports;
        private readonly MC6845CRTC _crtc;
        private readonly Td720Link _link;
        private readonly double _cpuHz;

        // Z80 cycles owed to the board (positive) or run ahead (negative) by RunFor.
        private long _cycleCredit;

        /// <summary>
        /// Creates the board.
        /// </summary>
        /// <param name="u61">
        /// U61, 8 KB.
        /// </param>
        /// <param name="u53">
        /// U53, 8 KB.
        /// </param>
        /// <param name="link">
        /// The link it shares with the main board.
        /// </param>
        /// <param name="cpuHz">
        /// The Z80 clock in Hz.
        /// </param>
        public Td720GraphicsBoard(byte[] u61, byte[] u53, Td720Link link, double cpuHz)
        {
            if (!(cpuHz > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(cpuHz), "The Z80 clock must be above zero.");
            }
            _link = link ?? throw new ArgumentNullException(nameof(link));
            _cpuHz = cpuHz;
            _memory = new Td720Memory(u61, u53);
            // The chip class decodes a memory window; on this board it is reached through ports
            // E0/E1, which Td720Ports decodes, so the window it is given here is never on a bus.
            _crtc = new MC6845CRTC(0xE0, 2, CrtcVariant.MC6845, "TD720 display chip");
            _ports = new Td720Ports(link, _memory, _crtc);
            _bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.Z80)
                .Memory()
                    .Device(_memory, "TD720 memory")
                .IO()
                    .Device(_ports, "TD720 ports")
                .Build();
            _bus.RegisterDevice(_crtc);
            _cpu = new CpuZ80(_bus);
            Reset();
        }

        /// <summary>
        /// The chips of the board that have registers: its ports and the display chip.
        /// </summary>
        public IReadOnlyList<object> ChipsOnBoard => new object[] { _ports, _crtc };

        /// <summary>
        /// The board's Z80.
        /// </summary>
        public CpuZ80 Cpu => _cpu;

        /// <summary>
        /// The board's own bus.
        /// </summary>
        public SystemBus Bus => _bus;

        /// <summary>
        /// ROM, picture memory and RAM.
        /// </summary>
        public Td720Memory Memory => _memory;

        /// <summary>
        /// The board's I/O ports.
        /// </summary>
        public Td720Ports Ports => _ports;

        /// <summary>
        /// The display chip.
        /// </summary>
        public MC6845CRTC DisplayChip => _crtc;

        /// <summary>
        /// The link to the main board.
        /// </summary>
        public Td720Link Link => _link;

        /// <summary>
        /// The Z80 clock in Hz.
        /// </summary>
        public double CpuHz => _cpuHz;

        /// <summary>
        /// Resets the board: Z80, latch, display chip. The link is the owner's to reset, since the
        /// main board's side of it is also on it.
        /// </summary>
        public void Reset()
        {
            _memory.Reset();
            _ports.Reset();
            _crtc.Reset();
            _cpu.Reset();
            _cycleCredit = 0;
        }

        /// <summary>
        /// Runs one Z80 instruction (or a serviced interrupt).
        /// </summary>
        /// <returns>
        /// The Z80 cycles it took.
        /// </returns>
        public int Step() => _cpu.ExecuteOne();

        /// <summary>
        /// Runs the board for a stretch of time in Z80 cycles. Whole instructions only: what runs
        /// past the end is taken off the next stretch, so over time the board gets exactly the
        /// cycles it is given.
        /// </summary>
        /// <param name="cycles">
        /// Z80 cycles to add to the board's credit.
        /// </param>
        /// <param name="terminalStops">
        /// True when the debugger holds the terminal's own processor.
        /// </param>
        public void RunFor(long cycles, bool terminalStops)
        {
            // A processor the debugger has stopped alone earns no time: it would catch up afterwards. When the whole
            // terminal stops, this is the end of the instruction it stopped in, and the board runs it afterwards.
            if ((_cpu.StopMode & StopMode.PAUSED) != 0 && !terminalStops) return;
            _cycleCredit += cycles;
            while (_cycleCredit > 0 && (_cpu.StopMode & StopMode.PAUSED) == 0)
            {
                _cycleCredit -= _cpu.ExecuteOne();
            }
        }

        /// <summary>
        /// One pulse on the Z80's NMI pin; taken at the next instruction.
        /// </summary>
        public void PulseNmi() => _cpu.SetNMI();
    }
}
