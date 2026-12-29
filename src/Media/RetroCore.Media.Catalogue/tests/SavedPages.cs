//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// Finds the saved pages of web archives (search answers, folder listings, robots.txt files)
    /// the tests read.
    /// </summary>
    /// <remarks>
    /// A saved page is another party's content, so it is not kept in the repository (Ronny,
    /// 2026-12-28). It is read from the user's data folder,
    /// <c>TestData/MediaCataloguePages/&lt;file name&gt;</c>, and a test whose page is not there
    /// fails and names the file and the folder (<see cref="TestDataFiles"/>). Pages written by hand
    /// for a test stay in the <c>Fixtures</c> folder beside the tests.
    /// </remarks>
    internal static class SavedPages
    {
        /// <summary>The folder under TestData that holds the pages.</summary>
        private const string Area = "MediaCataloguePages";

        /// <summary>
        /// Gives the full path of a saved page, and fails the test when it is not installed.
        /// </summary>
        /// <param name="fileName">
        /// The page's file name, for example <c>wod-dragon-root.json</c>.
        /// </param>
        /// <returns>
        /// The full path.
        /// </returns>
        public static string Require(string fileName)
        {
            // A test that gave RetroCorePaths a temporary data folder still reads the page from the
            // user's own.
            string user = RetroCorePaths.ResolveUserDataRoot();
            using (RetroCorePaths.UseFoldersUntilDisposed(user, user))
            {
                return TestDataFiles.Require(Area, fileName);
            }
        }
    }
}
