using System.Text.RegularExpressions;
using Metriquee.QueryApi.Models;
using Metriquee.Shared.Apps;

namespace Metriquee.QueryApi.Apps;

/// <summary>Checks and normalises the log-level rules an operator saves for an app.</summary>
public static partial class LogLevelRulesInput
{
    private const int MaxCategoryLength = 200;

    public static LogLevelsResponse View(RegisteredAppDocument app) => new(
        app.LogLevelsVersion,
        app.LogLevels is null,
        app.EffectiveLogLevels
            .OrderBy(r => r.Category.Length == 0 ? 0 : 1).ThenBy(r => r.Category, StringComparer.Ordinal)
            .Select(r => new LogLevelRuleView(r.Category, r.Level)).ToList());

    /// <summary>
    ///     The rules to store, or an error. Categories are prefixes (<c>MyApp.Orders</c>; a trailing <c>.*</c>
    ///     is dropped); the empty category is the default and is added with Information when missing.
    /// </summary>
    public static bool TryNormalize(IReadOnlyList<LogLevelRuleView>? input, out List<LogLevelRuleDocument> rules,
        out string error)
    {
        rules = [];
        error = string.Empty;
        if (input is null)
        {
            error = "Field 'rules' is required.";
            return false;
        }

        if (input.Count > LogLevelRuleDefaults.MaxRules)
        {
            error = $"At most {LogLevelRuleDefaults.MaxRules} rules are allowed.";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in input)
        {
            var category = (rule.Category ?? "").Trim().TrimEnd('*').TrimEnd('.');
            if (category.Length > MaxCategoryLength || !CategoryPattern().IsMatch(category))
            {
                error = $"Category '{rule.Category}' is not valid: use letters, digits, '.', '_' and '-'.";
                return false;
            }

            var level = LogLevelRuleDefaults.Levels.FirstOrDefault(l =>
                string.Equals(l, rule.Level?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (level is null)
            {
                error = $"Level '{rule.Level}' is not valid: use one of {string.Join(", ", LogLevelRuleDefaults.Levels)}.";
                return false;
            }

            if (!seen.Add(category))
            {
                error = category.Length == 0
                    ? "Only one default rule (empty category) is allowed."
                    : $"Category '{category}' appears more than once.";
                return false;
            }

            rules.Add(new LogLevelRuleDocument { Category = category, Level = level });
        }

        if (!seen.Contains("")) rules.Insert(0, new LogLevelRuleDocument { Category = "", Level = "Information" });
        return true;
    }

    [GeneratedRegex("^[A-Za-z0-9_.\\-]*$")]
    private static partial Regex CategoryPattern();
}
