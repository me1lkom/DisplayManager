using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DisplayManager.Core;

internal static class UiText
{
    private static readonly Lazy<Dictionary<string, string>> Russian = new(() =>
    {
        using var stream = typeof(UiText).Assembly.GetManifestResourceStream("DisplayManager.Strings.ru.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    });

    private static readonly Lazy<(string Key, Regex Pattern)[]> DiagnosticPatterns = new(() =>
        Russian.Value.Keys.Where(key => key.StartsWith("!", StringComparison.Ordinal))
            .Select(key => (key, new Regex("\\A" + Regex.Escape(key[1..]).Replace(@"\{0}", "(.+)").Replace(@"\{1}", "(.+)") + "\\z",
                RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking))).ToArray());

    internal static IReadOnlyDictionary<string, string> Translations => Russian.Value;

    public static CultureInfo Culture(AppLanguage language) =>
        CultureInfo.GetCultureInfo(language == AppLanguage.Russian ? "ru-RU" : "en-US");

    public static string Get(AppLanguage language, string key) =>
        language == AppLanguage.Russian ? Russian.Value.GetValueOrDefault(key, key) : key;

    public static string Format(AppLanguage language, string key, params object?[] args) =>
        string.Format(Culture(language), Get(language, key), args);

    public static string Plural(AppLanguage language, int count, string singular, string plural, string few)
    {
        string key = language == AppLanguage.Russian
            ? count % 100 is >= 11 and <= 14 ? plural : count % 10 == 1 ? singular : count % 10 is >= 2 and <= 4 ? few : plural
            : count == 1 ? singular : plural;
        return Format(language, key, count);
    }

    public static string? Diagnostic(AppLanguage language, string? message)
    {
        if (message is null || language != AppLanguage.Russian)
            return message;
        if (Russian.Value.TryGetValue(message, out var translation))
            return translation;
        foreach (var (key, pattern) in DiagnosticPatterns.Value)
        {
            var match = pattern.Match(message);
            if (match.Success)
                return Format(language, key, match.Groups.Cast<Group>().Skip(1).Select(group => Diagnostic(language, group.Value)).ToArray());
        }
        return message;
    }
}
