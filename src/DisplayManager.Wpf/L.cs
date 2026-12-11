using System.Windows.Data;
using System.Windows.Markup;
using DisplayManager.Core;

namespace DisplayManager.Wpf;

internal static class L
{
    private static readonly Dictionary<string, Translation> entries = new(StringComparer.Ordinal);
    public static AppLanguage Language { get; private set; }
    public static XmlLanguage MarkupLanguage => XmlLanguage.GetLanguage(UiText.Culture(Language).IetfLanguageTag);
    public static string Get(string key) => UiText.Get(Language, key);
    public static string Format(string key, params object?[] args) => UiText.Format(Language, key, args);
    public static string Plural(int count, string singular, string plural, string few) =>
        UiText.Plural(Language, count, singular, plural, few);
    public static string? Diagnostic(string? message) => UiText.Diagnostic(Language, message);

    public static Binding Bind(string key)
    {
        if (!entries.TryGetValue(key, out var entry))
            entries.Add(key, entry = new Translation(key));
        return new Binding(nameof(Translation.Value)) { Source = entry, Mode = BindingMode.OneWay };
    }

    public static void SetLanguage(AppLanguage language)
    {
        if (Language == language)
            return;
        Language = language;
        foreach (var entry in entries.Values.ToArray())
            entry.Refresh();
    }

    private sealed class Translation(string key) : ObservableObject
    {
        public string Value => Get(key);
        public void Refresh() => Notify(nameof(Value));
    }
}

[MarkupExtensionReturnType(typeof(object))]
public sealed class LocExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.Bind(key).ProvideValue(serviceProvider);
}
