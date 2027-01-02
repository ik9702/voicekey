// 정한 키(처음에는 Copilot 키): 길게 누르고 말하면 떠 있는 답변의 에이전트에게, 없으면 고른 Tern 세션의 에이전트에게 바로 보낸다. 짧게 누르면 세션을 고르고 타자로 보내는 창. 답변이 떠 있으면 거기에 이어 쓰고, 한 번 더 누르면 답변까지 닫는다.
// 누른 채 Esc = 취소. 받아쓴 글은 2초 보여 준 뒤 보내며, 그동안 Esc를 누르면 보내지 않고 입력칸에 남긴다. 진행 상황과 답변(omp만)을 그리는 일은 View.cs가 한다. 빌드와 설치는 build.sh.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Json = System.Collections.Generic.Dictionary<string, object>;

[assembly: System.Reflection.AssemblyVersion("1.9.0")] // 배포할 때 태그(v1.6.0)와 같게 올린다. 다르면 업데이트가 받은 파일을 거절한다.

// Group은 Tern 세션 이름, Session은 그 안에서 이 에이전트만의 이름("세션 이름" 또는 "세션 이름 번호")
class Agent { public string Session, Group, Title, Program; public long Id; }

static class Core {
  static readonly string TargetFile = Path.Combine(Application.StartupPath, "target.txt"); // "블록ID<탭>세션 이름"
  static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };

  // 고른 에이전트. 기본 에이전트를 정해 두었으면 마지막에 말을 건 에이전트이기도 하다(Use). null이면 기본 에이전트(Settings.Ask)에게 보낸다. 정해 두지 않았으면 Home 세션에 새 에이전트를 열어 거기로 보내고, 그 에이전트가 고른 것이 된다.
  public static string[] Target() {
    var parts = File.Exists(TargetFile) ? File.ReadAllText(TargetFile).Split('\t') : new string[0];
    return parts.Length == 2 ? parts : null;
  }
  // 세션마다 맨 끝에 있는 "새 에이전트" 칸. 블록 ID가 0이고 이름은 세션 이름 뒤에 이것을 붙인다.
  const string Another = " · 새 에이전트";
  public static bool Opens(string[] target) { return target == null || target[0] == "0"; }
  // 고르는 창에 나오는 순서. null은 새 세션. 기본 에이전트를 정해 두었으면 새 세션 대신 그 에이전트가 맨 앞이고, 아직 없으면 null이 그 자리다.
  public static List<Agent> Choices(List<Agent> agents) {
    var ask = agents.FirstOrDefault(a => a.Session == Settings.Ask);
    var all = new List<Agent> { ask == null ? null : new Agent { Id = ask.Id, Session = ask.Session, Group = "", Title = ask.Title, Program = ask.Program } };
    foreach (var session in agents.GroupBy(a => a.Group)) {
      all.AddRange(session.Where(a => a != ask));
      if (!Settings.Direct) all.Add(new Agent { Group = session.Key, Session = session.Key + Another, Title = session.Key + " 세션에 새 에이전트를 엽니다" });
    }
    return all;
  }
  // 에이전트마다 마지막으로 말을 건 때. 한 줄에 "때<탭>이름".
  static readonly string UsedFile = Path.Combine(Application.StartupPath, "used.txt");
  static readonly Dictionary<string, long> used = File.Exists(UsedFile) ? File.ReadAllLines(UsedFile).Select(l => l.Split(new[] { '\t' }, 2)).ToDictionary(p => p[1], p => long.Parse(p[0])) : new Dictionary<string, long>();
  static long Used(Agent agent) { long when; return agent == null ? long.MaxValue : agent.Id == 0 ? -1 : used.TryGetValue(agent.Session, out when) ? when : 0; }
  public static void Use(string session, DateTime when) {
    long before;
    if (used.TryGetValue(session, out before) && before >= when.Ticks) return;
    used[session] = when.Ticks;
    File.WriteAllLines(UsedFile, used.Select(u => u.Value + "\t" + u.Key));
    // 다음에 키를 누르면 여기로 간다. 음성 에이전트는 헤드폰으로 말할 때의 것이라 뺀다.
    if (Settings.Ask == "" || session == Settings.Say || used.Any(u => u.Key != Settings.Say && u.Value > when.Ticks)) return;
    if (session == Settings.Ask) File.Delete(TargetFile); else File.WriteAllText(TargetFile, "\t" + session);
  }
  // 마지막에 쓴 세션부터, 한 세션 안에서도 마지막에 쓴 에이전트부터. "새 세션"은 맨 앞, "새 에이전트" 칸은 그 세션의 맨 끝이다.
  public static List<Agent> Recent(List<Agent> agents) {
    return agents.GroupBy(a => a == null ? "" : a.Group).OrderByDescending(g => g.Key == "" ? long.MaxValue : g.Max(a => Used(a))).SelectMany(g => g.OrderByDescending(a => Used(a))).ToList();
  }
  static string[] opened; // 새로 여는 칸으로 방금 연 에이전트. 사용자가 다시 고르면 비운다.
  static Task ready; // opened가 말을 받을 수 있게 되면 끝난다
  static readonly SemaphoreSlim opening = new SemaphoreSlim(1);
  public static void Choose(Agent agent) {
    opened = null;
    if (agent == null) File.Delete(TargetFile);
    else File.WriteAllText(TargetFile, agent.Id + "\t" + agent.Session);
  }

  public static object Parse(string json) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json); }
  static IEnumerable<Json> List(object of, string key) { return ((object[])((Json)of)[key]).Cast<Json>(); }

  public static string Dump(object value) { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(value); }

  // 설치된 곳이나 PATH에서 찾는다. 없으면 null.
  public static string TernPath {
    get {
      return new[] { @"%LOCALAPPDATA%\Programs\Tern", @"%ProgramFiles%\Tern" }.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
        .Select(folder => Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')).TrimEnd('\\') + @"\tern.com").FirstOrDefault(File.Exists);
    }
  }
  public static ProcessStartInfo TernStart(string args) {
    var path = TernPath;
    if (path == null) throw new Exception("Tern을 찾지 못했습니다. 먼저 설치해 주세요");
    return new ProcessStartInfo(path, args) {
      UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
      StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
  }
  static Task<string> Tern(string args) {
    return Task.Run(() => {
      using (var process = Process.Start(TernStart(args))) {
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new Exception(error.Result.Contains("no Tern is running") ? "Tern이 꺼져 있습니다" : error.Result.Trim());
        return output;
      }
    });
  }

  // 셸만 떠 있는 칸은 뺀다. 거기로 보내면 말한 내용이 명령으로 실행된다.
  public static async Task<List<Agent>> Agents() {
    if (Settings.Direct) return Local.List();
    var all = (from session in List(Parse(await Tern("ls --json")), "sessions")
               from tab in List(session, "tabs")
               from block in List(tab, "blocks")
               select new Agent { Session = Label(session, tab), Group = (string)session["name"], Title = (string)block["title"], Id = Convert.ToInt64(block["id"]) }).ToList();
    var shells = await Task.WhenAll(all.Select(async agent => {
      try { return Convert.ToUInt32(((Json)((Json)Parse(await Tern("process " + agent.Id + " --json")))["child"])["pid"]); }
      catch { return 0u; } // 파일 블록이거나 방금 닫힌 칸
    }));
    // "foreground"는 에이전트가 도구를 쓰는 동안 그 자식을 가리키므로, 칸의 프로세스 아래를 모두 본다.
    var children = await Task.Run(() => {
      using (var query = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId, Name FROM Win32_Process"))
        return query.Get().Cast<ManagementBaseObject>().ToLookup(p => (uint)p["ParentProcessId"],
          p => new KeyValuePair<uint, string>((uint)p["ProcessId"], (string)p["Name"]));
    });
    for (var i = 0; i < all.Count; i++) all[i].Program = shells[i] == 0 ? null : FindAgent(shells[i], children);
    var agents = all.Where(agent => agent.Program != null).ToList();
    Number(agents);
    return agents;
  }
  // 한 세션에 직접 연 에이전트가 여럿이면 둘째부터 번호를 붙인다. 탭에 이미 붙은 번호가 먼저다.
  public static void Number(List<Agent> agents) {
    var used = new HashSet<string>();
    foreach (var agent in agents.OrderBy(a => a.Session == a.Group)) {
      for (var i = 2; !used.Add(agent.Session); i++) agent.Session = agent.Group + " " + i;
      groups[agent.Session] = agent.Group;
    }
  }
  static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> groups = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
  // 이 이름의 에이전트가 있는 세션. 아직 모르면 이름 그대로.
  public static string Group(string name) {
    string group;
    return name.EndsWith(Another) ? name.Substring(0, name.Length - Another.Length) : groups.TryGetValue(name, out group) ? group : name;
  }
  static string FindAgent(uint root, ILookup<uint, KeyValuePair<uint, string>> children) {
    var seen = new HashSet<uint> { root };
    var queue = new Queue<uint>(seen);
    while (queue.Count > 0)
      foreach (var child in children[queue.Dequeue()]) {
        if (Regex.IsMatch(child.Value, @"^(omp|claude|codex)\.exe$", RegexOptions.IgnoreCase)) return child.Value.ToLowerInvariant();
        if (seen.Add(child.Key)) queue.Enqueue(child.Key);
      }
    return null;
  }

  public const string Narrate = "사용자는 채팅창을 보지 않고 작은 알림창으로 진행 상황만 본다. 도구를 쓰는 일이면 단계가 바뀔 때마다 지금 무엇을 왜 하는지 쉬운 한국어 한 문장으로 먼저 알린다. 코드, 파일 경로, 명령어는 그 문장에 넣지 않는다. 도구의 i 값도 짧은 한국어로 적는다. 마지막 답은 결론 한 문장으로 시작하고, 사용자가 더 읽거나 정할 것이 없으면 그 한 문장으로 끝낸다.";
  // 음성 에이전트에게만 덧붙인다.
  const string Spoken = " 너는 음성 전용 에이전트다. 사용자의 말은 받아쓴 것이라 틀린 글자가 있다. 문맥으로 알아듣고, 뜻이 크게 갈릴 때만 한 문장으로 되묻는다. 답은 귀로 들어도 알아듣게 한두 문장으로 하고, 표, 목록, 코드, 링크는 달라고 할 때만 쓴다. 파일 이름, 기호, 숫자는 말하듯 풀어 쓴다. 아는 것은 도구 없이 바로 답한다. 오래 걸릴 일은 무엇을 할지 한 문장으로 먼저 알리고 한다.";
  public static string Home { get { return Settings.Home; } }
  // 한 세션에 연 에이전트들을 구분하는 이름. 탭에 붙인 이름이 있으면 그것이다. SendNew가 연 탭에는 "세션 이름 번호"가 붙어 있다.
  static string Label(Json session, Json tab) {
    var own = tab["name"] as string;
    return string.IsNullOrEmpty(own) ? (string)session["name"] : own;
  }
  // target이 null이면 Home 세션의 정해 둔 폴더에, 아니면 그 세션에 그 세션이 쓰는 폴더로 연다.
  // named: 닫혀 있던 기본 에이전트나 음성 에이전트의 이름. 같은 이름으로 다시 연다.
  static async Task<Follower> SendNew(string[] target, string text, string named = null) {
    var Home = target == null ? Core.Home : Group(target[1]);
    var home = List(Parse(await Tern("ls --json")), "sessions").FirstOrDefault(s => (string)s["name"] == Home);
    var names = home == null ? new List<string>() : List(home, "tabs").SelectMany(t => List(t, "blocks").Select(b => Label(home, t))).ToList();
    var number = Math.Max(2, names.Count(n => n == Home) + 1); // 앞 번호는 원래 있던 에이전트들의 것이다
    while (names.Contains(Home + " " + number)) number++;
    var fixedName = target == null ? named ?? Settings.Ask : "";
    var asked = fixedName != "";
    var name = asked ? fixedName : Home + " " + number;
    groups[name] = Home;
    var spoken = asked && name == Settings.Say;
    text = text.TrimStart('-', '@', ' '); // omp가 옵션이나 파일로 읽지 않게
    var follower = await Task.Run(() => new Follower(name, text));
    // 말에 든 $()나 ;가 명령으로 실행되지 않게 감싸는 일은 Tern이 한다.
    var used = target == null || home == null ? null : List(home, "tabs").SelectMany(t => List(t, "blocks")).Select(b => b["cwd"] as string).FirstOrDefault(Directory.Exists);
    var folder = (used ?? Settings.Folder).TrimEnd('\\');
    if (folder.EndsWith(":")) folder += "\\."; // "C:\"의 끝 \는 뒤 따옴표를 삼킨다
    var made = (Json)Parse(await Tern("new " + (home == null ? "session" : "tab") + " \"" + Home + "\" --json --cwd \"" + folder + "\" -- omp " + (spoken && Settings.Get("sayModel") != "" ? "--model \"" + Settings.Get("sayModel") + "\" " : "") + "--append-system-prompt \"" + Narrate + (spoken ? Spoken : "") + "\" \"" + text + "\""));
    await Tern("rename " + made["block"] + " \"" + follower.Session + "\"");
    var now = Target();
    if (asked) {
      opened = new[] { made["block"].ToString(), name };
      ready = Started(follower);
    } else if (target == null ? now == null : now != null && now.SequenceEqual(target)) { // 여는 사이에 사용자가 다른 세션을 골랐으면 그대로 둔다
      Choose(new Agent { Id = Convert.ToInt64(made["block"]), Session = follower.Session });
      opened = Target();
      ready = Started(follower);
    }
    return follower;
  }
  // omp가 켜지는 동안 넣은 글은 사라질 수 있어서, 첫 말이 기록에 적힐 때까지 기다린다.
  static async Task Started(Follower follower) {
    for (var i = 0; i < 100 && !follower.Found; i++) await Task.Delay(200);
  }

  // 답변을 따라갈 Follower를 돌려준다. 기록 형식을 모르는 codex는 null.
  public static async Task<Follower> Send(string[] target, string text) {
    text = Regex.Replace(text, @"\s+", " ").Replace('"', '\'').TrimEnd('\\');
    if (Settings.Direct) return await Local.Send(target, text);
    if (target == null && Settings.Ask != "") target = new[] { "", Settings.Ask };
    if (Opens(target)) {
      // 앞서 한 말이 새 에이전트를 여는 동안 이어서 말했으면 그 에이전트로 보낸다.
      await opening.WaitAsync();
      try {
        if (opened == null || Settings.Ask != "") return await SendNew(target, text);
        target = opened;
      } finally { opening.Release(); }
    }
    if (opened != null && opened[1] == target[1]) await ready;
    var agents = await Agents();
    // Tern을 다시 켜서 ID가 바뀌었으면 이름으로 찾는다.
    var to = agents.FirstOrDefault(a => a.Id.ToString() == target[0])
      ?? agents.FirstOrDefault(a => a.Session == target[1]);
    if (to == null && target[1] != "" && (target[1] == Settings.Ask || target[1] == Settings.Say)) return await SendNew(null, text, target[1]); // 닫았으면 같은 이름으로 새로 연다
    if (to == null && target[1].StartsWith(Home + " ")) { // 우리가 연 에이전트를 닫았으면 새로 연다
      var now = Target();
      if (now != null && now[0] == target[0]) Choose(null);
      return await Send(null, text);
    }
    if (to == null) throw new Exception("'" + target[1] + "' 세션에 실행 중인 에이전트가 없습니다");
    // 질문 창이 떠 있을 때 Enter를 보내면 선택지를 골라 버린다. Tern 창이 없으면 이 상태는 알 수 없다.
    var state = await Shown(to.Id);
    if (state != null && (string)state["state"] == "waiting_input")
      throw new Exception("'" + to.Session + "' 세션이 질문에 대한 답을 기다리는 중입니다");
    var follower = to.Program != "codex.exe" ? await Task.Run(() => new Follower(to.Session, text)) : null;
    var view = Path.Combine(Calm.Views, to.Id.ToString());
    if (!File.Exists(view) || !Process.GetProcessesByName("omp").Any(p => p.Id.ToString() == File.ReadAllText(view))) {
      await Tern("send " + to.Id + " paste \"" + text + "\"");
      await Tern("send " + to.Id + " keys Enter");
      return follower;
    }
    // omp가 하위 에이전트를 보여 주는 동안 입력창은 그 하위 에이전트의 것이다. 확장이 본체에 넣고 이 파일을 지운다.
    var say = view + ".say";
    File.WriteAllText(say + ".new", text);
    File.Delete(say);
    File.Move(say + ".new", say);
    for (var i = 0; i < 30 && File.Exists(say); i++) await Task.Delay(100);
    if (!File.Exists(say)) return follower;
    File.Delete(say);
    throw new Exception("Tern이 '" + to.Session + "'의 하위 에이전트를 보여 주고 있어 전하지 못했습니다. 본체 화면으로 돌아간 뒤 다시 보내 주세요");
  }

  // 이 칸에 무엇을 보내기 전에 거친다. Tern이 다시 켜질 때 창과 데몬이 같은 번호의 칸을 따로 띄우면 "send"는 창에 보이지 않는 데몬 쪽으로 간다.
  // "agents"의 pid는 창에 보이는 칸의 셸이고 "process"의 것은 데몬 쪽 셸이다. 창이 없으면 null.
  static async Task<Json> Shown(long pane) {
    var process = Tern("process " + pane + " --json");
    var state = ((object[])Parse(await Tern("agents --all-windows --json"))).Cast<Json>().FirstOrDefault(a => Convert.ToInt64(a["pane"]) == pane);
    var child = ((Json)Parse(await process))["child"] as Json;
    if (state != null && state["pid"] != null && child != null && Convert.ToInt64(state["pid"]) != Convert.ToInt64(child["pid"]))
      throw new Exception("이 에이전트가 Tern에서 둘로 갈라져 있어 보내지 않았습니다. Tern 창에 직접 말해 주세요");
    return state;
  }

  // 칸마다 에이전트의 상태. 다른 컴퓨터의 것은 기록을 읽을 수 없어서 뺀다.
  public static async Task<Dictionary<long, string>> States() {
    return ((object[])Parse(await Tern("agents --all-windows --json"))).Cast<Json>().Where(a => !a.ContainsKey("host") || Convert.ToInt64(a["host"]) == 0)
      .ToDictionary(a => Convert.ToInt64(a["pane"]), a => Follower.Get(a, "state") == "working" && Question.Open(Follower.Get(a, "omp_session_file")) ? "waiting_input" : Follower.Get(a, "state"));
  }

  // 이 칸의 에이전트가 기다리는 질문. 기록에서 찾지 못하면 null.
  public static async Task<Question> Asked(long pane) {
    var agents = Agents();
    var agent = ((object[])Parse(await Tern("agents --all-windows --json"))).Cast<Json>().FirstOrDefault(a => Convert.ToInt64(a["pane"]) == pane);
    var file = agent == null ? null : agent["omp_session_file"] as string;
    if (file == null) return null;
    var name = (await agents).Where(a => a.Id == pane).Select(a => a.Session).FirstOrDefault() ?? "에이전트";
    return await Task.Run(() => Question.Load(pane, name, file));
  }
  // 이 칸의 에이전트와 그 기록 파일. omp가 아니거나 다른 컴퓨터에서 돌면 null. 갓 연 에이전트의 기록은 첫 말 뒤에 생긴다.
  public static async Task<Tuple<Agent, string>> Locate(long pane) {
    for (var i = 0; i < 5; i++, await Task.Delay(1000)) {
      var state = ((object[])Parse(await Tern("agents --all-windows --json"))).Cast<Json>().FirstOrDefault(a => Convert.ToInt64(a["pane"]) == pane);
      if (state == null) return null;
      var file = state["omp_session_file"] as string;
      if (file == null || !File.Exists(file)) continue;
      var agent = (await Agents()).FirstOrDefault(a => a.Id == pane);
      return agent == null ? null : Tuple.Create(agent, file);
    }
    return null;
  }
  // 승인 창은 Enter가 승인, 아래 화살표 다음 Enter가 거부다. 정말 그렇게 처리됐는지 기록으로 확인한다.
  public static async Task Approve(Question question, bool yes) {
    await Shown(question.Pane);
    if (!await Task.Run(() => question.Pending())) throw new Exception("이미 처리된 요청입니다");
    if (!yes) await Tern("send " + question.Pane + " keys Down");
    await Tern("send " + question.Pane + " keys Enter");
    bool? result = null;
    for (var i = 0; i < 12 && result == null; i++) { await Task.Delay(300); result = await Task.Run(() => question.Approved()); }
    if (result == null) throw new Exception("답이 전달되지 않았습니다. Tern에서 확인해 주세요");
    if (result != yes) throw new Exception(result == true ? "거부하려 했지만 승인됐습니다. Tern에서 확인해 주세요" : "승인하려 했지만 거부됐습니다. Tern에서 확인해 주세요");
  }
  // 양식에는 밖에서 답을 넣을 수 없어서, 양식을 닫고 답은 이어지는 말로 보낸다.
  public static async Task CloseForm(Question question) {
    await Shown(question.Pane);
    for (var i = 0; i < 6; i++) {
      if (!await Task.Run(() => question.Pending())) { await Task.Delay(500); return; }
      await Tern("send " + question.Pane + " keys Escape");
      await Task.Delay(800);
    }
    throw new Exception("질문 창을 닫지 못했습니다. Tern에서 답해 주세요");
  }
  [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
  [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int how);
  [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
  [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, int which);
  delegate bool Each(IntPtr window, IntPtr extra);
  [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr extra);
  [StructLayout(LayoutKind.Sequential)] struct Box { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] struct Monitor { public int Size; public Box All, Work; public int Flags; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Box box);
  [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, int flags);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, int otherwise);
  [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point at, int otherwise);
  [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr screen, ref Monitor monitor);
  [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
  // 마우스가 있는 모니터
  public static IntPtr Screen { get { return MonitorFromPoint(Cursor.Position, 2); } }
  // ponytail: Tern 창이 여럿이면 맨 앞의 것을 고른다. 그 에이전트가 있는 창을 고르려면 창 제목을 세션 이름과 맞춰 본다.
  static IntPtr Window() {
    var ids = Process.GetProcessesByName("tern").Select(p => p.Id).ToList();
    var found = IntPtr.Zero;
    EnumWindows((window, extra) => {
      int owner;
      GetWindowThreadProcessId(window, out owner);
      if (!ids.Contains(owner) || !IsWindowVisible(window) || GetWindow(window, 4) != IntPtr.Zero || (GetWindowLong(window, -20) & 0x80) != 0) return true; // 대화 상자(OWNER)나 TOOLWINDOW
      found = window;
      return false;
    }, IntPtr.Zero);
    return found;
  }
  static void Bring(IntPtr window, IntPtr screen) {
    var was = SetThreadDpiAwarenessContext((IntPtr)(-4)); // 배율이 다른 모니터에서도 실제 픽셀로 잰다
    if (IsIconic(window)) ShowWindow(window, 9); // 최소화돼 있으면 되돌린다
    if (MonitorFromWindow(window, 2) != screen) {
      var large = IsZoomed(window);
      if (large) ShowWindow(window, 9); // 최대화한 채로는 옮겨지지 않는다
      var to = new Monitor { Size = Marshal.SizeOf(typeof(Monitor)) };
      Box box;
      if (GetMonitorInfo(screen, ref to) && GetWindowRect(window, out box)) {
        int width = Math.Min(box.Right - box.Left, to.Work.Right - to.Work.Left), height = Math.Min(box.Bottom - box.Top, to.Work.Bottom - to.Work.Top);
        SetWindowPos(window, IntPtr.Zero, (to.Work.Left + to.Work.Right - width) / 2, (to.Work.Top + to.Work.Bottom - height) / 2, width, height, 0x14); // NOZORDER, NOACTIVATE
      }
      if (large) ShowWindow(window, 3);
    }
    SetForegroundWindow(window);
    SetThreadDpiAwarenessContext(was);
  }
  public static async Task Visit(long pane, IntPtr screen) {
    await Tern("focus " + pane); // 창이 없어도 성공한다
    var window = Window();
    if (window == IntPtr.Zero) { // 창을 모두 닫아도 에이전트는 뒤에서 돈다
      Process.Start(new ProcessStartInfo(Path.ChangeExtension(TernPath, ".exe")) { WorkingDirectory = Path.GetDirectoryName(TernPath) }).Dispose();
      for (var i = 0; i < 50 && window == IntPtr.Zero; i++) { await Task.Delay(200); window = Window(); }
      if (window == IntPtr.Zero) throw new Exception("Tern 창을 열지 못했습니다");
      await Tern("focus " + pane);
    }
    await Task.Run(() => Bring(window, screen));
  }
  // Tern을 다시 켜서 ID가 바뀌었거나 모르면 이름으로 찾는다.
  public static async Task Visit(string[] target, IntPtr screen) {
    long pane;
    if (long.TryParse(target[0], out pane)) try { await Visit(pane, screen); return; } catch (Exception) { }
    var agent = (await Agents()).FirstOrDefault(a => a.Session == target[1]);
    if (agent == null) throw new Exception("'" + target[1] + "' 에이전트를 Tern에서 찾지 못했습니다");
    await Visit(agent.Id, screen);
  }

  // 이 기록을 쓰는 에이전트의 이름. 모르면 빈 글.
  public static async Task<string> Owner(string file) {
    if (Settings.Direct) return Local.Owner(file);
    var agents = Agents();
    var pane = ((object[])Parse(await Tern("agents --all-windows --json"))).Cast<Json>().Where(a => string.Equals(Follower.Get(a, "omp_session_file"), file, StringComparison.OrdinalIgnoreCase)).Select(a => Convert.ToInt64(a["pane"])).FirstOrDefault();
    return (await agents).Where(a => a.Id == pane).Select(a => a.Session).FirstOrDefault() ?? "";
  }

  // model이 null이면 설정한 모델
  public static async Task<string> Transcribe(byte[] wav, string model = null, CancellationToken stop = default(CancellationToken)) {
    var server = Settings.Dictation();
    if (server == null) throw new Exception("받아쓰기 서버가 없습니다. 트레이 아이콘의 설정에서 주소를 적어 주세요");
    var form = new MultipartFormDataContent();
    form.Add(new StringContent(model ?? server[2]), "\"model\"");
    form.Add(new StringContent(Settings.Language), "\"language\"");
    var audio = new ByteArrayContent(wav);
    audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
    form.Add(audio, "\"file\"", "\"voice.wav\"");
    var request = new HttpRequestMessage(HttpMethod.Post, server[0] + "/audio/transcriptions") { Content = form };
    if (server[1] != "") request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", server[1]);
    HttpResponseMessage response;
    try { response = await Http.SendAsync(request, stop); }
    catch (Exception) { throw new Exception("받아쓰기 서버에 연결되지 않습니다"); }
    var body = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode) throw new Exception("받아쓰기 실패 (" + (int)response.StatusCode + ")");
    var text = ((string)((Json)Parse(body))["text"]).Trim();
    return text.Any(char.IsLetterOrDigit) ? text : "";
  }
}

// omp나 Claude Code의 세션 기록에서 보낸 말을 찾아 그 뒤를 따라간다. 기록은 Tern 창이 없어도 쓰인다.
class Follower {
  static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
  public static readonly string Claude = Path.Combine(Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") ?? Path.Combine(Profile, ".claude"), "projects");
  public static readonly string[] Roots = { Path.Combine(Profile, ".omp", "agent", "sessions"), Claude };
  readonly Dictionary<string, long> read = new Dictionary<string, long>();
  string file; // 보낸 말이 적힌 기록. 앞선 작업에 밀려 있으면 아직 없다.
  public readonly string Session, Text;
  public readonly DateTime Sent; // UTC
  DateTime finished;
  readonly List<string> notes = new List<string>();
  public string Status = "", Answer;
  public string[] Steps = new string[0]; // 에이전트가 일하면서 적은 설명의 마지막 네 개. 끝이 지금 하는 일이다.
  public string Report; // 이번에 일하면서 한 말 전부. 답하면 비운다.
  public bool Working = true, Ended;
  public bool Waits; // 뒤에서 도는 작업이나 하위 에이전트가 끝나기를 기다린다
  public Follower[] Helpers = new Follower[0]; // 지금 일하고 있는 하위 에이전트
  readonly Dictionary<string, Follower> under = new Dictionary<string, Follower>();
  bool parked; // 답은 읽었고, 남은 하위 에이전트가 이 에이전트를 깨우기를 기다린다
  DateTime helped; // 기다리는 동안 하위 에이전트가 마지막으로 일하고 있던 때
  public string Suggest; // 이 답변에 이어 할 만한 말
  string turn; // 마지막 답변의 ID
  DateTime until;
  // 지금 하는 일. 에이전트가 적은 설명이 없으면 쓰고 있는 도구의 제목
  public string Now { get { return Steps.Length > 0 && !Status.StartsWith("질문") ? Steps.Last() : Status != "" ? Status : "생각 중…"; } }
  public bool Found { get { return file != null; } }
  public bool Lost { get { return file == null && Took.TotalSeconds > 30; } } // 한 말이 기록에 없다. 하위 에이전트로 들어갔거나 사라졌다
  public DateTime Finished { get { return Sent + Took; } }
  public TimeSpan Took { get { return (Working ? DateTime.UtcNow : finished) - Sent; } }

  // 보내기 전에 만들어야 한다. 이때의 파일 끝 뒤에 적힌 것만 읽는다.
  public Follower(string session, string text) {
    Session = session; Text = text; Sent = DateTime.UtcNow;
    foreach (var path in Files()) read[path] = new FileInfo(path).Length;
  }
  // 프로그램이 다시 켜졌을 때: 보낸 뒤로 바뀐 기록을 처음부터 읽어 그 말을 다시 찾는다.
  public Follower(string session, string text, DateTime sent) {
    Session = session; Text = text; Sent = sent;
    foreach (var path in Files()) { var info = new FileInfo(path); if (info.LastWriteTimeUtc < sent) read[path] = info.Length; }
  }
  // 이미 하던 일에 붙는다. 기록에 적힌 마지막 말부터 읽는다. 한 말이 없으면 null.
  public static Follower Join(string session, string path) {
    bool anew;
    var read = new Dictionary<string, long>();
    var lines = Added(read, path, out anew);
    for (var i = lines.Length - 1; i >= 0; i--) {
      if (!lines[i].Contains("\"role\":\"user\"")) continue; // 긴 기록을 다 해석하지 않게
      var said = Core.Parse(lines[i]) as Json;
      if (said == null || !IsUser(said)) continue;
      var text = Regex.Replace(TextOf((Json)said["message"]), @"\s+", " ").Trim();
      var follower = new Follower(session, text.Length > 300 ? text.Substring(0, 300) : text, Time(said), path, read[path]);
      foreach (var line in lines.Skip(i + 1)) { var entry = Core.Parse(line) as Json; if (entry != null) follower.Take(entry); }
      if (follower.Working) follower.Answer = null; // 답한 뒤 다시 일하는 중이면 앞의 답은 새 소식이 아니다
      return follower;
    }
    return null;
  }
  Follower(string session, string text, DateTime sent, string path, long from) { Session = session; Text = text; Sent = sent; file = path; read[path] = from; }
  public static DateTime Time(Json entry) {
    DateTime time;
    return DateTime.TryParse(Get(entry, "timestamp"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time) ? time : DateTime.UtcNow;
  }
  static IEnumerable<string> Files() { return Roots.Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories).SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl")); }

  // Claude Code의 기록을 omp와 같은 모양으로 바꾼다. 대화가 아닌 줄은 null.
  public static Json Same(Json entry) {
    var type = Get(entry, "type");
    if (type == "queue-operation" && Get(entry, "operation") == "enqueue") // 일하는 중에 한 말은 여기에만 적힌다
      return new Json { { "type", "message" }, { "timestamp", Get(entry, "timestamp") }, { "message", new Json { { "role", "user" }, { "content", Get(entry, "content") } } } };
    if (type != "user" && type != "assistant") return entry;
    var message = entry.ContainsKey("message") ? entry["message"] as Json : null;
    if (message == null || !message.ContainsKey("content") || entry.ContainsKey("isSidechain") && true.Equals(entry["isSidechain"]) || entry.ContainsKey("isMeta") && true.Equals(entry["isMeta"])) return null;
    var parts = (message["content"] as object[] ?? new object[0]).OfType<Json>().Select(p => Get(p, "type")).ToList();
    var same = new Json { { "role", type }, { "content", message["content"] } };
    if (parts.Contains("tool_result")) same["role"] = "toolResult";
    else if (type == "user" && TextOf(message).StartsWith("[Request interrupted")) { same["role"] = "assistant"; same["content"] = ""; same["stopReason"] = "aborted"; }
    else if (type == "assistant") {
      if (parts.Count > 0 && parts.All(p => p.Contains("thinking"))) return null;
      var stop = Get(message, "stop_reason");
      same["stopReason"] = stop == "" || stop == "tool_use" || stop == "pause_turn" ? "toolUse" : "stop"; // 비어 있으면 아직 이어 쓰는 중이다
    }
    return new Json { { "type", "message" }, { "timestamp", Get(entry, "timestamp") }, { "message", same } };
  }
  static string Doing(Json call) {
    var name = Get(call, "name");
    var input = call.ContainsKey("input") ? call["input"] as Json : null;
    if (name == "AskUserQuestion") return "질문에 답을 기다리는 중";
    if (input != null && Get(input, "description") != "") return Get(input, "description");
    return name == "Read" ? "파일을 읽는 중" : name == "Edit" || name == "Write" || name == "NotebookEdit" ? "파일을 고치는 중" : name == "Grep" || name == "Glob" ? "파일을 찾는 중"
      : name.StartsWith("Web") ? "웹에서 찾는 중" : name == "Bash" ? "명령을 실행하는 중" : "작업하는 중";
  }

  // 추천은 답변보다 몇 초 늦게 적힌다. 안 나올 때도 있으니 1분만 찾는다.
  public void Advise() { if (turn != null && Suggest == null && DateTime.UtcNow < until) Suggest = Offer.Find(file, turn); }
  public void Poll() {
    Read();
    if (file != null) Helpers = Ended ? new Follower[0] : Gather().ToArray();
    if (Helpers.Length > 0) helped = DateTime.UtcNow;
  }
  public void Park() {
    parked = Working = Waits = true;
    Answer = null; Steps = new string[0]; Status = "하위 에이전트를 기다리는 중";
    helped = DateTime.UtcNow;
  }
  // 기다렸는데 깨어나지 않는다. 하위 에이전트가 끝나고 깨어나 첫 말을 적기까지 1분 넘게 걸리기도 한다.
  public bool Forgotten { get { return parked && (Ended || (DateTime.UtcNow - helped).TotalMinutes > 2); } }
  // omp의 하위 에이전트는 기록과 이름이 같은 폴더에 제 기록을 남긴다. 20분 넘게 조용하면 갑자기 꺼진 것이다.
  List<Follower> Gather() {
    var busy = new List<Follower>();
    var folder = new DirectoryInfo(file.Substring(0, file.Length - ".jsonl".Length));
    if (!folder.Exists) return busy;
    foreach (var info in folder.GetFiles("*.jsonl")) {
      if (info.Name == "changes.jsonl" || info.Name.StartsWith("__") || (DateTime.UtcNow - info.LastWriteTimeUtc).TotalMinutes > 20) continue;
      Follower one;
      try {
        if (under.TryGetValue(info.Name, out one) && one != null && !one.Ended) one.Poll();
        else one = under[info.Name] = Join(Path.GetFileNameWithoutExtension(info.Name), info.FullName);
      } catch (ArgumentException) { continue; }
      if (one != null && one.Working) busy.Add(one);
    }
    return busy;
  }
  void Read() {
    foreach (var path in file != null ? new[] { file } : Files().ToArray()) {
      bool anew;
      var lines = Added(read, path, out anew);
      if (anew) file = null; // 보낸 말부터 다시 찾는다
      foreach (var line in lines) {
        Json entry;
        try { entry = Core.Parse(line) as Json; } catch (ArgumentException) { continue; }
        if (entry == null || (entry = Same(entry)) == null) continue;
        if (file != null) Take(entry);
        else if (IsUser(entry) && Time(entry) >= Sent && Regex.Replace(TextOf((Json)entry["message"]), @"\s+", " ").Contains(Text)) file = path;
        if (Ended) return;
      }
      if (file != null) return;
    }
  }

  // 지난번 뒤로 기록에 더 적힌 줄들. anew: 파일을 새로 써서 처음부터 읽었다.
  public static string[] Added(Dictionary<string, long> read, string path, out bool anew) {
    long from;
    anew = false;
    read.TryGetValue(path, out from);
    try {
      if (new FileInfo(path).Length == from) return new string[0];
      using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
        if (stream.Length < from) { from = 0; anew = true; }
        var bytes = new byte[stream.Length - from];
        stream.Position = from;
        var size = 0;
        for (int n; size < bytes.Length && (n = stream.Read(bytes, size, bytes.Length - size)) > 0;) size += n;
        var whole = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(size - 1, 0)) + 1; // 마지막 줄은 아직 쓰는 중일 수 있다
        read[path] = from + whole;
        return Encoding.UTF8.GetString(bytes, 0, whole).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
      }
    } catch (IOException) { return new string[0]; }
  }

  public static string Get(Json of, string key) { object value; return of.TryGetValue(key, out value) ? value as string ?? "" : ""; }
  static bool IsUser(Json entry) { return Get(entry, "type") == "message" && Get((Json)entry["message"], "role") == "user"; }
  static string TextOf(Json message) {
    var parts = message["content"] as object[];
    return parts == null ? Get(message, "content")
      : string.Join("\n\n", parts.Cast<Json>().Where(p => Get(p, "type") == "text").Select(p => Get(p, "text").Trim()).Where(t => t != ""));
  }

  void Take(Json entry) {
    if (Get(entry, "type") == "custom") {
      var data = entry.ContainsKey("data") ? entry["data"] as Json : null;
      if (Get(entry, "customType") == "tool_execution_start" && data != null) {
        Status = Get(data, "toolName") == "ask" ? "질문에 답을 기다리는 중" : Get(data, "intent");
        Waits = Get(data, "toolName") == "wait" || Get(data, "toolName") == "vibe_wait";
      }
      if (Get(entry, "customType") == "session_exit" && parked) Ended = true;
      else if (Get(entry, "customType") == "session_exit" && Working) { Working = false; finished = Time(entry); Answer = "세션이 종료됐습니다."; }
    }
    if (Get(entry, "type") != "message") return;
    turn = Suggest = null;
    Waits = false;
    if (IsUser(entry)) { Ended = !Working || parked; return; } // 답이 끝난 뒤의 새 말은 이 카드의 일이 아니다
    parked = false;
    var message = (Json)entry["message"];
    Status = "";
    if (Get(message, "role") != "assistant") return;
    var stop = Get(message, "stopReason");
    Working = stop == "toolUse"; // 끝난 뒤에도 백그라운드 작업이 깨우면 다시 일한다
    var text = TextOf(message);
    if (Working) {
      var call = (message["content"] as object[] ?? new object[0]).OfType<Json>().FirstOrDefault(p => Get(p, "type") == "tool_use");
      if (call != null) Status = Doing(call);
      if (text != "") Report = Report == null ? text : Report + "\n\n" + text;
      var note = Regex.Replace(text.Split('\n')[0], @"[*`#]", "").Trim();
      if (note == "") return;
      notes.Add(note.Length > 110 ? note.Substring(0, 109) + "…" : note);
      Steps = notes.Skip(notes.Count - 4).ToArray();
      return;
    }
    Report = null;
    finished = Time(entry);
    turn = Get(entry, "id"); until = DateTime.UtcNow.AddMinutes(1);
    if (text.StartsWith("Not logged in")) text = "Claude Code에 로그인되어 있지 않습니다. 터미널에서 claude를 실행해 로그인한 뒤 다시 말해 주세요.";
    if (stop == "error" || stop == "aborted") text = (text + "\n\n" + (stop == "error" ? "오류: " + Get(message, "errorMessage") : "중단됐습니다.")).Trim();
    else if (text == "") text = "(글로 된 답변이 없습니다)";
    Answer = Answer == null ? text : Answer + "\n\n────────\n\n" + text; // 후속 보고가 답변을 덮지 않게
  }
}

// omp가 답변 뒤에 입력칸에 흐리게 띄우는 추천 문장. omp의 history.db에 답변마다 적힌다. Windows에 든 SQLite로 읽기만 한다.
static class Offer {
  const string Dll = "winsqlite3.dll";
  [DllImport(Dll)] static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
  [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int sqlite3_prepare16_v2(IntPtr db, string sql, int bytes, out IntPtr query, IntPtr tail);
  [DllImport(Dll, CharSet = CharSet.Unicode)] static extern int sqlite3_bind_text16(IntPtr query, int at, string value, int bytes, IntPtr keep);
  [DllImport(Dll)] static extern int sqlite3_step(IntPtr query);
  [DllImport(Dll)] static extern IntPtr sqlite3_column_text16(IntPtr query, int at);
  [DllImport(Dll)] static extern int sqlite3_finalize(IntPtr query);
  [DllImport(Dll)] static extern int sqlite3_close(IntPtr db);
  // 아직 없거나, 표가 없는 옛 omp이거나, omp가 쓰는 중이면 null
  public static string Find(string file, string turn) {
    var path = Path.Combine(Path.GetDirectoryName(Follower.Roots[0]), "history.db");
    if (!File.Exists(path)) return null;
    IntPtr db = IntPtr.Zero, query = IntPtr.Zero, copy = new IntPtr(-1); // copy: 글을 SQLite가 베껴 둔다
    try {
      if (sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, 1, IntPtr.Zero) != 0) return null;
      if (sqlite3_prepare16_v2(db, "SELECT text FROM composer_prediction_offers WHERE session_id = ? AND turn_id = ? ORDER BY id LIMIT 1", -1, out query, IntPtr.Zero) != 0) return null;
      sqlite3_bind_text16(query, 1, Path.GetFileNameWithoutExtension(file).Split('_').Last(), -1, copy);
      sqlite3_bind_text16(query, 2, turn, -1, copy);
      return sqlite3_step(query) == 100 ? Marshal.PtrToStringUni(sqlite3_column_text16(query, 0)) : null;
    } finally { sqlite3_finalize(query); sqlite3_close(db); }
  }
}

// 지금 마우스나 키보드를 쓰는 에이전트를 작업 기록에서 찾는다. 입력 신호에는 만든 프로그램이 적혀 있지 않아서, 그것만으로는 원격 제어나 마우스 유틸리티와 구분할 수 없다.
class Hands {
  const int Tail = 2 << 20; // 처음 보는 기록은 끝의 이만큼만 읽는다
  // 이름만 적은 것(검색, 설정, 설명)은 치지 않고 부르는 모양만 친다.
  const string Own = @"\bcomputer(\s*\.\s*\w+)+\s*\(";
  public static readonly Regex Uses = new Regex(Own + @"|\b(takeover|SendInput|mouse_event|keybd_event|SetCursorPos|SendKeys)\s*\(|SendKeys\]?\s*(::|\.)|\b(import|from)\s+(pyautogui|pynput)|\b(pyautogui|pynput)\s*\.");
  static readonly Dictionary<string, long> read = new Dictionary<string, long>();
  static readonly Dictionary<string, Hands> all = new Dictionary<string, Hands>();
  readonly HashSet<string> open = new HashSet<string>(); // 아직 끝나지 않은 조작 명령
  bool working;
  DateTime known; // 마지막으로 computer를 직접 부른 때
  DateTime last; // 마지막 조작 명령이 시작하거나 끝난 때
  // 명령이 끝난 뒤에도 뒤에서 이어 움직일 수 있어서 5분은 그 에이전트로 본다. 20분 넘게 안 끝난 명령은 에이전트가 갑자기 꺼진 것이다.
  bool Active { get { return working && (DateTime.UtcNow - last).TotalMinutes < (open.Count > 0 ? 20 : 5); } }

  // 그런 에이전트들의 기록 파일. 한 번에 한 스레드에서만 부른다.
  public static List<string> Using() {
    var since = DateTime.UtcNow.AddMinutes(-30);
    foreach (var info in Follower.Roots.Where(Directory.Exists).SelectMany(r => new DirectoryInfo(r).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))) {
      if (info.LastWriteTimeUtc < since && !read.ContainsKey(info.FullName)) continue;
      Hands hands;
      if (!all.TryGetValue(info.FullName, out hands)) { hands = all[info.FullName] = new Hands(); read[info.FullName] = Math.Max(0, info.Length - Tail); }
      bool anew;
      var lines = Follower.Added(read, info.FullName, out anew);
      if (anew) hands = all[info.FullName] = new Hands();
      foreach (var line in lines) {
        Json entry;
        try { entry = Core.Parse(line) as Json; } catch (ArgumentException) { continue; } // 중간부터 읽은 첫 줄은 잘려 있다
        if (entry != null && (entry = Follower.Same(entry)) != null) hands.Take(entry);
      }
    }
    return all.Where(p => p.Value.Active).Select(p => Parent(p.Key)).Distinct().ToList();
  }
  // 하위 에이전트의 기록은 부른 에이전트의 기록과 이름이 같은 폴더 안에 있다.
  static string Parent(string file) {
    for (var folder = Path.GetDirectoryName(file); File.Exists(folder + ".jsonl"); folder = Path.GetDirectoryName(file)) file = folder + ".jsonl";
    return file;
  }

  void Take(Json entry) {
    if (Follower.Get(entry, "customType") == "session_exit") working = false;
    if (Follower.Get(entry, "type") != "message") return;
    var message = (Json)entry["message"];
    var role = Follower.Get(message, "role");
    if (role != "toolResult" && role != "assistant") return; // 다른 줄에는 content가 없기도 하다
    var parts = (message["content"] as object[] ?? new object[0]).OfType<Json>();
    if (role == "toolResult") {
      foreach (var id in parts.Select(p => Follower.Get(p, "tool_use_id")).Concat(new[] { Follower.Get(message, "toolCallId") }))
        if (open.Remove(id)) last = Follower.Time(entry);
    }
    if (role != "assistant") return;
    working = Follower.Get(message, "stopReason") == "toolUse";
    if (!working) { open.Clear(); last = DateTime.MinValue; return; }
    foreach (var call in parts.Where(p => Follower.Get(p, "type") == "toolCall" || Follower.Get(p, "type") == "tool_use")) {
      var name = Follower.Get(call, "name").ToLowerInvariant();
      var direct = name.StartsWith("mcp__computer") || (name == "eval" || name == "bash") && Uses.IsMatch(Core.Dump(call));
      var now = Follower.Time(entry);
      if (direct && Regex.IsMatch(Core.Dump(call), Own)) known = now;
      // 앞에서 만들어 둔 함수나 창 변수로 조작하면 코드에 표시가 나지 않는다. 그래서 10분 동안은 뒤따르는 코드도 조작으로 본다.
      if (!direct && !(name == "eval" && (now - known).TotalMinutes < 10)) continue;
      open.Add(Follower.Get(call, "id"));
      last = now;
    }
  }
}

// 효과음. 실행 파일 안에 든 sounds/*.wav를 낸다.
static class Sound {
  public static bool Hush; // 녹음하는 동안에는 마이크에 섞이지 않게 내지 않는다
  static readonly Dictionary<string, byte[]> all = new[] { "start", "sent", "done", "ask" }.ToDictionary(n => n, n => {
    using (var file = typeof(Sound).Assembly.GetManifestResourceStream(n + ".wav")) return new BinaryReader(file).ReadBytes((int)file.Length);
  });
  public static void Play(string name) { if (!Hush && !Calm.On && Settings.Get("sound") != "off") Task.Run(() => Out(all[name], () => false)); }

  // 고르는 에이전트의 이름. 말하는 동안에도 낸다. 스피커로 들으면 마이크에 섞일 수 있지만, 이름 한 마디라 말뜻은 바뀌지 않는다.
  public static void Name(string name) { if (!Calm.On && Settings.Get("sound") != "off") Say(name.Replace('_', ' ')); }
  // 음성 에이전트가 하는 일과 답. 다른 에이전트의 것은 읽지 않는다.
  public static void Read(string session, string text) { if (!Hush && !Calm.On && Reads(session)) Say(Plain(text)); }
  public static void Stop(string session) { if (Reads(session)) Stop(); }
  public static void Stop() { Interlocked.Increment(ref turn); }
  static bool Reads(string session) { return session == Settings.Say && session != "" && Settings.Get("read") == "on"; }
  // 소리로 읽으면 뜻이 없는 것을 뺀다
  public static string Plain(string text) {
    text = Regex.Replace(text, @"```.*?(```|$)", " ", RegexOptions.Singleline);
    text = Regex.Replace(text, @"!?\[([^\]]*)\]\([^)]*\)", "$1");
    text = Regex.Replace(text, @"https?://\S+", "링크");
    text = Regex.Replace(text, @"^\s*(#+|[-*•>]|:::.*)\s*", "", RegexOptions.Multiline);
    return Regex.Replace(Regex.Replace(text, @"[*`|_~]+", " "), @"[ \t]+", " ").Trim();
  }

  static int turn; // 새로 읽을 것이 생기면 앞의 것은 그만 읽는다
  // Windows에 든 목소리로 읽는다. 서버의 목소리보다 투박해도 바로 나온다.
  static void Say(string text) {
    var mine = Interlocked.Increment(ref turn);
    if (text == "") return;
    Task.Run(() => {
      try {
        using (var voice = new System.Speech.Synthesis.SpeechSynthesizer()) using (var pcm = new MemoryStream()) {
          voice.SelectVoiceByHints(System.Speech.Synthesis.VoiceGender.NotSet, System.Speech.Synthesis.VoiceAge.NotSet, 0, new System.Globalization.CultureInfo(Settings.Language));
          voice.Rate = 2;
          pcm.Write(Voiced, 0, Voiced.Length);
          voice.SetOutputToAudioStream(pcm, new System.Speech.AudioFormat.SpeechAudioFormatInfo(16000, System.Speech.AudioFormat.AudioBitsPerSample.Sixteen, System.Speech.AudioFormat.AudioChannel.Mono));
          voice.Speak(text);
          if (mine == turn) Out(pcm.ToArray(), () => mine != turn);
        }
      } catch (Exception) { } // 목소리가 없는 Windows면 화면에만 나온다
    });
  }
  static readonly byte[] Voiced = new byte[20].Concat(new byte[] { 1, 0, 1, 0, 0x80, 0x3E, 0, 0, 0, 0x7D, 0, 0, 2, 0, 16, 0 }).Concat(new byte[8]).ToArray(); // Out이 읽는 머리말. 16kHz 한 채널

  [StructLayout(LayoutKind.Sequential)] public struct Block { public IntPtr Data; public int Length, Recorded; public IntPtr User; public int Flags, Loops; public IntPtr Next, Reserved; }
  [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr output, int device, byte[] format, IntPtr callback, IntPtr instance, int flags);
  [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr output, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr output, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr output, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr output);
  [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr output);
  // SoundPlayer는 기본 장치로만 낸다. sounds/*.wav는 모두 머리말이 44바이트인 PCM이다.
  static void Out(byte[] wav, Func<bool> stop) {
    const int Head = 44;
    var format = new byte[18];
    Array.Copy(wav, 20, format, 0, 16);
    IntPtr output;
    if (waveOutOpen(out output, Audio.Index(false), format, IntPtr.Zero, IntPtr.Zero, 0) != 0) return;
    int size = Marshal.SizeOf(typeof(Block)), length = wav.Length - Head;
    var block = Marshal.AllocHGlobal(size + length);
    Marshal.Copy(wav, Head, block + size, length);
    Marshal.StructureToPtr(new Block { Data = block + size, Length = length }, block, false);
    waveOutPrepareHeader(output, block, size);
    if (waveOutWrite(output, block, size) == 0)
      for (var i = 0; i < 100 + length / 960 && !stop() && (((Block)Marshal.PtrToStructure(block, typeof(Block))).Flags & 1) == 0; i++) Thread.Sleep(30); // 1: 다 냈다. 장치가 빠져도 3초 뒤에는 그만둔다.
    waveOutReset(output);
    waveOutUnprepareHeader(output, block, size);
    waveOutClose(output);
    Marshal.FreeHGlobal(block);
  }
}

// 방해금지. 켜 둔 동안에는 소리도 화면 표시도 없고, 에이전트는 일은 하되 이 컴퓨터의 마우스와 키보드를 쓸 수 없다. 켜져 있으면 표시 파일이 있고, omp의 컴퓨터 유즈를 여기서 껐으면 그 안에 적어 둔다.
static class Calm {
  static readonly string Flag = Path.Combine(Application.StartupPath, "quiet.txt");
  public static readonly string Views = Path.Combine(Application.StartupPath, "view"); // 하위 에이전트를 보여 주고 있는 Tern 칸마다, 그 omp의 프로세스 번호를 적은 파일 하나
  static readonly string Agent = Path.GetDirectoryName(Follower.Roots[0]);
  public static bool On { get; private set; }
  static Calm() { On = File.Exists(Flag); }

  static string Omp(string args) {
    var start = new ProcessStartInfo(Local.Find("omp"), args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(Agent) };
    using (var process = Process.Start(start)) {
      var error = process.StandardError.ReadToEndAsync();
      var output = process.StandardOutput.ReadToEnd();
      process.WaitForExit();
      if (process.ExitCode != 0) throw new Exception(error.Result.Trim());
      return output.Trim();
    }
  }
  const string Switch = "computer.enabled";
  // omp는 설정이 바뀌는 것을 지켜보고 있어서, 이미 일하던 에이전트도 바로 컴퓨터 유즈를 잃는다.
  public static void Set(bool on) {
    var omp = Local.Find("omp") != null && Directory.Exists(Agent);
    if (on) {
      if (!On) File.WriteAllText(Flag, "");
      On = true; // 아래가 실패해도 조용히는 한다
      if (!omp) return;
      Prepare();
      if (Omp("config get " + Switch) != "true") return;
      File.WriteAllText(Flag, Switch);
      Omp("config set " + Switch + " false");
      if (Omp("config get " + Switch) != "false") throw new Exception("omp의 컴퓨터 유즈가 꺼지지 않았습니다");
      return;
    }
    if (omp && On && File.ReadAllText(Flag) == Switch) Omp("config set " + Switch + " true");
    File.Delete(Flag);
    On = false;
  }
  // 컴퓨터 유즈가 없으면 스크립트로 마우스를 움직이려는 에이전트가 있다. 그런 명령은 실행하기 전에 막는다. omp는 확장을 시작할 때 읽으므로, 방해금지를 켜기 전에 미리 놓아둔다.
  public static void Prepare() {
    if (!Directory.Exists(Agent)) return;
    Install("voicekey-main.js", "// omp가 하위 에이전트를 보여 주는 동안에도 VoiceKey에서 한 말이 본체로 가게 한다. VoiceKey가 만든 파일이다.\n" +
      "import { mkdirSync, readFileSync, rmSync, writeFileSync } from \"node:fs\";\n" +
      "const mark = " + Core.Dump(Views + "\\") + " + process.env.TERN_PANE;\n" +
      "export default function (pi) {\n" +
      "  if (!process.env.TERN_PANE) return;\n" +
      "  let timer;\n" +
      "  const take = () => {\n" +
      "    try {\n" +
      "      pi.sendUserMessage(readFileSync(mark + \".say\", \"utf8\"));\n" +
      "      rmSync(mark + \".say\"); // 지워지면 VoiceKey는 전해진 것으로 안다\n" +
      "    } catch {} // 온 말이 없다\n" +
      "  };\n" +
      "  const main = () => { clearInterval(timer); rmSync(mark, { force: true }); };\n" +
      "  pi.on(\"session_start\", (event, ctx) => { if (ctx.agent.kind === \"main\") main(); }); // 갑자기 꺼졌을 때 남은 표시\n" +
      "  pi.on(\"session_shutdown\", (event, ctx) => { if (ctx.agent.kind === \"main\") main(); });\n" +
      "  pi.on(\"agent_view_changed\", event => {\n" +
      "    main();\n" +
      "    take();\n" +
      "    if (!event.agentId) return;\n" +
      "    mkdirSync(" + Core.Dump(Views) + ", { recursive: true });\n" +
      "    writeFileSync(mark, String(process.pid));\n" +
      "    timer = setInterval(take, 100);\n" +
      "  });\n" +
      "}\n");
    Install("voicekey-quiet.js", "// VoiceKey의 방해금지 모드가 켜져 있는 동안 마우스와 키보드를 움직이는 명령을 막는다. VoiceKey가 만든 파일이다.\n" +
      "import { existsSync } from \"node:fs\";\n" +
      "const flag = " + Core.Dump(Flag) + ";\n" +
      "const uses = new RegExp(" + Core.Dump(Hands.Uses.ToString()) + ", \"i\");\n" +
      "export default function (pi) {\n" +
      "  pi.on(\"tool_call\", event => {\n" +
      "    if (/^(bash|eval)$/.test(event.toolName) && uses.test(JSON.stringify(event.input)) && existsSync(flag))\n" +
      "      return { block: true, reason: \"사용자가 방해금지 모드를 켜 두어서 마우스와 키보드를 쓸 수 없습니다. 다른 방법으로도 시도하지 말고, 화면 조작이 필요 없는 일만 계속하세요. 꼭 필요하면 나중에 하겠다고 알리세요.\" };\n" +
      "  });\n" +
      "}\n");
  }
  static void Install(string name, string text) {
    var file = Path.Combine(Directory.CreateDirectory(Path.Combine(Agent, "extensions")).FullName, name);
    if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
  }
}

// 마이크 녹음. 16kHz 16비트 모노이고, 녹음하는 동안에도 지금까지의 소리를 꺼낼 수 있다. 자리는 모두 바이트로 센다.
class Recorder {
  public const int Second = 32000;
  const int Size = Second / 10, Count = 1820; // 0.1초짜리 조각을 3분 남짓 미리 다 걸어 둔다. 콜백이 필요 없다.
  static readonly int Head = Marshal.SizeOf(typeof(Sound.Block));
  static readonly byte[] Format = { 1, 0, 1, 0, 0x80, 0x3E, 0, 0, 0, 0x7D, 0, 0, 2, 0, 16, 0, 0, 0 };
  [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr input, int device, byte[] format, IntPtr callback, IntPtr instance, int flags);
  [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr input, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr input, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr input, IntPtr block, int size);
  [DllImport("winmm.dll")] static extern int waveInStart(IntPtr input);
  [DllImport("winmm.dll")] static extern int waveInStop(IntPtr input);
  [DllImport("winmm.dll")] static extern int waveInReset(IntPtr input);
  [DllImport("winmm.dll")] static extern int waveInClose(IntPtr input);

  readonly IntPtr input, memory; // memory: 조각의 머리말 전부, 그 뒤에 소리 전부
  readonly byte[] test; // 점검용: 마이크 소리 대신 시간에 맞춰 내줄 파일
  readonly Stopwatch clock = Stopwatch.StartNew();
  readonly Task queued = Task.FromResult(0); // 다 거는 데 0.2초쯤 걸려서, 처음 2초치만 걸고 나머지는 녹음을 시작해 놓고 뒤에서 건다
  int full, length;
  public int Start { get; private set; } // 여기부터가 보낼 말이다
  // 지금까지의 말을 버린다. 마이크를 다시 여는 0.3초 동안 말머리가 잘리지 않게 녹음은 이어 간다.
  public void Restart() { Start = Length; }

  public Recorder(string testWav) {
    if (testWav != null) test = File.ReadAllBytes(testWav);
    var code = waveInOpen(out input, Audio.Index(true), Format, IntPtr.Zero, IntPtr.Zero, 0);
    if (code != 0) throw Failed(code);
    memory = Marshal.AllocHGlobal(Count * (Head + Size));
    for (var i = 0; i < Count; i++) Marshal.StructureToPtr(new Sound.Block { Data = memory + Count * Head + i * Size, Length = Size }, memory + i * Head, false);
    code = Queue(0, 20);
    if (code == 0) code = waveInStart(input);
    if (code != 0) { Close(); throw Failed(code); }
    queued = Task.Run(() => { Queue(20, Count); });
  }
  int Queue(int from, int to) {
    var code = 0;
    for (var i = from; i < to && code == 0; i++) {
      code = waveInPrepareHeader(input, memory + i * Head, Head);
      if (code == 0) code = waveInAddBuffer(input, memory + i * Head, Head);
    }
    return code;
  }
  static Exception Failed(int code) { return new Exception(code == 2 || code == 6 ? "마이크를 찾지 못했습니다. 연결돼 있는지 확인해 주세요" : "마이크 녹음 오류 (" + code + ")"); }

  // 지금까지 녹음한 길이
  public int Length {
    get {
      if (test != null) return (int)Math.Min(clock.ElapsedMilliseconds * (Second / 1000), test.Length - 44);
      for (; full < Count; full++) {
        var block = (Sound.Block)Marshal.PtrToStructure(memory + full * Head, typeof(Sound.Block));
        if ((block.Flags & 1) == 0) break; // 1: 다 찼다
        length += block.Recorded;
      }
      return length;
    }
  }
  // 방금 들어온 0.05초의 크기 0~1. 작은 소리도 보이게 제곱근으로 편다. Windows의 음량 측정기는 드라이버에 따라 늘 0이라 녹음한 것에서 잰다.
  int heard;
  public double Loudness() {
    const int Step = Size / 2;
    heard = Math.Min(Length, Math.Max(heard + Step, Length - Step)); // 소리는 0.1초씩 들어온다. 반씩 나눠 보여 준다
    if (heard < Step) return 0;
    var sound = new byte[Step];
    Copy(heard - Step, sound, 0, Step);
    return Math.Sqrt(Enumerable.Range(0, Step / 2).Max(i => Math.Abs((int)BitConverter.ToInt16(sound, i * 2))) / 32768.0);
  }
  void Copy(int from, byte[] to, int at, int size) {
    if (test != null) Buffer.BlockCopy(test, 44 + from, to, at, size); else Marshal.Copy(memory + Count * Head + from, to, at, size);
  }
  public byte[] Wav(int from, int to) {
    var wav = new byte[44 + to - from];
    var writer = new BinaryWriter(new MemoryStream(wav));
    writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(wav.Length - 8); writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
    writer.Write(Format, 0, 16); writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(to - from);
    Copy(from, wav, 44, to - from);
    return wav;
  }
  // from과 to 사이에서 가장 조용한 0.3초의 가운데. 말을 자를 자리다.
  public int Quiet(int from, int to) {
    const int Step = Second / 50, Wide = 15; // 0.02초씩 열다섯 칸
    var sound = new byte[to - from];
    Copy(from, sound, 0, sound.Length);
    var loud = new double[sound.Length / Step];
    for (var i = 0; i < loud.Length * Step; i += 2) loud[i / Step] += Math.Pow(BitConverter.ToInt16(sound, i), 2);
    var best = Enumerable.Range(0, loud.Length - Wide + 1).OrderBy(i => loud.Skip(i).Take(Wide).Sum()).First();
    return from + best * Step + Wide * Step / 2;
  }
  // 멈추고 보낼 말을 준다.
  public byte[] Stop() {
    queued.Wait();
    waveInStop(input); // 덜 찬 마지막 조각도 넘겨받는다
    return Wav(Start, test != null ? test.Length - 44 : Length);
  }
  public void Close() {
    queued.Wait();
    waveInReset(input);
    for (var i = 0; i < Count; i++) waveInUnprepareHeader(input, memory + i * Head, Head);
    if (waveInClose(input) == 0) Marshal.FreeHGlobal(memory); // 닫지 못했으면 아직 쓰는 중일 수 있어서 그대로 둔다
  }
}

enum Look { Listen, Wait, Work, Done, Error }

// 말 한 번에 하나. 듣는 중 → 받아쓰는 중 → 보내기 직전 → 생각 중 → 답변을 거친다.
class Card {
  public const int WaitMs = 2000; // 보내기 전에 취소할 수 있는 시간
  public string Session, State, Detail;
  public string Preview = ""; // 말하는 동안 미리 받아쓴 글
  public readonly double[] Wave = new double[28]; // 말하는 동안의 파형. 자막을 다시 그려도 이어지게 여기에 둔다
  public string[] Target; // 보낼 곳
  public Look Look;
  public Follower Follower;
  public bool Unread, Gone, Full; // Full: 말풍선을 눌러 답 전체를 펼쳤다
  public event Action Closed;
  public DateTime Since = DateTime.UtcNow; // 지금 글이 뜬 때
  public bool Drawn; // 마지막으로 그릴 때 동그라미였나
  public DateTime Told; // 내가 한 말을 보여 주기 시작한 때. 보냈을 때와 카드를 눌러 펼쳤을 때 5초만 보인다.
  public bool Telling { get { return Follower != null && (DateTime.UtcNow - Told).TotalSeconds < 5; } }
  public bool Said; // 마지막으로 그릴 때 내가 한 말이 보였나
  public string Shape, Shown; // 마지막으로 그린 모양과 하던 일. 바뀌면 움직임으로 이어 준다.
  // 이만큼(초) 넘게 떠 있으면 화면 위 가운데의 동그라미로 간다. 일하는 동안에는 하는 일이 바뀌어도 동그라미 그대로고, 답이 나와야 돌아온다.
  public static int Rest { get { return int.Parse(Settings.Get("fold", "30")); } }
  public double Age { get { return (DateTime.UtcNow - Since).TotalSeconds; } }
  readonly Stopwatch clock = Stopwatch.StartNew();
  int life; // 이만큼(ms) 지나면 스스로 닫힌다. 0이면 남는다.
  string answer, suggest;
  string[] steps;
  string told; // 마지막으로 읽어 준 하는 일
  string helpers = "";
  bool polling;
  readonly bool aside;

  // aside: 보던 카드를 그대로 두고, 답이 나올 때까지 동그라미로 있는다
  public Card(Look look, string session, string state, string detail, int life, bool aside = false) {
    Session = session; this.aside = aside;
    Look = look; State = state; Detail = detail; this.life = life;
    Board.One.Add(this, aside);
  }
  // 사용자가 이미 닫은 카드에는 아무 일도 하지 않는다.
  public void Set(Look look, string state, string detail, int life) {
    if (Gone) return;
    Look = look; State = state; Detail = detail; this.life = life;
    clock.Restart();
    Board.One.Changed(this);
  }
  public void Follow(Follower follower) {
    if (Gone) return;
    Follower = follower;
    Session = follower.Session;
    Core.Use(Session, follower.Sent);
    Told = DateTime.UtcNow;
    Since = aside ? DateTime.MinValue : DateTime.UtcNow;
    Set(Look.Work, "", "", 0);
    Board.One.Followed(this);
  }
  // 사용자가 닫았다. 에이전트나 그 하위 에이전트가 아직 일하고 있으면 일이 끝난 것이 아니니 동그라미로 둔다.
  public void Dismiss() {
    if (Follower == null || Follower.Ended || Look != Look.Work && !Follower.Working && Follower.Helpers.Length == 0) { Close(); return; }
    if (Look == Look.Work && !Follower.Working) return; // 방금 답이 나와 곧 뜬다
    if (Follower.Working) Follower.Answer = null; // 답한 뒤 깨어나 다시 일하는 중이다
    else Follower.Park();
    Sound.Stop(Session);
    answer = null; steps = Follower.Steps;
    Look = Look.Work; Since = DateTime.MinValue; Full = false;
    Board.One.Parked(this);
  }
  public void Close() {
    if (Gone) return;
    Gone = true;
    if (Follower != null) Sound.Stop(Session);
    Board.One.Remove(this);
    if (Closed != null) Closed();
  }

  public bool Answered { get { return Follower != null && (Look == Look.Done || answer != null); } } // 답한 뒤 깨어나 다시 일하는 중이어도 답은 떠 있다
  public bool Expired { get { return life > 0 && clock.ElapsedMilliseconds > life; } }
  public long Beat { get { return clock.ElapsedMilliseconds; } }
  public string Time {
    get {
      if (Follower == null) return clock.Elapsed.ToString(@"m\:ss");
      var took = Follower.Took;
      return took.TotalMinutes >= 1 ? (int)took.TotalMinutes + "분 " + took.Seconds + "초" : took.Seconds + "초";
    }
  }
  public string Now { get { return Follower.Now; } }

  public async void Poll() {
    if (Follower == null || Follower.Ended || polling) return;
    polling = true;
    try { await Task.Run(() => { Follower.Poll(); Follower.Advise(); }); } finally { polling = false; }
    if (Gone) return;
    if (Follower.Forgotten) { Close(); return; }
    var look = Follower.Working ? Look.Work : Look.Done;
    var news = Follower.Answer != answer;
    var names = string.Join("\n", Follower.Helpers.Select(h => h.Session));
    if (look == Look && !news && steps == Follower.Steps && suggest == Follower.Suggest && names == helpers) return;
    suggest = Follower.Suggest;
    helpers = names;
    Look = look;
    answer = Follower.Answer;
    if (news) { Full = false; Since = Follower.Working ? DateTime.UtcNow : Follower.Finished; } // 다시 켜서 되살린 옛 답변은 바로 동그라미가 된다
    var step = steps != Follower.Steps && Follower.Steps.Length > 0 ? Follower.Steps.Last() : "";
    steps = Follower.Steps;
    Board.One.Changed(this);
    if (news) Board.One.Arrived(this);
    var fresh = (DateTime.UtcNow - Follower.Sent - Follower.Took).TotalSeconds < 30; // 다시 켜서 되살린 옛 답변에는 소리를 내지 않는다
    if (news && fresh) Sound.Play("done");
    if (news && fresh && answer != null) Sound.Read(Session, answer);
    else if (Follower.Working && step != "" && step != told) Sound.Read(Session, told = step);
  }
}

class Release { public Version Version; public string Url, Sum; }

// GitHub의 최신 배포를 찾아 실행 파일을 바꾼다. 도는 실행 파일은 지울 수 없지만 이름은 바꿀 수 있다.
static class Updater {
  static string Feed = "https://api.github.com/repos/ik9702/voicekey/releases/latest";
  static readonly string Exe = Application.ExecutablePath, Old = Exe + ".old", New = Exe + ".new";
  static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
  public static readonly Version Mine = typeof(Updater).Assembly.GetName().Version;
  static Updater() {
    System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; // GitHub은 1.2부터 받는다
    Http.DefaultRequestHeaders.UserAgent.ParseAdd("VoiceKey"); // 없으면 GitHub이 거절한다
  }

  // 지금보다 새 배포. 없으면 null.
  public static async Task<Release> Find() {
    var latest = (Json)Core.Parse(await Http.GetStringAsync(Feed));
    var version = new Version(((string)latest["tag_name"]).TrimStart('v'));
    if (version <= new Version(Mine.ToString(3))) return null;
    var file = ((System.Collections.IEnumerable)latest["assets"]).Cast<Json>().FirstOrDefault(a => (string)a["name"] == "VoiceKey.zip");
    return file == null ? null : new Release { Version = version, Url = (string)file["browser_download_url"], Sum = Follower.Get(file, "digest") }; // 파일을 아직 올리는 중이면 없다
  }
  public static async Task Fetch(Release release) {
    var zip = await Http.GetByteArrayAsync(release.Url);
    using (var sha = System.Security.Cryptography.SHA256.Create())
      if ("sha256:" + BitConverter.ToString(sha.ComputeHash(zip)).Replace("-", "").ToLower() != release.Sum) throw new Exception("받은 파일이 배포된 것과 다릅니다");
    using (var archive = new System.IO.Compression.ZipArchive(new MemoryStream(zip))) {
      var entry = archive.GetEntry("VoiceKey.exe");
      if (entry == null) throw new Exception("배포 파일에 VoiceKey.exe가 없습니다");
      using (var from = entry.Open()) using (var to = File.Create(New)) from.CopyTo(to);
    }
    if (System.Reflection.AssemblyName.GetAssemblyName(New).Version.ToString(3) != release.Version.ToString(3)) { File.Delete(New); throw new Exception("배포 파일의 버전이 " + release.Version + "이 아닙니다"); }
  }
  // 새 실행 파일을 제자리에 놓고 켠다. 켜진 쪽은 이쪽이 끝날 때까지 기다린다(Main).
  public static void Swap() {
    File.Delete(Old);
    File.Move(Exe, Old);
    try { File.Move(New, Exe); Process.Start(Exe, "--updated"); }
    catch (Exception) { File.Delete(Exe); File.Move(Old, Exe); throw; }
  }
  public static void Clean() { try { File.Delete(Old); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
}

// 화면에 나오지 않는 창. 키 신호를 받아 녹음하고 보낸다.
class App : Form {
  const int TapMs = 300, LimitMs = 180000;
  readonly System.Windows.Forms.Timer limit = new System.Windows.Forms.Timer { Interval = LimitMs };
  readonly NotifyIcon tray = new NotifyIcon { Text = "VoiceKey", Visible = true };
  readonly KeyHook hook;
  readonly string testWav;
  readonly Slider slider = new Slider();
  readonly Prompt prompt = new Prompt();
  readonly Setup setup = new Setup();
  Card card; // 지금 말하고 있는 카드
  readonly System.Windows.Forms.Timer hold = new System.Windows.Forms.Timer { Interval = TapMs };
  readonly System.Windows.Forms.Timer taking = new System.Windows.Forms.Timer { Interval = 500 }; // Enter를 이만큼 누르고 있으면 추천 문장을 쓴다
  static Recorder recorder;
  CancellationTokenSource previewing;
  bool recording;
  bool joining; // 입력창에 쓰던 글이 있어서, 말한 것을 보내지 않고 그 뒤에 붙인다
  TaskCompletionSource<bool> waiting; // 보내기 직전인 말을 취소하는 스위치
  readonly ToolStripMenuItem renew = new ToolStripMenuItem("업데이트 확인 (지금 " + Updater.Mine.ToString(3) + ")");
  readonly System.Windows.Forms.Timer daily = new System.Windows.Forms.Timer { Interval = 60000 }; // 켜고 1분 뒤, 그다음부터 하루에 한 번
  Release found; // 아직 설치하지 않은 새 버전

  public App(string testWav) {
    this.testWav = testWav;
    limit.Tick += delegate { hook.Release(); Finish(false); }; // 키를 뗀 신호를 놓쳤을 때(잠금 화면 등)
    hold.Tick += delegate { Listen(); };
    taking.Tick += delegate {
      taking.Stop();
      var text = Suggested;
      if (text != null) Board.One.Take(text);
    };
    tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
    Preload();
    try { Calm.Prepare(); } catch (Exception) { } // 쓸 수 없는 폴더면 방해금지를 켤 때 알린다
    new Guard();
    tray.MouseUp += (sender, e) => { if (e.Button == MouseButtons.Left) Choose(); };
    tray.ContextMenuStrip = new ContextMenuStrip();
    var calm = new ToolStripMenuItem("방해금지") { Checked = Calm.On, ToolTipText = "소리와 화면 표시를 끄고, 에이전트가 이 컴퓨터의 마우스와 키보드를 쓰지 못하게 합니다" };
    calm.Click += async delegate {
      calm.Enabled = false;
      try { await Quiet(!Calm.On); }
      finally { calm.Checked = Calm.On; calm.Enabled = true; }
    };
    tray.ContextMenuStrip.Items.Add(calm);
    tray.ContextMenuStrip.Items.Add("설정…", null, delegate { setup.Open(); });
    renew.Click += delegate { Renew(true); };
    tray.ContextMenuStrip.Items.Add(renew);
    tray.BalloonTipClicked += delegate { if (found != null) Renew(true); };
    daily.Tick += delegate { daily.Interval = 86400000; Updater.Clean(); Renew(false); };
    daily.Start();
    tray.ContextMenuStrip.Items.Add("VoiceKey 종료", null, async delegate {
      if (Calm.On) await Quiet(false); // 컴퓨터 유즈를 꺼 둔 채로 두지 않는다
      tray.Visible = false;
      System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
    });
    var handle = Handle; // 창을 띄우지 않아도 BeginInvoke가 되게
    KeyHook.Use(Shortcut.Saved);
    name = () => {
      var text = "VoiceKey · " + (Calm.On ? "방해금지 · " : "") + string.Join(", ", Shortcut.Saved.Select(k => Shortcut.Name(k)));
      tray.Text = text.Length > 63 ? text.Substring(0, 62) + "…" : text; // Windows가 63자까지만 받는다
    };
    name();
    setup.Saved += name;
    hook = new KeyHook(
      () => BeginInvoke((Action)Down),
      held => BeginInvoke((Action)(() => Up(held))),
      () => BeginInvoke((Action)Cancel),
      step => BeginInvoke((Action)(() => Aim(step))),
      pressed => BeginInvoke((Action)(() => Close(pressed))),
      () => BeginInvoke((Action)Board.One.Whole),
      () => BeginInvoke((Action)Write));
    Headset.Listen(testWav == null ? "VoiceKey.Headset" : "VoiceKeyTest.Headset", () => BeginInvoke((Action)Talk),
      () => BeginInvoke((Action)(() => { if (hands) Aim(1); })));
    slider.IsVisibleChanged += delegate { if (!slider.IsVisible) KeyHook.Decline(); };
    prompt.Answered += Reply;
    slider.Entered += text => {
      var target = slider.Target;
      Deliver(new Card(Look.Work, target == null ? Slider.NewName : target[1], "", "", 0) { Target = target }, text);
    };
    slider.Skipped += Dismiss;
    Board.One.Taken += text => { if (!slider.IsVisible) Choose(true); slider.Draft(text); };
    Board.Restore();
    if (Settings.First) setup.Open();
  }

  // asked: 사용자가 눌렀다. 새 버전을 이미 찾아 뒀으면 설치하고, 아니면 찾아보기만 한다.
  async void Renew(bool asked) {
    if (!renew.Enabled) return;
    renew.Enabled = false;
    try {
      if (asked && found != null) {
        renew.Text = "새 버전을 받는 중…";
        await Updater.Fetch(found);
        renew.Text = "하던 일이 끝나면 다시 켭니다";
        while (Board.One.Busy || slider.IsVisible || prompt.IsVisible) await Task.Delay(500); // 다시 켜면 사라지는 것들
        Updater.Swap();
        tray.Visible = false;
        System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
        return;
      }
      var before = found;
      found = await Updater.Find();
      if (found == null) { if (asked) tray.ShowBalloonTip(5000, "VoiceKey", "지금 쓰는 " + Updater.Mine.ToString(3) + "이 최신 버전입니다.", ToolTipIcon.None); }
      else if (asked || !Calm.On && (before == null || before.Version != found.Version)) tray.ShowBalloonTip(10000, "VoiceKey " + found.Version + "이 나왔습니다", "여기를 누르면 설치하고 다시 켭니다.", ToolTipIcon.None);
    } catch (Exception error) { if (asked) Fail(null, new Exception("업데이트: " + error.GetBaseException().Message), null); }
    renew.Text = found == null ? "업데이트 확인 (지금 " + Updater.Mine.ToString(3) + ")" : found.Version + " 설치하고 다시 켜기";
    renew.Enabled = true;
  }

  Action name; // 트레이 아이콘의 설명을 새로 쓴다
  async Task Quiet(bool on) {
    try { await Task.Run(() => Calm.Set(on)); }
    catch (Exception error) { Fail(null, new Exception("방해금지: " + error.Message), null); }
    name();
    Board.One.Hush();
    prompt.Hush();
  }

  // 오류는 사용자가 카드를 이미 닫았어도 알린다.
  static void Fail(Card card, Exception error, string text) {
    var detail = "";
    if (!string.IsNullOrEmpty(text)) try { Clipboard.SetText(text); detail = "클립보드에 복사했습니다: " + text; } catch (ExternalException) { }
    if (card == null || card.Gone) new Card(Look.Error, "", error.Message, detail, 6000);
    else card.Set(Look.Error, error.Message, detail, 6000);
  }

  public static double Loudness() { return recorder == null ? 0 : recorder.Loudness(); }

  // 말머리가 잘리지 않게 누르자마자 녹음하고, 짧게 누른 것이었으면 버린다.
  void Down() {
    if (recording) return; // 헤드폰으로 말하는 중이다. 뗄 때 보낸다
    card = null;
    joining = hands = false;
    try {
      hold.Start(); // 마이크를 여는 0.3초도 누르고 있는 시간이다
      recorder = new Recorder(testWav);
      recording = true;
      limit.Start();
    } catch (Exception error) { Discard(); Fail(null, error, null); }
  }
  // 헤드폰 버튼은 뗀 것을 알 수 없어서, 길게 누르면 듣기 시작하고 다시 누르면 보낸다. 듣는 동안에는 짧게 눌러도 길게 누른 것과 같은 신호가 와서 구별할 수 없다. 볼륨 버튼은 받을 에이전트를 다음으로 바꾼다.
  bool hands;
  void Talk() {
    if (hook.Held) return;
    if (recording) { Finish(true); return; }
    if (waiting != null) { waiting.TrySetResult(true); return; } // 보내기 직전인 말을 취소한다
    Down();
    if (!recording) return; // 마이크를 열지 못했다
    hands = true;
    hook.Waiting = true; // Esc로 취소할 수 있게
    hook.Send = () => BeginInvoke((Action)(() => { if (recording) Finish(true); })); // 헤드폰이 비서를 먼저 끝냈으면 짧게 누를 때 재생 키가 온다
    Listen();
  }
  // 짧게 누른 것이 아님이 확실해지면 듣는 중임을 보여 준다.
  void Listen() {
    hold.Stop();
    var answering = slider.IsVisible ? slider.Target : Board.One.Reading;
    joining = slider.IsVisible && slider.Writing;
    if (!joining) slider.Shut();
    var target = prompt.Writing ? prompt.Target
      : hands && !joining && Settings.Say != "" ? new[] { "", Settings.Say } // 헤드폰으로는 화면을 보지 않고 말하니, 떠 있는 답변과 상관없이 늘 음성 에이전트다
      : answering ?? Core.Target(); // 답변이 떠 있으면 그 답변에 이어 말하는 것이다
    if (prompt.IsVisible) { Board.One.Topmost = false; Board.One.Topmost = true; } // 질문 창 위로 올린다
    var mine = card = new Card(Look.Listen, target == null ? Slider.NewName : target[1], "듣는 중", (hands ? "헤드폰 버튼을 누르면 " : "키를 떼면 ") + (joining ? "쓰던 글에 이어 쓰기" : "보내기") + "  ·  Esc 취소", 0) { Target = target };
    mine.Closed += delegate { if (recording && card == mine) Discard(); }; // × 로 닫아도 취소
    Preload(); // ← → 로 고를 목록
    Sound.Play("start");
    Sound.Stop(); // 읽던 답은 멈춘다
    Sound.Hush = true;
    Preview(mine);
  }
  // 말하는 동안 지금까지의 소리를 되풀이해 받아써서 보여 준다. 실패하면 조용히 다음에 다시 한다.
  async void Preview(Card mine) {
    const int Longest = 12 * Recorder.Second; // 한 번에 받아쓸 소리. 길수록 글이 늦게 뜬다
    var model = Settings.Get("preview");
    if (model == "") return;
    var stop = (previewing = new CancellationTokenSource()).Token;
    var before = ""; // 길어져서 글을 굳힌 앞부분
    var from = recorder.Start; // 아직 굳히지 않은 소리의 시작
    var done = from; // 지난번에 받아쓴 끝
    var rest = 100L; // 받아쓰는 데 걸린 만큼은 쉬어서 서버를 붙잡아 두지 않는다
    for (var cut = false; ;) {
      if (!cut) await Task.Delay((int)rest);
      if (stop.IsCancellationRequested) return;
      var to = recorder.Length;
      if (to == done) { rest = 30; continue; }
      done = to;
      var clock = Stopwatch.StartNew();
      cut = to - from > Longest;
      if (cut) to = recorder.Quiet(from + 5 * Recorder.Second, from + Longest - Recorder.Second);
      try {
        var text = (await Core.Transcribe(recorder.Wav(from, to), model, stop)).TrimEnd('.'); // 말이 덜 끝나도 마침표를 붙인다
        if (stop.IsCancellationRequested) return;
        text = (before + " " + text).Trim();
        if (cut) { before = text; from = to; } else mine.Preview = text; // 굳힌 뒤에는 나머지까지 받아써서 한꺼번에 보여 준다
        rest = Math.Max(100, clock.ElapsedMilliseconds);
      } catch (Exception) { cut = false; rest = 1000; }
    }
  }
  // 말하는 동안 받을 에이전트를 옆으로 바꾼다. 기본 에이전트를 정해 두었으면 ←는 어디서든 그 에이전트로 간다.
  void Aim(int step) {
    if (!recording || card == null) return;
    var names = hands && !joining ? Settings.Turns : new string[0];
    if (names.Length > 0) { // 정해 둔 에이전트끼리만 차례로 바꾼다. 꺼져 있는 것은 건너뛴다
      var at = Array.IndexOf(names, card.Session);
      var name = Enumerable.Range(1, names.Length).Select(i => names[(at + i) % names.Length]).FirstOrDefault(n => n == Settings.Say || slider.Has(n));
      if (name != null) { card.Target = new[] { "", name }; card.Session = name; Board.One.Changed(card); }
      Sound.Name(card.Session);
      return;
    }
    var next = step < 0 && Settings.Ask != "" ? slider.Beside(null, 0) : slider.Beside(card.Target, step);
    if (joining) slider.Pick(next); else if (!hands || Settings.Say == "") Core.Choose(next);
    var was = card.Target;
    card.Target = next == null ? null : new[] { next.Id.ToString(), next.Session };
    card.Session = next == null ? Slider.NewName : next.Session;
    Board.One.Changed(card);
    if (hands) Sound.Name(card.Session); // 키로 말할 때는 화면을 보고 있다
    else if (was == null ? next != null && next.Session != Settings.Ask : next == null || was[1] != next.Session || was[0] != "" && was[0] != card.Target[0]) Again();
  }
  // 받을 에이전트가 바뀌면 그때까지 한 말은 버리고 처음부터 다시 듣는다.
  void Again() {
    recorder.Restart();
    if (previewing != null) previewing.Cancel();
    card.Preview = "";
    Array.Clear(card.Wave, 0, card.Wave.Length);
    card.Set(Look.Listen, card.State, card.Detail, 0); // 시간도 0부터
    Preview(card);
  }
  void Discard() {
    recording = Sound.Hush = false; limit.Stop(); hold.Stop();
    hook.Waiting = waiting != null;
    hook.Send = null;
    if (previewing != null) previewing.Cancel();
    if (recorder != null) Task.Run((Action)recorder.Close); // 닫는 데 0.3초쯤 걸린다
    recorder = null;
  }
  void Cancel() {
    if (!recording) { if (waiting != null) waiting.TrySetResult(true); return; }
    Discard();
    if (card != null) card.Set(Look.Error, "취소했습니다", "", 1000);
  }
  void Up(long held) {
    if (hands) { if (recording) Finish(true); return; }
    if (held >= TapMs) { if (recording) Finish(true); return; }
    Discard();
    if (card != null) card.Close();
    if (waiting != null) { waiting.TrySetResult(true); return; } // 보내기 직전인 말을 취소한다
    if (prompt.IsVisible) { prompt.Put(); Choose(); }
    else if (prompt.Waiting && !slider.IsVisible) prompt.Open();
    else if (slider.IsVisible) Dismiss();
    else if (Board.One.Reading != null || !Board.One.NextAnswer()) Choose();
  }
  string Suggested { get { var reading = Board.One.Reading; return reading == null ? null : Board.One.Suggest(reading[1]); } }
  // 답변이 떠 있을 때의 Enter. 추천 문장이 있으면 꾹 누르는 것일 수 있어서 뗄 때 닫고, 없으면 바로 닫는다.
  void Close(bool pressed) {
    if (pressed && Suggested != null) { taking.Start(); return; }
    if (!pressed && !taking.Enabled) return;
    taking.Stop();
    if (Board.One.Reading != null) Board.One.NextAnswer();
  }
  // 답변이 떠 있을 때 친 글자. 입력창을 열고 거기에 다시 친다.
  void Write() {
    try { if (Board.One.Reading != null && !slider.IsVisible) { Board.One.Keep(); Choose(true); } }
    finally { BeginInvoke((Action)hook.Replay); }
  }
  // 입력창과 함께 그 답변도 닫는다
  void Dismiss() {
    slider.Shut();
    var reading = Board.One.Reading;
    if (from != null && reading != null && reading[1] == from[1]) Board.One.NextAnswer(); // 쓰는 사이에 새로 온 답은 닫지 않는다
  }
  string[] from; // 입력창을 열 때 떠 있던 답변의 에이전트
  // 세션을 읽는 데 1초쯤 걸려서 지난번 목록을 먼저 보여 준다.
  // typed: 답변 창에서 바로 쓰기 시작했다
  async void Choose(bool typed = false) {
    if (slider.IsVisible) { slider.Shut(); return; }
    slider.Open(from = Board.One.Reading, typed);
    try { await List(); }
    catch (Exception error) { slider.Shut(); Fail(null, error, null); }
  }
  async Task List() {
    var all = Core.Choices(await Core.Agents());
    Func<string[], bool> closed = t => Settings.Ask != "" && t != null && !all.Any(a => a != null && a.Session == t[1]);
    if (closed(Core.Target())) Core.Choose(null);
    slider.Fill(all);
    if (recording && card != null && !hands && !joining && closed(card.Target)) { card.Target = null; card.Session = Slider.NewName; Board.One.Changed(card); } // 마지막에 말한 에이전트를 그새 닫았다
  }
  // 켜자마자 읽어 두면 처음 열 때부터 고를 수 있다. Tern이 아직 꺼져 있으면 열 때 다시 읽는다.
  async void Preload() { try { await List(); } catch (Exception) { } }

  async void Finish(bool send) {
    var text = "";
    var mine = card;
    var join = joining;
    if (mine == null) {
      var target = Core.Target();
      mine = new Card(Look.Work, target == null ? Slider.NewName : target[1], "", "", 0) { Target = target };
    }
    try {
      byte[] wav;
      try { wav = recorder.Stop(); } finally { Discard(); }
      mine.Set(Look.Work, "받아쓰는 중…", "", 0);
      text = wav.Length < 44 + Recorder.Second / 10 ? "" : await Core.Transcribe(wav); // 에이전트를 바꾸자마자 떼면 소리가 거의 없다
      if (text == "") { mine.Set(Look.Error, "들린 말이 없습니다", "", 2000); return; }
      if (join && !mine.Gone) {
        slider.Draft(text);
        if (slider.IsVisible) mine.Close();
        else mine.Set(Look.Error, "쓰던 글에 이어 썼습니다", "키를 짧게 누르면 이어서 쓸 수 있습니다.", 3000); // 받아쓰는 사이에 입력창을 닫았다
        return;
      }
      if (!send) throw new Exception("3분이 넘어 보내지 않았습니다");
      if (mine.Gone) return;
      if (prompt.Writing && mine.Target != null && mine.Target[0] == prompt.Target[0]) { mine.Close(); prompt.Draft(text); return; }
      mine.Set(Look.Wait, text, "키를 짧게 누르거나 Esc로 취소", 0);
      var stop = waiting = new TaskCompletionSource<bool>();
      hook.Waiting = true;
      var cancelled = await Task.WhenAny(stop.Task, Task.Delay(Card.WaitMs)) == stop.Task;
      if (waiting == stop) { waiting = null; hook.Waiting = hook.Send != null; } // 그새 헤드폰으로 새 말을 시작했을 수 있다
      if (cancelled || mine.Gone) {
        slider.Draft(text);
        mine.Set(Look.Error, "보내지 않았습니다", "글은 입력칸에 남겨 뒀습니다. 키를 짧게 누르면 고칠 수 있습니다.", 3000);
        return;
      }
    } catch (Exception error) { Fail(mine, error, text); return; }
    Deliver(mine, text);
  }
  static async void Reply(Question question, string text, bool approved) {
    var mine = new Card(Look.Work, question.Session, "보내는 중…", question.Approval ? "" : text, 0) { Target = new[] { question.Pane.ToString(), question.Session } };
    try {
      if (question.Agent != null) {
        var rest = await Task.Run(() => question.Agent.Answer(question));
        if (rest == null) { mine.Set(Look.Done, "답했습니다", "", 2500); return; }
        Deliver(mine, rest);
        return;
      }
      if (question.Approval) { await Core.Approve(question, approved); mine.Set(Look.Done, approved ? "승인했습니다" : "거부했습니다", "", 2500); return; }
      await Core.CloseForm(question);
    } catch (Exception error) { Fail(mine, error, question.Approval ? null : text); return; }
    Deliver(mine, text);
  }
  static async void Deliver(Card mine, string text) {
    try {
      mine.Set(Look.Work, "보내는 중…", text, 0);
      var follower = await Core.Send(mine.Target, text);
      if (Core.Opens(mine.Target)) mine.Target = null; // 이어서 하는 말은 방금 연 에이전트가 이름으로 받는다
      Sound.Play("sent");
      if (follower != null) mine.Follow(follower);
      else { Core.Use(mine.Session, DateTime.UtcNow); mine.Set(Look.Done, "보냈습니다", text, 3500); }
    } catch (Exception error) { Fail(mine, error, text); }
  }

}

// 콜백이 늦으면 Windows가 훅을 떼어 버리므로 전용 스레드에서 돈다.
class KeyHook {
  const int Escape = 0x1B, Mask = 0xE8;
  static volatile int[] wanted = new int[0];
  public static void Use(int[] keys) { wanted = keys; }
  static bool Wanted(int code) {
    foreach (var key in wanted) if ((key & 0xFFFF) == code && (code == Shortcut.Copilot || Pressed() == key >> 16)) return true;
    return false;
  }
  [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
  static int Pressed() { return new[] { 0x11, 0x12, 0x10, 0x5B, 0x5C }.Where(k => GetAsyncKeyState(k) < 0).Aggregate(0, (all, k) => all | Shortcut.Modifier(k)); }

  // 새로 정할 키를 받는 동안 모든 키를 여기로 돌린다. 그만두면 0을 알린다.
  public static volatile Action<int, int> Capture;
  static int with, last, taken, takenWith;
  public static void Grab(Action<int, int> done) { with = last = taken = takenWith = 0; Capture = done; }
  static void Take(int code, bool pressed) {
    var bit = Shortcut.Modifier(code);
    if (pressed) {
      last = code;
      if (bit != 0) with |= bit;
      else if (taken == 0) { taken = code; takenWith = with; }
      return;
    }
    // 뗄 때 정한다. 누를 때 정하면 이어지는 반복 신호가 새 키로 들어간다.
    var done = Capture;
    if (bit != 0) with &= ~bit;
    if (taken == 0 ? bit == 0 || last != code || with != 0 : code != taken) return;
    Capture = null;
    done(code == Escape ? 0 : takenWith, code == Escape ? 0 : code);
  }
  static long injected;
  // 사람이 아니라 프로그램이 마우스나 키보드를 움직인 마지막 때. Windows가 그런 입력에 표식을 붙인다.
  public static DateTime Injected { get { return new DateTime(Interlocked.Read(ref injected), DateTimeKind.Utc); } }
  static void Mark() { Interlocked.Exchange(ref injected, DateTime.UtcNow.Ticks); }
  // Enter로 답변 닫기. 다른 프로그램에서 쓰던 글의 Enter를 빼앗지 않게, 지금 창에 쓰다 만 글이 있으면 3초, 없으면 1초는 쉬었을 때만 받는다.
  // 잘못 받아도 Enter를 한 번 더 누르면 되지만, 잘못 넘기면 쓰다 만 글이 보내진다. 그래서 오래 막지 않는다.
  static object answer; // 지금 펼쳐져 있는 답변
  static long typed;
  static IntPtr draft; // 글자를 치고 아직 Enter를 누르지 않은 창
  bool eating; // 받은 Enter를 뗄 때까지 반복 신호도 삼킨다
  public static volatile bool More; // 줄여서 보여 주는 답변이 떠 있다. ↓를 Enter와 같은 조건으로 받아 전부 펼친다
  bool lowering; // 받은 ↓를 뗄 때까지
  public static void Reading(object now) {
    if (Equals(now, answer)) return;
    front = Own() ? IntPtr.Zero : GetForegroundWindow();
    opened = DateTime.UtcNow.Ticks;
    offered = now != null;
    Volatile.Write(ref answer, now);
  }
  // 답변이 펼쳐지면 맨 앞에 뜬 창처럼, 글자를 치면 이어 쓰는 말로 받는다. 그 뒤에 다른 곳을 눌렀거나, 창을 옮겼거나, 입력창을 그냥 닫았으면 쓰던 프로그램의 것이고, 답변을 누르면 다시 받는다.
  // 한창 치던 글은 빼앗지 않는다(Idle).
  static volatile bool offered;
  static IntPtr front; // 답변이 떴을 때 앞에 있던 창. 우리 창이었으면 0이고 어느 창에서든 받는다.
  static long opened;
  public static void Decline() { offered = false; }
  static bool Offered { get {
    var now = GetForegroundWindow();
    return offered && (front == IntPtr.Zero || now == front) && DateTime.UtcNow.Ticks - opened > TimeSpan.TicksPerSecond * 3 / 10 && Idle && (Pressed() & ~4) == 0 && !Own();
  } }
  static bool Letter(int code) { return code >= 0x30 && code <= 0x5A || code >= 0x60 && code <= 0x6F || code >= 0xBA && code <= 0xC0 || code >= 0xDB && code <= 0xDF || code == 0xE2; }
  // 입력창이 열리는 동안 친 키를 모아 두었다가 Replay에서 차례대로 다시 친다. {키, 스캔 코드, Shift}
  static readonly IntPtr Again = (IntPtr)0x564B; // 다시 친 키라는 표식
  readonly Queue<int[]> caught = new Queue<int[]>();
  bool catching; // caught를 잠그고 본다
  int repeating;
  bool Catch(ref Key key, bool pressed) {
    lock (caught) {
      if (!catching && !(pressed && (key.Flags & 0x10) == 0 && Letter(key.Code) && Offered) || Shortcut.Modifier(key.Code) != 0) return false;
      if (!pressed) repeating = 0;
      else if (key.Code != repeating) caught.Enqueue(new[] { repeating = key.Code, key.Scan, Pressed() & 4 });
      if (catching) return true;
      return catching = true;
    }
  }
  public void Replay() {
    while (true) {
      int[] key;
      lock (caught) {
        if (caught.Count == 0) { catching = false; repeating = 0; return; }
        key = caught.Dequeue();
      }
      var shift = key[2] != 0 && (Pressed() & 4) == 0; // 벌써 뗐으면 대신 누른다
      if (shift) Type(0x10, 0x2A, 0);
      Type(key[0], key[1], 0); Type(key[0], key[1], 2);
      if (shift) Type(0x10, 0x2A, 2);
    }
  }
  static void Type(int code, int scan, int flags) { keybd_event((byte)code, (byte)scan, flags, Again); }
  static bool Idle { get { return DateTime.UtcNow.Ticks - typed > (draft != IntPtr.Zero && draft == GetForegroundWindow() ? 3 : 1) * TimeSpan.TicksPerSecond; } }
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
  static readonly int self = Process.GetCurrentProcess().Id;
  static bool Own() { int process; GetWindowThreadProcessId(GetForegroundWindow(), out process); return process == self; } // 입력창과 질문 창은 Enter를 직접 받는다
  delegate IntPtr Proc(int code, IntPtr message, ref Key key);
  [StructLayout(LayoutKind.Sequential)] struct Key { public int Code, Scan, Flags, Time; public IntPtr Extra; }
  [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc proc, IntPtr module, int thread);
  [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, ref Key key);
  [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);
  [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

  volatile bool held;
  int holding; // 누르고 있는 키. 다른 단축키를 눌렀다 떼도 이 키를 뗄 때까지 이어진다.
  public volatile bool Waiting; // 보내기 직전인 말이 있다
  public volatile Action Send; // 헤드폰으로 말하는 동안, 재생 버튼을 누르면 할 일
  readonly Proc proc, mouse; // GC가 거두지 않게 잡아 둔다
  public bool Held { get { return held; } }
  public void Release() { held = false; }

  [StructLayout(LayoutKind.Sequential)] struct Spot { public int X, Y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Spot at);

  public KeyHook(Action down, Action<long> up, Action cancel, Action<int> side, Action<bool> enter, Action whole, Action write) {
    var since = new Stopwatch();
    proc = (int code, IntPtr message, ref Key key) => {
      if (code < 0 || key.Extra == Again) return CallNextHookEx(IntPtr.Zero, code, message, ref key);
      var pressed = (int)message == 0x100 || (int)message == 0x104;
      var send = Send;
      if (key.Code == 0xB3 && send != null) { if (pressed) send(); return (IntPtr)1; } // 재생 버튼
      if ((key.Flags & 0x10) != 0 && key.Code != Mask) Mark();
      if (Capture != null) { Take(key.Code, pressed); return (IntPtr)1; }
      if (held && key.Code == holding || Wanted(key.Code)) {
        if (pressed && !held) {
          held = true;
          holding = key.Code;
          since.Restart();
          // Copilot 키는 Win+Shift+F23이다. F23만 삼키면 Win을 혼자 눌렀다 뗀 것이 되어 시작 메뉴가 열린다. Alt가 든 단축키도 같다.
          keybd_event(Mask, 0, 0, IntPtr.Zero);
          keybd_event(Mask, 0, 2, IntPtr.Zero);
          down();
        } else if (!pressed && held && key.Code == holding) { held = false; up(since.ElapsedMilliseconds); }
        return (IntPtr)1;
      }
      if (key.Code == Escape && pressed && (held || Waiting)) { cancel(); return (IntPtr)1; }
      if (held && (key.Code == 0x25 || key.Code == 0x27)) { if (pressed) side(key.Code == 0x27 ? 1 : -1); return (IntPtr)1; }
      var open = catching;
      if (Catch(ref key, pressed)) { if (!open) write(); return (IntPtr)1; }
      if (key.Code == 0x0D && (key.Flags & 0x10) == 0) {
        if (eating) { eating = pressed; if (!pressed) enter(false); return (IntPtr)1; }
        if (pressed && Volatile.Read(ref answer) != null && Idle && Pressed() == 0 && !Own()) { eating = true; enter(true); return (IntPtr)1; }
      }
      if (key.Code == 0x28 && (key.Flags & 0x10) == 0) {
        if (lowering) { lowering = pressed; return (IntPtr)1; }
        if (pressed && More && Idle && Pressed() == 0 && !Own()) { lowering = true; More = false; whole(); return (IntPtr)1; }
      }
      if (pressed && key.Code != Mask && Shortcut.Modifier(key.Code) == 0) {
        typed = DateTime.UtcNow.Ticks;
        if (key.Code == 0x0D) draft = IntPtr.Zero;
        else if (Letter(key.Code) && (Pressed() & ~4) == 0) draft = GetForegroundWindow(); // Ctrl+C나 화살표는 글이 아니다
      }
      return CallNextHookEx(IntPtr.Zero, code, message, ref key);
    };
    // 마우스 신호는 x, y, 단추, 표식 순서라서 넷째 칸이 표식이다.
    mouse = (int code, IntPtr message, ref Key at) => {
      if (code >= 0 && (at.Time & 1) != 0) Mark();
      if (code >= 0 && Volatile.Read(ref answer) != null && ((int)message == 0x201 || (int)message == 0x204)) {
        int owner;
        GetWindowThreadProcessId(WindowFromPoint(new Spot { X = at.Code, Y = at.Scan }), out owner);
        offered = owner == self;
        front = IntPtr.Zero;
      }
      return CallNextHookEx(IntPtr.Zero, code, message, ref at);
    };
    new Thread(() => {
      SetWindowsHookEx(14, mouse, GetModuleHandle(null), 0);
      if (SetWindowsHookEx(13, proc, GetModuleHandle(null), 0) == IntPtr.Zero) {
        MessageBox.Show("키보드 훅을 걸지 못했습니다 (" + Marshal.GetLastWin32Error() + ")", "VoiceKey");
        Environment.Exit(1);
      }
      Application.Run();
    }) { IsBackground = true }.Start();
  }
}

static class Program {
  [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

  static bool Inherit(Mutex mutex) { try { return mutex.WaitOne(20000); } catch (AbandonedMutexException) { return true; } }

  [STAThread]
  static int Main(string[] args) {
    var helped = Headset.Run(args);
    if (helped != null) return helped.Value;
    // 어느 칸에서 실행했든 창 전체를 보게 한다.
    foreach (var name in new[] { "TERN_PANE", "TERN_WINDOW_KEY", "TERN_PANE_SOCKET" }) Environment.SetEnvironmentVariable(name, null);
    var testWav = args.Length == 2 && args[0] == "--wav" ? args[1] : null; // 점검용: 녹음한 소리 대신 이 파일을 받아쓴다
    bool first;
    using (var mutex = new Mutex(true, testWav == null ? "VoiceKey" : "VoiceKeyTest", out first)) {
      if (!first && !(args.Contains("--updated") && Inherit(mutex))) return 0; // 업데이트했으면 옛 버전이 끝나기를 기다린다
      SetProcessDPIAware();
      Application.EnableVisualStyles();
      using (new App(testWav)) System.Windows.Threading.Dispatcher.Run();
    }
    return 0;
  }
}
