using UrlCrawler.Domain;
using UrlCrawler.Worker;

namespace UrlCrawler.Tests;

public sealed class HtmlPageParserTests
{
    private static readonly Uri Root = new("https://8.8.8.8/");
    private readonly HtmlPageParser _parser = new();

    [Fact]
    public void Parse_reads_title_links_and_flags_same_origin_links()
    {
        var page = _parser.Parse(
            "<title> Home </title><a href='/next#top'> Next </a>" +
            "<a href='https://8.8.8.8:444/out'>Outside</a><a href='mailto:test@example.com'>Mail</a>",
            Root, Root);

        Assert.Equal("Home", page.Title);
        Assert.Equal(2, page.Links.Count);
        Assert.Contains(page.Links, link => link.TargetUrl == "https://8.8.8.8/next" && link.AnchorText == "Next" && link.IsInternal);
        Assert.Contains(page.Links, link => link.TargetUrl == "https://8.8.8.8:444/out" && !link.IsInternal);
    }

    [Fact]
    public void Parse_limits_titles_links_and_anchor_text_and_discards_invalid_targets()
    {
        var links = string.Concat(Enumerable.Range(0, CrawlLimits.MaxLinksPerPage + 1)
                        .Select(index => $"<a href='/page{index}'>{new string('x', 510)}</a>")) +
                    "<a href='javascript:alert(1)'>script</a><a href='" + new string('a', 2050) + "'>long</a>";

        var page = _parser.Parse($"<title>{new string('t', 510)}</title>{links}", Root, Root);

        Assert.Equal(500, page.Title!.Length);
        Assert.Equal(CrawlLimits.MaxLinksPerPage, page.Links.Count);
        Assert.All(page.Links, link => Assert.Equal(500, link.AnchorText!.Length));
        Assert.DoesNotContain(page.Links, link => link.TargetUrl.Contains("javascript", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Parse_discards_invalid_targets_and_clears_blank_anchor_text()
    {
        var longPath = new string('a', 2050);

        var page = _parser.Parse(
            "<a href='http://['>invalid</a><a href='ftp://example.com/file'>ftp</a>" +
            $"<a href='/{longPath}'>long</a><a href='/blank'>   </a>" +
            "<a href='http://8.8.8.8/alternate'>http</a>",
            Root, Root);

        Assert.Equal(2, page.Links.Count);
        Assert.Contains(page.Links, link => link.TargetUrl == "https://8.8.8.8/blank" && link.AnchorText is null);
        Assert.Contains(page.Links, link => link.TargetUrl == "http://8.8.8.8/alternate" && !link.IsInternal);
    }

    [Fact]
    public void Parse_allows_missing_anchor_text()
    {
        var page = _parser.Parse("<a href='/next'></a>", Root, Root);

        var link = Assert.Single(page.Links);
        Assert.Null(link.AnchorText);
    }

    [Fact]
    public void Parse_keeps_only_the_first_occurrence_of_a_repeated_link()
    {
        var page = _parser.Parse(
            "<a href='/next'>first</a><a href='/next#fragment'>second</a><a href='/other'>other</a>", Root, Root);

        Assert.Equal(2, page.Links.Count);
        Assert.Equal("first", page.Links[0].AnchorText);
    }

    [Fact]
    public void Parse_resolves_relative_links_against_the_base_element()
    {
        var page = _parser.Parse(
            "<base href='https://8.8.8.8/docs/'><a href='guide'>Guide</a>", Root, Root);

        var link = Assert.Single(page.Links);
        Assert.Equal("https://8.8.8.8/docs/guide", link.TargetUrl);
    }
}

public sealed class RobotsPolicyTests
{
    private const string Token = "UrlCrawler";

    [Fact]
    public void Missing_or_blank_content_allows_everything()
    {
        Assert.True(RobotsPolicy.Parse(null, Token).IsAllowed("/anything"));
        Assert.True(RobotsPolicy.Parse("  ", Token).IsAllowed("/anything"));
        Assert.True(RobotsPolicy.AllowAll.IsAllowed("/anything"));
    }

    [Fact]
    public void Wildcard_group_applies_and_longest_match_wins()
    {
        var policy = RobotsPolicy.Parse(
            "User-agent: *\nDisallow: /private\nAllow: /private/public\n", Token);

        Assert.False(policy.IsAllowed("/private/secret"));
        Assert.True(policy.IsAllowed("/private/public/page"));
        Assert.True(policy.IsAllowed("/open"));
    }

    [Fact]
    public void Specific_group_overrides_the_wildcard_group()
    {
        var policy = RobotsPolicy.Parse(
            "User-agent: *\nDisallow: /\n\nUser-agent: urlcrawler\nDisallow: /admin\n", Token);

        Assert.True(policy.IsAllowed("/docs"));
        Assert.False(policy.IsAllowed("/admin/users"));
    }

    [Fact]
    public void Supports_wildcards_end_anchors_comments_and_empty_disallow()
    {
        var policy = RobotsPolicy.Parse(
            "User-agent: *  # everyone\nDisallow: /*.pdf$\nDisallow: /tmp*/cache\nDisallow:\n", Token);

        Assert.False(policy.IsAllowed("/files/report.pdf"));
        Assert.True(policy.IsAllowed("/files/report.pdf?download=1"));
        Assert.False(policy.IsAllowed("/tmp123/cache"));
        Assert.True(policy.IsAllowed("/other"));
    }

    [Fact]
    public void Consecutive_user_agent_lines_share_one_rule_group()
    {
        var policy = RobotsPolicy.Parse(
            "User-agent: otherbot\nUser-agent: urlcrawler\nDisallow: /shared\n", Token);

        Assert.False(policy.IsAllowed("/shared/x"));
    }

    [Fact]
    public void Allow_wins_when_rules_match_with_equal_length()
    {
        var policy = RobotsPolicy.Parse("User-agent: *\nDisallow: /page\nAllow: /page\n", Token);

        Assert.True(policy.IsAllowed("/page"));
    }
}
