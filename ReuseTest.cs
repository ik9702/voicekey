using System;
using System.Collections.Generic;
using System.Threading.Tasks;

static class Reuse {
  static int Main() {
    foreach (var name in new[] { "TERN_PANE", "TERN_WINDOW_KEY", "TERN_PANE_SOCKET" }) Environment.SetEnvironmentVariable(name, null);
    try { Run().Wait(); return 0; } catch (Exception e) { Console.WriteLine("FAIL " + e); return 1; }
  }
  static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
  static async Task Watch(Follower f, string want) {
    for (var i = 0; i < 300 && !f.Ended && f.Answer == null; i++) { await Task.Run((Action)f.Poll); await Task.Delay(300); }
    Check((f.Answer ?? "").Contains(want), f.Session + " answer=" + f.Answer);
  }
  static async Task<Follower> Say(string[] target, string text, string want, List<Task> all) {
    var f = await Core.Send(target, text);
    all.Add(Watch(f, want));
    return f;
  }
  static async Task Run() {
    var all = new List<Task>();
    Core.Choose(null);
    // 새 세션이 열리기 전에 연달아 두 번
    var one = Say(null, "기록X. 도구 쓰지 말고 답하세요. 2 더하기 3은? 숫자만", "5", all);
    var two = Say(null, "기록X. 도구 쓰지 말고 답하세요. 40 더하기 2는? 숫자만", "42", all);
    var a = await one; var b = await two;
    Check(a.Session == b.Session, "back-to-back share " + a.Session + " / " + b.Session);
    await Task.WhenAll(all);
    var first = Core.Target();
    Check(first != null && first[1] == a.Session, "new one is chosen");
    var c = await Say(first, "기록X. 도구 쓰지 말고 답하세요. 60 더하기 7은? 숫자만", "67", all);
    Check(c.Session == a.Session, "next message reuses");
    await Task.WhenAll(all);
    // 새 세션을 직접 다시 고르면 새로 연다
    Core.Choose(null);
    var d = await Say(null, "기록X. 도구 쓰지 말고 답하세요. 80 더하기 9는? 숫자만", "89", all);
    Check(d.Session != a.Session, "explicit new opens " + d.Session);
    await Task.WhenAll(all);
    var second = Core.Target();
    // 닫힌 뒤에 말하면 새로 연다
    System.Diagnostics.Process.Start(Core.TernStart("close " + second[0])).WaitForExit();
    var e = await Say(second, "기록X. 도구 쓰지 말고 답하세요. 10 더하기 1은? 숫자만", "11", all);
    await Task.WhenAll(all);
    Check(Core.Target()[0] != second[0], "closed one replaced by " + e.Session);
    foreach (var id in new[] { first[0], Core.Target()[0] }) System.Diagnostics.Process.Start(Core.TernStart("close " + id)).WaitForExit();
  }
}
