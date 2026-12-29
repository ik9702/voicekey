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
  protected static readonly Brush Ink = new SolidColorBrush(Color.FromArgb(0xF7, 0x11, 0x15, 0x1A));
  protected static readonly LinearGradientBrush Veil = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
  public static int Solid { get { return int.Parse(Settings.Get("solid", "100")); } }
  protected static void Thin(int percent) { Ink.Opacity = Veil.Opacity = percent / 100.0; }
  protected static readonly Brush Signal = Paint(255, 0xFF, 0xDA, 0x54), Fore = Paint(255, 0xFC, 0xFB, 0xF7),
    Dim = Paint(255, 0xC7, 0xCD, 0xD2), Dark = Paint(255, 0x14, 0x17, 0x1A), Gray = Paint(255, 0x67, 0x76, 0x81), Touch = Paint(1, 0, 0, 0);
  protected const double Edge = 48, Wide = 660; // 왼쪽 여백, 글이 차지하는 최대 폭
  readonly bool active;

  protected Float(bool active) {
    this.active = active;
    WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
    ShowInTaskbar = false; ShowActivated = active; Topmost = true; UseLayoutRounding = true;
    WindowStartupLocation = WindowStartupLocation.Manual;
    FontFamily = new FontFamily("Segoe UI, Malgun Gothic");
    PreviewMouseLeftButtonDown += delegate { visited = false; };
    PreviewMouseLeftButtonUp += (s, e) => { if (pressing != null) pressing.Stop(); if (visited) { visited = false; e.Handled = true; } }; // 꾹 누른 것은 누르기로 치지 않는다
  }
  static DispatcherTimer pressing;
  static bool visited;
  // 이름표를 꾹 누르면 Tern에서 그 에이전트를 연다. 카드는 누르는 사이에도 새로 그려져서, 요소가 아니라 창에서 떼는 것을 본다.
  protected static Border Hold(Border band, string[] target) {
    if (Settings.Direct || target == null) return band;
    band.MouseLeftButtonDown += delegate {
      var from = Forms.Cursor.Position;
      if (pressing != null) pressing.Stop();
      pressing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
      pressing.Tick += async delegate {
        pressing.Stop();
        var now = Forms.Cursor.Position;
        if (Math.Abs(now.X - from.X) + Math.Abs(now.Y - from.Y) > 12) return;
        visited = true;
        Exception failed = null;
        try { await Core.Visit(target); } catch (Exception error) { failed = error; }
        if (failed != null) new Card(Look.Error, "", failed.Message, "", 6000);
      };
      pressing.Start();
    };
    return band;
  }
  static Brush Paint(byte a, byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush; }

  [DllImport("user32.dll")] protected static extern int GetWindowLong(IntPtr window, int index);
  [DllImport("user32.dll")] protected static extern int SetWindowLong(IntPtr window, int index, int value);
  protected override void OnSourceInitialized(EventArgs e) {
    base.OnSourceInitialized(e);
    var handle = new WindowInteropHelper(this).Handle;
    SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x80 | (active ? 0 : 0x08000000)); // TOOLWINDOW, NOACTIVATE
  }
  // 마우스가 있는 화면으로 옮긴다.
  protected void Fit(bool whole = false) {
    var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
    var area = whole ? screen.Bounds : screen.WorkingArea;
    var scale = SystemParameters.PrimaryScreenWidth / Forms.Screen.PrimaryScreen.Bounds.Width;
    Left = area.Left * scale; Top = area.Top * scale; Width = area.Width * scale; Height = area.Height * scale;
  }
  // 떠 있는 동안 마우스가 다른 화면으로 가면 따라간다. 끌거나 글을 고르는 중에는 기다린다.
  protected void Chase(bool whole, Action moved) {
    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
    timer.Tick += delegate {
      if (Mouse.Captured != null) return;
      double left = Left, top = Top;
      Fit(whole);
      if (left != Left || top != Top) moved();
    };
    IsVisibleChanged += delegate { timer.IsEnabled = IsVisible; };
  }

  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, IntPtr process);
  [DllImport("user32.dll")] static extern bool AttachThreadInput(int from, int to, bool attach);
  [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
  IntPtr before; // 닫으면 돌아갈 창
  // 띄우고 키보드를 가져온다. Windows는 뒤에 있는 프로그램이 앞으로 나오는 것을 막지만, 앞 창의 입력에 잠깐 붙으면 허용된다.
  protected void Take() {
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
    var front = GetForegroundWindow() == new WindowInteropHelper(this).Handle;
    Hide();
    if (front) SetForegroundWindow(before);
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
    return new Border { Background = back, Padding = new Thickness(side, up, side, up), Child = child, HorizontalAlignment = HorizontalAlignment.Left };
  }
  // 세션마다 다른 색이고, 같은 세션의 에이전트는 같은 색. 처음 본 세션이 노랑이고, 다음부터는 가장 적게 쓴 색을 받는다. 다시 켜도 같은 색이게 한 줄에 "색 번호<탭>에이전트 이름"으로 남긴다.
  static readonly Brush[] Hues = { Signal, Paint(255, 0x7C, 0xC4, 0xFF), Paint(255, 0xFF, 0x9E, 0x80), Paint(255, 0x7F, 0xE3, 0xB0),
    Paint(255, 0xC9, 0xA9, 0xFF), Paint(255, 0xFF, 0x9B, 0xD0), Paint(255, 0x6F, 0xE3, 0xE1), Paint(255, 0xC8, 0xE8, 0x6B) };
  static readonly string Colors = Path.Combine(Forms.Application.StartupPath, "colors.txt");
  static readonly Dictionary<string, int> hues = (File.Exists(Colors) ? File.ReadAllLines(Colors) : new string[0]).Select(l => l.Split('\t')).ToDictionary(p => p[1], p => int.Parse(p[0]));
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
  // 이름표. 어디서나 같은 크기다. 양옆 여백은 고리가 들어갈 만큼이라 고리가 생겨도 폭이 그대로다.
  protected static Border Band(string name, bool plain = false) {
    var band = Strip(plain ? Touch : Hue(name), 28, 0, Text(name, 20, plain ? Hue(name) : Dark, true));
    band.Height = 40;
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
    timer.Tick += delegate { Tick(); };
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
    if (IsVisible) Hide();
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
    Show();
  }
}

