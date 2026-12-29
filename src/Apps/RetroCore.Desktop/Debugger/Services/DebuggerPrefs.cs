using System;
using System.IO;
using System.Text.Json;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// Persisted debugger window preferences: the last layout preset, restored on relaunch
    /// (UI-spec §8.3).
    /// </summary>
    /// <remarks>
    /// <para>This is the lightweight persistence: the preset name only. Full named-layout
    /// serialization of the entire Dock tree (the Layouts flyout) via
    /// <c>Dock.Serializer.SystemTextJson</c> is a later step; it needs the panel view models to be
    /// reconstructable by the dockable locator on deserialize. Stored as JSON under
    /// <c>{ApplicationData}/RetroCore/Debugger/prefs.json</c>; all I/O is best-effort (a missing or
    /// corrupt file just yields defaults).</para>
    /// <para><b>No theme here.</b> The file used to carry a <c>Theme</c> key as well. The app has one
    /// theme, owned by <see cref="RetroCore.Desktop.Themes.ThemeManager"/> and picked in
    /// Preferences, so the debugger keeps none of its own. An old file with that key still loads:
    /// System.Text.Json skips a member that has no property, and the next save writes the preset
    /// only, so the key drops out.</para>
    /// </remarks>
    public sealed class DebuggerPrefs
    {
        /// <summary>The last active layout preset (<c>source</c> / <c>disasm</c> / <c>memory</c> / <c>triage</c>).</summary>
        public string Preset { get; set; } = "source";

        /// <summary>
        /// Gets or sets the folder this process keeps the debugger's settings and saved layouts in, or
        /// <c>null</c> for the user's own. A test run gives a temporary one: every debugger window writes
        /// its settings when it closes, whoever opened it.
        /// </summary>
        public static string? DirectoryForThisProcess { get; set; }

        /// <summary>
        /// Loads the saved preferences from the user's app-data folder, or defaults when none exist
        /// or the file is unreadable.
        /// </summary>
        /// <returns>
        /// The loaded (or default) preferences.
        /// </returns>
        public static DebuggerPrefs Load()
        {
            return Load(DefaultDirectory());
        }

        /// <summary>
        /// Loads the preferences file from a given folder, or defaults when none exists there or the
        /// file is unreadable.
        /// </summary>
        /// <param name="directory">
        /// The folder that holds <c>prefs.json</c>.
        /// </param>
        /// <returns>
        /// The loaded (or default) preferences.
        /// </returns>
        public static DebuggerPrefs Load(string directory)
        {
            try
            {
                string path = Path.Combine(directory, "prefs.json");
                if (File.Exists(path))
                {
                    return JsonSerializer.Deserialize<DebuggerPrefs>(File.ReadAllText(path)) ?? new DebuggerPrefs();
                }
            }
            catch
            {
                // Best-effort: fall through to defaults on any read / parse error.
            }

            return new DebuggerPrefs();
        }

        /// <summary>
        /// Saves the current preferences to the user's app-data folder (best-effort).
        /// </summary>
        public void Save()
        {
            Save(DefaultDirectory());
        }

        /// <summary>
        /// Saves the current preferences to a given folder (best-effort).
        /// </summary>
        /// <param name="directory">
        /// The folder to write <c>prefs.json</c> into; created when missing.
        /// </param>
        public void Save(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "prefs.json"), JsonSerializer.Serialize(this));
            }
            catch
            {
                // Best-effort: a failed save just means the setting is forgotten.
            }
        }

        /// <summary>
        /// The debugger's folder: <see cref="DirectoryForThisProcess"/> when one is given, else the one
        /// under the user's app-data folder.
        /// </summary>
        /// <returns>
        /// <c>{ApplicationData}/RetroCore/Debugger</c>.
        /// </returns>
        public static string DefaultDirectory()
        {
            return DirectoryForThisProcess ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "RetroCore",
                "Debugger");
        }
    }
}
