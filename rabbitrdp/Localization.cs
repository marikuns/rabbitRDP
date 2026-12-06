using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;

namespace RabbitRDP;

/// <summary>One language discovered in the <c>locales</c> directory.</summary>
public sealed record LanguageInfo(string Code, string Name, bool Embedded = false);

/// <summary>
/// Application localization: loads JSON dictionaries from <c>locales</c> next to the
/// executable and keeps the built-in English dictionary as a mandatory fallback.
/// The selected language can be switched at runtime with <see cref="SetLanguage"/>;
/// XAML strings use dynamic resources, so open windows update immediately.
/// </summary>
internal static class Loc
{
    private const string FallbackCode = "en";
    private const string ResourcePrefix = "Loc.";
    private static readonly Dictionary<string, string> Strings = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Fallback = new(StringComparer.Ordinal);
    private static readonly List<LanguageInfo> Languages = new();
    private static readonly List<LocaleData> Locales = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static LocaleData _embedded =
        new(FallbackCode, "English", new Dictionary<string, string>(StringComparer.Ordinal));

    public static string Language { get; private set; } = FallbackCode;

    public static IReadOnlyList<LanguageInfo> AvailableLanguages => Languages;

    public static string DirectoryPath => Path.Combine(AppContext.BaseDirectory, "locales");

    /// <summary>True when no usable language file was found and the built-in EN was used.</summary>
    public static bool UsedEmbeddedFallback { get; private set; }

    /// <summary>Raised after the runtime language has actually changed.</summary>
    public static event Action? LanguageChanged;

    /// <summary>
    /// Resolves the UI language and loads its strings. <paramref name="configured"/>
    /// is the value of <c>config.json:language</c>; an empty value means "system".
    /// </summary>
    public static void Initialize(string? configured)
    {
        Strings.Clear();
        Fallback.Clear();
        Languages.Clear();
        Locales.Clear();

        _embedded = LoadEmbeddedEnglish();
        foreach (var pair in _embedded.Strings)
            Fallback[pair.Key] = pair.Value;

        Locales.AddRange(LoadDirectory());
        foreach (var locale in Locales)
        {
            if (Languages.Any(l => SameCode(l.Code, locale.Code)))
                continue;
            Languages.Add(new LanguageInfo(locale.Code, locale.Name));
        }

        if (!Languages.Any(l => SameCode(l.Code, FallbackCode)))
            Languages.Add(new LanguageInfo(FallbackCode, _embedded.Name, Embedded: true));

        ApplyLanguage(configured);
        Languages.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        PublishResources();

        Log.WriteRaw("INFO",
            $"locales: language={Language}, files={Locales.Count}, " +
            $"fallback={UsedEmbeddedFallback}, dir={DirectoryPath}");
    }

    /// <summary>
    /// Switches the UI language at runtime. An empty <paramref name="configured"/>
    /// selects the system language. Returns true when the effective language changed.
    /// </summary>
    public static bool SetLanguage(string? configured)
    {
        var previous = Language;
        ApplyLanguage(configured);
        PublishResources();
        if (string.Equals(previous, Language, StringComparison.OrdinalIgnoreCase))
            return false;

        Log.WriteRaw("INFO", $"locales: switched to {Language} without restart");
        LanguageChanged?.Invoke();
        return true;
    }

    /// <summary>Localized string for the key; falls back to English, then to the key itself.</summary>
    public static string T(string? key)
    {
        if (string.IsNullOrEmpty(key))
            return "";
        if (Strings.TryGetValue(key, out var value))
            return value;
        if (Fallback.TryGetValue(key, out value))
            return value;
        return key;
    }

