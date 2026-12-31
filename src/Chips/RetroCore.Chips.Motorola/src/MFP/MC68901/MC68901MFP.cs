//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/mc68901.cpp
//   license:BSD-3-Clause, copyright-holders:Curt Coder, AJR
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /*

/*

	              _________    __________
                 |         \__/          |
       -->  R/W -| 1                   48|-  /CS <--
     | -->  RS1 -| 2                   47|-  /DS <--
 ADDR| -->  RS2 -| 3                   46|-  /DTACK -->
  BUS| -->  RS3 -| 4                   45|-  /IACK <--
     | -->  RS4 -| 5                   44|-  D7 <-->
     | -->  RS5 -| 6                   43|-  D6 <-->
       -->   TC -| 7      MFP          42|-  D5 <-->
       <--   SO -| 8     MC68901       41|-  D4 <-->   DATA BUS
       -->   SI -| 9                   40|-  D3 <-->
       -->   RC -|10                   39|-  D2 <-->
            VCC -|11                   38|-  D1 <-->
             NC -|12                   37|-  D0 <-->
       <--  TAO -|13                   36|-  GND
       <--  TBO -|14                   35|-  CLK <--
       <--  TCO -|15                   34|-  /IEI <--
       <--  TDO -|16                   33|-  /IEO -->
          XTAL1 -|17                   32|-  /IRQ -->
          XTAL2 -|18                   31|-  /RR -->
        --> TAI -|19                   30|-  /TR -->
        --> TBI -|20                   29|-  I7  <-->
      --> RESET -|21                   28|-  I6  <-->
        <--> I0 -|22                   27|-  I5  <-->  GPIP
        <--> I1 -|23                   26|-  I4  <-->
        <--> I2 -|24                   25|-  I3  <-->
                 |_______________________|


	Reference manual:
	https://www.nxp.com/docs/en/reference-manual/MC68901UM.pdf

	*/

    /// <summary>
    /// Emulates the Motorola MC68901 Multi-Function Peripheral (MFP).
    /// </summary>
    /// <remarks>
    /// Memory-mapped chip combining four 8-bit timers, an 8-bit GPIO port
    /// (GPIP) with edge-triggered interrupt logic, a 16-source vectored
    /// interrupt controller, and an asynchronous USART. Used by the Atari
    /// ST family (system MFP at $FFFA00) and many other 68K-based machines.
    /// </remarks>
    // Chip browser metadata (retrocore-chip-cli-decoration): the MFP is wired on
    // odd bus addresses — map2register() decodes register R from (addr-base)>>1,
    // i.e. R sits at byte offset 2*R. That's expressed with Stride = 2. The peek
    // path (PeekByte) is debug-only and skips the RSR/TSR/UDR read side effects;
    // the real ReadByte (execution path) is unchanged.
    [Chip(4_000_000,
        Name = "MC68901 MFP",
        Description = "Multi-Function Peripheral — 4 timers, 8-bit GPIO, 16-source interrupt controller, USART",
        Manufacturer = "Motorola",
        PartNumber = "MC68901",
        Year = 1983)]
    [ChipRegisterMap(typeof(MFPRegister), Stride = 2)]
    public partial class MC68901MFP : ChipBase, IMemoryDevice
    {

        #region Internal variables
        Registers regs;

        private readonly uint _startAddress;
        private readonly uint _endAddress;
        private ushort _memoryType;

        /// <summary>
        /// When true, uses system-specific vector mapping.
        /// When false (default), uses standard MC68901 MFP vector format: (VR AND 0xF0) OR channel
        /// </summary>
        public bool UseSystemVectorMapping { get; set; } = false;

        /// <summary>
        /// When true, the CPU is cycle-exact and Timer B reads don't need compensation.
        /// When false (default), Timer B data register reads in event count mode use
        /// Hatari-style overlap detection to return correct values for non-cycle-exact CPUs.
        /// (Hatari: mfp.c:2579 — CpuRunCycleExact flag)
        ///
        /// TODO: Set this to true when RetroCore has a cycle-accurate 68000 CPU core.
        /// At that point, MFP timers will be updated on every bus cycle and the
        /// compensation logic becomes unnecessary.
        /// </summary>
        public bool CycleExactCPU { get; set; } = false;

        /// <summary>
        /// Cycle position within the current scanline where the Timer B event (DE edge) occurs.
        /// Set by the machine's video timing code. Used for non-cycle-exact Timer B read compensation.
        /// Matches Hatari's LineTimerBPos variable (video.c:544).
        /// -1 means no Timer B event on current line (e.g., during vertical blanking).
        /// </summary>
        public int TimerBEventCyclePos { get; set; } = -1;

        /// <summary>
        /// Current cycle position within the scanline. Updated by the machine's clock handler.
        /// Used together with TimerBEventCyclePos for overlap detection during TBDR reads.
        /// </summary>
        public int CurrentLineCycle { get; set; } = 0;

        #endregion Internal variables

        #region Events
        /// <summary>
        /// Serial Output (SO) - bit level
        /// This line is the USART transmitter data output. SO is in a high-impedance state z after a device reset.
        /// </summary>
        public event BoolOutput? OnSerialOutput;

        /// <summary>
        /// Serial Byte Transmitted - byte level
        /// Fires when firmware writes a byte to the USART Data Register (UDR) for transmission.
        /// This is easier to use than OnSerialOutput for terminal/console applications.
        /// </summary>
        public event ByteOutput? OnSerialByteTransmit;

        /// <summary>
        /// Raised when the driven GPIP output state changes — payload is the new 8-bit output value.
        /// </summary>
        public event ByteOutput? OnGPIO;

        /// <summary>
        /// Raised when the IRQ pin transitions — payload is the new asserted/released state.
        /// </summary>
        public event BoolOutput? OnIRQ;

        /// <summary>
        /// Timer Outputs
        /// TAO
        /// TBO
        /// TCO
        /// TDO
        /// </summary>
        public event TimerOutput? OnTimerOutput;

        /// <summary>
        /// Timer interrupt notification - fired when a timer interrupt is triggered
        /// Parameters: (MfpTimerName timerName) - which timer (A, B, C, D)
        /// Use this to detect when Timer C fires for RTC → SCIP Channel 5
        /// </summary>
        public event TimerInterrupt? OnTimerInterrupt;

        /// <summary>
        /// Register write notification - fired when any MFP register is written
        /// Parameters: (MFPRegister register, byte value)
        /// </summary>
        public event RegisterWritten? OnRegisterWrite;

        #endregion Events

        #region vectored interrupt support
        /// <summary>Raised on a vectored interrupt acknowledge — carries the 8-bit MFP vector.</summary>
        /// <param name="vector">Interrupt vector number returned during IACK.</param>
        public delegate void VectoredInterrupt(byte vector);

        /// <summary>Raised on a vectored interrupt acknowledge cycle.</summary>
        public event VectoredInterrupt? OnVectoredIRQ;

        #endregion vectored interrupt support

        #region Daisy Chain Support (IEI/IEO)

        /// <summary>
        /// Delegate for daisy chain callback - returns vector from next device in chain
        /// </summary>
        public delegate byte DaisyChainVectorCallback();

        /// <summary>
        /// Callback to get vector from next device in daisy chain.
        /// Called when this device has no pending interrupt during IACK.
        /// Default returns 0x18 (spurious interrupt vector).
        /// </summary>
        public DaisyChainVectorCallback? DaisyChainCallback { get; set; }

        /// <summary>
        /// Interrupt Enable In (active low in hardware, active high in software).
        /// When false, this device cannot request interrupts.
        /// </summary>
        public bool IEI { get; set; } = true;

        /// <summary>
        /// Interrupt Enable Out event.
        /// Active when IEI is active AND no interrupt is in service (ISR == 0).
        /// Connect to IEI of next device in chain.
        /// </summary>
        public event BoolOutput? OnIEO;

        /// <summary>
        /// Spurious interrupt vector (returned when no device has interrupt)
        /// </summary>
        private const byte SPURIOUS_VECTOR = 0x18;

        /// <summary>
        /// Update IEO output based on IEI and ISR state
        /// </summary>
        private void UpdateIEO()
        {
            // IEO is active when IEI is active AND no interrupt in service
            bool ieoActive = IEI && (regs.isr == 0);
            OnIEO?.Invoke(ieoActive);
        }

        #endregion Daisy Chain Support (IEI/IEO)


        #region CTOR and reset
        /// <summary>
        /// Construct an MC68901 MFP at the given memory-mapped base address.
        /// </summary>
        /// <param name="start_address">First byte of the register window (e.g. <c>0xFFFA00</c> on Atari ST).</param>
        /// <param name="length">Byte length of the register window. The MFP decodes 24 registers spaced 2 bytes apart on the 68000 (length 0x40).</param>
        /// <param name="name">Diagnostic name shown in logs / UI.</param>
        public MC68901MFP(uint start_address, uint length, string name = "Motorola MC68901 MFP")
        {
            Name = name;
            _startAddress = start_address;
            _endAddress = start_address + length - 1;

            regs = new Registers();
            regs.OnTimerOutput += Regs_OnTimerOutput;
            regs.OnTakeInterrupt += Regs_OnTakeInterrupt;

            regs.usart.OnSerialOutput += Usart_OnSerialOutput;
            regs.usart.OnTakeInterrupt += Usart_OnTakeInterrupt;

        }




        /// <summary>
        /// Serial Output (SO) state utput from USART
        /// </summary>
        /// <param name="state"></param>
        private void Usart_OnSerialOutput(bool state)
        {
            if (OnSerialOutput != null)
                OnSerialOutput(state);
        }


        /// <summary>
        /// Interrupt triggered from USART
        /// </summary>
        /// <param name="vector"></param>
        private void Usart_OnTakeInterrupt(InterruptVectorNumber vector)
        {
            tryTakeInterrupt(vector);
        }


        /// <summary>
        /// Interrupt triggered from Registers (timers)
        /// </summary>
        /// <param name="vector"></param>
        private void Regs_OnTakeInterrupt(InterruptVectorNumber vector)
        {
            tryTakeInterrupt(vector);

            // Fire timer interrupt event for external handlers (e.g., SCIP Channel triggering)
            switch (vector)
            {
                case InterruptVectorNumber.IR_TIMER_A:
                    OnTimerInterrupt?.Invoke(MfpTimerName.A);
                    break;
                case InterruptVectorNumber.IR_TIMER_B:
                    OnTimerInterrupt?.Invoke(MfpTimerName.B);
                    break;
                case InterruptVectorNumber.IR_TIMER_C:
                    OnTimerInterrupt?.Invoke(MfpTimerName.C);
                    break;
                case InterruptVectorNumber.IR_TIMER_D:
                    OnTimerInterrupt?.Invoke(MfpTimerName.D);
                    break;
            }
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            regs.Clear();
            _lastIrqState = false;
            if (OnSerialOutput != null)
                OnSerialOutput(true); // Set serial output line in MARK state
        }

        /// <summary>
        /// Forward the delegate to the outside world
        /// </summary>
        /// <param name="name"></param>
        /// <param name="state"></param>
        private void Regs_OnTimerOutput(MfpTimerName name, bool state)
        {
            if (OnTimerOutput != null)
                OnTimerOutput(name, state);
        }

        internal void SetTimerClock(int xtal_speed)
        {
            // TODO: Look at getting timers created correctly


        }

        #endregion CTOR and reset


        #region IMemoryDevice
        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _endAddress;

        /// <inheritdoc/>
        public uint Size => _endAddress - _startAddress + 1;

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _startAddress && address <= _endAddress;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }
        #endregion IMemoryDevice


        #region READ from Registers
        /// <inheritdoc/>
        public byte ReadByte(uint address) => ReadByte(address, peek: false);

        /// <summary>
        /// Debug-safe read used by the Cli chip browser. Returns the same value
        /// <see cref="ReadByte(uint)"/> would, but skips the USART read side
        /// effects: RSR overrun-clear, TSR underrun-clear, and the UDR
        /// receive-buffer advance. Never called on the execution path.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <returns>Register value, side-effect free.</returns>
        public byte PeekByte(uint address) => ReadByte(address, peek: true);

        /// <summary>
        /// Whether a text for the chip log would be read by anybody. Asked before a text is built:
        /// <see cref="Logger.Log"/> looks at the level only after its text is made.
        /// </summary>
        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <summary>
        /// Core read. When <paramref name="peek"/> is true the RSR/TSR/UDR read
        /// side effects are suppressed so a debugger can inspect the chip safely.
        /// </summary>
        /// <param name="address">Full bus address.</param>
        /// <param name="peek">True for a side-effect-free debug read.</param>
        /// <returns>Register value.</returns>
        private byte ReadByte(uint address, bool peek)
        {
            // MFP ignores A0 - force to odd address for register select
            // This makes 0xEF00C0 and 0xEF00C1 access the same register
            address |= 0x01;

            MFPRegister reg = map2register(address);


            byte retval = 0;

            switch (reg)
            {
                case MFPRegister.GPDR:
                    // Sample machine-computed input pins (mono/DMA/ACIA/FDC …)
                    // before composing the value — but only on the live read,
                    // never on a debug peek (peeks must not drive edges / raise
                    // interrupts).
                    if (!peek)
                        SampleGpipInputsOnRead();
                    retval = (byte)((regs.gpip & regs.ddr) | (regs.gpio_input & ~regs.ddr));
                    if (LogOn && !peek)
                        Logger.Log($"GPDR READ: gpip=0x{regs.gpip:X2} ddr=0x{regs.ddr:X2} gpio_input=0x{regs.gpio_input:X2} => 0x{retval:X2}", Logger.LogLevel.Device);
                    break;

                case MFPRegister.AER:
                    retval = regs.aer;
                    break;

                case MFPRegister.DDR:
                    retval = regs.ddr;
                    break;

                case MFPRegister.IERA:
                    retval = regs.ierA;
                    break;

                case MFPRegister.IERB:
                    retval = regs.ierB;
                    break;

                case MFPRegister.IPRA:
                    retval = regs.iprA;
                    break;

                case MFPRegister.IPRB:
                    retval = regs.iprB;
                    break;

                case MFPRegister.ISRA:
                    retval = regs.isrA;
                    break;

                case MFPRegister.ISRB:
                    retval = regs.isrB;
                    break;

                case MFPRegister.IMRA:
                    retval = regs.imrA;
                    break;

                case MFPRegister.IMRB:
                    retval = regs.imrB;
                    break;

                case MFPRegister.VR:
                    retval = regs.vr;
                    break;

                case MFPRegister.TACR:
                    retval = (byte)regs.timerA.tcr;
                    break;

                case MFPRegister.TBCR:
                    retval = (byte)regs.timerB.tcr;
                    break;


                case MFPRegister.TCDCR:
                    // Per datasheet: bits 0-2 = Timer D, bits 4-6 = Timer C
                    byte tcrD = (byte)((byte)regs.timerD.tcr & 0x07);  // Low nibble = D
                    byte tcrC = (byte)((byte)regs.timerC.tcr & 0x07);  // High nibble = C
                    retval = (byte)(tcrD | (tcrC << 4));
                    break;

                case MFPRegister.TADR:
                    _wake?.Invoke();
                    retval = regs.timerA.tmc;
                    break;

                case MFPRegister.TBDR:
                    _wake?.Invoke();
                    retval = regs.timerB.tmc;

                    // Hatari-style Timer B read compensation for non-cycle-exact CPUs.
                    // (Hatari: mfp.c:2539-2599, MFP_TimerBData_ReadByte)
                    //
                    // When Timer B is in event count mode (TBCR=0x08), the counter
                    // decrements on DE edges from the video chip. Without cycle-exact
                    // CPU timing, the CPU read and the DE edge can appear to happen
                    // "at the same time" (both between two instruction boundaries).
                    // On real hardware, the read either sees the old or new value
                    // depending on exact bus timing.
                    //
                    // Hatari checks if the DE edge position falls between the
                    // instruction start cycle and the read cycle. If so, it returns
                    // the decremented value (the value AFTER the edge).
                    //
                    // For non-cycle-exact mode, we check if TimerBEventCyclePos
                    // falls near CurrentLineCycle. If the edge is "about to happen"
                    // (within 4-8 cycles of current position), we return the
                    // post-decrement value. This prevents the TOS stability check
                    // loop from seeing the counter change mid-read.
                    //
                    // TODO: Remove this when CycleExactCPU is true.
                    if (!CycleExactCPU
                        && regs.timerB.tcr == TCR_STATE.TCR_TIMER_EVENT
                        && TimerBEventCyclePos >= 0)
                    {
                        int pos_read = CurrentLineCycle + 4; // MFP wait state
                        if (TimerBEventCyclePos > CurrentLineCycle && TimerBEventCyclePos <= pos_read)
                        {
                            // Edge happens during this read — return post-decrement value
                            retval--;
                            if (retval == 0)
                                retval = regs.timerB.tdr; // 1→reload
                        }
                    }
                    break;

                case MFPRegister.TCDR:
                    _wake?.Invoke();
                    retval = regs.timerC.tmc;
                    break;

                case MFPRegister.TDDR:
                    _wake?.Invoke();
                    retval = regs.timerD.tmc;
                    break;

                case MFPRegister.SCR:
                    retval = regs.usart.scr;
                    break;

                case MFPRegister.UCR:
                    retval = (byte)regs.usart.ucr;
                    break;

                case MFPRegister.RSR:
                    // Return current value, then clear overrun error flag (skip on peek).
                    retval = (byte)regs.usart.rsr;
                    if (!peek)
                        regs.usart.rsr &= ~RSR_FLAGS.RSR_OVERRUN_ERROR;
                    break;

                case MFPRegister.TSR:
                    // Return current value, then clear underrun error flag if not in underrun state (skip on peek).
                    retval = (byte)regs.usart.tsr;
                    if (!peek && !regs.usart.underrun)
                    {
                        regs.usart.tsr &= ~TSR_FLAGS.TSR_UNDERRUN_ERROR;
                    }
                    break;
                case MFPRegister.UDR:
                    // Live read advances RX state; peek returns the buffer without advancing.
                    retval = peek ? regs.usart.PeekUDR() : regs.usart.ReadUDR();
                    break;

                default:
                    break;
            }

            if (LogOn && !peek)
                Logger.Log($"MFP READ: addr=0x{address:X6} reg={reg} -> 0x{retval:X2}", Logger.LogLevel.Device);

            return retval;
        }
        #endregion READ from Registers


        #region WRITE to Registers
        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            // MFP ignores A0 - force to odd address for register select
            // This makes 0xEF00C0 and 0xEF00C1 access the same register
            address |= 0x01;

            MFPRegister reg = map2register(address);

            if (LogOn) Logger.Log($"MFP WRITE: addr=0x{address:X6} reg={reg} <- 0x{value:X2}", Logger.LogLevel.Device);

            // Notify subscribers of register write (for external logic like interrupt controller reset detection)
            OnRegisterWrite?.Invoke(reg, value);

            switch (reg)
            {
                case MFPRegister.GPDR:
                {
                    byte gpipOld = regs.gpip;
                    regs.gpip = value;
                    gpio_output();
                    UpdateGpipInterrupts(gpipOld, value, regs.aer, regs.aer);
                }
                break;
                case MFPRegister.AER:
                {
                    byte aerOld = regs.aer;
                    regs.aer = value;
                    // Re-evaluate GPIO interrupt conditions after AER change.
                    // The MFP uses GPIP XOR AER to detect transitions. When AER changes,
                    // the effective state changes even if GPIP is unchanged — this can
                    // trigger an interrupt. Real hardware does this (verified by Hatari
                    // emulator and Atari ST programs 'M' and 'Realtime' by Eric Ameres).
                    // Reference: Hatari src/mfp.c MFP_GPIP_Update_Interrupt(), line 1150.
                    UpdateGpipInterrupts(regs.gpio_input, regs.gpio_input, aerOld, value);
                }
                break;
                case MFPRegister.DDR:
                    regs.ddr = value;
                    gpio_output();
                    break;
                case MFPRegister.IERA:
                    regs.ierA = value;
                    regs.ipr &= regs.ier;
                    check_interrupts();
                    break;
                case MFPRegister.IERB:
                    regs.ierB = value;
                    regs.ipr &= regs.ier;
                    check_interrupts();
                    break;
                case MFPRegister.IPRA:
                    // IPR bits can only be cleared by writing 0, not set by writing 1
                    regs.ipr &= (InterruptVectorNumber)(((ushort)value << 8) | ((ushort)regs.ipr & 0xff));
                    check_interrupts();
                    break;
                case MFPRegister.IPRB:
                    // IPR bits can only be cleared by writing 0, not set by writing 1
                    regs.ipr &= (InterruptVectorNumber)(((ushort)regs.ipr & 0xff00) | value);
                    check_interrupts();
                    break;
                case MFPRegister.ISRA:
                    // ISR bits can only be cleared by writing 0, not set by writing 1
                    regs.isr &= (InterruptVectorNumber)(((ushort)value << 8) | ((ushort)regs.isr & 0xff));
                    UpdateIEO();  // ISR changed, update daisy chain output
                    break;
                case MFPRegister.ISRB:
                    // ISR bits can only be cleared by writing 0, not set by writing 1
                    regs.isr &= (InterruptVectorNumber)(((ushort)regs.isr & 0xff00) | value);
                    UpdateIEO();  // ISR changed, update daisy chain output
                    break;
                case MFPRegister.IMRA:
                    regs.imrA = value;
                    check_interrupts();
                    break;
                case MFPRegister.IMRB:
                    regs.imrB = value;
                    check_interrupts();
                    break;

                case MFPRegister.VR:
                    byte oldVr = regs.vr;
                    regs.vr = value;  // Store full byte (bits 0-2 are unused but read back)

                    if ((value & 0x08) != 0)
                    {
                        Logger.Log("Software End-Of-Interrupt Mode", Logger.LogLevel.Device);
                    }
                    else
                    {
                        Logger.Log("Automatic End-Of-Interrupt Mode", Logger.LogLevel.Device);
                    }

                    // Only clear ISR when bit 3 transitions from 1→0 (software EOI → auto EOI)
                    if (((oldVr ^ value) & 0x08) != 0 && (value & 0x08) == 0)
                    {
                        regs.isr = 0;
                        UpdateIEO();  // ISR cleared, update daisy chain output
                    }
                    break;

                case MFPRegister.TACR:
                    _wake?.Invoke();
                    regs.timerA.SetControlRegister((byte)(value & 0x1f));
                    break;
                case MFPRegister.TBCR:
                    _wake?.Invoke();
                    regs.timerB.SetControlRegister((byte)(value & 0x1f));
                    break;
                case MFPRegister.TCDCR:
                    // Per datasheet: bits 0-2 = Timer D, bits 4-6 = Timer C
                    _wake?.Invoke();
                    regs.timerD.SetControlRegister((byte)(value & 0x07));         // Low nibble = D
                    regs.timerC.SetControlRegister((byte)((value >> 4) & 0x07));  // High nibble = C
                    break;

                case MFPRegister.TADR:
                    _wake?.Invoke();
                    regs.timerA.SetDataRegister(value);
                    break;

                case MFPRegister.TBDR:
                    _wake?.Invoke();
                    regs.timerB.SetDataRegister(value);
                    break;

                case MFPRegister.TCDR:
                    _wake?.Invoke();
                    regs.timerC.SetDataRegister(value);
                    break;

                case MFPRegister.TDDR:
                    _wake?.Invoke();
                    regs.timerD.SetDataRegister(value);
                    break;

                case MFPRegister.SCR:
                    regs.usart.scr = value;
                    regs.usart.scr_parity = IsBitCountOdd(value);
                    break;
                case MFPRegister.UCR:
                    regs.usart.ucr = (UCR_FLAGS)(value);
                    break;

                case MFPRegister.RSR:
                    RSR_FLAGS rsr = (RSR_FLAGS)value;
                    if (!rsr.HasFlag(RSR_FLAGS.RSR_RCV_ENABLE))
                    {
                        // Receiver disabled and cleared
                        regs.usart.rsr = 0;
                    }
                    else
                    {
                        // Receiver enabled
                        regs.usart.rsr |= RSR_FLAGS.RSR_RCV_ENABLE;
                    }

                    if (rsr.HasFlag(RSR_FLAGS.RSR_SYNC_STRIP_ENABLE))
                    {
                        // Sync strip enabled
                        regs.usart.rsr |= RSR_FLAGS.RSR_SYNC_STRIP_ENABLE;
                    }
                    else
                    {
                        // Sync strip disabled
                        regs.usart.rsr &= ~RSR_FLAGS.RSR_SYNC_STRIP_ENABLE;
                    }

                    if ((regs.usart.ucr & UCR_FLAGS.UCR_START_STOP_1_2) == UCR_FLAGS.UCR_START_STOP_0_0)
                    {
                        if (rsr.HasFlag(RSR_FLAGS.RSR_FOUND_SEARCH))
                        {
                            // Receiver Search Mode Enabled
                            regs.usart.rsr |= RSR_FLAGS.RSR_FOUND_SEARCH;
                        }
                        else
                        {
                            // Receiver Search Mode Disabled
                            regs.usart.rsr &= ~RSR_FLAGS.RSR_FOUND_SEARCH;
                        }
                    }
                    break;

                case MFPRegister.TSR:
                    TSR_FLAGS tmpTSR = (TSR_FLAGS)value;
                    regs.usart.tsr = (regs.usart.tsr & (TSR_FLAGS.TSR_BUFFER_EMPTY | TSR_FLAGS.TSR_UNDERRUN_ERROR | TSR_FLAGS.TSR_END_OF_XMIT)) | (tmpTSR & ~(TSR_FLAGS.TSR_BUFFER_EMPTY | TSR_FLAGS.TSR_UNDERRUN_ERROR | TSR_FLAGS.TSR_END_OF_XMIT));

                    if (!tmpTSR.HasFlag(TSR_FLAGS.TSR_XMIT_ENABLE))
                    {
                        regs.usart.tsr &= ~TSR_FLAGS.TSR_UNDERRUN_ERROR;
                        regs.usart.underrun = false;

                        if (regs.usart.tbits == 0)
                        {
                            // SO should be HIGH when NOT set to OUTPUT_LOW
                            bool status = (regs.usart.tsr & TSR_FLAGS.TSR_OUTPUT_MASK) != TSR_FLAGS.TSR_OUTPUT_LOW;

                            if (OnSerialOutput != null)
                                OnSerialOutput(status);
                        }
                    }
                    else
                    {
                        regs.usart.tsr &= ~TSR_FLAGS.TSR_END_OF_XMIT;
                    }
                    break;
                case MFPRegister.UDR:
                    regs.usart.transmit_buffer = value;
                    regs.usart.tsr &= ~TSR_FLAGS.TSR_BUFFER_EMPTY;
                    OnSerialByteTransmit?.Invoke(value);
                    break;
                default:
                    break;
            }
        }

        #endregion WRITE to Registers


        #region Interrupt and Vector handling

        /// <summary>
        /// Handle interrupt acknowledge cycle from CPU
        /// Called during CPU IACK cycle for vectored interrupts
        /// </summary>
        public byte HandleInterruptAcknowledge()
        {
            // Use your existing get_vector() method
            byte vector = get_vector();

            if (vector != 0)
            {
                if (LogOn) Logger.Log($"MFP IACK: Vector 0x{vector:X2}", Logger.LogLevel.Device);
            }

            return vector;
        }


        /// <summary>
        /// Get interrupt vector during interrupt acknowledge cycle
        /// Returns standard MC68901 MFP vector format by default: (VR AND 0xF0) OR channel
        /// When UseSystemVectorMapping is true, returns system-specific vectors
        /// Supports daisy chaining via IEI/IEO and DaisyChainCallback
        /// </summary>
        public byte get_vector()
        {
            // If IEI is not active, this device cannot service interrupts
            // Pass to next device in chain
            if (!IEI)
            {
                return GetDaisyChainVector();
            }

            // Check interrupts in priority order (15 = highest, 0 = lowest)
            ushort isrVal = (ushort)regs.isr;
            for (int ch = 15; ch >= 0; ch--)
            {
                InterruptVectorNumber ivn = (InterruptVectorNumber)(1 << ch);

                // Bit tests, not HasFlag: that one makes two objects per call in a debug build.
                if ((regs.imr & ivn) != 0 && (regs.ipr & ivn) != 0)
                {
                    // ISR priority blocking: don't service if higher-priority interrupt is in-service
                    ushort higherPriorityMask = (ushort)~(((1 << ch) << 1) - 1);
                    if ((isrVal & higherPriorityMask) != 0)
                        continue;
                    // Set in-service bit if Software EOI mode enabled
                    if ((regs.vr & 0x08) != 0)
                    {
                        regs.isr |= ivn;
                        // Update IEO - now we have an interrupt in service
                        UpdateIEO();
                    }

                    // Clear pending bit
                    regs.ipr &= ~ivn;

                    // After servicing, deassert IRQ so check_interrupts() can re-assert
                    // if more pending interrupts exist. Without this, the edge-detection
                    // in check_interrupts() won't fire OnIRQ(true) again because
                    // _lastIrqState is already true from the previous assertion.
                    // The CPU clears its pending bit after IACK and needs a new edge.
                    _lastIrqState = false;
                    OnIRQ?.Invoke(false);

                    check_interrupts();

                    // Return vector based on configuration
                    byte vector;
                    if (UseSystemVectorMapping)
                    {
                        // System-specific vector mapping
                        vector = MapMFPVectorToSystem(ch, ivn);
                        if (LogOn) Logger.Log($"MFP Vector: Internal={ch}, System={vector}, Type={GetSystemVectorName(vector)}", Logger.LogLevel.Device);
                    }
                    else
                    {
                        // Standard MC68901 MFP vector format
                        vector = (byte)((regs.vr & 0xF0) | ch);
                        if (LogOn) Logger.Log($"MFP Vector: Channel={ch}, Vector=0x{vector:X2}", Logger.LogLevel.Device);
                    }

                    OnVectoredIRQ?.Invoke(vector);
                    return vector;
                }
            }

            // No local interrupt - pass to next device in daisy chain
            return GetDaisyChainVector();
        }

        /// <summary>
        /// Peek the vector the next interrupt-acknowledge cycle would return —
        /// WITHOUT mutating any state. Read-only counterpart to
        /// <see cref="get_vector"/>: it runs the same highest-priority,
        /// ISR-priority-blocked scan but does NOT set the in-service bit, clear
        /// the pending bit, or touch the IRQ line.
        /// </summary>
        /// <remarks>
        /// Used by vectored-IACK machines (e.g. the Atari ST) that must set the
        /// CPU's pending interrupt vector when the IRQ is raised, then perform the
        /// real ISR/pending transition during the CPU's acknowledge cycle (via
        /// <see cref="HandleInterruptAcknowledge"/>). Returns the standard
        /// MC68901 vector <c>(VR &amp; 0xF0) | channel</c> for the highest-priority
        /// serviceable channel, or <see cref="SPURIOUS_VECTOR"/> when none is
        /// serviceable. (System-vector remapping is intentionally NOT applied
        /// here — it is an Ethernet-II/ND-100 glue concern; the acknowledge path
        /// applies it when <see cref="UseSystemVectorMapping"/> is set.)
        /// </remarks>
        /// <returns>The vector the next IACK would supply, without side effects.</returns>
        public byte PeekInterruptVector()
        {
            if (!IEI)
            {
                return SPURIOUS_VECTOR;
            }

            ushort isrVal = (ushort)regs.isr;
            for (int ch = 15; ch >= 0; ch--)
            {
                InterruptVectorNumber ivn = (InterruptVectorNumber)(1 << ch);
                // Bit tests, not HasFlag: that one makes two objects per call in a debug build.
                if ((regs.imr & ivn) != 0 && (regs.ipr & ivn) != 0)
                {
                    // ISR priority blocking: a higher-priority in-service interrupt
                    // suppresses this one (same rule as get_vector).
                    ushort higherPriorityMask = (ushort)~(((1 << ch) << 1) - 1);
                    if ((isrVal & higherPriorityMask) != 0)
                    {
                        continue;
                    }
                    return (byte)((regs.vr & 0xF0) | ch);
                }
            }
            return SPURIOUS_VECTOR;
        }

        /// <summary>
        /// Get vector from next device in daisy chain, or return spurious vector
        /// </summary>
        private byte GetDaisyChainVector()
        {
            if (DaisyChainCallback != null)
            {
                return DaisyChainCallback();
            }
            return SPURIOUS_VECTOR;
        }

        /// <summary>
        /// Map internal MFP vector channels to system-specific vector numbers
        /// </summary>
        private byte MapMFPVectorToSystem(int channel, InterruptVectorNumber vectorType)
        {
            // Ethernet II board glue logic remaps GPIO and USART MFP vectors
            // to fixed system vector numbers. Timer vectors are NOT remapped —
            // they use the standard MC68901 formula (VR & 0xF0) | channel.
            return vectorType switch
            {
                InterruptVectorNumber.IR_GPIP_7 => 117,  // Write violation
                InterruptVectorNumber.IR_GPIP_6 => 116,  // ND-100 interrupt
                InterruptVectorNumber.IR_RCV_BUFFER_FULL => 114,  // RX buffer full
                InterruptVectorNumber.IR_RCV_ERROR => 113,  // RX error
                InterruptVectorNumber.IR_XMIT_BUFFER_EMPTY => 112,  // TX buffer empty
                InterruptVectorNumber.IR_XMIT_ERROR => 111,  // TX error
                InterruptVectorNumber.IR_GPIP_5 => 107,  // LANCE memory error

                // Timer and other vectors: standard MFP formula (NOT remapped)
                _ => (byte)((regs.vr & 0xF0) | channel)
            };
        }


        private bool _lastIrqState = false;

        void check_interrupts()
        {
            if (!IEI)
            {
                if (_lastIrqState)
                {
                    _lastIrqState = false;
                    OnIRQ?.Invoke(false);
                }
                return;
            }

            // Check if any pending+masked interrupt exists that is NOT blocked
            // by a higher-priority in-service interrupt (ISR priority blocking).
            // Channels 15=highest priority, 0=lowest.
            bool anyServiceable = false;
            ushort ipr = (ushort)regs.ipr;
            ushort imr = (ushort)regs.imr;
            ushort isr = (ushort)regs.isr;

            for (int ch = 15; ch >= 0; ch--)
            {
                ushort bit = (ushort)(1 << ch);
                if ((ipr & imr & bit) != 0)
                {
                    // Check no higher-priority ISR bit is set
                    // higherPriorityMask = all bits above this channel
                    ushort higherPriorityMask = (ushort)~((bit << 1) - 1);
                    if ((isr & higherPriorityMask) == 0)
                    {
                        anyServiceable = true;
                        break;
                    }
                }
            }

            if (anyServiceable != _lastIrqState)
            {
                _lastIrqState = anyServiceable;
                OnIRQ?.Invoke(anyServiceable);
            }
        }

        private void take_interrupt(InterruptVectorNumber interruptVectorNumber)
        {
            regs.ipr |= interruptVectorNumber;

            check_interrupts();
        }


        /// <summary>
        /// Take interrupt IF enabled
        /// </summary>
        /// <param name="interruptVectorNumber"></param>
        void tryTakeInterrupt(InterruptVectorNumber interruptVectorNumber)
        {
            if ((regs.ier & interruptVectorNumber) != 0)
            {
                take_interrupt(interruptVectorNumber);
            }
        }

        /// <summary>
        /// Get interrupt vector during IACK cycle
        /// Called by CPU during interrupt acknowledge
        /// </summary>
        public byte GetInterruptVector()
        {
            // Your existing get_vector() method should work
            return get_vector();
        }


        /// <summary>
        /// Trigger Timer C interrupt for RTC (PLANC vector 105)
        /// </summary>
        public void TriggerTimerCInterrupt()
        {
            // Use your existing interrupt system
            tryTakeInterrupt(InterruptVectorNumber.IR_TIMER_C);
            Logger.Log("MFP Timer C (RTC) interrupt triggered", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger USART receive buffer full interrupt (PLANC vector 114)
        /// </summary>
        public void TriggerUSARTReceiveInterrupt()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_RCV_BUFFER_FULL);
            Logger.Log("MFP USART RX buffer full interrupt triggered", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger USART receive error interrupt (PLANC vector 113)
        /// </summary>
        public void TriggerUSARTReceiveError()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_RCV_ERROR);
            Logger.Log("MFP USART RX error interrupt triggered", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger USART transmit buffer empty interrupt (PLANC vector 112)
        /// </summary>
        public void TriggerUSARTTransmitInterrupt()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_XMIT_BUFFER_EMPTY);
            Logger.Log("MFP USART TX buffer empty interrupt triggered", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger USART transmit error interrupt (PLANC vector 111)
        /// </summary>
        public void TriggerUSARTTransmitError()
        {
            tryTakeInterrupt(InterruptVectorNumber.IR_XMIT_ERROR);
            Logger.Log("MFP USART TX error interrupt triggered", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Trigger software interrupt on the specified channel (0-15).
        /// Forces IER and IMR bits on to ensure the interrupt is delivered.
        /// Used for testing interrupt controller functionality.
        /// </summary>
        /// <param name="channel">Channel 0-15 (0-7 in register B, 8-15 in register A)</param>
        /// <param name="vectorBase">Optional base vector (VR upper nibble). Default 0x58 for test patterns.</param>
        public void TriggerSoftwareInterrupt(int channel, byte vectorBase = 0x58)
        {
            if (channel < 0 || channel > 15)
            {
                Logger.Log($"Invalid software interrupt channel: {channel}", Logger.LogLevel.Warning);
                return;
            }

            ushort mask = (ushort)(1 << channel);
            InterruptVectorNumber ivn = (InterruptVectorNumber)mask;

            // Set VR to the specified base vector (S-bit in bit 3 enables Software EOI mode)
            // For test pattern 0x58-0x5F, VR should be 0x58 with S-bit set
            regs.vr = (byte)((vectorBase & 0xF0) | 0x08);  // Set upper nibble + S-bit for software EOI

            // Force enable and unmask the interrupt for this channel
            regs.ier |= ivn;
            regs.imr |= ivn;

            // Set the pending bit and check for interrupt assertion
            take_interrupt(ivn);
            if (LogOn) Logger.Log($"MFP Software interrupt triggered on channel {channel} (vector 0x{((regs.vr & 0xF0) | channel):X2})", Logger.LogLevel.Device);
        }


        /// <summary>
        /// Trigger an interrupt on a GPIO pin (0..7) using <see cref="Mapper.INT_MASK_GPIO"/>.
        /// </summary>
        /// <param name="gpio_pin">GPIO pin number 0..7.</param>
        public void TriggerInterrupt(int gpio_pin)
        {
            if (gpio_pin >= 0 && gpio_pin < Mapper.INT_MASK_GPIO.Length)
            {
                InterruptVectorNumber vector = Mapper.INT_MASK_GPIO[gpio_pin];
                tryTakeInterrupt(vector);
                if (LogOn) Logger.Log($"MFP GPIO {gpio_pin} interrupt triggered (vector: {vector})", Logger.LogLevel.Device);
            }
            else
            {
                if (LogOn) Logger.Log($"Invalid MFP GPIO pin: {gpio_pin}", Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Map system-specific vector numbers to descriptive names for logging
        /// </summary>
        public string GetSystemVectorName(byte vector)
        {
            return vector switch
            {
                117 => "Write violation by 68000",
                116 => "ND-100 requesting interrupt",
                114 => "Receive buffer full",
                113 => "Receive error",
                112 => "Transmit buffer empty",
                111 => "Transmit error",
                107 => "LANCE memory access error",
                105 => "Real-time clock (Timer C)",
                _ => $"Unknown vector {vector}"
            };
        }

        #endregion Interrupt and Vector handling

        #region Timer Inputs

        // These inputs are control signals for timers A and B in the pulse-width measurement
        // mode and the event count mode.In the pulse-width measurement
        // mode, these signals generate interrupts at the same priority level as generalpurpose
        // I/O interrupt lines 14 and 13, respectively.Although I4 and I3 do not have interrupt
        // capability when the timers are operated in this mode, they can still be used for I/O.


        /// <summary>
        /// Timer Input A
        /// TAI
        /// </summary>
        /// <param name="newState"></param>
        public void TimerInputA(bool newState)
        {
            TimerInput(0, newState);
        }


        /// <summary>
        /// Timer Input B
        /// TBI
        /// </summary>
        /// <param name="newState"></param>
        public void TimerInputB(bool newState)
        {
            TimerInput(1, newState);
        }

        private void TimerInput(int index, bool newState)
        {
            int bit = (int)Mapper.GPIO_TIMER[index];

            bool activeEdge = (regs.aer & (1 << bit)) != 0;

            MfpTimer mfpTimer = (index == 0) ? regs.timerA : regs.timerB;

            TCR_STATE pulse = (TCR_STATE)((ushort)mfpTimer.tcr & 0x0f);
            switch (pulse)
            {
                case TCR_STATE.TCR_TIMER_EVENT:
                    // In event count mode, count the timer directly on active edge.
                    // No prescaler -- each edge = one count. Call TickEventCount() which
                    // bypasses the isEnabled/currentDivisor check that Tick() uses.
                    if ((mfpTimer.in_latch != activeEdge) && (newState == activeEdge))
                    {
                        mfpTimer.TickEventCount();
                    }
                    break;

                case TCR_STATE.TCR_TIMER_PULSE_4:
                case TCR_STATE.TCR_TIMER_PULSE_10:
                case TCR_STATE.TCR_TIMER_PULSE_16:
                case TCR_STATE.TCR_TIMER_PULSE_50:
                case TCR_STATE.TCR_TIMER_PULSE_64:
                case TCR_STATE.TCR_TIMER_PULSE_100:
                case TCR_STATE.TCR_TIMER_PULSE_200:
                    _wake?.Invoke();
                    mfpTimer.SetEnable(newState == activeEdge);

                    if ((mfpTimer.in_latch == activeEdge) && (newState != activeEdge))
                    {
                        InterruptVectorNumber ivn = Mapper.INT_MASK_GPIO[bit];
                        tryTakeInterrupt(ivn);
                    }
                    break;
                case TCR_STATE.TCR_TIMER_RESET:
                    break;
                default:
                    break;
            }

            mfpTimer.in_latch = newState;
        }



        // Timer Clock (XTAL1 and XTAL2)
        // (Page 9-32)
        // This input provides the timing signal for the four timers. A crystal can be
        // connected between the timer clock inputs, XTAL1 and XTAL2, or XTAL1 can
        // be driven with a TTL-level clock while XTAL2 is not connected.
        //
        // On the Atari ST, the MFP device clock (CLK pin 35) runs at Y2/8 ≈ 4.01 MHz
        // but the timer crystal (XTAL1/XTAL2 pins 17-18) is a separate Y1 = 2.4576 MHz.
        // When SeparateTimerClock is true, Tick() does NOT tick timers — the caller
        // must call ClockTimers() at the correct XTAL rate instead.

        /// <summary>
        /// When true, the main Tick() method does NOT tick the timers.
        /// The caller must call ClockTimers() separately at the correct XTAL frequency.
        /// This matches real hardware where CLK and XTAL are independent clock domains.
        /// </summary>
        public bool SeparateTimerClock { get; set; } = false;

        /// <summary>
        /// Main device clock (CLK pin 35).
        /// Drives USART bit timing and internal state machine.
        /// When SeparateTimerClock is false (default), also ticks the timers for
        /// backward compatibility with systems that use a single clock.
        /// </summary>
        public override void Tick()
        {
            if (!SeparateTimerClock)
            {
                regs.Tick();
            }
            // TODO: Clock USART bit timing here when USART is driven by CLK
        }

        /// <summary>
        /// Timer crystal clock (XTAL1/XTAL2 pins 17-18).
        /// Call this at the Y1 crystal frequency (e.g., 2.4576 MHz on Atari ST).
        /// Only used when SeparateTimerClock is true.
        /// </summary>
        public void ClockTimers()
        {
            regs.Tick();
        }

        #endregion Timer Inputs

        #region SERIAL I/O

        // The full-duplex serial channel is implemented by a serial input line.
        // The independent receive and transmit sections can be clocked by separate timing signals on the receiver clock input and the transmitter clock input.

        /// <summary>
        /// Serial Input (SI)
        ///
        /// This line is the USART receiver data input.SI is not used in the USART loopback mode.
        /// </summary>
        /// <param name="state"></param>
        public void SetSerialInput(bool state)
        {
            regs.usart.set_serial_input(state);
        }

        /// <summary>
        /// Receiver Clock (RC)
        ///
        /// This input controls the serial bit rate of the receiver.The signal can be supplied
        /// by the timer output lines or an external TTL-level clock that meets the minimum
        /// and maximum cycle times. This clock is not used in the USART loopback mode.
        /// </summary>
        /// <param name="state"></param>
        public void SetReceiverClock(bool state)
        {
            regs.usart.set_receiver_clock(state);
        }

        /// <summary>
        /// Transmitter Clock (TC)
        ///
        /// This input controls the serial bit rate of the transmitter.This signal can be
        /// supplied by the timer output lines or an external TTL-level clock that meets the
        /// minimum and maximum cycle times.
        /// </summary>
        /// <param name="state"></param>
        public void SetTransmitterClock(bool state)
        {
            regs.usart.set_transmitter_clock(state);
        }

        /// <summary>
        /// Receive a byte into the USART receive buffer (byte-level interface).
        /// This is a simplified interface for terminal/console applications.
        /// The byte will be available when firmware reads the UDR register.
        /// Sets the buffer full flag and triggers receive buffer full interrupt.
        /// </summary>
        /// <param name="data">The byte to receive</param>
        public void ReceiveSerialByte(byte data)
        {
            regs.usart.receive_buffer = data;
            regs.usart.rsr |= RSR_FLAGS.RSR_BUFFER_FULL;
            regs.usart.rx_buffer_full();
        }

        #endregion SERIAL I/O

        #region Computed GPIP inputs (machine-supplied)

        // ── Forward-compatible GPIP input model ─────────────────────────────
        //
        // Some GPIP input pins are not simple latched levels — they are LIVE
        // combinations of several hardware signals, recomputed every time the
        // GPDR ($FFFA01) is read. On the Atari ST family the canonical examples
        // are (per the MC68901 + machine schematics, cross-checked against the
        // reference emulator's MFP_Main_Compute_GPIP7 / MFP_Main_Compute_GPIP_LINE_ACIA):
        //   - bit 7 : monochrome-monitor detect — and on STE/TT it is XORed with
        //             the DMA-sound XSINT line; on Falcon it is the DMA-sound line
        //             alone. (Pure STF: just the mono strap.)
        //   - bit 4 : keyboard-ACIA IRQ  OR  MIDI-ACIA IRQ (active low).
        //   - bit 5 : FDC IRQ  OR  HDC/ACSI IRQ (active low).
        //
        // The EXACT formula is machine-type specific, so it MUST live in the
        // consuming machine, never inside this generic Motorola part (the MFP
        // also serves non-Atari hosts such as the ND-100 Ethernet-II board).
        // The machine supplies a single recompute delegate; this chip calls it
        // on every live GPDR read and drives any changed bits through the normal
        // edge-detection path so level transitions still raise interrupts.
        //
        // When the delegate is null (the default), behaviour is byte-for-byte
        // identical to before — existing consumers that push GPIP levels via
        // gpio_input() are completely unaffected.

        /// <summary>
        /// Supply the live GPIP input pins on a GPDR read. The handler receives
        /// the current latched input byte by reference and overwrites the bits
        /// it drives dynamically.
        /// </summary>
        /// <remarks>
        /// Mirrors the <see cref="MFP.MC68901"/> sibling chip MC6821 PIA's
        /// <c>OnPortRead(PortType, ref byte)</c> pattern — the read side of a
        /// port is a <c>ref byte</c> named-delegate event, not a value-returning
        /// callback. The MFP has a single 8-bit GPIP port, so no port selector
        /// is needed. Only the dynamically-driven bits should be written; the
        /// rest are passed through unchanged.
        /// </remarks>
        /// <param name="value">
        /// Current GPIP input byte; the handler updates the bits it owns.
        /// </param>
        public delegate void GpipRead(ref byte value);

        /// <summary>
        /// Optional machine-supplied hook fired on every live GPDR read so the
        /// host can present combinational GPIP input pins (e.g. mono-detect,
        /// ACIA-OR, FDC-OR, the STE/TT DMA-sound XSINT XOR).
        /// </summary>
        /// <remarks>
        /// This is the read side; <see cref="OnGPIO"/> is the write/output side
        /// (the driven-output latch), so the GPIP port has the same read/write
        /// named-delegate pair as the MC6821 PIA. Null by default — when unset
        /// the chip behaves as a pure level-latched GPIP (the historical push
        /// model via <see cref="gpio_input(int, bool)"/>), so existing consumers
        /// such as the ND-100 Ethernet-II board are byte-for-byte unaffected.
        /// The machine-type formula lives in the consuming machine, never in
        /// this generic Motorola part. See the region banner above.
        /// </remarks>
        public event GpipRead? OnGpipRead;

        /// <summary>
        /// Fire the machine's GPIP read hook (if installed) and drive any input
        /// bit it changed through the normal edge-detection path, so a level
        /// transition still raises its interrupt. No-op when
        /// <see cref="OnGpipRead"/> has no subscriber.
        /// </summary>
        private void SampleGpipInputsOnRead()
        {
            GpipRead? handler = OnGpipRead;
            if (handler == null)
                return;

            byte newInputs = regs.gpio_input;
            handler(ref newInputs);

            byte changed = (byte)(newInputs ^ regs.gpio_input);
            if (changed == 0)
                return;

            // Apply each changed bit through gpio_input() so edge polarity (AER)
            // and interrupt-enable (IER) are honoured exactly as for a hardware
            // pin transition — never by poking regs.gpio_input directly.
            for (int bit = 0; bit < 8; bit++)
            {
                if ((changed & (1 << bit)) != 0)
                    gpio_input(bit, (newInputs & (1 << bit)) != 0);
            }
        }

        #endregion Computed GPIP inputs (machine-supplied)

        #region GPIO

        /// <summary>State of GPIO pin 0 (read = output latch AND DDR; write = drive input pin).</summary>
        public bool GPIO_0 { get => GetGpioPinStatus(0); set => gpio_input(0, value); }
        /// <summary>State of GPIO pin 1.</summary>
        public bool GPIO_1 { get => GetGpioPinStatus(1); set => gpio_input(1, value); }
        /// <summary>State of GPIO pin 2.</summary>
        public bool GPIO_2 { get => GetGpioPinStatus(2); set => gpio_input(2, value); }
        /// <summary>State of GPIO pin 3.</summary>
        public bool GPIO_3 { get => GetGpioPinStatus(3); set => gpio_input(3, value); }
        /// <summary>State of GPIO pin 4.</summary>
        public bool GPIO_4 { get => GetGpioPinStatus(4); set => gpio_input(4, value); }
        /// <summary>State of GPIO pin 5.</summary>
        public bool GPIO_5 { get => GetGpioPinStatus(5); set => gpio_input(5, value); }
        /// <summary>State of GPIO pin 6.</summary>
        public bool GPIO_6 { get => GetGpioPinStatus(6); set => gpio_input(6, value); }
        /// <summary>State of GPIO pin 7.</summary>
        public bool GPIO_7 { get => GetGpioPinStatus(7); set => gpio_input(7, value); }

        /// <summary>
        /// Re-evaluate GPIP interrupt conditions after a change to GPIP, AER, or DDR.
        /// Uses the Hatari-verified algorithm: effective state = GPIP XOR AER.
        /// A transition in effective state (old vs new) triggers an interrupt if
        /// the new GPIP bit matches the new AER bit (edge polarity match).
        ///
        /// This is called from:
        ///   - AER write handler (AER changed, GPIP unchanged)
        ///   - DDR write handler (DDR changed, GPIP unchanged)
        ///   - GPIP write handler (GPIP changed from software)
        ///
        /// For external GPIO pin changes, gpio_input() handles detection directly.
        ///
        /// Reference: Hatari src/mfp.c MFP_GPIP_Update_Interrupt() lines 1142-1169
        /// </summary>
        private void UpdateGpipInterrupts(byte gpipOld, byte gpipNew, byte aerOld, byte aerNew)
        {
            byte stateOld = (byte)(gpipOld ^ aerOld);
            byte stateNew = (byte)(gpipNew ^ aerNew);

            for (int bit = 0; bit < 8; bit++)
            {
                byte mask = (byte)(1 << bit);

                // Only process input lines (DDR bit = 0 means input)
                if ((regs.ddr & mask) != 0)
                    continue;

                // Check if effective state changed
                if ((stateOld & mask) == (stateNew & mask))
                    continue;

                // Trigger if new GPIP matches new AER (edge polarity match)
                // AER=0 → trigger on falling (GPIP=0), AER=1 → trigger on rising (GPIP=1)
                if ((gpipNew & mask) == (aerNew & mask))
                {
                    if ((regs.ier & Mapper.INT_MASK_GPIO[bit]) != 0)
                    {
                        if (LogOn) Logger.Log($"GPIP interrupt: bit {bit} (AER transition), GPIP=0x{gpipNew:X2} AER=0x{aerNew:X2}", Logger.LogLevel.Device);
                        take_interrupt(Mapper.INT_MASK_GPIO[bit]);
                    }
                }
            }
        }

        /// <summary>
        /// Drive a GPIP input pin from external hardware. Edge transitions matching the
        /// active edge configured in <c>AER</c> trigger the corresponding interrupt when
        /// enabled in <c>IER</c>.
        /// </summary>
        /// <param name="bit">GPIP pin index 0..7.</param>
        /// <param name="state">New pin state.</param>
        public void gpio_input(int bit, bool state)
        {
            bool current_state = (regs.gpio_input & 1 << bit) != 0;
            bool aer_stat = (regs.aer & 1 << bit) != 0;
            if (LogOn) Logger.Log($"gpio_input({bit}, {state}): current={current_state} gpio_input_before=0x{regs.gpio_input:X2}", Logger.LogLevel.Device);
            if (state != current_state)
            {
                if (state == aer_stat)
                {
                    if (LogOn) Logger.Log($"Edge Transition Detected on GPIO{bit}", Logger.LogLevel.Device);

                    if ((regs.ier & Mapper.INT_MASK_GPIO[bit]) != 0) // AND interrupt enabled bit is set...
                    {
                        if (LogOn) Logger.Log($"Interrupt Pending for GPIO{bit}", Logger.LogLevel.Device);

                        take_interrupt(Mapper.INT_MASK_GPIO[bit]); // set interrupt pending bit
                    }
                }


                if (state)
                    regs.gpio_input = (byte)(regs.gpio_input | (1 << bit));
                else
                    regs.gpio_input = (byte)(regs.gpio_input & ~(1 << bit));
                if (LogOn) Logger.Log($"gpio_input({bit}, {state}): gpio_input_after=0x{regs.gpio_input:X2}", Logger.LogLevel.Device);
            }
        }

        /// <summary>Read the current driven-output state of a single GPIP pin.</summary>
        /// <param name="bit">GPIP pin index 0..7.</param>
        /// <returns>True when the pin is being driven high by the chip's output latch and DDR is set to output.</returns>
        public bool GetGpioPinStatus(int bit)
        {
            return ((regs.gpio_output & regs.ddr) & 1 << bit) != 0;
        }


        /// <summary>
        /// Update GPIO output value
        /// </summary>
        void gpio_output()
        {
            byte new_gpio_output = (byte)(regs.gpip & regs.ddr);

            if (regs.gpio_output != new_gpio_output)
            {
                regs.gpio_output = new_gpio_output;

                if (OnGPIO != null)
                    OnGPIO(regs.gpio_output);
            }
        }

        #endregion GPIO



        #region Helper functions
        /// <summary>Returns true when the population count of <paramref name="b"/> is odd (used for SCR parity).</summary>
        public bool IsBitCountOdd(byte b)
        {
            int count = 0;
            while (b != 0)
            {
                b &= (byte)(b - 1); // clear the least significant bit set
                count++;
            }
            return (count % 2) != 0;
        }


        private MFPRegister map2register(uint address)
        {
            int regAddress = (int)(address - _startAddress);
            regAddress >>= 1;
            return (MFPRegister)regAddress;
        }

        #endregion Helper functions

    }
}
