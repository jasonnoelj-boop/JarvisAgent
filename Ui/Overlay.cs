using System.Windows.Media.Animation;
using System.Windows.Threading;

// A see-through layer over every screen. Clicks pass straight through it. It draws a glowing
// cyan JARVIS ring around one spot for about 3 seconds, then fades away.
class Overlay : Window
{
    readonly Canvas canvas = new();
    readonly DispatcherTimer fadeTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    IntPtr handle;
    int shown; // counts rings, so an old fade never hides a newer ring

    public Overlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Top = 0;
        Width = Height = 1;
        Title = "Jarvis pointer";
        Content = canvas;
        handle = new WindowInteropHelper(this).EnsureHandle();
        // Click-through, never takes focus, and stays out of Alt+Tab.
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20 | 0x80000 | 0x80 | 0x08000000);
        fadeTimer.Tick += (_, _) => FadeOut();
    }

    // bounds are real screen pixels, as Windows UI Automation gives them.
    public void Ring(Rect bounds, string label = null)
    {
        var ring = ++shown;
        fadeTimer.Stop();
        canvas.Children.Clear();
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;

        // Cover every monitor, in real pixels, then work out how real pixels map to this window's drawing units.
        int x = GetSystemMetrics(76), y = GetSystemMetrics(77), w = GetSystemMetrics(78), h = GetSystemMetrics(79);
        SetWindowPos(handle, new IntPtr(-1), x, y, w, h, 0x0010 | 0x0040); // topmost, no activate, show
        if (!IsVisible) Show();
        SetWindowPos(handle, new IntPtr(-1), x, y, w, h, 0x0010 | 0x0040);
        var toUnits = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice ?? Matrix.Identity;
        var centre = toUnits.Transform(new Point(bounds.X + bounds.Width / 2 - x, bounds.Y + bounds.Height / 2 - y));
        var size = Math.Max(56, Math.Max(bounds.Width, bounds.Height) * 1.25 + 24) * toUnits.M11;

        var cyan = Color.FromRgb(0x2F, 0xE6, 0xFF);
        var group = new Grid { Width = size + 40, Height = size + 40, RenderTransformOrigin = new Point(0.5, 0.5) };
        Ellipse Circle(double diameter, double thickness, byte alpha, DoubleCollection dashes = null) => new()
        {
            Width = diameter, Height = diameter, StrokeThickness = thickness, Stroke = new SolidColorBrush(Color.FromArgb(alpha, cyan.R, cyan.G, cyan.B)),
            StrokeDashArray = dashes, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        var glow = Circle(size, 4, 255);
        glow.Effect = new DropShadowEffect { Color = cyan, BlurRadius = 22, ShadowDepth = 0, Opacity = 1 };
        var inner = Circle(size - 14, 1.5, 170, new DoubleCollection { 6, 4 });
        var outer = Circle(size + 18, 2, 120, new DoubleCollection { 18, 10 });
        foreach (var part in new[] { outer, glow, inner }) group.Children.Add(part);
        Spin(inner, 360, 4);
        Spin(outer, -360, 7);

        Canvas.SetLeft(group, centre.X - group.Width / 2);
        Canvas.SetTop(group, centre.Y - group.Height / 2);
        canvas.Children.Add(group);

        // A small tag under the ring, like "in Notepad, behind", when the thing is hidden by another window.
        if (!string.IsNullOrEmpty(label))
        {
            var tag = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 8, 30, 40)), BorderBrush = new SolidColorBrush(cyan),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3),
                Child = new TextBlock { Text = label, Foreground = new SolidColorBrush(cyan), FontSize = 13, FontFamily = new FontFamily("Segoe UI") },
                Effect = new DropShadowEffect { Color = cyan, BlurRadius = 10, ShadowDepth = 0, Opacity = 0.7 }
            };
            tag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var left = Math.Max(4, centre.X - tag.DesiredSize.Width / 2);
            var below = centre.Y + size / 2 + 16;
            // Near the bottom of the screen the tag goes above the ring instead.
            var top = below + tag.DesiredSize.Height > h * toUnits.M22 - 4 ? centre.Y - size / 2 - 16 - tag.DesiredSize.Height : below;
            Canvas.SetLeft(tag, left);
            Canvas.SetTop(tag, top);
            canvas.Children.Add(tag);
            tag.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.3)));
        }

        // Pops in from a bigger ring, like a target lock.
        var pop = new ScaleTransform(1.6, 1.6);
        group.RenderTransform = pop;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var grow = new DoubleAnimation(1.6, 1, TimeSpan.FromSeconds(0.35)) { EasingFunction = ease };
        pop.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        pop.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        group.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(0.2)));
        fadeTimer.Tag = ring;
        fadeTimer.Start();
    }

    void FadeOut()
    {
        fadeTimer.Stop();
        var ring = shown;
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.6));
        fade.Completed += (_, _) =>
        {
            if (ring != shown) return;
            canvas.Children.Clear();
            Hide();
        };
        BeginAnimation(OpacityProperty, fade);
    }

    static void Spin(UIElement element, double degrees, double seconds)
    {
        var turn = new RotateTransform();
        element.RenderTransform = turn;
        turn.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, degrees, TimeSpan.FromSeconds(seconds)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr handle, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
}
