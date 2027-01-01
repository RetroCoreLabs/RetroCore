//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   DS = Intel 82586 IEEE 802.3 Ethernet LAN Coprocessor, data sheet, order number 231246-007
//   RM = Intel 82586 Reference Manual, Advance Information, order number 210891-002
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using R = RetroCore.Chips.Intel.Intel82586Regs;

namespace RetroCore.Chips.Intel
{
    /// <summary>
    /// The Intel 82586 Ethernet controller. It has no registers: the CPU and the chip talk through tables in
    /// memory, and the pins CA, RESET and INT.
    /// </summary>
    /// <remarks>
    /// The parts are in files of their own, in the order of the reference manual:
    /// <list type="bullet">
    /// <item><description><c>Intel82586.cs</c>: the pins and the reset (RM 5.2, 2.6.4).</description></item>
    /// <item><description><c>Intel82586.ControlBlock.cs</c>: initialization, the SCB and the interrupt (RM 2.3, 2.6, 3.1).</description></item>
    /// <item><description><c>Intel82586.CommandUnit.cs</c>: the command list and the eight commands (RM 2.4, chapter 4).</description></item>
    /// <item><description><c>Intel82586.ReceiveUnit.cs</c>: address check, frame descriptors and buffers (RM 2.5, 7.2.2).</description></item>
    /// <item><description><c>Intel82586.Configuration.cs</c>: the values of CONFIGURE (RM 3.2, 4.3).</description></item>
    /// <item><description><c>Intel82586.Dump.cs</c>: the 170 bytes of DUMP (DS figure 19).</description></item>
    /// <item><description><c>Intel82586.Memory.cs</c>: the accesses to memory (RM 2.2).</description></item>
    /// </list>
    /// <para><b>Time</b></para>
    /// Intel gives no times for the commands. Here a command takes none: what a channel attention starts is done when
    /// <see cref="SignalCA"/> returns. A command list that is a ring without an end has no end in the chip either;
    /// it gets one to three turns for each channel attention and each <see cref="Tick"/>.
    /// <para><b>The cable</b></para>
    /// <see cref="ReceivePacket"/> and <see cref="OnPacketTransmit"/> pass frames without preamble and frame check
    /// sequence. There are no collisions, and the cable test finds no fault.
    /// <para><b>Two addresses</b></para>
    /// The pins CA and RESET also stand at two byte addresses for a bus (<see cref="Intel82586Strobe"/>). That is not
    /// Intel's: a board puts its own register there.
    /// </remarks>
    [Chip(0, Description = "LAN Coprocessor - DMA-driven Ethernet MAC with shared-memory command interface",
        Manufacturer = "Intel", PartNumber = "82586", Name = "i82586", Year = 1982)]
    [ChipRegisterMap(typeof(Intel82586Strobe))]
    public sealed partial class Intel82586 : ChipBase, IMemoryDevice
    {
        private readonly uint _startAddress;
        private readonly uint _length;
        private bool _resetPin;
        private bool _interruptPin;

        /// <summary>
        /// The chip reads a word from memory.
        /// </summary>
        public DmaRead16Delegate? DmaRead;

        /// <summary>
        /// The chip writes a word to memory.
        /// </summary>
        public DmaWrite16Delegate? DmaWrite;

        /// <summary>
        /// Makes the chip as it is after a reset, with the RESET pin low: it waits for the first channel attention.
        /// </summary>
        /// <param name="startAddress">
        /// The address of the CA pin; the RESET pin is at the next one.
        /// </param>
        /// <param name="length">
        /// The number of addresses it answers at.
        /// </param>
        /// <param name="name">
        /// The name of this chip.
        /// </param>
        public Intel82586(uint startAddress = 0, uint length = 2, string name = "Intel 82586")
        {
            _startAddress = startAddress;
            _length = length;
            Name = name;
            ResetChip();
        }

        /// <summary>
        /// The INT pin changes.
        /// </summary>
        public event InterruptDelegate? OnInterrupt;

        /// <summary>
        /// A frame goes out on the cable.
        /// </summary>
        public event PacketTransmitDelegate? OnPacketTransmit;

        /// <summary>
        /// The individual address: six bytes, as IA-SETUP left them; all ones after a reset (RM 4.2).
        /// </summary>
        public ReadOnlySpan<byte> MacAddress => _individualAddress;

        /// <summary>
        /// True when CONFIGURE told the chip to take every frame.
        /// </summary>
        public bool Promiscuous => (_configuration[ConfigFilter] & ConfigPromiscuous) != 0;

        /// <summary>
        /// True while the board sends the chip's own output back to it and not to the cable.
        /// </summary>
        /// <remarks>
        /// The encoder between the chip and the cable does this. The chip hears itself then only when it is configured
        /// for loopback, because otherwise it does not listen while it sends (RM 3.2).
        /// </remarks>
        public bool FrontEndLoopback { get; set; }

