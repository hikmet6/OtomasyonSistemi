using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Tests;

public sealed class CrmRulesTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_person_is_kept_trimmed_and_an_emptied_field_is_null()
    {
        var (clean, problem) = CrmRules.Check(new SaveContactRequest("  Ali Veli ", " Bakım ", "  ", "", null, "   "));

        Assert.Null(problem);
        Assert.Equal(new SaveContactRequest("Ali Veli", "Bakım"), clean);
    }

    [Theory]
    [InlineData("fullName", 0)]
    [InlineData("fullName", ContactLimits.FullName + 1)]
    [InlineData("role", ContactLimits.Role + 1)]
    [InlineData("mobile", ContactLimits.Phone + 1)]
    [InlineData("phone", ContactLimits.Phone + 1)]
    [InlineData("email", 5)]
    [InlineData("note", ContactLimits.Note + 1)]
    public void A_person_is_refused_at_the_field(string field, int length)
    {
        var text = new string('a', length);
        var good = new SaveContactRequest("Ali");
        var request = field switch
        {
            "fullName" => good with { FullName = text },
            "role" => good with { Role = text },
            "mobile" => good with { Mobile = text },
            "phone" => good with { Phone = text },
            "email" => good with { Email = text },
            _ => good with { Note = text },
        };

        Assert.Equal(field, CrmRules.Check(request).Problem?.Field);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(-60, true)]
    public void An_activity_is_not_in_the_future_beyond_the_slack_of_a_clock(int minutes, bool taken)
    {
        var (_, problem) = CrmRules.Check(new SaveActivityRequest(ActivityKind.Phone, Now.AddMinutes(minutes), "Arandı"), Now);

        Assert.Equal(taken ? null : "occurredAt", problem?.Field);
    }

    [Fact]
    public void An_activity_needs_a_known_kind_a_real_day_and_a_text_that_fits()
    {
        var good = new SaveActivityRequest(ActivityKind.Note, Now, " Not ");

        Assert.Equal("Not", CrmRules.Check(good, Now).Clean?.Text);
        Assert.Equal("kind", CrmRules.Check(good with { Kind = 0 }, Now).Problem?.Field);
        Assert.Equal("occurredAt", CrmRules.Check(good with { OccurredAt = default }, Now).Problem?.Field);
        Assert.Equal("occurredAt", CrmRules.Check(good with { OccurredAt = IstanbulTime.StartOf(ReportDays.First).AddTicks(-1) }, Now).Problem?.Field);
        Assert.Equal("text", CrmRules.Check(good with { Text = "  " }, Now).Problem?.Field);
        Assert.Equal("text", CrmRules.Check(good with { Text = new string('a', ActivityLimits.Text + 1) }, Now).Problem?.Field);
        Assert.Null(CrmRules.Check(good with { Text = new string('a', ActivityLimits.Text) }, Now).Problem);
    }

    /// <summary>The ids are stored: a form sent again after an update of the program must find what it made.</summary>
    [Fact]
    public void The_id_of_a_form_never_changes()
    {
        var party = Guid.Parse("11111111-2222-3333-4444-555555555555");

        Assert.Equal(CrmRules.IdOf("contact", party, "anahtar"), CrmRules.IdOf("contact", party, "anahtar"));
        Assert.Equal(Guid.Parse("888d810e-f448-59ff-57ab-ddd3ed4c427d"), CrmRules.IdOf("contact", party, "anahtar"));
        Assert.NotEqual(CrmRules.IdOf("contact", party, "anahtar"), CrmRules.IdOf("activity", party, "anahtar"));
        Assert.NotEqual(CrmRules.IdOf("contact", party, "anahtar"), CrmRules.IdOf("contact", Guid.Empty, "anahtar"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("12345678901234567890123456789012345678901234567890123456789012345")]
    public void A_form_needs_a_key(string? key) => Assert.Equal("idempotencyKey", CrmRules.CheckKey(key)?.Field);

    [Theory]
    [InlineData(-1, 20, "skip")]
    [InlineData(0, 0, "take")]
    [InlineData(0, ActivityLimits.MaxPageSize + 1, "take")]
    [InlineData(0, ActivityLimits.MaxPageSize, null)]
    public void A_page_has_its_limits(int skip, int take, string? field) => Assert.Equal(field, CrmRules.CheckPage(skip, take)?.Field);
}
