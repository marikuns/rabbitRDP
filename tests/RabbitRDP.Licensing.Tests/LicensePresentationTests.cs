using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicensePresentationTests
{
    [Theory]
    [InlineData("pro", "Pro")]
    [InlineData("vip", "VIP")]
    [InlineData(null, "Free")]
    [InlineData("free", "Free")]
    public void Edition_names(string? edition, string expected)
    {
        Assert.Equal(expected, LicensePresentation.EditionName(edition));
    }

    [Fact]
    public void Free_is_not_presented_as_limited()
    {
        var state = LicenseEvaluator.Evaluate(null);
        var text = LicensePresentation.StatusSummary(state);

        Assert.Contains("бесплатно", text);
        Assert.DoesNotContain("ограничен", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("водян", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Paid_titles_include_the_tier()
    {
        var pro = LicenseEvaluator.Evaluate(new LicensePayload { Edition = "pro" });
        var vip = LicenseEvaluator.Evaluate(new LicensePayload { Edition = "vip" });

        Assert.Contains("Pro", LicensePresentation.StatusTitle(pro));
        Assert.Contains("VIP", LicensePresentation.StatusTitle(vip));
    }
}
