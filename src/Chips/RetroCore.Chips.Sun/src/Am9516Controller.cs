//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;

namespace RetroCore.Chips.Sun.SCSI
{
    /// <summary>
    /// What is wired to an Am9516: the memory on one side, the device that asks for DMA on the other.
    /// </summary>
    internal interface IAm9516Board
    {
        /// <summary>
        /// Reads a word from memory.
        /// </summary>
        /// <param name="address">
        /// The 24 bit address on the pins of the chip.
        /// </param>
        /// <returns>
        /// The word.
        /// </returns>
        ushort ReadMemory(uint address);

        /// <summary>
        /// Writes a word the device gives to memory: one bus cycle, both ends at once.
        /// </summary>
        /// <param name="address">
        /// The 24 bit address on the pins of the chip.
        /// </param>
        void DeviceToMemory(uint address);

        /// <summary>
        /// Reads a word from memory into the device: one bus cycle, both ends at once.
        /// </summary>
        /// <param name="address">
        /// The 24 bit address on the pins of the chip.
        /// </param>
        void MemoryToDevice(uint address);

        /// <summary>
        /// The INT output changed.
        /// </summary>
        void InterruptOutputChanged();
    }

    /// <summary>
    /// The AMD Am9516A Universal DMA Controller, as far as a board can use it that has a device on
    /// the "flyby" side: register file, chaining, word transfers, interrupts.
    /// </summary>
    /// <remarks>
    /// Source for all of it: AMD MOS Microprocessors and Peripherals Data Book 1985, Am9516A,
    /// pages 2-399 to 2-424. The page is named at each rule.
    /// <para><b>How a transfer starts</b></para>
    /// The CPU writes only the master mode register and the chain address register. The start
    /// chain command makes the channel read the rest from a table in memory: first the reload
    /// word, one bit for each register, then the values of the registers named (page 2-406).
    /// After that the channel moves a word for each request of the device.
    /// <para><b>What is not here</b></para>
    /// Flowthru transfers (read, then write), byte transfers, searches and the software request
    /// that starts one without the device. A channel programmed for one of these does not run, and
    /// the log says so.
    /// Bus cycles take no time here: the chip moves a word at the moment it is asked.
    /// </remarks>
    internal sealed class Am9516Controller
    {
        private readonly IAm9516Board _board;
        private readonly Channel _channel1 = new Channel(0);
        private readonly Channel _channel2 = new Channel(1);
        private ushort _pointer;
        private ushort _masterMode;
        private bool _interruptOutput;

        // EOP input: set by the board while one of its cycles runs.
        private bool _endOfProcess;

        // Register numbers (Figure 3, page 2-402) with the channel bit taken away: channel 1 has
        // bit 1 set, channel 2 has it clear.
        private const int ChannelBit = 0x02;
        private const int RegisterMask = 0x7E;
        private const int MasterMode = 0x38;
        private const int CurrentBLow = 0x00;
        private const int BaseBLow = 0x04;
        private const int CurrentALow = 0x08;
        private const int BaseALow = 0x0C;
        private const int CurrentBHigh = 0x10;
        private const int BaseBHigh = 0x14;
        private const int CurrentAHigh = 0x18;
        private const int BaseAHigh = 0x1C;
        private const int ChainLow = 0x20;
        private const int ChainHigh = 0x24;
        private const int InterruptSave = 0x28;
        private const int CommandStatus = 0x2C;
        private const int CurrentCount = 0x30;
        private const int BaseCount = 0x34;
        private const int Pattern = 0x48;
        private const int Mask = 0x4C;
        private const int ModeLow = 0x50;
        private const int ModeHigh = 0x54;
        private const int Vector = 0x58;

        // Master mode register, Figure 4, page 2-402: bit 0 lets the chip ask for the bus.
        private const ushort MasterModeChipEnable = 1 << 0;

        // Status register, Figure 6, page 2-404.
        private const ushort StatusInterruptEnable = 1 << 15;
        private const ushort StatusInterruptPending = 1 << 13;
        private const ushort StatusChainAborted = 1 << 12;
        private const ushort StatusNoReload = 1 << 11;
        private const ushort StatusWaitingForBus = 1 << 10;
        private const ushort StatusSecondInterrupt = 1 << 9;
        private const ushort StatusHardwareMask = 1 << 6;
        private const ushort StatusHardwareRequest = 1 << 5;
        private const ushort StatusEndOfProcess = 1 << 1;
        private const ushort StatusTerminalCount = 1 << 0;
        private const ushort StatusReasons = 0x001F;

