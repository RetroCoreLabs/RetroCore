//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability for a machine that can load a program image straight into
    /// memory and optionally start it (Commodore <c>.prg</c>, CP/M <c>.com</c>, raw
    /// <c>.bin</c>, etc.).
    /// </summary>
    /// <remarks>
    /// This is distinct from <see cref="ICartridgeMachine"/> (which remaps hardware)
    /// and from <c>IStorageMountable</c> (which inserts media into a controller and
    /// is read by the guest's own DOS). A "program" is loaded by the host directly
    /// into RAM, bypassing any drive — the fast path for the classic
    /// drag-a-<c>.prg</c>-onto-the-window workflow.
    ///
    /// The image's own header decides where it lands:
    ///  - a Commodore PRG carries a 2-byte little-endian load address followed by the data.
    ///  - other formats define their own convention.
    ///
    /// The host classifies a dropped file against <see cref="ProgramFileExtensions"/>
    /// and then calls <see cref="LoadProgramFile"/>; generic runners may call
    /// <see cref="LoadProgram"/> with bytes they already hold.
    /// </remarks>
    public interface IProgramLoadable
    {
        /// <summary>
        /// Gets the file extensions accepted as loadable program images (for the host's file picker
        /// and drag-drop classification).
        /// </summary>
        /// <value>
        /// Extensions including the leading dot, for example <c>.prg</c>.
        /// </value>
        string[] ProgramFileExtensions { get; }

        /// <summary>
        /// Loads a program image into memory and optionally starts it.
        /// </summary>
        /// <remarks>
        /// The machine interprets <paramref name="data"/> according to its program
        /// format (for the C64 a PRG: 2-byte little-endian load address + data) and
        /// DMAs it into RAM. When <paramref name="autoRun"/> is set and the image is
        /// auto-runnable (a BASIC program for the C64), the machine also kicks it off.
        /// </remarks>
        /// <param name="data">
        /// The raw program image, including any format header.
        /// </param>
        /// <param name="autoRun">
        /// <c>true</c> to start the program after loading (when the format allows it).
        /// </param>
        /// <returns>
        /// <c>true</c> when the image was recognised and loaded; <c>false</c> otherwise.
        /// </returns>
        bool LoadProgram(byte[] data, bool autoRun);

        /// <summary>
        /// Reads a program image from a file and loads it via <see cref="LoadProgram"/>.
        /// </summary>
        /// <remarks>
        /// Default implementation: reads the whole file and delegates to
        /// <see cref="LoadProgram"/>. A machine only overrides this when it needs to
        /// inspect the path (for example to honour a filename convention).
        /// </remarks>
        /// <param name="path">
        /// Path to the program image.
        /// </param>
        /// <param name="autoRun">
        /// <c>true</c> to start the program after loading (when the format allows it).
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was read and loaded; <c>false</c> when it could not be read or recognised.
        /// </returns>
        bool LoadProgramFile(string path, bool autoRun)
        {
            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (IOException)
            {
                return false;
            }
            catch (System.UnauthorizedAccessException)
            {
                return false;
            }

            return LoadProgram(data, autoRun);
        }

        /// <summary>
        /// Loads a program file as <see cref="LoadProgramFile"/> does, and tells why when it cannot.
        /// </summary>
        /// <remarks>
        /// A machine that knows the reason (a wrong check sum, a program for another processor, no memory at the
        /// address) gives it by overriding this, or by an <see cref="InvalidDataException"/> or a
        /// <see cref="System.InvalidOperationException"/> from the load.
        /// </remarks>
        /// <param name="path">
        /// Path to the program file.
        /// </param>
        /// <param name="autoRun">
        /// <c>true</c> to start the program after loading (when the format allows it).
        /// </param>
        /// <param name="problem">
        /// Why the file was not loaded. When it was loaded: empty, or what the user must know about the file that
        /// was loaded, in whole sentences (a saved game loaded without an add-on it was saved with).
        /// <see cref="ProgramFileLoader"/> hands that on as the note of the load.
        /// </param>
        /// <returns>
        /// <c>true</c> when the file was loaded.
        /// </returns>
        bool TryLoadProgramFile(string path, bool autoRun, out string problem)
        {
            problem = string.Empty;
            string reason = string.Empty;
            try
            {
                if (LoadProgramFile(path, autoRun)) return true;
            }
            catch (InvalidDataException ex)
            {
                reason = ". " + ex.Message;
            }
            catch (System.InvalidOperationException ex)
            {
                reason = ". " + ex.Message;
            }
            problem = "Failed to load program: " + path + reason;
            return false;
        }
    }
}
