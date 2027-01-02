//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Storage;
using RetroIO.Storage.Core;
using RetroIO.Storage.Formats.Drivers;
using RetroIO.Storage.Ndfs.Drivers;

namespace RetroCore.Media.DiskFiles
{
    /// <summary>
    /// Makes a new, formatted disk image from one of RetroIO's blank layouts: the maker a host hands to
    /// a machine for the kinds of new disk that name <see cref="StorageImageSize.LayoutMaker"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A machine declares a formatted kind with the id of a RetroIO layout
    /// (<see cref="StorageImageSize.FromLayout"/>). The machine packages hold no reference to RetroIO;
    /// this package does, so the window and the command pass <see cref="Instance"/> with the call
    /// that creates the file, and the storage slots let it fill the new file.
    /// </para>
    /// <para>
    /// RetroIO makes every blank image as the real machine would have formatted it, with an empty
    /// file system (its <c>IBlankImageProvider</c>). A layout is made with its default options.
    /// </para>
    /// </remarks>
    public sealed class BlankDiskImageMaker : IStorageImageMaker
    {
        // Every RetroIO provider that can create a blank image, in RetroIO 0.1.0-alpha.18. RetroIO has
        // no list of its own to ask, so a provider that is added there is added here.
        private static readonly IBlankImageProvider[] s_providers =
        {
            new PcFloppyDriverProvider(),
            new CommodoreDiskDriverProvider(),
            new CmdHdDriverProvider(),
            new AmigaFloppyDriverProvider(),
            new AmigaHardDiskDriverProvider(),
            new AtariFloppyDriverProvider(),
            new AtariMsaDriverProvider(),
            new AtariHardDiskDriverProvider(),
            new DragonDskDriverProvider(),
            new DragonVdkDriverProvider(),
            new DragonDmkDriverProvider(),
            new CpmDriverProvider(),
            new NdfsDriverProvider(),
        };

        // A layout is made with its default options: no disk name, id or size is asked for yet.
        private static readonly Dictionary<string, string> s_defaultOptions = new Dictionary<string, string>();

        private static readonly BlankDiskImageMaker s_instance = new BlankDiskImageMaker();

        private BlankDiskImageMaker()
        {
        }

        /// <summary>
        /// Gets the one maker. It keeps nothing between calls.
        /// </summary>
        public static BlankDiskImageMaker Instance => s_instance;

        /// <summary>
        /// Looks a layout up by its id.
        /// </summary>
        /// <param name="layoutId">
        /// The id of a RetroIO blank layout, such as <c>pc-720k</c>.
        /// </param>
        /// <param name="bytes">
        /// The size of the image the layout gives with its default options, in bytes.
        /// </param>
        /// <param name="fileExtension">
        /// The file name ending RetroIO gives the layout, with its dot.
        /// </param>
        /// <returns>
        /// <c>true</c> when a provider has the layout.
        /// </returns>
        public static bool TryGetLayout(string? layoutId, out long bytes, out string fileExtension)
        {
            bytes = 0;
            fileExtension = string.Empty;
            IBlankImageProvider? provider = FindProvider(layoutId, out BlankImageLayout? layout);
            if (provider == null)
            {
                return false;
            }
            bytes = provider.SizeOf(layout!.Id, s_defaultOptions);
            fileExtension = layout.Extension;
            return true;
        }

        /// <inheritdoc/>
        public bool Knows(in StorageImageSize kind)
        {
            return kind.Maker == StorageImageSize.LayoutMaker && FindProvider(kind.MakerOption, out _) != null;
        }

        /// <inheritdoc/>
        public bool Make(in StorageImageSize kind, Stream output, out string? problem)
        {
            problem = null;
            IBlankImageProvider? provider = kind.Maker == StorageImageSize.LayoutMaker
                ? FindProvider(kind.MakerOption, out _)
                : null;
            if (provider == null)
            {
                problem = "there is no disk layout '" + kind.MakerOption + "' (maker '" + kind.Maker + "')";
                return false;
            }
            try
            {
                provider.CreateBlank(kind.MakerOption!, s_defaultOptions, output);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is IOException)
            {
                problem = "the disk layout '" + kind.MakerOption + "' could not be written: " + ex.Message;
                return false;
            }
            return true;
        }

        // The provider that has a layout, and the layout. Ids are matched exactly, as RetroIO does.
        private static IBlankImageProvider? FindProvider(string? layoutId, out BlankImageLayout? layout)
        {
            layout = null;
            if (string.IsNullOrEmpty(layoutId))
            {
                return null;
            }
            for (int p = 0; p < s_providers.Length; p++)
            {
                IReadOnlyList<BlankImageLayout> layouts = s_providers[p].BlankLayouts;
                for (int i = 0; i < layouts.Count; i++)
                {
                    if (layouts[i].Id == layoutId)
                    {
                        layout = layouts[i];
                        return s_providers[p];
                    }
                }
            }
            return null;
        }
    }
}
