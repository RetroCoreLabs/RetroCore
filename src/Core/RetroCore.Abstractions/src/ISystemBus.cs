//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;

namespace RetroCore.Abstractions
{
    /// <summary>Unified system bus exposing both memory and I/O operations behind a single contract.</summary>
    /// <remarks>
    /// <para>Replaces the older split <c>IMemoryBus</c> + <c>IOPorts</c> pair with one interface so a CPU only takes a single bus reference.</para>
    /// <para><b>Design intent</b>:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>Evolutionary extension of existing RetroCore patterns — drop-in for callers that previously held a memory bus only.</description>
    ///   </item>
    ///   <item>
    ///     <description>Clear distinction between memory operations (<c>ReadMemory</c> family) and I/O port operations (<c>ReadIO</c> / <c>WriteIO</c>).</description>
    ///   </item>
    ///   <item>
    ///     <description>Component-focused device management: chips and memory regions attach via dedicated <c>Attach…</c> verbs rather than ad-hoc collections.</description>
    ///   </item>
    ///   <item>
    ///     <description>Rich debugging and metadata: per-region descriptors, bus-level watchpoints, optional <see cref="IMemoryStreamer"/> for trace.</description>
    ///   </item>
    ///   <item>
    ///     <description>Backward compatibility with existing systems via overloads that omit access flags.</description>
    ///   </item>
    /// </list>
    /// </remarks>
    public interface ISystemBus
    {
        // Memory operations (always present for all CPU architectures)
        // Basic memory operations without access flags (for backward compatibility)

        /// <summary>Read one byte from <paramref name="address"/>.</summary>
        byte ReadMemory(uint address);

        /// <summary>Write one byte to <paramref name="address"/>.</summary>
        void WriteMemory(uint address, byte value);

        /// <summary>Read a 16-bit word from <paramref name="address"/> honouring the bus endianness.</summary>
        ushort ReadMemory16(uint address);

        /// <summary>Write a 16-bit word to <paramref name="address"/> honouring the bus endianness.</summary>
        void WriteMemory16(uint address, ushort value);

        /// <summary>Read a 32-bit long from <paramref name="address"/> honouring the bus endianness.</summary>
        uint ReadMemory32(uint address);


        /// <summary>Write a 32-bit long to <paramref name="address"/> honouring the bus endianness.</summary>
        void WriteMemory32(uint address, uint value);

        // Enhanced memory operations with access type flags

        /// <summary>Read one byte with explicit <paramref name="accessType"/> classification (streaming/breakpoints).</summary>
        byte ReadMemory(uint address, MemoryAccessType accessType);

        /// <summary>Write one byte with explicit <paramref name="accessType"/> classification (streaming/breakpoints).</summary>
        void WriteMemory(uint address, byte value, MemoryAccessType accessType);

        /// <summary>Read a 16-bit word with explicit <paramref name="accessType"/> classification.</summary>
        ushort ReadMemory16(uint address, MemoryAccessType accessType);

        /// <summary>Write a 16-bit word with explicit <paramref name="accessType"/> classification.</summary>
        void WriteMemory16(uint address, ushort value, MemoryAccessType accessType);

        /// <summary>Read a 32-bit long with explicit <paramref name="accessType"/> classification.</summary>
        uint ReadMemory32(uint address, MemoryAccessType accessType);

        /// <summary>Write a 32-bit long with explicit <paramref name="accessType"/> classification.</summary>
        void WriteMemory32(uint address, uint value, MemoryAccessType accessType);

        // Legacy ReadFlags support for instruction fetch distinction

        /// <summary>Read one byte with a legacy <see cref="ReadFlags"/> hint (instruction-fetch vs data).</summary>
        byte ReadMemory(uint address, ReadFlags flags);

        /// <summary>Read a 16-bit word with a legacy <see cref="ReadFlags"/> hint.</summary>
        ushort ReadMemory16(uint address, ReadFlags flags);

        /// <summary>Read a 32-bit long with a legacy <see cref="ReadFlags"/> hint.</summary>
        uint ReadMemory32(uint address, ReadFlags flags);

        // IO operations (CPU-dependent - used by port-mapped architectures like x86/8080)

