//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Intel.DMA
{
    /// <summary>
    /// Intel 8237A Programmable DMA Controller — four independent channels for
    /// high-speed transfers between memory and I/O without CPU intervention.
    /// </summary>
    /// <remarks>
    /// Each channel has a 16-bit current-address and word-count register, a mode
    /// (single / block / demand / cascade, increment / decrement, autoinitialise)
    /// and a mask bit. A peripheral asserts its request via <see cref="SetDREQ"/>;
    /// the controller raises the hold request (<see cref="OnHRQ"/>); the machine
    /// grants the bus via <see cref="SetHLDA"/>, at which point the controller runs
    /// the transfer using the memory and I/O callbacks, fires DACK / EOP, and on
    /// terminal count either auto-initialises or masks the channel.
    ///
    /// <para>The DMA presents only the 16-bit address — the page (the upper bits of
    /// the 20-bit physical address) lives in motherboard 74LS670 latches the machine
    /// owns, so the machine adds it inside the memory callbacks. This chip therefore
    /// claims only ports 0x00-0x0F.</para>
    /// </remarks>
    [Chip(0,
        Name = "Intel 8237A DMA",
        Description = "Programmable DMA Controller — four channels, single/block/demand/cascade transfers",
        Manufacturer = "Intel",
        PartNumber = "8237A",
        Year = 1976)]
    [ChipRegisterMap(typeof(I8237Register), RegionName = PortsRegion)]
    [ChipRegisterMap(typeof(I8237Register), RegionName = SpacedPortsRegion, Stride = 2)]
    [ChipIndirectRegisterMap(typeof(I8237InternalRegister), RegionName = "Internal registers", RegisterWidthBytes = 2)]
    public class I8237A : ChipBase, IIODevice, IWakeableDevice, IIndirectRegisterFile, IRegisterRegionFilter
    {
        private const string PortsRegion = "Ports";
        private const string SpacedPortsRegion = "Ports, two apart";

        private sealed class DMAChannel
        {
            public ushort CurrentAddress;
            public ushort CurrentCount;
            public ushort BaseAddress;
            public ushort BaseCount;
            public byte ModeRegister;
            public byte TransferMode;   // 00 demand, 01 single, 10 block, 11 cascade
            public byte TransferType;   // 00 verify, 01 write-to-mem, 10 read-from-mem, 11 invalid
            public bool AddressDecrement;
            public bool Autoinit;
            public bool Masked = true;
            public bool TerminalCount;
            public bool Request;
        }

        private readonly uint _startPort;
        private readonly uint _endPort;
        // Port-to-register stride shift. 0 = consecutive ports (the 8-bit DMA1 at 0x00, and
        // the original PC's single 8237). 1 = registers spaced at EVEN ports (the AT's 16-bit
        // DMA2 at 0xC0: A0 is not decoded, so port 0xC0/C2/C4… select registers 0/1/2…).
        private readonly int _registerShift;
        private readonly DMAChannel[] _channels = new DMAChannel[4];
        private readonly bool[] _dreqState = new bool[4];

        private byte _commandRegister;
        private byte _temporaryRegister;
        private bool _flipFlop;
        private int _priorityBase;
        private bool _holdRequest;
        private bool _singleModeJustCompleted;
        private bool _preserveTC0OnNextRead;

        // The scheduler's wake for this chip, or null when it is clocked by hand (no scheduler).
        private DeviceWake? _wake;

        /// <summary>Read a byte from system memory (machine adds the page for 20-bit addressing).</summary>
        public DmaMemoryReadHandler? OnMemoryRead { get; set; }

        /// <summary>Write a byte to system memory (machine adds the page for 20-bit addressing).</summary>
        public DmaMemoryWriteHandler? OnMemoryWrite { get; set; }

        /// <summary>Read a byte from the peripheral on the active channel (I/O→memory).</summary>
        public DmaIoReadHandler? OnIORead { get; set; }

        /// <summary>Write a byte to the peripheral on the active channel (memory→I/O).</summary>
        public DmaIoWriteHandler? OnIOWrite { get; set; }

        /// <summary>Raised when the controller requests / releases the bus (hold request to the CPU).</summary>
        public DmaHoldRequestHandler? OnHRQ { get; set; }

        /// <summary>Raised when a channel's DMA-acknowledge strobe changes.</summary>
        public DmaAcknowledgeHandler? OnDACK { get; set; }

        /// <summary>Raised when a channel reaches end-of-process (terminal count).</summary>
        public DmaEndProcessHandler? OnEOP { get; set; }

        /// <summary>The channel currently being serviced, or -1 when idle. The machine reads this inside the memory callbacks to pick the page register.</summary>
        public int ActiveChannel { get; private set; } = -1;

        /// <summary>
        /// Construct an 8237A DMA controller.
        /// </summary>
        /// <param name="startPort">Base I/O port (0x00 on the IBM PC).</param>
        /// <param name="length">Number of ports claimed (0x10 — the main register file, or 0x20 for the AT DMA2 whose registers are even-spaced).</param>
        /// <param name="name">Diagnostic name for logging / UI.</param>
        /// <param name="registerShift">Port→register stride shift: 0 = consecutive ports (8-bit DMA1); 1 = even-port spacing (AT 16-bit DMA2 at 0xC0).</param>
        public I8237A(uint startPort, uint length, string name, int registerShift = 0)
        {
            _startPort = startPort;
            _endPort = startPort + length - 1;
            _registerShift = registerShift;
            Name = name;
            for (int i = 0; i < 4; i++)
                _channels[i] = new DMAChannel();
            Reset();
        }

        /// <inheritdoc/>
        public uint StartPort => _startPort;

        /// <inheritdoc/>
        public uint EndPort => _endPort;

        /// <inheritdoc/>
        public bool IsMappedPort(uint port) => port >= _startPort && port <= _endPort;

        /// <summary>
        /// Set a channel's DREQ line. A rising edge on an unmasked channel (with the
        /// controller enabled) raises the hold request so the machine can grant the bus.
        /// </summary>
        /// <param name="channel">DMA channel (0-3).</param>
        /// <param name="state">True = request active, false = inactive.</param>
        public void SetDREQ(int channel, bool state)
        {
            if (channel < 0 || channel > 3)
                return;

            bool wasActive = _dreqState[channel];

            // A rising request is outside work: wake the chip first, so its clock runs again
            // from the next clock on (see ClocksUntilWork).
            if (state && !wasActive)
                _wake?.Invoke();

            _dreqState[channel] = state;

            if (state && !wasActive && !_channels[channel].Masked && !ControllerDisabled && !_holdRequest)
            {
                _holdRequest = true;
                OnHRQ?.Invoke(true);
            }
        }

        /// <summary>
        /// Set the CPU's hold-acknowledge. When the bus is granted the controller runs
        /// all pending transfers in priority order.
        /// </summary>
        /// <param name="state">True = bus granted to the DMA.</param>
        public void SetHLDA(bool state)
        {
            if (state)
                ExecutePendingTransfers();   // single mode = one byte per bus grant
        }

        /// <summary>
        /// One DMA service tick. A device that holds DREQ asserted at a level (e.g. the
        /// uPD765 throughout a sector) only gives the controller a single rising edge,
        /// yet single-mode DMA needs one bus grant per byte. The machine clocks the
        /// controller once per CPU cycle; here we re-raise the hold request whenever a
        /// channel still requests and the bus is free, so the next single-mode byte
        /// transfers. Block/demand mode drains in one grant and drops DREQ, so this is a
        /// no-op for them. Without this a single-mode floppy/HDD read stalls after one
        /// byte (the BIOS spins on the FDC).
        /// </summary>
        /// <param name="tick">Scheduler tick payload (unused).</param>
        public override void Clock(in SchedulerTick tick)
        {
            if (!_holdRequest && AnyServiceableRequest())
            {
                _holdRequest = true;
                OnHRQ?.Invoke(true);
            }
        }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz) => _wake = wake;

        /// <summary>
        /// How many of the chip's next clocks have nothing to do.
        /// </summary>
        /// <remarks>
        /// The clock only re-raises the hold request while an unmasked channel holds its request
        /// line. With no such channel the clock does nothing, and only two things can change
        /// that: a request line going up (SetDREQ) or a mask bit being cleared by one of the
        /// three mask writes. Both wake the chip before they change anything. A reset only sets
        /// masks and drops requests, so it never gives the chip work.
        /// </remarks>
        /// <returns>
        /// 0 while an unmasked channel is requesting; otherwise
        /// <see cref="IWakeableDevice.NoWorkUntilWoken"/>.
        /// </returns>
        public long ClocksUntilWork() => AnyServiceableRequest() ? 0 : IWakeableDevice.NoWorkUntilWoken;

        // True when a channel still asserts DREQ and is neither masked — i.e. a
        // single-mode transfer should continue granting the bus.
        private bool AnyServiceableRequest()
        {
            for (int i = 0; i < 4; i++)
            {
                if (_dreqState[i] && !_channels[i].Masked)
                    return true;
            }
            return false;
        }

        /// <summary>Inspect a channel's live state (debug / tests): current address, count, mask and terminal-count flag.</summary>
        /// <param name="channel">DMA channel (0-3).</param>
        /// <returns>A tuple of the channel's current address, count, mask state and terminal-count flag.</returns>
        public (ushort address, ushort count, bool masked, bool tc) GetChannelInfo(int channel)
        {
            if (channel < 0 || channel > 3)
                return (0, 0, true, false);
            DMAChannel c = _channels[channel];
            return (c.CurrentAddress, c.CurrentCount, c.Masked, c.TerminalCount);
        }

        /// <inheritdoc/>
        /// <remarks>Channel address/count reads toggle the byte-pointer flip-flop and the status read clears the TC flags, so reads have side effects.</remarks>
        public byte ReadPort(uint port) => ReadImpl(port, peek: false);

        /// <inheritdoc/>
        /// <remarks>Side-effect-free debug read — does not toggle the flip-flop or clear the TC flags.</remarks>
        public override byte PeekPort(uint port) => ReadImpl(port, peek: true);

        /// <inheritdoc/>
        /// <remarks>
        /// The ports lie two apart when address line 0 is not decoded.
        /// </remarks>
        public bool HasRegisterRegion(string? regionName)
        {
            if (regionName == PortsRegion) return _registerShift == 0;
            if (regionName == SpacedPortsRegion) return _registerShift == 1;
            return true;
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (registerIndex < 0x20)
            {
                DMAChannel ch = _channels[registerIndex >> 3];
                switch (registerIndex & 7)
                {
                    case (int)I8237InternalRegister.Ch0CurrentAddress: return ch.CurrentAddress;
                    case (int)I8237InternalRegister.Ch0CurrentCount: return ch.CurrentCount;
                    case (int)I8237InternalRegister.Ch0BaseAddress: return ch.BaseAddress;
                    case (int)I8237InternalRegister.Ch0BaseCount: return ch.BaseCount;
                    case (int)I8237InternalRegister.Ch0Mode: return ch.ModeRegister;
                    default: return 0;
                }
            }
            switch ((I8237InternalRegister)registerIndex)
            {
                case I8237InternalRegister.Command: return _commandRegister;
                case I8237InternalRegister.Status: return ReadStatusRegister(peek: true);
                case I8237InternalRegister.SoftwareRequest: return SoftwareRequests();
                case I8237InternalRegister.Mask: return ReadMaskRegister();
                case I8237InternalRegister.Temporary: return _temporaryRegister;
                case I8237InternalRegister.BytePointer: return _flipFlop ? (ushort)1 : (ushort)0;
                case I8237InternalRegister.RequestLines: return RequestLines();
                case I8237InternalRegister.HighestPriority: return (ushort)_priorityBase;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public void WritePort(uint port, byte value)
        {
            I8237Register r = (I8237Register)((port - _startPort) >> _registerShift);
            switch (r)
            {
                case I8237Register.Ch0Address: WriteChannelRegister(0, false, value); break;
                case I8237Register.Ch0Count: WriteChannelRegister(0, true, value); break;
                case I8237Register.Ch1Address: WriteChannelRegister(1, false, value); break;
                case I8237Register.Ch1Count: WriteChannelRegister(1, true, value); break;
                case I8237Register.Ch2Address: WriteChannelRegister(2, false, value); break;
                case I8237Register.Ch2Count: WriteChannelRegister(2, true, value); break;
                case I8237Register.Ch3Address: WriteChannelRegister(3, false, value); break;
                case I8237Register.Ch3Count: WriteChannelRegister(3, true, value); break;
                case I8237Register.StatusCommand: _commandRegister = value; break;
                case I8237Register.Request: WriteRequestRegister(value); break;
                case I8237Register.SingleMask: WriteSingleMaskRegister(value); break;
                case I8237Register.Mode: WriteModeRegister(value); break;
                case I8237Register.ClearFlipFlop: _flipFlop = false; break;
                case I8237Register.MasterClearTemp: Reset(); break;
                case I8237Register.ClearMask: ClearMaskRegister(); break;
                case I8237Register.AllMask: WriteAllMaskRegister(value); break;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _commandRegister = 0x00;
            _flipFlop = false;
            _temporaryRegister = 0;
            _priorityBase = 0;
            _holdRequest = false;
            _singleModeJustCompleted = false;

            for (int i = 0; i < 4; i++)
            {
                DMAChannel c = _channels[i];
                c.CurrentAddress = c.CurrentCount = c.BaseAddress = c.BaseCount = 0;
                c.ModeRegister = c.TransferMode = c.TransferType = 0;
                c.AddressDecrement = c.Autoinit = false;
                c.Masked = true;
                c.TerminalCount = false;
                c.Request = false;
                _dreqState[i] = false;
            }

            // POST compatibility: many emulators report channel-0 terminal count
            // immediately after reset (as if a DRAM-refresh cycle already finished)
            // and preserve it through the first status read so GLaBIOS's TC0 test passes.
            _channels[0].TerminalCount = true;
            _preserveTC0OnNextRead = true;
        }

        // ── Private — command-register flags ─────────────────────────────────────

        private bool ControllerDisabled => (_commandRegister & 0x04) != 0;

        // ── Private — register reads ─────────────────────────────────────────────

        private byte ReadImpl(uint port, bool peek)
        {
            I8237Register r = (I8237Register)((port - _startPort) >> _registerShift);
            switch (r)
            {
                case I8237Register.Ch0Address: return ReadChannelRegister(0, false, peek);
                case I8237Register.Ch0Count: return ReadChannelRegister(0, true, peek);
                case I8237Register.Ch1Address: return ReadChannelRegister(1, false, peek);
                case I8237Register.Ch1Count: return ReadChannelRegister(1, true, peek);
                case I8237Register.Ch2Address: return ReadChannelRegister(2, false, peek);
                case I8237Register.Ch2Count: return ReadChannelRegister(2, true, peek);
                case I8237Register.Ch3Address: return ReadChannelRegister(3, false, peek);
                case I8237Register.Ch3Count: return ReadChannelRegister(3, true, peek);
                case I8237Register.StatusCommand: return ReadStatusRegister(peek);
                case I8237Register.MasterClearTemp: return _temporaryRegister;
                case I8237Register.AllMask: return ReadMaskRegister();
                default: return 0xFF;
            }
        }

        private byte ReadChannelRegister(int channel, bool isCount, bool peek)
        {
            ushort source = isCount ? _channels[channel].CurrentCount : _channels[channel].CurrentAddress;
            byte value = !_flipFlop ? (byte)(source & 0xFF) : (byte)((source >> 8) & 0xFF);
            if (!peek)
                _flipFlop = !_flipFlop;
            return value;
        }

        private byte ReadStatusRegister(bool peek)
        {
            byte status = 0;
            for (int i = 0; i < 4; i++)
            {
                if (_channels[i].TerminalCount)
                    status |= (byte)(1 << i);
                if (_channels[i].Request)
                    status |= (byte)(1 << (i + 4));
            }

            if (!peek)
            {
                // Reading status clears all TC flags — except the POST-preserved TC0.
                bool tc0WasSet = _channels[0].TerminalCount;
                for (int i = 0; i < 4; i++)
                    _channels[i].TerminalCount = false;

                if (_preserveTC0OnNextRead && tc0WasSet)
                {
                    _channels[0].TerminalCount = true;
                    _preserveTC0OnNextRead = false;
                }
            }

            return status;
        }

        // One bit for each channel, for the chip tools.
        private byte SoftwareRequests()
        {
            byte bits = 0;
            for (int i = 0; i < 4; i++)
            {
                if (_channels[i].Request) bits |= (byte)(1 << i);
            }
            return bits;
        }

        private byte RequestLines()
        {
            byte bits = 0;
            for (int i = 0; i < 4; i++)
            {
                if (_dreqState[i]) bits |= (byte)(1 << i);
            }
            return bits;
        }

        private byte ReadMaskRegister()
        {
            byte mask = 0;
            for (int i = 0; i < 4; i++)
            {
                if (_channels[i].Masked)
                    mask |= (byte)(1 << i);
            }
            return mask;
        }

        // ── Private — register writes ────────────────────────────────────────────

        private void WriteChannelRegister(int channel, bool isCount, byte value)
        {
            if (isCount)
            {
                if (!_flipFlop)
                {
                    _channels[channel].CurrentCount = (ushort)((_channels[channel].CurrentCount & 0xFF00) | value);
                    _channels[channel].BaseCount = (ushort)((_channels[channel].BaseCount & 0xFF00) | value);
                }
                else
                {
                    _channels[channel].CurrentCount = (ushort)((_channels[channel].CurrentCount & 0x00FF) | (value << 8));
                    _channels[channel].BaseCount = (ushort)((_channels[channel].BaseCount & 0x00FF) | (value << 8));
                }
            }
            else
            {
                if (!_flipFlop)
                {
                    _channels[channel].CurrentAddress = (ushort)((_channels[channel].CurrentAddress & 0xFF00) | value);
                    _channels[channel].BaseAddress = (ushort)((_channels[channel].BaseAddress & 0xFF00) | value);
                }
                else
                {
                    _channels[channel].CurrentAddress = (ushort)((_channels[channel].CurrentAddress & 0x00FF) | (value << 8));
                    _channels[channel].BaseAddress = (ushort)((_channels[channel].BaseAddress & 0x00FF) | (value << 8));
                }
            }
            _flipFlop = !_flipFlop;
        }

        private void WriteRequestRegister(byte value)
        {
            int channel = value & 0x03;
            _channels[channel].Request = (value & 0x04) != 0;
        }

        private void WriteSingleMaskRegister(byte value)
        {
            int channel = value & 0x03;
            if ((value & 0x04) == 0)
                _wake?.Invoke();   // a mask cleared can give the chip work
            _channels[channel].Masked = (value & 0x04) != 0;
        }

        private void WriteAllMaskRegister(byte value)
        {
            if ((value & 0x0F) != 0x0F)
                _wake?.Invoke();   // a mask cleared can give the chip work
            for (int i = 0; i < 4; i++)
                _channels[i].Masked = (value & (1 << i)) != 0;
        }

        private void ClearMaskRegister()
        {
            _wake?.Invoke();   // every mask cleared can give the chip work
            for (int i = 0; i < 4; i++)
                _channels[i].Masked = false;
        }

        private void WriteModeRegister(byte value)
        {
            int channel = value & 0x03;
            _channels[channel].ModeRegister = value;
            _channels[channel].TransferType = (byte)((value >> 2) & 0x03);
            _channels[channel].Autoinit = (value & 0x10) != 0;
            _channels[channel].AddressDecrement = (value & 0x20) != 0;
            _channels[channel].TransferMode = (byte)((value >> 6) & 0x03);
        }

        // ── Private — transfer engine ────────────────────────────────────────────

        private void ExecutePendingTransfers()
        {
            for (int i = 0; i < 4; i++)
            {
                int channel = (i + _priorityBase) % 4;
                if (_channels[channel].Masked || !_dreqState[channel])
                    continue;

                ActiveChannel = channel;
                OnDACK?.Invoke(channel, false); // DACK active (low)

                switch (_channels[channel].TransferType)
                {
                    case 0x01: // I/O → memory (e.g. disk read)
                        byte rd = OnIORead?.Invoke(channel) ?? 0xFF;
                        OnMemoryWrite?.Invoke(_channels[channel].CurrentAddress, rd);
                        break;
                    case 0x02: // memory → I/O (e.g. disk write)
                        byte wr = OnMemoryRead?.Invoke(_channels[channel].CurrentAddress) ?? 0xFF;
                        OnIOWrite?.Invoke(channel, wr);
                        break;
                    // 0x00 verify and 0x03 invalid: no data movement.
                }

                if (_channels[channel].AddressDecrement)
                    _channels[channel].CurrentAddress--;
                else
                    _channels[channel].CurrentAddress++;

                _channels[channel].CurrentCount--;

                // Terminal count: the word counter wrapped past zero.
                if (_channels[channel].CurrentCount == 0xFFFF)
                {
                    _channels[channel].TerminalCount = true;
                    _channels[channel].Request = false;
                    OnEOP?.Invoke(channel);

                    if (_channels[channel].Autoinit)
                    {
                        _channels[channel].CurrentAddress = _channels[channel].BaseAddress;
                        _channels[channel].CurrentCount = _channels[channel].BaseCount;
                    }
                    else
                    {
                        _channels[channel].Masked = true;
                    }
                }

                OnDACK?.Invoke(channel, true); // DACK inactive (high)

                if (_channels[channel].TransferMode == 0x01) // single mode: one byte, release bus
                {
                    _singleModeJustCompleted = true;
                    // Keep the floppy (ch2) from being starved by continuous refresh (ch0).
                    if (channel == 0 && _dreqState[2] && !_channels[2].Masked)
                        _priorityBase = 2;
                    else if (channel == 2)
                        _priorityBase = 0;
                    break;
                }

                if (_channels[channel].TransferMode == 0x00 && !_dreqState[channel]) // demand: until DREQ drops
                    break;
                // block mode: keep looping until terminal count.
            }

            ActiveChannel = -1;

            bool anyPending = false;
            for (int i = 0; i < 4; i++)
            {
                if (_dreqState[i] && !_channels[i].Masked)
                {
                    anyPending = true;
                    break;
                }
            }

            if (_singleModeJustCompleted || (!anyPending && _holdRequest))
            {
                _holdRequest = false;
                _singleModeJustCompleted = false;
                OnHRQ?.Invoke(false);
            }
        }
    }
}
