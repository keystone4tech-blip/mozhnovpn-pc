namespace ServiceLib.Tests.Common;

/// <summary>
/// Строка подписки на ПК — формат как на ТВ (`TvSubscriptionSummarySpec.kt`, владелец 01.01.2027 18:22):
/// «осталось 276 дней  ·  использовано 4,7 ГБ · безлимит» / «использовано 4,7 ГБ из 100 ГБ»,
/// истекла → «подписка закончилась», нулевой трафик → блока про трафик нет.
/// </summary>
public class MozhnoSubscriptionSummaryTests
{
    [Test]
    public async Task DaysKind_CoversExpiredLessThanDayAndCount()
    {
        await MozhnoSubscriptionSummary.DaysKind(276, expired: false).Should().BeEqualTo(MozhnoSummaryDaysKind.Days);
        await MozhnoSubscriptionSummary.DaysKind(3, expired: false).Should().BeEqualTo(MozhnoSummaryDaysKind.Days);
        await MozhnoSubscriptionSummary.DaysKind(1, expired: false).Should().BeEqualTo(MozhnoSummaryDaysKind.Days);
        await MozhnoSubscriptionSummary.DaysKind(0, expired: false).Should().BeEqualTo(MozhnoSummaryDaysKind.LessThanDay);
        await MozhnoSubscriptionSummary.DaysKind(null, expired: false).Should().BeEqualTo(MozhnoSummaryDaysKind.None);
        // Истекла — всегда «подписка закончилась», даже если остаток посчитался нулём или null.
        await MozhnoSubscriptionSummary.DaysKind(0, expired: true).Should().BeEqualTo(MozhnoSummaryDaysKind.Expired);
        await MozhnoSubscriptionSummary.DaysKind(null, expired: true).Should().BeEqualTo(MozhnoSummaryDaysKind.Expired);
    }

    [Test]
    public async Task TrafficKind_IsUnlimitedWhenLimitIsZero()
    {
        // 4,7 ГБ без лимита (limit == 0) → «безлимит» словом.
        await MozhnoSubscriptionSummary.TrafficKind(4.7, 0).Should().BeEqualTo(MozhnoSummaryTrafficKind.Unlimited);
        await MozhnoSubscriptionSummary.TrafficKind(1.0, -1).Should().BeEqualTo(MozhnoSummaryTrafficKind.Unlimited);
        // Лимит задан → «использовано X из Y».
        await MozhnoSubscriptionSummary.TrafficKind(4.7, 100).Should().BeEqualTo(MozhnoSummaryTrafficKind.Limited);
        // Потрачено 0 / нет данных — блок не выводим.
        await MozhnoSubscriptionSummary.TrafficKind(0, 0).Should().BeEqualTo(MozhnoSummaryTrafficKind.None);
        await MozhnoSubscriptionSummary.TrafficKind(0, 100).Should().BeEqualTo(MozhnoSummaryTrafficKind.None);
    }

    [Test]
    public async Task DaysText_FormatsLikeTv()
    {
        await MozhnoSubscriptionSummary.DaysText(276, expired: false).Should().BeEqualTo("осталось 276 дней");
        await MozhnoSubscriptionSummary.DaysText(3, expired: false).Should().BeEqualTo("осталось 3 дня");
        await MozhnoSubscriptionSummary.DaysText(1, expired: false).Should().BeEqualTo("остался 1 день");
        await MozhnoSubscriptionSummary.DaysText(0, expired: false).Should().BeEqualTo("осталось меньше суток");
        await MozhnoSubscriptionSummary.DaysText(null, expired: false).Should().BeNull();
        await MozhnoSubscriptionSummary.DaysText(5, expired: true).Should().BeEqualTo("подписка закончилась");
    }

    [Test]
    public async Task TrafficText_UnlimitedAndLimited()
    {
        await MozhnoSubscriptionSummary.TrafficText(4.7, 0).Should().BeEqualTo("использовано 4,7 ГБ · безлимит");
        await MozhnoSubscriptionSummary.TrafficText(5.707593514584005, 0).Should().BeEqualTo("использовано 5,7 ГБ · безлимит");
        await MozhnoSubscriptionSummary.TrafficText(43.7, 100).Should().BeEqualTo("использовано 43,7 ГБ из 100 ГБ");
        await MozhnoSubscriptionSummary.TrafficText(43.7, 200).Should().BeEqualTo("использовано 43,7 ГБ из 200 ГБ");
        // Трафик 0 / нет данных — блока про трафик нет.
        await MozhnoSubscriptionSummary.TrafficText(0, 0).Should().BeNull();
        await MozhnoSubscriptionSummary.TrafficText(0, 100).Should().BeNull();
    }

    [Test]
    public async Task Join_SkipsEmptyPartsAndKeepsSeparator()
    {
        await MozhnoSubscriptionSummary.Separator.Should().BeEqualTo("  ·  ");
        await MozhnoSubscriptionSummary
            .Join("осталось 276 дней", "использовано 4,7 ГБ · безлимит")
            .Should().BeEqualTo("осталось 276 дней  ·  использовано 4,7 ГБ · безлимит");
        await MozhnoSubscriptionSummary.Join("осталось 276 дней", null).Should().BeEqualTo("осталось 276 дней");
        await MozhnoSubscriptionSummary.Join(null, "использовано 4,7 ГБ · безлимит").Should().BeEqualTo("использовано 4,7 ГБ · безлимит");
        await MozhnoSubscriptionSummary.Join(null, "", "  ").Should().BeEqualTo(string.Empty);
    }

    [Test]
    public async Task Summary_IsFullLineWithCapitalFirstLetter()
    {
        await MozhnoSubscriptionSummary.Summary(277, expired: false, 5.707593514584005, 0)
            .Should().BeEqualTo("Осталось 277 дней  ·  использовано 5,7 ГБ · безлимит");
        await MozhnoSubscriptionSummary.Summary(24, expired: false, 43.7, 200)
            .Should().BeEqualTo("Осталось 24 дня  ·  использовано 43,7 ГБ из 200 ГБ");
        // Срок известен, трафика ещё нет — только срок.
        await MozhnoSubscriptionSummary.Summary(10, expired: false, 0, 100)
            .Should().BeEqualTo("Осталось 10 дней");
        // Истекла — «подписка закончилась» + трафик (если он есть).
        await MozhnoSubscriptionSummary.Summary(0, expired: true, 0, 0)
            .Should().BeEqualTo("Подписка закончилась");
        // Нет данных вовсе — пустая строка (заголовок показывает вьюха).
        await MozhnoSubscriptionSummary.Summary(null, expired: false, 0, 0)
            .Should().BeEqualTo(string.Empty);
    }

    [Test]
    public async Task Fraction_MatchesUsedOfLimitAndStaysEmptyForUnlimited()
    {
        var limited = MozhnoBrand.TrafficFraction(43.7, 100);
        await (Math.Abs(limited - 0.437) < 1e-9).Should().BeTrue();
        await MozhnoBrand.TrafficFraction(250, 100).Should().BeEqualTo(1.0);
        await MozhnoBrand.TrafficFraction(5.7, 0).Should().BeEqualTo(0.0);
        await MozhnoBrand.TrafficFraction(0, 0).Should().BeEqualTo(0.0);
    }

    [Test]
    public async Task ExpiredTitle_MatchesTv()
    {
        await MozhnoSubscriptionSummary.ExpiredTitle.Should().BeEqualTo("Подписка закончилась");
    }
}
