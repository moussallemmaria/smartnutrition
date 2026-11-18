using System.Text.RegularExpressions;

namespace SmartNutrition.Planning;

/// <summary>
/// BR-003. Builds the dislike terms used by meal planning from structured
/// <c>UserFoodDislikes</c> and explicit food lists in planning notes.
/// Only explicit dislike language is parsed; unrelated vegetables are left alone.
/// </summary>
public static partial class FoodDislikeResolver
{
    // Common spelling variants for foods the matcher should treat as the same dislike.
    private static readonly Dictionary<string, string[]> AliasGroups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tomato"] = ["tomato", "tomatoes"],
        ["tomatoes"] = ["tomato", "tomatoes"],
        ["cucumber"] = ["cucumber", "cucumbers"],
        ["cucumbers"] = ["cucumber", "cucumbers"],
        ["olive"] = ["olive", "olives"],
        ["olives"] = ["olive", "olives"],
        ["pickle"] = ["pickle", "pickles", "pickled"],
        ["pickles"] = ["pickle", "pickles", "pickled"],
        ["pickled"] = ["pickle", "pickles", "pickled"],
    };

    /// <summary>
    /// Combines structured dislikes, note-extracted foods, and matching catalog food names.
    /// </summary>
    public static IReadOnlyList<string> Resolve(
        IEnumerable<string> structuredDislikes,
        string? planningPreferences,
        IEnumerable<string> catalogFoodNames)
    {
        var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dislike in structuredDislikes)
        {
            AddTerm(terms, dislike);
        }

        foreach (var dislike in ExtractFromNotes(planningPreferences))
        {
            AddTerm(terms, dislike);
        }

        var foods = catalogFoodNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var term in terms.ToList())
        {
            foreach (var food in foods)
            {
                if (TermMatchesFood(term, food))
                {
                    terms.Add(food.Trim());
                }
            }
        }

        return terms
            .Where(term => term.Length >= 2)
            .OrderBy(term => term, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Pulls food names from notes that clearly state a dislike list.
    /// Examples: "I dislike tomatoes, cucumbers", "Dislikes: olives and pickles".
    /// </summary>
    public static IReadOnlyList<string> ExtractFromNotes(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return [];
        }

        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = notes.Replace('\r', '\n');
        foreach (Match match in DislikeIntroRegex().Matches(normalized))
        {
            var tail = match.Groups["list"].Value;
            foreach (var part in SplitList(tail))
            {
                AddTerm(found, part);
            }
        }

        // Multi-line bullet lists after a dislike heading.
        var lines = normalized.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (var index = 0; index < lines.Length; index++)
        {
            if (!DislikeHeadingRegex().IsMatch(lines[index]))
            {
                continue;
            }

            for (var next = index + 1; next < lines.Length; next++)
            {
                var line = lines[next];
                if (DislikeHeadingRegex().IsMatch(line) || DislikeIntroRegex().IsMatch(line))
                {
                    break;
                }

                var bullet = BulletRegex().Match(line);
                if (bullet.Success)
                {
                    AddTerm(found, bullet.Groups["item"].Value);
                    continue;
                }

                // Stop when the next paragraph is no longer a list item.
                if (line.Contains(':') || line.Length > 80)
                {
                    break;
                }

                foreach (var part in SplitList(line))
                {
                    AddTerm(found, part);
                }
            }
        }

        return found.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>All matching tokens for a dislike term, including simple plurals and aliases.</summary>
    public static IReadOnlyCollection<string> MatchingTokens(string dislike)
    {
        var term = Normalize(dislike).Trim();
        if (term.Length < 2)
        {
            return [];
        }

        var tokens = new HashSet<string>(StringComparer.Ordinal) { term, term + "s", term + "es" };
        if (term.EndsWith("es", StringComparison.Ordinal) && term.Length > 3)
        {
            tokens.Add(term[..^2]);
        }

        if (term.EndsWith('s') && term.Length > 2)
        {
            tokens.Add(term[..^1]);
        }

        if (AliasGroups.TryGetValue(term, out var aliases))
        {
            foreach (var alias in aliases)
            {
                tokens.Add(Normalize(alias));
            }
        }

        // Also expand aliases for singular/plural forms already derived.
        foreach (var token in tokens.ToList())
        {
            if (AliasGroups.TryGetValue(token, out var more))
            {
                foreach (var alias in more)
                {
                    tokens.Add(Normalize(alias));
                }
            }
        }

        return tokens;
    }

    public static bool TermMatchesFood(string dislike, string foodName)
    {
        var tokens = MatchingTokens(dislike);
        if (tokens.Count == 0)
        {
            return false;
        }

        var normalizedDislike = Normalize(dislike);
        var haystack = " " + Normalize(foodName) + " ";

        // "olives" means table olives. Do not treat cooking "olive oil" as the same
        // dislike unless the user explicitly wrote olive oil.
        if (IsPlainOliveDislike(normalizedDislike) && IsOliveOilName(Normalize(foodName)))
        {
            return false;
        }

        return tokens.Any(token => haystack.Contains(" " + token + " ", StringComparison.Ordinal));
    }

    public static bool IsPlainOliveDislike(string normalizedDislike) =>
        normalizedDislike is "olive" or "olives"
        || normalizedDislike.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            is ["olive"] or ["olives"];

    public static bool IsOliveOilName(string normalizedFoodName) =>
        normalizedFoodName == "olive oil"
        || normalizedFoodName.StartsWith("olive oil ", StringComparison.Ordinal)
        || normalizedFoodName.EndsWith(" olive oil", StringComparison.Ordinal)
        || normalizedFoodName.Contains(" olive oil ", StringComparison.Ordinal);

    private static IEnumerable<string> SplitList(string text)
    {
        var cleaned = SentenceCutRegex().Replace(text, " ");
        foreach (var part in ListSplitRegex().Split(cleaned))
        {
            var item = part.Trim().Trim('"', '\'', '.', ';');
            if (item.Length >= 2)
            {
                yield return item;
            }
        }
    }

    private static void AddTerm(HashSet<string> terms, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        var trimmed = value.Trim().Trim('"', '\'', '.', ';');
        if (trimmed.Length < 2 || trimmed.Length > 80)
        {
            return;
        }

        // Reject whole sentences accidentally captured after a dislike verb.
        if (trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 4)
        {
            return;
        }

        terms.Add(trimmed);
    }

    private static string Normalize(string text)
    {
        var builder = new System.Text.StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim();
    }

    [GeneratedRegex(
        @"(?is)(?:\b(?:i\s+)?(?:really\s+)?(?:dislike|hate|avoid|don'?t\s+like|do\s+not\s+like|cannot\s+eat|can'?t\s+eat)\b|\bdislikes?\b)\s*[:\-]?\s*(?<list>[^\n.]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex DislikeIntroRegex();

    [GeneratedRegex(
        @"(?i)^\s*(?:foods?\s+)?(?:i\s+)?(?:dislike|dislikes|hate|avoid|don'?t\s+like|do\s+not\s+like)\s*[:\-]?\s*$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DislikeHeadingRegex();

    [GeneratedRegex(@"^\s*[-•*]\s*(?<item>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"\s*(?:,|;|/|\band\b|\+|•)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ListSplitRegex();

    [GeneratedRegex(@"\.(?:\s|$).*", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceCutRegex();
}
