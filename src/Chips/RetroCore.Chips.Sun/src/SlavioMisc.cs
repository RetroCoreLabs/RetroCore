//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported, and changed since, from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/misc/slavio_misc.c
//   (c) 2005 Fabrice Bellard, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

namespace RetroCore.Chips.Sun
{
    /*
        Sun-4m SLAVIO misc / aux register block.

        The chip bundles eight tiny register windows — each
        is 1, 2, or 4 bytes wide and lives at its own physical address. The
        OS probes them during boot, mostly to write back trivial state
        (front-panel LED pattern, modem control bits, system reset flag) or
        to clear power-fail interrupts.

        Register windows:

            APC      1 byte   — Aux Power Control (suspend / dim)
            AUX1     1 byte   — L (LED), T (TC pulse), M, E, and the D input; see below
            AUX2     1 byte   — bit 0 PWROFF, bit 1 PWRINTCLR, bit 5 PWRFAIL
            CFG      1 byte   — bit 3 PWRINTEN enables power-fail IRQ
            DIAG     1 byte   — diagnostic LED pattern
            MDM      1 byte   — modem control
            LED      2 bytes  — front-panel LED bit map
            SYSCTRL  4 bytes  — bit 0 SYS_RESET (write 1 to soft-reset),
                                 bit 1 SYS_RESETSTAT (cleared on read)

        The only event this chip emits is the power-fail IRQ (SlavioIntCtl
        IRQ source 30 → IPL 15 NMI). The
        IRQ is gated by CFG.PWRINTEN AND the active-low PWRFAIL input.

        AUX1 follows the NCR89C105 manual (Figure 6-21, page 6-47):
        L (bit 0, LED), M (bit 2, monitor/mouse mux) and E (bit 3, link test
        enable) are kept and cleared by reset; T (bit 1) is a TC pulse for the
        82077 and always reads 0; D (bit 5) is the FPY_DENSENSE input pin, read
        only; bits 7, 6 and 4 read 0.

        Bring-up port: store all register state and round-trip reads/writes;
        fire <see cref="OnPowerFailIrq"/> on the gated power-fail input. The OS
        probing path is exercised. Writing SYS_RESET raises OnSoftwareReset,
        and the machine resets the whole system (NCR89C105 manual page 6-35);
        a machine that does not subscribe does not reset.

        Reference: NCR89C105 manual, chapter 6.
    */

    /// <summary>
    /// Sun-4m SLAVIO misc chip — eight tiny register windows (APC, AUX1,
    /// AUX2, CFG, DIAG, MDM, LED, SYSCTRL). Round-trip register state,
    /// power-fail IRQ event.
    /// </summary>
    public sealed class SlavioMisc
    {
        // AUX1, NCR89C105 Figure 6-21.
        private const byte Aux1Led = 0x01;
        private const byte Aux1Tc = 0x02;
        private const byte Aux1MonitorMouseMux = 0x04;
        private const byte Aux1LinkTestEnable = 0x08;
        private const byte Aux1DensitySense = 0x20;
        private const byte Aux1StoredBits = Aux1Led | Aux1MonitorMouseMux | Aux1LinkTestEnable;

        // Other register bit constants
        private const byte Aux2PwrOff = 0x01;
        private const byte Aux2PwrIntClr = 0x02;
        private const byte Aux2PwrFail = 0x20;
        private const byte CfgPwrIntEn = 0x08;
        private const byte SysReset = 0x01;
        private const byte SysResetStat = 0x02;

        /// <summary>APC (Aux Power Control) — 1 byte.</summary>
        public byte Apc;

        /// <summary>AUX1 — 1 byte. The stored bits only: L, M and E (the TC pulse and the density input are not stored).</summary>
        public byte Aux1;

        /// <summary>AUX2 — 1 byte. Bit 0 PWROFF, bit 1 PWRINTCLR, bit 5 PWRFAIL (active-low input).</summary>
        public byte Aux2;

        /// <summary>CFG — 1 byte. Bit 3 PWRINTEN enables power-fail IRQ.</summary>
        public byte Cfg;

        /// <summary>DIAG — 1 byte, diagnostic LED pattern.</summary>
        public byte Diag;

