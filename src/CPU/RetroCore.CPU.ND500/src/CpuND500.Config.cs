//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Configuration; using RetroCore.Buses.NDBus.Configuration;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The ND-500 / ND-5000 CPU's configurable settings, exposed through the project's standard
    /// component-configuration contract (<see cref="IDeviceConfigurable"/>, lifted out of
    /// <c>ISCSIConfigurable</c>) so they can be set from an .ini script or the command line instead
    /// of from the process environment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// HOW A VALUE GETS HERE FROM AN .ini. The route already existed; nothing new was added to the
    /// command layer:
    /// <code>
    /// Config key value                DebugCommands.cs:556
    ///   -> SetConfigParam                DebugCommands.Machines.cs:160
    ///      -> machine.SetCpuConfigValue  tried FIRST, before the generic settings bag
    ///         -> ND100Machine.SetCpuConfigValue -> this
    /// </code>
    /// </para>
    /// <para>
    /// PUSH-DOWN, NOT PULL. This class never reaches upwards or sideways for a value - the machine
    /// pushes settings in. That is what lets the CPU be tested with no machine at all, and it is
    /// why none of these fields can go back to being frozen at type initialisation.
    /// </para>
    /// <para>
    /// Both settings deliberately keep the polarity of the nd500x C emulator's switches so the two
    /// emulators can still be A/B compared with the same mental model. The KEY is positive
    /// (<c>demand_segments on</c>); the deprecated ENVIRONMENT VARIABLE stays negative
    /// (<c>ND500X_NO_DEMAND_SEGMENTS=1</c> turns it off), because changing the meaning of an
    /// existing variable would silently invert behaviour for anyone still using it.
    /// </para>
    /// </remarks>
    public partial class CpuND500 : IDeviceConfigurable
    {
        /// <summary>
        /// The settings surface. Explicit array rather than reflection, matching
        /// <c>SCSIDeviceConfig._configKeys</c>: this is introspected by console commands and the
        /// Avalonia device manager, so it is a deliberate public contract.
        /// </summary>
        private static readonly string[] s_cpuConfigKeys = new string[]
        {
            "demand_segments",
            "ndix_mode",
            "trap_dispatch"
        };

        /// <inheritdoc/>
        public string[] GetConfigKeys()
        {
            string[] copy = new string[s_cpuConfigKeys.Length];
            Array.Copy(s_cpuConfigKeys, copy, s_cpuConfigKeys.Length);
            return copy;
        }

        /// <inheritdoc/>
        public string GetConfigValue(string key)
        {
            switch (key.ToLowerInvariant())
            {
                case "demand_segments":
                    return DemandSegments ? "on" : "off";

                case "ndix_mode":
                    return NdixMode ? "on" : "off";

                case "trap_dispatch":
                    return TrapDispatch ? "on" : "off";

                default:
                    return string.Empty;
            }
        }

        /// <inheritdoc/>
        public bool SetConfigValue(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "demand_segments":
                    if (LegacyEnvFallback.TryParseFlag(value, out bool demand))
                    {
                        DemandSegments = demand;
                        return true;
                    }
                    // false, not silently-off: an unparseable value is reported by the caller
                    // rather than quietly treated as a disable.
                    return false;

                case "ndix_mode":
                    // Turn on the NDIX-only demand-segment hack (AllocateBackedDataSegment). Default
                    // OFF so it never fires under real SINTRAN; an NDIX run sets ndix_mode=on.
                    if (LegacyEnvFallback.TryParseFlag(value, out bool ndix))
                    {
                        NdixMode = ndix;
                        return true;
                    }
                    return false;

                case "trap_dispatch":
                    if (LegacyEnvFallback.TryParseFlag(value, out bool dispatch))
                    {
                        TrapDispatch = dispatch;
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }
    }
}
