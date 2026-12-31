// 에이전트가 승인이나 답을 기다리면 화면 전체에 띄우고, 그 자리에서 답하게 한다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Json = System.Collections.Generic.Dictionary<string, object>;

enum Kind { Text, Head, Radio, Check, Box }
class Item { public Kind Kind; public string Text = "", Group = "", Title = "", Value = ""; public bool On, Number; }

// 답을 기다리는 도구 호출 하나. 내용은 omp 세션 기록에서 읽는다.
class Question {
  public long Pane;
  public string Session, File, Id;
  public bool Approval;
  public Local Agent; // Tern 없이 직접 띄운 omp의 질문. 아니면 null
  public string Method;
  public Json Input; // Claude Code가 허락을 구한 도구의 입력
  public bool Whole; // 양식의 모든 칸을 그대로 돌려줄 수 있다
  public List<Item> Items = new List<Item>();

  // 기록의 끝에서부터 아직 끝나지 않은 승인 요청이나 질문을 찾는다. 없으면 null.
  public static Question Load(long pane, string session, string file) {
    var done = new HashSet<string>();
    string approval = null, reason = "";
    foreach (var line in Tail(file).Reverse()) {
      if (!line.Contains("tool_approval_re") && !line.Contains("\"toolResult\"") && !line.Contains("\"toolCall\"")) continue;
      Json entry;
      try { entry = Core.Parse(line) as Json; } catch (ArgumentException) { continue; }
      if (entry == null) continue;
      if (entry.ContainsKey("data") && entry["data"] is Json) {
        var data = (Json)entry["data"];
        var id = Follower.Get(data, "toolCallId");
        if (Follower.Get(entry, "customType") == "tool_approval_resolved") done.Add(id);
        else if (Follower.Get(entry, "customType") == "tool_approval_requested" && !done.Contains(id)) { approval = id; reason = Follower.Get(data, "reason"); }
        continue;
      }
      var message = entry.ContainsKey("message") ? entry["message"] as Json : null;
      if (message == null) continue;
      if (Follower.Get(message, "role") == "toolResult") { done.Add(Follower.Get(message, "toolCallId")); continue; }
      var calls = (message["content"] as object[] ?? new object[0]).OfType<Json>().Where(p => Follower.Get(p, "type") == "toolCall").ToList();
      if (calls.Count == 0) continue;
      var call = calls.FirstOrDefault(c => approval != null ? Follower.Get(c, "id") == approval : Follower.Get(c, "name") == "ask" && !done.Contains(Follower.Get(c, "id")));
      if (call == null) return null; // 기다리는 것은 언제나 마지막 도구 호출이다
      var args = call["arguments"] as Json ?? new Json();
      var question = new Question { Pane = pane, Session = session, File = file, Id = Follower.Get(call, "id"), Approval = approval != null };
      if (approval == null) question.Items = Sheet.Read(Follower.Get(args, "html"));
      else {
        question.Add(Kind.Head, Follower.Get(args, "i") != "" ? Follower.Get(args, "i") : Follower.Get(call, "name") + " 실행");
        foreach (var arg in args) if (arg.Key != "i") { var value = arg.Value as string ?? Core.Dump(arg.Value); question.Add(Kind.Text, value.Length > 1500 ? value.Substring(0, 1500) + "\n… (잘림: 전체는 F2로 확인)" : value); }
        if (reason != "") question.Add(Kind.Text, "묻는 이유: " + reason);
        question.Items.Add(new Item { Kind = Kind.Radio, Group = "approval", Text = "승인" });
        question.Items.Add(new Item { Kind = Kind.Radio, Group = "approval", Text = "거부" });
      }
      return question;
    }
    return null;
  }
  void Add(Kind kind, string text) { Items.Add(new Item { Kind = kind, Text = text }); }
  public bool Pending() { var now = Load(Pane, Session, File); return now != null && now.Id == Id; }
  // 승인 요청이 어떻게 끝났는가. 아직이면 null.
  public bool? Approved() {
    var line = Tail(File).LastOrDefault(l => l.Contains("\"tool_approval_resolved\"") && l.Contains(Id));
    return line == null ? (bool?)null : line.Contains("\"approved\":true");
  }
  // 다른 도구와 함께 부른 질문이 아직 열려 있는가. 그 도구가 도는 동안 Tern은 일하는 중이라고만 한다.
  public static bool Open(string file) {
    try {
      if (!System.IO.File.Exists(file)) return false; // omp가 아니거나 갓 열어 아직 기록이 없다
      var lines = Tail(file, 256 << 10);
      var at = Array.FindLastIndex(lines, l => l.Contains("\"tool_execution_start\"") && l.Contains("\"toolName\":\"ask\""));
      if (at < 0) return false;
      var id = Regex.Match(lines[at], "\"toolCallId\":\"([^\"]+)\"").Groups[1].Value;
      // 새로 온 말이나 답이 뒤에 있으면 끝난 질문이다
      return !lines.Skip(at + 1).Any(l => l.Contains("\"role\":\"toolResult\"") && l.Contains(id) || l.Contains("\"role\":\"user\"") || l.Contains("\"role\":\"assistant\""));
    } catch (IOException) { return false; }
  }
  static string[] Tail(string file, int most = 4 << 20) {
    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
      stream.Position = Math.Max(0, stream.Length - most);
      using (var reader = new StreamReader(stream, Encoding.UTF8)) return reader.ReadToEnd().Split('\n');
    }
  }
}