        /// <summary>MDM — 1 byte, modem control.</summary>
        public byte Mdm;

        /// <summary>LED — 2 bytes, front-panel LED bit map.</summary>
        public ushort Led;

        /// <summary>SYSCTRL — 4 bytes. Bit 0 SYS_RESET (write 1 to soft-reset), bit 1 SYS_RESETSTAT (clear-on-read).</summary>
        public uint SysCtrl;

        /// <summary>Active state of the PWRFAIL input pin (active high here; mapped into Aux2 bit 5).</summary>
        public bool PowerFailing;

        /// <summary>Human-readable name for trace / debugger UIs.</summary>
        public string Name { get; set; } = "SlavioMisc";

        // ── Events ──────────────────────────────────────────────────────

        /// <summary>Named delegate raised when the power-fail IRQ asserts or deasserts.</summary>
        public delegate void PowerFailIrqHandler(bool asserted);

        /// <summary>Fires whenever the gated power-fail IRQ output changes. Machine routes to <c>SlavioIntCtl.SetIrq(30, ...)</c> (IRQ source 30 → IPL 15 NMI).</summary>
        public event PowerFailIrqHandler? OnPowerFailIrq;

        /// <summary>
        /// Named delegate raised when software writes the SR bit of the system control register.
        /// </summary>
        public delegate void SoftwareResetHandler();

        /// <summary>
        /// Fires when the SR bit (bit 0) of the system control register is written with 1.
        /// </summary>
        /// <remarks>
        /// NCR89C105 manual page 6-35, Figure 6-6: SR "generates the equivalent of a power-on
        /// reset", and the reset "will put the entire system into a known state. The system
        /// processor as well as all I/O devices and state machines will be reset. It is not
        /// possible to reset part of the system". The chip cannot do that itself, so the machine
        /// that owns the chip resets everything on this event.
        /// </remarks>
        public event SoftwareResetHandler? OnSoftwareReset;

        /// <summary>
        /// Named delegate raised when software writes 1 to the T bit of AUX1.
        /// </summary>
        public delegate void TerminalCountPulseHandler();

        /// <summary>
        /// Fires when AUX1 is written with T = 1.
        /// </summary>
        /// <remarks>
        /// NCR89C105 manual page 6-47, Figure 6-21: a 1 in T sends a 4-clock terminal count pulse
        /// to the 82077 floppy controller. The chip has no floppy of its own, so the machine that
        /// owns both wires this event to the controller's terminal count input.
        /// </remarks>
        public event TerminalCountPulseHandler? OnTerminalCountPulse;

        /// <summary>
        /// Level of the FPY_DENSENSE pin, which AUX1 bit 5 (D) reflects. The manual does not say
        /// what the pin reads with no drive attached, so it stays false until a drive sets it.
        /// </summary>
        public bool HighDensitySense { get; set; }

        private bool _irqRaised;

        /// <summary>Construct a fresh SLAVIO misc chip, all registers cleared.</summary>
        public SlavioMisc()
        {
            Reset();
        }

        /// <summary>Hardware reset — all registers cleared.</summary>
        public void Reset()
        {
            Apc = 0;
            Aux1 = 0;
            Aux2 = 0;
            Cfg = 0;
            Diag = 0;
            Mdm = 0;
            Led = 0x7F;            // bring-up value: led starts at 0x7F (all LEDs lit)
            SysCtrl = 0;
            PowerFailing = false;
            if (_irqRaised)
            {
                _irqRaised = false;
                OnPowerFailIrq?.Invoke(false);
            }
        }

        // ── Power-fail input ────────────────────────────────────────────

        /// <summary>Drive the PWRFAIL input pin. Updates Aux2 bit 5 and re-evaluates the gated IRQ.</summary>
        public void SetPowerFail(bool failing)
        {
            PowerFailing = failing;
            if (failing) Aux2 |= Aux2PwrFail;
            else Aux2 &= unchecked((byte)~Aux2PwrFail);
            UpdateIrq();
        }

        private void UpdateIrq()
        {
            bool raised = PowerFailing && (Cfg & CfgPwrIntEn) != 0
                          && (Aux2 & Aux2PwrIntClr) == 0;
            if (raised != _irqRaised)
            {
                _irqRaised = raised;
                OnPowerFailIrq?.Invoke(raised);
            }
        }

