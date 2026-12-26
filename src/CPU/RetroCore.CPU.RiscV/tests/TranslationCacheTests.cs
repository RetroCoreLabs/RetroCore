//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.RiscV;
using NUnit.Framework;

namespace RetroCore.CPU.RiscV.Tests;

/// <summary>
/// The translation cache's one-page flush, which SFENCE.VMA with an address uses.
/// </summary>
/// <remarks>
/// Forgetting more than asked is always allowed by the spec, so the hart-level tests in
/// <c>CpuRiscVSupervisorTests</c> can only show that a fence forgets enough. These show that it
/// forgets no more than one page while that is safe, which is what makes it cheaper than a full
/// flush, and that it empties everything once it cannot tell.
/// </remarks>
[TestFixture]
public class TranslationCacheTests
{
    private const ulong PageA = 0x8000_0123ul;
    private const ulong PageB = 0x8000_0124ul;

    [Test]
    public void FlushPage_ForgetsThatPage_AndKeepsTheOthers()
    {
        TranslationCache tlb = new TranslationCache();
        tlb.Fill(PageA, 0x1000, 0xCF, 0);
        tlb.Fill(PageB, 0x2000, 0xCF, 0);

        tlb.FlushPage(PageA);

        Assert.That(Cached(tlb, PageA), Is.False);
        Assert.That(Cached(tlb, PageB), Is.True);
    }

    [Test]
    public void FlushPage_ForgetsTheFetchPage()
    {
        TranslationCache tlb = new TranslationCache();
        tlb.FetchTag = PageB + 1;

        tlb.FlushPage(PageA);

        Assert.That(tlb.FetchTag, Is.Zero);
    }

    [Test]
    public void FlushPage_InsideACachedSuperpage_ForgetsEverything()
    {
        TranslationCache tlb = new TranslationCache();
        // Two pieces of one 2 MiB Sv39 megapage (9 bits of the page number inside it).
        tlb.Fill(0x80200ul, 0x8020_0000, 0xCF, 9);
        tlb.Fill(0x80201ul, 0x8020_1000, 0xCF, 9);
        tlb.Fill(PageB, 0x2000, 0xCF, 0);

        tlb.FlushPage(0x801FFul + 0x100);

        Assert.That(Cached(tlb, 0x80200ul), Is.False);
        Assert.That(Cached(tlb, 0x80201ul), Is.False);
        Assert.That(Cached(tlb, PageB), Is.False);
    }

    [Test]
    public void FlushPage_OutsideTheCachedSuperpages_ForgetsOnlyThatPage()
    {
        TranslationCache tlb = new TranslationCache();
        tlb.Fill(0x80200ul, 0x8020_0000, 0xCF, 9);
        tlb.Fill(PageB, 0x2000, 0xCF, 0);

        tlb.FlushPage(PageB);

        Assert.That(Cached(tlb, 0x80200ul), Is.True);
        Assert.That(Cached(tlb, PageB), Is.False);
    }

    [Test]
    public void FlushPage_AfterTooManySuperpages_ForgetsEverything()
    {
        TranslationCache tlb = new TranslationCache();
        for (int i = 0; i <= TranslationCache.SuperpageRegions; i++)
        {
            ulong vpn = (ulong)(i + 1) << 9;
            tlb.Fill(vpn, vpn << 12, 0xCF, 9);
        }
        tlb.Fill(PageB, 0x2000, 0xCF, 0);

        tlb.FlushPage(PageA);

        Assert.That(Cached(tlb, PageB), Is.False, "the cache had lost count of its superpages");
    }

    [Test]
    public void Flush_ForgetsTheSuperpages()
    {
        TranslationCache tlb = new TranslationCache();
        tlb.Fill(0x80200ul, 0x8020_0000, 0xCF, 9);
        tlb.Flush();
        tlb.Fill(PageB, 0x2000, 0xCF, 0);

        tlb.FlushPage(0x80200ul);

        Assert.That(Cached(tlb, PageB), Is.True, "a full flush leaves no superpage behind");
    }

    private static bool Cached(TranslationCache tlb, ulong vpn)
        => tlb.Tag[(int)(vpn & TranslationCache.SlotMask)] == vpn + 1;
}
