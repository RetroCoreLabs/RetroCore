//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Motorola.MFP.MC68901
{
    /// <summary>
    /// The Motorola MC68901 multi-function peripheral: an 8-line port with interrupts, a 16-channel interrupt
    /// controller, four timers and a serial channel.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// Written from Motorola's data sheet "MC68901 Multi-Function Peripheral", Advance Information ADI-984,
    /// January 1984. Every rule in the code names its section and page. Where the data sheet says nothing, or says
    /// two things, the comment at that place says so and names what was chosen.
    /// <para><b>The parts</b></para>
    /// The class is in several files:
    ///  - this file: the bus side (register select, read, write, a debugger's look) and the reset.
    ///  - <c>MC68901MFP.InterruptChannels.cs</c>: the 16 channels, the request line and the acknowledge cycle.
    ///  - <c>MC68901MFP.PortLines.cs</c>: the port lines I0 to I7, the timer inputs and their transition detectors.
    ///  - <c>MC68901MFP.Counters.cs</c>: the four timers.
    ///  - <c>MC68901MFP.SerialChannel.cs</c>: the receiver and the transmitter, by whole characters.
    ///  - <c>MC68901MFP.Sleep.cs</c>: the scheduler's clock, and sleeping until a timer times out.
    /// <para><b>Not modelled</b></para>
    /// What the chip does not do here:
    ///  - The bus timing (DTACK, the 80 clock limit of a cycle) of sections 2.2 and 7.7.
    ///  - The serial channel at the level of bits: the pins SI, SO and RC, the divide-by-16 sampling, parity and
    ///    frame errors, and break. The transmitter has the time a character takes when the board names the timer
    ///    output on pin TC. See <c>MC68901MFP.SerialChannel.cs</c>.
    ///  - The DMA pins RR and TR of section 6.4; their states are the BF bit of RSR and the BE bit of TSR.
    /// </remarks>
    [Chip(2_457_600,
        Name = "MC68901 MFP",
        Description = "Multi-function peripheral: 8 port lines with interrupts, 16 interrupt channels, four timers, USART",
        Manufacturer = "Motorola",
        PartNumber = "MC68901",
        Year = 1984)]
    [ChipRegisterMap(typeof(MFPRegister), Stride = 2)]
    public partial class MC68901MFP : ChipBase, IMemoryDevice
    {
        private readonly uint _firstAddress;
        private readonly uint _lastAddress;

        // Table 1-1, page 1-2: 24 registers. Five register select lines could name 32.
        private const int RegisterCount = 24;

        /// <summary>
        /// Tells each write of the program to a register, after the chip has taken it.
        /// </summary>
        public event MfpRegisterWriteHandler? OnRegisterWrite;

        /// <summary>
        /// Makes the chip with all registers at zero, the transmit buffer empty, all lines and inputs low.
        /// </summary>
        /// <remarks>
        /// The data sheet gives no values for power-on, only for the RESET pin (section 2.2.3, page 2-8). Chosen: what
        /// a reset gives, the timer data registers and the serial data register at zero, and the BE bit of the
        /// transmitter status register set, because nothing was ever written to the transmit buffer.
        /// The [Chip] clock is the typical crystal of Figure 7-3, page 7-3 (2.4576 MHz); the year is that of the
        /// data sheet, which calls the chip a new product.
        /// </remarks>
        /// <param name="startAddress">
        /// First address the chip answers at.
        /// </param>
        /// <param name="length">
        /// Number of addresses the chip answers at. Each register takes two, because RS1 is on address line A1
        /// (note of Table 1-1, page 1-2).
        /// </param>
        /// <param name="name">
        /// Name of this chip in lists and logs.
        /// </param>
        public MC68901MFP(uint startAddress, uint length, string name = "MC68901 MFP")
        {
            Name = name;
            _firstAddress = startAddress;
            _lastAddress = startAddress + length - 1;
            _transmitterStatus = TransmitBufferEmpty;
            LookAtInputs();
        }

        /// <inheritdoc/>
        public uint StartAddress => _firstAddress;

        /// <inheritdoc/>
        public uint EndAddress => _lastAddress;

        /// <inheritdoc/>
        public uint Size => _lastAddress - _firstAddress + 1;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        private static bool LogOn => Logger.IsLogEnabled(Logger.LogLevel.Device);

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address >= _firstAddress && address <= _lastAddress;

        /// <summary>
        /// A read cycle of the processor (section 2.2.1.1, page 2-6).
        /// </summary>
        /// <param name="address">
        /// The address on the bus. Address line A0 is not looked at.
        /// </param>
        /// <returns>
        /// The contents of the register.
        /// </returns>
        public byte ReadByte(uint address)
        {
            int index = RegisterIndex(address);

            // Only the counters move with the clock, so only a read of one must first bring a sleeping chip up to
            // this moment. The other registers change with a write, a pin or a time-out, never with a clock alone.
            if (index >= (int)MFPRegister.TADR && index <= (int)MFPRegister.TDDR) _wake?.Invoke();

            byte value = ReadRegister(index, look: false);
            if (LogOn) Logger.Log($"MFP READ: addr=0x{address:X6} reg={RegisterName(index)} -> 0x{value:X2}", Logger.LogLevel.Device);
            return value;
        }

        /// <summary>
        /// A debugger's look at a register: the value a read would give, without what a read does to the chip.
        /// </summary>
        /// <remarks>
        /// A look at a timer's counter wakes a sleeping chip first, so that the counter is of this moment. That
        /// changes nothing a program can see: the chip gives the same for one call with many clocks as for many
        /// calls with one.
        /// </remarks>
        /// <param name="address">
        /// The address of the register.
        /// </param>
        /// <returns>
        /// The contents of the register.
        /// </returns>
        public override byte PeekByte(uint address)
        {
            int index = RegisterIndex(address);
            if (index >= (int)MFPRegister.TADR && index <= (int)MFPRegister.TDDR) _wake?.Invoke();
            return ReadRegister(index, look: true);
        }

        /// <summary>
        /// A write cycle of the processor (section 2.2.1.2, page 2-7).
        /// </summary>
        /// <param name="address">
        /// The address on the bus. Address line A0 is not looked at.
        /// </param>
        /// <param name="value">
        /// The byte on the data bus.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            int index = RegisterIndex(address);
            if (LogOn) Logger.Log($"MFP WRITE: addr=0x{address:X6} reg={RegisterName(index)} <- 0x{value:X2}", Logger.LogLevel.Device);

            // A write to a timer register, or to the edge bits that gate a timer in the pulse width mode, changes
            // how the clocks count from here on: a sleeping chip takes the clocks up to this moment first.
            if (index == (int)MFPRegister.AER || (index >= (int)MFPRegister.TACR && index <= (int)MFPRegister.TDDR)) _wake?.Invoke();

            switch ((MFPRegister)index)
            {
                case MFPRegister.GPDR: WritePortData(value); break;
                case MFPRegister.AER: WriteActiveEdge(value); break;
                case MFPRegister.DDR: WriteDirection(value); break;
                case MFPRegister.IERA: WriteEnable((_enabled & 0x00FF) | (value << 8)); break;
                case MFPRegister.IERB: WriteEnable((_enabled & 0xFF00) | value); break;
                case MFPRegister.IPRA: ClearPending((value << 8) | 0x00FF); break;
                case MFPRegister.IPRB: ClearPending(0xFF00 | value); break;
                case MFPRegister.ISRA: ClearInService((value << 8) | 0x00FF); break;
                case MFPRegister.ISRB: ClearInService(0xFF00 | value); break;
                case MFPRegister.IMRA: WriteMask((_unmasked & 0x00FF) | (value << 8)); break;
                case MFPRegister.IMRB: WriteMask((_unmasked & 0xFF00) | value); break;
                case MFPRegister.VR: WriteVector(value); break;
                case MFPRegister.TACR: WriteControlOfAOrB(TimerA, value); break;
                case MFPRegister.TBCR: WriteControlOfAOrB(TimerB, value); break;
                case MFPRegister.TCDCR: WriteControlOfCAndD(value); break;
                case MFPRegister.TADR: WriteTimerData(TimerA, value); break;
                case MFPRegister.TBDR: WriteTimerData(TimerB, value); break;
                case MFPRegister.TCDR: WriteTimerData(TimerC, value); break;
                case MFPRegister.TDDR: WriteTimerData(TimerD, value); break;
                case MFPRegister.SCR: WriteSyncCharacter(value); break;
                case MFPRegister.UCR: WriteSerialControl(value); break;
                case MFPRegister.RSR: WriteReceiverStatus(value); break;
                case MFPRegister.TSR: WriteTransmitterStatus(value); break;
                case MFPRegister.UDR: WriteSerialData(value); break;
                default:
                    // No register: see ReadRegister.
                    return;
            }

            OnRegisterWrite?.Invoke((MFPRegister)index, value);
        }

        /// <summary>
        /// The RESET pin (section 2.2.3, page 2-8).
        /// </summary>
        /// <remarks>
        /// "All internal MFP registers are cleared except for the timer data registers (TADR, TBDR, TCDR, and TDDR),
        /// the USART data register (UDR), the transmitter status register (TSR) and the interrupt vector register.
        /// All timers are stopped and the USART receiver and transmitter are disabled. The interrupt channels are
        /// also disabled and any pending interrupts are cleared. In addition, the general purpose interrupt I/O lines
        /// are placed in the high-impedance input mode and the timer outputs are driven low."
        /// <para><b>Vector register</b></para>
        /// The data sheet gives two values. Section 2.2.3, page 2-8: "The interrupt vector register is initialized to
        /// a $0F." Figure 3-2, page 3-2: V7-V4 and S are each "CLEARED ... b) Reset", and the unused bits 2 to 0 "are
        /// read as zero", so $0F cannot be read back at all. Chosen: the figure, the register is $00.
        /// <para><b>Port data register</b></para>
        /// Figure 4-1(a), page 4-2, does not list the reset among what clears the data register of the port, and
        /// section 2.2.3 does not list it among the registers that are kept. Chosen: cleared, as section 2.2.3 says of
        /// all registers it does not name.
        /// <para><b>Timer outputs</b></para>
        /// An output that was high is told low once through <see cref="OnTimerOutput"/>, after all registers have
        /// their reset values. An output that was already low does not change and tells nothing.
        /// <para><b>From outside</b></para>
        /// The levels on the port's input lines and on the timer inputs are driven from outside the chip and stay.
        /// </remarks>
        public override void Reset()
        {
            // The counters are kept, and they must be the counters of this moment.
            _wake?.Invoke();

            _portData = 0;
            _activeEdge = 0;
            _direction = 0;

            _enabled = 0;
            _pending = 0;
            _inService = 0;
            _unmasked = 0;
            _vector = 0;

            int outputsThatFell = StopTimersForReset();
            ResetSerialChannel();

            // The detectors take their new inputs. Nothing is enabled, so nothing becomes pending.
            LookAtInputs();
            TellPortOutputs();
            SettleRequest();

            for (int timer = TimerA; timer <= TimerD; timer++)
            {
                if ((outputsThatFell & (1 << timer)) != 0) OnTimerOutput?.Invoke((MfpTimerName)timer, false);
            }
        }

        // Register select: RS1 to RS5 are address lines A1 to A5 (note of Table 1-1, page 1-2). A0 picks the half of the
        // data bus, which the board decides, so both bytes of a word give the same register.
        private int RegisterIndex(uint address) => (int)((address - _firstAddress) >> 1) & 0x1F;

        private static string RegisterName(int index) => index < RegisterCount ? ((MFPRegister)index).ToString() : "none";

        // One place gives the value for a read and for a debugger's look. With look set, nothing in the chip changes.
        private byte ReadRegister(int index, bool look)
        {
            switch ((MFPRegister)index)
            {
                case MFPRegister.GPDR: return ReadPortData(look);
                case MFPRegister.AER: return _activeEdge;
                case MFPRegister.DDR: return _direction;
                case MFPRegister.IERA: return (byte)(_enabled >> 8);
                case MFPRegister.IERB: return (byte)_enabled;
                case MFPRegister.IPRA: return (byte)(_pending >> 8);
                case MFPRegister.IPRB: return (byte)_pending;
                case MFPRegister.ISRA: return (byte)(_inService >> 8);
                case MFPRegister.ISRB: return (byte)_inService;
                case MFPRegister.IMRA: return (byte)(_unmasked >> 8);
                case MFPRegister.IMRB: return (byte)_unmasked;
                case MFPRegister.VR: return _vector;
                case MFPRegister.TACR: return _timers[TimerA].Mode;
                case MFPRegister.TBCR: return _timers[TimerB].Mode;
                case MFPRegister.TCDCR: return (byte)((_timers[TimerC].Mode << 4) | _timers[TimerD].Mode);

                // Section 5.2.1, page 5-5: "The value of the main counter may be read at any time by reading the
                // timer's data register."
                case MFPRegister.TADR: return _timers[TimerA].Counter;
                case MFPRegister.TBDR: return _timers[TimerB].Counter;
                case MFPRegister.TCDR: return _timers[TimerC].Counter;
                case MFPRegister.TDDR: return _timers[TimerD].Counter;
                case MFPRegister.SCR: return _syncCharacter;
                case MFPRegister.UCR: return _serialControl;
                case MFPRegister.RSR: return ReadReceiverStatus(look);
                case MFPRegister.TSR: return ReadTransmitterStatus(look);
                case MFPRegister.UDR: return ReadSerialData(look);
                default:
                    // Register numbers 24 to 31: the data sheet names no register there and does not say what a
                    // read gives. Chosen: zero, as it says of every unused bit ("Unused bits are read as zero",
                    // Figures 3-2, 5-3 and 6-2), and a write does nothing.
                    return 0;
            }
        }
    }
}
