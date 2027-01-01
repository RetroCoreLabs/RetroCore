//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.SystemBus.Memory; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100; using RetroCore.CPU.ND100.Lib;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.NDBus

{

    /// <summary>
    /// Class to keep info on queued delay information
    /// </summary>
    internal class DelayedIoInfo
    {
        internal int delayTicks;
        internal IODelayedDelegate delayedDelegate;
        internal int parameter;
        internal byte level;
        internal DelayedIoInfo(int ticks, IODelayedDelegate command, int param, byte irqLevel)
        {
            delayTicks = ticks;
            delayedDelegate = command;
            parameter = param;
            level = irqLevel;
        }
    }
    /// <summary>
    /// Delegate used by queued delayed IO 
    /// Returns true to trigger interrupt
    /// </summary>
    /// <returns></returns>
    public delegate bool IODelayedDelegate(int param);


    /// <summary>
    /// Used to update ND100 CPU that an IO (IOX/IOXT) failed because the device was none-existing
    /// </summary>
    /// <param name="source"></param>
    /// <param name="address"></param>
    public delegate void IOFailedEvent(string source, uint address);


    /// <summary>
    /// Read Word from Machine memory (used for DMA transfer)
    /// </summary>
    /// <param name="address"></param>
    /// <param name="data"></param>
    public delegate void ReadWordByVirtualAddress(uint address, out int data);

    /// <summary>
    /// Write Word to Machine memory (used for DMA transfer)
    /// </summary>
    /// <param name="address"></param>
    /// <param name="data"></param>
    public delegate void WriteWordByVirtualAddress(uint address, ushort data);


    public delegate void TextOutput(ushort terminalId, char out_char);

    /// <summary>
    /// Base class for ND-100/ND-500 NDBUS device controllers.
    /// Inherits centralized I/O support from DeviceControllerBase.
    /// Implements IIODevice16 for 16-bit word-oriented IO via SystemBus.
    /// All storage I/O goes through StorageManager via BlockReadCallback/BlockWriteCallback.
    /// </summary>
    public abstract class NDBusDeviceBase : DeviceControllerBase, IIODevice16, ISchedulableDevice
    {

        internal readonly ushort IODELAY_TERMINAL = 100;
        internal readonly ushort IODELAY_FLOPPY = 300;
        internal readonly ushort IODELAY_HDD = 10;
        internal readonly ushort IODELAY_HDD_SMD = 10;
        internal readonly ushort IODELAY_SLOW = 10; // Unknown device, maybe papertape ?	
        internal readonly ushort IODELAY_SCSI_SHORT = 10;
        internal readonly ushort IODELAY_SCSI_TIMEOUT = 0xFFFF;

        #region Transfer diagnostics (shared by the disc/floppy controllers)

        /// <summary>Cap on <see cref="TransferLog"/> so a long run cannot grow it without bound.</summary>
        private const int TransferLogMax = 512;

        private readonly System.Collections.Generic.List<string> _transferLog = new();
        private readonly System.Collections.Generic.List<long> _transferPositions = new();
        private readonly System.Collections.Generic.List<string> _transferDescriptions = new();

        /// <summary>DIAGNOSTIC: the MOST RECENT block transfers, oldest of those first.</summary>
        public System.Collections.Generic.IReadOnlyList<string> TransferLog => _transferLog;

        /// <summary>DIAGNOSTIC: total transfers recorded, including any past the ring cap.</summary>
        public int TransfersPerformed { get; private set; }

        /// <summary>
        /// Record one block transfer. Lives on the base class so the SMD and floppy controllers
        /// share ONE implementation - the question "did this device ever touch that area" is the
        /// same question for both, and two copies would drift.
        /// </summary>
        /// <param name="position">Byte position on the medium.</param>
        /// <param name="description">Human-readable operation summary.</param>
        protected void RecordTransfer(long position, string description)
        {
            // Keep the MOST RECENT in the ring: a "stop at the cap" ring fills during boot and
            // can never contain a late event, so an empty result would read as "it never
            // happened" when it only means "the log ended first".
            _transferLog.Add(description);
            if (_transferLog.Count > TransferLogMax)
                _transferLog.RemoveAt(0);

            // Positions and descriptions are kept unbounded so a range query can answer for the
            // WHOLE run, not just the tail.
            _transferPositions.Add(position);
            _transferDescriptions.Add(description);
            TransfersPerformed++;
        }

        /// <summary>DIAGNOSTIC: transfers whose byte position falls in [from, to), across the
        /// whole run - not limited by the ring.</summary>
        public int CountTransfersInRange(long from, long to)
        {
            int n = 0;
            for (int i = 0; i < _transferPositions.Count; i++)
                if (_transferPositions[i] >= from && _transferPositions[i] < to) n++;
            return n;
        }

        /// <summary>DIAGNOSTIC: full descriptions of every transfer in [from, to), whenever it
        /// happened - the operation and target address are what say whether data went anywhere
        /// useful, and the ring may already have evicted them.</summary>
        public System.Collections.Generic.List<string> DescribeTransfersInRange(long from, long to)
        {
            var hits = new System.Collections.Generic.List<string>();
            for (int i = 0; i < _transferPositions.Count; i++)
                if (_transferPositions[i] >= from && _transferPositions[i] < to
                    && i < _transferDescriptions.Count)
                    hits.Add(_transferDescriptions[i]);
            return hits;
        }

        #endregion Transfer diagnostics

        protected string _memoryName = string.Empty;

        public string MemoryName { get { return _memoryName; } }

        public string DeviceType { get; set; } = "";

        public event ReadWordByVirtualAddress? OnReadWordByVirtualAddress;
        public event WriteWordByVirtualAddress? OnWriteWordByVirtualAddress;
        public event IOFailedEvent? OnIOFailedEvent;

        /// <summary>
        /// SystemBus reference for direct DMA memory access.
        /// When set, DMARead/DMAWrite use this instead of events.
        /// Set during device registration in ND100Memory.SetSystemBus().
        /// </summary>
        public ISystemBus? DMABus { get; set; }

        /// <summary>
        /// Tells whether there is memory at an address. Set together with <see cref="DMABus"/> when the
        /// card is put in the machine. On the real bus an address with no memory gives no answer
        /// (BDRY), and a card that handles that itself asks here first
        /// (<see cref="TryDMARead"/>, <see cref="TryDMAWrite"/>).
        /// </summary>
        public INd100PhysicalMemory? DMAMemory { get; set; }

        private readonly byte _maxUnits;

        protected NDBusDeviceBase(string name, byte maxunits = 4)
        {
            _memoryName = name;
            ControllerId = name; // Set controller ID for callbacks
            _maxUnits = maxunits;
        }

        /// <summary>
        /// Maximum number of device units this controller supports.
        /// </summary>
        public override int MaxDevices => _maxUnits;


        internal void SetMemoryName(string name)
        {
            _memoryName = name;
        }


        public ushort IdentCode { get; set; }
        public byte InterruptLevel { get; set; }
        public int NDBusAddressBase { get; set; }
        public ushort NDBusAddressLength { get; set; }

        /// <summary>
        /// Bitmask of current interrupts from this device. Level 10-13 is valid bits
        /// </summary>
        public ushort InterruptBits
        {
            get => _interruptBits;
            set
            {
                if (_interruptBits == value) return;
                _interruptBits = value;
                InterruptBitsChanged?.Invoke(this);
            }
        }
        private ushort _interruptBits;

        /// <summary>
        /// Raised when <see cref="InterruptBits"/> changes. The ND bus's interrupt lines
        /// (<see cref="NDBusInterruptLines"/>) listen to it; a card that is on no bus has no listener.
        /// </summary>
        public event NDBusInterruptBitsChanged? InterruptBitsChanged;

        #region IChip Implementation

        /// <summary>Chip name for IChip interface</summary>
        public string Name => MemoryName;

        /// <summary>Chip type for IChip interface</summary>
        public string ChipType => "NDBusDevice";

        /// <summary>Whether this chip is enabled</summary>
        public bool IsEnabled { get; set; } = true;

        #endregion IChip Implementation

        #region IIODevice16 Implementation

        /// <summary>Base IO address (word address) for IIODevice16</summary>
        public uint IOBase => (uint)NDBusAddressBase;

        /// <summary>Number of IO registers for IIODevice16</summary>
        public uint IOLength => NDBusAddressLength;

        /// <summary>Check if port is handled by this device (IIODevice16)</summary>
        public bool IsMappedPort(uint port)
        {
            return port >= IOBase && port < IOBase + IOLength;
        }

        /// <summary>Read 16-bit word from IO port (IIODevice16)</summary>
        public ushort ReadPort16(uint port)
        {
            int offset = (int)(port - IOBase);
            return Read(offset);
        }

        /// <summary>
        /// The word a read of the port would give, with nothing in the card changed.
        /// </summary>
        /// <param name="port">
        /// The port, a word address.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public ushort PeekPort16(uint port) => Peek((int)(port - IOBase));

        /// <summary>Write 16-bit word to IO port (IIODevice16)</summary>
        public void WritePort16(uint port, ushort value)
        {
            int offset = (int)(port - IOBase);
            Write(offset, value);
        }

        /// <summary>
        /// Handle IDENT instruction - returns IdentCode and clears interrupt bit.
        /// Called when CPU executes IDENT and this device has active interrupt.
        /// Wrapper for internal IDENT() method.
        /// </summary>
        public ushort Identify(ushort level)
        {
            return IDENT(level);
        }

        #endregion IIODevice16 Implementation


        internal void SetInterruptBit(bool active)
        {
            SetInterruptBit(InterruptLevel, active);
        }


        internal void SetInterruptBit(byte level, bool active = true)
        {
            if ((level < 10) || (level > 13))
            {
                Log($"Invalid Interrupt Level {level}");
                Debug.Assert(false);
                return;
            }

            if (active)
                InterruptBits = InterruptBits.SetBIT(level);
            else
                InterruptBits = InterruptBits.ClearBIT(level);

#if IRQ_LOG
			if ((level != 13) && (active))
				Log($"SetInterruptBit Level {level}");
#endif
        }


        /// <summary>
        /// Returns the IdentCode for this level, if interrupt has been raised.
        /// Override in implementation to clear "InterruptEnable" flag.
        /// </summary>
        /// <param name="level"></param>
        /// <returns></returns>
        internal virtual ushort IDENT(ushort level)
        {
#if IRQ_LOG
			if (level != 13)
				Log($"IDENT on {level} - {Numeric.Num2Str(IdentCode)}");
#endif

            ushort saveBits = InterruptBits;
            InterruptBits = InterruptBits.ClearBIT(level);

            return IdentCode;
        }


        /// <summary>
        /// Access to internal IDENT function from test/debug code
        /// </summary>
        /// <param name="level"></param>
        /// <returns></returns>
        public ushort DbgIdent(ushort level)
        {
            return IDENT(level);
        }


        /// <summary>
        /// Returns true if the supplied address is in this Memory objects address range
        /// </summary>
        /// <param name="address"></param>
        /// <returns></returns>
        public virtual bool IsMappedAddress(int address)
        {
            if ((address >= NDBusAddressBase) && (address <= NDBusAddressBase + NDBusAddressLength - 1)) return true;

            return false;
        }


        RAM _deviceRAM = null;
        public RAM DeviceRAM { get => _deviceRAM; internal set => _deviceRAM = value; }


        public abstract void Reset();


        public abstract ushort Read(int address);

        /// <summary>
        /// The word <see cref="Read"/> would give, with nothing in the card changed: no flip-flop turned, no buffer moved
        /// on, no interrupt taken away, no line in a log. For debuggers and tools.
        /// </summary>
        /// <param name="address">
        /// The register number, as <see cref="Read"/> gets it.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        public abstract ushort Peek(int address);

        public abstract void Write(int address, ushort value);



        public void Log(string message)
        {
            Logger.Log($"{MemoryName}: {message}", Logger.LogLevel.Device);
        }

        #region Interrupt handling

        /// <summary>
        /// If this is set to true, interrupt logging will happen on this device.
        /// For debugging only
        /// </summary>
        public bool EnableInterruptLogging { get; internal set; } = false;

        internal void GenerateDelayedInterrupt()
        {
            GenerateDelayedInterrupt(InterruptLevel);
        }


        internal void GenerateDelayedInterrupt(byte InterruptLevel)
        {
            QueueIODelay(IODELAY_SLOW, DelayedIRQ, 0, InterruptLevel);
        }

        /// <summary>
        /// Helper function to be used for delayed Interrupt
        /// </summary>
        /// <param name="param">The number that was given when the timer was set.</param>
        /// <returns></returns>
        internal bool DelayedIRQ(int param)
        {
            return true;
        }




        #endregion|

        #region Block I/O Helpers

        /// <summary>
        /// Read a block of bytes from storage via StorageManager callback.
        /// If the read extends past the end of storage, returns a zero-padded buffer
        /// containing whatever data is available (matching old stream-based behavior).
        /// </summary>
        /// <param name="unit">Device unit number</param>
        /// <param name="position">Byte position in storage</param>
        /// <param name="byteCount">Number of bytes to read</param>
        /// <returns>Buffer with data, or null on error</returns>
        protected byte[] ReadBlockFromStorage(byte unit, long position, int byteCount)
        {
            if (BlockReadCallback == null) return null;

            try
            {
                return BlockReadCallback(ControllerId, unit, position, byteCount);
            }
            catch (ArgumentOutOfRangeException)
            {
                // Read extends past end of storage — read what is available and zero-pad.
                // This matches the old word-by-word stream behavior where partial reads succeeded.
                try
                {
                    long size = DeviceInfoCallback?.Invoke(ControllerId, unit)?.Size ?? 0;
                    if (position >= size) return null;

                    int available = (int)(size - position);
                    byte[] partial = BlockReadCallback(ControllerId, unit, position, available);
                    byte[] padded = new byte[byteCount];
                    Buffer.BlockCopy(partial, 0, padded, 0, available);
                    return padded;
                }
                catch
                {
                    return null;
                }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Write a block of bytes to storage via StorageManager callback.
        /// </summary>
        /// <param name="unit">Device unit number</param>
        /// <param name="position">Byte position in storage</param>
        /// <param name="data">Data buffer to write</param>
        /// <param name="byteCount">Number of bytes from buffer to write</param>
        /// <returns>True on success, false on error</returns>
        protected bool WriteBlockToStorage(byte unit, long position, byte[] data, int byteCount)
        {
            if (BlockWriteCallback == null) return false;

            try
            {
                if (data.Length == byteCount)
                {
                    BlockWriteCallback(ControllerId, unit, position, data);
                }
                else
                {
                    byte[] exact = new byte[byteCount];
                    Buffer.BlockCopy(data, 0, exact, 0, byteCount);
                    BlockWriteCallback(ControllerId, unit, position, exact);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// No-op — StorageManager manages buffer lifetime.
        /// Kept for API compatibility with callers that paired with ReadBlockFromStorage.
        /// </summary>
        protected void ReturnBlockBuffer(byte[] buffer)
        {
            // StorageManager returns fresh arrays — no pool to return to
        }

        /// <summary>
        /// Check if a device unit has storage mounted via StorageManager.
        /// </summary>
        protected bool IsDeviceAttached(byte unit)
        {
            if (IsMountedCallback != null)
                return IsMountedCallback(ControllerId, unit);
            return false;
        }

        /// <summary>
        /// Check if a device unit is read-only.
        /// </summary>
        protected bool IsDeviceReadOnly(byte unit)
        {
            if (DeviceInfoCallback != null)
            {
                var info = DeviceInfoCallback(ControllerId, unit);
                if (info != null)
                    return info.IsReadOnly;
            }
            return false;
        }

        /// <summary>
        /// Get the file length of a device unit's backing storage.
        /// </summary>
        protected long GetDeviceFileLength(byte unit)
        {
            if (DeviceInfoCallback != null)
            {
                var info = DeviceInfoCallback(ControllerId, unit);
                if (info != null)
                    return info.Size;
            }
            return 0;
        }

        #endregion Block I/O Helpers

        #region Character I/O Helpers

        /// <summary>
        /// Read a single byte from storage via character-level callback (no allocation).
        /// Optimized for character devices like paper tape reader.
        /// </summary>
        /// <param name="unit">Device unit number</param>
        /// <param name="position">Byte position in storage</param>
        /// <returns>Byte value (0-255), or -1 on EOF/error</returns>
        protected int ReadCharacterFromStorage(byte unit, long position)
        {
            if (CharacterReadCallback == null) return -1;

            try
            {
                return CharacterReadCallback(ControllerId, unit, position);
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// Write a single byte to storage via character-level callback (no allocation).
        /// Optimized for character devices like paper tape writer.
        /// </summary>
        /// <param name="unit">Device unit number</param>
        /// <param name="position">Byte position in storage</param>
        /// <param name="value">Byte value to write</param>
        /// <returns>True on success, false on error</returns>
        protected bool WriteCharacterToStorage(byte unit, long position, byte value)
        {
            if (CharacterWriteCallback == null) return false;

            try
            {
                CharacterWriteCallback(ControllerId, unit, position, value);
                return true;
            }
            catch
            {
                return false;
            }
        }

        #endregion Character I/O Helpers

        #region Disk Geometry

        /// <summary>
        /// Override to calculate the full image size for the device media.
        /// </summary>
        virtual public long CalculateImageSize()
        {
            return -1;
        }

        /// <summary>
        /// Override to calculate the usable data size (image minus bad-track area).
        /// </summary>
        virtual public long CalculateImageDataSize()
        {
            return -1;
        }

        #endregion Disk Geometry

        #region DMA Memory Access

        /// <summary>
        /// Non-zero while a device DMA transfer is in progress on this thread.
        /// </summary>
        /// <remarks>
        /// WHY [2026-09-23]: a DMA transfer reaches the same RAM as a CPU store, and a memory
        /// trace that stamps rows with the CPU's program counter will label a DMA write with
        /// whatever the CPU happened to be executing. That is how 1064 descriptor writes got
        /// attributed to a five-word ND-100 WAIT LOOP that contains no memory reference at all.
        /// Same shape, and same fix, as <c>CpuND500.Nd500PortBDepth</c>, which already exists so
        /// the trace can tell an ND-500 Port B access apart from ND-100 activity.
        /// A counter rather than a bool because transfers can nest.
        /// </remarks>
        public static int DeviceDmaDepth;

        /// <summary>
        /// Write word to memory via DMA.
        /// Uses DMABus if available, falls back to events for backward compatibility.
        /// </summary>
        /// <param name="coreAddress">Physical word address</param>
        /// <param name="data">16-bit word to write</param>
        public void DMAWrite(uint coreAddress, ushort data)
        {
            DeviceDmaDepth++;
            try
            {
                if (DMABus != null)
                {
                    DMABus.WriteMemory16(coreAddress << 1, data);
                    return;
                }

                if (OnWriteWordByVirtualAddress != null)
                {
                    OnWriteWordByVirtualAddress(coreAddress, data);
                }
            }
            finally { DeviceDmaDepth--; }
        }

        /// <summary>
        /// Read word from memory via DMA.
        /// Uses DMABus if available, falls back to events for backward compatibility.
        /// </summary>
        /// <param name="coreAddress">Physical word address</param>
        /// <returns>16-bit word read, or -1 if no memory access available</returns>
        public int DMARead(uint coreAddress)
        {
            DeviceDmaDepth++;
            try
            {
                if (DMABus != null)
                {
                    return DMABus.ReadMemory16(coreAddress << 1);
                }

                int data = -1;
                if (OnReadWordByVirtualAddress != null)
                {
                    OnReadWordByVirtualAddress(coreAddress, out data);
                }
                return data;
            }
            finally { DeviceDmaDepth--; }
        }

        /// <summary>
        /// Writes a word to memory, for a card that has a DMA error of its own.
        /// </summary>
        /// <param name="coreAddress">Physical word address</param>
        /// <param name="data">16-bit word to write</param>
        /// <returns>False when no memory answers at the address; nothing is written then.</returns>
        internal bool TryDMAWrite(uint coreAddress, ushort data)
        {
            if (DMABus != null && DMAMemory != null && !DMAMemory.IsAddressMapped(coreAddress << 1))
                return false;
            DMAWrite(coreAddress, data);
            return true;
        }

        /// <summary>
        /// Reads a word from memory, for a card that has a DMA error of its own.
        /// </summary>
        /// <param name="coreAddress">Physical word address</param>
        /// <param name="data">The word, 0 when there is none.</param>
        /// <returns>False when no memory answers at the address.</returns>
        internal bool TryDMARead(uint coreAddress, out ushort data)
        {
            data = 0;
            if (DMABus != null && DMAMemory != null && !DMAMemory.IsAddressMapped(coreAddress << 1))
                return false;
            int word = DMARead(coreAddress);
            if (word < 0) return false;
            data = (ushort)word;
            return true;
        }

        /// <summary>
        /// Reads a word from memory, for a card that has a DMA error of its own and tells a failed
        /// cycle by a negative value.
        /// </summary>
        /// <param name="coreAddress">Physical word address</param>
        /// <returns>The word, or -1 when no memory answers at the address.</returns>
        internal int DMAReadOrFail(uint coreAddress)
        {
            return TryDMARead(coreAddress, out ushort data) ? data : -1;
        }

        #endregion DMA Memory Access


        #region Interrupts, Delays and Traps


        HashSet<DelayedIoInfo> IODelays = new HashSet<DelayedIoInfo>();


        internal void QueueIODelay(ushort ticks, IODelayedDelegate command, int param, byte irqlevel)
        {

#if DEBUGLOG
			if (Logger.IsLogEnabled(Logger.LogLevel.Device))
				Logger.Log($"{MemoryName}: Creating IO delegate, delay = {ticks}", Logger.LogLevel.Device);
#endif
            // for safety.. should never happen
            if (IODelays.Count > 100)
                Debug.Assert(false);

            IODelays.Add(new DelayedIoInfo(ticks, command, param, irqlevel));
        }


        /// <summary>
        /// Tick the clock. Override in implementation if you need to catch the clock tick.
        /// Call this base functionality to make the QueueIODelay work.
        /// Machine reads InterruptBits after calling Clock() to aggregate interrupts.
        /// </summary>
        public virtual void Clock()
        {
            if (IODelays.Count > 0)
            {
                foreach (var delayed in IODelays)
                {
                    delayed.delayTicks--;
                    if (delayed.delayTicks <= 0)
                    {
#if DEBUGLOG
						Logger.Log($"{MemoryName}: Executing IO delegate", Logger.LogLevel.Device);
#endif
                        if (delayed.delayedDelegate(delayed.parameter))
                        {
                            if (delayed.level > 0)
                            {
#if DEBUGLOG
								Logger.Log($"{MemoryName}: IO delegate triggered Interrupt", Logger.LogLevel.Device);
#endif
                                SetInterruptBit(delayed.level);
                            }
                        }

                        IODelays.Remove(delayed);
                        break; // dont want to risk having a collection exception, and if there is multiple delayed IO's that should have been called on this tick - they just have to wait until next tick.
                    }
                }
            }
            // InterruptBits is now read by machine after Clock() - no need to propagate here
        }

        /// <summary>
        /// The device scheduler's call. In this repository only the scheduler gives a card its time;
        /// the machine registers every card with it and never calls a card itself.
        /// </summary>
        /// <remarks>
        /// One call is one tick of the ND-100's device clock, which is what <see cref="Clock()"/> has
        /// always counted: the old machine called it once after every instruction, and every card's
        /// delays and periods are written in those ticks (<c>NDBusRTC.TicksPer20Ms</c>: 10150 ticks in
        /// 20 ms). So the machine registers each card at the scheduler's own tick rate.
        /// </remarks>
        /// <param name="tick">The scheduler's time; the cards count ticks themselves and do not read it.</param>
        public void Clock(in SchedulerTick tick)
        {
            Clock();
        }



        #endregion Interrupts, Delays and Traps


    }
}
