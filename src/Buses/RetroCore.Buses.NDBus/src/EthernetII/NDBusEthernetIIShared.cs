//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Chips.Amd;
using RetroCore.Buses.NDBus.Network;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // ---------------------------------------------------------------------------------------------
    // ND Ethernet II controller (PCB 3094 / ND-110063) - SHARED BUS BASE
    //
    // This base carries ONLY the ND-100 bus-facing boilerplate that is identical whether the card's
    // "brain" is the real MC68000 + ENCOS firmware (NDBusEthernetII, the byte-accurate oracle) or a
    // native high-level-emulation reimplementation (NDBusEthernetIIHle, the nd100x C-port target).
    //
    // Nothing firmware-specific lives here: no Cpu68K, no NDEthernetMemory, no MFP. The brain is a
    // subclass that owns the Am7990 LANCE and reacts to the host doorbells / drives SCIP via the
    // protected seam below.
    //
    // ARCHITECTURE NOTE (2026-07-25): the existing 68K controller (NDBusEthernetII) does NOT derive
    // from this base yet - it is delicate + TPE-ETHERNET-TWO validated and must not be disturbed
    // without a TPE run (which cannot be run headless). So this base is used ONLY by the HLE for
    // now; the 68K controller is migrated onto it LATER as one small TPE-gated change. Until then a
    // little of this plumbing lives in both places - an accepted, temporary state.
    //
    // The status/control register semantics (SCIP RFT flip-flop, IDENT clear, reset edges) are the
    // hard-won result of the ENNS0 startup-race + TPE debugging; the comments carry the schematic
    // references (M2-M7, A1/A9, ND-12.055.1) so the behavior survives the refactor. DO NOT prune.
    // ---------------------------------------------------------------------------------------------
    public abstract class NDBusEthernetIIShared : NDBusDeviceBase, IDisposable
    {
        // ND-100-visible registers. The card mirrors STATUS at base+0/+2 and CONTROL at base+1/+3,
        // so the low two address bits select one of these four ordinals (ND-12.055.1 pages 44-45).
        protected enum Register
        {
            ReadDataRegister = 0,
            WriteDataBuffer = 1,
            ReadStatusRegister = 2,
            WriteControlWord = 3
        }

        // 512 KB (256 KWord) of card DRAM, mapped into the ND-100 physical address space at the page
        // window below. The host writes its command/mailbox structures here; the brain reads them.
        // The window is DERIVED FROM THE THUMBWHEEL, per the 7J/9J bank table in NDBusEthernetII.cs:
        // each card owns its own 512 KB bank, bank number steps by 4 per card, physical page steps
        // by 0x100, and page = bank * 0x40 with 2 KB pages. Thumbwheel 0 -> bank 16 -> page 0x400 ->
        // 0x0020_0000, identical to the value this was previously hardcoded to, so single-card
        // configurations are unchanged. MUST stay in step with the 68K controller so a boot image
        // that talks to either card sees DRAM at the same place for a given thumbwheel.
        //
        // These were `const`, which is exactly what made two cards impossible: every instance shared
        // one window and the second card was unreachable from the ND-100.
        protected readonly uint PhysicalPageStart;
        protected const uint PhysicalRamSize = 512 * 1024;

        private readonly EthIIMailboxLoggingRam _deviceRam;
        private bool _disposed;

        /// <summary>The card's 512 KB DRAM. Host (ND-100) writes land here through the bank window;
        /// the brain reads the same backing store to pick up commands. Access words big-endian
        /// (the ND-100 and the card are both big-endian) via <see cref="ReadDramWord"/>.</summary>
        protected RAM DeviceRam => _deviceRam;

        protected NDBusEthernetIIShared(byte thumbwheel, string name, byte maxunits = 1)
            : base(name, maxunits)
        {
            // Thumbwheel selects the device address / IDENT code (interrupt level is always 12).
            // Same table as the 68K controller so either card can sit at the same thumbwheel slot.
            switch (thumbwheel)
            {
                case 0:
                    base.NDBusAddressBase = Numeric.ParseIntValue("140360"); // 140360-140363
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140034");
                    break;
                case 1:
                    base.NDBusAddressBase = Numeric.ParseIntValue("140364"); // 140364-140367
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140035");
                    break;
                case 2:
                    base.NDBusAddressBase = Numeric.ParseIntValue("140370"); // 140370-140373
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140036");
                    break;
                case 3:
                    base.NDBusAddressBase = Numeric.ParseIntValue("140374"); // 140374-140377
                    base.IdentCode = (ushort)Numeric.ParseIntValue("140037");
                    break;
                default:
                    throw new Exception($"Unexpected thumbwheel code {thumbwheel} in {MemoryName}");
            }

            base.NDBusAddressLength = 4;
            base.InterruptLevel = 12; // Input channel interrupt = 12

            // Bank 16 + 4 per card; page = bank * 0x40; 2 KB pages. See the table in NDBusEthernetII.cs.
            memoryBank = (ushort)(16 + 4 * thumbwheel);
            PhysicalPageStart = (uint)memoryBank * 0x40 * 2048;

            // Mailbox-logging RAM: logs ND-100-side reads/writes to the low mailbox window
            // (0x400-0x4ff) at Device log level so the ENNS0-POSU startup handshake (does the host poll
            // the 0x404 signature? does it clear it?) is visible. Functionally identical to a plain RAM;
            // the card never READS 0x404 itself, so [ETHHLE-MBX] R 0x0404 lines are the host's poll. The
            // MemoryType tag matches the 68K card so the ND-100 memory system maps it identically.
            _deviceRam = new EthIIMailboxLoggingRam(PhysicalPageStart, PhysicalRamSize, $"ETHHLE_RAM{thumbwheel}");
            _deviceRam.MemoryType = 0x10; // KMPIOC - PIOC/Ethernet memory

            base.EnableInterruptLogging = true;
            base.DeviceRAM = _deviceRam;
            base.SetMemoryName($"Ethernet II HLE 3094 {Numeric.Num2Str(thumbwheel + 1, trim: true)}");
        }

        // ===========================================================================================
        // Brain seam - the subclass supplies the LANCE and reacts to host doorbells / reset edges.
        // ===========================================================================================

        /// <summary>The card's Am7990 LANCE. The brain constructs it (with SwapByteLanes=true for the
        /// big-endian card) and exposes it here so AttachNetwork + the TX/RX counters can reach it.</summary>
        public abstract Am7990Lance Lance { get; }

        /// <summary>Called once per ND-100 clock tick (after base timer draining). The brain clocks
        /// its LANCE, polls the RX queue, applies the receive gates and services host commands here.</summary>
        protected abstract void OnClock();

        /// <summary>Master Clear / controller reset - the brain must drop all card-side state.</summary>
        protected virtual void OnCardReset() { }

        /// <summary>Control-word bit 4 rising edge (0-&gt;1): the host is holding the card in reset.</summary>
        protected virtual void OnResetEnter() { }

        /// <summary>Control-word bit 4 falling edge (1-&gt;0): the card is released from reset and should
        /// start. (On the 68K this is where the CPU reads its vectors; the HLE brain boots its logic.)</summary>
        protected virtual void OnResetExit() { }

        /// <summary>Control-word bit 2 strobe (ND Interrupt): the host rang the firmware doorbell.
        /// This is the primary "process the comm-block command" trigger for the HLE brain.</summary>
        protected virtual void OnNdInterruptStrobe() { }

        /// <summary>Control-word bit 3 (Start OPCOM): the secondary host-&gt;card doorbell.</summary>
        protected virtual void OnStartOpcom() { }

        /// <summary>Halt/run state changed. running == (!halt &amp;&amp; !reset).</summary>
        protected virtual void OnRunStateChanged(bool running) { }

        // ===========================================================================================
        // Big-endian DRAM word helpers (host and card are both big-endian: hi byte at the lower
        // address). Offsets are 68K DRAM offsets into the 512 KB (e.g. 0x188C6), added to the page
        // window base to reach the physical backing store.
        // ===========================================================================================

        /// <summary>Test/debug accessor: reads a 16-bit big-endian word at 68K DRAM
        /// <paramref name="offset"/> (e.g. the firmware-alive signature 0x404 or STARTED 0x4c0).</summary>
        public ushort DebugPeekDramWord(uint offset) => ReadDramWord(offset);

        /// <summary>Test/debug accessor: writes a 16-bit big-endian word at 68K DRAM
        /// <paramref name="offset"/> (e.g. to stage a host command word before ringing the doorbell).</summary>
        public void DebugPokeDramWord(uint offset, ushort value) => WriteDramWord(offset, value);

        /// <summary>True once the ND-100 has this device's SCIP interrupt line asserted on level 12.</summary>
        public bool DebugInterruptAsserted => InterruptBits.BIT(InterruptLevel);

        /// <summary>Test/debug accessor: reads a 32-bit big-endian long at 68K DRAM offset.</summary>
        public uint DebugPeekDramLong(uint offset) => ReadDramLong(offset);

        /// <summary>Test/debug accessor: writes a 32-bit big-endian long at 68K DRAM offset (e.g. a
        /// command-ring node pointer or descriptor.base).</summary>
        public void DebugPokeDramLong(uint offset, uint value) => WriteDramLong(offset, value);

        /// <summary>Test/debug accessor: writes raw bytes into DRAM (e.g. a frame into a command
        /// node's buffer before ringing the doorbell).</summary>
        public void DebugPokeDramBytes(uint offset, byte[] data) => WriteDramBytes(offset, data, data.Length);

        /// <summary>Test/debug accessor: reads raw bytes from DRAM.</summary>
        public byte[] DebugPeekDramBytes(uint offset, int length) => ReadDramBytes(offset, length);

        /// <summary>Reads a 16-bit big-endian word at 68K DRAM <paramref name="offset"/>.</summary>
        protected ushort ReadDramWord(uint offset)
        {
            uint pa = PhysicalPageStart + offset;
            bool prev = _deviceRam.SuppressCardSide;
            _deviceRam.SuppressCardSide = true; // this is a CARD-side access - keep it out of the [ETHHLE-MBX] driver trace
            try { return (ushort)((_deviceRam.Read(pa) << 8) | _deviceRam.Read(pa + 1)); }
            finally { _deviceRam.SuppressCardSide = prev; }
        }

        /// <summary>Writes a 16-bit big-endian word at 68K DRAM <paramref name="offset"/>.</summary>
        protected void WriteDramWord(uint offset, ushort value)
        {
            uint pa = PhysicalPageStart + offset;
            bool prev = _deviceRam.SuppressCardSide;
            _deviceRam.SuppressCardSide = true;
            try
            {
                _deviceRam.Write(pa, (byte)(value >> 8));
                _deviceRam.Write(pa + 1, (byte)value);
            }
            finally { _deviceRam.SuppressCardSide = prev; }
        }

        /// <summary>Reads a 32-bit big-endian long at 68K DRAM <paramref name="offset"/>.</summary>
        protected uint ReadDramLong(uint offset)
        {
            return (uint)((ReadDramWord(offset) << 16) | ReadDramWord(offset + 2));
        }

        /// <summary>Writes a 32-bit big-endian long at 68K DRAM <paramref name="offset"/>.</summary>
        protected void WriteDramLong(uint offset, uint value)
        {
            WriteDramWord(offset, (ushort)(value >> 16));
            WriteDramWord(offset + 2, (ushort)value);
        }

        /// <summary>Reads <paramref name="length"/> raw bytes from DRAM starting at
        /// 68K <paramref name="offset"/> into a fresh array (for handing a frame to the LANCE).</summary>
        protected byte[] ReadDramBytes(uint offset, int length)
        {
            byte[] buf = new byte[length];
            uint pa = PhysicalPageStart + offset;
            bool prev = _deviceRam.SuppressCardSide;
            _deviceRam.SuppressCardSide = true;
            try
            {
                for (int i = 0; i < length; i++)
                    buf[i] = _deviceRam.Read(pa + (uint)i);
            }
            finally { _deviceRam.SuppressCardSide = prev; }
            return buf;
        }

        /// <summary>Writes <paramref name="length"/> raw bytes into DRAM at 68K <paramref name="offset"/>
        /// (for delivering a received frame into a host buffer).</summary>
        protected void WriteDramBytes(uint offset, byte[] data, int length)
        {
            uint pa = PhysicalPageStart + offset;
            bool prev = _deviceRam.SuppressCardSide;
            _deviceRam.SuppressCardSide = true;
            try
            {
                for (int i = 0; i < length; i++)
                    _deviceRam.Write(pa + (uint)i, data[i]);
            }
            finally { _deviceRam.SuppressCardSide = prev; }
        }

        // ===========================================================================================
        // SCIP doorbell (card -> ND-100 interrupt on level 12)
        // ===========================================================================================

        // Control Register state
        protected bool interruptEnabled = false;

        /// <summary>
        /// Latched SCIP interrupt (the RFT flip-flop on the real card). Set when the brain rings the
        /// ND-100 doorbell while interrupts are momentarily disabled; consumed (delivered) when the
        /// host next enables interrupts, and cleared ONLY by IDENT and by controller reset / Master
        /// Clear - NOT by an ordinary control-word write (schematic M7: RFT is cleared via CLINT0).
        /// This closed the ENNS0 startup race (the firmware ready-doorbell fires ~5 ms before the
        /// SINTRAN PIOC driver enables interrupts; dropping it left the driver waiting forever).
        /// </summary>
        protected bool scipPending = false;

        // ND-100 -> card control-word doorbell levels, with previous-state copies for edge detection.
        protected bool ND_interrupt = false;
        protected bool previousND_interrupt = false;
        protected bool startOpcom = false;
        protected bool previousStartOpcom = false;
        protected bool reset = true;   // start held in reset like real hardware
        protected bool previousReset = true;
        protected bool halt = true;    // start halted like real hardware
        protected bool powerLow = false;
        protected bool previousPowerLow = false;
        protected bool disableCheckBit = false;

        // Status Register bank selector (bits 15-8). Constant 16 here; the ND-100 memory system uses
        // it to window the 512 KB DRAM.
        protected ushort memoryBank;

        // Coalesce the decoded STATUS/CONTROL trace so a polling driver does not flood the log.
        private int _lastStatusLogged = -1;
        private int _lastControlLogged = -1;

        /// <summary>
        /// Rings the ND-100 interrupt (SCIP / status bit 2 = INT12) from the brain - call this when a
        /// received frame has been delivered to a host buffer, or a host command has completed. The
        /// RFT latch semantics (pending across a disabled window) are handled here.
        /// </summary>
        protected void RaiseNdInterrupt()
        {
            // Latched flip-flop: a SCIP raised while the enable bit is off must stay PENDING and be
            // driven onto the bus the moment the host sets the enable bit (ENNS0 startup race).
            scipPending = true;

            if (interruptEnabled)
            {
                SetInterruptBit(true);
                Logger.Log($"SCIP interrupt from EthII-HLE to ND-100 (InterruptBits=0x{InterruptBits:X4}, Level={InterruptLevel})", Logger.LogLevel.Device);
            }
            else
            {
                Logger.Log("SCIP interrupt latched (pending) - interruptEnabled=false, will assert on enable", Logger.LogLevel.Device);
            }
        }

        // ===========================================================================================
        // NDBusDeviceBase contract
        // ===========================================================================================

        public override void Clock()
        {
            base.Clock();
            OnClock();

            // Host network: queued received frames go to the LANCE here, on the emulation thread.
            _hostLink?.Clock();
        }

        public override void Reset()
        {
            interruptEnabled = false;
            ND_interrupt = false;
            startOpcom = false;
            powerLow = false;
            disableCheckBit = false;
            scipPending = false; // Master Clear drops the latched SCIP interrupt
            reset = true;
            halt = true;

            OnCardReset();
            Logger.Log("Ethernet II HLE controller reset", Logger.LogLevel.Device);
        }

        public override ushort Read(int address)
        {
            Register r = (Register)address;
            ushort value = 0;

            switch (r)
            {
                // The data register read falls through to the status register (the 68K card behaves
                // the same - SINTRAN reads either offset while probing).
                case Register.ReadDataRegister:
                case Register.ReadStatusRegister:
                    value = (ushort)(value | (memoryBank << 8)); // bits 15-8 = bank number
                    // bit 6 = "memory is 512 KB" - always zero on this card

                    if (halt)
                        value |= 1 << 5; // bit 5 = Halt

                    if (reset)
                        value |= 1 << 4; // bit 4 = Reset active

                    // bit 2 = interrupt set for ND-100 on level 12. Deliberately NOT OR-ing in
                    // scipPending here (exposing the pending latch in bit 2 regressed TPE tests on
                    // the 68K card; real-HW latch visibility in bit 2 is unverified).
                    if (InterruptBits.BIT(InterruptLevel))
                        value |= 1 << 2;

                    if (interruptEnabled)
                        value |= 1 << 0; // bit 0 = interrupt enabled onto ND-100 bus

                    if (value != _lastStatusLogged && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    {
                        Logger.Log($"[ETHHLE-STATUS] bank={memoryBank} halt={halt} reset={reset} int12={(value & (1 << 2)) != 0} inten={interruptEnabled} (0x{value:X4})", Logger.LogLevel.Device);
                        _lastStatusLogged = value;
                    }
                    break;
            }
            return value;
        }

        public override void Write(int address, ushort value)
        {
            Register r = (Register)address;

            switch (r)
            {
                // Data-buffer write falls through to the control word (same as the 68K card).
                case Register.WriteDataBuffer:
                case Register.WriteControlWord:
                    // Control word bit layout (ND-12.055.1):
                    //   bit 0: Enable SCIP interrupt onto ND-100 bus (RIE)
                    //   bit 2: ND Interrupt  (host -> card doorbell strobe)
                    //   bit 3: Start OPCOM   (host -> card doorbell)
                    //   bit 4: Reset
                    //   bit 5: Halt
                    //   bit 6: Power low (PLOWE enable)
                    //   bit 8: Disable check bit
                    if (value != _lastControlLogged && (int)Logger.LogLevel.Device >= (int)Logger.GetLogLevel())
                    {
                        Logger.Log($"[ETHHLE-CONTROL] 0x{value:X4} inten={(value & 1) != 0} ndint={(value & 4) != 0} opcom={(value & 8) != 0} reset={(value & 0x10) != 0} halt={(value & 0x20) != 0}", Logger.LogLevel.Device);
                        _lastControlLogged = value;
                    }

                    interruptEnabled = (value & (1 << 0)) != 0;

                    previousND_interrupt = ND_interrupt;
                    previousStartOpcom = startOpcom;
                    previousReset = reset;
                    previousPowerLow = powerLow;
                    bool previousHalt = halt;

                    ND_interrupt = (value & (1 << 2)) != 0;
                    startOpcom = (value & (1 << 3)) != 0;
                    reset = (value & (1 << 4)) != 0;
                    halt = (value & (1 << 5)) != 0;
                    powerLow = (value & (1 << 6)) != 0;
                    disableCheckBit = (value & (1 << 8)) != 0;

                    // RFT flip-flop (schematic M7): a control-word write does NOT clear the latched
                    // SCIP - only IDENT / Master Clear do. Enabling RIE with RFT latched asserts
                    // INT12; disabling RIE deasserts the line but RETAINS the latch for a later enable.
                    if (scipPending)
                    {
                        if (interruptEnabled)
                        {
                            if (!InterruptBits.BIT(InterruptLevel))
                            {
                                SetInterruptBit(true);
                                Logger.Log($"Pending SCIP interrupt delivered on interrupt enable (Level={InterruptLevel})", Logger.LogLevel.Device);
                            }
                        }
                        else
                        {
                            if (InterruptBits.BIT(InterruptLevel))
                                SetInterruptBit(false);
                            // scipPending intentionally RETAINED (RFT persists across control writes).
                        }
                    }

                    // Reset edges
                    if (reset && !previousReset)
                    {
                        // Rising edge: entering reset. Master Clear drops the latched SCIP doorbell.
                        scipPending = false;
                        OnResetEnter();
                        Logger.Log("EthII-HLE entering reset state", Logger.LogLevel.Device);
                    }
                    else if (!reset && previousReset)
                    {
                        // Falling edge: released from reset - the brain boots.
                        OnResetExit();
                        Logger.Log("EthII-HLE coming out of reset", Logger.LogLevel.Device);
                    }

                    // ND Interrupt (bit 2) is a per-write STROBE (schematic M2), not a stored level:
                    // every control write with bit 2 = 1 delivers a fresh host->card doorbell.
                    if (ND_interrupt)
                    {
                        OnNdInterruptStrobe();
                    }

                    // OPCOM (bit 3) is re-clocked on every write with bit 3 = 1 (schematic M3).
                    if (startOpcom)
                    {
                        OnStartOpcom();
                    }

                    // Halt/run
                    bool running = !halt && !reset;
                    if (running != (!previousHalt && !previousReset))
                    {
                        OnRunStateChanged(running);
                    }
                    break;
            }
        }

        internal override ushort IDENT(ushort level)
        {
            Logger.Log($"EthII-HLE IDENT called for level {level} (InterruptBits=0x{InterruptBits:X4}, interruptEnabled={interruptEnabled})", Logger.LogLevel.Device);
            // IDENT on level 12 acknowledges the interrupt: clear the RIE enable AND the RFT latch
            // (schematic A9: IDENT/CLINT clears BOTH flip-flops).
            interruptEnabled = false;
            scipPending = false;
            return base.IDENT(level);
        }

        // ===========================================================================================
        // Controller-level Ethernet statistics + recent-frame ring (identical to the 68K card, used
        // by `net status` / `net dump`). Interlocked because RX can arrive on a backend capture thread.
        // ===========================================================================================

        private long _txPackets;
        private long _txBytes;
        private long _rxPackets;
        private long _rxBytes;

        public long TxPackets => System.Threading.Interlocked.Read(ref _txPackets);
        public long TxBytes => System.Threading.Interlocked.Read(ref _txBytes);
        public long RxPackets => System.Threading.Interlocked.Read(ref _rxPackets);
        public long RxBytes => System.Threading.Interlocked.Read(ref _rxBytes);

        private readonly object _frameLogLock = new object();
        private readonly FrameLogEntry[] _frameLog = new FrameLogEntry[512];
        private int _frameLogPos;
        private long _frameSeqCounter;

        private struct FrameLogEntry
        {
            public bool IsTx;
            public long Seq;
            public byte[] Bytes;
        }

        /// <summary>Wires the LANCE transmit/receive events to the controller statistics + capture
        /// ring. The brain calls this once, right after it constructs its LANCE.</summary>
        protected void WireLanceStats(Am7990Lance lance)
        {
            lance.OnPacketTransmit += (data, length) =>
            {
                System.Threading.Interlocked.Increment(ref _txPackets);
                System.Threading.Interlocked.Add(ref _txBytes, length);
                CaptureFrame(true, data, length);
            };
            lance.OnPacketReceive += (data, length) =>
            {
                System.Threading.Interlocked.Increment(ref _rxPackets);
                System.Threading.Interlocked.Add(ref _rxBytes, length);
                CaptureFrame(false, data, length);
            };
        }

        private void CaptureFrame(bool isTx, byte[] data, int length)
        {
            byte[] copy = new byte[length];
            Array.Copy(data, copy, length);
            lock (_frameLogLock)
            {
                _frameLog[_frameLogPos].IsTx = isTx;
                _frameLog[_frameLogPos].Seq = ++_frameSeqCounter;
                _frameLog[_frameLogPos].Bytes = copy;
                _frameLogPos = (_frameLogPos + 1) % _frameLog.Length;
            }
        }

        /// <summary>Up to <paramref name="n"/> most recent frames (oldest first) as (IsTx, Seq, Bytes).</summary>
        public List<(bool IsTx, long Seq, byte[] Bytes)> GetRecentFrames(int n)
        {
            var all = new List<(bool IsTx, long Seq, byte[] Bytes)>();
            lock (_frameLogLock)
            {
                for (int i = 0; i < _frameLog.Length; i++)
                    if (_frameLog[i].Bytes != null)
                        all.Add((_frameLog[i].IsTx, _frameLog[i].Seq, _frameLog[i].Bytes));
            }
            all.Sort((a, b) => a.Seq.CompareTo(b.Seq));
            if (n > 0 && all.Count > n)
                all = all.GetRange(all.Count - n, n);
            return all;
        }

        // ===========================================================================================
        // Host network: the same shared path as the 68K card and every NuGet machine
        // (LanceHostLink: RetroIO backends + EthernetManager). Padding short frames, dropping echoed
        // own frames and checksum repair happen there once; received frames reach the LANCE from
        // Clock(), on the emulation thread.
        // ===========================================================================================

        private LanceHostLink _hostLink;

        /// <summary>Attaches the card to the host network from a <c>--net=</c> spec
        /// (<see cref="LanceHostLink.SpecHelp"/>); replaces any earlier backend.</summary>
        public bool AttachNetwork(string spec, out string message)
        {
            bool ok = HostLink.Attach(spec, out message);
            Logger.Log("EthII-HLE: " + message, ok ? Logger.LogLevel.Device : Logger.LogLevel.Error);
            return ok;
        }

        /// <summary>Attaches a backend made by the caller (a test's fake, an in-process segment).</summary>
        public bool AttachNetwork(RetroIO.Network.Ethernet.IEthernetBackend backend, string name)
        {
            bool ok = HostLink.Attach(backend, name, out string message);
            Logger.Log("EthII-HLE: " + message, ok ? Logger.LogLevel.Device : Logger.LogLevel.Error);
            return ok;
        }

        public void DetachNetwork()
        {
            if (_hostLink is not null && _hostLink.Backend is not null)
            {
                _hostLink.Detach();
                Logger.Log("EthII-HLE network detached", Logger.LogLevel.Device);
            }
        }

        /// <summary>Hands queued received frames to the LANCE now (Clock does it every
        /// <see cref="LanceHostLink.PollIntervalClocks"/> clocks). Emulation thread only.</summary>
        public void PollNetwork()
        {
            _hostLink?.Poll();
        }

        public string NetworkDescription => _hostLink?.Backend is null ? null : _hostLink.Description;

        /// <summary>Port forwards on the built-in NAT, the same text as the hosts' net.forward
        /// (list, add RULE, remove RULE, or a bare RULE such as tcp 2323 23); see LanceHostLink.Forward.</summary>
        public bool ForwardNetwork(string? text, out string[] lines) => HostLink.Forward(text, out lines);
        public bool NetworkActive => _hostLink?.IsActive == true;

        /// <summary>Received frames the shared host path padded up to 60 bytes.</summary>
        public long RuntFramesPadded => _hostLink?.RuntFramesPadded ?? 0;

        /// <summary>The card's own network connection, for the machine's list of network cards.</summary>
        public RetroCore.Machines.Base.Network.EthernetConnection NetworkConnection => HostLink.Connection;

        private LanceHostLink HostLink => _hostLink ??= new LanceHostLink(MemoryName, Lance);

        // ===========================================================================================
        // IDisposable
        // ===========================================================================================

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;
            if (disposing)
            {
                _hostLink?.Detach();
            }
            _disposed = true;
        }
    }
}
