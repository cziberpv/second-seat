using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

// Two columns, the owner's and the second seat's. Every device is a card that is dragged from one to the other.
class SeatWindow : Window
{
    [StructLayout(LayoutKind.Sequential)] struct Watch { public ushort Page, Usage; public int Flags; public IntPtr Window; }
    [DllImport("user32")] static extern bool RegisterRawInputDevices(Watch[] what, int count, int size);
    [DllImport("user32")] static extern int GetRawInputData(IntPtr input, int what, byte[] data, ref int size, int header);
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr w, int id, int modifiers, int key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr w, int id);
    [DllImport("user32")] static extern int GetWindowLong(IntPtr w, int which);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr w, int which, int value);
    [DllImport("user32")] static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, int flags);

    static Brush Colour(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }
    static readonly Brush[] Strong = { Colour("#2563eb"), Colour("#15803d") }, Soft = { Colour("#eaf1fe"), Colour("#e7f6ec") }; static readonly Brush Edge = Colour("#dfe3e9"), Dim = Colour("#657081"), Lit = Colour("#fbbf24"), Ink = Colour("#1a1c1f"), Wanted = Colour("#e0a04e"), Wrong = Colour("#b42318"), None = Brushes.Transparent;

    static readonly Dictionary<Kind, string> Pictures = new Dictionary<Kind, string> {
        { Kind.Monitor, "M 4,4 H 20 A 2,2 0 0 1 22,6 V 15 A 2,2 0 0 1 20,17 H 4 A 2,2 0 0 1 2,15 V 6 A 2,2 0 0 1 4,4 Z M 8,21 H 16 M 12,17 V 21" },
        { Kind.Mouse, "M 12,2 A 6,6 0 0 1 18,8 V 16 A 6,6 0 0 1 6,16 V 8 A 6,6 0 0 1 12,2 Z M 12,6 V 10" },
        { Kind.Keyboard, "M 4,6 H 20 A 2,2 0 0 1 22,8 V 16 A 2,2 0 0 1 20,18 H 4 A 2,2 0 0 1 2,16 V 8 A 2,2 0 0 1 4,6 Z M 6,10 H 6.01 M 10,10 H 10.01 M 14,10 H 14.01 M 18,10 H 18.01 M 8,14 H 16" },
        { Kind.Sound, "M 4,15 V 12 A 8,8 0 0 1 20,12 V 15 M 4,14 H 5 A 2,2 0 0 1 7,16 V 19 A 2,2 0 0 1 5,21 H 4 A 2,2 0 0 1 2,19 V 16 A 2,2 0 0 1 4,14 Z M 19,14 H 20 A 2,2 0 0 1 22,16 V 19 A 2,2 0 0 1 20,21 H 19 A 2,2 0 0 1 17,19 V 16 A 2,2 0 0 1 19,14 Z" },
        { Kind.Microphone, "M 12,2 A 3,3 0 0 1 15,5 V 11 A 3,3 0 0 1 9,11 V 5 A 3,3 0 0 1 12,2 Z M 5,11 A 7,7 0 0 0 19,11 M 12,18 V 22 M 8,22 H 16" } };
    const string Person = "M 12,3 A 4.5,4.5 0 0 1 12,12 A 4.5,4.5 0 0 1 12,3 Z M 3.5,21 A 8.5,6.5 0 0 1 20.5,21", Star = "M 12,2 L 15,8.6 L 22,9.4 L 16.8,14.2 L 18.2,21.2 L 12,17.7 L 5.8,21.2 L 7.2,14.2 L 2,9.4 L 9,8.6 Z", PlaySign = "F0 M 12,0.5 A 11.5,11.5 0 1 1 11.99,0.5 Z M 9,6.5 L 18,12 L 9,17.5 Z",
        Arrows = "M 4,8 H 20 M 16,4 L 20,8 L 16,12 M 20,16 H 4 M 8,12 L 4,16 L 8,20", Globe = "M 12,2 A 10,10 0 1 1 11.99,2 Z M 2,12 H 22 M 12,2 A 15,15 0 0 1 12,22 A 15,15 0 0 1 12,2 Z";

    class Card : Border
    {
        public Action Go; protected override AutomationPeer OnCreateAutomationPeer() { return new Peer(this); }
        class Peer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            readonly Card card; public Peer(Card c) : base(c) { card = c; }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Button; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.Invoke && card.Go != null ? this : base.GetPattern(p); }
            public void Invoke() { card.Dispatcher.BeginInvoke(card.Go); }
        }
    }
    class Lane { public readonly WrapPanel Cards = new WrapPanel { Margin = new Thickness(6, 5, 2, 1) }; public Border Box; public FrameworkElement Hole; public void Light(int? side) { Box.Background = side == null ? None : Soft[side.Value]; Box.BorderBrush = side == null ? None : Strong[side.Value]; } }

    List<Thing> things = new List<Thing>(); readonly Dictionary<Thing, Border> cards = new Dictionary<Thing, Border>(); readonly Dictionary<Thing, Border> levels = new Dictionary<Thing, Border>(); readonly Dictionary<Thing, DateTime> seen = new Dictionary<Thing, DateTime>();
    readonly Dictionary<IntPtr, string> owners = new Dictionary<IntPtr, string>(); readonly Dictionary<Kind, Lane[]> lanes = new Dictionary<Kind, Lane[]>(); readonly Dictionary<Kind, Action> open = new Dictionary<Kind, Action>(); readonly List<Window> numbers = new List<Window>();
    readonly Canvas above = new Canvas { IsHitTestVisible = false }; readonly TextBlock said = new TextBlock { Name = "said", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) }, about = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Dim, FontSize = 12.5, MinHeight = 34, Margin = new Thickness(9, 2, 9, 8) };
    readonly ComboBox user = new ComboBox { IsEditable = true, IsTextSearchEnabled = false, Width = 150, Height = 28, VerticalContentAlignment = VerticalAlignment.Center }; readonly PasswordBox password = new PasswordBox { Width = 150, Height = 28, VerticalContentAlignment = VerticalAlignment.Center }; readonly TextBlock kept = new TextBlock { Text = "●●●●●●●●", FontSize = 11, Foreground = Dim, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 0) }; readonly Button go = new Button(), language = new Button(); readonly FrameworkElement page; readonly List<Action> words = new List<Action>(); string news = "", deed = Setup.Installed ? "Save" : "Install";
    readonly Dictionary<string, object> settings = Setup.Current; readonly SecurityIdentifier owner = Account.AtTheScreen(); readonly DispatcherTimer plugged = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
    const string Seats = "switch", Modes = "mouseSwitch"; readonly Dictionary<string, string> shortcuts = new Dictionary<string, string>(); bool shares, absolute; string choosing;
    Thing held; Point from, grip; FrameworkElement ghost; bool over, done;

    public SeatWindow()
    {
        Title = "Second seat"; Width = 900; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.CanMinimize; WindowStartupLocation = WindowStartupLocation.CenterScreen; Focusable = true; FocusVisualStyle = null; Background = Colour("#f6f7f9"); FontFamily = new FontFamily("Segoe UI"); FontSize = 14; Foreground = Ink; UseLayoutRounding = true;
        var all = new StackPanel(); var head = Two(); head.Children.Add(Head("You", 0)); head.Children.Add(Head("Second seat", 1)); DockPanel.SetDock(head, Dock.Top); var top = Tongue(); DockPanel.SetDock(top, Dock.Top);
        foreach (Kind k in Enum.GetValues(typeof(Kind))) all.Children.Add(Devices(k)); all.Children.Add(Who());
        var roll = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 207 }; roll.ScrollChanged += (s, e) => head.Margin = new Thickness(0, 0, roll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0, 0); var foot = Foot(); DockPanel.SetDock(foot, Dock.Bottom); var dock = new DockPanel { Margin = new Thickness(16, 14, 16, 14) }; dock.Children.Add(foot); dock.Children.Add(top); dock.Children.Add(head); dock.Children.Add(roll); page = dock;
        var root = new Grid(); root.Children.Add(page); root.Children.Add(above); Content = root;

        Scan(); Chosen.Mark(things, settings); shortcuts[Seats] = Was(Seats) ?? "Ctrl+Alt+F10"; shortcuts[Modes] = Was(Modes) ?? "Ctrl+Alt+F9"; absolute = Was("mouse") == "absolute"; shares = Was(Seats) != null || !Setup.Installed && new[] { Kind.Mouse, Kind.Keyboard }.All(k => things.Count(t => t.Kind == k) < 2); Draw(); foreach (var name in Account.Others(owner)) user.Items.Add(name); user.Text = Was("user") ?? (user.Items.Count == 1 ? (string)user.Items[0] : ""); Explain(); if (things.Count(t => t.Kind == Kind.Monitor) < 2) Say("No second monitor found. Plug it in and switch it on.", true);
        user.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => { Explain(); Changed(); })); password.IsKeyboardFocusedChanged += (s, e) => Explain(); password.PasswordChanged += (s, e) => { Explain(); user.ClearValue(Control.BorderBrushProperty); password.ClearValue(Control.BorderBrushProperty); Changed(); };

        PreviewMouseMove += (s, e) => Drag(e.GetPosition(above)); PreviewMouseLeftButtonUp += (s, e) => LetGo(true); LostMouseCapture += (s, e) => { if (ghost != null) LetGo(false); }; PreviewKeyDown += (s, e) => Press(e); SourceInitialized += (s, e) => Hear();
        var beat = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60), IsEnabled = true }; beat.Tick += (s, e) => Pulse(); plugged.Tick += (s, e) => { if (held != null) return; plugged.Stop(); Scan(); Draw(); };
        Closed += (s, e) => { Numbers(false); foreach (var t in things.Where(t => t.Kind == Kind.Microphone && t.Sound != null)) t.Sound.Listen(false); };
    }

    string Was(string key) { object v; return settings.TryGetValue(key, out v) ? v as string : null; }

    void Scan()
    {
        var was = things; things = Hardware.Monitors().Concat(Hardware.Inputs(owners)).Concat(Hardware.Sounds(false)).Concat(Hardware.Sounds(true)).ToList(); things.AddRange(was.Where(t => t.Late && (t.Fixed || things.Any(o => o.Id == t.Id))));
        foreach (var t in things) { var old = was.FirstOrDefault(o => o.Kind == t.Kind && o.Id == t.Id); if (old != null) { t.Seat = old.Seat; t.Main = old.Main; t.Value = old.Value; } }
        foreach (var gone in was.Where(o => o.Seat && !things.Any(t => t.Kind == o.Kind && t.Id == o.Id))) { var back = things.Where(t => t.Kind == gone.Kind && !t.Fixed && t.Is(gone.Value)).ToList(); if (back.Count == 0) { gone.Off = true; gone.Sound = null; gone.Screen = null; things.Add(gone); } foreach (var t in back) { t.Seat = true; t.Main = gone.Main; } }
    }

    static Grid Two() { var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); return g; }

    TextBlock Word(string english) { var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center }; words.Add(() => t.Text = Lang.Of(english)); t.Text = Lang.Of(english); return t; }

    FrameworkElement Tongue()
    {
        const string Look = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='9,4,9,5'><ContentPresenter/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#e6e9ee'/></Trigger></ControlTemplate.Triggers></ControlTemplate>"; var name = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 7, 1) }; var line = new StackPanel { Orientation = Orientation.Horizontal }; line.Children.Add(Picture(Globe, Colour("#4b5563"), 18)); line.Children.Add(name); line.Children.Add(new TextBlock { Text = "▾", Foreground = Dim });
        var menu = new ContextMenu { PlacementTarget = language, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom }; foreach (var c in Lang.Available) { var one = c; var item = new MenuItem { Header = Lang.Name(c), Tag = c }; item.Click += (s, e) => Speak(one); menu.Items.Add(item); }
        Action show = () => { name.Text = Lang.Name(Lang.Now); AutomationProperties.SetName(language, Lang.Of("Language")); foreach (MenuItem i in menu.Items) i.IsChecked = ((CultureInfo)i.Tag).Name == Lang.Now.Name; }; words.Add(show); show();
        language.Template = (ControlTemplate)XamlReader.Parse(Look); language.Content = line; language.Cursor = Cursors.Hand; language.HorizontalAlignment = HorizontalAlignment.Right; language.Margin = new Thickness(0, -6, 0, 5); language.Click += (s, e) => menu.IsOpen = true; return language;
    }

    void Speak(CultureInfo chosen) { Lang.Remember(owner.Value, chosen); foreach (var w in words) w(); Explain(); Draw(); said.Text = Lang.Of(news); go.Content = Lang.Of(deed); }

    FrameworkElement Head(string name, int side)
    {
        var b = new Border { Background = Strong[side], CornerRadius = new CornerRadius(8, 8, 0, 0), Padding = new Thickness(14, 9, 14, 10), Margin = new Thickness(side * 6, 0, (1 - side) * 6, 0), Child = Word(name) }; var text = (TextBlock)b.Child; text.FontSize = 17; text.FontWeight = FontWeights.SemiBold; text.Foreground = Brushes.White;
        Grid.SetColumn(b, side); return b;
    }

    static Path Picture(string shape, Brush colour, double size) { return new Path { Data = Geometry.Parse(shape), Stroke = colour, StrokeThickness = 1.9, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Width = 24, Height = 24, LayoutTransform = new ScaleTransform(size / 24, size / 24), VerticalAlignment = VerticalAlignment.Center }; }

    Border Panel(string picture, string name, Grid inside, out Action show)
    {
        var arrow = new TextBlock { Text = "▾", Foreground = Dim, VerticalAlignment = VerticalAlignment.Center }; DockPanel.SetDock(arrow, Dock.Right); var title = new DockPanel(); title.Children.Add(arrow); var icon = Picture(picture, Colour("#4b5563"), 20); icon.Margin = new Thickness(0, 0, 9, 0); title.Children.Add(icon); var text = Word(name); text.FontWeight = FontWeights.SemiBold; title.Children.Add(text);
        var top = new Border { Background = Colour("#f0f2f5"), CornerRadius = new CornerRadius(7, 7, 0, 0), Padding = new Thickness(12, 5, 12, 6), Child = title, Cursor = Cursors.Hand }; Action<bool> turn = on => { inside.Visibility = on ? Visibility.Visible : Visibility.Collapsed; arrow.Text = on ? "▾" : "▸"; }; top.MouseLeftButtonUp += (s, e) => turn(inside.Visibility != Visibility.Visible); show = () => turn(true);
        var rule = new Border { Width = 1, Background = Edge, HorizontalAlignment = HorizontalAlignment.Left }; Grid.SetColumn(rule, 1); inside.Children.Add(rule); var all = new StackPanel(); all.Children.Add(top); all.Children.Add(inside);
        return new Border { Background = Brushes.White, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 8, 0, 0), Child = all };
    }

    FrameworkElement Devices(Kind k)
    {
        var two = Two(); lanes[k] = new[] { new Lane(), new Lane() };
        for (var side = 0; side < 2; side++) { var l = lanes[k][side]; l.Box = new Border { Child = l.Cards, MinHeight = 52, BorderThickness = new Thickness(2), BorderBrush = None, Background = None }; Grid.SetColumn(l.Box, side); two.Children.Add(l.Box); }
        Action show; var panel = Panel(Pictures[k], k.ToString(), two, out show); open[k] = show;
        if (k == Kind.Monitor) { panel.MouseEnter += (s, e) => Numbers(true); panel.MouseLeave += (s, e) => Numbers(false); }
        // A headset switches to its telephone sound while somebody listens to its microphone, so only while the mouse is here.
        if (k == Kind.Microphone) { panel.MouseEnter += (s, e) => Listen(true); panel.MouseLeave += (s, e) => Listen(false); }
        return panel;
    }

    FrameworkElement Who()
    {
        var two = Two(); var me = new Border { Child = new TextBlock { Text = ((NTAccount)owner.Translate(typeof(NTAccount))).Value.Split('\\').Last(), FontWeight = FontWeights.SemiBold }, Background = Soft[0], BorderBrush = Strong[0], BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(11, 6, 11, 7), Margin = new Thickness(11, 10, 11, 10), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var line = new WrapPanel { Margin = new Thickness(9, 9, 0, 5) }; line.Children.Add(user); var secret = Word("Password"); secret.Foreground = Dim; secret.Margin = new Thickness(14, 0, 8, 0); line.Children.Add(secret); var field = new Grid(); field.Children.Add(password); field.Children.Add(kept); line.Children.Add(field); var right = new StackPanel(); right.Children.Add(line); right.Children.Add(about); Grid.SetColumn(right, 1); two.Children.Add(me); two.Children.Add(right);
        Action show; return Panel(Person, "Windows account", two, out show);
    }

    FrameworkElement Foot()
    {
        const string Look = "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'><Border x:Name='b' Background='#2563eb' CornerRadius='6' Padding='26,8,26,9'><ContentPresenter HorizontalAlignment='Center'/></Border><ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='#1d4fd0'/></Trigger><Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='#1a43ae'/></Trigger><Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Background' Value='#9aa5b4'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";
        go.Template = (ControlTemplate)XamlReader.Parse(Look); go.Foreground = Brushes.White; go.FontWeight = FontWeights.SemiBold; go.Content = Lang.Of(deed); go.Click += async (s, e) => { if (done) Close(); else await Save(); };
        var run = new Run(); Action say = () => run.Text = Lang.Of("What exactly changes"); words.Add(say); say(); var link = new Hyperlink(run) { Foreground = Dim }; link.Click += (s, e) => System.Diagnostics.Process.Start("explorer.exe", "https://github.com/cziberpv/second-seat#what-it-changes-in-windows"); var more = new TextBlock(link) { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        var foot = new DockPanel { Margin = new Thickness(0, 13, 0, 0) }; DockPanel.SetDock(go, Dock.Right); DockPanel.SetDock(more, Dock.Right); foot.Children.Add(go); foot.Children.Add(more); foot.Children.Add(said); return foot;
    }

    bool Remembered { get { return Setup.KnowsPassword && user.Text.Trim() == Was("user"); } }

    void Explain()
    {
        kept.Visibility = Remembered && password.Password == "" && !password.IsKeyboardFocused ? Visibility.Visible : Visibility.Hidden;
        var name = user.Text.Trim(); var exists = user.Items.Cast<string>().Any(u => u.Equals(name, StringComparison.OrdinalIgnoreCase));
        about.Text = Lang.Of(name == "" ? "Pick a local account, or type a new name and password to create one." : !exists ? "There is no account called " + name + " yet. It will be created with the password you type." : Remembered ? "" : "Type the password " + name + " signs in with.");
    }

    void Say(string text, bool bad) { news = text; said.Text = Lang.Of(text); said.Foreground = bad ? Wrong : Ink; }

    void Changed() { if (done) { done = false; go.Content = Lang.Of(deed = "Save"); } Say("", false); }

    void Draw()
    {
        cards.Clear(); levels.Clear(); var n = 0;
        foreach (var k in lanes.Keys) for (var side = 0; side < 2; side++)
            {
                var lane = lanes[k][side]; lane.Cards.Children.Clear(); lane.Hole = null;
                // A touchpad moves the cursor without saying which device it is, so its owner may have no card here.
                var must = k == Kind.Monitor || side == 1 && (k == Kind.Mouse || k == Kind.Keyboard);
                foreach (var t in things.Where(t => t.Kind == k && t.Seat == (side == 1))) lane.Cards.Children.Add(cards[t] = CardOf(t, k == Kind.Monitor ? things.IndexOf(t) + 1 : ++n)); var filled = lane.Cards.Children.Count > 0 || must && k != Kind.Monitor && Switch(k, lane); if (k == Kind.Mouse && side == 1 && (filled && lane.Hole == null)) lane.Cards.Children.Add(Mode()); if (filled) continue;
                lane.Hole = new Rectangle { Width = 150, Height = k == Kind.Monitor ? 72 : 36, RadiusX = 6, RadiusY = 6, Stroke = must ? Wanted : Colour("#c8cfd8"), StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 }, Margin = new Thickness(6) }; lane.Cards.Children.Add(lane.Hole); if (!must) lane.Hole = null;
            }
    }

    bool Has(Kind k) { return things.Any(t => t.Kind == k && t.Seat); }

    // The seat can do without its own mouse or keyboard and borrow the owner's. The box stands in the first empty row, the shortcut in the last one.
    bool Switch(Kind k, Lane lane)
    {
        var first = k == Kind.Mouse || Has(Kind.Mouse); if (!first && !shares) return false; var all = new StackPanel { Margin = new Thickness(6, 7, 6, 5) };
        if (first)
        {
            var box = new CheckBox { IsChecked = shares, Content = Lang.Of("Turn on the software KVM switch"), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 0, 3) };
            box.Click += (s, e) => { shares = box.IsChecked == true; choosing = null; Draw(); Changed(); }; all.Children.Add(box);
        }
        if (shares && (k == Kind.Keyboard || Has(Kind.Keyboard))) all.Children.Add(Keys(Seats));
        lane.Cards.Children.Add(all); if (!shares) lane.Hole = all; return true;
    }

    // Most games want to know how far the mouse moved, some want to know where the cursor is.
    FrameworkElement Mode()
    {
        var one = things.Count(t => t.Kind == Kind.Monitor && t.Seat) < 2; var line = new StackPanel { Orientation = Orientation.Horizontal }; var both = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var way in new[] { false, true })
        {
            var mine = way; var on = absolute == way; var half = new Border { Background = on ? Strong[1] : Brushes.White, CornerRadius = way ? new CornerRadius(0, 4, 4, 0) : new CornerRadius(4, 0, 0, 4), Padding = new Thickness(10, 3, 10, 4), Cursor = Cursors.Hand, ToolTip = Lang.Of(way ? "For Roblox, and when the mouse does not work in a game" : "For most games"), Child = new TextBlock { Text = Lang.Of(way ? "Absolute" : "Relative"), FontSize = 12.5, Foreground = on ? Brushes.White : Ink } };
            half.MouseLeftButtonUp += (s, e) => { absolute = mine; choosing = null; Draw(); Changed(); }; both.Children.Add(half);
        }
        line.Children.Add(new Border { BorderBrush = Strong[1], BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(5), Child = both, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }); line.Children.Add(Keys(Modes)); line.IsEnabled = one; line.Opacity = one ? 1 : .45;
        var all = new StackPanel { Margin = new Thickness(6, 5, 6, 5) }; all.Children.Add(line); if (!one) all.Children.Add(new TextBlock { Text = Lang.Of("With one monitor only, for now"), FontSize = 12.5, Foreground = Dim, Margin = new Thickness(0, 4, 0, 0) }); return all;
    }

    FrameworkElement Keys(string which)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Background = None, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 2) }; var arrows = Picture(Arrows, Strong[1], 20); arrows.Margin = new Thickness(0, 0, 8, 0); line.Children.Add(arrows);
        foreach (var key in shortcuts[which].Split('+')) line.Children.Add(new Border { Background = Brushes.White, BorderBrush = choosing == which ? Lit : Colour("#b9c1cc"), BorderThickness = new Thickness(1.5, 1.5, 1.5, 3), CornerRadius = new CornerRadius(5), Padding = new Thickness(9, 2, 9, 3), Margin = new Thickness(0, 0, 5, 0), Child = new TextBlock { Text = key.Length == 2 && key[0] == 'D' ? key.Substring(1) : key, FontSize = 12.5 } });
        line.MouseLeftButtonUp += (s, e) => { choosing = choosing == which ? null : which; Keyboard.Focus(this); Draw(); Changed(); if (choosing != null) Say("Press the new shortcut", false); }; return line;
    }

    void Choose(Key key)
    {
        if (key >= Key.LeftShift && key <= Key.RightAlt || key == Key.LWin || key == Key.RWin) return; var with = Keyboard.Modifiers; if (key != Key.Escape && (with & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) return;
        var which = choosing; choosing = null; if (key == Key.Escape) { Draw(); Changed(); return; }
        var names = new[] { ModifierKeys.Control, ModifierKeys.Alt, ModifierKeys.Shift }.Where(m => with.HasFlag(m)).Select(m => m == ModifierKeys.Control ? "Ctrl" : m.ToString()); var code = KeyInterop.VirtualKeyFromKey(key); var wanted = string.Join("+", names.Concat(new[] { ((System.Windows.Forms.Keys)code).ToString() }));
        var wrong = wanted == shortcuts[which == Seats ? Modes : Seats] ? "The other shortcut here is the same" : which == Seats && wanted != Was(Seats) && !Free((int)with, code) ? "Another program uses this shortcut" : null;
        if (wrong == null) shortcuts[which] = wanted; Draw(); Changed(); if (wrong != null) Say(wrong, true);
    }

    bool Free(int with, int code) { var w = new WindowInteropHelper(this).Handle; var free = RegisterHotKey(w, 1, with, code); UnregisterHotKey(w, 1); return free; }

    static FrameworkElement Grip(Brush colour)
    {
        // Steps of 4 land on whole pixels at 100, 125, 150 and 200 percent.
        var dots = new GeometryGroup(); for (var i = 0; i < 6; i++) dots.Children.Add(new EllipseGeometry(new Point(2 + i % 2 * 4, 2 + i / 2 * 4), 1.25, 1.25));
        return new Path { Data = dots, Fill = colour, Opacity = .55, Width = 8, Height = 12, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    FrameworkElement Screen(Thing t, int number)
    {
        var all = new Grid(); var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; text.Children.Add(new TextBlock { Text = number.ToString(), FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        text.Children.Add(new TextBlock { Text = t.Title, FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }); all.Children.Add(text);
        if (t.Seat && things.Count(o => o.Kind == Kind.Monitor && o.Seat) > 1) all.Children.Add(new Path { Data = Geometry.Parse(Star), Stroke = Brushes.White, Fill = t.Main ? Brushes.White : None, StrokeThickness = 1.6, Width = 24, Height = 24, LayoutTransform = new ScaleTransform(.67, .67), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 4, 0) });
        return all;
    }

    FrameworkElement Device(Thing t, Brush colour)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal }; if (!t.Fixed) line.Children.Add(Grip(colour));
        if (t.Sound != null && t.Kind == Kind.Sound) { var play = new Path { Data = Geometry.Parse(PlaySign), Fill = colour, Width = 24, Height = 24, Margin = new Thickness(0, -2, 8, -2), VerticalAlignment = VerticalAlignment.Center }; line.Children.Add(play); }
        line.Children.Add(new TextBlock { Text = t.Title, FontWeight = FontWeights.SemiBold, MaxWidth = 210, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }); if (t.Note != "") line.Children.Add(new TextBlock { Text = t.Note, FontSize = 12, Foreground = Dim, Margin = new Thickness(8, 1, 0, 0), MaxWidth = 92, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        if (t.Sound != null && t.Kind == Kind.Microphone) { levels[t] = new Border { Background = Colour("#22a355"), HorizontalAlignment = HorizontalAlignment.Left, Width = 2 }; line.Children.Add(new Border { Width = 60, Height = 7, Background = Colour("#d5dbe2"), Margin = new Thickness(10, 2, 0, 0), Child = levels[t], VerticalAlignment = VerticalAlignment.Center }); }
        return line;
    }

    Border CardOf(Thing t, int number)
    {
        var side = t.Seat ? 1 : 0; var screen = t.Kind == Kind.Monitor; var c = new Border { Child = screen ? Screen(t, number) : Device(t, Strong[side]), Background = screen ? Strong[side] : Soft[side], BorderBrush = Strong[side], BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6), Padding = new Thickness(9, 6, 9, 7), Opacity = t.Off ? .45 : 1 };
        if (screen) { c.Width = Math.Max(70, Math.Min(180, 38.0 * t.At.Width / 1000 + 12)); c.Height = Math.Max(50, c.Width * t.At.Height / t.At.Width); c.Padding = new Thickness(0); }
        var card = new Card { Child = c, BorderThickness = new Thickness(3), BorderBrush = None, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 3, 3), ToolTip = t.Off ? Lang.Of(t.Title + " (off)") : t.Value ?? t.Title, Focusable = !t.Fixed, Cursor = t.Fixed ? Cursors.Arrow : Cursors.Hand }; ToolTipService.SetInitialShowDelay(card, 900); AutomationProperties.SetName(card, t.Title); if (t.Fixed) return card; card.Go = () => Move(t, !t.Seat);
        card.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { Move(t, !t.Seat); return; } held = t; from = e.GetPosition(above); grip = e.GetPosition(card); }; return card;
    }

    void Drag(Point at)
    {
        if (held == null) return; var card = cards[held];
        if (ghost == null)
        {
            if ((at - from).Length < 5) return; const int Sharp = 2; var shot = new RenderTargetBitmap((int)(card.ActualWidth * Sharp), (int)(card.ActualHeight * Sharp), 96 * Sharp, 96 * Sharp, PixelFormats.Pbgra32); var v = new DrawingVisual(); using (var d = v.RenderOpen()) d.DrawRectangle(new VisualBrush(card), null, new Rect(0, 0, card.ActualWidth, card.ActualHeight)); shot.Render(v);
            ghost = new Rectangle { Width = card.ActualWidth, Height = card.ActualHeight, Fill = new ImageBrush(shot), RenderTransform = new RotateTransform(-2), Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 5, Opacity = .35 } }; above.Children.Add(ghost); card.Opacity = .3; CaptureMouse();
        }
        Canvas.SetLeft(ghost, at.X - grip.X); Canvas.SetTop(ghost, at.Y - grip.Y); over = at.X > above.ActualWidth / 2; for (var side = 0; side < 2; side++) lanes[held.Kind][side].Light(over == (side == 1) && over != held.Seat ? side : (int?)null);
    }

    void LetGo(bool here)
    {
        var t = held; var flying = ghost; held = null; ghost = null; if (t == null) return; if (flying == null) { if (here) Click(t); return; }
        above.Children.Remove(flying); ReleaseMouseCapture(); cards[t].Opacity = 1; foreach (var l in lanes[t.Kind]) l.Light(null); if (here) Move(t, over);
    }

    void Click(Thing t)
    {
        if (t.Kind == Kind.Sound && t.Sound != null) t.Sound.Chime(); if (t.Kind != Kind.Monitor || !t.Seat || t.Main) return;
        foreach (var o in things) o.Main = o == t; Draw(); Changed();
    }

    void Move(Thing t, bool seat)
    {
        held = null; if (t.Seat == seat || t.Fixed) return; if (t.Kind == Kind.Microphone && seat) foreach (var o in things.Where(o => o.Kind == Kind.Microphone)) o.Seat = false;
        foreach (var o in things.Where(o => o.Id == t.Id)) o.Seat = seat; var screens = things.Where(o => o.Kind == Kind.Monitor).ToList(); foreach (var o in screens.Where(o => !o.Seat)) o.Main = false; var first = screens.FirstOrDefault(o => o.Seat); if (first != null && !screens.Any(o => o.Main)) first.Main = true;
        Draw(); Changed();
    }

    // A key pressed on a keyboard only to see which card lights up must not press anything here.
    void Press(KeyEventArgs e)
    {
        if (choosing != null) { e.Handled = true; Choose(e.Key == Key.System ? e.SystemKey : e.Key); return; } if (e.Key == Key.Space && Keyboard.FocusedElement is CheckBox) return;
        if (e.Key == Key.Escape) LetGo(false); if (e.Key == Key.Tab || e.Key == Key.System || password.IsKeyboardFocusWithin || user.IsKeyboardFocusWithin) return; var card = cards.FirstOrDefault(c => c.Value.IsKeyboardFocused);
        if (e.Key == Key.Enter && (go.IsKeyboardFocused || language.IsKeyboardFocused)) return; e.Handled = true; if (card.Key == null) return; if (e.Key == Key.Enter) Click(card.Key); if (e.Key != Key.Left && e.Key != Key.Right) return; Move(card.Key, e.Key == Key.Right); cards[card.Key].Focus();
    }

    void Hear()
    {
        var w = new WindowInteropHelper(this).Handle; HwndSource.FromHwnd(w).AddHook(Hook); const int EvenInBackground = 0x100; const ushort Mouse = 2, Keyboard = 6;
        RegisterRawInputDevices(new[] { Mouse, Keyboard }.Select(u => new Watch { Page = 1, Usage = u, Flags = EvenInBackground, Window = w }).ToArray(), 2, Marshal.SizeOf(typeof(Watch)));
    }

    IntPtr Hook(IntPtr w, int what, IntPtr a, IntPtr b, ref bool handled)
    {
        const int Input = 0xff, DisplayChange = 0x7e, DeviceChange = 0x219, Header = 24; if (what == DeviceChange || what == DisplayChange) { plugged.Stop(); plugged.Start(); }
        var size = 256; var data = new byte[size]; if (what != Input || GetRawInputData(b, 0x10000003, data, ref size, Header) <= Header) return IntPtr.Zero; var device = (IntPtr)BitConverter.ToInt64(data, 8); if (device == IntPtr.Zero) return IntPtr.Zero;
        var kind = BitConverter.ToInt32(data, 0) == 0 ? Kind.Mouse : Kind.Keyboard; string id; if (!owners.TryGetValue(device, out id)) owners[device] = id = null; if (id == "") return IntPtr.Zero;
        var t = things.FirstOrDefault(o => o.Kind == kind && (id == null ? o.Fixed && o.Device == device : o.Id == id)); if (t == null && held == null) { t = Hardware.Touched(things, id, device, kind); if (t == null) owners[device] = ""; else { t.Device = device; things.Add(t); Draw(); } }
        if (t != null) seen[t] = DateTime.UtcNow; return IntPtr.Zero;
    }

    void Pulse()
    {
        foreach (var t in things.Where(t => t.Sound != null)) { var peak = t.Sound.Peak(); if (peak > (t.Kind == Kind.Microphone ? .02 : .001)) seen[t] = DateTime.UtcNow; Border level; if (levels.TryGetValue(t, out level)) level.Width = Math.Max(2, 60 * Math.Min(1, Math.Sqrt(peak))); }
        foreach (var c in cards) { DateTime last; c.Value.BorderBrush = c.Value.IsKeyboardFocused || seen.TryGetValue(c.Key, out last) && (DateTime.UtcNow - last).TotalMilliseconds < 350 ? Lit : None; }
    }

    void Listen(bool on) { foreach (var t in things.Where(t => t.Kind == Kind.Microphone && t.Sound != null)) t.Sound.Listen(on); }

    void Numbers(bool on)
    {
        foreach (var w in numbers) w.Close(); numbers.Clear(); if (!on) { Topmost = false; return; } const int Styles = -20, ClickThrough = 0x20, NotInSwitcher = 0x80, NoFocus = 0x8000000, KeepSize = 1, KeepFocus = 0x10; var topmost = new IntPtr(-1);
        foreach (var t in things.Where(t => t.Kind == Kind.Monitor && t.Screen != null))
        {
            var sign = new Border { Background = Strong[t.Seat ? 1 : 0], CornerRadius = new CornerRadius(18), Padding = new Thickness(46, 6, 46, 18), Child = new TextBlock { Text = (things.IndexOf(t) + 1).ToString(), FontSize = 150, FontWeight = FontWeights.Bold, Foreground = Brushes.White } };
            var w = new Window { WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = None, ShowInTaskbar = false, ShowActivated = false, Topmost = true, SizeToContent = SizeToContent.WidthAndHeight, WindowStartupLocation = WindowStartupLocation.Manual, Left = -9999, Content = sign };
            var handle = new WindowInteropHelper(w).EnsureHandle(); SetWindowLong(handle, Styles, GetWindowLong(handle, Styles) | ClickThrough | NotInSwitcher | NoFocus); w.Show(); SetWindowPos(handle, topmost, t.Screen.Bounds.X + 40, t.Screen.Bounds.Y + 40, 0, 0, KeepSize | KeepFocus); numbers.Add(w);
        }
        Topmost = true;
    }

    static void Blink(UIElement what) { what.BeginAnimation(OpacityProperty, new DoubleAnimation(1, .15, TimeSpan.FromMilliseconds(170)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3), FillBehavior = FillBehavior.Stop }); }

    bool Complete()
    {
        var holes = lanes.Where(l => l.Value.Any(s => s.Hole != null)).ToList(); foreach (var l in holes) { open[l.Key](); foreach (var s in l.Value.Where(s => s.Hole != null)) Blink(s.Hole); }
        var unnamed = user.Text.Trim() == ""; var locked = password.Password == "" && !Remembered; foreach (var field in new Control[] { unnamed ? user : null, locked ? password : null }.Where(f => f != null)) { field.BorderBrush = Wanted; Blink(field); }
        if (holes.Count > 0) holes[0].Value[0].Box.BringIntoView(); else if (unnamed || locked) user.BringIntoView();
        if (locked && !unnamed) Say("Type the password. Windows does not let an account without a password in.", true); return holes.Count == 0 && !unnamed && !locked;
    }

    async Task Save()
    {
        if (!Complete()) return; Chosen.Write(things, settings); if (shares && !(Has(Kind.Mouse) && Has(Kind.Keyboard))) settings[Seats] = shortcuts[Seats]; else settings.Remove(Seats); settings[Modes] = shortcuts[Modes]; if (absolute) settings["mouse"] = "absolute"; else settings.Remove("mouse"); settings["user"] = user.Text.Trim(); var secret = password.Password; page.IsEnabled = false; if (!Setup.Changing) Say("Installing…", false);
        try { await Task.Run(() => Setup.Change(settings, secret)); if (Setup.Changing) { Close(); return; } done = true; go.Content = Lang.Of(deed = "Close"); Say("Done. The icon with two monitors next to the clock (look under ^ too) opens and closes the second seat.", false); }
        catch (Exception e) { System.IO.File.AppendAllText(Setup.Log, "FAILED " + e); Say(e.Message, true); }
        page.IsEnabled = true;
    }
}
