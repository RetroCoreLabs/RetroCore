//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.S370Channel;

namespace RetroCore.Devices.S370.Comm3705.NcpHle
{
    /// <summary>
    /// A 3705 in the mode "high-level emulation of NCP": the channel side of a 3705 with a type 2
    /// channel adapter whose loaded NCP is answered by C# (<see cref="NcpHleNetwork"/>) instead of
    /// run on the 3705's processor. The other mode, the real processor with IBM's read-only
    /// storage, is <see cref="Ibm3705Controller"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>Why.</b> TK5's loader IFLOADRN is itself a stand-in that loads nothing for a local
    /// NCP, and TK5's VTAM and TCAM then expect a loaded NCP. Ronny decided on 2026-12-03 that a
    /// high-level emulation of NCP is allowed for this, as a named mode beside the real
    /// processor; IBM's real loader and NCP on the real processor are a later step (plan
    /// s370-3705-2703-plan.md, "Later: real NCP").</para>
    /// <para><b>Channel commands</b> (GC30-3004-6 pages 10-1 to 10-11 for the adapter's six commands;
    /// what the NCP program does with them is not in the hardware manuals):</para>
    /// <list type="bullet">
    /// <item><description>No-Op X'03': channel end and device end, from the adapter itself (page 10-9).</description></item>
    /// <item><description>Sense X'04': one sense byte, then channel end and device end.</description></item>
    /// <item><description>Write X'01' and Write Break X'09': the bytes are FID1 PIUs for the NCPs; channel end and device end.</description></item>
    /// <item><description>Read X'02': the next PIU for the host, after HOST BFRPAD bytes of padding (zeros, BUGS.md); channel end and device end. With nothing to send: no data, channel end, device end and unit exception (a choice, BUGS.md).</description></item>
    /// <item><description>Write IPL X'05': the load module's bytes are taken and not run (the NCP is emulated, loaded from power-on); channel end and device end.</description></item>
    /// <item><description>X'93', X'31', X'51', X'32', X'52': commands TCAM and VTAM send that the adapter passes to the program as nonstandard (page 10-9). What NCP does with them is not in any manual found; here they end at once with channel end and device end and move no data (BUGS.md).</description></item>
    /// <item><description>Any other command: unit check, sense command reject (X'80').</description></item>
    /// </list>
    /// <para><b>Attention.</b> When the NCPs have something for the host and no channel program is
    /// running at this address, the device presents Attention (HOST DELAY=0, GC30-3008-5 page 3-21);
    /// it presents it again after each Read that leaves PIUs waiting.</para>
    /// <para><b>Time.</b> A byte through the channel takes 3623 ns, half of the type 2 adapter's
    /// fastest halfword (7246 ns, page 10-1), as for the real adapter in this package. The boundary
    /// function polls the switched 3274 every <see cref="PollNanoseconds"/> of machine time.</para>
    /// <para>Everything runs on the machine thread.</para>
    /// </remarks>
    public sealed class NcpHleController : IS370Device, IS370SignalingDevice, IS370CommandChainingDevice, IS370ChainAwareDevice, IS370ResettableDevice, IWakeableDevice
    {
        /// <summary>Command reject in the sense byte (GC30-3004-6 page 10-10).</summary>
        public const byte SenseCommandReject = 0x80;

        /// <summary>Machine time for one byte through the channel: half of 7246 ns (GC30-3004-6 page 10-1, the fastest rate).</summary>
        public const long ByteNanoseconds = 3623;

        /// <summary>
        /// How often the boundary function looks at the switched 3274: every 10 ms of machine time.
        /// A chosen value; a real NCP polls an SDLC station as its generation's PAUSE allows.
        /// </summary>
        public const long PollNanoseconds = 10_000_000;

        /// <summary>The most bytes one Write takes; a chosen value, more than any PIU the host sends.</summary>
        public const int MaximumWrite = 65536;

        private const byte CommandWrite = 0x01;
        private const byte CommandRead = 0x02;
        private const byte CommandNoOperation = 0x03;
        private const byte CommandSense = 0x04;
        private const byte CommandWriteIpl = 0x05;
        private const byte CommandWriteBreak = 0x09;

