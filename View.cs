// 자막처럼 화면 왼쪽 위에 뜨는 화면들. 노란 띠는 세션 이름, 먹색 띠는 그 내용이다. 시안은 design/gpt/3.html.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

// 작업 영역 전체를 덮는 투명한 창. 그린 곳만 보이고 눌리며, 나머지는 뒤의 프로그램으로 통과한다.
class Float : Window {
  // 글자 뒤의 바탕. 설정에서 투명도를 바꾸면 떠 있는 것까지 바로 바뀌게 얼리지 않는다.
  protected static readonly Brush Ink = new SolidColorBrush(Color.FromArgb(0xF7, 0, 0, 0));
  protected static readonly Brush Plate = new SolidColorBrush(System.Windows.Media.Colors.Black); // 답변을 담는 창의 바탕
  public static int Solid { get { return int.Parse(Settings.Get("solid", "100")); } }
  // 답변은 오래 읽는 글이라 그 바탕은 자막보다 훨씬 덜 비치게 한다.
  protected static void Thin(int percent) { Ink.Opacity = percent / 100.0; Plate.Opacity = 0.7 + 0.3 * Ink.Opacity; }
  // 고른 글꼴에 없는 글자는 Windows의 기본 글꼴로 나온다. 떠 있는 창까지 바로 바뀐다. 창은 모두 켤 때 한 번만 만든다.
  static readonly List<Float> windows = new List<Float>();
  protected static FontFamily Face(string name) { return new FontFamily((name == "" ? "" : name + ", ") + "Segoe UI, Malgun Gothic"); }
  protected static void Dress(string name) { var face = Face(name); foreach (var window in windows) window.FontFamily = face; }
  protected static readonly Brush Signal = Paint(255, 0x8B, 0xB9, 0xF0), Fore = Paint(255, 0xFC, 0xFB, 0xF7),
    Dim = Paint(255, 0xE1, 0xE7, 0xEF), Dark = Paint(255, 0x14, 0x17, 0x1A), Gray = Paint(255, 0x67, 0x76, 0x81), Touch = Paint(1, 0, 0, 0);
  protected const double Edge = 48, Wide = 660; // 왼쪽 여백, 글이 차지하는 최대 폭
  readonly bool active;

  protected Float(bool active) {
    this.active = active;
    WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
    ShowInTaskbar = false; ShowActivated = active; Topmost = true; UseLayoutRounding = true;
    WindowStartupLocation = WindowStartupLocation.Manual;
    FontFamily = Face(Settings.Get("font"));
    windows.Add(this);
    PreviewMouseLeftButtonDown += delegate { visited = false; };
    PreviewMouseLeftButtonUp += (s, e) => { if (pressing != null) pressing.Stop(); if (visited) { visited = false; e.Handled = true; } }; // 꾹 누른 것은 누르기로 치지 않는다
  }
  static DispatcherTimer pressing;
  static bool visited;
  // 이름표나 동그라미를 꾹 누르면, 누른 모니터에 Tern을 띄워 그 에이전트를 연다. 카드는 누르는 사이에도 새로 그려져서, 요소가 아니라 창에서 떼는 것을 본다.
  protected static Border Hold(Border band, string[] target) { Hold(band, () => target); return band; }
  protected static void Hold(UIElement item, Func<string[]> pane) {
    item.MouseLeftButtonDown += delegate {
      var target = pane();
      if (Settings.Direct || target == null) return;
      var from = Forms.Cursor.Position;
      var screen = Core.Screen;
      if (pressing != null) pressing.Stop();
      pressing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
      pressing.Tick += async delegate {
        pressing.Stop();
        var now = Forms.Cursor.Position;
        if (Math.Abs(now.X - from.X) + Math.Abs(now.Y - from.Y) > 12) return;
        visited = true;
        Exception failed = null;
        try { await Core.Visit(target, screen); } catch (Exception error) { failed = error; }
        if (failed != null) new Card(Look.Error, "", failed.Message, "", 6000);
      };
      pressing.Start();
    };
  }
  // 움직임. Windows 설정에서 애니메이션 효과를 끄면 모두 바로 바뀐다.
  protected static bool Motion { get { return SystemParameters.ClientAreaAnimation; } }
  protected const int Quick = 160, Smooth = 260;
  static IEasingFunction Ease { get { return new CubicEase { EasingMode = EasingMode.EaseOut }; } }
  // 시작 값을 바탕값으로도 넣어 두면, 첫 프레임 전에 다시 읽거나 도중에 새로 시작해도 이어진다.
  protected static void Glide(DependencyObject item, DependencyProperty what, double from, double to, int ms, Action done = null) {
    item.SetValue(what, from);
    if (!Motion) { ((IAnimatable)item).BeginAnimation(what, null); item.SetValue(what, to); if (done != null) done(); return; }
    var move = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease };
    if (done != null) move.Completed += delegate { done(); };
    ((IAnimatable)item).BeginAnimation(what, move);
  }
  protected static void Reveal(UIElement item, Rect from, Rect to, Action done, int wait = 0, double round = 0) {
    var clip = new RectangleGeometry(from, round, round);
    item.Clip = clip;
    var move = new RectAnimation(from, to, TimeSpan.FromMilliseconds(Smooth)) { EasingFunction = Ease, BeginTime = TimeSpan.FromMilliseconds(wait) };
    move.Completed += delegate { if (item.Clip == clip) done(); };
    clip.BeginAnimation(RectangleGeometry.RectProperty, move);
  }
  // 제자리에서 벗어나 있는 만큼
  protected static Vector Lag(UIElement item) { var by = item.RenderTransform as TranslateTransform; return by == null ? new Vector() : new Vector(by.X, by.Y); }
  // 벗어난 곳에서 제자리로(또는 to까지) 미끄러진다
  protected static void Slide(UIElement item, Vector from, Vector to = new Vector(), int ms = Smooth) {
    if (!Motion || (from - to).Length < 0.5) { item.RenderTransform = null; return; }
    var by = new TranslateTransform();
    item.RenderTransform = by;
    Glide(by, TranslateTransform.XProperty, from.X, to.X, ms);
    Glide(by, TranslateTransform.YProperty, from.Y, to.Y, ms);
  }
  protected static void Appear(UIElement item, double x, double y) {
    Glide(item, OpacityProperty, 0, 1, Smooth);
    Slide(item, new Vector(x, y));
  }
  static Color Flat(Brush brush) { var color = ((SolidColorBrush)brush).Color; color.A = (byte)(color.A * brush.Opacity); return color; }
  // 고른 칸의 바탕색이 스며들 듯 바뀐다
  protected static void Tint(Border item, Brush to) {
    if (!Motion || item.Background == null || item.Background == to) { item.Background = to; return; }
    var brush = new SolidColorBrush(Flat(item.Background));
    item.Background = brush;
    var turn = new ColorAnimation(brush.Color, Flat(to), TimeSpan.FromMilliseconds(Quick));
    turn.Completed += delegate { if (item.Background == brush) item.Background = to; };
    brush.BeginAnimation(SolidColorBrush.ColorProperty, turn);
  }
  protected static void Say(TextBlock line, string text) {
    if (line.Text == text) return;
    line.Text = text;
    Glide(line, OpacityProperty, 0.2, 1, Smooth);
  }
  // 작은 단추에 마우스를 올리거나 누를 때
  protected static T Feel<T>(T item) where T : UIElement {
    Action<double> to = o => Glide(item, OpacityProperty, item.Opacity, o, 100);
    item.MouseEnter += delegate { to(0.75); };
    item.MouseLeave += delegate { to(1); };
    item.PreviewMouseLeftButtonDown += delegate { to(0.45); };
    item.PreviewMouseLeftButtonUp += delegate { to(0.75); };
    return item;
  }
  static Brush Paint(byte a, byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush; }

  [DllImport("user32.dll")] protected static extern int GetWindowLong(IntPtr window, int index);
  [DllImport("user32.dll")] protected static extern int SetWindowLong(IntPtr window, int index, int value);
  protected override void OnSourceInitialized(EventArgs e) {
    base.OnSourceInitialized(e);
    var handle = new WindowInteropHelper(this).Handle;
    SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80 | (active ? 0 : 0x08000000)); // TOOLWINDOW, NOACTIVATE
  }
  // 마우스가 있는 화면
  static Rect Space(bool whole) {
    var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
    var area = whole ? screen.Bounds : screen.WorkingArea;
    var scale = SystemParameters.PrimaryScreenWidth / Forms.Screen.PrimaryScreen.Bounds.Width;
    return new Rect(area.Left * scale, area.Top * scale, area.Width * scale, area.Height * scale);
  }
  // 마우스가 있는 화면으로 옮긴다.
  protected void Fit(bool whole = false) {
    var to = Space(whole);
    Left = to.Left; Top = to.Top; Width = to.Width; Height = to.Height;
  }
  // 떠 있는 동안 마우스가 다른 화면으로 가면 따라간다. 끌거나 글을 고르는 중에는 기다린다.
  // 창의 자리와 크기는 하나씩 바뀌고 그림은 그보다 늦게 따라와서, 보이는 채로 옮기면 엉뚱한 자리에 잠깐 보인다. 그래서 옮기는 동안 화면에서 가린다. 크기를 바꾸면 새 그림이 다 그려진 뒤에 돌아온다.
  protected void Chase(bool whole, Action moved) {
    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
    timer.Tick += delegate {
      if (Mouse.Captured != null) return;
      var to = Space(whole);
      if (Math.Abs(to.Left - Left) + Math.Abs(to.Top - Top) + Math.Abs(to.Width - Width) + Math.Abs(to.Height - Height) < 1) return;
      Cloak(1);
      Fit(whole);
      moved();
      Cloak(0);
    };
    IsVisibleChanged += delegate { timer.IsEnabled = IsVisible; };
  }
  [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
  void Cloak(int on) { DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 13, ref on, 4); } // DWMWA_CLOAK. 숨겨도 키보드는 그대로 받는다

  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, IntPtr process);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(int from, int to, bool attach);
  [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
  IntPtr before; // 닫으면 돌아갈 창
  // 띄우고 키보드를 가져온다. Windows는 뒤에 있는 프로그램이 앞으로 나오는 것을 막지만, 앞 창의 입력에 잠깐 붙으면 허용된다.
  protected void Take() {
    Appear((UIElement)Content, 0, 12);
    if (!Background.IsFrozen) Glide(Background, Brush.OpacityProperty, 0, 1, Smooth);
    before = GetForegroundWindow();
    int front = GetWindowThreadProcessId(before, IntPtr.Zero), own = GetCurrentThreadId();
    var attached = front != 0 && front != own && AttachThreadInput(own, front, true);
    Show();
    SetForegroundWindow(new WindowInteropHelper(this).Handle);
    if (attached) AttachThreadInput(own, front, false);
  }
  // 닫고 원래 창으로 돌아간다. 이미 다른 창으로 옮겨 갔으면 그대로 둔다.
  protected void Return() {
    if (!IsVisible) return;
    if (GetForegroundWindow() == new WindowInteropHelper(this).Handle) SetForegroundWindow(before); // 키보드는 기다리지 않고 바로 돌려준다
    Leave();
  }
  // 창은 바로 닫고, 그 모습만 남겨서 흐려지게 한다
  protected void Leave() {
    if (!IsVisible) return;
    if (Motion && Opacity > 0) Echo.One.Play(this);
    Hide();
  }

  protected static TextBlock Text(string text, double size, Brush color, bool bold = false) {
    return new TextBlock { Text = text, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
      VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
  }
  protected static TextBlock Lines(string text, double size, Brush color, int most) {
    var block = Text(text, size, color);
    block.TextWrapping = TextWrapping.Wrap; block.LineHeight = Math.Round(size * 1.6); block.MaxHeight = block.LineHeight * most; block.MaxWidth = Wide;
    return block;
  }
  protected static Border Strip(Brush back, double side, double up, UIElement child) {
    return new Border { Background = back, Padding = new Thickness(side, up, side, up), Child = child, HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(10) }; // 이름표와 그것을 담은 띠의 모서리가 겹치게 둥글기가 같다
  }
  // 세션마다 다른 색이고, 같은 세션의 에이전트는 같은 색. 처음 본 세션이 하늘색이고, 다음부터는 가장 적게 쓴 색을 받는다. 다시 켜도 같은 색이게 한 줄에 "색 번호<탭>에이전트 이름"으로 남긴다.
  static readonly Brush[] Hues = { Signal, Paint(255, 0xF7, 0xA7, 0x92), Paint(255, 0xE0, 0x90, 0xCD), Paint(255, 0xB3, 0x92, 0xF7), Paint(255, 0xF0, 0xC6, 0x81) };
  static readonly string Colors = Path.Combine(Forms.Application.StartupPath, "colors.txt");
  static readonly Dictionary<string, int> hues = (File.Exists(Colors) ? File.ReadAllLines(Colors) : new string[0]).Select(l => l.Split('\t')).ToDictionary(p => p[1], p => int.Parse(p[0]) % Hues.Length); // 색이 더 많던 때에 남긴 번호도 있다
  protected static Brush Hue(string session) {
    return session == "" || session == Slider.NewName ? Signal : Hues[Shade(session)];
  }
  static int Shade(string name) {
    int hue;
    if (hues.TryGetValue(name, out hue)) return hue;
    var group = Core.Group(name);
    hue = group != name ? Shade(group) : Enumerable.Range(0, Hues.Length).OrderBy(i => hues.Values.Count(v => v == i)).First();
    hues[name] = hue;
    File.AppendAllText(Colors, hue + "\t" + name + "\r\n");
    return hue;
  }
  protected static readonly Brush Light = Paint(0x26, 0xFF, 0xFF, 0xFF); // 검은 바탕 위에서 구별할 칸
  // 이름표. 상자 없이 이름에만 색이 있다. 어디서나 같은 크기다. 오른쪽 여백은 고리가 들어갈 만큼이라 고리가 생겨도 폭이 그대로다.
  protected static Border Band(string name, Brush back = null) {
    var text = Text(name, 20, Hue(name));
    text.FontWeight = FontWeights.Black;
    text.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.8 }; // 밝은 화면이 비칠 때
    var band = Strip(back ?? Touch, 0, 0, text);
    band.Padding = new Thickness(20, 0, 28, 0);
    band.Height = 40;
    return band;
  }
  // 에이전트의 상태를 보여 주는 고리. 일하는 중이면 1초에 한 바퀴 돌고, 뒤에서 도는 작업을 기다리면 점선이 천천히 돌고, 내 답을 기다리면 물음표, 끝났으면 체크가 된다. 둘레의 작은 점(이름표에서는 고리 안의 숫자)은 일하고 있는 하위 에이전트다.
  protected enum Mood { None, Work, Wait, Ask, Done }
  protected static Grid Ring(double wide, double thick, Brush color, bool mark, Func<Mood> mood, Func<int> helpers, List<Action> live) {
    Func<System.Windows.Shapes.Ellipse> circle = () => new System.Windows.Shapes.Ellipse { Width = wide, Height = wide, Stroke = color, StrokeThickness = thick };
    var track = circle(); track.Opacity = 0.25;
    var arc = circle();
    var around = Math.PI * (wide - thick) / thick; // 점선 길이는 선 두께의 배수로 센다
    var turn = new RotateTransform();
    arc.RenderTransformOrigin = new Point(0.5, 0.5); arc.RenderTransform = turn;
    var sign = Text("", wide, color, true);
    sign.HorizontalAlignment = HorizontalAlignment.Center; sign.Margin = new Thickness(-9, -9, -9, -7);
    var moons = new Canvas { Width = wide, Height = wide, RenderTransformOrigin = new Point(0.5, 0.5) };
    var orbit = new RotateTransform();
    moons.RenderTransform = orbit;
    var ring = new Grid { VerticalAlignment = VerticalAlignment.Center };
    foreach (var part in new UIElement[] { track, arc, sign, moons }) ring.Children.Add(part);
    Action<RotateTransform, int> spin = (what, ms) => {
      if (!Motion || ms == 0) { what.BeginAnimation(RotateTransform.AngleProperty, null); return; }
      var from = (Environment.TickCount & int.MaxValue) % ms * 360.0 / ms; // 다시 그려도 돌던 자리에서 이어진다
      var round = new DoubleAnimation(from, from + 360, TimeSpan.FromMilliseconds(ms)) { RepeatBehavior = RepeatBehavior.Forever };
      Timeline.SetDesiredFrameRate(round, 20);
      what.BeginAnimation(RotateTransform.AngleProperty, round);
    };
    Mood? last = null;
    var count = 0;
    Action update = () => {
      var now = mood();
      if (now != last) {
        last = now;
        var signed = mark && (now == Mood.Ask || now == Mood.Done);
        track.Visibility = arc.Visibility = now == Mood.None || signed ? Visibility.Collapsed : Visibility.Visible;
        sign.Text = !signed ? "" : now == Mood.Ask ? "?" : "✓";
        sign.FontSize = wide;
        count = 0;
        arc.StrokeDashArray = now == Mood.Work ? new DoubleCollection { around * 0.3, around } : now == Mood.Wait ? new DoubleCollection { around / 16, around / 16 } : null;
        spin(turn, now == Mood.Work ? 1000 : now == Mood.Wait ? 6000 : 0);
        if (now == Mood.Ask && Motion) {
          var blink = new DoubleAnimation(1, 0.35, TimeSpan.FromMilliseconds(600)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
          Timeline.SetDesiredFrameRate(blink, 20);
          ring.BeginAnimation(OpacityProperty, blink);
        } else ring.BeginAnimation(OpacityProperty, null);
      }
      var many = Math.Min(helpers(), 8);
      if (many == count) return;
      count = many;
      if (mark) { // 이름표에서는 둘레에 자리가 없어서 고리 안에 숫자로 적는다
        if (arc.Visibility == Visibility.Visible) { sign.Text = many == 0 ? "" : many.ToString(); sign.FontSize = wide * 0.62; }
        return;
      }
      moons.Children.Clear();
      double size = thick * 1.9, far = wide / 2 + thick * 0.9;
      for (var i = 0; i < many; i++) {
        var moon = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = color };
        Canvas.SetLeft(moon, wide / 2 + far * Math.Cos(2 * Math.PI * i / many) - size / 2);
        Canvas.SetTop(moon, wide / 2 + far * Math.Sin(2 * Math.PI * i / many) - size / 2);
        moons.Children.Add(moon);
      }
      spin(orbit, many == 0 ? 0 : 4000);
    };
    update();
    live.Add(update);
    return ring;
  }
  // 이름표의 오른쪽 여백 안에 고리를 놓는다. 글자는 줄 가운데보다 조금 아래에 있어서 고리도 그만큼 내린다.
  protected static Border Ringed(Border band, Grid ring) {
    var name = band.Child;
    band.Child = null;
    ring.HorizontalAlignment = HorizontalAlignment.Right;
    var both = new Grid();
    both.Children.Add(name); both.Children.Add(Gap(ring, 0, 3, -21));
    band.Child = both;
    return band;
  }
  protected static StackPanel Row(params UIElement[] items) {
    var row = new StackPanel { Orientation = Orientation.Horizontal };
    foreach (var item in items) row.Children.Add(item);
    return row;
  }
  protected static T Gap<T>(T item, double left, double top = 0, double right = 0, double bottom = 0) where T : FrameworkElement {
    item.Margin = new Thickness(left, top, right, bottom);
    return item;
  }
}

