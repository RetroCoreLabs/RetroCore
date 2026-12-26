//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Commands.Abstractions;

namespace RetroCore.Commands.Registry
{
    /// <summary>
    /// Per-module runtime record held by <see cref="CommandRegistry"/>. Owns
    /// the module instance, its activation predicate, and the descriptors of
    /// all commands it contributes. The registry toggles
    /// <see cref="Active"/> in response to
    /// <see cref="ICommandContext.HostChanged"/>.
    /// </summary>
    public sealed class ModuleEntry
    {
        /// <summary>Construct a module entry.</summary>
        public ModuleEntry(
            string name,
            string description,
            string? category,
            object instance,
            Type? requireContextType,
            IReadOnlyList<string> requireCapabilities,
            ModuleActivationPredicate? customPredicate)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? string.Empty;
            Category = category;
            Instance = instance ?? throw new ArgumentNullException(nameof(instance));
            RequireContextType = requireContextType;
            RequireCapabilities = requireCapabilities ?? Array.Empty<string>();
            CustomPredicate = customPredicate;
            Commands = new List<CompiledCommand>();
            Active = false;
        }

        /// <summary>Module name.</summary>
        public string Name { get; }

        /// <summary>Module description.</summary>
        public string Description { get; }

        /// <summary>Category override for the module's commands.</summary>
        public string? Category { get; }

        /// <summary>Constructed instance of the module class.</summary>
        public object Instance { get; }

        /// <summary>Optional type the host must be assignable to.</summary>
        public Type? RequireContextType { get; }

        /// <summary>Required capability tokens (all must be present in <see cref="ICommandContext.State"/>).</summary>
        public IReadOnlyList<string> RequireCapabilities { get; }

        /// <summary>Optional custom predicate run in addition to the attribute gates.</summary>
        public ModuleActivationPredicate? CustomPredicate { get; }

        /// <summary>Mutable list of compiled commands this module contributes.</summary>
        public List<CompiledCommand> Commands { get; }

        /// <summary>Current activation state; set by the registry.</summary>
        public bool Active { get; set; }

        /// <summary>
        /// Evaluate all activation gates in <paramref name="ctx"/>. Returns
        /// <see langword="true"/> when the module should be active.
        /// </summary>
        /// <param name="ctx">Current command context.</param>
        public bool EvaluateActive(ICommandContext ctx)
        {
            if (ctx == null) return false;
            if (RequireContextType != null)
            {
                object? host = ctx.Host;
                if (host == null) return false;
                if (!RequireContextType.IsInstanceOfType(host)) return false;
            }
            for (int i = 0; i < RequireCapabilities.Count; i++)
            {
                string cap = RequireCapabilities[i];
                if (!ctx.State.TryGetValue(cap, out object? v)) return false;
                if (v is bool b && !b) return false;
            }
            if (CustomPredicate != null && !CustomPredicate(ctx)) return false;
            return true;
        }

        /// <summary>Human-readable reason why the module is inactive, for UI messaging.</summary>
        /// <param name="ctx">Current command context.</param>
        public string? InactiveReason(ICommandContext ctx)
        {
            if (ctx == null) return "No context";
            if (RequireContextType != null)
            {
                object? host = ctx.Host;
                if (host == null) return "Requires an active host of type " + RequireContextType.Name;
                if (!RequireContextType.IsInstanceOfType(host))
                {
                    return "Requires host type " + RequireContextType.Name +
                        " (current host is " + host.GetType().Name + ")";
                }
            }
            for (int i = 0; i < RequireCapabilities.Count; i++)
            {
                string cap = RequireCapabilities[i];
                if (!ctx.State.TryGetValue(cap, out object? v) || (v is bool b && !b))
                {
                    return "Requires capability '" + cap + "'";
                }
            }
            if (CustomPredicate != null && !CustomPredicate(ctx))
            {
                return "Custom activation predicate returned false";
            }
            return null;
        }
    }
}
