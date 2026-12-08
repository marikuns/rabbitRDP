using RabbitRDP.Localization;
using Xunit;

namespace RabbitRDP.Tests;

public sealed class LocalizationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(),
        "rabbitrdp-localization-tests", Guid.NewGuid().ToString("N"));

    public LocalizationTests()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "ru.json"),
            """{"code":"ru","name":"Русский","strings":{}}""");
        File.WriteAllText(Path.Combine(_directory, "en.json"),
            """{"code":"en","name":"English","strings":{"Сохранить":"Save","Привет, {0}!":"Hello, {0}!"}}""");
    }

    [Fact]
    public void Translates_known_strings()
    {
        Loc.Initialize("en", _directory);

        Assert.Equal("en", Loc.Language);
        Assert.Equal("Save", Loc.T("Сохранить"));
        Assert.Equal("Hello, Ann!", Loc.F("Привет, {0}!", "Ann"));
    }

    [Fact]
    public void Russian_returns_the_source_string()
    {
        Loc.Initialize("ru", _directory);

        Assert.Equal("ru", Loc.Language);
        Assert.Equal("Сохранить", Loc.T("Сохранить"));
    }

    [Fact]
    public void Unknown_key_falls_back_to_the_source()
    {
        Loc.Initialize("en", _directory);

        Assert.Equal("Неизвестная строка", Loc.T("Неизвестная строка"));
    }

    [Fact]
    public void Unknown_language_resolves_to_an_available_one()
    {
        Loc.Initialize("de", _directory);

        Assert.Contains(Loc.AvailableLanguages, language => language.Code == Loc.Language);
    }

    [Fact]
    public void Lists_both_languages_from_the_directory()
    {
        Loc.Initialize("ru", _directory);

        Assert.Contains(Loc.AvailableLanguages, language => language.Code == "ru");
        Assert.Contains(Loc.AvailableLanguages, language => language.Code == "en");
    }

    [Fact]
    public void Missing_directory_uses_the_embedded_english_dictionary()
    {
        var missing = Path.Combine(_directory, "missing");
        Loc.Initialize("en", missing);

        Assert.True(Loc.HasEmbeddedFallback);
        Assert.Equal("Save", Loc.T("Сохранить"));
    }

    [Fact]
    public void Language_change_raises_the_event()
    {
        Loc.Initialize("ru", _directory);
        var raised = 0;
        void Handler() => raised++;

        Loc.LanguageChanged += Handler;
        try
        {
            Assert.True(Loc.SetLanguage("en"));
        }
        finally
        {
            Loc.LanguageChanged -= Handler;
        }

        Assert.Equal(1, raised);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }
}