// 닫힌 창의 마지막 모습. 클릭은 통과한다.
class Echo : Float {
  static Echo one;
  public static Echo One { get { return one ?? (one = new Echo()); } }
  readonly Image image = new Image { Stretch = Stretch.Fill };
  int turn;
  Echo() : base(false) { Content = image; }
  protected override void OnSourceInitialized(EventArgs e) {
    base.OnSourceInitialized(e);
    var handle = new WindowInteropHelper(this).Handle;
    SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20); // TRANSPARENT
  }
  public void Play(Float from) {
    var view = (Visual)VisualTreeHelper.GetChild(from, 0);
    var area = VisualTreeHelper.GetDescendantBounds(view);
    area.Intersect(new Rect(0, 0, from.ActualWidth, from.ActualHeight));
    if (area.IsEmpty || area.Width < 1 || area.Height < 1) return;
    var scale = PresentationSource.FromVisual(from).CompositionTarget.TransformToDevice.M11;
    var copy = new DrawingVisual();
    using (var draw = copy.RenderOpen()) draw.DrawRectangle(new VisualBrush(view) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = area }, null, new Rect(area.Size));
    var picture = new RenderTargetBitmap((int)Math.Ceiling(area.Width * scale), (int)Math.Ceiling(area.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
    picture.Render(copy);
    image.Source = picture;
    Left = from.Left + area.X; Top = from.Top + area.Y; Width = area.Width; Height = area.Height;
    var mine = ++turn;
    Glide(image, OpacityProperty, 1, 0, Quick, () => { if (mine == turn) { Hide(); image.Source = null; } });
    Show();
  }
}

// 에이전트가 마우스나 키보드를 쓰는 동안 화면 테두리와 안내를 띄운다. 클릭은 통과하고, 에이전트가 찍는 화면에는 나오지 않는다.
class Guard : Float {
  const int StayMs = 5000; // 조작 사이의 짧은 틈에는 그대로 둔다
  readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
  readonly Border frame = new Border { BorderThickness = new Thickness(6) };
  readonly Dictionary<string, string> names = new Dictionary<string, string>(); // 기록 파일마다 에이전트 이름. Tern에 묻는 데 2초쯤 걸려서 지난번 이름으로 먼저 띄운다.
  readonly HashSet<string> named = new HashSet<string>(); // 이번에 뜬 뒤로 이름을 확인한 기록
  bool asking;
  string shown;
  DateTime asked;

  [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, int affinity);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
  public Guard() : base(false) {
    Content = frame;
    timer.Tick += delegate { if (Calm.On) Shut(); else Tick(); };
    timer.Start();
  }
  protected override void OnSourceInitialized(EventArgs e) {
    base.OnSourceInitialized(e);
    var handle = new WindowInteropHelper(this).Handle;
    SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x20); // TRANSPARENT
    SetWindowDisplayAffinity(handle, 0x11); // EXCLUDEFROMCAPTURE
  }
  static bool Quiet { get { return (DateTime.UtcNow - KeyHook.Injected).TotalMilliseconds > StayMs; } }
  async void Tick() {
    if (Quiet) { Shut(); return; }
    if (IsVisible) Place();
    if (asking || (DateTime.UtcNow - asked).TotalMilliseconds < 500) return;
    asking = true;
    try {
      var files = await Task.Run((Func<List<string>>)Hands.Using);
      if (files.Count == 0 || Quiet) { Shut(); return; } // 찾는 사이에 끝났으면 뒤늦게 띄우지 않는다
      string name = "";
      if (files.Count == 1) { names.TryGetValue(files[0], out name); if (named.Add(files[0])) Learn(files[0]); }
      Open(name ?? "");
    }
    catch (IOException) { } // 읽는 사이에 지워진 폴더. 다음에 다시 찾는다.
    finally { asking = false; asked = DateTime.UtcNow; }
  }
  async void Learn(string file) {
    try { names[file] = await Core.Owner(file); }
    catch (Exception) { } // Tern이 꺼져 있으면 이름 없이 띄운다
  }
  void Shut() {
    named.Clear();
    if (!IsVisible || shown == null) return;
    shown = null;
    Glide(frame, OpacityProperty, frame.Opacity, 0, Smooth, () => { if (shown == null) Hide(); });
  }
  // 마우스가 있는 화면을 따라가고, 나중에 뜬 다른 "항상 위" 창에 가리지 않게 한다.
  void Place() {
    Fit();
    SetWindowPos(new WindowInteropHelper(this).Handle, (IntPtr)(-1), 0, 0, 0, 0, 0x13); // TOPMOST, NOSIZE | NOMOVE | NOACTIVATE
  }
  void Open(string session) {
    if (IsVisible && shown == session) return;
    shown = session;
    Fit();
    frame.BorderBrush = Hue(session);
    var line = Row(Strip(Hue(session), 15, 5, Text(session == "" ? "에이전트" : session, 23, Dark, true)), Gap(Text("마우스와 키보드를 쓰는 중입니다. 잠시 손을 떼 주세요.", 19, Fore, true), 16, 0, 18));
    var strip = Strip(Ink, 0, 0, line);
    strip.HorizontalAlignment = HorizontalAlignment.Center;
    strip.VerticalAlignment = VerticalAlignment.Bottom;
    frame.Child = strip;
    Glide(frame, OpacityProperty, IsVisible ? frame.Opacity : 0, 1, Smooth);
    Show();
  }
}

// 말 한 번에 하나인 카드들을 쌓아 보여 준다. 고른 카드만 펼치고, 나머지는 지금 하는 일 한 줄만 남긴다.
class Board : Float {
  static Board one;
  public static Board One { get { return one ?? (one = new Board()); } }