        // Channel mode register, Figures 8 and 9, page 2-405. The low word, then the high word.
        private const int ModeOperation = 0x000F;
        private const int OperationWordFlyby = 0x2;
        private const int ModeFlip = 1 << 4;
        private const int ModeInterruptOnEop = 1 << 7;
        private const int ModeInterruptOnCount = 1 << 9;
        private const int ModeReloadOnEop = 1 << 10;
        private const int ModeReloadOnCount = 1 << 12;
        private const int ModeChainOnEop = 1 << 13;
        private const int ModeChainOnCount = 1 << 15;
        private const int ModeHighHardwareMask = 1 << 3;
        private const int ModeHighSoftwareRequest = 1 << 4;

        /// <summary>
        /// Creates the chip, in the state after a reset.
        /// </summary>
        /// <param name="board">
        /// What the chip is wired to.
        /// </param>
        public Am9516Controller(IAm9516Board board)
        {
            _board = board;
            Reset();
        }

        /// <summary>
        /// The INT output (open drain, active low on the pin): true while the chip asks for an interrupt.
        /// </summary>
        public bool InterruptOutput => _interruptOutput;

        /// <summary>
        /// The register number in the pointer register.
        /// </summary>
        public ushort Pointer
        {
            get => _pointer;
            set => _pointer = value;
        }

        /// <summary>
        /// The reset of the chip, by pin or by command (pages 2-406 and 2-420).
        /// </summary>
        /// <remarks>
        /// Clears the master mode register and the CIE, IP and SIP bits, and sets CA and NAC in
        /// both channels, so nothing runs until a new chain address is loaded and a chain is started.
        /// The pin leaves the other registers undefined; they keep their values here.
        /// </remarks>
        public void Reset()
        {
            _masterMode = 0;
            _channel1.Status = StatusChainAborted | StatusNoReload;
            _channel2.Status = StatusChainAborted | StatusNoReload;
            UpdateInterrupt();
        }

        /// <summary>
        /// Reads a register.
        /// </summary>
        /// <param name="number">
        /// The register number, as the pointer register takes it.
        /// </param>
        /// <returns>
        /// The value. A number without a register reads 0.
        /// </returns>
        public ushort Read(int number)
        {
            int register = number & RegisterMask;
            if (register == MasterMode) return _masterMode;

            Channel channel = (number & ChannelBit) != 0 ? _channel1 : _channel2;
            switch (register & ~ChannelBit)
            {
                case CurrentALow: return channel.CurrentALow;
                case CurrentAHigh: return channel.CurrentAHigh;
                case CurrentBLow: return channel.CurrentBLow;
                case CurrentBHigh: return channel.CurrentBHigh;
                case BaseALow: return channel.BaseALow;
                case BaseAHigh: return channel.BaseAHigh;
                case BaseBLow: return channel.BaseBLow;
                case BaseBHigh: return channel.BaseBHigh;
                case CurrentCount: return channel.CurrentCount;
                case BaseCount: return channel.BaseCount;
                case ChainLow: return channel.ChainLow;
                case ChainHigh: return channel.ChainHigh;
                case InterruptSave: return channel.InterruptSave;
                case CommandStatus: return StatusOf(channel);
                case Pattern: return channel.Pattern;
                case Mask: return channel.Mask;
                case ModeLow: return channel.ModeLow;
                case ModeHigh: return channel.ModeHigh;
                case Vector: return channel.Vector;
                default: return 0;
            }
        }

        /// <summary>
        /// Writes a register.
        /// </summary>
        /// <param name="number">
        /// The register number, as the pointer register takes it.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        public void Write(int number, ushort value)
        {
            int register = number & RegisterMask;
            if (register == MasterMode)
            {
                _masterMode = value;
                return;
            }

            Channel channel = (number & ChannelBit) != 0 ? _channel1 : _channel2;
            switch (register & ~ChannelBit)
            {
                case CurrentALow: channel.CurrentALow = value; break;
                case CurrentAHigh: channel.CurrentAHigh = value; break;
                case CurrentBLow: channel.CurrentBLow = value; break;
                case CurrentBHigh: channel.CurrentBHigh = value; break;
                case BaseALow: channel.BaseALow = value; break;
                case BaseAHigh: channel.BaseAHigh = value; break;
                case BaseBLow: channel.BaseBLow = value; break;
                case BaseBHigh: channel.BaseBHigh = value; break;
                case CurrentCount: channel.CurrentCount = value; break;
                case BaseCount: channel.BaseCount = value; break;

                // "The CA bit is cleared when a new Chain Upper Address and Tag word or Lower
                // Address word is loaded into the channel" (page 2-403).
                case ChainLow:
                    channel.ChainLow = value;
                    channel.Status &= unchecked((ushort)~StatusChainAborted);
                    break;
                case ChainHigh:
                    channel.ChainHigh = value;
                    channel.Status &= unchecked((ushort)~StatusChainAborted);
                    break;

                case CommandStatus: Command((byte)value); break;
                case Pattern: channel.Pattern = value; break;
                case Mask: channel.Mask = value; break;
                case ModeLow: channel.ModeLow = value; break;
                case Vector: channel.Vector = (byte)value; break;
                default: break; // the high mode word and the saved interrupt state cannot be written (Figure 3)
            }
        }