    /// <summary>Localized string formatted with <see cref="string.Format"/>.</summary>
    public static string F(string key, params object?[] args)
    {
        var text = T(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, text, args);
        }
        catch (FormatException)
        {
            return text;
        }
    }

    private static void ApplyLanguage(string? configured)
    {
        Strings.Clear();

        var system = SystemLanguage();
        string? chosen = null;
        if (!string.IsNullOrWhiteSpace(configured))
            chosen = Languages.FirstOrDefault(l => SameCode(l.Code, configured.Trim()))?.Code;
        chosen ??= Languages.FirstOrDefault(l => SameCode(l.Code, system))?.Code;
        chosen ??= FallbackCode;

        var selected = Locales.FirstOrDefault(l => SameCode(l.Code, chosen));
        if (selected is not null)
        {
            foreach (var pair in selected.Strings)
                Strings[pair.Key] = pair.Value;
            UsedEmbeddedFallback = false;
        }
        else
        {
            foreach (var pair in Fallback)
                Strings[pair.Key] = pair.Value;
            UsedEmbeddedFallback = true;
            chosen = FallbackCode;
        }

        Language = chosen;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(chosen);
        }
        catch
        {
            // an unusual file code must not break the UI
        }
    }

    /// <summary>
    /// Publishes all effective strings into <see cref="Application.Resources"/> so XAML
    /// dynamic-resource bindings update immediately. Runs on the UI thread.
    /// </summary>
    private static void PublishResources()
    {
        var app = Application.Current;
        if (app is null)
            return;

        var resources = app.Resources;
        var oldKeys = resources.Keys
            .OfType<string>()
            .Where(k => k.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .ToList();
        foreach (var key in oldKeys)
            resources.Remove(key);

        var effective = new Dictionary<string, string>(Fallback, StringComparer.Ordinal);
        foreach (var pair in Strings)
            effective[pair.Key] = pair.Value;
        foreach (var pair in effective)
            resources[ResourcePrefix + pair.Key] = pair.Value;
    }

    private static bool SameCode(string? first, string? second) =>
        !string.IsNullOrWhiteSpace(first) && string.Equals(first.Trim(), second?.Trim(),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Installed OS UI language: ru* → "ru", everything else → "en".</summary>
    private static string SystemLanguage()
    {
        var culture = CultureInfo.InstalledUICulture;
        if (string.IsNullOrWhiteSpace(culture.Name))
            culture = CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase)
            ? "ru"
            : "en";
    }

    private static List<LocaleData> LoadDirectory()
    {
        var result = new List<LocaleData>();
        try
        {
            var directory = DirectoryPath;
            if (!Directory.Exists(directory))
                return result;

            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var locale = Parse(File.ReadAllText(file, Encoding.UTF8));
                    if (locale is null)
                    {
                        Log.WriteRaw("WARN", $"locales: '{Path.GetFileName(file)}' skipped (missing code/strings)");
                        continue;
                    }
                    result.Add(locale);
                }
                catch (Exception ex)
                {
                    Log.WriteRaw("WARN", $"locales: '{Path.GetFileName(file)}' failed: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"locales: cannot scan '{DirectoryPath}': {ex.Message}");
        }
        return result;
    }

    private static LocaleData? Parse(string json)
    {
        var file = JsonSerializer.Deserialize<LocaleFile>(json, JsonOptions);
        if (file is null || string.IsNullOrWhiteSpace(file.Code) || file.Strings is null)
            return null;

        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in file.Strings)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
                continue;
            strings[pair.Key] = pair.Value;
        }

        return new LocaleData(
            file.Code.Trim(),
            string.IsNullOrWhiteSpace(file.Name) ? file.Code.Trim() : file.Name.Trim(),
            strings);
    }

    private static LocaleData LoadEmbeddedEnglish()
    {
        try
        {
            var assembly = typeof(Loc).Assembly;
            var resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("locales.en.json", StringComparison.OrdinalIgnoreCase));
            if (resource is null)
                return new LocaleData(FallbackCode, "English", new Dictionary<string, string>(StringComparer.Ordinal));

            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream is null)
                return new LocaleData(FallbackCode, "English", new Dictionary<string, string>(StringComparer.Ordinal));

            using var reader = new StreamReader(stream, Encoding.UTF8);
            var locale = Parse(reader.ReadToEnd());
            return locale ?? new LocaleData(FallbackCode, "English",
                new Dictionary<string, string>(StringComparer.Ordinal));
        }
        catch (Exception ex)
        {
            Log.WriteRaw("WARN", $"locales: embedded en.json failed: {ex.Message}");
            return new LocaleData(FallbackCode, "English", new Dictionary<string, string>(StringComparer.Ordinal));
        }
    }

    private sealed class LocaleFile
    {
        public string? Code { get; set; }
        public string? Name { get; set; }
        public Dictionary<string, string>? Strings { get; set; }
    }

    private sealed record LocaleData(string Code, string Name, Dictionary<string, string> Strings);
}

/// <summary>
/// XAML markup extension: <c>{local:Loc key}</c>. Resolves through a dynamic resource
/// so open windows switch language immediately when <see cref="Loc.SetLanguage"/> runs.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        if (string.IsNullOrWhiteSpace(Key))
            return "";
        return ((MarkupExtension)new DynamicResourceExtension("Loc." + Key))
            .ProvideValue(serviceProvider);
    }
}
