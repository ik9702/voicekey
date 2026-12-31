// 컴퓨터마다 다른 것: 누를 키, 받아쓰기 서버, 새 에이전트를 열 곳. 실행 파일 옆 settings.json에 남긴다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using Json = System.Collections.Generic.Dictionary<string, object>;

static class Settings {
  static readonly string Place = Path.Combine(Forms.Application.StartupPath, "settings.json");
  static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
  public static readonly bool First = !File.Exists(Place);
  static readonly Json all = First ? new Json() : (Json)Core.Parse(File.ReadAllText(Place));

  public static string Get(string name, string fallback = "") { var value = Follower.Get(all, name); return value != "" ? value : fallback; }
  public static void Put(string name, string value) { all[name] = value; }
  public static void Save() { File.WriteAllText(Place, Core.Dump(all)); }

  // tern: Tern에서 도는 에이전트. omp, claude: Tern 없이 직접 띄운다. 정한 적이 없으면 있는 것을 쓴다.
  public static string Mode { get { var mode = Get("mode"); return mode != "" ? mode : Core.TernPath != null ? "tern" : Local.Find("omp") == null && Local.Find("claude") != null ? "claude" : "omp"; } }
  public static bool Direct { get { return Mode != "tern"; } }
  public static string Home { get { return Get("home", "voicekey"); } }
  // 아무것도 고르지 않았을 때 말을 받는 에이전트의 이름. 비어 있으면 새로 연다.
  public static string Ask { get { return Direct ? "" : Get("ask"); } }
  // 헤드폰 버튼으로 한 말을 받는 에이전트의 이름. 비어 있으면 키로 말할 때와 같은 곳으로 간다.
  public static string Say { get { return Direct ? "" : Get("say"); } }
  // 헤드폰으로 말하는 동안 볼륨 버튼으로 차례로 바꿀 에이전트들. 음성 에이전트에서 시작하니 적지 않아도 맨 앞에 넣는다. 비어 있으면 모두.
  public static string[] Turns { get {
    var names = Get("turns").Split(',').Select(n => n.Trim()).Where(n => n != "").ToArray();
    return Direct || names.Length == 0 ? new string[0] : (Say == "" ? names : new[] { Say }.Concat(names)).Distinct().ToArray();
  } }
  public static string Folder { get { return Get("folder", Profile); } }
  public static string Language { get { return Get("language", "ko"); } }
  // API 키는 이 Windows 계정만 풀 수 있게 잠가 둔다.
  public static string Secret {
    get {
      var locked = Get("secret");
      try { return locked == "" ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(locked), null, DataProtectionScope.CurrentUser)); }
      catch (Exception error) { if (error is CryptographicException || error is FormatException) return ""; throw; } // 다른 컴퓨터에서 복사해 온 파일
    }
    set { Put("secret", value == "" ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser))); }
  }

  // 받아쓰기 서버의 주소, 키, 모델. 적어 둔 것이 없으면 omp의 Space 받아쓰기가 쓰는 것을 쓴다. 둘 다 없으면 null.
  public static string[] Dictation() {
    if (Get("server") != "") return new[] { Get("server").TrimEnd('/'), Secret, Get("model", "whisper-1") };
    try {
      var agent = Path.Combine(Profile, ".omp", "agent");
      var chosen = Regex.Match(File.ReadAllText(Path.Combine(agent, "config.yml")), @"^\s*dictation:\s*[""']?([^\s""'/]+)/([^\s""']+)", RegexOptions.Multiline);
      var provider = Regex.Match(File.ReadAllText(Path.Combine(agent, "models.yml")), @"^  " + Regex.Escape(chosen.Groups[1].Value) + @":[ \t]*\r?\n((?:    .*(?:\r?\n|$)|[ \t]*\r?\n)*)", RegexOptions.Multiline).Groups[1].Value;
      Func<string, string> of = key => Regex.Match(provider, @"^\s*" + key + @":\s*[""']?([^\s""']+)", RegexOptions.Multiline).Groups[1].Value;
      if (!chosen.Success || of("baseUrl") == "") return null;
      return new[] { of("baseUrl").TrimEnd('/'), of("apiKey") == "" ? "" : Environment.GetEnvironmentVariable(of("apiKey")) ?? of("apiKey"), chosen.Groups[2].Value };
    } catch (IOException) { return null; }
  }

  const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
  static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "VoiceKey.lnk"); // 예전 방식
  public static bool AtLogin {
    get { using (var key = Registry.CurrentUser.OpenSubKey(Run)) return File.Exists(Link) || key != null && key.GetValue("VoiceKey") != null; }
    set {
      using (var key = Registry.CurrentUser.CreateSubKey(Run))
        if (value) key.SetValue("VoiceKey", "\"" + Forms.Application.ExecutablePath + "\""); else key.DeleteValue("VoiceKey", false);
      File.Delete(Link);
    }
  }
}