        private readonly NcpHleNetwork _network;
        private readonly NcpHleSettings _settings;
        private readonly byte[] _write = new byte[MaximumWrite];
        private readonly byte[] _read = new byte[NcpHleNetwork.MaximumPiu];
        private IS370DeviceSignals? _signals;
        private DeviceWake? _wake;
        private double _clockHz;
        private long _now;
        private long _nextPoll;
        private S370UnitStatus _pending;
        private byte _sense;
        private bool _inProgram;
        private bool _attentionShown;

        /// <summary>Make a 3705 in the high-level emulation mode, its NCPs loaded and waiting for ACTPU.</summary>
        /// <param name="settings">The NCPs' names, subareas and the switched 3274.</param>
        public NcpHleController(NcpHleSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            _settings = settings;
            _network = new NcpHleNetwork(settings);
        }

        /// <summary>Gets the SNA side: the NCPs and the switched 3274.</summary>
        public NcpHleNetwork Network => _network;

        /// <summary>Gets the settings.</summary>
        public NcpHleSettings Settings => _settings;

        /// <summary>Gets the bytes of the last Write IPL, which are taken and not run.</summary>
        public int IplBytes { get; private set; }

        /// <summary>Gets the device type: a 3705.</summary>
        public ushort DeviceType => 0x3705;

        /// <inheritdoc/>
        public S370UnitStatus PendingStatus => _pending;

        /// <inheritdoc/>
        public bool Busy => false;

        /// <summary>Gets the sense byte.</summary>
        public byte SenseByte => _sense;

        /// <inheritdoc/>
        public void Connect(IS370DeviceSignals signals)
        {
            ArgumentNullException.ThrowIfNull(signals);
            _signals = signals;
        }

        /// <inheritdoc/>
        public void ClearPendingStatus() => _pending = S370UnitStatus.None;

        /// <inheritdoc/>
        public S370UnitStatus Select(byte command)
        {
            // Stacked status goes with Busy to any command (GC30-3004-6 page 10-10, "Busy").
            if (_pending != S370UnitStatus.None)
            {
                S370UnitStatus stacked = S370UnitStatus.Busy | _pending;
                _pending = S370UnitStatus.None;
                return stacked;
            }

            switch (command)
            {
                case CommandNoOperation:
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandSense:
                case CommandWrite:
                case CommandWriteBreak:
                case CommandRead:
                case CommandWriteIpl:
                    return S370UnitStatus.None;
                case 0x93:
                case 0x31:
                case 0x51:
                case 0x32:
                case 0x52:
                    // NCP-defined commands (BUGS.md row "IBM 3705 NCP high-level emulation"): no data moves.
                    _network.Trace("COMMAND X'" + command.ToString("X2") + "': ends at once (what NCP does with it is in no manual found)");
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                default:
                    _sense = SenseCommandReject;
                    _network.Trace("COMMAND X'" + command.ToString("X2") + "': command reject");
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }
        }

        /// <inheritdoc/>
        public S370UnitStatus Execute(byte command, IS370DataPath data, out long nanoseconds)
        {
            ArgumentNullException.ThrowIfNull(data);
            nanoseconds = 0;
            switch (command)
            {
                case CommandSense:
                    if (data.TryPutByte(_sense)) nanoseconds = ByteNanoseconds;
                    _sense = 0;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                case CommandWrite:
                case CommandWriteBreak:
                {
                    int n = Take(data, _write);
                    nanoseconds = n * ByteNanoseconds;
                    _sense = 0;
                    if (n > 0) _network.FromHost(_write.AsSpan(0, n));
                    _wake?.Invoke();

                    // HOST STATMOD=YES, which OS/VS VTAM and TCAM require (GC30-3008-5 page 3-21):
                    // when the NCP has data for the host it says so with status modifier on the
                    // Write's ending, "instead of sending a later attention interrupt". The host's
                    // channel program then skips one CCW and goes on to its reads (measured: VTAM
                    // puts a No-Op there that ends the program otherwise).
                    if (_network.Waiting > 0) return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.StatusModifier;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                }

                case CommandWriteIpl:
                {
                    int n = Take(data, _write);
                    nanoseconds = n * ByteNanoseconds;
                    IplBytes = n;
                    _network.Trace("WRITE IPL of " + n + " bytes: taken, not run (the NCP is emulated)");
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
                }

                case CommandRead:
                    return Read(data, out nanoseconds);
                default:
                    _sense = SenseCommandReject;
                    return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitCheck;
            }
        }

