namespace ServiceLib.Common;

/// <summary>
/// «⚡ Авто (все сервера)» — выбор лучшего сервера по пингу, как на ТВ/телефоне
/// (эталон: TvBrandSpec.bestGuid — минимальный положительный пинг).
/// Чистые функции, покрыты юнит-тестами ServiceLib.Tests.
/// </summary>
public static class MozhnoAutoServer
{
    /// <summary>Заголовок строки «Авто» в списке серверов (как на ТВ/телефоне).</summary>
    public const string RowTitle = "⚡ Авто (все сервера)";

    /// <summary>Подпись строки «Авто», пока замеров ещё нет.</summary>
    public const string RowHint = "Авто выбирает сервер с лучшим пингом";

    /// <summary>
    /// IndexId лучшего сервера: минимальный положительный пинг; при равенстве — первый по порядку
    /// (порядок списка = сортировка серверов по Sort). null — замеров ещё нет.
    /// delay &lt;= 0 — нет замера или сервер недоступен, такие не выбираются.
    /// </summary>
    public static string? PickBest(IEnumerable<(string IndexId, int Delay)>? servers)
    {
        if (servers == null)
        {
            return null;
        }
        string? best = null;
        var bestDelay = int.MaxValue;
        foreach (var (indexId, delay) in servers)
        {
            if (indexId.IsNullOrEmpty() || delay <= 0)
            {
                continue;
            }
            if (delay < bestDelay)
            {
                bestDelay = delay;
                best = indexId;
            }
        }
        return best;
    }

    /// <summary>То же по списку профилей ПК-клиента (ProfileItemModel.Delay).</summary>
    public static string? PickBestModel(IEnumerable<ProfileItemModel>? items)
    {
        if (items == null)
        {
            return null;
        }
        return PickBest(items.Select(x => (x.IndexId, x.Delay)));
    }

    /// <summary>Все ли серверы уже замерены (для плавного первого выбора в «Авто»).</summary>
    public static bool AllMeasured(IEnumerable<ProfileItemModel>? items)
    {
        if (items == null)
        {
            return false;
        }
        var any = false;
        foreach (var item in items)
        {
            any = true;
            if (item.Delay <= 0)
            {
                return false;
            }
        }
        return any;
    }
}
