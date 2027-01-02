//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Machines.Sun3.Mmu
{
    /// <summary>
    /// Register map of the Sun-3 Enable register for the Cli chip browser.
    /// </summary>
    /// <remarks>
    /// The whole FC=3 type 0x4 window answers with the one Enable byte, so a
    /// single row at offset 0 (the window start) reads it.
    /// </remarks>
    public enum Sun3EnableRegisterMap
    {
        /// <summary>
        /// The 8-bit Enable byte.
        /// </summary>
        [System.ComponentModel.Description("Boot mode, cache, video, floating point and device access to memory")]
        [ChipRegisterBits(typeof(Sun3EnableBits), Access = RegisterAccess.ReadWrite)]
        Enable = 0,
    }

    /// <summary>
    /// Bits of the Sun-3 Enable register, as named by the
    /// <see cref="Sun3EnableRegister"/> <c>ENA_*</c> constants.
    /// </summary>
    [System.Flags]
    public enum Sun3EnableBits : byte
    {
        /// <summary>
        /// Bit 0 -- diagnostic mode.
        /// </summary>
        [System.ComponentModel.Description("The diagnostic switch is on (read only)")]
        Diag = 1 << 0,

        /// <summary>
        /// Bit 3 -- video enable.
        /// </summary>
        [System.ComponentModel.Description("The picture goes to the monitor")]
        Video = 1 << 3,

        /// <summary>
        /// Bit 4 -- cache enable.
        /// </summary>
        [System.ComponentModel.Description("The cache outside the processor is on")]
        Cache = 1 << 4,

        /// <summary>
        /// Bit 5 -- system DVMA enable.
        /// </summary>
        [System.ComponentModel.Description("Devices may reach memory through the MMU")]
        SystemDvma = 1 << 5,

        /// <summary>
        /// Bit 6 -- floating-point processor present.
        /// </summary>
        [System.ComponentModel.Description("The 68881 floating point chip is on")]
        Fpp = 1 << 6,

        /// <summary>
        /// Bit 7 -- not boot mode.
        /// </summary>
        [System.ComponentModel.Description("1 = normal, 0 = supervisor instructions come from the boot PROM")]
        NotBoot = 1 << 7,

        /// <summary>
        /// Floating point accelerator board on.
        /// </summary>
        [System.ComponentModel.Description("Floating point accelerator board on")]
        Fpa = 1 << 1,

        /// <summary>
        /// Writes to the screen part of memory also go to the video memory.
        /// </summary>
        [System.ComponentModel.Description("Writes to the screen part of memory also go to the video memory")]
        VideoCopy = 1 << 2,
    }

    /// <summary>
    /// Sun-3 system Enable register -- FC=3 control space, register type
    /// <c>0x4</c> (upper nibble of the 32-bit FC=3 address). Owns the
    /// 8-bit Enable byte and raises an event on every NOTBOOT-bit transition
    /// so the machine can flip the CPU's MMU translator between PROM-bypass
    /// and MMU-mediated paths.
    /// </summary>
    /// <remarks>
    /// <para>Bit layout (Sun-3 Architecture Manual, Revision 2.0, page 12, section 4.8; SunOS 4.1.3 <c>sys/sun3/enable.h</c>):</para>
    /// <list type="bullet">
    ///   <item><description>Bit 7 <c>ENA_NOTBOOT</c> -- when 0, FC=6 supervisor instruction fetches bypass the MMU and read directly from PROM. When 1, MMU translates as normal.</description></item>
    ///   <item><description>Bit 6 <c>ENA_FPP</c> -- floating-point processor present.</description></item>
    ///   <item><description>Bit 5 <c>ENA_SDVMA</c> -- system DVMA enable.</description></item>
    ///   <item><description>Bit 4 <c>ENA_CACHE</c> -- instruction cache enable.</description></item>
    ///   <item><description>Bit 3 <c>ENA_VIDEO</c> -- video subsystem enable (Sun-3 PROM sets it once display init is complete; the machine forwards this to the bwtwo).</description></item>
    ///   <item><description>Bit 0 <c>ENA_DIAG</c> -- diagnostic mode. Read-only from software writes (the bit comes from a front-panel jumper on real silicon).</description></item>
    /// </list>
    ///
    /// <para>A write leaves the DIAG bit alone, because it reads back the external switch
    /// (page 12, EN.DIAG):</para>
    /// <code>
    /// _enableReg = (byte)((oldEnable AND ENA_DIAG) OR (value AND NOT ENA_DIAG));
    /// </code>
    /// <para>The DIAG bit is sticky -- software writes cannot clear or set it;
    /// only hardware reset and an external diag-toggle hook can change it.</para>
    ///
    /// <para>This chip carries the state and the bit constants only -- the
    /// "what happens when NOTBOOT toggles" policy lives in the Sun-3 machine,
    /// which subscribes to <see cref="OnNotBootChanged"/> and toggles the
    /// CPU's translator between <c>null</c> (boot mode) and the Sun3MMU
    /// instance (normal mode). Mirrors the
    /// <c>Sun4cSystemEnable.OnNotBootChanged</c> pattern in Chips.Sun.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-3 ENABLE",
        Description = "Sun-3 system Enable register (FC=3 type 0x4) -- boot mode, FPP, DVMA, cache, video and diag bits",
        Manufacturer = "Sun Microsystems",
        PartNumber = "Sun-3 Enable register")]
    [ChipRegisterMap(typeof(Sun3EnableRegisterMap))]
    public sealed class Sun3EnableRegister : ChipBase, IMemoryDevice
    {
        /// <summary>Bit 7 -- NOTBOOT. 0 = boot mode (instr fetch -> PROM), 1 = normal.</summary>
        public const byte ENA_NOTBOOT = 0x80;
        /// <summary>Bit 6 -- floating-point processor present.</summary>
        public const byte ENA_FPP = 0x40;
        /// <summary>Bit 5 -- system DVMA enable.</summary>
        public const byte ENA_SDVMA = 0x20;
        /// <summary>Bit 4 -- instruction cache enable.</summary>
        public const byte ENA_CACHE = 0x10;
        /// <summary>Bit 3 -- video subsystem enable.</summary>
        public const byte ENA_VIDEO = 0x08;
        /// <summary>Bit 0 -- diagnostic mode (read-only via software writes; sticky).</summary>
        public const byte ENA_DIAG = 0x01;

        private const uint Type4WindowBase = 0x4000_0000u;
        private const uint Type4WindowEnd = 0x4FFF_FFFFu;

        /// <summary>Delegate raised when the NOTBOOT bit transitions. The Sun-3 machine subscribes to switch the CPU's translator between PROM-bypass and MMU-mediated.</summary>
        /// <param name="inNormalMode">True when NOTBOOT became 1 (MMU-mediated), false when it became 0 (boot mode / PROM bypass).</param>
        public delegate void NotBootChangedHandler(bool inNormalMode);

        /// <summary>Fires once when bit 7 (NOTBOOT) transitions. Synchronous, must stay fast.</summary>
        public event NotBootChangedHandler? OnNotBootChanged;

        /// <summary>Delegate raised when the VIDEO bit (bit 3) transitions. The Sun-3 machine subscribes to forward the new state to the bwtwo framebuffer's <c>SetVideoEnabled</c> entry point.</summary>
        /// <param name="videoEnabled">True when bit 3 (VIDEO) became 1, false when it became 0.</param>
        public delegate void VideoEnabledChangedHandler(bool videoEnabled);

        /// <summary>
        /// Fires once on every VIDEO bit (bit 3) transition. Verbatim port of
        /// the legacy callback path at
        /// <c>Emulated.Machines/Sun/Sun3/MachineSun3Memory.cs:2540-2544</c>
        /// where any change to the Enable register forwards the new VIDEO
        /// state to the display adapter via <c>SetVideoEnabled</c>. The PROM
        /// writes Enable=0xA8 (NOTBOOT|SDVMA|VIDEO) once display init is
        /// complete; without this propagation the bwtwo would stay disabled
        /// and draw nothing.
        /// </summary>
        public event VideoEnabledChangedHandler? OnVideoEnabledChanged;

        private byte _reg;
        private ushort _memoryType;

        /// <summary>Construct the register in cold-boot state (Enable = 0; boot mode active; no enables set).</summary>
        public Sun3EnableRegister()
        {
            Name = "Sun-3 ENABLE";
            Reset();
        }

        /// <summary>Power-on / hardware reset -- back to boot mode with every enable bit clear.</summary>
        public override void Reset()
        {
            byte old = _reg;
            _reg = 0;
            // Boot state: NOTBOOT=0 (boot mode). Fire the event only on a
            // genuine transition; cold-start with _reg already 0 stays silent.
            if ((old & ENA_NOTBOOT) != 0)
            {
                OnNotBootChanged?.Invoke(false);
            }
        }

        /// <summary>Raw 8-bit register value.</summary>
        public byte Register => _reg;

        /// <summary>True once the OS has set bit 7 (NOTBOOT = 1, normal MMU-mediated fetches). False during PROM boot.</summary>
        public bool NotBoot => (_reg & ENA_NOTBOOT) != 0;

        /// <summary>True when bit 6 (FPP) is set.</summary>
        public bool FppPresent => (_reg & ENA_FPP) != 0;

        /// <summary>True when bit 5 (SDVMA) is set.</summary>
        public bool SystemDvma => (_reg & ENA_SDVMA) != 0;

        /// <summary>True when bit 4 (CACHE) is set.</summary>
        public bool CacheEnabled => (_reg & ENA_CACHE) != 0;

        /// <summary>True when bit 3 (VIDEO) is set.</summary>
        public bool VideoEnabled => (_reg & ENA_VIDEO) != 0;

        /// <summary>True when bit 0 (DIAG) is set. Sticky -- writes from software cannot toggle it.</summary>
        public bool DiagMode => (_reg & ENA_DIAG) != 0;

        // ── IMemoryDevice ───────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => Type4WindowBase;

        /// <inheritdoc/>
        public uint EndAddress => Type4WindowEnd;

        /// <inheritdoc/>
        public uint Size => Type4WindowEnd - Type4WindowBase + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => ((address >> 28) & 0xF) == 0x4;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => _reg;

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            byte old = _reg;
            // The DIAG bit reads back the switch (Sun-3 Architecture Manual, page 12): a write keeps it.
            _reg = (byte)((old & ENA_DIAG) | (value & unchecked((byte)~ENA_DIAG)));

            bool oldNotBoot = (old & ENA_NOTBOOT) != 0;
            bool newNotBoot = (_reg & ENA_NOTBOOT) != 0;
            if (oldNotBoot != newNotBoot)
            {
                OnNotBootChanged?.Invoke(newNotBoot);
            }

            // VIDEO bit (bit 3) propagation -- verbatim port of legacy
            // MachineSun3Memory.cs:2540-2544. The legacy code fires when
            // ANY enable bit changes ((oldEnable ^ _enableReg) != 0); we
            // fire only on the VIDEO transition because the bwtwo's
            // SetVideoEnabled is idempotent and only the VIDEO bit affects
            // the display. Edge-triggered to keep the chip-side path quiet
            // when the PROM rewrites Enable with the same VIDEO state.
            bool oldVideo = (old & ENA_VIDEO) != 0;
            bool newVideo = (_reg & ENA_VIDEO) != 0;
            if (oldVideo != newVideo)
            {
                OnVideoEnabledChanged?.Invoke(newVideo);
            }
        }
    }
}
