using RabbitRDP.LicenseServer.Tribute;
using Xunit;

namespace RabbitRDP.LicenseServer.Tests;

public sealed class TributeEditionResolverTests
{
    private static TributeOptions Mapped(params (string Id, string Edition)[] entries)
    {
        var options = new TributeOptions();
        foreach (var (id, edition) in entries)
            options.Products[id] = edition;
        return options;
    }

    [Fact]
    public void Explicit_product_map_wins_over_the_name()
    {
        var edition = TributeEditionResolver.Resolve(Mapped(("456", "vip"), ("457", "pro")),
            500, 1500, 456, "RabbitRDP Pro", 120000, "rub", useAmountThreshold: false);

        Assert.Equal("vip", edition);
    }

    [Theory]
    [InlineData("RabbitRDP Pro", "pro")]
    [InlineData("RabbitRDP VIP", "vip")]
    [InlineData("Доступ VIP навсегда", "vip")]
    [InlineData("Про-версия", "pro")]
    [InlineData("Пробный доступ", null)]
    [InlineData("RabbitRDP Access", null)]
    public void Name_heuristic_respects_word_boundaries(string name, string? expected)
    {
        var edition = TributeEditionResolver.Resolve(Mapped(), 500, 1500, null, name,
            120000, "rub", useAmountThreshold: false);

        Assert.Equal(expected, edition);
    }

    [Theory]
    [InlineData(50000, "pro")]
    [InlineData(150000, "vip")]
    [InlineData(49999, null)]
    [InlineData(0, null)]
    public void Amount_threshold_applies_to_rouble_donations(long amount, string? expected)
    {
        var edition = TributeEditionResolver.Resolve(Mapped(), 500, 1500, null,
            "Support RabbitRDP", amount, "rub", useAmountThreshold: true);

        Assert.Equal(expected, edition);
    }

    [Fact]
    public void Amount_threshold_is_ignored_for_other_currencies()
    {
        var edition = TributeEditionResolver.Resolve(Mapped(), 500, 1500, null,
            "Support RabbitRDP", 150000, "usd", useAmountThreshold: true);

        Assert.Null(edition);
    }

    [Fact]
    public void Amount_threshold_is_not_used_for_products()
    {
        var edition = TributeEditionResolver.Resolve(Mapped(), 500, 1500, null,
            "RabbitRDP Access", 150000, "rub", useAmountThreshold: false);

        Assert.Null(edition);
    }

    [Theory]
    [InlineData(150000L, "rub", 1500L)]
    [InlineData(120000L, "RUB", 1200L)]
    [InlineData(1500L, "usd", 0L)]
    [InlineData(null, "rub", 0L)]
    public void Amount_rub_normalizes_minor_units(long? amount, string currency, long expected)
    {
        Assert.Equal(expected, TributeEditionResolver.AmountRub(amount, currency));
    }
}