        /// <summary>
        /// Sets the DREQ input of channel 1.
        /// </summary>
        /// <param name="requested">
        /// True while the device asks for a transfer.
        /// </param>
        public void SetRequest(bool requested) => _channel1.Request = requested;

        /// <summary>
        /// Lets channel 1 answer the request of the device with one word.
        /// </summary>
        /// <remarks>
        /// The device asks once for each word, so the single, demand and interleave ways to ask
        /// (page 2-409 and following) come to the same thing.
        /// </remarks>
        /// <returns>
        /// True when a word was moved.
        /// </returns>
        public bool ServeRequest()
        {
            Channel channel = _channel1;
            if (!channel.Request || (channel.ModeHigh & ModeHighHardwareMask) != 0) return false;
            if (!CanRun(channel)) return false;
            MoveWord(channel);
            return true;
        }

        /// <summary>
        /// Drives the EOP input low during the cycle that runs now.
        /// </summary>
        /// <remarks>
        /// The pin is looked at while the chip moves data or reads a chain table (pages 2-411 and
        /// 2-416); at any other time it does nothing.
        /// </remarks>
        public void EndOfProcess() => _endOfProcess = true;

        // A channel runs when it has the four status bits 12 to 9 clear (page 2-403) and the chip
        // may ask for the bus.
        private bool CanRun(Channel channel)
        {
            const ushort Stopped = StatusChainAborted | StatusNoReload | StatusSecondInterrupt;
            return (_masterMode & MasterModeChipEnable) != 0
                && (channel.Status & Stopped) == 0
                && (channel.ModeLow & ModeOperation) == OperationWordFlyby;
        }

        private ushort StatusOf(Channel channel)
        {
            ushort status = channel.Status;
            bool masked = (channel.ModeHigh & ModeHighHardwareMask) != 0;
            if (masked) status |= StatusHardwareMask;
            if (channel.Request) status |= StatusHardwareRequest;

            // Waiting for bus: the channel has work and the chip enable keeps it from asking.
            const ushort Stopped = StatusChainAborted | StatusNoReload | StatusSecondInterrupt;
            if (channel.Request && !masked && (status & Stopped) == 0 && (_masterMode & MasterModeChipEnable) == 0)
            {
                status |= StatusWaitingForBus;
            }
            return status;
        }

        // The commands, Figure 19, page 2-420. Bit 0: 0 = channel 1, 1 = channel 2. Bit 1: set or clear.
        private void Command(byte command)
        {
            Channel channel = (command & 0x01) != 0 ? _channel2 : _channel1;
            bool set = (command & 0x02) != 0;
            switch (command >> 5)
            {
                case 0:
                    Reset();
                    break;
                case 1:
                    InterruptCommand(channel, set, (command & 0x10) != 0, (command & 0x04) != 0);
                    break;
                case 2:
                    channel.ModeHigh = WithBit(channel.ModeHigh, ModeHighSoftwareRequest, set);
                    if (set) ReportNotBuilt("a software request");
                    break;
                case 3:
                    channel.ModeLow = WithBit(channel.ModeLow, ModeFlip, set);
                    break;
                case 4:
                    channel.ModeHigh = WithBit(channel.ModeHigh, ModeHighHardwareMask, set);
                    break;
                case 5:
                    // Only heard with CA and SIP clear (page 2-420).
                    if ((channel.Status & (StatusChainAborted | StatusSecondInterrupt)) != 0) break;
                    channel.Status &= unchecked((ushort)~StatusNoReload);
                    Chain(channel);
                    break;
                default:
                    break; // "Not recognized"
            }
        }

