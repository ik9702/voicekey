// Tern 없이 omp를 직접 띄워 대화한다. 표준 입출력으로 JSON을 한 줄씩 주고받는다(omp --mode rpc-ui).
// 진행 상황과 답변은 Tern을 쓸 때와 같이 omp 세션 기록에서 읽는다. VoiceKey가 꺼지면 omp도 꺼지고, 다음에 말하면 기록에서 이어진다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Json = System.Collections.Generic.Dictionary<string, object>;

class Local {
  const int Most = 9; // 목록에 남기는 수. 더 열면 가장 오래 안 쓴 것을 뺀다. 기록은 남는다.
  static readonly string Place = Path.Combine(Application.StartupPath, "agents.txt"); // 한 줄에 "ID<탭>이름<탭>기록 파일<탭>처음 한 말". 최근에 쓴 것이 끝
  static readonly List<Local> all = !File.Exists(Place) ? new List<Local>() : File.ReadAllLines(Place).Select(l => l.Split('\t')).Where(p => p.Length == 4)
    .Select(p => new Local { id = long.Parse(p[0]), name = p[1], file = p[2], title = p[3] }).ToList();
  public static event Action<Question> Asked;
  public static event Action<string> Dropped; // 더 기다리지 않는 질문의 ID

  long id;
  string name, file = "", title = "";
  Process process;
  volatile bool working;
  int count;
  readonly Dictionary<string, TaskCompletionSource<Json>> waits = new Dictionary<string, TaskCompletionSource<Json>>();
  readonly HashSet<string> open = new HashSet<string>(); // 답을 기다리는 질문

