//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

namespace RetroCore.Media.Catalogue.Tests
{
    /// <summary>
    /// robots.txt read by the rules of RFC 9309, first on the real files of the sites the catalogue
    /// uses (recorded 2026-11-01), then rule by rule.
    /// </summary>
    [TestFixture]
    public sealed class RobotsTxtTests
    {
        private const string Token = "RetroCore";

        // ── The real files ──────────────────────────────────────────────────

        [Test]
        public void BbcMicro_ForbidsEveryoneButTheNamedSearchEngines()
        {
            // "User-agent: *" then "Disallow: /": the shipped bbcmicro.co.uk source is refused.
            RobotsTxt robots = RobotsTxt.Parse(Fixture("robots-www.bbcmicro.co.uk.txt"));

            Assert.That(robots.IsAllowed(Token, "/index.php?search=elite", out string reason), Is.False);
            Assert.That(reason, Does.Contain("Disallow: /").And.Contain("User-agent: *"));
            Assert.That(robots.IsAllowed("Googlebot", "/index.php", out _), Is.True, "an empty Disallow is no rule");
        }

        [Test]
        public void InternetArchive_AllowsTheSearchAndMetadataPaths()
        {
            RobotsTxt robots = RobotsTxt.Parse(Fixture("robots-archive.org.txt"));

            Assert.That(robots.IsAllowed(Token, "/advancedsearch.php?q=collection%3Asoftwarelibrary_c64&output=json", out _), Is.True);
            Assert.That(robots.IsAllowed(Token, "/metadata/d64_Elite", out _), Is.True);
            Assert.That(robots.IsAllowed(Token, "/download/d64_Elite/Elite.d64", out _), Is.True);
            Assert.That(robots.IsAllowed(Token, "/control/anything", out _), Is.False);
        }

        [Test]
        public void Demozoo_AllowsTheApi_NotTheSearchPages()
        {
            RobotsTxt robots = RobotsTxt.Parse(Fixture("robots-demozoo.org.txt"));

            Assert.That(robots.IsAllowed(Token, "/api/v1/productions/?platform=3&production_type=1", out _), Is.True);
            Assert.That(robots.IsAllowed(Token, "/search/?q=elite", out _), Is.False);
        }

        [Test]
        public void AsimovMirror_AllowsUs_AndRefusesTheBotsItNames()
        {
            RobotsTxt robots = RobotsTxt.Parse(Fixture("robots-mirrors.apple2.org.za.txt"));

            Assert.That(robots.IsAllowed(Token, "/ftp.apple.asimov.net/site_files.txt", out string reason), Is.True);
            Assert.That(reason, Does.Contain("Allow: /"));
            Assert.That(robots.IsAllowed("ClaudeBot", "/ftp.apple.asimov.net/site_files.txt", out _), Is.False, "a group of many user-agent lines");
            Assert.That(robots.IsAllowed("peer39_crawler", "/x", out _), Is.False, "a user-agent line with a version after a slash");
        }

        [Test]
        public void Vtda_LaunchBox_AndTheCoCoArchive_AllowUs()
        {
            Assert.That(RobotsTxt.Parse(Fixture("robots-vtda.org.txt")).IsAllowed(Token, "/bits/floppy_images/PC/Bootdisks/allbootdisks/", out _), Is.True, "only a crawl-delay for *");
            Assert.That(RobotsTxt.Parse(Fixture("robots-gamesdb.launchbox-app.com.txt")).IsAllowed(Token, "/Metadata.zip", out string reason), Is.True, "comments only");
            Assert.That(reason, Does.Contain("no group"));
            Assert.That(RobotsTxt.Parse(Fixture("robots-colorcomputerarchive.com.txt")).IsAllowed(Token, "/repo/Disks/Games/", out _), Is.True);
            Assert.That(RobotsTxt.Parse(Fixture("robots-vtda.org.txt")).IsAllowed("SemrushBot", "/bits/", out _), Is.False);
        }

