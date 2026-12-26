//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Media.Catalogue
{
    /// <summary>
    /// Where a machine's web archive link came from.
    /// </summary>
    public enum MediaCatalogueSourceOrigin
    {
        /// <summary>
        /// In the shipped <c>Sources/online-sources.json</c> of the catalogue package.
        /// </summary>
        BuiltIn,

        /// <summary>
        /// Added by the user in <c>Media/online-sources.json</c> under the RetroCore root.
        /// </summary>
        UserFile,
    }
}
