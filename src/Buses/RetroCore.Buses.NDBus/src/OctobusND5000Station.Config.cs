//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Configuration; using RetroCore.Buses.NDBus.Configuration;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    /// <summary>
    /// The octobus ND-5000 station's configurable settings, exposed through the project's standard
    /// component-configuration contract (<see cref="IDeviceConfigurable"/>) so they can be set from
    /// an .ini script or the command line instead of from the process environment.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both settings tune the X5ACT mailbox SELF-DISCOVERY fallback - the sniff that watches for a
    /// 0xFFFF->0 doorbell write and infers the mailbox geometry from it. Both exist because that
    /// sniff can latch onto the WRONG cell (issue #56: the spurious 0x800000 -> base 0x7FFFF6
    /// trap), and both are ways of making it wait for better evidence before it commits.
    /// </para>
    /// <para>
    /// They are OFF by default on purpose. Each makes the sniff stricter, and a stricter sniff that
    /// is wrong about what it is waiting for does not fail loudly - it simply never latches, and
    /// the machine sits there looking idle. Turn one on to test a hypothesis about a specific
    /// mis-latch, not as a general precaution.
    /// </para>
    /// <para>
    /// Precedent for reaching a controller from machine-level config is already in the tree: the
    /// <c>nd500_cpu_type_and_model</c> / <c>nd500_micro_version</c> / <c>nd500_cpu_parameter</c> /
    /// <c>nd500_system_parameters</c> keys on ND100Machine are pushed into attached octobus
    /// stations by <c>ApplyNd500Identity()</c>. This is the same shape.
    /// </para>
    /// </remarks>
    public partial class OctobusND5000Station : IDeviceConfigurable
    {
        /// <summary>
        /// The settings surface. Explicit array rather than reflection, matching
        /// <c>SCSIDeviceConfig._configKeys</c>.
        /// </summary>
        private static readonly string[] s_stationConfigKeys = new string[]
        {
            "octobus_sniff_require_init",
            "octobus_sniff_repeat",
            "accp_real_guards",
            "accp_real_reply_shape"
        };

        /// <summary>
        /// When true, the X5ACT self-discovery sniff REJECTS a 0xFFFF->0 write whose extension
        /// block is all zero, so it waits for SINTRAN's real XMSINIT-initialised mailbox instead of
        /// latching an isolated cell. XMSINIT sets X5CPU (ext+8) and X5PRO (ext+0x0C); the spurious
        /// cell leaves both at 0.
        /// </summary>
        /// <remarks>
        /// Seeded from the deprecated ND5000_SNIFF_REQUIRE_INIT environment variable, then settable
        /// through the <c>octobus_sniff_require_init</c> configuration key. Resolved once into a
        /// field rather than read from the environment on every candidate write - the old code did
        /// the latter, on a path that runs for every -1 write in the window.
        /// </remarks>
        private bool SniffRequireInit =
            LegacyEnvFallback.GetFlag("ND5000_SNIFF_REQUIRE_INIT", "octobus_sniff_require_init") ?? false;

        /// <summary>
        /// Number of times an address must toggle 0xFFFF->0 before the sniff will latch it.
        /// 0 or 1 means "latch on the first toggle" (the default).
        /// </summary>
        /// <remarks>
        /// <para><b>Its original premise is refuted - see WarnIfThresholdCannotBeMet</b></para>
        /// This was added believing the real doorbell repeats while a spurious one fires once, so
        /// that requiring N toggles would let the genuine cell win. The microcode says otherwise:
        /// X5ACT is re-armed to 1, not -1, so the GENUINE cell also produces exactly one -1 to 0
        /// transition per XMSINIT. A threshold of 2 or more selects against the very cell it was
        /// meant to find, and the sniff then never latches.
        ///
        /// It is kept, and kept settable, because suppressing self-discovery on purpose is a
        /// legitimate thing to want while chasing a mis-latch. Setting 2 or more logs a warning
        /// saying exactly that.
        ///
        /// Seeded from the deprecated ND5000_SNIFF_REPEAT environment variable, then settable
        /// through the <c>octobus_sniff_repeat</c> configuration key.
        /// </remarks>
        private int SniffRepeatThreshold = ResolveSniffRepeat();

        /// <summary>
        /// Warn when a repeat threshold has been set that the genuine doorbell cannot satisfy.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a threshold of 2 or more is a trap</b></para>
        /// The fallback sniff keys on the -1 to 0 transition. Per the byte-verified microcode
        /// reference, <c>XMSINIT</c> initialises X5ACT to -1, and the microcode re-arms it by
        /// writing <b>1</b>, not -1 - microword <c>0o24722</c>'s literal 1 at <c>IDLE_2</c>, which
        /// runs BEFORE the message is consumed. So the genuine doorbell produces exactly ONE -1 to
        /// 0 transition per XMSINIT; every ring after that is 1 to 0 and does not count here.
        ///
        /// A threshold of 2 or more therefore cannot be met by the genuine doorbell, and the sniff
        /// will never latch. Nothing errors: the machine just sits looking idle. That is the worst
        /// shape a setting can have - it does not fail, it quietly answers a different question -
        /// so it is said out loud at the moment someone sets it.
        ///
        /// It is warned about rather than refused, because deliberately preventing the sniff from
        /// latching is a legitimate thing to want while investigating a mis-latch. Removing the
        /// capability would take away a diagnostic; saying what it does keeps it.
        ///
        /// The older comment on the sniff claimed the real doorbell repeats because a watchdog
        /// rings it. That was reasoning about what a watchdog ought to do, never an observation -
        /// confirmed 2026-08-26 by the session that wrote it, which could not produce a capture of
        /// a repeating transition.
        /// </remarks>
        /// <param name="threshold">
        /// The threshold just configured.
        /// </param>
        private static void WarnIfThresholdCannotBeMet(int threshold)
        {
            if (threshold < 2)
            {
                return;
            }

            Logger.Log(
                $"[config] octobus_sniff_repeat={threshold} CANNOT BE MET by the genuine X5ACT "
                + "doorbell: XMSINIT sets X5ACT to -1 and the microcode re-arms it to 1 (microword "
                + "0o24722, IDLE_2), so the -1 to 0 signature occurs ONCE per XMSINIT. The sniff "
                + "will not latch and the CPU will look idle rather than report an error. Use 0 or "
                + "1 unless you are deliberately suppressing self-discovery.",
                Logger.LogLevel.Warning);
        }

        /// <summary>
        /// Append one ACCP diagnostic line to a file, immediately, so evidence survives a run that
        /// never finishes.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a file and not the test log</b></para>
        /// The boot harness prints its ACCP diagnostics from <c>TestContext.Out</c> at named
        /// checkpoints after a command completes. When VPARP fails, the control store never loads,
        /// so the monitor retries forever and the checkpoint is NEVER REACHED - measured
        /// 2026-08-27: the test host sat at 23.8 seconds of CPU per 25 seconds of wall clock, one
        /// core pinned, for over twenty-five minutes, and printed nothing at all.
        ///
        /// So the instrument could not report on the only failure it was pointed at: the failure
        /// prevents the report. Three separate runs were spent before that was measured rather than
        /// assumed, and the tell was CPU time - a spinning process and a blocked one look identical
        /// from the outside, and neither produces output.
        ///
        /// Writing at the moment of the event removes the dependency on the run ever ending.
        /// </remarks>
        /// <param name="line">The diagnostic line to record.</param>
        private static void AppendAccpDiagnostic(string line)
        {
            try
            {
                string path = System.IO.Path.Combine(
                    System.IO.Path.GetTempPath(), "nd5000-accp-diag.log");
                System.IO.File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception)
            {
                // A diagnostic must never take down the run it is diagnosing.
            }
        }

        private static int ResolveSniffRepeat()
        {
            string? e = LegacyEnvFallback.Get("ND5000_SNIFF_REPEAT", "octobus_sniff_repeat");
            if (e != null && int.TryParse(e, out int parsed) && parsed > 1)
            {
                return parsed;
            }
            return 0;
        }

        /// <inheritdoc/>
        public string[] GetConfigKeys()
        {
            string[] copy = new string[s_stationConfigKeys.Length];
            Array.Copy(s_stationConfigKeys, copy, s_stationConfigKeys.Length);
            return copy;
        }

        /// <inheritdoc/>
        public string GetConfigValue(string key)
        {
            switch (key.ToLowerInvariant())
            {
                case "octobus_sniff_require_init":
                    return SniffRequireInit ? "on" : "off";

                case "octobus_sniff_repeat":
                    return SniffRepeatThreshold.ToString();

                case "accp_real_guards":
                    return RealAccpGuards ? "on" : "off";

                case "accp_real_reply_shape":
                    return RealFirmwareReplyShape ? "on" : "off";

                default:
                    return string.Empty;
            }
        }

        /// <inheritdoc/>
        public bool SetConfigValue(string key, string value)
        {
            switch (key.ToLowerInvariant())
            {
                case "octobus_sniff_require_init":
                    if (LegacyEnvFallback.TryParseFlag(value, out bool requireInit))
                    {
                        SniffRequireInit = requireInit;
                        return true;
                    }
                    return false;

                case "octobus_sniff_repeat":
                    // Negative is refused rather than clamped: a negative threshold is a typo, and
                    // silently turning it into "latch immediately" would be the opposite of what
                    // the person asking for a threshold wanted.
                    if (int.TryParse(value, out int repeat) && repeat >= 0)
                    {
                        SniffRepeatThreshold = repeat;
                        WarnIfThresholdCannotBeMet(repeat);
                        return true;
                    }
                    return false;

                // The two switches that put the emulated ACCP back to its pre-2026-09-18
                // behaviour, for comparing a run. Both default on (= answer like the real card).
                case "accp_real_guards":
                    if (LegacyEnvFallback.TryParseFlag(value, out bool guards))
                    {
                        RealAccpGuards = guards;
                        return true;
                    }
                    return false;

                case "accp_real_reply_shape":
                    if (LegacyEnvFallback.TryParseFlag(value, out bool shape))
                    {
                        RealFirmwareReplyShape = shape;
                        return true;
                    }
                    return false;

                default:
                    return false;
            }
        }
    }
}