        private void InterruptCommand(Channel channel, bool set, bool enableBit, bool pendingBit)
        {
            if (enableBit) channel.Status = WithBit(channel.Status, StatusInterruptEnable, set);
            if (pendingBit)
            {
                if (set)
                {
                    channel.Status |= StatusInterruptPending;
                    SaveInterruptState(channel);
                }
                else if ((channel.Status & StatusSecondInterrupt) != 0)
                {
                    // The second interrupt moves up (pages 2-404 and 2-419), and the reload or
                    // chain it held back is done now.
                    channel.Status &= unchecked((ushort)~StatusSecondInterrupt);
                    SaveInterruptState(channel);
                    if ((channel.Status & StatusChainAborted) == 0) FinishOperation(channel);
                }
                else
                {
                    channel.Status &= unchecked((ushort)~StatusInterruptPending);
                }
            }
            UpdateInterrupt();
        }

        // Reads the registers of a channel from its table in memory (pages 2-406 and 2-407): the
        // reload word, then for each bit from 9 down to 0 the words of its registers. An address
        // comes as two words, the upper one first; the pattern comes before the mask.
        private void Chain(Channel channel)
        {
            _endOfProcess = false;
            ushort reload = NextChainWord(channel);
            if (_endOfProcess) { AbortChain(channel); return; }

            for (int bit = 9; bit >= 0; bit--)
            {
                if ((reload & (1 << bit)) == 0) continue;
                ushort first = NextChainWord(channel);
                bool oneWord = bit == 7 || bit == 4 || bit == 2;
                ushort second = oneWord || _endOfProcess ? (ushort)0 : NextChainWord(channel);
                if (_endOfProcess) { AbortChain(channel); return; }

                switch (bit)
                {
                    case 9: channel.CurrentAHigh = first; channel.CurrentALow = second; break;
                    case 8: channel.CurrentBHigh = first; channel.CurrentBLow = second; break;
                    case 7: channel.CurrentCount = first; break;
                    case 6: channel.BaseAHigh = first; channel.BaseALow = second; break;
                    case 5: channel.BaseBHigh = first; channel.BaseBLow = second; break;
                    case 4: channel.BaseCount = first; break;
                    case 3: channel.Pattern = first; channel.Mask = second; break;
                    case 2: channel.Vector = (byte)first; break;
                    case 1: channel.ModeHigh = first; channel.ModeLow = second; break;
                    default: channel.ChainHigh = first; channel.ChainLow = second; break;
                }
            }

            if ((channel.ModeLow & ModeOperation) != OperationWordFlyby) ReportNotBuilt("an operation other than a flyby word transfer");
            if ((channel.ModeHigh & ModeHighSoftwareRequest) != 0) ReportNotBuilt("a software request");
        }

        // The next word of the chain table. The chain address counts on by 2 for each word read; it
        // is in system memory, and only its low 16 bits and 8 upper bits are on the pins.
        private ushort NextChainWord(Channel channel)
        {
            uint address = Address(channel.ChainHigh, channel.ChainLow);
            ushort value = _board.ReadMemory(address);
            Step(ref channel.ChainHigh, ref channel.ChainLow, 2);
            return value;
        }

        // EOP while the chain table is read: CA and NAC are set (page 2-403), and the interrupt
        // state is saved and the interrupt raised (page 2-404, "because EOP was driven LOW during
        // chaining").
        private void AbortChain(Channel channel)
        {
            _endOfProcess = false;
            channel.Status |= StatusChainAborted | StatusNoReload;
            RaiseInterrupt(channel);
        }

        // One flyby transfer (page 2-415): the address of the memory end is ARA when the word goes
        // to the device (flip bit 0) and ARB when it comes from it (flip bit 1).
        private void MoveWord(Channel channel)
        {
            _endOfProcess = false;
            if ((channel.ModeLow & ModeFlip) == 0)
            {
                _board.MemoryToDevice(Address(channel.CurrentAHigh, channel.CurrentALow));
                StepByTag(ref channel.CurrentAHigh, ref channel.CurrentALow);
            }
            else
            {
                _board.DeviceToMemory(Address(channel.CurrentBHigh, channel.CurrentBLow));
                StepByTag(ref channel.CurrentBHigh, ref channel.CurrentBLow);
            }

            channel.CurrentCount--;
            bool counted = channel.CurrentCount == 0;
            if (!counted && !_endOfProcess) return;

            // The end of the operation: the reason goes into the status register (page 2-404).
            ushort reason = 0;
            if (counted) reason |= StatusTerminalCount;
            if (_endOfProcess) reason |= StatusEndOfProcess;
            _endOfProcess = false;
            channel.Status = (ushort)((channel.Status & ~StatusReasons) | reason);

            // First the interrupt, then the reload, then the chain (page 2-419).
            if (ModeAsksFor(channel, ModeInterruptOnCount, ModeInterruptOnEop)
                && !RaiseInterrupt(channel))
            {
                return; // the second interrupt holds the rest back
            }
            FinishOperation(channel);
        }

