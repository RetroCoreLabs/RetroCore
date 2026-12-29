//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Declares a user-configurable knob on a machine, surfaced by
    /// <c>machine.info</c> and consumed by <c>machine.start --args</c>
    /// through <c>IConfigurableMachine.ConfigureFromArgs</c>. Multiple
    /// attributes per class — one per option.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Pattern: a machine declares <c>[MachineOption(Name="display",
    /// Default="1024x768", Values="1024x768|1152x900|off")]</c> on its
    /// class. The reflective <c>machine.info</c> command renders these
    /// in a second table so users discover the knobs without reading
    /// source. The launcher passes <c>--args "display=1152x900 ram=128"</c>
    /// through <c>IConfigurableMachine</c> (when the machine implements
    /// it; the interface lives in <c>RetroCore.Machines.Base</c>
    /// — cref unresolved from this tier) for the actual configuration step.
    /// </para>
    /// <para>
    /// Validation: this attribute is purely declarative — it documents
    /// the legal value set but does NOT enforce it. The machine's
    /// <c>ConfigureFromArgs</c> implementation must validate parsed
    /// values against the same set. A future <c>MachineOptionParser</c>
    /// helper in <c>Machines.Base</c> can read these attributes via
    /// reflection and do the validation for the machine.
    /// </para>
    /// <para>
    /// An option can also be declared on an INTERFACE. Every machine class that implements the
    /// interface then has the option without declaring it itself, which is how an option that
    /// belongs to a capability (a machine with more than one screen) reaches every machine with
    /// that capability. <see cref="MachineOptionParser.GetOptionAttributes"/> collects both.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, AllowMultiple = true)]
    public sealed class MachineOptionAttribute : Attribute
    {
        /// <summary>Option name as the user types it after <c>--args</c>, e.g. <c>"display"</c>, <c>"ram"</c>, <c>"boot"</c>.</summary>
        public string Name { get; init; } = "";

        /// <summary>One-line user-visible description rendered in <c>machine.info</c>.</summary>
        public string Description { get; init; } = "";

        /// <summary>Default value used when the user doesn't override. Empty string = the machine picks (variant-dependent).</summary>
        public string Default { get; init; } = "";

        /// <summary>Pipe-separated list of legal values, e.g. <c>"1024x768|1152x900|off"</c>. Empty = free-form (e.g. <c>prom-env=K=V</c>).</summary>
        public string Values { get; init; } = "";

        /// <summary>
        /// A short plain-words description for each value in <see cref="Values"/>, shown next to the
        /// value in a configuration window's dropdown.
        /// </summary>
        /// <remarks>
        /// <para>Pipe-separated <c>value=text</c> pairs, for example
        /// <c>"bwtwo=Black-and-white screen|cgfour=Colour screen, 256 colours"</c>. The text runs from
        /// the first <c>=</c> to the next pipe, so it may itself hold an <c>=</c> but not a pipe.</para>
        /// <para>A value with no entry here has no description, and an entry naming a value that is
        /// not in <see cref="Values"/> is ignored. Value names match without regard to case.</para>
        /// <para>Write the text for someone who has never heard of the hardware: what the thing is
        /// and what it gives them, not its part number.</para>
        /// </remarks>
        public string ValueDescriptions { get; init; } = "";

        /// <summary>
        /// A short plain-words name for each value in <see cref="Values"/>, shown in a configuration
        /// window's dropdown in place of the value itself (<c>Telnet server</c> for
        /// <c>tcp-server</c>).
        /// </summary>
        /// <remarks>
        /// Pipe-separated <c>value=label</c> pairs, the same layout as <see cref="ValueDescriptions"/>.
        /// A value with no entry is shown as itself.
        /// </remarks>
        public string ValueLabels { get; init; } = "";

        /// <summary>
        /// The values each choice in <see cref="Values"/> needs, which makes the option a
        /// <see cref="MachineOptionKind.Choice"/>: a dropdown of the choices plus one checked field
        /// per value the picked choice needs.
        /// </summary>
        /// <remarks>
        /// <para>Pipe-separated <c>value=parameters</c> pairs; the parameters of one choice are
        /// separated by <c>;</c>, each written <c>name:Label:int:MIN:MAX</c> or
        /// <c>name:Label:text</c>, with a default after it when it can be left out (<see cref="MachineOptionParameter"/>). A choice with no entry needs
        /// no values. Example:
        /// <c>"tcp-server=port:Port number:int:1:65535|tcp-client=host:Host name:text;port:Port number:int:1:65535"</c>.</para>
        /// <para>The setting's text is the choice and its values joined by <c>:</c>
        /// (<c>tcp-client:example.org:23</c>); <see cref="MachineOptionChoiceText"/> builds it and reads
        /// it back.</para>
        /// </remarks>
        public string ValueParameters { get; init; } = "";

        /// <summary>
        /// Names a host-provided DYNAMIC value source whose choices are only known at runtime
        /// (e.g. <c>"ethernet-adapters"</c> = the host's real network adapters). This is the
        /// option's TYPE metadata: a generic config UI reads the live values for this key from
        /// <see cref="MachineOptionValueProviders"/> and offers them as suggestions, on top of
        /// any static <see cref="Values"/>. Empty = no dynamic source.
        /// </summary>
        /// <remarks>
        /// A dynamic-valued option is treated as free-form for validation (the picked / typed
        /// value is always accepted), because the available choices can change between when the
        /// UI is shown and when the option is applied. The machine declares only the key; the
        /// host registers the provider (so the machine pulls no host capability dependency).
        /// </remarks>
        public string DynamicValues { get; init; } = "";

        /// <summary>
        /// Names a ROM slot (<see cref="MachineRomAttribute.Slot"/>) whose versions this option picks
        /// between, for example <c>"chargen"</c> for a choice of character ROM.
        /// </summary>
        /// <remarks>
        /// <para>The choices are found when the options are read: <see cref="RomVariantCatalogue"/>
        /// lists the slot's usual file (the value <see cref="RomVariantCatalogue.DefaultChoice"/>)
        /// and every other version present in the machine's ROM folders, each named by its checksum
        /// (<see cref="MachineRomVariantAttribute"/>) or, for a version the machine does not know, by
        /// its file name. A configuration window shows them as a dropdown.</para>
        /// <para>Like <see cref="DynamicValues"/>, the list can change between showing it and using
        /// it (a file can be deleted), so any value passes the option check and the machine itself
        /// says, in plain words, when the chosen file is not there
        /// (<see cref="RomVariantCatalogue.Find"/>). Empty = not a ROM choice.</para>
        /// </remarks>
        public string RomVariants { get; init; } = "";

        /// <summary>True when the option can repeat (e.g. <c>prom-env</c>). Default false.</summary>
        public bool Repeatable { get; init; } = false;

        /// <summary>
        /// UI editor hint for a generic configuration window. Defaults to
        /// <see cref="MachineOptionKind.Auto"/>, which means "infer from the other
        /// fields": a non-empty <see cref="Values"/> renders a dropdown, an empty
        /// <see cref="Values"/> renders a free-form text box, and
        /// <see cref="Repeatable"/> renders a list editor. Set this explicitly only
        /// when the inference is wrong (e.g. a free-form numeric or a boolean toggle).
        /// </summary>
        public MachineOptionKind Kind { get; init; } = MachineOptionKind.Auto;

        /// <summary>
        /// Inclusive lower bound for <see cref="MachineOptionKind.Int"/> options.
        /// Ignored for other kinds. Defaults to <see cref="long.MinValue"/> = unbounded.
        /// </summary>
        public long Min { get; init; } = long.MinValue;

        /// <summary>
        /// Inclusive upper bound for <see cref="MachineOptionKind.Int"/> options.
        /// Ignored for other kinds. Defaults to <see cref="long.MaxValue"/> = unbounded.
        /// </summary>
        public long Max { get; init; } = long.MaxValue;

        /// <summary>
        /// Whether changing this option needs the machine to be recreated/rebooted to
        /// take effect. Defaults to <c>true</c> because every option shipped so far
        /// (ram, display, rom, boot, app) is sampled at boot. A future host may apply
        /// options with <c>RequiresReset = false</c> live, without a reboot.
        /// </summary>
        public bool RequiresReset { get; init; } = true;

        /// <summary>
        /// True on a model that does not have the option its base class declares: a SPARCstation IPC
        /// has two card slots where the SPARCstation 2 has three. The option is then not there at all.
        /// </summary>
        public bool NotOnThisModel { get; init; }

        /// <summary>
        /// The page of the settings window the option is shown on. Defaults to
        /// <see cref="MachineOptionTab.General"/>, so an option that names no page still shows.
        /// </summary>
        /// <remarks>
        /// Only where the option is shown; the command line, the <c>.ini</c> file and
        /// <c>machine.info</c> read it the same on every page.
        /// </remarks>
        public MachineOptionTab Tab { get; init; } = MachineOptionTab.General;

        /// <summary>
        /// A type that checks one value of the option: an <see cref="IMachineOptionValueCheck"/>
        /// with a public constructor taking nothing, or null for none.
        /// </summary>
        /// <remarks>
        /// For a value whose reader lives in a package this one cannot reference: the port
        /// forwards of the NAT (<see cref="MachineOptionKind.PortForwards"/>) are read by the
        /// NAT's own reader, so the reader exists once and every check uses it.
        /// </remarks>
        public Type? ValueCheck { get; init; }
    }
}
