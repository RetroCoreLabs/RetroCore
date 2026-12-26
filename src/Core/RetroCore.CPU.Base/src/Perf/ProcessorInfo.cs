//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace RetroCore.CPU.Base.Perf
{
    /// <summary>
    /// Resolves a stable CPU-model identifier for the host processor — used by
    /// <see cref="PerfRecorder"/> to filter perf history by <i>hardware</i> rather than
    /// by machine name. Hostnames change when a developer renames their laptop or when
    /// a build-agent pool reimages a VM, but the CPU model stays the same and that is
    /// what determines emulator throughput.
    ///
    /// Returns the vendor brand string trimmed and whitespace-collapsed so matches are
    /// exact. Typical results:
    /// <list type="bullet">
    ///   <item><description>Windows (Intel):   <c>Intel(R) Core(TM) i7-12700 CPU @ 2.10GHz</c></description></item>
    ///   <item><description>Windows (AMD):     <c>AMD Ryzen 9 5900X 12-Core Processor</c></description></item>
    ///   <item><description>Linux:             <c>Intel(R) Xeon(R) Platinum 8375C CPU @ 2.90GHz</c></description></item>
    ///   <item><description>macOS (Apple Si.): <c>Apple M2</c> / <c>Apple M2 Pro</c> / <c>Apple M3 Max</c></description></item>
    ///   <item><description>Unknown host:      <c>Unknown</c></description></item>
    /// </list>
    /// </summary>
    public static class ProcessorInfo
    {
        private static string? s_cached;

        /// <summary>
        /// Returns the current machine's processor identifier. First call performs the
        /// detection (registry / /proc/cpuinfo / sysctl depending on OS) and the result
        /// is cached for the process lifetime — it does not change between runs.
        /// </summary>
        public static string GetIdentifier()
        {
            if (s_cached != null) return s_cached;
            s_cached = Normalize(Detect());
            return s_cached;
        }

        private static string Detect()
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    return DetectWindows();
                }
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                {
                    return DetectLinux();
                }
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                {
                    return DetectMacOs();
                }
            }
            catch
            {
                // Any probe failure falls through to "Unknown".
            }
            return "Unknown";
        }

        // ── Windows: registry HKLM\HARDWARE\DESCRIPTION\System\CentralProcessor\0\ProcessorNameString ──

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static string DetectWindows()
        {
            // Using Microsoft.Win32.Registry directly avoids taking a dependency on
            // System.Management / WMI. The registry path is populated by the firmware
            // at boot and is available to any user without elevation.
            using Microsoft.Win32.RegistryKey? key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key == null) return "Unknown";
            object? name = key.GetValue("ProcessorNameString");
            return name?.ToString() ?? "Unknown";
        }

        // ── Linux: first "model name" line in /proc/cpuinfo ──

        private static string DetectLinux()
        {
            string? path = "/proc/cpuinfo";
            if (!File.Exists(path)) return "Unknown";
            foreach (string line in File.ReadLines(path))
            {
                int colon = line.IndexOf(':');
                if (colon < 0) continue;
                string key = line.Substring(0, colon).Trim();
                if (string.Equals(key, "model name", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(key, "Processor", StringComparison.OrdinalIgnoreCase))
                {
                    return line.Substring(colon + 1).Trim();
                }
            }
            return "Unknown";
        }

        // ── macOS: sysctl machdep.cpu.brand_string (Intel macs) or hw.model for Apple Silicon ──

        private static string DetectMacOs()
        {
            string? brand = RunSysctl("machdep.cpu.brand_string");
            if (!string.IsNullOrEmpty(brand)) return brand!;
            string? hwModel = RunSysctl("hw.model");
            if (!string.IsNullOrEmpty(hwModel)) return hwModel!;
            return "Unknown";
        }

        private static string? RunSysctl(string key)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("sysctl", "-n " + key)
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                using Process? p = Process.Start(psi);
                if (p == null) return null;
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(2000);
                return output.Trim();
            }
            catch
            {
                return null;
            }
        }

        private static string Normalize(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Unknown";
            StringBuilder sb = new StringBuilder(raw.Length);
            bool inWhitespace = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (char.IsWhiteSpace(c))
                {
                    if (!inWhitespace && sb.Length > 0)
                    {
                        sb.Append(' ');
                        inWhitespace = true;
                    }
                }
                else
                {
                    sb.Append(c);
                    inWhitespace = false;
                }
            }
            if (sb.Length == 0) return "Unknown";
            if (sb[sb.Length - 1] == ' ') sb.Length--;
            return sb.ToString();
        }
    }
}