        // ── Per-register accessors ──────────────────────────────────────

        /// <summary>Read APC register. Single byte at its own physical address (0x6A000000).</summary>
        public byte ReadApc() => Apc;

        /// <summary>Write APC.</summary>
        public void WriteApc(byte value) => Apc = value;

        /// <summary>Read AUX1.</summary>
        public byte ReadAux1() => (byte)(Aux1 | (HighDensitySense ? Aux1DensitySense : 0));

        /// <summary>Write AUX1. L, M and E are stored; T raises a terminal count pulse and is not stored; D and the unused bits ignore the write.</summary>
        public void WriteAux1(byte value)
        {
            Aux1 = (byte)(value & Aux1StoredBits);
            if ((value & Aux1Tc) != 0)
            {
                OnTerminalCountPulse?.Invoke();
            }
        }

        /// <summary>Read AUX2.</summary>
        public byte ReadAux2() => Aux2;

        /// <summary>Write AUX2. PWRINTCLR (bit 1) acks the power-fail IRQ.</summary>
        public void WriteAux2(byte value)
        {
            // PWRFAIL (bit 5) is an input pin, not host-writable.
            byte writableBits = (byte)(Aux2PwrOff | Aux2PwrIntClr);
            Aux2 = (byte)((Aux2 & ~writableBits) | (value & writableBits));
            UpdateIrq();
        }

        /// <summary>Read CFG.</summary>
        public byte ReadCfg() => Cfg;

        /// <summary>Write CFG. Bit 3 PWRINTEN gates the power-fail IRQ.</summary>
        public void WriteCfg(byte value)
        {
            Cfg = value;
            UpdateIrq();
        }

        /// <summary>Read DIAG.</summary>
        public byte ReadDiag() => Diag;

        /// <summary>Write DIAG.</summary>
        public void WriteDiag(byte value) => Diag = value;

        /// <summary>Read MDM.</summary>
        public byte ReadMdm() => Mdm;

        /// <summary>Write MDM.</summary>
        public void WriteMdm(byte value) => Mdm = value;

        /// <summary>Read LED (2 bytes).</summary>
        public ushort ReadLed() => Led;

        /// <summary>Write LED (2 bytes).</summary>
        public void WriteLed(ushort value) => Led = value;

        /// <summary>
        /// Read SYSCTRL (4 bytes). SYS_RESETSTAT is cleared after a real read.
        /// </summary>
        /// <param name="peek">
        /// True for a debugger read: the value is the same, and SYS_RESETSTAT stays set.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public uint ReadSysCtrl(bool peek = false)
        {
            uint val = SysCtrl;
            if (!peek)
            {
                SysCtrl &= ~(uint)SysResetStat;
            }
            return val;
        }

        /// <summary>
        /// Write SYSCTRL. Writing 1 to SR (bit 0) is a software reset of the whole system.
        /// </summary>
        /// <remarks>
        /// SR is self-clearing and always reads 0; RS (bit 1) is set to 1 after a software reset
        /// (NCR89C105 manual page 6-35). <see cref="OnSoftwareReset"/> tells the machine to reset
        /// everything; a machine that resets this chip with the rest clears RS through
        /// <see cref="Reset"/>, and then calls <see cref="MarkSoftwareReset"/>.
        /// </remarks>
        /// <param name="value">
        /// The value written.
        /// </param>
        public void WriteSysCtrl(uint value)
        {
            if ((value & SysReset) != 0)
            {
                SysCtrl |= SysResetStat;
                OnSoftwareReset?.Invoke();
            }
        }

        /// <summary>
        /// Sets RS (bit 1), which tells software that the last reset was a software reset.
        /// </summary>
        /// <remarks>
        /// For the machine to call after it has reset the system on <see cref="OnSoftwareReset"/>:
        /// the system reset clears this chip with the rest, and the manual says RS reads 1 after
        /// a software reset (NCR89C105 manual page 6-35).
        /// </remarks>
        public void MarkSoftwareReset()
        {
            SysCtrl |= SysResetStat;
        }
    }
}
