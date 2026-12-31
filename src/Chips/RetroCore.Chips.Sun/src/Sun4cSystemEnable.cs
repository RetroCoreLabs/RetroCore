//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Sun-4c System Enable Register — single 8-bit register accessed through
    /// the SPARC control space (ASI 0x02, VA bits 31:28 = 0x4). Drives the
    /// machine's boot-mode gate, DVMA gate, external-cache enable, and
    /// software-reset gate.
    /// </summary>
    /// <remarks>
    /// <para>Bit layout (S4 Chip Set PDF p11, p81-82; spec section 2):</para>
    /// <list type="bullet">
    ///   <item><description>Bit 7 — <c>ENA_NOTBOOT</c>: 0 = boot mode (supervisor instruction fetches bypass the MMU and read PROM), 1 = normal MMU-mediated fetches.</description></item>
    ///   <item><description>Bit 5 — <c>ENA_SDVMA</c>: enable system DVMA (DMA accesses below 16 MiB go through the MMU).</description></item>
    ///   <item><description>Bit 4 — <c>ENA_CACHE</c>: enable external cache.</description></item>
    ///   <item><description>Bit 2 — <c>ENA_RESET</c>: 1 = reset the system (asserts SBRESET). The machine does it, see <see cref="OnSoftwareReset"/>.</description></item>
    /// </list>
    ///
    /// <para>This chip carries the state and the bit constants only — the
    /// "what happens when NOTBOOT is clear" logic lives in the Sun-4c
    /// machine's instruction-fetch path, which checks <see cref="NotBoot"/>
    /// before consulting the MMU. Keeping the policy out of the chip lets
    /// tests exercise pure register semantics without faking the MMU or PROM.</para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-4c System Enable Register",
        Description = "8-bit system enable / boot-mode / DVMA / cache / soft-reset gate, control space",
        Manufacturer = "Sun Microsystems",
        PartNumber = "ENA",
        Year = 1989)]
    [ChipIndirectRegisterMap(typeof(Sun4cSystemEnableRegister))]
    public sealed class Sun4cSystemEnable : ChipBase, IIndirectRegisterFile
    {
        /// <summary>Bit 7 — Normal-mode bit. 0 = boot mode (instr fetch → PROM), 1 = normal.</summary>
        public const byte ENA_NOTBOOT = 0x80;
        /// <summary>Bit 5 — System DVMA enable.</summary>
        public const byte ENA_SDVMA = 0x20;
        /// <summary>Bit 4 — External cache enable.</summary>
        public const byte ENA_CACHE = 0x10;
        /// <summary>Bit 2 — Software reset: writing 1 resets the system.</summary>
        public const byte ENA_SWRESET = 0x04;

        private byte _reg;

        /// <summary>
        /// Named delegate raised when the NOTBOOT bit transitions. The Sun-4c
        /// machine subscribes so it can switch the instruction-fetch path from
        /// PROM-bypass to MMU-mediated translation.
        /// </summary>
        public delegate void NotBootChangedHandler(bool inNormalMode);

        /// <summary>Fires once when bit 7 (NOTBOOT) transitions. Synchronous, must stay fast.</summary>
        public event NotBootChangedHandler? OnNotBootChanged;

        /// <summary>
        /// Named delegate raised when software asks for a reset of the machine.
        /// </summary>
        public delegate void SoftwareResetHandler();

        /// <summary>
        /// Fires when bit 2 goes from 0 to 1. It comes in the middle of the store that wrote it.
        /// </summary>
        /// <remarks>
        /// "Setting ENA_RESET to one will cause a reset, and control will not be returned to the
        /// program that does so" (SPARCstation-1 Programmer's Model, Draft 8.4, page 4); "a
        /// low-to-high transition on this bit will generate a SB_RESET_" (S4 Chip Set, S4-Cache
        /// System Enable Register).
        /// </remarks>
        public event SoftwareResetHandler? OnSoftwareReset;

        /// <summary>Construct the register with a cold-boot initial value of 0 (boot mode, every other enable clear).</summary>
        public Sun4cSystemEnable()
        {
            Name = "Sun-4c System Enable";
            Reset();
        }

        /// <summary>Power-on / hardware reset → boot mode, every enable clear.</summary>
        public override void Reset()
        {
            byte old = _reg;
            _reg = 0;
            if ((old & ENA_NOTBOOT) != 0)
            {
                OnNotBootChanged?.Invoke(false);
            }
        }

        /// <summary>Raw 8-bit register value.</summary>
        public byte Register => _reg;

        /// <summary>True once the OS has set bit 7 (NOTBOOT = 1, normal MMU-mediated fetches). False during PROM boot.</summary>
        public bool NotBoot => (_reg & ENA_NOTBOOT) != 0;

        /// <summary>True when bit 5 (SDVMA) is set — DMA accesses below 16 MiB go through the MMU.</summary>
        public bool SystemDvma => (_reg & ENA_SDVMA) != 0;

        /// <summary>True when bit 4 (CACHE) is set — external cache enabled.</summary>
        public bool CacheEnabled => (_reg & ENA_CACHE) != 0;

        /// <summary>True when bit 2 (SWRESET) is set — a software reset is on its way; the reset clears it.</summary>
        public bool SoftwareResetRequested => (_reg & ENA_SWRESET) != 0;

        /// <summary>Read the raw 8-bit register value (control-space ASI 0x02 read).</summary>
        public byte Read() => _reg;

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => channel == 0 && registerIndex == 0 ? _reg : (byte)0;

        /// <summary>Write the 8-bit register (control-space ASI 0x02 write). Fires <see cref="OnNotBootChanged"/> when bit 7 transitions.</summary>
        public void Write(byte value)
        {
            byte old = _reg;
            _reg = value;
            bool oldNotBoot = (old & ENA_NOTBOOT) != 0;
            bool newNotBoot = (value & ENA_NOTBOOT) != 0;
            if (oldNotBoot != newNotBoot)
            {
                OnNotBootChanged?.Invoke(newNotBoot);
            }
            if ((value & ~old & ENA_SWRESET) != 0)
            {
                OnSoftwareReset?.Invoke();
            }
        }
    }
}
