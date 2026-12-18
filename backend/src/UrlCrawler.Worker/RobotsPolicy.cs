using System.Text.RegularExpressions;

namespace UrlCrawler.Worker;

/// <summary>
/// Minimal robots.txt support: User-agent groups, Allow/Disallow with "*" and "$" wildcards,
/// longest-match precedence (Allow wins ties). Crawl-delay and Sitemap are ignored; the crawler
/// applies its own configured delay.
/// </summary>
public sealed class RobotsPolicy
{
    private const int MaxRules = 500;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(50);

    private readonly IReadOnlyList<Rule> _rules;

    private RobotsPolicy(IReadOnlyList<Rule> rules) => _rules = rules;

    /// <summary>Policy with no rules, allowing every path. Used when robots.txt is absent or unreadable.</summary>
    public static RobotsPolicy AllowAll { get; } = new([]);

    /// <summary>
    /// Parses robots.txt <paramref name="content"/> and keeps the rules that apply to
    /// <paramref name="productToken"/>.
    /// </summary>
    /// <param name="content">The robots.txt body, or <see langword="null"/> when it could not be fetched.</param>
    /// <param name="productToken">
    /// Crawler product token (for example <c>UrlCrawler</c>) matched case-insensitively against
    /// User-agent groups; a group matches when its agent name is contained in the token.
    /// </param>
    /// <returns>
    /// A policy built from the matching specific groups, or from the <c>*</c> groups when no specific
    /// group matches. Blank content yields <see cref="AllowAll"/>. At most 500 rules per group are kept.
    /// </returns>
    public static RobotsPolicy Parse(string? content, string productToken)
    {
        if (string.IsNullOrWhiteSpace(content))
            return AllowAll;

        var groups = ParseGroups(content);
        var selected = SelectGroups(groups, productToken.ToLowerInvariant());
        return new RobotsPolicy([.. selected.SelectMany(group => group.Rules)]);
    }

    /// <summary>Decides whether a URL may be fetched under this policy.</summary>
    /// <param name="pathAndQuery">Absolute path and query of the candidate URL, starting with <c>/</c>.</param>
    /// <returns>
    /// <see langword="true"/> when no rule matches or the longest matching rule is an Allow (Allow
    /// wins ties); <see langword="false"/> when the longest matching rule is a Disallow. A rule whose
    /// pattern times out while matching is treated as not matching.
    /// </returns>
    public bool IsAllowed(string pathAndQuery)
    {
        Rule? best = null;
        foreach (var rule in _rules)
        {
            if (!Matches(rule, pathAndQuery))
                continue;
            if (best is null || rule.Length > best.Length || (rule.Length == best.Length && rule.Allow && !best.Allow))
                best = rule;
        }
        return best?.Allow ?? true;
    }

    private static Regex Compile(string pattern)
    {
        var anchored = pattern.EndsWith('$');
        var body = anchored ? pattern[..^1] : pattern;
        var expression = "^" + Regex.Escape(body).Replace("\\*", ".*") + (anchored ? "$" : string.Empty);
        return new Regex(expression, RegexOptions.CultureInvariant | RegexOptions.Singleline, MatchTimeout);
    }

    private static bool IsSpecificMatch(string agent, string token) =>
        agent != "*" && agent.Length > 0 && token.Contains(agent);

    private static bool Matches(Rule rule, string path)
    {
        try
        {
            return rule.Matcher.IsMatch(path);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
    private sealed record Rule(bool Allow, int Length, Regex Matcher);

    private static List<Group> ParseGroups(string content)
    {
        var groups = new List<Group>();
        Group? current = null;
        var lastWasAgent = false;

        foreach (var rawLine in content.Split('\n'))
        {
            if (!TryReadField(rawLine, out var field, out var value))
                continue;

            if (field == "user-agent")
            {
                if (!lastWasAgent || current is null)
                {
                    current = new Group([], []);
                    groups.Add(current);
                }
                current.Agents.Add(value.ToLowerInvariant());
                lastWasAgent = true;
                continue;
            }

            lastWasAgent = false;
            if (current is not null)
                TryAddRule(current.Rules, field, value);
        }

        return groups;
    }

    private static List<Group> SelectGroups(List<Group> groups, string token)
    {
        var specific = groups.Where(g => g.Agents.Any(a => IsSpecificMatch(a, token))).ToList();
        return specific.Count > 0
            ? specific
            : [.. groups.Where(g => g.Agents.Contains("*"))];
    }

    private static void TryAddRule(List<Rule> rules, string field, string value)
    {
        var isAllow = field == "allow";
        // An empty Disallow means "nothing is disallowed", i.e. no rule.
        if ((isAllow || field == "disallow") && value.Length > 0 && rules.Count < MaxRules)
            rules.Add(new Rule(isAllow, value.Length, Compile(value)));
    }

    private static bool TryReadField(string rawLine, out string field, out string value)
    {
        var line = rawLine;
        var comment = line.IndexOf('#');
        if (comment >= 0)
            line = line[..comment];

        var colon = line.IndexOf(':');
        if (colon < 0)
        {
            field = value = string.Empty;
            return false;
        }

        field = line[..colon].Trim().ToLowerInvariant();
        value = line[(colon + 1)..].Trim();
        return true;
    }
    private sealed record Group(List<string> Agents, List<Rule> Rules);
}
