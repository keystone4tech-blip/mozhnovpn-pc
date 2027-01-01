namespace ServiceLib.Common;

/// <summary>
/// Вид текста про срок подписки: истекла → «подписка закончилась»; 0 дней (меньше суток) →
/// «осталось меньше суток»; N дней → «осталось N дней»; срок неизвестен → без текста.
/// </summary>
public enum MozhnoSummaryDaysKind
{
    None,
    Expired,
    LessThanDay,
    Days,
}

/// <summary>
/// Вид строки трафика: потрачено 0 / нет данных → не показывать; лимита нет (total &lt;= 0) →
/// «использовано X · безлимит»; лимит есть → «использовано X из Y».
/// </summary>
public enum MozhnoSummaryTrafficKind
{
    None,
    Unlimited,
    Limited,
}

/// <summary>
/// Строка подписки ПК-клиента — зеркало ТВ-эталона `TvSubscriptionSummarySpec.kt`
/// (владелец 01.01.2027 18:22: «Так должно быть везде — и на ПК, и на телефоне»):
/// вместо непонятного «Осталось 276 дней · безлимит» —
/// «осталось 276 дней  ·  использовано 5,7 ГБ · безлимит»
/// (с лимитом: «использовано 43,7 ГБ из 100 ГБ»; истекла: «подписка закончилась»;
/// трафик 0 / нет данных — блока про трафик нет).
/// Данные — ровно из bootstrap (`traffic_used_gb` / `traffic_limit_gb`, которые отдаёт панель
/// Remnawave: used = upload + download, limit = 0 у безлимита), своё не считаем.
/// </summary>
public static class MozhnoSubscriptionSummary
{
    /// <summary>Разделитель частей строки подписки (как на ТВ: два пробела вокруг точки).</summary>
    public const string Separator = "  ·  ";

    /// <summary>Заголовок истёкшей подписки (как на ТВ: «Подписка закончилась»).</summary>
    public const string ExpiredTitle = "Подписка закончилась";

    /// <summary>
    /// Истекла → EXPIRED; срок неизвестен (null) → NONE; 0 дней (меньше суток) → LESS_THAN_DAY;
    /// N дней → DAYS.
    /// </summary>
    public static MozhnoSummaryDaysKind DaysKind(int? days, bool expired)
    {
        if (expired)
        {
            return MozhnoSummaryDaysKind.Expired;
        }
        if (days == null)
        {
            return MozhnoSummaryDaysKind.None;
        }
        return days <= 0 ? MozhnoSummaryDaysKind.LessThanDay : MozhnoSummaryDaysKind.Days;
    }

    /// <summary>
    /// Потрачено 0 / нет данных → NONE; лимит не задан (limit &lt;= 0) → UNLIMITED;
    /// лимит есть → LIMITED.
    /// </summary>
    public static MozhnoSummaryTrafficKind TrafficKind(double usedGb, double limitGb)
    {
        if (usedGb <= 0)
        {
            return MozhnoSummaryTrafficKind.None;
        }
        return limitGb > 0 ? MozhnoSummaryTrafficKind.Limited : MozhnoSummaryTrafficKind.Unlimited;
    }

    /// <summary>
    /// «осталось 276 дней» / «остался 1 день» / «осталось 3 дня» / «осталось меньше суток» /
    /// «подписка закончилась». null — срока нет (нечего показывать).
    /// </summary>
    public static string? DaysText(int? days, bool expired) => DaysKind(days, expired) switch
    {
        MozhnoSummaryDaysKind.Expired => "подписка закончилась",
        MozhnoSummaryDaysKind.LessThanDay => "осталось меньше суток",
        MozhnoSummaryDaysKind.Days => days == 1
            ? $"остался 1 {MozhnoBrand.DaysWord(1)}"
            : $"осталось {days} {MozhnoBrand.DaysWord(days ?? 0)}",
        _ => null,
    };

    /// <summary>
    /// «использовано 5,7 ГБ · безлимит» (лимита нет) или «использовано 43,7 ГБ из 100 ГБ»
    /// (лимит есть). null — трафика нет / нет данных.
    /// </summary>
    public static string? TrafficText(double usedGb, double limitGb) => TrafficKind(usedGb, limitGb) switch
    {
        MozhnoSummaryTrafficKind.Limited =>
            $"использовано {MozhnoBrand.FormatTraffic(usedGb)} из {MozhnoBrand.FormatTraffic(limitGb)}",
        MozhnoSummaryTrafficKind.Unlimited =>
            $"использовано {MozhnoBrand.FormatTraffic(usedGb)} · безлимит",
        _ => null,
    };

    /// <summary>Склейка непустых частей через <see cref="Separator"/>; пустые и null пропускаются.</summary>
    public static string Join(params string?[] parts) =>
        string.Join(Separator, parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p!.Trim()));

    /// <summary>
    /// Строка подписки целиком: срок + трафик через <see cref="Separator"/>, первая буква
    /// заглавная (строка стоит отдельно, как подпись под карточкой/над шкалой):
    /// «Осталось 276 дней  ·  использовано 5,7 ГБ · безлимит».
    /// </summary>
    public static string Summary(int? days, bool expired, double usedGb, double limitGb)
    {
        var text = Join(DaysText(days, expired), TrafficText(usedGb, limitGb));
        return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
