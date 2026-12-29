// The glass window: orb, Wii-style buttons, glass panels and chat bubbles.
partial class AgentWindow : Window
{
    readonly StackPanel chat = new();
    readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox input = new() { Width = 300, Height = 36, VerticalContentAlignment = VerticalAlignment.Center,
        Padding = new Thickness(10, 0, 10, 0), Background = Paint("#CCFFFFFF"), BorderBrush = Paint("#665FA8C8") };
    readonly Button send = Pill("Send");
    readonly Button live = Pill("Live: OFF");
    readonly Button hush = Pill("Stop talking");
    readonly ComboBox voices = new() { Height = 30, Margin = new Thickness(0, 4, 0, 8) };
    readonly TextBlock status = new() { Text = "Starting...", Foreground = Brushes.White, FontSize = 36, TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap, Width = 460,
        Effect = new DropShadowEffect { Color = Color.FromRgb(20, 80, 120), BlurRadius = 8, ShadowDepth = 2, Opacity = 0.5 } };
    readonly TextBlock folderLabel = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Paint("#FF17394D") };
    readonly TextBlock micLabel = new() { Text = "MICROPHONE: OFF", FontWeight = FontWeights.SemiBold, Foreground = Paint("#FF17394D") };
    readonly TextBlock clock = new() { Width = 200, TextAlignment = TextAlignment.Center, FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Paint("#FF1F4E68") };
    readonly Polyline[] waves = new Polyline[9];
    readonly Rectangle[] bars = new Rectangle[24];
    double level, phase, swell;
    readonly Button record = Pill("Record my voice");
    readonly ScaleTransform wobble = new(1, 1, 671.5, 378.5);
    readonly TranslateTransform drift = new();
    readonly Ellipse[] ripples = new Ellipse[3];
    readonly Ellipse[] fizz = new Ellipse[22];

    public AgentWindow()
    {
        Title = "Jarvis";
        Width = 1200;
        Height = 715;
        MinWidth = 900;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        // Liquid glass: Windows blurs whatever is behind this window.
        Background = Brushes.Transparent;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            GlassFrameThickness = new Thickness(-1), CaptionHeight = 40, ResizeBorderThickness = new Thickness(6)
        });
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle).CompositionTarget.BackgroundColor = Colors.Transparent;
            var light = 0;
            DwmSetWindowAttribute(handle, 20, ref light, sizeof(int));
            var acrylic = 3;
            var result = DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int));
            Program.Log("glass result " + result);
            if (result != 0) Background = Paint("#FFA9CBDB");
        };

        Content = BuildScreen();
        send.IsDefault = true;
        live.IsEnabled = false;

        FillVoiceList();
        SetUpMute();

        send.Click += async (_, _) =>
        {
            var task = input.Text.Trim();
            if (task.Length == 0 || busy || root == null) return;
            input.Clear();
            await Handle(task);
        };
        hush.Click += (_, _) => { voice.SpeakAsyncCancelAll(); player?.Stop(); };
        record.Click += (_, _) => ToggleRecording();
        live.Click += (_, _) => ToggleLive();
        Loaded += async (_, _) => await Setup();
        Closing += (_, _) => { mic?.StopRecording(); voice.SpeakAsyncCancelAll(); player?.Stop(); try { voiceServer?.Kill(true); } catch { } };
        Closed += (_, _) => overlay?.Close();
        CompositionTarget.Rendering += (_, _) => Animate();
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    async Task Setup()
    {
        try
        {
            root = Path.TrimEndingDirectorySeparator(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            folderLabel.Text = "Searches: " + root;
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
            var memory = File.Exists(memoryFile) ? File.ReadAllText(memoryFile) : "";
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = SystemPrompt(memory) });
            Say("Folder", root);
            WarmUpModel();
            await LoadSpeechModel();
            live.IsEnabled = true;
            StartVoiceServer();
            Program.Log("ready");
            status.Text = "Ready";
        }
        catch (Exception e) { Say("Error", e.Message); }
    }

    void Say(string who, string text)
    {
        Program.Log($"{who}: {(text.Length > 200 ? text[..200] : text)}");
        var mine = who == "You";
        var small = who != "You" && who != "Jarvis" && who != "Claude";
        chat.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 8, 14, 8),
            Margin = new Thickness(0, 4, 0, 4),
            MaxWidth = 250,
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Background = Paint(who == "Error" ? "#FFFFD9D4" : mine ? "#FF2F7FB8" : small ? "#66FFFFFF" : "#F2FFFFFF"),
            Child = new TextBlock
            {
                Text = small || who == "Claude" ? $"{who}: {text}" : text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = small ? 12 : 14,
                Foreground = mine ? Brushes.White : Paint("#FF17394D")
            }
        });
        scroller.ScrollToEnd();
    }

    static SolidColorBrush Paint(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    static Button Pill(string text) => new()
    {
        Content = text, MinWidth = 110, Height = 38, Margin = new Thickness(5, 0, 5, 0), Style = WiiButton
    };

    // Glossy white capsule with a blue glow on hover, like a console menu.
    static readonly Style WiiButton = (Style)XamlReader.Parse(@"
<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
  <Setter Property='Foreground' Value='#FF5F6B75'/>
  <Setter Property='FontFamily' Value='Arial Rounded MT Bold, Segoe UI'/>
  <Setter Property='Cursor' Value='Hand'/>
  <Setter Property='Template'>
    <Setter.Value>
      <ControlTemplate TargetType='Button'>
        <Border x:Name='body' CornerRadius='19' BorderThickness='3' BorderBrush='#FFB9C3CC' Padding='16,0'
                RenderTransformOrigin='0.5,0.5'>
          <Border.Background>
            <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
              <GradientStop Color='#FFFFFFFF' Offset='0'/>
              <GradientStop Color='#FFF6F8FA' Offset='0.5'/>
              <GradientStop Color='#FFDDE3E9' Offset='1'/>
            </LinearGradientBrush>
          </Border.Background>
          <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
        </Border>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Setter TargetName='body' Property='BorderBrush' Value='#FF34BEED'/>
            <Setter TargetName='body' Property='RenderTransform'>
              <Setter.Value><ScaleTransform ScaleX='1.08' ScaleY='1.08'/></Setter.Value>
            </Setter>
            <Setter TargetName='body' Property='Effect'>
              <Setter.Value><DropShadowEffect Color='#FF34BEED' BlurRadius='18' ShadowDepth='0'/></Setter.Value>
            </Setter>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'>
            <Setter TargetName='body' Property='RenderTransform'>
              <Setter.Value><ScaleTransform ScaleX='0.95' ScaleY='0.95'/></Setter.Value>
            </Setter>
          </Trigger>
          <Trigger Property='IsEnabled' Value='False'>
            <Setter TargetName='body' Property='Opacity' Value='0.55'/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
</Style>");

    // Everything is placed on a 1344 x 756 canvas, then scaled to fit the window.
    Viewbox BuildScreen()
    {
        var screen = new Canvas { Width = 1344, Height = 756 };
        void Place(UIElement element, double x, double y)
        {
            Canvas.SetLeft(element, x);
            Canvas.SetTop(element, y);
            screen.Children.Add(element);
        }

        Place(new Border { Width = 1344, Height = 46, Background = Paint("#45FFFFFF") }, 0, 0);
        Place(new TextBlock { Text = "JARVIS \u2022 VOICE ASSISTANT", FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Paint("#FF1F4E68") }, 24, 10);
        Place(clock, 572, 8);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => clock.Text = DateTime.Now.ToString("h:mm tt");
        timer.Start();

        for (var i = 0; i < ripples.Length; i++)
        {
            ripples[i] = new Ellipse { Stroke = Paint("#FF7FE3F5"), StrokeThickness = 3, IsHitTestVisible = false };
            screen.Children.Add(ripples[i]);
        }

        var ball = new Canvas { Width = 1344, Height = 756 };
        ball.RenderTransform = new TransformGroup { Children = { wobble, drift } };
        var picture = Path.Combine(AppContext.BaseDirectory, "background.png");
        if (File.Exists(picture))
            ball.Children.Add(new Image { Width = 1344, Height = 756, Source = new BitmapImage(new Uri(picture)) });
        for (var i = 0; i < fizz.Length; i++)
        {
            var size = 6 + i * 7 % 17;
            fizz[i] = new Ellipse
            {
                Width = size, Height = size, Stroke = Paint("#AAFFFFFF"), StrokeThickness = 1,
                Fill = new RadialGradientBrush(Color.FromArgb(170, 255, 255, 255), Color.FromArgb(20, 255, 255, 255))
                    { GradientOrigin = new Point(0.3, 0.3) }
            };
            ball.Children.Add(fizz[i]);
        }
        for (var i = 0; i < waves.Length; i++)
        {
            waves[i] = new Polyline { Stroke = Brushes.White, StrokeThickness = i == 0 ? 2.6 : 1, Opacity = Math.Max(0.2, 1 - i * 0.11) };
            ball.Children.Add(waves[i]);
        }
        screen.Children.Add(ball);
        Place(status, 442, 492);

        var talk = new DockPanel();
        var heading = new TextBlock { Text = "ACTIVE CONVERSATION", FontWeight = FontWeights.SemiBold, Foreground = Paint("#FF17394D"), Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(heading, Dock.Top);
        talk.Children.Add(heading);
        scroller.Content = chat;
        talk.Children.Add(scroller);
        Place(Glass(talk, 310, 540), 28, 80);

        var meter = new StackPanel { Orientation = Orientation.Horizontal, Height = 56, Margin = new Thickness(0, 0, 0, 8) };
        for (var i = 0; i < bars.Length; i++)
        {
            bars[i] = new Rectangle { Width = 6, Height = 3, Margin = new Thickness(2, 0, 2, 0), RadiusX = 2, RadiusY = 2,
                Fill = Paint("#FF3FA9A0"), VerticalAlignment = VerticalAlignment.Bottom };
            meter.Children.Add(bars[i]);
        }
        var side = new StackPanel();
        side.Children.Add(meter);
        side.Children.Add(micLabel);
        side.Children.Add(new TextBlock { Text = "VOICE", Margin = new Thickness(0, 10, 0, 0), Foreground = Paint("#FF17394D") });
        side.Children.Add(voices);
        side.Children.Add(record);
        side.Children.Add(new TextBlock { Text = "VOICE PITCH", Margin = new Thickness(0, 8, 0, 0), Foreground = Paint("#FF17394D") });
        if (File.Exists(pitchFile) && double.TryParse(File.ReadAllText(pitchFile), out var saved)) pitch.Value = saved;
        pitch.ValueChanged += (_, _) => File.WriteAllText(pitchFile, pitch.Value.ToString());
        side.Children.Add(pitch);
        side.Children.Add(folderLabel);
        Place(Glass(side, 290, 360), 1030, 80);

        var controls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var volume = new Slider { Minimum = 0, Maximum = 100, Value = 100, Width = 110, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
        volume.ValueChanged += (_, e) => voice.Volume = (int)e.NewValue;
        var clear = Pill("Clear chat");
        clear.Click += (_, _) =>
        {
            if (busy) return;
            chat.Children.Clear();
            while (messages.Count > 1) messages.RemoveAt(1);
        };
        foreach (var item in new UIElement[] { live, mute, volume, hush, clear, input, send }) controls.Children.Add(item);
        Place(Glass(controls, 1100, 72), 122, 672);

        return new Viewbox { Child = screen, Stretch = Stretch.Uniform };
    }

    static Border Glass(UIElement child, double width, double height) => new()
    {
        Width = width, Height = height, Child = child, Padding = new Thickness(12),
        CornerRadius = new CornerRadius(28),
        Background = new LinearGradientBrush(Color.FromArgb(225, 255, 255, 255), Color.FromArgb(175, 228, 233, 238), 90),
        BorderBrush = Paint("#FFC3CCD4"), BorderThickness = new Thickness(3)
    };

    // Wave and meter follow your voice while listening, and pulse while Jarvis talks.
    void Animate()
    {
        var target = status.Text.StartsWith("Talking") ? 70 + 40 * Math.Sin(phase * 1.7)
                   : status.Text.StartsWith("Thinking") || status.Text.StartsWith("Transcribing") ? 28
                   : mic != null ? Math.Min(130, 12 + level * 1600)
                   : 10;
        swell += (target - swell) * 0.12;
        phase += 0.08;
        for (var i = 0; i < waves.Length; i++)
        {
            var points = new PointCollection();
            for (var x = 0; x <= 576; x += 4)
            {
                var envelope = Math.Pow(Math.Sin(Math.PI * x / 576.0), 2);
                var y = 378 + envelope * swell * (1 - i * 0.09) * Math.Sin(x * 0.036 - phase * 2 + i * 0.22);
                points.Add(new Point(384 + x, y));
            }
            waves[i].Points = points;
        }
        // The orb floats and wobbles like jelly, more when there is sound.
        var jelly = 0.008 + swell * 0.00022;
        wobble.ScaleX = 1 + jelly * Math.Sin(phase * 1.3) + swell * 0.0003;
        wobble.ScaleY = 1 - jelly * Math.Sin(phase * 1.3) + swell * 0.0003;
        drift.Y = 9 * Math.Sin(phase * 0.35);
        for (var i = 0; i < fizz.Length; i++)
        {
            var rise = (phase * (0.035 + i % 5 * 0.012) + i * 0.137) % 1;
            var x = 671.5 + (i * 79 % 420 - 210) + 14 * Math.Sin(phase * 0.8 + i);
            Canvas.SetLeft(fizz[i], x);
            Canvas.SetTop(fizz[i], 590 - rise * 420);
            fizz[i].Opacity = Math.Sin(Math.PI * rise);
        }
        for (var i = 0; i < ripples.Length; i++)
        {
            var spread = (phase * 0.12 + i / 3.0) % 1;
            var w = 612 + spread * 160;
            var h = 586 + spread * 110;
            ripples[i].Width = w;
            ripples[i].Height = h;
            Canvas.SetLeft(ripples[i], 671.5 - w / 2);
            Canvas.SetTop(ripples[i], 378.5 - h / 2 + drift.Y);
            ripples[i].Opacity = (1 - spread) * Math.Min(1, Math.Max(0, (swell - 12) / 50));
        }
        for (var i = 0; i < bars.Length; i++)
            bars[i].Height = Math.Min(54, 3 + swell * 0.45 * Math.Abs(Math.Sin(phase * 2 + i * 0.7)));
        micLabel.Text = mic != null ? "MICROPHONE: ON" : "MICROPHONE: OFF";
    }
}
