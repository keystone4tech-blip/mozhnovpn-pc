using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DialogHostAvalonia;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.Views;

/// <summary>
/// Главный экран MozhnoVPN в стиле ТВ/мобильного приложения: слева список серверов
/// (флаг-картинка, страна, город, пинг с цветом, метка «Лучший»), справа — сфера с щитом
/// (она же кнопка подключения), статус с таймером сессии, выбранный сервер и карточка подписки.
/// Состояние «нет подписки» — как на телефоне: главная кнопка «Подключить по QR-коду»,
/// внизу «У вас нет активной подписки» + «Активировать тестовый период» + «Подключить подписку по QR»
/// (никаких «Осталось N дней · безлимит» и «Продлить» без активной подписки).
/// </summary>
public partial class HomeView : UserControl
{
    private sealed class RowUi
    {
        public string IndexId { get; init; } = string.Empty;
        public string FlagCode { get; set; } = string.Empty;
        public Border Root { get; init; } = null!;
        public TextBlock Title { get; init; } = null!;
        public TextBlock City { get; init; } = null!;
        public Image Flag { get; init; } = null!;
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

    private static readonly Dictionary<string, Bitmap?> FlagCache = new();

    /// <summary>Ключ строки «⚡ Авто (все сервера)» (не совпадает ни с одним IndexId сервера).</summary>
    private const string AutoRowId = "__auto__";

