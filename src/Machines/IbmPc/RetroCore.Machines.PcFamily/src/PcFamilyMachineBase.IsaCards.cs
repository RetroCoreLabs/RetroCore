//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.Machines.Base.Network;
using RetroCore.Buses.Isa;
using RetroCore.Buses.Isa.GamePort;
using RetroCore.Chips.Creative;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PcFamily
{
    /// <summary>
    /// The card list of a PC-family machine (ISA design, phase 2): which card is in which slot,
    /// with which jumpers, and what each card's serial ports are connected to.
    /// </summary>
    /// <remarks>
    /// <para><b>Where the list comes from.</b> A new machine fits the cards its default list
    /// names (<see cref="DefaultCardLines"/>). A host then sends the saved list as the machine's own
    /// arguments (<c>--isaN=...</c>, see <see cref="IsaCardSetup"/>). The slots are the only place
    /// that says which cards are fitted (Ronny's decision of 2026-11-18): a machine whose older
    /// settings put cards in or out (the PC/AT's <c>serial-ports</c>, <c>adlib</c>, <c>ne2000</c>,
    /// <c>ne2000-io</c>, <c>ne2000-irq</c>) declares them no more. A host turns old saved values of
    /// them, and of <c>tty0</c> to <c>tty3</c>, into cards once (<see cref="IsaCardSetup.TakeOldSettings"/>,
    /// <see cref="ApplyOldSettings"/>), and an old .ini line that still names them becomes a change
    /// to the card list; what does not fit is left out with a problem naming it.</para>
    /// <para><b>Which card object a slot gets.</b> The machine builds eight serial cards (one per
    /// slot) and NE2000s as they are needed. A serial card set to COMn takes serial card n-1 (the
    /// one the ttyN-1 setting and console belong to) when it is free, so COM1 is still tty0 when
    /// it is in another slot; a second card on the same COM setting takes one of cards 4 to 7.
    /// AST FourPort cards are built as the list asks for them, up to one per slot; FourPort k's
    /// four ports are serial lines 8 + 4k to 11 + 4k, with the consoles of those numbers.
    /// A card the list keeps (same card, same jumpers) stays in its slot untouched.</para>
    /// <para><b>What it will not do.</b> A 16-bit card in an 8-bit slot, and a card whose jumper
    /// asks for a line its connector does not carry, are left out with a problem in plain words
    /// (<see cref="CardSetupProblems"/>, and the log): the card list is never refused, but a
    /// 16-bit card in an 8-bit slot is not emulated.</para>
    /// <para><b>Card ROMs.</b> A card that declares ROMs (<see cref="IsaCardRomAttribute"/>, such as
    /// the Sound Blaster 2.0's DSP program) gets them from <see cref="RomManager.ResolveSlot"/>
    /// under the name card id, a dot and slot name (<c>sb20.dsp</c>): first a
    /// <c>--rom:sb20.dsp=PATH</c> argument or a line in <c>roms.override.json</c>, then this
    /// machine's ROMs folder, then the ROM folder shared by every PC model
    /// (<see cref="IsaCardRoms.SharedFolderName"/> in the machines folder), each with every folder
    /// under it. When a required ROM is not found the slot is left empty, and a problem says in
    /// plain words which file is missing, where it was looked for and how to make it.</para>
    /// <para><b>Sound Blaster and AdLib.</b> Both have a YM3812 that answers at ports 388h-389h.
    /// Two chips on the same ports are not emulated, so while one of them is in a slot the other
    /// is left out with a problem, and the older adlib setting is left out (with a problem) while a
    /// Sound Blaster is in the list. The AdLib card is built once (<see cref="AdLibCard"/>), as
    /// only one can be fitted; the PC/AT's older adlib setting puts it in the highest free slot.</para>
    /// <para><b>Parallel printer adapters.</b> Built as the list asks for them, each with its own
    /// printer; the printers of the fitted cards are the machine's printers
    /// (<see cref="Printers"/>). One is in slot 3 of the PC/AT's default card set.</para>
    /// <para><b>Game ports.</b> The IBM Game Control Adapter (<see cref="GameControlAdapterCard"/>,
    /// card gameport) and the Sound Blaster with its jumper JP1 on (<see cref="SoundBlaster20"/>)
    /// carry the PC game port (<see cref="PcGamePort"/>), each measuring its one-shots on the
    /// machine's time, which goes on over a machine reset. Every fitted game port gets the host's
    /// game controllers: controller port joystickA is joystick A, joystickB is joystick B. No game
    /// port is in the PC/AT's default card set.</para>
    /// <para><b>Cards built around the board's chips</b> (<see cref="AddBoardCard"/>): the AdLib
    /// card, and whatever cards the machine adds (the PC/AT's disk adapter, second IDE channel and
    /// video card), are built once, so only one of each can be fitted; the card list fits that
    /// object and leaves a second one out with the machine's own words.</para>
    /// </remarks>
    public abstract partial class PcFamilyMachineBase : RetroCore.Abstractions.Chips.IAudioPortsMachine
    {
        /// <summary>
        /// The card id of the single-port serial card (<see cref="PcSerialCard"/>).
        /// </summary>
        protected const string SerialCardId = "serial";

        // The cards a PC-family machine can build: every card of the shared card package and the
        // Sound Blaster. Found once and shared by every machine, since it is the same list for all
        // of them.
        private static IsaCardCatalogue? s_cardCatalogue;

        // NE2000s after the first (_ne2000), built when the card list asks for more than one.
        private readonly List<Ne2000Card> _extraNe2000s = new List<Ne2000Card>();

        // The NE1000s the card list has asked for, built when first asked; they share the
        // NE2000s' table of station addresses (NovellCardIndex).
        private readonly List<Ne1000Card> _ne1000s = new List<Ne1000Card>();

        // The AST FourPort cards, built when the card list (or a window planning one) first asks
        // for each; card k owns serial lines MaxSerialCards + 4k to MaxSerialCards + 4k + 3.
        private readonly AstFourPortCard?[] _fourPortCards = new AstFourPortCard?[MaxFourPortCards];

        // What the last card list could not fit, in plain words.
        private readonly List<string> _cardProblems = new List<string>();

        // The cards the machine builds around its own chips (AddBoardCard), with what is said when
        // the card list asks for a second one; the machine has one of each.
        private readonly List<IIsaCard> _boardCards = new List<IIsaCard>();
        private readonly List<string> _boardCardSecondProblems = new List<string>();

        // The Sound Blaster 2.0 cards, built as the card list asks for them.
        private readonly List<SoundBlaster20> _soundBlasters = new List<SoundBlaster20>();

        // The parallel printer adapters, built as the card list asks for them, each with its
        // printer (PcFamilyMachineBase.Printers.cs).
        private readonly List<ParallelPrinterAdapterCard> _parallelCards = new List<ParallelPrinterAdapterCard>();

        // The IBM Game Control Adapters, built as the card list asks for them. Every fitted one
        // gets the host's game controllers (OnGamePortJoystickChanged).
        private readonly List<GameControlAdapterCard> _gamePortCards = new List<GameControlAdapterCard>();

        // The game ports' joysticks A and B as controller ports (PcGamePort.JoystickPortA/B).
        private readonly ControllerPort _joystickA;
        private readonly ControllerPort _joystickB;

        // The machine time the scheduler had counted before its last reset, so that
        // MachineNanoseconds never goes backwards (the game port's one-shots are not reset).
        private long _nanosecondsBeforeSchedulerReset;

        /// <inheritdoc/>
        public IsaCardCatalogue CardCatalogue
        {
            get
            {
                IsaCardCatalogue? catalogue = s_cardCatalogue;
                if (catalogue == null)
                {
                    // Two machines built at once may both scan; the lists are the same.
                    catalogue = new IsaCardCatalogue();
                    catalogue.Scan(typeof(PcSerialCard).Assembly);
                    catalogue.Scan(typeof(SoundBlaster20).Assembly);
                    s_cardCatalogue = catalogue;
                }
                return catalogue;
            }
        }

        /// <summary>
        /// Gets an AST FourPort card the machine has built, fitted or not.
        /// </summary>
        /// <param name="index">
        /// The card's number, 0 for the first one built.
        /// </param>
        /// <returns>
        /// The card, or null when the machine has not built that many.
        /// </returns>
        public AstFourPortCard? FourPortCard(int index) => _fourPortCards[index];

        /// <summary>
        /// Gets a Sound Blaster 2.0 the machine has built, fitted or not.
        /// </summary>
        /// <param name="index">
        /// The card's number, 0 for the first one built.
        /// </param>
        /// <returns>
        /// The card, or null when the machine has not built that many.
        /// </returns>
        public SoundBlaster20? SoundBlasterCard(int index) => index >= 0 && index < _soundBlasters.Count ? _soundBlasters[index] : null;

        /// <inheritdoc/>
        /// <remarks>
        /// The MIDI ports of the Sound Blaster cards in a slot now, in the order they were built.
        /// </remarks>
        public IReadOnlyList<RetroCore.Abstractions.Chips.IMidiPort> MidiPorts
        {
            get
            {
                List<RetroCore.Abstractions.Chips.IMidiPort> ports = new List<RetroCore.Abstractions.Chips.IMidiPort>(_soundBlasters.Count);
                for (int i = 0; i < _soundBlasters.Count; i++)
                {
                    if (_soundBlasters[i].Fitted) ports.Add(_soundBlasters[i]);
                }
                return ports;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The microphone inputs of the Sound Blaster cards in a slot now, in the order they were
        /// built.
        /// </remarks>
        public IReadOnlyList<RetroCore.Abstractions.Chips.IAudioInputPort> AudioInputPorts
        {
            get
            {
                List<RetroCore.Abstractions.Chips.IAudioInputPort> ports = new List<RetroCore.Abstractions.Chips.IAudioInputPort>(_soundBlasters.Count);
                for (int i = 0; i < _soundBlasters.Count; i++)
                {
                    if (_soundBlasters[i].Fitted) ports.Add(_soundBlasters[i]);
                }
                return ports;
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// None here: a machine that had settings the card list replaced names them.
        /// </remarks>
        public virtual IReadOnlyList<string> OptionsCoveredByCards => Array.Empty<string>();

        /// <inheritdoc/>
        /// <remarks>
        /// <c>tty0</c>: its choices and fields are <see cref="SerialConnectionSetting"/>'s, the
        /// same for every serial port of every card.
        /// </remarks>
        public string SerialConnectionOptionName => "tty0";

        /// <inheritdoc/>
        public string DefaultSerialConnection => SerialConnectionSetting.Terminal;

        /// <inheritdoc/>
        /// <remarks>
        /// The cards <see cref="DefaultCardLines"/> names, every other slot empty.
        /// </remarks>
        /// <exception cref="InvalidOperationException">
        /// Thrown when a line of <see cref="DefaultCardLines"/> does not read (a mistake in that
        /// list).
        /// </exception>
        public IsaCardSetup DefaultCardSetup()
        {
            IsaCardSetup setup = IsaCardSetup.ForBus(_isa);
            string[] lines = DefaultCardLines;
            for (int i = 0; i < lines.Length; i++)
            {
                if (!setup.TryApplyArg(lines[i], CardCatalogue, out string error))
                {
                    throw new InvalidOperationException(GetType().Name + " default card list: " + error);
                }
            }
            return setup;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Each serial port of a card (a serial card's one, a FourPort's four) carries what its
        /// ttyN setting asked for (not what a mouse on the port has taken over; the mouse is a
        /// setting of its own).
        /// </remarks>
        public IsaCardSetup CurrentCardSetup()
        {
            IsaCardSetup setup = IsaCardSetup.ForBus(_isa);
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                IIsaCard? card = _isa.CardIn(slot);
                IsaJumperSettings? settings = _isa.SettingsIn(slot);
                IsaCardAttribute? identity = card == null ? null : IsaBus.GetCardAttribute(card.GetType());
                if (card == null || settings == null || identity == null)
                {
                    continue;
                }
                setup.SetCard(slot, identity.Id);
                for (int j = 0; j < settings.Count; j++)
                {
                    IsaJumperAttribute jumper = settings.Jumper(j);
                    if (!settings.IsDefault(jumper.Name))
                    {
                        setup.SetJumper(slot, jumper.Name, settings.Get(jumper.Name));
                    }
                }
                CardNetworkSettings? network = card is NovellEthernetCard ethernet ? Ethernet.Register(ethernet.Controller).OwnSettings : null;
                if (network != null)
                {
                    setup.SetNetworkSetting(slot, HostNetworkOptions.Net, network.Net);
                    setup.SetNetworkSetting(slot, HostNetworkOptions.NetDevice, network.Device);
                    setup.SetNetworkSetting(slot, HostNetworkOptions.NetForward, network.Forwards);
                }
                int portCount = card.GetSerialPorts(settings).Count;
                for (int port = 1; port <= portCount; port++)
                {
                    int line = SerialLineIndex(card, port);
                    if (line >= 0 && !string.Equals(_ttyRequested[line], SerialConnectionSetting.Terminal, StringComparison.OrdinalIgnoreCase))
                    {
                        setup.SetPortConnection(slot, port, _ttyRequested[line]);
                    }
                }
            }
            return setup;
        }

        /// <inheritdoc/>
        public IIsaCard? GetCardForPlanning(string cardId)
        {
            if (string.Equals(cardId, "serial", StringComparison.OrdinalIgnoreCase))
            {
                return _serialCards[0];
            }
            if (string.Equals(cardId, "ne2000", StringComparison.OrdinalIgnoreCase))
            {
                return _ne2000;
            }
            if (string.Equals(cardId, Ne1000Card.ControllerName, StringComparison.OrdinalIgnoreCase))
            {
                if (_ne1000s.Count == 0)
                {
                    _ne1000s.Add(new Ne1000Card(Ethernet, _ne2000Addresses.Get(0)));
                }
                return _ne1000s[0];
            }
            if (string.Equals(cardId, "fourport", StringComparison.OrdinalIgnoreCase))
            {
                return _fourPortCards[0] ?? BuildFourPortCard(0);
            }
            if (string.Equals(cardId, SoundBlaster20.CardId, StringComparison.OrdinalIgnoreCase))
            {
                // For its resources only: a card that is not fitted needs no DSP program.
                return _soundBlasters.Count > 0 ? _soundBlasters[0] : new SoundBlaster20();
            }
            if (string.Equals(cardId, ParallelPrinterAdapterCard.CardId, StringComparison.OrdinalIgnoreCase))
            {
                return _parallelCards.Count > 0 ? _parallelCards[0] : BuildParallelCard();
            }
            if (string.Equals(cardId, GameControlAdapterCard.CardId, StringComparison.OrdinalIgnoreCase))
            {
                return _gamePortCards.Count > 0 ? _gamePortCards[0] : BuildGamePortCard();
            }
            // The cards built once around the board's chips (the AdLib card here, and the cards a
            // machine adds with AddBoardCard).
            return FindBoardCard(cardId);
        }

        /// <inheritdoc/>
        public IReadOnlyList<string> CardSetupProblems() => _cardProblems.ToArray();

        /// <inheritdoc/>
        /// <remarks>
        /// For an NE2000: the station address it has, or will have once the list is fitted. The
        /// NE2000s and NE1000s get their addresses in slot order (see <see cref="Ne2000StationAddresses"/>),
        /// counting only the ones that fit their slot, as the machine fits only those.
        /// For an AdLib card or a Sound Blaster with another of the two in a lower slot of the list:
        /// that the machine leaves this slot empty, as two FM chips at 388h-389h are not emulated.
        /// For any card that declares ROMs (<see cref="IsaCardRomAttribute"/>): for each ROM,
        /// whether it was found and where, or, when it is missing, the file name, where it was
        /// looked for and the command that makes it. The search is the one the machine uses when
        /// it fits the card (<see cref="ResolveCardRoms"/>).
        /// </remarks>
        public string CardDetails(IsaCardSetup setup, int slot)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (setup.IsEmpty(slot))
            {
                return string.Empty;
            }
            string boardDetails = BoardCardDetails(setup.CardIn(slot));
            if (boardDetails.Length > 0)
            {
                return boardDetails;
            }
            if (!IsNovellCard(setup.CardIn(slot)))
            {
                IsaCardInfo? romCard = CardCatalogue.Find(setup.CardIn(slot));
                string romText = romCard == null ? string.Empty : CardRomDetails(romCard);
                string fmText = FmChipClashDetails(setup, slot);
                if (fmText.Length == 0)
                {
                    return romText;
                }
                return romText.Length == 0 ? fmText : fmText + Environment.NewLine + romText;
            }
            IsaCardCatalogue catalogue = CardCatalogue;
            IsaCardInfo? info = catalogue.Find(setup.CardIn(slot));
            if (info == null || !info.FitsSlot(setup.SlotWidth(slot)))
            {
                return string.Empty;
            }
            // NE2000s and NE1000s are counted together: they take their addresses from one table
            // in slot order (AssignNe2000StationAddresses).
            int index = 0;
            for (int s = 1; s < slot; s++)
            {
                if (setup.IsEmpty(s) || !IsNovellCard(setup.CardIn(s)))
                {
                    continue;
                }
                IsaCardInfo? other = catalogue.Find(setup.CardIn(s));
                if (other != null && other.FitsSlot(setup.SlotWidth(s)))
                {
                    index++;
                }
            }
            byte[]? custom = ParseNe2000Mac(_ne2000Mac);
            string address = Ne2000StationAddresses.Format(StationAddressFor(custom, index));
            if (custom == null)
            {
                return "Station address " + address + ": Novell's prefix 00:00:1B and three random bytes made once for this machine (the ne2000-mac setting sets your own).";
            }
            return index == 0
                ? "Station address " + address + ", set by the ne2000-mac setting."
                : "Station address " + address + ": the ne2000-mac address with " + index + " added to its last byte.";
        }

        // Whether the card id is a Novell network card (an NE2000 or an NE1000), which take their
        // station addresses from the machine's table.
        private static bool IsNovellCard(string cardId)
        {
            return string.Equals(cardId, Ne2000Card.ControllerName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(cardId, Ne1000Card.ControllerName, StringComparison.OrdinalIgnoreCase);
        }

        // Builds one more IBM Game Control Adapter, measured on the machine's time.
        private GameControlAdapterCard BuildGamePortCard()
        {
            GameControlAdapterCard card = new GameControlAdapterCard(MachineNanoseconds);
            _gamePortCards.Add(card);
            return card;
        }

        // The time of the game ports, in nanoseconds of emulated time from the CPU clock: the
        // scheduler's time, plus what it had counted before each power-on (ColdReset restarts the
        // scheduler at 0). Never goes backwards.
        private long MachineNanoseconds()
        {
            long now = DeviceScheduler?.CurrentTime.Nanoseconds ?? 0;
            return _nanosecondsBeforeSchedulerReset + now;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power-on is the only place where the scheduler's time starts at 0. The game ports have no
        /// reset, so their time goes on.
        /// </remarks>
        public override void ColdReset()
        {
            _nanosecondsBeforeSchedulerReset += DeviceScheduler?.CurrentTime.Nanoseconds ?? 0;
            ResetDeviceScheduler();
            base.ColdReset();
        }

        // The two joysticks of the game ports, as controller ports: listed only while a card with
        // a game port is in a slot (CollectControllerPorts), and each drives that joystick on
        // every fitted game port.
        private void OnGamePortJoystickChanged(ControllerPort port)
        {
            for (int i = 0; i < _gamePortCards.Count; i++)
            {
                if (_gamePortCards[i].Fitted)
                {
                    _gamePortCards[i].GamePort.SetJoystick(port.Index, port.State);
                }
            }
            for (int i = 0; i < _soundBlasters.Count; i++)
            {
                if (_soundBlasters[i].GamePortFitted)
                {
                    _soundBlasters[i].GamePort.SetJoystick(port.Index, port.State);
                }
            }
        }

        // True while a card with a game port is in a slot (a Game Control Adapter, or a Sound
        // Blaster with JP1 on).
        private bool AnyGamePortFitted()
        {
            for (int i = 0; i < _gamePortCards.Count; i++)
            {
                if (_gamePortCards[i].Fitted) return true;
            }
            for (int i = 0; i < _soundBlasters.Count; i++)
            {
                if (_soundBlasters[i].GamePortFitted) return true;
            }
            return false;
        }

        // After the cards changed: a game port just fitted takes what the two joysticks show now,
        // as a joystick plugged into it would.
        private void SyncGamePorts()
        {
            OnGamePortJoystickChanged(_joystickA);
            OnGamePortJoystickChanged(_joystickB);
        }

        /// <summary>
        /// Fits the default cards (<see cref="DefaultCardLines"/>); called once from the machine's
        /// constructor, after the scheduler exists.
        /// </summary>
        protected void ApplyDefaultCards()
        {
            ApplyCardSetup(DefaultCardSetup());
        }

        /// <summary>
        /// The tty0 to tty3 settings as port connections: port 1 of the serial card set to COM1 to
        /// COM4 gets the connection, where the list sets none for that port. With left given, a
        /// value that does not read, or one for a COM port no serial card in the list is set to,
        /// is named there; without it (the ttyN arguments of a ConfigureFromArgs call, which the
        /// machine has already taken) it is passed over.
        /// </summary>
        /// <param name="setup">
        /// The card list to give the connections to.
        /// </param>
        /// <param name="settings">
        /// The settings by name (<c>tty0</c> to <c>tty3</c>), or null for none.
        /// </param>
        /// <param name="catalogue">
        /// The machine's card catalogue.
        /// </param>
        /// <param name="left">
        /// Where what could not be used is named, or null to pass it over.
        /// </param>
        protected static void FillSerialConnections(IsaCardSetup setup, IReadOnlyDictionary<string, string>? settings, IsaCardCatalogue catalogue, List<string>? left)
        {
            if (settings == null)
            {
                return;
            }
            for (int line = 0; line < MaxSerialPorts; line++)
            {
                string name = "tty" + line;
                if (!settings.TryGetValue(name, out string? raw) || raw == null)
                {
                    continue;
                }
                string text = raw.Trim();
                if (!SerialConnectionSetting.TryParse(text, out _, out string? error))
                {
                    left?.Add("The older setting " + name + "=" + text + " was left out: " + error);
                    continue;
                }
                bool terminal = string.Equals(text, SerialConnectionSetting.Terminal, StringComparison.OrdinalIgnoreCase);
                string port = "COM" + (line + 1);
                int slot = setup.FindCard(SerialCardId, PcSerialCard.PortJumper, port, catalogue);
                if (slot == 0)
                {
                    if (!terminal)
                    {
                        left?.Add("The older setting " + name + "=" + text + " says what " + port + " is connected to, but no serial card in a slot is set to "
                            + port + ", so it was left out.");
                    }
                    continue;
                }
                if (terminal || setup.PortConnection(slot, 1) != null)
                {
                    continue;
                }
                setup.SetPortConnection(slot, 1, text);
            }
        }

        /// <summary>
        /// Reads the older card settings and the card list arguments on top of the cards fitted
        /// now and fits the result.
        /// </summary>
        /// <param name="cardArgs">
        /// The card list arguments (<c>--isa-list=</c>, <c>--isaN=</c>, <c>--isaN.portM=</c>).
        /// </param>
        /// <param name="oldCardSettings">
        /// The machine's older card settings from the same call, or null for none
        /// (<see cref="ApplyOldSettings"/>).
        /// </param>
        /// <param name="ttySettings">
        /// The ttyN settings from the same call, or null for none.
        /// </param>
        /// <returns>
        /// True when a card went in or out (the machine then resets).
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Thrown when an argument or a port setting does not read; nothing has changed then.
        /// </exception>
        protected bool ApplyCardArgs(List<string> cardArgs, IReadOnlyDictionary<string, string>? oldCardSettings, IReadOnlyDictionary<string, string>? ttySettings)
        {
            IsaCardSetup wanted = CurrentCardSetup();
            // A card move in the arguments starts from the cards fitted now: a card fitted last
            // must not take the settings of the first card the arguments take out (decision D5).
            wanted.ForgetMoves();
            IsaCardSetup before = wanted.Clone();
            // The older card settings of an old .ini line first, so the card list wins where both
            // say something; what they could not fit is reported with the card problems.
            List<string> oldLeft = oldCardSettings == null ? new List<string>() : ApplyOldSettings(wanted, oldCardSettings);
            for (int i = 0; i < cardArgs.Count; i++)
            {
                if (!wanted.TryApplyArg(cardArgs[i], CardCatalogue, out string error))
                {
                    throw new ArgumentException(error, "args");
                }
            }
            // The hard disk and floppy controllers were part of the board before card lists named
            // them: an older whole list gets them back, and a change that puts another card in
            // their slot moves them to a free one (IsaCardSetup.KeepCardsThatWereOnBoard). Arguments
            // with the current list version (--isa-list=4, written first in every list saved now)
            // are taken exactly as written, with any number of disk cards and video cards; a list
            // of version 2 gets back only the video card.
            List<string> left = wanted.ListVersion >= IsaCardSetup.CurrentListVersion
                ? new List<string>()
                : wanted.KeepCardsThatWereOnBoard(DefaultCardSetup(), NamesEverySlot(cardArgs) ? null : before, CardCatalogue);
            // The ttyN arguments of the same call give the serial cards just fitted their
            // connections (the machine took them for its lines already).
            FillSerialConnections(wanted, ttySettings, CardCatalogue, null);
            // Every port setting is checked before anything changes, so a bad one changes nothing.
            for (int slot = 1; slot <= wanted.SlotCount; slot++)
            {
                int[] ports = wanted.PortsSet(slot);
                for (int p = 0; p < ports.Length; p++)
                {
                    string text = wanted.PortConnection(slot, ports[p])!;
                    if (!SerialConnectionSetting.TryParse(text, out _, out string? portError))
                    {
                        throw new ArgumentException("isa" + slot + ".port" + ports[p] + ": " + portError, "args");
                    }
                }
            }
            // So is every network setting of a network card.
            for (int slot = 1; slot <= wanted.SlotCount; slot++)
            {
                CardNetworkSettings? network = NetworkSettingsIn(wanted, slot);
                if (network != null && !network.Check(out string networkError))
                {
                    throw new ArgumentException("isa" + slot + "." + networkError, "args");
                }
            }
            bool changed = ApplyCardSetup(wanted);
            for (int i = 0; i < oldLeft.Count; i++)
            {
                ReportCardProblem(oldLeft[i]);
            }
            for (int i = 0; i < left.Count; i++)
            {
                ReportCardProblem(left[i]);
            }
            return changed;
        }

        // True when the card arguments set every slot (--isaN=... for each N), as a saved list or
        // a line written by IsaCardSetup.ToIniLine does: a whole list rather than a change.
        private bool NamesEverySlot(List<string> cardArgs)
        {
            bool[] named = new bool[_isa.SlotCount];
            for (int i = 0; i < cardArgs.Count; i++)
            {
                string arg = cardArgs[i];
                const string Prefix = "--isa";
                if (!arg.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                int at = Prefix.Length;
                int slot = 0;
                while (at < arg.Length && arg[at] >= '0' && arg[at] <= '9' && slot < 1000)
                {
                    slot = slot * 10 + (arg[at] - '0');
                    at++;
                }
                // Only a card line (--isaN=...), not a port line (--isaN.portM=...).
                if (at < arg.Length && arg[at] == '=' && slot >= 1 && slot <= named.Length)
                {
                    named[slot - 1] = true;
                }
            }
            for (int s = 0; s < named.Length; s++)
            {
                if (!named[s])
                {
                    return false;
                }
            }
            return true;
        }

        // Says on a serial card's ports which slot they are in (IConsolePlace: the shared serial
        // server's port list shows it), or clears it when the card comes out.
        private static void SetSerialPlace(IIsaCard card, string place)
        {
            if (card is PcSerialCard serial)
            {
                serial.Line.Console.Place = place;
            }
            else if (card is AstFourPortCard fourPort)
            {
                for (int c = 0; c < AstFourPortCard.ChannelCount; c++)
                {
                    fourPort.Line(c).Console.Place = place;
                }
            }
        }

        // Makes the slots hold what the list says: a slot whose card and jumpers already match is
        // left alone, the others are emptied and then filled. What cannot be fitted is left out
        // and reported (CardSetupProblems and the log). Then each serial card's port gets its
        // connection. True when a card went in or out.
        private bool ApplyCardSetup(IsaCardSetup wanted)
        {
            _cardProblems.Clear();
            IsaCardCatalogue catalogue = CardCatalogue;
            bool changed = false;
            bool[] keep = new bool[_isa.SlotCount];

            // First take out every card that is not wanted as it is, so its card object is free
            // for the slots filled below.
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                IIsaCard? card = _isa.CardIn(slot);
                if (card == null)
                {
                    continue;
                }
                if (SlotMatches(slot, card, wanted, catalogue))
                {
                    keep[slot - 1] = true;
                    continue;
                }
                SetSerialPlace(card, string.Empty);
                _isa.Remove(slot);
                changed = true;
            }

            // Then fill the slots that need a card.
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                if (keep[slot - 1] || wanted.IsEmpty(slot))
                {
                    continue;
                }
                IsaCardInfo? info = catalogue.Find(wanted.CardIn(slot));
                if (info == null)
                {
                    ReportCardProblem("Slot " + slot + ": this machine cannot build a card called '" + wanted.CardIn(slot) + "', so the slot is left empty.");
                    continue;
                }
                string cardName = IsaCardSetup.CardName(info);
                if (!info.FitsSlot(_isa.SlotWidth(slot)))
                {
                    ReportCardProblem("Slot " + slot + " is an 8-bit slot and the " + cardName +
                        " is a 16-bit card. A 16-bit card in an 8-bit slot is not emulated, so the slot is left empty.");
                    continue;
                }
                IsaJumperSettings settings = wanted.SettingsIn(slot, catalogue)!;
                if (info.CardType == typeof(SoundBlaster20) || info.CardType == typeof(AdLibCard))
                {
                    int fmSlot = FmChipSlot();
                    if (fmSlot != 0)
                    {
                        ReportCardProblem("Slot " + slot + " (" + cardName + "): the " + IsaBus.GetCardAttribute(_isa.CardIn(fmSlot)!.GetType())!.Name + " in slot " + fmSlot
                            + " already has an FM chip answering at ports 388h-389h, and two chips on the same ports are not emulated"
                            + " (the Sound Blaster has the same FM chip as the AdLib card). The slot is left empty.");
                        continue;
                    }
                }
                int sameKindSlot = SlotWithSameKind(info);
                if (sameKindSlot != 0)
                {
                    ReportCardProblem("Slot " + slot + " (" + cardName + "): the " + IsaBus.GetCardAttribute(_isa.CardIn(sameKindSlot)!.GetType())!.Name
                        + " in slot " + sameKindSlot + " is also a " + info.Identity.OnlyOneKind + ", and the machine takes only one"
                        + " (both would answer at the same ports). The slot is left empty.");
                    continue;
                }
                IsaCardRoms roms = ResolveCardRoms(info, out string? romProblem);
                if (romProblem != null)
                {
                    ReportCardProblem("Slot " + slot + " (" + cardName + "): " + romProblem + " The slot is left empty.");
                    continue;
                }
                IIsaCard card;
                try
                {
                    card = TakeFreeCard(info, settings);
                }
                catch (InvalidOperationException ex)
                {
                    // A card the machine has only one of (the disk adapter, the second IDE
                    // channel, the AdLib) is in another slot already: said in plain words, the
                    // slot stays empty.
                    ReportCardProblem("Slot " + slot + " (" + cardName + "): " + ex.Message + " The slot is left empty.");
                    continue;
                }
                if (card is PcSerialCard serial)
                {
                    serial.Line.Console.DisplayName = "COM" + PcSerialCard.ComNumber(settings);
                }
                else if (card is AstFourPortCard fourPort)
                {
                    // A terminal tab is titled COM1/COM2 in compatible mode, else by its address.
                    for (int c = 0; c < AstFourPortCard.ChannelCount; c++)
                    {
                        string guest = AstFourPortCard.GuestName(settings, c);
                        fourPort.Line(c).Console.DisplayName = guest.StartsWith("COM", StringComparison.Ordinal) ? guest : "FourPort " + guest;
                    }
                }
                try
                {
                    _isa.Insert(slot, card, settings, roms);
                    SetSerialPlace(card, "ISA slot " + slot);
                    changed = true;
                }
                catch (InvalidOperationException ex)
                {
                    // The bus says why (an interrupt line the connector does not carry, a
                    // device name already on the bus); the slot stays empty and the user is told.
                    ReportCardProblem("Slot " + slot + " (" + cardName + "): " + ex.Message + " The slot is left empty.");
                }
            }

            if (changed)
            {
                RefreshSerialConsoles();
                AssignNe2000StationAddresses();
                RaisePrintersChanged();
                SyncGamePorts();
                ControllerPorts.Changed();
            }
            ApplyCardPortConnections(wanted);
            ApplyCardNetworks(wanted);
            return changed;
        }

        // Gives each network card in a slot its own network settings; a card with none follows the
        // machine's net, net-device and net-forward.
        private void ApplyCardNetworks(IsaCardSetup wanted)
        {
            List<EthernetConnection> cards = new List<EthernetConnection>();
            List<CardNetworkSettings?> settings = new List<CardNetworkSettings?>();
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                if (_isa.CardIn(slot) is NovellEthernetCard card)
                {
                    cards.Add(Ethernet.Register(card.Controller));
                    settings.Add(NetworkSettingsIn(wanted, slot));
                }
            }
            Ethernet.ApplyCardSettings(cards, settings);
        }

        // The network settings a card list gives the card in a slot, or null for none of its own.
        private static CardNetworkSettings? NetworkSettingsIn(IsaCardSetup setup, int slot)
        {
            return setup.IsEmpty(slot) || !setup.HasNetworkSettings(slot) ? null : new CardNetworkSettings(
                setup.NetworkSetting(slot, HostNetworkOptions.Net),
                setup.NetworkSetting(slot, HostNetworkOptions.NetDevice),
                setup.NetworkSetting(slot, HostNetworkOptions.NetForward));
        }

        // The slot of a fitted card of the kind a machine takes only one of that this card is
        // (IsaCardAttribute.OnlyOneKind), or 0 when there is none or the card is of no such kind.
        // A second card of the same type is not counted here: TakeFreeCard says why that one
        // stays out (the machine has one set of its chips).
        private int SlotWithSameKind(IsaCardInfo info)
        {
            string kind = info.Identity.OnlyOneKind;
            if (kind.Length == 0)
            {
                return 0;
            }
            for (int s = 1; s <= _isa.SlotCount; s++)
            {
                IIsaCard? other = _isa.CardIn(s);
                if (other == null || other.GetType() == info.CardType)
                {
                    continue;
                }
                IsaCardAttribute? identity = IsaBus.GetCardAttribute(other.GetType());
                if (identity != null && string.Equals(identity.OnlyOneKind, kind, StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
            return 0;
        }

        // True when the card in a slot is the card the list wants there, with the same jumpers.
        private bool SlotMatches(int slot, IIsaCard card, IsaCardSetup wanted, IsaCardCatalogue catalogue)
        {
            if (wanted.IsEmpty(slot))
            {
                return false;
            }
            IsaCardAttribute? identity = IsaBus.GetCardAttribute(card.GetType());
            if (identity == null || !string.Equals(identity.Id, wanted.CardIn(slot), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            IsaJumperSettings? want = wanted.SettingsIn(slot, catalogue);
            // The settings the bus fitted the card with (a copy).
            IsaJumperSettings? have = _isa.SettingsIn(slot);
            if (want == null || have == null || want.CardType != have.CardType)
            {
                return false;
            }
            for (int j = 0; j < want.Count; j++)
            {
                string name = want.Jumper(j).Name;
                if (!string.Equals(have.Get(name), want.Get(name), StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            return true;
        }

        // A free card object for a card type: for a serial card the one its COM setting belongs
        // to when that is free, else one of the cards past COM4, else any free one; for an
        // NE2000 the first free one, built when none is.
        private IIsaCard TakeFreeCard(IsaCardInfo info, IsaJumperSettings settings)
        {
            if (info.CardType == typeof(PcSerialCard))
            {
                int preferred = PcSerialCard.ComNumber(settings) - 1;
                if (!_serialCards[preferred].Fitted)
                {
                    return _serialCards[preferred];
                }
                for (int i = MaxSerialPorts; i < MaxSerialCards; i++)
                {
                    if (!_serialCards[i].Fitted) return _serialCards[i];
                }
                for (int i = 0; i < MaxSerialPorts; i++)
                {
                    if (!_serialCards[i].Fitted) return _serialCards[i];
                }
                // Eight cards for eight slots, and the slot being filled is empty: one is free.
                throw new InvalidOperationException("Every serial card is in a slot already.");
            }
            if (info.CardType == typeof(Ne2000Card))
            {
                if (!_ne2000.Fitted)
                {
                    return _ne2000;
                }
                for (int i = 0; i < _extraNe2000s.Count; i++)
                {
                    if (!_extraNe2000s[i].Fitted) return _extraNe2000s[i];
                }
                // Its station address is set once it is in its slot (AssignNe2000StationAddresses).
                Ne2000Card extra = new Ne2000Card(Ethernet, _ne2000Addresses.Get(_extraNe2000s.Count + 1));
                _extraNe2000s.Add(extra);
                return extra;
            }
            if (info.CardType == typeof(Ne1000Card))
            {
                for (int i = 0; i < _ne1000s.Count; i++)
                {
                    if (!_ne1000s[i].Fitted) return _ne1000s[i];
                }
                // Its station address is set once it is in its slot (AssignNe2000StationAddresses).
                Ne1000Card ne1000 = new Ne1000Card(Ethernet, _ne2000Addresses.Get(0));
                _ne1000s.Add(ne1000);
                return ne1000;
            }
            if (info.CardType == typeof(AstFourPortCard))
            {
                for (int i = 0; i < MaxFourPortCards; i++)
                {
                    AstFourPortCard? fourPort = _fourPortCards[i];
                    if (fourPort == null)
                    {
                        return BuildFourPortCard(i);
                    }
                    if (!fourPort.Fitted)
                    {
                        return fourPort;
                    }
                }
                // One card per slot, and the slot being filled is empty: one is free.
                throw new InvalidOperationException("Every AST FourPort is in a slot already.");
            }
            if (info.CardType == typeof(SoundBlaster20))
            {
                for (int i = 0; i < _soundBlasters.Count; i++)
                {
                    if (!_soundBlasters[i].Fitted) return _soundBlasters[i];
                }
                SoundBlaster20 soundBlaster = new SoundBlaster20();
                _soundBlasters.Add(soundBlaster);
                return soundBlaster;
            }
            if (info.CardType == typeof(ParallelPrinterAdapterCard))
            {
                for (int i = 0; i < _parallelCards.Count; i++)
                {
                    if (!_parallelCards[i].Fitted) return _parallelCards[i];
                }
                return BuildParallelCard();
            }
            if (info.CardType == typeof(GameControlAdapterCard))
            {
                for (int i = 0; i < _gamePortCards.Count; i++)
                {
                    if (!_gamePortCards[i].Fitted) return _gamePortCards[i];
                }
                return BuildGamePortCard();
            }
            // A card built once around the board's chips: free when it is in no slot.
            for (int i = 0; i < _boardCards.Count; i++)
            {
                if (_boardCards[i].GetType() == info.CardType)
                {
                    if (_isa.SlotOf(_boardCards[i]) == 0)
                    {
                        return _boardCards[i];
                    }
                    throw new InvalidOperationException(_boardCardSecondProblems[i]);
                }
            }
            throw new InvalidOperationException("This machine cannot build a " + IsaCardSetup.CardName(info) + ".");
        }

        // The station address of the NE2000 that is number index in slot order (0 for the one
        // in the lowest numbered slot). With ne2000-mac at default: the machine's own table,
        // Novell's prefix and random bytes, a different address for each card (Ronny's decision
        // of 2026-11-16). With a custom address: that address for the first card and, for the
        // others, the address with index added to its last byte; a real second card has a PROM
        // of its own, and which address it gets then is a choice of this emulation, not from any
        // document.
        private byte[] StationAddressFor(byte[]? custom, int index)
        {
            if (custom == null)
            {
                return _ne2000Addresses.Get(index);
            }
            byte[] address = (byte[])custom.Clone();
            address[5] = (byte)(address[5] + index);
            return address;
        }

        // Gives every NE2000 in a slot its station address, in slot order (StationAddressFor).
        // Called when the cards change, when ne2000-mac changes and once the machine's table of
        // addresses is read back from its home folder.
        private void AssignNe2000StationAddresses()
        {
            byte[]? custom = ParseNe2000Mac(_ne2000Mac);
            int index = 0;
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                if (_isa.CardIn(slot) is NovellEthernetCard card)
                {
                    card.SetStationAddress(StationAddressFor(custom, index));
                    index++;
                }
            }
        }

        // Gives each serial port of each fitted card (a serial card's one, a FourPort's four) the
        // connection the list sets for it, or a terminal when it sets none. A port whose
        // connection is what it already has is left alone, so a telnet listener or a modem call
        // survives; the mouse keeps the port it holds.
        private void ApplyCardPortConnections(IsaCardSetup wanted)
        {
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                IIsaCard? card = _isa.CardIn(slot);
                IsaJumperSettings? settings = _isa.SettingsIn(slot);
                if (card == null || settings == null)
                {
                    continue;
                }
                int portCount = card.GetSerialPorts(settings).Count;
                for (int port = 1; port <= portCount; port++)
                {
                    int line = SerialLineIndex(card, port);
                    if (line < 0)
                    {
                        continue;
                    }
                    string text = wanted.PortConnection(slot, port) ?? SerialConnectionSetting.Terminal;
                    if (string.Equals(text, _ttyRequested[line], StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    _ttyRequested[line] = text;
                    if (line != _mousePort)
                    {
                        SetSerialConnection(line, text);
                    }
                }
            }
        }

        // The serial line number (and console ttyN) of one port of a card: a serial card's port
        // 1 is its card number (0 to 7), FourPort k's port p is line 8 + 4k + p - 1; -1 for a
        // card with no line of the machine's.
        private int SerialLineIndex(IIsaCard card, int port)
        {
            for (int i = 0; i < MaxSerialCards; i++)
            {
                if (ReferenceEquals(_serialCards[i], card)) return port == 1 ? i : -1;
            }
            for (int k = 0; k < MaxFourPortCards; k++)
            {
                if (_fourPortCards[k] != null && ReferenceEquals(_fourPortCards[k], card))
                {
                    return port >= 1 && port <= AstFourPortCard.ChannelCount ? MaxSerialCards + AstFourPortCard.ChannelCount * k + port - 1 : -1;
                }
            }
            return -1;
        }

        // Builds FourPort card k with its four consoles (tty<line number>) and lines, each line
        // connected to a terminal as a new serial card's is.
        private AstFourPortCard BuildFourPortCard(int k)
        {
            MachineConsole[] consoles = new MachineConsole[AstFourPortCard.ChannelCount];
            int first = MaxSerialCards + AstFourPortCard.ChannelCount * k;
            for (int c = 0; c < AstFourPortCard.ChannelCount; c++)
            {
                consoles[c] = new MachineConsole("tty" + (first + c), ConsoleKind.Serial);
                consoles[c].DisplayName = "FourPort " + (k + 1) + " channel " + (c + 1);
            }
            AstFourPortCard card = new AstFourPortCard(consoles);
            for (int c = 0; c < AstFourPortCard.ChannelCount; c++)
            {
                PcSerialLine line = card.Line(c);
                line.SetConnected(true, carrier: true);
                _serialLines[first + c] = line;
            }
            _fourPortCards[k] = card;
            return card;
        }

        /// <summary>
        /// After a --rom:CARD.SLOT argument: takes out every fitted card whose type declares a ROM
        /// and fits the same list again, so those cards load the file now named.
        /// </summary>
        /// <returns>
        /// True when a card was taken out.
        /// </returns>
        protected bool RefitCardsWithRoms()
        {
            IsaCardSetup wanted = CurrentCardSetup();
            IsaCardCatalogue catalogue = CardCatalogue;
            bool any = false;
            for (int slot = 1; slot <= _isa.SlotCount; slot++)
            {
                IIsaCard? card = _isa.CardIn(slot);
                IsaCardAttribute? identity = card == null ? null : IsaBus.GetCardAttribute(card.GetType());
                IsaCardInfo? info = identity == null ? null : catalogue.Find(identity.Id);
                if (info != null && info.Roms.Length > 0)
                {
                    _isa.Remove(slot);
                    any = true;
                }
            }
            if (!any)
            {
                return false;
            }
            ApplyCardSetup(wanted);
            return true;
        }

        // True when a Sound Blaster is in a slot (its FM chip answers at 388h-389h).
        private bool SoundBlasterFitted()
        {
            for (int i = 0; i < _soundBlasters.Count; i++)
            {
                if (_soundBlasters[i].Fitted) return true;
            }
            return false;
        }

        // The slot of the card whose FM chip answers at 388h-389h (an AdLib card or a Sound
        // Blaster), or 0 when no such card is fitted.
        private int FmChipSlot()
        {
            for (int s = 1; s <= _isa.SlotCount; s++)
            {
                IIsaCard? card = _isa.CardIn(s);
                if (card is AdLibCard || card is SoundBlaster20)
                {
                    return s;
                }
            }
            return 0;
        }

        // For an AdLib card or a Sound Blaster in a slot of a planned list: when a lower slot of
        // the list holds one of the two as well, the plain-words reason the machine will leave
        // this slot empty (ApplyCardSetup fills the slots in order). Empty otherwise.
        private string FmChipClashDetails(IsaCardSetup setup, int slot)
        {
            if (!HasFmChipAt388(setup.CardIn(slot)))
            {
                return string.Empty;
            }
            for (int s = 1; s < slot; s++)
            {
                if (setup.IsEmpty(s) || !HasFmChipAt388(setup.CardIn(s)))
                {
                    continue;
                }
                IsaCardInfo? other = CardCatalogue.Find(setup.CardIn(s));
                string name = other == null ? setup.CardIn(s) : IsaCardSetup.CardName(other);
                return "The " + name + " in slot " + s + " already has an FM chip answering at ports 388h-389h, and two chips on the same"
                    + " ports are not emulated, so the machine leaves this slot empty.";
            }
            return string.Empty;
        }

        // True for the cards whose YM3812 answers at 388h-389h: the AdLib card and the Sound Blaster.
        private static bool HasFmChipAt388(string cardId)
        {
            return string.Equals(cardId, AdLibCard.CardId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(cardId, SoundBlaster20.CardId, StringComparison.OrdinalIgnoreCase);
        }

        // The ROM images a card type declares (IsaCardRomAttribute), looked up as the class
        // remarks say. problem is null when every required ROM was found; otherwise it says, in
        // plain words, what is missing, where it was looked for and how to get it.
        private IsaCardRoms ResolveCardRoms(IsaCardInfo info, out string? problem)
        {
            problem = null;
            IsaCardRomAttribute[] slots = info.Roms;
            if (slots.Length == 0)
            {
                return IsaCardRoms.Empty;
            }
            IsaCardRoms roms = new IsaCardRoms();
            for (int i = 0; i < slots.Length; i++)
            {
                IsaCardRomAttribute rom = slots[i];
                RomSlotResult result = LookUpCardRom(info, rom);
                if (result.IsSatisfied)
                {
                    roms.Add(rom.Slot, result.Data);
                    continue;
                }
                if (!rom.Required)
                {
                    continue;
                }
                problem = "the card needs " + (rom.Description.Length > 0 ? rom.Description : "a ROM") + ", "
                    + CardRomMissingText(info, rom, result);
                return IsaCardRoms.Empty;
            }
            return roms;
        }

        // One line per ROM the card declares, for CardDetails: "<short name> found: PATH" or
        // "<short name> missing: ..." with the file, the folders and the command that makes it.
        // Empty for a card with no ROMs.
        private string CardRomDetails(IsaCardInfo info)
        {
            IsaCardRomAttribute[] slots = info.Roms;
            if (slots.Length == 0)
            {
                return string.Empty;
            }
            System.Text.StringBuilder text = new System.Text.StringBuilder();
            for (int i = 0; i < slots.Length; i++)
            {
                IsaCardRomAttribute rom = slots[i];
                RomSlotResult result = LookUpCardRom(info, rom);
                string name = rom.ShortName.Length > 0 ? rom.ShortName : "ROM";
                if (text.Length > 0)
                {
                    text.Append(Environment.NewLine);
                }
                if (result.IsSatisfied)
                {
                    text.Append(name).Append(" found: ")
                        .Append(result.ResolvedPath ?? ("the --rom:" + IsaCardRoms.SlotName(info.Identity.Id, rom.Slot) + " setting"));
                }
                else
                {
                    text.Append(name).Append(rom.Required ? " missing: " : " missing (the card works without it): ")
                        .Append(CardRomMissingText(info, rom, result));
                }
            }
            return text.ToString();
        }

        // The ROM folder shared by every PC model, under the machines folder.
        private static string SharedCardRomFolder()
            => Path.Combine(RetroCorePaths.GetMachinesRoot(), IsaCardRoms.SharedFolderName, RetroCorePaths.RomsSubfolder);

        // Looks one card ROM up: the --rom: settings, this machine's ROMs folder, then the shared
        // card ROM folder, each with the folders under it.
        private RomSlotResult LookUpCardRom(IsaCardInfo info, IsaCardRomAttribute rom)
        {
            MachineRomAttribute lookup = new MachineRomAttribute(IsaCardRoms.SlotName(info.Identity.Id, rom.Slot))
            {
                Files = rom.Files,
                Sizes = rom.Sizes,
                Md5 = rom.Md5,
                Required = rom.Required,
                Description = rom.Description,
            };
            string[] shared = { SharedCardRomFolder() };
            return RomManager.ResolveSlot(GetType(), lookup, _romOverrides, shared, searchSubfolders: true);
        }

        // Plain words for a card ROM that was not found: the file name, why, where to put it,
        // the --rom: setting, and the command that makes it when the card names one.
        private static string CardRomMissingText(IsaCardInfo info, IsaCardRomAttribute rom, RomSlotResult result)
        {
            string text = "the file " + string.Join(" or ", rom.Files) + " was not found (" + result.Message + "). Put the file in this machine's"
                + " ROMs folder or in " + SharedCardRomFolder() + " (a folder under either is fine), or name it with --rom:"
                + IsaCardRoms.SlotName(info.Identity.Id, rom.Slot) + "=PATH.";
            if (rom.BuildCommand.Length > 0)
            {
                text += " The file is not shipped; build it with: " + rom.BuildCommand;
            }
            return text;
        }

        /// <summary>
        /// Gets the machine's default card list: one card argument per fitted slot
        /// (<c>--isaN=CARD[,JUMPER=VALUE...]</c>), every slot it does not name left empty.
        /// </summary>
        protected abstract string[] DefaultCardLines { get; }

        /// <inheritdoc/>
        /// <remarks>
        /// None here: a machine whose older settings the card list replaced turns them into card
        /// list changes in its own override.
        /// </remarks>
        public virtual List<string> ApplyOldSettings(IsaCardSetup setup, IReadOnlyDictionary<string, string> settings)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            return new List<string>();
        }

        /// <summary>
        /// Adds a card the machine builds once around its own chips (a disk adapter carrying the
        /// board's floppy controller, a video card carrying its display chip). The card list fits
        /// that object when it asks for the card, and leaves a second one out with a problem.
        /// </summary>
        /// <param name="card">
        /// The card.
        /// </param>
        /// <param name="secondCardProblem">
        /// What is said, in plain words, when the card list asks for a second one.
        /// </param>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="card"/> or <paramref name="secondCardProblem"/> is null.
        /// </exception>
        protected void AddBoardCard(IIsaCard card, string secondCardProblem)
        {
            if (card == null) throw new ArgumentNullException(nameof(card));
            if (secondCardProblem == null) throw new ArgumentNullException(nameof(secondCardProblem));
            _boardCards.Add(card);
            _boardCardSecondProblems.Add(secondCardProblem);
        }

        /// <summary>
        /// Gets what the machine says about one of its board cards in the card list (see
        /// <see cref="CardDetails"/>), such as which video BIOS a video card carries.
        /// </summary>
        /// <param name="cardId">
        /// The card id in the slot.
        /// </param>
        /// <returns>
        /// The text, or empty when the machine has nothing to say about that card.
        /// </returns>
        protected virtual string BoardCardDetails(string cardId) => string.Empty;

        // The board card (AddBoardCard) with this card id, or null.
        private IIsaCard? FindBoardCard(string cardId)
        {
            for (int i = 0; i < _boardCards.Count; i++)
            {
                IsaCardAttribute? identity = IsaBus.GetCardAttribute(_boardCards[i].GetType());
                if (identity != null && string.Equals(identity.Id, cardId, StringComparison.OrdinalIgnoreCase))
                {
                    return _boardCards[i];
                }
            }
            return null;
        }

        // Records and logs one thing the card list could not do.
        private void ReportCardProblem(string text)
        {
            _cardProblems.Add(text);
            Logger.Log("[ISA] " + text, Logger.LogLevel.Warning);
        }
    }
}