        /// <summary>
        /// True while the board gives the chip no bus cycles. The chip stops where it is.
        /// </summary>
        public bool BusInhibited { get; set; }

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + _length - 1;

        /// <inheritdoc/>
        public uint Size => _length;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Resets the chip, as a pulse on the RESET pin does.
        /// </summary>
        public override void Reset() => ResetChip();

        /// <summary>
        /// Goes on with a command list that is still being worked on.
        /// </summary>
        public override void Tick()
        {
            if (!IsEnabled) return;
            Work();
        }

        /// <summary>
        /// The RESET pin. High ends all activity at once; when it goes low the chip waits for the first channel
        /// attention (RM 5.2).
        /// </summary>
        /// <param name="asserted">
        /// True for high.
        /// </param>
        public void SignalReset(bool asserted)
        {
            _resetPin = asserted;
            if (asserted) ResetChip();
        }

        /// <summary>
        /// The CA pin goes from high to low. The chip remembers it until it can answer (RM 2.7.1).
        /// </summary>
        public void SignalCA()
        {
            if (_resetPin) return;
            _channelAttention = true;
            Work();
        }

        /// <summary>
        /// A frame without an error comes in from the cable.
        /// </summary>
        /// <param name="packet">
        /// The array with the frame, from the destination address on, without the frame check sequence.
        /// </param>
        /// <param name="offset">
        /// Where the frame starts.
        /// </param>
        /// <param name="length">
        /// The number of bytes in it.
        /// </param>
        /// <returns>
        /// True when the chip put the frame in memory.
        /// </returns>
        public bool ReceivePacket(byte[] packet, int offset, int length)
        {
            // The sender ends each frame with a check sequence of the kind this network uses.
            int total = length + CheckSequenceLength;
            if (_received.Length < total) _received = new byte[total];
            packet.AsSpan(offset, length).CopyTo(_received);
            Intel82586Crc.Append(_received.AsSpan(0, total), length, ShortCrc);
            return ReceiveFrame(_received.AsSpan(0, total));
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress < _length;

        /// <summary>
        /// The pins are inputs: a read gives 0.
        /// </summary>
        /// <param name="address">
        /// The address.
        /// </param>
        /// <returns>
        /// 0.
        /// </returns>
        public byte ReadByte(uint address) => 0;

        /// <summary>
        /// Moves the CA or the RESET pin.
        /// </summary>
        /// <param name="address">
        /// The address of the pin.
        /// </param>
        /// <param name="value">
        /// RESET: 0 is low, all else high. CA: any value is a pulse.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            switch ((Intel82586Strobe)(address - _startAddress))
            {
                case Intel82586Strobe.ChannelAttention:
                    SignalCA();
                    break;
                case Intel82586Strobe.Reset:
                    SignalReset(value != 0);
                    break;
            }
        }

        // What the pin and the bit in the SCB both do (RM 2.3.2, 3.1.3).
        private void ResetChip()
        {
            _initialized = false;
            _channelAttention = false;
            _events = 0;
            _commandUnit = R.CUS_IDLE;
            _receiveUnit = R.RUS_IDLE;
            ResetConfiguration();
            ResetDumpRegisters();
            SetInterruptPin(false);
        }

        private void SetInterruptPin(bool high)
        {
            if (_interruptPin == high) return;
            _interruptPin = high;
            OnInterrupt?.Invoke(high);
        }

        /// <summary>
        /// Reads a word from memory for the chip.
        /// </summary>
        /// <param name="address">
        /// A 24-bit address, always even.
        /// </param>
        /// <returns>
        /// The word: the byte at the even address is the low half.
        /// </returns>
        public delegate ushort DmaRead16Delegate(uint address);

        /// <summary>
        /// Writes a word to memory for the chip.
        /// </summary>
        /// <param name="address">
        /// A 24-bit address, always even.
        /// </param>
        /// <param name="value">
        /// The word: the low half goes to the even address.
        /// </param>
        public delegate void DmaWrite16Delegate(uint address, ushort value);

        /// <summary>
        /// The INT pin.
        /// </summary>
        /// <param name="asserted">
        /// True when it goes high.
        /// </param>
        public delegate void InterruptDelegate(bool asserted);

        /// <summary>
        /// A frame sent.
        /// </summary>
        /// <param name="packet">
        /// The frame, from the destination address on, without the frame check sequence. The array belongs to the one
        /// who gets it.
        /// </param>
        /// <param name="length">
        /// The number of bytes in it.
        /// </param>
        public delegate void PacketTransmitDelegate(byte[] packet, int length);
    }
}
