//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Zilog.SCC.Z8530;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Sun-3 UART Bypass register -- FC=3 control space, register type
    /// <c>0xF</c> (upper nibble of the 32-bit FC=3 address). Direct access
    /// path to the console SCC (zs0 at OBIO <c>0x020000</c>) that the PROM
    /// uses to talk to the serial console before the MMU is fully programmed.
    /// </summary>
    /// <remarks>
    /// <para>Register type 0xF, "UART bypass": an optional path in Control Space to the UART
    /// (Sun-3 Architecture Manual, Revision 2.0, page 6, section 4.1; SunOS 4.1.3
    /// <c>sys/sun3/mmu.h</c>, UART_BYPASS). What it does:</para>
    /// <code>
    /// case 0xF: // UART Bypass -- direct access to zs0 at obio 0x020000
    ///     return _sccConsole.Read(OBIO_ZS0 OR (address AND 0xF));
    /// </code>
    /// <para>The bypass window forwards reads / writes to the console SCC at
    /// the matching low-nibble offset within the SCC's 16-byte register
    /// window. PROM early-POST output (before the MMU PTEs that map the SCC
    /// at VA 0x0FFFE000 are installed) is routed through this path. Without
    /// it, those bytes silently no-op against the FC=3 default 0xFF policy.</para>
    ///
    /// <para>The chip wrapper claims every FC=3 address whose upper 4 bits
    /// decode to <c>0xF</c>; the low 4 bits select the SCC register (A2 =
    /// channel select, A1 = data/control), matching the Sun layout (ChB at
    /// A2=0, ChA at A2=1) wired in <see cref="Sun3Machine"/>.</para>
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // No [ChipRegisterMap] on purpose. This window is a pass-through to the
    // console Z8530 SCC, whose control ports reach WR/RR registers through a
    // register pointer written first (indirect access). A flat offset table
    // cannot name those registers; use the SCC's own indirect map
    // (`chip.read "Z8530 SCC" RR0 --channel N`) instead. PeekByte is still
    // overridden below so a raw `chip.read` of this window does not pop the
    // SCC's receive FIFO or move its register pointer.
    [Chip(0,
        Name = "Sun-3 UART-Bypass (zs0)",
        Description = "Sun-3 UART bypass (FC=3 type 0xF) -- direct path to the console Z8530 SCC used by the PROM before the MMU maps it",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 UART Bypass")]
    public sealed class Sun3UartBypassRegister : ChipBase, IMemoryDevice
    {
        // Register type 0xF lives in the upper-nibble window
        // 0xF0000000..0xFFFFFFFF (FC=3 address). The chip claims any
        // address whose upper 4 bits decode to 0xF.
        private const uint TypeFWindowBase = 0xF000_0000u;
        private const uint TypeFWindowEnd = 0xFFFF_FFFFu;

        /// <summary>OBIO base of the console SCC (zs0). Matches the wiring in <see cref="Sun3Machine"/>.</summary>
        private const uint Obio_Zs0 = 0x0002_0000u;

        private readonly Z8530SCC _sccConsole;
        private ushort _memoryType;

        /// <summary>
        /// Construct the bypass wrapper bound to the console SCC chip
        /// (<c>zs0</c>). The wrapper forwards reads / writes to the SCC at
        /// OBIO_ZS0 OR (address AND 0xF).
        /// </summary>
        /// <param name="sccConsole">The console SCC chip instance the wrapper forwards bus cycles to.</param>
        public Sun3UartBypassRegister(Z8530SCC sccConsole)
        {
            _sccConsole = sccConsole;
            Name = "Sun-3 UART-Bypass (zs0)";
        }

        /// <summary>
        /// Hardware reset -- the bypass wrapper itself holds no state. The
        /// console SCC is reset by the machine's own <c>Reset()</c> call so
        /// this is a no-op here (avoids double-resetting the SCC, which
        /// would happen if the machine and the wrapper both did it).
        /// </summary>
        public override void Reset()
        {
            // No-op -- see remarks.
        }

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => TypeFWindowBase;

        /// <inheritdoc/>
        public uint EndAddress => TypeFWindowEnd;

        /// <inheritdoc/>
        public uint Size => TypeFWindowEnd - TypeFWindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0xF;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            // Mirror legacy MachineSun3Memory.cs:2513:
            //   return _sccConsole.Read(OBIO_ZS0 | (address & 0xF));
            // The new SCC chip exposes the bus surface via IMemoryDevice.ReadByte
            // rather than a legacy Read(uint) helper.
            return _sccConsole.ReadByte(Obio_Zs0 | (address & 0xF));
        }

        /// <summary>
        /// Debug-safe read for the chip browser: forwards to the console
        /// SCC's own peek, so the receive FIFO, the register pointer and the
        /// status latches stay as they are.
        /// </summary>
        /// <param name="address">
        /// FC=3 address; the low 4 bits pick the SCC port, as for <see cref="ReadByte"/>.
        /// </param>
        /// <returns>
        /// The byte <see cref="ReadByte"/> would return.
        /// </returns>
        public override byte PeekByte(uint address) => _sccConsole.PeekByte(Obio_Zs0 | (address & 0xF));

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // Mirror legacy MachineSun3Memory.cs:2589:
            //   _sccConsole.Write(OBIO_ZS0 | (address & 0xF), value);
            _sccConsole.WriteByte(Obio_Zs0 | (address & 0xF), value);
        }
    }
}
