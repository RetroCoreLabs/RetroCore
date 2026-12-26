//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Service the Cli runtime registers per machine attach so command modules
    /// can ask "what chips are present? what CPU? which family?" without
    /// hard-coding paths to the bus or the machine.
    /// </summary>
    /// <remarks>
    /// The bootstrap publishes an instance into the runner service container
    /// on every successful attach, updates its contents during the attach
    /// transition, and clears them on detach. <see cref="ICommandContext"/>
    /// consumers reach it via
    /// <c>Services.GetService(typeof(IMachineAttachmentInfo))</c>.
    /// <para>
    /// The interface is read-only and lives in <c>Cli.Abstractions</c> so the
    /// gate evaluator in <c>Cli.Core</c> can use it without dragging in any
    /// emulation-layer types. Concrete chip-class references are passed as
    /// <see cref="Type"/> values; modules cast at the call site if they want a
    /// strongly-typed handle.
    /// </para>
    /// </remarks>
    public interface IMachineAttachmentInfo
    {
        /// <summary>
        /// CLR type of the attached machine itself, or <see langword="null"/>
        /// when no machine is attached.
        /// </summary>
        Type? MachineType { get; }

        /// <summary>
        /// CLR type of the attached machine's CPU, or <see langword="null"/>
        /// when no machine is attached. Drives the
        /// <c>cpu:TYPE-NAME</c> capability tokens published into
        /// <see cref="ICommandContext.State"/> on attach.
        /// </summary>
        Type? CpuType { get; }

        /// <summary>
        /// Value of <c>[Machine].Family</c> on the attached machine, or
        /// <see langword="null"/> when no machine is attached or the
        /// attribute / field is not declared. Drives the
        /// <c>family:FAMILY</c> capability token.
        /// </summary>
        string? MachineFamily { get; }

        /// <summary>
        /// Every distinct chip CLR type currently present on the attached
        /// machine's bus. Empty when no machine is attached. Drives the
        /// <c>chip:TYPE-NAME</c> capability tokens.
        /// </summary>
        IReadOnlyCollection<Type> ChipTypes { get; }

        /// <summary>
        /// Every distinct interface implemented by at least one chip on the
        /// attached machine's bus (only interfaces declared in the
        /// <c>RetroCore.*</c> assemblies are included to keep
        /// the set small and meaningful). Drives the
        /// <c>chip:INTERFACE-NAME</c> capability tokens — modules use
        /// e.g. <c>RequireCapabilities = new[] { "chip:ISoundChip" }</c>.
        /// </summary>
        IReadOnlyCollection<Type> ChipInterfaces { get; }

        /// <summary>
        /// Every distinct <c>[Chip].PartNumber</c> across the attached
        /// machine's chips. Exposed as a typed lookup for handlers that
        /// need to inspect part numbers; no capability token is published
        /// for part numbers (the Phase-2 audit found no
        /// <c>RequireCapabilities</c> consumers for the <c>chip-part:</c>
        /// prefix).
        /// </summary>
        IReadOnlyCollection<string> ChipPartNumbers { get; }

        /// <summary>
        /// All chip instances on the attached machine's bus. Unsorted; use
        /// <see cref="GetChips{T}"/> for typed filters.
        /// </summary>
        IReadOnlyList<object> AllChips { get; }

        /// <summary>
        /// Return every chip on the attached bus assignable to
        /// <typeparamref name="T"/>. Empty list when no machine is attached or
        /// no chip matches.
        /// </summary>
        /// <typeparam name="T">Filter type (interface or concrete chip class).</typeparam>
        IReadOnlyList<T> GetChips<T>() where T : class;

        /// <summary>
        /// Return the first chip on the attached bus assignable to
        /// <typeparamref name="T"/>, or <see langword="null"/> when none.
        /// Convenience wrapper around <see cref="GetChips{T}"/>.
        /// </summary>
        /// <typeparam name="T">Filter type (interface or concrete chip class).</typeparam>
        T? GetChip<T>() where T : class;

        /// <summary>
        /// Find a chip by its <c>[Chip].Name</c> (case-insensitive). Returns
        /// <see langword="null"/> when no chip matches.
        /// </summary>
        /// <param name="chipName">Chip name as declared in <c>[Chip(Name = "...")]</c>.</param>
        object? FindChipByName(string chipName);

        /// <summary>
        /// Return the frequency (Hz) at which the device scheduler ticks
        /// this chip, as recorded by <c>MachineBuilder</c> when the chip
        /// was registered with the scheduler. <see langword="null"/> when
        /// the chip is not on the scheduler's list.
        /// <para>
        /// Different from <c>[Chip].Frequency</c> — the latter is the chip's
        /// nominal data-sheet operating clock, while this value is the
        /// actual rate the host emulation drives the chip at. Surfaced by
        /// the Cli <c>chip.info</c> / <c>video.info</c> commands so users
        /// can see the runtime-configured rate alongside the nominal one.
        /// </para>
        /// </summary>
        /// <param name="chip">Chip instance (typically a value returned from <see cref="AllChips"/>).</param>
        double? GetScheduledFrequency(object chip);

        /// <summary>
        /// Memory-space name a chip lives in (e.g. <c>"OBIO"</c>, <c>"OBMEM"</c>,
        /// <c>"Control"</c>) on MMU-based machines, or <see langword="null"/>
        /// when the chip is not memory-mapped into any per-space slot (flat
        /// machines, port-mapped chips, or pure scheduler chips with no bus
        /// address window). Surfaced by <c>chip.list</c> as the Space column.
        /// </summary>
        /// <param name="chip">Chip instance.</param>
        string? GetChipSpaceName(object chip);
    }
}
