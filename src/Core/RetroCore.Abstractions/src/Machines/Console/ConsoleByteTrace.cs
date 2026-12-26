//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Threading;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Which way a traced byte travelled on a console port.
    /// </summary>
    public enum ConsoleTraceDirection : byte
    {
        /// <summary>
        /// The machine emitted the byte toward the host: what the guest printed or sent.
        /// </summary>
        MachineToHost = 0,

        /// <summary>
        /// The host delivered the byte into the machine: what the guest received.
        /// </summary>
        HostToMachine = 1,
    }

    /// <summary>
    /// Receives one run of traced bytes that share a port and a direction.
    /// </summary>
    /// <param name="port">
    /// The traced port the bytes belong to.
    /// </param>
    /// <param name="direction">
    /// Which way the bytes travelled.
    /// </param>
    /// <param name="bytes">
    /// The bytes, in wire order; valid only for the duration of the call.
    /// </param>
    public delegate void ConsoleTraceRun(ConsoleTracePort port, ConsoleTraceDirection direction, ReadOnlySpan<byte> bytes);

    /// <summary>
    /// One console port under a <see cref="ConsoleByteTrace"/>: whether it is traced, and how many
    /// bytes have gone each way since the tap was attached.
    /// </summary>
    /// <remarks>
    /// The counters run whether or not the port is traced, so a window can show live traffic totals
    /// for every port and record bytes only for the ones the user ticked.
    /// </remarks>
    public sealed class ConsoleTracePort
    {
        private readonly ConsoleByteTrace _owner;
        private readonly ConsoleBytesOutput? _emittedHandler;
        private readonly ConsoleByteInput? _inputHandler;
        private long _machineToHostBytes;
        private long _hostToMachineBytes;
        private volatile bool _traced;

        /// <summary>
        /// Attaches the tap to <paramref name="port"/>.
        /// </summary>
        /// <param name="owner">
        /// The trace that records the bytes.
        /// </param>
        /// <param name="index">
        /// The port's index in the owner's list; packed into every recorded sample.
        /// </param>
        /// <param name="port">
        /// The port to watch.
        /// </param>
        internal ConsoleTracePort(ConsoleByteTrace owner, int index, IMachineConsole port)
        {
            _owner = owner;
            Index = index;
            Port = port;
            _traced = true;

            if (port is IConsoleOutputActivity output)
            {
                _emittedHandler = OnEmitted;
                output.OnBytesEmitted += _emittedHandler;
            }
            if (port is IConsoleInputActivity input)
            {
                _inputHandler = OnInput;
                input.OnByteInput += _inputHandler;
            }
        }

        /// <summary>
        /// Gets the port's index in <see cref="ConsoleByteTrace.Ports"/>.
        /// </summary>
        public int Index { get; }

        /// <summary>
        /// Gets the watched port.
        /// </summary>
        public IMachineConsole Port { get; }

        /// <summary>
        /// Gets the port's name, as the machine declares it.
        /// </summary>
        public string Name
        {
            get { return Port.Name; }
        }

        /// <summary>
        /// Gets whether bytes on this port are recorded. Counters run either way.
        /// </summary>
        public bool Traced
        {
            get { return _traced; }
            internal set { _traced = value; }
        }

        /// <summary>
        /// Gets whether the port announces what it emits, so the machine-to-host direction can be seen.
        /// </summary>
        public bool SeesOutput
        {
            get { return _emittedHandler != null; }
        }

        /// <summary>
        /// Gets whether the port announces what it accepts, so the host-to-machine direction can be seen.
        /// </summary>
        public bool SeesInput
        {
            get { return _inputHandler != null; }
        }

        /// <summary>
        /// Gets how many bytes the machine has emitted on this port since the tap was attached.
        /// </summary>
        public long MachineToHostBytes
        {
            get { return Interlocked.Read(ref _machineToHostBytes); }
        }

        /// <summary>
        /// Gets how many bytes the host has delivered into this port since the tap was attached.
        /// </summary>
        public long HostToMachineBytes
        {
            get { return Interlocked.Read(ref _hostToMachineBytes); }
        }

        /// <summary>
        /// Unhooks the tap from the port.
        /// </summary>
        internal void Detach()
        {
            if (_emittedHandler != null && Port is IConsoleOutputActivity output)
            {
                output.OnBytesEmitted -= _emittedHandler;
            }
            if (_inputHandler != null && Port is IConsoleInputActivity input)
            {
                input.OnByteInput -= _inputHandler;
            }
        }

        /// <summary>
        /// Counts and, when traced, records a burst the machine emitted.
        /// </summary>
        /// <param name="data">
        /// The emitted bytes.
        /// </param>
        private void OnEmitted(ReadOnlySpan<byte> data)
        {
            Interlocked.Add(ref _machineToHostBytes, data.Length);
            if (_traced)
            {
                _owner.Record(Index, ConsoleTraceDirection.MachineToHost, data);
            }
        }

        /// <summary>
        /// Counts and, when traced, records a byte the host delivered into the port.
        /// </summary>
        /// <param name="b">
        /// The delivered byte.
        /// </param>
        private void OnInput(byte b)
        {
            Interlocked.Increment(ref _hostToMachineBytes);
            if (_traced)
            {
                _owner.Record(Index, ConsoleTraceDirection.HostToMachine, b);
            }
        }
    }

    /// <summary>
    /// A passive byte trace over a machine's console ports: every byte the guest sends or receives on
    /// a traced port lands in a bounded ring, and a consumer drains it as runs of bytes that share a
    /// port and a direction.
    /// </summary>
    /// <remarks>
    /// The trace never drives a port and never takes bytes away from a transport: it listens on the
    /// observation surfaces <see cref="IConsoleOutputActivity"/> and <see cref="IConsoleInputActivity"/>,
    /// which are raised in addition to delivery. A port that implements neither is listed but shows
    /// nothing, and says so through <see cref="ConsoleTracePort.SeesOutput"/> and
    /// <see cref="ConsoleTracePort.SeesInput"/>.
    ///
    /// Bytes arrive on two threads (the emulation thread emits, a transport or the UI delivers), so
    /// the ring is guarded by a lock. Recording is one packed <c>uint</c> per byte and allocates
    /// nothing; when the ring is full the oldest samples are dropped and counted in
    /// <see cref="Dropped"/>. <see cref="Drain"/> copies the samples out under the lock and then
    /// merges them into runs of at most <see cref="MaxRunLength"/> bytes outside it, so a slow
    /// consumer never blocks a port.
    /// </remarks>
    public sealed class ConsoleByteTrace : IDisposable
    {
        /// <summary>
        /// The longest run <see cref="Drain"/> hands to its sink: one hex-dump line.
        /// </summary>
        public const int MaxRunLength = 16;

        /// <summary>
        /// The default number of samples the ring holds.
        /// </summary>
        public const int DefaultCapacity = 65536;

        /// <summary>
        /// The most ports one trace can hold; the port index is packed into eight bits of a sample.
        /// </summary>
        public const int MaxPorts = 256;

        private const int DirectionShift = 8;
        private const int PortShift = 9;

        private readonly object _gate = new object();
        private readonly uint[] _ring;
        private readonly uint[] _drainBuffer;
        private readonly byte[] _run = new byte[MaxRunLength];
        private readonly int _mask;
        private readonly List<ConsoleTracePort> _ports = new List<ConsoleTracePort>();
        private int _head;
        private int _tail;
        private long _dropped;

        /// <summary>
        /// Creates an empty trace with a ring of at least <paramref name="capacity"/> samples.
        /// </summary>
        /// <param name="capacity">
        /// The number of samples to keep; rounded up to a power of two.
        /// </param>
        public ConsoleByteTrace(int capacity = DefaultCapacity)
        {
            int size = 1;
            while (size < capacity)
            {
                size <<= 1;
            }
            _ring = new uint[size];
            _drainBuffer = new uint[size];
            _mask = size - 1;
        }

        /// <summary>
        /// Gets the ports under the trace, in the order they were added.
        /// </summary>
        public IReadOnlyList<ConsoleTracePort> Ports
        {
            get { return _ports; }
        }

        /// <summary>
        /// Gets the number of samples the ring holds.
        /// </summary>
        public int Capacity
        {
            get { return _ring.Length; }
        }

        /// <summary>
        /// Gets how many samples were lost because the ring was full when they arrived.
        /// </summary>
        public long Dropped
        {
            get { lock (_gate) { return _dropped; } }
        }

        /// <summary>
        /// Gets how many samples are waiting to be drained.
        /// </summary>
        public int Available
        {
            get { lock (_gate) { return _head - _tail; } }
        }

        /// <summary>
        /// Puts <paramref name="port"/> under the trace, traced from the start.
        /// </summary>
        /// <param name="port">
        /// The console port to watch.
        /// </param>
        /// <returns>
        /// The port's entry, with its index and counters.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Thrown when the trace already holds <see cref="MaxPorts"/> ports.
        /// </exception>
        public ConsoleTracePort Add(IMachineConsole port)
        {
            if (_ports.Count >= MaxPorts)
            {
                throw new InvalidOperationException("A console trace holds at most " + MaxPorts + " ports.");
            }
            ConsoleTracePort entry = new ConsoleTracePort(this, _ports.Count, port);
            _ports.Add(entry);
            return entry;
        }

        /// <summary>
        /// Turns recording on or off for one port. Its counters keep running either way.
        /// </summary>
        /// <param name="index">
        /// The port's index in <see cref="Ports"/>.
        /// </param>
        /// <param name="traced">
        /// <c>true</c> to record the port's bytes; <c>false</c> to count them only.
        /// </param>
        public void SetTraced(int index, bool traced)
        {
            _ports[index].Traced = traced;
        }

        /// <summary>
        /// Hands every waiting sample to <paramref name="sink"/>, merged into runs that share a port and
        /// a direction, each at most <see cref="MaxRunLength"/> bytes long.
        /// </summary>
        /// <param name="sink">
        /// Receives each run.
        /// </param>
        /// <returns>
        /// The number of runs delivered.
        /// </returns>
        public int Drain(ConsoleTraceRun sink)
        {
            int count;
            lock (_gate)
            {
                count = _head - _tail;
                for (int i = 0; i < count; i++)
                {
                    _drainBuffer[i] = _ring[(_tail + i) & _mask];
                }
                _tail = _head;
            }

            int runs = 0;
            int runLength = 0;
            uint runKey = 0;
            for (int i = 0; i < count; i++)
            {
                uint sample = _drainBuffer[i];
                uint key = sample >> DirectionShift;
                if (runLength > 0 && (key != runKey || runLength == MaxRunLength))
                {
                    Emit(sink, runKey, runLength);
                    runs++;
                    runLength = 0;
                }
                runKey = key;
                _run[runLength] = (byte)sample;
                runLength++;
            }
            if (runLength > 0)
            {
                Emit(sink, runKey, runLength);
                runs++;
            }
            return runs;
        }

        /// <summary>
        /// Throws away every waiting sample and the dropped count.
        /// </summary>
        public void Clear()
        {
            lock (_gate)
            {
                _tail = _head;
                _dropped = 0;
            }
        }

        /// <summary>
        /// Unhooks every port. The trace records nothing after this.
        /// </summary>
        public void Dispose()
        {
            for (int i = 0; i < _ports.Count; i++)
            {
                _ports[i].Detach();
            }
        }

        /// <summary>
        /// Records one byte.
        /// </summary>
        /// <param name="portIndex">
        /// The port the byte belongs to.
        /// </param>
        /// <param name="direction">
        /// Which way the byte travelled.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        internal void Record(int portIndex, ConsoleTraceDirection direction, byte value)
        {
            uint sample = Pack(portIndex, direction, value);
            lock (_gate)
            {
                Push(sample);
            }
        }

        /// <summary>
        /// Records a burst of bytes under one lock acquisition.
        /// </summary>
        /// <param name="portIndex">
        /// The port the bytes belong to.
        /// </param>
        /// <param name="direction">
        /// Which way the bytes travelled.
        /// </param>
        /// <param name="data">
        /// The bytes, in wire order.
        /// </param>
        internal void Record(int portIndex, ConsoleTraceDirection direction, ReadOnlySpan<byte> data)
        {
            uint head = (uint)portIndex << PortShift | (uint)direction << DirectionShift;
            lock (_gate)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    Push(head | data[i]);
                }
            }
        }

        /// <summary>
        /// Packs a sample: port index in bits 9 and up, direction in bit 8, the byte in bits 0 to 7.
        /// </summary>
        /// <param name="portIndex">
        /// The port index.
        /// </param>
        /// <param name="direction">
        /// The direction.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <returns>
        /// The packed sample.
        /// </returns>
        private static uint Pack(int portIndex, ConsoleTraceDirection direction, byte value)
        {
            return (uint)portIndex << PortShift | (uint)direction << DirectionShift | value;
        }

        /// <summary>
        /// Appends one sample, dropping the oldest when the ring is full. Caller holds the lock.
        /// </summary>
        /// <param name="sample">
        /// The packed sample.
        /// </param>
        private void Push(uint sample)
        {
            if (_head - _tail == _ring.Length)
            {
                _tail++;
                _dropped++;
            }
            _ring[_head & _mask] = sample;
            _head++;
        }

        /// <summary>
        /// Delivers the run collected in the scratch buffer.
        /// </summary>
        /// <param name="sink">
        /// Receives the run.
        /// </param>
        /// <param name="key">
        /// The run's packed port index and direction.
        /// </param>
        /// <param name="length">
        /// How many bytes of the scratch buffer belong to the run.
        /// </param>
        private void Emit(ConsoleTraceRun sink, uint key, int length)
        {
            int portIndex = (int)(key >> 1);
            ConsoleTraceDirection direction = (ConsoleTraceDirection)(key & 1);
            sink(_ports[portIndex], direction, new ReadOnlySpan<byte>(_run, 0, length));
        }
    }
}
