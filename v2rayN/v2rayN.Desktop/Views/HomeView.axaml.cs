using DialogHostAvalonia;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>
/// Главный экран MozhnoVPN в стиле ТВ/мобильного приложения: слева список серверов
/// (флаг, страна, город, пинг с цветом, метка «Лучший»), справа — сфера с щитом
/// (она же кнопка подключения), статус с таймером сессии, выбранный сервер и карточка подписки.
/// </summary>
public partial class HomeView : UserControl
{
    private sealed class RowUi
    {
        public string IndexId { get; init; } = string.Empty;
        public Border Root { get; init; } = null!;
        public TextBlock Title { get; init; } = null!;
        public TextBlock City { get; init; } = null!;
        public TextBlock Flag { get; init; } = null!;
        public TextBlock Ping { get; init; } = null!;
        public Border Badge { get; init; } = null!;
    }

    private static readonly IBrush GoldBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.Gold));
    private static readonly IBrush GreenBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.Green));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.TextMuted));
    private static readonly IBrush PingRedBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.PingRed));
    private static readonly IBrush GoldTextBrush = new SolidColorBrush(Color.Parse(MozhnoBrand.Gold));
    private static readonly IBrush OnGoldBrush = new SolidColorBrush(Color.Parse("#141414"));
    private static readonly IBrush BtnDarkBrush = new SolidColorBrush(Color.Parse("#242424"));

    private readonly Dictionary<string, RowUi> _rows = new();
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _anim;
    private readonly DateTime _animStart = DateTime.UtcNow;
    private readonly ScaleTransform _logoTf = new(0.88, 0.88);
    private readonly ScaleTransform _glowTf = new(1, 1);
    private readonly ScaleTransform _rippleTf = new(1, 1);

    private MainWindowViewModel? _vm;
    private double _logoAlpha = 0.78;
    private double _logoScale = 0.88;
    private bool _busy;
    private bool _pingRequested;
    private string _lastSignature = string.Empty;

    public HomeView()
    {
        InitializeComponent();

        logoLayer.RenderTransform = _logoTf;
        imgGlow.RenderTransformOrigin = RelativePoint.Center;
        imgGlow.RenderTransform = _glowTf;
        ripple.RenderTransform = _rippleTf;

        sphereRoot.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(sphereRoot).Properties.IsLeftButtonPressed)
            {
                await ToggleConnectAsync();
            }
        };
        btnConnect.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnConnect).Properties.IsLeftButtonPressed)
            {
                await ToggleConnectAsync();
            }
        };
        btnRenew.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(btnRenew).Properties.IsLeftButtonPressed)
            {
                OpenRenew();
            }
        };
        btnAcceptQr.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnAcceptQr).Properties.IsLeftButtonPressed && _vm != null)
            {
                await _vm.AddSubscriptionFromPhoneAsync(null);
                await MozhnoAccountService.RefreshAsync(true);
            }
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => OnTick();
        _anim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _anim.Tick += (_, _) => OnAnimTick();
    }

    public void Attach(MainWindowViewModel vm)
    {
        _vm = vm;
        MozhnoAccountService.Changed += OnAccountChanged;
        vm.ProfilesViewModel.ProfileItems.CollectionChanged += (_, _) => { _lastSignature = string.Empty; };
        _ = InitAsync();
    }

    private async Task InitAsync()
    {
        MozhnoAccountService.LoadCache();
        UpdateSubCard();
        RebuildRows();
        _timer.Start();
        _anim.Start();
        _ = MozhnoAccountService.RefreshAsync();
        await Task.Delay(300);
        await MaybeStartPingAsync();
    }

    private void OnAccountChanged()
    {
        Dispatcher.UIThread.Post(UpdateSubCard);
    }

    private void OnTick()
    {
        if (_vm == null)
        {
            return;
        }
        var signature = BuildSignature();
        if (signature != _lastSignature)
        {
            _lastSignature = signature;
            RebuildRows();
        }
        else
        {
            RefreshRows();
        }
        UpdateStatus();
        UpdateSelected();
        UpdateSubCard();
    }

    private string BuildSignature()
    {
        if (_vm == null)
        {
            return string.Empty;
        }
        var items = _vm.ProfilesViewModel.ProfileItems;
        var ids = string.Join(",", items.Select(x => x.IndexId));
        return $"{items.Count}|{ConfigTextHandler.Config.IndexId}|{ids.GetHashCode()}";
    }

    // ── servers list ──

    private void RebuildRows()
    {
        if (_vm == null)
        {
            return;
        }
        serversPanel.Children.Clear();
        _rows.Clear();

        var items = _vm.ProfilesViewModel.ProfileItems.OrderBy(x => x.Sort).ToList();
        txtNoServers.IsVisible = items.Count == 0;
        txtNoServers.Text = "Серверов пока нет.\nДобавьте подписку во вкладке «Подписка».";
        txtLocations.Text = items.Count > 0 ? $"{items.Count} локаций" : string.Empty;

        foreach (var model in items)
        {
            var ui = BuildRow(model);
            _rows[model.IndexId] = ui;
            serversPanel.Children.Add(ui.Root);
        }
        RefreshRows();
        UpdateSelected();
    }

    private RowUi BuildRow(ProfileItemModel model)
    {
        var label = MozhnoBrand.SplitServer(model.Remarks);

        var flag = new TextBlock
        {
            Text = label.Flag.Length > 0 ? label.Flag : "🌐",
            FontSize = 18,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        Grid.SetColumn(flag, 0);

        var title = new TextBlock
        {
            Text = label.Title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.Classes.Add("rowTitle");

        var city = new TextBlock
        {
            Text = label.City,
            FontSize = 12,
            IsVisible = label.City.Length > 0,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        city.Classes.Add("rowCity");

        var texts = new StackPanel
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Spacing = 1,
        };
        texts.Children.Add(title);
        texts.Children.Add(city);
        Grid.SetColumn(texts, 1);

        var badgeText = new TextBlock
        {
            Text = "Лучший",
            FontSize = 10,
            FontWeight = FontWeight.Bold,
            Foreground = AccentBrush(),
        };
        var badge = new Border
        {
            Child = badgeText,
            BorderBrush = AccentBrush(),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            IsVisible = false,
        };
        Grid.SetColumn(badge, 2);

        var ping = new TextBlock
        {
            Text = "—",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            MinWidth = 58,
            TextAlignment = TextAlignment.Right,
        };
        Grid.SetColumn(ping, 3);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("32,*,Auto,Auto"),
        };
        grid.Children.Add(flag);
        grid.Children.Add(texts);
        grid.Children.Add(badge);
        grid.Children.Add(ping);

        var root = new Border { Child = grid };
        root.Classes.Add("row");

        var ui = new RowUi
        {
            IndexId = model.IndexId,
            Root = root,
            Title = title,
            City = city,
            Flag = flag,
            Ping = ping,
            Badge = badge,
        };
        root.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
            {
                await SelectRowAsync(ui.IndexId);
            }
        };
        return ui;
    }

    private void RefreshRows()
    {
        if (_vm == null)
        {
            return;
        }
        var items = _vm.ProfilesViewModel.ProfileItems;
        var bestId = items
            .Where(x => x.Delay > 0)
            .OrderBy(x => x.Delay)
            .Select(x => x.IndexId)
            .FirstOrDefault();
        var activeId = ConfigTextHandler.Config.IndexId;

        foreach (var model in items)
        {
            if (!_rows.TryGetValue(model.IndexId, out var ui))
            {
                continue;
            }
            var label = MozhnoBrand.SplitServer(model.Remarks);
            ui.Title.Text = label.Title;
            ui.City.Text = label.City;
            ui.City.IsVisible = label.City.Length > 0;
            ui.Flag.Text = label.Flag.Length > 0 ? label.Flag : "🌐";

            var delay = model.Delay;
            ui.Ping.Text = MozhnoBrand.FormatPing(delay);
            ui.Ping.Foreground = MozhnoBrand.PingToneOf(delay) switch
            {
                MozhnoBrand.PingTone.Good => GreenBrush,
                MozhnoBrand.PingTone.Mid => AccentBrush(),
                MozhnoBrand.PingTone.Bad => PingRedBrush,
                _ => MutedBrush,
            };
            ui.Badge.IsVisible = model.IndexId == bestId && model.Delay > 0;

            var selected = model.IndexId == activeId;
            if (selected)
            {
                if (!ui.Root.Classes.Contains("selected"))
                {
                    ui.Root.Classes.Add("selected");
                }
            }
            else
            {
                ui.Root.Classes.Remove("selected");
            }
        }
    }

    private async Task SelectRowAsync(string indexId)
    {
        if (_vm == null)
        {
            return;
        }
        var model = _vm.ProfilesViewModel.ProfileItems.FirstOrDefault(x => x.IndexId == indexId);
        if (model == null)
        {
            return;
        }
        _vm.ProfilesViewModel.SelectedProfile = model;
        if (_vm.IsCoreRunning)
        {
            // Меняем сервер на лету — ядро перезапустится на новом.
            await _vm.ProfilesViewModel.SetDefaultServer(indexId);
        }
        else
        {
            await ConfigTextHandler.SetDefaultServerIndex(indexId);
            await _vm.ProfilesViewModel.RefreshServers();
        }
        _lastSignature = string.Empty;
        RefreshRows();
        UpdateSelected();
    }

    private async Task MaybeStartPingAsync()
    {
        if (_vm == null || _pingRequested)
        {
            return;
        }
        var items = _vm.ProfilesViewModel.ProfileItems;
        if (items.Count == 0 || items.Any(x => x.Delay > 0))
        {
            return;
        }
        _pingRequested = true;
        try
        {
            await _vm.ProfilesViewModel.ServerSpeedtest(ESpeedActionType.Mixedtest);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("HomeView.Ping", ex);
        }
    }

    // ── connect / status ──

    private async Task ToggleConnectAsync()
    {
        if (_vm == null || _busy)
        {
            return;
        }
        _busy = true;
        try
        {
            if (_vm.IsCoreRunning)
            {
                UpdateStatus();
                await _vm.DisconnectAsync();
            }
            else
            {
                UpdateStatus();
                _ = MaybeStartPingAsync();
                await _vm.ConnectAsync();
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("HomeView.ToggleConnect", ex);
        }
        finally
        {
            _busy = false;
            UpdateStatus();
            UpdateSelected();
        }
    }

    private void UpdateStatus()
    {
        if (_vm == null)
        {
            return;
        }
        var running = _vm.IsCoreRunning;
        if (_busy && !running)
        {
            txtStatus.Text = "● Подключение…";
            txtStatus.Foreground = AccentBrush();
        }
        else if (running)
        {
            var since = _vm.ConnectedSinceUtc ?? DateTime.UtcNow;
            var elapsed = DateTime.UtcNow - since;
            txtStatus.Text = $"● Подключено · {MozhnoBrand.FormatSession(elapsed)}";
            txtStatus.Foreground = GreenBrush;
        }
        else
        {
            txtStatus.Text = "● Отключено";
            txtStatus.Foreground = MutedForTheme();
        }

        txtConnect.Text = running ? "Отключиться" : "Подключиться";
        if (running)
        {
            btnConnect.Background = BtnDarkBrush;
            txtConnect.Foreground = GoldTextBrush;
        }
        else
        {
            btnConnect.Background = GoldBrush;
            txtConnect.Foreground = OnGoldBrush;
        }
    }

    /// <summary>Золотой акцент темы: в тёмной #FEC901, в светлой — тёмное золото (#B58900).</summary>
    private static IBrush AccentBrush()
    {
        if (Application.Current != null
            && Application.Current.TryGetResource("SemiColorLink", Application.Current.ActualThemeVariant, out var res)
            && res is IBrush brush)
        {
            return brush;
        }
        return GoldTextBrush;
    }

    private static IBrush MutedForTheme()
    {
        // #9B9B9B на светлом фоне (#F8FAFC) бледный — в светлой теме берём тёмно-серый.
        var light = Application.Current?.ActualThemeVariant == ThemeVariant.Light;
        return light ? new SolidColorBrush(Color.Parse("#4F4F4F")) : MutedBrush;
    }

    private void UpdateSelected()
    {
        if (_vm == null)
        {
            return;
        }
        var activeId = ConfigTextHandler.Config.IndexId;
        var model = _vm.ProfilesViewModel.ProfileItems.FirstOrDefault(x => x.IndexId == activeId);
        if (model == null)
        {
            txtSelected.Text = "Сервер не выбран";
            return;
        }
        var label = MozhnoBrand.SplitServer(model.Remarks);
        var ping = model.Delay > 0 ? " · " + MozhnoBrand.FormatPing(model.Delay) : string.Empty;
        var city = label.City.Length > 0 ? " · " + label.City : string.Empty;
        txtSelected.Text = $"{label.Title}{city}{ping}";
    }

    // ── subscription card ──

    /// <summary>Окно «Продление подписки» (варианты → ЮKassa → опрос платежа).</summary>
    private void OpenRenew()
    {
        _ = DialogHost.Show(new RenewView(_vm));
    }

    private void UpdateSubCard()
    {
        var info = MozhnoAccountService.Current;
        subCard.IsVisible = true;
        var renew = false;

        if (!info.HasData)
        {
            if (info.Status == "none")
            {
                txtSubTitle.Text = "Подписка не добавлена — примите её по QR-коду с телефона или добавьте во вкладке «Подписка»";
            }
            else
            {
                txtSubTitle.Text = "Данные подписки загружаются…";
            }
            pgTraffic.Value = 0;
            txtSubDevices.Text = string.Empty;
            btnRenew.IsVisible = false;
            btnAcceptQr.IsVisible = info.Status == "none";
            return;
        }

        btnAcceptQr.IsVisible = false;

        if (info.IsExpired)
        {
            txtSubTitle.Text = "Подписка закончилась";
            renew = true;
        }
        else
        {
            var days = MozhnoBrand.DaysWord(info.DaysLeft);
            var traffic = info.TrafficLimitGb > 0
                ? $" · {MozhnoBrand.FormatTraffic(info.TrafficUsedGb)} из {MozhnoBrand.FormatTraffic(info.TrafficLimitGb)}"
                : " · безлимит";
            var prefix = info.IsTrial ? "Пробный период" : "Осталось";
            txtSubTitle.Text = $"{prefix} {info.DaysLeft} {days}{traffic}";
            renew = MozhnoBrand.ShowRenew(info.Status, info.IsTrial, info.DaysLeft);
        }

        pgTraffic.Value = info.IsExpired ? 1 : MozhnoBrand.TrafficFraction(info.TrafficUsedGb, info.TrafficLimitGb);
        var used = info.DevicesUsed.HasValue ? info.DevicesUsed.Value.ToString() : "?";
        txtSubDevices.Text = info.DeviceLimit > 0
            ? $"Устройств: {used} из {info.DeviceLimit}"
            : $"Устройств: {used}";
        btnRenew.IsVisible = renew;
    }

    // ── sphere animation ──

    private enum HeroState { Idle, Connecting, Connected }

    private void OnAnimTick()
    {
        var running = _vm?.IsCoreRunning ?? false;
        var connecting = _busy && !running;
        var state = running ? HeroState.Connected : connecting ? HeroState.Connecting : HeroState.Idle;

        var t = (DateTime.UtcNow - _animStart).TotalMilliseconds;

        var targetAlpha = state switch
        {
            HeroState.Connected => 1.00,
            HeroState.Connecting => 0.90,
            _ => 0.78,
        };
        var targetScale = state switch
        {
            HeroState.Connected => 1.00,
            HeroState.Connecting => 0.94,
            _ => 0.88,
        };
        _logoAlpha += (targetAlpha - _logoAlpha) * 0.18;
        _logoScale += (targetScale - _logoScale) * 0.18;
        imgShield.Opacity = _logoAlpha;
        _logoTf.ScaleX = _logoScale;
        _logoTf.ScaleY = _logoScale;

        // Пульс слоя свечения: полный цикл 2600 мс (1300 туда + 1300 обратно).
        var strength = state switch
        {
            HeroState.Connected => 1.00,
            HeroState.Connecting => 0.92,
            _ => 0.85,
        };
        var glowPhase = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 2600.0);
        imgGlow.Opacity = (0.55 + 0.45 * glowPhase) * strength;
        var glowScale = 0.94 + 0.12 * glowPhase;
        _glowTf.ScaleX = glowScale;
        _glowTf.ScaleY = glowScale;

        if (state == HeroState.Connected)
        {
            var haloPhase = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 1500.0);
            halo.Opacity = 0.34 + 0.22 * haloPhase;
            var p = (t % 1500.0) / 1500.0;
            ripple.Opacity = 0.62 * (1 - p);
            var rs = 1.0 + 0.26 * p;
            _rippleTf.ScaleX = rs;
            _rippleTf.ScaleY = rs;
            disc.StrokeThickness = 3.2;
        }
        else
        {
            var idlePhase = 0.5 - 0.5 * Math.Cos(2 * Math.PI * t / 3600.0);
            halo.Opacity = (0.16 + 0.14 * idlePhase) * strength;
            ripple.Opacity = 0;
            _rippleTf.ScaleX = 1.0;
            _rippleTf.ScaleY = 1.0;
            disc.StrokeThickness = 2.4;
        }
    }
}
