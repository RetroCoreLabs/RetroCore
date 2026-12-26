//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// One saved setup of a machine model, as a list of setups shows it.
    /// </summary>
    public sealed class MachineSetupInfo
    {
        /// <summary>
        /// Creates the entry.
        /// </summary>
        /// <param name="name">The setup's name as the user typed it.</param>
        /// <param name="folderName">The name of the setup's folder under <c>Setups/&lt;model&gt;/</c>.</param>
        /// <param name="isCurrent">True for the setup in use.</param>
        /// <param name="missingImages">The disk or cartridge images the setup names that are not on disk.</param>
        public MachineSetupInfo(string name, string folderName, bool isCurrent, IReadOnlyList<string> missingImages)
        {
            Name = name;
            FolderName = folderName;
            IsCurrent = isCurrent;
            MissingImages = missingImages;
        }

        /// <summary>
        /// Gets the setup's name as the user typed it ("OS/2 Warp 3").
        /// </summary>
        /// <value>
        /// The name.
        /// </value>
        public string Name { get; }

        /// <summary>
        /// Gets the name of the setup's folder ("OS-2 Warp 3"): the name with the characters a
        /// folder name cannot hold changed to <c>-</c>.
        /// </summary>
        /// <value>
        /// The folder name.
        /// </value>
        public string FolderName { get; }

        /// <summary>
        /// Gets a value indicating whether this is the setup in use for its model.
        /// </summary>
        /// <value>
        /// True for the setup in use.
        /// </value>
        public bool IsCurrent { get; }

        /// <summary>
        /// Gets the disk and cartridge images the setup names that are not on disk (as the setup
        /// names them). The machine still starts with that drive empty; the setup is not changed.
        /// </summary>
        /// <value>
        /// The missing images; empty when every image is there.
        /// </value>
        public IReadOnlyList<string> MissingImages { get; }
    }
}
