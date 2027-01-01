using Avalonia.VisualTree;
using v2rayN.Desktop.Common;
using v2rayN.Desktop.Views;

namespace v2rayN.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        try
        {
            Resources["DefaultFontFamily"] = new FontFamily("avares://MozhnoVPN/Assets/Fonts#Manrope");
        }
        catch
        {
            // keep the theme font if Manrope is unavailable
        }

        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;
        Dispatcher.UIThread.UnhandledException += Dispatcher_UnhandledException;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var viewLocator = SimpleViewLocator.Instance;
        DataTemplates.Add(viewLocator);

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            if (!Design.IsDesignMode)
            {
                AppManager.Instance.InitComponents();
                DataContext = StatusBarViewModel.Instance;
            }

            var mainWindowViewModel = new MainWindowViewModel();
            var mainWindow = (MainWindow)viewLocator.Build(mainWindowViewModel);
            mainWindow.ViewModel = mainWindowViewModel;
            desktop.MainWindow = mainWindow;

            // Страховка: после старта окно обязано быть видимым (если lifetime/OnLoaded его скрыли —
            // показываем сами). При «Скрывать при запуске» (AutoHideStartup) — не трогаем.
            // Заодно пишем в лог состояние окна: с ноутбука Get-Process через SSH-сессию всегда
            // отдаёт MainWindowHandle = 0 (другая сессия/рабочий стол), это не показатель.
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    var autoHide = ConfigTextHandler.Config.UiItem.AutoHideStartup;
                    if (!autoHide && !mainWindow.IsVisible)
                    {
                        Logging.SaveLog("MainWindow: окно не показано после старта — показываем принудительно");
                        mainWindow.ShowHideWindow(true);
                    }
                    var hwnd = mainWindow.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
                    Logging.SaveLog($"MainWindow after startup: IsVisible={mainWindow.IsVisible} state={mainWindow.WindowState} hwnd={hwnd} pos={mainWindow.Position} bounds={mainWindow.Bounds}");
                }
                catch (Exception ex)
                {
                    Logging.SaveLog("MainWindow.ShowOnStartup", ex);
                }
            }, DispatcherPriority.Background);

            if (Environment.GetEnvironmentVariable("MOZHNO_THEME_DIAG") == "1")
            {
                DispatcherTimer.RunOnce(() => DumpThemeDiag(mainWindow), TimeSpan.FromSeconds(5));
            }

            if (OperatingSystem.IsMacOS())
            {
                Window.KeyDownEvent.AddClassHandler<Window>(OnMacOSKeyDown, RoutingStrategies.Tunnel);
                Current?.TryGetFeature<IActivatableLifetime>()?.Activated += OnMacOSActivated;
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    #region MacOS

    private static void OnMacOSKeyDown(Window window, KeyEventArgs e)
    {
        if (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Meta)
        {
            e.Handled = true;
            window.Close();
        }
    }

    private void OnMacOSActivated(object? sender, ActivatedEventArgs args)
    {
        if (args.Kind != ActivationKind.Reopen)
        {
            return;
        }

        if ((ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow is not MainWindow mainWindow)
        {
            return;
        }

        var isMiniaturized = MacAppUtils.IsWindowMiniaturized(mainWindow);

        Dispatcher.UIThread.Post(() =>
        {
            if (isMiniaturized)
            {
                RestoreMacOSAccessoryPolicyAfterMiniaturize(mainWindow);
                mainWindow.ShowHideWindow(true);
                return;
            }

            if (!ConfigTextHandler.Config.UiItem.MacOSShowInDock)
            {
                MacAppUtils.SetActivationPolicyAccessory();
            }

            mainWindow.ShowHideWindow(true);
        });
    }

    private static void RestoreMacOSAccessoryPolicyAfterMiniaturize(MainWindow mainWindow)
    {
        if (ConfigTextHandler.Config.UiItem.MacOSShowInDock)
        {
            return;
        }

        mainWindow
            .GetObservable(Window.WindowStateProperty)
            .Skip(1)
            .Where(state => state != WindowState.Minimized)
            .Take(1)
            .ObserveOn(RxSchedulers.MainThreadScheduler)
            .Subscribe(_ => QueueMacOSAccessoryPolicyRestore(mainWindow));
    }

    private static void QueueMacOSAccessoryPolicyRestore(MainWindow mainWindow)
    {
        // AppKit may keep isMiniaturized set until the Dock restore animation finishes.
        DispatcherTimer.RunOnce(() => RestoreMacOSAccessoryPolicy(mainWindow), TimeSpan.FromMilliseconds(300));
    }

    private static void RestoreMacOSAccessoryPolicy(MainWindow mainWindow)
    {
        if (ConfigTextHandler.Config.UiItem.MacOSShowInDock || MacAppUtils.IsWindowMiniaturized(mainWindow))
        {
            return;
        }

        MacAppUtils.SetActivationPolicyAccessory();
        mainWindow.Activate();
        mainWindow.Focus();
    }

    #endregion MacOS

    #region App Event

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject != null)
        {
            Logging.SaveLog("CurrentDomain_UnhandledException", (Exception)e.ExceptionObject);
        }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Logging.SaveLog("TaskScheduler_UnobservedTaskException", e.Exception);
    }

    private void Dispatcher_UnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // An unhandled exception escaping a dispatcher operation on the UI thread
        // terminates the process (SIGABRT on macOS). This is observed when the Mac
        // sleeps/wakes: shutdown- and startup-time callbacks throw while the app is
        // already closing or not fully initialized. Log and keep the process alive.
        try
        {
            Logging.SaveLog("Dispatcher_UnhandledException", e.Exception);
        }
        catch
        {
            // Ignore logging failures
        }
        e.Handled = true;
    }

    private static string DescBrush(object? v)
    {
        if (v is ISolidColorBrush b) return b.Color.ToString() + (b.Opacity < 1 ? "*" + b.Opacity.ToString("0.##") : "");
        if (v is Color c) return c.ToString();
        if (v == null) return "<null>";
        return v.GetType().Name;
    }

    private void DumpThemeDiag(Window mainWindow)
    {
        try
        {
            var sb = new StringBuilder();
            sb.Append("req=").Append(RequestedThemeVariant).Append(" actual=").Append(ActualThemeVariant);
            sb.Append(" winTheme=").Append(mainWindow.ActualThemeVariant);
            sb.Append(" winBg=").Append(DescBrush(mainWindow.Background));
            sb.Append(" transparency=").Append(mainWindow.ActualTransparencyLevel);
            sb.Append(" bounds=").Append(mainWindow.Bounds);
            foreach (var k in new[] { "SemiColorBackground0", "SemiColorFill0", "SemiColorBackground2", "SemiColorBorder", "SemiColorText0", "SemiColorPrimary", "WindowDefaultBackground" })
            {
                var ok = TryGetResource(k, ActualThemeVariant, out var v);
                sb.Append(" | ").Append(k).Append(ok ? "=" + DescBrush(v) : "=<missing>");
            }
            var dh = mainWindow.GetVisualDescendants().OfType<DialogHostAvalonia.DialogHost>().FirstOrDefault();
            sb.Append(" | dhBg=").Append(dh == null ? "<none>" : DescBrush(dh.Background));
            var card = mainWindow.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("card"));
            sb.Append(" | cardBg=").Append(card == null ? "<none>" : DescBrush(card.Background));
            sb.Append(" | visuals=").Append(mainWindow.GetVisualDescendants().Count());
            Logging.SaveLog("THDIAG " + sb);

            var w = (int)Math.Max(1, mainWindow.Bounds.Width);
            var h = (int)Math.Max(1, mainWindow.Bounds.Height);
            var rtb = new RenderTargetBitmap(new PixelSize(w, h), new Vector(96, 96));
            rtb.Render(mainWindow);
            var outDir = Environment.GetEnvironmentVariable("MOZHNO_THEME_DIAG_OUT") ?? "";
            if (outDir.Length > 0)
            {
                Directory.CreateDirectory(outDir);
                var path = Path.Combine(outDir, "thdiag.png");
                rtb.Save(path);
                Logging.SaveLog("THDIAG render saved " + path);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("THDIAG error", ex);
        }
    }

    private async void MenuAddServerViaClipboardClick(object? sender, EventArgs e)
    {
        try
        {
            if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: not null })
            {
                AppEvents.AddServerViaClipboardRequested.Publish();
                await Task.Delay(1000);
            }
        }
        catch (Exception ex)
        {
            Logging.SaveLog("MenuAddServerViaClipboardClick", ex);
        }
    }

    private async void MenuExit_Click(object? sender, EventArgs e)
    {
        await AppManager.Instance.AppExitAsync(false);
        AppManager.Instance.Shutdown(true);
    }

    #endregion App Event
}