// omp의 ask 양식(HTML)을 줄 목록으로 바꾼다. 그림과 도표는 이름만 남긴다.
static class Sheet {
  static string Attr(string tag, string name) { return WebUtility.HtmlDecode(Regex.Match(tag, @"\s" + name + @"\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase).Groups[1].Value); }
  static bool Has(string tag, string name) { return Regex.IsMatch(tag, @"\s" + name + @"(\s|=|/?>)", RegexOptions.IgnoreCase); }

  public static List<Item> Read(string html) {
    var items = new List<Item>();
    html = Regex.Replace(html, @"<(svg|script|style)\b.*?</\1>", "[그림: F2로 확인]", RegexOptions.Singleline | RegexOptions.IgnoreCase);
    var deck = Regex.Match(html, @"<booldeck[^>]*>").Value;
    var text = new StringBuilder();
    string title = "", card = null, select = null;
    Item field = null; // 지금 글을 받고 있는 칸
    var pre = false;
    Action flush = () => {
      var words = pre ? text.ToString().Trim('\n') : Regex.Replace(text.ToString(), @"\s+", " ").Trim();
      text.Clear();
      if (words == "") return;
      if (field != null && field.Kind == Kind.Box) field.Title = field.Title == "" ? words : field.Title;
      else if (field != null) field.Text = (field.Text + " " + words).Trim();
      else { items.Add(new Item { Kind = Kind.Text, Text = words }); title = words; }
    };
    foreach (Match token in Regex.Matches(html, @"<[^>]+>|[^<]+")) {
      var tag = token.Value;
      if (tag[0] != '<') { text.Append(WebUtility.HtmlDecode(tag)); continue; }
      var name = Regex.Match(tag, @"^</?\s*([a-zA-Z0-9]+)").Groups[1].Value.ToLower();
      var end = tag.StartsWith("</");
      if (Regex.IsMatch(name, "^(b|i|em|strong|code|span|a|small|kbd)$")) continue;
      if (name == "td" || name == "th") { text.Append(end ? "   " : ""); continue; }
      if (name == "img") { text.Append("[그림: " + Attr(tag, "alt") + "]"); continue; }
      if (name == "input") {
        var type = Attr(tag, "type").ToLower();
        if (type == "hidden" || type == "submit") continue;
        var before = Regex.Replace(text.ToString(), @"\s+", " ").Trim();
        text.Clear();
        field = new Item { Kind = type == "radio" ? Kind.Radio : type == "checkbox" ? Kind.Check : Kind.Box, Group = Attr(tag, "name"), On = Has(tag, "checked"),
          Value = Has(tag, "value") ? Attr(tag, "value") : "on", Number = type == "number" || type == "range" };
        field.Title = field.Kind == Kind.Box ? before : title;
        field.Text = field.Kind == Kind.Box ? Attr(tag, "value") : before;
        items.Add(field);
        continue;
      }
      if (name == "textarea" && !end) { var before = text.ToString().Trim(); text.Clear(); field = null; items.Add(field = new Item { Kind = Kind.Box, Group = Attr(tag, "name"), Title = before != "" ? before : title }); continue; }
      if (name == "textarea") { field.Text = text.ToString().Trim(); text.Clear(); field = null; continue; }
      flush();
      if (name == "pre") pre = !end;
      else if (Regex.IsMatch(name, "^(label|fieldset|p|div|li|br)$")) field = null;
      else if (name == "legend" || name[0] == 'h' && name.Length == 2) { if (end && items.Count > 0) items.Last().Kind = Kind.Head; }
      else if (name == "select") select = end ? null : Attr(tag, "name");
      else if (name == "option") { field = null; if (!end) items.Add(field = new Item { Kind = Kind.Radio, Group = select, Title = title, On = Has(tag, "selected"), Value = Has(tag, "value") ? Attr(tag, "value") : null }); }
      else if (name == "card" && !end) { card = Attr(tag, "name"); title = ""; }
      else if (name == "card") {
        var ask = items.Skip(items.FindLastIndex(i => i.Kind != Kind.Text) + 1).Select(i => i.Text).FirstOrDefault() ?? card;
        foreach (var side in new[] { Attr(deck, "yes") != "" ? Attr(deck, "yes") : "예", Attr(deck, "no") != "" ? Attr(deck, "no") : "아니요" })
          items.Add(new Item { Kind = Kind.Radio, Group = card, Title = ask, Text = side });
      }
    }
    flush();
    items.Add(new Item { Kind = Kind.Box, Group = "", Title = "직접 쓰기" });
    return items;
  }

  // 고른 것을 HTML 양식이 보내는 모양으로: 이름마다 값 하나, 여러 개 고르는 칸은 값 목록
  public static Json Data(List<Item> items) {
    var data = new Json();
    foreach (var group in items.Where(i => i.Kind > Kind.Head && i.Group != "").GroupBy(i => i.Group)) {
      var all = group.ToList();
      var on = all.Where(i => i.On).Select(i => (object)(i.Value ?? i.Text)).ToArray();
      double number;
      if (all[0].Kind == Kind.Box) {
        if (!all[0].Number) data[group.Key] = all[0].Text;
        else if (double.TryParse(all[0].Text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number)) data[group.Key] = number;
      }
      else if (all[0].Kind == Kind.Check && all.Count > 1) data[group.Key] = on;
      else if (on.Length > 0) data[group.Key] = on[0];
    }
    return data;
  }
  // 고른 것을 에이전트가 읽을 한 줄로
  public static string Answer(List<Item> items) {
    var parts = new List<string>();
    foreach (var group in items.Where(i => i.Kind > Kind.Head).GroupBy(i => i.Kind == Kind.Box && i.Group == "" ? "\n" : i.Group)) {
      var all = group.ToList();
      var title = all[0].Title != "" ? all[0].Title : all[0].Group;
      if (all[0].Kind == Kind.Box) { if (all[0].Text.Trim() != "") parts.Add(title + ": " + all[0].Text.Trim()); }
      else if (all.Count == 1) parts.Add(all[0].Text + ": " + (all[0].On ? "예" : "아니요"));
      else parts.Add(title + ": " + (all.Any(i => i.On) ? string.Join(", ", all.Where(i => i.On).Select(i => i.Text)) : "고르지 않음"));
    }
    return string.Join(" / ", parts);
  }
}

class Prompt : Float {
  public event Action<Question, string, bool> Answered; // 질문, 답, 승인 여부
  static readonly List<Question> queue = new List<Question>();
  public static bool Asks(string session) { return queue.Any(q => q.Session == session); }
  static readonly Dictionary<long, string> states = new Dictionary<long, string>();
  // Tern이 알려 준 상태: working, waiting_input, idle, exited. 모르면 빈 글
  public static string State(long pane) { string state; return states.TryGetValue(pane, out state) ? state : ""; }
  readonly ScrollViewer view = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, Focusable = false, VerticalAlignment = VerticalAlignment.Center };
  readonly List<Tuple<Item, Border, TextBox>> rows = new List<Tuple<Item, Border, TextBox>>();
  Question now;
  int at;
  DateTime quiet; // 치던 글이 답으로 들어가지 않게, 1초 동안 손을 멈춰야 키를 받는다
  bool ready;

  public Prompt() : base(true) {
    Background = new SolidColorBrush(Color.FromArgb(0xF4, 0x0D, 0x12, 0x18));
    Content = view;
    Chase(true, () => view.MaxHeight = Height - 80);
    PreviewKeyDown += (s, e) => { e.Handled = Press(e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key, e.Key == Key.ImeProcessed); };
    Deactivated += delegate { if (now != null) Later(); };
    new Thread(Watch) { IsBackground = true }.Start();
    Local.Asked += question => Dispatcher.BeginInvoke((Action)(() => Ask(question)));
    Local.Dropped += id => Dispatcher.BeginInvoke((Action)(() => {
      queue.RemoveAll(q => q.Id == id);
      if (now != null && now.Id == id) { Shut(); if (!Calm.On) Next(); }
    }));
  }
  public bool Waiting { get { return queue.Count > 0; } }
  public bool Writing { get { return now != null && !now.Approval && rows.Count > 0; } }
  public string[] Target { get { return new[] { now.Pane.ToString(), now.Session }; } }

  // Tern의 목록을 2초마다 읽는다. 상태를 알려 주는 신호(tern events)는 하위 작업을 기다리는 에이전트를 쉬는 중이라고 해서 쓰지 않는다(1.0.7).
  void Watch() {
    var known = new Dictionary<long, string>();
    while (true) {
      if (!Settings.Direct) try {
        var now = Core.States().Result;
        foreach (var gone in known.Keys.Where(p => !now.ContainsKey(p)).ToList()) now[gone] = "exited";
        foreach (var one in now) {
          string old;
          if (known.TryGetValue(one.Key, out old) && old == one.Value) continue;
          long pane = one.Key; var state = one.Value;
          Dispatcher.BeginInvoke((Action)(() => Changed(pane, state)));
        }
        known = now;
      } catch (Exception) { } // Tern이 꺼져 있거나 다시 켜지는 중
      Thread.Sleep(2000);
    }
  }
  async void Changed(long pane, string state) {
    if (Settings.Direct) return;
    string old;
    states.TryGetValue(pane, out old);
    states[pane] = state;
    if (state == "working" && old != state) Board.One.Attend(pane, () => states[pane] == "working");
    if (state != "waiting_input") {
      queue.RemoveAll(q => q.Pane == pane);
      if (now != null && now.Pane == pane) { Shut(); if (!Calm.On) Next(); }
      return;
    }
    Question question = null;
    for (var i = 0; i < 6 && question == null && states[pane] == "waiting_input"; i++) { // 기록은 조금 늦게 적힌다
      try { question = await Core.Asked(pane); } catch (Exception) { }
      if (question == null) await Task.Delay(400);
    }
    if (states[pane] != "waiting_input") return;
    if (question == null) { // omp가 아니거나 기록을 읽을 수 없다
      question = new Question { Pane = pane, Session = "에이전트", Id = pane.ToString() };
      question.Items.Add(new Item { Kind = Kind.Head, Text = "여기서는 답할 수 없는 질문입니다. Enter를 누르면 Tern에서 엽니다." });
    }
    if (!queue.Any(q => q.Id == question.Id)) Ask(question);
  }
  void Ask(Question question) {
    queue.Add(question);
    Sound.Play("ask");
    if (!IsVisible && !Calm.On) Open();
  }
  // 방해금지를 켜면 떠 있던 질문을 치우고, 끄면 밀린 질문을 띄운다
  public void Hush() {
    if (Calm.On) { if (now != null) Shut(); }
    else if (!IsVisible) Next();
  }
  void Next() { if (queue.Count > 0) Open(); }

  public void Open() {
    now = queue[0];
    ready = false;
    quiet = DateTime.MaxValue; // 화면에 다 그려진 뒤부터 센다
    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, (Action)(() => quiet = DateTime.UtcNow));
    Build();
    Fit(true);
    view.MaxHeight = Height - 80;
    Take();
    Move(now.Approval || rows.Count == 0 ? -1 : Math.Max(0, rows.FindIndex(r => r.Item1.On)));
  }
  void Shut() {
    now = null;
    Return();
  }
  // 창만 치운다. 질문은 남아 있다.
  public void Put() { Shut(); }
  void Later() {
    var session = now.Session;
    Shut();
    new Card(Look.Error, session, "답을 기다리고 있습니다", "키를 짧게 누르면 다시 열립니다", 6000);
  }
  public void Draft(string text) {
    var box = rows.Last().Item3;
    if (box == null) return;
    box.Text = (box.Text + " " + text).Trim();
    ready = true;
    Move(rows.Count - 1);
  }

  void Build() {
    rows.Clear();
    var hue = Hue(now.Session);
    var all = new StackPanel { Width = 820 };
    all.Children.Add(Row(Hold(Band(now.Session), Target), Gap(Text(now.Approval ? "승인해 주세요" : "답해 주세요", 28, Fore, true), 20)));
    var group = "";
    foreach (var item in now.Items) {
      var row = item;
      if (item.Kind <= Kind.Head) {
        var words = Lines(item.Text, item.Kind == Kind.Head ? 24 : 18, Fore, 30);
        words.MaxWidth = 820;
        if (item.Kind == Kind.Head) words.FontWeight = FontWeights.Bold;
        all.Children.Add(Gap(words, 0, item.Kind == Kind.Head ? 26 : 12));
        continue;
      }
      TextBox box = null;
      UIElement inside;
      if (item.Kind == Kind.Box) {
        box = new TextBox { Text = item.Text, FontSize = 20, Foreground = Fore, CaretBrush = hue, Background = Brushes.Transparent, BorderThickness = new Thickness(0), TextWrapping = TextWrapping.Wrap, MaxLines = 5, Width = 780 };
        InputMethod.SetPreferredImeState(box, InputMethodState.On);
        InputMethod.SetPreferredImeConversionMode(box, ImeConversionModeValues.Native);
        var index = rows.Count;
        box.TextChanged += delegate { row.Text = box.Text; };
        box.GotKeyboardFocus += delegate { if (at != index) Move(index); };
        all.Children.Add(Gap(Text(item.Title, 15, Dim), 0, 18, 0, 4));
        inside = box;
      }
      else inside = Text("", 20, Fore);
      var border = new Border { Padding = new Thickness(16, 9, 16, 9), Child = inside, Cursor = Cursors.Hand };
      if (item.Kind != Kind.Box) {
        var index = rows.Count;
        border.MouseLeftButtonUp += delegate { ready = true; Move(index); Toggle(); if (now != null && now.Approval) Send(); };
      }
      all.Children.Add(Gap(border, 0, group == item.Group ? 3 : 12));
      group = item.Group;
      rows.Add(Tuple.Create(item, border, box));
    }
    all.Children.Add(Gap(Text((now.Approval ? "↑ ↓ 고르기  ·  Enter 보내기  ·  Esc 나중에"
      : "↑ ↓ 옮기기  ·  Space 고르기  ·  Enter 다음 / 보내기  ·  키를 누른 채 말해도 됩니다  ·  Esc 나중에") + (now.Agent == null ? "  ·  F2 Tern에서 보기" : ""), 15, Dim), 0, 26));
    view.Content = all;
  }
  void Move(int index) {
    at = index;
    for (var i = 0; i < rows.Count; i++) {
      var item = rows[i].Item1;
      var here = i == at;
      if (item.Kind == Kind.Box) { rows[i].Item2.Background = Ink; rows[i].Item2.BorderBrush = here ? Hue(now.Session) : Gray; rows[i].Item2.BorderThickness = new Thickness(0, 0, 0, 2); continue; }
      var words = (TextBlock)rows[i].Item2.Child;
      Tint(rows[i].Item2, here ? Hue(now.Session) : Ink);
      words.Foreground = here ? Dark : Fore;
      words.FontWeight = here || item.On ? FontWeights.Bold : FontWeights.Normal;
      words.Text = (now.Approval ? "" : item.Kind == Kind.Radio ? (item.On ? "●  " : "○  ") : item.On ? "☑  " : "☐  ") + item.Text;
    }
    if (at < 0) { Focusable = true; Focus(); return; }
    rows[at].Item2.BringIntoView();
    if (rows[at].Item3 != null) { rows[at].Item3.Focus(); rows[at].Item3.CaretIndex = rows[at].Item3.Text.Length; }
    else { Focusable = true; Focus(); }
  }
  void Toggle() {
    var item = rows[at].Item1;
    if (item.Kind == Kind.Check) item.On = !item.On;
    else if (item.Kind == Kind.Radio) foreach (var row in rows) if (row.Item1.Kind == Kind.Radio && row.Item1.Group == item.Group) row.Item1.On = row.Item1 == item;
    Move(at);
  }
  bool Press(Key key, bool composing) {
    if (!ready) {
      var wait = (DateTime.UtcNow - quiet).TotalMilliseconds < 1000;
      quiet = DateTime.UtcNow;
      if (wait) return true;
      ready = true;
    }
    if (composing) return false; // 한글을 짜 맞추는 중
    var box = at >= 0 ? rows[at].Item3 : null;
    if (key == Key.Escape) Later();
    else if (key == Key.F2) Visit();
    else if (key == Key.Down || key == Key.Tab && Keyboard.Modifiers != ModifierKeys.Shift) Move(Math.Min(at + 1, rows.Count - 1));
    else if (key == Key.Up || key == Key.Tab) Move(Math.Min(Math.Max(at - 1, 0), rows.Count - 1));
    else if (key == Key.Space && box == null && at >= 0) Toggle();
    else if (key == Key.Enter) {
      if (rows.Count == 0) Visit();
      if (at < 0) return true;
      if (rows[at].Item1.Kind == Kind.Radio) Toggle();
      var group = rows[at].Item1.Group;
      var next = rows.FindIndex(at, r => r.Item1.Group != group);
      if (next < 0 || rows[next].Item1.Group == "") Send(); // 끝의 "직접 쓰기"는 건너뛴다
      else Move(Math.Max(next, rows.FindIndex(r => r.Item1.On && r.Item1.Group == rows[next].Item1.Group)));
    }
    else return box == null;
    return true;
  }
  void Send() {
    var question = now;
    queue.Remove(question);
    Shut();
    Answered(question, Sheet.Answer(question.Items), question.Items.Any(i => i.Group == "approval" && i.On && i.Text == "승인"));
    Next();
  }
  async void Visit() {
    if (now.Agent != null) return;
    var pane = now.Pane;
    now = null;
    Leave();
    try { await Core.Visit(pane, Core.Screen); } catch (Exception error) { new Card(Look.Error, "", error.Message, "", 6000); }
  }
}