  public static string OmpPath {
    get {
      return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Concat(new[] { @"%USERPROFILE%\.bun\bin", @"%USERPROFILE%\.local\bin", @"%LOCALAPPDATA%\Tern\omp\bin" })
        .Where(folder => folder.Trim() != "").Select(folder => Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')).TrimEnd('\\') + @"\omp.exe").FirstOrDefault(File.Exists);
    }
  }
  public static List<Agent> List() {
    lock (all) return all.Select(a => new Agent { Id = a.id, Session = a.name, Group = a.name, Title = a.title, Program = "omp.exe" }).Reverse().ToList();
  }
  public static List<string> Busy() { lock (all) return all.Where(a => a.working).Select(a => a.name).ToList(); }
  static void Save() { lock (all) File.WriteAllLines(Place, all.Select(a => a.id + "\t" + a.name + "\t" + a.file + "\t" + a.title)); }

  public static async Task<Follower> Send(string[] target, string text) {
    Local agent, old = null;
    lock (all) {
      target = target ?? Core.Target(); // 앞서 한 말이 새 에이전트를 여는 동안 이어서 말했으면 그 에이전트로 보낸다
      agent = target == null ? null : all.FirstOrDefault(a => a.id.ToString() == target[0]) ?? all.FirstOrDefault(a => a.name == target[1]);
      if (agent == null) {
        var number = 1;
        while (all.Any(a => a.name == "에이전트 " + number)) number++;
        agent = new Local { id = DateTime.UtcNow.Ticks, name = "에이전트 " + number, title = text.Length > 60 ? text.Substring(0, 60) + "…" : text };
        Core.Choose(new Agent { Id = agent.id, Session = agent.name });
      }
      all.Remove(agent);
      all.Add(agent);
      if (all.Count > Most && (old = all.FirstOrDefault(a => !a.working)) != null) all.Remove(old);
    }
    if (old != null) old.Stop();
    if (agent.open.Count > 0) throw new Exception("'" + agent.name + "'가 질문에 대한 답을 기다리는 중입니다");
    var follower = await Task.Run(() => new Follower(agent.name, text));
    await Task.Run((Action)agent.Start);
    var reply = await agent.Call(new Json { { "type", "prompt" }, { "message", text }, { "streamingBehavior", "steer" } });
    if (!true.Equals(reply["success"])) throw new Exception("omp 오류: " + Follower.Get(reply, "error"));
    var state = await agent.Call(new Json { { "type", "get_state" } });
    if (state.ContainsKey("data") && state["data"] is Json) agent.file = Follower.Get((Json)state["data"], "sessionFile");
    Save();
    return follower;
  }

  void Start() {
    lock (waits) {
      if (process != null) return;
      var path = OmpPath;
      if (path == null) throw new Exception("omp를 찾지 못했습니다. 먼저 설치해 주세요");
      var start = new ProcessStartInfo(path, "--mode rpc-ui --allow-home --append-system-prompt \"" + Core.Narrate + "\"" + (File.Exists(file) ? " --resume \"" + file + "\"" : "")) {
        WorkingDirectory = Settings.Folder, UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
      var made = process = Process.Start(start);
      var error = "";
      made.ErrorDataReceived += (s, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) error = e.Data; };
      made.BeginErrorReadLine();
      new Thread(() => {
        try { for (string line; (line = made.StandardOutput.ReadLine()) != null;) Read(line); } catch (IOException) { }
        Ended(made, error);
      }) { IsBackground = true }.Start();
    }
  }
  void Stop() { lock (waits) if (process != null) process.StandardInput.Close(); }
  void Ended(Process which, string error) {
    TaskCompletionSource<Json>[] left;
    lock (waits) { if (process != which) return; process = null; working = false; left = waits.Values.ToArray(); waits.Clear(); }
    foreach (var wait in left) wait.TrySetException(new Exception("omp가 꺼졌습니다" + (error == "" ? "" : ": " + error)));
    foreach (var question in open.ToArray()) Drop(question);
  }
  void Drop(string question) { lock (open) open.Remove(question); if (Dropped != null) Dropped(question); }

  async Task<Json> Call(Json command) {
    var wait = new TaskCompletionSource<Json>();
    lock (waits) { var key = "vk" + ++count; command["id"] = key; waits[key] = wait; }
    Write(command);
    if (await Task.WhenAny(wait.Task, Task.Delay(60000)) != wait.Task) throw new Exception("omp가 응답하지 않습니다");
    return await wait.Task;
  }
  void Write(Json command) {
    var bytes = Encoding.UTF8.GetBytes(Core.Dump(command) + "\n");
    lock (waits) {
      if (process == null) throw new Exception("omp가 꺼졌습니다");
      process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
      process.StandardInput.BaseStream.Flush();
    }
  }

  void Read(string line) {
    // 답을 쓰는 동안 글자마다 신호가 와서, 쓸 것만 해석한다.
    var type = Regex.Match(line.Substring(0, Math.Min(line.Length, 120)), "\"type\":\"([a-z_]+)\"").Groups[1].Value;
    if (type == "agent_start") working = true;
    if (type == "agent_end") working = false;
    if (type != "response" && type != "extension_ui_request") return;
    Json entry;
    try { entry = (Json)Core.Parse(line); } catch (ArgumentException) { return; }
    var key = Follower.Get(entry, "id");
    if (type == "response") {
      TaskCompletionSource<Json> wait;
      lock (waits) { if (!waits.TryGetValue(key, out wait)) return; waits.Remove(key); }
      Task.Run(() => wait.TrySetResult(entry)); // 이어지는 일이 읽는 스레드를 붙잡지 않게
      return;
    }
    var method = Follower.Get(entry, "method");
    if (method == "cancel") { Drop(Follower.Get(entry, "targetId")); return; }
    var question = Make(entry, method);
    if (question == null) return;
    lock (open) open.Add(key);
    Asked(question);
  }

  static readonly Dictionary<string, string> Korean = new Dictionary<string, string> { { "Approve", "승인" }, { "Deny", "거부" }, { "Approve and execute", "승인하고 실행" }, { "Refine plan", "계획 다시 다듬기" } };
  Question Make(Json entry, string method) {
    var question = new Question { Pane = id, Session = name, Id = Follower.Get(entry, "id"), Agent = this, Method = method, Approval = entry.ContainsKey("approval") };
    var title = Follower.Get(entry, "title");
    question.Approval |= title.StartsWith("Allow tool:"); // 이전 omp는 approval 표식을 보내지 않는다. 승인을 미리 골라 두면 안 된다.
    if (method == "form") {
      var html = Follower.Get(entry, "html");
      question.Items = Sheet.Read(html);
      question.Whole = !Regex.IsMatch(html, @"<booldeck|<select[^>]*\smultiple", RegexOptions.IgnoreCase);
      return question;
    }
    if (method != "select" && method != "confirm" && method != "input" && method != "editor") return null; // 알림처럼 답이 필요 없는 것
    var tool = Regex.Match(title, @"^Allow tool: (.+)").Groups[1].Value;
    var lines = title.Split(new[] { '\n' }, 2);
    question.Items.Add(new Item { Kind = Kind.Head, Text = tool != "" ? tool.Trim() + " 실행" : lines[0] });
    var body = ((lines.Length > 1 ? lines[1] : "") + "\n" + Follower.Get(entry, "message")).Trim();
    if (body != "") question.Items.Add(new Item { Kind = Kind.Text, Text = body.Length > 1500 ? body.Substring(0, 1500) + "\n… (잘림)" : body });
    if (method == "select") foreach (var option in ((object[])entry["options"]).OfType<string>())
      question.Items.Add(new Item { Kind = Kind.Radio, Group = "approval", Value = option, Text = Korean.ContainsKey(option) ? Korean[option] : option.EndsWith(" for this session") ? "이 대화에서는 계속 승인" : option });
    else if (method == "confirm") foreach (var option in new[] { "예", "아니요" }) question.Items.Add(new Item { Kind = Kind.Radio, Group = "approval", Value = option, Text = option });
    else question.Items.Add(new Item { Kind = Kind.Box, Group = "", Title = "답" });
    return question;
  }
  // 고른 답을 돌려준다. 양식에 없는 말을 직접 썼으면 양식을 닫고, 이어서 보낼 글을 돌려준다.
  public string Answer(Question question) {
    lock (open) if (!open.Remove(question.Id)) throw new Exception("이미 끝난 질문입니다");
    var reply = new Json { { "type", "extension_ui_response" }, { "id", question.Id } };
    string rest = null;
    var chosen = question.Items.FirstOrDefault(i => i.On);
    if (question.Method == "form") {
      if (!question.Whole || question.Items.Last().Text.Trim() != "") { reply["cancelled"] = true; rest = Sheet.Answer(question.Items); }
      else reply["data"] = Sheet.Data(question.Items);
    }
    else if (question.Method == "confirm") reply["confirmed"] = chosen != null && chosen.Value == "예";
    else if (question.Method != "select") reply["value"] = question.Items.Last().Text;
    else if (chosen == null) reply["cancelled"] = true;
    else reply["value"] = chosen.Value;
    Write(reply);
    return rest;
  }
}