        /// <inheritdoc/>
        public void CommandStarting(byte command, bool commandChaining) => _inProgram = true;

        /// <inheritdoc/>
        public void StatusTaken(S370UnitStatus status, bool commandChaining)
        {
            if ((status & S370UnitStatus.DeviceEnd) != 0 && !commandChaining) EndOfProgram();
        }

        /// <inheritdoc/>
        public void ChainEnded() => EndOfProgram();

        /// <inheritdoc/>
        public void SystemReset()
        {
            // A system reset resets the channel adapter, not the program in the 3705 (GC30-3004-6
            // chapter 10, "System Reset": the CA is reset and level 3 requested): the NCPs keep
            // their sessions; what the adapter held for the channel is gone.
            _pending = S370UnitStatus.None;
            _sense = 0;
            _inProgram = false;
            _attentionShown = false;
            _wake?.Invoke();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <inheritdoc/>
        public long ClocksUntilWork()
        {
            if (NeedsAttention) return 0;
            return WakeClocks.Until(_now, _nextPoll, _clockHz);
        }

        /// <inheritdoc/>
        public void Clock(in SchedulerTick tick)
        {
            _now = tick.EmulatedNanoseconds;
            if (_now >= _nextPoll || _now < _nextPoll - PollNanoseconds)
            {
                _nextPoll = _now + PollNanoseconds;
                _network.Pass();
            }

            if (!NeedsAttention) return;
            _attentionShown = true;
            _pending |= S370UnitStatus.Attention;
            _signals?.StatusPending();
        }

        /// <summary>Gets a value indicating whether Attention is due: PIUs wait, no program runs, none shown yet.</summary>
        private bool NeedsAttention => _network.Waiting > 0 && !_inProgram && !_attentionShown && _pending == S370UnitStatus.None;

        /// <summary>A channel program at this address ended.</summary>
        private void EndOfProgram()
        {
            _inProgram = false;
            _wake?.Invoke();
        }

        /// <summary>A Read: the padding and the next PIU, or no data and unit exception.</summary>
        private S370UnitStatus Read(IS370DataPath data, out long nanoseconds)
        {
            nanoseconds = 0;
            _sense = 0;
            _attentionShown = false;
            int length = _network.TakeNext(_read);
            if (length == 0)
            {
                _network.Trace("READ: nothing waits, unit exception");
                return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException;
            }

            _network.Trace("READ: " + _settings.BufferPad + " pad bytes and a PIU of " + length + " bytes");
            int moved = 0;
            bool fits = true;
            for (int i = 0; i < _settings.BufferPad && fits; i++)
            {
                // The first pad byte holds the pad's length, the offset of the PIU in the buffer;
                // the rest are zeros. Neither is in a manual found (BUGS.md).
                fits = data.TryPutByte(i == 0 ? (byte)_settings.BufferPad : (byte)0);
                if (fits) moved++;
            }

            for (int i = 0; i < length && fits; i++)
            {
                fits = data.TryPutByte(_read[i]);
                if (fits) moved++;
            }

            if (!fits)
            {
                _network.Report("NCP high-level emulation: a Read took " + moved + " bytes, the PIU with its padding has " + (_settings.BufferPad + length)
                    + "; the rest is lost (splitting a PIU over reads is not built).");
            }

            nanoseconds = moved * ByteNanoseconds;
            _wake?.Invoke();

            // Unit exception when this was the last PIU waiting: the host's read program ends
            // there; with more waiting the program goes on to its next Read.
            if (_network.Waiting == 0) return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.UnitException;
            return S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd;
        }

        /// <summary>Take every byte the channel gives into a buffer.</summary>
        private int Take(IS370DataPath data, byte[] buffer)
        {
            int n = 0;
            while (data.TryTakeByte(out byte b))
            {
                if (n == buffer.Length)
                {
                    _network.Report("NCP high-level emulation: a Write of more than " + buffer.Length + " bytes; the rest is dropped.");
                    while (data.TryTakeByte(out _))
                    {
                        // The channel's count is used up; the bytes go nowhere.
                    }

                    break;
                }

                buffer[n++] = b;
            }

            return n;
        }
    }
}