        // ── Rule by rule ────────────────────────────────────────────────────

        [Test]
        public void TheLongestMatchingRuleWins_AndAnAllowWinsATie()
        {
            RobotsTxt robots = RobotsTxt.Parse("User-agent: *\nDisallow: /\nAllow: /p\nAllow: /folder\nDisallow: /folder\nDisallow: /*.htm\n");

            Assert.That(robots.IsAllowed(Token, "/page", out _), Is.True, "Allow: /p is longer than Disallow: /");
            Assert.That(robots.IsAllowed(Token, "/folder/x", out _), Is.True, "same length: the allow wins");
            Assert.That(robots.IsAllowed(Token, "/page.htm", out _), Is.False, "/*.htm (6 octets) is longer than /p");
            Assert.That(robots.IsAllowed(Token, "/other", out _), Is.False);
        }

        [Test]
        public void Star_IsAnyRun_AndDollar_TiesTheRuleToTheEnd()
        {
            RobotsTxt robots = RobotsTxt.Parse("User-agent: *\nDisallow: /*.gz$\nDisallow: /a*b*c\nAllow: /$\nDisallow: /\n");

            Assert.That(robots.IsAllowed(Token, "/", out _), Is.True, "Allow: /$ matches the root alone");
            Assert.That(robots.IsAllowed(Token, "/x/Game.d64.gz", out _), Is.False);
            Assert.That(robots.IsAllowed(Token, "/x/aXXbYYc/z", out _), Is.False);
            RobotsTxt gz = RobotsTxt.Parse("User-agent: *\nDisallow: /*.gz$\n");
            Assert.That(gz.IsAllowed(Token, "/x/Game.gz.txt", out _), Is.True, "the dollar: .gz must be the end");
            Assert.That(gz.IsAllowed(Token, "/x/Game.gz", out _), Is.False);
        }

        [Test]
        public void TheGroupNamingUs_BeatsTheStarGroup_AndGroupsNamingUsAreCombined()
        {
            string text = "User-agent: *\nDisallow: /\n\n"
                + "user-agent: retrocore\nAllow: /a/\n\n"
                + "User-agent: Other\nDisallow: /a/\n\n"
                + "User-agent: RetroCore/2.0\nAllow: /b/\n";
            RobotsTxt robots = RobotsTxt.Parse(text);

            Assert.That(robots.IsAllowed(Token, "/a/x", out _), Is.True, "matched without regard to case");
            Assert.That(robots.IsAllowed(Token, "/b/x", out _), Is.True, "the second group naming us adds its rules");
            Assert.That(robots.IsAllowed(Token, "/c/x", out string reason), Is.True, "our groups have no rule for /c, and the star group is not used");
            Assert.That(reason, Does.Contain("retrocore"));
            Assert.That(robots.IsAllowed("Someone", "/c/x", out _), Is.False, "others get the star group");
        }

        [Test]
        public void UserAgentLinesTogether_StartOneGroup_AndOtherLinesDoNotEndIt()
        {
            string text = "Disallow: /lost\n"
                + "User-agent: A\nUser-agent: RetroCore\nSitemap: https://x.example/s.xml\nCrawl-delay: 5\nDisallow: /private # a comment\n"
                + "User-agent: B\nDisallow: /\n";
            RobotsTxt robots = RobotsTxt.Parse(text);

            Assert.That(robots.IsAllowed(Token, "/private/x", out _), Is.False, "the sitemap and crawl-delay lines did not end the group");
            Assert.That(robots.IsAllowed(Token, "/lost", out _), Is.True, "a rule before any group is ignored");
            Assert.That(robots.IsAllowed(Token, "/other", out _), Is.True, "User-agent: B after the rules started a new group");
            Assert.That(robots.IsAllowed("A", "/private", out _), Is.False);
        }