    private readonly Dictionary<string, RowUi> _rows = new();
    private RowUi? _autoRow;
    private bool _autoBusy;
    private DateTime _autoSinceUtc = DateTime.UtcNow;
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
    private bool _trialBusy;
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
                await OnMainActionAsync();
            }
        };
        btnConnect.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnConnect).Properties.IsLeftButtonPressed)
            {
                await OnMainActionAsync();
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
                _lastSignature = string.Empty;
                RebuildRows();
                UpdateSubCard();
            }
        };
        btnTrial.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(btnTrial).Properties.IsLeftButtonPressed)
            {
                await ActivateTrialAsync();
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
        _autoSinceUtc = DateTime.UtcNow;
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
        Dispatcher.UIThread.Post(() =>
        {
            _lastSignature = string.Empty;
            RebuildRows();
            UpdateSubCard();
        });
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
        _ = EnsureAutoServerAsync();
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

    // ── flags ──

    private static Bitmap? LoadFlag(string? code)
    {
        var key = code.IsNotEmpty() ? code! : "_";
        if (FlagCache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var bitmap = LoadFlagCore(key);
        FlagCache[key] = bitmap;
        return bitmap;
    }

    private static Bitmap? LoadFlagCore(string key)
    {
        foreach (var candidate in key == "_" ? new[] { "_" } : new[] { key, "_" })
        {
            try
            {
                using var stream = AssetLoader.Open(new Uri($"avares://MozhnoVPN/Assets/flags/{candidate}.png"));
                return new Bitmap(stream);
            }
            catch (Exception ex)
            {
                Logging.SaveLog($"HomeView.LoadFlag {candidate}", ex);
            }
        }
        return null;
    }

    // ── servers list ──

    /// <summary>
    /// ProfilesViewModel обновил список серверов (RefreshServersBiz). Раньше это делал DataGrid
    /// апстрима через Interaction (ProfilesView); в нашем UI ProfilesView не создаётся, поэтому
    /// MainWindow вызывает этот метод из обработчика Interaction.
    /// </summary>
    public void NotifyServersChanged()
    {
        if (_vm == null)
        {
            return;
        }
        _lastSignature = string.Empty;
        RebuildRows();
        UpdateStatus();
        UpdateSelected();
        UpdateSubCard();
    }

    private void RebuildRows()
    {
        if (_vm == null)
        {
            return;
        }
        serversPanel.Children.Clear();
        _rows.Clear();
        _autoRow = null;

        var items = _vm.ProfilesViewModel.ProfileItems.OrderBy(x => x.Sort).ToList();
        var info = MozhnoAccountService.Current;
        var noSub = IsNoSubscription(info);
        txtNoServers.IsVisible = items.Count == 0;
        txtNoServers.Text = noSub || info.IsExpired
            ? "У вас нет активной подписки.\nНажмите «Подключить по QR-коду» или активируйте тестовый период."
            : "Серверов пока нет.\nОбновите подписку во вкладке «Подписка».";
        txtLocations.Text = items.Count > 0 ? $"{items.Count} {MozhnoBrand.LocationsWord(items.Count)}" : string.Empty;

        // «⚡ Авто (все сервера)» — первой строкой списка (как на ТВ), в счётчик локаций не входит.
        if (items.Count > 0)
        {
            _autoRow = BuildAutoRow();
            serversPanel.Children.Add(_autoRow.Root);
        }

        foreach (var model in items)
        {
            var ui = BuildRow(model);
            _rows[model.IndexId] = ui;
            serversPanel.Children.Add(ui.Root);
        }
        RefreshRows();
        UpdateSelected();
    }

    /// <summary>Строка «⚡ Авто (все сервера)»: золотой глобус вместо флага, подпись лучшего сервера.</summary>
    private RowUi BuildAutoRow()
    {
        // Значок «Авто» — золотой глобус (Assets/flags/auto.png), тот же размер и выравнивание,
        // что и PNG-флаг у строк серверов (26×18, колонка 0), чтобы высота строки не менялась.
        var icon = new Image
        {
            Width = 26,
            Height = 18,
            Stretch = Stretch.Uniform,
            Source = LoadFlag("auto"),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        RenderOptions.SetBitmapInterpolationMode(icon, BitmapInterpolationMode.HighQuality);
        Grid.SetColumn(icon, 0);

        var title = new TextBlock
        {
            Text = MozhnoAutoServer.RowTitle,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        title.Classes.Add("rowTitle");

        var hint = new TextBlock
        {
            Text = MozhnoAutoServer.RowHint,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        hint.Classes.Add("rowCity");

        var texts = new StackPanel
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Spacing = 1,
        };
        texts.Children.Add(title);
        texts.Children.Add(hint);
        Grid.SetColumn(texts, 1);

        var ping = new TextBlock
        {
            Text = string.Empty,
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
            ColumnDefinitions = new ColumnDefinitions("36,*,Auto,Auto"),
        };
        grid.Children.Add(icon);
        grid.Children.Add(texts);
        grid.Children.Add(ping);

        var root = new Border { Child = grid };
        root.Classes.Add("row");

        var ui = new RowUi
        {
            IndexId = AutoRowId,
            Root = root,
            Title = title,
            City = hint,
            Flag = icon,
            Ping = ping,
        };
        root.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(root).Properties.IsLeftButtonPressed)
            {
                await SelectAutoRowAsync();
            }
        };
        return ui;
    }

    private RowUi BuildRow(ProfileItemModel model)
    {
        var label = MozhnoBrand.SplitServer(model.Remarks);

        var flag = new Image
        {
            Width = 26,
            Height = 18,
            Stretch = Stretch.Uniform,
            Source = LoadFlag(label.FlagCode),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
        };
        RenderOptions.SetBitmapInterpolationMode(flag, BitmapInterpolationMode.HighQuality);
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
            Foreground = OnGoldBrush,
        };
        var badge = new Border
        {
            Child = badgeText,
            Background = GoldBrush,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 2),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            IsVisible = false,
        };
        Grid.SetColumn(badge, 2);

        var ping = new TextBlock
        {
            Text = string.Empty,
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
            ColumnDefinitions = new ColumnDefinitions("36,*,Auto,Auto"),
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
            FlagCode = label.FlagCode,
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
        var bestId = MozhnoAutoServer.PickBestModel(items);
        var activeId = ConfigTextHandler.Config.IndexId;
        var auto = AutoModeOn();

        if (_autoRow != null)
        {
            var bestModel = bestId != null ? items.FirstOrDefault(x => x.IndexId == bestId) : null;
            if (bestModel != null)
            {
                var bestLabel = MozhnoBrand.SplitServer(bestModel.Remarks);
                var bestCity = bestLabel.City.Length > 0 ? " · " + bestLabel.City : string.Empty;
                _autoRow.City.Text = $"Лучший: {bestLabel.Title}{bestCity}";
                _autoRow.Ping.Text = MozhnoBrand.FormatPing(bestModel.Delay);
                _autoRow.Ping.Foreground = PingBrush(bestModel.Delay);
            }
            else
            {
                _autoRow.City.Text = MozhnoAutoServer.RowHint;
                _autoRow.Ping.Text = string.Empty;
            }
            SetRowSelected(_autoRow.Root, auto);
        }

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
            if (ui.FlagCode != label.FlagCode)
            {
                ui.FlagCode = label.FlagCode;
                ui.Flag.Source = LoadFlag(label.FlagCode);
            }

            var delay = model.Delay;
            ui.Ping.Text = MozhnoBrand.FormatPing(delay);
            ui.Ping.Foreground = PingBrush(delay);
            ui.Badge.IsVisible = model.IndexId == bestId && model.Delay > 0;

            // В режиме «Авто» золотая рамка — на строке «Авто», а не на сервере.
            SetRowSelected(ui.Root, !auto && model.IndexId == activeId);
        }
    }

    private static IBrush PingBrush(int delay) => MozhnoBrand.PingToneOf(delay) switch
    {
        MozhnoBrand.PingTone.Good => GreenBrush,
        MozhnoBrand.PingTone.Mid => AccentBrush(),
        MozhnoBrand.PingTone.Bad => PingRedBrush,
        _ => MutedBrush,
    };

    private static void SetRowSelected(Border root, bool selected)
    {
        if (selected)
        {
            if (!root.Classes.Contains("selected"))
            {
                root.Classes.Add("selected");
            }
        }
        else
        {
            root.Classes.Remove("selected");
        }
    }

    private static bool AutoModeOn() => ConfigTextHandler.Config.UiItem?.AutoServer == true;

    /// <summary>Запомнить выбор «Авто» в guiNConfig.json — чтобы он сохранялся после перезапуска.</summary>
    private async Task SetAutoModeAsync(bool on)
    {
        var ui = ConfigTextHandler.Config.UiItem;
        if (ui == null || ui.AutoServer == on)
        {
            return;
        }
        ui.AutoServer = on;
        _autoSinceUtc = DateTime.UtcNow;
        await ConfigTextHandler.SaveConfig();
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
        // Ручной выбор сервера выключает режим «Авто».
        await SetAutoModeAsync(false);
        await ApplyServerAsync(indexId);
        _lastSignature = string.Empty;
        RefreshRows();
        UpdateSelected();
    }

    /// <summary>Переключить активный сервер (и перезапустить ядро, если оно запущено).</summary>
    private async Task ApplyServerAsync(string indexId)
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
    }

    /// <summary>Клик по «⚡ Авто (все сервера)»: включить «Авто» и подключиться к лучшему по пингу.</summary>
    private async Task SelectAutoRowAsync()
    {
        if (_vm == null || _autoBusy)
        {
            return;
        }
        _autoBusy = true;
        try
        {
            await SetAutoModeAsync(true);
            var items = _vm.ProfilesViewModel.ProfileItems;
            var bestId = MozhnoAutoServer.PickBestModel(items);
            if (bestId == null)
            {
                // Пингов ещё нет — запускаем замер, ждём первый круг и выбираем лучший.
                _ = MaybeStartPingAsync(force: true);
                bestId = await WaitBestAsync();
            }
            if (bestId != null)
            {
                await ApplyServerAsync(bestId);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("HomeView.SelectAuto", ex);
        }
        finally
        {
            _autoBusy = false;
        }
        RefreshRows();
        UpdateStatus();
        UpdateSelected();
    }

    /// <summary>Ждём первый круг замеров пингов (все серверы или до 8 с), затем отдаём лучший.</summary>
    private async Task<string?> WaitBestAsync()
    {
        if (_vm == null)
        {
            return null;
        }
        var start = DateTime.UtcNow;
        while (DateTime.UtcNow - start < TimeSpan.FromSeconds(20))
        {
            await Task.Delay(400);
            var items = _vm.ProfilesViewModel.ProfileItems;
            if (items.Count == 0)
            {
                return null;
            }
            var best = MozhnoAutoServer.PickBestModel(items);
            if (best == null)
            {
                continue;
            }
            if (MozhnoAutoServer.AllMeasured(items) || DateTime.UtcNow - start > TimeSpan.FromSeconds(8))
            {
                return best;
            }
        }
        return MozhnoAutoServer.PickBestModel(_vm.ProfilesViewModel.ProfileItems);
    }

    /// <summary>
    /// В режиме «Авто» держим активным лучший по пингу сервер: как только пришли замеры —
    /// переключаемся на лучшего (пока идут замеры, ждём до 10 с, чтобы не дёргать ядро).
    /// </summary>
    private async Task EnsureAutoServerAsync()
    {
        if (_vm == null || _autoBusy || !AutoModeOn())
        {
            return;
        }
        var items = _vm.ProfilesViewModel.ProfileItems;
        if (items.Count == 0)
        {
            return;
        }
        var bestId = MozhnoAutoServer.PickBestModel(items);
        if (bestId == null)
        {
            return;
        }
        if (DateTime.UtcNow - _autoSinceUtc < TimeSpan.FromSeconds(10) && !MozhnoAutoServer.AllMeasured(items))
        {
            return;
        }
        if (bestId == ConfigTextHandler.Config.IndexId)
        {
            return;
        }
        _autoBusy = true;
        try
        {
            await ApplyServerAsync(bestId);
        }
        catch (Exception ex)
        {
            Logging.SaveLog("HomeView.AutoSwitch", ex);
        }
        finally
        {
            _autoBusy = false;
        }
    }

    private async Task MaybeStartPingAsync(bool force = false)
    {
        if (_vm == null || (_pingRequested && !force))
        {
            return;
        }
        var items = _vm.ProfilesViewModel.ProfileItems;
        if (items.Count == 0 || (!force && items.Any(x => x.Delay > 0)))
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

    /// <summary>Нет подписки вообще (не истекла, а не добавлена).</summary>
    private static bool IsNoSubscription(MozhnoAccountInfo info) => !info.HasData && info.Status == "none";

    private bool NoSubscriptionNow() => IsNoSubscription(MozhnoAccountService.Current);

    /// <summary>Главная кнопка/сфера: нет подписки → окно «Получение подписки по QR», иначе вкл/выкл VPN.</summary>
    private async Task OnMainActionAsync()
    {
        if (_vm == null || _busy)
        {
            return;
        }
        if (NoSubscriptionNow())
        {
            _busy = true;
            try
            {
                await _vm.AddSubscriptionFromPhoneAsync(null);
                await MozhnoAccountService.RefreshAsync(true);
                _lastSignature = string.Empty;
                RebuildRows();
                UpdateSubCard();
            }
            catch (Exception ex)
            {
                Logging.SaveLog("HomeView.ConnectByQr", ex);
            }
            finally
            {
                _busy = false;
                UpdateStatus();
            }
            return;
        }
        await ToggleConnectAsync();
    }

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

    private async Task ActivateTrialAsync()
    {
        if (_vm == null || _trialBusy)
        {
            return;
        }
        _trialBusy = true;
        try
        {
            btnTrial.IsEnabled = false;
            var error = await _vm.ActivateTrialAndApplyAsync();
            if (error != null)
            {
                NoticeManager.Instance.Enqueue(error);
            }
            await MozhnoAccountService.RefreshAsync(true);
            _pingRequested = false;
            _lastSignature = string.Empty;
            RebuildRows();
            UpdateSubCard();
            _ = MaybeStartPingAsync();
        }
        catch (Exception ex)
        {
            Logging.SaveLog("HomeView.ActivateTrial", ex);
        }
        finally
        {
            _trialBusy = false;
            btnTrial.IsEnabled = true;
        }
    }

    private void UpdateStatus()
    {
        if (_vm == null)
        {
            return;
        }
        var noSub = NoSubscriptionNow();
        var running = _vm.IsCoreRunning;

        if (noSub)
        {
            txtStatus.Text = "● Отключено";
            txtStatus.Foreground = MutedForTheme();
        }
        else if (_busy && !running)
        {
            txtStatus.Text = "● Подключается…";
            txtStatus.Foreground = GoldBrush;
        }
        else if (running)
        {
            var since = _vm.ConnectedSinceUtc ?? DateTime.UtcNow;
            var elapsed = DateTime.UtcNow - since;
            txtStatus.Text = $"● Подключено · {MozhnoBrand.FormatSession(elapsed)}";
            // Золото — наш цвет статуса (как на ТВ); зелёный только у «хорошего» пинга ≤50 мс.
            txtStatus.Foreground = GoldBrush;
        }
        else
        {
            txtStatus.Text = "● Отключено";
            txtStatus.Foreground = MutedForTheme();
        }

        txtConnect.Text = noSub
            ? "Подключить по QR-коду"
            : running ? "Отключиться" : "Подключиться";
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

        // Нет подписки вовсе — как на телефоне: без шкалы трафика и без «Продлить».
        if (IsNoSubscription(info))
        {
            txtSubTitle.Text = "У вас нет активной подписки";
            pgTraffic.IsVisible = false;
            pgTraffic.SetFraction(0);
            txtSubDevices.IsVisible = false;
            txtSubDevices.Text = string.Empty;
            btnRenew.IsVisible = false;
            txtSubHint.IsVisible = true;
            if (info.TrialAvailable && info.TrialDays > 0)
            {
                var days = MozhnoBrand.DaysWord(info.TrialDays);
                txtSubHint.Text = $"Подарочный тестовый период на {info.TrialDays} {days} — безлимит, все серверы сразу. Или подключите подписку по QR-коду с телефона.";
                btnTrial.IsVisible = true;
                txtTrial.Text = $"Активировать тестовый период · {info.TrialDays} {days}";
            }
            else
            {
                txtSubHint.Text = "Активируйте тестовый период или подключите подписку по QR-коду с телефона — серверы появятся здесь автоматически.";
                btnTrial.IsVisible = false;
            }
            btnAcceptQr.IsVisible = true;
            return;
        }

        btnTrial.IsVisible = false;

        if (!info.HasData)
        {
            // Статус ещё не получен (первый bootstrap / загрузка).
            txtSubTitle.Text = info.Status == "blocked" ? "Подписка заблокирована" : "Загружаем данные подписки…";
            txtSubHint.IsVisible = false;
            pgTraffic.IsVisible = false;
            pgTraffic.SetFraction(0);
            txtSubDevices.IsVisible = false;
            txtSubDevices.Text = string.Empty;
            btnRenew.IsVisible = false;
            btnAcceptQr.IsVisible = false;
            return;
        }

        if (info.IsExpired)
        {
            txtSubTitle.Text = MozhnoSubscriptionSummary.ExpiredTitle;
            txtSubHint.IsVisible = true;
            txtSubHint.Text = "Доступ к серверам приостановлен. Продлите подписку или подключите новую по QR-коду с телефона.";
            pgTraffic.IsVisible = false;
            pgTraffic.SetFraction(0);
            txtSubDevices.IsVisible = false;
            txtSubDevices.Text = string.Empty;
            btnRenew.IsVisible = true;
            btnAcceptQr.IsVisible = true;
            return;
        }

        // Формат как на ТВ (TvSubscriptionSummarySpec, владелец 01.01.2027 18:22):
        // «Осталось 277 дней  ·  использовано 5,7 ГБ · безлимит» / «… использовано 43,7 ГБ из 100 ГБ».
        // Данные — ровно из bootstrap (traffic_used_gb / traffic_limit_gb панели Remnawave).
        var summary = MozhnoSubscriptionSummary.Summary(
            info.DaysLeft, false, info.TrafficUsedGb, info.TrafficLimitGb);
        txtSubTitle.Text = summary.Length > 0
            ? summary
            : info.IsTrial ? "Пробный период" : "Подписка активна";
        txtSubHint.IsVisible = false;
        pgTraffic.IsVisible = true;
        pgTraffic.SetFraction(MozhnoBrand.TrafficFraction(info.TrafficUsedGb, info.TrafficLimitGb));
        txtSubDevices.IsVisible = true;
        var used = info.DevicesUsed.HasValue ? info.DevicesUsed.Value.ToString() : "?";
        txtSubDevices.Text = info.DeviceLimit > 0
            ? $"Устройств: {used} из {info.DeviceLimit}"
            : $"Устройств: {used}";
        btnRenew.IsVisible = MozhnoBrand.ShowRenew(info.Status, info.IsTrial, info.DaysLeft);
        btnAcceptQr.IsVisible = false;
    }

    // ── sphere animation ──

    private enum HeroState { Idle, Connecting, Connected }

    private void OnAnimTick()
    {
        var running = _vm?.IsCoreRunning ?? false;
        var connecting = _busy && !running && !NoSubscriptionNow();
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