        /// <summary>Read one byte from an 8-bit I/O port (Z80, 8080, x86).</summary>
        byte ReadIO(ushort port);

        /// <summary>Write one byte to an 8-bit I/O port.</summary>
        void WriteIO(ushort port, byte value);

        /// <summary>Read a 16-bit word from an I/O port pair (x86 16-bit IN).</summary>
        ushort ReadIO16(ushort port);

        /// <summary>Write a 16-bit word to an I/O port pair (x86 16-bit OUT).</summary>
        void WriteIO16(ushort port, ushort value);

        // ═══════════════════════════════════════════════════════════════════════════
        // 16-bit word-oriented IO (ND-100 IOX style)
        // Used by architectures with 16-bit IO bus where each port is a word, not byte
        // ═══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Read 16-bit word from IO port (ND-100 IOX style).
        /// Returns true if device found, false if unmapped IO.
        /// </summary>
        /// <param name="port">IO port address (word address)</param>
        /// <param name="value">Value read (0xFFFF if no device)</param>
        /// <returns>true if device found, false if unmapped IO</returns>
        bool ReadIOWord(uint port, out ushort value);

        /// <summary>
        /// Write 16-bit word to IO port (ND-100 IOX style).
        /// Returns true if device found, false if unmapped IO.
        /// </summary>
        /// <param name="port">IO port address (word address)</param>
        /// <param name="value">Value to write</param>
        /// <returns>true if device found, false if unmapped IO</returns>
        bool WriteIOWord(uint port, ushort value);

        /// <summary>
        /// Register a 16-bit word-oriented IO device (ND-100 style).
        /// </summary>
        /// <param name="device">The device to attach</param>
        /// <param name="deviceType">Optional device type identifier for lookup (e.g., "FLOPPY", "HDD")</param>
        void AttachIODevice16(IIODevice16 device, string? deviceType = null);

        /// <summary>
        /// Find a 16-bit IO device by type name.
        /// Used for disk attach operations.
        /// </summary>
        /// <param name="deviceType">Device type identifier (e.g., "FLOPPY", "HDD")</param>
        /// <returns>The device, or null if not found</returns>
        IIODevice16? FindIODeviceByType(string deviceType);

        /// <summary>
        /// Get all registered 16-bit IO devices.
        /// Machine can cache this once during setup for fast iteration during Clock/IDENT.
        /// </summary>
        IReadOnlyList<IIODevice16> GetIODevices16();

        // Metadata and debugging support

        /// <summary>Friendly name of the device mapped at <paramref name="address"/>, or an empty/placeholder string if unmapped.</summary>
        string GetDeviceName(uint address);

        /// <summary>Friendly name of the I/O device at <paramref name="port"/>, or an empty/placeholder string if unmapped.</summary>
        string GetIODeviceName(ushort port);

        /// <summary>True when <paramref name="address"/> falls in read-only memory.</summary>
        bool IsROM(uint address);

        /// <summary>True when the implementation resolves I/O through memory-mapped addresses rather than a separate I/O port space.</summary>
        bool IsMemoryMapped { get; }

        /// <summary>
        /// Get memory type code for a given address.
        /// Architecture-specific: Returns a 16-bit integer code that identifies the memory type.
        /// Can be set and read by architecture-specific implementations.
        ///
        /// Examples:
        /// - ND-100: Returns KMECCR (0x08) for local RAM, KMPM5 (0x04) for MPM memory, etc.
        /// - Other architectures: Returns architecture-specific codes
        ///
        /// Default implementation returns 0 (unknown/unmapped).
        /// </summary>
        /// <param name="address">Physical memory address (byte address)</param>
        /// <returns>16-bit memory type code (architecture-specific)</returns>
        ushort GetMemoryType(uint address);

        // Device management

        /// <summary>Attach a memory-mapped device so its address range is routed through the bus.</summary>
        void AttachMemoryDevice(IMemoryDevice device);

        /// <summary>Attach an I/O port-mapped device so its port range is routed through the bus.</summary>
        void AttachIODevice(IIODevice device);