        private void FinishOperation(Channel channel)
        {
            bool reload = ModeAsksFor(channel, ModeReloadOnCount, ModeReloadOnEop);
            bool chain = ModeAsksFor(channel, ModeChainOnCount, ModeChainOnEop);
            if (reload)
            {
                channel.CurrentAHigh = channel.BaseAHigh;
                channel.CurrentALow = channel.BaseALow;
                channel.CurrentBHigh = channel.BaseBHigh;
                channel.CurrentBLow = channel.BaseBLow;
                channel.CurrentCount = channel.BaseCount;
            }
            if (chain) Chain(channel);
            if (!reload && !chain) channel.Status |= StatusNoReload;
        }

        // Is an action switched on for the reason the last operation ended?
        private static bool ModeAsksFor(Channel channel, int onCount, int onEndOfProcess)
        {
            if ((channel.Status & StatusTerminalCount) != 0 && (channel.ModeLow & onCount) != 0) return true;
            return (channel.Status & StatusEndOfProcess) != 0 && (channel.ModeLow & onEndOfProcess) != 0;
        }

        // Sets IP, or SIP when IP is still set (page 2-419). Returns false for SIP.
        private bool RaiseInterrupt(Channel channel)
        {
            if ((channel.Status & StatusInterruptPending) != 0)
            {
                channel.Status |= StatusSecondInterrupt;
                return false;
            }
            channel.Status |= StatusInterruptPending;
            SaveInterruptState(channel);
            UpdateInterrupt();
            return true;
        }

        // The interrupt save register, Figure 7, page 2-404.
        private static void SaveInterruptState(Channel channel)
        {
            uint status = channel.Status;
            uint saved = channel.Vector | ((uint)channel.NumberBit << 8);
            if ((status & StatusTerminalCount) != 0) saved |= 1 << 9;
            if ((status & StatusEndOfProcess) != 0) saved |= 1 << 10;
            if ((status & StatusChainAborted) != 0) saved |= 1 << 12;
            if (channel.Request) saved |= 1u << 15;
            channel.InterruptSave = (ushort)saved;
        }

        private void UpdateInterrupt()
        {
            bool output = AsksForInterrupt(_channel1) || AsksForInterrupt(_channel2);
            if (output == _interruptOutput) return;
            _interruptOutput = output;
            _board.InterruptOutputChanged();
        }

        // "Whenever CIE is set, INT will go LOW as soon as IP is set" (page 2-419).
        private static bool AsksForInterrupt(Channel channel)
        {
            const ushort Both = StatusInterruptEnable | StatusInterruptPending;
            return (channel.Status & Both) == Both;
        }

        // Address registers, Figure 5, page 2-403: the upper eight address bits are in the high
        // byte of the first word, the lower sixteen in the second word.
        private static uint Address(ushort high, ushort low) => ((uint)(high & 0xFF00) << 8) | low;

        // Tag bits 4 and 3: 00 counts up, 01 counts down, 1x stays.
        private static void StepByTag(ref ushort high, ref ushort low)
        {
            switch ((high >> 3) & 3)
            {
                case 0: Step(ref high, ref low, 2); break;
                case 1: Step(ref high, ref low, -2); break;
                default: break;
            }
        }

        private static void Step(ref ushort high, ref ushort low, int step)
        {
            uint address = Address(high, low) + (uint)step;
            low = (ushort)address;
            high = (ushort)((high & 0x00FFu) | ((address >> 8) & 0xFF00));
        }

        private static ushort WithBit(ushort value, int bit, bool set) => (ushort)(set ? value | (uint)bit : value & ~(uint)bit);

        private static void ReportNotBuilt(string what)
        {
            Logger.Log($"Am9516: {what} was asked for, which is not built: the channel does not run it.", Logger.LogLevel.Warning);
        }

        // The registers of one channel. Fields, so that an address can be stepped in place.
        private sealed class Channel
        {
            // Figure 7: the channel bit is 0 for channel 1 and 1 for channel 2.
            public readonly int NumberBit;
            public ushort CurrentAHigh, CurrentALow, CurrentBHigh, CurrentBLow, CurrentCount;
            public ushort BaseAHigh, BaseALow, BaseBHigh, BaseBLow, BaseCount;
            public ushort ChainHigh, ChainLow;
            public ushort ModeHigh, ModeLow;
            public ushort Pattern, Mask;
            public ushort InterruptSave;
            public ushort Status;
            public byte Vector;

            // The DREQ pin.
            public bool Request;

            public Channel(int numberBit)
            {
                NumberBit = numberBit;
            }
        }
    }
}
