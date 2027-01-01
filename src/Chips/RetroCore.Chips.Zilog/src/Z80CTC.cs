//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Zilog, Z80 Family CPU Peripherals User Manual, UM008101-0601, Counter/Timer Channels
//   Zilog, Z-80 CTC Counter/Timer Circuit Product Specification, February 1980
//

using System;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Zilog
{
    /// <summary>
    /// Raised at each zero count of a channel whose interrupt is on.
    /// </summary>
    /// <param name="vector">
    /// The vector of the channel.
    /// </param>
    public delegate void InterruptRaisedHandler(byte vector);

    /// <summary>
    /// Raised when the interrupt output of the CTC changes.
    /// </summary>
    /// <param name="active">
    /// True while the CTC asks for an interrupt.
    /// </param>
    public delegate void InterruptLineChangedHandler(bool active);

    /// <summary>
    /// Raised at each pulse of a ZC/TO output.
    /// </summary>
    /// <param name="channel">
    /// The channel, 0 to 2.
    /// </param>
    public delegate void ZeroCountHandler(int channel);

    /// <summary>
    /// Zilog Z80 CTC (Z8430): four channels that count clocks or pulses down to zero.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A channel has a time constant, a down-counter and, for timer mode, a prescaler that divides the clock by 16
    /// or 256. At zero the counter is loaded again, the output ZC/TO gives a pulse (channel 3 has no such pin) and,
    /// if the program wants it, the channel asks for an interrupt.
    /// </para>
    /// <para>
    /// The input CLK/TRG of a channel is whatever the machine connects: a level it sets with
    /// <see cref="SetTrigger"/>, a steady clock (<see cref="ConnectClock"/>) or the output of another channel
    /// (<see cref="ConnectOutput"/>). An input with nothing on it never moves.
    /// </para>
    /// <para><b>Time</b></para>
    /// <para>
    /// The chip gets its time in whole clocks. A timer that starts by itself counts from the first clock after the
    /// write of its time constant; one that waits for a trigger counts from the second clock after the edge. A counter
    /// counts an edge when it comes: the real chip does it at the next clock. The machine does not tell the chip
    /// where in an instruction a write is, so the clocks between the write and the next machine cycle are left out.
    /// </para>
    /// <para><b>What the documents do not say</b></para>
    /// <list type="bullet">
    /// <item><description>The length of the ZC/TO pulse. Both its edges come in the clock of the zero count here.</description></item>
    /// <item><description>A word with bit 0 clear, written to channel 1, 2 or 3 when no time constant is awaited. It is left out.</description></item>
    /// <item><description>The down-counter after a reset. It reads 0 after the RESET pin; after the reset bit of a control word it stands where it was.</description></item>
    /// <item><description>An interrupt that is asked for or served when the reset bit is written. It stays; only a control word with bit 7 clear takes a request back.</description></item>
    /// <item><description>A change between timer and counter, or of the prescaler, while the channel runs. The count and the prescaler go on from where they are.</description></item>
    /// <item><description>An acknowledge when no channel asks. The answer is $FF, the empty bus.</description></item>
    /// <item><description>The vector after a reset. It is kept.</description></item>
    /// </list>
    /// </remarks>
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
        /// <summary>
        /// The number of channels.
        /// </summary>
        public const int MaxChannels = 4;

        private const byte DefaultVector = 0x10;
        private const byte VectorBits = 0xF8;
        private const byte EmptyBus = 0xFF;
        private const int ConstantRange = 256;

        // The channel control word, UM008101-0601 Table 5.
        private const int ControlWord = 0x01;
        private const int SoftwareReset = 0x02;
        private const int ConstantFollows = 0x04;
        private const int TriggerStarts = 0x08;
        private const int RisingEdge = 0x10;
        private const int Divide256 = 0x20;
        private const int CounterMode = 0x40;
        private const int InterruptEnable = 0x80;

        // A clock that never comes.
        private const long Never = long.MaxValue;
        private const int NotConnected = -1;

        private readonly Channel[] _channels = new Channel[MaxChannels];
        private readonly uint _startPort;
        private readonly uint _endPort;
        private byte _vector;

        // One bit for each channel. The lowest bit that is set is the highest priority.
        private int _requests;
        private int _inService;

        // The next clock at which a channel has something to do, and how many clocks are still to come until then.
        // So a call that does not get there brings no work but one subtraction. Clocks count from the start.
        private long _next = Never;
        private long _left = Never;

        /// <summary>
        /// Makes a CTC in the state after a reset, with nothing on its inputs.
        /// </summary>
        /// <param name="startPort">
        /// The port of channel 0. The other channels follow.
        /// </param>
        /// <param name="name">
        /// The name of the chip in the machine.
        /// </param>
        /// <param name="vectorBase">
        /// The vector until the program writes one. The real chip has none then.
        /// </param>
        public Z80CTC(uint startPort, string name, byte vectorBase = DefaultVector)
        {
            Name = name;
            _startPort = startPort;
            _endPort = startPort + MaxChannels - 1;
            _vector = vectorBase;
            for (int i = 0; i < MaxChannels; i++)
            {
                _channels[i].Target = NotConnected;
                _channels[i].Source = NotConnected;
                _channels[i].Due = Never;
            }
        }

        /// <summary>
        /// Raised at each zero count of a channel whose interrupt is on, also while its last request still waits.
        /// It comes before <see cref="OnInterruptLineChanged"/>.
        /// </summary>
        public event InterruptRaisedHandler? OnInterruptRaised;

        /// <summary>
        /// Raised when the interrupt output changes.
        /// </summary>
        public event InterruptLineChangedHandler? OnInterruptLineChanged;

        /// <summary>
        /// Raised at each pulse of the outputs ZC/TO0, ZC/TO1 and ZC/TO2.
        /// </summary>
        public event ZeroCountHandler? OnZeroCount;

        /// <summary>
        /// Gets a value indicating whether the CTC asks for an interrupt.
        /// </summary>
        public bool InterruptLine { get; private set; }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <summary>
        /// Gets or sets the vector of channel 0. The chip puts the number of the channel in bits 2 and 1.
        /// </summary>
        public byte VectorBase
        {
            get => _vector;
            set => _vector = value;
        }

        private long Now => _next - _left;

        // ── The pins ──

        /// <summary>
        /// Puts a steady clock on an input, with a rising edge each <paramref name="period"/> system clocks.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="period">
        /// System clocks from one rising edge to the next, at least 2 (UM008101-0601, CTC Counting and Timing).
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">There is no such channel, or the clock is too fast for the chip.</exception>
        public void ConnectClock(int channel, int period)
        {
            CheckChannel(channel, MaxChannels);
            ArgumentOutOfRangeException.ThrowIfLessThan(period, 2);
            Disconnect(channel);
            ref Channel c = ref _channels[channel];
            Hold(ref c);
            c.InputPeriod = period;
            Release(ref c);
        }

        /// <summary>
        /// Connects the output ZC/TO of a channel to the input CLK/TRG of another one.
        /// </summary>
        /// <param name="from">
        /// The channel with the output, 0 to 2. It goes to one input; for more use <see cref="OnZeroCount"/>.
        /// </param>
        /// <param name="to">
        /// The channel with the input, 0 to 3.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">There is no such pin.</exception>
        /// <exception cref="ArgumentException">The channels would count each other in a ring.</exception>
        public void ConnectOutput(int from, int to)
        {
            CheckChannel(from, MaxChannels - 1);
            CheckChannel(to, MaxChannels);
            for (int i = from; i != NotConnected; i = _channels[i].Source)
            {
                if (i == to) throw new ArgumentException("The channels would count each other in a ring.", nameof(to));
            }

            Disconnect(to);
            if (_channels[from].Target != NotConnected) _channels[_channels[from].Target].Source = NotConnected;
            _channels[from].Target = to;
            _channels[to].Source = from;
        }

        /// <summary>
        /// Sets the level of an input that has no clock and no output on it.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="high">
        /// The level. A change is an edge; the channel takes the one its control word chose.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">There is no such channel.</exception>
        /// <exception cref="InvalidOperationException">Something else is connected to the input.</exception>
        public void SetTrigger(int channel, bool high)
        {
            CheckChannel(channel, MaxChannels);
            ref Channel c = ref _channels[channel];
            if (c.InputPeriod != 0 || c.Source != NotConnected)
            {
                throw new InvalidOperationException("Something else is connected to this input of the CTC.");
            }

            if (c.InputHigh == high) return;
            c.InputHigh = high;
            if (high != ((c.Control & RisingEdge) != 0)) return;

            TakeEdge(channel);
        }

        /// <summary>
        /// The RESET pin: all channels stop and wait for a control word and a time constant; no interrupts.
        /// </summary>
        public override void Reset()
        {
            for (int i = 0; i < MaxChannels; i++)
            {
                ref Channel c = ref _channels[i];
                Hold(ref c);
                c.Control = 0;
                c.Constant = 0;
                c.Count = 0;
                c.State = ChannelState.Stopped;
                c.AwaitsConstant = false;
                Release(ref c);
            }

            _requests = 0;
            _inService = 0;
            UpdateInterruptLine();
        }

        // ── Interrupts ──

        /// <summary>
        /// The processor takes the interrupt: the highest channel that asks is served from now on.
        /// </summary>
        /// <returns>
        /// The vector of that channel, or $FF when none may ask.
        /// </returns>
        public byte AcknowledgeInterrupt()
        {
            if (!InterruptLine) return EmptyBus;

            int bit = _requests & -_requests;
            _requests ^= bit;
            _inService |= bit;
            UpdateInterruptLine();
            return VectorOf(int.TrailingZeroCount(bit));
        }

        /// <summary>
        /// The processor ran RETI: the highest channel in service is done, and lower ones may go on or ask.
        /// </summary>
        public void ReturnFromInterrupt()
        {
            _inService &= _inService - 1;
            UpdateInterruptLine();
        }

        // ── Registers ──

        /// <summary>
        /// A write to a channel: its time constant when that is awaited, else a control word (bit 0 set) or, on
        /// channel 0, the vector (bit 0 clear).
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3. There is nothing at other numbers.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void WriteChannel(byte channel, byte value)
        {
            if (channel >= MaxChannels) return;

            ref Channel c = ref _channels[channel];
            if (!c.AwaitsConstant && (value & ControlWord) == 0)
            {
                if (channel == 0) _vector = (byte)(value & VectorBits);
                return;
            }

            if (c.AwaitsConstant) LoadConstant(ref c, value);
            else LoadControl(channel, value);
        }

        /// <summary>
        /// Reads the down-counter of a channel. The count goes on undisturbed.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3. Other numbers read 0.
        /// </param>
        /// <returns>
        /// The counts left until zero; 0 stands for 256.
        /// </returns>
        public byte ReadChannel(byte channel)
        {
            if (channel >= MaxChannels) return 0;

            return (byte)CountOf(in _channels[channel]);
        }

        /// <summary>
        /// The clocks from one zero count of a channel to the next, as it is set now.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3. Other numbers give 0.
        /// </param>
        /// <returns>
        /// The clocks, at most <see cref="int.MaxValue"/>; 0 when the channel has no time constant, or counts pulses
        /// that do not come from a clock.
        /// </returns>
        public int GetChannelCountOut(byte channel)
        {
            if (channel >= MaxChannels) return 0;

            ref readonly Channel c = ref _channels[channel];
            if (c.State == ChannelState.Stopped) return 0;
            int constant = c.Constant == 0 ? ConstantRange : c.Constant;
            if ((c.Control & CounterMode) == 0) return constant * PrescalerOf(in c);
            long input = c.Source != NotConnected ? GetChannelCountOut((byte)c.Source) : c.InputPeriod;
            return (int)Math.Min(constant * input, int.MaxValue);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The control word is shown with bit 2 set while the time constant is awaited, and bit 1 while the channel
        /// is stopped.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if ((uint)channel >= MaxChannels) return 0;

            ref readonly Channel c = ref _channels[channel];
            switch ((Z80CtcRegister)registerIndex)
            {
                case Z80CtcRegister.ControlWord:
                    return (byte)(c.Control
                        | (c.AwaitsConstant ? ConstantFollows : 0)
                        | (c.State == ChannelState.Stopped ? SoftwareReset : 0));
                case Z80CtcRegister.TimeConstant: return c.Constant;
                case Z80CtcRegister.Vector: return _vector;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <inheritdoc/>
        public byte ReadPort(uint port) => ReadChannel((byte)(port - _startPort));

        /// <inheritdoc/>
        public void WritePort(uint port, byte value) => WriteChannel((byte)(port - _startPort), value);

        // ── Time ──

        /// <summary>
        /// Lets system clocks pass, one or many at once. The result is the same.
        /// </summary>
        /// <param name="cycles">
        /// The number of clocks.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Tick(int cycles)
        {
            if (cycles < _left) _left -= cycles;
            else RunTo(cycles);
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            if (tick.Clocks < _left) _left -= tick.Clocks;
            else RunTo(tick.Clocks);
        }

        // Runs through one or more clocks at which a channel has something to do.
        private void RunTo(long clocks)
        {
            while (clocks >= _left)
            {
                clocks -= _left;
                _left = 0;

                // Channel 0 first. An event may let the machine write to the chip, so each channel is looked at when
                // its turn comes.
                long now = _next;
                for (int i = 0; i < MaxChannels; i++)
                {
                    ref Channel c = ref _channels[i];
                    if (c.Due != now) continue;
                    if (c.State == ChannelState.Waiting)
                    {
                        TakeEdge(i);
                        continue;
                    }

                    LoadCounter(ref c);
                    c.Due = now + ((long)c.Count * c.Step);
                    ZeroCount(i);
                }

                Plan(now);
            }

            _left -= clocks;
        }

        private void Plan(long now)
        {
            long next = _channels[0].Due;
            for (int i = 1; i < MaxChannels; i++)
            {
                if (_channels[i].Due < next) next = _channels[i].Due;
            }

            _next = next;
            _left = next - now;
        }

        // The down-counter now. A channel that runs by a clock has it in the time left until its zero count.
        private int CountOf(in Channel c)
        {
            if (c.Step == 0) return c.Count;
            long steps = (c.Due - Now + c.Step - 1) / c.Step;
            return (int)Math.Min(steps, c.Loaded);
        }

        // Takes a channel out of time, so that its settings can be changed: the count and the position of the
        // prescaler get numbers again.
        private void Hold(ref Channel c)
        {
            if (c.Step != 0)
            {
                c.Count = CountOf(in c);
                c.Prescaler = (int)(((long)c.Count * c.Step) - (c.Due - Now));
                c.Step = 0;
            }

            c.Due = Never;
        }

        // Puts a channel back in time, as its settings are now.
        private void Release(ref Channel c)
        {
            long now = Now;
            bool counter = (c.Control & CounterMode) != 0;
            if (c.State == ChannelState.Waiting)
            {
                if (c.InputPeriod != 0) c.Due = now + ClocksToEdge(in c, now);
            }
            else if (c.State == ChannelState.Running && (!counter || c.InputPeriod != 0))
            {
                c.Step = counter ? c.InputPeriod : PrescalerOf(in c);
                if (c.Count == 0) c.Due = now;  // its zero count comes in this very clock
                else if (counter) c.Due = now + ClocksToEdge(in c, now) + ((long)(c.Count - 1) * c.Step);
                else c.Due = now + ((long)c.Count * c.Step) - (c.Prescaler < 0 ? c.Prescaler : c.Prescaler & (c.Step - 1));
            }

            Plan(now);
        }

        // Clocks from now to the next active edge of the clock on the input. The rising edges are at the multiples of
        // the period, the falling ones half a period later.
        private static long ClocksToEdge(in Channel c, long now)
        {
            int offset = (c.Control & RisingEdge) != 0 ? 0 : c.InputPeriod / 2;
            return c.InputPeriod - ((now - offset + c.InputPeriod) % c.InputPeriod);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PrescalerOf(in Channel c) => (c.Control & Divide256) != 0 ? 256 : 16;

        // ── The channels ──

        private void LoadConstant(ref Channel c, byte value)
        {
            c.AwaitsConstant = false;
            c.Constant = value;

            // A channel in operation counts to zero first and takes the new constant then.
            if (c.State == ChannelState.Running) return;

            Hold(ref c);
            LoadCounter(ref c);
            if ((c.Control & (CounterMode | TriggerStarts)) == TriggerStarts) c.State = ChannelState.Waiting;
            else Start(ref c, delay: 0);
            Release(ref c);
        }

        private static void Start(ref Channel c, int delay)
        {
            c.State = ChannelState.Running;
            c.Prescaler = -delay;
        }

        private void LoadControl(int channel, byte value)
        {
            ref Channel c = ref _channels[channel];
            bool otherEdge = ((c.Control ^ value) & RisingEdge) != 0;
            Hold(ref c);

            // The reset bit "is not a stored condition", and bit 2 is kept as AwaitsConstant.
            c.Control = (byte)(value & ~(SoftwareReset | ConstantFollows));
            c.AwaitsConstant = (value & ConstantFollows) != 0;

            if ((value & SoftwareReset) != 0) c.State = ChannelState.Stopped;

            // There is no trigger to wait for in counter mode.
            else if (c.State == ChannelState.Waiting && (value & CounterMode) != 0) Start(ref c, delay: 0);
            Release(ref c);

            // No interrupt, now or for a zero count that was.
            if ((value & InterruptEnable) == 0)
            {
                _requests &= ~(1 << channel);
                UpdateInterruptLine();
            }

            // "Reprogramming the CLK/TRG slope during operation is equivalent to issuing an active edge"
            // (the product specification, Trigger Slope).
            if (otherEdge) TakeEdge(channel);
        }

        // An active edge on the input: a counter counts, a waiting timer starts. A timer that runs does not care.
        private void TakeEdge(int channel)
        {
            ref Channel c = ref _channels[channel];
            if (c.State == ChannelState.Waiting)
            {
                // "The timer begins operation on the second succeeding rising edge" of the clock.
                Hold(ref c);
                Start(ref c, delay: 1);
                Release(ref c);
            }
            else if (c.State == ChannelState.Running && (c.Control & CounterMode) != 0)
            {
                bool clocked = c.InputPeriod != 0;
                if (clocked) Hold(ref c);
                bool zero = --c.Count <= 0;
                if (zero) LoadCounter(ref c);
                if (clocked) Release(ref c);
                if (zero) ZeroCount(channel);
            }
        }

        private static void LoadCounter(ref Channel c)
        {
            c.Count = c.Constant == 0 ? ConstantRange : c.Constant;
            c.Loaded = c.Count;
        }

        // The down-counter went through zero and is loaded again: the channel asks, and its output gives a pulse.
        private void ZeroCount(int channel)
        {
            ref Channel c = ref _channels[channel];
            if ((c.Control & InterruptEnable) != 0)
            {
                _requests |= 1 << channel;
                OnInterruptRaised?.Invoke(VectorOf(channel));
                UpdateInterruptLine();
            }

            if (channel == MaxChannels - 1) return;

            // The pulse has a rising and a falling edge, and the channel behind it takes one of them.
            if (c.Target != NotConnected) TakeEdge(c.Target);
            OnZeroCount?.Invoke(channel);
        }

        private byte VectorOf(int channel) => (byte)((_vector & VectorBits) | (channel << 1));

        // A channel may ask when neither it nor a higher one is in service.
        private void UpdateInterruptLine()
        {
            int highestRequest = _requests & -_requests;
            int highestInService = _inService & -_inService;
            bool active = highestRequest != 0 && (highestInService == 0 || highestRequest < highestInService);
            if (active == InterruptLine) return;

            InterruptLine = active;
            OnInterruptLineChanged?.Invoke(active);
        }

        // Takes a clock or an output off an input.
        private void Disconnect(int channel)
        {
            ref Channel c = ref _channels[channel];
            c.InputPeriod = 0;
            if (c.Source != NotConnected) _channels[c.Source].Target = NotConnected;
            c.Source = NotConnected;
        }

        private static void CheckChannel(int channel, int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(channel);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, count);
        }

        private enum ChannelState : byte
        {
            // No time constant since the last reset.
            Stopped,

            // A timer that has its time constant and waits for an edge on its input.
            Waiting,

            Running,
        }

        private struct Channel
        {
            public long Due;            // the clock of its zero count, or of the edge it waits for
            public int Step;            // clocks for one count; 0 = Count holds the down-counter, else Due does
            public int Count;           // the down-counter, 1 to 256
            public int Loaded;          // what the down-counter started from
            public int Prescaler;       // clocks since the last count, while the channel is held; -1 = starts a clock later
            public int InputPeriod;     // of the clock on the input; 0 = none
            public int Source;          // the channel whose output is on the input
            public int Target;          // the channel whose input is on the output
            public ChannelState State;
            public byte Control;
            public byte Constant;
            public bool AwaitsConstant;
            public bool InputHigh;
        }
    }
}
