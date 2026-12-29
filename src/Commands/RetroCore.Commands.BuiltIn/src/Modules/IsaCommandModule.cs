//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RetroCore.Commands.Abstractions;
using RetroCore.Commands.Abstractions.Models;
using RetroCore.Hosting.Abstractions;
using RetroCore.Buses.Isa;

namespace RetroCore.Commands.BuiltIn.Modules
{
    /// <summary>
    /// <c>isa.*</c> commands: the attached machine's ISA cards (which card is in which slot, its
    /// jumpers, what it uses, its serial ports, and every clash in plain words) and the cards it
    /// can build with their jumper choices.
    /// </summary>
    /// <remarks>
    /// <para>The card list itself is set with the machine's own arguments
    /// (<c>--isaN=CARD[,JUMPER=VALUE...]</c>, <see cref="IsaCardSetup"/>), so it is a line of an
    /// .ini startup script: <c>machine.start pcat486 --args "--isa3=ne2000"</c>.
    /// <c>isa.slots</c> prints that line for the cards fitted now.</para>
    /// <para>The text comes from the shared card list model, the same text the configuration
    /// window shows, so the window and the command line never disagree (ISA design, phase 2).</para>
    /// </remarks>
    [CommandModule(Name = "isa", Category = CommandCategories.Media, Description = "ISA cards — the cards in the machine's slots with their jumpers, serial ports and clashes, and the cards it can build.")]
    public sealed class IsaCommandModule
    {
        private readonly IMachineSession? _session;

        /// <summary>
        /// Builds the module with no session; every command then says no machine is attached. Used
        /// by the reflection discoverer.
        /// </summary>
        public IsaCommandModule()
        {
            _session = null;
        }

        /// <summary>
        /// Builds the module on the shared machine session.
        /// </summary>
        /// <param name="session">
        /// The session whose current machine is the attached one.
        /// </param>
        public IsaCommandModule(IMachineSession session)
        {
            _session = session;
        }

        /// <summary>
        /// Lists the slots: width, card, jumpers and what the card uses; then what each card's
        /// jumpers do not say (an NE2000's station address), every serial port with what it is
        /// connected to, every warning, what the machine could not fit, and the .ini line that
        /// gives a machine these cards.
        /// </summary>
        /// <remarks>
        /// A jumper whose value, factory setting and machine default are not all the same is
        /// written with both, for example <c>irq=2 (factory 3, machine default 2)</c>.
        /// </remarks>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("isa.slots", Description = "List the machine's ISA slots: width, card, jumpers and what each card uses; its serial ports and what they are connected to; clashes and other warnings in plain words; and the .ini line that sets these cards. " + IsaCardSetup.ArgsHelp, RequiresMachineThread = true)]
        public void Slots(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out IIsaCardMachine machine))
            {
                return;
            }
            IsaCardCatalogue catalogue = machine.CardCatalogue;
            IsaCardSetup setup = machine.CurrentCardSetup();
            IsaCardSetup machineDefaults = machine.DefaultCardSetup();
            IsaCardResolver resolver = machine.GetCardForPlanning;

            TableModel slots = new TableModel("Slot", "Width", "Card", "Jumpers", "Uses");
            for (int slot = 1; slot <= setup.SlotCount; slot++)
            {
                string width = ((int)setup.SlotWidth(slot)).ToString(CultureInfo.InvariantCulture) + "-bit";
                IsaCardInfo? info = setup.IsEmpty(slot) ? null : catalogue.Find(setup.CardIn(slot));
                if (info == null)
                {
                    slots.AddRow(Number(slot), width, setup.IsEmpty(slot) ? "(empty)" : setup.CardIn(slot), "", "");
                    continue;
                }
                IsaJumperSettings settings = setup.SettingsIn(slot, catalogue)!;
                IIsaCard? card = resolver(info.Identity.Id);
                slots.AddRow(
                    Number(slot),
                    width,
                    IsaCardSetup.CardName(info) + " (" + info.Identity.Id + ")",
                    JumperText(info, settings, machineDefaults, catalogue, slot),
                    card == null ? "" : card.GetResources(settings).Describe());
            }
            ctx.Output.WriteTable(slots);

            // What the jumpers do not say, for example an NE2000's station address.
            bool detailsHeader = false;
            for (int slot = 1; slot <= setup.SlotCount; slot++)
            {
                string details = machine.CardDetails(setup, slot);
                if (details.Length == 0)
                {
                    continue;
                }
                if (!detailsHeader)
                {
                    ctx.Output.WriteLine("");
                    ctx.Output.WriteLine("Card details:");
                    detailsHeader = true;
                }
                ctx.Output.WriteLine("Slot " + Number(slot) + ": " + details);
            }

            List<IsaPlannedSerialPort> ports = setup.SerialPorts(catalogue, resolver);
            if (ports.Count > 0)
            {
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Serial ports:");
                TableModel table = new TableModel("Slot", "Card", "Port", "Guest name", "Connected to");
                for (int i = 0; i < ports.Count; i++)
                {
                    IsaPlannedSerialPort port = ports[i];
                    table.AddRow(
                        Number(port.Slot),
                        port.CardName,
                        Number(port.Number),
                        port.GuestName,
                        port.Connection ?? machine.DefaultSerialConnection);
                }
                ctx.Output.WriteTable(table);
            }