        /// <summary>Register a chip for lifecycle management (reset) without mapping it to any address or port range.  Use this for chips that are accessed indirectly (e.g. behind a <c>LambdaIOHandler</c>) but still need to participate in <see cref="Reset"/>.  Chips attached via <see cref="AttachIODevice"/> or <see cref="AttachMemoryDevice"/> are already registered implicitly.</summary>
        void RegisterDevice(IChip device)
        {
            // Default no-op for simple bus implementations that don't track lifecycle devices.
        }

        /// <summary>All devices registered via <see cref="RegisterDevice"/> (does not include devices attached via the IO/memory mappers — those are tracked separately).</summary>
        IReadOnlyList<IChip> GetRegisteredDevices() => System.Array.Empty<IChip>();

        /// <summary>
        /// All memory-mapped devices attached via <see cref="AttachMemoryDevice"/>.
        /// Default implementation returns an empty list; concrete buses
        /// (canonical <c>SystemBus</c>) override to return the memory
        /// mapper's device list. Used by Cli chip-browser and diagnostic
        /// tooling that wants to enumerate every chip on the bus
        /// regardless of which mapping path it took.
        /// </summary>
        IReadOnlyList<IMemoryDevice> GetMemoryDevices() => System.Array.Empty<IMemoryDevice>();

        /// <summary>
        /// The whole memory map as the bus sees it: every fast RAM and ROM range, every overlay
        /// with its current enabled state, and every memory-mapped device, on the flat bus and in
        /// each memory space. In installation order; a tool sorts as it likes.
        /// </summary>
        /// <remarks>
        /// This is the one honest way for a host to draw a memory map. The fast ranges and
        /// overlays are not devices and do not appear in <see cref="GetMemoryDevices"/>; before
        /// this call existed the only way to see them was reflection into the bus's private
        /// arrays, which the old front end did and which broke every time the bus changed shape.
        /// Default implementation returns an empty list; the canonical <c>SystemBus</c> overrides.
        /// </remarks>
        /// <returns>The regions, or an empty list for a bus that does not report them.</returns>
        IReadOnlyList<MemoryRegionInfo> GetMemoryRegions() => System.Array.Empty<MemoryRegionInfo>();

        /// <summary>
        /// All configured memory spaces (MMU-based machines only). Returns
        /// <see langword="null"/> on flat-memory buses where there are no
        /// per-space distinctions. Used by <c>chip.list</c> to surface the
        /// Space column and by the DAP variable browser to scope register
        /// listings to a specific MC68K function code / SPARC ASI / etc.
        /// </summary>
        IReadOnlyList<IMemorySpace>? MemorySpaces { get; }

        /// <summary>
        /// All 8-bit I/O port-mapped devices attached via <see cref="AttachIODevice"/>.
        /// Default implementation returns an empty list; concrete buses
        /// override to return the I/O port mapper's device list. Companion
        /// to <see cref="GetIODevices16"/> (ND-100 16-bit space) and
        /// <see cref="GetMemoryDevices"/>.
        /// </summary>
        IReadOnlyList<IIODevice> GetIODevices() => System.Array.Empty<IIODevice>();

        /// <summary>Detach a previously attached device by <see cref="IChip.Name"/>.</summary>
        void DetachDevice(string deviceName);

        // I/O Port logging for debugging

        /// <summary>Enable or disable emission of <see cref="IOPortAccessed"/> events.</summary>
        void EnableIOPortLogging(bool enabled = true);

        /// <summary>Raised on every I/O port access when logging is enabled.</summary>
        event IOPortLogHandler? IOPortAccessed;

        // Graphics chips

        /// <summary>Attach a graphics chip to the bus's scheduling list.</summary>
        void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet);

        // Advanced features for complex systems

        /// <summary>Insert a cartridge into the bus, mapping its devices and bank-switch hooks.</summary>
        void InsertCartridge(ICartridge cartridge);

        /// <summary>Remove the currently inserted cartridge, if any.</summary>
        void RemoveCartridge();