// 말 한 번에 하나인 카드들을 쌓아 보여 준다. 고른 카드만 펼치고, 나머지는 지금 하는 일 한 줄만 남긴다.
class Board : Float {
  static Board one;
  public static Board One { get { return one ?? (one = new Board()); } }

  readonly List<Card> cards = new List<Card>();
  readonly StackPanel stack = new StackPanel(), column = new StackPanel { Margin = new Thickness(Edge, 26, 0, 70) }; // column: 카드들과 그 아래 옮기기 버튼
  readonly TranslateTransform shift = new TranslateTransform(); // 잠시 옮겨 둔 만큼
  Vector moved;
  bool hidden; // 숨기기를 눌러 버튼만 남았다. 보이기나 단축키를 누르거나 직접 시킨 일이 생기면 다시 보인다.
  Border grip, hide, reset;
  readonly Border shade = new Border { HorizontalAlignment = HorizontalAlignment.Left, Width = Edge + Wide + 260, Visibility = Visibility.Collapsed };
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
    // 답을 펼쳤을 때 글자 뒤에 깔리는 그늘. 흰 화면 위에서도 읽혀야 한다.
    Veil.GradientStops.Add(new GradientStop(Color.FromArgb(0xF2, 0x0D, 0x15, 0x1E), 0));
    Veil.GradientStops.Add(new GradientStop(Color.FromArgb(0xEA, 0x0D, 0x15, 0x1E), 0.72));
    Veil.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0x0D, 0x15, 0x1E), 1));
    shade.Background = Veil;
    Thin(Solid);
    var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 60), MappingMode = BrushMappingMode.Absolute };
    fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
    fade.GradientStops.Add(new GradientStop(Colors.Black, 1));
    shade.OpacityMask = fade;
    shade.RenderTransformOrigin = new Point(0.5, 0.5);
    shade.RenderTransform = new ScaleTransform(1, -1); // 아래쪽 끝이 흐려지게 뒤집는다
    var root = new Grid { VerticalAlignment = VerticalAlignment.Top };
    root.Children.Add(shade);
    column.Children.Add(stack);
    column.Children.Add(Handle());
    root.Children.Add(column);
    root.RenderTransform = shift;
    Content = root;
    timer.Tick += delegate { Tick(); };
    Chase(false, () => {
      if (peek != null) { peek = null; Render(); UpdateLayout(); }
      Shift(moved); Render();
    });
    column.SizeChanged += delegate { if (Resized != null) Resized(); };
  }
  public void Reveal() {
    if (!hidden) return;
    hidden = false;
    foreach (var card in cards) card.Since = DateTime.UtcNow; // 숨긴 사이에 접힌 답도 펼쳐서 보여 준다
    Fit();
    Render();
  }
  // 뒤의 버튼을 가릴 때 쓰는 작은 버튼들. 화살표는 끌면 끈 만큼, 그냥 누르면 조금 아래로 옮겨 가고, 옮긴 동안에만 "제자리"가 보인다.
  StackPanel Handle() {
    grip = Gap(Strip(Ink, 9, 3, Text("↕", 13, Dim)), 0, 0, 4);
    hide = Strip(Ink, 9, 3, Text("숨기기", 13, Fore));
    hide.Cursor = Cursors.Hand;
    hide.MouseLeftButtonUp += delegate { if (hidden) { Reveal(); return; } hidden = true; peek = null; Render(); };
    reset = Gap(Strip(Ink, 9, 3, Text("↺ 제자리", 13, Fore)), 4);
    reset.Visibility = Visibility.Collapsed;
    grip.Cursor = Cursors.SizeAll; reset.Cursor = Cursors.Hand;
    Point from = new Point(); Vector start = new Vector(); var dragged = false;
    grip.MouseLeftButtonDown += (s, e) => { from = e.GetPosition(this); start = moved; dragged = false; grip.CaptureMouse(); };
    grip.MouseMove += (s, e) => {
      if (!grip.IsMouseCaptured) return;
      var by = e.GetPosition(this) - from;
      if (dragged = dragged || by.Length > 5) Shift(start + by);
    };
    grip.MouseLeftButtonUp += delegate { if (!grip.IsMouseCaptured) return; grip.ReleaseMouseCapture(); if (!dragged) Shift(moved + new Vector(0, 120)); };
    reset.MouseLeftButtonUp += delegate { Shift(new Vector()); };
    return Gap(Row(grip, hide, reset), 0, 6);
  }
  void Shift(Vector to) {
    moved = new Vector(Math.Max(-Edge, Math.Min(to.X, Width - Edge - 200)), Math.Max(-26, Math.Min(to.Y, Height - 60 - column.ActualHeight)));
    if (moved.Y < 0 && to.Y >= 0) moved.Y = 0; // 카드가 화면보다 길다
    reset.Visibility = moved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    shift.X = moved.X; shift.Y = moved.Y;
    if (Resized != null) Resized();
  }
  // 선택 창이 이 아래에 놓일 수 있게 알려 주는 높이
  public double Tall { get { return !IsVisible || shift.Y > Height / 2 ? 0 : Math.Max(0, shift.Y) + column.ActualHeight + 10; } }
  public event Action Resized;
  public bool Working { get { return cards.Any(c => c.Follower != null && c.Look == Look.Work); } }
  // 지금 펼쳐져 있는 답변을 쓴 에이전트. 없으면 null. 다시 켜서 ID를 모르면 이름으로 보낸다.
  public string[] Reading {
    get { return !hidden && selected != null && selected.Answered && !Folded(selected) ? selected.Target ?? new[] { "", selected.Session } : null; }
  }
  public event Action<string> Taken; // 추천 문장을 눌렀다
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
    Follower follower = null, had = null, muted = null; // had: 떠 있던 카드의 것, muted: 일하는 도중에 닫은 것
    for (var i = 0; i < 60 || busy(); i++, await Task.Delay(500)) { // 새로 한 말은 상태가 바뀐 뒤에 적히기도 한다
      var mine = cards.FirstOrDefault(c => c.Session == agent.Session);
      if (mine != null && mine.Follower == null) continue; // 그 에이전트에게 말하는 중
      if (mine != null) {
        had = mine.Follower; muted = null;
        if (had.Working) continue;
      } else if (had != null) { // 닫았다. 그때까지의 답은 다시 띄우지 않는다
        muted = had.Working ? had : null;
        had = follower = null;
        since = DateTime.UtcNow;
      }
      if (muted != null) { // 닫은 일이 끝날 때까지는 띄우지 않는다
        await Task.Run((Action)muted.Poll);
        if (muted.Working && !muted.Ended) continue;
        muted = null;
        since = DateTime.UtcNow;
      }
      if (follower == null || follower.Ended) follower = await Task.Run(() => Follower.Join(agent.Session, file));
      else await Task.Run((Action)follower.Poll);
      if (follower == null || follower.Ended || !follower.Working && follower.Finished < since) continue; // 아직 지난번 일이다
      mine = cards.FirstOrDefault(c => c.Session == agent.Session); // 읽는 사이에 바뀌었을 수 있다
      if (mine != null && (mine.Follower == null || !mine.Follower.Ended && (mine.Follower.Working || follower.Sent < mine.Follower.Finished))) continue;
      if (follower.Working) follower.Answer = null; // 지켜보는 사이에 다시 시작했으면 앞의 답은 새 소식이 아니다
      new Card(Look.Work, agent.Session, "", "", 0, true) { Target = new[] { agent.Id.ToString(), agent.Session } }.Follow(follower);
      had = follower;
      follower = null;
    }
  }
  public void Add(Card card, bool aside) {
    if (cards.Count == 0) Fit();
    cards.Add(card);
    if (!aside) Reveal();
    if (aside && selected != null) { Render(); return; }
    if (selected == null || selected.Follower != null) back = selected;
    Select(card);
    timer.Start();
  }
  public void Remove(Card card) {
    cards.Remove(card);
    if (card.Follower != null) Save();
    if (selected == card) Select(cards.FirstOrDefault(c => c.Unread) ?? (cards.Contains(back) ? back : null));
    else Render();
  }
  public void Changed(Card card) { Render(); }
  // 같은 세션에 다시 말하면 앞의 카드를 대신한다.
  public void Followed(Card card) {
    foreach (var old in cards.Where(c => c != card && c.Follower != null && c.Session == card.Session).ToArray()) old.Close();
    Save();
    var unread = cards.FirstOrDefault(c => c.Unread);
    if (unread != null && (selected == null || selected == card)) Select(unread);
  }
  // 답을 읽거나 말하는 중이면 끼어들지 않고 표시만 한다.
  public void Arrived(Card card) {
    if (card == selected) return;
    if (peek == null && (selected == null || selected.Follower != null && !selected.Answered)) Select(card);
    else { card.Unread = card != peek; Render(); }
  }
  Card Next(Card but) { return cards.FirstOrDefault(c => c != but && c.Unread) ?? cards.FirstOrDefault(c => c != but && c.Answered); }
  // 보던 답을 닫고 다음 답을 연다. 접힌 답이면 먼저 펼친다. 답이 하나도 없으면 false.
  public bool NextAnswer() {
    if (selected != null && selected.Answered && Folded(selected)) { selected.Since = DateTime.UtcNow; Render(); return true; } // 접혀서 못 봤을 수 있으니 먼저 펼친다
    var closing = selected != null && selected.Answered ? selected : null;
    var next = Next(closing);
    if (closing != null) closing.Close();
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
      if (DateTime.UtcNow - sent < TimeSpan.FromHours(3)) new Card(Look.Work, part[0], "", "", 0).Follow(new Follower(part[0], part[2], sent));
    }
  }

  void Select(Card card) {
    selected = card;
    if (card != null) { card.Unread = false; card.Told = DateTime.UtcNow; }
    Render();
  }
  void Tick() {
    foreach (var card in cards.ToArray()) if (card.Expired) card.Close();
    if (ticks++ % 12 == 0) foreach (var card in cards.ToArray()) card.Poll();
    foreach (var update in live.ToArray()) update();
    if (cards.Any(c => c.Stale != c.Drawn || c.Telling != c.Said)) Render();
    if (!IsVisible) return;
    var cursor = Forms.Cursor.Position;
    var at = PointFromScreen(new Point(cursor.X, cursor.Y));
    // IsMouseOver는 카드가 가만히 있는 마우스 밑으로 왔을 때를 놓친다
    Hover(WindowFromPoint(cursor) == new WindowInteropHelper(this).Handle ? drawn.Where(d => Area(d.Value).Contains(at)).Select(d => d.Key).FirstOrDefault() : null, at);
  }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
  // 답이나 진행 상황이 줄어 있는 카드에 마우스를 올리면 전체를 펼치고, 치우면 되돌린다. 긴 답을 펼쳐 읽는 중에는 다른 카드를 펼치지 않는다.
  void Hover(Card over, Point at) {
    if (Mouse.Captured != null) return;
    if (peek != null && (rest.Contains(at) || Area(drawn[peek]).Contains(at))) over = peek;
    else if (over != null && (peek == null && shade.Visibility == Visibility.Visible || !Shortened(over))) over = null;
    if (over != aim) { aim = over; aimed = DateTime.UtcNow; }
    if (aim == peek || (DateTime.UtcNow - aimed).TotalMilliseconds < DwellMs) return;
    if (aim != null) {
      var item = (FrameworkElement)drawn[aim];
      rest = Area(item);
      pin = item.Margin.Top + (item.Tag != null ? 0 : item.ActualHeight - 40); // 이름표(높이 40)는 맨 위나 맨 아래 줄에 있다
      aim.Unread = false;
    }
    peek = aim;
    Render();
  }
  double pin; // 펼치기 전 이름표의 높이. 펼쳐도 이름표가 움직이지 않게 그 자리에 맞춘다.
  Rect Area(UIElement item) { return item.TransformToAncestor(this).TransformBounds(new Rect(item.RenderSize)); }
  bool Shortened(Card card) {
    if (Words(card) == null) return false;
    if (card.Look == Look.Work || card != selected || Folded(card)) return true;
    bool more;
    Brief(card.Follower.Answer, out more);
    return more && !card.Full;
  }
  // 마우스를 올리면 보여 줄 글. 일하는 중이면 지금까지 한 말 전부
  static string Words(Card card) { return card.Follower == null ? null : card.Look == Look.Work ? card.Follower.Report ?? card.Now : card.Follower.Answer; }
  // 마우스를 올려 펼친 답. 누르면 마우스를 치워도 펼쳐 둔다.
  UIElement Glance(Card card, string brief) {
    var all = (FrameworkElement)(brief != null ? Note(card, brief, false) : Article(card));
    all.Margin = new Thickness(0, pin, 0, all.Margin.Bottom);
    all.Cursor = Cursors.Hand;
    all.MouseLeftButtonUp += delegate {
      if (card.Look != Look.Work) { peek = null; card.Full = brief == null; }
      card.Since = DateTime.UtcNow; Select(card);
    };
    return all;
  }
  // 길게 펼친 답은 읽는 중이므로 접지 않는다.
  bool Folded(Card card) {
    bool more;
    return card.Stale && !(card == selected && card.Follower.Answer != null && (card.Full || Brief(card.Follower.Answer, out more) == null));
  }
  static string[] Pane(Card card) { return card.Session == Slider.NewName || card.Target != null && Core.Opens(card.Target) ? null : card.Target ?? new[] { "", card.Session }; }
  // 일하는 동안에는 이름 오른쪽에서 고리가 1초에 한 바퀴 돌고, 답을 기다리는 동안에는 흐린 고리만 남는다.
  Border Ringed(Card card) {
    var band = Hold(Band(card.Session), Pane(card));
    if (card.Look != Look.Work) return band;
    double wide = 15, thick = 2.5; // 숫자와 영문 대문자의 높이
    Func<System.Windows.Shapes.Ellipse> circle = () => new System.Windows.Shapes.Ellipse { Width = wide, Height = wide, Stroke = Dark, StrokeThickness = thick };
    var turn = new RotateTransform();
    var track = circle(); track.Opacity = 0.25;
    var arc = circle();
    var around = Math.PI * (wide - thick) / thick; // 점선 길이는 선 두께의 배수로 센다
    arc.StrokeDashArray = new DoubleCollection { around * 0.3, around };
    arc.RenderTransformOrigin = new Point(0.5, 0.5); arc.RenderTransform = turn;
    var ring = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    ring.Children.Add(track); ring.Children.Add(arc);
    var name = band.Child;
    band.Child = null;
    var both = new Grid();
    both.Children.Add(name); both.Children.Add(Gap(ring, 0, 3, -21)); // 오른쪽 여백 안에 놓는다. 글자는 줄 가운데보다 조금 아래에 있어서 고리도 그만큼 내린다
    band.Child = both;
    live.Add(() => {
      arc.Visibility = card.Follower.Status.StartsWith("질문") || Prompt.Asks(card.Session) ? Visibility.Hidden : Visibility.Visible;
      if (SystemParameters.ClientAreaAnimation) turn.Angle = (Environment.TickCount & int.MaxValue) % 1000 * 0.36; // Windows에서 애니메이션을 끈 사람에게는 돌지 않는다
    });
    return band;
  }
  // 접힌 카드. 이름만 남고, 누르거나 새 글이 오면 다시 펼쳐진다.
  UIElement Fold(Card card) {
    var line = Row(Ringed(card));
    if (card.Look == Look.Done) line.Children.Add(Gap(Text(card.Unread ? "새 답변" : "답변", 14, Fore), 12, 0, 12));
    var strip = Gap(Strip(Ink, 0, 0, line), 0, 6);
    strip.Cursor = Cursors.Hand;
    strip.MouseLeftButtonUp += delegate { card.Since = DateTime.UtcNow; Select(card); };
    return strip;
  }

  // 방금까지 펼쳐져 있던 모습(old)을 이름표 쪽으로 말아 넣고, 아래 카드도 함께 끌어올린다.
  static UIElement Shrink(FrameworkElement old, UIElement strip) {
    var size = old.RenderSize;
    strip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
    var end = strip.DesiredSize;
    double gap = ((FrameworkElement)strip).Margin.Top, tall = end.Height - gap;
    var above = old.Tag != null; // 이름표가 맨 위에 있다. 아니면 맨 아래 줄에 있다.
    Func<double, double, DoubleAnimation> glide = (a, b) => new DoubleAnimation(a, b, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } };
    var layer = new Canvas { IsHitTestVisible = false };
    var clip = new RectangleGeometry(new Rect(size));
    old.Clip = clip;
    layer.Children.Add(old);
    var host = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
    host.Children.Add(strip); host.Children.Add(layer);
    strip.Opacity = 0;
    if (above) old.BeginAnimation(Canvas.TopProperty, glide(0, gap - old.Margin.Top)); else Canvas.SetBottom(old, 0);
    clip.BeginAnimation(RectangleGeometry.RectProperty, new RectAnimation(new Rect(size), new Rect(0, above ? 0 : size.Height - tall, end.Width, tall), TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut } });
    var height = glide(size.Height + old.Margin.Top, end.Height);
    height.Completed += delegate { strip.Opacity = 1; host.Children.Remove(layer); host.BeginAnimation(HeightProperty, null); };
    host.BeginAnimation(HeightProperty, height);
    return host;
  }

  void Render() {
    KeyHook.Reading(Reading == null ? null : selected);
    var was = IsVisible && shade.Visibility != Visibility.Visible && SystemParameters.ClientAreaAnimation ? drawn.ToDictionary(d => d.Key, d => (FrameworkElement)d.Value) : null;
    live.Clear();
    stack.Children.Clear();
    drawn.Clear();
    if (cards.Count == 0) { timer.Stop(); article = null; articleOf = null; peek = null; Hide(); return; }
    ((TextBlock)hide.Child).Text = hidden ? "보이기" : "숨기기";
    var open = selected != null && selected.Follower != null && selected.Follower.Answer != null;
    var more = false;
    var brief = open && !selected.Full ? Brief(selected.Follower.Answer, out more) : null;
    foreach (var card in cards) { card.Drawn = card.Stale; card.Said = card.Telling; }
    var full = !hidden && open && brief == null;
    var shown = cards.Where(c => c.Follower == null || !cards.Any(n => n.Follower == null && n.Session == c.Session)).ToArray();
    if (full || peek != null && (!shown.Contains(peek) || Words(peek) == null)) peek = null;
    var cut = false;
    var glance = peek == null || peek.Look == Look.Work ? null : Brief(peek.Follower.Answer, out cut);
    if (cut) glance = null;
    var dark = full || peek != null && glance == null;
    if (dark && shade.Visibility != Visibility.Visible) shade.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    shade.Visibility = dark ? Visibility.Visible : Visibility.Collapsed;
    // 길게 펼친 답은 화면을 꽉 채우므로 읽는 동안에는 제자리에 둔다.
    grip.Visibility = dark ? Visibility.Collapsed : Visibility.Visible;
    reset.Visibility = !dark && moved.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    // 마우스를 올려 펼친 답은 옮기지 않는다. 마우스 밑에서 벗어나면 도로 접힌다.
    shift.X = full ? 0 : moved.X; shift.Y = full ? 0 : moved.Y;
    var next = Next(selected);
    // 뜬 순서대로 쌓아서, 새 알림은 이미 있던 것 아래에 붙는다. 같은 에이전트에게 말하는 동안에는 앞의 카드를 가려서 이름표가 둘이 되지 않게 한다. 취소하면 다시 나온다.
    if (!hidden) foreach (var card in shown) {
      var fold = card != peek && card.Follower != null && Folded(card);
      var item = card == peek ? Glance(card, glance) : card.Follower == null ? Speech(card) : fold ? Fold(card) : !open || card != selected ? Follow(card, card == next) : brief != null ? Note(card, brief, more) : Article(card);
      FrameworkElement old;
      if (fold && !card.Shrunk && was != null && was.TryGetValue(card, out old)) item = Shrink(old, item);
      card.Shrunk = fold;
      stack.Children.Add(drawn[card] = item);
    }
    if (!IsVisible) Show();
  }
  TextBlock Clock(Card card, double size, Brush color) {
    var text = Text(card.Time, size, color);
    live.Add(() => text.Text = card.Time);
    return text;
  }
  static Border Cross(Card card) {
    var cross = new Border { Background = Touch, Cursor = Cursors.Hand, Padding = new Thickness(12, 0, 12, 0), Child = Text("✕", 16, Fore) };
    cross.MouseLeftButtonUp += (s, e) => { e.Handled = true; card.Close(); };
    return cross;
  }

  // 아직 보내지 않은 말, 그리고 짧은 알림
  UIElement Speech(Card card) {
    var all = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Background = Touch, HorizontalAlignment = HorizontalAlignment.Left };
    all.MouseLeftButtonUp += delegate { card.Close(); };
    if (card.Session != "") all.Children.Add(Hold(Band(card.Session), Pane(card)));
    if (card.Look == Look.Listen) {
      all.Children.Add(Strip(Ink, 17, 12, Row(Wave(), Gap(Clock(card, 22, Fore), 24))));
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
      live.Add(() => {
        var part = Math.Max(0, 1 - card.Beat / (double)Card.WaitMs);
        rest.ScaleX = part;
        left.Text = (part * Card.WaitMs / 1000).ToString("0.0") + "초";
      });
      var line = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
      line.Children.Add(Strip(Ink, 17, 9, Row(words, Gap(left, 30))));
      line.Children.Add(new Border { Height = 4, Background = Hue(card.Session), RenderTransform = rest });
      all.Children.Add(line);
    }
    else all.Children.Add(Strip(Ink, 17, 11, Gap(Lines(card.State, 21, Fore, 3), 0)));
    if (card.Detail != "") all.Children.Add(Gap(Strip(Ink, 16, 6, Lines(card.Detail, 15, Dim, 5)), 0, 3));
    return all;
  }
  // 마이크 소리 크기. 오른쪽이 지금이다.
  UIElement Wave() {
    var row = new StackPanel { Orientation = Orientation.Horizontal, Height = 38 };
    for (var i = 0; i < 28; i++) row.Children.Add(new Border { Width = 3.5, Height = 4, CornerRadius = new CornerRadius(1.75), Background = Fore, Margin = new Thickness(0, 0, 4.5, 0), VerticalAlignment = VerticalAlignment.Center });
    live.Add(() => {
      for (var i = 0; i < 27; i++) ((Border)row.Children[i]).Height = ((Border)row.Children[i + 1]).Height;
      ((Border)row.Children[27]).Height = 4 + 34 * App.Loudness();
    });
    return row;
  }

  // 보낸 말의 진행 상황 한 줄. 고른 것은 내가 한 말과 지나온 단계까지 펼친다.
  UIElement Follow(Card card, bool next) {
    var all = new StackPanel { Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    var open = card == selected;
    var steps = card.Follower.Steps;
    if (open && (card.Said || steps.Length > 1)) {
      var past = new StackPanel();
      if (card.Said) past.Children.Add(Lines(card.Follower.Text, 15, Dim, 5));
      for (var i = 0; i < steps.Length - 1; i++) past.Children.Add(Gap(Row(Text("✓", 14, Hue(card.Session)), Gap(Lines(steps[i], 15, Fore, 2), 10)), 0, 6));
      all.Children.Add(Strip(Ink, 16, 10, past));
    }
    var line = Row(Ringed(card));
    if (card.Look == Look.Done) {
      if (card.Unread) line.Children.Add(Gap(new Border { Background = Hue(card.Session), Padding = new Thickness(7, 1, 7, 1), Child = Text("새 답변", 13, Dark, true) }, 12));
      if (next) line.Children.Add(Gap(Text("다음 답변: " + card.Session, 14, Fore), 18));
    } else {
      var now = Text(card.Now, 17, Fore);
      now.MaxWidth = Wide - 150;
      live.Add(() => now.Text = card.Now);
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
    if (Regex.IsMatch(markdown, @"!\[|<img\b|```|^\s*\|", RegexOptions.Multiline)) return null;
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
    var strip = Strip(Ink, 16, 8, Row(Text("추천", 14, Hue(card.Session)), Gap(Lines(text, 17, Fore, 2), 12)));
    strip.HorizontalAlignment = HorizontalAlignment.Left;
    strip.Cursor = Cursors.Hand;
    strip.MouseLeftButtonUp += (s, e) => { e.Handled = true; Taken(text); };
    all.Children.Add(Gap(strip, 0, 3));
  }
  // 짧은 답. 화면을 가리지 않는 말풍선 하나
  UIElement Note(Card card, string text, bool more) {
    var all = new StackPanel { Tag = "above", Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    all.Children.Add(Hold(Band(card.Session), Pane(card)));
    var words = Lines(text, 20, Fore, 8);
    words.FontWeight = FontWeights.SemiBold;
    all.Children.Add(Strip(Ink, 17, 9, Row(words, Gap(Cross(card), 8, 0, -12))));
    var hint = Gap(Strip(Ink, 16, 6, Row(Text(more ? "▾ 눌러서 전체 보기" : "", 14, Hue(card.Session)), Gap(Text(Hint(card), 14, Dim), more ? 16 : 0))), 0, 3);
    Advise(all, card);
    all.Children.Add(hint);
    if (more) {
      all.Cursor = Cursors.Hand;
      all.MouseLeftButtonUp += delegate { card.Full = true; Render(); };
    }
    return all;
  }

  string Hint(Card card) { return card == peek ? "누르면 펼쳐 두기" : "키를 짧게 누르면 이어 쓰기  ·  Enter " + (Next(card) == null ? "닫기" : "다음 답변"); }
  // 답변. 결론이 먼저 크게, 내가 한 말은 끝에 조용히.
  UIElement Article(Card card) {
    var all = new StackPanel { Margin = new Thickness(0, 0, 0, 14), Width = Wide + 20, HorizontalAlignment = HorizontalAlignment.Left };
    var bar = Row(Ringed(card), Gap(Clock(card, 15, Dim), 16));
    if (card.Look == Look.Work) {
      var now = Gap(Text(card.Now, 15, Fore), 14);
      now.MaxWidth = 260;
      live.Add(() => now.Text = card.Now);
      bar.Children.Add(now);
    }
    if (card.Look != Look.Work) bar.Children.Add(Gap(Text(Hint(card), 14, Dim), 16));
    bar.Children.Add(Cross(card));
    all.Children.Add(Strip(Ink, 0, 0, bar));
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
    article.MaxHeight = card == peek ? Math.Max(160, Math.Min(Height * 0.6, Height - rest.Top - 200)) : Height * 0.6;
    all.Children.Add(Gap(article, 0, 12));
    var more = Text("▾ 마우스 휠로 더 보기", 14, Hue(card.Session));
    live.Add(() => more.Visibility = article != null && article.VerticalOffset < article.ScrollableHeight - 1 ? Visibility.Visible : Visibility.Hidden);
    all.Children.Add(Gap(more, 0, 6));
    Advise(all, card);
    return all;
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

  // ponytail: 제목, 굵게, 코드, 목록, 표의 줄만 다듬는다. 표를 제대로 그리려면 WebView2로 바꾼다.
  static void Fill(Panel body, string markdown, Brush hue, bool headline) {
    markdown = markdown.Replace("\r", "").Trim();
    // 첫 줄이 짧거나 굵은 글씨로 시작하면 그것이 결론이다.
    var first = Regex.Match(markdown, @"^(?:#{1,6} +(?<h>[^\n]+)|\*\*(?<h>[^*\n]+)\*\*|(?<h>[^\n|`:\-][^\n|`]*))(?=\s|$)");
    var head = Regex.Replace(first.Groups["h"].Value, @"\*\*|`", "").Trim();
    if (headline && first.Success && head.Length <= 60) {
      var big = Text(head, head.Length <= 22 ? 38 : 27, Fore, true);
      big.TextWrapping = TextWrapping.Wrap;
      body.Children.Add(Gap(big, 0, 0, 0, 10));
      markdown = markdown.Substring(first.Length).Trim();
    }
    var code = false;
    foreach (var raw in markdown.Split('\n')) {
      var line = raw.TrimEnd();
      if (line.TrimStart().StartsWith("```")) { code = !code; continue; }
      if (line == "") { body.Children.Add(new Border { Height = 10 }); continue; }
      if (!code && Regex.IsMatch(line, @"^\s*(:{3,}.*|\|[\s:|-]+\||-{3,}|─+)\s*$")) continue; // 상자 표시, 표의 구분선, 가로줄
      var block = Text("", 18, Fore);
      block.TextWrapping = TextWrapping.Wrap; block.LineHeight = 29;
      if (code) { block.Text = line; block.FontFamily = new FontFamily("Consolas, Malgun Gothic"); block.FontSize = 15; block.LineHeight = 22; body.Children.Add(block); continue; }
      if (line.TrimStart().StartsWith("|")) line = line.Trim().Trim('|').Replace("|", "  |  ");
      line = Regex.Replace(line, @"<img\b[^>]*>", tag => {
        Func<string, string> get = name => Regex.Match(tag.Value, @"\b" + name + @"=""([^""]*)""").Groups[1].Value;
        var size = Regex.Match(get("width"), @"^\d{1,4}$").Value;
        return "![" + get("alt") + "|" + size + "](" + get("src") + ")";
      });
      var pictures = new List<UIElement>();
      line = Regex.Replace(line, @"!\[([^\]|]*)\|?(\d*)[^\]]*\]\(<?([^)>]*)>?\)", found => {
        var picture = Picture(found.Groups[3].Value, found.Groups[2].Value);
        if (picture == null) return "[그림을 열 수 없음: " + found.Groups[1].Value + "]";
        pictures.Add(picture);
        return "";
      });
      if (pictures.Count > 0 && line.Trim(' ', '|', '-', '*') == "") { foreach (var picture in pictures) body.Children.Add(picture); continue; }
      line = Regex.Replace(line, @"(?<!\!)\[([^\]]+)\]\([^)]*\)", "$1");
      var heading = Regex.Match(line, @"^#{1,6} +");
      if (heading.Success) line = "**" + line.Substring(heading.Length).Replace("**", "") + "**";
      var item = Regex.Match(line, @"^(\s*)[-*•] +");
      if (item.Success) line = line.Substring(item.Length);
      foreach (var part in Regex.Split(line, @"(\*\*.+?\*\*|`[^`]+`)"))
        if (part.Length > 4 && part.StartsWith("**") && part.EndsWith("**")) block.Inlines.Add(new Run(part.Substring(2, part.Length - 4).Replace("`", "")) { FontWeight = FontWeights.Bold });
        else if (part.Length > 2 && part[0] == '`' && part[part.Length - 1] == '`') block.Inlines.Add(new Run(part.Substring(1, part.Length - 2)) { FontFamily = new FontFamily("Consolas, Malgun Gothic"), Foreground = hue });
        else block.Inlines.Add(new Run(part));
      if (!item.Success) { body.Children.Add(block); foreach (var picture in pictures) body.Children.Add(picture); continue; }
      var row = new DockPanel { Margin = new Thickness(item.Groups[1].Length * 6, 2, 0, 2) };
      row.Children.Add(new Border { Width = 13, Height = 2, Background = hue, Margin = new Thickness(0, 14, 12, 0), VerticalAlignment = VerticalAlignment.Top });
      row.Children.Add(block);
      body.Children.Add(row);
      foreach (var picture in pictures) body.Children.Add(picture);
    }
  }
}

// 보낼 에이전트를 고르고 타자로 보내는 창. 세션은 옆으로, 같은 세션의 에이전트는 아래로 놓인다. 맨 왼쪽은 새 에이전트. 옮기는 즉시 고른 것이 된다. 쓰다 만 글은 닫아도 남는다.
class Slider : Float {
  public const string NewName = "새 세션";
  public event Action<string> Entered;
  public event Action Skipped; // 아무것도 안 쓰고 Enter
  readonly StackPanel all = new StackPanel { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
  readonly WrapPanel tabs = new WrapPanel();
  readonly TextBlock about = Text("", 15, Signal);
  readonly TextBox box = new TextBox { FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Fore, CaretBrush = Signal, Background = Brushes.Transparent, BorderThickness = new Thickness(0),
    TextWrapping = TextWrapping.Wrap, MinWidth = 420, MaxWidth = 760, MaxLines = 3 };
  readonly TextBlock ghost = new TextBlock { FontSize = 25, FontWeight = FontWeights.SemiBold, Foreground = Dim, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, MaxWidth = 756, Margin = new Thickness(3, 0, 0, 0), IsHitTestVisible = false };
  List<Agent> items = new List<Agent> { null };
  int at;
  string[] reply; // 떠 있는 답변에 이어 쓰는 중이면 그 에이전트. 다른 것을 고르기 전까지만이고, 평소 고른 곳은 바꾸지 않는다.
  public string[] Target { get { return reply ?? Core.Target(); } }

  public Slider() : base(true) {
    InputMethod.SetPreferredImeState(box, InputMethodState.On);
    InputMethod.SetPreferredImeConversionMode(box, ImeConversionModeValues.Native);
    all.Children.Add(Strip(Ink, 0, 0, tabs));
    all.Children.Add(Strip(Ink, 16, 6, about));
    var input = new Grid();
    input.Children.Add(ghost); input.Children.Add(box);
    all.Children.Add(Strip(Ink, 14, 9, input));
    box.TextChanged += delegate { Advise(); };
    all.Children.Add(Gap(Strip(Ink, 16, 7, Text("Enter 보내기  ·  ← → 세션  ·  ↑ ↓ 같은 세션 안에서  ·  Tab 차례로  ·  PgUp PgDn 떠 있는 것만  ·  Esc 닫기", 15, Dim)), 0, 3));
    Content = all;
    Deactivated += delegate { Hide(); }; // 다른 창을 누르면 닫는다
    Board.One.Resized += Below;
    Chase(false, Below);
    all.SizeChanged += delegate { Below(); };
    PreviewKeyDown += (s, e) => { e.Handled = Press(e.Key); };
  }

  // 답변에 이어 쓰는 중이고 아직 아무것도 안 썼으면 추천 문장
  string Suggest { get { return reply == null || box.Text != "" ? null : Board.One.Suggest(reply[1]); } }
  void Advise() { ghost.Text = Suggest == null ? "" : Suggest + "  (→)"; }
  // 답변이 길면 화면 아래쪽에 겹쳐 놓는다
  void Below() {
    if (double.IsNaN(Height)) return; // 아직 연 적이 없다. 열 때 다시 잰다.
    Advise();
    all.Margin = new Thickness(Edge, Math.Min(36 + Board.One.Tall, Math.Max(36, Height - all.ActualHeight - 30)), Edge, 0);
  }
  public void Open(string[] to) {
    reply = to;
    Fit();
    Below();
    Fill(items);
    Take();
    box.Focus();
  }
  public void Shut() { Return(); }
  // 목록에서 그 옆의 에이전트. null은 새 세션. 세션마다 있는 "새 에이전트" 칸은 건너뛴다.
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
    items = next;
    at = Find(Target);
    Draw();
  }
  void Draw() {
    tabs.Children.Clear();
    foreach (var column in Enumerable.Range(0, items.Count).GroupBy(Group)) {
      var stack = new StackPanel();
      foreach (var i in column) {
        var name = items[i] == null ? NewName : items[i].Session;
        var opens = items[i] == null || items[i].Id == 0;
        var tab = Hold(Band(name, i != at), opens ? null : new[] { items[i].Id.ToString(), name });
        if (i != at && opens) ((TextBlock)tab.Child).Foreground = Fore;
        if (items[i] != null && opens) ((TextBlock)tab.Child).Text = "+ 새 에이전트";
        tab.Cursor = Cursors.Hand;
        tab.MouseLeftButtonUp += delegate { Pick(i); };
        stack.Children.Add(tab);
      }
      tabs.Children.Add(stack);
    }
    about.Foreground = box.CaretBrush = Hue(at < 0 || items[at] == null ? "" : items[at].Session);
    about.Text = at < 0 ? "← → 로 고르세요" : items[at] == null ? (Settings.Direct ? "" : Core.Home + " 세션에 ") + "새 에이전트를 엽니다" : items[at].Title;
  }
  public void Pick(Agent agent) { Pick(items.IndexOf(agent)); }
  void Pick(int index) {
    at = index;
    reply = null;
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
