using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartNutrition.Restaurants;

public static partial class TravelEatMenuNormalizer
{
    private static readonly Dictionary<string, string> AllergenMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["milk"] = "Milk",
        ["dairy"] = "Milk",
        ["eggs"] = "Eggs",
        ["egg"] = "Eggs",
        ["fish"] = "Fish",
        ["crustaceans"] = "Crustacean shellfish",
        ["crustacean"] = "Crustacean shellfish",
        ["crustacean shellfish"] = "Crustacean shellfish",
        ["shellfish"] = "Crustacean shellfish",
        ["molluscs"] = "Molluscs",
        ["mollusks"] = "Molluscs",
        ["tree nuts"] = "Tree nuts",
        ["nuts"] = "Tree nuts",
        ["peanuts"] = "Peanuts",
        ["peanut"] = "Peanuts",
        ["gluten"] = "Gluten",
        ["wheat"] = "Gluten",
        ["soy"] = "Soy",
        ["soya"] = "Soy",
        ["sesame"] = "Sesame",
        ["mustard"] = "Mustard",
        ["celery"] = "Celery",
        ["lupin"] = "Lupin",
        ["lupine"] = "Lupin",
        ["sulfites"] = "Sulphites",
        ["sulphites"] = "Sulphites",
        ["sulphur dioxide"] = "Sulphites",
    };

    public static NormalizedMenuImport NormalizeDataset(
        IEnumerable<TravelEatRawItem> items,
        string? datasetId,
        string? runId,
        string? language)
    {
        var dishes = new List<NormalizedMenuDish>();
        var notes = new List<string>
        {
            "Ingredients, allergens, and nutrition from Travel Eat are AI-generated estimates and may not reflect the restaurant's actual preparation. Confirm allergen information directly with the restaurant.",
            "Absence of an allergen flag does not mean a dish is allergen-free.",
        };
        var reviewFlags = new List<string>();
        string? placeUrl = null;
        string? resolvedUrl = null;
        var skipped = 0;

        foreach (var item in items)
        {
            if (!IsImportableDish(item))
            {
                skipped++;
                continue;
            }

            placeUrl ??= item.Place;
            resolvedUrl ??= item.ResolvedPlaceUrl;
            dishes.Add(NormalizeDish(item, language));
        }

        if (string.IsNullOrWhiteSpace(resolvedUrl))
        {
            reviewFlags.Add(
                "resolvedPlaceUrl was missing (Resolved URL metric may be 0%). Restaurant matching must be verified before treating Google Maps identity as confirmed.");
        }

        if (skipped > 0)
        {
            notes.Add($"Skipped {skipped} non-dish, demo, or diagnostic dataset row(s).");
        }

        return new NormalizedMenuImport
        {
            Provider = "traveleat-apify",
            SourceDatasetId = datasetId,
            SourceRunId = runId,
            GoogleMapsUrl = placeUrl,
            ResolvedPlaceUrl = resolvedUrl,
            Language = language,
            SyncedAtUtc = DateTimeOffset.UtcNow,
            Notes = notes,
            Dishes = Deduplicate(dishes),
            ReviewFlags = reviewFlags,
            MatchStatus = "unmatched",
        };
    }

    public static bool IsImportableDish(TravelEatRawItem item)
    {
        if (item.IsDemo == true)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(item.RecordType)
            && !string.Equals(item.RecordType, "DISH", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !string.IsNullOrWhiteSpace(item.Name);
    }

    public static NormalizedMenuDish NormalizeDish(TravelEatRawItem item, string? language)
    {
        var (price, currency) = ParsePrice(item.Price);
        var allergens = CollectAllergens(item);
        var ingredients = (item.Ingredients ?? [])
            .Where(ingredient => !string.IsNullOrWhiteSpace(ingredient.Name))
            .Select(ingredient => new MenuIngredientModel
            {
                Name = ingredient.Name!.Trim(),
                DisplayName = string.IsNullOrWhiteSpace(ingredient.DisplayName)
                    ? null
                    : ingredient.DisplayName.Trim(),
                Explanation = ingredient.Explanation,
                Allergens = (ingredient.Allergens ?? [])
                    .Where(flag => !string.IsNullOrWhiteSpace(flag.Name))
                    .Select(MapAllergen)
                    .ToList(),
            })
            .ToList();

        var keySeed = $"{item.Name}|{item.OriginalName}|{item.Price}|{item.Category}";
        return new NormalizedMenuDish
        {
            ExternalDishKey = StableKey(keySeed),
            Name = item.Name!.Trim(),
            DisplayName = string.IsNullOrWhiteSpace(item.OriginalName) ? item.Name.Trim() : item.OriginalName.Trim(),
            Description = FirstNonEmpty(item.Description, item.Composition),
            Category = item.Category,
            Price = price,
            Currency = currency,
            PriceRaw = item.Price,
            DietaryType = item.DietaryType,
            DietaryTypeExplanation = item.DietaryTypeExplanation,
            IsAlcoholic = item.IsAlcoholic,
            Ingredients = ingredients,
            AllergenEstimates = allergens,
            Calories = ParseNutritionRange(item.NutritionInfo?.Calories, "kcal"),
            ProteinG = ParseNutritionRange(item.NutritionInfo?.Protein, "g"),
            FatG = ParseNutritionRange(item.NutritionInfo?.Fat, "g"),
            CarbsG = ParseNutritionRange(item.NutritionInfo?.Carbs, "g"),
            ServingSizeGrams = ParseNutritionRange(item.NutritionInfo?.ServingSizeGrams, "g"),
            MenuPhotoUrls = (item.MenuPhotoUrls ?? []).Where(url => !string.IsNullOrWhiteSpace(url)).ToList(),
            PlaceUrl = item.Place,
            ResolvedPlaceUrl = item.ResolvedPlaceUrl,
            MenuSource = item.MenuSource,
            Language = language,
            Provenance = MenuDataProvenance.AiEstimated,
        };
    }

    public static (decimal? Amount, string? Currency) ParsePrice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (null, null);
        }

        var text = raw.Trim();
        string? currency = null;
        if (text.Contains('$') || text.Contains("USD", StringComparison.OrdinalIgnoreCase))
        {
            currency = "USD";
        }
        else if (text.Contains('€') || text.Contains("EUR", StringComparison.OrdinalIgnoreCase))
        {
            currency = "EUR";
        }
        else if (text.Contains("LBP", StringComparison.OrdinalIgnoreCase)
            || text.Contains("LL", StringComparison.OrdinalIgnoreCase)
            || text.Contains('ل'))
        {
            currency = "LBP";
        }

        var numeric = PriceNumberRegex().Replace(text, string.Empty).Trim();
        numeric = NormalizePriceNumeric(numeric);

        if (!decimal.TryParse(numeric, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount < 0)
        {
            return (null, null);
        }

        // Amount without a recognized currency is not usable for display or budget checks.
        return currency is null ? (null, null) : (amount, currency);
    }

    /// <summary>
    /// Distinguishes thousands separators (450,000) from European decimals (11,49)
    /// without inventing exchange rates.
    /// </summary>
    internal static string NormalizePriceNumeric(string numeric)
    {
        if (string.IsNullOrWhiteSpace(numeric))
        {
            return numeric;
        }

        var value = numeric.Trim();
        if (value.Contains(',') && value.Contains('.'))
        {
            // Last separator is the decimal mark (1.234,56 vs 1,234.56).
            if (value.LastIndexOf(',') > value.LastIndexOf('.'))
            {
                return value.Replace(".", string.Empty).Replace(',', '.');
            }

            return value.Replace(",", string.Empty);
        }

        if (value.Contains(','))
        {
            // Exact thousands groups: 450,000 or 1,234,567 — not a decimal comma.
            if (ThousandsGroupedNumberRegex().IsMatch(value))
            {
                return value.Replace(",", string.Empty);
            }

            // European decimal comma: 11,49
            return value.Replace(',', '.');
        }

        return value;
    }

    public static NutritionRangeValue? ParseNutritionRange(string? raw, string defaultUnit)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var match = NutritionRangeRegex().Match(raw);
        if (!match.Success)
        {
            return new NutritionRangeValue { Raw = raw.Trim(), Unit = defaultUnit };
        }

        var min = decimal.Parse(match.Groups["min"].Value, CultureInfo.InvariantCulture);
        var max = match.Groups["max"].Success
            ? decimal.Parse(match.Groups["max"].Value, CultureInfo.InvariantCulture)
            : min;
        var unit = match.Groups["unit"].Success
            ? match.Groups["unit"].Value.Trim()
            : defaultUnit;
        return new NutritionRangeValue
        {
            Raw = raw.Trim(),
            Min = Math.Min(min, max),
            Max = Math.Max(min, max),
            Unit = unit,
        };
    }

    public static string? MapAllergenName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var key = raw.Trim();
        return AllergenMap.TryGetValue(key, out var mapped) ? mapped : null;
    }

    /// <summary>high &gt; medium &gt; low &gt; unknown/missing. Missing stays explicitly unknown (rank 0).</summary>
    public static int ConfidenceRank(string? confidence) =>
        (confidence?.Trim().ToLowerInvariant()) switch
        {
            "high" => 3,
            "medium" => 2,
            "low" => 1,
            _ => 0,
        };

    public static string AllergenIdentityKey(string? mappedCatalogName, string? rawName) =>
        (mappedCatalogName ?? rawName ?? string.Empty).Trim();

    /// <summary>
    /// One entry per normalized allergen name. Strongest confidence wins; ingredient-level
    /// associations on each ingredient document are left untouched by the caller.
    /// </summary>
    public static List<MenuAllergenEstimate> MergeAllergenEstimates(IEnumerable<MenuAllergenEstimate> estimates) =>
        estimates
            .Where(item => !string.IsNullOrWhiteSpace(item.MappedCatalogAllergenName) || !string.IsNullOrWhiteSpace(item.Name))
            .GroupBy(
                item => AllergenIdentityKey(item.MappedCatalogAllergenName, item.Name),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(item => ConfidenceRank(item.Confidence))
                .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.MappedCatalogAllergenName))
                .First())
            .OrderBy(item => item.MappedCatalogAllergenName ?? item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public static List<RestaurantCatalogAllergenDocument> MergeAllergenDocuments(
        IEnumerable<RestaurantCatalogAllergenDocument> estimates) =>
        estimates
            .Where(item => !string.IsNullOrWhiteSpace(item.MappedCatalogAllergenName) || !string.IsNullOrWhiteSpace(item.Name))
            .GroupBy(
                item => AllergenIdentityKey(item.MappedCatalogAllergenName, item.Name),
                StringComparer.OrdinalIgnoreCase)
            .Select(group => group
                .OrderByDescending(item => ConfidenceRank(item.Confidence))
                .ThenByDescending(item => !string.IsNullOrWhiteSpace(item.MappedCatalogAllergenName))
                .First())
            .OrderBy(item => item.MappedCatalogAllergenName ?? item.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static MenuAllergenEstimate MapAllergen(TravelEatAllergenFlag flag) =>
        new()
        {
            Name = flag.Name!.Trim(),
            MappedCatalogAllergenName = MapAllergenName(flag.Name),
            Confidence = string.IsNullOrWhiteSpace(flag.Confidence) ? null : flag.Confidence.Trim().ToLowerInvariant(),
            Provenance = MenuDataProvenance.AiEstimated,
        };

    private static List<MenuAllergenEstimate> CollectAllergens(TravelEatRawItem item)
    {
        var list = new List<MenuAllergenEstimate>();
        foreach (var ingredient in item.Ingredients ?? [])
        {
            foreach (var flag in ingredient.Allergens ?? [])
            {
                if (!string.IsNullOrWhiteSpace(flag.Name))
                {
                    list.Add(MapAllergen(flag));
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(item.Allergens))
        {
            foreach (var part in item.Allergens.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                list.Add(new MenuAllergenEstimate
                {
                    Name = part,
                    MappedCatalogAllergenName = MapAllergenName(part),
                    Confidence = "medium",
                    Provenance = MenuDataProvenance.AiEstimated,
                });
            }
        }

        return MergeAllergenEstimates(list);
    }

    private static IReadOnlyList<NormalizedMenuDish> Deduplicate(IEnumerable<NormalizedMenuDish> dishes) =>
        dishes
            .GroupBy(dish => dish.ExternalDishKey, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();

    private static string StableKey(string seed)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(seed.Trim().ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    [GeneratedRegex(@"[^\d,.\-]", RegexOptions.CultureInvariant)]
    private static partial Regex PriceNumberRegex();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+$", RegexOptions.CultureInvariant)]
    private static partial Regex ThousandsGroupedNumberRegex();

    [GeneratedRegex(
        @"^\s*(?<min>\d+(?:\.\d+)?)\s*(?:(?:-|–|to)\s*(?<max>\d+(?:\.\d+)?))?\s*(?<unit>[A-Za-zμ%]*)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex NutritionRangeRegex();
}