  readonly List<Card> cards = new List<Card>();
  readonly StackPanel stack = new StackPanel(), column = new StackPanel { Margin = new Thickness(Edge, 26, 0, 70), VerticalAlignment = VerticalAlignment.Top }; // column: 카드들과 그 아래 옮기기 버튼
  readonly Canvas ghosts = new Canvas { Margin = new Thickness(Edge, 26, 0, 0), IsHitTestVisible = false }; // 사라지는 중인 옛 모습
  readonly TranslateTransform shift = new TranslateTransform(); // 잠시 옮겨 둔 만큼
  Vector moved, put; // put: 지금 놓인(또는 미끄러져 가는) 자리. 긴 답을 펼친 동안에는 moved와 다르다.
  // 오래 일하는 에이전트와 읽고 지나간 답은 화면 위 가운데의 검은 알약에 작은 동그라미로 모인다. 에이전트마다 따로 오간다.
  // 새 답이 있거나 내 답을 기다리는 에이전트는 동그라미 대신 이름이 적힌 조각(news)이 된다.
  readonly StackPanel dots = new StackPanel { Orientation = Orientation.Horizontal }, news = new StackPanel { Orientation = Orientation.Horizontal };
  readonly TextBlock doing = Text("", 15, Fore);
  readonly Border pill = new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(19) }; // 폭이 따로 움직이므로 내용을 담지 않고 뒤에 깐다
  readonly Grid isle = new Grid { Height = 38, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0), Background = Touch, Visibility = Visibility.Collapsed };
  readonly Dictionary<Card, Grid> round = new Dictionary<Card, Grid>();
  readonly Dictionary<Card, List<Action>> beats = new Dictionary<Card, List<Action>>(); // 동그라미는 다시 그리지 않으므로 바뀌는 것도 따로 둔다
  readonly Canvas flights = new Canvas { IsHitTestVisible = false }; // 동그라미에서 카드로 날아가는 중인 점
  readonly StackPanel tip = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
  bool listed; // 알약에 마우스를 올려 목록으로 펼쳤다
  DateTime turned; // 마지막으로 마우스의 자리와 펼친 상태가 맞았던 때
  const int Fly = 380;
  readonly Grid all = new Grid();
  Border grip, hide, reset;
  StackPanel handle; // 그 버튼들의 줄
  bool dim; // 긴 답을 펼쳐 놓았다
  readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
  readonly List<Action> live = new List<Action>(); // 시간, 소리 크기처럼 계속 바뀌는 것
  Card selected, back; // back: 말하거나 안내가 뜨기 전에 보고 있던 카드
  Card articleOf; string articleText; ScrollViewer article; // 다른 카드가 바뀌어도 읽던 자리를 지킨다
  int ticks;
  const int DwellMs = 300; // 지나가는 마우스에는 펼치지 않고, 잠깐 벗어나도 접지 않는다
  readonly Dictionary<Card, UIElement> drawn = new Dictionary<Card, UIElement>();
  Card peek, aim; // peek: 마우스를 올려 잠시 전체를 펼친 카드, aim: 지금 마우스가 있는 카드
  DateTime aimed;
  Rect rest; // 펼치기 전에 카드가 있던 자리. 펼친 모양이 더 작아도 마우스가 벗어난 것으로 치지 않게.

  Board() : base(false) {
    Thin(Solid);
    var root = new Grid { VerticalAlignment = VerticalAlignment.Top };
    column.Children.Add(stack);
    column.Children.Add(handle = Handle());
    root.Children.Add(column);
    root.Children.Add(ghosts);
    root.RenderTransform = shift;
    isle.Children.Add(pill);
    doing.MaxWidth = 440; doing.Margin = new Thickness(8, 0, 8, 0);
    isle.Children.Add(Gap(Row(dots, doing, news), 5, 0, 5));
    foreach (var layer in new UIElement[] { root, flights, isle, tip }) all.Children.Add(layer);
    Content = all;
    timer.Tick += delegate { Tick(); };
    Chase(false, () => {
      if (peek != null) { peek = null; Render(); UpdateLayout(); }
      Shift(moved, false); Render();
    });
    column.SizeChanged += delegate { if (Resized != null) Resized(); };
  }
  // 방해금지를 켜면 모두 치우고, 끄면 그사이에 온 답을 띄운다
  public void Hush() {
    var unread = cards.Where(c => c.Unread).ToArray();
    if (Calm.On || unread.Length == 0) { Render(); return; }
    foreach (var card in unread) card.Since = DateTime.UtcNow;
    Select(unread[0]);
  }
  // 뒤의 버튼을 가릴 때 쓰는 작은 버튼들. 화살표는 끌면 끈 만큼, 그냥 누르면 조금 아래로 옮겨 가고, 옮긴 동안에만 "제자리"가 보인다.
  StackPanel Handle() {
    grip = Gap(Strip(Ink, 9, 3, Text("↕", 13, Dim)), 0, 0, 4);
    hide = Strip(Ink, 9, 3, Text("숨기기", 13, Fore));
    hide.Cursor = Cursors.Hand;
    hide.MouseLeftButtonUp += delegate { foreach (var card in cards) if (card.Follower != null) card.Since = DateTime.MinValue; peek = null; Render(); };
    reset = Gap(Strip(Ink, 9, 3, Text("↺ 제자리", 13, Fore)), 4);
    reset.Visibility = Visibility.Collapsed;
    Feel(grip); Feel(hide); Feel(reset);
    grip.Cursor = Cursors.SizeAll; reset.Cursor = Cursors.Hand;
    Point from = new Point(); Vector start = new Vector(); var dragged = false;
    grip.MouseLeftButtonDown += (s, e) => { from = e.GetPosition(this); start = moved; dragged = false; grip.CaptureMouse(); };
    grip.MouseMove += (s, e) => {
      if (!grip.IsMouseCaptured) return;
      var by = e.GetPosition(this) - from;
      if (dragged = dragged || by.Length > 5) Shift(start + by, false);
    };
    grip.MouseLeftButtonUp += delegate { if (!grip.IsMouseCaptured) return; grip.ReleaseMouseCapture(); if (!dragged) Shift(moved + new Vector(0, 120), true); };
    reset.MouseLeftButtonUp += delegate { Shift(new Vector(), true); };
    return Gap(Row(grip, hide, reset), 0, 6);
  }
  void Place(Vector to, bool glide) {
    put = to;
    if (glide && IsVisible) { Glide(shift, TranslateTransform.XProperty, shift.X, to.X, Smooth); Glide(shift, TranslateTransform.YProperty, shift.Y, to.Y, Smooth); return; }
    shift.BeginAnimation(TranslateTransform.XProperty, null); shift.BeginAnimation(TranslateTransform.YProperty, null);
    shift.X = to.X; shift.Y = to.Y;
  }
  void Shift(Vector to, bool glide) {
    moved = new Vector(Math.Max(-Edge, Math.Min(to.X, Width - Edge - 200)), Math.Max(-26, Math.Min(to.Y, Height - 60 - column.ActualHeight)));
    if (moved.Y < 0 && to.Y >= 0) moved.Y = 0; // 카드가 화면보다 길다
    reset.Visibility = moved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    Place(moved, glide);
    if (Resized != null) Resized();
  }
  // 선택 창이 이 아래에 놓일 수 있게 알려 주는 높이
  public double Tall { get { return !IsVisible || drawn.Count == 0 || put.Y > Height / 2 ? 0 : Math.Max(0, put.Y) + column.ActualHeight + 10; } }
  public event Action Resized;
  public bool Working { get { return cards.Any(c => c.Follower != null && c.Look == Look.Work); } }
  // VoiceKey를 끄면 잃는 것이 있다: 아직 에이전트에게 넘기지 못한 말, 직접 띄운 에이전트가 하던 일
  public bool Busy { get { return cards.Any(c => (c.Follower == null || Settings.Direct) && (c.Look == Look.Listen || c.Look == Look.Wait || c.Look == Look.Work)); } }
  // 지금 펼쳐져 있는 답변을 쓴 에이전트. 없으면 null. 다시 켜서 ID를 모르면 이름으로 보낸다.
  public string[] Reading {
    get { var card = Opened; return card == null ? null : card.Target ?? new[] { "", card.Session }; }
  }
  // 마우스를 올려 펼친 답변도 펼쳐져 있는 것이다
  Card Opened { get { return Calm.On ? null : peek != null && peek.Answered ? peek : selected != null && selected.Answered && !Folded(selected) ? selected : null; } }
  // 마우스를 올려 펼친 답변이면 마우스를 치워도 펼쳐 둔다
  public void Keep() {
    var card = Opened;
    if (card == null || card != peek) return;
    peek = null;
    Select(card);
  }
  public event Action<string> Taken; // 추천 문장을 눌렀다
  public void Take(string text) { Taken(text); }
  public string Suggest(string session) { return cards.Where(c => c.Answered && c.Session == session).Select(c => c.Follower.Suggest).FirstOrDefault(); }
  // 말을 보내서 화면에 떠 있는 세션인가
  public bool Active(string session) { return cards.Any(c => c.Follower != null && c.Session == session); }

  // Tern에서 일을 시작한 에이전트를 띄운다. 여기서 시킨 일이면 이미 카드가 있다.
  readonly HashSet<long> attended = new HashSet<long>();
  public async void Attend(long pane, Func<bool> busy) {
    if (!attended.Add(pane)) return;
    var since = DateTime.UtcNow;
    try {
      var found = await Core.Locate(pane);
      if (found != null) await Attach(found.Item1, found.Item2, since, busy);
    } catch (Exception) { } // Tern이 꺼지는 중이거나 그 칸이 닫혔다
    finally { attended.Remove(pane); }
  }
  // 하위 작업이 남아 있으면 답한 뒤에도 Tern의 상태는 계속 일하는 중이고, 그 작업이 깨우면 다시 일한다. 그래서 상태가 바뀔 때까지 지켜본다.
  async Task Attach(Agent agent, string file, DateTime since, Func<bool> busy) {
    Follower follower = null, had = null; // had: 떠 있던 카드의 것
    for (var i = 0; i < 60 || busy(); i++, await Task.Delay(500)) { // 새로 한 말은 상태가 바뀐 뒤에 적히기도 한다
      var mine = cards.FirstOrDefault(c => c.Session == agent.Session);
      if (mine != null && mine.Follower == null) continue; // 그 에이전트에게 말하는 중
      if (mine != null) {
        had = mine.Follower;
        if (had.Working && !had.Lost) continue;
      } else if (had != null) { // 닫았다. 그때까지의 답은 다시 띄우지 않는다
        had = follower = null;
        since = DateTime.UtcNow;
      }
      if (follower == null || follower.Ended) follower = await Task.Run(() => Follower.Join(agent.Session, file));
      else await Task.Run((Action)follower.Poll);
      if (follower == null || follower.Ended) continue;
      var past = !follower.Working && follower.Finished < since; // 지난번 일이다
      if (past && follower.Helpers.Length == 0) continue;
      mine = cards.FirstOrDefault(c => c.Session == agent.Session); // 읽는 사이에 바뀌었을 수 있다
      if (mine == null && had != null) continue; // 읽는 사이에 닫았다
      if (mine != null && (mine.Follower == null || !mine.Follower.Ended && !mine.Follower.Lost && (mine.Follower.Working || follower.Sent < mine.Follower.Finished))) continue;
      if (follower.Working) follower.Answer = null; // 지켜보는 사이에 다시 시작했으면 앞의 답은 새 소식이 아니다
      else if (past) follower.Park(); // 하위 에이전트를 돌려 두고 쉬는 중이다
      new Card(Look.Work, agent.Session, "", "", 0, true) { Target = new[] { agent.Id.ToString(), agent.Session } }.Follow(follower);
      had = follower;
      follower = null;
    }
  }
  public void Add(Card card, bool aside) {
    cards.Add(card);
    if (aside && selected != null) { Render(); return; }
    if (selected == null || selected.Follower != null) back = selected;
    Select(card);
    timer.Start();
  }
  public void Remove(Card card) {
    cards.Remove(card);
    if (card.Follower != null) Save();
    Parked(card);
  }
  // 보던 카드가 없어졌거나 동그라미가 됐다
  public void Parked(Card card) {
    var unread = Calm.On ? null : cards.FirstOrDefault(c => c.Unread);
    if (selected == card && unread != null) Select(unread);
    else { if (selected == card) selected = cards.Contains(back) ? back : null; Render(); } // 보던 것이 동그라미가 됐으면 그대로 둔다
  }
  public void Changed(Card card) { Render(); }
  // 같은 세션에 다시 말하면 앞의 카드를 대신한다.
  public void Followed(Card card) {
    foreach (var old in cards.Where(c => c != card && c.Follower != null && c.Session == card.Session).ToArray()) old.Close();
    Save();
    var unread = Calm.On ? null : cards.FirstOrDefault(c => c.Unread);
    if (unread != null && (selected == null || selected == card)) Select(unread);
  }
  // 답을 읽거나 말하는 중이면 끼어들지 않고 표시만 한다.
  public void Arrived(Card card) {
    if (Calm.On) { card.Unread = true; return; }
    if (card == selected || Folded(card)) return;
    if (peek == null && (selected == null || selected.Follower != null && (!selected.Answered || Folded(selected)))) Select(card);
    else { card.Unread = card != peek; Render(); }
  }
  Card Next(Card but) { return cards.FirstOrDefault(c => c != but && c.Unread) ?? cards.FirstOrDefault(c => c != but && c.Answered); }
  // 보던 답을 닫고 다음 답을 연다. 접힌 답이면 먼저 펼친다. 답이 하나도 없으면 false.
  public bool NextAnswer() {
    if (Calm.On) return false;
    Keep();
    if (selected != null && selected.Answered && Folded(selected)) { selected.Since = DateTime.UtcNow; Render(); return true; } // 접혀서 못 봤을 수 있으니 먼저 펼친다
    var closing = selected != null && selected.Answered ? selected : null;
    var next = Next(closing);
    if (closing != null) closing.Dismiss();
    if (next != null) Select(next);
    return closing != null || next != null;
  }

  // 답을 기다리거나 보여 주던 카드는 프로그램이 갑자기 꺼졌다 켜져도 다시 뜬다. 한 줄에 "세션<탭>보낸 때<탭>말".
  static readonly string Open = Path.Combine(Forms.Application.StartupPath, "cards.txt");
  void Save() {
    File.WriteAllLines(Open, cards.Where(c => c.Follower != null).Select(c => c.Session + "\t" + c.Follower.Sent.Ticks + "\t" + c.Follower.Text));
  }
  public static void Restore() {
    if (!File.Exists(Open)) return;
    foreach (var line in File.ReadAllLines(Open)) {
      var part = line.Split('\t');
      var sent = new DateTime(long.Parse(part[1]), DateTimeKind.Utc);
      if (DateTime.UtcNow - sent < TimeSpan.FromHours(3)) new Card(Look.Work, part[0], "", "", 0, true).Follow(new Follower(part[0], part[2], sent));
    }
  }

  void Select(Card card) {
    selected = card;
    if (card != null) { card.Unread = false; card.Told = card.Since = DateTime.UtcNow; }
    Render();
  }
  void Tick() {
    foreach (var card in cards.ToArray()) if (card.Expired) card.Close();
    if (ticks++ % 12 == 0) foreach (var card in cards.ToArray()) card.Poll();
    foreach (var update in live.Concat(beats.Values.SelectMany(b => b)).ToArray()) update();
    if (cards.Any(c => Folded(c) != c.Drawn || c.Telling != c.Said && !c.Drawn)) Render();
    Settle();
    if (!IsVisible) return;
    var cursor = Forms.Cursor.Position;
    var at = PointFromScreen(new Point(cursor.X, cursor.Y));
    // IsMouseOver는 카드가 가만히 있는 마우스 밑으로 왔을 때를 놓친다
    var mine = WindowFromPoint(cursor) == new WindowInteropHelper(this).Handle;
    var on = mine && isle.IsVisible && Area(listed ? (UIElement)tip : isle).Contains(at);
    if (on == listed) turned = DateTime.UtcNow;
    else if ((DateTime.UtcNow - turned).TotalMilliseconds >= (on ? DwellMs / 2 : DwellMs)) Unfold(on);
    Hover(mine && !on && !listed ? drawn.Where(d => Area(d.Value).Contains(at)).Select(d => d.Key).FirstOrDefault() : null, at);
  }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
  // 답이나 진행 상황이 줄어 있는 카드에 마우스를 올리면 전체를 펼치고, 치우면 되돌린다. 긴 답을 펼쳐 읽는 중에는 다른 카드를 펼치지 않는다.
  void Hover(Card over, Point at) {
    if (Mouse.Captured != null) return;
    if (peek != null && (rest.Contains(at) || Area(drawn[peek]).Contains(at))) over = peek;
    else if (over != null && (peek == null && dim || !Shortened(over))) over = null;
    if (over != null || peek != null) (over ?? peek).Since = DateTime.UtcNow; // 마우스를 올려 두고 읽는 동안에는 치우지 않는다
    if (over != aim) { aim = over; aimed = DateTime.UtcNow; }
    if (aim == peek || (DateTime.UtcNow - aimed).TotalMilliseconds < DwellMs) return;
    if (aim != null) {
      var item = (FrameworkElement)drawn[aim];
      rest = Area(item);
      pin = item.Margin.Top;
      aim.Unread = false;
    }
    peek = aim;
    Render();
  }
  double pin; // 펼치기 전 카드의 맨 위. 진행 상황에 밀려 내려가 있던 이름표도 여기로 올라온 뒤에 펼친다.
  // 카드 안에서 이름표(높이 40)의 위치. Tag에 적어 둔 카드는 그 자리, 나머지는 맨 아래 줄에 있다.
  static Vector Label(FrameworkElement item) { return item.Tag != null ? (Vector)item.Tag : new Vector(0, item.ActualHeight - 40); }
  Rect Area(UIElement item) { return item.TransformToAncestor(this).TransformBounds(new Rect(item.RenderSize)); }
  bool Shortened(Card card) {
    if (Words(card) == null) return false;
    if (card.Look == Look.Work || card != selected) return true;
    bool more;
    Brief(card.Follower.Answer, out more);
    return more && !card.Full;
  }
  // 마우스를 올리면 보여 줄 글. 일하는 중이면 지금까지 한 말 전부
  static string Words(Card card) { return card.Follower == null ? null : card.Look == Look.Work ? card.Follower.Report ?? card.Now : card.Follower.Answer; }
  // 마우스를 올려 펼친 답. 누르면 마우스를 치워도 펼쳐 둔다.
  UIElement Glance(Card card, string brief) {
    var all = (FrameworkElement)(brief != null ? Note(card, brief, false) : Article(card));
    if (stack.Children.Count > 0) all.Margin = new Thickness(all.Margin.Left, pin, 0, all.Margin.Bottom);
    all.Cursor = Cursors.Hand;
    all.MouseLeftButtonUp += delegate {
      if (card.Look != Look.Work) { peek = null; card.Full = brief == null; }
      card.Since = DateTime.UtcNow; Select(card);
    };
    return all;
  }
  // 동그라미로 있을 때인가. 길게 펼친 답은 1초에 여섯 글자씩 읽을 시간을 더 준다.
  bool Folded(Card card) {
    bool more;
    if (card.Follower == null || card.Age <= Card.Rest) return false;
    var text = card.Follower.Answer;
    return card != selected || text == null || card.Age > Card.Rest + text.Length / 6.0 || !card.Full && Brief(text, out more) != null;
  }
  static string[] Pane(Card card) { return Settings.Ask == "" && card.Session == Slider.NewName || card.Target != null && Core.Opens(card.Target) ? null : card.Target ?? new[] { "", card.Session }; }
  static Mood Feeling(Card card) {
    return card.Look != Look.Work ? Mood.Done : card.Follower.Status.StartsWith("질문") || Prompt.Asks(card.Session) ? Mood.Ask : card.Follower.Waits ? Mood.Wait : Mood.Work;
  }
  Border Ringed(Card card) { return Ringed(Hold(Band(card.Session), Pane(card)), Ring(15, 2.5, Hue(card.Session), true, () => Feeling(card), () => card.Follower.Helpers.Length, live)); }
  // 고르는 창의 이름표에 붙는 고리. 여기 떠 있지 않은 에이전트는 Tern이 알려 준 상태만 안다.
  protected internal Border Ringed(Border band, Agent agent, Brush color, List<Action> live) {
    Func<Card> card = () => cards.FirstOrDefault(c => c.Follower != null && c.Session == agent.Session);
    return Ringed(band, Ring(15, 2.5, color, true, () => {
      var mine = card();
      var state = Prompt.State(agent.Id);
      return mine != null && (mine.Look == Look.Work || mine.Unread) ? Feeling(mine) : state == "waiting_input" ? Mood.Ask : state == "working" ? Mood.Work : Mood.None;
    }, () => { var mine = card(); return mine == null ? 0 : mine.Follower.Helpers.Length; }, live));
  }
  // 알약에서 이름으로 보여 줄 에이전트인가. 펼쳐서 보여 준 답도 접힌 뒤 1분쯤은 이름으로 남는다.
  static bool Fresh(Card card) { return card.Look != Look.Work ? card.Unread || card.Age < Card.Rest + 60 : Feeling(card) == Mood.Ask; }
  // 알약에는 일하는 에이전트가 지금 하는 일을 계속 적는다. 여럿이면 마지막으로 바뀐 것에 이름을 붙인다. 모두 끝났으면 몇 명 끝났는지 10초만 적는다.
  string said = "";
  DateTime saidAt;
  Card speaker;
  Dictionary<Card, string> tasks = new Dictionary<Card, string>();
  // 동그라미와 이름 조각을 제자리에 나누어 놓고, 알약의 폭을 부드럽게 맞춘다
  void Settle() {
    var wide = isle.Visibility == Visibility.Visible ? pill.ActualWidth : 38;
    var changed = false;
    foreach (var side in new[] { dots, news }) {
      var want = cards.Where(c => round.ContainsKey(c) && Fresh(c) == (side == news)).Select(c => round[c]).ToArray();
      if (want.SequenceEqual(side.Children.Cast<Grid>())) continue;
      changed = true;
      side.Children.Clear();
      foreach (var dot in want) {
        if (dot.Parent != null) ((Panel)dot.Parent).Children.Remove(dot);
        dot.Children[0].Visibility = side == dots ? Visibility.Visible : Visibility.Collapsed;
        dot.Children[1].Visibility = side == news ? Visibility.Visible : Visibility.Collapsed;
        dot.Margin = new Thickness(side == news ? 6 : side.Children.Count > 0 ? -7 : 0, 0, 0, 0);
        side.Children.Add(dot);
      }
    }
    var busy = round.Keys.Where(c => !Fresh(c) && c.Look == Look.Work).ToDictionary(c => c, c => c.Now);
    string before;
    speaker = busy.Keys.FirstOrDefault(c => !tasks.TryGetValue(c, out before) || before != busy[c]) ?? (speaker != null && busy.ContainsKey(speaker) ? speaker : busy.Keys.FirstOrDefault());
    tasks = busy;
    var name = speaker != null && dots.Children.Count > 1 ? speaker.Session + "  " : "";
    var text = speaker != null ? busy[speaker] : dots.Children.Count == 0 ? "" : dots.Children.Count + "명 끝남";
    if (name + text != said) {
      said = name + text; saidAt = DateTime.UtcNow;
      doing.Inlines.Clear();
      if (name != "") doing.Inlines.Add(new System.Windows.Documents.Run(name) { Foreground = Hue(speaker.Session), FontWeight = FontWeights.Bold });
      doing.Inlines.Add(new System.Windows.Documents.Run(text));
      changed = true;
    }
    var show = text != "" && (speaker != null || (DateTime.UtcNow - saidAt).TotalSeconds <= 10);
    if (show != (doing.Visibility == Visibility.Visible)) { doing.Visibility = show ? Visibility.Visible : Visibility.Collapsed; changed = true; }
    if (!changed) return;
    isle.Visibility = round.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    var row = (UIElement)isle.Children[1];
    row.Measure(new Size(double.PositiveInfinity, 38));
    if (IsVisible && round.Count > 0) Glide(pill, WidthProperty, wide, row.DesiredSize.Width, Smooth, () => { pill.BeginAnimation(WidthProperty, null); pill.Width = double.NaN; });
    List();
  }
  // 알약에 들어가는 에이전트 하나. 첫째 자식이 동그라미, 둘째가 이름 조각이다.
  Grid Dot(Card card) {
    var beat = beats[card] = new List<Action>();
    var name = Text("", 15, Dark, true);
    name.MaxWidth = 180;
    Action update = () => name.Text = (Feeling(card) == Mood.Ask ? "? " : "✓ ") + card.Session;
    update();
    beat.Add(update);
    var dot = new Grid { Height = 38, Background = Touch, Cursor = Cursors.Hand };
    dot.Children.Add(Face(card, beat));
    dot.Children.Add(new Border { Background = Hue(card.Session), CornerRadius = new CornerRadius(13), Height = 26, Padding = new Thickness(12, 0, 12, 0), Child = name, Visibility = Visibility.Collapsed });
    System.Windows.Automation.AutomationProperties.SetName(dot, card.Session);
    dot.MouseLeftButtonUp += delegate { Select(card); };
    Hold(dot, () => Pane(card));
    return dot;
  }
  Grid Face(Card card, List<Action> beat) {
    var hue = Hue(card.Session);
    var number = Regex.Match(card.Session, @" (\d+)$").Groups[1].Value; // 같은 세션의 둘째부터
    var letter = card.Session.Substring(0, 1).ToUpperInvariant() + number;
    var sign = Text(letter, 12, Dark, true);
    sign.HorizontalAlignment = HorizontalAlignment.Center;
    var ring = Ring(25, 2.5, hue, false, () => Feeling(card), () => card.Follower.Helpers.Length, beat);
    ring.HorizontalAlignment = HorizontalAlignment.Center;
    Action update = () => {
      var mood = Feeling(card);
      sign.Text = mood == Mood.Ask ? "?" : mood == Mood.Done ? "✓" : letter;
      sign.FontSize = sign.Text.Length > 1 ? 9.5 : 11;
    };
    update();
    beat.Add(update);
    var face = new Grid { Width = 30, Height = 38 };
    face.Children.Add(new System.Windows.Shapes.Ellipse { Width = 30, Height = 30, Fill = Brushes.Black }); // 겹친 앞의 동그라미와 구별되게
    face.Children.Add(ring);
    face.Children.Add(new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Fill = hue });
    face.Children.Add(sign);
    return face;
  }
  // 알약이 목록으로 자라고, 마우스가 나가면 도로 줄어든다
  void Unfold(bool on) {
    var small = new Rect((tip.ActualWidth - pill.ActualWidth) / 2, 0, pill.ActualWidth, 38);
    listed = on;
    if (!on && Motion) { Reveal(tip, new Rect(tip.RenderSize), small, () => { tip.Clip = null; List(); }, 0, 19); return; }
    List();
    if (!on || !Motion) return;
    UpdateLayout();
    small.X = (tip.ActualWidth - small.Width) / 2;
    Reveal(tip, small, new Rect(tip.RenderSize), () => tip.Clip = null, 0, 19);
  }
  // 알약에 마우스를 올리면 에이전트마다 한 줄씩 이름과 하는 일을 보여 준다. 새 소식이 위에 온다.
  void List() {
    tip.Children.Clear();
    if (round.Count == 0) listed = false;
    if (!listed) tip.Clip = null;
    isle.Opacity = listed ? 0 : 1;
    if (!listed) return;
    int busy = round.Keys.Count(c => c.Look == Look.Work), done = round.Count - busy;
    var rows = new StackPanel();
    rows.Children.Add(Gap(Text(string.Join("  ·  ", new[] { busy > 0 ? "작업 중 " + busy : null, done > 0 ? "끝남 " + done : null }.Where(t => t != null)), 15, Dim), 4, 0, 0, 2));
    foreach (var each in cards.Where(round.ContainsKey).OrderBy(c => !Fresh(c))) {
      var card = each;
      bool more;
      var name = Text(card.Session, 16, Hue(card.Session), true);
      name.MaxWidth = 200;
      var line = new DockPanel { Height = 38, Background = Touch, Cursor = Cursors.Hand };
      var clock = Gap(Clock(card, 15, Dim), 12);
      DockPanel.SetDock(clock, Dock.Right);
      foreach (var part in new UIElement[] { clock, Face(card, live), Gap(name, 10, 0, 10), card.Look == Look.Work ? Doing(card, 15) : Text((Brief(card.Follower.Answer, out more) ?? "긴 답변입니다").Split('\n')[0], 15, Fore) }) line.Children.Add(part);
      line.MouseLeftButtonUp += delegate { listed = false; turned = DateTime.MaxValue; Select(card); List(); }; // 마우스가 나갔다 와야 다시 펼친다
      Hold(line, () => Pane(card));
      rows.Children.Add(Feel(line));
      if (card.Follower.Helpers.Length > 0) rows.Children.Add(Gap(Team(card), 40, 0, 0, 6));
    }
    tip.Children.Add(new Border { Background = Brushes.Black, CornerRadius = new CornerRadius(28), Padding = new Thickness(18, 13, 18, 11), Width = Math.Max(470, pill.ActualWidth), Child = rows });
  }
  // 일하고 있는 하위 에이전트마다 한 줄
  StackPanel Team(Card card) {
    var team = new StackPanel();
    foreach (var each in card.Follower.Helpers) {
      var helper = each;
      var now = Text(helper.Now, 14, Fore);
      now.MaxWidth = 420;
      live.Add(() => Say(now, helper.Now));
      team.Children.Add(Gap(Row(Text("●", 9, Hue(card.Session)), Gap(Text(helper.Session, 14, Hue(card.Session), true), 9), Gap(now, 10)), 0, 2, 0, 2));
    }
    return team;
  }

  // 다시 그리기 직전의 모습. 카드는 그릴 때마다 새로 만들므로, 이것과 견주어 옛 자리와 옛 크기에서 새것으로 이어 준다.
  class Seen {
    public Card Card; public string Shape; public FrameworkElement Item;
    public Point At, Place; public Rect Open; public Vector Label; public double Opacity; // Place: 화면에서 이름표가 있던 자리
    public Seen(Card card, FrameworkElement item, UIElement all) {
      Card = card; Shape = card.Shape; Item = item;
      At = (Point)VisualTreeHelper.GetOffset(item) + Lag(item);
      Open = item.Clip == null ? new Rect(item.RenderSize) : ((RectangleGeometry)item.Clip).Rect;
      Label = Board.Label(item); Opacity = item.Opacity;
      Place = item.TranslatePoint((Point)Label, all);
    }
  }
  void Haunt(Seen old, Vector to) {
    var item = old.Item;
    item.Margin = new Thickness();
    Canvas.SetLeft(item, old.At.X); Canvas.SetTop(item, old.At.Y);
    ghosts.Children.Add(item);
    item.RenderTransform = null;
    if (to.Length > 0.5) Slide(item, new Vector(), to);
    Glide(item, OpacityProperty, old.Opacity, 0, Quick, () => ghosts.Children.Remove(item));
  }
  // 이름표를 기준으로 옛 모습에서 새 모습으로 이어 준다. 답은 이름표가 위로 다 올라간 뒤에 펼친다. climb: 자막 전체가 올라가는 만큼
  void Morph(Seen old, Card card, FrameworkElement item, double climb) {
    var label = Label(item);
    var size = new Rect(item.RenderSize);
    var by = old.At + old.Label - ((Point)VisualTreeHelper.GetOffset(item) + label);
    Slide(item, by);
    if (old.Opacity < 1) Glide(item, OpacityProperty, old.Opacity, 1, Quick);
    var open = Rect.Intersect(Rect.Offset(old.Open, label - old.Label), size);
    if (open.IsEmpty) open = new Rect(0, label.Y, size.Width, 0);
    if (open.Width < size.Width - 2 || open.Height < size.Height - 2) Reveal(item, open, size, () => item.Clip = null, climb + by.Y > 20 ? Smooth : 0);
    if (old.Shape != card.Shape && old.Opacity > 0.1) Haunt(old, -by);
  }
  Point Spot(UIElement dot) { return dot.TranslatePoint(new Point(), all); }
  // 동그라미가 있던 자리에서 카드의 이름표 자리로 점이 날아가고, 그 자리에서 카드가 펼쳐진다
  void Launch(Point from, Card card, FrameworkElement item) {
    var label = Label(item);
    var point = new System.Windows.Shapes.Ellipse { Width = 34, Height = 34, Fill = Hue(card.Session) };
    Canvas.SetLeft(point, from.X - 2); Canvas.SetTop(point, from.Y + 2);
    flights.Children.Add(point);
    Slide(point, new Vector(), item.TranslatePoint((Point)label, all) - from, Fly);
    Glide(point, OpacityProperty, 1, 0, Fly, () => flights.Children.Remove(point));
    Glide(item, OpacityProperty, 0, 1, Fly);
    Reveal(item, new Rect(label.X, label.Y, 40, Math.Min(40, item.ActualHeight)), new Rect(item.RenderSize), () => item.Clip = null);
  }
  bool empty; // 보여 줄 것이 없다
  Card raised; // 답을 펼치느라 맨 위로 올린 카드

  void Render() {
    var reading = Opened;
    KeyHook.Reading(reading == null ? null : Tuple.Create(reading, reading.Follower.Answer)); // 같은 카드라도 새 답이 오면 새로 뜬 것이다
    KeyHook.More = false;
    var seen = IsVisible;
    var was = Motion && seen ? drawn.Select(d => new Seen(d.Key, (FrameworkElement)d.Value, all)).ToList() : new List<Seen>();
    var spots = Motion && seen ? round.ToDictionary(d => d.Key, d => Spot(d.Value)) : new Dictionary<Card, Point>();
    var bar = VisualTreeHelper.GetOffset(handle) + Lag(handle);
    live.Clear();
    stack.Children.Clear();
    drawn.Clear();
    foreach (var card in cards) { card.Drawn = Folded(card); card.Said = card.Telling; }
    // 같은 에이전트에게 말하는 동안에는 앞의 카드를 가려서 이름표가 둘이 되지 않게 한다. 취소하면 다시 나온다. 방해금지 중에는 내가 방금 한 일만 보인다.
    var present = cards.Where(c => c.Follower == null || !Calm.On && !cards.Any(n => n.Follower == null && n.Session == c.Session)).ToArray();
    var shown = present.Where(c => !c.Drawn).ToArray();
    foreach (var gone in round.Keys.Where(c => !c.Drawn || !present.Contains(c)).ToArray()) { round.Remove(gone); beats.Remove(gone); }
    var small = present.Where(c => c.Drawn).ToArray();
    foreach (var card in small) if (!round.ContainsKey(card)) round[card] = Dot(card);
    Settle();
    empty = present.Length == 0;
    if (cards.Count == 0) timer.Stop();
    if (empty) {
      article = null; articleOf = null; peek = null;
      List();
      foreach (var old in was) Haunt(old, new Vector(-24, 0));
      dim = false;
      Glide(handle, OpacityProperty, handle.Opacity, 0, Quick, () => { if (empty) { ghosts.Children.Clear(); Hide(); } });
      return;
    }
    var open = shown.Contains(selected) && selected.Follower != null && selected.Follower.Answer != null;
    var more = false;
    var brief = open && !selected.Full ? Brief(selected.Follower.Answer, out more) : null;
    KeyHook.More = brief != null && more;
    var full = open && brief == null;
    // 펼친 답은 언제나 원래 자리의 맨 위에 둔다. 옮겨 둔 자막도 제자리로 돌리고, 그 뒤에 다시 옮기는 것은 그대로 둔다.
    if (open) shown = shown.OrderBy(c => c != selected).ToArray();
    if (open && raised != selected) moved = new Vector();
    raised = open ? selected : null;
    if (full || peek != null && (!shown.Contains(peek) || Words(peek) == null)) peek = null;
    var cut = false;
    var glance = peek == null || peek.Look == Look.Work ? null : Brief(peek.Follower.Answer, out cut);
    if (cut) glance = null;
    dim = full || peek != null && glance == null;
    // 길게 펼친 답은 화면을 꽉 채우므로 읽는 동안에는 제자리에 둔다.
    grip.Visibility = dim ? Visibility.Collapsed : Visibility.Visible;
    reset.Visibility = !dim && moved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    // 마우스를 올려 펼친 답은 옮기지 않는다. 마우스 밑에서 벗어나면 도로 접힌다.
    var place = full ? new Vector() : moved;
    var climb = open ? shift.Y - place.Y : 0;
    if (place != put) Place(place, true);
    var next = Next(selected);
    // 나머지는 뜬 순서대로 쌓아서, 새 알림은 이미 있던 것 아래에 붙는다.
    var kept = new List<Tuple<Seen, Card>>();
    foreach (var card in shown) {
      UIElement item;
      if (card == peek) { item = Glance(card, glance); card.Shape = glance != null ? "note" : "article"; }
      else if (card.Follower == null) { item = Speech(card); card.Shape = "speech " + card.Look + card.State; }
      else if (!open || card != selected) { item = Follow(card, card == next); card.Shape = "line " + card.Look + (card == selected); }
      else if (brief != null) { item = Note(card, brief, more); card.Shape = "note"; }
      else { item = Article(card); card.Shape = "article"; }
      stack.Children.Add(drawn[card] = item);
      // 같은 에이전트의 카드가 바뀐 것이면 새로 뜬 것으로 보지 않는다
      var old = was.Find(w => w.Card == card) ?? was.Find(w => card.Session != "" && w.Card.Session == card.Session && !shown.Contains(w.Card));
      if (old == null && !spots.Keys.Any(c => c.Session == card.Session)) { if (Motion) Appear(item, -24, 0); continue; }
      was.Remove(old);
      kept.Add(Tuple.Create(old, card));
    }
    handle.Visibility = shown.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    if (!seen) { ghosts.Children.Clear(); Fit(); Show(); }
    List();
    if (handle.Opacity < 1 || !seen) Glide(handle, OpacityProperty, seen ? handle.Opacity : 0, 1, Smooth);
    if (!Motion) return;
    UpdateLayout(); // 새 자리를 알아야 옛 자리에서 이어 갈 수 있다
    foreach (var pair in kept) {
      var item = (FrameworkElement)drawn[pair.Item2];
      if (pair.Item1 != null) Morph(pair.Item1, pair.Item2, item, climb);
      else Launch(spots.First(s => s.Key.Session == pair.Item2.Session).Value, pair.Item2, item);
    }
    foreach (var card in small) {
      var dot = round[card];
      var old = was.Find(w => w.Card == card);
      Point before;
      dot.RenderTransform = null;
      if (spots.TryGetValue(card, out before)) Slide(dot, before - Spot(dot));
      else if (old != null && old.Opacity > 0.1) Slide(dot, old.Place - Spot(dot), new Vector(), Fly);
      else Appear(dot, 0, -12);
    }
    foreach (var old in was) if (old.Opacity > 0.1) Haunt(old, old.Card.Drawn ? new Vector() : new Vector(-24, 0));
    Slide(handle, seen ? bar - VisualTreeHelper.GetOffset(handle) : new Vector());
  }
  TextBlock Clock(Card card, double size, Brush color) {
    var text = Text(card.Time, size, color);
    live.Add(() => text.Text = card.Time);
    return text;
  }
  // 지금 하는 일. 바뀌면 새 글이 스며들 듯 나타난다.
  TextBlock Doing(Card card, double size) {
    var text = Text(card.Shown ?? card.Now, size, Fore);
    Action update = () => { Say(text, card.Now); card.Shown = card.Now; };
    update();
    live.Add(update);
    return text;
  }
  static Border Cross(Card card) {
    var cross = new Border { Background = Touch, Cursor = Cursors.Hand, Padding = new Thickness(12, 0, 12, 0), Child = Text("✕", 16, Fore) };
    cross.MouseLeftButtonUp += (s, e) => { e.Handled = true; card.Dismiss(); };
    return Feel(cross);
  }

  // 아직 보내지 않은 말, 그리고 짧은 알림
  UIElement Speech(Card card) {
    var all = new StackPanel { Tag = new Vector(), Margin = new Thickness(0, 10, 0, 0), Background = Touch, HorizontalAlignment = HorizontalAlignment.Left };
    all.MouseLeftButtonUp += delegate { card.Dismiss(); };
    if (card.Session != "") all.Children.Add(Gap(Hold(Band(card.Session, Ink), Pane(card)), 0, 0, 0, 3));
    if (card.Look == Look.Listen) {
      all.Children.Add(Strip(Ink, 17, 12, Row(Wave(card.Wave), Gap(Clock(card, 22, Fore), 24))));
      var heard = Lines("", 18, Dim, 5);
      var box = Gap(Strip(Ink, 17, 8, new Border { MaxHeight = heard.MaxHeight, Child = heard }), 0, 3);
      heard.MaxHeight = double.PositiveInfinity; heard.TextTrimming = TextTrimming.None; heard.VerticalAlignment = VerticalAlignment.Bottom; // 길면 끝부분이 보이게
      Action show = () => { heard.Text = card.Preview; box.Visibility = card.Preview == "" ? Visibility.Collapsed : Visibility.Visible; };
      show();
      live.Add(show);
      all.Children.Add(box);
    }
    else if (card.Look == Look.Wait) {
      var words = Lines(card.State, 25, Fore, 5);
      words.FontWeight = FontWeights.SemiBold;
      var left = Text("", 17, Hue(card.Session), true);
      var rest = new ScaleTransform(1, 1);
      Func<double> part = () => Math.Max(0, 1 - card.Beat / (double)Card.WaitMs);
      rest.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(part(), 0, TimeSpan.FromMilliseconds(part() * Card.WaitMs)));
      Action count = () => left.Text = (part() * Card.WaitMs / 1000).ToString("0.0") + "초";
      count();
      live.Add(count);
      var line = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
      line.Children.Add(Strip(Ink, 17, 9, Row(words, Gap(left, 30))));
      line.Children.Add(new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(10, -4, 10, 1), Background = Hue(card.Session), RenderTransform = rest });
      all.Children.Add(line);
    }
    else all.Children.Add(Strip(Ink, 17, 11, Gap(Lines(card.State, 21, Fore, 3), 0)));
    if (card.Detail != "") all.Children.Add(Gap(Strip(Ink, 16, 6, Lines(card.Detail, 15, Dim, 5)), 0, 3));
    return all;
  }
  // 마이크 소리 크기. 오른쪽이 지금이다.
  UIElement Wave(double[] loud) {
    var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 38 };
    for (var i = 0; i < loud.Length; i++) row.Children.Add(new Border { Width = 3.5, Height = 4 + 34 * loud[i], CornerRadius = new CornerRadius(1.75), Background = Fore, Margin = new Thickness(0, 0, 4.5, 0), VerticalAlignment = VerticalAlignment.Center });
    live.Add(() => {
      Array.Copy(loud, 1, loud, 0, loud.Length - 1);
      loud[loud.Length - 1] = App.Loudness();
      for (var i = 0; i < loud.Length; i++) ((Border)row.Children[i]).Height = 4 + 34 * loud[i];
    });
    return row;
  }

  // 보낸 말의 진행 상황 한 줄. 고른 것은 내가 한 말과 지나온 단계까지 펼친다.
  UIElement Follow(Card card, bool next) {
    var all = new StackPanel { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    var open = card == selected;
    var steps = card.Follower.Steps;
    if (open && (card.Said || steps.Length > 1 || card.Follower.Helpers.Length > 0)) {
      var past = new StackPanel();
      if (card.Follower.Helpers.Length > 0) past.Children.Add(Gap(Team(card), 0, 0, 0, 4));
      if (card.Said) past.Children.Add(Lines(card.Follower.Text, 15, Dim, 5));
      for (var i = 0; i < steps.Length - 1; i++) past.Children.Add(Gap(Row(Text("✓", 14, Hue(card.Session)), Gap(Lines(steps[i], 15, Fore, 2), 10)), 0, 6));
      all.Children.Add(Gap(Strip(Ink, 16, 10, past), 0, 0, 0, 3));
    }
    var line = Row(Ringed(card));
    if (card.Look == Look.Done) {
      if (card.Unread) line.Children.Add(Gap(new Border { Background = Hue(card.Session), Padding = new Thickness(7, 1, 7, 1), Child = Text("새 답변", 13, Dark, true) }, 12));
      if (next) line.Children.Add(Gap(Text("다음 답변: " + card.Session, 14, Fore), 18));
    } else {
      var now = Doing(card, 17);
      now.MaxWidth = Wide - 150;
      line.Children.Add(Gap(now, 18));
      line.Children.Add(Gap(Clock(card, 14, Dim), 18));
    }
    if (open) line.Children.Add(Gap(Cross(card), 6, 0, -12));
    var strip = Strip(Ink, 0, 0, line);
    strip.Padding = new Thickness(0, 0, 16, 0);
    strip.MinHeight = 40;
    strip.Cursor = Cursors.Hand;
    strip.MouseLeftButtonUp += delegate { Select(open ? null : card); };
    all.Children.Add(strip);
    return all;
  }

  // 말풍선 하나로 충분한 답이면 그 글, 아니면 null. 180자까지는 전부, 600자까지는 첫 문장만 보이고 more가 참이다.
  // 그림, 표, 코드가 있거나 긴 답이 물음으로 끝나면 전체를 봐야 한다.
  static string Brief(string markdown, out bool more) {
    more = false;
    if (Regex.IsMatch(markdown, @"!\[|<img\b|```|^\s*(\||\$\$|\\\[|:?-+:?\s*\|)|" + Maths.Inline, RegexOptions.Multiline)) return null;
    var text = Regex.Replace(markdown.Replace("\r", ""), @"^\s*(:{3,}.*|-{3,}|#{1,6} +)|\*\*|`", "", RegexOptions.Multiline);
    text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
    text = Regex.Replace(text, @"^\s*[-*•] +", "· ", RegexOptions.Multiline);
    text = Regex.Replace(text, @"\s*\n\s*", "\n").Trim();
    if (text.Length <= 180 && text.Count(c => c == '\n') < 4) return text;
    if (text.Length > 600 || text.Split('\n').Last().Contains("?")) return null;
    var first = Regex.Match(text, @"^[^\n]{1,100}?([.!](?=\s)|(?=\n))");
    more = first.Success;
    return first.Success ? first.Value : null;
  }
  void Advise(Panel all, Card card) {
    var text = card.Follower.Suggest;
    if (text == null) return;
    var strip = Strip(Light, 16, 8, Row(Text("추천", 14, Hue(card.Session)), Gap(Lines(text, 17, Fore, 2), 12)));
    strip.HorizontalAlignment = HorizontalAlignment.Left;
    strip.Cursor = Cursors.Hand;
    strip.MouseLeftButtonUp += (s, e) => { e.Handled = true; Taken(text); };
    all.Children.Add(Gap(strip, 0, 10));
  }
  // 답변을 담는 창. 맨 위에 이름표와 닫기, 맨 아래에 안내가 있고 그 사이를 받은 것으로 채운다.
  // 화면 위의 알약에 가리지 않게 조금 내린다.
  Border Frame(Card card, Panel body, TextBlock more) {
    var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
    var cross = Gap(Cross(card), 12, 0, -12);
    DockPanel.SetDock(cross, Dock.Right);
    head.Children.Add(cross);
    var line = Row(Gap(Ringed(card), -20), Clock(card, 15, Dim)); // 이름이 본문과 세로로 맞게
    if (card.Look == Look.Work) {
      var now = Gap(Doing(card, 15), 14);
      now.MaxWidth = 260;
      line.Children.Add(now);
    }
    head.Children.Add(line);
    body.Children.Insert(0, head);
    Advise(body, card);
    var foot = new DockPanel();
    DockPanel.SetDock(more, Dock.Right);
    foot.Children.Add(Gap(more, 20));
    foot.Children.Add(Text(Hint(card), 14, Dim));
    body.Children.Add(new Border { BorderBrush = Light, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(0, 9, 0, 0), Child = foot });
    return new Border { Background = Plate, BorderBrush = Light, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(22), Padding = new Thickness(20, 14, 20, 13), Child = body,
      Tag = new Vector(1, 15), Margin = new Thickness(0, 22, 0, 6), MinWidth = 340, HorizontalAlignment = HorizontalAlignment.Left };
  }
  // 짧은 답
  UIElement Note(Card card, string text, bool more) {
    var body = new StackPanel();
    var words = Lines(text, 20, Fore, 8);
    words.FontWeight = FontWeights.SemiBold;
    body.Children.Add(words);
    var all = Frame(card, body, Text(more ? "▾ 누르거나 ↓ 키로 전체 보기" : "", 14, Hue(card.Session)));
    if (more) {
      all.Cursor = Cursors.Hand;
      all.MouseLeftButtonUp += delegate { Whole(); };
    }
    return all;
  }
  // 줄여서 보여 주던 답을 전부 펼친다
  public void Whole() {
    if (selected == null || !selected.Answered) return;
    selected.Full = true;
    Render();
  }

  string Hint(Card card) { return card == peek ? "누르면 펼쳐 두기" : "타자를 치면 이어 쓰기  ·  Enter " + (Next(card) == null ? "닫기" : "다음 답변") + (card.Follower.Suggest == null ? "" : "  ·  꾹 누르면 추천 쓰기"); }
  // 답변. 결론이 먼저 크게, 내가 한 말은 끝에 조용히.
  UIElement Article(Card card) {
    var all = new StackPanel { Width = Wide + 20 };
    var report = card == peek && card.Look == Look.Work;
    var text = report ? Words(card) : card.Follower.Answer;
    if (article == null || articleOf != card || articleText != text) {
      var latest = report && (articleOf != card || article == null || article.VerticalOffset >= article.ScrollableHeight - 1); // 올려서 앞의 말을 읽는 중이 아니면 맨 끝의 새 말을 보여 준다
      var before = report && !latest ? article.VerticalOffset : 0;
      var body = new StackPanel { Background = Touch };
      Fill(body, text, Hue(card.Session), !report);
      body.Children.Add(Gap(new Border { BorderBrush = Gray, BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(14, 0, 0, 0), Child = Lines(card.Follower.Text, 15, Dim, 5) }, 0, 20));
      article = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false };
      if (latest) article.ScrollToEnd(); else article.ScrollToVerticalOffset(before);
      articleOf = card; articleText = text;
    } else ((Panel)article.Parent).Children.Remove(article);
    article.MaxHeight = card == peek ? Math.Max(160, Math.Min(Height * 0.6, Height - rest.Top - 260)) : Height * 0.6;
    all.Children.Add(article);
    var more = Text("▾ 마우스 휠로 더 보기", 14, Hue(card.Session));
    live.Add(() => more.Visibility = article != null && article.VerticalOffset < article.ScrollableHeight - 1 ? Visibility.Visible : Visibility.Hidden);
    return Frame(card, all, more);
  }

  // 이 PC에 있는 그림. 누르면 원본이 열린다. 없거나 읽을 수 없으면 null.
  static UIElement Picture(string path, string width) {
    path = Uri.UnescapeDataString(Regex.Replace(path, "^file:/+", ""));
    if (!Path.IsPathRooted(path) || !File.Exists(path)) return null;
    try {
      var source = new BitmapImage();
      source.BeginInit();
      source.CacheOption = BitmapCacheOption.OnLoad; // 파일을 붙잡고 있지 않게
      source.CreateOptions = BitmapCreateOptions.IgnoreImageCache; // 같은 이름으로 다시 만든 그림
      source.DecodePixelWidth = (int)Wide * 2;
      source.UriSource = new Uri(path);
      source.EndInit();
      var image = new Image { Source = source, MaxWidth = width == "" ? Wide : Math.Min(Wide, int.Parse(width)), MaxHeight = 420, HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand };
      image.MouseLeftButtonUp += delegate { System.Diagnostics.Process.Start(path); };
      return Gap(image, 0, 8, 0, 8);
    }
    catch (NotSupportedException) { return null; }
    catch (IOException) { return null; }
    catch (UnauthorizedAccessException) { return null; }
  }

  // 글 한 토막. 굵게, 코드, 수식을 살린다.
  static void Write(InlineCollection to, string text, Brush hue, double size, bool bold = false) {
    var parts = Regex.Split(text, @"(\*\*.+?\*\*|`[^`]+`|" + Maths.Inline + ")");
    for (var i = 0; i < parts.Length; i++) {
      var part = parts[i];
      if (part == "") continue;
      if (i % 2 == 0) { to.Add(new Run(part.Replace("\\$", "$")) { FontWeight = bold ? FontWeights.Bold : FontWeights.Normal }); continue; }
      if (part[0] == '*') { Write(to, part.Substring(2, part.Length - 4), hue, size, true); continue; }
      var side = part[0] == '`' || part[0] == '$' && part[1] != '$' ? 1 : 2;
      var inside = part.Substring(side, part.Length - side * 2);
      var formula = part[0] == '`' ? null : Maths.Draw(inside, size * 1.1, Fore, Wide - 60, false);
      if (formula != null) to.Add(new InlineUIContainer(formula) { BaselineAlignment = BaselineAlignment.Baseline });
      else to.Add(new Run(inside) { FontFamily = new FontFamily("Consolas, Malgun Gothic"), Foreground = hue });
    }
  }
  // 줄에서 그림을 떼어 낸다
  static List<UIElement> Pictures(ref string line) {
    var pictures = new List<UIElement>();
    line = Regex.Replace(line, @"<img\b[^>]*>", tag => {
      Func<string, string> get = name => Regex.Match(tag.Value, @"\b" + name + @"=""([^""]*)""").Groups[1].Value;
      var size = Regex.Match(get("width"), @"^\d{1,4}$").Value;
      return "![" + get("alt") + "|" + size + "](" + get("src") + ")";
    });
    line = Regex.Replace(line, @"!\[([^\]|]*)\|?(\d*)[^\]]*\]\(<?([^)>]*)>?\)", found => {
      var picture = Picture(found.Groups[3].Value, found.Groups[2].Value);
      if (picture == null) return "[그림을 열 수 없음: " + found.Groups[1].Value + "]";
      pictures.Add(picture);
      return "";
    });
    line = Regex.Replace(line, @"(?<!\!)\[([^\]]+)\]\([^)]*\)", "$1");
    return pictures;
  }

  const string Ruler = @"^\s*\|?\s*:?-+:?\s*(\|\s*:?-+:?\s*)*\|?\s*$"; // 표의 제목 줄 밑에 오는 구분선
  static string[] Cells(string line) {
    return Regex.Split(Regex.Replace(line.Trim(), @"^\||(?<!\\)\|$", ""), @"(?<!\\)\|").Select(c => c.Trim().Replace("\\|", "|")).ToArray();
  }
  // 표. 둘째 줄은 구분선이고 줄맞춤이 적혀 있다. 폭이 넘치면 좁은 칸은 그대로 두고 넓은 칸에서만 줄을 바꾼다.
  static UIElement Table(List<string> lines, Brush hue) {
    var sides = Cells(lines[1]).Select(c => !c.EndsWith(":") ? TextAlignment.Left : c.StartsWith(":") ? TextAlignment.Center : TextAlignment.Right).ToArray();
    var titles = Cells(lines[0]);
    var grid = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
    var widths = new double[titles.Length];
    lines.RemoveAt(1);
    for (var y = 0; y < lines.Count; y++) {
      grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
      var cells = Cells(lines[y]);
      for (var x = 0; x < widths.Length; x++) {
        var text = x < cells.Length ? Regex.Replace(cells[x], @"<br\s*/?>", "\n") : "";
        var stack = new StackPanel();
        var pictures = Pictures(ref text);
        var block = Text("", 16, y == 0 ? hue : Fore);
        block.TextWrapping = TextWrapping.Wrap; block.LineHeight = 24;
        block.TextAlignment = x < sides.Length ? sides[x] : TextAlignment.Left;
        Write(block.Inlines, text, hue, 16, y == 0);
        if (text != "" || pictures.Count == 0) stack.Children.Add(block);
        foreach (var picture in pictures) stack.Children.Add(picture);
        var cell = new Border { Child = stack, Padding = new Thickness(x == 0 ? 0 : 12, 7, 12, 7), BorderBrush = Light, BorderThickness = new Thickness(0, 0, 0, y == 0 ? 2 : y < lines.Count - 1 ? 1 : 0) };
        cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        widths[x] = Math.Max(widths[x], Math.Ceiling(cell.DesiredSize.Width) + 1);
        Grid.SetRow(cell, y); Grid.SetColumn(cell, x);
        grid.Children.Add(cell);
      }
    }
    var left = Wide;
    var waiting = widths.Length;
    foreach (var x in Enumerable.Range(0, widths.Length).OrderBy(i => widths[i]).ToArray()) { widths[x] = Math.Min(widths[x], left / waiting--); left -= widths[x]; }
    foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
    return Gap(grid, 0, 6, 0, 6);
  }

  // ponytail: 제목, 굵게, 코드, 목록, 표, 수식만 그린다. 인용이나 번호 목록까지 꾸미려면 WebView2로 바꾼다.
  static void Fill(Panel body, string markdown, Brush hue, bool headline) {
    markdown = markdown.Replace("\r", "").Trim();
    // 첫 줄이 짧거나 굵은 글씨로 시작하면 그것이 결론이다.
    var first = Regex.Match(markdown, @"^(?:#{1,6} +(?<h>[^\n]+)|\*\*(?<h>[^*\n]+)\*\*|(?<h>[^\n|`:\-$\\][^\n|`]*))(?=\s|$)");
    var head = Regex.Replace(first.Groups["h"].Value, @"\*\*|`", "").Trim();
    if (headline && first.Success && head.Length <= 60) {
      var big = Text("", head.Length <= 22 ? 38 : 27, Fore, true);
      Write(big.Inlines, head, hue, big.FontSize, true);
      big.TextWrapping = TextWrapping.Wrap;
      body.Children.Add(Gap(big, 0, 0, 0, 10));
      markdown = markdown.Substring(first.Length).Trim();
    }
    var code = false;
    var lines = Regex.Replace(markdown, @"^\s*```math\s*\n(.+?)\n\s*```", "$$$$\n$1\n$$$$", RegexOptions.Multiline | RegexOptions.Singleline).Split('\n');
    for (var at = 0; at < lines.Length; at++) {
      var line = lines[at].TrimEnd();
      if (line.TrimStart().StartsWith("```")) { code = !code; continue; }
      if (!code && Regex.IsMatch(line, @"^\s*(\$\$|\\\[)")) { // 따로 떨어진 수식. 여러 줄일 수 있다
        var found = Regex.Match(string.Join("\n", lines.Skip(at)), @"^\s*(?:\$\$(?<m>.+?)\$\$|\\\[(?<m>.+?)\\\])[ \t.,]*(?=\n|$)", RegexOptions.Singleline);
        var formula = found.Success ? Maths.Draw(found.Groups["m"].Value, 22, Fore, Wide, true) : null;
        if (formula != null) { body.Children.Add(Gap(formula, 0, 10, 0, 10)); at += found.Value.Count(c => c == '\n'); continue; }
      }
      if (!code && line.Contains("|") && at + 1 < lines.Length && lines[at + 1].Contains("|") && Regex.IsMatch(lines[at + 1], Ruler)) {
        var end = at + 2;
        while (end < lines.Length && lines[end].Contains("|")) end++;
        body.Children.Add(Table(lines.Skip(at).Take(end - at).ToList(), hue));
        at = end - 1;
        continue;
      }
      if (line == "") { body.Children.Add(new Border { Height = 10 }); continue; }
      if (!code && Regex.IsMatch(line, @"^\s*(:{3,}.*|\|[\s:|-]+\||-{3,}|─+)\s*$")) continue; // 상자 표시, 표의 구분선, 가로줄
      var block = Text("", 18, Fore);
      block.TextWrapping = TextWrapping.Wrap; block.LineHeight = 29;
      if (code) { block.Text = line; block.FontFamily = new FontFamily("Consolas, Malgun Gothic"); block.FontSize = 15; block.LineHeight = 22; body.Children.Add(block); continue; }
      if (line.TrimStart().StartsWith("|")) line = line.Trim().Trim('|').Replace("|", "  |  ");
      var pictures = Pictures(ref line);
      if (pictures.Count > 0 && line.Trim(' ', '|', '-', '*') == "") { foreach (var picture in pictures) body.Children.Add(picture); continue; }
      var heading = Regex.Match(line, @"^#{1,6} +");
      if (heading.Success) line = "**" + line.Substring(heading.Length).Replace("**", "") + "**";
      var item = Regex.Match(line, @"^(\s*)[-*•] +");
      if (item.Success) line = line.Substring(item.Length);
      Write(block.Inlines, line, hue, 18);
      if (!item.Success) { body.Children.Add(block); foreach (var picture in pictures) body.Children.Add(picture); continue; }
      var row = new DockPanel { Margin = new Thickness(item.Groups[1].Length * 6, 2, 0, 2) };
      row.Children.Add(new Border { Width = 13, Height = 2, Background = hue, Margin = new Thickness(0, 14, 12, 0), VerticalAlignment = VerticalAlignment.Top });
      row.Children.Add(block);
      body.Children.Add(row);
      foreach (var picture in pictures) body.Children.Add(picture);
    }
  }
}

