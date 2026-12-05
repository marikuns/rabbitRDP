using RabbitRDP.Licensing;
using Xunit;

namespace RabbitRDP.Licensing.Tests;

public sealed class LicenseEvaluatorTests
{
    [Fact]
    public void Null_payload_is_free()
    {
        var state = LicenseEvaluator.Evaluate(null);

        Assert.Equal(LicenseMode.Free, state.Mode);
        Assert.True(state.IsFree);
        Assert.False(state.IsPaid);
    }

    [Fact]
    public void Pro_payload_is_pro()
    {
        var state = LicenseEvaluator.Evaluate(new LicensePayload { Edition = LicenseConstants.EditionPro });

        Assert.Equal(LicenseMode.Pro, state.Mode);
        Assert.True(state.IsPro);
        Assert.True(state.IsPaid);
    }

    [Fact]
    public void Vip_payload_is_vip()
    {
        var state = LicenseEvaluator.Evaluate(new LicensePayload { Edition = LicenseConstants.EditionVip });

        Assert.Equal(LicenseMode.Vip, state.Mode);
        Assert.True(state.IsVip);
    }

    [Fact]
    public void Unknown_edition_falls_back_to_free()
    {
        var state = LicenseEvaluator.Evaluate(new LicensePayload { Edition = "business" });

        Assert.Equal(LicenseMode.Free, state.Mode);
        Assert.False(state.IsPaid);
    }

    [Fact]
    public void Cosmetics_do_not_gate_free()
    {
        var free = LicenseEvaluator.Evaluate(null);
        var pro = LicenseEvaluator.Evaluate(new LicensePayload { Edition = LicenseConstants.EditionPro });
        var vip = LicenseEvaluator.Evaluate(new LicensePayload { Edition = LicenseConstants.EditionVip });

        Assert.False(LicenseCosmeticsProvider.For(free).HasBadge);
        Assert.Equal("PRO", LicenseCosmeticsProvider.For(pro).Badge);
        Assert.Equal("VIP", LicenseCosmeticsProvider.For(vip).Badge);
    }

    [Fact]
    public void Log_line_does_not_contain_the_key()
    {
        var state = LicenseEvaluator.Evaluate(new LicensePayload
        {
            Edition = LicenseConstants.EditionPro,
            Lid = "0123456789abcdef",
        });

        var line = state.ToLogLine();

        Assert.Contains("mode=Pro", line);
        Assert.Contains("lid=01234567", line);
        Assert.DoesNotContain("payload", line);
    }
}