        /// <summary>
        /// Install a named ROM / RAM overlay that shadows existing memory mappings in a
        /// byte range. Overlays are the runtime-toggleable layer used by expansion cards
        /// (<c>IExpansionCard.Install</c>) and by machines that swap ROMs at boot time
        /// (Tiki-100 KONTIKI, Dragon 32 BASIC, Apple II language card). Toggle with
        /// <see cref="SetOverlayEnabled"/>.
        ///
        /// <para>Default implementation throws <see cref="System.NotSupportedException"/>
        /// so custom bus implementations that don't need overlays stay minimal. The
        /// canonical <c>SystemBus</c> class implements it.</para>
        /// </summary>
        /// <param name="startAddress">First address the overlay covers (inclusive).</param>
        /// <param name="endAddress">Last address the overlay covers (inclusive).</param>
        /// <param name="data">Byte data backing the overlay. Length must match <paramref name="endAddress"/> - <paramref name="startAddress"/> + 1.</param>
        /// <param name="readOnly">True for ROM overlays (writes are ignored); false for RAM overlays.</param>
        /// <param name="name">Diagnostic name used by <see cref="SetOverlayEnabled"/> to find the overlay again.</param>
        /// <param name="enabled">Initial enabled state — typically <c>true</c> for ROMs installed at boot, <c>false</c> for overlays the machine will toggle on when a mode bit flips.</param>
        void InstallOverlay(uint startAddress, uint endAddress, byte[] data, bool readOnly, string name, bool enabled = false)
            => throw new System.NotSupportedException("InstallOverlay is not supported on this bus implementation.");

        /// <summary>
        /// Enable or disable a previously-installed overlay by name. Returns <c>true</c>
        /// if a matching overlay was found. Used by <c>SAM</c>-style bank controllers and
        /// expansion cards to flip ROM / RAM views on and off in response to guest code.
        ///
        /// <para>Default implementation returns <c>false</c> — custom bus implementations
        /// without overlay support simply report "no such overlay".</para>
        /// </summary>
        /// <param name="name">Overlay name originally passed to <see cref="InstallOverlay"/>.</param>
        /// <param name="enabled">New enabled state.</param>
        /// <returns><c>true</c> if the overlay existed and its enabled state was updated.</returns>
        bool SetOverlayEnabled(string name, bool enabled) => false;

        /// <summary>The cartridge currently inserted into the bus, or null if none.</summary>
        ICartridge? CurrentCartridge { get; }

        /// <summary>Set the active bank number for a named bankable region.</summary>
        void SetMemoryBank(string bankName, int bankNumber);

        /// <summary>Create a bank-switchable memory view spanning <paramref name="start"/>..<paramref name="end"/>.</summary>
        IMemoryView CreateMemoryView(string name, uint start, uint end);

        // Events for debugging/breakpoint integration

        /// <summary>
        /// Raised on every memory access. Used by debugger and breakpoint
        /// integration.
        /// </summary>
        /// <remarks>
        /// Fires ONCE per CPU bus access at the access's natural width
        /// (8/16/32-bit). A 16-bit fetch raises one event carrying the
        /// full 16-bit value at the base address — not two byte events.
        /// Consumers needing byte-granular coverage must decompose
        /// themselves using their knowledge of the access width.
        /// See <see cref="Diagnostics.IMemoryStreamer"/> for the full
        /// contract.
        /// </remarks>
        event MemoryAccessedHandler? MemoryAccessed;

        /// <summary>
        /// Raised on every I/O access. Used by debugger and breakpoint
        /// integration. The value is one byte, so a 16-bit port access
        /// (<see cref="ReadIO16"/> / <see cref="WriteIO16"/>) is reported as the two byte
        /// accesses the devices see: the low byte at the port, then the high byte at the
        /// port + 1. A write is raised just before the device takes the byte, so anything the
        /// device does about it (an interrupt, a DMA request) comes after it in a trace; a read
        /// is raised after the device has answered, with the value it gave.
        /// </summary>
        event IOAccessedHandler? IOAccessed;

        /// <summary>Raised when a cartridge has been inserted.</summary>
        event CartridgeChangedHandler? CartridgeInserted;

        /// <summary>Raised when a cartridge has been removed.</summary>
        event CartridgeChangedHandler? CartridgeRemoved;

        // System control

        /// <summary>Reset the bus and all attached devices to their power-on state.</summary>
        void Reset();

