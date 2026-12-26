//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// Supplies the live value set for a <c>[MachineOption]</c> whose choices are only
    /// known at runtime (e.g. the host's pcap adapters), keyed by the option's
    /// <c>MachineOptionAttribute.DynamicValues</c> source name.
    /// </summary>
    /// <returns>The current values; empty when none are available.</returns>
    public delegate IReadOnlyList<string> MachineOptionValueProvider();

    /// <summary>
    /// Host-registered registry of dynamic <c>[MachineOption]</c> value sources. Lets an
    /// option offer a runtime-populated dropdown (host adapters, attached devices, …)
    /// through the SAME generic config path as static value lists — without the machine
    /// referencing the host capability that enumerates them.
    /// </summary>
    /// <remarks>
    /// A machine declares <c>[MachineOption(Name="net-device", DynamicValues="ethernet-adapters")]</c>;
    /// the host registers a provider for <c>"ethernet-adapters"</c> at startup (e.g. returning
    /// <c>PcapEthernetBackend.ListDeviceLabels()</c>). <see cref="MachineOptionParser"/> folds
    /// the live values into the option's suggestions when it builds descriptors, so the
    /// Avalonia config window and <c>machine.info</c> both show the current choices. A
    /// dynamic-valued option is treated as free-form for validation (the value the user
    /// picks/types is always accepted), since the list can change between selection and apply.
    /// </remarks>
    public static class MachineOptionValueProviders
    {
        // ── Fields ──

        /// <summary>Providers keyed by source name.</summary>
        private static readonly Dictionary<string, MachineOptionValueProvider> Providers =
            new Dictionary<string, MachineOptionValueProvider>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Guards <see cref="Providers"/>.</summary>
        private static readonly object Gate = new object();

        // ── Public methods ──

        /// <summary>
        /// Registers (or replaces) the provider for a source key.
        /// </summary>
        /// <param name="key">The source name referenced by <c>MachineOptionAttribute.DynamicValues</c>.</param>
        /// <param name="provider">The provider that returns the current values.</param>
        public static void Register(string key, MachineOptionValueProvider provider)
        {
            if (string.IsNullOrEmpty(key) || provider == null)
            {
                return;
            }

            lock (Gate)
            {
                Providers[key] = provider;
            }
        }

        /// <summary>
        /// Returns the current values for a source key, or an empty list when no provider is
        /// registered or it throws (resolution is best-effort — a missing host capability must
        /// never break opening the config UI).
        /// </summary>
        /// <param name="key">The source name.</param>
        /// <returns>The current values, or an empty list.</returns>
        public static IReadOnlyList<string> GetValues(string? key)
        {
            if (string.IsNullOrEmpty(key))
            {
                return Array.Empty<string>();
            }

            MachineOptionValueProvider? provider;
            lock (Gate)
            {
                if (!Providers.TryGetValue(key!, out provider))
                {
                    return Array.Empty<string>();
                }
            }

            try
            {
                return provider() ?? Array.Empty<string>();
            }
            catch (Exception)
            {
                // A host capability (e.g. pcap) that errors while enumerating must not break
                // the config window — just offer no suggestions.
                return Array.Empty<string>();
            }
        }

        /// <summary>
        /// Removes all registered providers. Intended for test isolation.
        /// </summary>
        public static void Clear()
        {
            lock (Gate)
            {
                Providers.Clear();
            }
        }
    }
}
