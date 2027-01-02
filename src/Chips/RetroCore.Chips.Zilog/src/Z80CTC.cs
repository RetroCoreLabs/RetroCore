//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   [UM] Zilog Z80 CPU Peripherals User Manual, UM008101-0601, chapter "Counter/Timer Channels", pages 1 to 31
//   [PS] Zilog Z80 CTC Product Specification, February 1980
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Zilog
{
    /// <summary>
    /// Raised when the INT output of the CTC changes.
    /// </summary>
    /// <param name="active">
    /// True while the chip asks for an interrupt (the pin is low).
    /// </param>
    public delegate void InterruptLineChangedHandler(bool active);

    /// <summary>
    /// Raised when a channel starts to ask for an interrupt.
    /// </summary>
    /// <param name="vectorByte">
    /// The vector the channel will give when the CPU acknowledges it.
    /// </param>
    public delegate void InterruptRaisedHandler(byte vectorByte);

    /// <summary>
    /// Zilog Z80 CTC (Z8430): four counters that count clocks or pulses down to zero, start again and may interrupt.
    /// </summary>
    /// <remarks>
    /// <para><b>A channel</b></para>
    /// Each channel has a control word, a time constant and a down-counter ([UM] pages 4 to 6):
    ///  - Timer mode: the system clock, divided by 16 or 256, counts the channel down.
    ///  - Counter mode: each active edge on the channel's CLK/TRG input counts it down.
    ///  - At zero the counter is loaded again with the time constant, ZC/TO gives a pulse (channels 0 to 2 only), and the
    ///    channel asks for an interrupt when that is enabled.
    /// <para><b>The pins of a board</b></para>
    /// The machine wires the CLK/TRG inputs: <see cref="ConnectZeroCount"/> for the ZC/TO output of another channel,
    /// <see cref="ConnectClock"/> for a steady clock, <see cref="PulseTrigger"/> for a single pulse. An input nobody wired
    /// never moves. The chip takes its IEI pin as high: it is the first in the interrupt chain.
    /// <para><b>Where the manuals are silent</b></para>
    /// Chosen here:
    ///  - A pulse rises and falls within one clock, so it counts once whichever edge bit 4 selects.
    ///  - A new prescaler factor for a running timer is used after the prescaler's present round.
    ///  - A channel stopped by a software reset keeps the count it had until a time constant is loaded.
    ///  - A software reset with interrupts left enabled keeps a request that is waiting; a channel in service stays in
    ///    service until RETI or a hardware reset.
    ///  - A hardware reset keeps the vector and clears the control words and counts.
    ///  - An acknowledge while no channel asks reads FFh, as a data bus nobody drives.
    /// The timer starts on the clock after the write of the time constant. [UM] page 21 says "the rising edge of T2 of the
    /// machine cycle following"; the chip is not told where in a machine cycle the write came.
    /// </remarks>
    [Chip(4_000_000,
        Name = "Z80 CTC",
        Description = "Counter/Timer Circuit — four channels, cascadable, Mode-2 vectored interrupts",
        Manufacturer = "Zilog",
        PartNumber = "Z8430",
        Year = 1976)]
    [ChipRegisterMap(typeof(Z80CtcPort))]
    // The channels keep their numbers: the data sheet numbers them. Zilog Z80 Family CPU Peripherals User Manual
    // (UM008101-0601), chapter "Counter/Timer Channels", Table 1 "Channel Values": Channel 0 to Channel 3.
    [ChipIndirectRegisterMap(typeof(Z80CtcRegister), RegionName = "Written to the channel", ChannelCount = MaxChannels)]
    public class Z80CTC : ChipBase, IIODevice, IIndirectRegisterFile
    {
        private readonly Channel[] _channels = new Channel[MaxChannels];

        // Clocks the counters have been moved on to, and clocks that came after. The counters are only moved when a channel
        // reaches zero or somebody looks, so most calls of Tick just add.
        private long _now;
        private long _owed;
        private long _untilEvent = Never;

        // One bit for each channel.
        private int _pending;
        private int _inService;
        private int _newRequests;

        /// <summary>
        /// Number of channels in the chip.
        /// </summary>
        public const int MaxChannels = 4;

        // Bits of the control word that Z80CtcControlBits does not name ([UM] Table 5, pages 19 and 20).
        private const byte RisingEdge = 1 << 4;
        private const byte WaitForTrigger = 1 << 3;
        private const byte SoftwareReset = 1 << 1;

        private const byte VectorMask = 0xF8;       // bits 7 to 3 come from the user ([UM] Table 7, page 23)
        private const byte NoVector = 0xFF;
        private const int LastChannelWithOutput = 2; // channel 3 has no ZC/TO pin ([UM] page 15)
        private const int FullCount = 256;          // a time constant of 0 ([UM] page 22)
        private const int NoInput = -1;
        private const long Never = long.MaxValue;

        // A timer started by a trigger decrements its prescaler two clocks later ([UM] page 21), one more than usual.
        private const int TriggerDelay = 1;

        /// <summary>
        /// Raised when a channel starts to ask for an interrupt, with its vector.
        /// </summary>
        public event InterruptRaisedHandler? OnInterruptRaised;

        /// <summary>
        /// Raised when the INT output changes.
        /// </summary>
        public event InterruptLineChangedHandler? OnInterruptLineChanged;

        /// <summary>
        /// Create a CTC on four consecutive ports, one for each channel.
        /// </summary>
        /// <param name="startPort">
        /// Port of channel 0.
        /// </param>
        /// <param name="name">
        /// Name of the chip in lists and logs.
        /// </param>
        /// <param name="vectorBase">
        /// Vector of channel 0 until the program writes one.
        /// </param>
        public Z80CTC(uint startPort, string name, byte vectorBase = 16)
        {
            Name = name;
            StartPort = startPort;
            EndPort = startPort + MaxChannels - 1;
            for (int i = 0; i < MaxChannels; i++) _channels[i] = new Channel();
            VectorBase = vectorBase;
            Reset();
        }

        /// <summary>
        /// True while the chip asks for an interrupt (the INT pin is low).
        /// </summary>
        public bool InterruptLine { get; private set; }

        /// <inheritdoc/>
        public uint StartPort { get; }

        /// <inheritdoc/>
        public uint EndPort { get; }

        /// <summary>
        /// Vector of channel 0. The other channels follow in steps of two.
        /// </summary>
        public byte VectorBase
        {
            get => _vectorBase;
            set => _vectorBase = (byte)(value & VectorMask);
        }
        private byte _vectorBase;

        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>
        /// The RESET pin: all channels stop and all interrupts are off ([UM] page 15).
        /// </summary>
        /// <remarks>
        /// What the machine wired to the inputs stays.
        /// </remarks>
        public override void Reset()
        {
            Settle();
            for (int i = 0; i < MaxChannels; i++) _channels[i].Clear();
            _pending = 0;
            _inService = 0;
            _newRequests = 0;
            _untilEvent = Never;
            UpdateInterruptLine();
        }

        #region Wiring of the CLK/TRG inputs

        /// <summary>
        /// Wire the ZC/TO output of one channel to the CLK/TRG input of another.
        /// </summary>
        /// <param name="source">
        /// Channel 0, 1 or 2; channel 3 has no output pin.
        /// </param>
        /// <param name="target">
        /// Channel whose input gets the pulses, in place of what was wired to it.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="source"/> has no output or <paramref name="target"/> is no channel.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// Thrown when the wire would close a ring of channels.
        /// </exception>
        public void ConnectZeroCount(byte source, byte target)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(source, LastChannelWithOutput);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(target, MaxChannels);
            for (int channel = source; channel != NoInput; channel = _channels[channel].InputChannel)
            {
                if (channel == target) throw new ArgumentException("The wire would close a ring of channels.", nameof(target));
            }

            Settle();
            _channels[target].InputChannel = source;
            _channels[target].InputPeriod = 0;
            FindNextEvent();
        }

        /// <summary>
        /// Wire a steady clock to the CLK/TRG input of a channel.
        /// </summary>
        /// <param name="channel">
        /// Channel whose input gets the clock, in place of what was wired to it.
        /// </param>
        /// <param name="systemClocksPerPulse">
        /// Clocks of the chip between two pulses. [UM] page 26 allows no fewer than 2.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Thrown when <paramref name="channel"/> is no channel or <paramref name="systemClocksPerPulse"/> is below 2.
        /// </exception>
        public void ConnectClock(byte channel, int systemClocksPerPulse)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, MaxChannels);
            ArgumentOutOfRangeException.ThrowIfLessThan(systemClocksPerPulse, 2);

            Settle();
            _channels[channel].InputChannel = NoInput;
            _channels[channel].InputPeriod = systemClocksPerPulse;
            FindNextEvent();
        }

        /// <summary>
        /// Give one pulse on the CLK/TRG input of a channel.
        /// </summary>
        /// <remarks>
        /// In counter mode it counts the channel down by one; a timer that waits for its trigger starts.
        /// </remarks>
        /// <param name="channel">
        /// Channel number, 0 to 3. Others do nothing.
        /// </param>
        public void PulseTrigger(byte channel)
        {
            if (channel >= MaxChannels) return;

            Settle();
            ActiveEdge(channel);
            FindNextEvent();
            ReportRequests();
        }

        #endregion Wiring of the CLK/TRG inputs

        #region Interrupts

        /// <summary>
        /// The CPU's interrupt acknowledge: the highest channel that asks gives its vector and is in service.
        /// </summary>
        /// <returns>
        /// Bits 7 to 3 from the program, bits 2 and 1 the channel, bit 0 clear ([UM] page 8); FFh when no channel asks.
        /// </returns>
        public byte AcknowledgeInterrupt()
        {
            Settle();
            int asking = AskingChannels();
            if (asking == 0) return NoVector;

            int channel = System.Numerics.BitOperations.TrailingZeroCount(asking);
            _pending &= ~(1 << channel);
            _inService |= 1 << channel;
            byte vector = VectorOf(channel);
            if (LogOn) Logger.Log($"{Name}: Interrupt acknowledge, channel {channel} vector {vector:X2}", Logger.LogLevel.Device);
            UpdateInterruptLine();
            return vector;
        }

        /// <summary>
        /// The CPU ran RETI: the highest channel in service is done, and lower ones may ask again ([UM] pages 29 and 30).
        /// </summary>
        public void ReturnFromInterrupt()
        {
            Settle();
            _inService &= _inService - 1;
            UpdateInterruptLine();
        }

        #endregion Interrupts

        #region Registers

        /// <summary>
        /// Write a control word, a time constant or the vector to a channel ([UM] pages 18 to 23).
        /// </summary>
        /// <param name="channel">
        /// Channel number, 0 to 3. Others do nothing.
        /// </param>
        /// <param name="value">
        /// The time constant when the last control word said one follows. Otherwise a control word when bit 0 is set, and
        /// the vector when it is clear and the channel is 0.
        /// </param>
        public void WriteChannel(byte channel, byte value)
        {
            if (channel >= MaxChannels) return;

            Settle();
            if ((_channels[channel].Control & (byte)Z80CtcControlBits.TimeConstantFollows) != 0)
            {
                if (LogOn) Logger.Log($"{Name}: Channel {channel} time constant {value:X2}", Logger.LogLevel.Device);
                WriteTimeConstant(_channels[channel], value);
            }
            else if ((value & (byte)Z80CtcControlBits.ControlWord) != 0)
            {
                if (LogOn) Logger.Log($"{Name}: Channel {channel} control word {value:X2}", Logger.LogLevel.Device);
                WriteControlWord(channel, value);
            }
            else if (channel == 0)
            {
                if (LogOn) Logger.Log($"{Name}: Vector {value:X2}", Logger.LogLevel.Device);
                VectorBase = value;
            }

            FindNextEvent();
            ReportRequests();
        }

        /// <summary>
        /// Read the down-counter of a channel ([UM] page 6). The count is not disturbed.
        /// </summary>
        /// <param name="channel">
        /// Channel number, 0 to 3.
        /// </param>
        /// <returns>
        /// Counts left to zero; 0 stands for 256, and is also the answer for a channel that does not exist.
        /// </returns>
        public byte ReadChannel(byte channel)
        {
            if (channel >= MaxChannels) return 0;

            Settle();
            return (byte)_channels[channel].Count;
        }

        /// <summary>
        /// Clocks of the chip between two zero counts of a channel, as it is programmed and wired now.
        /// </summary>
        /// <param name="channel">
        /// Channel number, 0 to 3.
        /// </param>
        /// <returns>
        /// Time constant times prescaler for a timer ([UM] page 17), time constant times the distance of the input pulses for
        /// a counter; 0 for a channel without a time constant or a counter without a steady input.
        /// </returns>
        public int GetChannelCountOut(byte channel)
        {
            if (channel >= MaxChannels) return 0;

            long clocks = 1;
            int current = channel;
            while (true)
            {
                Channel c = _channels[current];
                if (!c.HasTimeConstant) return 0;

                clocks *= c.FullCountValue;
                if (!c.IsCounter)
                {
                    clocks *= c.PrescalerFactor;
                    break;
                }

                if (c.InputPeriod != 0)
                {
                    clocks *= c.InputPeriod;
                    break;
                }

                if (c.InputChannel == NoInput) return 0;
                current = c.InputChannel;
            }

            return (int)Math.Min(clocks, int.MaxValue);
        }

        /// <inheritdoc/>
        public bool IsMappedPort(uint port)
        {
            return port >= StartPort && port <= EndPort;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read changes nothing in the chip, so peeking is the same.
        /// </remarks>
        public byte ReadPort(uint port)
        {
            return IsMappedPort(port) ? ReadChannel((byte)(port - StartPort)) : (byte)0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The same as the read: that one only counts the clocks the chip has slept through, and no channel reaches zero in
        /// those.
        /// </remarks>
        public override byte PeekPort(uint port) => ReadPort(port);

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            if (IsMappedPort(port)) WriteChannel((byte)(port - StartPort), value);
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if (channel < 0 || channel >= MaxChannels) return 0;

            Channel c = _channels[channel];
            switch ((Z80CtcRegister)registerIndex)
            {
                case Z80CtcRegister.ControlWord:
                    int stopped = c.HasTimeConstant ? 0 : (int)Z80CtcControlBits.Stopped;
                    return (byte)((c.Control & ~SoftwareReset) | (int)Z80CtcControlBits.ControlWord | stopped);
                case Z80CtcRegister.TimeConstant:
                    return c.TimeConstant;
                case Z80CtcRegister.Vector:
                    return VectorBase;
                default:
                    return 0;
            }
        }

        #endregion Registers

        #region Clock

        /// <summary>
        /// Let system clocks go by. One call for many clocks gives the same as many calls for one.
        /// </summary>
        /// <param name="cycles">
        /// Number of clocks.
        /// </param>
        public void Tick(int cycles)
        {
            if (cycles <= 0) return;

            _owed += cycles;
            if (_owed >= _untilEvent) RunEvents();
        }

        /// <inheritdoc/>
        public override void Clock(in SchedulerTick tick)
        {
            _owed += tick.Clocks;
            if (_owed >= _untilEvent) RunEvents();
        }

        #endregion Clock

        // Go from event to event until the clocks left do not reach the next one.
        private void RunEvents()
        {
            while (_owed >= _untilEvent)
            {
                long clocks = _untilEvent;
                _owed -= clocks;
                MoveOn(clocks);
                FindNextEvent();
                ReportRequests();
            }
        }

        // Bring the counters up to the present. No channel reaches zero in the clocks that are owed.
        private void Settle()
        {
            if (_owed == 0) return;

            long clocks = _owed;
            _owed = 0;
            if (_untilEvent != Never) _untilEvent -= clocks;
            MoveOn(clocks);
        }

        // Move all channels on, at most to the next event. First every channel gets the clocks, then the zero counts and
        // triggers at the end of them are handled: a pulse at the end must not make another channel count the clocks before.
        private void MoveOn(long clocks)
        {
            long before = _now;
            _now += clocks;

            int zero = 0;
            int triggered = 0;
            for (int i = 0; i < MaxChannels; i++)
            {
                Channel c = _channels[i];
                if (!c.HasTimeConstant) continue;

                if (!c.IsCounter && c.IsRunning)
                {
                    c.CountClocks(clocks);
                }
                else
                {
                    if (c.InputPeriod == 0) continue;
                    int edges = (int)((_now / c.InputPeriod) - (before / c.InputPeriod));
                    if (c.IsCounter) c.Count -= edges;
                    else if (edges > 0) triggered |= 1 << i;
                }

                if (c.Count == 0) zero |= 1 << i;
            }

            for (int i = 0; (zero | triggered) >> i != 0; i++)
            {
                if ((zero >> i & 1) != 0) ZeroCount(i);
                if ((triggered >> i & 1) != 0) ActiveEdge(i);
            }
        }

        // Clocks until the next zero count or trigger that the clocks alone can bring.
        private void FindNextEvent()
        {
            long next = Never;
            for (int i = 0; i < MaxChannels; i++)
            {
                Channel c = _channels[i];
                if (!c.HasTimeConstant) continue;

                long clocks;
                if (!c.IsCounter && c.IsRunning)
                {
                    clocks = c.Prescaler + ((long)(c.Count - 1) * c.PrescalerFactor);
                }
                else
                {
                    if (c.InputPeriod == 0) continue;
                    int edges = c.IsCounter ? c.Count : 1;
                    clocks = ((long)edges * c.InputPeriod) - (_now % c.InputPeriod);
                }

                if (clocks < next) next = clocks;
            }

            _untilEvent = next;
        }

        // "In the Counter mode, every active edge on this pin decrements the down-counter. In the TIMER mode, an active edge on
        // this pin initiates the timing function" ([UM] page 15).
        private void ActiveEdge(int channel)
        {
            Channel c = _channels[channel];
            if (!c.HasTimeConstant) return;

            if (c.IsCounter)
            {
                c.Count--;
                if (c.Count == 0) ZeroCount(channel);
            }
            else if (!c.IsRunning)
            {
                // A timer that runs takes no notice: it "operates continuously [...] until stopped by a reset" ([PS]).
                c.IsRunning = true;
                c.Prescaler = c.PrescalerFactor + TriggerDelay;
            }
        }

        // Load again, ask for an interrupt, and give the pulse on ZC/TO ([UM] pages 6 and 17).
        private void ZeroCount(int channel)
        {
            Channel c = _channels[channel];
            c.Count = c.FullCountValue;

            int bit = 1 << channel;
            if ((c.Control & (byte)Z80CtcControlBits.InterruptEnable) != 0 && (_pending & bit) == 0)
            {
                _pending |= bit;
                _newRequests |= bit;
            }

            for (int target = 0; target < MaxChannels; target++)
            {
                if (_channels[target].InputChannel == channel) ActiveEdge(target);
            }
        }

        private void WriteControlWord(int channel, byte value)
        {
            Channel c = _channels[channel];
            bool wasCounter = c.IsCounter;
            bool edgeChanged = ((c.Control ^ value) & RisingEdge) != 0;
            c.Control = value;

            // Enabling again later does not bring the request back ([UM] page 20: "not retroactive").
            if ((value & (byte)Z80CtcControlBits.InterruptEnable) == 0) _pending &= ~(1 << channel);

            if ((value & SoftwareReset) != 0)
            {
                // "After a software reset a new time constant word must be written" ([PS], Reset).
                c.HasTimeConstant = false;
                c.IsRunning = false;
                return;
            }

            if (!c.HasTimeConstant) return;

            if (wasCounter && !c.IsCounter) c.StartTimer();

            // Changing the edge "is equivalent to issuing an active edge": a counter counts, a timer that waits for its
            // trigger starts ([PS], Channel Control Word Programming, Trigger Slope).
            if (edgeChanged) ActiveEdge(channel);
        }

        private static void WriteTimeConstant(Channel c, byte value)
        {
            c.Control &= unchecked((byte)~(byte)Z80CtcControlBits.TimeConstantFollows);
            c.TimeConstant = value;

            // A channel in operation counts to zero first and takes the new constant then ([UM] pages 21 and 22).
            if (c.HasTimeConstant && (c.IsCounter || c.IsRunning)) return;

            c.HasTimeConstant = true;
            c.Count = c.FullCountValue;
            if (!c.IsCounter) c.StartTimer();
        }

        // Tell the machine about requests that are new, after the state of the chip is complete.
        private void ReportRequests()
        {
            int requests = _newRequests;
            _newRequests = 0;
            for (int i = 0; requests >> i != 0; i++)
            {
                if ((requests >> i & 1) == 0) continue;
                if (LogOn) Logger.Log($"{Name}: Channel {i} asks for an interrupt", Logger.LogLevel.Device);
                OnInterruptRaised?.Invoke(VectorOf(i));
            }

            UpdateInterruptLine();
        }

        private byte VectorOf(int channel)
        {
            return (byte)(VectorBase | (channel << 1));
        }

        // Channels that ask and are above every channel in service. Channel 0 is the highest ([UM] pages 7 and 28).
        private int AskingChannels()
        {
            int highestInService = _inService & -_inService;
            return _inService == 0 ? _pending : _pending & (highestInService - 1);
        }

        private void UpdateInterruptLine()
        {
            bool active = AskingChannels() != 0;
            if (active == InterruptLine) return;

            InterruptLine = active;
            OnInterruptLineChanged?.Invoke(active);
        }

        // One counter/timer channel.
        private sealed class Channel
        {
            // Control word as written; TimeConstantFollows is cleared when the time constant came.
            public byte Control;
            public byte TimeConstant;

            // False after a reset: the channel stands still until a time constant is written.
            public bool HasTimeConstant;

            // Timer mode: false while the timer waits for its trigger.
            public bool IsRunning;

            // Counts left to zero, 1 to 256, and clocks left to the next count of a timer.
            public int Count;
            public int Prescaler;

            // What the machine wired to CLK/TRG: the output of a channel, or a clock with so many system clocks a pulse.
            public int InputChannel = NoInput;
            public int InputPeriod;

            public bool IsCounter => (Control & (byte)Z80CtcControlBits.CounterMode) != 0;

            public int PrescalerFactor => (Control & (byte)Z80CtcControlBits.Prescaler256) != 0 ? 256 : 16;

            public int FullCountValue => TimeConstant == 0 ? FullCount : TimeConstant;

            public void Clear()
            {
                Control = 0;
                TimeConstant = 0;
                HasTimeConstant = false;
                IsRunning = false;
                Count = 0;
                Prescaler = 0;
            }

            // Start at once, or wait for the trigger when bit 3 says so ([UM] page 21).
            public void StartTimer()
            {
                IsRunning = (Control & WaitForTrigger) == 0;
                Prescaler = PrescalerFactor;
            }

            // Take clocks from the prescaler and the counter. The caller stops at zero.
            public void CountClocks(long clocks)
            {
                if (clocks < Prescaler)
                {
                    Prescaler -= (int)clocks;
                    return;
                }

                long rest = clocks - Prescaler;
                int factor = PrescalerFactor;
                Count -= 1 + (int)(rest / factor);
                Prescaler = factor - (int)(rest % factor);
            }
        }
    }
}
