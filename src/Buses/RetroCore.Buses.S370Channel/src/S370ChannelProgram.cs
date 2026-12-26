//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.S370;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// One running channel program for one device: the subchannel state (key, current CCW,
    /// address, count, flags, indirect-data-address list) and the data path the device moves
    /// bytes through (GA22-7000-4 pages 211-217).
    /// </summary>
    internal sealed class S370ChannelProgram : IS370DataPath
    {
        /// <summary>Main storage.</summary>
        private readonly ISystemBus _bus;

        /// <summary>The CPU (storage size and keys).</summary>
        private readonly S370Cpu _cpu;

        /// <summary>True when the current CCW has the IDA flag (page 216).</summary>
        private bool _ida;

        /// <summary>Location of the IDAW now in control of the transfer.</summary>
        private uint _idawAddress;

        /// <summary>
        /// True when the IDAW in control has reached its 2K block boundary; the next byte needs
        /// the next IDAW (fetched only then: page 217, "Errors detected in prefetched IDAWs are
        /// not indicated until the IDAW takes control of the data transfer").
        /// </summary>
        private bool _needIdaw;

        /// <summary>Why the next CCW is loaded (first, command chain, data chain), for its log line.</summary>
        private string _loadReason = "first";

        /// <summary>Size of the storage block one IDAW covers (page 216: 2,048 bytes).</summary>
        private const uint IdaBlockMask = 0x7FF;

        /// <summary>The device address this subchannel belongs to, for log lines.</summary>
        private readonly ushort _device;

        /// <summary>Build for one storage.</summary>
        /// <param name="bus">The bus.</param>
        /// <param name="cpu">The CPU.</param>
        /// <param name="device">The device address the subchannel belongs to (used in log lines only).</param>
        public S370ChannelProgram(ISystemBus bus, S370Cpu cpu, ushort device)
        {
            _bus = bus;
            _cpu = cpu;
            _device = device;
        }

        /// <summary>Gets the CAW key used for every storage access.</summary>
        public int Key { get; private set; }

        /// <summary>Gets the address of the CCW now in control.</summary>
        public uint CcwAddress { get; private set; }

        /// <summary>Gets the current data address.</summary>
        public uint Address { get; private set; }

        /// <summary>Gets the residual count of the current CCW.</summary>
        public ushort Count { get; private set; }

        /// <summary>Gets the flags of the current CCW.</summary>
        public byte Flags { get; private set; }

        /// <summary>Gets a value indicating whether the operation is read backward.</summary>
        public bool Backward { get; private set; }

        /// <summary>Gets the command code of the operation; a data-chained CCW does not change it.</summary>
        public byte Command { get; private set; }

        /// <summary>Gets the channel status gathered (program check, protection check).</summary>
        public S370ChannelStatus Status { get; private set; }

        /// <summary>Gets a value indicating whether the device asked for more than the area held.</summary>
        public bool Overrun { get; private set; }

        /// <summary>
        /// Gets or sets a value indicating whether a CCW with the PCI flag has taken control since
        /// the subsystem last looked (pages 215-216). The subsystem turns it into an interruption
        /// condition and clears it.
        /// </summary>
        public bool PciRequested { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether the channel answers the device's next request
        /// or offer of a byte with the signal to end (HALT DEVICE to a working subchannel while
        /// the channel is in burst mode with another device, GA22-7000-7 page 12-20).
        /// </summary>
        public bool StopTransfer { get; set; }

        /// <summary>
        /// Gets a value indicating whether this is the IPL chain: "any PCI flags specified by the
        /// program in the CCWs used for the IPL sequence are ignored" (GA22-7000-4 pages 54-55).
        /// </summary>
        public bool InitialProgramLoad { get; private set; }

        /// <summary>
        /// Start with a CAW key and the first (already checked) CCW. With IDA, the first IDAW is
        /// fetched and checked now: page 196 items 9-12 are START I/O-time errors.
        /// </summary>
        /// <param name="key">The CAW key.</param>
        /// <param name="ccwAddress">The CCW address.</param>
        /// <param name="ccw">The CCW.</param>
        /// <param name="initialProgramLoad">True for the IPL chain: PCI flags are ignored.</param>
        /// <returns>False with program or protection check in <see cref="Status"/> on an IDAW error.</returns>
        public bool Begin(int key, uint ccwAddress, in S370Ccw ccw, bool initialProgramLoad)
        {
            Key = key;
            Status = S370ChannelStatus.None;
            PciRequested = false;
            StopTransfer = false;
            InitialProgramLoad = initialProgramLoad;
            _loadReason = initialProgramLoad && ccwAddress == 0 ? "IPL implied" : "first";
            Command = ccw.Command;
            Load(ccwAddress, ccw);
            return !_ida || LoadFirstIdaw(ccw.DataAddress);
        }

        /// <summary>
        /// Take a new CCW for command chaining. Returns false (with program check set) when the
        /// CCW is not usable: page 212 invalid code, page 211 reserved bits, count zero, or an
        /// error in its first IDAW.
        /// </summary>
        /// <param name="ccwAddress">Where the next CCW is.</param>
        /// <param name="ccw">The CCW to run, after any TIC.</param>
        /// <returns>True when a CCW is ready.</returns>
        public bool FetchForCommand(uint ccwAddress, out S370Ccw ccw)
        {
            if (!Fetch(ccwAddress, out ccw, out uint at)) return false;
            if ((ccw.Command & 0x0F) == 0 || ccw.Count == 0 || ccw.Has(S370Ccw.ReservedFlags))
            {
                Status |= S370ChannelStatus.ProgramCheck;
                CcwAddress = at;
                return false;
            }

            _loadReason = "command chain";
            Command = ccw.Command;
            Load(at, ccw);
            return !_ida || LoadFirstIdaw(ccw.DataAddress);
        }

        /// <inheritdoc/>
        public bool TryTakeByte(out byte value)
        {
            value = 0;
            if (!NextAddress(store: false, out uint at)) return false;
            value = _bus.ReadMemory(at);
            return true;
        }

        /// <inheritdoc/>
        public bool TryPutByte(byte value)
        {
            if (!NextAddress(store: true, out uint at)) return false;
            if (at != uint.MaxValue) _bus.WriteMemory(at, value);
            return true;
        }

        /// <summary>
        /// Advance one byte: data chain when the count is gone, take the next IDAW at a 2K
        /// boundary, check the address and the key, step the address.
        /// <paramref name="at"/> is uint.MaxValue for a skipped input byte.
        /// </summary>
        /// <param name="store">True for input (a store into storage).</param>
        /// <param name="at">The storage address for this byte.</param>
        /// <returns>False when the transfer must stop.</returns>
        private bool NextAddress(bool store, out uint at)
        {
            at = 0;
            if (Status != S370ChannelStatus.None || StopTransfer) return false;
            if (Count == 0)
            {
                // Data chaining (page 213): the new CCW gives a new area; its command code is
                // ignored unless it is a TIC.
                if ((Flags & S370Ccw.ChainData) == 0)
                {
                    Overrun = true;
                    return false;
                }

                if (!Fetch(CcwAddress + 8, out S370Ccw next, out uint nextAt)) return false;
                if (next.Count == 0 || next.Has(S370Ccw.ReservedFlags))
                {
                    Status |= S370ChannelStatus.ProgramCheck;
                    CcwAddress = nextAt;
                    return false;
                }

                bool backward = Backward;
                _loadReason = "data chain";
                Load(nextAt, next);
                Backward = backward;

                // The new CCW's first IDAW takes control now (page 216).
                if (_ida && !LoadFirstIdaw(next.DataAddress)) return false;
            }

            bool skip = store && (Flags & S370Ccw.Skip) != 0;
            if (skip)
            {
                // Skip (page 215): count kept, nothing stored, no address checks.
                // Across an IDAW boundary as well: no further IDAW is fetched or checked.
                // GA22-7000-7 page 12-39: "Skipping causes the suppression of storage references
                // during an I/O operation", and an IDAW fetch is one. The reference behaviour
                // agrees: with the skip flag on, the indirect list is not followed. (GA22-7000-4
                // pages 215-217 and GA22-7000-6 page 12-33 say only that the data address is not
                // checked.)
                at = uint.MaxValue;
            }
            else
            {
                if (_ida && _needIdaw && !LoadNextIdaw()) return false;
                uint a = Address;
                if (a >= _cpu.StorageSize)
                {
                    Status |= S370ChannelStatus.ProgramCheck;
                    return false;
                }

                if (!_cpu.StorageKeys.Check(a, 1, Key, store))
                {
                    Status |= S370ChannelStatus.ProtectionCheck;
                    return false;
                }

                _cpu.StorageKeys.Record(a, store);

                // The interval timer at location 80 is brought up to date before a byte of it is
                // read or stored: a waiting CPU leaves its updates until something needs the word.
                _cpu.IntervalTimerWordUse(a, 1);
                at = a;
            }

            // Page 216: an IDAW moves data up (or, read backward, down) to its 2,048-byte block
            // boundary; the byte after that belongs to the next IDAW.
            if (_ida) _needIdaw = Backward ? (Address & IdaBlockMask) == 0 : (Address & IdaBlockMask) == IdaBlockMask;
            Address = Backward ? (Address - 1) & 0x00FFFFFFu : (Address + 1) & 0x00FFFFFFu;
            Count--;
            return true;
        }

        /// <summary>
        /// Take the IDAW a CCW with the IDA flag points at. Page 234: its address must be on a
        /// word boundary (program check), inside storage (program check), fetchable with the
        /// key (protection check, page 234), and its bits 0-7 zero (program check). The first
        /// IDAW may name any location (page 216).
        /// </summary>
        /// <param name="idawAddress">Bits 8-31 of the CCW.</param>
        /// <returns>False with the status set on an error.</returns>
        private bool LoadFirstIdaw(uint idawAddress)
        {
            if ((idawAddress & 3) != 0)
            {
                Status |= S370ChannelStatus.ProgramCheck;
                return false;
            }

            if (!ReadIdaw(idawAddress, out uint word)) return false;
            _idawAddress = idawAddress;
            Address = word;
            _needIdaw = false;
            return true;
        }

        /// <summary>
        /// Take the next IDAW in the list. Page 217: it must name the first byte of a 2K block
        /// (bits 21-31 zero) or, read backward, the last (bits 21-31 ones); otherwise program
        /// check.
        /// </summary>
        /// <returns>False with the status set on an error.</returns>
        private bool LoadNextIdaw()
        {
            uint at = (_idawAddress + 4) & 0x00FFFFFFu;
            if (!ReadIdaw(at, out uint word)) return false;
            uint want = Backward ? IdaBlockMask : 0;
            if ((word & IdaBlockMask) != want)
            {
                Status |= S370ChannelStatus.ProgramCheck;
                return false;
            }

            _idawAddress = at;
            Address = word;
            _needIdaw = false;
            return true;
        }

        /// <summary>
        /// Fetch one IDAW with the checks of page 234 ("Invalid IDAW Address", "Invalid IDAW
        /// Specification" bits 0-7) and protection (page 234: protection applies to IDAWs).
        /// </summary>
        /// <param name="at">Its location (word aligned).</param>
        /// <param name="address">Bits 8-31: the data address.</param>
        /// <returns>False with the status set on an error.</returns>
        private bool ReadIdaw(uint at, out uint address)
        {
            address = 0;
            if (at + 4 > _cpu.StorageSize)
            {
                Status |= S370ChannelStatus.ProgramCheck;
                return false;
            }

            if (!_cpu.StorageKeys.Check(at, 4, Key, false))
            {
                Status |= S370ChannelStatus.ProtectionCheck;
                return false;
            }

            _cpu.IntervalTimerWordUse(at, 4);
            uint word = _bus.ReadMemory32(at);
            if ((word & 0xFF000000u) != 0)
            {
                Status |= S370ChannelStatus.ProgramCheck;
                return false;
            }

            address = word;
            return true;
        }

        /// <summary>
        /// Fetch a CCW, following one TIC (page 213: a TIC may not follow a TIC). Program check
        /// for an address outside storage, protection check for a fetch-protected CCW.
        /// </summary>
        /// <param name="address">The CCW address.</param>
        /// <param name="ccw">The CCW.</param>
        /// <param name="at">Where it was found.</param>
        /// <returns>False with the status set on an error.</returns>
        private bool Fetch(uint address, out S370Ccw ccw, out uint at)
        {
            ccw = default;
            at = address & 0x00FFFFFFu;
            for (int hops = 0; hops < 2; hops++)
            {
                if ((at & 7) != 0 || at + 8 > _cpu.StorageSize)
                {
                    Status |= S370ChannelStatus.ProgramCheck;
                    return false;
                }

                if (!_cpu.StorageKeys.Check(at, 8, Key, false))
                {
                    Status |= S370ChannelStatus.ProtectionCheck;
                    return false;
                }

                _cpu.IntervalTimerWordUse(at, 8);
                ccw = new S370Ccw(((ulong)_bus.ReadMemory32(at) << 32) | _bus.ReadMemory32(at + 4));
                if (!ccw.IsTransferInChannel) return true;
                if (S370Log.IsOn(S370LogCategory.Channel))
                {
                    S370Log.Write(S370LogCategory.Channel, "dev " + S370ChannelLog.Device(_device) + " CCW at " + at.ToString("X6", System.Globalization.CultureInfo.InvariantCulture)
                        + ": TIC to " + ccw.DataAddress.ToString("X6", System.Globalization.CultureInfo.InvariantCulture));
                }

                if (hops == 1)
                {
                    Status |= S370ChannelStatus.ProgramCheck;
                    return false;
                }

                at = ccw.DataAddress;
            }

            return true;
        }

        /// <summary>
        /// Make a CCW the one in control. A PCI flag is noted for the subsystem: page 233, "The
        /// program-controlled interruption condition is generated when the channel fetches a
        /// CCW with the PCI flag on"; a TIC never gets here (its PCI flag is ignored, page 216).
        /// In the IPL chain every PCI flag is ignored (pages 54-55).
        /// </summary>
        /// <param name="at">Its address.</param>
        /// <param name="ccw">The CCW.</param>
        private void Load(uint at, in S370Ccw ccw)
        {
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, "dev " + S370ChannelLog.Device(_device) + " CCW at " + at.ToString("X6", System.Globalization.CultureInfo.InvariantCulture)
                    + " (" + _loadReason + "): cmd " + ccw.Command.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)
                    + " data " + ccw.DataAddress.ToString("X6", System.Globalization.CultureInfo.InvariantCulture)
                    + " flags " + ccw.Flags.ToString("X2", System.Globalization.CultureInfo.InvariantCulture) + " " + S370ChannelLog.Flags(ccw.Flags)
                    + " count " + ccw.Count.ToString("X4", System.Globalization.CultureInfo.InvariantCulture) + " key " + Key.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (ccw.Has(S370Ccw.ProgramControlledInterruption) && !InitialProgramLoad) PciRequested = true;
            CcwAddress = at;
            Address = ccw.DataAddress;
            Count = ccw.Count;
            Flags = ccw.Flags;
            Backward = (ccw.Command & 0x0F) == 0x0C;
            Overrun = false;
            _ida = ccw.Has(S370Ccw.IndirectData);
            _needIdaw = false;
        }
    }
}
