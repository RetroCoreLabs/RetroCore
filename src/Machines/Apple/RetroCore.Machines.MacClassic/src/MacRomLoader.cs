//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common;

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// Known Mac ROM checksums + a directory scanner that picks the right
    /// file by checksum (the first four bytes of every Apple Mac ROM are a
    /// big-endian uint32 checksum that uniquely identifies the variant).
    /// </summary>
    /// <remarks>
    /// ROM sources:
    /// <list type="bullet">
    ///   <item><description>MacROMan project — https://github.com/sentient06/MacROMan</description></item>
    ///   <item><description>Internet Archive Mac ROM archive (Aug 2011) — https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011</description></item>
    ///   <item><description>Physical Mac hardware + ROM extraction tool</description></item>
    /// </list>
    /// ROM files live under <c>Documents\RetroCore\Machines\Macintosh\ROMs\</c>
    /// by convention; the loader scans whatever directory the host passes in.
    /// </remarks>
    public static class MacRomLoader
    {
        #region Constants — known Mac ROM checksums (big-endian uint32 at offset 0)

        /// <summary>Macintosh 128K ROM checksum (64 KB).</summary>
        public const uint CHECKSUM_MAC_128K = 0x28BA61CE;
        /// <summary>Macintosh 512K ROM checksum (64 KB).</summary>
        public const uint CHECKSUM_MAC_512K = 0x28BA4E50;
        /// <summary>Macintosh Plus v1 ROM checksum (128 KB).</summary>
        public const uint CHECKSUM_MAC_PLUS_V1 = 0x4D1EEEE1;
        /// <summary>Macintosh Plus v2 ROM checksum (128 KB).</summary>
        public const uint CHECKSUM_MAC_PLUS_V2 = 0x4D1EEAE1;
        /// <summary>Macintosh Plus v3 (patched) ROM checksum (128 KB).</summary>
        public const uint CHECKSUM_MAC_PLUS_V3 = 0x4D1F8172;
        /// <summary>Macintosh SE ROM checksum (256 KB).</summary>
        public const uint CHECKSUM_MAC_SE = 0xB2E362A8;
        /// <summary>Macintosh SE FDHD ROM checksum (256 KB).</summary>
        public const uint CHECKSUM_MAC_SE_FDHD = 0xB306E171;
        /// <summary>Macintosh Classic ROM checksum (512 KB).</summary>
        public const uint CHECKSUM_MAC_CLASSIC = 0xA49F9914;
        /// <summary>Macintosh Classic II ROM checksum.</summary>
        public const uint CHECKSUM_MAC_CLASSIC_II = 0x3193670E;
        /// <summary>Macintosh II v1 ROM checksum.</summary>
        public const uint CHECKSUM_MAC_II_V1 = 0x97851DB6;
        /// <summary>Macintosh II v2 ROM checksum.</summary>
        public const uint CHECKSUM_MAC_II_V2 = 0x9779D2C4;
        /// <summary>Macintosh II FDHD / IIx / IIcx ROM checksum (256 KB).</summary>
        public const uint CHECKSUM_MAC_II_FDHD = 0x97221136;
        /// <summary>Macintosh IIci ROM checksum (512 KB, 32-bit clean).</summary>
        public const uint CHECKSUM_MAC_IIci = 0x368CADFE;
        /// <summary>Macintosh IIfx ROM checksum.</summary>
        public const uint CHECKSUM_MAC_IIfx = 0x4147DD77;
        /// <summary>Macintosh IIsi ROM checksum.</summary>
        public const uint CHECKSUM_MAC_IIsi = 0x36B7FB6C;

        #endregion Constants

        #region Nested types

        /// <summary>
        /// Describes a known Mac ROM image — checksum, file size, and a
        /// human-readable name.
        /// </summary>
        public readonly struct RomDescriptor
        {
            /// <summary>Big-endian uint32 at offset 0 of the ROM file.</summary>
            public readonly uint Checksum;

            /// <summary>Expected ROM image size in bytes.</summary>
            public readonly int Size;

            /// <summary>Human-readable name.</summary>
            public readonly string Name;

            /// <summary>Construct a ROM descriptor.</summary>
            /// <param name="checksum">Big-endian uint32 at offset 0 of the ROM file.</param>
            /// <param name="size">Expected ROM image size in bytes.</param>
            /// <param name="name">Human-readable name.</param>
            public RomDescriptor(uint checksum, int size, string name)
            {
                Checksum = checksum;
                Size = size;
                Name = name;
            }
        }

        #endregion Nested types

        #region Public methods

        /// <summary>Look up the expected checksum for a config id (Mac variant).</summary>
        /// <param name="configId">"128", "512", "Plus", "SE", etc.</param>
        /// <returns>Big-endian uint32 checksum, or 0 if the config has no known mapping.</returns>
        public static uint GetExpectedChecksum(string configId)
        {
            if (string.IsNullOrEmpty(configId)) return 0;
            string id = configId.ToUpperInvariant();
            switch (id)
            {
                case "128": return CHECKSUM_MAC_128K;
                case "512": return CHECKSUM_MAC_512K;
                case "PLUS": return CHECKSUM_MAC_PLUS_V3;
                case "SE": return CHECKSUM_MAC_SE;
                case "CLASSIC": return CHECKSUM_MAC_CLASSIC;
                default: return 0;
            }
        }

        /// <summary>Human-readable name for a known ROM checksum.</summary>
        /// <param name="checksum">Big-endian uint32 at offset 0 of the ROM file.</param>
        /// <returns>Human-readable name, or "Unknown (0xXXXXXXXX)" if unrecognised.</returns>
        public static string GetRomName(uint checksum)
        {
            if (checksum == CHECKSUM_MAC_128K) return "Macintosh 128K";
            if (checksum == CHECKSUM_MAC_512K) return "Macintosh 512K";
            if (checksum == CHECKSUM_MAC_PLUS_V1) return "Mac Plus v1";
            if (checksum == CHECKSUM_MAC_PLUS_V2) return "Mac Plus v2";
            if (checksum == CHECKSUM_MAC_PLUS_V3) return "Mac Plus v3 (patched)";
            if (checksum == CHECKSUM_MAC_SE) return "Mac SE";
            if (checksum == CHECKSUM_MAC_SE_FDHD) return "Mac SE FDHD";
            if (checksum == CHECKSUM_MAC_CLASSIC) return "Mac Classic";
            return $"Unknown (0x{checksum:X8})";
        }

        /// <summary>
        /// Scan <paramref name="romsDirectory"/> for a ROM file whose first
        /// four bytes (big-endian uint32) match <paramref name="expectedChecksum"/>.
        /// </summary>
        /// <remarks>
        /// Two files can state the same checksum: a patched ROM keeps the four bytes of the original,
        /// but its contents no longer add up to them, and the ROM's own self test then stops the
        /// start. A file whose contents add up is therefore taken before one that only states the
        /// number, whatever their names; the latter is used when there is nothing better.
        /// </remarks>
        /// <param name="romsDirectory">Directory containing candidate <c>*.rom</c> / <c>*.bin</c> files.</param>
        /// <param name="expectedChecksum">Checksum to look for (see <c>CHECKSUM_MAC_*</c> constants).</param>
        /// <param name="romData">On success, the matched ROM bytes; on failure, <c>Array.Empty</c>.</param>
        /// <returns>True when a matching ROM was located and loaded.</returns>
        public static bool TryLoadRomByChecksum(string romsDirectory, uint expectedChecksum, out byte[] romData)
        {
            romData = Array.Empty<byte>();

            if (!Directory.Exists(romsDirectory))
            {
                Logger.Log($"[MacRomLoader] ROM directory not found: {romsDirectory}",
                           Logger.LogLevel.Warning);
                return false;
            }

            string[] files = Directory.GetFiles(romsDirectory, "*.ROM");
            if (files.Length == 0)
                files = Directory.GetFiles(romsDirectory, "*.rom");
            if (files.Length == 0)
                files = Directory.GetFiles(romsDirectory, "*.bin");

            string statesItOnly = string.Empty;
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                try
                {
                    byte[] data = File.ReadAllBytes(file);
                    if (data.Length < 4) continue;

                    uint checksum = ((uint)data[0] << 24) | ((uint)data[1] << 16) |
                                    ((uint)data[2] << 8) | data[3];

                    if (checksum == expectedChecksum && SumOfContents(data) != checksum)
                    {
                        if (statesItOnly.Length == 0)
                        {
                            statesItOnly = file;
                            romData = data;
                        }
                        continue;
                    }

                    if (checksum == expectedChecksum)
                    {
                        romData = data;
                        Logger.Log($"[MacRomLoader] Found ROM: {Path.GetFileName(file)} checksum=0x{checksum:X8} size={data.Length}",
                                   Logger.LogLevel.Device);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Log($"[MacRomLoader] Error reading {file}: {ex.Message}",
                               Logger.LogLevel.Warning);
                }
            }

            if (statesItOnly.Length != 0)
            {
                Logger.Log($"[MacRomLoader] {Path.GetFileName(statesItOnly)} states checksum 0x{expectedChecksum:X8}, but its contents do not add up to it (a patched ROM?). Used, as there is no other.",
                           Logger.LogLevel.Warning);
                return true;
            }

            Logger.Log($"[MacRomLoader] No ROM with checksum 0x{expectedChecksum:X8} found in {romsDirectory}",
                       Logger.LogLevel.Warning);
            return false;
        }

        /// <summary>
        /// Adds up the contents of a ROM image: every big-endian 16-bit word after the four bytes
        /// that state the checksum, as the ROM's own self test does.
        /// </summary>
        /// <param name="romBytes">
        /// ROM image bytes.
        /// </param>
        /// <returns>
        /// The sum, which in an unchanged Macintosh ROM is the number in its first four bytes.
        /// </returns>
        public static uint SumOfContents(ReadOnlySpan<byte> romBytes)
        {
            uint sum = 0;
            for (int i = 4; i + 1 < romBytes.Length; i += 2) sum += (uint)((romBytes[i] << 8) | romBytes[i + 1]);
            return sum;
        }

        /// <summary>Compute the big-endian uint32 checksum of a ROM image.</summary>
        /// <param name="romBytes">ROM image bytes.</param>
        /// <returns>Big-endian uint32 at offset 0, or 0 if the array is too short.</returns>
        public static uint ComputeChecksum(byte[] romBytes)
        {
            if (romBytes == null || romBytes.Length < 4) return 0;
            return ((uint)romBytes[0] << 24) | ((uint)romBytes[1] << 16) |
                   ((uint)romBytes[2] << 8) | romBytes[3];
        }

        #endregion Public methods
    }
}
