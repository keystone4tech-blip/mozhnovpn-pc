namespace v2rayN.Desktop.Views;

/// <summary>
/// Тонкая шкала трафика подписки (как полоса на ТВ, `TvHomeTab.kt`): заполнение = used / limit,
/// при безлимите (limit &lt;= 0) — пусто (шкала без деления, дорожка видна).
/// </summary>
public partial class TrafficScale : UserControl
{
    public TrafficScale()
    {
        InitializeComponent();
    }

    /// <summary>Доля заполнения 0..1; при безлимите/нет данных — 0 (пустая шкала).</summary>
    public void SetFraction(double fraction)
    {
        var value = double.IsNaN(fraction) || double.IsInfinity(fraction) ? 0 : Math.Clamp(fraction, 0, 1);
        // Ненулевой расход — минимум 2 % (как на ТВ: полоска не должна быть невидимой).
        if (value > 0 && value < 0.02)
        {
            value = 0.02;
        }
        scaleRoot.ColumnDefinitions[0].Width = new GridLength(value, GridUnitType.Star);
        scaleRoot.ColumnDefinitions[1].Width = new GridLength(1 - value, GridUnitType.Star);
    }
}
