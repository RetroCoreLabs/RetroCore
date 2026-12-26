//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Outcome of resolving one <see cref="RetroCore.Abstractions.Machines.MachineRomAttribute"/>
    /// slot. Ordered loosely from "best" to "worst" so a resolver scanning many
    /// candidate files can keep the most informative failure.
    /// </summary>
    public enum RomSlotState
    {
        /// <summary>A candidate file was found in a declared ROM directory and passed every integrity check.</summary>
        Resolved,

        /// <summary>The bytes came from an explicit user override (CLI <c>--rom:&lt;slot&gt;</c> or <c>roms.override.json</c>); integrity checks are advisory for overrides.</summary>
        Overridden,

        /// <summary>A candidate file was found but its byte length is not in the slot's accepted <c>Sizes</c> list.</summary>
        SizeMismatch,

        /// <summary>A candidate file was found and the size was acceptable, but its MD5 is not in the slot's accepted <c>Md5</c> list.</summary>
        ChecksumMismatch,

        /// <summary>A candidate file exists but could not be read (I/O error, permissions).</summary>
        ReadError,

        /// <summary>No candidate file for this slot exists in any declared ROM directory.</summary>
        Missing,
    }

    /// <summary>
    /// The resolved state of a single ROM slot for a machine — produced by
    /// <see cref="RomManager.Resolve(System.Type,System.Collections.Generic.IReadOnlyDictionary{string,string},string)"/>
    /// and surfaced through <see cref="MachineBase.RomReport"/>. The host reads
    /// these to tell the user which ROMs are present, missing, or wrong, and to
    /// decide whether a machine can start.
    /// </summary>
    public sealed class RomSlotResult
    {
        /// <summary>Slot identifier from the declaring <c>[MachineRom]</c> attribute.</summary>
        public string Slot { get; }

        /// <summary>Resolution outcome.</summary>
        public RomSlotState State { get; }

        /// <summary>Whether the declaring slot marked itself <c>Required</c>.</summary>
        public bool Required { get; }

        /// <summary>Human-readable slot description (copied from the attribute) for UI labels.</summary>
        public string Description { get; }

        /// <summary>Absolute path of the file actually used, or <c>null</c> when nothing usable was found.</summary>
        public string? ResolvedPath { get; }

        /// <summary>The loaded ROM bytes. Never null — <see cref="Array.Empty{T}"/> when the slot is unsatisfied.</summary>
        public byte[] Data { get; }

        /// <summary>MD5 (lowercase hex) of <see cref="Data"/> when bytes were read, otherwise <c>null</c>. Handy for filling in a slot's accepted <c>Md5</c> list the first time.</summary>
        public string? Md5 { get; }

        /// <summary>Human-readable explanation of the outcome (the directories searched, the mismatch detail, etc.).</summary>
        public string Message { get; }

        /// <summary>True when the slot has usable bytes (<see cref="RomSlotState.Resolved"/> or <see cref="RomSlotState.Overridden"/>).</summary>
        public bool IsSatisfied => State == RomSlotState.Resolved || State == RomSlotState.Overridden;

        /// <summary>True when a <see cref="Required"/> slot is NOT satisfied — a condition the host must surface (the machine cannot boot).</summary>
        public bool IsCritical => Required && !IsSatisfied;

        /// <summary>Construct a slot result. All fields are immutable once set.</summary>
        public RomSlotResult(
            string slot,
            RomSlotState state,
            bool required,
            string description,
            string? resolvedPath,
            byte[] data,
            string? md5,
            string message)
        {
            Slot = slot ?? string.Empty;
            State = state;
            Required = required;
            Description = description ?? string.Empty;
            ResolvedPath = resolvedPath;
            Data = data ?? Array.Empty<byte>();
            Md5 = md5;
            Message = message ?? string.Empty;
        }
    }
}
