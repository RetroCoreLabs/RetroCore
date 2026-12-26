//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.S370;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// The channel subsystem: installed channels, the device table, and the channel side of the
    /// I/O instructions (GA22-7000-4 "Input/Output Operations" and "Input/Output Instructions").
    /// </summary>
    /// <remarks>
    /// <para><b>Configuration, not fixed values.</b> Which channels exist, of which type, and
    /// which device sits at which address is set by the machine (<see cref="InstallChannel(int)"/>,
    /// <see cref="Attach(ushort, IS370Device)"/>); nothing here knows a device type or address.</para>
    /// <para><b>The model.</b> On byte- and block-multiplexer channels every device has its own
    /// (nonshared) subchannel: the device moves its data inside
    /// <see cref="IS370Device.Execute"/> and the subchannel then stays working until the ending
    /// status is due, so a multiplexing operation never holds the channel in burst mode.</para>
    /// <para><b>Burst operations.</b> A selector channel "operates only in burst mode", and a
    /// block-multiplexer channel with multiplexing inhibited acts as a selector channel for an
    /// operation started then (GA22-7000-4 pages 188-189). Such an operation keeps the whole
    /// channel working (W) "for the duration of the execution of the chain of operations"
    /// (page 224) until the channel end of its last operation (page 194, "Channel Working").
    /// A selector channel has one subchannel shared by all its devices (page 188), so an
    /// interruption condition for one device makes the subchannel busy for all (page 194,
    /// "The state AIX does not occur on the selector channel").</para>
    /// <para><b>Channel-available interruption</b> (page 227) on block-multiplexer channels.</para>
    /// <para><b>Not built</b>: shared subchannels on multiplexer channels, the full channel logout,
    /// channel control checks. Where the manual leaves a case to the model, the answer chosen is
    /// named where it is given and in the README; nothing here throws for a channel program.</para>
    /// </remarks>
    public sealed partial class S370ChannelSubsystem : IS370Channels, IS370ChannelPrefixing, IS370ChannelReset, IS370InterruptionSignal, IWakeableDevice
    {
        /// <summary>One entry per 16-bit I/O address that has a device.</summary>
        private readonly IS370Device?[] _devices = new IS370Device?[AddressCount];

        /// <summary>
        /// Queued interruption conditions, oldest first. <c>Pci</c> marks a program-controlled
        /// interruption of a subchannel still working; its CSW is made when it is taken, since
        /// "the fields within the CSW pertain to the same instant of time" (page 216).
        /// <c>Held</c> marks status the device raised on its own after the operation at the
        /// subchannel was over (attention, control unit end, a later device end): it stays in
        /// the device until the CPU accepts the interruption (page 226: "The conditions
        /// responsible for the requests are preserved in the devices or channels until accepted
        /// by the CPU"; only a condition "associated with an operation at the subchannel" is
        /// taken into the subchannel when it gets priority). Its CSW is made from the device's
        /// status when it is taken, so status the device adds meanwhile goes with it (page 226:
        /// "both conditions may be indicated in the CSW and cleared at the device
        /// concurrently"), and the subchannel stays available meanwhile.
        /// </summary>
        private readonly List<(ushort Address, ulong Csw, bool Pci, bool Held)> _queue = new List<(ushort, ulong, bool, bool)>();

        /// <summary>Subchannel state per device address (made when the device is attached).</summary>
        private readonly S370ChannelProgram?[] _programs = new S370ChannelProgram?[AddressCount];

        /// <summary>Machine time at which each timed operation's ending status is due.</summary>
        private readonly long[] _dueAt = new long[AddressCount];

        /// <summary>The ending status each timed operation will present.</summary>
        private readonly S370UnitStatus[] _ending = new S370UnitStatus[AddressCount];

        /// <summary>
        /// True when HALT I/O or HALT DEVICE reached a working subchannel: command chaining is
        /// suppressed (page 224, "On a multiplexer channel, command chaining, if indicated in
        /// the subchannel, is immediately suppressed").
        /// </summary>
        private readonly bool[] _halted = new bool[AddressCount];

        /// <summary>
        /// True when the timed entry is an immediate operation started by START I/O with command
        /// chaining: its status is already known, no data moved, and incorrect length is not
        /// indicated (page 222).
        /// </summary>
        private readonly bool[] _immediate = new bool[AddressCount];

        /// <summary>
        /// True when CLEAR I/O made the subchannel available while the device was still running
        /// its operation: the device's ending status comes later as an interruption that carries
        /// only unit status (page 225).
        /// </summary>
        private readonly bool[] _detached = new bool[AddressCount];

        /// <summary>
        /// True when the operation in control gave channel end without device end and its CCW
        /// chains commands: the subchannel stays working until the device presents device end,
        /// and that device end decides the chaining (GA22-7000-4 page 214, "In the former two
        /// cases a channel end must have been signaled before device end"; page 213, "The
        /// subchannel is involved ... in the case of command chaining, until the device-end
        /// signal is received").
        /// </summary>
        private readonly bool[] _awaitingDeviceEnd = new bool[AddressCount];

        /// <summary>
        /// True when the operation was started in burst mode: on a selector channel, or on a
        /// block-multiplexer channel with multiplexing inhibited (GA22-7000-4 page 189: the state
        /// of control register 0 bit 0 "at the time the operation is initiated ... applies to
        /// that operation until the involved subchannel becomes available"). While such an
        /// operation is working and not detached, its channel is in the working state (W).
        /// </summary>
        private readonly bool[] _burst = new bool[AddressCount];

        /// <summary>
        /// Per address: a condition code 2 was given because this device's subchannel was busy,
        /// and a channel-available interruption is owed when it is not (page 227).
        /// </summary>
        private readonly bool[] _caiWaitFor = new bool[AddressCount];

        /// <summary>Per channel: a condition code 2 was given because the channel was working in burst mode.</summary>
        private readonly bool[] _caiWaitBurst = new bool[MaxChannels];

        /// <summary>Per channel: a channel-available interruption is owed once every busy condition above is past.</summary>
        private readonly bool[] _caiOwed = new bool[MaxChannels];

        /// <summary>Per channel: a channel-available interruption condition is pending.</summary>
        private readonly bool[] _caiPending = new bool[MaxChannels];

        /// <summary>
        /// Per address: an I/O system reset ended the subchannel while a device without a
        /// system-reset entry still owed the ending of an operation; that ending is dropped.
        /// </summary>
        private readonly bool[] _resetWhileRunning = new bool[AddressCount];

        /// <summary>Addresses with a timed operation (working subchannels and detached devices).</summary>
        private readonly ushort[] _working = new ushort[AddressCount];

        /// <summary>Installed channels.</summary>
        private readonly bool[] _installed = new bool[MaxChannels];

        /// <summary>Type of each installed channel.</summary>
        private readonly S370ChannelType[] _types = new S370ChannelType[MaxChannels];

        /// <summary>Main storage, absolute addresses.</summary>
        private readonly ISystemBus _bus;

        /// <summary>The CPU whose storage keys, size and control register 0 the channels use.</summary>
        private readonly S370Cpu _cpu;

        /// <summary>True while a device is inside <see cref="IS370Device.Execute"/>.</summary>
        private bool _inExecute;

        /// <summary>Number of entries in <see cref="_working"/>.</summary>
        private int _workingCount;

        /// <summary>Machine time of the last scheduler tick, in nanoseconds.</summary>
        private long _now;

        /// <summary>
        /// The prefix of the CPU these channels are configured to, bits 8-19 of an address
        /// (0 means none). Set by the CPU through <see cref="PrefixChanged"/>; used only for
        /// the channels' own references to the CAW, CSW and channel ID (GA22-7000-4 page 96).
        /// </summary>
        private uint _prefix;

        /// <summary>The I/O address of the IPL operation in progress, or -1 when none is.</summary>
        private int _iplAddress = -1;

        /// <summary>True once the IPL operation's implied CCW has gone to the device.</summary>
        private bool _iplStarted;

        /// <summary>Machine time at which the implied read IPL command may go to the device.</summary>
        private long _iplStartAt;

        /// <summary>Who is told when the IPL operation ends.</summary>
        private S370IplEndedHandler? _iplEnded;

        /// <summary>The scheduler's wake; null until the machine registers the channels.</summary>
        private DeviceWake? _wake;

        /// <summary>The channels' scheduler clock in hertz.</summary>
        private double _clockHz;

        /// <summary>True when a channel-available interruption may be pending; only then the channels are looked through.</summary>
        private bool _anyCaiPending;

        /// <summary>Raised while an interruption condition is or may be pending, so the CPU asks only then.</summary>
        private readonly S370InterruptionSignal _signal = new S370InterruptionSignal();

        /// <summary>Location of the channel address word (page 210).</summary>
        public const uint CawLocation = 72;

        /// <summary>Location of the channel status word (page 227).</summary>
        public const uint CswLocation = 64;

        /// <summary>Location STORE CHANNEL ID stores its word at (page 206).</summary>
        public const uint ChannelIdLocation = 168;

        /// <summary>Location of the limited channel logout (GA22-7000-4 page 240).</summary>
        public const uint LimitedLogoutLocation = 176;

        /// <summary>The limited channel logout of a device not operational at command chaining (see <see cref="StoreLimitedLogout"/>).</summary>
        private const uint ChainingNotOperationalLogout = 0x04081704;

        /// <summary>Channels a System/370 can address: operand bits 16-23, here limited to 16.</summary>
        public const int MaxChannels = 16;

        /// <summary>Number of I/O addresses: 16 channels of 256 devices.</summary>
        private const int AddressCount = MaxChannels * 256;

        /// <summary>
        /// The implied first CCW of initial program loading (GA22-7000-4 page 54): read command
        /// with the modifier bits zero (02), data address 0, chain command and SLI on, chain
        /// data, skip and PCI off, count 24.
        /// </summary>
        private const ulong ImpliedIplCcw = (0x02UL << 56) | ((ulong)(S370Ccw.ChainCommand | S370Ccw.SuppressLength) << 24) | 24UL;

        /// <summary>
        /// How long after the system reset the read IPL command may be sent: "Must not be sent
        /// sooner than 1 millisecond following the reset" (GA22-6974-4 page 20, "Read").
        /// </summary>
        private const long IplDelayNanoseconds = 1_000_000;

        /// <summary>Build the subsystem for one CPU's storage.</summary>
        /// <param name="bus">The bus holding main storage.</param>
        /// <param name="cpu">The CPU (storage size and keys).</param>
        public S370ChannelSubsystem(ISystemBus bus, S370Cpu cpu)
        {
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
        }

        /// <summary>
        /// The CPU's prefix register was loaded (SET PREFIX, initial CPU reset). From now on the
        /// channels' reads of the CAW (72) and stores of the CSW (64) and the channel ID (168)
        /// go through the prefix; I/O data, CCWs and IDAWs stay absolute (GA22-7000-4 pages
        /// 95-96).
        /// </summary>
        /// <param name="prefix">The prefix, bits 8-19 of an address; other bits are ignored.</param>
        public void PrefixChanged(uint prefix) => _prefix = prefix & 0x00FFF000u;

        /// <summary>Install a byte-multiplexer channel.</summary>
        /// <param name="channel">Channel number, 0-15.</param>
        public void InstallChannel(int channel) => InstallChannel(channel, S370ChannelType.ByteMultiplexer);

        /// <summary>Install a channel of a given type.</summary>
        /// <param name="channel">Channel number, 0-15.</param>
        /// <param name="type">The channel type.</param>
        public void InstallChannel(int channel, S370ChannelType type)
        {
            if ((uint)channel >= MaxChannels) throw new ArgumentOutOfRangeException(nameof(channel));
            if (type != S370ChannelType.Selector && type != S370ChannelType.ByteMultiplexer && type != S370ChannelType.BlockMultiplexer)
            {
                throw new ArgumentOutOfRangeException(nameof(type));
            }

            _installed[channel] = true;
            _types[channel] = type;
        }

        /// <summary>Put a device at an I/O address on an installed channel.</summary>
        /// <param name="ioAddress">Channel in the high byte, device in the low byte.</param>
        /// <param name="device">The device.</param>
        public void Attach(ushort ioAddress, IS370Device device)
        {
            ArgumentNullException.ThrowIfNull(device);
            int channel = ioAddress >> 8;
            if (channel >= MaxChannels || !_installed[channel])
            {
                throw new ArgumentException("Channel " + channel + " is not installed.", nameof(ioAddress));
            }

            if (_devices[ioAddress] != null)
            {
                throw new ArgumentException("A device is already at " + ioAddress.ToString("X3") + ".", nameof(ioAddress));
            }

            if (device is IS370ChannelTypeAwareDevice typeAware) typeAware.ChannelAttached(_types[channel]);
            _devices[ioAddress] = device;
            _programs[ioAddress] = new S370ChannelProgram(_bus, _cpu, ioAddress);
            if (device is IS370SignalingDevice signaling) signaling.Connect(new Signals(this, ioAddress));

            // The device's log lines name it by its address (IS370AddressedDevice); a path of a
            // device on two channels passes the address on to the device itself.
            object owner = device is S370DevicePath view ? view.Device : device;
            if (owner is IS370AddressedDevice addressed) addressed.AddressAttached(ioAddress);
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "device type " + device.DeviceType.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + " attached at " + S370ChannelLog.Device(ioAddress));
        }

        /// <summary>
        /// Put one path of a device that is reached through more than one channel at an I/O
        /// address on an installed channel (GA22-7000-4 page 191: "Input/output devices
        /// accessible through more than one channel have a distinct address for each path of
        /// communications"). The other path is attached the same way at its own address, on
        /// another channel of this subsystem or on another subsystem.
        /// </summary>
        /// <param name="ioAddress">Channel in the high byte, device in the low byte.</param>
        /// <param name="device">The device.</param>
        /// <param name="path">The device's path number for this channel (0 = A, 1 = B).</param>
        /// <returns>The channel's view of the path, now at the address.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The device has no such path.</exception>
        public S370DevicePath Attach(ushort ioAddress, IS370MultiPathDevice device, int path)
        {
            S370DevicePath view = new S370DevicePath(device, path);
            Attach(ioAddress, view);
            return view;
        }

        /// <summary>
        /// Scheduler tick: every operation whose machine time is up ends now, in order of the
        /// working list; each one chains to its next command or queues its interruption.
        /// </summary>
        /// <param name="tick">The tick, carrying the machine time.</param>
        public void Clock(in SchedulerTick tick)
        {
            _now = tick.EmulatedNanoseconds;
            if (_iplAddress >= 0 && !_iplStarted && _now >= _iplStartAt) BeginIpl();
            int i = 0;
            while (i < _workingCount)
            {
                ushort address = _working[i];
                if (_dueAt[address] > _now)
                {
                    i++;
                    continue;
                }

                if (EndCommand(address))
                {
                    i++;
                }
                else
                {
                    RemoveWorkingAt(i);
                }
            }

            RefreshChannelAvailable();
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            _clockHz = clockHz;
        }

        /// <summary>
        /// How many scheduler ticks have nothing for the channels to do: none until the first
        /// timed operation ends or the read IPL command may go to its device. Everything else
        /// that gives the channels work (an I/O instruction, a device's signal, an interruption
        /// taken, a reset) wakes them first.
        /// </summary>
        /// <returns>The clocks to skip.</returns>
        public long ClocksUntilWork()
        {
            long due = _iplAddress >= 0 && !_iplStarted ? _iplStartAt : long.MaxValue;
            for (int i = 0; i < _workingCount; i++)
            {
                long at = _dueAt[_working[i]];
                if (at < due) due = at;
            }

            return WakeClocks.Until(_now, due, _clockHz);
        }

        /// <summary>
        /// I/O system reset (see <see cref="IoSystemReset"/>) at a machine reset that also
        /// starts machine time again from zero (the scheduler is reset with it), so the channels'
        /// clock goes back to zero too.
        /// </summary>
        public void Reset()
        {
            _wake?.Invoke();
            IoSystemReset();
            _now = 0;
        }

        /// <summary>
        /// I/O system reset (GA22-7000-4 page 195): "the channel ... conclude[s] operations on
        /// all subchannels. Status information and all interruption conditions in all
        /// subchannels are reset, and all operational subchannels are placed in the available
        /// state. The channel signals system reset to all I/O devices attached to it." Part of
        /// program reset, initial program reset, system-clear reset and power-on reset (pages
        /// 51-53). An IPL operation in progress is dropped. Machine time is not changed.
        /// </summary>
        /// <remarks>
        /// The system-reset signal goes to every device that implements
        /// <see cref="IS370ResettableDevice"/>. A device that does not has no reset of its own;
        /// the channel then clears the status it holds (page 195: "Status information and all
        /// interruption conditions in all subchannels are reset") and drops the late ending of
        /// an operation that was running (<see cref="IS370DeviceSignals.EndOperation"/>), because
        /// the subchannel it belonged to is available again.
        /// </remarks>
        public void IoSystemReset()
        {
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "I/O system reset: every subchannel available, system reset to every device");
            _wake?.Invoke();
            bool[] wasWaiting = new bool[AddressCount];
            for (int i = 0; i < _workingCount; i++) wasWaiting[_working[i]] = _dueAt[_working[i]] == long.MaxValue;
            _workingCount = 0;
            _queue.Clear();
            Array.Clear(_halted);
            Array.Clear(_immediate);
            Array.Clear(_detached);
            Array.Clear(_awaitingDeviceEnd);
            Array.Clear(_burst);
            Array.Clear(_caiWaitFor);
            Array.Clear(_caiWaitBurst);
            Array.Clear(_caiOwed);
            Array.Clear(_caiPending);
            _anyCaiPending = false;
            _iplAddress = -1;
            _iplStarted = false;
            _iplEnded = null;
            for (int a = 0; a < AddressCount; a++)
            {
                IS370Device? device = _devices[a];
                if (device == null) continue;
                if (device is IS370ResettableDevice resettable)
                {
                    resettable.SystemReset();
                }
                else
                {
                    device.ClearPendingStatus();
                    _resetWhileRunning[a] = wasWaiting[a];
                }
            }
        }

        /// <summary>
        /// Start the IPL I/O operation (GA22-7000-4 "Initial Program Loading", pages 54-55),
        /// after the machine's I/O system reset: "performed as if a START I/O instruction were
        /// executed that specified the device ... and used a channel address word (CAW)
        /// containing a protection key of zero and a channel command word (CCW) address of 0",
        /// with the implied first CCW (read, data address 0, count 24, chain command and SLI on).
        /// </summary>
        /// <remarks>
        /// <para>The implied read goes to the device 1 ms of machine time after this call, the
        /// least the interface allows after a system reset (GA22-6974-4 page 20). The CCWs the
        /// chain then fetches from 8 or 16 (status modifier) and on are ordinary CCWs except that
        /// their PCI flags are ignored.</para>
        /// <para>No I/O interruption condition is made at the channel end of the last
        /// operation: <paramref name="ended"/> is called instead. A device end the device gives
        /// separately after that channel end is status the device raises on its own and becomes
        /// an interruption condition as usual (page 55).</para>
        /// </remarks>
        /// <param name="ioAddress">The device address (the load-unit-address switches).</param>
        /// <param name="ended">Told when the IPL operation has ended.</param>
        /// <returns>
        /// 0 started; 3 not operational (no device at the address, channel not installed, or a
        /// device that says it is not operational, <see cref="IS370OperationalDevice"/>; page 55).
        /// </returns>
        public int StartInitialProgramLoad(ushort ioAddress, S370IplEndedHandler ended)
        {
            ArgumentNullException.ThrowIfNull(ended);
            IS370Device? device = Find(ioAddress);
            if (device == null || !IsOperational(device))
            {
                if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "IPL from " + S370ChannelLog.Device(ioAddress) + ": not operational (cc=3)");
                return 3;
            }

            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "IPL from " + S370ChannelLog.Device(ioAddress) + ": implied read CCW goes to the device in 1 ms");
            _wake?.Invoke();
            _iplAddress = ioAddress;
            _iplStarted = false;
            _iplEnded = ended;
            _iplStartAt = _now + IplDelayNanoseconds;
            return 0;
        }

        /// <summary>Gets a value indicating whether a device's subchannel is working (a channel program running).</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <returns>True while working.</returns>
        public bool IsWorking(ushort ioAddress) => WorkingIndex(ioAddress) >= 0 && !_detached[ioAddress];

        /// <summary>The TEST CHANNEL function; <see cref="TestChannel"/> logs around it.</summary>
        /// <param name="channel">The channel number.</param>
        /// <returns>The condition code.</returns>
        private int TestChannelCore(int channel)
        {
            // Page 207: 0 available, 1 interruption pending, 2 burst mode, 3 not operational.
            // "When the channel is operating in the burst mode and contains a pending
            // interruption condition, the condition code is set as for operation in the burst
            // mode." A pending channel-available interruption gives 1 (page 227, programming
            // note).
            if ((uint)channel >= MaxChannels || !_installed[channel]) return 3;
            if (BurstOwner(channel) >= 0) return 2;
            if (_caiPending[channel]) return 1;
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address >> 8 != channel) continue;

                // Status held in a device counts while the device still holds it (a device on two
                // paths may have withdrawn it, or given it to a selection, since).
                if (_queue[i].Held && _devices[_queue[i].Address]!.PendingStatus == S370UnitStatus.None) continue;
                return 1;
            }

            return 0;
        }

        /// <summary>
        /// STORE CHANNEL ID (page 206): store the channel's type, model and longest I/O extended
        /// logout at location 168. The CPU's STIDC handler (B203) calls this with operand bits
        /// 16-23 and sets the condition code it returns.
        /// </summary>
        /// <remarks>
        /// Stored word: bits 0-3 the channel type (0000 selector, 0001 byte multiplexer, 0010 block multiplexer),
        /// bits 4-15 the channel model, zero because the model is implied by the channel type and
        /// the CPU model, bits 16-31 the longest I/O extended logout, zero because these channels
        /// never store one. The table on page 207 leaves the interruption-pending and working
        /// channel to the channel ("$": "If the working or interruption pending state does not
        /// preclude the storing of the channel ID, a condition code 0 is set"); these channels
        /// keep their interruption queue and burst operation apart from the ID, so they store it
        /// and give 0.
        /// </remarks>
        /// <param name="channel">Operand address bits 16-23.</param>
        /// <returns>0 stored, 3 channel not operational.</returns>
        public int StoreChannelId(int channel)
        {
            int cc = StoreChannelIdCore(channel);
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "STIDC channel " + channel.ToString("X", System.Globalization.CultureInfo.InvariantCulture) + " cc=" + cc.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return cc;
        }

        /// <summary>The STORE CHANNEL ID function; <see cref="StoreChannelId"/> logs around it.</summary>
        /// <param name="channel">Operand address bits 16-23.</param>
        /// <returns>0 stored, 3 channel not operational.</returns>
        private int StoreChannelIdCore(int channel)
        {
            if ((uint)channel >= MaxChannels || !_installed[channel]) return 3;
            uint code = (uint)_types[channel];
            _bus.WriteMemory32(RealToAbsolute(ChannelIdLocation), code << 28);
            return 0;
        }

        /// <summary>The TEST I/O and CLEAR I/O functions; <see cref="TestIo"/> logs around it.</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <param name="clear">True for CLEAR I/O.</param>
        /// <returns>The condition code.</returns>
        private int TestIoCore(ushort ioAddress, bool clear)
        {
            // No wake: what TEST I/O does needs no machine time and leaves nothing for a later
            // tick (a channel-available condition it makes ready is put up here at once), and
            // programs poll with it.
            IS370Device? device = Find(ioAddress);
            if (device == null) return 3;
            int channel = ioAddress >> 8;
            int owner = BurstOwner(channel);
            bool clrio = clear && ClrioFunction(channel);
            if (owner >= 0)
            {
                // TEST I/O, page 209 table: channel working, CC 2 for the addressed device and, for
                // another device, "depending on the channel type and system model" (page 194)
                // either 2 or the code of the subchannel taken as available. CLEAR I/O, page 199
                // table (daggers): 0 or 2, 1 or 2, or 2 or 3, "depending on the channel".
                // GA22-7000-7 page 12-13 gives the same choices ("**", "***") and page 12-18
                // "Some channels alternatively indicate busy". CHOSEN: 2 in every state, the one
                // code each of these tables permits throughout.
                return Busy(ioAddress, true);
            }

            if (clrio) return ClearIo(ioAddress);

            // The TIO function (page 208). CLEAR I/O does it too when the channel has no CLRIO
            // function or the block-multiplexing control is zero (page 197).
            // Subchannel working: CC 2, "channel or subchannel busy".
            if (IsWorking(ioAddress)) return Busy(ioAddress, false);

            // A queued interruption for this device: the CSW is stored and the condition
            // cleared (page 207, subchannel holding a terminated operation).
            if (HasQueued(ioAddress, out int index))
            {
                ClearQueuedAt(index);
                return 1;
            }

            // Page 209 table, subchannel interruption pending for another device (I-not-
            // addressed): CC 2. Only the selector channel's one shared subchannel gets here.
            if (_types[channel] == S370ChannelType.Selector && SelectorSubchannelPending(channel)) return Busy(ioAddress, false);

            // Subchannel available: the device is selected (page 209 table, last column N: 3).
            if (!IsOperational(device)) return 3;

            // Pages 207-208, subchannel available: pending status is stored and cleared, busy
            // gives the busy bit; either way the other CSW fields are zero, CC 1. A device the
            // channel still times after CLEAR I/O is working (page 230 table, "Device working":
            // TIO stores B).
            // Status held in the device as an interruption condition (page 226) is cleared the
            // same way ("an I/O interruption condition can be cleared by TEST I/O", page 225).
            S370UnitStatus pending = device.PendingStatus;
            if (pending != S370UnitStatus.None)
            {
                if (HasHeld(ioAddress, out int held))
                {
                    _queue.RemoveAt(held);
                }

                device.ClearPendingStatus();
                StoreCsw(S370Csw.Build(0, 0, 0, pending, S370ChannelStatus.None, 0));
                return 1;
            }

            DropHeld(ioAddress);

            // Status the device shows TEST I/O without it being an interruption condition
            // (IS370TestStatusDevice; GA22-6983-0 page 13 for the channel-to-channel adapter).
            S370UnitStatus shown = device is IS370TestStatusDevice tested ? tested.TestIoStatus : S370UnitStatus.None;
            bool deviceBusy = device.Busy;
            if (deviceBusy || _detached[ioAddress]) shown |= S370UnitStatus.Busy;
            if (shown != S370UnitStatus.None)
            {
                StoreCsw(S370Csw.Build(0, 0, 0, shown, S370ChannelStatus.None, 0));
                if (deviceBusy) SelectionRefused(device, shown);
                return 1;
            }

            return 0;
        }

        /// <summary>The START I/O and START I/O FAST RELEASE functions; <see cref="StartIo"/> logs around it.</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <param name="fastRelease">True for SIOF.</param>
        /// <returns>The condition code.</returns>
        private int StartIoCore(ushort ioAddress, bool fastRelease)
        {
            _wake?.Invoke();
            IS370Device? device = Find(ioAddress);
            if (device == null) return 3;
            int channel = ioAddress >> 8;

            // Page 206 table: channel working (burst mode) -> CC 2 whatever the subchannel.
            if (BurstOwner(channel) >= 0) return Busy(ioAddress, true);

            // Page 206 table: subchannel working or interruption pending -> CC 2, "channel or
            // subchannel busy"; nothing stored. On a selector channel the one subchannel is
            // shared by every device (page 188).
            if (IsWorking(ioAddress) || HasQueued(ioAddress, out _)) return Busy(ioAddress, false);
            if (_types[channel] == S370ChannelType.Selector && SelectorSubchannelPending(channel)) return Busy(ioAddress, false);

            // Page 204: SIOF on a block-multiplexer channel with block multiplexing on does the
            // SIOF function; otherwise START I/O FAST RELEASE does the SIO function.
            bool multiplexing = _types[channel] != S370ChannelType.Selector
                && (_types[channel] == S370ChannelType.ByteMultiplexer || BlockMultiplexing);
            bool siof = fastRelease && _types[channel] == S370ChannelType.BlockMultiplexer && BlockMultiplexing;

            // CAW (page 210): bits 4-7 zero, CCW on a doubleword boundary, inside storage, and
            // fetchable with the CAW key; otherwise only the status part of the CSW is replaced.
            // Condition 1 of page 204: the same for the SIO and SIOF functions.
            S370Caw caw = new S370Caw(_bus.ReadMemory32(RealToAbsolute(CawLocation)));
            if (!caw.IsValid || caw.CcwAddress + 8 > _cpu.StorageSize)
            {
                StoreStatus(S370UnitStatus.None, S370ChannelStatus.ProgramCheck);
                return 1;
            }

            if (!_cpu.StorageKeys.Check(caw.CcwAddress, 8, caw.Key, false))
            {
                StoreStatus(S370UnitStatus.None, S370ChannelStatus.ProtectionCheck);
                return 1;
            }

            _cpu.IntervalTimerWordUse(caw.CcwAddress, 8);
            S370Ccw ccw = new S370Ccw(((ulong)_bus.ReadMemory32(caw.CcwAddress) << 32) | _bus.ReadMemory32(caw.CcwAddress + 4));
            return Initiate(ioAddress, device, caw.Key, caw.CcwAddress, ccw, siof ? StartKind.Siof : StartKind.Sio, !multiplexing);
        }

        /// <summary>The HALT I/O and HALT DEVICE functions; <see cref="HaltIo"/> logs around it.</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <param name="deviceOnly">True for HALT DEVICE.</param>
        /// <returns>The condition code.</returns>
        private int HaltIoCore(ushort ioAddress, bool deviceOnly)
        {
            _wake?.Invoke();
            // HALT I/O (pages 202-203) and HALT DEVICE (pages 199-201). With nonshared
            // subchannels and no burst mode the two tables give the same codes here: the W-not-
            // addressed and I-not-addressed columns of HALT DEVICE cannot arise.
            IS370Device? device = Find(ioAddress);
            if (device == null) return 3;
            int channel = ioAddress >> 8;
            int owner = BurstOwner(channel);
            if (owner >= 0)
            {
                if (deviceOnly) return HaltDeviceInBurst(ioAddress, (ushort)owner, device);

                // Pages 202 and 225: on a block-multiplexer channel the termination of a burst
                // operation "may, depending on the model and the type of subchannel, take place
                // as for a selector channel or may allow the subchannel to remain in the working
                // state until the device provides ending status". CHOSEN: as for a selector
                // channel, because a block-multiplexer channel with multiplexing inhibited acts
                // as one for the operation (page 189; GA22-7000-7 page 12-22 programming note 2
                // speaks of "a block-multiplexer channel ... performing as a selector channel").
                // Page 203 table: channel working -> CC 2, "Burst operation terminated"; the
                // address in the instruction is ignored (page 202).
                TerminateBurst((ushort)owner);
                return 2;
            }

            if (IsWorking(ioAddress))
            {
                // Subchannel working with the addressed device: the device is selected and given
                // the halt signal, command chaining is suppressed, and the subchannel stays
                // working until the device presents its next status (page 224, multiplexer
                // channel). CC 1 with zero status (condition 1 of pages 200 and 202).
                _halted[ioAddress] = true;

                // Page 202: a control unit that does not accept the halt signal because it is
                // not operational leaves the subchannel "set up to signal termination"
                // (chaining suppressed above); page 203 table "#": CC 3.
                if (!IsOperational(device)) return 3;
                SignalHalt(ioAddress, device, operationTimed: true);
                StoreStatus(S370UnitStatus.None, S370ChannelStatus.None);
                return 1;
            }

            // Page 202: "When the addressed subchannel has a pending interruption condition ...
            // HALT I/O does not cause any action", CC 0 ("Interruption pending in subchannel").
            // HALT DEVICE, page 200: same, CC 0.
            if (HasQueued(ioAddress, out _)) return 0;

            // The selector channel's shared subchannel holding a condition of another device:
            // pages 201 and 203 tables, subchannel I: CC 0.
            if (_types[channel] == S370ChannelType.Selector && SelectorSubchannelPending(channel)) return 0;

            // Subchannel available: the device is selected and signaled; "If the subchannel is
            // available, its state is not affected" (pages 200 and 202). Device available,
            // interruption pending or working all give 1 with zero status in both tables; not
            // operational gives 3.
            if (!IsOperational(device)) return 3;
            SignalHalt(ioAddress, device, operationTimed: _detached[ioAddress]);
            StoreStatus(S370UnitStatus.None, S370ChannelStatus.None);
            return 1;
        }

        /// <inheritdoc/>
        public S370InterruptionSignal InterruptionSignal => _signal;

        /// <summary>Put an interruption condition into the queue.</summary>
        /// <param name="entry">The condition.</param>
        private void Queue((ushort Address, ulong Csw, bool Pci, bool Held) entry)
        {
            _queue.Add(entry);
            _signal.Raised = true;
        }

        /// <summary>Take the oldest enabled interruption condition; <see cref="TryTakeInterruption"/> logs around it.</summary>
        /// <param name="enabledChannels">Control register 2 channel masks.</param>
        /// <param name="ioAddress">The interrupting device address.</param>
        /// <param name="csw">The CSW the CPU stores.</param>
        /// <returns>True when one was taken.</returns>
        private bool TryTakeInterruptionCore(uint enabledChannels, out ushort ioAddress, out ulong csw)
        {
            // Nothing pending anywhere, the usual case: the CPU asks before every instruction.
            if (_queue.Count == 0 && !_anyCaiPending)
            {
                _signal.Raised = false;
                ioAddress = 0;
                csw = 0;
                return false;
            }

            // Oldest first among enabled channels; channel n is bit 0x80000000 >> n (CR2 layout).
            for (int i = 0; i < _queue.Count; i++)
            {
                int channel = _queue[i].Address >> 8;
                if ((enabledChannels & (0x80000000u >> channel)) != 0)
                {
                    if (_queue[i].Held)
                    {
                        // Status held in the device. The selector channel takes no status from its
                        // devices while a burst operation holds it (page 226: "The selector channel
                        // cannot handle any interruption conditions other than those due to the PCI
                        // flag while operation is in progress"); it stays in the device.
                        if (_types[channel] == S370ChannelType.Selector && BurstOwner(channel) >= 0) continue;

                        // The device may no longer hold it (a device on two paths withdrew it, or a
                        // selection took it): then there is nothing to present.
                        if (_devices[_queue[i].Address]!.PendingStatus == S370UnitStatus.None)
                        {
                            _queue.RemoveAt(i);
                            i--;
                            continue;
                        }
                    }

                    // Page 227: the priority among interruption conditions of a block-multiplexer
                    // channel "differs among models" (GA22-7000-7 page 12-54: "a function of the
                    // type of channel, the type of interruption condition, and the position of
                    // the device"). CHOSEN: a condition of a device before the channel-available
                    // one; "a pending CAI condition is reset upon the occurrence of any
                    // interruption (except PCI) on that channel".
                    _wake?.Invoke();
                    ioAddress = _queue[i].Address;
                    bool pci = _queue[i].Pci;
                    bool held = _queue[i].Held;
                    csw = pci ? PciCsw(ioAddress) : _queue[i].Csw;
                    if (!pci) _caiPending[channel] = false;
                    _queue.RemoveAt(i);
                    if (held)
                    {
                        // The CPU accepts it: the channel takes the status from the device now and
                        // clears it there (page 226). The CSW carries the unit status only, other
                        // fields zero, as page 208 condition 1 gives it for TEST I/O. The entry is
                        // gone first: status the device raises while it is cleared is new status.
                        IS370Device device = _devices[ioAddress]!;
                        S370UnitStatus status = device.PendingStatus;
                        device.ClearPendingStatus();
                        csw = S370Csw.Build(0, 0, 0, status, S370ChannelStatus.None, 0);
                    }

                    StoreLimitedLogout(csw);

                    // The subchannel is available again: status the device raised meanwhile
                    // can now be accepted (page 229).
                    if (!pci) SubchannelFreed(ioAddress);
                    RefreshChannelAvailable();
                    return true;
                }
            }

            // A channel-available interruption (page 227): "All fields of the CSW are set to
            // zero", and the I/O address holds "a zero device address and a channel address
            // identifying the interrupting channel".
            bool left = false;
            for (int channel = 0; channel < MaxChannels; channel++)
            {
                left |= _caiPending[channel];
                if (_caiPending[channel] && (enabledChannels & (0x80000000u >> channel)) != 0)
                {
                    _wake?.Invoke();
                    _caiPending[channel] = false;
                    ioAddress = (ushort)(channel << 8);
                    csw = 0;
                    return true;
                }
            }

            _anyCaiPending = left;
            ioAddress = 0;
            csw = 0;
            return false;
        }

        /// <summary>
        /// Gets a value indicating whether block multiplexing is on: control register 0 bit 0
        /// (page 188, "the block multiplexing control bit, bit 0 of control register 0").
        /// </summary>
        private bool BlockMultiplexing => (_cpu.Registers.GetControl(0) & 0x80000000u) != 0;

        /// <summary>
        /// The device side of START I/O after the CAW passed, and of the IPL operation: first
        /// CCW and first IDAW checks, device state, initial selection (pages 204-206, 222).
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        /// <param name="key">The CAW key (zero for IPL).</param>
        /// <param name="ccwAddress">The CAW's CCW address (zero for IPL).</param>
        /// <param name="ccw">The first CCW (the implied one for IPL).</param>
        /// <param name="kind">SIO, SIOF (conditions 2-6 deferred) or IPL (conditions reported to the machine).</param>
        /// <param name="burst">True when the operation runs in burst mode (selector channel, or multiplexing inhibited).</param>
        /// <returns>The condition code (meaningless for IPL).</returns>
        private int Initiate(ushort address, IS370Device device, int key, uint ccwAddress, in S370Ccw ccw, StartKind kind, bool burst)
        {
            S370ChannelProgram program = _programs[address]!;

            // First CCW (page 211): bits 38-39 zero; a transfer in channel cannot be first;
            // command code not xxxx0000; count not zero (page 196 items 5-8).
            if (ccw.IsTransferInChannel || ccw.Has(S370Ccw.ReservedFlags) || (ccw.Command & 0x0F) == 0 || ccw.Count == 0)
            {
                // Condition 2: "The state of the PCI bit in the CSW is unpredictable"; it is
                // left off, the operation never having started.
                return Refuse(address, kind, key, ccwAddress, ccw, S370UnitStatus.None, S370ChannelStatus.ProgramCheck);
            }

            // Page 196 items 9-12: with IDA, the first IDAW is checked now as well.
            if (!program.Begin(key, ccwAddress, ccw, kind == StartKind.Ipl))
            {
                return Refuse(address, kind, key, ccwAddress, ccw, S370UnitStatus.None, program.Status);
            }

            // Conditions 3-6 put the PCI bit in the CSW "if specified in the first CCW".
            S370ChannelStatus pci = ccw.Has(S370Ccw.ProgramControlledInterruption) && kind != StartKind.Ipl
                ? S370ChannelStatus.ProgramControlledInterruption : S370ChannelStatus.None;

            // The device is selected now. Not operational: SIO CC 3 (page 206 table, "3@");
            // the IPL is not completed (page 55).
            if (!IsOperational(device))
            {
                if (kind == StartKind.Ipl)
                {
                    EndIpl(false, S370UnitStatus.None, S370ChannelStatus.None);
                    return 0;
                }

                if (kind == StartKind.Siof)
                {
                    // Page 222: such a condition becomes a deferred condition code 3 interruption
                    // (GA22-7000-7 page 12-26: "a deferred-condition-code-3 I/O-interruption
                    // condition is generated ... a full CSW is stored, and the deferred condition
                    // code appears in the CSW"). Its CSW, GA22-7000-7 pages 12-67 and 12-68,
                    // "Deferred condition code 1 or 3": command address "Address of CCW
                    // specifying the new operation + 8", count "Original count of CCW specifying
                    // the new operation". No status: the device gave none. The CCW never took
                    // control, so its PCI flag is not indicated.
                    program.PciRequested = false;
                    Queue((address, S370Csw.Build(key, 3, ccwAddress + 8, S370UnitStatus.None, S370ChannelStatus.None, ccw.Count), false, false));
                    return 0;
                }

                return 3;
            }

            // Condition 4: device holding status -> busy bit plus that status, cleared. A
            // device may answer the selection itself instead (IS370StatusSelectingDevice).
            S370UnitStatus pending = device.PendingStatus;
            if (pending != S370UnitStatus.None
                && !(device is IS370StatusSelectingDevice selecting && selecting.SelectsWithPendingStatus(ccw.Command)))
            {
                // Status held in the device as an interruption condition is cleared with it
                // ("conditions generated by the I/O device following the termination of the
                // operation at the subchannel can be cleared by START I/O", page 225).
                DropHeld(address);
                device.ClearPendingStatus();
                SelectionRefused(device, S370UnitStatus.Busy | pending);
                return Refuse(address, kind, key, ccwAddress, ccw, S370UnitStatus.Busy | pending, pci);
            }

            // Condition 5: device working (also one the channel still times after CLEAR I/O).
            if (device.Busy || _detached[address])
            {
                if (device.Busy) SelectionRefused(device, S370UnitStatus.Busy);
                return Refuse(address, kind, key, ccwAddress, ccw, S370UnitStatus.Busy, pci);
            }

            CommandStarting(device, ccw);
            S370UnitStatus initial = device.Select(ccw.Command);
            if (initial != S370UnitStatus.None)
            {
                bool chains = WaitsForDeviceEnd(ccw.Flags, initial, S370ChannelStatus.None) || ChainsAfter(ccw.Flags, initial, S370ChannelStatus.None);
                StatusTaken(device, initial, chains);
            }

            _burst[address] = burst;
            if (initial == S370UnitStatus.None)
            {
                // Accepted: CC 0, the channel proceeds (page 206 table, first bullet).
                Track(address);
                _halted[address] = false;
                _immediate[address] = false;
                StartCommand(address, device, program, ccw.Command);
                PostPci(address, program);
                return 0;
            }

            if ((initial & S370UnitStatus.ChannelEnd) == 0)
            {
                // Condition 6: the device refused the command (unit check, not ready, ...).
                // The device was selected, so its chain (one command long) is over.
                NotifyChainEnded(address);
                return Refuse(address, kind, key, ccwAddress, ccw, initial, pci);
            }

            // Immediate operation (page 222): channel end at initial selection, no data moved.
            if (WaitsForDeviceEnd(ccw.Flags, initial, S370ChannelStatus.None))
            {
                // Channel end without device end, command chaining specified: no CSW status is
                // stored (page 222, "When command chaining is specified after an immediate
                // operation and no unusual conditions have been detected ... neither START I/O
                // nor START I/O FAST RELEASE causes the immediate storing of CSW status"), CC 0
                // (page 205, "nonimmediate ... or command chaining ... condition code 0"), and
                // the subchannel stays working until the device's device end decides the chain.
                Track(address);
                _halted[address] = false;
                _immediate[address] = false;
                AwaitDeviceEnd(address, device);
                PostPci(address, program);
                return 0;
            }

            if (ChainsAfter(ccw.Flags, initial, S370ChannelStatus.None))
            {
                // "When command chaining is specified after an immediate operation and no
                // unusual conditions have been detected ... neither START I/O nor START I/O
                // FAST RELEASE causes the immediate storing of CSW status." The chain goes on
                // at the next scheduler tick.
                Track(address);
                _halted[address] = false;
                _immediate[address] = true;
                _ending[address] = initial;
                _dueAt[address] = _now;
                PostPci(address, program);
                return 0;
            }

            // No chaining: condition 3, "The CSW contains the channel-end bit and any other
            // indications ... The busy bit is off ... No interruption conditions are generated at
            // the subchannel ... The CSW contains the PCI bit if specified in the first CCW."
            // Channel end without device end: "If device end is not indicated, the device
            // remains busy, and a subsequent device-end condition is generated" (page 205); the
            // device presents it on its own (IS370DeviceSignals.StatusPending), and with the
            // subchannel available it becomes an interruption condition with zero key, command
            // address and count (page 235; page 222, "Device end, when subsequently provided by
            // the device, causes an interruption condition to be generated").
            program.PciRequested = false;
            NotifyChainEnded(address);
            return Refuse(address, kind, key, ccwAddress, ccw, initial, pci);
        }

        /// <summary>
        /// End START I/O without starting a channel program. SIO function: CC 1 with the status
        /// part of the CSW replaced (page 204). SIOF function: CC 0, and the same status comes
        /// as an interruption whose full CSW carries deferred condition code 1 (pages 205, 230
        /// note "="), key from the CAW, address of the first CCW + 8 and its count (the last
        /// CCW used, nothing transferred; page 228 field definitions).
        /// </summary>
        /// <remarks>
        /// IPL: nothing is stored; the IPL operation has ended at its first command, completed
        /// only when the status holds channel end and nothing but channel end, device end and
        /// status modifier (page 55). A channel end without device end leaves the device to
        /// present its device end later as an interruption condition (page 55).
        /// </remarks>
        /// <param name="address">The device address.</param>
        /// <param name="kind">SIO, SIOF or IPL.</param>
        /// <param name="key">The CAW key.</param>
        /// <param name="ccwAddress">The CAW's CCW address.</param>
        /// <param name="ccw">The first CCW.</param>
        /// <param name="unit">Unit status.</param>
        /// <param name="channel">Channel status.</param>
        /// <returns>The condition code.</returns>
        private int Refuse(ushort address, StartKind kind, int key, uint ccwAddress, in S370Ccw ccw, S370UnitStatus unit, S370ChannelStatus channel)
        {
            if (kind == StartKind.Ipl)
            {
                EndIpl((unit & S370UnitStatus.ChannelEnd) != 0, unit, channel);
                return 0;
            }

            if (kind == StartKind.Sio)
            {
                StoreStatus(unit, channel);
                return 1;
            }

            Queue((address, S370Csw.Build(key, 1, ccwAddress + 8, unit, channel, ccw.Count), false, false));
            return 0;
        }

        /// <summary>
        /// The implied read IPL command may now go to the device (1 ms after the reset): run it
        /// as START I/O would, key 0, CCW address 0.
        /// </summary>
        private void BeginIpl()
        {
            _iplStarted = true;
            ushort address = (ushort)_iplAddress;
            IS370Device device = _devices[address]!;
            int channel = address >> 8;
            bool burst = _types[channel] == S370ChannelType.Selector
                || (_types[channel] == S370ChannelType.BlockMultiplexer && !BlockMultiplexing);
            Initiate(address, device, 0, 0, new S370Ccw(ImpliedIplCcw), StartKind.Ipl, burst);
        }

        /// <summary>
        /// The IPL operation has ended: tell the machine, make no interruption condition.
        /// </summary>
        /// <param name="channelEnd">True when channel end was given for the last operation.</param>
        /// <param name="unit">The unit status that ended it.</param>
        /// <param name="channel">The channel status that ended it.</param>
        private void EndIpl(bool channelEnd, S370UnitStatus unit, S370ChannelStatus channel)
        {
            ushort address = (ushort)_iplAddress;
            S370IplEndedHandler ended = _iplEnded!;
            _iplAddress = -1;
            _iplStarted = false;
            _iplEnded = null;

            // Page 55: not completed "when the device or channel signals any condition other
            // than channel end, device end, or status modifier during or at the completion of
            // the IPL I/O operation".
            S370UnitStatus other = unit & ~(S370UnitStatus.ChannelEnd | S370UnitStatus.DeviceEnd | S370UnitStatus.StatusModifier);
            bool completed = channelEnd && other == S370UnitStatus.None && channel == S370ChannelStatus.None;
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, "IPL from " + S370ChannelLog.Device(address) + " ended " + (completed ? "complete" : "NOT complete")
                    + ": unit " + S370ChannelLog.Unit(unit) + ", ch " + S370ChannelLog.Channel(channel));
            }

            ended(address, completed, unit, channel);
        }

        /// <summary>
        /// The CLRIO function (page 197): discontinue the operation with the addressed device and
        /// store its state in the CSW.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <returns>The condition code.</returns>
        private int ClearIo(ushort address)
        {
            if (IsWorking(address))
            {
                _wake?.Invoke();

                // Condition 1, subchannel working with the addressed device: key, command
                // address and count "describe the state of the operation at the time of the
                // execution of the instruction"; the subchannel is made available. Page 225:
                // "The count field and the incorrect length indication are, however,
                // unpredictable": the count is the one the subchannel holds, incorrect length is
                // not set. Unit status is zero: no status came from the device. A queued PCI
                // condition is cleared with it and shown in the CSW (page 216: CLEAR I/O "clears
                // the PCI condition as well").
                S370ChannelProgram program = _programs[address]!;
                S370ChannelStatus channel = program.Status;
                if (RemovePci(address)) channel |= S370ChannelStatus.ProgramControlledInterruption;
                StoreCsw(S370Csw.Build(program.Key, 0, program.CcwAddress + 8, S370UnitStatus.None, channel, program.Count));

                // The device is not signaled: the channel is never "working with the addressed
                // device" in burst mode here (page 197). It goes on with its operation and its
                // channel end and device end come later with unit status only (page 225).
                // An immediate operation waiting to chain has already ended at the device.
                // A subchannel waiting for device end has had its channel end: the device's later
                // device end comes as its own status, accepted once the subchannel is available
                // (page 235, conditions after the operation at the subchannel is concluded).
                if (_immediate[address] || _awaitingDeviceEnd[address])
                {
                    _awaitingDeviceEnd[address] = false;
                    RemoveWorkingAt(WorkingIndex(address));
                }
                else
                {
                    _detached[address] = true;
                }

                return 1;
            }

            // Subchannel interruption pending for the addressed device: CSW stored, subchannel
            // made available, CC 1.
            if (HasQueued(address, out int index))
            {
                ClearQueuedAt(index);
                return 1;
            }

            // Subchannel available: "no channel action is taken, and condition code 0 is set".
            return 0;
        }

        /// <summary>
        /// The device's ending status is due: apply incorrect length (page 214) and command
        /// chaining (page 215), then start the next command or queue the interruption.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <returns>True when the chain goes on (a new command started).</returns>
        private bool EndCommand(ushort address)
        {
            S370UnitStatus status = _ending[address];
            if (_detached[address])
            {
                // After CLEAR I/O: "only the unit-status portion of the CSW will be stored"
                // (page 225). The CPU stores a whole CSW, so the other fields go as zero, as
                // page 224 gives them for a device's status after its subchannel let go. On a
                // selector channel it waits while the one subchannel holds another condition
                // (pages 225 and 227: the selector channel takes these once it "has cleared the
                // interruption conditions associated with data transfer"), and while a burst
                // operation holds the channel.
                int selector = address >> 8;
                if (_types[selector] == S370ChannelType.Selector && (BurstOwner(selector) >= 0 || SelectorSubchannelPending(selector))) return true;
                _detached[address] = false;
                Queue((address, S370Csw.Build(0, 0, 0, status, S370ChannelStatus.None, 0), false, false));
                return false;
            }

            IS370Device device = _devices[address]!;
            S370ChannelProgram program = _programs[address]!;
            S370ChannelStatus channel = program.Status;
            byte flags = program.Flags;

            bool deviceEndStage = _awaitingDeviceEnd[address];
            bool ipl = address == _iplAddress;
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, "dev " + S370ChannelLog.Device(address) + " ending status unit " + S370ChannelLog.Unit(status)
                    + ", ch " + S370ChannelLog.Channel(channel) + ", residual count " + program.Count.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)
                    + (deviceEndStage ? " (device end after channel end)" : string.Empty));
            }

            _awaitingDeviceEnd[address] = false;
            if (deviceEndStage)
            {
                // The device end after an earlier channel end (page 230: "there is only one
                // Channel End for an operation").
                if ((status & S370UnitStatus.ChannelEnd) != 0)
                {
                    throw new InvalidOperationException("Device at " + address.ToString("X3") + " gave channel end twice for one operation.");
                }
            }
            else if (!_immediate[address])
            {
                // Incorrect length: count left over at channel end, or the device wanted more
                // than the area held; not indicated with SLI and CD zero. Never for an immediate
                // operation (page 233).
                bool dataChain = (flags & S370Ccw.ChainData) != 0;
                bool wrongLength = program.Overrun || (program.Count != 0 && channel == S370ChannelStatus.None);
                if (wrongLength && (dataChain || (flags & S370Ccw.SuppressLength) == 0))
                {
                    channel |= S370ChannelStatus.IncorrectLength;
                }
            }

            bool wasImmediate = _immediate[address];
            _immediate[address] = false;
            if (!deviceEndStage && !_halted[address] && WaitsForDeviceEnd(flags, status, channel))
            {
                // Channel end alone with command chaining: wait for device end (page 214).
                if (!wasImmediate) StatusTaken(device, status, true);
                AwaitDeviceEnd(address, device);
                return true;
            }

            // Device end arriving here with unit check, unit exception or attention ends the
            // chain: the CSW holds the device-end status without channel end, with the current
            // key, command address and count (page 235, "When the device signals the unusual
            // condition with control unit end or device end, the channel-end indication is not
            // made available to the program").
            bool chain = !_halted[address] && ChainsAfter(flags, status, channel);
            bool taken = wasImmediate;
            while (chain)
            {
                uint next = program.CcwAddress + ((status & S370UnitStatus.StatusModifier) != 0 ? 16u : 8u);
                if (!program.FetchForCommand(next, out S370Ccw ccw))
                {
                    if (!taken) StatusTaken(device, status, false);
                    taken = true;
                    channel = program.Status;
                    break;
                }

                if (!taken) StatusTaken(device, status, true);
                taken = false;
                if (!IsOperational(device))
                {
                    // Page 235 item 3: "During command chaining the device appeared not
                    // operational" is an interface control check; the operation ends with it
                    // (GA22-7000-7 page 12-64), and a limited channel logout goes with the CSW
                    // (StoreLimitedLogout). No device status: the device gave none to the new
                    // command. The command address and count, "unpredictable" on page 237, are
                    // those of the new CCW.
                    taken = true;
                    status = S370UnitStatus.None;
                    channel = program.Status | S370ChannelStatus.InterfaceControlCheck;
                    break;
                }

                PostPci(address, program);
                CommandStarting(device, ccw);
                S370UnitStatus initial = device.Select(ccw.Command);
                if (initial == S370UnitStatus.None)
                {
                    StartCommand(address, device, program, ccw.Command);
                    PostPci(address, program);
                    return true;
                }

                status = initial;
                channel = program.Status;
                bool goesOn = WaitsForDeviceEnd(ccw.Flags, initial, channel) || ChainsAfter(ccw.Flags, initial, channel);
                if ((initial & S370UnitStatus.ChannelEnd) == 0 || !goesOn)
                {
                    StatusTaken(device, initial, false);
                    taken = true;
                }

                if ((initial & S370UnitStatus.ChannelEnd) == 0) break;

                // An immediate operation fetched by command chaining (page 222): no data, no
                // incorrect length, and it chains again when its CCW says so. Channel end alone
                // waits for the device end first; without chaining it ends the chain with
                // channel end in the CSW and the device end comes later on its own (page 224,
                // "The device-end signal subsequently is processed as an interruption
                // condition").
                if (WaitsForDeviceEnd(ccw.Flags, initial, channel))
                {
                    StatusTaken(device, initial, true);
                    AwaitDeviceEnd(address, device);
                    return true;
                }

                chain = ChainsAfter(ccw.Flags, initial, channel);
            }

            if (!taken) StatusTaken(device, status, false);

            if (ipl)
            {
                // The last operation of the IPL chain: no I/O interruption condition at its
                // channel end (page 55); the machine loads the PSW or idles. Channel end came
                // now or, for a chain that waited for device end, earlier.
                EndIpl(deviceEndStage || (status & S370UnitStatus.ChannelEnd) != 0, status, channel);
                return false;
            }

            ulong csw = S370Csw.Build(program.Key, 0, program.CcwAddress + 8, status, channel, program.Count);
            if (RemovePci(address)) csw |= (ulong)S370ChannelStatus.ProgramControlledInterruption << 16;
            Queue((address, csw, false, false));
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "dev " + S370ChannelLog.Device(address) + " chain ended: interruption condition queued, CSW " + S370ChannelLog.Csw(csw));
            return false;
        }

        /// <summary>
        /// Command chaining after this status (page 215): CC on, CD off, status only DE, DE+SM,
        /// DE+CE or DE+CE+SM, and no channel condition.
        /// </summary>
        /// <param name="flags">Flags of the CCW in control.</param>
        /// <param name="status">The unit status.</param>
        /// <param name="channel">The channel status.</param>
        /// <returns>True when the channel chains.</returns>
        private static bool ChainsAfter(byte flags, S370UnitStatus status, S370ChannelStatus channel)
        {
            S370UnitStatus plain = status & ~(S370UnitStatus.ChannelEnd | S370UnitStatus.StatusModifier);
            return (flags & S370Ccw.ChainData) == 0 && (flags & S370Ccw.ChainCommand) != 0
                && plain == S370UnitStatus.DeviceEnd && channel == S370ChannelStatus.None;
        }

        /// <summary>
        /// Channel end alone, command chaining on, data chaining off, no channel condition: the
        /// channel keeps the subchannel and chains on the device end that follows (page 214,
        /// "In the former two cases a channel end must have been signaled before device end,
        /// with all other status bits off").
        /// </summary>
        /// <param name="flags">Flags of the CCW in control.</param>
        /// <param name="status">The status with channel end.</param>
        /// <param name="channel">The channel status.</param>
        /// <returns>True when the subchannel waits for device end.</returns>
        private static bool WaitsForDeviceEnd(byte flags, S370UnitStatus status, S370ChannelStatus channel) =>
            (flags & S370Ccw.ChainData) == 0 && (flags & S370Ccw.ChainCommand) != 0
                && status == S370UnitStatus.ChannelEnd && channel == S370ChannelStatus.None;

        /// <summary>
        /// Keep the subchannel working until the device presents device end through
        /// <see cref="IS370DeviceSignals.StatusPending"/>. A device holding it already is taken
        /// at once (the status stays at the device until the channel accepts it, page 225).
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        private void AwaitDeviceEnd(ushort address, IS370Device device)
        {
            if (device is not IS370SignalingDevice)
            {
                throw new InvalidOperationException("Device at " + address.ToString("X3") + " gave channel end without device end in a command chain but does not implement IS370SignalingDevice, so it cannot present the device end.");
            }

            _awaitingDeviceEnd[address] = true;
            _ending[address] = S370UnitStatus.None;
            _dueAt[address] = long.MaxValue;
            if (device.PendingStatus != S370UnitStatus.None) TakeDeviceEnd(address, device);
        }

        /// <summary>
        /// Status a device raised on its own (see <see cref="IS370DeviceSignals.StatusPending"/>):
        /// the device end a waiting command chain needs, or else an interruption condition once
        /// the subchannel is available.
        /// </summary>
        /// <param name="address">The device address.</param>
        private void DeviceStatusRaised(ushort address)
        {
            if (_awaitingDeviceEnd[address] && _dueAt[address] == long.MaxValue)
            {
                IS370Device device = _devices[address]!;
                if (device.PendingStatus != S370UnitStatus.None) TakeDeviceEnd(address, device);
                return;
            }

            AcceptDeviceStatus(address);
        }

        /// <summary>
        /// Accept the device end a chain waits for: cleared at the device, ended at the next
        /// scheduler tick where it decides chaining (page 214) or ends the chain (page 235).
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        private void TakeDeviceEnd(ushort address, IS370Device device)
        {
            S370UnitStatus status = device.PendingStatus;

            // Status without device end ends the chain too (EndCommand: no chaining, status as
            // given, current key, CCW address and count). Page 224: "When the device signals unit
            // check or unit exception with control-unit end or device end, the subchannel
            // terminates the working state upon receipt of the signal from the device. The
            // channel-end indication in this case is not made available to the program." For
            // every other status the interface gives the rule, GA22-6974-4 page 22: "Unit check,
            // unit exception, busy, control unit end, and attention status conditions will
            // terminate command chaining in the channel" (page 25: control unit end "causes
            // command chaining to be suppressed"; page 24: attention does as well). The device
            // end that follows is the device's own status ("The device-end signal subsequently is
            // processed as an interruption condition").
            DropHeld(address);
            device.ClearPendingStatus();
            _ending[address] = status;
            _dueAt[address] = _now;
        }

        /// <summary>
        /// Hand a command to the device: it moves its data now and says how long the operation
        /// takes; the ending status is held until that machine time.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        /// <param name="program">Its subchannel.</param>
        /// <param name="command">The command code.</param>
        private void StartCommand(ushort address, IS370Device device, S370ChannelProgram program, byte command)
        {
            _resetWhileRunning[address] = false;
            _inExecute = true;
            S370UnitStatus ending;
            long nanoseconds;
            try
            {
                ending = device.Execute(command, program, out nanoseconds);
            }
            finally
            {
                _inExecute = false;
            }

            if (nanoseconds == IS370SignalingDevice.NoEndYet)
            {
                // In progress with no end time: the device calls EndOperation later. Only a
                // device that was given its signals can do that; any other would hang forever.
                if (device is not IS370SignalingDevice)
                {
                    throw new InvalidOperationException("Device at " + address.ToString("X3") + " returned NoEndYet but does not implement IS370SignalingDevice.");
                }

                _ending[address] = S370UnitStatus.None;
                _dueAt[address] = long.MaxValue;
                return;
            }

            _ending[address] = ending;
            _dueAt[address] = _now + (nanoseconds < 0 ? 0 : nanoseconds);
        }

        /// <summary>A device's late ending (see <see cref="IS370DeviceSignals.EndOperation"/>).</summary>
        /// <param name="address">The device address.</param>
        /// <param name="ending">The ending status.</param>
        private void EndLater(ushort address, S370UnitStatus ending)
        {
            if (_inExecute) throw new InvalidOperationException("EndOperation called inside Execute; return the ending from Execute instead.");
            if (_resetWhileRunning[address])
            {
                _resetWhileRunning[address] = false;
                return;
            }

            if (WorkingIndex(address) < 0 || _dueAt[address] != long.MaxValue || _awaitingDeviceEnd[address])
            {
                throw new InvalidOperationException("Device at " + address.ToString("X3") + " has no operation waiting for a late end (a chain waiting for device end takes it through StatusPending).");
            }

            _ending[address] = ending;
            _dueAt[address] = _now;
        }

        /// <summary>
        /// Make status the device holds on its own an interruption condition when the subchannel
        /// is available: no operation timed for it (working or after CLEAR I/O) and no condition
        /// of it in the subchannel (page 229, attention). The status stays in the device until
        /// the CPU accepts the interruption, or TEST I/O or START I/O clears it (page 226: "The
        /// conditions responsible for the requests are preserved in the devices or channels until
        /// accepted by the CPU"; the subchannel takes only conditions "associated with an
        /// operation at the subchannel"). A device on two paths can therefore see that its
        /// status for one path has not been taken yet (the 3803 "stacked" status, GA32-0021-1
        /// page 37; the 2821's control unit end "not ... accepted by channel-B", GA24-3312-9
        /// page 68). The CSW then carries the unit status only, other fields zero (page 208
        /// condition 1 gives the same for TIO).
        /// </summary>
        /// <param name="address">The device address.</param>
        private void AcceptDeviceStatus(ushort address)
        {
            IS370Device? device = _devices[address];
            if (device == null || WorkingIndex(address) >= 0 || HasQueued(address, out _) || HasHeld(address, out _)) return;

            // A selector channel's one subchannel is available only with no burst operation and
            // no condition of any of its devices in it (page 194; page 227: the selector channel
            // monitors devices for status only once it has cleared the conditions of data
            // transfer).
            int channel = address >> 8;
            if (_types[channel] == S370ChannelType.Selector && (BurstOwner(channel) >= 0 || SelectorSubchannelPending(channel))) return;

            // A device that is not operational cannot ask the channel for service (its control
            // unit's drivers are gated off, GA22-6974-4 page 30).
            if (!IsOperational(device)) return;
            S370UnitStatus pending = device.PendingStatus;
            if (pending == S370UnitStatus.None) return;
            Queue((address, 0, false, true));
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "dev " + S370ChannelLog.Device(address) + " raised status on its own: " + S370ChannelLog.Unit(pending) + " (held in the device as an interruption condition)");
        }

        /// <summary>
        /// Give the halt signal to a device that implements <see cref="IS370HaltableDevice"/>; a
        /// device that does not is one whose operations are of fixed duration (page 203).
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="device">The device.</param>
        /// <param name="operationTimed">True when its ending status is still being timed.</param>
        private void SignalHalt(ushort address, IS370Device device, bool operationTimed)
        {
            if (device is not IS370HaltableDevice haltable) return;
            if (!haltable.Halt(operationTimed, out S370UnitStatus ending, out long nanoseconds)) return;
            if (!operationTimed)
            {
                throw new InvalidOperationException("Device at " + address.ToString("X3") + " ended an operation on halt while none was running.");
            }

            _ending[address] = ending;
            _dueAt[address] = _now + (nanoseconds < 0 ? 0 : nanoseconds);
        }

        /// <summary>
        /// A CCW with the PCI flag took control: queue one PCI condition unless one is already
        /// queued ("The PCI conditions are not stacked", page 216).
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="program">Its subchannel.</param>
        private void PostPci(ushort address, S370ChannelProgram program)
        {
            if (!program.PciRequested) return;
            program.PciRequested = false;
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address == address && _queue[i].Pci) return;
            }

            Queue((address, 0, true, false));
        }

        /// <summary>
        /// At the end of the operation, a PCI condition not yet taken is folded into the ending
        /// CSW. Page 216 lets the model give one interruption or two; this one gives one, "its
        /// regular format with the PCI bit added".
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <returns>True when one was queued (and is now removed).</returns>
        private bool RemovePci(ushort address)
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address == address && _queue[i].Pci)
                {
                    _queue.RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The CSW of a PCI interruption taken while the operation goes on (page 216): key,
        /// current CCW address + 8, unit status zero, PCI plus any channel condition found so
        /// far, and the count (which the manual calls unpredictable) as the subchannel holds it.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <returns>The CSW.</returns>
        private ulong PciCsw(ushort address)
        {
            S370ChannelProgram program = _programs[address]!;
            return S370Csw.Build(program.Key, 0, program.CcwAddress + 8, S370UnitStatus.None,
                program.Status | S370ChannelStatus.ProgramControlledInterruption, program.Count);
        }

        /// <summary>
        /// Condition code 2 from START I/O, START I/O FAST RELEASE or TEST I/O. On a
        /// block-multiplexer channel it owes a channel-available interruption once the busy
        /// condition is past (GA22-7000-4 page 227: "The channel generates the CAI condition
        /// only if it previously had responded with a condition code 2 to an I/O instruction
        /// other than HALT I/O or HALT DEVICE and if the busy condition thus indicated no longer
        /// exists"; "The occurrence of another channel-busy condition prior to the CAI causes the
        /// CAI condition to be suspended until the busy condition is past"). The exception for a
        /// subchannel busy with another device cannot arise: these block-multiplexer subchannels
        /// are not shared.
        /// </summary>
        /// <param name="address">The device address.</param>
        /// <param name="burst">True when the busy condition is the channel working in burst mode; false for the addressed subchannel.</param>
        /// <returns>2.</returns>
        private int Busy(ushort address, bool burst)
        {
            int channel = address >> 8;
            if (_types[channel] == S370ChannelType.BlockMultiplexer)
            {
                if (_caiPending[channel])
                {
                    _caiPending[channel] = false;
                }

                _caiOwed[channel] = true;
                if (burst)
                {
                    _caiWaitBurst[channel] = true;
                }
                else
                {
                    _caiWaitFor[address] = true;
                }
            }

            return 2;
        }

        /// <summary>
        /// Make each owed channel-available interruption pending once every busy condition it
        /// waits for is past (page 227). Called after every change that can end one.
        /// </summary>
        private void RefreshChannelAvailable()
        {
            for (int channel = 0; channel < MaxChannels; channel++)
            {
                if (!_caiOwed[channel]) continue;
                bool still = false;
                if (_caiWaitBurst[channel])
                {
                    if (BurstOwner(channel) >= 0)
                    {
                        still = true;
                    }
                    else
                    {
                        _caiWaitBurst[channel] = false;
                    }
                }

                int first = channel << 8;
                for (int a = first; a < first + 256; a++)
                {
                    if (!_caiWaitFor[a]) continue;
                    ushort address = (ushort)a;
                    if (IsWorking(address) || HasQueued(address, out _))
                    {
                        still = true;
                    }
                    else
                    {
                        _caiWaitFor[a] = false;
                    }
                }

                if (!still)
                {
                    _caiOwed[channel] = false;
                    _caiPending[channel] = true;
                    _anyCaiPending = true;
                    _signal.Raised = true;
                }
            }
        }

        /// <summary>
        /// TEST I/O or CLEAR I/O clears a queued interruption condition: the CSW is stored and
        /// the subchannel made available. A pending channel-available interruption stays: page
        /// 227, "Some channels also reset a pending CAI condition when another interruption
        /// condition (except PCI) is cleared by a TEST I/O on the same channel". CHOSEN: these
        /// channels do not, so only an interruption resets it.
        /// </summary>
        /// <param name="index">Index of the condition in the queue.</param>
        private void ClearQueuedAt(int index)
        {
            ushort address = _queue[index].Address;
            StoreLimitedLogout(_queue[index].Csw);
            StoreCsw(_queue[index].Csw);
            _queue.RemoveAt(index);
            SubchannelFreed(address);
            RefreshChannelAvailable();
        }

        /// <summary>
        /// A subchannel became available: accept status its device (or, on a selector channel,
        /// any device of the channel) raised meanwhile.
        /// </summary>
        /// <param name="address">The device address whose condition was cleared.</param>
        private void SubchannelFreed(ushort address)
        {
            int channel = address >> 8;
            if (_types[channel] != S370ChannelType.Selector)
            {
                AcceptDeviceStatus(address);
                return;
            }

            int first = channel << 8;
            for (int a = first; a < first + 256; a++)
            {
                if (_devices[a] != null) AcceptDeviceStatus((ushort)a);
            }
        }

        /// <summary>
        /// The address of the operation holding a channel in burst mode (working, not let go by
        /// CLEAR I/O or a halt), or -1 when the channel is not working.
        /// </summary>
        /// <param name="channel">The channel.</param>
        /// <returns>The device address or -1.</returns>
        private int BurstOwner(int channel)
        {
            for (int i = 0; i < _workingCount; i++)
            {
                ushort address = _working[i];
                if (address >> 8 == channel && _burst[address] && !_detached[address]) return address;
            }

            return -1;
        }

        /// <summary>Gets a value indicating whether a selector channel's one subchannel holds an interruption condition of any device.</summary>
        /// <param name="channel">The channel.</param>
        /// <returns>True when one is queued (PCI conditions not counted).</returns>
        private bool SelectorSubchannelPending(int channel)
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address >> 8 == channel && !_queue[i].Pci && !_queue[i].Held) return true;
            }

            return false;
        }

        /// <summary>
        /// HALT I/O or HALT DEVICE ends the burst operation of a selector channel, or of a
        /// block-multiplexer channel acting as one, working in burst mode (GA22-7000-4 pages 202, 224-225):
        /// the device gets the halt signal and is disconnected, command chaining is suppressed,
        /// and "the channel and subchannel" go to "the interruption pending state" at once, "not
        /// contingent on the receipt of a status byte from the device". That first condition's
        /// CSW has the key, the command address and count of the point reached, the channel
        /// status found, incorrect length "subject to the control of the SLI flag" when data was
        /// left, and no unit status. The device's channel end then comes as its own interruption
        /// with only unit status (page 225), unless it had already given channel end in a chain
        /// ("The channel-end condition is not made available to the program when HALT I/O ... is
        /// issued to a channel executing a chain of operations and the device has already
        /// provided channel end"); its device end comes as its own status as usual.
        /// </summary>
        /// <param name="address">The device in the burst.</param>
        /// <returns>True when the halt signal went to the device, false when it had already given its channel end.</returns>
        private bool TerminateBurst(ushort address)
        {
            IS370Device device = _devices[address]!;
            S370ChannelProgram program = _programs[address]!;
            bool endGiven = _immediate[address] || _awaitingDeviceEnd[address];
            S370ChannelStatus channel = program.Status;
            if (!endGiven)
            {
                SignalHalt(address, device, operationTimed: true);
                byte flags = program.Flags;
                bool wrongLength = program.Overrun || (program.Count != 0 && channel == S370ChannelStatus.None);
                if (wrongLength && ((flags & S370Ccw.ChainData) != 0 || (flags & S370Ccw.SuppressLength) == 0))
                {
                    channel |= S370ChannelStatus.IncorrectLength;
                }
            }

            ulong csw = S370Csw.Build(program.Key, 0, program.CcwAddress + 8, S370UnitStatus.None, channel, program.Count);
            if (RemovePci(address)) csw |= (ulong)S370ChannelStatus.ProgramControlledInterruption << 16;
            Queue((address, csw, false, false));
            _burst[address] = false;
            if (endGiven)
            {
                _immediate[address] = false;
                _awaitingDeviceEnd[address] = false;
                RemoveWorkingAt(WorkingIndex(address));
            }
            else
            {
                _detached[address] = true;
            }

            return !endGiven;
        }

        /// <summary>
        /// HALT DEVICE while the channel works in burst mode (GA22-7000-4 pages 199-201;
        /// GA22-7000-7 pages 12-20 and 12-21).
        /// </summary>
        /// <remarks>
        /// <para>Working with the addressed device: "data transfer for the operation is
        /// immediately terminated, and the device immediately disconnects"; the channel and
        /// subchannel go to interruption pending as for HALT I/O. Condition code 1 with zero
        /// status when "the channel ascertains that the device received the signal to terminate",
        /// otherwise 2.</para>
        /// <para>Working with another device: "no action is taken", except that a subchannel
        /// working with the addressed device gets its chaining suppressed and its transfer ended
        /// "the next time the device requests or offers a byte of data" (page 12-20). Condition
        /// code 2: required when the subchannel is available or working with the addressed
        /// device (page 12-13 note), and CHOSEN where the table lets the channel give 0 or 2, or
        /// 2 or 3.</para>
        /// </remarks>
        /// <param name="address">The addressed device.</param>
        /// <param name="owner">The device the channel works with.</param>
        /// <param name="device">The addressed device.</param>
        /// <returns>The condition code.</returns>
        private int HaltDeviceInBurst(ushort address, ushort owner, IS370Device device)
        {
            if (address == owner)
            {
                if (!IsOperational(device)) return 2;
                if (!TerminateBurst(owner)) return 2;
                StoreStatus(S370UnitStatus.None, S370ChannelStatus.None);
                return 1;
            }

            if (IsWorking(address))
            {
                _halted[address] = true;
                _programs[address]!.StopTransfer = true;
            }

            return 2;
        }

        /// <summary>Gets a value indicating whether a device answers to its address (<see cref="IS370OperationalDevice"/>).</summary>
        /// <param name="device">The device.</param>
        /// <returns>True unless the device says it is not operational.</returns>
        private static bool IsOperational(IS370Device device) => device is not IS370OperationalDevice o || o.Operational;

        /// <summary>Tell a device that cares (<see cref="IS370CommandChainingDevice"/>) a command is about to be offered.</summary>
        /// <param name="device">The device.</param>
        /// <param name="ccw">The CCW of the command.</param>
        private static void CommandStarting(IS370Device device, in S370Ccw ccw)
        {
            if (device is IS370CommandChainingDevice chaining)
            {
                chaining.CommandStarting(ccw.Command, (ccw.Flags & S370Ccw.ChainData) == 0 && (ccw.Flags & S370Ccw.ChainCommand) != 0);
            }
        }

        /// <summary>Tell a device that cares (<see cref="IS370CommandChainingDevice"/>) the channel took its status.</summary>
        /// <param name="device">The device.</param>
        /// <param name="status">The status.</param>
        /// <param name="commandChaining">True when command chaining is indicated with it.</param>
        private static void StatusTaken(IS370Device device, S370UnitStatus status, bool commandChaining)
        {
            if (device is IS370CommandChainingDevice chaining) chaining.StatusTaken(status, commandChaining);
        }

        /// <summary>
        /// Gets a value indicating whether CLEAR I/O does the CLRIO function on a channel: a
        /// block-multiplexer channel with block multiplexing on (page 197).
        /// </summary>
        /// <param name="channel">The channel.</param>
        /// <returns>True for CLRIO, false for TIO.</returns>
        private bool ClrioFunction(int channel) => _types[channel] == S370ChannelType.BlockMultiplexer && BlockMultiplexing;

        /// <summary>Put an address on the working list.</summary>
        /// <param name="address">The device address.</param>
        private void Track(ushort address) => _working[_workingCount++] = address;

        /// <summary>Index of an address in the working list, or -1.</summary>
        /// <param name="address">The device address.</param>
        /// <returns>The index.</returns>
        private int WorkingIndex(ushort address)
        {
            for (int i = 0; i < _workingCount; i++)
            {
                if (_working[i] == address) return i;
            }

            return -1;
        }

        /// <summary>Drop one entry from the working list, keeping the order of the rest.</summary>
        /// <param name="index">Its index.</param>
        private void RemoveWorkingAt(int index)
        {
            ushort address = _working[index];
            _workingCount--;
            for (int j = index; j < _workingCount; j++) _working[j] = _working[j + 1];

            // The subchannel is available again: the program on this device is over.
            NotifyChainEnded(address);
        }

        /// <summary>Tell a device that cares (<see cref="IS370ChainAwareDevice"/>) its chain ended.</summary>
        /// <param name="address">The device address.</param>
        private void NotifyChainEnded(ushort address)
        {
            if (_devices[address] is IS370ChainAwareDevice aware) aware.ChainEnded();
        }

        /// <summary>Find an interruption condition (not PCI) held in one device's subchannel.</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <param name="index">Its index in the queue.</param>
        /// <returns>True when one is queued.</returns>
        private bool HasQueued(ushort ioAddress, out int index)
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address == ioAddress && !_queue[i].Pci && !_queue[i].Held)
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        /// <summary>Find the queue entry of an interruption condition held in the device (page 226).</summary>
        /// <param name="ioAddress">The device address.</param>
        /// <param name="index">Its index in the queue.</param>
        /// <returns>True when one is queued.</returns>
        private bool HasHeld(ushort ioAddress, out int index)
        {
            for (int i = 0; i < _queue.Count; i++)
            {
                if (_queue[i].Address == ioAddress && _queue[i].Held)
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        /// <summary>Forget the condition held in the device: the channel is clearing the device's status itself.</summary>
        /// <param name="ioAddress">The device address.</param>
        private void DropHeld(ushort ioAddress)
        {
            if (HasHeld(ioAddress, out int index)) _queue.RemoveAt(index);
        }

        /// <summary>Tell a device that cares (<see cref="IS370SelectionRefusedDevice"/>) its busy answer refused a selection.</summary>
        /// <param name="device">The device.</param>
        /// <param name="answer">The unit status given.</param>
        private static void SelectionRefused(IS370Device device, S370UnitStatus answer)
        {
            if (device is IS370SelectionRefusedDevice refused) refused.SelectionRefused(answer);
        }

        /// <summary>The device at an address on an installed channel, or null (not operational).</summary>
        /// <param name="ioAddress">The I/O address.</param>
        /// <returns>The device or null.</returns>
        private IS370Device? Find(ushort ioAddress)
        {
            int channel = ioAddress >> 8;
            return channel < MaxChannels && _installed[channel] ? _devices[ioAddress] : null;
        }

        /// <summary>Store a whole CSW at 64.</summary>
        /// <param name="csw">The CSW.</param>
        private void StoreCsw(ulong csw)
        {
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "CSW stored at 64: " + S370ChannelLog.Csw(csw));
            uint absolute = RealToAbsolute(CswLocation);
            _bus.WriteMemory32(absolute, (uint)(csw >> 32));
            _bus.WriteMemory32(absolute + 4, (uint)csw);
        }

        /// <summary>
        /// Store the limited channel logout that goes with a CSW holding interface control check
        /// (GA22-7000-4 pages 238-240; GA22-7000-7 pages 12-69 to 12-74): real locations 176-179,
        /// stored when the CSW is. The only cause here is a device not operational at command
        /// chaining. Bits 0-3 zero (the storage control unit is the CPU); detected by the
        /// channel (bit 5); likely source the control unit (bit 12); valid fields: sequence code
        /// (19), command address and key (21), channel address (22), device address (23), not
        /// unit status (20, none was received); type of termination 00 interface disconnect;
        /// sequence code 100, "The command in the current CCW has either not yet been sent to the
        /// device or else was sent but not accepted ... when ... the CCW address is updated
        /// during command chaining".
        /// </summary>
        /// <remarks>
        /// The manual lets a channel have a limited logout, a full one, or both. CHOSEN: the
        /// limited one, which the Model 158 stores (GA22-7011-4 "Channel Retry"); the System/360
        /// has none.
        /// </remarks>
        /// <param name="csw">The CSW being stored.</param>
        private void StoreLimitedLogout(ulong csw)
        {
            const ulong interfaceCheck = (ulong)S370ChannelStatus.InterfaceControlCheck << 16;
            if ((csw & interfaceCheck) == 0 || !_cpu.Model.HasControlRegisters) return;
            _bus.WriteMemory32(RealToAbsolute(LimitedLogoutLocation), ChainingNotOperationalLogout);
        }

        /// <summary>
        /// Replace only the status part of the CSW (bytes 68-69), as START I/O, HALT I/O and
        /// HALT DEVICE do (pages 200, 202, 204).
        /// </summary>
        /// <param name="unit">Unit status.</param>
        /// <param name="channel">Channel status.</param>
        private void StoreStatus(S370UnitStatus unit, S370ChannelStatus channel)
        {
            if (S370Log.IsOn(S370LogCategory.Channel)) S370Log.Write(S370LogCategory.Channel, "CSW status stored at 68: unit " + S370ChannelLog.Unit(unit) + ", ch " + S370ChannelLog.Channel(channel));
            _bus.WriteMemory16(RealToAbsolute(CswLocation) + 4, (ushort)(((byte)unit << 8) | (byte)channel));
        }

        /// <summary>
        /// Real address to absolute address with the CPU's prefix (GA22-7000-4 page 96): bits
        /// 8-19 all zero become the prefix, bits 8-19 equal to the prefix become zero, anything
        /// else is unchanged; bits 20-31 never change. The same rule as
        /// <see cref="S370Cpu.RealToAbsolute"/>. Used only for the assigned locations the
        /// channels themselves reference (CAW, CSW, channel ID); I/O data, CCWs and IDAWs are
        /// absolute and never come here.
        /// </summary>
        /// <param name="real">The real address, 24 bits.</param>
        /// <returns>The absolute address.</returns>
        private uint RealToAbsolute(uint real)
        {
            uint prefix = _prefix;
            if (prefix == 0) return real;
            uint block = real & 0x00FFF000u;
            if (block == 0) return real | prefix;
            if (block == prefix) return real & 0x00000FFFu;
            return real;
        }

        /// <summary>How a channel program is started.</summary>
        private enum StartKind
        {
            /// <summary>START I/O, or START I/O FAST RELEASE doing the SIO function.</summary>
            Sio,

            /// <summary>START I/O FAST RELEASE doing the SIOF function (page 204).</summary>
            Siof,

            /// <summary>The IPL operation (pages 54-55).</summary>
            Ipl,
        }

        /// <summary>The signals handed to one attached <see cref="IS370SignalingDevice"/>.</summary>
        private sealed class Signals : IS370DeviceSignals
        {
            /// <summary>The subsystem.</summary>
            private readonly S370ChannelSubsystem _owner;

            /// <summary>The device's address.</summary>
            private readonly ushort _address;

            /// <summary>Build for one device.</summary>
            /// <param name="owner">The subsystem.</param>
            /// <param name="address">The device address.</param>
            public Signals(S370ChannelSubsystem owner, ushort address)
            {
                _owner = owner;
                _address = address;
            }

            /// <inheritdoc/>
            public void EndOperation(S370UnitStatus ending)
            {
                _owner._wake?.Invoke();
                _owner.EndLater(_address, ending);
            }

            /// <inheritdoc/>
            public void StatusPending()
            {
                _owner._wake?.Invoke();
                _owner.DeviceStatusRaised(_address);
            }
        }
    }
}
