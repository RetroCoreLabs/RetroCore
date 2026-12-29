//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Storage;
using RetroCore.Buses.ATA;
using RetroCore.Chips.Base;
using RetroCore.Devices.ATA;
using RetroCore.Chips.Ibm.Diagnostics;
using RetroCore.Chips.Ibm.Sound;
using RetroCore.Chips.Ibm.Video;
using RetroCore.Chips.Ibm.Video.Vga;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.Intel.Keyboard.I8042;
using RetroCore.Chips.Intel.PIC;
using RetroCore.Chips.Intel.PIT;
using RetroCore.Chips.Motorola.RTC.MC146818;
using RetroCore.Chips.NationalSemi;
using RetroCore.Chips.Nec.Floppy.UPD765;
using RetroCore.Chips.Yamaha;
using RetroCore.Chips.Cirrus;
using RetroCore.Common;
using RetroCore.CPU.Intelx86;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.SystemBus;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;
using RetroCore.Devices.Isa;
using RetroCore.Machines.PcFamily;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Shared base for the IBM PC/AT-class machines (<see cref="PcAt286Machine"/> with
    /// an 80286 and <see cref="PcAt386Machine"/> with an 80386). It composes a
    /// <see cref="Cpu8086"/> at the requested <see cref="CpuLevel"/> with the AT
    /// motherboard chip set over the canonical
    /// <see cref="RetroCore.SystemBus.SystemBus"/> and the fluent
    /// <see cref="MachineBuilder"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>AT topology wired today (chips that already exist):</b></para>
    /// The motherboard owns the fixed IBM PC/AT (ISA) I/O port map:
    ///  - dual cascaded <see cref="I8259"/> PIC — master <c>0x20</c>-<c>0x21</c>, slave <c>0xA0</c>-<c>0xA1</c>; the slave's INT output feeds master IRQ2, so slave IR0-7 are the system IRQ8-15.
    ///  - <see cref="I8253"/> 8254-compatible PIT at <c>0x40</c>-<c>0x43</c> (<c>0x40</c> ch0 → IRQ0 system timer, <c>0x41</c> ch1 DRAM refresh, <c>0x42</c> ch2 speaker tone, <c>0x43</c> control word).
    ///  - System Control Port B latch at <c>0x61</c> — bit 0 gates PIT ch2, bit 1 is the speaker-data enable; read-back bit 4 = DRAM-refresh toggle, bit 5 = ch2 OUT.
    ///  - dual <see cref="I8237A"/> DMA — DMA1 (8-bit, ch0-3) at <c>0x00</c>-<c>0x1F</c>, DMA2 (16-bit, ch5-7) at <c>0xC0</c>-<c>0xDF</c>; DMA page registers at <c>0x80</c>-<c>0x8F</c>.
    ///  - <see cref="MC146818"/> RTC / CMOS at <c>0x70</c> (index, bit 7 = NMI disable) / <c>0x71</c> (data), IRQ8.
    ///  - <see cref="I8042Controller"/> keyboard controller at <c>0x60</c> (data) / <c>0x64</c> (status / command), IRQ1; also drives the A20 gate and CPU reset.
    ///  - <see cref="IbmVgaCard"/> VGA at I/O <c>0x3B0</c>-<c>0x3DF</c>, owning its 256 KB planar display memory at <c>0xA0000</c>-<c>0xBFFFF</c> (CGA-text-compatible at power-up).
    ///  - NOT on the board since 2026-11-17, but ISA cards in the default card set: the hard disk and
    ///    floppy controllers (<see cref="AtFixedDiskDisketteCard"/>, card <c>atdisk</c>: IDE command block
    ///    <c>0x1F0</c>-<c>0x1F7</c> and <c>0x3F6</c>, IRQ14; the <see cref="UPD765FDC"/> at <c>0x3F0</c>-<c>0x3F5</c>
    ///    + <c>0x3F7</c>, IRQ6, DMA1 channel 2) and the second IDE channel (<see cref="SecondIdeChannelCard"/>,
    ///    card <c>ide2</c>: <c>0x170</c>-<c>0x177</c>, <c>0x376</c>, IRQ15). The machine still builds the chips
    ///    and owns the drives; the cards put them on the bus.
    ///  - <see cref="PCSpeaker"/> gated by the port-<c>0x61</c> system-control latch (no ports of its own).
    ///  - <see cref="PostCodePort"/> POST diagnostic port <c>0x80</c>.
    ///  - a board-level A20 latch (port <c>0x92</c> fast-A20) — see the A20 note below.
    /// <para><b>Memory map (per spec §6):</b></para>
    /// Address layout:
    ///  - <c>0x00000</c>-<c>0x9FFFF</c> — 640 KB conventional RAM.
    ///  - <c>0xA0000</c>-<c>0xBFFFF</c> — video RAM window (slow-path so the card observes writes).
    ///  - <c>0xC0000</c>-<c>0xDFFFF</c> — option-ROM area (VGA BIOS etc.) — not populated yet.
    ///  - <c>0xE0000</c>-<c>0xFFFFF</c> — system BIOS (the resolved image is mapped ending at <c>0xFFFFF</c>).
    ///  - <c>0x100000</c>+ — extended RAM (XMS region), sized by the variant.
    /// <para><b>CPU limitations vs the spec (documented, not bugs in this package):</b></para>
    /// One divergence from a real AT, in the shared
    /// <see cref="Cpu8086"/> and deliberately not patched here (they would affect the
    /// PC/XT machine, which POSTs fine):
    ///  - reset loads CS base = selector&lt;&lt;4 = <c>0xFFFF0</c> (the 8086 vector) rather than the 286 hidden CS base <c>0xFF0000</c> → phys <c>0xFFFFF0</c>. Boot still works because the F-segment BIOS alias carries the same reset-vector byte the 16 MB-top alias would.
    /// The A20 gate masks address bit 20 since 2026-11-08: the board OR of its sources drives the CPU's A20 line (<see cref="Cpu8086.SetA20Line"/>), which acts on every physical address the CPU puts out.
    /// <para><b>Not yet wired (AT chips not present in the ecosystem — pending):</b></para>
    /// Gaps that prevent a real AT POST:
    ///  - the 8042/8742 keyboard controller (ports <c>0x60</c>/<c>0x64</c>; drives A20 + CPU reset + IRQ1).
    ///  - the MC146818 RTC / CMOS (ports <c>0x70</c>/<c>0x71</c>, IRQ8).
    ///  - VGA (the spec runs the real VGA option ROM at <c>0xC0000</c>).
    /// </remarks>
    // Since 2026-11-18 (Ronny's decision) the ISA slots are the only place that says which cards
    // are fitted: the older settings serial-ports, adlib, ne2000, ne2000-io and ne2000-irq are no
    // machine options any more. ConfigureFromArgs still reads them from old .ini lines, and a host
    // turns old saved values into cards once (IsaCardSetup.TakeOldSettings, ApplyOldSettings).
    [MachineOption(Tab = MachineOptionTab.Controllers, Name = "mouse", Default = MouseNone, RequiresReset = false,
        Values = MouseOptionValues, ValueLabels = MouseOptionLabels, ValueDescriptions = MouseOptionDescriptions,
        Description = MouseOptionHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "tty0", Default = "terminal", RequiresReset = false,
        Values = SerialConnectionSetting.OptionValues, ValueLabels = SerialConnectionSetting.OptionValueLabels,
        ValueDescriptions = SerialConnectionSetting.OptionValueDescriptions, ValueParameters = SerialConnectionSetting.OptionValueParameters,
        Description = "What COM1 (tty0; /dev/tty1a in Xenix) is connected to: " + SerialConnectionSetting.ValuesHelp + ".")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "tty1", Default = "terminal", RequiresReset = false,
        Values = SerialConnectionSetting.OptionValues, ValueLabels = SerialConnectionSetting.OptionValueLabels,
        ValueDescriptions = SerialConnectionSetting.OptionValueDescriptions, ValueParameters = SerialConnectionSetting.OptionValueParameters,
        Description = "What COM2 (tty1; /dev/tty2a in Xenix) is connected to: " + SerialConnectionSetting.ValuesHelp + ".")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "tty2", Default = "terminal", RequiresReset = false,
        Values = SerialConnectionSetting.OptionValues, ValueLabels = SerialConnectionSetting.OptionValueLabels,
        ValueDescriptions = SerialConnectionSetting.OptionValueDescriptions, ValueParameters = SerialConnectionSetting.OptionValueParameters,
        Description = "What COM3 (tty2, the serial card set to COM3 when one is in a slot) is connected to: " + SerialConnectionSetting.ValuesHelp + ".")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = "tty3", Default = "terminal", RequiresReset = false,
        Values = SerialConnectionSetting.OptionValues, ValueLabels = SerialConnectionSetting.OptionValueLabels,
        ValueDescriptions = SerialConnectionSetting.OptionValueDescriptions, ValueParameters = SerialConnectionSetting.OptionValueParameters,
        Description = "What COM4 (tty3, the serial card set to COM4 when one is in a slot) is connected to: " + SerialConnectionSetting.ValuesHelp + ".")]
    [MachineOption(Tab = MachineOptionTab.Media, Name = "cdrom", Default = "false", Kind = MachineOptionKind.Bool,
        Description = "Fit an IDE CD-ROM drive (ATAPI) as master of the second IDE channel (ports 0x170-0x177 and 0x376, IRQ 15). An .iso image, or a .cue sheet with its BIN files (data and audio tracks), goes in it through the cdrom drive slot. Changing it resets the machine.")]
    // The NE2000 network card (Ne2000Card) is in slot 2 of the default card list
    // (PcAtDefaultCards; Ronny's decision of 2026-11-16); its jumpers are set in the card list.
    // Its PROM's station address is a machine setting, as it is not a jumper.
    [MachineOption(Tab = MachineOptionTab.Cards, Name = "ne2000-mac", Default = Ne2000DefaultMacChoice, Values = "default|custom",
        ValueLabels = "default=Default (00:00:1B and random bytes)|custom=Your own address",
        ValueDescriptions = "default=" + Ne2000DefaultMacText + "; each NE2000 has its own. The configuration window and isa.slots show it.|custom=Six bytes in hex; two machines on one network need different addresses.",
        // One field for the six bytes, with a "New random address" button that keeps Novell's
        // prefix 00:00:1B (the prefix of Ne2000StationAddresses; 2026-11-18, Ronny's request).
        // The text is the same as with the six fields it replaced: custom:XX:XX:XX:XX:XX:XX.
        ValueParameters = "custom=address:Station address:address:00001B",
        Description = "The station (MAC) address in the NE2000's PROM: default (" + Ne2000DefaultMacText + "), or custom:XX:XX:XX:XX:XX:XX with six hex bytes. Changing it resets the machine.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.Net, Default = "none",
        Values = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValues,
        ValueLabels = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueLabels,
        ValueDescriptions = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueDescriptions,
        ValueParameters = RetroCore.Machines.Base.Network.HostNetworkOptions.NetValueParameters,
        RequiresReset = false,
        Description = "Host networking for the NE2000 card: none = no wire (transmits dropped); pcap = bridge a real host adapter (needs a pcap driver; pick the adapter with net-device)."
            + RetroCore.Machines.Base.Network.HostNetworkOptions.PcapHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetDevice, Default = "",
        RequiresReset = false,
        DynamicValues = "ethernet-adapters",
        Description = "When net=pcap, the host adapter to bind to; pick from the live list the host provides (its real network adapters); empty binds the first available adapter.")]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetCard, Default = "",
        RequiresReset = false,
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetCardHelp)]
    [MachineOption(Tab = MachineOptionTab.Ports, Name = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForward, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PortForwards, RequiresReset = false,
        ValueCheck = typeof(RetroCore.Machines.Base.Network.PortForwardRuleCheck),
        Description = RetroCore.Machines.Base.Network.HostNetworkOptions.NetForwardHelp)]
    public abstract partial class PcAtMachineBase : PcFamilyMachineBase, IGraphicsMachine, IInputMachine, IAudioMachine, IConfigurableMachine
    {
        // ── Hardware constants ──────────────────────────────────────────────

        /// <summary>Start of extended RAM — the first byte above 1 MB.</summary>
        private const uint ExtendedRamBase = 0x100000;

        /// <summary>
        /// The machine's default for the NE2000's interrupt jumper: 2, which the AT routes to
        /// IRQ 9, as in the default card list (Ronny's decision of 2026-11-16). The card's own
        /// factory setting is IRQ 3, which COM2 uses.
        /// </summary>
        private const string Ne2000DefaultIrq = "2";

        /// <summary>
        /// What the ne2000-mac setting's default gives, in words: each NE2000 its own address
        /// made once for the machine (<see cref="Ne2000StationAddresses"/>; Ronny's decision of
        /// 2026-11-16).
        /// </summary>
        private const string Ne2000DefaultMacText = "00:00:1B (Novell) and three random bytes, made once for this machine and kept";

        /// <summary>Bus name of the extended RAM range.</summary>
        private const string ExtendedRamName = "Extended RAM (XMS)";

        /// <summary>Room kept free below the top of the address space for the BIOS reset-vector alias: the largest BIOS image (128 KB).</summary>
        private const ulong BiosAliasReserveBytes = 0x20000;

        /// <summary>8254 PIT input clock — 1.193182 MHz (PC/AT standard, same as the XT).</summary>
        private const double PitClockHz = 1_193_182.0;

        /// <summary>uPD765 FDC clock: the rate the chip's timing (seeks, head load, disk rotation, byte pacing) is built for.</summary>
        private const double FdcClockHz = UPD765FDC.ClockHz;

        /// <summary>MC6845/CRTC character clock used for video timing.</summary>
        // VGA character clock (~28.322 MHz dot clock / 9). Kept BELOW the CPU clock so the
        // device scheduler ticks the card on a sensible divider rather than every CPU cycle.
        private const double VideoClockHz = 3_146_000.0;

        /// <summary>
        /// Rate the MC146818 RTC is ticked at by the scheduler. The chip drives its own timing off
        /// the emulated nanoseconds in the <c>SchedulerTick</c>, so this only sets the granularity:
        /// it must be at least the maximum periodic-interrupt rate (8192 Hz). 16384 Hz gives clean
        /// resolution for every rate-select setting plus the once-per-second clock advance.
        /// </summary>
        private const double RtcClockHz = 16_384.0;

        /// <summary>
        /// Clock of the two 8237 DMA controllers: the AT board's 14.318181 MHz crystal divided by
        /// 3, as MAME's AT board wires them (devices/machine/at.cpp, both AM9517A at
        /// 14.318181_MHz_XTAL / 3). Not the CPU clock: since the scheduler moves by CPU cycles
        /// (2026-11-09), a controller registered at the CPU clock would be called on every cycle.
        /// </summary>
        private const double DmaClockHz = 14_318_181.0 / 3.0;

        /// <summary>Audio sample rate fed to the PC speaker + mixer.</summary>
        private const int AudioSampleRate = 44_100;

        /// <summary>Top of the conventional + BIOS legacy window (1 MB − 1).</summary>
        private const uint LegacyTop = 0xFFFFF;

        // ── Chips ───────────────────────────────────────────────────────────

        private readonly Cpu8086 _cpu;
        private readonly RetroCore.SystemBus.SystemBus _bus;
        private readonly I8259 _masterPic;
        private readonly I8259 _slavePic;
        private readonly I8253 _pit;
        private readonly I8237A _dma1;
        private readonly I8237A _dma2;
        // The device on each 8-bit DMA channel (0-3, the first 8237), or null where none is.
        // Channel 2 is the floppy controller's while the disk adapter card is in a slot.
        private readonly IDmaPeripheral?[] _dmaPeripherals = new IDmaPeripheral?[4];
        private readonly MC146818 _rtc;
        private readonly I8042Controller _kbc;
        private readonly IbmVgaCard _video;
        private readonly UPD765FDC _fdc;
        private readonly PostCodePort _postPort;
        private readonly PCSpeaker _speaker;
        private readonly SoundMixer _mixer;

        /// <summary>
        /// The mouse setting's choices: no mouse, or a Microsoft serial mouse on COM1 or COM2.
        /// </summary>
        internal const string MouseOptionValues = "none|com1|com2";

        /// <summary>
        /// The mouse setting's value for no mouse.
        /// </summary>
        internal const string MouseNone = "none";

        /// <summary>
        /// The mouse setting's value for a mouse on COM1.
        /// </summary>
        internal const string MouseCom1 = "com1";

        /// <summary>
        /// The plain-words name of each mouse choice, for the dropdown.
        /// </summary>
        internal const string MouseOptionLabels =
            "none=No mouse|com1=Microsoft serial mouse on COM1|com2=Microsoft serial mouse on COM2";

        /// <summary>
        /// What each mouse choice does, under its name in the dropdown.
        /// </summary>
        internal const string MouseOptionDescriptions =
            "none=No mouse is plugged in; the serial ports are what tty0 to tty3 say." +
            "|com1=A two-button Microsoft serial mouse, moved by this computer's mouse, is plugged into COM1 (0x3F8, IRQ 4)." +
            "|com2=The same mouse plugged into COM2 (0x2F8, IRQ 3), leaving COM1 for a terminal or modem.";

        /// <summary>
        /// The help text of the fpu setting of the 486 boards.
        /// </summary>
        internal const string FpuOptionHelp =
            "Fit the math unit: true makes the processor a 486 DX (floating point on the chip, needed by programs such as Quake), " +
            "false leaves the 486 SX (no math unit). Floating-point errors reach IRQ 13 as on an AT (port F0h clears them). Changing it resets the machine.";

        /// <summary>
        /// The help text of the fpu setting of the plain 486 model, whose processor is the later
        /// 486 DX.
        /// </summary>
        internal const string FpuAlwaysOptionHelp =
            "The math unit. This model's processor is the later 486 DX (the one with the CPUID instruction), which always has it, " +
            "so only true is accepted. Floating-point errors reach IRQ 13 as on an AT (port F0h clears them).";

        /// <summary>
        /// The help text of the mouse setting.
        /// </summary>
        internal const string MouseOptionHelp =
            "The mouse: none, com1 or com2 (a Microsoft serial mouse on that port, moved by this computer's mouse). " +
            "It takes the port whatever its tty setting says, and the port gets its tty setting back when the mouse moves. Takes effect at once.";
        // ── ISA slots ───────────────────────────────────────────────────────
        // The IBM PC AT has "eight option (feature) slots ... Six of the slots support either the
        // advanced 16-bit or 8-bit option cards. Two support 8-bit option cards only." (IBM
        // announcement letter 184-097, 14 August 1984). ASSUMPTION, not checked in the Technical
        // Reference: the two 8-bit slots are slots 1 and 7. ASSUMPTION too: the 486 boards (plain
        // and CS4031) have the same eight slots; their own manuals are not checked yet (PCAT
        // TODO.md).
        private static readonly IsaSlotWidth[] AtSlotWidths =
        {
            IsaSlotWidth.Bits8, IsaSlotWidth.Bits16, IsaSlotWidth.Bits16, IsaSlotWidth.Bits16,
            IsaSlotWidth.Bits16, IsaSlotWidth.Bits16, IsaSlotWidth.Bits8, IsaSlotWidth.Bits16,
        };
        // ── Primary IDE/ATA channel (0x1F0-0x1F7, IRQ14) ────────────────────
        // The hard disks are on it; the disk adapter card (_diskCard) puts its ports on the bus.
        private readonly AtaBus _ideChannel;
        // The IBM AT Fixed Disk and Diskette Drive Adapter: the first IDE channel and the floppy
        // controller on a card (default card set, PcAtDefaultCards).
        private readonly AtFixedDiskDisketteCard _diskCard;

        // ── Secondary IDE/ATA channel (0x170-0x177, 0x376, IRQ15) ───────────
        // Empty unless the cdrom option fits the CD-ROM drive as its master. Its ports are on the
        // second IDE channel card (_ide2Card, default card set).
        private readonly AtaBus _ideChannel2;
        private readonly SecondIdeChannelCard _ide2Card;
        // The CD-ROM drive, or null when the cdrom option is off.
        private AtapiCdRomDevice? _cdRom;
        // The disc this machine opened for the drive, disposed when it comes out again.
        private ICdRomMedium? _cdRomDisc;

        // ── 486 DX math unit (fpu option) ───────────────────────────────────
        // The AT numeric error circuit (FERR# to IRQ 13, port F0h), present while the fpu option
        // fits the 486 DX's math unit; null otherwise.
        private PcAtMathErrorLatch? _mathErrorLatch;

        // The CPU clock for this variant (286 vs 386 differ), captured from the ctor.
        private readonly int _cpuClockHz;

        // Count of 286 protected→real shutdown-reset handoffs this run (see Run()).
        // Capped so a never-resuming BIOS cannot spin forever.
        private int _shutdownResets;
        private const int MaxShutdownResets = 256;

        // Extended RAM size above 1 MB, in KiB: the variant's default, or the ext-ram option
        // (ConfigureFromArgs, which swaps the RAM range and rewrites the CMOS size).
        private int _extendedRamKb;

        // True when the CMOS came back from the machine's saved file (the coin cell was good):
        // from then on it is the BIOS setup's to change, and mounting a disk no longer writes the
        // drive types into it.
        private bool _cmosFromBattery;

        // The reset-vector alias base for this variant: 0xFE0000 (286, top of 16 MB)
        // or 0xFFFE0000 (386, top of 4 GB). Used only for forward-compatibility with a
        // CPU that resets with the hidden CS base high; our CPU fetches from the
        // F-segment window directly. See the class remarks.
        private readonly uint _resetAliasTop;

        // ── DMA page registers (74LS612 / motherboard latches, ports 0x80-0x8F) ──
        // 16 raw bytes addressed by (port & 0x0F). The AT page-port→channel mapping is
        // resolved in GetDmaPhysicalAddress. Created up front so the page-latch lambda
        // can close over the same array this instance adopts as its backing store.
        private readonly byte[] _pageRegisters;

        // Port-0x61 system control latch (speaker gate + speaker data).
        private byte _port61;

        // Live read-only bits of port 0x61: bit 4 = DRAM-refresh toggle (driven by PIT
        // counter 1; the BIOS polls it to verify refresh/timer), bit 5 = PIT counter-2
        // OUT (speaker output state).
        private bool _refreshToggle;
        private bool _speakerOut;

        // ── BIOS debug log capture (Bochs rombios info/debug ports + port-E9 hack) ──
        // The Bochs BIOS writes a human-readable POST log to I/O ports 0x402 (info),
        // 0x403 (debug) and 0xE9 (the "port-E9 hack"). Capturing it gives the AT the
        // same boot-progress visibility the PC/XT gets from its POST-code port.
        private readonly System.Text.StringBuilder _biosDebugLog = new System.Text.StringBuilder(4096);

        // ── A20 gate (board-level OR of the sources) ────────────────────────
        // Real AT: A20 = (8042 gate) OR (port-0x92 fast A20) OR (chipset gate). The 8042
        // output port and port 0x92 are wired; their OR drives the CPU's A20 line
        // (UpdateA20Line), which holds address bit 20 at 0 while the gate is closed.
        private bool _fastA20;
        private byte _port92;

        // A CPU reset requested through port 92h on the CS4031 board, still on its way: the
        // CPU clocks left until it reaches the CPU, or -1 when none is pending.
        private long _pendingPort92ResetClocks = -1;

        // The board's chipset, on a board that has one (the CS4031 486 board): it owns the
        // memory map (DRAM, shadow RAM, ROM chip select) and the A20 gate. Null on the plain
        // AT board, whose RAM and ROMs are fixed ranges on the bus.
        private readonly Cs4031Chipset? _chipset;

        // The resolved BIOS span on the bus, computed once from the ROM size.
        private uint _biosStart;
        private uint _biosEnd;

        // Where the installed system BIOS and its reset alias start on the bus, so a later
        // BIOS selection (--rom:bios=PATH) can take them off before installing the new one.
        // The bus answers from the FIRST matching range, so a second install at the same
        // place would stay hidden behind the old one. 0 = nothing installed.
        private uint _installedBiosStart;
        private uint _installedBiosAliasStart;

        // The video card (card vga): the VGA chip _video on a card. Built once, as the machine
        // has one VGA chip.
        private readonly VgaDisplayAdapterCard _videoCard;

        // The Cirrus Logic CL-GD5428 video card (card gd5428), the other video card to pick: its
        // own super-VGA chip and video BIOS. Built once; only one video card can be fitted
        // (IsaCardAttribute.OnlyOneKind), so at most one of the two chips is on the bus.
        private readonly CirrusGd5428 _cirrus;
        private readonly CirrusGd5428Card _cirrusCard;

        // The screen shown in place of the VGA's while no video card is in a slot; built the
        // first time it is needed.
        private IDisplayChip? _noVideoCardScreen;

        // On a CS4031 board the cards' memory is reached through the chipset, which passes one
        // card memory window and one card ROM on to the ISA bus (Cs4031Chipset.SetIsaMemory):
        // what the cards have put there. Unused on the boards without a chipset, where a card's
        // memory goes on the system bus.
        private RetroCore.Abstractions.Chips.IMemoryDevice? _isaCardMemory;
        private byte[] _isaCardRom = Array.Empty<byte>();
        private uint _isaCardRomBase;

        // The fixed-disk drive types of the BIOS that is installed, read out of the BIOS
        // itself (see ReadBiosDriveTypes), or null when the BIOS keeps no table at the
        // standard place. A drive type number means whatever THIS BIOS's table says, so a
        // disk is matched against this table first.
        private (int Type, int Cyl, int Heads, int Spt)[]? _biosDriveTypes;

        // The warning for each hard disk unit (C:, D:) whose file holds less than its drive type, shown
        // to the user after the mount (MountNote); null when the file is exactly the type's size.
        private readonly string?[] _hardDiskNotes = new string?[2];

        // The drive type each hard disk unit (C:, D:) was given at its mount, and the file's name,
        // for the note that says when the saved BIOS settings name another type
        // (HardDiskSettingsNote). Type 0 = no disk in the unit.
        private readonly (int Type, int Cyl, int Heads, int Spt)[] _hardDiskTypes = new (int Type, int Cyl, int Heads, int Spt)[2];
        private readonly string[] _hardDiskNames = new string[2] { string.Empty, string.Empty };

        // The disk format of the image in floppy drives A: and B:, as the CMOS 10h type number (1 = 360 KB,
        // 2 = 1.2 MB, 3 = 720 KB, 4 = 1.44 MB, 5 = 2.88 MB; 0 = a size that is none of these), and the file's
        // name, for FloppySettingsNote.
        private readonly int[] _floppyFormats = new int[2];
        private readonly string[] _floppyNames = new string[2] { string.Empty, string.Empty };

        // How the installed BIOS's own setup program is opened, as the words of a sentence, read out of
        // the BIOS's own texts (SetupHowFor); empty when the BIOS shows none this machine knows.
        private string _biosSetupHow = string.Empty;

        // ── Public typed accessors ──────────────────────────────────────────

        /// <summary>Strongly-typed accessor for the Intel x86 CPU (80286 or 80386 depending on the variant).</summary>
        public Cpu8086 Cpu80x86 => _cpu;

        /// <summary>The 8259 master PIC (ports 0x20-0x21).</summary>
        public I8259 MasterPic => _masterPic;

        /// <summary>The 8259 slave PIC (ports 0xA0-0xA1, cascaded on master IRQ2).</summary>
        public I8259 SlavePic => _slavePic;

        /// <summary>The 8254-compatible programmable interval timer (ports 0x40-0x43).</summary>
        public I8253 Pit => _pit;

        /// <summary>The 8237A DMA controller 1 (8-bit, channels 0-3, ports 0x00-0x1F).</summary>
        public I8237A Dma1 => _dma1;

        /// <summary>The 8237A DMA controller 2 (16-bit, channels 5-7, ports 0xC0-0xDF).</summary>
        public I8237A Dma2 => _dma2;

        /// <summary>The MC146818 RTC / CMOS (ports 0x70-0x71, IRQ8).</summary>
        public MC146818 Rtc => _rtc;

        /// <summary>The 8042 keyboard controller (ports 0x60/0x64; drives IRQ1, A20, CPU reset).</summary>
        public I8042Controller KeyboardController => _kbc;

        /// <summary>
        /// The VGA chip of the video card that is fitted (I/O 0x3B0-0x3DF, display memory at
        /// 0xA0000-0xBFFFF): the Cirrus CL-GD5428 while the Cirrus card is in a slot, else the IBM
        /// VGA chip.
        /// </summary>
        public IbmVgaCard Video => _cirrusCard.Fitted ? _cirrus : _video;

        /// <summary>
        /// The Cirrus Logic CL-GD5428 chip of the Cirrus video card (card gd5428), whether or not
        /// that card is in a slot.
        /// </summary>
        public CirrusGd5428 CirrusChip => _cirrus;

        /// <summary>The uPD765 floppy disk controller (ports 0x3F0-0x3F7).</summary>
        public UPD765FDC Fdc => _fdc;

        /// <summary>The PC speaker (driven by PIT counter 2 + Port-61h).</summary>
        public PCSpeaker Speaker => _speaker;

        /// <summary>The POST diagnostic port (0x80).</summary>
        public PostCodePort PostPort => _postPort;

        /// <summary>
        /// The board's CS4031 chipset, or null on the plain AT board.
        /// </summary>
        public Cs4031Chipset? Chipset => _chipset;

        /// <summary>The primary IDE/ATA channel (ports 0x1F0-0x1F7, IRQ14).</summary>
        public AtaBus IdeChannel => _ideChannel;

        /// <summary>
        /// The secondary IDE/ATA channel (ports 0x170-0x177 and 0x376, IRQ15).
        /// </summary>
        public AtaBus SecondaryIdeChannel => _ideChannel2;

        /// <summary>
        /// <c>true</c> when the cdrom option has fitted the CD-ROM drive.
        /// </summary>
        public bool CdRomFitted => _cdRom != null;

        /// <summary>
        /// The IDE CD-ROM drive on the secondary channel, or null when none is fitted.
        /// </summary>
        public AtapiCdRomDevice? CdRomDrive => _cdRom;

        /// <summary>
        /// <c>true</c> when the fpu option has fitted the 486 DX's math unit.
        /// </summary>
        public bool MathUnitFitted => _cpu.FloatUnit != null;

        /// <summary>
        /// The AT numeric error circuit (FERR# to IRQ 13, port F0h), or null when no math unit
        /// is fitted.
        /// </summary>
        public PcAtMathErrorLatch? MathErrorLatch => _mathErrorLatch;

        /// <summary>Extended RAM above 1 MB, in KiB: the variant's default, or the <c>ext-ram</c> option.</summary>
        public int ExtendedRamKb => _extendedRamKb;

        /// <summary>
        /// The largest extended RAM, in KiB, the <c>ext-ram</c> option accepts on this variant.
        /// </summary>
        /// <remarks>
        /// The RAM runs from 1 MB upward and must end below the BIOS reset-vector alias, which
        /// sits at the top of the address space and can take up to 128 KB. The 80286 has 24
        /// address lines, so that is 15232 KB (0x100000-0xFDFFFF). On the 80386 and 80486 the
        /// limit is the CMOS extended-memory field (0x17/0x18 and 0x30/0x31), 16 bits of KiB:
        /// 65535 KB.
        /// </remarks>
        public int MaxExtendedRamKb
        {
            get => LargestExtendedRamKb(_resetAliasTop);
        }

        private static int LargestExtendedRamKb(uint resetAliasTop)
        {
            ulong roomKb = ((ulong)resetAliasTop + 1 - BiosAliasReserveBytes - ExtendedRamBase) / 1024;
            return roomKb > 0xFFFF ? 0xFFFF : (int)roomKb;
        }

        // The last address extended RAM can reach on this board.
        private static uint HighestRamAddress(uint resetAliasTop)
        {
            return ExtendedRamBase + (uint)LargestExtendedRamKb(resetAliasTop) * 1024 - 1;
        }

        /// <summary>
        /// Current A20 gate state (true = address bit 20 passes). The board-level OR of
        /// the wired sources — the 8042 output-port A20 gate and the port-0x92 fast A20.
        /// It drives the CPU's A20 line (<see cref="Cpu8086.SetA20Line"/>).
        /// </summary>
        public bool A20Enabled => _chipset != null ? _chipset.A20LineHigh(_fastA20) : _fastA20 || _kbc.A20Enabled;

        /// <summary>
        /// The Bochs BIOS POST log captured from the debug ports (0x402 / 0x403 / 0xE9).
        /// This is the AT boot-progress anchor (the Bochs BIOS does not use port 0x80).
        /// </summary>
        public string BiosDebugLog => _biosDebugLog.ToString();

        /// <inheritdoc/>
        /// <remarks>
        /// The chip of the video card that is in a slot: the IBM VGA or the Cirrus CL-GD5428. With
        /// no video card the machine has no screen, and this is a screen of plain words saying so
        /// (and how to fit a card), instead of a black window.
        /// </remarks>
        IDisplayChip IGraphicsMachine.Display => _videoCard.Fitted ? _video : _cirrusCard.Fitted ? _cirrus : NoVideoCardScreen();

        /// <inheritdoc/>
        ISoundMixer IAudioMachine.Mixer => _mixer;

        // ── Construction ────────────────────────────────────────────────────

        /// <summary>
        /// Build the AT bus + CPU + chip set for the requested silicon level, wire
        /// every interconnect, resolve the BIOS via <see cref="RomManager"/>, register
        /// the scheduled chips, and finish by calling <see cref="Reset"/> so a caller
        /// gets a ready-to-run machine.
        /// </summary>
        /// <param name="level">
        /// The Intel silicon variant — <see cref="CpuLevel.Intel80286"/>,
        /// <see cref="CpuLevel.Intel80386"/> or <see cref="CpuLevel.Intel80486"/>.
        /// </param>
        /// <param name="cpuClockHz">
        /// The instruction pace for this variant in instructions per second (drives the device
        /// scheduler, which ticks once per retired instruction — see <c>Run</c>). Not the crystal.
        /// </param>
        /// <param name="extendedRamKb">Extended RAM above 1 MB, in KiB (0 = none).</param>
        /// <param name="resetAliasTop">Top physical address of the BIOS reset-vector alias for this variant.</param>
        protected PcAtMachineBase(CpuLevel level, int cpuClockHz, int extendedRamKb, uint resetAliasTop)
            : this(level, cpuClockHz, extendedRamKb, resetAliasTop, new byte[16], null,
                   out I8259 masterPic, out I8259 slavePic, out I8253 pit,
                   out I8237A dma1, out I8237A dma2, out MC146818 rtc, out I8042Controller kbc,
                   out IbmVgaCard video, out UPD765FDC fdc, out PostCodePort postPort)
        {
        }

        /// <summary>
        /// Build an AT-class board whose memory map belongs to a Chips and Technologies CS4031
        /// chipset: the DRAM is the SIMMs in its four banks, laid out by the BIOS through the
        /// chipset's registers, and the BIOS ROM is reached through its ROM chip select.
        /// </summary>
        /// <param name="level">
        /// The Intel silicon variant.
        /// </param>
        /// <param name="cpuClockHz">
        /// The instruction pace, as for the plain board.
        /// </param>
        /// <param name="resetAliasTop">
        /// The top of the address space (the chipset puts the ROM in its top 64 KB itself).
        /// </param>
        /// <param name="banks">
        /// The chip depth of the SIMM in each bank (see <see cref="Cs4031Chipset.BanksForMegabytes"/>).
        /// </param>
        protected PcAtMachineBase(CpuLevel level, int cpuClockHz, uint resetAliasTop, Cs4031DramDepth[] banks)
            : this(level, cpuClockHz, Cs4031Chipset.ExtendedKb(banks), resetAliasTop, new byte[16], new Cs4031Chipset(banks),
                   out I8259 masterPic, out I8259 slavePic, out I8253 pit,
                   out I8237A dma1, out I8237A dma2, out MC146818 rtc, out I8042Controller kbc,
                   out IbmVgaCard video, out UPD765FDC fdc, out PostCodePort postPort)
        {
        }

        // The real ctor. Compose builds the SystemBus (with every I/O chip + the page
        // latches), and the out-params hand the typed chip references back for storage.
        // The CPU is constructed at the requested level over the freshly built bus.
        private PcAtMachineBase(
            CpuLevel level,
            int cpuClockHz,
            int extendedRamKb,
            uint resetAliasTop,
            byte[] pageRegisters,
            Cs4031Chipset? chipset,
            out I8259 masterPic,
            out I8259 slavePic,
            out I8253 pit,
            out I8237A dma1,
            out I8237A dma2,
            out MC146818 rtc,
            out I8042Controller kbc,
            out IbmVgaCard video,
            out UPD765FDC fdc,
            out PostCodePort postPort)
            : base(
                Compose(extendedRamKb, pageRegisters, chipset,
                        out masterPic, out slavePic, out pit, out dma1, out dma2, out rtc, out kbc,
                        out video, out fdc, out postPort, out var builtBus),
                new Cpu8086(builtBus, level),
                AtSlotWidths)
        {
            _bus = builtBus;
            _cpu = (Cpu8086)Cpu;
            _chipset = chipset;
            if (_chipset != null)
            {
                // Index 09h and the keyboard GATEA20 flip-flop are inputs of the board's A20 line.
                _chipset.OnA20InputsChanged += UpdateA20Line;
                // Index 1Ch bit 4: the chipset's emulated 8042 KBRST# is a soft reset of the CPU.
                _chipset.OnSoftResetRequested += () => PulseCpuReset("CS4031 emulated 8042 reset");
                // Every memory read goes through the chipset's page decode; where that decode
                // ends in DRAM and nothing watches the bus, the CPU reads the page straight.
                _cpu.AttachPagedMemoryWindow(_bus.OpenPagedMemoryWindow(_chipset));
                // Every port access is an ISA bus cycle timed by index 05h-07h (data sheet p.73,
                // p.31-32, p.69-71), and the CPU waits for it.
                _cpu.IoBusTiming = new Cs4031IoBusTiming(_bus, _chipset);
                // And index 10h times the DRAM, for which the CPU waits when its cache does not help.
                _cpu.MemoryBusTiming = new Cs4031MemoryBusTiming(_chipset);
            }
            else
            {
                // The RAM and the ROMs are ranges of the bus; the CPU reads and writes them the
                // same way, from the bus's own page tables, up to the most RAM the board can take.
                _cpu.AttachPagedMemoryWindow(_bus.OpenPagedMemoryWindow(HighestRamAddress(resetAliasTop)));
            }
            _masterPic = masterPic;
            _slavePic = slavePic;
            _pit = pit;
            _dma1 = dma1;
            _dma2 = dma2;
            _rtc = rtc;
            _kbc = kbc;
            _video = video;
            _fdc = fdc;
            _postPort = postPort;
            _pageRegisters = pageRegisters;
            _cpuClockHz = cpuClockHz;
            _extendedRamKb = extendedRamKb;
            _resetAliasTop = resetAliasTop;

            CpuClockHz = cpuClockHz;   // the machine-wide declared clock (a ctor parameter here)
            _cpu.ClockSpeed = cpuClockHz;

            // The ISA slots (PcFamilyMachineBase, built with AtSlotWidths): the cards' chips go on
            // _bus, their interrupt lines to the two 8259s (DriveSlotIrqLine), their clocks to the
            // scheduler.
            // The video card (since 2026-11-18): the VGA chip's ports, display memory, clock and
            // video BIOS go on the bus through its slot. Built before the ROMs are resolved, as
            // the video BIOS image is handed to it there.
            _videoCard = new VgaDisplayAdapterCard(_video, VideoClockHz);
            // The machine has one VGA chip, and its screen is the machine's display.
            AddBoardCard(_videoCard, "The machine has one VGA chip, and the video card in another slot has it, so a second video card is not emulated.");
            // The Cirrus card, picked in place of the VGA card (--isa5=gd5428). Its chip is reset
            // by the card's RESET DRV, as its RESET pin is the bus line.
            _cirrus = new CirrusGd5428("Cirrus CL-GD5428");
            _cirrusCard = new CirrusGd5428Card(_cirrus, VideoClockHz);
            AddBoardCard(_cirrusCard, "The machine has one Cirrus CL-GD5428 chip, and the Cirrus card in another slot has it, so a second one is not emulated.");

            // PC speaker + sound mixer (PC speaker has no I/O ports, so it is
            // discovered via the mixer, not the bus).
            _speaker = new PCSpeaker("PC Speaker");
            // The speaker is clocked at the timer's rate, not the CPU's: its input is timer
            // channel 2's output, which only changes on a timer clock edge (and on a port 61h
            // write, which this quantises to 0.84 us, far above any audio rate). At the CPU clock
            // it would be called on every CPU cycle now that the scheduler moves by cycles.
            _speaker.Initialize(cpuFrequencyHz: (int)PitClockHz, audioSampleRate: AudioSampleRate, magnitude: 0.25f);
            _speaker.SetSampleRate(AudioSampleRate);
            _mixer = new SoundMixer(AudioSampleRate, bufferSize: 512);
            _mixer.AddChip(_speaker);
            _speaker.RegisterWithSoundMixer(_mixer);
            // The AdLib card and the first NE2000, with this model's station addresses, are built
            // by PcFamilyMachineBase.

            // ── Wire the interconnects ──
            WirePicCascade();
            WirePicToCpu();
            WirePit();
            WireDma();
            WireVideo();
            WireRtc();
            WireKbc();
            InstallPort61();
            InstallPort92();
            InstallSerialPorts();
            InstallBiosDebugPorts();
            SetupCmos();
            // A board built on the later 486 DX has the math unit from the start (the
            // processor fits its own, CpuLevel.Intel80486DX), so the AT numeric error circuit
            // and the CMOS "math coprocessor present" bit go in here and not through the fpu
            // setting.
            if (_cpu.Level >= CpuLevel.Intel80486DX)
            {
                SetMathUnitFitted(true);
            }

            // Resolve + install the external BIOS (no-op when absent → no POST).
            ResolveAndInstallBios();

            // ── Scheduler (HARD RULE #0: the scheduler owns Tick) ──
            EnableDeviceScheduler(cpuClockHz);
            RegisterDeviceByFrequency(_pit, PitClockHz, "8254 PIT");
            RegisterDeviceByFrequency(_speaker, PitClockHz, "PC Speaker");
            RegisterDeviceByFrequency(_rtc, RtcClockHz, "MC146818 RTC");
            // The keyboard's serial line: one call per cycle of the keyboard clock, so a byte
            // from the keyboard reaches the 8042's output buffer 11 cycles after the line is
            // free (IBM PC AT Technical Reference, pages 1-31 and 4-14).
            RegisterDeviceByFrequency(_kbc, I8042Controller.KeyboardClockHz, "8042 keyboard line");
            // The serial lines: one call per bit time at a divisor of 1, so a received byte takes the
            // character time the guest programmed (PcSerialLine). Each serial card registers its
            // own line through its slot as it goes in (PcSerialCard.Install), so the default
            // cards are fitted here, before the DMA controllers. The default cards are the ones
            // PcAtDefaultCards names (today COM1 and COM2, as before the card list existed).
            // The hard disk and floppy controllers are cards too since 2026-11-17: the disk
            // adapter card (the first IDE channel and the uPD765) and the second IDE channel card.
            // The channels are built here, empty until a hard-disk image or the CD-ROM drive is
            // attached; each card registers its channel's clock (and the floppy controller's)
            // through its slot as it goes in.
            _ideChannel = new AtaBus();
            _ideChannel2 = new AtaBus();
            _diskCard = new AtFixedDiskDisketteCard(_ideChannel, _fdc, FdcClockHz);
            // The machine has one floppy controller and one first IDE channel for it.
            AddBoardCard(_diskCard, "The machine has one floppy controller and one first IDE channel, and the disk adapter in another slot has them, so a second disk adapter is not emulated.");
            _ide2Card = new SecondIdeChannelCard(_ideChannel2);
            AddBoardCard(_ide2Card, "The machine has one second IDE channel, and the card in another slot has it, so a second one is not emulated.");
            // The game ports' two joysticks were built by PcFamilyMachineBase, before the default
            // cards go in (fitting a card with a game port lists them).
            ApplyDefaultCards();
            // The CMOS display type follows the video card and its BIOS, fitted just now.
            UpdateCmosDisplayType();

            // LAST on purpose. Both DMA controllers are event-driven (DREQ/HLDA); each call
            // raises the hold request when a channel asks for the bus. They run at their own
            // DMA clock (DmaClockHz); registering them here, in this order, keeps DMA1 before
            // DMA2 and both after every other device due on the same tick.
            RegisterDeviceByFrequency(_dma1, DmaClockHz, "8237 DMA1");
            RegisterDeviceByFrequency(_dma2, DmaClockHz, "8237 DMA2");

            // Connect both block devices to the machine's block-device manager
            // (StorageManager) so their sectors flow through one backing store:
            //  - the uPD765 floppy (it implements IStorageCallbackReceiver).
            //  - the IDE/ATA hard disks (attached lazily when an image is mounted).
            AddController(FdcControllerId, _fdc);

            // The two IDE channels are on cards now (built before the default cards are fitted).
            // Bus-debug discovery: expose both channels alongside the memory bus so the UI /
            // tests / tools can trace them (OnBusActivity / AtaBusSniffer).
            // The channels are on ISA cards, so they hang off the ISA bus in the tree of buses.
            DebugBuses.Register("IDE", BusKind.Ata, _ideChannel, "ISA");
            DebugBuses.Register("IDE2", BusKind.Ata, _ideChannel2, "ISA");

            // The ISA slots: the cards' port traffic, interrupt lines and DMA requests, named by
            // slot and card. The bus's one trace object is registered (not a copy), so the bus
            // activity window, the bus.* commands and the MCP share its on/off switch and filter.
            // Records are stamped with the CPU's cycle count.
            Isa.Activity.Clock = ReadCpuCycles;
            DebugBuses.Register("ISA", BusKind.Isa, Isa.Activity);

            // Declare the floppy + hard-disk storage slots so the host can mount images.
            RegisterStorageSlots();

            // The mouse this model comes with (the mouse setting's default).
            ApplyDefaultMouse();

            // The coin cell: the CMOS is kept in <machine home>/Nvram/cmos-<machine id>.bin and
            // restored here, over the defaults SetupCmos wrote. One file per model, because the
            // models share the PCAT folder but each BIOS keeps its own setup bytes and checksums.
            // The framework saves it while the machine runs (once the guest changed it) and when
            // the machine stops.
            MachineAttribute? described = GetDescription();
            _rtc.NvramId = "cmos-" + (described != null && described.Id.Length > 0 ? described.Id : GetType().Name);
            RegisterNonVolatileMemory(_rtc);
            // The NE2000 station addresses are kept the same way, so every run of this model has
            // the same ones (Ne2000StationAddresses); the cards fitted by now get them.
            RegisterCardNonVolatileMemory();
            LoadNonVolatileMemory();

            Logger.Log(
                $"[PCAT] Constructed (level={level}, {cpuClockHz / 1_000_000.0:0.0} MHz, ext RAM {extendedRamKb} KB; AT chip set wired; BIOS via RomManager).",
                Logger.LogLevel.Machine);

            // Reset LAST — a ready-to-run machine without the caller remembering.
            Reset();
        }

        // ── Bus + chip composition ──────────────────────────────────────────
        //
        // The parameterless subclass ctors cannot reference `this` before base() runs,
        // so the chips and bus are constructed by this static helper and threaded in
        // through the chained-`this` private ctor. The page-register lambda closes over
        // the same array the private ctor adopts as its backing store.
        private static RetroCore.SystemBus.SystemBus Compose(
            int extendedRamKb,
            byte[] pageRegisters,
            Cs4031Chipset? chipset,
            out I8259 masterPic,
            out I8259 slavePic,
            out I8253 pit,
            out I8237A dma1,
            out I8237A dma2,
            out MC146818 rtc,
            out I8042Controller kbc,
            out IbmVgaCard video,
            out UPD765FDC fdc,
            out PostCodePort postPort,
            out RetroCore.SystemBus.SystemBus builtBus)
        {
            // AT dual-PIC: master at 0x20, slave at 0xA0. Cascade wired post-construction.
            masterPic = new I8259(0x0020, 2, "8259 Master PIC", isMaster: true);
            slavePic = new I8259(0x00A0, 2, "8259 Slave PIC", isMaster: false);
            // The AT uses a real 8254 (is8254: true) — it supports the Read-Back command the
            // AT BIOS issues to verify counter 0's OUT/mode; the original 8253 does not.
            pit = new I8253(0x0040, 4, "8254 PIT", is8254: true);
            // Dual DMA: DMA1 (8-bit) at 0x00-0x0F, DMA2 (16-bit) at 0xC0-0xDF (word-spaced
            // → length 0x20). The page latches live separately at 0x80-0x8F.
            dma1 = new I8237A(0x0000, 0x10, "8237A DMA1 (8-bit)");
            // DMA2 is the AT's 16-bit DMA controller at 0xC0: its registers are spaced at
            // EVEN ports (A0 not decoded), so port 0xC0/C2/C4… → registers 0/1/2… Pass the
            // even-port stride (registerShift=1); without it the IBM 5170 POST reads the
            // wrong register and halts on a DMA self-test mismatch.
            dma2 = new I8237A(0x00C0, 0x20, "8237A DMA2 (16-bit)", registerShift: 1);
            // MC146818 RTC / CMOS at 0x70 (index) + 0x71 (data).
            rtc = new MC146818(0x0070, "MC146818 RTC");
            // 8042 keyboard controller at 0x60 (data) + 0x64 (status/command).
            kbc = new I8042Controller(0x0060, "Intel 8042 KBC");
            // VGA: I/O 0x3B0-0x3DF, owns its own 256 KB planar display memory at
            // 0xA0000-0xBFFFF (an IMemoryDevice, NOT plain RAM; the video card puts both on the
            // bus). Power up CGA-text-compatible so the system BIOS's own INT 10h text writes
            // to 0xB8000 render even though it never programs the VGA-specific registers.
            video = new IbmVgaCard("VGA", cgaCompatiblePowerUp: true);
            fdc = new UPD765FDC(0x03F0, 8, "NEC uPD765A FDC");
            postPort = new PostCodePort(0x0080, "POST Diagnostic Port");

            // Page registers: 16 bytes at ports 0x81-0x8F (0x80 is the POST port above).
            LambdaIOReadHandler readPage = (uint port) => pageRegisters[port & 0x0F];
            LambdaIOWriteHandler writePage = (uint port, byte value) => pageRegisters[port & 0x0F] = value;

            // Extended RAM region above 1 MB (XMS). Sized by the variant; 0 = skip. A chipset
            // board has no fixed RAM: its DRAM is the chipset's.
            uint extEnd = extendedRamKb > 0 && chipset == null ? (uint)(0x100000 + ((long)extendedRamKb * 1024) - 1) : 0;

            MemoryBuilder mem = new MachineBuilder()
                .WithCpuType(CpuArchitecture.X86)
                .Memory();
            if (chipset == null)
            {
                // 640 KB conventional RAM. The 0xA0000-0xBFFFF video aperture is NOT
                // declared as RAM — the VGA chip owns it as an IMemoryDevice (put on the bus
                // by the video card) because VGA memory is planar, not plain RAM.
                mem.Ram(0x00000, 0x9FFFF, "Conventional RAM 640KB");
            }

            if (extEnd != 0)
            {
                // Extended RAM is just linear RAM at 0x100000 (spec §15.2).
                mem.Ram(ExtendedRamBase, extEnd, ExtendedRamName);
            }

            IOBuilder io = mem.IO();
            if (chipset != null)
            {
                // The chipset's configuration registers at 22h/23h.
                io.Device(chipset, chipset.Name);
            }
            RetroCore.SystemBus.SystemBus bus = io
                    // x86 separate I/O port space (IN/OUT). All these chips are IIODevice.
                    .Chip(masterPic)
                    .Chip(slavePic)
                    .Chip(pit)
                    .Chip(dma1)
                    .Chip(dma2)
                    .Chip(rtc)
                    .Chip(kbc)
                    // The floppy controller is not on the board: the disk adapter card puts its
                    // ports on the bus (AtFixedDiskDisketteCard).
                    .Chip(postPort)
                    // DMA page registers (motherboard latches), 0x81-0x8F.
                    .LambdaHandler(0x81, 0x8F, readPage, writePage, "DMA Page Registers")
                .Build();

            // The VGA chip is not on the board: the video card (VgaDisplayAdapterCard) puts its
            // ports 0x3B0-0x3DF and its 0xA0000-0xBFFFF planar aperture on the bus through its
            // slot (IIsaBoard.AttachMemory: behind the chipset on a chipset board).
            if (chipset != null)
            {
                // Every memory cycle goes through the chipset: DRAM where its banks and shadow
                // registers put it, else the ISA bus, where a card's memory answers.
                bus.AttachMemoryDevice(chipset);
                // The 84031 decodes the 8042 ports 60h and 64h itself, in front of the 8042, to
                // watch its commands and hold some back (index 1Ch, CS4031 data sheet p.57).
                chipset.SetKeyboardController(kbc);
                bus.AttachIODeviceFirst(chipset.KeyboardPorts);
            }

            builtBus = bus;
            return bus;
        }

        // ── Interrupt wiring ────────────────────────────────────────────────

        /// <summary>
        /// Cascade the slave PIC onto the master's IRQ2 line — the IBM PC/AT interrupt
        /// topology. The slave handles IRQ8-15 (vectors 0x70-0x77); its INT output
        /// drives master IRQ2.
        /// </summary>
        private void WirePicCascade()
        {
            _masterPic.SetSlave(_slavePic, irqLine: 2);
        }

        /// <summary>
        /// Wire the master 8259 PIC interrupt line to the CPU's INTR input, and the
        /// CPU's interrupt-acknowledge (INTA) cycle back to the master PIC's vector.
        /// </summary>
        private void WirePicToCpu()
        {
            _masterPic.OnIRQ += asserted => _cpu.SetInterruptLine(asserted);
            _cpu.OnInterruptAcknowledge = () => _masterPic.GetInterruptVector();
            // Phase 2 (2026-09-06): CPU shutdown (a fault while delivering #DF —
            // the "triple fault") is wired to the board's CPU reset line, exactly
            // like the 8042 command 0xFE and the port-92h fast reset. This is how
            // an AT BIOS gets back to real mode after the protected-mode memory
            // test, and how a BIOS bug becomes a visible reset instead of an
            // 80-million-instruction silent spin (the measured pcat386 stall).
            _cpu.OnShutdown = OnCpuShutdown;
        }

        /// <summary>
        /// Drive the CPU's A20 line from the board OR of its sources (<see cref="A20Enabled"/>):
        /// the 8042 output-port bit 1 and the port-92h bit 1. Called whenever either changes,
        /// after the 8042 is wired, and after a reset.
        /// </summary>
        private void UpdateA20Line()
        {
            _cpu.SetA20Line(A20Enabled);
        }

        /// <summary>
        /// The one CPU reset path shared by the three board-level reset sources:
        /// 8042 command 0xFE (output-port bit 0 low), port-92h bit 0 (fast reset), and
        /// CPU shutdown after a triple fault. Logs one line naming the source, then
        /// pulses the CPU RESET line. Only the CPU resets — RAM, ROM, CMOS and the
        /// chips are untouched, which is what the AT BIOS relies on: the CMOS
        /// shutdown byte (0x0F) tells early POST where to resume.
        /// </summary>
        /// <param name="source">Which board source pulsed the line (for the log line).</param>
        private void PulseCpuReset(string source)
        {
            Logger.Log($"[PCAT] {source} — CPU reset pulsed; CS:IP={_cpu.Registers.State.CS:X4}:{_cpu.Registers.State.EIP:X8} CR0={_cpu.Registers.State.CR0:X8} before reset.", Logger.LogLevel.Machine);
            _cpu.Reset();
        }

        /// <summary>
        /// Phase 2 (2026-09-06) — the CPU entered shutdown (triple fault). Counted in
        /// the same capped <c>_shutdownResets</c> budget as the protected-mode HLT
        /// hand-off so a BIOS that triple-faults at the same spot forever becomes a
        /// stopped machine, not an endless reset loop; within the budget the board
        /// pulses CPU reset. Past the budget the CPU is left in shutdown, and the run
        /// loop sees the flag and halts the machine with a message.
        /// </summary>
        private void OnCpuShutdown()
        {
            _shutdownResets++;
            if (_shutdownResets <= MaxShutdownResets)
            {
                PulseCpuReset($"CPU shutdown (triple fault) → reset (#{_shutdownResets})");
                return;
            }
            Logger.Log($"[PCAT] CPU shutdown (triple fault) #{_shutdownResets} exceeds the {MaxShutdownResets}-reset budget; leaving the CPU shut down.", Logger.LogLevel.Warning);
        }

        // ── PIT wiring ──────────────────────────────────────────────────────

        private void WirePit()
        {
            // PIT output routing:
            //   counter 0 → IRQ0 system timer (active-HIGH: IRQ0 follows OUT0).
            //   counter 1 → DRAM refresh ONLY (toggles port-0x61 bit 4; no DMA on the AT).
            //   counter 2 → PC speaker square-wave input.
            _pit.OnClockOut += (counterId, state) =>
            {
                if (counterId == 0)
                {
                    // IRQ0 is active-HIGH off OUT0 — the edge-triggered master PIC latches the
                    // request on OUT0's rising edge (activate on OUT0 high, de-activate on low).
                    // An inverted `!state` would latch on OUT0's falling edge — half a period
                    // out of phase.
                    _masterPic.SetIRQ(0, state);
                }
                else if (counterId == 1)
                {
                    // Counter 1 = DRAM refresh. On the AT it ONLY toggles the port-0x61 bit-4
                    // refresh-detect line that POST polls; it does NOT raise a DMA request
                    // (driving DMA1 channel-0 DREQ was the XT wiring — on the AT timer output 1
                    // is "DRAM refresh", not a DMA channel).
                    if (!state) _refreshToggle = !_refreshToggle;
                }
                else if (counterId == 2)
                {
                    _speaker.SetSquareWaveInput(state);
                    _speakerOut = state;   // port-0x61 bit 5 = PIT OUT2
                }
            };

            // GATE init per IBM PC/AT architecture:
            //   counter 0 (system timer) — GATE tied HIGH.
            //   counter 1 (DRAM refresh) — GATE tied HIGH.
            //   counter 2 (speaker)      — GATE controlled by Port-61h bit 0.
            _pit.SetGate(0, true);
            _pit.SetGate(1, true);
            _pit.SetGate(2, false);
        }

        // ── DMA wiring ──────────────────────────────────────────────────────

        private void WireDma()
        {
            // DMA1 (8-bit): 20-bit physical address = (page << 16) | 16-bit offset.
            _dma1.OnMemoryRead = offset => _bus.ReadMemory(GetDmaPhysicalAddress(_dma1.ActiveChannel, offset, word: false));
            _dma1.OnMemoryWrite = (offset, data) => WriteDmaMemory(GetDmaPhysicalAddress(_dma1.ActiveChannel, offset, word: false), data);
            // The byte of each transfer goes to or comes from the device on that channel. A
            // channel with no device reads FFh (nothing drives the data bus) and drops writes.
            // Channel 2's device, the floppy controller, is put on by the disk adapter card.
            _dma1.OnIORead = channel =>
            {
                IDmaPeripheral? device = _dmaPeripherals[channel];
                return device != null ? device.DmaRead() : (byte)0xFF;
            };
            _dma1.OnIOWrite = (channel, data) =>
            {
                IDmaPeripheral? device = _dmaPeripherals[channel];
                if (device != null) device.DmaWrite(data);
            };
            // Auto-grant the bus immediately (no CPU bus-arbitration model here).
            _dma1.OnHRQ = state => _dma1.SetHLDA(state);
            _dma1.OnEOP = channel =>
            {
                IDmaPeripheral? device = _dmaPeripherals[channel];
                if (device != null) device.TerminalCount();
            };

            // DMA2 (16-bit): physical address = (page << 16 & 0xFE0000) | (offset << 1).
            // No 16-bit ISA devices are wired in the template; the address path is wired
            // for completeness so a future 16-bit device drops in.
            // The I8237A reports ActiveChannel as its INTERNAL 0-3 index; on the AT the second
            // 8237 is wired as channels 4-7, so add 4 to reach the correct AT channel (ch5/6/7)
            // and thus the correct scrambled page-register port (0x8B/0x89/0x8A) in
            // PagePortForChannel. Without the +4, DMA2 ch5 (internal 1) wrongly grabbed DMA1's
            // ch1 page latch (0x83). Channel 4 (internal 0) is the cascade and never transfers.
            _dma2.OnMemoryRead = offset => _bus.ReadMemory(GetDmaPhysicalAddress(_dma2.ActiveChannel + 4, offset, word: true));
            _dma2.OnMemoryWrite = (offset, data) => WriteDmaMemory(GetDmaPhysicalAddress(_dma2.ActiveChannel + 4, offset, word: true), data);
            _dma2.OnHRQ = state => _dma2.SetHLDA(state);
        }

        // A DMA write goes past the CPU, so the board tells the 486 to drop the line from its cache
        // (EADS#, CS4031 data sheet p.18: "Used to invalidate the 486 cache on DMA and ISA master cycles").
        private void WriteDmaMemory(uint address, byte data)
        {
            _bus.WriteMemory(address, data);
            _cpu.InvalidateCacheLine(address);
        }

        /// <summary>
        /// Compute the physical address for a DMA transfer by combining the channel's
        /// page register with the controller's 16-bit offset.
        /// </summary>
        /// <param name="channel">The active DMA channel (0-3 on DMA1, 5-7 on DMA2).</param>
        /// <param name="dmaOffset">The 16-bit offset the 8237A is presenting.</param>
        /// <param name="word">True for a 16-bit (DMA2) transfer, false for an 8-bit (DMA1) transfer.</param>
        /// <returns>The composed physical address.</returns>
        public uint GetDmaPhysicalAddress(int channel, ushort dmaOffset, bool word)
        {
            int pageIndex = PagePortForChannel(channel);
            if (pageIndex < 0) return dmaOffset;
            uint page = _pageRegisters[pageIndex & 0x0F];
            if (word)
            {
                // 16-bit: page bits 17-23, offset doubled into bits 1-16.
                return ((page << 16) & 0xFE0000u) | ((uint)dmaOffset << 1);
            }
            // 8-bit: page bits 16-23, offset in bits 0-15.
            return (page << 16) | dmaOffset;
        }

        /// <summary>
        /// Put a device on one of the 8-bit DMA channels of the first 8237 (0 to 3; 2 is the
        /// floppy controller's while the disk adapter card is in a slot).
        /// </summary>
        /// <remarks>
        /// The device asks for each transfer with <see cref="SetDmaRequest"/> (its DREQ line);
        /// the controller then calls <see cref="IDmaPeripheral.DmaRead"/> or
        /// <see cref="IDmaPeripheral.DmaWrite"/> for the byte and
        /// <see cref="IDmaPeripheral.TerminalCount"/> at the end of the count. The 16-bit
        /// channels 5-7 are refused: the 8237 model moves one byte a transfer on them, which a
        /// 16-bit device cannot use (pcat386-boot-plan item 10, step 3).
        /// </remarks>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="device">
        /// The device.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="channel"/> is not 0 to 3.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// Another device is already on <paramref name="channel"/>.
        /// </exception>
        public void AttachDmaPeripheral(int channel, IDmaPeripheral device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (channel < 0 || channel > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(channel), channel,
                    "Only the 8-bit channels 0-3 can take a device; the 16-bit channels 5-7 have no 16-bit data path yet.");
            }
            if (_dmaPeripherals[channel] != null)
            {
                throw new InvalidOperationException($"DMA channel {channel} already has a device.");
            }
            _dmaPeripherals[channel] = device;
        }

        /// <summary>
        /// Take the device off an 8-bit DMA channel and drop its request line.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="channel"/> is not 0 to 3.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// <paramref name="channel"/> is 2 while the disk adapter card (the floppy controller's) is
        /// in a slot.
        /// </exception>
        public void DetachDmaPeripheral(int channel)
        {
            if (channel < 0 || channel > 3)
            {
                throw new ArgumentOutOfRangeException(nameof(channel), channel, "Only the 8-bit channels 0-3 take a device.");
            }
            // While the disk adapter card is in its slot, channel 2 is its floppy controller's; the
            // slot itself lets go of the channel only after the card is out (IsaBus.Remove).
            if (channel == 2 && _diskCard.Fitted)
            {
                throw new InvalidOperationException("DMA channel 2 belongs to the floppy controller on the disk adapter card in slot "
                    + Isa.SlotOf(_diskCard) + "; take the card out of its slot to free it.");
            }
            _dma1.SetDREQ(channel, false);
            _dmaPeripherals[channel] = null;
        }

        /// <summary>
        /// Drive the DREQ line of an 8-bit DMA channel, as the device on it does.
        /// </summary>
        /// <param name="channel">
        /// The channel, 0 to 3.
        /// </param>
        /// <param name="requesting">
        /// <c>true</c> while the device asks for a transfer.
        /// </param>
        public void SetDmaRequest(int channel, bool requesting)
        {
            _dma1.SetDREQ(channel, requesting);
        }

        // AT page-register port for each DMA channel (the classic scrambled mapping).
        // DMA1: ch0=0x87, ch1=0x83, ch2=0x81, ch3=0x82. DMA2: ch5=0x8B, ch6=0x89, ch7=0x8A.
        private static int PagePortForChannel(int channel)
        {
            return channel switch
            {
                0 => 0x87,
                1 => 0x83,
                2 => 0x81,
                3 => 0x82,
                5 => 0x8B,
                6 => 0x89,
                7 => 0x8A,
                _ => -1
            };
        }

        // ── Video wiring ────────────────────────────────────────────────────

        private void WireVideo()
        {
            // The VGA card owns its display memory directly (attached as an
            // IMemoryDevice over 0xA0000-0xBFFFF), so — unlike the old MDA/CGA card —
            // there is no video-RAM read callback to wire. The card's synthetic
            // vertical-sync edge is available via _video.OnVsync if a future
            // vertical-retrace IRQ path needs it.
        }

        // ── RTC wiring + CMOS configuration ─────────────────────────────────

        private void WireRtc()
        {
            // RTC interrupt → IRQ8 = slave PIC IR0.
            _rtc.OnIRQ += asserted => _slavePic.SetIRQ(0, asserted);
        }

        // ── 8042 keyboard controller wiring ─────────────────────────────────

        private void WireKbc()
        {
            // Motherboard configuration straps on the 8042 INPUT PORT (P1), read by the
            // BIOS with command 0xC0 (READ INPUT PORT) — the full cited bit map is on the
            // I8042InputPort enum. The Award POST copies this byte into BDA 40:12 and its
            // equipment-configuration check rejects the colour adapter whenever bit 6
            // (P16 SW1, the primary-display strap) reads 1 = monochrome. This board has a
            // CGA colour adapter, so advertise a COLOUR primary display: ColorAtDefault
            // (0xBF) clears bit 6 while leaving the keyboard unlocked, normal (non-
            // manufacturing) operation, and external RAM enabled. Without this the input
            // port floats to the power-on 0xFF (= monochrome) and POST prints
            // "EQUIPMENT CONFIGURATION ERROR - RUN SETUP".
            // To model a monochrome (MDA) board instead, use I8042InputPort.MonochromeAtDefault.
            _kbc.InputPort = (byte)I8042InputPort.ColorAtDefault;

            // Keyboard interrupt → master PIC IRQ1.
            _kbc.OnKeyboardIrq += asserted => _masterPic.SetIRQ(1, asserted);
            // No IRQ12: the IBM AT keyboard controller has no mouse (auxiliary) port.
            // A20 gate — the 8042 output-port bit 1 is one input of the board OR, which
            // drives the CPU's A20 line (UpdateA20Line). Logged for visibility.
            _kbc.OnA20Changed += enabled =>
            {
                Logger.Log($"[PCAT] 8042 A20 gate {(enabled ? "enabled" : "disabled")}.", Logger.LogLevel.Machine);
                // On a CS4031 board the 8042's GATEA20 goes to the chipset's keyboard flip-flop.
                _chipset?.OnKeyboardControllerGateA20(enabled);
                UpdateA20Line();
            };
            UpdateA20Line();
            // CPU reset pulse (8042 command 0xFE / output-port bit 0 low) — the AT
            // protected→real-mode handoff.
            _kbc.OnCpuReset += () =>
            {
                // On a CS4031 board with index 1Ch bit 4 set the 8042's KBRST# pin is ignored;
                // the chipset's own emulation resets the CPU instead (data sheet p.57).
                if (_chipset != null && _chipset.KeyboardResetEmulated)
                {
                    return;
                }
                PulseCpuReset("8042 pulsed CPU reset");
            };
        }

        /// <summary>
        /// Seed the CMOS configuration bytes the AT BIOS reads during POST: the base +
        /// extended memory sizes, floppy drive types, the equipment byte, the shutdown
        /// status, the century, and the configuration checksum. Without correct memory
        /// sizes the BIOS cannot size RAM; without a valid checksum it reports a CMOS
        /// error and drops into SETUP.
        /// </summary>
        private void SetupCmos()
        {
            // Shutdown status (0x0F) = 0 → normal power-on POST (not a resume).
            _rtc.WriteRegisterDirect(0x0F, 0x00);

            // Floppy drive types (0x10): high nibble = drive 0, low nibble = drive 1.
            // 4 = 1.44 MB 3.5". One drive A: present.
            _rtc.WriteRegisterDirect(0x10, 0x40);

            // Physically INSTALL drive A: in the FDC to MATCH that CMOS type, so the POST
            // diskette-detect finds the drive even with NO diskette mounted. Without this the
            // empty drive answered SENSE DRIVE STATUS as absent → POST counted zero floppies
            // vs the one in CMOS 0x10 → "DISKETTE DRIVES OR TYPES MISMATCH ERROR - RUN SETUP"
            // (needing an F1 to continue). A 1.44 MB drive is 80-track, double-sided; only the
            // IMAGE is inserted/ejected, never the drive. Drive B: (low nibble 0) stays
            // un-installed so POST does not over-count. See UPD765FDC.InstallDrive.
            _fdc.InstallDrive(0, tracks: 80, heads: 2);

            // Diagnostic status (0x0E) = 0 → no detected error.
            _rtc.WriteRegisterDirect(0x0E, 0x00);

            // Equipment byte (0x14): seed it to MATCH the equipment word the BIOS builds from
            // detected hardware. Measured (Diag_286_late_post_config_errors): this machine's CGA
            // card makes the BIOS compute equipment word 0x0421 at 40:10 (low byte 0x21):
            //   bit0   = 1  → one diskette drive installed.
            //   bits1  = 0  → no 80287 maths coprocessor.
            //   bits5-4= 10 → primary video = CGA 80x25 colour.
            //   bits7-6= 00 → number of floppy drives - 1 = 0 (one drive).
            // NOTE: seeding 0x21 (was 0x01 = EGA/VGA video bits) makes CMOS agree with the
            // detected hardware. It is the correct, hardware-matching value, but on its own
            // it does NOT clear "EQUIPMENT CONFIGURATION ERROR": POST sets diagnostic-byte
            // bit 5 (the helper at F000:09D2) from the validator at F000:0341, which reads
            // BDA 40:12 — a copy of the 8042 INPUT PORT (P1) display-type strap (bit 6:
            // 0 = colour, 1 = monochrome). That strap is fixed in WireKbc by clearing
            // input-port bit 6 (_kbc.InputPort = 0xBF) so the colour CGA passes the check.
            _rtc.WriteRegisterDirect(0x14, 0x21);

            // Base memory = 640 KB (0x0280), little-endian KiB in 0x15/0x16.
            _rtc.WriteRegisterDirect(0x15, 0x80);
            _rtc.WriteRegisterDirect(0x16, 0x02);

            // Extended memory above 1 MB (0x17/0x18 and the POST copy at 0x30/0x31).
            WriteCmosExtendedMemorySize();

            // Century (0x32) = BCD 20 (for 20xx).
            _rtc.WriteRegisterDirect(0x32, 0x20);

            // Boot order for the LGPL Bochs rombios (pcat486). Verified in bochs/bios/rombios.c
            // int19_function (lines ~8374-8401, github master 2026-09-06):
            //   CMOS 0x3D & 0x0F = 1st boot device, 0x3D & 0xF0 = 2nd, 0x38 & 0xF0 = 3rd;
            //   codes: 0x01 first floppy, 0x02 first hard drive, 0x03 first CD-ROM;
            //   all-zero → BX_PANIC("No bootable device.") — which is exactly what the 486
            //   printed before these were seeded (Boot_486_from_pcdos_floppy, 2026-09-06).
            // 0x21 = floppy A: first, then hard disk C:. 0x38 stays 0 (no third device; its
            // bit 0 = "skip the floppy 0xAA55 signature check" stays off). Both bytes sit
            // outside the AT checksum range 0x10-0x2D, so the Award / IBM BIOSes on the 286
            // and 386 are unaffected.
            _rtc.WriteRegisterDirect(0x3D, 0x21);
            _rtc.WriteRegisterDirect(0x38, 0x00);

            // Finalise the configuration checksum (sum of 0x10-0x2D into 0x2E/0x2F).
            _rtc.RecomputeChecksum();
        }

        /// <summary>
        /// Time the CPU's port accesses as the IBM PC/AT system board does: 4 wait states per
        /// 8-bit bus cycle and 1 per 16-bit one (<see cref="IbmAtIoBusTiming"/>). For the board
        /// whose clock and bus are the AT's own; the other boards keep no I/O bus timing.
        /// </summary>
        protected void UseIbmAtIoBusTiming()
        {
            _cpu.IoBusTiming = new IbmAtIoBusTiming(_bus);
        }

        /// <summary>
        /// The CMOS came back from the saved file: from now on it is the BIOS setup's to change,
        /// and the floppy drives are the ones it names.
        /// </summary>
        protected override void OnNonVolatileMemoryRestored()
        {
            _cmosFromBattery = true;
            FitFloppyDrivesToCmos();
        }

        /// <summary>
        /// Fits floppy drives A and B to the types a restored CMOS names in register 0x10.
        /// </summary>
        /// <remarks>
        /// The drive mechanism is what the CMOS says is fitted: type 1 (360 KB) has 40 tracks, types
        /// 2 to 5 (1.2 MB, 720 KB, 1.44 MB, 2.88 MB) have 80, all two-sided. A drive whose type is 0
        /// is left as it is.
        /// </remarks>
        private void FitFloppyDrivesToCmos()
        {
            byte types = _rtc.ReadRegisterDirect(0x10);
            for (int drive = 0; drive < 2; drive++)
            {
                int type = drive == 0 ? (types >> 4) & 0x0F : types & 0x0F;
                if (type == 0)
                {
                    continue;
                }
                _fdc.InstallDrive(drive, tracks: type == 1 ? 40 : 80, heads: 2);
            }
        }

        /// <summary>
        /// Write the extended-memory size, in KiB, to CMOS 0x17/0x18 and to the POST copy at
        /// 0x30/0x31, capped at 0xFFFF (the BIOS field is 16 bits).
        /// </summary>
        /// <remarks>
        /// 0x17/0x18 are inside the checksum range 0x10-0x2D; the caller recomputes the checksum.
        /// </remarks>
        private void WriteCmosExtendedMemorySize()
        {
            int extKb = _extendedRamKb > 0xFFFF ? 0xFFFF : _extendedRamKb;
            _rtc.WriteRegisterDirect(0x17, (byte)(extKb & 0xFF));
            _rtc.WriteRegisterDirect(0x18, (byte)((extKb >> 8) & 0xFF));
            // POST cross-check copy at 0x30/0x31.
            _rtc.WriteRegisterDirect(0x30, (byte)(extKb & 0xFF));
            _rtc.WriteRegisterDirect(0x31, (byte)((extKb >> 8) & 0xFF));
        }

        /// <summary>
        /// Give the machine a new amount of extended RAM above 1 MB: replace the RAM range at
        /// 0x100000 with a fresh, zeroed one of the new size and write the size to CMOS, so the
        /// BIOS finds it at its next POST.
        /// </summary>
        /// <remarks>
        /// The caller resets the machine. A real AT gets more memory from more chips on the
        /// board or a memory card; the BIOS then counts it in POST and checks it against the
        /// CMOS size, which is why both change together here.
        /// </remarks>
        /// <param name="kb">The new size in KiB, 0 to <see cref="MaxExtendedRamKb"/>.</param>
        private void SetExtendedRam(int kb)
        {
            _bus.RemoveFastMemory(ExtendedRamBase);
            if (kb > 0)
            {
                byte[] ram = new byte[kb * 1024];
                _bus.InstallFastMemory(ExtendedRamBase, (uint)(ExtendedRamBase + (ulong)kb * 1024 - 1), ram, isReadOnly: false, name: ExtendedRamName);
            }
            _extendedRamKb = kb;
            WriteCmosExtendedMemorySize();
            _rtc.RecomputeChecksum();
            Logger.Log($"[PCAT] Extended RAM set to {kb} KB.", Logger.LogLevel.Machine);
        }

        // ── NMI (non-maskable interrupt) architecture — STATUS: mask done, sources dormant ──
        //
        // The AT NMI has three parts; here is where each lives and what is (not) modelled:
        //   1. MASK  — port 0x70 bit 7 (1 = NMI disabled). Handled by the MC146818
        //      (_rtc): it splits the index-port write into `_index = value & 0x7F` and
        //      `_nmiDisabled = (value & 0x80)`, exposed as MC146818.NmiDisabled. CORRECT —
        //      the BIOS (e.g. Award writes 0x8E/0x8F) toggles it and the chip tracks it.
        //   2. SOURCES — two motherboard fault lines, each enabled active-low by a port-0x61
        //      WRITE bit and latched into a port-0x61 READ status bit:
        //        - RAM parity error : enable = bit 2 (ENBRAMPAR#), status = read bit 7 (PCK).
        //        - I/O channel check: enable = bit 3 (ENBIOCHK#),  status = read bit 6 (IOCHK).
        //      We model NEITHER fault (no bad-parity RAM, no card asserting IOCHK), so the
        //      status bits are permanently 0 (see InstallPort61) and no source is ever active.
        //   3. LINE  — Cpu8086.SetNmiLine(true) latches an NMI (INT 2). It EXISTS and works,
        //      but the machine never drives it: with no fault source there is nothing to
        //      assert, so wiring an aggregator here would only ever call SetNmiLine(false)
        //      (a no-op) — deliberately omitted as dead code.
        //
        // CONSEQUENCE: the NMI is correctly never asserted and never "stuck". The Award POST
        // "UNEXPECTED INTERRUPTS AND STUCK NMI" FAIL is NOT an NMI gap — the trace shows zero
        // INT 2 and 2× timer INT 8; it fails on the interrupt-TIMING half (the 18.2 Hz tick
        // lands inside the test window because the PIT advances per-instruction without
        // cycle-accurate timing — same root as the IBM 5170 refresh-rate test). FUTURE: to
        // make Award's NMI sub-test exercisable, model a parity / IOCHK fault-injection source
        // and route it through this gating: assert SetNmiLine only when the source is active
        // AND its port-0x61 enable bit is 0 AND !_rtc.NmiDisabled.

        // ── Port-0x61 system control latch (speaker) ────────────────────────

        /// <summary>
        /// Install the port-0x61 handler — the AT "System Control Port B". On the AT this
        /// latch lives in the motherboard chipset (not the XT 8255 PPI).
        /// </summary>
        /// <remarks>
        /// <para><b>Port 0x61 WRITE bits (control)</b></para>
        /// What the CPU programs. Bits 0-1 are the speaker/timer controls; bits 2-3 gate the
        /// NMI error sources; bits 4-7 are unused on the plain AT (some chipsets pulse bits
        /// 2-3 to clear the error latches — there is nothing to clear here, so we just latch
        /// the byte in <see cref="_port61"/>):
        ///  - bit 0 — <c>GATE2</c>: PIT counter-2 (speaker tone) gate enable. Routed to <see cref="I8253.SetGate"/>(2).
        ///  - bit 1 — <c>SPKR</c>: speaker data line. Routed with bit 0 to <see cref="PCSpeaker.SetControlBits"/>.
        ///  - bit 2 — <c>ENBRAMPAR#</c> (a.k.a. PARITY-CHECK ENABLE): 0 = enable RAM-parity NMI. Not modelled (no parity faults).
        ///  - bit 3 — <c>ENBIOCHK#</c> (I/O-CHANNEL-CHECK ENABLE): 0 = enable IOCHK NMI. Not modelled (no bus faults).
        ///  - bits 4-7 — unused on the AT (kept in the latch but have no effect here).
        /// <para><b>Port 0x61 READ bits (status)</b></para>
        /// What the CPU reads back. Low nibble echoes the write latch; bits 4-5 are LIVE
        /// hardware status; bits 6-7 are the read-only error latches (always 0 here because we
        /// model neither parity nor I/O-channel faults):
        ///  - bit 0 — <c>GATE2</c> readback (write-latch bit 0).
        ///  - bit 1 — <c>SPKR</c> readback (write-latch bit 1).
        ///  - bit 2 — parity-enable readback (write-latch bit 2).
        ///  - bit 3 — IOCHK-enable readback (write-latch bit 3).
        ///  - bit 4 — <c>REFRESH</c>: DRAM-refresh-detect toggle, driven LIVE by <see cref="_refreshToggle"/> (PIT counter 1). NOT from the latch.
        ///  - bit 5 — <c>OUT2</c>: PIT counter-2 output, driven LIVE by <see cref="_speakerOut"/>. NOT from the latch.
        ///  - bit 6 — <c>IOCHK</c> status: 1 = an I/O-channel-check error latched. Always 0 here (no bus faults modelled).
        ///  - bit 7 — <c>PCK</c> status: 1 = a RAM-parity error latched. Always 0 here (no parity faults modelled).
        /// <para><b>Why bits 6-7 must read 0</b></para>
        /// They are STATUS latches, not a readback of the write value. Letting the write latch's
        /// bits 6-7 leak into the read (the old <c>&amp; 0xCF</c> mask) reported a permanent
        /// phantom parity/IOCHK fault, so the Award BIOS span forever at POST 0x21 trying to
        /// clear an error that never happened. Masking to the low nibble (<c>&amp; 0x0F</c>) then
        /// OR-ing in the live OUT2 / REFRESH bits is the correct read-back: <c>(latch &amp; 0x0F) | OUT2 | REFRESH</c>.
        /// <para><b>FUTURE — CGA / Hercules / MDA</b></para>
        /// On a real CGA/Hercules/MDA machine bit 6 is wired HIGH (reads 1) and on PCjr/Tandy
        /// it reads 0.
        /// This AT path keeps bit 6 = 0. If a display-adapter / machine-type model is added
        /// later, force bit 6 here per the adapter, and only then revisit bits 2-3/6-7.
        /// </remarks>
        private void InstallPort61()
        {
            LambdaIOReadHandler readPort61 = (uint port) =>
            {
                // bits 0-3: echo the write latch.  bit 4: LIVE refresh toggle.  bit 5: LIVE
                // OUT2.  bits 6-7: error latches, always 0 here (no parity / IOCHK faults).
                byte v = (byte)(_port61 & 0x0F);
                if (_refreshToggle) v |= 0x10;   // bit 4 REFRESH (PIT ch1)
                if (_speakerOut) v |= 0x20;       // bit 5 OUT2 (PIT ch2)
                return v;
            };
            LambdaIOWriteHandler writePort61 = (uint port, byte value) =>
            {
                _port61 = value;                              // latch the whole byte for read-back
                bool gateEnable = (value & 0x01) != 0;        // bit 0 GATE2 → PIT counter-2 gate
                _pit.SetGate(2, gateEnable);
                _speaker.SetControlBits(value);               // bits 0-1 → speaker (gate + data)
            };
            _bus.AttachIODevice(
                new LambdaIOHandler(0x61, 0x61, readPort61, writePort61, "AT Port-61h System Control"));
        }

        // ── Serial ports (NS16450 UART) — COM1 0x3F8 / IRQ4, COM2 0x2F8 / IRQ3, COM3 0x3E8 / IRQ4, COM4 0x2E8 / IRQ3 ──

        // Puts the Microsoft serial mouse on COM1 or COM2, or takes it away (the mouse setting).
        // The port it leaves gets back what its tty setting asked for.
        private void SetMouse(string value)
        {
            int port;
            if (string.Equals(value, MouseNone, StringComparison.OrdinalIgnoreCase)) port = -1;
            else if (string.Equals(value, MouseCom1, StringComparison.OrdinalIgnoreCase)) port = 0;
            else if (string.Equals(value, "com2", StringComparison.OrdinalIgnoreCase)) port = 1;
            else throw new ArgumentException("mouse must be none, com1 or com2, not '" + value + "'.", "args");

            if (port >= 0 && !SerialCard(port).Fitted)
            {
                throw new ArgumentException("mouse=" + value + ": COM" + (port + 1) + " has no serial card (the machine has " + SerialPortCount + " serial port(s)); put a serial card set to COM" + (port + 1) + " in a slot (--isaN=serial,port=COM" + (port + 1) + ").", "args");
            }
            int old = MousePort;
            MousePort = port;
            if (old >= 0 && old != port)
            {
                SetSerialConnection(old, RequestedSerialConnection(old));
            }
            if (port >= 0)
            {
                SetSerialConnection(port, SerialConnectionSetting.Mouse);
            }
        }

        // The mouse setting's default for this model (the first declaration of it walking up from
        // the model's class), applied once when the machine is built.
        private void ApplyDefaultMouse()
        {
            System.Collections.Generic.IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(GetType());
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Name, "mouse", StringComparison.Ordinal))
                {
                    SetMouse(options[i].Default);
                    return;
                }
            }
        }

        // ── Port-0x92 fast A20 / fast reset (chipset board logic) ───────────

        /// <summary>
        /// Install the port-0x92 "System Control Port A" handler: bit 1 is the fast-A20
        /// gate, bit 0 is fast CPU reset. The board ORs this A20 source with the 8042
        /// gate, and the OR drives the CPU's A20 line (UpdateA20Line).
        /// </summary>
        private void InstallPort92()
        {
            LambdaIOReadHandler readPort92 = (uint port) => _port92;
            LambdaIOWriteHandler writePort92 = (uint port, byte value) =>
            {
                byte previous = _port92;
                _port92 = value;
                _fastA20 = (value & 0x02) != 0;
                UpdateA20Line();
                if (_chipset != null)
                {
                    // CS4031 data sheet p.55: a soft reset comes from "Port 92 bit 0
                    // transitioning from 0 to 1", and the reset is requested "at about 16
                    // BUSCLKs later. This delay allows the CPU to execute a HALT instruction."
                    // Writing bit 0 = 1 again while it is already 1 does nothing.
                    if ((previous & 0x01) == 0 && (value & 0x01) != 0)
                    {
                        _pendingPort92ResetClocks = _chipset.Port92ResetDelayCpuClocks;
                    }
                    return;
                }
                // The boards without a chipset model reset at once on every write with bit 0
                // set. No source for their port 92h is at hand (a BUGS.md row).
                if ((value & 0x01) != 0)
                {
                    PulseCpuReset("Port-92h fast reset requested");
                }
            };
            _bus.AttachIODevice(
                new LambdaIOHandler(0x92, 0x92, readPort92, writePort92, "AT Port-92h System Control A (fast A20/reset)"));
        }

        // ── BIOS debug-log capture ──────────────────────────────────────────

        /// <summary>
        /// Install capture handlers for the Bochs BIOS debug ports (0x402 info, 0x403
        /// debug, 0xE9 port-E9 hack). Printable bytes are appended to
        /// <see cref="BiosDebugLog"/>. Ports 0x400/0x401 are the Bochs panic/halt
        /// signal ports; their bytes are captured too so a panic message is visible.
        /// </summary>
        private void InstallBiosDebugPorts()
        {
            LambdaIOReadHandler readDbg = (uint port) => 0xFF;
            LambdaIOWriteHandler writeDbg = (uint port, byte value) =>
            {
                // Capture printable ASCII + newline/tab; render others as '.'.
                if (value == '\n' || value == '\t' || (value >= 0x20 && value < 0x7F))
                {
                    _biosDebugLog.Append((char)value);
                }
            };
            // 0x400-0x403: Bochs BIOS panic(0x400)/info(0x402)/debug(0x403) ports.
            _bus.AttachIODevice(new LambdaIOHandler(0x400, 0x403, readDbg, writeDbg, "Bochs BIOS debug ports"));
            // 0xE9: the Bochs "port-E9 hack" debug console.
            _bus.AttachIODevice(new LambdaIOHandler(0x00E9, 0x00E9, readDbg, writeDbg, "Port-E9 debug console"));
        }

        // ── BIOS resolution (external, via RomManager) ──────────────────────

        // Resolve the BIOS slot through the generic RomManager and install the bytes
        // ending at 0xFFFFF (so a 64 KB image lands at 0xF0000, a 128 KB image at
        // 0xE0000), plus a reset-vector alias at the top of the variant's address space.
        private void ResolveAndInstallBios()
        {
            System.Collections.Generic.IReadOnlyList<RomSlotResult> report =
                RomManager.Resolve(GetType(), RomOverrides);
            SetRomReport(report);

            // A second resolution (a BIOS chosen with --rom:bios=PATH after construction)
            // replaces the ROMs installed by the first one. Measured 2026-11-03: without this
            // the new image was appended behind the old one on the bus, the old BIOS kept
            // answering, and a 286 told to run SysVue ran the Award BIOS it was built with.
            RemoveInstalledRoms();

            byte[] bios = Array.Empty<byte>();
            byte[] vgaBios = Array.Empty<byte>();
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult r = report[i];
                if (!r.IsSatisfied) continue;
                if (string.Equals(r.Slot, "bios", StringComparison.OrdinalIgnoreCase)) bios = r.Data;
                else if (string.Equals(r.Slot, "vgabios", StringComparison.OrdinalIgnoreCase)) vgaBios = r.Data;
            }

            InstallBiosBytes(bios);
            SetVideoBios(vgaBios);

            // The CMOS display type depends on whether a VGA option ROM was just installed,
            // so it can only be finalised here — SetupCmos runs before the ROMs are resolved.
            UpdateCmosDisplayType();
        }

        // Install the VGA option ROM at 0xC0000 (read-only). The system BIOS POST scans
        // option-ROM space for the 0x55AA signature and far-calls the ROM's init entry,
        // which hooks INT 10h. The ROM expects a VGA register file at 0x3B0-0x3DF.
        // Take the system BIOS, its reset alias and the VGA option ROM off the bus, if they
        // were installed by an earlier resolution.
        private void RemoveInstalledRoms()
        {
            if (_chipset != null)
            {
                _chipset.SetBiosRom(Array.Empty<byte>());
                _biosDriveTypes = null;
                _biosSetupHow = string.Empty;
                return;
            }
            if (_installedBiosStart != 0)
            {
                _bus.RemoveFastMemory(_installedBiosStart);
                _installedBiosStart = 0;
            }
            if (_installedBiosAliasStart != 0)
            {
                _bus.RemoveFastMemory(_installedBiosAliasStart);
                _installedBiosAliasStart = 0;
            }
            _biosDriveTypes = null;
            _biosSetupHow = string.Empty;
        }

        // Hands the video BIOS (the model's vgabios ROM slot; empty for none) to the video card.
        // The card puts it at 0xC0000 through its slot as it goes in, so a card already in a slot
        // is taken out and put back in the same slot with the same jumpers to carry the new image.
        private void SetVideoBios(byte[] vgaBios)
        {
            _videoCard.BiosImage = vgaBios ?? Array.Empty<byte>();
            int slot = Isa.SlotOf(_videoCard);
            if (slot == 0)
            {
                return;
            }
            IsaJumperSettings settings = Isa.SettingsIn(slot)!;
            Isa.Remove(slot);
            Isa.Insert(slot, _videoCard, settings, IsaCardRoms.Empty);
        }

        /// <summary>
        /// Re-seed the CMOS display-type field now that the option ROMs are known, then
        /// refresh the configuration checksum.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Equipment byte (CMOS 0x14) bits 5-4 hold the primary display type: 00 = EGA/VGA
        /// (an adapter carrying its own video BIOS), 01 = CGA 40x25, 10 = CGA 80x25,
        /// 11 = MDA 80x25. <see cref="SetupCmos"/> seeds the CGA 80x25 value because it runs
        /// before the ROMs are resolved, which is right for a variant whose system BIOS
        /// provides INT 10h itself (the 286 with OpenAT).
        /// </para>
        /// <para>
        /// When a VGA option ROM IS installed at 0xC0000 the adapter is an EGA/VGA one, and a
        /// BIOS that cross-checks the CMOS field against the adapter it detected reports a
        /// mismatch. Measured 2026-09-06 on the DTK 386 BIOS 4.26: with 0x21 in CMOS 0x14 it
        /// printed "Display card mismatch, run SETUP" and stopped for an F1/any-key press.
        /// </para>
        /// </remarks>
        private void UpdateCmosDisplayType()
        {
            // An EGA/VGA adapter to the system BIOS: the video card in a slot with its own BIOS.
            // Called when the machine is built and when the ROMs are resolved again, as before
            // the VGA was a card; a card taken out or put in later leaves the CMOS as the guest's
            // setup left it, as on a real AT.
            bool vgaWithBios = _videoCard.Fitted && _videoCard.BiosImage.Length > 0;
            // The Cirrus card always carries its own video BIOS (it does not go in without one).
            if (!vgaWithBios && !_cirrusCard.Fitted) return;
            byte equipment = _rtc.ReadRegisterDirect(0x14);
            equipment &= 0xCF;   // clear bits 5-4 → 00 = EGA/VGA (adapter has its own BIOS)
            _rtc.WriteRegisterDirect(0x14, equipment);
            _rtc.RecomputeChecksum();
        }

        private void InstallBiosBytes(byte[] bios)
        {
            if (bios == null || bios.Length == 0)
            {
                // No BIOS — the reset region is the top 128 KB of the legacy window.
                _biosStart = 0xE0000;
                _biosEnd = LegacyTop;
                Logger.Log("[PCAT] No BIOS resolved — machine will run but not POST.", Logger.LogLevel.Warning);
                return;
            }

            // Map the BIOS ending at 0xFFFFF (the F-segment is the reset/boot area).
            _biosStart = (uint)(LegacyTop - bios.Length + 1);
            _biosEnd = LegacyTop;
            if (_chipset != null)
            {
                // The chipset's ROMCS# reaches the ROM: in the ranges of its index 1Bh and at
                // the top 64 KB of the space.
                _chipset.SetBiosRom(bios);
                _biosDriveTypes = ReadBiosDriveTypes(bios);
                _biosSetupHow = SetupHowFor(bios);
                Logger.Log($"[PCAT] BIOS on the chipset's ROM chip select: {bios.Length} bytes.", Logger.LogLevel.Machine);
                return;
            }
            _bus.InstallFastMemory(_biosStart, _biosEnd, bios, isReadOnly: true, name: "System BIOS");
            _installedBiosStart = _biosStart;
            _biosDriveTypes = ReadBiosDriveTypes(bios);
            _biosSetupHow = SetupHowFor(bios);

            // Reset-vector alias at the top of the variant's physical space. Our CPU
            // fetches from the F-segment window (no high CS base), so this alias is for
            // forward-compatibility; installing it is harmless and matches real AT decode.
            if (_resetAliasTop >= LegacyTop)
            {
                uint aliasStart = (uint)(_resetAliasTop - bios.Length + 1);
                _bus.InstallFastMemory(aliasStart, _resetAliasTop, bios, isReadOnly: true, name: "System BIOS (reset alias)");
                _installedBiosAliasStart = aliasStart;
            }

            Logger.Log($"[PCAT] BIOS installed: {bios.Length} bytes at 0x{_biosStart:X5}-0x{_biosEnd:X5} (alias top 0x{_resetAliasTop:X}).", Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Reads the fixed-disk drive types out of a system BIOS image.
        /// </summary>
        /// <remarks>
        /// An IBM-compatible AT BIOS keeps its fixed-disk parameter table at F000:E401, the
        /// address INT 41h points at: 16 bytes per type, starting with type 1. In each entry
        /// bytes 0-1 are the cylinders, byte 2 the heads and byte 14 the sectors per track.
        /// The table counts as present only when its first entry is the IBM type 1 (306
        /// cylinders, 4 heads, 17 sectors), which every such table starts with. The DTK 386
        /// and Award 286 BIOSes pass that check; OpenAT and the Bochs BIOS keep no table
        /// there (measured 2026-11-02).
        /// Left out:
        ///  - type 15, reserved on the AT (a CMOS 0x12 nibble of 15 means "see 0x19 / 0x1A").
        ///  - type 47, the user-defined type on many AT BIOSes: its geometry comes from
        ///    CMOS bytes written by SETUP, at a place that differs per BIOS.
        ///  - any entry with a zero field.
        /// </remarks>
        /// <param name="bios">
        /// The BIOS image, mapped so that it ends at 0xFFFFF.
        /// </param>
        /// <returns>
        /// The drive types, or null when the BIOS has no table at the standard place.
        /// </returns>
        private static (int Type, int Cyl, int Heads, int Spt)[]? ReadBiosDriveTypes(byte[] bios)
        {
            const int typeCount = 46;
            int table = bios.Length - 0x10000 + BiosDriveTableOffset;
            if (table < 0 || table + typeCount * 16 > bios.Length) return null;
            if (bios[table] != 0x32 || bios[table + 1] != 0x01 || bios[table + 2] != 4 || bios[table + 14] != 17)
                return null;   // first entry is not 306/4/17

            (int Type, int Cyl, int Heads, int Spt)[] found = new (int, int, int, int)[typeCount];
            int n = 0;
            for (int t = 1; t <= typeCount; t++)
            {
                if (t == 15) continue;
                int e = table + (t - 1) * 16;
                int cyl = bios[e] | (bios[e + 1] << 8);
                int heads = bios[e + 2];
                int spt = bios[e + 14];
                if (cyl == 0 || heads == 0 || spt == 0) continue;
                found[n++] = (t, cyl, heads, spt);
            }
            System.Array.Resize(ref found, n);
            return found;
        }

        /// <summary>
        /// Chooses the smallest drive type whose CHS geometry holds the whole image.
        /// </summary>
        /// <remarks>
        /// The types are those of the installed BIOS's own table, or the classic types of
        /// <see cref="AtDriveTypes"/> (1, 2, 3, 4, 17) when the BIOS has no table this machine can read.
        /// Of the types that hold the image the one with the fewest sectors wins, so as little of the
        /// drive as possible lies past the end of the file. On a tie a classic type wins, then the lower
        /// type number. Decided by Ronny on 2026-11-08 ("closest type and an on-screen warning"; the
        /// warning is <see cref="ShortHardDiskNote"/>). Before that the classic types were tried first in
        /// the order 1, 2, 3, 4, 17, and a 40 MB file became type 4 (62 MB) on the DTK 386 BIOS, whose
        /// type 34 holds it with far less to spare.
        /// When no type is big enough the mount is refused with a
        /// warning: a fixed-disk type the BIOS does not know gives INT 13h a wrong geometry
        /// (Nuget/BUGS.md, "PC/AT, hard disk bigger than every drive type").
        /// </remarks>
        /// <param name="imageSectors">
        /// The image size in 512-byte sectors.
        /// </param>
        /// <param name="imageName">
        /// The image's name, for the warning.
        /// </param>
        /// <param name="type">
        /// The chosen type and its geometry.
        /// </param>
        /// <returns>
        /// True when a type was found.
        /// </returns>
        private bool TryChooseDriveType(int imageSectors, string imageName, out (int Type, int Cyl, int Heads, int Spt) type)
        {
            type = default;
            (int Type, int Cyl, int Heads, int Spt)[] types = _biosDriveTypes ?? AtDriveTypes;
            int best = int.MaxValue;
            bool bestIsClassic = false;
            for (int i = 0; i < types.Length; i++)
            {
                int total = types[i].Cyl * types[i].Heads * types[i].Spt;
                if (total < imageSectors) continue;
                bool classic = IsClassicDriveType(types[i].Type);
                bool better = total < best
                    || (total == best && classic && !bestIsClassic)
                    || (total == best && classic == bestIsClassic && types[i].Type < type.Type);
                if (better)
                {
                    best = total;
                    bestIsClassic = classic;
                    type = types[i];
                }
            }
            if (best != int.MaxValue) return true;

            Logger.Log($"[PCAT] hard disk '{imageName}' ({imageSectors} sectors) is bigger than every fixed-disk type " +
                       $"{(_biosDriveTypes != null ? "in this BIOS's drive table" : "this machine knows for this BIOS")}; not mounted.",
                       Logger.LogLevel.Warning);
            return false;
        }

        /// <summary>
        /// Says whether a drive type number is one of the classic IBM types of <see cref="AtDriveTypes"/>.
        /// </summary>
        /// <param name="driveType">
        /// The drive type number.
        /// </param>
        /// <returns>
        /// True for types 1, 2, 3, 4 and 17.
        /// </returns>
        private static bool IsClassicDriveType(int driveType)
        {
            for (int i = 0; i < AtDriveTypes.Length; i++)
            {
                if (AtDriveTypes[i].Type == driveType) return true;
            }
            return false;
        }

        /// <summary>
        /// The warning for the user when a hard disk file holds fewer sectors than its drive type.
        /// </summary>
        /// <param name="imageName">
        /// The file's name.
        /// </param>
        /// <param name="imageSectors">
        /// The sectors the file holds.
        /// </param>
        /// <param name="driveType">
        /// The drive type and its geometry.
        /// </param>
        /// <returns>
        /// Plain sentences naming the file, the type and the missing part, or <c>null</c> when the file is
        /// exactly the type's size.
        /// </returns>
        private static string? ShortHardDiskNote(string imageName, int imageSectors, (int Type, int Cyl, int Heads, int Spt) driveType)
        {
            int typeSectors = driveType.Cyl * driveType.Heads * driveType.Spt;
            if (imageSectors >= typeSectors) return null;
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            string fileMb = (imageSectors * (double)AtaDevice.SectorSize / 1048576.0).ToString("0.0", inv);
            string typeMb = (typeSectors * (double)AtaDevice.SectorSize / 1048576.0).ToString("0.0", inv);
            string missingMb = ((typeSectors - imageSectors) * (double)AtaDevice.SectorSize / 1048576.0).ToString("0.0", inv);
            return "'" + imageName + "' (" + fileMb + " MB) matches no drive type exactly, so the drive is type "
                + driveType.Type.ToString(inv) + " (" + driveType.Cyl.ToString(inv) + " cylinders, "
                + driveType.Heads.ToString(inv) + " heads, " + driveType.Spt.ToString(inv) + " sectors, "
                + typeMb + " MB). The last " + missingMb + " MB of the drive are not in the file: they read as "
                + "zeros and cannot be written. A disk made with New disk is always the exact size.";
        }

        /// <summary>
        /// Writes a fixed-disk type for one drive into the CMOS and refreshes the checksum.
        /// </summary>
        /// <remarks>
        /// CMOS 0x12 holds drive C in the high nibble and drive D in the low nibble. A type of
        /// 16 or more does not fit a nibble: the nibble is then 15 and the type goes into 0x19
        /// (drive C) or 0x1A (drive D). Seen in the DTK 386 BIOS 4.26 at F000:3B21-3B4F (read)
        /// and F000:CE36 (SETUP's write).
        /// </remarks>
        /// <param name="unit">
        /// 0 for drive C, 1 for drive D.
        /// </param>
        /// <param name="type">
        /// The drive type, or 0 for no drive.
        /// </param>
        /// <returns>
        /// The new value of CMOS 0x12, for the log.
        /// </returns>
        private byte WriteCmosDriveType(byte unit, int type)
        {
            // A CMOS restored from the saved file holds what the user set in the BIOS setup;
            // a real board never changes it when a drive is fitted or removed.
            if (_cmosFromBattery)
            {
                Logger.Log($"[PCAT] Drive {(unit == 0 ? 'C' : 'D')}: the saved CMOS keeps its drive type; set it in the BIOS setup.", Logger.LogLevel.Machine);
                return _rtc.ReadRegisterDirect(0x12);
            }
            int nibble = type >= 16 ? 0x0F : type;
            byte extended = type >= 16 ? (byte)type : (byte)0;
            byte cmos12 = _rtc.ReadRegisterDirect(0x12);
            cmos12 = unit == 0
                ? (byte)((cmos12 & 0x0F) | (nibble << 4))
                : (byte)((cmos12 & 0xF0) | nibble);
            _rtc.WriteRegisterDirect(0x12, cmos12);
            _rtc.WriteRegisterDirect(unit == 0 ? (byte)0x19 : (byte)0x1A, extended);
            _rtc.RecomputeChecksum();
            return cmos12;
        }

        // ── Saved BIOS settings against the disks in the drives ─────────────
        //
        // Decided by Ronny 2026-11-18: when the saved BIOS settings (the CMOS kept in the Nvram
        // file) name another hard disk type or floppy size than the disk that is mounted, the user
        // is told plainly, with how to fix it in the BIOS setup. The settings are NOT changed for
        // the user: a real board never changes its CMOS when a drive is fitted (WriteCmosDriveType).
        // Measured why it matters: hd10.img (type 1) under a saved type 32 stops the AMI BIOS of
        // the CS4031 board with "C: drive error" and DOS never starts (src/docs/
        // pcat-cs4031-hd10-drive-not-ready-analysis.md).

        /// <summary>
        /// The note shown after a hard disk mount: the short-file warning and the BIOS settings
        /// warning, whichever apply.
        /// </summary>
        /// <param name="unit">
        /// 0 for C:, 1 for D:.
        /// </param>
        /// <returns>
        /// Plain sentences, or <c>null</c> when there is nothing to say.
        /// </returns>
        private string? HardDiskMountNote(int unit)
        {
            if (unit < 0 || unit >= _hardDiskNotes.Length) return null;
            string? shortNote = _hardDiskNotes[unit];
            string? settings = HardDiskSettingsNote(unit);
            if (shortNote == null) return settings;
            return settings == null ? shortNote : settings + " " + shortNote;
        }

        /// <summary>
        /// Says when the saved BIOS settings give hard disk C: or D: another drive type than the
        /// disk mounted there.
        /// </summary>
        /// <remarks>
        /// Only for a CMOS that came back from the saved file: a CMOS that is still the machine's
        /// own gets the disk's type written by the mount. Two types with the same cylinders, heads
        /// and sectors (type 1 and type 23 of the AMI table, both 306 x 4 x 17) are the same drive
        /// to the BIOS and give no note. A type whose geometry this machine cannot read (a user
        /// type, or a BIOS with no table) gives no note either, since nothing can be said about it.
        /// </remarks>
        /// <param name="unit">
        /// 0 for C:, 1 for D:.
        /// </param>
        /// <returns>
        /// Plain sentences naming both types and how to fix it, or <c>null</c>.
        /// </returns>
        public string? HardDiskSettingsNote(int unit)
        {
            if (!_cmosFromBattery || unit < 0 || unit > 1) return null;
            (int Type, int Cyl, int Heads, int Spt) disk = _hardDiskTypes[unit];
            if (disk.Type == 0 || !_ideChannel.HasDevice(unit)) return null;
            char letter = unit == 0 ? 'C' : 'D';
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            string diskText = "'" + _hardDiskNames[unit] + "' is type " + disk.Type.ToString(inv) + " (" + GeometryText(disk) + ")";
            string fix = SetupFixText("set Hard Disk " + letter + ": to type " + disk.Type.ToString(inv));
            int saved = CmosDriveType(unit);
            if (saved == 0)
            {
                return "The saved BIOS settings say there is no hard disk " + letter + ":, so the BIOS will not start from it. "
                    + diskText + ". " + fix;
            }
            (int Type, int Cyl, int Heads, int Spt)[] types = _biosDriveTypes ?? AtDriveTypes;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i].Type != saved) continue;
                if (types[i].Cyl == disk.Cyl && types[i].Heads == disk.Heads && types[i].Spt == disk.Spt) return null;
                return "The saved BIOS settings say hard disk " + letter + ": is type " + saved.ToString(inv) + " ("
                    + GeometryText(types[i]) + "), but " + diskText + ", so the BIOS reads the wrong places on it. " + fix;
            }
            return null;
        }

        /// <summary>
        /// Says when the saved BIOS settings give floppy drive A: or B: another size than the
        /// diskette in it.
        /// </summary>
        /// <remarks>
        /// Only for a CMOS that came back from the saved file, and only for a diskette of one of
        /// the five standard sizes. The drive the machine fits is the one the settings name
        /// (<see cref="FitFloppyDrivesToCmos"/>), so a diskette of another size is in the wrong
        /// kind of drive.
        /// </remarks>
        /// <param name="unit">
        /// 0 for A:, 1 for B:.
        /// </param>
        /// <returns>
        /// Plain sentences naming both sizes and how to fix it, or <c>null</c>.
        /// </returns>
        public string? FloppySettingsNote(int unit)
        {
            if (!_cmosFromBattery || unit < 0 || unit > 1) return null;
            int disk = _floppyFormats[unit];
            if (disk == 0 || !_fdc.IsDriveReady(unit)) return null;
            byte types = _rtc.ReadRegisterDirect(0x10);
            int saved = unit == 0 ? (types >> 4) & 0x0F : types & 0x0F;
            if (saved == disk) return null;
            char letter = unit == 0 ? 'A' : 'B';
            string fix = SetupFixText("set Floppy Drive " + letter + ": to " + FloppySizeText(disk));
            string diskText = "'" + _floppyNames[unit] + "' is a " + FloppySizeText(disk) + " diskette";
            if (saved == 0)
            {
                return "The saved BIOS settings say there is no floppy drive " + letter + ":, but " + diskText + ". " + fix;
            }
            return "The saved BIOS settings say floppy drive " + letter + ": is a " + FloppySizeText(saved) + " drive, but "
                + diskText + ". " + fix;
        }

        // The drive type the CMOS gives a hard disk unit: the nibble of 12h, or 19h / 1Ah when the
        // nibble is 15 (WriteCmosDriveType has the layout).
        private int CmosDriveType(int unit)
        {
            byte cmos12 = _rtc.ReadRegisterDirect(0x12);
            int nibble = unit == 0 ? cmos12 >> 4 : cmos12 & 0x0F;
            return nibble == 15 ? _rtc.ReadRegisterDirect(unit == 0 ? (byte)0x19 : (byte)0x1A) : nibble;
        }

        // "306 cylinders, 4 heads, 17 sectors, 10.2 MB".
        private static string GeometryText((int Type, int Cyl, int Heads, int Spt) type)
        {
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            double mb = (double)type.Cyl * type.Heads * type.Spt * AtaDevice.SectorSize / 1048576.0;
            return type.Cyl.ToString(inv) + " cylinders, " + type.Heads.ToString(inv) + " heads, "
                + type.Spt.ToString(inv) + " sectors, " + mb.ToString("0.0", inv) + " MB";
        }

        // How to fix a setting, in the words of the installed BIOS's setup program.
        private string SetupFixText(string change)
        {
            if (_biosSetupHow.Length == 0)
            {
                return "To fix it, open this BIOS's setup program and " + change + ".";
            }
            return "To fix it: " + _biosSetupHow + ", " + change + ", then save and leave the setup.";
        }

        // How the BIOS in these bytes opens its setup program, from the prompt it prints, or empty
        // when it prints none this machine knows. Read from the ROM files 2026-11-18: the AMI BIOS
        // of the CS4031 board (CHIPS_1.AMI) holds "Hit <DEL>, If you want to run SETUP"; the Award
        // 286 BIOS holds "<PRESS CTRL-ALT-ESC FOR SETUP>". The DTK 386 BIOS's "Press F1 key to enter
        // SETUP program" belongs to its error stop, so it is not used for a general way in.
        private static string SetupHowFor(byte[] bios)
        {
            if (ContainsText(bios, "Hit <DEL>, If you want to run SETUP"))
            {
                return "press Del while the machine starts (the BIOS says \"Hit <DEL>, If you want to run SETUP\"), "
                    + "choose STANDARD CMOS SETUP";
            }
            if (ContainsText(bios, "PRESS CTRL-ALT-ESC FOR SETUP"))
            {
                return "press Ctrl+Alt+Esc while the machine starts to open the BIOS setup";
            }
            return string.Empty;
        }

        // True when the ASCII text is somewhere in the bytes.
        private static bool ContainsText(byte[] bytes, string text)
        {
            int last = bytes.Length - text.Length;
            for (int i = 0; i <= last; i++)
            {
                int j = 0;
                while (j < text.Length && bytes[i + j] == (byte)text[j]) j++;
                if (j == text.Length) return true;
            }
            return false;
        }

        // The CMOS 10h floppy type of a diskette image of this many bytes; 0 for any other size.
        private static int FloppyFormatOf(long bytes)
        {
            switch (bytes)
            {
                // 160 KB, 180 KB and 320 KB diskettes are the earlier 40-track formats of the
                // same 5.25" DD drive (Microsoft KB Q75131), so they need a 360 KB drive.
                case 163840: return 1;    // 160 KB 5.25" DD single-sided
                case 184320: return 1;    // 180 KB 5.25" DD single-sided
                case 327680: return 1;    // 320 KB 5.25" DD
                case 368640: return 1;    // 360 KB 5.25" DD
                case 1228800: return 2;   // 1.2 MB 5.25" HD
                case 737280: return 3;    // 720 KB 3.5" DD
                case 1474560: return 4;   // 1.44 MB 3.5" HD
                case 2949120: return 5;   // 2.88 MB 3.5" ED
                default: return 0;
            }
        }

        // "360 KB" for CMOS floppy type 1, and so on.
        private static string FloppySizeText(int type)
        {
            switch (type)
            {
                case 1: return "360 KB";
                case 2: return "1.2 MB";
                case 3: return "720 KB";
                case 4: return "1.44 MB";
                case 5: return "2.88 MB";
                default: return "type " + type.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        // ── Storage ─────────────────────────────────────────────────────────

        private void RegisterStorageSlots()
        {
            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    "floppy", MachineMediaType.Disks, 4,
                    "uPD765 floppy drives A:-D:", new[] { ".img", ".ima", ".dsk" }),
                mountHandler: (unit, stream, name, readOnly) =>
                    MountFloppy((byte)unit, ReadStreamFully(stream), name, readOnly),
                mountFileHandler: (unit, path, readOnly) =>
                    MountFloppyFile((byte)unit, path, readOnly),
                unmountHandler: unit => { EjectFloppyDisk(unit); return true; },
                isMountedHandler: unit => _fdc.IsDriveReady(unit));

            // Primary IDE hard disks (master = C:, slave = D:). Mounting an image
            // attaches a drive to the channel and wires its StorageManager backing.
            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    "hdd", MachineMediaType.HardDisks, 2,
                    "AT IDE hard disks (C:/D:)", new[] { ".img", ".hdd", ".vhd" }),
                mountHandler: (unit, stream, name, readOnly) =>
                    MountHardDisk((byte)unit, ReadStreamFully(stream), name, readOnly),
                mountFileHandler: (unit, path, readOnly) =>
                {
                    // File-backed so FDISK / FORMAT persist across restarts (a byte[] mount is
                    // in-memory and loses the partition + format every reboot).
                    try { return MountHardDiskFile((byte)unit, path, readOnly); }
                    catch (Exception ex) { Logger.Log($"[PCAT] HDD mount failed: {ex.Message}", Logger.LogLevel.Warning); return false; }
                },
                // Eject: fully tear down the drive (detach from the ATA channel, drop the
                // StorageManager backing, remove the controller registration and clear the
                // CMOS fixed-disk-type nibble). Without this a re-mount would leave the old
                // controller id registered and AddController would refuse the new drive.
                unmountHandler: unit => UnmountHardDisk((byte)unit),
                isMountedHandler: unit => _ideChannel.HasDevice((int)unit));

            // The IDE CD-ROM drive (ATAPI) on the secondary channel. It takes what the shared
            // CdRomImage opener takes: an .iso (2048-byte blocks, one data track) or a .cue
            // sheet with its BIN files (data and audio tracks). A .cue names files beside it, so
            // it mounts from its path only; the stream handler refuses it with a message.
            Storage.RegisterSlot(
                new StorageSlotDescriptor(
                    "cdrom", MachineMediaType.OpticalDisks, 1,
                    "IDE CD-ROM drive (second channel, master)", CdRomImage.FileExtensions),
                mountHandler: (unit, stream, name, readOnly) =>
                {
                    try { return InsertCdRom(CdRomImage.OpenStream(stream, name), name); }
                    catch (ArgumentException ex) { Logger.Log($"[PCAT] CD-ROM mount failed: {ex.Message}", Logger.LogLevel.Warning); return false; }
                },
                mountFileHandler: (unit, path, readOnly) =>
                {
                    try { return InsertCdRom(CdRomImage.OpenFile(path), System.IO.Path.GetFileName(path)); }
                    catch (Exception ex) { Logger.Log($"[PCAT] CD-ROM mount failed: {ex.Message}", Logger.LogLevel.Warning); return false; }
                },
                unmountHandler: unit => EjectCdRom(),
                isMountedHandler: unit => _cdRom != null && _cdRom.Medium != null,
                mediaProblemHandler: (unit, path) => CdRomImage.Problem(path));

            // A new hard disk is made at exactly one drive type of the loaded BIOS, so the BIOS sees all of it
            // and the file never needs to grow. Asked each time, because the BIOS is installed after the slots.
            Storage.SetImageSizes("hdd", unit => NewDiskSizes());

            // The warnings shown after a mount: a hard disk file smaller than its drive type, and saved BIOS
            // settings that name another drive than the disk in it (asked each time, so a change made in
            // the BIOS setup is seen at once).
            Storage.SetMountNote("hdd", HardDiskMountNote);
            Storage.SetMountNote("floppy", FloppyMountNote);
        }

        /// <summary>
        /// The sizes a new hard disk can be made at: every drive type of the installed BIOS's own table, or
        /// the classic AT types when the BIOS has no table this machine can read.
        /// </summary>
        /// <returns>
        /// One entry per drive type, the id being the type number.
        /// </returns>
        private IReadOnlyList<StorageImageSize> NewDiskSizes()
        {
            (int Type, int Cyl, int Heads, int Spt)[] types = _biosDriveTypes ?? AtDriveTypes;
            StorageImageSize[] sizes = new StorageImageSize[types.Length];
            for (int i = 0; i < types.Length; i++)
            {
                (int Type, int Cyl, int Heads, int Spt) t = types[i];
                long bytes = (long)t.Cyl * t.Heads * t.Spt * AtaDevice.SectorSize;
                string id = t.Type.ToString(System.Globalization.CultureInfo.InvariantCulture);
                sizes[i] = new StorageImageSize(id,
                    "Type " + id + ", " + (bytes / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " MB",
                    t.Cyl, t.Heads, t.Spt);
            }
            return sizes;
        }

        // Controller id under which the floppy is registered with the block-device
        // manager (StorageManager). The hard disks use "pcat-ide{unit}".
        private const string FdcControllerId = "pcat-fdc";

        /// <summary>
        /// Puts a floppy image that is in memory into a drive (0 = A:, 1 = B:, ...). What the guest
        /// writes stays in memory; <see cref="MountFloppyFile"/> keeps it in the file.
        /// </summary>
        /// <param name="drive">Drive number 0-3.</param>
        /// <param name="imageBytes">The raw floppy image (360 KB / 720 KB / 1.2 MB / 1.44 MB).</param>
        /// <param name="imageName">A display name for the image.</param>
        /// <param name="writeProtected">When true, guest writes are dropped.</param>
        /// <returns><c>true</c> when the image mounted and the drive was attached.</returns>
        public bool MountFloppy(byte drive, byte[] imageBytes, string imageName, bool writeProtected = false)
        {
            if (StorageManager == null || drive > 3 || imageBytes == null || imageBytes.Length == 0)
                return false;
            return StorageManager.MountFromData(FdcControllerId, drive, imageName, imageBytes, writeProtected)
                && InsertMountedFloppy(drive, imageName, writeProtected);
        }

        /// <summary>
        /// Puts a floppy image file into a drive (0 = A:, 1 = B:, ...). Each sector the guest writes goes
        /// into the file at once.
        /// </summary>
        /// <param name="drive">Drive number 0-3.</param>
        /// <param name="path">The image file (360 KB / 720 KB / 1.2 MB / 1.44 MB / 2.88 MB).</param>
        /// <param name="writeProtected">Whether the diskette is write-protected; it also is when the file is marked read-only.</param>
        /// <returns><c>true</c> when the diskette is in.</returns>
        public bool MountFloppyFile(byte drive, string path, bool writeProtected = false)
        {
            if (drive > 3) return false;
            return DriveFile.Mount(StorageManager, FdcControllerId, drive, path, writeProtected,
                isProtected => InsertMountedFloppy(drive, System.IO.Path.GetFileName(path), isProtected), () => _fdc.EjectDisk(drive));
        }

        // Puts what the storage manager holds for the drive into it.
        private bool InsertMountedFloppy(byte drive, string imageName, bool writeProtected)
        {
            long imageSize = StorageManager.GetDeviceInfo(FdcControllerId, drive)!.Size;
            if (imageSize == 0 || !_fdc.MountStorageBackedDrive(drive, imageSize, writeProtected))
                return false;
            if (drive < 2)
            {
                _floppyFormats[drive] = FloppyFormatOf(imageSize);
                _floppyNames[drive] = imageName;
            }

            // Tell the BIOS the drive's media format via the CMOS floppy-type byte
            // (reg 0x10: high nibble = drive 0/A:, low nibble = drive 1/B:). The BIOS
            // reads this at POST to choose the INT 13h geometry — a mismatch (e.g. 1.44 MB
            // type on a 360 KB image) makes it read non-existent sectors and the OS load
            // fails. Only drives 0/1 have a CMOS type field.
            // Only while the CMOS is the machine's own defaults: once it came from the saved file
            // it holds what the user set in the BIOS setup, and a real board never changes its
            // CMOS when a diskette goes in.
            if (drive < 2 && !_cmosFromBattery)
            {
                // A size that is none of the standard ones is written as 1.44 MB, as before. A
                // 2.88 MB image was written as 1.44 MB here before FloppyFormatOf knew type 5;
                // that is kept, so nothing changes for such an image.
                int fmt = _floppyFormats[drive] == 0 || _floppyFormats[drive] == 5 ? 4 : _floppyFormats[drive];
                byte cur = _rtc.ReadRegisterDirect(0x10);
                cur = drive == 0
                    ? (byte)((cur & 0x0F) | (fmt << 4))
                    : (byte)((cur & 0xF0) | fmt);
                _rtc.WriteRegisterDirect(0x10, cur);
                // The equipment byte has the number of drives less one in bits 7-6. The 286's BIOS
                // counts by it: with one drive there DOS takes A: for B: and asks for the diskette.
                byte equipment = (byte)(_rtc.ReadRegisterDirect(0x14) & 0x3F);
                if ((cur & 0x0F) != 0) equipment |= 0x40;
                _rtc.WriteRegisterDirect(0x14, equipment);
                _rtc.RecomputeChecksum();

                // The CMOS now names a different drive, so fit that drive: a 360K drive has 40
                // tracks, the 1.2M, 720K and 1.44M drives 80, all two-sided. The drive mechanism
                // outlives the disk; after an eject it must still be the drive the CMOS names, or
                // the next POST (an 8042 reset, as SCO Xenix 286 does at shutdown) steps the head
                // past track 40, finds an 80-track drive where the CMOS says 360K, and stops with
                // "DISKETTE DRIVES OR TYPES MISMATCH ERROR - RUN SETUP". Measured 2026-11-08,
                // PcAtWarmResetFloppyTests.
                _fdc.InstallDrive(drive, tracks: fmt == 1 ? 40 : 80, heads: 2);
            }
            return true;
        }

        /// <summary>
        /// Puts a floppy disk image file into the given drive (0 = A:, 1 = B:, ...); see
        /// <see cref="MountFloppyFile"/>.
        /// </summary>
        /// <param name="drive">Drive number 0-3.</param>
        /// <param name="imagePath">Absolute path to the disk image (.img/.ima/.dsk).</param>
        /// <returns><c>true</c> when the image was mounted.</returns>
        public bool LoadFloppyDisk(int drive, string imagePath)
        {
            return MountFloppyFile((byte)drive, imagePath);
        }

        /// <summary>Eject the disk from the given drive (0 = A:, 1 = B:, ...).</summary>
        /// <param name="drive">Drive number 0-3.</param>
        public void EjectFloppyDisk(int drive) => DriveFile.Eject(StorageManager, FdcControllerId, drive, () => _fdc.EjectDisk(drive));

        // What the user has to know about the diskette: that its file cannot be written, and that the
        // saved BIOS settings name another drive.
        private string? FloppyMountNote(int unit)
        {
            string? settings = FloppySettingsNote(unit);
            string? file = DriveFile.WriteProtectNote(StorageManager, FdcControllerId, unit);
            return settings == null || file == null ? settings ?? file : file + " " + settings;
        }

        // ── IDE hard disks ──────────────────────────────────────────────────

        // Standard IBM PC/AT fixed-disk drive types (CMOS register 0x12): type number →
        // (cylinders, heads, sectors-per-track). A 286 AT BIOS has NO IDE auto-detect: it
        // reads the drive TYPE from CMOS 0x12 and uses THIS table's geometry for INT 13h.
        // So for FDISK/FORMAT to see and correctly address a hard disk, the mounted drive's
        // IDENTIFY geometry, the image size, and the CMOS type must all agree with one entry
        // of the INSTALLED BIOS's own table. That table is read out of the BIOS when it has
        // one (_biosDriveTypes, measured 2026-11-02: the DTK 386 and Award 286 BIOSes keep it
        // at F000:E401, and the two differ from type 5 on: type 28 is 1024/8/17 in the DTK
        // and 1224/15/17 in the Award). This short list is used only for a BIOS with no table
        // there (OpenAT, Bochs): the IBM 5170 types 1-4 and 17, which the DTK and Award tables
        // also have with the same geometry. 17 sectors/track throughout. On a tie in size these
        // classic types win over the other types of a BIOS table (see TryChooseDriveType). Until
        // 2026-11-08 they were tried FIRST, in this order, which gave a 40 MB file type 4 (62 MB)
        // instead of type 17 (41 MB).
        // Before 2026-11-02 this list ended with (47, 1024, 16, 63) as a "large" fallback. No
        // BIOS was told that geometry, type 47 does not fit the 4-bit CMOS 0x12 field, and the
        // file mount grew the image file to 504 MB: a 64 MB MINIX disk booted to a divide-by-
        // zero loop in its master boot record (INT 13h AH=08 reported 0 sectors per track).
        private static readonly (int Type, int Cyl, int Heads, int Spt)[] AtDriveTypes =
        {
            (1, 306, 4, 17),    // ~10 MB
            (2, 615, 4, 17),    // ~20 MB
            (3, 615, 6, 17),    // ~31 MB
            (4, 940, 8, 17),    // ~62 MB
            (17, 977, 5, 17),   // ~41 MB
        };

        // Where an IBM-compatible AT BIOS keeps its fixed-disk parameter table: F000:E401,
        // the address INT 41h points at for drive 0, 16 bytes per type starting with type 1.
        // Offset inside a 64 KB F-segment image.
        private const int BiosDriveTableOffset = 0xE401;

        /// <summary>
        /// Attach an IDE hard-disk image to the primary channel (unit 0 = master = C:,
        /// unit 1 = slave = D:) and wire its StorageManager backing so guest reads and
        /// writes hit the image. The geometry is snapped to a standard AT drive type (see
        /// <see cref="AtDriveTypes"/>) and the CMOS fixed-disk-type byte (0x12) is set so the
        /// 286 BIOS detects the drive at POST.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master) or 1 (slave).</param>
        /// <param name="imageBytes">The raw disk image (a multiple of 512 bytes).</param>
        /// <param name="imageName">A display name for the image.</param>
        /// <param name="writeProtected">When true, guest writes are dropped.</param>
        /// <returns><c>true</c> when the drive was attached and the image mounted.</returns>
        public bool MountHardDisk(byte unit, byte[] imageBytes, string imageName, bool writeProtected = false)
        {
            if (StorageManager == null || unit > 1 || imageBytes == null || imageBytes.Length < AtaDevice.SectorSize)
                return false;

            // A fixed VHD is the disk bytes followed by a 512-byte trailer; only the disk bytes are the disk.
            long diskBytes = imageBytes.Length;
            using (System.IO.MemoryStream probe = new System.IO.MemoryStream(imageBytes, writable: false))
            {
                VhdProbeResult vhd = FixedVhd.Probe(probe, out FixedVhdFooter footer, out string? problem);
                if (vhd == VhdProbeResult.NotUsable)
                {
                    Logger.Log($"[PCAT] hard disk '{imageName}' not mounted: {problem}.", Logger.LogLevel.Warning);
                    return false;
                }
                if (vhd == VhdProbeResult.Fixed)
                {
                    diskBytes = footer.DiskBytes;
                    System.Array.Resize(ref imageBytes, (int)diskBytes);
                }
            }

            // Choose the drive type whose CHS geometry holds the whole image (TryChooseDriveType). The 286
            // BIOS addresses the disk purely from the CMOS type, so the drive gets the type's geometry. The
            // image is NOT padded to it: the drive reads the sectors the image does not hold as zeros and
            // refuses writes there as a disk error (AtaHardDisk). No image ever changes size.
            int imageSectors = (int)(diskBytes / AtaDevice.SectorSize);
            if (!TryChooseDriveType(imageSectors, imageName, out (int Type, int Cyl, int Heads, int Spt) dt))
                return false;
            int typeSectors = dt.Cyl * dt.Heads * dt.Spt;

            string id = "pcat-ide" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AtaDiskConfig config = new AtaDiskConfig(
                (uint)typeSectors, (ushort)dt.Cyl, (ushort)dt.Heads, (ushort)dt.Spt, model: "RETROCORE AT IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: unit);
            _ideChannel.AttachDevice(disk, unit);

            // AddController wires the StorageManager block callbacks into the drive;
            // then mount the image so those callbacks have backing data. Drop any
            // prior registration first so a RE-MOUNT (change disk / toggle read-only)
            // succeeds — AddController refuses a duplicate id and would otherwise
            // fail every mount after the first (RemoveController is idempotent).
            RemoveController(id);
            if (!AddController(id, disk)) return false;
            bool ok = StorageManager.MountFromData(id, 0, imageName, imageBytes, writeProtected);
            if (!ok) return false;

            // Tell the BIOS a fixed disk of this TYPE is present via CMOS 0x12 (high nibble =
            // drive 0 = C:, low nibble = drive 1 = D:). Without this the 286 BIOS finds no
            // hard disk at POST and INT 13h reports zero fixed disks (FDISK sees nothing).
            byte cmos12 = WriteCmosDriveType(unit, dt.Type);
            _hardDiskTypes[unit] = dt;
            _hardDiskNames[unit] = imageName;

            // An image smaller than its type: tell the user on screen (MountNote) and in the log.
            _hardDiskNotes[unit] = ShortHardDiskNote(imageName, imageSectors, dt);
            if (_hardDiskNotes[unit] != null) Logger.Log("[PCAT] " + _hardDiskNotes[unit], Logger.LogLevel.Warning);

            Logger.Log($"[PCAT] IDE unit {unit} mounted: {imageName} → AT drive type {dt.Type} " +
                       $"({config.Cylinders}/{config.Heads}/{config.SectorsPerTrack} C/H/S, {typeSectors} sectors); CMOS 0x12=0x{cmos12:X2}.", Logger.LogLevel.Machine);
            return ok;
        }

        /// <summary>
        /// Mount an IDE hard disk from a FILE, backed by that file so guest writes (FDISK
        /// partition table, FORMAT boot sector / FAT) PERSIST across restarts — unlike
        /// <see cref="MountHardDisk(byte,byte[],string,bool)"/> which mounts an in-memory
        /// copy. The file is never grown: the drive gets the geometry of a BIOS drive type that
        /// holds the image, and sectors of that type past the end of the file read as zeros and
        /// refuse writes as a disk error. A fixed VHD (the disk followed by a 512-byte trailer) is
        /// read as its disk bytes. Also programs CMOS 0x12 so the 286 BIOS detects the drive at POST.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master = C:) or 1 (slave = D:).</param>
        /// <param name="path">Absolute path to the disk image file (.img/.hdd/.vhd).</param>
        /// <param name="writeProtected">When true, the drive is mounted read-only.</param>
        /// <returns><c>true</c> when the drive attached and the file mounted.</returns>
        public bool MountHardDiskFile(byte unit, string path, bool writeProtected = false)
        {
            if (StorageManager == null || unit > 1 || string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
                return false;

            // The disk is the whole file, or for a fixed VHD the bytes in front of its 512-byte trailer.
            long diskBytes;
            using (System.IO.FileStream probe = new System.IO.FileStream(path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
            {
                diskBytes = probe.Length;
                VhdProbeResult vhd = FixedVhd.Probe(probe, out FixedVhdFooter footer, out string? problem);
                if (vhd == VhdProbeResult.NotUsable)
                {
                    Logger.Log($"[PCAT] hard disk '{path}' not mounted: {problem}.", Logger.LogLevel.Warning);
                    return false;
                }
                if (vhd == VhdProbeResult.Fixed) diskBytes = footer.DiskBytes;
            }
            int imageSectors = (int)(diskBytes / AtaDevice.SectorSize);

            // Snap to the drive type of this BIOS whose CHS geometry holds the disk. The FILE IS NEVER
            // GROWN to the type's size (before 2026-11-03 it was, with SetLength, and a floppy image mounted
            // here by mistake became a 10 MB file). Sectors of the type past the end of the file read as zeros
            // and writes there fail as a disk error (AtaHardDisk). A new disk is made at exactly a type's size
            // with the "new disk" command (StorageSlotRegistry.CreateImage).
            if (!TryChooseDriveType(imageSectors, path, out (int Type, int Cyl, int Heads, int Spt) dt))
                return false;
            int typeSectors = dt.Cyl * dt.Heads * dt.Spt;

            string id = "pcat-ide" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);
            AtaDiskConfig config = new AtaDiskConfig(
                (uint)typeSectors, (ushort)dt.Cyl, (ushort)dt.Heads, (ushort)dt.Spt, model: "RETROCORE AT IDE");
            AtaHardDisk disk = new AtaHardDisk(config, deviceId: unit);
            _ideChannel.AttachDevice(disk, unit);
            // Drop any prior registration first so a RE-MOUNT (change disk / toggle
            // read-only) succeeds — AddController refuses a duplicate id and would
            // otherwise fail every mount after the first (RemoveController is idempotent).
            RemoveController(id);
            if (!AddController(id, disk)) return false;

            // FILE-BACKED mount (FileSystemStorageBackend opens ReadWrite) → writes persist.
            if (!StorageManager.Mount(id, 0, path, writeProtected)) return false;

            byte cmos12 = WriteCmosDriveType(unit, dt.Type);
            _hardDiskTypes[unit] = dt;
            _hardDiskNames[unit] = System.IO.Path.GetFileName(path);

            // A file smaller than its type: tell the user on screen (MountNote) and in the log. The file
            // is never grown.
            _hardDiskNotes[unit] = ShortHardDiskNote(System.IO.Path.GetFileName(path), imageSectors, dt);
            if (_hardDiskNotes[unit] != null) Logger.Log("[PCAT] " + _hardDiskNotes[unit], Logger.LogLevel.Warning);

            Logger.Log($"[PCAT] IDE unit {unit} mounted (file-backed, persistent): {path} → AT drive type {dt.Type} " +
                       $"({config.Cylinders}/{config.Heads}/{config.SectorsPerTrack} C/H/S); CMOS 0x12=0x{cmos12:X2}.", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Eject the IDE hard disk in the given channel slot: detach the drive from the ATA
        /// channel, drop its StorageManager backing, remove the controller registration, and
        /// clear the CMOS fixed-disk-type nibble so a subsequent POST no longer advertises it.
        /// Mirrors <see cref="MountHardDiskFile(byte,string,bool)"/> in reverse; the freed
        /// controller id lets a later re-mount register cleanly.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master = C:) or 1 (slave = D:).</param>
        /// <returns><c>true</c> when the slot was torn down (always true for a valid unit).</returns>
        public bool UnmountHardDisk(byte unit)
        {
            if (unit > 1) return false;

            string id = "pcat-ide" + unit.ToString(System.Globalization.CultureInfo.InvariantCulture);

            // Release the backing image, the controller registration and the ATA-channel slot.
            StorageManager?.Unmount(id, 0);
            RemoveController(id);
            _ideChannel.DetachDevice(unit);

            // Clear this drive's CMOS 0x12 type nibble (high = C:, low = D:) and its extended
            // type byte (0x19 / 0x1A) so the BIOS no longer sizes a fixed disk here at the
            // next POST, then re-checksum the CMOS.
            byte cmos12 = WriteCmosDriveType(unit, 0);
            _hardDiskNotes[unit] = null;
            _hardDiskTypes[unit] = default;
            _hardDiskNames[unit] = string.Empty;

            Logger.Log($"[PCAT] IDE unit {unit} ejected; CMOS 0x12=0x{cmos12:X2}. Reset for the BIOS to re-scan.", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Create a blank (zero-filled) IDE hard-disk image of the given size, mount it on
        /// the primary channel, and return the backing byte array (so a host can persist
        /// it). Use this to make a fresh disk the guest can partition (FDISK) and format.
        /// </summary>
        /// <param name="unit">Channel slot — 0 (master = C:) or 1 (slave = D:).</param>
        /// <param name="megabytes">Disk size in MiB (rounded to a whole cylinder).</param>
        /// <returns>The blank image bytes when created + mounted, otherwise <c>null</c>.</returns>
        public byte[]? CreateHardDiskImage(byte unit, int megabytes)
        {
            if (megabytes <= 0) return null;
            long bytes = (long)megabytes * 1024 * 1024;
            // Round down to a whole 512-byte sector.
            bytes -= bytes % AtaDevice.SectorSize;
            if (bytes < AtaDevice.SectorSize) return null;

            byte[] image = new byte[bytes];   // zero-filled = an unpartitioned blank disk
            return MountHardDisk(unit, image, $"blank-{megabytes}MB", writeProtected: false) ? image : null;
        }

        private static byte[] ReadStreamFully(System.IO.Stream stream)
        {
            if (stream == null) return Array.Empty<byte>();
            using System.IO.MemoryStream ms = new System.IO.MemoryStream();
            stream.CopyTo(ms);
            return ms.ToArray();
        }

        /// <inheritdoc/>
        public override bool TryLoadFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return false;

            if (path.EndsWith(".img", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".ima", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(".dsk", StringComparison.OrdinalIgnoreCase))
            {
                return LoadFloppyDisk(0, path);
            }
            return false;
        }

        // ── IDisposable ─────────────────────────────────────────────────────

        // ── IIsaBoard: what the AT board gives its ISA slots ────────────────

        /// <summary>
        /// Drives a slot interrupt line into the board's interrupt controllers.
        /// </summary>
        /// <remarks>
        /// IRQ 3 to 7 reach the master 8259's inputs 3 to 7, and IRQ 10, 11, 12, 14 and 15 the slave
        /// 8259's inputs 2, 3, 4, 6 and 7 (the slave's input N is system IRQ 8 + N, see the class
        /// remarks). The 8-bit connector's IRQ 2 pin reaches the slave's input 1, which software
        /// knows as IRQ 9, because the master's input 2 takes the slave's output; the BIOS sends
        /// that interrupt (INT 71h) on to the old IRQ 2 vector, INT 0Ah (Ralf Brown's Interrupt
        /// List, INT 71h; not checked in the IBM Technical Reference).
        /// </remarks>
        /// <param name="line">
        /// The line, named by its pin on the slot.
        /// </param>
        /// <param name="level">
        /// True while a card drives it.
        /// </param>
        protected override void DriveSlotIrqLine(int line, bool level)
        {
            if (line == 2)
            {
                _slavePic.SetIRQ(1, level);
            }
            else if (line >= 3 && line <= 7)
            {
                _masterPic.SetIRQ(line, level);
            }
            else if (line >= 10 && line <= 15 && line != 13)
            {
                _slavePic.SetIRQ(line - 8, level);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(line), line, "No ISA slot pin carries IRQ " + line + ".");
            }
        }

        /// <inheritdoc/>
        protected override void AttachSlotDma(int channel, IDmaPeripheral device) => AttachDmaPeripheral(channel, device);

        /// <inheritdoc/>
        protected override void DetachSlotDma(int channel) => DetachDmaPeripheral(channel);

        /// <inheritdoc/>
        protected override void SetSlotDmaRequest(int channel, bool level) => SetDmaRequest(channel, level);

        /// <inheritdoc/>
        protected override void AddSlotSound(ISoundChip chip) => _mixer.AddChip(chip);

        /// <inheritdoc/>
        protected override void RemoveSlotSound(ISoundChip chip) => _mixer.RemoveChip(chip);

        /// <inheritdoc/>
        /// <remarks>
        /// On a board without a chipset the device goes on the system bus. On the CS4031 board
        /// every memory cycle the DRAM does not take goes from the chipset to the ISA bus, which
        /// passes one card memory window (the video card's); a second one fails loudly, as it is
        /// not modeled yet.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown on the CS4031 board when another card's memory is there already.
        /// </exception>
        protected override void AttachSlotMemory(RetroCore.Abstractions.Chips.IMemoryDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (_chipset == null)
            {
                base.AttachSlotMemory(device);
                return;
            }
            if (_isaCardMemory != null && !ReferenceEquals(_isaCardMemory, device))
            {
                throw new InvalidOperationException("not modeled yet: the CS4031 board passes one card memory window to the ISA bus, and "
                    + _isaCardMemory.Name + " has it, so " + device.Name + " cannot be added.");
            }
            _isaCardMemory = device;
            _chipset.SetIsaMemory(_isaCardMemory, _isaCardRom, _isaCardRomBase);
        }

        /// <inheritdoc/>
        protected override void DetachSlotMemory(RetroCore.Abstractions.Chips.IMemoryDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            if (_chipset == null)
            {
                base.DetachSlotMemory(device);
                return;
            }
            if (ReferenceEquals(_isaCardMemory, device))
            {
                _isaCardMemory = null;
                _chipset.SetIsaMemory(null, _isaCardRom, _isaCardRomBase);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// On a board without a chipset the ROM is read-only memory on the system bus. On the
        /// CS4031 board it is the one card ROM the chipset passes to the ISA bus; a second one
        /// fails loudly, as it is not modeled yet.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown on the CS4031 board when another card's ROM is there already.
        /// </exception>
        protected override void InstallSlotOptionRom(uint address, byte[] image, string name)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            uint end = (uint)(address + image.Length - 1);
            if (_chipset == null)
            {
                base.InstallSlotOptionRom(address, image, name);
            }
            else
            {
                if (_isaCardRom.Length > 0)
                {
                    throw new InvalidOperationException("not modeled yet: the CS4031 board passes one card ROM to the ISA bus, and one is at "
                        + _isaCardRomBase.ToString("X5") + "h already, so " + name + " cannot be added.");
                }
                _isaCardRom = image;
                _isaCardRomBase = address;
                _chipset.SetIsaMemory(_isaCardMemory, _isaCardRom, _isaCardRomBase);
            }
            Logger.Log($"[PCAT] {name} installed: {image.Length} bytes at 0x{address:X5}-0x{end:X5}.", Logger.LogLevel.Machine);
        }

        /// <inheritdoc/>
        protected override void RemoveSlotOptionRom(uint address)
        {
            if (_chipset == null)
            {
                base.RemoveSlotOptionRom(address);
                return;
            }
            if (_isaCardRom.Length > 0 && _isaCardRomBase == address)
            {
                _isaCardRom = Array.Empty<byte>();
                _isaCardRomBase = 0;
                _chipset.SetIsaMemory(_isaCardMemory, _isaCardRom, _isaCardRomBase);
            }
        }

        // The screen of plain words shown while no video card is in a slot.
        private IDisplayChip NoVideoCardScreen()
        {
            IDisplayChip? screen = _noVideoCardScreen;
            if (screen == null)
            {
                string[] lines =
                {
                    "This PC has no video card in any of its ISA slots, so it has no screen.",
                    "The machine itself still runs: its serial ports, disks and sound work.",
                    string.Empty,
                    "To give it its screen back, put the video card in a free slot:",
                    "  - in the machine's settings, Cards: pick " + VideoCardName + " for a slot",
                    "    (or the Cirrus Logic CL-GD5428 card, in a 16-bit slot);",
                    "  - or as a machine argument (also in an .ini script): --isa5=" + VgaDisplayAdapterCard.CardId,
                    "    or --isa5=" + CirrusGd5428Card.CardId + " (slot 5 is where the default card set has the video card).",
                    string.Empty,
                    "Then reset the machine.",
                };
                screen = RetroCore.Chips.Terminal.NoticeScreen.Build("No video card", lines);
                _noVideoCardScreen = screen;
            }
            return screen;
        }

        // The video card's name as the card list shows it.
        private static string VideoCardName => "IBM PS/2 Display Adapter (VGA)";

        // The time stamp on each ISA trace record: CPU cycles since power-on.
        private ulong ReadCpuCycles() => (ulong)_cpu.TotalCycles;

        // ── IConfigurableMachine ────────────────────────────────────────────

        /// <summary>
        /// Forward command-line arguments to the machine.
        /// </summary>
        /// <remarks>
        /// Supported switches:
        ///  - <c>--rom:bios=PATH</c> or <c>--bios=PATH</c> — override the BIOS slot, then re-resolve.
        ///  - <c>--rom:CARD.SLOT=PATH</c> — the file for a ROM of an ISA card, for example
        ///    <c>--rom:sb20.dsp=PATH</c> for the Sound Blaster 2.0's DSP program; a card in a slot that
        ///    uses it is fitted again.
        ///  - <c>--floppy=PATH</c> or <c>--disk=PATH</c> — mount a floppy in drive A:.
        ///  - <c>--ext-ram=KB</c> — extended RAM above 1 MB in KiB (0 to <see cref="MaxExtendedRamKb"/>); swaps the RAM and resets.
        ///  - <c>--ram=MB</c> — on a chipset board, the DRAM on its SIMMs: 1, 2, 4, 8, 16 or 32 MB; resets.
        ///  - <c>--tty0=VALUE</c> .. <c>--tty3=VALUE</c> — what each serial port is connected to:
        ///    terminal, tcp-server:PORT, tcp-client:HOST:PORT, modem:PORT, mouse or none (see <see cref="SerialConnectionSetting"/>).
        ///    tty0 is COM1 (/dev/tty1a in Xenix), tty1 is COM2 (/dev/tty2a), tty2 is COM3, tty3 is COM4.
        ///  - <c>--cdrom=true</c> or <c>--cdrom=false</c> — fit or take out the IDE CD-ROM drive on the second channel; resets.
        ///  - <c>--fpu=true</c> or <c>--fpu=false</c> — on a 486 board, fit the 486 DX's math unit (with the AT
        ///    numeric error circuit on IRQ 13 and port F0h) or leave the 486 SX; resets.
        ///  - The older card settings, read only from old .ini lines (since 2026-11-18 the slots are
        ///    the only place that says which cards are fitted; <see cref="ApplyOldSettings"/>): each
        ///    becomes a change to the card list, applied before the card list arguments below.
        ///    <c>--serial-ports=N</c> (1 to 4) puts a serial card set to COM1 .. COMN in free slots
        ///    and takes out the ones set above COMN; <c>--adlib=true</c> puts the AdLib card in the
        ///    highest free slot (<c>false</c> takes it out); <c>--ne2000=true</c> puts an NE2000 in the
        ///    first free 16-bit slot (<c>false</c> takes the first one out); <c>--ne2000-io=300</c>
        ///    (320, 340, 360) and <c>--ne2000-irq=2</c> (3, 4, 5) set the first NE2000's jumpers. A
        ///    card that finds no free slot, or clashes with one in the list, is left out with a
        ///    problem in plain words (<see cref="PcFamilyMachineBase.CardSetupProblems()"/>); resets when a card changes.
        ///  - <c>--ne2000-mac=default</c> or <c>--ne2000-mac=custom:XX:XX:XX:XX:XX:XX</c> — the NE2000's station address; resets.
        ///  - <c>--net=none</c> or <c>--net=pcap</c>, and <c>--net-device=NAME</c> — the host network the NE2000 reaches.
        ///  - <c>--isaN=CARD[,JUMPER=VALUE...]</c>, <c>--isaN=empty</c> and <c>--isaN.portM=CONNECTION</c> — the card
        ///    list: which card is in ISA slot N, its jumpers, and what its serial ports are connected to
        ///    (<see cref="IsaCardSetup"/>). Applied after the settings above, so it wins where both say
        ///    something; resets when a card changes. For a printer port: <c>--isa3=parallel</c> (378h, IRQ 7)
        ///    or <c>--isa3=parallel,io=278</c>; what is printed shows in the printer window. For a game
        ///    port: <c>--isa4=gameport</c> (201h, no jumpers); the host's game controllers 0 and 1 are
        ///    its joysticks A and B. The hard disk and floppy controllers are cards in the default set:
        ///    <c>--isa6=atdisk</c> (IBM AT Fixed Disk and Diskette Drive Adapter: hard disks at 1F0h and
        ///    3F6h, IRQ 14; floppy drives at 3F0h, IRQ 6, DMA 2; jumpers <c>disk=170</c> and
        ///    <c>diskette=370</c> for the secondary addresses) and <c>--isa8=ide2</c> (the second IDE
        ///    channel, 170h and 376h, IRQ 15, where the CD-ROM drive goes). <c>--isa6=empty</c> takes
        ///    the adapter out; a card list from before they were cards gets them back.
        ///  - The video card is card vga (the VGA chip at 3B0h-3DFh, its display memory at
        ///    A0000h-BFFFFh and the model's video BIOS at C0000h), <c>--isa5=vga</c> in the default
        ///    card set; <c>--isa5=empty</c> takes it out, and the machine's screen then says so.
        ///  - <c>--isa-list=4</c> — the card list version, written first in every saved list and
        ///    .ini line: the card list arguments are then taken exactly as written, so a list with
        ///    no disk card or no video card keeps it that way. A list of version 2 (written on
        ///    2026-11-18 before the video card was a card) gets the video card back when it names
        ///    none; a list with no version gets the disk cards back too.
        /// </remarks>
        /// <param name="args">Command-line arguments.</param>
        /// <exception cref="ArgumentException">
        /// <c>--ext-ram</c> is not a whole number from 0 to <see cref="MaxExtendedRamKb"/>.
        /// Or <c>--serial-ports</c> is not 1 to 4, or a <c>--ttyN</c> value is not a serial connection,
        /// or <c>--cdrom</c> or <c>--adlib</c> is not true or false, or an ne2000 setting or
        /// <c>--net</c> has a value it does not take, or a card list argument does not read.
        /// </exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            bool romChanged = false;
            bool cardRomChanged = false;
            bool ramChanged = false;
            bool portsChanged = false;
            bool ne2000MacChanged = false;
            bool netSeen = false;
            string netMode = string.Empty;
            string netDevice = string.Empty;
            string? mouse = null;
            // The card list arguments (--isaN=..., --isaN.portM=...), applied after the older
            // settings so the card list wins where both say something (PcFamilyMachineBase.IsaCards.cs).
            List<string>? cardArgs = null;
            // The older card settings of old .ini lines (serial-ports, adlib, ne2000, ne2000-io,
            // ne2000-irq), checked here and turned into card list changes (ApplyOldSettings), and
            // the ttyN settings of this call, which give the ports of cards those changes fit.
            Dictionary<string, string>? oldCardSettings = null;
            Dictionary<string, string>? ttySettings = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (IsaCardSetup.IsSetupArg(a))
                {
                    cardArgs ??= new List<string>();
                    cardArgs.Add(a);
                }
                else if (a.StartsWith("--rom:bios=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--rom:bios=".Length).Trim();
                    if (path.Length > 0) { RomOverrides["bios"] = path; romChanged = true; }
                }
                else if (a.StartsWith("--bios=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--bios=".Length).Trim();
                    if (path.Length > 0) { RomOverrides["bios"] = path; romChanged = true; }
                }
                else if (a.StartsWith("--rom:", StringComparison.OrdinalIgnoreCase) && a.IndexOf('=') > 0 && a.IndexOf('.', 0, a.IndexOf('=')) > 0)
                {
                    // A card's ROM: --rom:CARD.SLOT=PATH (--rom:sb20.dsp=PATH), see the card list remarks.
                    int equals = a.IndexOf('=');
                    string slotName = a.Substring("--rom:".Length, equals - "--rom:".Length).Trim();
                    string path = a.Substring(equals + 1).Trim();
                    if (path.Length > 0) { RomOverrides[slotName] = path; cardRomChanged = true; }
                }
                else if (a.StartsWith("--floppy=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--floppy=".Length).Trim();
                    if (System.IO.File.Exists(path)) LoadFloppyDisk(0, path);
                }
                else if (a.StartsWith("--disk=", StringComparison.OrdinalIgnoreCase))
                {
                    string path = a.Substring("--disk=".Length).Trim();
                    if (System.IO.File.Exists(path)) LoadFloppyDisk(0, path);
                }
                else if (a.StartsWith("--ram=", StringComparison.OrdinalIgnoreCase))
                {
                    string text = a.Substring("--ram=".Length).Trim();
                    if (_chipset == null)
                    {
                        throw new ArgumentException(
                            "ram sets the SIMMs of a chipset board; this board takes ext-ram (KB above 1 MB).", nameof(args));
                    }
                    if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int mb))
                    {
                        throw new ArgumentException($"ram must be 1, 2, 4, 8, 16 or 32 (MB), not '{text}'.", nameof(args));
                    }
                    Cs4031DramDepth[] banks = Cs4031Chipset.BanksForMegabytes(mb);
                    int kb = Cs4031Chipset.ExtendedKb(banks);
                    if (kb != _extendedRamKb)
                    {
                        _chipset.InstallSimms(banks);
                        _extendedRamKb = kb;
                        WriteCmosExtendedMemorySize();
                        _rtc.RecomputeChecksum();
                        ramChanged = true;
                    }
                }
                else if (a.StartsWith("--ext-ram=", StringComparison.OrdinalIgnoreCase))
                {
                    string text = a.Substring("--ext-ram=".Length).Trim();
                    if (_chipset != null)
                    {
                        throw new ArgumentException(
                            "This board's memory is the SIMMs on its chipset; set it with ram (MB), not ext-ram.", nameof(args));
                    }
                    int max = MaxExtendedRamKb;
                    if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int kb) || kb > max)
                    {
                        throw new ArgumentException(
                            $"ext-ram must be a whole number of KB from 0 to {max} on this machine, not '{text}'.", nameof(args));
                    }
                    if (kb != _extendedRamKb)
                    {
                        SetExtendedRam(kb);
                        ramChanged = true;
                    }
                }
                else if (TryOldCardSettingName(a, out string oldName))
                {
                    // serial-ports, adlib, ne2000, ne2000-io, ne2000-irq: a bad value is refused
                    // now, so it changes nothing; a good one becomes a card list change below.
                    string text = a.Substring(oldName.Length + 3);
                    if (!TryReadOldCardSetting(oldName, text, out string value, out string oldError))
                    {
                        throw new ArgumentException(oldError, nameof(args));
                    }
                    oldCardSettings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    oldCardSettings[oldName] = value;
                }
                else if (a.StartsWith("--tty", StringComparison.OrdinalIgnoreCase) && a.Length >= 7 && a[6] == '='
                         && a[5] >= '0' && a[5] < '0' + MaxSerialPorts)
                {
                    int port = a[5] - '0';
                    string text = a.Substring(7);
                    // Check the text now, so a bad value is reported even while the mouse holds the port.
                    if (!SerialConnectionSetting.TryParse(text, out _, out string? ttyError))
                    {
                        throw new ArgumentException("tty" + port + ": " + ttyError, nameof(args));
                    }
                    RequestSerialConnection(port, text);
                    ttySettings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    ttySettings["tty" + port] = text;
                }
                else if (a.StartsWith("--mouse=", StringComparison.OrdinalIgnoreCase))
                {
                    mouse = a.Substring("--mouse=".Length).Trim();
                }
                else if (a.StartsWith("--cdrom=", StringComparison.OrdinalIgnoreCase))
                {
                    string text = a.Substring("--cdrom=".Length).Trim();
                    bool fit;
                    if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) fit = true;
                    else if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) fit = false;
                    else throw new ArgumentException($"cdrom must be true or false, not '{text}'.", nameof(args));
                    if (fit != (_cdRom != null))
                    {
                        SetCdRomFitted(fit);
                        portsChanged = true;
                    }
                }
                else if (a.StartsWith("--fpu=", StringComparison.OrdinalIgnoreCase))
                {
                    string text = a.Substring("--fpu=".Length).Trim();
                    bool fit;
                    if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)) fit = true;
                    else if (string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) fit = false;
                    else throw new ArgumentException($"fpu must be true or false, not '{text}'.", nameof(args));
                    if (fit != MathUnitFitted)
                    {
                        SetMathUnitFitted(fit);
                        portsChanged = true;
                    }
                }
                else if (a.StartsWith("--ne2000-mac=", StringComparison.OrdinalIgnoreCase))
                {
                    string text = a.Substring("--ne2000-mac=".Length).Trim();
                    // Read first, so a bad address changes nothing (SetNe2000Mac).
                    if (SetNe2000Mac(text))
                    {
                        ne2000MacChanged = true;
                    }
                }
                else if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryRead(a, ref netMode, ref netDevice))
                {
                    netSeen = true;
                }
                else if (RetroCore.Machines.Base.Network.HostNetworkOptions.TryReadCard(a, Ethernet))
                {
                    // Which card the network options are for; used below, when the cards are fitted.
                }
            }

            if (ne2000MacChanged)
            {
                // A new station address is in the cards' PROM, which a driver reads at start.
                portsChanged = true;
            }
            if (cardRomChanged && RefitCardsWithRoms())
            {
                portsChanged = true;
            }
            if ((cardArgs != null || oldCardSettings != null)
                && ApplyCardArgs(cardArgs ?? new List<string>(), oldCardSettings, ttySettings))
            {
                portsChanged = true;
            }
            if (netSeen)
            {
                Ethernet.ApplyHostNetworking(netMode, netDevice);
            }

            // The port forwards saved with the setup (net-forward), on the backend just chosen.
            RetroCore.Machines.Base.Network.PortForwardOptions.Apply(Ethernet, args);

            // The modems' phone book (modem-phonebook), read at each call the modems place.
            ApplyModemPhoneBook(args);

            // After the tty settings, so the mouse takes its port whatever order they came in.
            if (mouse != null)
            {
                SetMouse(mouse);
            }

            if (romChanged)
            {
                ResolveAndInstallBios();
            }
            if (romChanged || ramChanged || portsChanged)
            {
                Reset();
            }
        }

        // ── NE2000 network card ─────────────────────────────────────────────

        // ── IDE CD-ROM drive ────────────────────────────────────────────────

        /// <summary>
        /// Fit the IDE CD-ROM drive as master of the secondary channel, or take it out.
        /// </summary>
        /// <param name="fit">
        /// <c>true</c> to fit the drive; <c>false</c> to take it out, with any disc in it.
        /// </param>
        private void SetCdRomFitted(bool fit)
        {
            if (fit)
            {
                _cdRom = new AtapiCdRomDevice(0);
                _ideChannel2.AttachDevice(_cdRom, 0);
                return;
            }
            _ideChannel2.DetachDevice(0);
            _cdRom = null;
            (_cdRomDisc as IDisposable)?.Dispose();
            _cdRomDisc = null;
        }

        /// <summary>
        /// Fit the 486 DX's math unit with the AT numeric error circuit, or take it out (the
        /// 486 SX).
        /// </summary>
        /// <remarks>
        /// <para>The unit is the processor's own (<see cref="Cpu8086.FitMathUnit"/>). FERR# goes
        /// through <see cref="PcAtMathErrorLatch"/> to IRQ 13, input 5 of the second 8259 (the AT
        /// wiring; i486 DX data sheet section 7.2.15). CMOS 14h bit 1 says "math coprocessor
        /// present" (IBM AT Technical Reference, CMOS equipment byte) and is set to match.</para>
        /// </remarks>
        /// <param name="fit">
        /// <c>true</c> to fit the unit; <c>false</c> to take it out.
        /// </param>
        /// <exception cref="ArgumentException">
        /// The board's processor is not a 486.
        /// </exception>
        private void SetMathUnitFitted(bool fit)
        {
            if (_cpu.Level < CpuLevel.Intel80486)
            {
                throw new ArgumentException("fpu fits the 486 DX's math unit; this board's processor is not a 486.", "args");
            }
            if (!fit && _cpu.Level >= CpuLevel.Intel80486DX)
            {
                throw new ArgumentException("This board's processor is the later 486 DX (the one with the CPUID instruction), which always has its math unit, so fpu cannot be false here.", "args");
            }
            if (_mathErrorLatch != null)
            {
                _mathErrorLatch.Reset();
                _bus.DetachDevice(_mathErrorLatch.Name);
                _mathErrorLatch = null;
            }
            _cpu.FitMathUnit(fit);
            RetroCore.CPU.Intelx86.MathUnit.X87MathUnit? unit = _cpu.FloatUnit;
            if (unit != null)
            {
                _mathErrorLatch = new PcAtMathErrorLatch(unit, DriveMathErrorIrq);
                _bus.AttachIODevice(_mathErrorLatch);
            }
            byte equipment = _rtc.ReadRegisterDirect(0x14);
            equipment = fit ? (byte)(equipment | 0x02) : (byte)(equipment & ~0x02);
            _rtc.WriteRegisterDirect(0x14, equipment);
            _rtc.RecomputeChecksum();
        }

        // IRQ 13 is not on an ISA slot pin: the board wires the math error latch to input 5 of
        // the second 8259.
        private void DriveMathErrorIrq(bool level)
        {
            _slavePic.SetIRQ(5, level);
        }

        /// <summary>
        /// Put a disc in the CD-ROM drive, taking out the one already there.
        /// </summary>
        /// <param name="disc">
        /// The disc image; the machine owns it from here on and disposes it when it comes out.
        /// </param>
        /// <param name="name">
        /// The image name, for the log.
        /// </param>
        /// <returns>
        /// <c>true</c> when the disc is in; <c>false</c> when no drive is fitted, or the disc in
        /// the drive is locked in by the running program.
        /// </returns>
        private bool InsertCdRom(ICdRomMedium disc, string name)
        {
            if (_cdRom == null)
            {
                (disc as IDisposable)?.Dispose();
                Logger.Log("[PCAT] No CD-ROM drive is fitted; set the cdrom option to true first.", Logger.LogLevel.Warning);
                return false;
            }
            if (_cdRom.Medium != null && !EjectCdRom())
            {
                (disc as IDisposable)?.Dispose();
                Logger.Log("[PCAT] The disc in the CD-ROM drive is locked in by the running program; it cannot be changed now.", Logger.LogLevel.Warning);
                return false;
            }
            try
            {
                _cdRom.InsertMedium(disc);
            }
            catch (ArgumentException ex)
            {
                (disc as IDisposable)?.Dispose();
                Logger.Log($"[PCAT] CD-ROM mount failed: {ex.Message}", Logger.LogLevel.Warning);
                return false;
            }
            _cdRomDisc = disc;
            Logger.Log($"[PCAT] CD-ROM: {name} ({CdRomImage.Describe(disc)}) is in the drive.", Logger.LogLevel.Machine);
            return true;
        }

        /// <summary>
        /// Press the CD-ROM drive's eject button.
        /// </summary>
        /// <returns>
        /// <c>true</c> when the tray opened; <c>false</c> when no drive is fitted, or the running
        /// program has locked the disc in.
        /// </returns>
        private bool EjectCdRom()
        {
            if (_cdRom == null || !_cdRom.EjectMedium())
            {
                return false;
            }
            (_cdRomDisc as IDisposable)?.Dispose();
            _cdRomDisc = null;
            return true;
        }

        // ── IInputMachine (host key → AT scan code → 8042 controller) ──────

        /// <summary>
        /// Host key DOWN → IBM PC/AT make code, injected into the 8042 keyboard
        /// controller (which raises IRQ1 and presents the byte at port 0x60).
        /// </summary>
        /// <param name="key">The host key.</param>
        void IInputMachine.KeyDown(HostKey key)
        {
            // In text-input mode TextInput synthesises Shift per character, so drop the
            // physical Shift here (it would double-apply, and its make 0x2A collides with
            // the synthetic Shift). Raw mode keeps it. Mirrors the PC/XT.
            // What is dropped is only the scan code: the host Shift is still remembered,
            // because a key that types no character (Tab, the arrows, the F keys) never
            // comes through TextInput and so gets no Shift from there. Shift+Tab arrived
            // as a plain Tab before this, and Windows 3.11 Setup could not step back
            // between its buttons (2026-11-09).
            if (_textInputMode && (key == HostKey.LeftShift || key == HostKey.RightShift))
            {
                _hostShiftHeld = true;
                return;
            }
            if (_textInputMode && _hostShiftHeld && !_shiftSentToPc)
            {
                // The Shift goes to the PC now, just before the key it is held over, as the
                // right Shift (see TextInput for why not the left one).
                _kbc.InjectScanCode(RightShiftMake);
                _shiftSentToPc = true;
            }
            if (PcScanCodeSet1.TryMapHostKey(key, out byte scan, out bool extended))
            {
                // Gray navigation keys, right Ctrl/Alt, keypad Enter / '/' are E0-prefixed:
                // the guest BIOS needs the 0xE0 lead byte to tell them apart from the numeric
                // keypad (which shares the base make code). Emit E0 then the make code,
                // as ONE keystroke: the keyboard stores both bytes or neither (IBM 7531/7532
                // Technical Reference, page 4-3).
                if (extended)
                {
                    Span<byte> pair = stackalloc byte[2];
                    pair[0] = 0xE0;
                    pair[1] = scan;
                    _kbc.InjectScanCodes(pair);
                }
                else
                {
                    _kbc.InjectScanCode(scan);
                }
            }
        }

        /// <summary>
        /// Host key UP → IBM PC/AT break code (make code | 0x80), injected into the 8042
        /// keyboard controller.
        /// </summary>
        /// <param name="key">The host key.</param>
        void IInputMachine.KeyUp(HostKey key)
        {
            if (_textInputMode && (key == HostKey.LeftShift || key == HostKey.RightShift))
            {
                // Release the Shift on the PC only if KeyDown sent one for a key under it.
                _hostShiftHeld = false;
                if (_shiftSentToPc)
                {
                    _kbc.InjectScanCode(RightShiftBreak);
                    _shiftSentToPc = false;
                }
                return;
            }
            if (PcScanCodeSet1.TryMapHostKey(key, out byte scan, out bool extended))
            {
                // Break for an E0-prefixed key is 0xE0 then (make | 0x80), one keystroke.
                if (extended)
                {
                    Span<byte> pair = stackalloc byte[2];
                    pair[0] = 0xE0;
                    pair[1] = (byte)(scan | 0x80);
                    _kbc.InjectScanCodes(pair);
                }
                else
                {
                    _kbc.InjectScanCode((byte)(scan | 0x80));
                }
            }
        }

        /// <summary>
        /// Record the host input-routing mode. In text-input mode the physical Shift key is
        /// ignored because <see cref="IInputMachine.TextInput(char)"/> emits its own Shift
        /// make/break per character; in raw mode the physical Shift flows through normally.
        /// </summary>
        /// <param name="textInputActive"><see langword="true"/> when the host is in text-input mode.</param>
        void IInputMachine.SetTextInputMode(bool textInputActive) => _textInputMode = textInputActive;

        /// <summary>
        /// Accept a layout-correct character from the host and inject the scan-code sequence
        /// a real typist would produce: the make/break pair, wrapped in a Shift make/break
        /// for characters that require Shift on a US layout (uppercase letters and shifted
        /// symbols). Characters with no US scan code but a Code Page 437 glyph (Nordic
        /// <c>æ ø å</c>, accented letters) are entered via the BIOS ALT+numpad method.
        /// </summary>
        /// <param name="c">The character typed.</param>
        void IInputMachine.TextInput(char c)
        {
            if (PcScanCodeSet1.TryMapChar(c, out byte scan, out bool needsShift))
            {
                // Synthesise with the RIGHT Shift (make 0x36 / break 0xB6), NOT the left
                // Shift: the left-Shift break 0x2A|0x80 = 0xAA is also the keyboard BAT
                // (self-test) byte, which the BIOS does not treat as "Shift released", so
                // the Shift flag would stick ON and every following character comes out
                // shifted. Right Shift's break 0xB6 has no such collision.
                // A Shift KeyDown already sent for an earlier key is still down on the PC. A
                // character that needs it makes it again (a held key repeating its make is
                // what a keyboard does) and breaks it after; one that must not be shifted
                // has it broken first. Either way the PC ends with Shift up, so the next
                // key with no character under a still-held host Shift sends a fresh make.
                if (_shiftSentToPc && !needsShift) _kbc.InjectScanCode(RightShiftBreak);
                _shiftSentToPc = false;
                if (needsShift) _kbc.InjectScanCode(RightShiftMake);
                _kbc.InjectScanCode(scan);
                _kbc.InjectScanCode((byte)(scan | 0x80));
                if (needsShift) _kbc.InjectScanCode(RightShiftBreak);
                return;
            }
            // Control characters 01h-1Ah (Ctrl-A to Ctrl-Z; backspace, tab and return were
            // mapped above as their own keys): a typist holds the left Ctrl (make 1Dh, break
            // 9Dh) and presses the letter. An OS that reads the keyboard itself, as SCO Xenix
            // 286 does at "Type CONTROL-d to proceed", sees exactly those keys.
            if (c >= (char)0x01 && c <= (char)0x1A)
            {
                const byte ctrlMake = 0x1D;
                const byte ctrlBreak = 0x1D | 0x80;
                if (PcScanCodeSet1.TryMapChar((char)('a' + (c - 1)), out byte letter, out bool _))
                {
                    _kbc.InjectScanCode(ctrlMake);
                    _kbc.InjectScanCode(letter);
                    _kbc.InjectScanCode((byte)(letter | 0x80));
                    _kbc.InjectScanCode(ctrlBreak);
                }
                return;
            }
            if (PcScanCodeSet1.TryMapToCp437(c, out byte cp437)) SendAltNumpadCode(cp437);
        }

        // Numpad make codes for digits 0-9 (set 1), indexed by digit.
        private static readonly byte[] NumpadDigitScanCodes =
        {
            0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49,
        };

        // Enter an arbitrary byte (0-255) via the IBM BIOS ALT+numpad method: hold the left
        // ALT (make 0x38), tap the decimal digits on the numeric keypad, then release ALT
        // (break 0xB8). The BIOS accumulates the value while ALT is held and, on release,
        // places the resulting Code Page 437 byte in the keyboard buffer.
        private void SendAltNumpadCode(byte value)
        {
            const byte altMake = 0x38;
            const byte altBreak = 0x38 | 0x80;
            _kbc.InjectScanCode(altMake);
            int v = value;
            int hundreds = v / 100;
            int tens = (v / 10) % 10;
            int ones = v % 10;
            if (hundreds > 0)
            {
                _kbc.InjectScanCode(NumpadDigitScanCodes[hundreds]);
                _kbc.InjectScanCode((byte)(NumpadDigitScanCodes[hundreds] | 0x80));
            }
            if (hundreds > 0 || tens > 0)
            {
                _kbc.InjectScanCode(NumpadDigitScanCodes[tens]);
                _kbc.InjectScanCode((byte)(NumpadDigitScanCodes[tens] | 0x80));
            }
            _kbc.InjectScanCode(NumpadDigitScanCodes[ones]);
            _kbc.InjectScanCode((byte)(NumpadDigitScanCodes[ones] | 0x80));
            _kbc.InjectScanCode(altBreak);
        }

        // True while the host routes printable characters via TextInput (see SetTextInputMode).
        private bool _textInputMode;

        // Typing mode only: the host Shift key is held, and whether a right Shift make has been
        // sent to the PC for a key with no character pressed under it (see KeyDown).
        private bool _hostShiftHeld;
        private bool _shiftSentToPc;

        // Right Shift make and break, scan code set 1 (IBM PC AT Technical Reference, keyboard
        // scan codes): 36h, and 36h with the break bit.
        private const byte RightShiftMake = 0x36;
        private const byte RightShiftBreak = 0x36 | 0x80;

        // ── Lifecycle ───────────────────────────────────────────────────────

        /// <summary>
        /// Reset the machine: reset the CPU (which comes up fetching from the x86 reset
        /// vector), and clear the keyboard scan-code buffer and the port latches. RAM and ROM
        /// contents are preserved, and time goes on.
        /// </summary>
        public override void Reset()
        {
            _cpu.Reset();

            _port61 = 0x00;
            _refreshToggle = false;
            _speakerOut = false;
            // The AdLib card is an ISA card now: Isa.Reset() below (the bus RESET DRV line)
            // resets its chip, so it starts silent as at power on (AdLibCard.Reset).
            _port92 = 0x00;
            _pendingPort92ResetClocks = -1;
            _fastA20 = false;
            _shutdownResets = 0;
            _biosDebugLog.Clear();
            _kbc.Reset();
            // SYSRESET resets the chipset's registers: the DRAM is off again until the BIOS
            // builds the map (CS4031 data sheet p.62). A CPU-only reset (PulseCpuReset) does not.
            _chipset?.Reset();
            // Port 92h is clear again and the 8042 is back at its power-on output port, so
            // the A20 line takes the OR of the two afresh.
            UpdateA20Line();

            // The adapter ties the UART's MASTER RESET to the bus RESET DRV line, so a machine reset
            // resets every serial port (NS16450 data sheet: MR clears IER, IIR, LCR, MCR, LSR and
            // MSR's deltas; the divisor latch keeps its value). The line keeps what is connected.
            // Each serial port is a card now (PcSerialCard.Reset), and RESET DRV reaches every
            // card in a slot. A card that is not fitted is reset by the machine reset that
            // follows putting it in: changing the number of ports resets the machine
            // (ConfigureFromArgs).
            Isa.Reset();

            RunState = MachineRunState.Stopped;

            Logger.Log(
                $"[PCAT] Reset — CS:IP={_cpu.Registers.State.CS:X4}:{_cpu.Registers.State.IP:X4} (linear 0x{_cpu.LinearPC:X5}); BIOS at 0x{_biosStart:X5}-0x{_biosEnd:X5}.",
                Logger.LogLevel.Machine);
        }

        /// <summary>
        /// Run up to <paramref name="maxInstructions"/> x86 instructions. Each
        /// instruction advances the device scheduler by its own clock count (HARD RULE #0 — the
        /// scheduler owns the chip Tick), so the chips see elapsed time at the CPU clock.
        /// Bails early when <see cref="MachineBase.Stop"/> is requested or the CPU halts (HLT) with interrupts disabled,
        /// and at <see cref="MachineBase.RunEndTick"/>, also between two repetitions of a string instruction.
        /// </summary>
        /// <param name="maxInstructions">Upper bound on retired instructions this invocation.</param>
        /// <returns>The number of instructions actually retired.</returns>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            EnterRunning();
            long executed = 0;
            long endTick = RunEndTick;
            // Neither is replaced while the machine runs, so the loop keeps them at hand.
            Cpu8086 cpu = _cpu;
            RetroCore.Machines.Base.Scheduler.DeviceScheduler scheduler = DeviceScheduler!;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int batch = Math.Min(1024, maxInstructions - (int)executed);
                    for (int i = 0; i < batch; i++)
                    {
                        // The time the host gave is over. A repeated string instruction ends the run
                        // between two repetitions, where the processor also takes interrupts (80386
                        // PRM, REP), and goes on in the next run. In the memory test of a BIOS one
                        // of them takes longer than a picture: 44 ms on the 286.
                        if (scheduler.CurrentTick >= endTick)
                        {
                            return executed;
                        }

                        // The chips move by CPU cycles (Ronny's decision of 2026-11-09: the PC/AT is
                        // timed like MAME): each instruction costs its clock count for this CPU
                        // (the cycle labels on the x86 handlers), and the scheduler, whose base
                        // rate is the CPU clock, advances by exactly that many ticks, so every chip
                        // sees elapsed time = cycles / CPU clock. The AMI 486 BIOS needs this: it
                        // times 1000 x DIV r16 against 1000 x DIV r8 with timer channel 2, and with
                        // one tick per instruction the difference was 0 and it divided by it.
                        //
                        // The host budgets each frame in CPU cycles (EmulationEngine measures
                        // cycles per Run unit), so a cycle-paced machine no longer over-runs the
                        // frame; that was the reason this loop used one tick per instruction
                        // before.
                        int cycles = cpu.ExecuteOne();

                        // The debugger stopped the CPU: at a breakpoint in front
                        // of an instruction, where nothing ran and cycles is 0, or right after the
                        // instruction that hit a data breakpoint. The chips get what it took and the
                        // run ends here, as in MachineBase.RunScheduled.
                        if (cpu.StopMode != RetroCore.CPU.Base.StopMode.NONE)
                        {
                            scheduler.ProcessTicks(cycles);
                            // A reset would clear the CPU's stop, so one that is due comes when the CPU goes on.
                            if (_pendingPort92ResetClocks >= 0) _pendingPort92ResetClocks = Math.Max(0, _pendingPort92ResetClocks - cycles);
                            EnterStoppedByCpu(cpu.StopMode, cpu.LastStopReason);
                            return executed;
                        }

                        // Clocks the two DMA controllers too — they are registered devices,
                        // last in registration order.
                        scheduler.ProcessTicks(cycles);

                        // A port 92h reset on its way to the CPU (CS4031 board).
                        if (_pendingPort92ResetClocks >= 0)
                        {
                            _pendingPort92ResetClocks -= cycles;
                            if (_pendingPort92ResetClocks <= 0)
                            {
                                _pendingPort92ResetClocks = -1;
                                PulseCpuReset("Port-92h bit 0 rose 16 bus clocks ago (CS4031 soft reset)");
                            }
                        }

                        // The CPU goes straight on to its next instruction, as it nearly always does: this
                        // one is finished, and there is no shutdown and no halt to look after below.
                        if (cpu.IsBoundaryClear)
                        {
                            executed++;
                            continue;
                        }

                        // Count whole instructions only. A REP string instruction runs one repetition
                        // per ExecuteOne call so the chips move on and an interrupt can come between two
                        // repetitions (80386 PRM, REP); until it is finished the CPU sits on it with
                        // RepContinuing set, and the call that finishes it counts once. Counting every
                        // call made a long string eat the instruction budget (2026-11-20).
                        if (!cpu.Registers.State.RepContinuing)
                        {
                            executed++;
                        }

                        // Phase 2 (2026-09-06): CPU shutdown. Normally OnCpuShutdown
                        // already pulsed the reset from inside ExecuteOne and the flag
                        // is clear again here. It is still set when (a) the reset
                        // budget is used up — stop the machine with a clear message
                        // instead of spinning on a core that retires nothing — or
                        // (b) a host forced the flag without the callback (a test):
                        // give that the same board reset.
                        if (cpu.Registers.State.Shutdown)
                        {
                            if (_shutdownResets > MaxShutdownResets)
                            {
                                EnterHalted($"CPU shutdown (triple fault) repeated {_shutdownResets} times");
                                return executed;
                            }
                            OnCpuShutdown();
                            continue;
                        }

                        // CLI; HLT handling.
                        if (cpu.Registers.State.Halted && !cpu.Registers.State.IF)
                        {
                            // A halted CPU with interrupts off waits for NMI or RESET, in
                            // real and in protected mode alike. The board resets the CPU on
                            // a SHUTDOWN bus cycle (triple fault, handled above), never on a
                            // HALT cycle. Intel 80286 Programmer's Reference Manual, 11.6
                            // Shutdown: "The 80286 externally signals shutdown as a Halt bus
                            // cycle with A1 = 0", so the board can tell the two apart, and
                            // "the NMI or RESET input will force the 80286 out of shutdown".
                            // A port 92h reset already on its way still reaches the halted
                            // CPU: that is what its delay is for (CS4031 data sheet p.55).
                            if (_pendingPort92ResetClocks >= 0)
                            {
                                continue;
                            }
                            EnterHalted("HLT (interrupts disabled)");
                            return executed;
                        }
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    EnterStopped();
                }
                // Save the CMOS once the guest changed it (BIOS setup, the clock set from DOS);
                // the framework writes it at most once per autosave interval.
                ServiceNonVolatileMemory(executed);
            }
            return executed;
        }

        // The CPU clock used to be exposed here as an internal shadow of the same name. It is
        // now the inherited MachineBase.CpuClockHz, set in the constructor from _cpuClockHz —
        // same value, one name, and readable by hosts rather than only by tests.

        // A throwaway scheduler tick handed to the event-driven DMA each cycle.
        private static readonly SchedulerTick DmaTick = new SchedulerTick(0, 0);
    }
}
