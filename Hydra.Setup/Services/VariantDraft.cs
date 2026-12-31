using System.Text.RegularExpressions;

namespace Hydra.Setup.Services;

public sealed record VariantDraft(string Template, bool Saved, OptionType[] Types)
{
    public bool IsValid() =>
        Types is { Length: <= 50 } &&
        Types.All(t => t != null && !string.IsNullOrWhiteSpace(t.DisplayName) && t.DisplayName.Length <= 100 &&
            Regex.IsMatch(t.Key ?? "", @"\A[a-z][a-z0-9_-]{0,63}\z") &&
            t.DisplayType is >= 1 and <= 4 && t.DisplayOrder >= 0 &&
            t.Values is { Length: <= 100 } && t.Values.All(v => !string.IsNullOrWhiteSpace(v) && v.Length <= 100) &&
            (t.Colors == null || t.Colors.Count <= t.Values.Length && t.Colors.All(pair =>
                t.Values.Contains(pair.Key) && Regex.IsMatch(pair.Value ?? "", @"\A#[a-fA-F0-9]{6}\z"))) &&
            t.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == t.Values.Length) &&
        Types.Select(t => t.Key).Distinct().Count() == Types.Length;
}

public sealed record OptionType(string Key, string DisplayName, int DisplayOrder, bool IsEnabled,
    bool IsVariant, bool Filterable, int DisplayType, string[] Values, Dictionary<string, string>? Colors = null);
