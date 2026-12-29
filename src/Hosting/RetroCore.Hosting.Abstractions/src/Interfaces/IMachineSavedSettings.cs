//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Hosting.Abstractions
{
    /// <summary>
    /// Optional host capability: the saved settings and setups of each board, put in place when a
    /// machine is started. A host that keeps saved settings (the desktop app and
    /// <c>retrocore-cli</c>) registers one; the <c>machine.start</c>, <c>machine.create</c>,
    /// <c>machine.switch</c> and <c>machine.poweroff</c> commands then start every machine the
    /// same way, whichever program runs them.
    /// </summary>
    /// <remarks>
    /// <para>The machine is attached stopped, its saved options, cards, printers, controllers,
    /// port connections, cartridge and disks are put in place, and only then may its CPU run, the
    /// way a real disk is in the drive before the power switch is pressed (a PC/AT BIOS that
    /// checks its drives at power-on found them empty when the disks went in later).</para>
    /// <para>A setup is a saved, named version of one board (see
    /// <c>src/docs/architecture/machine-setups-design.md</c>). A setup name is unique
    /// only within its board, so every call names the board.</para>
    /// </remarks>
    public interface IMachineSavedSettings
    {
        /// <summary>
        /// Makes a setup the one in use for a board, before the board's machine is built: the
        /// machine built next has that setup's settings, disks and BIOS settings.
        /// </summary>
        /// <param name="entry">The board.</param>
        /// <param name="setupName">The setup's name, as <c>machine.setup.list</c> shows it.</param>
        /// <param name="discardChanges">
        /// True to throw away changes to the setup in use that are not saved; false to refuse
        /// when there are any.
        /// </param>
        /// <param name="problem">
        /// What went wrong, in plain words naming the board that was searched, or null.
        /// </param>
        /// <returns>True when the setup is now the one in use.</returns>
        bool UseSetup(MachineCatalogueEntry entry, string setupName, bool discardChanges, out string? problem);

        /// <summary>
        /// Has the machine that runs now write its battery-backed memory (BIOS settings) to its
        /// setup, if it changed. Called before a machine is replaced: the new one is built, and
        /// reads the files, before the old one is let go.
        /// </summary>
        void SaveBatteryMemory();

        /// <summary>
        /// Puts the saved settings of a machine that was just attached in place, before its CPU
        /// runs: options and cards, printers, controllers, port connections, cartridge and disks.
        /// </summary>
        /// <param name="machine">The attached machine.</param>
        /// <param name="entry">Its board, or null when it was attached without one.</param>
        /// <param name="notes">
        /// Gets one line, in plain words, for each thing the user should know (an image that is
        /// not on disk, a saved option the machine refused).
        /// </param>
        void ApplyToAttached(object machine, MachineCatalogueEntry? entry, List<string> notes);

        /// <summary>
        /// Notes in the setup in use which cartridge is in the machine, after a command put one in.
        /// </summary>
        /// <param name="machine">
        /// The attached machine.
        /// </param>
        /// <param name="entry">
        /// Its board, or null when it was attached without one.
        /// </param>
        /// <param name="path">
        /// Full path of the cartridge file, or null when the port is empty now.
        /// </param>
        void RecordCartridge(object machine, MachineCatalogueEntry? entry, string? path);

        /// <summary>
        /// Remembers what a machine was given beside its saved settings (<c>machine.start --args</c>,
        /// the program's command line), so that <c>machine.setup.save</c> can save it.
        /// </summary>
        /// <param name="machine">The machine. What it was given is forgotten when another machine is given something.</param>
        /// <param name="args">The arguments, as the machine took them.</param>
        void RememberGivenArguments(object machine, string[] args);

        /// <summary>
        /// Notes the disk in one drive in the running settings, so the machine has it again at its next
        /// start. As with every other setting, the setup on disk changes only when it is saved.
        /// </summary>
        /// <param name="machine">The running machine.</param>
        /// <param name="entry">Its board, or null when it was attached without one.</param>
        /// <param name="slotId">The storage slot.</param>
        /// <param name="unit">The unit within the slot.</param>
        /// <param name="path">The image file or folder, or null when the drive is empty now.</param>
        /// <param name="readOnly">Whether it was mounted read-only.</param>
        /// <param name="deviceType">The device type the unit holds on a slot with device types, else null.</param>
        /// <param name="driveModel">The drive model of that type, else null.</param>
        /// <returns>False when this host keeps no settings.</returns>
        bool KeepDisk(object machine, MachineCatalogueEntry? entry, string slotId, int unit, string? path, bool readOnly, string? deviceType, string? driveModel);
    }
}