        [Test]
        public void RobotsTxtItself_IsAlwaysAllowed()
        {
            RobotsTxt robots = RobotsTxt.Parse("User-agent: *\nDisallow: /\n");

            Assert.That(robots.IsAllowed(Token, "/robots.txt", out _), Is.True);
        }

        [Test]
        public void PercentEncoding_IsComparedInOneForm()
        {
            RobotsTxt robots = RobotsTxt.Parse("User-agent: *\nDisallow: /%7Efoo\nDisallow: /fö\nDisallow: /a%2fb\n");

            Assert.That(robots.IsAllowed(Token, "/~foo/x", out _), Is.False, "an encoded unreserved character is decoded");
            Assert.That(robots.IsAllowed(Token, "/f%C3%B6", out _), Is.False, "a character outside ASCII is encoded");
            Assert.That(robots.IsAllowed(Token, "/a%2Fb", out _), Is.False, "an encoded slash stays encoded, hex case does not matter");
            Assert.That(robots.IsAllowed(Token, "/a/b", out _), Is.True, "an encoded slash is not a slash");
        }

        // ── The policy: one file per site, kept ─────────────────────────────

        [Test]
        public void Policy_FetchesEachSiteOnce_AndAgainAfter24Hours()
        {
            List<string> fetched = new List<string>();
            DateTime now = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
            RobotsTxtPolicy policy = new RobotsTxtPolicy(url =>
            {
                fetched.Add(url);
                return new RobotsTxtFetchResult(200, "User-agent: *\nDisallow: /closed/\n", string.Empty);
            }, Token) { Clock = () => now };

            Assert.That(policy.IsAllowed("https://site.example/open/a", out _), Is.True);
            Assert.That(policy.IsAllowed("https://site.example/closed/a", out _), Is.False);
            Assert.That(policy.IsAllowed("http://site.example/open/a", out _), Is.True);
            Assert.That(policy.IsAllowed("https://site.example:8443/open/a", out _), Is.True);
            Assert.That(fetched, Is.EqualTo(new[] { "https://site.example/robots.txt", "http://site.example/robots.txt", "https://site.example:8443/robots.txt" }), "one file per scheme, host and port");

            now = now.AddHours(25);
            policy.IsAllowed("https://site.example/open/b", out _);
            Assert.That(fetched.Count, Is.EqualTo(4), "read again after 24 hours");
        }

        [Test]
        public void Policy_MissingFileAllows_ServerErrorOrNoAnswerRefuses_AndIsAskedAgainSoon()
        {
            DateTime now = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
            int calls = 0;
            RobotsTxtFetchResult answer = new RobotsTxtFetchResult(404, string.Empty, string.Empty);
            RobotsTxtPolicy policy = new RobotsTxtPolicy(url =>
            {
                calls++;
                return answer;
            }, Token) { Clock = () => now };

            Assert.That(policy.IsAllowed("https://missing.example/x", out _), Is.True, "HTTP 4xx: no file, everything allowed");

            answer = new RobotsTxtFetchResult(503, string.Empty, string.Empty);
            Assert.That(policy.IsAllowed("https://down.example/x", out string reason), Is.False, "HTTP 5xx: read nothing");
            Assert.That(reason, Does.Contain("503"));
            RobotsTxtRefusedException? refused = Assert.Throws<RobotsTxtRefusedException>(() => policy.Check("https://down.example/y"));
            Assert.That(refused!.Url, Is.EqualTo("https://down.example/y"));
            Assert.That(calls, Is.EqualTo(2), "the refusal is kept for a while");

            answer = new RobotsTxtFetchResult(0, string.Empty, "connection refused");
            now = now.AddMinutes(6);
            Assert.That(policy.IsAllowed("https://down.example/x", out reason), Is.False, "no answer: read nothing");
            Assert.That(reason, Does.Contain("connection refused"));
            Assert.That(calls, Is.EqualTo(3), "asked again after five minutes");
        }

        private static string Fixture(string name)
        {
            return File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", name));
        }
    }
}