            // The network cards that have network settings of their own (the others follow the
            // machine's net setting, and net.status shows what every card is on now).
            for (int slot = 1; slot <= setup.SlotCount; slot++)
            {
                if (setup.IsEmpty(slot) || !setup.HasNetworkSettings(slot))
                {
                    continue;
                }
                StringBuilder network = new StringBuilder("Slot ").Append(Number(slot)).Append(" network:");
                for (int n = 0; n < IsaCardSetup.NetworkSettingNames.Count; n++)
                {
                    string? value = setup.NetworkSetting(slot, IsaCardSetup.NetworkSettingNames[n]);
                    if (value != null) network.Append(' ').Append(IsaCardSetup.NetworkSettingNames[n]).Append('=').Append(value);
                }
                ctx.Output.WriteLine(network.ToString());
            }

            List<IsaSetupWarning> warnings = setup.FindWarnings(catalogue, resolver);
            IReadOnlyList<string> problems = machine.CardSetupProblems();
            if (warnings.Count > 0 || problems.Count > 0)
            {
                ctx.Output.WriteLine("");
            }
            for (int i = 0; i < warnings.Count; i++)
            {
                ctx.Output.WriteLine("Warning: " + warnings[i].Text);
            }
            for (int i = 0; i < problems.Count; i++)
            {
                ctx.Output.WriteLine("Not fitted: " + problems[i]);
            }

            string id = _session?.CurrentEntry?.Id ?? "ID";
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine("As an .ini line:");
            ctx.Output.WriteLine(setup.ToIniLine(id, catalogue));
        }

        /// <summary>
        /// Lists the cards the machine can build, with each jumper's choices and default setting,
        /// and how to write a card in a slot.
        /// </summary>
        /// <param name="ctx">
        /// Dispatch context.
        /// </param>
        [Command("isa.cards", Description = "List the ISA cards the machine can build: id, name, width and each jumper's choices with its factory setting. " + IsaCardSetup.ArgsHelp, RequiresMachineThread = true)]
        public void Cards(ICommandContext ctx)
        {
            if (!TryGetMachine(ctx, out IIsaCardMachine machine))
            {
                return;
            }
            IsaCardCatalogue catalogue = machine.CardCatalogue;
            TableModel table = new TableModel("Id", "Card", "Width", "Jumpers (factory setting in brackets)");
            for (int i = 0; i < catalogue.Count; i++)
            {
                IsaCardInfo info = catalogue[i];
                table.AddRow(
                    info.Identity.Id,
                    IsaCardSetup.CardName(info),
                    ((int)info.Identity.Width).ToString(CultureInfo.InvariantCulture) + "-bit",
                    ChoicesText(info));
            }
            ctx.Output.WriteTable(table);
            ctx.Output.WriteLine("");
            ctx.Output.WriteLine(IsaCardSetup.ArgsHelp);
        }

        // The attached machine as a card machine, or an error saying why not.
        private bool TryGetMachine(ICommandContext ctx, out IIsaCardMachine machine)
        {
            object? current = _session?.Current;
            if (current == null)
            {
                machine = null!;
                ctx.Output.WriteError("No machine attached.");
                return false;
            }
            if (current is not IIsaCardMachine cards)
            {
                machine = null!;
                ctx.Output.WriteError("This machine has no ISA slots.");
                return false;
            }
            machine = cards;
            return true;
        }

        // "io=300, irq=2 (factory 3, machine default 2)": every jumper of a fitted card with its
        // value as the card writes it, and the card's factory setting and the machine's default
        // when those are not all the same as the value.
        private static string JumperText(IsaCardInfo info, IsaJumperSettings settings, IsaCardSetup machineDefaults, IsaCardCatalogue catalogue, int slot)
        {
            StringBuilder text = new StringBuilder();
            for (int j = 0; j < info.Jumpers.Length; j++)
            {
                IsaJumperAttribute jumper = info.Jumpers[j];
                if (text.Length > 0) text.Append(", ");
                string value = settings.Get(jumper.Name);
                text.Append(jumper.Name).Append('=').Append(value);
                string machineDefault = IsaCardSetup.MachineDefaultJumper(machineDefaults, catalogue, slot, info.Identity.Id, jumper);
                if (!string.Equals(value, jumper.Default, System.StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(machineDefault, jumper.Default, System.StringComparison.OrdinalIgnoreCase))
                {
                    text.Append(" (factory ").Append(jumper.Default).Append(", machine default ").Append(machineDefault).Append(')');
                }
            }
            return text.Length > 0 ? text.ToString() : "(no jumpers)";
        }

        // "io: 300|320|340|360 (300); irq: 2|3|4|5 (3)": each jumper's choices and the card's
        // factory setting.
        private static string ChoicesText(IsaCardInfo info)
        {
            StringBuilder text = new StringBuilder();
            for (int j = 0; j < info.Jumpers.Length; j++)
            {
                IsaJumperAttribute jumper = info.Jumpers[j];
                if (text.Length > 0) text.Append("; ");
                text.Append(jumper.Name).Append(": ").Append(string.Join("|", jumper.GetChoices()))
                    .Append(" (").Append(jumper.Default).Append(')');
            }
            return text.Length > 0 ? text.ToString() : "(no jumpers)";
        }

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
