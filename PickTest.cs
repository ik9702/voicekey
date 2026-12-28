// 고르는 창: 번호 붙이기, 같은 세션 같은 색, 화살표 이동. 창을 띄우지 않고 pick.png로 그린다. 빈 폴더에 빌드해 실행한다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Pick {
  static int bad;
  static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) bad++; }
  static object Call(Type type, object on, string name, params object[] args) {
    return type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public).Invoke(on, args);
  }
  static Agent New(long id, string group, string name = null) { return new Agent { Id = id, Group = group, Session = name ?? group, Title = "하는 일 " + id }; }

  [STAThread]
  static int Main() {
    foreach (var name in new[] { "TERN_PANE", "TERN_WINDOW_KEY", "TERN_PANE_SOCKET" }) Environment.SetEnvironmentVariable(name, null);
    foreach (var a in Core.Agents().Result) Console.WriteLine("     " + a.Group + " > " + a.Session);
    // 직접 연 것 셋 사이에 이름 붙은 탭 하나
    var agents = new List<Agent> { New(1, "alpha"), New(2, "alpha", "alpha 2"), New(3, "alpha"), New(4, "음성 1"), New(5, "음성 2"), New(6, "beta"), New(7, "beta") };
    Core.Number(agents);
    Check(string.Join(",", agents.Select(a => a.Session)) == "alpha,alpha 2,alpha 3,음성 1,음성 2,beta,beta 2", "names " + string.Join(",", agents.Select(a => a.Session)));
    Func<string, object> hue = n => Call(typeof(Float), null, "Hue", n);
    Check(hue("alpha 3") == hue("alpha") && hue("beta 2") == hue("beta"), "same session, same colour");
    Check(hue("음성 1") != hue("음성 2") && hue("beta") != hue("alpha"), "other sessions differ");

    Core.Choose(null);
    var slider = new Slider();
    slider.Fill(new Agent[] { null }.Concat(agents).ToList());
    Action<Key, string> press = (key, want) => {
      Call(typeof(Slider), slider, "Press", key);
      var now = Core.Target() == null ? "새 세션" : Core.Target()[1];
      Check(now == want, key + " -> " + now);
    };
    press(Key.Down, "새 세션");
    press(Key.Right, "alpha"); press(Key.Down, "alpha 2"); press(Key.Down, "alpha 3"); press(Key.Down, "alpha"); press(Key.Up, "alpha 3");
    press(Key.Right, "음성 1"); press(Key.Left, "alpha"); press(Key.Left, "새 세션"); press(Key.Left, "beta");
    press(Key.Tab, "beta 2"); press(Key.Tab, "새 세션"); press(Key.Tab, "alpha"); press(Key.Tab, "alpha 2");
    slider.Draft("쓰는 중");
    press(Key.Down, "alpha 2"); press(Key.Right, "alpha 2"); press(Key.Tab, "alpha 3");

    // 세션마다 맨 끝에 "새 에이전트" 칸
    slider = new Slider();
    Core.Choose(null);
    slider.Fill(Core.Choices(agents));
    press(Key.Right, "alpha"); press(Key.Up, "alpha · 새 에이전트"); press(Key.Up, "alpha 3"); press(Key.Down, "alpha · 새 에이전트"); press(Key.Down, "alpha");
    press(Key.Left, "새 세션"); press(Key.Left, "beta"); press(Key.Up, "beta · 새 에이전트");
    slider.Fill(Core.Choices(agents));
    press(Key.Up, "beta 2"); press(Key.Down, "beta · 새 에이전트");
    Check(hue("beta · 새 에이전트") == hue("beta"), "new agent slot has the session's colour");
    Check(slider.Beside(new[] { "3", "alpha 3" }, 1).Id == 4 && slider.Beside(Core.Target(), 1) == null && slider.Beside(Core.Target(), -1).Id == 7, "talking: arrows skip the slots");

    var all = (FrameworkElement)slider.Content;
    slider.Content = null;
    all.Margin = new Thickness(20);
    all.Measure(new Size(1300, 600)); all.Arrange(new Rect(0, 0, 1300, all.DesiredSize.Height)); all.UpdateLayout();
    var picture = new RenderTargetBitmap(1300, (int)all.DesiredSize.Height, 96, 96, PixelFormats.Pbgra32);
    picture.Render(all);
    var png = new PngBitmapEncoder();
    png.Frames.Add(BitmapFrame.Create(picture));
    using (var file = File.Create(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "pick.png"))) png.Save(file);
    return bad;
  }
}
