//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;

using Avalonia.Controls;

using RetroCore.Desktop.ViewModels;
using RetroCore.Machines.Base;

namespace RetroCore.Desktop
{
    /// <summary>
    /// The list of machine speeds, the same in Machine > Speed and on the speed button of the bottom row.
    /// </summary>
    /// <remarks>
    /// The list is made anew each time it opens, because <c>machine.speed</c> can change the speed at any time.
    /// </remarks>
    public static class SpeedMenu
    {
        /// <summary>The word for "as fast as this PC can", the same as in <c>machine.speed full</c>.</summary>
        public const string Full = "full";

        private static readonly int[] Percents = { 25, 50, MachineBase.DefaultSpeedPercent, 200, 400 };

        /// <summary>
        /// Fills a menu with the speeds, the present one marked.
        /// </summary>
        /// <param name="items">
        /// The items of the menu. What is there goes.
        /// </param>
        /// <param name="vm">
        /// Knows the present speed and has the commands.
        /// </param>
        public static void Fill(ItemCollection items, MainWindowViewModel vm)
        {
            items.Clear();
            bool machineDecides = vm.MachineDecidesSpeed;
            bool listed = false;
            for (int i = 0; i < Percents.Length; i++)
            {
                int percent = Percents[i];
                bool now = !machineDecides && !vm.IsFullSpeed && vm.SpeedPercent == percent;
                listed |= now;
                string number = percent.ToString(CultureInfo.InvariantCulture);
                string text = percent == MachineBase.DefaultSpeedPercent ? number + " % (as the real machine)" : number + " %";
                items.Add(Choice(text, number, now, !machineDecides, vm));
            }

            items.Add(Choice("Full speed (as fast as this PC can)", Full, machineDecides || vm.IsFullSpeed, !machineDecides, vm));
            items.Add(new Separator());

            // A speed that is not in the list is named here, so that the menu always tells the present one.
            bool other = !listed && !machineDecides && !vm.IsFullSpeed;
            items.Add(new MenuItem
            {
                Header = other ? "Other speed… (now " + vm.SpeedPercent.ToString(CultureInfo.InvariantCulture) + " %)" : "Other speed…",
                Command = vm.OpenSpeedCommand,
            });
        }

        private static MenuItem Choice(string text, string speed, bool now, bool enabled, MainWindowViewModel vm)
        {
            return new MenuItem
            {
                Header = text,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = now,
                IsEnabled = enabled,
                Command = vm.SetSpeedCommand,
                CommandParameter = speed,
            };
        }
    }
}
