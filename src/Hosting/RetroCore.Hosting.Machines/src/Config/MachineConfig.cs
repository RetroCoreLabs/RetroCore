//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// Per-machine configuration, stored as <c>ROOT/Machines/&lt;folder&gt;/config.json</c>.
    /// </summary>
    /// <remarks>
    /// Sits beside the machine's <c>Nvram/</c> and <c>ROMs/</c> folders under the same machine home.
    /// Each section is nullable: present means "override the global default for this machine", absent
    /// means "inherit the global value". Also captures per-machine runtime state (mounted images, the
    /// inserted cartridge) so a machine comes back the way it was left.
    /// </remarks>
    public sealed class MachineConfig
    {
        /// <summary>
        /// Gets or sets the name of the setup this file is, as the user typed it ("OS/2 Warp 3"),
        /// or <c>null</c> in a file that is not a setup.
        /// </summary>
        /// <remarks>
        /// A setup is a saved, named version of one machine model, kept in
        /// <c>Machines/&lt;folder&gt;/Setups/&lt;model&gt;/&lt;name&gt;/setup.json</c> (see
        /// <see cref="MachineSetupStore"/>). The folder name may differ from this name, because a
        /// folder name cannot hold every character a name can.
        /// </remarks>
        /// <value>
        /// The setup's name.
        /// </value>
        public string? Name { get; set; }

        /// <summary>
        /// Gets or sets the id of the machine model the setup belongs to (<c>pcat486-cs4031</c>), or
        /// <c>null</c> in a file that is not a setup. A setup of another model is refused.
        /// </summary>
        /// <value>
        /// The model id.
        /// </value>
        public string? Model { get; set; }

        /// <summary>
        /// Gets or sets an optional one-line description of the setup ("PC-DOS 3.30 from floppy,
        /// 10 MB hard disk type 1").
        /// </summary>
        /// <value>
        /// The description, or <c>null</c>.
        /// </value>
        public string? Description { get; set; }

        /// <summary>
        /// Gets or sets the ROM files this setup uses, by ROM slot (<c>{ "bios": "sweep_award286.rom" }</c>),
        /// or <c>null</c> when the setup names none and the machine's normal ROM choice is used.
        /// </summary>
        /// <remarks>
        /// A plain file name is looked up in the machine's <c>ROMs</c> folder; a file from
        /// elsewhere is kept as a full path. The files are never copied. Loading the setup writes
        /// these into the model's section of <c>roms.override.json</c>, the file the ROM manager
        /// already reads when the machine is built (Ronny's decision 3, 2026-11-18).
        /// </remarks>
        /// <value>
        /// Slot to ROM file.
        /// </value>
        public Dictionary<string, string>? Roms { get; set; }

        /// <summary>
        /// Gets or sets the per-machine input override (gamepad bindings), or <c>null</c> to inherit.
        /// </summary>
        /// <value>
        /// The input override section.
        /// </value>
        public InputConfig? Input { get; set; }

        /// <summary>
        /// Gets or sets the captured storage mounts, or <c>null</c> when none were saved.
        /// </summary>
        /// <value>
        /// The storage section.
        /// </value>
        public StorageConfig? Storage { get; set; }

        /// <summary>
        /// Gets or sets the path of the inserted cartridge, or <c>null</c> when none.
        /// </summary>
        /// <value>
        /// The cartridge image path.
        /// </value>
        public string? Cartridge { get; set; }

        /// <summary>
        /// Gets or sets the chosen values for the machine's declared
        /// <c>[MachineOption]</c> knobs, keyed by option name, or <c>null</c> when
        /// the user has never opened the config window for this machine.
        /// </summary>
        /// <remarks>
        /// A repeatable option carries its multiple values joined with the newline
        /// separator (<see cref="RetroCore.Abstractions.Machines.MachineOptionParser.RepeatableSeparator"/>).
        /// On boot the host feeds these through <c>MachineOptionParser.BuildArgs</c>
        /// into the machine's <c>ConfigureFromArgs</c> so the machine comes back
        /// configured the way it was left.
        /// </remarks>
        /// <value>
        /// The per-option chosen values.
        /// </value>
        public Dictionary<string, string>? Options { get; set; }

        /// <summary>
        /// Gets or sets what each of the machine's console ports is connected to, keyed by port
        /// name (<c>serial0</c>), or <c>null</c> when none has ever been configured.
        /// </summary>
        /// <remarks>
        /// Edited by the Serial Ports window and applied on machine start for each binding whose
        /// <c>AutoAttach</c> is set. The binding is stored as fields rather than as a
        /// <c>console.attach</c> spec string so a field added later reads back cleanly; the spec
        /// is derived from it when the transport is built.
        /// </remarks>
        /// <value>
        /// The per-port bindings.
        /// </value>
        public Dictionary<string, RetroCore.Hosting.Machines.Console.PortBinding>? Ports { get; set; }

        /// <summary>
        /// Gets or sets the machine's ISA card list: one entry per fitted slot, with the card,
        /// the jumpers that differ from the factory setting, and what each of its serial ports is
        /// connected to. Null when it was never saved; the machine then has its default cards.
        /// </summary>
        /// <remarks>
        /// Written by the configuration window's Cards section (ISA design, phase 2). An empty
        /// list is a saved list too: every slot empty. On boot the host turns it into the
        /// machine's own card arguments (<c>IsaCardSetup.ArgsForSaved</c>) after the options.
        /// </remarks>
        /// <value>
        /// The saved slots.
        /// </value>
        public List<global::RetroCore.Buses.Isa.IsaSlotEntry>? IsaSlots { get; set; }

        /// <summary>
        /// Gets or sets the version of the card list form <see cref="IsaSlots"/> was saved in
        /// (<c>IsaCardSetup.CurrentListVersion</c>), or null for a list saved before
        /// 2026-11-18, which had none.
        /// </summary>
        /// <remarks>
        /// A list with the version is kept exactly as saved, with any number of disk cards; one
        /// without it that names none of the cards that were once on the board gets them back
        /// (<c>IsaCardSetup.FromEntries</c>).
        /// </remarks>
        /// <value>
        /// The version, or null.
        /// </value>
        public int? IsaSlotsVersion { get; set; }

        /// <summary>
        /// Gets or sets the machine's printer port settings: per port, the printer model and its
        /// outputs (raw byte file, PDF folder). Null when they were never saved; the ports then
        /// keep their own model and no output but the printer window.
        /// </summary>
        /// <remarks>
        /// Written by the configuration window's Printers section. On boot the host sets the ports
        /// up with <c>PrinterPortSettings.ApplyAll</c>, the same code the
        /// <c>machine.print.setup</c> command uses.
        /// </remarks>
        /// <value>
        /// The saved port settings.
        /// </value>
        public List<RetroCore.Abstractions.Printing.PrinterPortSettings>? Printers { get; set; }

        /// <summary>
        /// Gets or sets the machine's controller port settings: per joystick, paddle or other
        /// controller port, where its input comes from and how a game pad or the keyboard drives
        /// it. Null when they were never saved; the ports then keep their default mapping (or the
        /// old <see cref="InputConfig.Joysticks"/> pad choices, see <c>LegacyJoystickSettings</c> in the RetroCore window program).
        /// </summary>
        /// <remarks>
        /// Written by the configuration window's Controllers section and the Joysticks window. On
        /// boot the host sets the ports up with the shared <c>ControllerSettingsKeeper</c>, the same
        /// code the <c>machine.controller.setup</c> command uses.
        /// </remarks>
        /// <value>
        /// The saved port settings.
        /// </value>
        public List<RetroCore.Abstractions.Controllers.ControllerPortSettings>? Controllers { get; set; }

        /// <summary>
        /// Gets or sets the machine's keyboard joystick switch, or null when it was never saved
        /// (the switch then starts off).
        /// </summary>
        /// <value>
        /// True when the keyboard joystick was on.
        /// </value>
        public bool? KeyboardJoystick { get; set; }

        /// <summary>
        /// Gets or sets the per-machine Econet networking (AUN over UDP), or <c>null</c> when the
        /// machine has no Econet or it has never been configured.
        /// </summary>
        /// <value>
        /// The Econet networking section.
        /// </value>
        public EconetConfig? Econet { get; set; }

        /// <summary>
        /// Gets or sets the machine's own persisted state — the dotted key/value
        /// pairs a machine writes through <c>MachineBase.WritePersistentState</c>
        /// (for example the IEC device map, <c>iec.8 = lle1571</c>), or <c>null</c>
        /// when the machine has never persisted any.
        /// </summary>
        /// <remarks>
        /// The machine owns this schema; the host only round-trips the strings. On
        /// attach the host feeds these into <c>MachineBase.LoadPersistentState</c>
        /// before restoring disk mounts, so a declared device exists before media
        /// is mounted into it. Hand-editable — this is what makes declarative bus
        /// seeding (Option C) fall out for free.
        /// </remarks>
        /// <value>
        /// The per-machine persisted key/value state.
        /// </value>
        public Dictionary<string, string>? State { get; set; }

        /// <summary>
        /// Gets or sets the catch-all bag of keys written by a newer build, preserved across saves.
        /// </summary>
        /// <value>
        /// Unknown JSON members not mapped to a property.
        /// </value>
        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Extra { get; set; }
    }
}
