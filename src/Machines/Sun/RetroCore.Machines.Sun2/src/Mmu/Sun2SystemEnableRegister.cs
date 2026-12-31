//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun2.Mmu
{
    /// <summary>
    /// Register map of the Sun-2 system-enable register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The 16-bit register sits at FC=3 byte addresses 0x0E (high byte) and
    /// 0x0F (low byte); the chip's window starts at 0x0E, so the rows are
    /// offsets 0 and 1. Every flag this code names is in the low byte.
    /// Reads change nothing; a write raises the register's Written event.
    /// </remarks>
    public enum Sun2SystemEnableRegisterMap
    {
        /// <summary>
        /// High byte of the register.
        /// </summary>
        [System.ComponentModel.Description("System enable, high byte (FC=3 0x0E) -- no bit here is named in this code")]
        [ChipRegisterBits(Access = RegisterAccess.ReadWrite)]
        High = 0,

        /// <summary>
        /// Low byte of the register: boot state and the interrupt enables.
        /// </summary>
        [System.ComponentModel.Description("System enable, low byte (FC=3 0x0F) -- boot state, EN.INT and the three software interrupt requests")]
        [ChipRegisterBits(typeof(Sun2SystemEnableBits), Access = RegisterAccess.ReadWrite)]
        Low = 1,
    }

    /// <summary>
    /// Bits of the Sun-2 system-enable low byte, as named by the
    /// <c>Flag*</c> constants on <see cref="Sun2SystemEnableRegister"/>.
    /// </summary>
    /// <remarks>
    /// Bits 0, 4 and 5 are left out: nothing in this code names them.
    /// </remarks>
    [Flags]
    public enum Sun2SystemEnableBits : byte
    {
        /// <summary>
        /// Bit 1 -- EN.INT1.
        /// </summary>
        [System.ComponentModel.Description("EN.INT1: software interrupt request on level 1 (held while set)")]
        SoftInt1 = 1 << 1,

        /// <summary>
        /// Bit 2 -- EN.INT2.
        /// </summary>
        [System.ComponentModel.Description("EN.INT2: software interrupt request on level 2 (held while set)")]
        SoftInt2 = 1 << 2,

        /// <summary>
        /// Bit 3 -- EN.INT3.
        /// </summary>
        [System.ComponentModel.Description("EN.INT3: software interrupt request on level 3 (held while set)")]
        SoftInt3 = 1 << 3,

        /// <summary>
        /// Bit 6 -- EN.INT.
        /// </summary>
        [System.ComponentModel.Description("EN.INT: enable all interrupts")]
        EnableInterrupts = 1 << 6,

        /// <summary>
        /// Bit 7 -- BOOTn.
        /// </summary>
        [System.ComponentModel.Description("BOOTn: 1 = normal, 0 = boot state (supervisor program accesses go to the boot PROM)")]
        NotBoot = 1 << 7,
    }

    /// <summary>
    /// Sun-2 FC=3 system-enable register (SYSENABLE). Holds the machine's master
    /// enables, and — the part that matters for booting — the <b>boot state</b> bit.
    /// </summary>
    /// <remarks>
    /// <para>Decode follows the legacy emulator (<c>SunDevices.cs:55-58, 258-264</c>):
    /// inside FC=3 control space a register is selected by address bit A3 set and
    /// <c>((address &gt;&gt; 1) &amp; 7)</c>; selector 7 is SYSENABLE, giving byte addresses
    /// <c>0x0E</c> / <c>0x0F</c>.</para>
    /// <para><b>BOOTn (bit 7)</b> is documented in the legacy source as
    /// "Boot State. 0 = Boot, 1 = Normal" (<c>SunDevices.cs:304-307</c>). The register
    /// powers up at zero (<c>SunDevices.cs:240</c>), so the machine starts in boot
    /// state: while it is clear, every supervisor-program access is redirected into the
    /// boot PROM. The PROM clears boot state itself, early in POST, by writing bit 7
    /// here — after which the MMU takes over. <see cref="Sun2BootTranslator"/> reads
    /// <see cref="BootState"/> to implement that redirect.</para>
    /// <para><b>Interrupt bits.</b> Bit 6 (EN.INT) enables all interrupts, and bits 1, 2 and 3
    /// (EN.INT1-3) request an interrupt on level 1, 2 and 3 for as long as they are set: the
    /// software interrupts. Bit names from the legacy <c>SunDevices.SystemEnableFlags</c>, the
    /// level map from the legacy <c>MachineSun2Memory.cs</c> interrupt table ("1 System enable
    /// EN.INT1, 2 System enable EN.INT2, 3 Ethernet or System enable EN.INT3"). The request is a
    /// level, not a pulse: the kernel sets the bit to ask for the interrupt and its handler clears
    /// it again. Measured on SunOS 4.0.3: after mounting root the kernel sets EN.INT1 (0x00F1 to
    /// 0x00F3), and while nothing turned that bit into an interrupt it stayed set for good, the
    /// level-1 handler never ran and every process waited for ever. The register raises
    /// <see cref="Written"/> so the machine can re-evaluate its interrupt lines.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-2 SYSENABLE",
        Description = "Sun-2 system enable register (FC=3 0x0E/0x0F) -- boot state, interrupt enable and software interrupts",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-2 System Enable register")]
    [ChipRegisterMap(typeof(Sun2SystemEnableWideRegister), RegisterWidthBytes = 2, ByteOrder = RegisterByteOrder.BigEndian)]
    public sealed class Sun2SystemEnableRegister : ChipBase, IMemoryDevice
    {
        // FC=3 byte addresses for SYSENABLE (legacy: (addr>>1)&7 == 7).
        private const uint AddrHi = 0x0E;
        private const uint AddrLo = 0x0F;

        /// <summary>Boot state. 0 = boot (PROM redirected), 1 = normal. Legacy <c>SunDevices.cs:304-307</c>.</summary>
        public const byte FlagNotBoot = 1 << 7;

        /// <summary>EN.INT: enable all interrupts. Legacy <c>SunDevices.SystemEnableFlags.EN_INT</c>.</summary>
        public const byte FlagEnableInterrupts = 1 << 6;

        /// <summary>EN.INT1: software interrupt request on level 1.</summary>
        public const byte FlagSoftInt1 = 1 << 1;

        /// <summary>EN.INT2: software interrupt request on level 2.</summary>
        public const byte FlagSoftInt2 = 1 << 2;

        /// <summary>EN.INT3: software interrupt request on level 3.</summary>
        public const byte FlagSoftInt3 = 1 << 3;

        private ushort _value;
        private ushort _memoryType;

        /// <summary>Raised after every write to the register, so the machine can re-evaluate its interrupt lines.</summary>
        public event Action? Written;

        /// <summary>Construct the register in its power-on state: everything disabled, boot state active.</summary>
        public Sun2SystemEnableRegister()
        {
            Name = "Sun-2 SYSENABLE";
        }

        /// <summary>Raw 16-bit register value. Test / diagnostic accessor.</summary>
        public ushort Value
        {
            get => _value;
            set => _value = value;
        }

        /// <summary>
        /// True while the machine is in BOOT state, i.e. supervisor-program accesses
        /// must be redirected to the boot PROM.
        /// </summary>
        /// <value><see langword="true"/> until the PROM sets the NOTBOOT bit.</value>
        /// <remarks>
        /// Note the inversion in the hardware name: the bit is NOTBOOT, so boot state is
        /// the bit being CLEAR. Reading this property the right way round is the whole
        /// point of exposing it rather than the raw value.
        /// </remarks>
        public bool BootState => (_value & FlagNotBoot) == 0;

        /// <summary>True while EN.INT is set, so interrupts reach the CPU.</summary>
        public bool InterruptsEnabled => (_value & FlagEnableInterrupts) != 0;

        /// <summary>
        /// The highest level whose software interrupt bit is set: 3, 2, 1, or 0 when none is.
        /// </summary>
        public int SoftwareInterruptLevel
        {
            get
            {
                if ((_value & FlagSoftInt3) != 0) return 3;
                if ((_value & FlagSoftInt2) != 0) return 2;
                if ((_value & FlagSoftInt1) != 0) return 1;
                return 0;
            }
        }

        /// <inheritdoc/>
        public override void Reset() => _value = 0;

        /// <inheritdoc/>
        public uint StartAddress => AddrHi;
        /// <inheritdoc/>
        public uint EndAddress => AddrLo;
        /// <inheritdoc/>
        public uint Size => 2;
        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == AddrHi || address == AddrLo;

        /// <inheritdoc/>
        public byte ReadByte(uint address)
        {
            if (address == AddrHi) return (byte)(_value >> 8);
            return (byte)(_value & 0xFF);
        }

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            if (address == AddrHi) _value = (ushort)((_value & 0x00FF) | (value << 8));
            else _value = (ushort)((_value & 0xFF00) | value);
            Written?.Invoke();
        }
    }
}
