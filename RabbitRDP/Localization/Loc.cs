using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RabbitRDP.Localization;

public sealed record LanguageInfo(string Code, string Name);

/// <summary>
/// UI localization for the Avalonia client.
/// Keys are the Russian source strings, so code and XAML stay readable; the active
/// language dictionary maps a source string to its translation.
/// </summary>
public static class Loc
{
    public const string SystemCode = "";
    private const string FallbackCode = "en";
    private const string EmbeddedEnglishResource = "RabbitRDP.locales.en.json";

    private static readonly object Gate = new();
    private static readonly List<LanguageInfo> Languages = new();
    private static readonly Dictionary<string, LocaleData> Locales = new(StringComparer.OrdinalIgnoreCase);
    private static string _directoryPath = Path.Combine(AppContext.BaseDirectory, "locales");

    private static Dictionary<string, string> _active = new(StringComparer.Ordinal);
    private static Dictionary<string, string> _fallback = new(StringComparer.Ordinal);
    private static bool _embeddedLoaded;

    public static string Language { get; private set; } = FallbackCode;

    public static string DirectoryPath => _directoryPath;

    public static bool UsedEmbeddedFallback { get; private set; }

    public static IReadOnlyList<LanguageInfo> AvailableLanguages
    {
        get
        {
            lock (Gate)
                return Languages.ToList();
        }
    }

    public static event Action? LanguageChanged;

    /// <summary>Loads locales and applies the configured language (empty = system).</summary>
    public static void Initialize(string? configured, string? localesDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(localesDirectory))
            _directoryPath = localesDirectory;

        Load();
        Apply(configured, notify: false);
    }

    /// <summary>Applies a language and notifies listeners; returns false for unknown codes.</summary>
    public static bool SetLanguage(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) &&
            !Locales.ContainsKey(configured.Trim()))
        {
            return false;
        }

        Apply(configured, notify: true);
        return true;
    }

    /// <summary>Translates a source (Russian) string; falls back to English, then to the source.</summary>
    public static string T(string? source)
    {
        if (string.IsNullOrEmpty(source))
            return "";

        lock (Gate)
        {
            if (_active.TryGetValue(source, out var translated))
                return translated;

            // Russian is the source language: a missing key stays Russian instead of
            // being replaced by the English fallback dictionary.
            if (!string.Equals(Language, "ru", StringComparison.OrdinalIgnoreCase) &&
                _fallback.TryGetValue(source, out var english))
            {
                return english;
            }

            return source;
        }
    }

    public static string F(string source, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(source), args);

    private static void Load()
    {
        lock (Gate)
        {
            Languages.Clear();
            Locales.Clear();
            _fallback = LoadEmbeddedEnglish();

            foreach (var file in EnumerateLocaleFiles())
            {
                var data = Parse(file);
                if (data is null || string.IsNullOrWhiteSpace(data.Code))
                    continue;

                Locales[data.Code] = data;
                Languages.Add(new LanguageInfo(data.Code, string.IsNullOrWhiteSpace(data.Name) ? data.Code : data.Name));
            }

            Languages.Sort((left, right) => string.Compare(left.Code, right.Code, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static IEnumerable<string> EnumerateLocaleFiles()
    {
        if (!Directory.Exists(DirectoryPath))
            return Array.Empty<string>();

        try
        {
            return Directory.GetFiles(DirectoryPath, "*.json");
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    private static void Apply(string? configured, bool notify)
    {
        lock (Gate)
        {
            var code = ResolveCode(configured);
            Language = code;
            _active = Locales.TryGetValue(code, out var data)
                ? data.Strings
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (notify)
            LanguageChanged?.Invoke();
    }

    private static string ResolveCode(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var requested = configured.Trim();
            if (Locales.ContainsKey(requested))
                return requested;
        }

        // No explicit choice (or an unknown one): follow the system, then English.
        if (Locales.ContainsKey(SystemLanguage()))
            return SystemLanguage();

        if (Locales.ContainsKey(FallbackCode))
            return FallbackCode;

        return Languages.Count > 0 ? Languages[0].Code : FallbackCode;
    }

    private static string SystemLanguage()
    {
        var culture = CultureInfo.CurrentUICulture;
        return culture.TwoLetterISOLanguageName.ToLowerInvariant() switch
        {
            "ru" => "ru",
            _ => "en",
        };
    }

    private static Dictionary<string, string> LoadEmbeddedEnglish()
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            using var stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream(EmbeddedEnglishResource);
            if (stream is null)
                return strings;
            using var document = JsonDocument.Parse(stream);
            ReadStrings(document.RootElement, strings);
            _embeddedLoaded = true;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // The embedded dictionary is a safety net; a broken build resource is not fatal.
        }

        return strings;
    }

    private static void ReadStrings(JsonElement root, Dictionary<string, string> target)
    {
        if (!root.TryGetProperty("strings", out var strings) ||
            strings.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (var entry in strings.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.String)
                target[entry.Name] = entry.Value.GetString() ?? "";
        }
    }

    private static LocaleData? Parse(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (!root.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.String)
                return null;

            var data = new LocaleData
            {
                Code = code.GetString() ?? "",
                Name = root.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                    ? name.GetString() ?? ""
                    : "",
            };

            ReadStrings(root, data.Strings);
            return data;
        }
        catch (Exception exception) when (exception is IOException or JsonException)
        {
            // A damaged file is skipped; the rest of the languages still load.
            return null;
        }
    }

    public static bool HasEmbeddedFallback
    {
        get
        {
            lock (Gate)
                return _embeddedLoaded;
        }
    }

    private sealed class LocaleData
    {
        public string Code { get; init; } = "";
        public string Name { get; init; } = "";
        public Dictionary<string, string> Strings { get; } = new(StringComparer.Ordinal);
    }
}