// LaTeX 수식. 그리는 일은 lib의 WpfMath가 하고, 두 dll은 exe 안에 넣어 두었다가 수식이 처음 나올 때 읽는다.
static class Maths {
  // 글 사이의 수식. $5와 $10 같은 돈은 수식이 아니다.
  public const string Inline = @"\$\$.+?\$\$|\\\[.+?\\\]|\\\(.+?\\\)|(?<![\\$A-Za-z0-9])\$(?=[^\s$])[^$\n]*?(?<=[^\s\\])\$(?![A-Za-z0-9$])";
  static Maths() {
    AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
      using (var file = typeof(Maths).Assembly.GetManifestResourceStream(new System.Reflection.AssemblyName(e.Name).Name + ".dll")) {
        if (file == null) return null;
        var all = new MemoryStream();
        file.CopyTo(all);
        return System.Reflection.Assembly.Load(all.ToArray());
      }
    };
  }
  // WpfMath가 모르는 명령을 아는 것으로 바꾼다. 굵은 글자와 칠판 글자는 글꼴이 없어서 곧은 글자로 나온다.
  static readonly string[] Known = {
    @"\\[dt]frac(?![a-zA-Z])", @"\frac",
    @"\\begin\{(aligned|align\*|gathered|gather\*?|split)\}", @"\begin{align}", @"\\end\{(aligned|align\*|gathered|gather\*?|split)\}", @"\end{align}",
    @"\\(begin|end)\{equation\*?\}|\\(displaystyle|textstyle|limits|nonumber|notag|boldsymbol|bm|boxed|[bB]igg?[lrm]?)(?![a-zA-Z])", "",
    @"\\begin\{cases\}(.*?)\\end\{cases\}", @"\cases{$1}",
    @"\\begin\{bmatrix\}(.*?)\\end\{bmatrix\}", @"\left[\matrix{$1}\right]", @"\\begin\{vmatrix\}(.*?)\\end\{vmatrix\}", @"\left|\matrix{$1}\right|",
    @"\\begin\{matrix\}(.*?)\\end\{matrix\}", @"\matrix{$1}",
    @"\\(mathbf|mathbb|mathsf|operatorname\*?)(?![a-zA-Z])", @"\mathrm", @"\\text(bf|it|rm)(?![a-zA-Z])", @"\text", @"\\textcolor(?![a-zA-Z])", @"\color",
    @"\\[lr]Vert(?![a-zA-Z])", @"\|", @"\\[lr]vert(?![a-zA-Z])", "|", @"\\dots(?![a-zA-Z])", @"\ldots",
    @"\\qquad(?![a-zA-Z])", @"\;\;\;\;\;\;", @"\\quad(?![a-zA-Z])", @"\;\;\;", @"\\implies(?![a-zA-Z])", @"\;\Rightarrow\;", @"\\iff(?![a-zA-Z])", @"\;\Leftrightarrow\;",
    @"\\bmod(?![a-zA-Z])", @"\;\mathrm{mod}\;", @"\\tag\{([^}]*)\}", @"\;\;\;($1)" };
  // 그리지 못하면 null. 부르는 쪽이 수식을 글자 그대로 보여 준다.
  public static FrameworkElement Draw(string tex, double size, Brush color, double most, bool alone) {
    for (var i = 0; i < Known.Length; i += 2) tex = Regex.Replace(tex, Known[i], Known[i + 1], RegexOptions.Singleline);
    if (Regex.IsMatch(tex, @"\\(cases|matrix)")) tex = Regex.Replace(tex, @"(?<!\\)&", @"&\;\;"); // 칸이 붙어 나온다
    try { return Render(tex.Trim(), size, color, most, alone); }
    catch (Exception) { return null; } // 에이전트가 쓴 글이라 무엇이든 올 수 있다
  }
  [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)] // 위에서 dll을 찾는 길을 걸어 둔 뒤에 읽히게
  static FrameworkElement Render(string tex, double size, Brush color, double most, bool alone) {
    var formula = WpfMath.Parsers.WpfTeXFormulaParser.Instance.Parse(tex);
    var kind = WpfMath.Rendering.WpfTeXEnvironment.Create(alone ? XamlMath.TexStyle.Display : XamlMath.TexStyle.Text, size, "Malgun Gothic");
    var shape = WpfMath.Rendering.WpfTeXFormulaExtensions.RenderToGeometry(formula, kind, size);
    // 글줄에 맞출 밑줄 자리는 공개돼 있지 않다. lib의 판이 바뀌면 여기를 본다.
    var box = (XamlMath.Boxes.Box)typeof(XamlMath.TexFormula).GetMethod("CreateBox", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(formula, new object[] { kind });
    var canvas = new Canvas { Width = Math.Max(1, shape.Bounds.Right + 1), Height = Math.Max(1, box.TotalHeight * size), HorizontalAlignment = HorizontalAlignment.Left };
    canvas.Children.Add(new System.Windows.Shapes.Path { Data = shape, Fill = color });
    if (canvas.Width > most) return new Viewbox { Child = canvas, Width = most, HorizontalAlignment = HorizontalAlignment.Left };
    TextBlock.SetBaselineOffset(canvas, box.Height * size);
    return canvas;
  }
}

