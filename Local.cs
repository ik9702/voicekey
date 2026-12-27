// Tern 없이 omp나 Claude Code를 직접 띄워 대화한다. 표준 입출력으로 JSON을 한 줄씩 주고받는다(omp --mode rpc-ui, claude -p --input-format stream-json).
// 진행 상황과 답변은 Tern을 쓸 때와 같이 세션 기록에서 읽는다. VoiceKey가 꺼지면 에이전트도 꺼지고, 다음에 말하면 기록에서 이어진다.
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
  static readonly string Place = Path.Combine(Application.StartupPath, "agents.txt"); // 한 줄에 "ID<탭>이름<탭>기록<탭>처음 한 말<탭>종류<탭>폴더". 최근에 쓴 것이 끝
  static readonly List<Local> all = !File.Exists(Place) ? new List<Local>() : File.ReadAllLines(Place).Select(l => l.Split('\t')).Where(p => p.Length >= 4)
    .Select(p => new Local { id = long.Parse(p[0]), name = p[1], file = p[2], title = p[3], kind = p.Length > 4 ? p[4] : "omp", folder = p.Length > 5 ? p[5] : Settings.Folder }).ToList();
  public static event Action<Question> Asked;
  public static event Action<string> Dropped; // 더 기다리지 않는 질문의 ID

  long id;
  string name, file = "", title = "", kind, folder; // file: omp는 기록 파일, Claude Code는 세션 ID
  Process process;
  volatile bool working;
  int count;
  readonly Dictionary<string, TaskCompletionSource<Json>> waits = new Dictionary<string, TaskCompletionSource<Json>>();
  readonly HashSet<string> open = new HashSet<string>(); // 답을 기다리는 질문

  public static string Label(string kind) { return kind == "claude" ? "Claude Code" : "omp"; }
  public static string Find(string kind) {
      return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Concat(new[] { @"%USERPROFILE%\.bun\bin", @"%USERPROFILE%\.local\bin", @"%LOCALAPPDATA%\Tern\omp\bin" })
        .Where(folder => folder.Trim() != "").Select(folder => Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')).TrimEnd('\\') + "\\" + kind + ".exe").FirstOrDefault(File.Exists);
  }
  public static List<Agent> List() {
    lock (all) return all.Select(a => new Agent { Id = a.id, Session = a.name, Group = a.name, Title = a.title, Program = a.kind + ".exe" }).Reverse().ToList();
  }
  public static string Owner(string path) { lock (all) return all.Where(a => a.file != "" && (a.file == path || a.file == Path.GetFileNameWithoutExtension(path))).Select(a => a.name).FirstOrDefault() ?? ""; }
  static void Save() { lock (all) File.WriteAllLines(Place, all.Select(a => a.id + "\t" + a.name + "\t" + a.file + "\t" + a.title + "\t" + a.kind + "\t" + a.folder)); }

  public static async Task<Follower> Send(string[] target, string text) {
    Local agent, old = null;
    lock (all) {
      target = target ?? Core.Target(); // 앞서 한 말이 새 에이전트를 여는 동안 이어서 말했으면 그 에이전트로 보낸다
      agent = target == null ? null : all.FirstOrDefault(a => a.id.ToString() == target[0]) ?? all.FirstOrDefault(a => a.name == target[1]);
      if (agent == null) {
        var number = 1;
        while (all.Any(a => a.name == "에이전트 " + number)) number++;
        agent = new Local { id = DateTime.UtcNow.Ticks, name = "에이전트 " + number, kind = Settings.Mode, folder = Settings.Folder, title = text.Length > 60 ? text.Substring(0, 60) + "…" : text };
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
    if (agent.kind == "claude") { await agent.Say(text); Save(); return follower; }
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
      var path = Find(kind);
      if (path == null) throw new Exception(Label(kind) + "를 찾지 못했습니다. 먼저 설치해 주세요");
      var args = " --append-system-prompt \"" + Core.Narrate + "\"";
      if (kind == "claude") {
        if (file == "") file = Guid.NewGuid().ToString();
        var known = Directory.Exists(Follower.Claude) && Directory.EnumerateDirectories(Follower.Claude).Any(d => File.Exists(Path.Combine(d, file + ".jsonl")));
        args = "-p --input-format stream-json --output-format stream-json --verbose --permission-prompt-tool stdio" + args + (known ? " --resume " : " --session-id ") + file;
      }
      else args = "--mode rpc-ui --allow-home" + args + (File.Exists(file) ? " --resume \"" + file + "\"" : "");
      var start = new ProcessStartInfo(path, args) {
        WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true,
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
    foreach (var wait in left) wait.TrySetException(new Exception(Label(kind) + "가 꺼졌습니다" + (error == "" ? "" : ": " + error)));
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
  // Claude Code는 받았다는 답을 하지 않는다. 쉬고 있었으면 첫 신호가 올 때까지 기다려, 켜지지 못한 것을 알아챈다.
  async Task Say(string text) {
    var idle = !working;
    var wait = new TaskCompletionSource<Json>();
    if (idle) lock (waits) waits["first"] = wait;
    working = true;
    Write(new Json { { "type", "user" }, { "message", new Json { { "role", "user" }, { "content", text } } } });
    if (idle && await Task.WhenAny(wait.Task, Task.Delay(60000)) != wait.Task) throw new Exception("Claude Code가 응답하지 않습니다");
    if (idle) await wait.Task;
  }
  void Write(Json command) {
    var bytes = Encoding.UTF8.GetBytes(Core.Dump(command) + "\n");
    lock (waits) {
      if (process == null) throw new Exception(Label(kind) + "가 꺼졌습니다");
      process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
      process.StandardInput.BaseStream.Flush();
    }
  }

  void ReadClaude(string line) {
    TaskCompletionSource<Json> first;
    lock (waits) if (waits.TryGetValue("first", out first)) waits.Remove("first");
    if (first != null) Task.Run(() => first.TrySetResult(null));
    if (line.Contains("\"type\":\"result\"")) working = false;
    if (!line.StartsWith("{\"type\":\"control_")) return;
    Json entry;
    try { entry = (Json)Core.Parse(line); } catch (ArgumentException) { return; }
    var key = Follower.Get(entry, "request_id");
    if (Follower.Get(entry, "type") == "control_cancel_request") { Drop(key); return; }
    var request = entry.ContainsKey("request") ? entry["request"] as Json : null;
    if (request == null || Follower.Get(request, "subtype") != "can_use_tool") return;
    var input = request["input"] as Json ?? new Json();
    var tool = Follower.Get(request, "tool_name");
    var question = new Question { Pane = id, Session = name, Id = key, Agent = this, Method = tool == "AskUserQuestion" ? "questions" : "permission", Approval = tool != "AskUserQuestion", Input = input };
    Action<Kind, string> add = (shape, text) => question.Items.Add(new Item { Kind = shape, Text = text });
    if (question.Approval) {
      var why = Follower.Get(request, "description");
      add(Kind.Head, why != "" ? why : tool + " 실행");
      foreach (var pair in input) if (pair.Key != "description") { var value = pair.Value as string ?? Core.Dump(pair.Value); add(Kind.Text, value.Length > 1500 ? value.Substring(0, 1500) + "\n… (잘림)" : value); }
      foreach (var side in new[] { "승인", "거부" }) question.Items.Add(new Item { Kind = Kind.Radio, Group = "approval", Text = side, Value = side });
    } else {
      foreach (var ask in ((object[])input["questions"]).OfType<Json>()) {
        var title = Follower.Get(ask, "question");
        add(Kind.Head, title);
        foreach (var option in ((object[])ask["options"]).OfType<Json>()) {
          var label = Follower.Get(option, "label"); var more = Follower.Get(option, "description");
          question.Items.Add(new Item { Kind = ask.ContainsKey("multiSelect") && true.Equals(ask["multiSelect"]) ? Kind.Check : Kind.Radio, Group = title, Title = title, Value = label, Text = label + (more == "" ? "" : "  –  " + more) });
        }
      }
      question.Items.Add(new Item { Kind = Kind.Box, Group = "", Title = "직접 쓰기" });
    }
    lock (open) open.Add(key);
    Asked(question);
  }
  void AnswerClaude(Question question) {
    var reply = new Json { { "behavior", "allow" }, { "updatedInput", question.Input } };
    if (question.Approval) {
      if (!question.Items.Any(i => i.On && i.Value == "승인")) reply = new Json { { "behavior", "deny" }, { "message", "사용자가 거부했습니다." } };
    } else {
      // 직접 쓴 글은 고르지 않은 질문의 답이 된다. 모두 골랐으면 마지막 답에 덧붙인다.
      var own = question.Items.Last().Text.Trim();
      var groups = question.Items.Where(i => i.Kind == Kind.Radio || i.Kind == Kind.Check).GroupBy(i => i.Group).ToList();
      var full = groups.All(g => g.Any(i => i.On));
      var answers = new Json();
      foreach (var group in groups) {
        var chosen = group.Where(i => i.On).Select(i => i.Value).ToList();
        if (own != "" && (chosen.Count == 0 || full && group == groups.Last())) chosen.Add(own);
        answers[group.Key] = chosen.Count == 0 ? "고르지 않음" : string.Join(", ", chosen);
      }
      reply["updatedInput"] = new Json(question.Input) { { "answers", answers } };
    }
    Write(new Json { { "type", "control_response" }, { "response", new Json { { "subtype", "success" }, { "request_id", question.Id }, { "response", reply } } } });
  }

  void Read(string line) {
    if (kind == "claude") { ReadClaude(line); return; }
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
    if (kind == "claude") { AnswerClaude(question); return null; }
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
