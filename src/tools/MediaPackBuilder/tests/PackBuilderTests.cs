//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;
using System.Net.Http;

using RetroCore.Abstractions.Media;
using RetroCore.Media.Catalogue;

using NUnit.Framework;

namespace RetroCore.Tools.MediaPackBuilder.Tests
{
    /// <summary>
    /// The pack builder's options (flag, ini key and help line for each) and its runs, on a
    /// transport that never touches the network.
    /// </summary>
    [TestFixture]
    public sealed class PackBuilderTests
    {
        private string _dir = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "RetroCoreMediaPackBuilderTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }

        [Test]
        public void EveryOption_IsAFlag_AnIniKey_AndInTheHelp_AndInTheSampleIni()
        {
            string help = PackBuilderOptions.HelpText;
            string sample = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, PackBuilderOptions.IniFileName));
            for (int i = 0; i < PackBuilderOptions.Keys.Length; i++)
            {
                string key = PackBuilderOptions.Keys[i];
                Assert.That(help, Does.Contain("--" + key), key + " flag in the help");
                Assert.That(help, Does.Contain("ini: " + key + "="), key + " ini key in the help");
                Assert.That(sample, Does.Contain(key + "="), key + " in the sample ini");
                string value = key == "noindex" ? "true" : "x";
                string[] flag = key == "noindex" ? new[] { "--noindex" } : new[] { "--" + key, value };
                Assert.That(PackBuilderOptions.Parse(flag, null).Problem, Is.Null, key + " as a flag");
                Assert.That(PackBuilderOptions.Parse(Array.Empty<string>(), key + "=" + value).Problem, Is.Null, key + " as an ini key");
            }
            Assert.That(PackBuilderOptions.Parse(Array.Empty<string>(), sample).Problem, Is.Null, "the sample ini reads as it is shipped");
        }

        [Test]
        public void TheCommandLine_WinsOverTheIni()
        {
            const string Ini = "# a comment\n; another\nout = from-ini.zip\ncache=ini-cache\nmachines= dragon32 , c64,\ndemozoo-key=ini-key\nnoindex=true\n";

            PackBuilderOptions iniOnly = PackBuilderOptions.Parse(Array.Empty<string>(), Ini);
            PackBuilderOptions both = PackBuilderOptions.Parse(new[] { "--out", "from-flag.zip", "--machines", "appleiie" }, Ini);

            Assert.That(iniOnly.Out, Is.EqualTo("from-ini.zip"));
            Assert.That(iniOnly.Cache, Is.EqualTo("ini-cache"));
            Assert.That(iniOnly.Machines, Is.EqualTo(new[] { "dragon32", "c64" }), "trimmed, empty parts dropped");
            Assert.That(iniOnly.DemozooKey, Is.EqualTo("ini-key"));
            Assert.That(iniOnly.NoIndex, Is.True);
            Assert.That(both.Out, Is.EqualTo("from-flag.zip"));
            Assert.That(both.Machines, Is.EqualTo(new[] { "appleiie" }));
            Assert.That(both.NoIndex, Is.True, "noindex=true from the ini stands");
            Assert.That(both.Cache, Is.EqualTo("ini-cache"), "what the command line leaves alone comes from the ini");
        }

        [Test]
        public void AMistypedOption_IsAnError_NotSkipped()
        {
            Assert.That(PackBuilderOptions.Parse(new[] { "--outt", "x" }, null).Problem, Does.Contain("--outt"));
            Assert.That(PackBuilderOptions.Parse(new[] { "--out" }, null).Problem, Does.Contain("needs a value"));
            Assert.That(PackBuilderOptions.Parse(new[] { "pack.zip" }, null).Problem, Does.Contain("pack.zip"));
            Assert.That(PackBuilderOptions.Parse(Array.Empty<string>(), "machnes=c64").Problem, Does.Contain("machnes"));
            Assert.That(PackBuilderOptions.Parse(Array.Empty<string>(), "just words").Problem, Does.Contain("line 1"));
            Assert.That(PackBuilderOptions.Parse(Array.Empty<string>(), "noindex=maybe").Problem, Does.Contain("maybe"));
            Assert.That(PackBuilderOptions.Parse(new[] { "-h" }, null).Help, Is.True);
        }

        [Test]
        public void NoIndex_PacksTheCacheAsItIs()
        {
            string cache = Path.Combine(_dir, "cache");
            Directory.CreateDirectory(Path.Combine(cache, "worldofdragon"));
            File.WriteAllText(Path.Combine(cache, "worldofdragon", "index.json"), "{}");
            StringWriter output = new StringWriter();
            StringWriter errors = new StringWriter();
            PackBuilderOptions options = PackBuilderOptions.Parse(new[] { "--noindex", "--cache", cache, "--out", "pack.zip" }, null);

            int exit = new PackBuilder(output, errors).Run(options, new RefusingTransport(), _dir);

            Assert.That(exit, Is.EqualTo(0), errors.ToString());
            string pack = Path.Combine(_dir, "pack.zip");
            Assert.That(output.ToString(), Does.Contain(pack));
            using ZipArchive zip = ZipFile.OpenRead(pack);
            Assert.That(zip.GetEntry("worldofdragon/index.json"), Is.Not.Null);
        }

        [Test]
        public void ASiteThatRefuses_IsListed_AndThePackIsStillWritten_WithExitCode1()
        {
            StringWriter output = new StringWriter();
            StringWriter errors = new StringWriter();
            PackBuilderOptions options = PackBuilderOptions.Parse(new[] { "--machines", "dragon32" }, null);

            int exit = new PackBuilder(output, errors).Run(options, new RefusingTransport(), _dir);

            Assert.That(exit, Is.EqualTo(1));
            Assert.That(errors.ToString(), Does.Contain("dragon32: ").And.Contains("worldofdragon"));
            Assert.That(output.ToString(), Does.Contain("dragon32: "));
            Assert.That(File.Exists(Path.Combine(_dir, MediaCataloguePack.PackFileName)), Is.True, "the default output is in the current folder");
            Assert.That(Directory.Exists(Path.Combine(_dir, PackBuilderOptions.DefaultCacheFolder)), Is.True, "and so is the default cache");
        }

        [Test]
        public void AMachineWithOnlySearchSites_IsReportedAsSearched_NotAsAnEmptyIndex()
        {
            // The Mac Classic's one shipped source is an Internet Archive search: asked on every
            // search, no index kept, so nothing of it goes in the pack. A real run on 2026-11-01
            // printed "macclassic: 1 site(s), 0 indexed, 0 failed", which gave no reason.
            StringWriter output = new StringWriter();
            StringWriter errors = new StringWriter();
            PackBuilderOptions options = PackBuilderOptions.Parse(new[] { "--machines", "macclassic" }, null);

            int exit = new PackBuilder(output, errors).Run(options, new RefusingTransport(), _dir);

            Assert.That(exit, Is.EqualTo(0), errors.ToString());
            Assert.That(output.ToString(), Does.Contain("macclassic: 1 site(s), 0 with an index, 1 searched on the web (nothing to pack), 0 failed"));
        }

        [Test]
        public void AMachineTheShippedListDoesNotName_StopsTheRun()
        {
            StringWriter errors = new StringWriter();
            PackBuilderOptions options = PackBuilderOptions.Parse(new[] { "--machines", "nosuchmachine" }, null);

            int exit = new PackBuilder(new StringWriter(), errors).Run(options, new RefusingTransport(), _dir);

            Assert.That(exit, Is.EqualTo(2));
            Assert.That(errors.ToString(), Does.Contain("nosuchmachine"));
            Assert.That(File.Exists(Path.Combine(_dir, MediaCataloguePack.PackFileName)), Is.False);
        }

        /// <summary>
        /// A site that answers every request with 503, so no test reaches the network.
        /// </summary>
        private sealed class RefusingTransport : IMediaCatalogueTransport
        {
            public string GetText(string url)
            {
                throw new HttpRequestException("Response status code does not indicate success: 503 (Service Unavailable). " + url);
            }

            public string PostFormText(string url, string formBody, string accept)
            {
                throw new HttpRequestException("Response status code does not indicate success: 503 (Service Unavailable). " + url);
            }

            public long GetToStream(string url, Stream destination, MediaCatalogueProgress? progress)
            {
                throw new HttpRequestException("Response status code does not indicate success: 503 (Service Unavailable). " + url);
            }
        }
    }
}