// 보낼 에이전트를 고르고 타자로 보내는 창. 세션은 옆으로, 같은 세션의 에이전트는 아래로 놓인다. 맨 왼쪽은 새 에이전트. 옮기는 즉시 고른 것이 된다. 쓰다 만 글은 닫아도 남는다.
class Slider : Float {
  public static string NewName { get { return Settings.Ask == "" ? "새 세션" : Settings.Ask; } } // 맨 앞 칸
  public event Action<string> Entered;
  public event Action Skipped; // 아무것도 안 쓰고 Enter
  readonly StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
  readonly WrapPanel tabs = new WrapPanel();
  readonly Border list;
  readonly TextBlock about = Text("", 15, Signal), keys = Text("", 15, Dim);
  bool bare; // 답변에 바로 타자를 쳐서 열었다. 다른 에이전트로 옮기기 전까지 목록을 감춘다
  readonly TextBox box = new TextBox { FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Fore, CaretBrush = Signal, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
    TextWrapping = TextWrapping.Wrap, MinWidth = 420, MaxWidth = 760, MaxLines = 3 };
  readonly TextBlock ghost = new TextBlock { FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Dim, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, MaxWidth = 756, Margin = new Thickness(3, 0, 0, 0), IsHitTestVisible = false };
  List<Agent> items = new List<Agent> { null };
  int at, lit = -1; // lit: 색이 칠해져 있는 칸
  readonly List<Action> live = new List<Action>(); // 이름표마다 상태가 바뀌었는지 본다
  string[] reply; // 떠 있는 답변에 이어 쓰는 중이면 그 에이전트. 다른 것을 고르기 전까지만이고, 평소 고른 곳은 바꾸지 않는다.
  public string[] Target { get { return reply ?? Core.Target(); } }

