using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace RetroCore.Desktop.Debugger.Services
{
    /// <summary>
    /// One user-saved layout (UI-spec §8.3): a name plus the preset it restores.
    /// </summary>
    /// <remarks>
    /// <para>This is the reliable layout-persistence model: a saved layout captures the active
    /// <b>preset</b>, not an arbitrary serialized Dock tree. Full Dock-JSON serialization of
    /// arbitrary rearrangements is a separate effort (it needs the panel view models to be
    /// reconstructable by the dockable locator on deserialize — they currently require a DapSession).</para>
    /// <para><b>No theme here.</b> A layout used to carry a <c>Theme</c> too, and applying the layout
    /// switched the whole app's theme. The app has one theme, picked in Preferences, so a layout no
    /// longer records or restores one. Layout files saved before this still load: System.Text.Json
    /// skips the <c>Theme</c> member, and a layout saved again is written without it.</para>
    /// </remarks>
    public sealed class SavedLayout
    {
        /// <summary>Stable id (file name).</summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>Display name.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>The base preset (<c>source</c> / <c>disasm</c> / <c>memory</c> / <c>triage</c>).</summary>
        public string Preset { get; set; } = "source";
    }

    /// <summary>
    /// Manages named user layouts as JSON files under the app-data dir (UI-spec §8.3, the Layouts ▾
    /// flyout). All I/O is best-effort.
    /// </summary>
    public sealed class LayoutService
    {
        /// <summary>The folder the layout files live in.</summary>
        private readonly string _directory;

        /// <summary>
        /// Creates a layout store over the user's app-data folder
        /// (<c>{ApplicationData}/RetroCore/Debugger/Layouts</c>).
        /// </summary>
        public LayoutService()
            : this(Path.Combine(DebuggerPrefs.DefaultDirectory(), "Layouts"))
        {
        }

        /// <summary>
        /// Creates a layout store over a given folder.
        /// </summary>
        /// <param name="directory">
        /// The folder that holds one JSON file per layout; created when first needed.
        /// </param>
        public LayoutService(string directory)
        {
            _directory = directory;
        }

        /// <summary>
        /// Lists the saved layouts (newest-named first is not guaranteed; ordered by file enumeration).
        /// </summary>
        /// <returns>
        /// The saved layouts.
        /// </returns>
        public IReadOnlyList<SavedLayout> List()
        {
            List<SavedLayout> result = new List<SavedLayout>();
            try
            {
                string dir = Dir();
                string[] files = Directory.GetFiles(dir, "*.json");
                for (int i = 0; i < files.Length; i++)
                {
                    try
                    {
                        SavedLayout? layout = JsonSerializer.Deserialize<SavedLayout>(File.ReadAllText(files[i]));
                        if (layout != null)
                        {
                            result.Add(layout);
                        }
                    }
                    catch
                    {
                        // Skip a corrupt entry.
                    }
                }
            }
            catch
            {
                // No directory yet / unreadable — return what we have.
            }

            return result;
        }

        /// <summary>
        /// Saves the current preset under a name (overwrites a same-named layout).
        /// </summary>
        /// <param name="name">The display name.</param>
        /// <param name="preset">The active preset.</param>
        /// <returns>The saved layout.</returns>
        public SavedLayout Save(string name, string preset)
        {
            SavedLayout layout = new SavedLayout
            {
                Id = Sanitize(name),
                Name = name,
                Preset = preset,
            };

            try
            {
                File.WriteAllText(Path.Combine(Dir(), layout.Id + ".json"), JsonSerializer.Serialize(layout));
            }
            catch
            {
                // Best-effort.
            }

            return layout;
        }

        /// <summary>
        /// Deletes a saved layout.
        /// </summary>
        /// <param name="id">The layout id.</param>
        public void Delete(string id)
        {
            try
            {
                string path = Path.Combine(Dir(), id + ".json");
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort.
            }
        }

        private string Dir()
        {
            Directory.CreateDirectory(_directory);
            return _directory;
        }

        private static string Sanitize(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            System.Text.StringBuilder sb = new System.Text.StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (invalid[j] == c)
                    {
                        bad = true;
                        break;
                    }
                }

                sb.Append(bad ? '_' : c);
            }

            string id = sb.ToString().Trim();
            return string.IsNullOrEmpty(id) ? "layout" : id;
        }
    }
}