        /// <summary>
        /// Zero every volatile (writable) memory region on the bus — the bus-level half of a
        /// cold power-cycle. This wipes installed fast-memory RAM ranges and writable
        /// (non read-only) overlays so RAM-resident code cannot survive a power-off. Read-only
        /// ROM regions/overlays are left untouched.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Called by <c>MachineBase.ColdReset()</c> BEFORE the per-chip / CPU reset, so that the
        /// firmware's cold-start path runs against blank RAM (and a RAM-resident game cannot
        /// re-enter itself through a RESET/NMI hook left in RAM). A soft reset never calls this.
        /// </para>
        /// <para>
        /// Default implementation is a no-op so minimal custom bus implementations stay simple;
        /// the canonical <c>SystemBus</c> overrides it to walk its fast-memory ranges.
        /// </para>
        /// </remarks>
        void ClearVolatileMemory()
        {
            // Default no-op: a bus that does not track its own RAM regions clears nothing.
        }

        // Bus configuration

        /// <summary>Narrow the address bus to <paramref name="addressBits"/> bits (24 for 68000, 32 for 68020+, etc.).</summary>
        void SetAddressBusMask(int addressBits);

        // Memory access streaming for debugging and visualization
        // Opt-in: null by default, set by Avalonia UI when memory activity window is opened

        /// <summary>Optional diagnostic streamer that receives every memory access. Set by UI/debugger when a memory-activity window is open.</summary>
        IMemoryStreamer? MemoryStreamer { get; set; }

        /// <summary>
        /// The names of the chips that read or write memory by themselves. The first one has the number 1; 0 is the
        /// processor.
        /// </summary>
        IReadOnlyList<string> ChipsOnBus => Array.Empty<string>();

        /// <summary>
        /// The number of the chip whose access is being told to the listeners of <see cref="MemoryAccessed"/>, 0 while it
        /// is one of the processor. The access type of a chip has <see cref="MemoryAccessType.DMA"/> in it as well.
        /// </summary>
        int AccessingChip => 0;

        // Device scheduler integration
        // Get chips registered for frequency-based scheduling via MachineBuilder.WithFrequency()

        /// <summary>Return all chips registered for frequency-based scheduling (MachineBuilder.WithFrequency()).</summary>
        IReadOnlyList<ScheduledChipInfo> GetScheduledChips();

        /// <summary>
        /// Gets or sets where the list of the devices comes from that the clock of the machine steps. The machine sets it.
        /// A chip that is on no other list of the bus, because the processor reaches it through another chip or a card,
        /// is found through this one. A bus without a machine around it has none.
        /// </summary>
        ClockedDeviceSource? ClockedDevices
        {
            get => null;
            set { }
        }

        /// <summary>
        /// Gets the clocks and interrupt lines given in the machine's fluent chain, or <see langword="null"/>
        /// for a bus made another way. The machine puts them to work with <c>MachineBase.ConnectBoard()</c>.
        /// </summary>
        BoardWiring? Wiring => null;

        /// <summary>Sets the bus endianness used by the multi-byte read / write helpers.</summary>
        /// <remarks>Affects <c>ReadMemory16</c> / <c>ReadMemory32</c> / <c>WriteMemory16</c> / <c>WriteMemory32</c>. Single-byte access is unaffected. Endianness is a machine-wide invariant — usually set once during bus construction.</remarks>
        /// <param name="bigEndian">Either <see cref="Endian.LittleEndian"/> or <see cref="Endian.BigEndian"/>.</param>
        void SetEndian(Endian bigEndian);

        /// <summary>Get the currently configured bus endianness.</summary>
        Endian GetEndian();

        /// <summary>Write a word to a word-addressed memory location (ND-100 32W convention). When <paramref name="isByte"/> is true, only the low byte is touched.</summary>
        void WriteMemory32W(uint pa, ushort value, bool isByte = false);

        /// <summary>Read a word from a word-addressed memory location (ND-100 32W convention). When <paramref name="isByte"/> is true, only the low byte is meaningful.</summary>
        ushort ReadMemory32W(uint pa, bool isByte = false);
    }
}
