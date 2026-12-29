//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

using PortAudioSharp;

using RetroCore.Abstractions.Paths;
using RetroCore.Common;

namespace RetroCore.Desktop.Audio
{
    /// <summary>
    /// Finds the native PortAudio library for the PortAudioSharp binding.
    /// </summary>
    /// <remarks>
    /// The PortAudioSharp package carries the library inside its DLL. Its own
    /// <c>PortAudio.LoadNativeLibrary</c> unpacks it beside that DLL, and in a one-file program, where
    /// the DLL has no folder, into the folder the program was started from (seen 2026-12-29: a
    /// <c>libportaudio.so</c> in whatever folder the user stood in). So that method is not called:
    /// this class unpacks the file into <see cref="Folder"/> and gives it to the binding.
    /// </remarks>
    public static class PortAudioLibrary
    {
        /// <summary>The name in the binding's <c>DllImport</c>.</summary>
        private const string ImportName = "portaudio";

        /// <summary>
        /// The library's name in the packages of Debian and Ubuntu, used where the packed file does not
        /// load: it is for x64 only.
        /// </summary>
        private const string LinuxPackageName = "libportaudio.so.2";

        private static readonly object _gate = new object();
        private static bool _resolverSet;
        private static IntPtr _handle;

        /// <summary>
        /// Gets the folder the packed library is written into: <c>Native</c> in the cache folder, where
        /// everything may be deleted at any time and is made again.
        /// </summary>
        public static string Folder => Path.Combine(RetroCorePaths.GetCacheRoot(), "Native");

        /// <summary>
        /// Makes the binding use this class. Call it before the first PortAudio call; again is harmless.
        /// </summary>
        public static void Prepare()
        {
            lock (_gate)
            {
                if (_resolverSet) return;
                NativeLibrary.SetDllImportResolver(typeof(PortAudio).Assembly, Resolve);
                _resolverSet = true;
            }
        }

        /// <summary>
        /// Writes the library for this system into a folder, unless the same file is there already.
        /// </summary>
        /// <param name="folder">The folder; made when it is missing.</param>
        /// <returns>The full path of the file, or null when the package has none for this system.</returns>
        public static string? Unpack(string folder)
        {
            string fileName = OperatingSystem.IsWindows() ? "portaudio.dll"
                : OperatingSystem.IsMacOS() ? "libportaudio.dylib"
                : "libportaudio.so";
            using System.IO.Stream? packed = typeof(PortAudio).Assembly.GetManifestResourceStream("PortAudioSharp." + fileName);
            if (packed == null) return null;

            byte[] contents = new byte[packed.Length];
            packed.ReadExactly(contents);
            string path = Path.Combine(folder, fileName);
            // Compared, not only looked for: another version of the package has another file.
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(contents))
            {
                Directory.CreateDirectory(folder);
                WholeFile.Write(path, contents);
            }
            return path;
        }

        private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (name != ImportName) return IntPtr.Zero;
            lock (_gate)
            {
                if (_handle == IntPtr.Zero) _handle = Load(assembly, searchPath);
                // Zero: .NET searches by itself and throws its own error, which the sound output reports.
                return _handle;
            }
        }

        private static IntPtr Load(Assembly assembly, DllImportSearchPath? searchPath)
        {
            // Windows: the program has a portaudio.dll of its own (NativeLibs), inside the one file.
            if (OperatingSystem.IsWindows() && NativeLibrary.TryLoad(ImportName, assembly, searchPath, out IntPtr own)) return own;
            try
            {
                string? path = Unpack(Folder);
                if (path != null && NativeLibrary.TryLoad(path, out IntPtr packed)) return packed;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // A cache folder that cannot be written: the system's own library may still be there.
                Logger.Log("[PortAudio] the library could not be written: " + ex.Message, Logger.LogLevel.Warning);
            }
            return SystemLibrary.TryLoad(assembly, ImportName, searchPath, LinuxPackageName, out IntPtr system) ? system : IntPtr.Zero;
        }
    }
}
