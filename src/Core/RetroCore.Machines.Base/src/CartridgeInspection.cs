//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Globalization;
using System.Text;

using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Builds the cartridge report a host UI or command shows for a machine.
    /// </summary>
    /// <remarks>
    /// The shared replacement for the legacy Cartridge Information window's logic. It never guesses a
    /// value the machine did not declare: when the machine carries no
    /// <see cref="CartridgeSupportAttribute"/>, hot-swap and reset are reported as not declared rather
    /// than as the attribute's defaults.
    /// </remarks>
    public static class CartridgeInspection
    {
        /// <summary>
        /// Text for a fact the machine does not declare.
        /// </summary>
        public const string NotDeclared = "not declared by the machine";

        /// <summary>
        /// Describes the cartridge slot of <paramref name="machine"/> and the cartridge in it.
        /// </summary>
        /// <remarks>
        /// Reads machine state, so call it on the emulation thread (through the engine's invoke).
        /// </remarks>
        /// <param name="machine">
        /// The attached machine, or <c>null</c> when none is attached.
        /// </param>
        /// <returns>
        /// The report; <see cref="CartridgeReport.HasSlot"/> is <c>false</c> for a machine without
        /// the <see cref="ICartridgeMachine"/> capability.
        /// </returns>
        public static CartridgeReport Describe(MachineBase? machine)
        {
            List<CartridgeDetail> slot = new List<CartridgeDetail>(6);
            if (machine is not ICartridgeMachine cart)
            {
                slot.Add(new CartridgeDetail("Cartridge slot", machine == null ? "no machine attached" : "none"));
                return new CartridgeReport(false, slot, null);
            }

            CartridgeSupportAttribute? support = machine.GetCartridgeSupport();

            slot.Add(new CartridgeDetail("Cartridge slot", "yes"));
            slot.Add(new CartridgeDetail("File types", JoinExtensions(cart.CartridgeFileExtensions)));
            slot.Add(new CartridgeDetail("Hot-swap", support == null ? NotDeclared : YesNo(support.SupportsHotSwap)));
            slot.Add(new CartridgeDetail("Needs reset", support == null ? NotDeclared : YesNo(support.RequiresReset)));

            IReadOnlyList<CartridgeDescriptor> builtIns = cart.BuiltInCartridges;
            if (builtIns.Count > 0)
            {
                StringBuilder names = new StringBuilder();
                for (int i = 0; i < builtIns.Count; i++)
                {
                    if (i > 0)
                    {
                        names.Append(", ");
                    }
                    names.Append(builtIns[i].DisplayName);
                }
                slot.Add(new CartridgeDetail("Built-ins", names.ToString()));
            }

            return new CartridgeReport(true, slot, cart.CurrentCartridge);
        }

        /// <summary>
        /// Finds the detail labelled <paramref name="label"/> in <paramref name="details"/>.
        /// </summary>
        /// <param name="details">
        /// The details, such as <see cref="CartridgeReport.Slot"/> or <see cref="CartridgeInfo.Details"/>.
        /// </param>
        /// <param name="label">
        /// The label, matched exactly.
        /// </param>
        /// <returns>
        /// The first matching detail's value, or <c>null</c> when there is none.
        /// </returns>
        public static string? FindDetail(IReadOnlyList<CartridgeDetail> details, string label)
        {
            for (int i = 0; i < details.Count; i++)
            {
                if (details[i].Label == label)
                {
                    return details[i].Value;
                }
            }
            return null;
        }

        /// <summary>
        /// Turns a flag into the text the cartridge details use, so every machine words it the same.
        /// </summary>
        /// <param name="value">
        /// The flag.
        /// </param>
        /// <returns>
        /// <c>yes</c> or <c>no</c>.
        /// </returns>
        public static string YesNo(bool value) => value ? "yes" : "no";

        /// <summary>
        /// Writes an address range the way the cartridge details show it, for example <c>$C000-$DFFF</c>.
        /// </summary>
        /// <param name="start">
        /// First address.
        /// </param>
        /// <param name="end">
        /// Last address, inclusive.
        /// </param>
        /// <returns>
        /// Both addresses in hexadecimal, at least four digits each.
        /// </returns>
        public static string AddressRange(uint start, uint end)
        {
            return "$" + start.ToString("X4", CultureInfo.InvariantCulture)
                + "-$" + end.ToString("X4", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Joins <paramref name="extensions"/> for display.
        /// </summary>
        /// <param name="extensions">
        /// The extensions, or <c>null</c>.
        /// </param>
        /// <returns>
        /// <paramref name="extensions"/> separated by commas, or <c>none</c>.
        /// </returns>
        private static string JoinExtensions(string[]? extensions)
        {
            return extensions == null || extensions.Length == 0 ? "none" : string.Join(", ", extensions);
        }
    }
}
