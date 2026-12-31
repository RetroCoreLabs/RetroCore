//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Adapters.Console.Zilog;
using RetroCore.Chips.Intel.Floppy;
using RetroCore.Chips.Mostek;
using RetroCore.Chips.Sun;
using RetroCore.Chips.Sun.Sun4mBus;
using RetroCore.Chips.Zilog.SCC.Z8530;
using RetroCore.Machines.Base;
using RetroCore.SystemBus;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The NCR89C105 SLAVIO of a Sun-4m desktop and the devices on it: the two serial
    /// controllers with the keyboard, mouse and serial ports, the NVRAM and clock with the
    /// IDPROM, the floppy controller, the interrupt controller, the counter/timers and the
    /// auxiliary and system control registers.
    /// </summary>
    /// <remarks>
    /// <para><b>One part, every machine</b></para>
    /// The SPARCstation LX and the SPARCstation 4 and 5 carry the same 89C105 in SBus slot 4, at
    /// the same addresses (SPARCclassic Engine OEM Technical Manual Part One, Figures 6-2 to 6-4;
    /// the SS5 PROM's fourth instruction reads the system control register at 0x71F00000:
    /// <see cref="Sun4mSlavioAddresses.SlotFour"/>). The SPARCstation 10 and 20 have the same
    /// registers in obio space at other offsets (<see cref="Sun4mSlavioAddresses.Ss10Ss20Obio"/>).
    /// Each machine builds this part at its own addresses, installs it on its bus with <see cref="Install"/>, and schedules
    /// it with <see cref="Schedule"/>, so the wiring lives in one place.
    /// <para><b>Interrupts (NCR89C105 Figure 6-11)</b></para>
    /// The part wires its own sources into the interrupt controller: the counter/timers, the two
    /// SCCs, the floppy controller and the power-fail output. A source on another chip (the ESP,
    /// the DMA2 Ethernet channel, an SBus card) is wired by the machine with
    /// <see cref="IntCtl"/> and the source bit constants below. Bit 30, ME, is driven by both the
    /// 89C105's gated power-fail output and the CPU module's error request, so the machine reports
    /// the module error through <see cref="SetModuleError"/> and the part ORs the two.
    /// <para><b>Keyboard and mouse</b></para>
    /// Channel A of the keyboard / mouse SCC is the Type-4 keyboard (<see cref="SunType4Keyboard"/>)
    /// and channel B the Mouse Systems serial mouse (<see cref="SunSerialMouse"/>).
    /// </remarks>
    public sealed class Sun4mSlavio
    {
        private readonly Z8530SCC _sccKeyboard;
        private readonly Z8530SCC _sccSerial;
        private readonly Mostek48T08 _nvram;
        private readonly Intel82077AA _fdc;
        private readonly SlavioIntCtl _intCtl;
        private readonly SlavioTimer _timer;
        private readonly SlavioMisc _misc;
        private readonly SunType4Keyboard _keyboard;
        private readonly SunSerialMouse _mouse;
        private readonly Z8530ChannelConsole _ttya;
        private readonly Z8530ChannelConsole _ttyb;
        private readonly IMachineConsole[] _consoles;
        private readonly SlavioIntCtlCpuBusAdapter _processorInterrupts;
        private readonly SlavioIntCtlMasterBusAdapter _systemInterrupts;
        private readonly SlavioTimerBusAdapter _processorCounter;
        private readonly SlavioTimerBusAdapter _systemCounter;

        // The counters of processors 1 and up, on a board that has them. ASSUMPTION: each has the
        // registers and count of the 89C105's processor counter; no Sun document of the part with
        // four of them was found. No such processor is built, so their level 14 requests go nowhere.
        private readonly SlavioTimer[] _otherTimers;
        private readonly SlavioTimerBusAdapter[] _otherProcessorCounters;

        // The interrupt registers of those processors: they hold software interrupts, and no
        // device interrupt is sent to a processor that is not built.
        private readonly SlavioIntCtl[] _otherIntCtls;
        private readonly SlavioIntCtlCpuBusAdapter[] _otherProcessorInterrupts;
        private readonly SlavioMiscBusAdapter? _config;
        private readonly SlavioMiscBusAdapter _aux1;
        private readonly SlavioMiscBusAdapter? _aux2;
        private readonly SlavioMiscBusAdapter? _diag;
        private readonly SlavioMiscBusAdapter? _modem;
        private readonly SlavioMiscSysCtrlBusAdapter _systemControl;
        private readonly Sun4mSlavioAddresses _addresses;

        // The two drivers of ME (bit 30); the line is up while either is.
        private bool _powerFailRequest;
        private bool _moduleErrorRequest;

        /// <summary>
        /// Where the 32-byte IDPROM sits in the NVRAM: just below the clock.
        /// </summary>
        /// <remarks>
        /// Measured 2026-10-29: lx.bin reads NVRAM + 0x1FD8 to + 0x1FF7 during power-on.
        /// </remarks>
        public const int IdpromOffset = 0x1FD8;

        /// <summary>
        /// Master interrupt source bit of the keyboard / mouse SCC.
        /// </summary>
        public const int IrqKeyboardMouse = 14;

        /// <summary>
        /// Master interrupt source bit of the serial port SCC.
        /// </summary>
        public const int IrqSerial = 15;

        /// <summary>
        /// Master interrupt source bit E: the Ethernet, level 6.
        /// </summary>
        public const int IrqEthernet = 16;

        /// <summary>
        /// Master interrupt source bit of the SCSI controller.
        /// </summary>
        public const int IrqScsi = 18;

        /// <summary>
        /// Master interrupt source bit of the system counter/timer.
        /// </summary>
        public const int IrqSystemTimer = 19;

        /// <summary>
        /// Master interrupt source bit F: the floppy controller, level 11.
        /// </summary>
        public const int IrqFloppy = 22;

        /// <summary>
        /// Master interrupt source bit of SBus level 2 (bits 7 to 13 are SBus levels 1 to 7).
        /// </summary>
        /// <remarks>
        /// The DMA2 parallel port's sb_p_irq_ is open-drain on that line, not wired to the 89C105
        /// itself (the questions and answers at the end of part three of the SPARCclassic manual).
        /// </remarks>
        public const int IrqSbusLevel2 = 8;

        /// <summary>
        /// Master interrupt source bit of SBus level 5.
        /// </summary>
        public const int IrqSbusLevel5 = 11;

        /// <summary>
        /// Master interrupt source bit ME: the module error, level 15.
        /// </summary>
        public const int IrqModuleError = 30;

        /// <summary>
        /// Master interrupt source bit I: the MBus-to-SBus bridge, level 15.
        /// </summary>
        public const int IrqMbusSbusBridge = 29;

        /// <summary>
        /// Master interrupt source bit M: the ECC memory controller, level 15.
        /// </summary>
        public const int IrqMemoryController = 28;

        // From one processor's registers to the next (Sun4mSlavioAddresses.ProcessorCount).
        private const uint ProcessorStride = 0x1000;

        // The mouse sends a 5-byte packet at 1200 baud, about 24 packets a second.
        private const double MousePacketsPerSecond = 24.0;

        /// <summary>
        /// Builds the 89C105 and its devices, with the IDPROM written for <paramref name="idpromMachineType"/>.
        /// </summary>
        /// <param name="idpromMachineType">
        /// The machine type byte of the IDPROM (0x80 for the LX and the SS5).
        /// </param>
        /// <remarks>
        /// Every machine left the factory with its IDPROM written; without it the PROM prints "The
        /// IDPROM contents are invalid" and an Ethernet address of 0:0:0:0:0:0. The rest of the
        /// NVRAM starts blank, and the PROM writes its defaults there ("Incorrect configuration
        /// checksum").
        /// </remarks>
        public Sun4mSlavio(byte idpromMachineType)
            : this(idpromMachineType, Sun4mSlavioAddresses.SlotFour)
        {
        }

        /// <summary>
        /// Builds the SLAVIO and its devices at a board's own addresses, with the IDPROM written
        /// for <paramref name="idpromMachineType"/>.
        /// </summary>
        /// <param name="idpromMachineType">
        /// The machine type byte of the IDPROM.
        /// </param>
        /// <param name="addresses">
        /// Where the board decodes each register and device (<see cref="Sun4mSlavioAddresses.SlotFour"/>
        /// on the LX, SS4 and SS5, <see cref="Sun4mSlavioAddresses.Ss10Ss20Obio"/> on the SS10 and SS20).
        /// </param>
        public Sun4mSlavio(byte idpromMachineType, Sun4mSlavioAddresses addresses)
        {
            _addresses = addresses;
            _sccKeyboard = new Z8530SCC("scc-keyboard", channelPin: 2, dataCommandPin: 1);
            _sccKeyboard.SetAddressRange(addresses.SccKeyboard, addresses.SccKeyboard + 0x0F);
            _sccSerial = new Z8530SCC("scc-serial", channelPin: 2, dataCommandPin: 1);
            _sccSerial.SetAddressRange(addresses.SccSerial, addresses.SccSerial + 0x0F);
            _nvram = new Mostek48T08(startAddress: addresses.Nvram);
            byte[] idprom = SunIdpromBlob.Format(idpromMachineType);
            Array.Copy(idprom, 0, _nvram.NvramData, IdpromOffset, idprom.Length);
            _fdc = new Intel82077AA(addresses.Floppy);
            _intCtl = new SlavioIntCtl(addresses.InterruptMaskBits);
            _timer = new SlavioTimer();
            _misc = new SlavioMisc();

            SlavioMisc misc = _misc;
            _processorInterrupts = new SlavioIntCtlCpuBusAdapter(_intCtl, addresses.ProcessorInterrupt);
            _systemInterrupts = new SlavioIntCtlMasterBusAdapter(_intCtl, addresses.SystemInterrupt);
            _processorCounter = new SlavioTimerBusAdapter(_timer, channel: 1, addresses.ProcessorCounter);
            _systemCounter = new SlavioTimerBusAdapter(_timer, channel: 0, addresses.SystemCounter);
            _otherTimers = new SlavioTimer[addresses.ProcessorCount - 1];
            _otherProcessorCounters = new SlavioTimerBusAdapter[_otherTimers.Length];
            _otherIntCtls = new SlavioIntCtl[_otherTimers.Length];
            _otherProcessorInterrupts = new SlavioIntCtlCpuBusAdapter[_otherTimers.Length];
            for (int i = 0; i < _otherTimers.Length; i++)
            {
                _otherTimers[i] = new SlavioTimer { Name = $"SlavioTimer CPU {i + 1}" };
                _otherProcessorCounters[i] = new SlavioTimerBusAdapter(_otherTimers[i], channel: 1,
                    addresses.ProcessorCounter + ((uint)(i + 1) * ProcessorStride));
                _otherIntCtls[i] = new SlavioIntCtl { Name = $"SlavioIntCtl CPU {i + 1}" };
                _otherProcessorInterrupts[i] = new SlavioIntCtlCpuBusAdapter(_otherIntCtls[i],
                    addresses.ProcessorInterrupt + ((uint)(i + 1) * ProcessorStride));
            }
            _timer.AttachOtherProcessors(_otherTimers);
            if (addresses.Config is uint configBase)
            {
                _config = new SlavioMiscBusAdapter("SLAVIO configuration",
                    configBase, 1, _ => misc.ReadCfg(), (_, v) => misc.WriteCfg(v),
                    SlavioMiscBusAdapter.ConfigurationRegion);
            }
            _aux1 = new SlavioMiscBusAdapter("SLAVIO auxiliary I",
                addresses.Aux1, 1, _ => misc.ReadAux1(), (_, v) => misc.WriteAux1(v),
                SlavioMiscBusAdapter.Auxiliary1Region);
            if (addresses.Aux2 is uint aux2Base)
            {
                _aux2 = new SlavioMiscBusAdapter("SLAVIO auxiliary II",
                    aux2Base, 1, _ => misc.ReadAux2(), (_, v) => misc.WriteAux2(v),
                    SlavioMiscBusAdapter.Auxiliary2Region);
            }
            if (addresses.Diag is uint diagBase)
            {
                _diag = new SlavioMiscBusAdapter("SLAVIO diagnostic message",
                    diagBase, 1, _ => misc.ReadDiag(), (_, v) => misc.WriteDiag(v),
                    SlavioMiscBusAdapter.DiagnosticMessageRegion);
            }
            if (addresses.Modem is uint modemBase)
            {
                _modem = new SlavioMiscBusAdapter("SLAVIO modem",
                    modemBase, 1, _ => misc.ReadMdm(), (_, v) => misc.WriteMdm(v),
                    SlavioMiscBusAdapter.ModemRegion);
            }
            _systemControl = new SlavioMiscSysCtrlBusAdapter(_misc, addresses.SystemControl);

            // SCC0 channel A is the keyboard, channel B the mouse.
            _keyboard = new SunType4Keyboard(_sccKeyboard);
            _mouse = new SunSerialMouse(_sccKeyboard, "SUNMOUSE");

            // SCC1 channel A is ttya, channel B is ttyb.
            _ttya = new Z8530ChannelConsole(_sccSerial, channelA: true, "ttya", ConsoleKind.Serial);
            _ttyb = new Z8530ChannelConsole(_sccSerial, channelA: false, "ttyb", ConsoleKind.Serial);
            _consoles = new IMachineConsole[] { _ttya, _ttyb };

            // ── Interrupts of the part's own devices (Figure 6-11) ──
            _timer.OnCpuTimerIrq += OnCpuTimerIrq;
            _timer.OnSystemTimerIrq += OnSystemTimerIrq;
            _sccKeyboard.OnInterruptChanged += OnKeyboardSccIrq;
            _sccSerial.OnInterruptChanged += OnSerialSccIrq;
            _fdc.OnInterruptChanged += OnFloppyIrq;
            _misc.OnPowerFailIrq += OnPowerFailIrq;
        }

        /// <summary>
        /// The keyboard / mouse SCC.
        /// </summary>
        public Z8530SCC SccKeyboard => _sccKeyboard;

        /// <summary>
        /// The serial port SCC: channel A is ttya, channel B is ttyb.
        /// </summary>
        public Z8530SCC SccSerial => _sccSerial;

        /// <summary>
        /// The NVRAM and clock.
        /// </summary>
        public Mostek48T08 Nvram => _nvram;

        /// <summary>
        /// The 82077 floppy controller.
        /// </summary>
        public Intel82077AA FloppyController => _fdc;

        /// <summary>
        /// The interrupt controller.
        /// </summary>
        public SlavioIntCtl IntCtl => _intCtl;

        /// <summary>
        /// Where this board decodes the part's registers and devices.
        /// </summary>
        public Sun4mSlavioAddresses Addresses => _addresses;

        /// <summary>
        /// The processor and system counter/timers.
        /// </summary>
        public SlavioTimer Timer => _timer;

        /// <summary>
        /// The configuration, auxiliary, diagnostic, modem and system control registers.
        /// </summary>
        public SlavioMisc Misc => _misc;

        /// <summary>
        /// The Type-4 keyboard on SCC0 channel A.
        /// </summary>
        public SunType4Keyboard Keyboard => _keyboard;

        /// <summary>
        /// The Mouse Systems serial mouse on SCC0 channel B.
        /// </summary>
        public SunSerialMouse Mouse => _mouse;

        /// <summary>
        /// The ttya serial console: SCC1 channel A.
        /// </summary>
        public IMachineConsole Ttya => _ttya;

        /// <summary>
        /// The ttyb serial port: SCC1 channel B, the port that can also take a serial printer.
        /// </summary>
        public Z8530ChannelConsole Ttyb => _ttyb;

        /// <summary>
        /// The serial consoles, ttya then ttyb.
        /// </summary>
        public IMachineConsole[] Consoles => _consoles;

        /// <summary>
        /// Puts the 89C105's registers and devices on the CPU's physical space, and optionally on
        /// the flat physical surface.
        /// </summary>
        /// <param name="space0">
        /// Physical space 0, the CPU's view after translation.
        /// </param>
        /// <param name="flat">
        /// The flat physical surface the MMU table walk and DMA use, or null to leave it out.
        /// The floppy controller is put on space 0 only.
        /// </param>
        public void Install(SpaceMemoryBuilder space0, MemoryBuilder? flat)
        {
            if (flat != null)
            {
                flat
                    .Device(_processorInterrupts, "Processor interrupts")
                    .Device(_systemInterrupts, "System interrupts")
                    .Device(_processorCounter, "Processor counter")
                    .Device(_systemCounter, "System counter");
                AddOptional(flat, _config, "SLAVIO configuration");
                flat.Device(_aux1, "SLAVIO auxiliary I");
                AddOptional(flat, _aux2, "SLAVIO auxiliary II");
                AddOptional(flat, _diag, "SLAVIO diagnostic message");
                AddOptional(flat, _modem, "SLAVIO modem");
                flat
                    .Device(_systemControl, "System control / status")
                    .Chip(_sccKeyboard, "SCC keyboard / mouse")
                    .Memory()
                    .Chip(_sccSerial, "SCC serial ports")
                    .Memory()
                    .Chip(_nvram, "NVRAM and clock")
                    .Memory();
            }

            space0
                .Device(_processorInterrupts, "Processor interrupts")
                .Device(_systemInterrupts, "System interrupts")
                .Device(_processorCounter, "Processor counter")
                .Device(_systemCounter, "System counter");
            for (int i = 0; i < _otherProcessorCounters.Length; i++)
            {
                space0.Device(_otherProcessorCounters[i], $"Processor counter, CPU {i + 1}");
                space0.Device(_otherProcessorInterrupts[i], $"Processor interrupts, CPU {i + 1}");
            }
            AddOptional(space0, _config, "SLAVIO configuration");
            space0.Device(_aux1, "SLAVIO auxiliary I");
            AddOptional(space0, _aux2, "SLAVIO auxiliary II");
            AddOptional(space0, _diag, "SLAVIO diagnostic message");
            AddOptional(space0, _modem, "SLAVIO modem");
            space0
                .Device(_systemControl, "System control / status")
                .Chip(_sccKeyboard, "SCC keyboard / mouse")
                .Chip(_sccSerial, "SCC serial ports")
                .Chip(_nvram, "NVRAM and clock")
                .Chip(_fdc, "82077 floppy controller");
        }

        /// <summary>
        /// Sets where every counter of the part gets the time a read of it samples the count.
        /// </summary>
        /// <param name="provider">
        /// The provider (<see cref="SlavioTimer.ReadSampleTime"/>).
        /// </param>
        public void SetCounterReadSampleTime(SlavioTimer.ReadSampleTimeProvider provider)
        {
            _timer.ReadSampleTime = provider;
            for (int i = 0; i < _otherTimers.Length; i++)
            {
                _otherTimers[i].ReadSampleTime = provider;
            }
        }

        /// <summary>
        /// Registers the part's clocked devices with the machine's device scheduler, each at its
        /// own clock.
        /// </summary>
        /// <param name="machine">
        /// The machine, with its device scheduler enabled.
        /// </param>
        /// <remarks>
        /// The SCCs and the 82077 at the clock their [Chip] attribute declares, the counter/timers
        /// at their count rate, and the mouse at one tick per packet.
        /// </remarks>
        public void Schedule(MachineBase machine)
        {
            machine.RegisterDeviceByFrequency(_sccSerial, ((IChip)_sccSerial).GetChipMetadata()!.Frequency, "Z8530 serial ports");
            machine.RegisterDeviceByFrequency(_sccKeyboard, ((IChip)_sccKeyboard).GetChipMetadata()!.Frequency, "Z8530 keyboard / mouse");
            machine.RegisterDeviceByFrequency(_mouse, MousePacketsPerSecond, "Sun serial mouse (SCC0 channel B, 1200 baud)");
            machine.RegisterDeviceByFrequency(_timer, SlavioTimer.CountRateHz, "SLAVIO counter/timers");
            for (int i = 0; i < _otherTimers.Length; i++)
            {
                machine.RegisterDeviceByFrequency(_otherTimers[i], SlavioTimer.CountRateHz, $"SLAVIO counter, CPU {i + 1}");
            }
            // The MK48T08's counter chain moves once a second of emulated time.
            machine.RegisterDeviceByFrequency(_nvram, Mostek48T02.UpdateRateHz, "MK48T08 time-of-day clock");
            // The 82077 counts emulated time for its step pulses and polling loop.
            machine.RegisterDeviceByFrequency(_fdc, ((IChip)_fdc).GetChipMetadata()!.Frequency, "82077 floppy controller");
        }

        /// <summary>
        /// A host key press: the Sun key's make code, sent once while the key is held.
        /// </summary>
        /// <remarks>
        /// A key already down sends nothing: host auto-repeat would otherwise send Shift again
        /// and again (see <see cref="SunKeyboardKeys"/>).
        /// </remarks>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyDown(HostKey key)
        {
            _keyboard.Keys.Press(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// A host key release: the break code, then IDLE when no key is left down.
        /// </summary>
        /// <param name="key">
        /// Host key from the window's event pump.
        /// </param>
        public void KeyUp(HostKey key)
        {
            _keyboard.Keys.Release(SunKeyboardMapper.MapHostKeyToSun(key));
        }

        /// <summary>
        /// Types one host character as the Sun keys that give it, with Shift held only when the
        /// Sun keyboard needs it.
        /// </summary>
        /// <param name="c">
        /// Printable character, already resolved by the host keyboard layout.
        /// </param>
        public void TextInput(char c)
        {
            byte code = SunKeyboardMapper.MapCharToSun(c, out bool needsShift);
            _keyboard.Keys.Type(code, needsShift);
        }

        /// <summary>
        /// Host mouse movement and buttons into the Sun mouse.
        /// </summary>
        /// <param name="deltaX">
        /// Horizontal movement in host pixels; positive is right.
        /// </param>
        /// <param name="deltaY">
        /// Vertical movement in host pixels; positive is down (the mouse encoder flips it for
        /// the Sun protocol).
        /// </param>
        /// <param name="button1">
        /// Left button held.
        /// </param>
        /// <param name="button2">
        /// Right button held.
        /// </param>
        /// <param name="button3">
        /// Middle button held.
        /// </param>
        public void MoveThreeButtonPointer(int deltaX, int deltaY, bool button1, bool button2, bool button3)
        {
            _mouse.AccumulateDeltas(deltaX, deltaY);
            _mouse.UpdateButtons(button1, button3, button2);
        }

        /// <summary>
        /// The CPU module's error request, one of the two drivers of ME (bit 30).
        /// </summary>
        /// <param name="asserted">
        /// True while the module requests the level 15 interrupt.
        /// </param>
        public void SetModuleError(bool asserted)
        {
            _moduleErrorRequest = asserted;
            _intCtl.SetIrq(IrqModuleError, _powerFailRequest || _moduleErrorRequest);
        }

        /// <summary>
        /// The interrupt request of the MBus-to-SBus bridge, the driver of I (bit 29).
        /// </summary>
        /// <param name="asserted">
        /// True while the bridge requests the level 15 interrupt.
        /// </param>
        public void SetBridgeError(bool asserted) => _intCtl.SetIrq(IrqMbusSbusBridge, asserted);

        /// <summary>
        /// The interrupt request of the ECC memory controller, the driver of M (bit 28).
        /// </summary>
        /// <param name="asserted">
        /// True while the memory controller requests the level 15 interrupt.
        /// </param>
        public void SetMemoryError(bool asserted) => _intCtl.SetIrq(IrqMemoryController, asserted);

        /// <summary>
        /// Power-on reset of the 89C105 and its devices.
        /// </summary>
        /// <remarks>
        /// The NVRAM keeps its contents (it is battery-backed). The reset clears the module error
        /// the request was for; the interrupt controller's own reset clears its pending bit.
        /// </remarks>
        public void Reset()
        {
            _moduleErrorRequest = false;
            _intCtl.Reset();
            _timer.Reset();
            for (int i = 0; i < _otherTimers.Length; i++)
            {
                _otherTimers[i].Reset();
                _otherIntCtls[i].Reset();
            }
            _misc.Reset();
            _nvram.Reset();
            _sccSerial.Reset();
            _sccKeyboard.Reset();
            _keyboard.Reset();
            _mouse.Reset();
            _fdc.Reset();
        }

        // Puts a register on the flat surface when the board has it.
        private static void AddOptional(MemoryBuilder builder, SlavioMiscBusAdapter? device, string name)
        {
            if (device != null)
            {
                builder.Device(device, name);
            }
        }

        // Puts a register on a physical space when the board has it.
        private static void AddOptional(SpaceMemoryBuilder builder, SlavioMiscBusAdapter? device, string name)
        {
            if (device != null)
            {
                builder.Device(device, name);
            }
        }

        private void OnCpuTimerIrq(bool asserted) => _intCtl.SetTimerIrq(asserted);

        private void OnSystemTimerIrq(bool asserted) => _intCtl.SetIrq(IrqSystemTimer, asserted);

        private void OnKeyboardSccIrq(bool asserted) => _intCtl.SetIrq(IrqKeyboardMouse, asserted);

        private void OnSerialSccIrq(bool asserted) => _intCtl.SetIrq(IrqSerial, asserted);

        private void OnFloppyIrq(bool asserted) => _intCtl.SetIrq(IrqFloppy, asserted);

        // The 89C105's gated power-fail output, the other driver of ME.
        private void OnPowerFailIrq(bool asserted)
        {
            _powerFailRequest = asserted;
            _intCtl.SetIrq(IrqModuleError, _powerFailRequest || _moduleErrorRequest);
        }
    }
}
