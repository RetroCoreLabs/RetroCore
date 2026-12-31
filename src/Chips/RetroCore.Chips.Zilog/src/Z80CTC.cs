//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Z80 CTC (Z8430) — 4-channel Counter/Timer Circuit.
// Port data for the TIKI-100 layout derived from:
//   ctc.c V1.1.0 — Z80 CTC emulering for TIKI-100_emul
//   Copyright (C) Asbjørn Djupdal 2000-2001
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Zilog
{
    /// <summary>
    /// Named delegate raised by a chip to request an interrupt from the CPU.
    /// The machine wires this to its CPU's <c>SetINT(byte)</c> (Z80 IM 2
    /// vectored interrupt path) so chip packages stay CPU-agnostic.
    /// </summary>
    /// <param name="vectorByte">The byte the chip wants on the data bus during interrupt-acknowledge — forms the low byte of the IM 2 vector-table index.</param>
    public delegate void InterruptRaisedHandler(byte vectorByte);

    /// <summary>
    /// Tells that a chip's interrupt line changed.
    /// </summary>
    /// <param name="active">
    /// True when the chip now asks for an interrupt.
    /// </param>
    public delegate void InterruptLineChangedHandler(bool active);

    /// <summary>
    /// Per-channel CTC programming state.
    /// </summary>
    internal class CtcChannel
    {
        // The down-counter runs.
        public bool Enable;
        public bool Interrupt;

        // Input clocks for one step of the down-counter: the prescaler (16 or 256) of a timer, 1 for a counter.
        public int Scale;

        // True: a timer, which counts the system clock. False: a counter, which counts its CLK/TRG input.
        public bool Use4MHz;
        public int TimeConst;
        public bool WriteTk;

        // Input clocks left until the zero count: down-counter and prescaler in one number.
        public int Count;

        // The channel asked for an interrupt and the CPU has not taken it yet.
        public bool Pending;

        // The CPU took the interrupt and the program has not ended it with RETI yet.
        public bool InService;

        public CtcChannel(bool enable, bool interrupt, int scale, bool use4MHz, int timeConst, bool writeTk, int count)
        {
            Enable = enable;
            Interrupt = interrupt;
            Scale = scale;
            Use4MHz = use4MHz;
            TimeConst = timeConst;
            WriteTk = writeTk;
            Count = count;
        }
    }

    /// <summary>
    /// Zilog Z80 CTC (Z8430) — four-channel counter/timer circuit.
    /// Each channel can run as a timer (divides system clock by a prescaler
    /// and time constant) or as a counter (counts external events). Each can
    /// raise a vectored Mode-2 interrupt when its counter reaches zero;
    /// channels are chainable for cascading.
    ///
    /// <para><b>Used by:</b> Tiki-100, Amstrad CPC, MSX Turbo-R, Spectrum+3
    /// and countless CP/M machines.</para>
    ///
    /// <para><b>Interrupts</b> (Zilog UM008101-0601 p. 7-8 and 27-30): each channel keeps its own request until
    /// the CPU takes it. Channel 0 comes first, channel 3 last. While a channel is served, it and the channels
    /// below it wait; a higher one may interrupt. RETI ends the highest channel in service. The machine connects
    /// the line, the acknowledge cycle and RETI:</para>
    ///
    /// <code>
    /// ctc.OnInterruptLineChanged += active => cpu.SetIntLine(active);
    /// cpu.InterruptAcknowledge = ctc.AcknowledgeInterrupt;
    /// cpu.OnReturnFromInterrupt += ctc.ReturnFromInterrupt;
    /// </code>
    /// </summary>
    [Chip(4_000_000,
        Name = "Z80 CTC",
        Description = "Counter/Timer Circuit — four channels, cascadable, Mode-2 vectored interrupts",
        Manufacturer = "Zilog",
        PartNumber = "Z8430",
        Year = 1976)]
    [ChipRegisterMap(typeof(Z80CtcPort))]
    [ChipIndirectRegisterMap(typeof(Z80CtcRegister), ChannelCount = MaxChannels)]
    public class Z80CTC : ChipBase, IIODevice, IIndirectRegisterFile
    {
        /// <summary>Number of channels on a single CTC chip.</summary>
        public const int MaxChannels = 4;

        private const byte DefaultVectorBase = 0x10;

        private readonly CtcChannel[] _channels = new CtcChannel[MaxChannels];
        private readonly uint _startPort;
        private readonly uint _endPort;
        private byte _vectorBase;

        /// <summary>
        /// Raised when a channel with the interrupt bit set reaches zero, with its vector. For tests and debuggers
        /// that count requests; the CPU is connected to <see cref="OnInterruptLineChanged"/>.
        /// </summary>
        public event InterruptRaisedHandler? OnInterruptRaised;

        /// <summary>Raised when <see cref="InterruptLine"/> changes.</summary>
        public event InterruptLineChangedHandler? OnInterruptLineChanged;

        /// <summary>True while the chip asks for an interrupt (the /INT pin is low).</summary>
        public bool InterruptLine { get; private set; }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <summary>First vector byte delivered — channel 0 raises <see cref="VectorBase"/>, channel 1 raises <c>VectorBase + 2</c>, etc. Default <c>0x10</c> (matches the Tiki-100 CTCVEC layout).</summary>
        public byte VectorBase
        {
            get => _vectorBase;
            set => _vectorBase = value;
        }

        /// <summary>Construct a CTC mapped at four consecutive I/O ports starting at <paramref name="startPort"/> (one port per channel). Clock-source wiring (<c>channel 2</c> from <c>channel 0</c>, <c>channel 3</c> from <c>channel 2</c>) follows the TIKI-100 cascade — override after construction if your machine wires differently.</summary>
        public Z80CTC(uint startPort, string name, byte vectorBase = DefaultVectorBase)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + 3;
            _vectorBase = vectorBase;

            _channels[0] = new CtcChannel(false, false, 2, false, 0, false, 0);
            _channels[1] = new CtcChannel(false, false, 2, false, 0, false, 0);
            _channels[2] = new CtcChannel(false, false, 1, false, 0, false, 0);
            _channels[3] = new CtcChannel(false, false, 1, false, 0, false, 0);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                _channels[i].Enable = false;
                _channels[i].Interrupt = false;
                _channels[i].TimeConst = 0;
                _channels[i].Count = 0;
                _channels[i].WriteTk = false;
                _channels[i].Pending = false;
                _channels[i].InService = false;
            }

            UpdateInterruptLine();
        }

        /// <summary>
        /// The CPU's interrupt acknowledge cycle: the highest channel that may interrupt goes from waiting to in
        /// service.
        /// </summary>
        /// <returns>
        /// The vector of that channel; <c>0xFF</c> when none asks (the chip then leaves the data bus alone).
        /// </returns>
        public byte AcknowledgeInterrupt()
        {
            int channel = HighestAllowedRequest();
            if (channel < 0) return 0xFF;
            _channels[channel].Pending = false;
            _channels[channel].InService = true;
            UpdateInterruptLine();
            return VectorOf(channel);
        }

        /// <summary>
        /// The CPU ran RETI: the highest channel in service is done, and a request that waited for it may ask.
        /// </summary>
        public void ReturnFromInterrupt()
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                if (!_channels[i].InService) continue;
                _channels[i].InService = false;
                UpdateInterruptLine();
                return;
            }
        }

        private byte VectorOf(int channel) => (byte)(_vectorBase + (channel * 2));

        // A channel in service holds back itself and all channels below it. -1 when none may ask.
        private int HighestAllowedRequest()
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                if (_channels[i].InService) return -1;
                if (_channels[i].Pending) return i;
            }

            return -1;
        }

        private void UpdateInterruptLine()
        {
            bool active = HighestAllowedRequest() >= 0;
            if (active == InterruptLine) return;
            InterruptLine = active;
            OnInterruptLineChanged?.Invoke(active);
        }

        /// <summary>
        /// Write a control byte, a time constant or the vector. The first write after a control byte with
        /// <c>bit2=1</c> is the time constant. Else a byte with bit 0 clear, to channel 0, is the vector: its five
        /// high bits serve all channels. (What the chip does with such a byte on channels 1-3 the manual does not
        /// say; it is taken as a control byte here.)
        ///
        /// <para>A write touches the one channel it is for. When that channel runs, its count goes on to zero
        /// before a new time constant is loaded; only the software reset (bit 1) stops it (UM008101-0601 p. 21-22).</para>
        /// </summary>
        public void WriteChannel(byte channel, byte value)
        {
            if (channel >= MaxChannels) return;
            CtcChannel p = _channels[channel];

            if (p.WriteTk)
            {
                p.WriteTk = false;
                p.TimeConst = value == 0 ? 256 : value;
                if (!p.Enable)
                {
                    p.Enable = true;
                    p.Count = p.TimeConst * p.Scale;
                }
            }
            else if (channel == 0 && (value & 0x01) == 0)
            {
                _vectorBase = (byte)(value & 0xF8);
                return;
            }
            else
            {
                p.Interrupt = (value & 0x80) != 0;
                if (!p.Interrupt)
                {
                    // Turning them on again "is not retroactive to a preceding zero-count condition" (p. 20).
                    p.Pending = false;
                    UpdateInterruptLine();
                }

                p.Use4MHz = (value & 0x40) == 0;
                int scale = !p.Use4MHz ? 1 : (value & 0x20) != 0 ? 256 : 16;
                if (scale != p.Scale)
                {
                    // The down-counter keeps its value when a running channel gets an other prescaler. Where the
                    // prescaler then stands the manual does not say; a full step is taken here.
                    p.Count = DownCounter(p) * scale;
                    p.Scale = scale;
                }

                p.WriteTk = (value & 0x04) != 0;
                if ((value & 0x02) != 0) p.Enable = false;
            }
        }

        // The down-counter: the steps to zero, the one that is under way counted in.
        private static int DownCounter(CtcChannel p) => (p.Count + p.Scale - 1) / p.Scale;

        /// <summary>
        /// Read the down-counter of a channel: "the number of counts-to-zero" (UM008101-0601 p. 6). 256 reads as 0.
        /// </summary>
        public byte ReadChannel(byte channel)
        {
            if (channel >= MaxChannels) return 0x00;
            return (byte)DownCounter(_channels[channel]);
        }

        /// <summary>
        /// Advance the system clock by <paramref name="cycles"/>: every running timer counts it. A channel that
        /// reaches zero with the interrupt bit set asks for an interrupt. A channel without a time constant does
        /// not run (UM008101-0601 p. 21).
        /// </summary>
        /// <param name="cycles">
        /// Clocks that went by.
        /// </param>
        public void Tick(int cycles)
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                CtcChannel p = _channels[i];
                if (p.Enable && p.Use4MHz) CountDown(i, cycles);
            }
        }

        // Count input clocks of a running channel. At zero the down-counter is loaded again from the time constant
        // register and the ZC/TO output gives a pulse (UM008101-0601 p. 6 and 17).
        private void CountDown(int channel, int clocks)
        {
            CtcChannel p = _channels[channel];
            p.Count -= clocks;
            while (p.Count <= 0)
            {
                p.Count += p.TimeConst * p.Scale;
                if (p.Interrupt)
                {
                    p.Pending = true;
                    OnInterruptRaised?.Invoke(VectorOf(channel));
                    UpdateInterruptLine();
                }

                PulseNextChannel(channel);
            }
        }

        // The TIKI-100 wires the output of channel 0 to the input of channel 2, and that of channel 2 to channel 3.
        private void PulseNextChannel(int channel)
        {
            int next = channel == 0 ? 2 : channel == 2 ? 3 : -1;
            if (next < 0) return;
            CtcChannel p = _channels[next];
            if (p.Enable && !p.Use4MHz) CountDown(next, 1);
        }

        /// <summary>
        /// <see cref="ISchedulableDevice"/> entry point — advance the CTC by exactly one
        /// CPU cycle. Register this chip at the CPU clock so one scheduler tick is one cycle.
        /// </summary>
        /// <remarks>
        /// This override is REQUIRED, and its absence was a silent trap. <c>ChipBase.Tick()</c>
        /// is a no-op virtual and <c>ChipBase.Clock(in SchedulerTick)</c> forwards to it; this
        /// class declares only the batched <see cref="Tick(int)"/>, which is an OVERLOAD, not
        /// an override. So a machine that registered the CTC with the DeviceScheduler before
        /// this existed got <c>Clock()</c> → <c>ChipBase.Tick()</c> → nothing at all: the
        /// counters would stop dead, the timer interrupt would never fire, and there would be
        /// no error of any kind to show for it — the machine would simply appear to hang.
        ///
        /// Stepping by one also gives the program each zero count at its own clock, where a batch gives them all at
        /// its end.
        /// </remarks>
        /// <param name="tick">
        /// Scheduler timing payload; unused — every tick is one cycle.
        /// </param>
        public override void Clock(in SchedulerTick tick) => Tick(1);

        /// <summary>
        /// System clocks between two zero counts of the channel, as it is programmed now.
        /// </summary>
        /// <param name="channel">
        /// Channel number, 0-3.
        /// </param>
        /// <returns>
        /// The clocks; 0 for a channel without a time constant and for a counter nothing is wired to.
        /// </returns>
        public int GetChannelCountOut(byte channel)
        {
            if (channel >= MaxChannels) return 0;
            CtcChannel p = _channels[channel];
            int input = p.Use4MHz ? 1 : channel == 2 ? GetChannelCountOut(0) : channel == 3 ? GetChannelCountOut(2) : 0;
            return p.TimeConst * p.Scale * input;
        }

        /// <summary>
        /// Reads a setting of a channel, which the processor can only write.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The byte, put together from the settings the chip keeps.
        /// </returns>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if ((uint)channel >= MaxChannels) return 0;
            CtcChannel c = _channels[channel];
            switch ((Z80CtcRegister)registerIndex)
            {
                case Z80CtcRegister.ControlWord:
                    // Bits 4 (edge) and 3 (trigger) are not kept.
                    return (byte)((c.Interrupt ? (byte)Z80CtcControlBits.InterruptEnable : 0)
                        | (c.Use4MHz ? 0 : (byte)Z80CtcControlBits.CounterMode)
                        | (c.Scale == 256 ? (byte)Z80CtcControlBits.Prescaler256 : 0)
                        | (c.WriteTk ? (byte)Z80CtcControlBits.TimeConstantFollows : 0)
                        | (c.Enable ? 0 : (byte)Z80CtcControlBits.Stopped)
                        | (byte)Z80CtcControlBits.ControlWord);
                case Z80CtcRegister.TimeConstant:
                    return (byte)c.TimeConst;
                case Z80CtcRegister.Vector:
                    return _vectorBase;
                default:
                    return 0;
            }
        }

        // ── IIODevice ──────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadChannel((byte)(port - _startPort));

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => WriteChannel((byte)(port - _startPort), value);
    }
}
