//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Buses.Isa;
using RetroCore.Chips.Creative;
using RetroCore.Devices.Isa;
using RetroCore.Machines.PcFamily;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The PC/AT's own data for the card list of <see cref="PcFamilyMachineBase"/>: its default
    /// cards (<see cref="PcAtDefaultCards"/>), the cards it builds around its own chips, and its
    /// older settings that the card list replaced.
    /// </summary>
    /// <remarks>
    /// <para><b>Hard disk and floppy controllers</b> (since 2026-11-17, ISA design phase 3): the IBM
    /// AT Fixed Disk and Diskette Drive Adapter (<see cref="AtFixedDiskDisketteCard"/>, card
    /// atdisk) carries the first IDE channel and the floppy controller, and a second IDE channel
    /// card (<see cref="SecondIdeChannelCard"/>, card ide2) the channel the CD-ROM drive goes on.
    /// Both are in the default card set. Each is built once, around the machine's own chips and
    /// drives, so only one of each can be fitted. Both were part of the board before card lists
    /// could name them (<see cref="IsaCardAttribute.WasOnBoard"/>): a whole card list that names
    /// neither (a list saved before, or an .ini line written before) gets them back in their
    /// default slots or the first free ones, and a change that puts another card in their slot
    /// moves them to a free slot. Only <c>--isaN=empty</c> on their slot, or a whole list that
    /// names one of them, takes one out (<see cref="IsaCardSetup.KeepCardsThatWereOnBoard"/>).
    /// Since 2026-11-18 every saved list and .ini line starts with the list version
    /// (<c>--isa-list=4</c> now, <see cref="IsaCardSetup.CurrentListVersion"/>), and such a list is
    /// kept exactly as written: no disk card, one, or both (Ronny's decision of 2026-11-17). Only
    /// a list without a version gets the disk cards back. A second disk adapter or second IDE channel card is
    /// still left out with a problem, as the machine has one of each set of chips.</para>
    /// <para><b>The video card</b> (since 2026-11-18, the last of ISA design phase 3): the VGA
    /// chip on a card (<see cref="VgaDisplayAdapterCard"/>, card vga), in slot 5 of the default
    /// card set, with the model's video BIOS when it has one. Built once around the machine's VGA
    /// chip, so only one can be fitted. It was part of the board until card list version 3
    /// (<see cref="IsaCardAttribute.NamedFromListVersion"/>), so a list of version 2 or without a
    /// version that names no video card gets it back, as the disk cards above; a list of version 3
    /// is kept as written. With no video card in a slot the machine's screen says so in plain words.</para>
    /// </remarks>
    public abstract partial class PcAtMachineBase
    {
        // The older settings the card list replaces (IIsaCardMachine.OptionsCoveredByCards): only
        // read from old saved settings and old .ini lines and turned into cards in slots
        // (ApplyOldSettings), never written again (Ronny's decision of 2026-11-18).
        private static readonly string[] s_optionsCoveredByCards =
        {
            "serial-ports", "tty0", "tty1", "tty2", "tty3", "ne2000", "ne2000-io", "ne2000-irq", "adlib",
            "net", "net-device", "net-card", "net-forward",
        };

        // The older settings among those that put cards in or out; the machine no longer declares
        // them as options, but ConfigureFromArgs still reads them from old .ini lines.
        private static readonly string[] s_oldCardSettings =
        {
            "serial-ports", "adlib", "ne2000", "ne2000-io", "ne2000-irq",
        };

        /// <inheritdoc/>
        public override IReadOnlyList<string> OptionsCoveredByCards => s_optionsCoveredByCards;

        /// <inheritdoc/>
        /// <remarks>
        /// <para>The PC/AT's older settings, as they worked before the slots became the only place
        /// that says which cards are fitted (Ronny's decision of 2026-11-18), each now a change to
        /// the card list. A card takes one slot whatever it carries.</para>
        /// <para>First <c>ne2000</c>: <c>true</c> puts an NE2000 (on IRQ 2, the machine's default) in
        /// the first free 16-bit slot when the list has none, <c>false</c> takes the first one out;
        /// <c>ne2000-io</c> and <c>ne2000-irq</c> set the first NE2000's jumpers. Then
        /// <c>serial-ports=N</c>: a serial card set to each of COM1 .. COMN that the list lacks goes
        /// in the first free slot (an 8-bit one first), and serial cards set above COMN come out.
        /// Then <c>adlib</c>: <c>true</c> puts the AdLib card in the highest free slot, unless a
        /// Sound Blaster (the same FM chip at 388h-389h) is in the list; <c>false</c> takes it out.
        /// Last <c>tty0</c> to <c>tty3</c>: port 1 of the serial card set to COM1 to COM4 gets that
        /// connection, where the list sets none for it.</para>
        /// <para>A card that finds no free slot is left out and named. More serial ports than the
        /// free slots hold come from an AST FourPort (four ports, one slot), which the card list
        /// puts in a slot; no setting adds one.</para>
        /// </remarks>
        public override List<string> ApplyOldSettings(IsaCardSetup setup, IReadOnlyDictionary<string, string> settings)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            List<string> left = new List<string>();
            IsaCardCatalogue catalogue = CardCatalogue;
            // Nothing here is a card moved by hand (IsaCardSetup decision D5).
            setup.ForgetMoves();
            string? ne2000 = ReadOldSetting(settings, "ne2000", left);
            string? io = ReadOldSetting(settings, "ne2000-io", left);
            string? irq = ReadOldSetting(settings, "ne2000-irq", left);
            string? serialPorts = ReadOldSetting(settings, "serial-ports", left);
            string? adlib = ReadOldSetting(settings, "adlib", left);
            ApplyOldNe2000(setup, ne2000, io, irq, catalogue, left);
            if (serialPorts != null)
            {
                ApplyOldSerialPorts(setup, serialPorts[0] - '0', catalogue, left);
            }
            if (adlib != null)
            {
                ApplyOldAdLib(setup, string.Equals(adlib, "true", StringComparison.Ordinal), catalogue, left);
            }
            FillSerialConnections(setup, settings, catalogue, left);
            setup.TakeMachineNetwork(settings, catalogue, left);
            setup.ForgetMoves();
            return left;
        }

        // True when an argument is one of the older card settings (--serial-ports=, --adlib=,
        // --ne2000=, --ne2000-io=, --ne2000-irq=); name is the setting's name without the dashes.
        private static bool TryOldCardSettingName(string arg, out string name)
        {
            for (int i = 0; i < s_oldCardSettings.Length; i++)
            {
                string candidate = s_oldCardSettings[i];
                if (arg.Length > candidate.Length + 2 && arg.StartsWith("--", StringComparison.Ordinal)
                    && string.Compare(arg, 2, candidate, 0, candidate.Length, StringComparison.OrdinalIgnoreCase) == 0
                    && arg[candidate.Length + 2] == '=')
                {
                    name = candidate;
                    return true;
                }
            }
            name = string.Empty;
            return false;
        }

        // Reads the value of one older card setting as the machine always took it: serial-ports a
        // number from 1 to 4, adlib and ne2000 true or false, ne2000-io 300, 320, 340 or 360 (hex,
        // an h after it allowed), ne2000-irq 2 to 5. value is the value written as the card list
        // writes it; error says in plain words what is wrong.
        private static bool TryReadOldCardSetting(string name, string text, out string value, out string error)
        {
            value = string.Empty;
            error = string.Empty;
            string trimmed = text.Trim();
            if (string.Equals(name, "serial-ports", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed.Length != 1 || trimmed[0] < '1' || trimmed[0] > '0' + MaxSerialPorts)
                {
                    error = "serial-ports must be a number from 1 to " + MaxSerialPorts + ", not '" + trimmed + "'.";
                    return false;
                }
                value = trimmed;
                return true;
            }
            if (string.Equals(name, "adlib", StringComparison.OrdinalIgnoreCase) || string.Equals(name, "ne2000", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
                {
                    value = trimmed.ToLowerInvariant();
                    return true;
                }
                error = name.ToLowerInvariant() + " must be true or false, not '" + trimmed + "'.";
                return false;
            }
            if (string.Equals(name, "ne2000-io", StringComparison.OrdinalIgnoreCase))
            {
                string hex = trimmed.ToUpperInvariant();
                if (hex.EndsWith("H", StringComparison.Ordinal))
                {
                    hex = hex.Substring(0, hex.Length - 1);
                }
                if (hex != "300" && hex != "320" && hex != "340" && hex != "360")
                {
                    error = "ne2000-io must be 300, 320, 340 or 360 (hex), not '" + hex + "'.";
                    return false;
                }
                value = hex;
                return true;
            }
            if (string.Equals(name, "ne2000-irq", StringComparison.OrdinalIgnoreCase))
            {
                if (trimmed != "2" && trimmed != "3" && trimmed != "4" && trimmed != "5")
                {
                    error = "ne2000-irq must be 2, 3, 4 or 5, not '" + trimmed + "'.";
                    return false;
                }
                value = trimmed;
                return true;
            }
            error = "'" + name + "' is not one of the PC/AT's older card settings.";
            return false;
        }

        // The value of one older setting when the settings hold it and it reads, else null; one
        // that does not read is named in left.
        private static string? ReadOldSetting(IReadOnlyDictionary<string, string> settings, string name, List<string> left)
        {
            if (!settings.TryGetValue(name, out string? raw) || raw == null)
            {
                return null;
            }
            if (!TryReadOldCardSetting(name, raw, out string value, out string error))
            {
                left.Add("The older setting " + name + "=" + raw + " was left out: " + error);
                return null;
            }
            return value;
        }

        // The ne2000, ne2000-io and ne2000-irq settings as card list changes (ApplyOldSettings).
        private void ApplyOldNe2000(IsaCardSetup setup, string? fit, string? io, string? irq, IsaCardCatalogue catalogue, List<string> left)
        {
            string id = Ne2000Card.ControllerName;
            int slot = setup.FindCard(id, null, null, catalogue);
            if (string.Equals(fit, "false", StringComparison.Ordinal))
            {
                if (slot != 0)
                {
                    setup.ClearSlot(slot);
                }
                return;
            }
            if (string.Equals(fit, "true", StringComparison.Ordinal) && slot == 0)
            {
                IsaCardInfo info = catalogue.Find(id)!;
                slot = setup.FindFreeSlot(info);
                if (slot == 0)
                {
                    left.Add("The older setting ne2000=true asked for an NE2000 network card, but no 16-bit slot is free, so it was left out."
                        + " Take a card out of a 16-bit slot and put the NE2000 there in the card list.");
                    return;
                }
                setup.SetCard(slot, id);
                setup.SetJumper(slot, Ne2000Card.IrqJumper, Ne2000DefaultIrq);
            }
            if (io == null && irq == null)
            {
                return;
            }
            if (slot == 0)
            {
                left.Add("The older settings ne2000-io and ne2000-irq set the NE2000's jumpers, but no NE2000 is in a slot, so they were left out.");
                return;
            }
            if (io != null)
            {
                setup.SetJumper(slot, Ne2000Card.IoJumper, io);
            }
            if (irq != null)
            {
                setup.SetJumper(slot, Ne2000Card.IrqJumper, irq);
            }
        }

        // The serial-ports setting as card list changes (ApplyOldSettings): a serial card set to
        // each of COM1 .. COMcount, and none set above COMcount.
        private static void ApplyOldSerialPorts(IsaCardSetup setup, int count, IsaCardCatalogue catalogue, List<string> left)
        {
            for (int s = 1; s <= setup.SlotCount; s++)
            {
                if (!string.Equals(setup.CardIn(s), SerialCardId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                IsaJumperSettings settings = setup.SettingsIn(s, catalogue)!;
                if (PcSerialCard.ComNumber(settings) > count)
                {
                    setup.ClearSlot(s);
                }
            }
            IsaCardInfo info = catalogue.Find(SerialCardId)!;
            for (int com = 1; com <= count; com++)
            {
                string port = "COM" + com;
                if (setup.FindCard(SerialCardId, PcSerialCard.PortJumper, port, catalogue) != 0)
                {
                    continue;
                }
                int slot = setup.FindFreeSlot(info);
                if (slot == 0)
                {
                    left.Add("The older setting serial-ports=" + count + " asked for " + port + ", but no slot is free, so " + port + " was left out."
                        + " Take a card out and put a serial card set to " + port + " in its slot, or put an AST FourPort (four serial ports in one slot) in place of a serial card.");
                    continue;
                }
                setup.SetCard(slot, SerialCardId);
                setup.SetJumper(slot, PcSerialCard.PortJumper, port);
            }
        }

        // The adlib setting as a card list change (ApplyOldSettings): the AdLib card in the
        // highest free slot, as the setting always put it, or out.
        private static void ApplyOldAdLib(IsaCardSetup setup, bool fit, IsaCardCatalogue catalogue, List<string> left)
        {
            int slot = setup.FindCard(AdLibCard.CardId, null, null, catalogue);
            if (!fit)
            {
                if (slot != 0)
                {
                    setup.ClearSlot(slot);
                }
                return;
            }
            if (slot != 0)
            {
                return;
            }
            int soundBlaster = setup.FindCard(SoundBlaster20.CardId, null, null, catalogue);
            if (soundBlaster != 0)
            {
                left.Add("The older setting adlib=true was left out: the Sound Blaster in slot " + soundBlaster + " has the same FM chip at ports 388h-389h,"
                    + " and two chips on the same ports are not emulated.");
                return;
            }
            IsaCardInfo info = catalogue.Find(AdLibCard.CardId)!;
            for (int s = setup.SlotCount; s >= 1; s--)
            {
                if (setup.IsEmpty(s) && info.FitsSlot(setup.SlotWidth(s)))
                {
                    setup.SetCard(s, AdLibCard.CardId);
                    return;
                }
            }
            left.Add("The older setting adlib=true asked for the AdLib card, but every slot holds a card, so it was left out.");
        }

        // For the video card in the card list: which video BIOS it carries (the model's vgabios
        // ROM slot), or that this model has none.
        private string VideoBiosDetails()
        {
            byte[] image = _videoCard.BiosImage;
            if (image.Length == 0)
            {
                return "No video BIOS: this model has none (or its file was not found), so the system BIOS drives the chip as a CGA card.";
            }
            uint end = (uint)(VgaDisplayAdapterCard.BiosAddress + image.Length - 1);
            return "Video BIOS: the machine's vgabios ROM, " + image.Length + " bytes at "
                + VgaDisplayAdapterCard.BiosAddress.ToString("X5") + "h-" + end.ToString("X5") + "h.";
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The cards <see cref="PcAtDefaultCards.Lines"/> names.
        /// </remarks>
        protected override string[] DefaultCardLines => PcAtDefaultCards.Lines;

        /// <inheritdoc/>
        /// <remarks>
        /// For the video card: which video BIOS it carries.
        /// </remarks>
        protected override string BoardCardDetails(string cardId)
        {
            return string.Equals(cardId, VgaDisplayAdapterCard.CardId, StringComparison.OrdinalIgnoreCase)
                ? VideoBiosDetails()
                : string.Empty;
        }
    }
}
