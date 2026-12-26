//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;
using RetroCore.Hosting.Machines.Wasm;

namespace RetroCore.Web
{
    /// <summary>
    /// Build / version facts surfaced in the About box, read from assembly metadata at runtime (no
    /// hard-coded strings): the app version from the assembly version, the build configuration from the
    /// SDK-generated <see cref="AssemblyConfigurationAttribute"/>, and the build timestamp from the
    /// <c>BuildTimestamp</c> <see cref="AssemblyMetadataAttribute"/> the .csproj embeds at build time.
    /// </summary>
    public static class BuildInfo
    {
        /// <summary>The Blazor app assembly (source of the build facts).</summary>
        private static readonly Assembly App = typeof(BuildInfo).Assembly;

        /// <summary>App version from the assembly's version metadata (e.g. <c>1.0.0.0</c>).</summary>
        public static string Version
        {
            get
            {
                Version? v = App.GetName().Version;
                return v != null ? v.ToString() : "?";
            }
        }

        /// <summary>Build configuration (<c>Debug</c> / <c>Release</c>) from the SDK-emitted attribute.</summary>
        public static string Configuration
        {
            get
            {
                AssemblyConfigurationAttribute? a = App.GetCustomAttribute<AssemblyConfigurationAttribute>();
                return a != null && !string.IsNullOrEmpty(a.Configuration) ? a.Configuration : "?";
            }
        }

        /// <summary>Build timestamp embedded by the .csproj (<c>BuildTimestamp</c> assembly metadata).</summary>
        public static string BuildTime
        {
            get
            {
                // No foreach (project rule): scan the metadata attributes with an indexed loop.
                object[] metas = App.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false);
                for (int i = 0; i < metas.Length; i++)
                {
                    if (metas[i] is AssemblyMetadataAttribute m
                        && string.Equals(m.Key, "BuildTimestamp", StringComparison.Ordinal))
                    {
                        return m.Value ?? "?";
                    }
                }
                return "?";
            }
        }

        /// <summary>
        /// The assembly version of the package that defines the given machine type (its emulation
        /// package's version), or <c>"?"</c> when the type cannot be resolved.
        /// </summary>
        /// <param name="machineTypeFullName">The machine's fully-qualified type name.</param>
        /// <returns>The defining assembly's version string.</returns>
        public static string MachineVersion(string machineTypeFullName)
        {
            Type? type = WasmMachineFactory.ResolveType(machineTypeFullName);
            Version? v = type?.Assembly.GetName().Version;
            return v != null ? v.ToString() : "?";
        }
    }
}