// 마이크와 스피커. 번호는 꽂고 뺄 때마다 바뀌어서 Windows가 장치에 붙인 ID로 기억한다.
class Audio {
  public string Id, Name;
  public override string ToString() { return Name; }

  [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
  [DllImport("winmm.dll")] static extern int waveOutGetNumDevs();
  [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInMessage(IntPtr device, int message, StringBuilder text, IntPtr size);
  [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveOutMessage(IntPtr device, int message, StringBuilder text, IntPtr size);
  static List<string> Ids(bool mic) {
    return Enumerable.Range(0, mic ? waveInGetNumDevs() : waveOutGetNumDevs()).Select(i => {
      var id = new StringBuilder(256);
      if (mic) waveInMessage((IntPtr)i, 0x811, id, (IntPtr)512); else waveOutMessage((IntPtr)i, 0x811, id, (IntPtr)512); // DRV_QUERYFUNCTIONINSTANCEID
      return id.ToString();
    }).ToList();
  }
  public static string Key(bool mic) { return mic ? "mic" : "speaker"; }
  // 고른 장치의 번호. 고르지 않았거나 연결돼 있지 않으면 Windows 기본 장치인 -1.
  public static int Index(bool mic) {
    var id = Settings.Get(Key(mic));
    return id == "" ? -1 : Ids(mic).IndexOf(id);
  }
  public static List<Audio> All(bool mic) {
    var all = new List<Audio> { new Audio { Id = "", Name = "Windows 기본 장치" } };
    foreach (var id in Ids(mic).Where(i => i != "")) {
      string name;
      using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (mic ? "Capture" : "Render") + @"\" + id.Split('.').Last() + @"\Properties"))
        name = key == null ? id : key.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") + " (" + key.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") + ")";
      var same = all.Count(a => a.Name == name || a.Name.StartsWith(name + " #"));
      all.Add(new Audio { Id = id, Name = same == 0 ? name : name + " #" + (same + 1) });
    }
    var saved = Settings.Get(Key(mic));
    if (all.All(a => a.Id != saved)) all.Add(new Audio { Id = saved, Name = Settings.Get(Key(mic) + "Name") });
    return all;
  }
}

// 누를 키. 보조 키는 1 Ctrl, 2 Alt, 4 Shift, 8 Win을 더한 값이다.
static class Shortcut {
  public const int Copilot = 0x86; // F23. 자판이 Win+Shift를 함께 보내므로 보조 키는 보지 않는다.
  static readonly Dictionary<int, string> Names = new Dictionary<int, string> { { Copilot, "Copilot 키" }, { 0xA3, "오른쪽 Ctrl" }, { 0xA5, "오른쪽 Alt" }, { 0x15, "한/영" }, { 0x19, "한자" },
    { 0x14, "Caps Lock" }, { 0x13, "Pause" }, { 0x91, "Scroll Lock" }, { 0x2D, "Insert" }, { 0x5D, "메뉴 키" }, { 0x2C, "Print Screen" }, { 0x20, "Space" } };

  // 정한 키들. 키 하나는 보조 키 * 65536 + 키 번호다. 1.3까지는 하나만 mods와 key에 적었다.
  public static int[] Saved {
    get {
      var keys = Settings.Get("keys");
      return keys != "" ? keys.Split(',').Select(int.Parse).ToArray() : new[] { Of(int.Parse(Settings.Get("mods", "0")), int.Parse(Settings.Get("key", Copilot.ToString()))) };
    }
    set { Settings.Put("keys", string.Join(",", value)); }
  }
  public static int Of(int mods, int code) { return mods << 16 | code; }
  public static string Name(int key) { return Name(key >> 16, key & 0xFFFF); }
  public static int Modifier(int code) {
    return code == 0x11 || code == 0xA2 || code == 0xA3 ? 1 : code == 0x12 || code == 0xA4 || code == 0xA5 ? 2 : code == 0x10 || code == 0xA0 || code == 0xA1 ? 4 : code == 0x5B || code == 0x5C ? 8 : 0;
  }
  // 정해 두면 그 키는 다른 프로그램에 가지 않는다. 글을 치거나 늘 쓰는 키는 막는다.
  public static bool Allowed(int mods, int code) {
    if (code >= 0x70 && code <= 0x87) return !(mods == 2 && code == 0x73); // F1~F24, Alt+F4만 빼고
    if (Modifier(code) != 0) return mods == 0 && (code == 0xA3 || code == 0xA5);
    if ((mods & 11) == 0) return mods == 0 && code != 0x20 && Names.ContainsKey(code);
    return code != 0x1B && code != 0x09 && code != 0x0D && code != 0x08 && code != 0x2E && !(mods == 1 && "ACVXYZS".IndexOf((char)code) >= 0);
  }
  public static string Name(int mods, int code) {
    string name;
    if (!Names.TryGetValue(code, out name)) name = code >= 0x30 && code <= 0x39 ? ((char)code).ToString() : KeyInterop.KeyFromVirtualKey(code).ToString();
    return ((mods & 1) != 0 ? "Ctrl + " : "") + ((mods & 2) != 0 ? "Alt + " : "") + ((mods & 4) != 0 ? "Shift + " : "") + ((mods & 8) != 0 ? "Win + " : "") + name;
  }
}

class Setup : Float {
  readonly WrapPanel keys = new WrapPanel();
  readonly TextBlock about = Lines("", 14, Dim, 3), problem = Lines("", 14, Signal, 3);
  readonly TextBox server = Box(), model = Box(), preview = Box(), language = Box(), home = Box(), folder = Box(), ask = Box(), say = Box(), sayModel = Box(), turns = Box();
  readonly PasswordBox secret = new PasswordBox { FontSize = 16, Foreground = Fore, CaretBrush = Fore, Background = Brushes.Transparent, BorderBrush = Gray, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 3, 0, 3) };
  readonly CheckBox login = new CheckBox { Content = "로그인하면 자동으로 켜기", FontSize = 16, Foreground = Fore, Margin = new Thickness(0, 20, 0, 0) };
  readonly CheckBox sound = new CheckBox { Content = "효과음 내기", FontSize = 16, Foreground = Fore, Margin = new Thickness(0, 8, 0, 0) };
  readonly CheckBox read = new CheckBox { Content = "음성 에이전트가 하는 일과 답변을 소리로 읽기", FontSize = 16, Foreground = Fore, Margin = new Thickness(0, 12, 0, 0) };
  readonly CheckBox headset = new CheckBox { Content = "블루투스 헤드폰 버튼을 길게 눌러 말하기", FontSize = 16, Foreground = Fore, Margin = new Thickness(0, 14, 0, 0) };
  readonly ComboBox mic = new ComboBox { FontSize = 15, Padding = new Thickness(8, 5, 8, 5) }, speaker = new ComboBox { FontSize = 15, Padding = new Thickness(8, 5, 8, 5) },
    font = new ComboBox { FontSize = 15, Padding = new Thickness(8, 5, 8, 5), DisplayMemberPath = "Value", SelectedValuePath = "Key" };
  readonly RadioButton tern = Choice("Tern에서 도는 에이전트에게 보내기"), direct = Choice("Tern 없이 omp를 직접 실행하기"), claude = Choice("Tern 없이 Claude Code를 직접 실행하기");
  readonly System.Windows.Controls.Slider rest = new System.Windows.Controls.Slider { Minimum = 3, Maximum = 60, TickFrequency = 1, IsSnapToTickEnabled = true, SmallChange = 1, LargeChange = 5, Margin = new Thickness(0, 6, 0, 8) };
  readonly System.Windows.Controls.Slider solid = new System.Windows.Controls.Slider { Minimum = 20, Maximum = 100, TickFrequency = 5, IsSnapToTickEnabled = true, SmallChange = 5, LargeChange = 10, Margin = new Thickness(0, 6, 0, 8) };
  readonly List<int> picked = new List<int>();
  public event Action Saved;

  public Setup() : base(true) {
    SizeToContent = SizeToContent.WidthAndHeight;
    WindowStartupLocation = WindowStartupLocation.CenterScreen;
    Title = "VoiceKey 설정";
    var all = new StackPanel { Width = 600, Margin = new Thickness(34, 26, 34, 28) };
    all.Children.Add(Row(Band("VoiceKey"), Gap(Text("설정", 22, Fore, true), 14)));
    all.Children.Add(Gap(Text("누를 키", 14, Dim), 0, 22, 0, 6));
    all.Children.Add(keys);
    all.Children.Add(Gap(Row(Press("키 추가", Ink, Fore, Grab), Gap(Press("Copilot 키 추가", Ink, Fore, delegate { Pick(Shortcut.Copilot); }), 6)), 0, 8));
    all.Children.Add(Gap(about, 0, 6));
    all.Children.Add(headset);
    all.Children.Add(Lines("길게 누르면 듣기 시작하고, 다시 누르면 보냅니다. 듣는 동안 볼륨 버튼을 누르면 받을 에이전트가 바뀝니다. 길게 누를 때 음성 비서를 부르는 헤드폰이어야 합니다. 켜고 끌 때 관리자 승인이 필요합니다.", 14, Dim, 3));
    all.Children.Add(Gap(Text("받아쓰기 서버", 17, Fore, true), 0, 22));
    all.Children.Add(Lines("OpenAI와 같은 방식의 서버면 됩니다(예: https://api.openai.com/v1). 비워 두면 omp의 받아쓰기 설정을 씁니다.", 14, Dim, 3));
    Add(all, "주소", server); Add(all, "API 키", secret); Add(all, "모델", model); Add(all, "말하는 동안 미리 보여 줄 모델 (비우면 끔)", preview); Add(all, "말하는 언어 (ko, en, ja …)", language);
    all.Children.Add(Gap(Text("에이전트", 17, Fore, true), 0, 22));
    all.Children.Add(tern); all.Children.Add(direct); all.Children.Add(claude);
    Add(all, "새 에이전트의 작업 폴더", folder);
    var session = new StackPanel();
    Add(session, "새 에이전트를 열 Tern 세션 이름", home);
    Add(session, "기본으로 질문할 에이전트 (Tern 탭 이름. 비우면 매번 고른 곳으로)", ask);
    Add(session, "헤드폰 버튼으로 말할 때 받을 음성 에이전트 (Tern 탭 이름. 비우면 키로 말할 때와 같은 곳으로)", say);
    Add(session, "음성 에이전트의 모델 (예: anthropic/claude-sonnet-5-6:low. 비우면 omp의 기본 모델)", sayModel);
    session.Children.Add(read);
    Add(session, "듣는 동안 헤드폰의 볼륨 버튼으로 바꿀 에이전트들 (Tern 탭 이름을 쉼표로 나눠 순서대로. 비우면 모두)", turns);
    all.Children.Add(session);
    tern.Checked += delegate { session.Visibility = Visibility.Visible; Appear(session, 0, -8); Missing(); };
    foreach (var choice in new[] { direct, claude }) choice.Checked += delegate { session.Visibility = Visibility.Collapsed; Missing(); };
    all.Children.Add(Gap(Text("자막", 17, Fore, true), 0, 22));
    Add(all, "글꼴", font);
    font.SelectionChanged += delegate { if (font.SelectedItem != null) Dress(((KeyValuePair<string, string>)font.SelectedItem).Key); };
    var amount = Text("", 13, Dim);
    solid.ValueChanged += delegate { Thin((int)solid.Value); amount.Text = "바탕 진하기 " + (int)solid.Value + "%  ·  왼쪽으로 갈수록 뒤가 비칩니다"; };
    System.Windows.Automation.AutomationProperties.SetName(solid, "바탕 진하기");
    all.Children.Add(Gap(amount, 0, 10));
    all.Children.Add(solid);
    var sample = Strip(Ink, 17, 9, Text("자막이 이렇게 보입니다", 20, Fore, true));
    sample.HorizontalAlignment = HorizontalAlignment.Center;
    all.Children.Add(new Border { Background = new LinearGradientBrush(Colors.White, Color.FromRgb(0x3B, 0x7D, 0xB8), 0), Padding = new Thickness(0, 14, 0, 14), Child = sample }); // 밝은 화면 위에서 읽히는지 볼 수 있게
    var length = Text("", 13, Dim);
    rest.ValueChanged += delegate { length.Text = "말풍선이 사라지는 시간 " + (int)rest.Value + "초  ·  지나면 화면 위 가운데의 동그라미가 됩니다"; };
    System.Windows.Automation.AutomationProperties.SetName(rest, "말풍선이 사라지는 시간");
    all.Children.Add(Gap(length, 0, 14));
    all.Children.Add(rest);
    all.Children.Add(Gap(Text("소리", 17, Fore, true), 0, 22));
    Add(all, "마이크", mic); Add(all, "효과음을 낼 스피커", speaker);
    all.Children.Add(Gap(Lines("고른 장치가 연결돼 있지 않으면 Windows 기본 장치를 씁니다.", 14, Dim, 2), 0, 4));
    all.Children.Add(sound);
    all.Children.Add(login);
    all.Children.Add(Gap(problem, 0, 14));
    all.Children.Add(Gap(Row(Press("저장", Signal, Dark, Store), Gap(Press("취소", Ink, Fore, delegate { Shut(); }), 8)), 0, 14));
    Content = new Border { Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x22, 0x29)), BorderBrush = Gray, BorderThickness = new Thickness(1),
      Child = new ScrollViewer { Content = all, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 40, Focusable = false } };
    MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
    PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) { Shut(); e.Handled = true; } };
  }
  // 한글이 든 글꼴. 이름은 Windows의 언어로 보여 준다.
  static List<KeyValuePair<string, string>> fonts;
  static List<KeyValuePair<string, string>> Fonts() {
    var here = System.Windows.Markup.XmlLanguage.GetLanguage(System.Globalization.CultureInfo.CurrentUICulture.Name);
    var found = new List<KeyValuePair<string, string>>();
    foreach (var family in System.Windows.Media.Fonts.SystemFontFamilies) {
      try {
        GlyphTypeface glyphs;
        string name;
        if (!new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out glyphs) || !glyphs.CharacterToGlyphMap.ContainsKey('가')) continue;
        found.Add(new KeyValuePair<string, string>(family.Source, family.FamilyNames.TryGetValue(here, out name) ? name : family.Source));
      } catch (Exception) { } // 망가진 글꼴 파일
    }
    return new[] { new KeyValuePair<string, string>("", "기본 (Segoe UI, 맑은 고딕)") }.Concat(found.OrderBy(f => f.Value, StringComparer.CurrentCulture)).ToList();
  }
  static void List(ComboBox box, bool mic) { box.ItemsSource = Audio.All(mic); box.SelectedItem = box.Items.Cast<Audio>().First(a => a.Id == Settings.Get(Audio.Key(mic))); }
  static void Keep(ComboBox box, bool mic) { var chosen = (Audio)box.SelectedItem; Settings.Put(Audio.Key(mic), chosen.Id); Settings.Put(Audio.Key(mic) + "Name", chosen.Name); }
  static RadioButton Choice(string name) { return new RadioButton { Content = name, FontSize = 16, Foreground = Fore, Margin = new Thickness(0, 8, 0, 0) }; }
  string Chosen { get { return tern.IsChecked == true ? "tern" : claude.IsChecked == true ? "claude" : "omp"; } }
  void Missing() {
    problem.Text = string.Join("\n", new[] {
      tern.IsChecked != true ? Local.Find(Chosen) == null ? Local.Label(Chosen) + "를 찾지 못했습니다. 먼저 설치해 주세요." : "" : Core.TernPath == null ? "Tern을 찾지 못했습니다. 먼저 설치하거나 직접 실행하도록 고르세요." : "",
      Settings.Dictation() == null ? "omp에 받아쓰기 서버가 없습니다. 주소를 적기 전에는 타자로만 보낼 수 있습니다." : "" }.Where(p => p != ""));
  }
  static TextBox Box() {
    return new TextBox { FontSize = 16, Foreground = Fore, CaretBrush = Fore, Background = Brushes.Transparent, BorderBrush = Gray, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 3, 0, 3) };
  }
  static void Add(StackPanel to, string name, Control field) {
    System.Windows.Automation.AutomationProperties.SetName(field, name);
    to.Children.Add(Gap(Text(name, 13, Dim), 0, 10));
    to.Children.Add(field);
  }
  static Button Press(string name, Brush back, Brush fore, Action act) {
    var frame = new FrameworkElementFactory(typeof(Border));
    frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty)); // 템플릿에 붓을 바로 넣으면 얼어서 투명도를 못 바꾼다
    frame.SetValue(Border.PaddingProperty, new Thickness(16, 7, 16, 7));
    frame.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
    var button = new Button { Content = name, Background = back, FontSize = 16, Foreground = fore, Cursor = Cursors.Hand, Template = new ControlTemplate(typeof(Button)) { VisualTree = frame } };
    button.Click += delegate { act(); };
    return Feel(button);
  }

  public void Open() {
    if (IsVisible) { Activate(); return; }
    picked.Clear(); picked.AddRange(Shortcut.Saved);
    Keys();
    server.Text = Settings.Get("server"); secret.Password = Settings.Secret; model.Text = Settings.Get("model"); preview.Text = Settings.Get("preview"); language.Text = Settings.Language;
    home.Text = Settings.Home; ask.Text = Settings.Get("ask"); say.Text = Settings.Get("say"); turns.Text = Settings.Get("turns"); sayModel.Text = Settings.Get("sayModel"); read.IsChecked = Settings.Get("read") == "on"; folder.Text = Settings.Folder;
    login.IsChecked = Settings.First || Settings.AtLogin;
    headset.IsChecked = Headset.On;
    sound.IsChecked = Settings.Get("sound") != "off";
    List(mic, true); List(speaker, false);
    font.ItemsSource = fonts = fonts ?? Fonts();
    font.SelectedValue = Settings.Get("font");
    if (font.SelectedIndex < 0) font.SelectedIndex = 0; // 그새 지운 글꼴
    solid.Value = Solid;
    rest.Value = Card.Rest;
    (Settings.Mode == "tern" ? tern : Settings.Mode == "claude" ? claude : direct).IsChecked = true;
    Missing();
    Take();
  }
  void Shut() { KeyHook.Capture = null; Thin(Solid); Dress(Settings.Get("font")); Return(); }

  void Grab() {
    about.Text = "추가할 키를 누르세요. Esc를 누르면 그만둡니다.";
    KeyHook.Grab((m, c) => Dispatcher.BeginInvoke((Action)(() => {
      if (c == Shortcut.Copilot) m = 0;
      if (c == 0) Keys();
      else if (Shortcut.Allowed(m, c)) Pick(Shortcut.Of(m, c));
      else { Keys(); about.Text = Shortcut.Name(m, c) + "는 평소에 쓰는 키라서 정할 수 없습니다. F1~F12, 오른쪽 Ctrl, Ctrl + Alt + 글자 같은 키를 골라 주세요."; }
    })));
  }
  void Pick(int key) {
    var added = !picked.Contains(key);
    if (added) picked.Add(key);
    Keys();
    if (added) Appear(keys.Children[keys.Children.Count - 1], -12, 0);
  }
  void Keys() {
    KeyHook.Capture = null;
    keys.Children.Clear();
    foreach (var each in picked) {
      var key = each;
      var chip = Row(Gap(Text(Shortcut.Name(key), 18, Fore, true), 12, 5, 12, 5));
      if (picked.Count > 1) { // 하나는 남아야 한다
        var remove = Press("✕", Ink, Fore, delegate { picked.Remove(key); Keys(); });
        System.Windows.Automation.AutomationProperties.SetName(remove, Shortcut.Name(key) + " 빼기");
        chip.Children.Add(remove);
      }
      keys.Children.Add(new Border { Background = Ink, Margin = new Thickness(0, 0, 6, 6), Child = chip });
    }
    about.Text = "누른 채 말하거나, 짧게 눌러 타자로 보냅니다. 여러 개를 정하면 어느 키로든 됩니다. 정한 키는 다른 프로그램에서 쓸 수 없게 됩니다.";
  }
  void Store() {
    var name = home.Text.Trim(); var place = Environment.ExpandEnvironmentVariables(folder.Text.Trim().Trim('"'));
    Uri address;
    if (server.Text.Trim() != "" && !(Uri.TryCreate(server.Text.Trim(), UriKind.Absolute, out address) && address.Scheme.StartsWith("http"))) { problem.Text = "받아쓰기 서버 주소는 http:// 나 https:// 로 시작해야 합니다."; return; }
    var first = ask.Text.Trim(); var heard = say.Text.Trim();
    if ((name + first + heard).IndexOfAny("\"\\/:\t".ToCharArray()) >= 0 || name.StartsWith("-") || first.StartsWith("-") || heard.StartsWith("-")) { problem.Text = "세션이나 에이전트 이름에 쓸 수 없는 글자가 있습니다."; return; }
    if (place != "" && !Directory.Exists(place)) { problem.Text = "작업 폴더가 없습니다: " + place; return; }
    Shortcut.Saved = picked.ToArray();
    Settings.Put("server", server.Text.Trim()); Settings.Secret = secret.Password.Trim(); Settings.Put("model", model.Text.Trim()); Settings.Put("preview", preview.Text.Trim()); Settings.Put("language", language.Text.Trim());
    Settings.Put("mode", Chosen);
    Settings.Put("sound", sound.IsChecked == true ? "on" : "off");
    Keep(mic, true); Keep(speaker, false);
    Settings.Put("font", (string)font.SelectedValue);
    Settings.Put("solid", ((int)solid.Value).ToString());
    Settings.Put("fold", ((int)rest.Value).ToString());
    Settings.Put("home", name); Settings.Put("ask", first); Settings.Put("say", heard); Settings.Put("turns", turns.Text.Trim()); Settings.Put("read", read.IsChecked == true ? "on" : "off"); Settings.Put("sayModel", sayModel.Text.Trim().Replace("\"", "")); Settings.Put("folder", place);
    try { Settings.Save(); Settings.AtLogin = login.IsChecked == true; }
    catch (Exception error) { problem.Text = "저장하지 못했습니다: " + error.Message; return; }
    KeyHook.Use(Shortcut.Saved);
    if (headset.IsChecked != Headset.On)
      try { Headset.Turn(headset.IsChecked == true); }
      catch (Exception error) { headset.IsChecked = Headset.On; problem.Text = "다른 설정은 저장했습니다. 헤드폰: " + error.Message; return; }
    Shut();
    if (Saved != null) Saved();
  }
}