  public Slider() : base(true) {
    InputMethod.SetPreferredImeState(box, InputMethodState.On);
    InputMethod.SetPreferredImeConversionMode(box, ImeConversionModeValues.Native);
    all.Children.Add(list = Strip(Ink, 0, 0, tabs));
    all.Children.Add(Gap(Strip(Ink, 16, 6, about), 0, 3, 0, 3));
    var input = new Grid();
    input.Children.Add(ghost); input.Children.Add(box);
    all.Children.Add(Strip(Ink, 14, 9, input));
    box.TextChanged += delegate { Advise(); };
    all.Children.Add(Gap(Strip(Ink, 16, 7, keys), 0, 3));
    Content = all;
    Deactivated += delegate { Leave(); }; // 다른 창을 누르면 닫는다
    Board.One.Resized += Below;
    Chase(false, Below);
    var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
    watch.Tick += delegate { foreach (var update in live) update(); };
    IsVisibleChanged += delegate { watch.IsEnabled = IsVisible; };
    all.SizeChanged += delegate { Below(); };
    PreviewKeyDown += (s, e) => { e.Handled = Press(e.Key); };
  }

  // 답변에 이어 쓰는 중이고 아직 아무것도 안 썼으면 추천 문장
  string Suggest { get { return reply == null || box.Text != "" ? null : Board.One.Suggest(reply[1]); } }
  void Advise() {
    var text = Suggest == null ? "" : Suggest + "  (→)";
    if (ghost.Text == text) return;
    ghost.Text = text;
    Glide(ghost, OpacityProperty, 0, 0.7, Smooth);
  }
  // 답변이 길면 화면 아래쪽에 겹쳐 놓는다
  void Below() {
    if (double.IsNaN(Height)) return; // 아직 연 적이 없다. 열 때 다시 잰다.
    Advise();
    double old = all.Margin.Top, top = Math.Min(36 + Board.One.Tall, Math.Max(36, Height - all.ActualHeight - 30));
    all.Margin = new Thickness(Edge, top, Edge, 0);
    if (IsVisible && Math.Abs(top - old) > 0.5) Slide(all, Lag(all) + new Vector(0, old - top));
  }
  public void Open(string[] to, bool typed) {
    reply = to;
    bare = typed && to != null;
    Fit();
    Below();
    Fill(items);
    Take();
    box.Focus();
  }
  public void Shut() { Return(); }
  // 목록에서 그 옆의 에이전트. null은 새 세션. 세션마다 있는 "새 에이전트" 칸은 건너뛴다.
  public bool Has(string session) { return items.Any(a => a != null && a.Id != 0 && a.Session == session); }
  public Agent Beside(string[] target, int step) {
    var index = Math.Max(0, Find(target));
    do index = (index + step + items.Count) % items.Count; while (items[index] != null && items[index].Id == 0);
    return items[index];
  }
  int Find(string[] target) {
    if (target == null) return 0;
    var index = Core.Opens(target) ? -1 : items.FindIndex(a => a != null && a.Id.ToString() == target[0]);
    return index < 0 ? items.FindIndex(a => a != null && a.Session == target[1]) : index;
  }
  public bool Writing { get { return box.Text.Trim() != ""; } }
  public void Draft(string text) {
    if (box.IsKeyboardFocusWithin) { Keyboard.ClearFocus(); box.Focus(); } // 짜 맞추던 한글을 먼저 끝낸다
    box.Text = (box.Text.TrimEnd() + " " + text).Trim();
    box.CaretIndex = box.Text.Length;
  }
  public void Fill(List<Agent> next) {
    items = Core.Recent(next);
    at = Find(Target);
    Draw();
  }
  void Draw() {
    tabs.Children.Clear();
    live.Clear();
    list.Visibility = bare ? Visibility.Collapsed : Visibility.Visible;
    keys.Text = bare ? "Enter 보내기  ·  Tab 다른 에이전트  ·  Esc 닫기" : "Enter 보내기  ·  ← → 세션  ·  ↑ ↓ 같은 세션 안에서  ·  Tab 차례로  ·  PgUp PgDn 떠 있는 것만  ·  Esc 닫기";
    foreach (var column in Enumerable.Range(0, items.Count).GroupBy(Group)) {
      var stack = new StackPanel();
      foreach (var i in column) {
        var name = items[i] == null ? NewName : items[i].Session;
        var opens = items[i] == null || items[i].Id == 0;
        var tab = Hold(Band(name, i == at ? Light : null), opens ? null : new[] { items[i].Id.ToString(), name });
        if (i != at && opens) ((TextBlock)tab.Child).Foreground = Fore;
        if (items[i] != null && opens) ((TextBlock)tab.Child).Text = "+ 새 에이전트";
        if (!opens) Board.One.Ringed(tab, items[i], Hue(name), live);
        if (IsVisible && lit != at && (i == at || i == lit)) { tab.Background = i == at ? Touch : Light; Tint(tab, i == at ? Light : Touch); }
        if (i != at) Feel(tab);
        tab.Cursor = Cursors.Hand;
        tab.MouseLeftButtonUp += delegate { Pick(i); };
        stack.Children.Add(tab);
      }
      tabs.Children.Add(stack);
    }
    lit = at;
    about.Foreground = box.CaretBrush = Hue(at < 0 || items[at] == null ? "" : items[at].Session);
    Say(about, bare ? reply[1] + "에게 이어 쓰기" : at < 0 ? "← → 로 고르세요" : at == 0 && Settings.Ask != "" ? "여기에 질문합니다" + (items[0] == null ? "" : "  ·  " + items[0].Title) : items[at] == null ? (Settings.Direct ? "" : Core.Home + " 세션에 ") + "새 에이전트를 엽니다" : items[at].Title);
  }
  public void Pick(Agent agent) { Pick(items.IndexOf(agent)); }
  void Pick(int index) {
    at = index;
    reply = null;
    bare = false;
    Advise();
    Core.Choose(items[at]);
    Draw();
  }
  string Group(int index) { return items[index] == null ? "" : items[index].Group; }
  // 옆 세션의 첫 에이전트
  void Side(int step) {
    var groups = Enumerable.Range(0, items.Count).Select(Group).Distinct().ToList();
    var now = at < 0 ? (step > 0 ? -1 : groups.Count) : groups.IndexOf(Group(at));
    var next = groups[(now + step + groups.Count) % groups.Count];
    Pick(Enumerable.Range(0, items.Count).First(i => Group(i) == next));
  }
  // 같은 세션의 위아래 에이전트
  void Down(int step) {
    if (at < 0) return;
    var column = Enumerable.Range(0, items.Count).Where(i => Group(i) == Group(at)).ToList();
    Pick(column[(column.IndexOf(at) + step + column.Count) % column.Count]);
  }
  // 화면에 떠 있는 세션 가운데 그 방향의 다음 것
  void Jump(int step) {
    for (var i = 1; i <= items.Count; i++) {
      var next = (Math.Max(at, step > 0 ? -1 : 0) + step * i + items.Count) % items.Count;
      if (items[next] != null && Board.One.Active(items[next].Session)) { Pick(next); return; }
    }
  }
  bool Press(Key key) {
    if (key == Key.PageUp || key == Key.PageDown) { Jump(key == Key.PageDown ? 1 : -1); return true; }
    var step = Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1;
    if ((key == Key.Tab && step > 0 || key == Key.Right) && Suggest != null) Draft(Suggest);
    else if (box.Text == "" && (key == Key.Left || key == Key.Right)) Side(key == Key.Right ? 1 : -1);
    else if (box.Text == "" && (key == Key.Up || key == Key.Down)) Down(key == Key.Down ? 1 : -1);
    else if (key == Key.Tab) Pick(at < 0 ? (step > 0 ? 0 : items.Count - 1) : (at + step + items.Count) % items.Count);
    else if (key == Key.Escape) Shut();
    else if (key == Key.Enter) {
      var text = box.Text.Trim();
      box.Clear();
      if (text == "") { Skipped(); return true; }
      Shut();
      Entered(text);
    }
    else return false;
    return true;
  }
}
