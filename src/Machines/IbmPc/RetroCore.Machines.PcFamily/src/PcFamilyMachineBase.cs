//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Chips.Intel.DMA;
using RetroCore.Chips.NationalSemi;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;
using RetroCore.Chips.Yamaha;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PcFamily
{
    /// <summary>
    /// The board of a PC-family machine (IBM PC/XT, PC/AT and their clones) as far as every member
    /// of the family has it alike: the ISA slots and the card list, the cards the machine builds
    /// for them, the serial lines and their consoles, the printers, the game port joysticks and
    /// the NE2000 station addresses.
    /// </summary>
    /// <remarks>
    /// <para><b>What a machine gives.</b> Its data only: the width of each slot (constructor), its
    /// default card list (<see cref="DefaultCardLines"/>), the cards it builds around its own chips
    /// (<see cref="AddBoardCard"/>, for example a disk adapter carrying the board's floppy
    /// controller), and how a slot's interrupt line, DMA channel, memory window, option ROM and
    /// sound reach its own chips (the abstract <c>...Slot...</c> methods). Settings that only one
    /// machine ever had (the PC/AT's older card settings) stay in that machine
    /// (<see cref="ApplyOldSettings"/>, <see cref="OptionsCoveredByCards"/>).</para>
    /// <para><b>Where it came from.</b> This code was the PC/AT's (<c>PcAtMachineBase</c>) until
    /// 2026-11-18, when it moved here so the PC/XT uses the same mechanism (PC/XT plan, section 8).
    /// The move changed no behaviour: card ids, saved card lists, .ini lines and help text are
    /// the same.</para>
    /// </remarks>
    // The modems' phone book (Nuget/TODO.md item 18): declared here, once, for every PC-family
    // machine, since every modem on a serial line of the family is built here (SetSerialConnection).
    [MachineOption(Tab = MachineOptionTab.Ports, Name = ModemPhoneBookOptions.Name, Default = "",
        Repeatable = true, Kind = MachineOptionKind.PhoneBook, RequiresReset = false,
        ValueCheck = typeof(ModemPhoneBookEntryCheck),
        Description = ModemPhoneBookOptions.Help)]
    public abstract partial class PcFamilyMachineBase : MachineBase, IConsoleHost, IPointerInputMachine, IIsaBoard, IIsaCardMachine, IDisposable
    {
        /// <summary>
        /// The ne2000-mac setting's default choice.
        /// </summary>
        protected const string Ne2000DefaultMacChoice = "default";

        // The machine's system bus, as built (a card's memory and option ROM go on it on a board
        // without a chipset).
        private readonly RetroCore.SystemBus.SystemBus _systemBus;

        // Per-slot ROM overrides captured by ConfigureFromArgs (--rom:bios=PATH).
        private readonly Dictionary<string, string> _romOverrides =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // ── AdLib Music Synthesizer Card ────────────────────────────────────
        // The AdLib ISA card (card adlib). Built once: only one card can answer at 388h-389h, so
        // the machine never needs a second. The card list, or the older adlib setting, puts it in
        // a slot (PcFamilyMachineBase.IsaCards.cs).
        private readonly AdLibCard _adLibCard;

        // ── NE2000 network card ─────────────────────────────────────────────
        // Built once; the card list puts it in a 16-bit ISA slot and takes it out. Its jumper
        // values and station address are kept while it is out. It is also the first card of
        // _ne2000Cards, the NE2000s the card list can fit (PcFamilyMachineBase.IsaCards.cs).
        private readonly Ne2000Card _ne2000;

        // The station addresses the NE2000s get while ne2000-mac is default, kept in the
        // machine's home folder (Ne2000StationAddresses).
        private readonly Ne2000StationAddresses _ne2000Addresses;

        private string _ne2000Mac = Ne2000DefaultMacChoice;

        // ── Serial ports ──

        /// <summary>
        /// The COM ports a serial card can be set to: the NS16450 of the IBM Personal Computer AT
        /// Serial/Parallel Adapter (its Technical Reference lists the NS16450 data sheet). COM1 at
        /// 0x3F8 (IRQ4) and COM2 at 0x2F8 (IRQ3) are the adapter's two settings (same manual,
        /// pages 1-2); COM3 at 0x3E8 and COM4 at 0x2E8 are the addresses PC references give a third
        /// and fourth port ("3E8-3EF COM3 non PS/2 UART (Reserved by IBM)", "2E8-2EF COM4 ...",
        /// HelpPC 2.10, "Common I/O Port Addresses"), sharing IRQ4 and IRQ3 with COM1 and COM2. All
        /// four chips exist; the card list decides which are fitted.
        /// </summary>
        protected const int MaxSerialPorts = 4;

        // How many serial cards the machine can hold: one per ISA slot. Cards 0 to 3 are the
        // ones the tty0-tty3 settings know (COM1 to COM4); the card list may fit more, for
        // example two cards both set to COM1 (a clash it warns about).
        private const int MaxSerialCards = 8;

        // How many AST FourPort cards the machine can hold: one per ISA slot. Each has four
        // serial lines, numbered after the eight serial cards' lines: FourPort card k's channel j
        // is line MaxSerialCards + 4k + j, with the console tty<that number>.
        private const int MaxFourPortCards = 8;

        // Every serial line the machine can have: the serial cards' and the FourPorts'.
        private const int MaxSerialLines = MaxSerialCards + AstFourPortCard.ChannelCount * MaxFourPortCards;

        private static readonly ushort[] SerialPortBases = { 0x3F8, 0x2F8, 0x3E8, 0x2E8 };

        // Since 2026-11-15 each port is a card of its own (PcSerialCard, one NS16450 per card) in
        // an ISA slot: card N has the console ttyN and its jumper at COM(N+1). The interrupt line
        // of each COM setting, and the OUT 2 gating, live on the card. The card list
        // (PcFamilyMachineBase.IsaCards.cs) fits them, with any COM setting, and cards 4 to 7
        // (consoles tty4 to tty7) when it asks for more than four; the others are built but not
        // fitted.
        private readonly PcSerialCard[] _serialCards = new PcSerialCard[MaxSerialCards];

        private readonly Ns16550[] _uarts = new Ns16550[MaxSerialCards];

        // The serial lines by line number: 0 to 7 the serial cards', then the FourPorts' (null
        // until that FourPort is built, PcFamilyMachineBase.IsaCards.cs).
        private readonly PcSerialLine?[] _serialLines = new PcSerialLine?[MaxSerialLines];

        private readonly string[] _serialSettings = NewTerminalSettings(MaxSerialLines);

        // The serial line whose modem calls the emulated ISP, or -1: one ISP per machine, polled
        // with its network (Nuget/TODO.md item 18).
        private int _ispSerialLine = -1;

        // What each ttyN setting asked for, kept while the mouse setting holds that port, so the
        // port gets it back when the mouse moves to another port or is taken away.
        private readonly string[] _ttyRequested = NewTerminalSettings(MaxSerialLines);

        // The serial port the mouse setting put the mouse on (0 = COM1, 1 = COM2), or -1 for none.
        private int _mousePort = -1;

        private int _serialPortCount = 2;

        // The consoles of the fitted ports (tty0 .. tty<count-1>), what IConsoleHost.Consoles returns.
        private IMachineConsole[] _fittedConsoles = System.Array.Empty<IMachineConsole>();

        private readonly IsaBus _isa;

        /// <summary>
        /// Builds the parts every PC-family board has: the ISA slots, the AdLib card, the first
        /// NE2000 with this model's station addresses, and the game ports' two joysticks.
        /// </summary>
        /// <param name="bus">
        /// The machine's system bus; the cards' chips go on it, and on a board without a chipset
        /// their memory and option ROMs too.
        /// </param>
        /// <param name="cpu">
        /// The machine's CPU.
        /// </param>
        /// <param name="slotWidths">
        /// The width of each ISA slot, slot 1 first (the machine's own data).
        /// </param>
        protected PcFamilyMachineBase(RetroCore.SystemBus.SystemBus bus, CpuBase cpu, IsaSlotWidth[] slotWidths)
            : base(bus, cpu)
        {
            _systemBus = bus;
            // The ISA slots, on this board (IIsaBoard): the cards' chips go on the bus, their
            // interrupt lines and DMA requests to the machine's own controllers, their clocks to
            // the scheduler.
            _isa = new IsaBus(this, slotWidths);
            _adLibCard = new AdLibCard();
            // Only one card can answer at 388h-389h (FmChipSlot), so one object is enough.
            AddBoardCard(_adLibCard, "The AdLib card is in a slot already.");
            // The NE2000 station addresses of this model: Novell's prefix and random bytes, read
            // back from the machine's home folder (RegisterCardNonVolatileMemory) when it has been
            // saved before.
            MachineAttribute? model = GetDescription();
            _ne2000Addresses = new Ne2000StationAddresses(
                "ne2000-mac-" + (model != null && model.Id.Length > 0 ? model.Id : GetType().Name), new Random());
            _ne2000 = new Ne2000Card(Ethernet, _ne2000Addresses.Get(0));
            // The game ports' two joysticks, before the default cards go in (fitting a card with a
            // game port lists them). Index 0 is joystick A, 1 joystick B; the shared controller
            // code drives them.
            _joystickA = new ControllerPort(PcGamePort.JoystickPortA, 0, OnGamePortJoystickChanged);
            _joystickB = new ControllerPort(PcGamePort.JoystickPortB, 1, OnGamePortJoystickChanged);
            // A port set to "shared" has its modem inputs follow the shared serial server's
            // client: on when one picks the port, off (carrier lost) when it leaves. The server's
            // attach and detach reach here on the machine thread (CharacterDeviceManager.ApplyPosted).
            CharacterDevices.OnTransportAttached += OnSerialTransportAttached;
            CharacterDevices.OnTransportDetached += OnSerialTransportDetached;
        }

        /// <summary>The COM2 UART (NS16450, ports 0x2F8-0x2FF, IRQ3 while MCR OUT2 is set).</summary>
        public Ns16550 Com2 => _uarts[1];

        /// <summary>
        /// The number of serial ports fitted: one per serial card in a slot, four per AST FourPort.
        /// </summary>
        public int SerialPortCount => _serialPortCount;

        /// <summary>
        /// Gets the machine's ISA slots and the cards in them.
        /// </summary>
        /// <remarks>
        /// The serial ports are cards here (<see cref="PcSerialCard"/>); the rest of the AT
        /// hardware is still on the board and moves onto cards one at a time (ISA design, phase 3).
        /// </remarks>
        public IsaBus Isa => _isa;

        /// <summary>
        /// Gets the serial card of a port, fitted or not.
        /// </summary>
        /// <param name="index">
        /// The port: 0 for COM1 (tty0) to 3 for COM4 (tty3).
        /// </param>
        /// <returns>
        /// The card.
        /// </returns>
        public PcSerialCard SerialCard(int index) => _serialCards[index];

        /// <summary>The console of each fitted serial port, tty0 (COM1) first.</summary>
        public IReadOnlyList<IMachineConsole> Consoles => _fittedConsoles;

        /// <summary>
        /// Gets what a serial port is connected to (its ttyN setting, such as <c>terminal</c> or
        /// <c>tcp-server:2323</c>).
        /// </summary>
        /// <param name="index">The port: 0 for COM1 (tty0) to 3 for COM4 (tty3).</param>
        /// <returns>The setting, in lower case.</returns>
        public string SerialConnectionOf(int index) => _serialSettings[index];

        /// <summary>The console of COM1 (tty0).</summary>
        public IMachineConsole PrimaryConsole => _serialLines[0]!.Console;

        /// <summary>
        /// Gets the serial line of a port: its UART, its console and, when set to
        /// <c>mouse</c>, its mouse.
        /// </summary>
        /// <param name="index">The port: 0 for COM1 (tty0) to 3 for COM4 (tty3); from 8 the lines
        /// of the AST FourPort cards (FourPort card k's channel j is line 8 + 4k + j).</param>
        /// <returns>The line.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown for a FourPort line whose card the
        /// machine has not built.</exception>
        public PcSerialLine SerialLine(int index)
        {
            PcSerialLine? line = _serialLines[index];
            if (line == null)
            {
                throw new ArgumentOutOfRangeException(nameof(index), index, "No AST FourPort card with line " + index + " has been built.");
            }
            return line;
        }

        /// <summary>
        /// Moves the Microsoft serial mouse of every fitted port set to <c>mouse</c>.
        /// </summary>
        /// <param name="deltaX">Host pixels to the right; one pixel is one mouse count.</param>
        /// <param name="deltaY">Host pixels down; one pixel is one mouse count (the protocol's dy is
        /// positive downwards too).</param>
        /// <param name="button1">The left button.</param>
        /// <param name="button2">The right button.</param>
        /// <remarks>
        /// A machine with no port set to <c>mouse</c> drops the movement: the machine has no other
        /// mouse.
        /// </remarks>
        public void MovePointer(int deltaX, int deltaY, bool button1, bool button2)
        {
            for (int i = 0; i < MaxSerialLines; i++)
            {
                if (SerialLineFitted(i))
                {
                    _serialLines[i]!.Mouse?.Move(deltaX, deltaY, button1, button2);
                }
            }
        }

        /// <summary>The COM1 UART (NS16450, ports 0x3F8-0x3FF, IRQ4 while MCR OUT2 is set).</summary>
        public Ns16550 Com1 => _uarts[0];

        /// <summary>
        /// <c>true</c> when the AdLib card (card adlib) is in a slot, put there by the card list or
        /// the older adlib setting of an old .ini line or saved settings.
        /// </summary>
        public bool AdLibFitted => _adLibCard.Fitted;

        /// <summary>
        /// The AdLib card. It exists when it is in no slot, but is then not on the bus.
        /// </summary>
        public AdLibCard AdLib => _adLibCard;

        /// <summary>
        /// The YM3812 FM music chip of the AdLib card. It exists when the card is not fitted,
        /// but is then not on the bus and not clocked.
        /// </summary>
        public YM3812 AdLibChip => _adLibCard.Chip;

        /// <summary>
        /// The first NE2000 network card. It exists when the card list has no NE2000, but is then in no
        /// slot.
        /// </summary>
        public Ne2000Card Ne2000 => _ne2000;

        /// <summary>
        /// Releases what the machine holds outside the emulation: each serial modem's TCP port and
        /// calls.
        /// </summary>
        /// <remarks>
        /// Called by the host when the machine is detached (the session's default shutdown). Safe
        /// from any thread: the serial lines stay as they are, only their telephone lines close.
        /// </remarks>
        public void Dispose()
        {
            for (int i = 0; i < _serialLines.Length; i++)
            {
                _serialLines[i]?.ClosePhoneLine();
            }
        }

        /// <summary>
        /// Gets the per-slot ROM overrides the machine's settings name (<c>--rom:SLOT=PATH</c>),
        /// for the system BIOS and for the cards' ROMs.
        /// </summary>
        protected Dictionary<string, string> RomOverrides => _romOverrides;

        /// <summary>
        /// Gets or sets the serial port the mouse setting put the mouse on (0 = COM1, 1 = COM2), or
        /// -1 for none. The port's own setting is kept and comes back when the mouse leaves it.
        /// </summary>
        protected int MousePort
        {
            get => _mousePort;
            set => _mousePort = value;
        }


        #region IIsaBoard

        /// <inheritdoc/>
        ISystemBus IIsaBoard.Bus => Bus;

        /// <inheritdoc/>
        void IIsaBoard.SetIrqLine(int line, bool level) => DriveSlotIrqLine(line, level);

        /// <inheritdoc/>
        void IIsaBoard.AttachDma(int channel, IDmaPeripheral device) => AttachSlotDma(channel, device);

        /// <inheritdoc/>
        void IIsaBoard.DetachDma(int channel) => DetachSlotDma(channel);

        /// <inheritdoc/>
        void IIsaBoard.SetDmaRequest(int channel, bool level) => SetSlotDmaRequest(channel, level);

        /// <inheritdoc/>
        void IIsaBoard.RegisterClock(ISchedulableDevice device, double hz, string name) => RegisterDeviceByFrequency(device, hz, name);

        /// <inheritdoc/>
        void IIsaBoard.UnregisterClock(ISchedulableDevice device) => DeviceScheduler?.UnregisterDevice(device);

        /// <inheritdoc/>
        void IIsaBoard.AddSound(ISoundChip chip) => AddSlotSound(chip);

        /// <inheritdoc/>
        void IIsaBoard.RemoveSound(ISoundChip chip) => RemoveSlotSound(chip);

        /// <inheritdoc/>
        long IIsaBoard.Nanoseconds() => MachineNanoseconds();

        /// <inheritdoc/>
        void IIsaBoard.AttachMemory(IMemoryDevice device) => AttachSlotMemory(device);

        /// <inheritdoc/>
        void IIsaBoard.DetachMemory(IMemoryDevice device) => DetachSlotMemory(device);

        /// <inheritdoc/>
        void IIsaBoard.InstallOptionRom(uint address, byte[] image, string name) => InstallSlotOptionRom(address, image, name);

        /// <inheritdoc/>
        void IIsaBoard.RemoveOptionRom(uint address) => RemoveSlotOptionRom(address);

        #endregion

        /// <summary>
        /// Gets the phone book the machine's modems look a dialled number up in (the
        /// <c>modem-phonebook</c> setting).
        /// </summary>
        public ModemPhoneBook ModemPhoneBook => CharacterDevices.ModemPhoneBook;

        /// <summary>
        /// Puts the <c>modem-phonebook</c> entries of the machine's arguments in its phone book
        /// (<see cref="ModemPhoneBookOptions.Apply"/>); called from the machine's ConfigureFromArgs.
        /// </summary>
        /// <param name="args">The machine's arguments.</param>
        /// <exception cref="ArgumentException">An entry cannot be read.</exception>
        protected void ApplyModemPhoneBook(string[] args)
        {
            ModemPhoneBookOptions.Apply(CharacterDevices.ModemPhoneBook, args);
        }

        /// <summary>
        /// Puts a request for a connection on serial line index (a ttyN setting): kept as what the
        /// line asked for, and connected now unless the mouse holds the line.
        /// </summary>
        /// <param name="index">
        /// The serial line, 0 for tty0.
        /// </param>
        /// <param name="text">
        /// The connection, already checked by the caller.
        /// </param>
        protected void RequestSerialConnection(int index, string text)
        {
            _ttyRequested[index] = text;
            if (index != _mousePort)
            {
                SetSerialConnection(index, text);
            }
        }

        /// <summary>
        /// Gets the connection serial line index asked for (its ttyN setting), even while the mouse
        /// holds the line.
        /// </summary>
        /// <param name="index">
        /// The serial line, 0 for tty0.
        /// </param>
        /// <returns>
        /// The connection, as the setting writes it.
        /// </returns>
        protected string RequestedSerialConnection(int index) => _ttyRequested[index];

        /// <summary>
        /// Takes a new ne2000-mac setting: checked first, so a bad address changes nothing; when it
        /// differs from the one in use, every NE2000 in a slot gets its address again.
        /// </summary>
        /// <param name="text">
        /// <c>default</c>, or <c>custom:</c> and six bytes of two hex digits joined by colons.
        /// </param>
        /// <returns>
        /// True when the setting changed.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when the text is not an ne2000-mac value.
        /// </exception>
        protected bool SetNe2000Mac(string text)
        {
            // Read first, so a bad address changes nothing.
            ParseNe2000Mac(text);
            if (string.Equals(text, _ne2000Mac, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            _ne2000Mac = text;
            AssignNe2000StationAddresses();
            return true;
        }

        /// <summary>
        /// Keeps the NE2000 station addresses in the machine's home folder the way the CMOS is
        /// kept, so every run of this model has the same ones; the cards fitted by then get them
        /// once they are read back. Called by the machine before it loads its non-volatile memory.
        /// </summary>
        protected void RegisterCardNonVolatileMemory()
        {
            _ne2000Addresses.Loaded += AssignNe2000StationAddresses;
            RegisterNonVolatileMemory(_ne2000Addresses);
        }

        /// <summary>
        /// Drives a slot interrupt line into the board's interrupt controllers.
        /// </summary>
        /// <param name="line">
        /// The line, named by its pin on the slot.
        /// </param>
        /// <param name="level">
        /// True while a card drives it.
        /// </param>
        protected abstract void DriveSlotIrqLine(int line, bool level);

        /// <summary>
        /// Connects a card's DMA side to a channel of the board's DMA controller.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="device">
        /// The card's DMA side.
        /// </param>
        protected abstract void AttachSlotDma(int channel, IDmaPeripheral device);

        /// <summary>
        /// Disconnects a card from a DMA channel.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        protected abstract void DetachSlotDma(int channel);

        /// <summary>
        /// Drives a slot's DMA request line.
        /// </summary>
        /// <param name="channel">
        /// The channel.
        /// </param>
        /// <param name="level">
        /// True while the card requests.
        /// </param>
        protected abstract void SetSlotDmaRequest(int channel, bool level);

        /// <summary>
        /// Adds a card's sound chip to the machine's mixer.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        protected abstract void AddSlotSound(ISoundChip chip);

        /// <summary>
        /// Takes a card's sound chip out of the machine's mixer.
        /// </summary>
        /// <param name="chip">
        /// The chip.
        /// </param>
        protected abstract void RemoveSlotSound(ISoundChip chip);

        /// <summary>
        /// Puts a card's memory window where the board's memory cycles reach it: here, on the
        /// system bus (a board without a chipset). A board whose chipset passes memory cycles to
        /// the ISA bus overrides this.
        /// </summary>
        /// <param name="device">
        /// The card's memory.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="device"/> is null.
        /// </exception>
        protected virtual void AttachSlotMemory(IMemoryDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            _systemBus.AttachMemoryDevice(device);
        }

        /// <summary>
        /// Takes a card's memory window away from the system bus (a board without a chipset).
        /// </summary>
        /// <param name="device">
        /// The card's memory.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="device"/> is null.
        /// </exception>
        protected virtual void DetachSlotMemory(IMemoryDevice device)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            _systemBus.DetachDevice(device.Name);
        }

        /// <summary>
        /// Puts a card's option ROM at its address: here, read-only memory on the system bus (a
        /// board without a chipset).
        /// </summary>
        /// <param name="address">
        /// The first address.
        /// </param>
        /// <param name="image">
        /// The ROM image.
        /// </param>
        /// <param name="name">
        /// The ROM's name on the bus.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="image"/> is null.
        /// </exception>
        protected virtual void InstallSlotOptionRom(uint address, byte[] image, string name)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            uint end = (uint)(address + image.Length - 1);
            _systemBus.InstallFastMemory(address, end, image, isReadOnly: true, name: name);
        }

        /// <summary>
        /// Takes a card's option ROM away from the system bus (a board without a chipset).
        /// </summary>
        /// <param name="address">
        /// The ROM's first address.
        /// </param>
        protected virtual void RemoveSlotOptionRom(uint address)
        {
            _systemBus.RemoveFastMemory(address);
        }

        /// <summary>
        /// Install the two serial ports of the IBM Personal Computer AT Serial/Parallel Adapter:
        /// the real NS16450 chip at COM1 (0x3F8, interrupt level 4) and COM2 (0x2F8, interrupt
        /// level 3) - IBM PC AT Technical Reference, "Serial/Parallel Adapter", pages 1-2 ("X can
        /// be either a 3 for communications port 1 (interrupt level 4) or a 2 for communications
        /// port 2 (interrupt level 3)").
        /// </summary>
        /// <remarks>
        /// <para>A UART must answer here: without one the ports float to 0xFF, so the BIOS's
        /// detection probe (write the LCR, read it back) fails AND its INT 14h serial-init never
        /// sees the transmitter go ready - it then falls into a timer-tick settle wait that, when
        /// reached with interrupts disabled (a SysVue dispatcher quirk during AUX init), hangs the
        /// DOS boot. The chip reports its transmitter empty (LSR bits 5 and 6) after reset.</para>
        /// <para>Interrupts: the chip's INTRPT output reaches the bus only while its -OUT 2 pin is
        /// active, that is MCR bit 3 set ("Pin 31 controls interrupts to the system", same
        /// manual, page 5). This replaces a placeholder that latched the registers, answered IIR
        /// "no interrupt" and never raised one: QNX 4 finds a serial port's interrupt by
        /// enabling the transmitter-empty interrupt with OUT 2 set and looking for the request
        /// in the interrupt controller, so it found none on either port, warned "Unable to
        /// Auto-detect COM Port Interrupt" for COM1 and then for COM2, and kept waiting at the
        /// second warning.</para>
        /// <para>Each port's line (<see cref="PcSerialLine"/>) runs to its console, tty0 to tty3, which
        /// the host shows as a terminal tab and connects to a telnet session or a modem as the
        /// port's setting says. Only the ports of cards in slots are fitted: the others answer
        /// nothing (their ports float to 0xFF, as with no adapter there) and never interrupt.</para>
        /// <para>COM3 shares interrupt level 4 with COM1, and COM4 level 3 with COM2. The adapter
        /// drives its interrupt line only while OUT 2 is set (a tri-state driver), so two adapters
        /// can share a line as long as only one of them enables it; the line here is active when
        /// any fitted port on it drives it.</para>
        /// <para>Since 2026-11-15 each port is an ISA card (<see cref="PcSerialCard"/>): the
        /// interrupt gating above lives on the card, the sharing of a line on the ISA bus
        /// (<see cref="IsaBus"/>). This builds the cards; the card list puts them in slots once the
        /// scheduler exists (the machine's default card list, <see cref="DefaultCardLines"/>).</para>
        /// </remarks>
        protected void InstallSerialPorts()
        {
            for (int i = 0; i < MaxSerialCards; i++)
            {
                // tty0 is the machine setting's name; the person at the machine knows the port
                // as COM1 (DOS) or /dev/tty1a (Xenix), so its terminal tab is titled COM1. A card
                // the card list fits gets the title of its COM setting as it goes in.
                MachineConsole console = new MachineConsole("tty" + i, ConsoleKind.Serial);
                console.DisplayName = "COM" + (i % MaxSerialPorts + 1);
                _serialCards[i] = new PcSerialCard(console, SerialPortBases[i % MaxSerialPorts]);
                _serialLines[i] = _serialCards[i].Line;
                _uarts[i] = _serialCards[i].Uart;
                _serialCards[i].Line.SetConnected(true, carrier: true);
            }
            _fittedConsoles = FittedConsoles();
        }

        // The consoles of the fitted ports, tty0 first, then the fitted FourPorts' lines.
        private IMachineConsole[] FittedConsoles()
        {
            int count = 0;
            for (int i = 0; i < MaxSerialLines; i++)
            {
                if (SerialLineFitted(i)) count++;
            }
            IMachineConsole[] consoles = new IMachineConsole[count];
            int next = 0;
            for (int i = 0; i < MaxSerialLines; i++)
            {
                if (SerialLineFitted(i))
                {
                    consoles[next++] = _serialLines[i]!.Console;
                }
            }
            return consoles;
        }

        // Whether serial line index is on a card that is in a slot: serial card index for lines
        // 0 to 7, else the FourPort the line belongs to (which may not be built yet).
        private bool SerialLineFitted(int index)
        {
            if (index < MaxSerialCards)
            {
                return _serialCards[index].Fitted;
            }
            AstFourPortCard? card = _fourPortCards[(index - MaxSerialCards) / AstFourPortCard.ChannelCount];
            return card != null && card.Fitted;
        }

        // A settings array with every port set to a terminal.
        private static string[] NewTerminalSettings(int count)
        {
            string[] settings = new string[count];
            for (int i = 0; i < count; i++)
            {
                settings[i] = SerialConnectionSetting.Terminal;
            }
            return settings;
        }

        // Reads the fitted serial cards again: their count, and the console list the framework
        // shows (MachineBase.RefreshConsolePorts).
        private void RefreshSerialConsoles()
        {
            _fittedConsoles = FittedConsoles();
            _serialPortCount = _fittedConsoles.Length;
            RefreshConsolePorts();
        }

        /// <summary>
        /// Connects serial port index as its ttyN setting says: the line's modem inputs follow what
        /// is on the other end, a mouse or a modem goes onto the line itself, and the host is asked
        /// for the transport (telnet server or client) through the character-device manager.
        /// </summary>
        /// <param name="index">
        /// The serial line, 0 for tty0.
        /// </param>
        /// <param name="text">
        /// The connection, as a ttyN setting writes it.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when the text is not a connection, or the modem cannot listen on its TCP port.
        /// </exception>
        protected void SetSerialConnection(int index, string text)
        {
            if (!SerialConnectionSetting.TryParse(text, out SerialConnectionSetting? setting, out string? error) || setting == null)
            {
                throw new ArgumentException("tty" + index + ": " + error, "args");
            }
            PcSerialLine line = SerialLine(index);

            // The same modem setting again keeps the modem and its call: the configuration window
            // applies every setting when one changes.
            bool sameModem = setting.IsModem && line.Modem != null && _serialSettings[index] == setting.Text;
            if (!sameModem)
            {
                // The old telephone line closes first, so a new one may listen on the same port.
                line.AttachModem(null);
                if (_ispSerialLine == index)
                {
                    // This line's modem was calling the ISP; it is gone with the modem.
                    Ethernet.SetDialUpService(null);
                    _ispSerialLine = -1;
                }
                IModemPhoneLine? phoneLine = null;
                if (setting.IsIsp)
                {
                    // The emulated ISP (Nuget/TODO.md item 18), registered by the host; it is
                    // polled once a frame with the machine's network.
                    if (_ispSerialLine >= 0)
                    {
                        throw new ArgumentException("tty" + index + ": tty" + _ispSerialLine + " already has the modem to the emulated ISP; one line at a time can.", "args");
                    }
                    if (!DialUpServices.TryCreate(setting.IspLoginPrompt, out IDialUpService? isp) || isp == null)
                    {
                        throw new ArgumentException("tty" + index + ": the emulated ISP is not available in this program.", "args");
                    }
                    Ethernet.SetDialUpService(isp);
                    _ispSerialLine = index;
                    phoneLine = new IspPhoneLine(isp);
                }
                else if (setting.IsModem)
                {
                    try
                    {
                        phoneLine = new TcpPhoneLine(setting.ModemPort, CharacterDevices.ModemPhoneBook);
                    }
                    catch (System.Net.Sockets.SocketException ex)
                    {
                        throw new ArgumentException("tty" + index + ": the modem cannot take calls on TCP port " + setting.ModemPort + ": " + ex.Message, "args", ex);
                    }
                }
                _serialSettings[index] = setting.Text;
                // A shared port keeps its client's carrier when the settings are applied again
                // (the configuration window applies every setting when one changes).
                bool clientOn = setting.IsShared && CharacterDevices.IsBusy("tty" + index);
                line.SetConnected(setting.Connected || clientOn, setting.Carrier || clientOn);
                line.AttachMouse(setting.IsMouse);
                line.AttachModem(phoneLine);
                bool hadPrinter = line.PrinterAttached;
                line.AttachPrinter(setting.IsPrinter);
                if (hadPrinter != setting.IsPrinter)
                {
                    RaiseSerialPrintersChanged();
                }
            }
            CharacterDevices.SetConnection("tty" + index, setting.TransportSpec);
        }

        // A transport was attached to a device: a client of the shared serial server picked a
        // shared port, so the line has a terminal on it with carrier, as for "terminal".
        private void OnSerialTransportAttached(IMachineConsole device, IConsoleTransport transport)
        {
            int index = SharedSerialIndex(device.Name);
            if (index < 0) return;
            _serialLines[index]!.SetConnected(true, true);
        }

        // A transport was detached: when nothing is left on a shared port, its client has gone
        // and the guest sees DSR, CTS and carrier drop.
        private void OnSerialTransportDetached(IMachineConsole device, IConsoleTransport transport)
        {
            int index = SharedSerialIndex(device.Name);
            if (index < 0) return;
            bool stillOn = CharacterDevices.IsBusy(device.Name);
            _serialLines[index]!.SetConnected(stillOn, stillOn);
        }

        // The line index of a device name "ttyN" whose port is set to "shared" and built, else -1.
        private int SharedSerialIndex(string deviceName)
        {
            if (deviceName == null || deviceName.Length < 4 || !deviceName.StartsWith("tty", StringComparison.OrdinalIgnoreCase)) return -1;
            if (!int.TryParse(deviceName.AsSpan(3), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index)) return -1;
            if (index < 0 || index >= MaxSerialLines || _serialLines[index] == null) return -1;
            return string.Equals(_serialSettings[index], SerialConnectionSetting.Shared, StringComparison.Ordinal) ? index : -1;
        }

        // Reads an ne2000-mac value: "default" (null: the machine's own table of addresses), or
        // "custom:" and six bytes of two hex digits joined by colons.
        private static byte[]? ParseNe2000Mac(string text)
        {
            string value = text.Trim();
            if (string.Equals(value, Ne2000DefaultMacChoice, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (value.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring("custom:".Length);
            }
            else
            {
                throw new ArgumentException("ne2000-mac must be default or custom:XX:XX:XX:XX:XX:XX, not '" + text + "'.", "args");
            }
            string[] parts = value.Split(':');
            if (parts.Length != 6)
            {
                throw new ArgumentException("ne2000-mac needs six bytes, not '" + text + "'.", "args");
            }
            byte[] mac = new byte[6];
            for (int i = 0; i < 6; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0 || part.Length > 2
                    || !byte.TryParse(part, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out mac[i]))
                {
                    throw new ArgumentException("ne2000-mac byte " + (i + 1) + " must be two hex digits, not '" + part + "'.", "args");
                }
            }
            if ((mac[0] & 0x01) != 0)
            {
                throw new ArgumentException("ne2000-mac " + text + " is a multicast address (bit 0 of the first byte set); a station needs an individual address.", "args");
            }
            return mac;
        }
    }
}
