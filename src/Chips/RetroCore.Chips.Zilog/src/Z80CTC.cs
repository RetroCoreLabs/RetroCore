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
    /// Per-channel CTC programming state.
    /// </summary>
    internal class CtcChannel
    {
        public bool Enable;
        public bool Interrupt;
        public int Scale;
        public bool Use4MHz;
        public int TimeConst;
        public bool WriteTk;
        public int Count;
        public int CntOut;
        public int CntIn;

        public CtcChannel(bool enable, bool interrupt, int scale, bool use4MHz, int timeConst, bool writeTk, int count, int cntOut)
        {
            Enable = enable;
            Interrupt = interrupt;
            Scale = scale;
            Use4MHz = use4MHz;
            TimeConst = timeConst;
            WriteTk = writeTk;
            Count = count;
            CntOut = cntOut;
            CntIn = 0;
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
    /// <para><b>Interrupt wiring:</b> The CTC does not know about the CPU —
    /// it raises <see cref="OnInterruptRaised"/> when a channel expires with
    /// the interrupt bit set. The machine subscribes this to its CPU's IM 2
    /// entry point:</para>
    ///
    /// <code>
    /// ctc.OnInterruptRaised += vec => cpu.SetINT(vec);
    /// </code>
    /// </summary>
    [Chip(4_000_000,
        Name = "Z80 CTC",
        Description = "Counter/Timer Circuit — four channels, cascadable, Mode-2 vectored interrupts",
        Manufacturer = "Zilog",
        PartNumber = "Z8430",
        Year = 1976)]
    public class Z80CTC : ChipBase, IIODevice
    {
        /// <summary>Number of channels on a single CTC chip.</summary>
        public const int MaxChannels = 4;

        private const byte DefaultVectorBase = 0x10;

        private readonly CtcChannel[] _channels = new CtcChannel[MaxChannels];
        private readonly uint _startPort;
        private readonly uint _endPort;
        private byte _vectorBase;

        /// <summary>Raised when any enabled channel with the interrupt bit set rolls over. <see cref="Tick"/> drives this.</summary>
        public event InterruptRaisedHandler? OnInterruptRaised;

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

            _channels[0] = new CtcChannel(false, false, 2, false, 0, false, 0, 0);
            _channels[1] = new CtcChannel(false, false, 2, false, 0, false, 0, 0);
            _channels[2] = new CtcChannel(false, false, 1, false, 0, false, 0, 0);
            _channels[3] = new CtcChannel(false, false, 1, false, 0, false, 0, 0);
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
                _channels[i].CntOut = 0;
                _channels[i].CntIn = 0;
                _channels[i].WriteTk = false;
            }
        }

        /// <summary>Write a control byte or time-constant byte to the given channel. First write after control with <c>bit2=1</c> selects time-constant follow-up; otherwise the byte is interpreted as a fresh control register.</summary>
        public void WriteChannel(byte channel, byte value)
        {
            if (channel >= MaxChannels) return;
            CtcChannel p = _channels[channel];

            if (p.WriteTk)
            {
                p.WriteTk = false;
                p.TimeConst = value == 0 ? 256 : value;
                p.Enable = true;
            }
            else
            {
                p.Interrupt = (value & 0x80) != 0;
                if ((value & 0x40) != 0)
                {
                    p.Use4MHz = false;
                    p.Scale = 1;
                }
                else
                {
                    p.Use4MHz = true;
                    p.Scale = (value & 0x20) != 0 ? 256 : 16;
                }
                p.WriteTk = (value & 0x04) != 0;
                p.Enable = (value & 0x02) == 0;
            }

            RecalculateCascade();
        }

        /// <summary>Read the current counter value for the given channel — returns <c>count / cntin</c> to model the down-counter's display.</summary>
        public byte ReadChannel(byte channel)
        {
            if (channel >= MaxChannels) return 0x00;
            int divisor = _channels[channel].CntIn;
            if (divisor == 0) return 0x00;
            return (byte)(_channels[channel].Count / divisor);
        }

        /// <summary>Advance every enabled channel by <paramref name="cycles"/> ticks.  Raises <see cref="OnInterruptRaised"/> for any channel whose counter rolls over and has the interrupt bit set.  Matches the reference TIKI-100 TikiCtc.updateCTC behaviour exactly — the enable flag gates the decrement but the overflow check + fire runs unconditionally.  The guest's BIOS is responsible for only setting the interrupt bit on channels it has actually programmed with a valid time constant; attempts to "helpfully" skip unconfigured channels broke drive detection on the TIKI ROM so we intentionally mirror the minimal original.</summary>
        public void Tick(int cycles)
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                CtcChannel p = _channels[i];

                if (p.Enable) p.Count -= cycles;

                if (p.Count <= 0)
                {
                    p.Count += p.CntOut;
                    if (p.Interrupt)
                    {
                        byte vec = (byte)(_vectorBase + (i * 2));
                        OnInterruptRaised?.Invoke(vec);
                    }
                }
            }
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
        /// Per-cycle stepping is also the more faithful behaviour: <see cref="Tick(int)"/>
        /// subtracts the whole batch and then checks for rollover ONCE, so a batch larger than
        /// a channel's <c>cntOut</c> would drop pulses. Stepping by one cannot. In practice the
        /// two agree, because the old caller passed one instruction's cycles (a few tens at
        /// most) against a <c>cntOut</c> of ~80000 for the TIKI-100's 50 Hz timer.
        /// </remarks>
        /// <param name="tick">
        /// Scheduler timing payload; unused — every tick is one cycle.
        /// </param>
        public override void Clock(in SchedulerTick tick) => Tick(1);

        /// <summary>Current configured <c>cntOut</c> for the channel — how many ticks between pulses.</summary>
        public int GetChannelCountOut(byte channel)
        {
            if (channel >= MaxChannels) return 0;
            return _channels[channel].CntOut;
        }

        // ── IIODevice ──────────────────────────────────────────────────────

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadChannel((byte)(port - _startPort));

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => WriteChannel((byte)(port - _startPort), value);

        private void RecalculateCascade()
        {
            // TIKI-100 cascade: channel 2 clocked by channel 0, channel 3 clocked by channel 2.
            _channels[2].CntIn = _channels[0].CntOut;
            _channels[3].CntIn = _channels[2].CntOut;

            for (int i = 0; i < MaxChannels; i++)
            {
                CtcChannel p = _channels[i];
                p.CntOut = p.TimeConst * p.Scale * (p.Use4MHz ? 1 : p.CntIn);
                p.Count = p.CntOut;
            }
        }
    }
}
