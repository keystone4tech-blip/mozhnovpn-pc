namespace v2rayN.Desktop.Base;

public class WindowBase<TViewModel> : ReactiveWindow<TViewModel> where TViewModel : class
{
    public WindowBase()
    {
        Loaded += OnLoaded;
        Loaded += (s, e) =>
        {
            if (Owner != null && !ShowInTaskbar)
            {
                CanMinimize = false;
            }
        };
    }

    private void ReactiveWindowBase_Closed(object? sender, EventArgs e)
    {
        throw new NotImplementedException();
    }

    protected virtual void OnLoaded(object? sender, RoutedEventArgs e)
    {
        try
        {
            var sizeItem = ConfigTextHandler.GetWindowSizeItem(GetType().Name);
            if (sizeItem is null)
            {
                return;
            }

            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var workingArea = screen.WorkingArea;
            var bounds = screen.Bounds;
            var frameDiff = (FrameSize ?? ClientSize) - ClientSize;

            // Как и в главном окне (MainWindow.ApplyPlacement): окно обязано влезать в
            // «безопасную зону» — пересечение рабочей области с прямоугольником bounds/scaling
            // в физических пикселях (при 1920×1200 @125% это 1536×960 px, ровно то, что видно
            // в DPI-unaware скриншотах). Иначе окно «Получение подписки по QR» (480×660 DIP =
            // 872 px) центрировалось по 1920×1140 и уезжало нижним краем за 960 px.
            var safePxW = Math.Min(workingArea.Width, (int)Math.Floor(bounds.Width / scaling));
            var safePxH = Math.Min(workingArea.Height, (int)Math.Floor(bounds.Height / scaling));
            var safeW = safePxW / scaling;
            var safeH = safePxH / scaling;

            var width = Math.Min(sizeItem.Width, Math.Max(200, safeW - 20 - frameDiff.Width));
            var height = Math.Min(sizeItem.Height, Math.Max(200, safeH - 20 - frameDiff.Height));

            Width = Math.Round(width);
            Height = Math.Round(height);

            var totalWidth = (Width + frameDiff.Width) * scaling;
            var totalHeight = (Height + frameDiff.Height) * scaling;

            var x = workingArea.X + ((safePxW - totalWidth) / 2);
            var y = workingArea.Y + ((safePxH - totalHeight) / 2);
            var maxX = Math.Max(workingArea.X, workingArea.X + safePxW - (int)totalWidth);
            var maxY = Math.Max(workingArea.Y, workingArea.Y + safePxH - (int)totalHeight);
            Position = new PixelPoint(Math.Clamp((int)x, workingArea.X, maxX), Math.Clamp((int)y, workingArea.Y, maxY));
        }
        catch { }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        try
        {
            ConfigTextHandler.SaveWindowSizeItem(GetType().Name, Width, Height);
        }
        catch { }
    }
}
