// 블루투스 헤드폰의 버튼을 길게 누르면 오는 "음성 비서 호출"(AT+BVRA)을 받는다. Windows는 이 신호를 앱에 주지 않아서
// 블루투스 진단 기록(ETW)에서 읽는데, 거기에는 관리자 권한이 필요하다. 그래서 읽기만 하는 도우미를 따로 켜 두고, VoiceKey는 이벤트로 눌린 것만 전해 듣는다.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Headset {
  const string Task = "VoiceKeyHeadset";
  // 관리자 권한으로 도는 파일이라, 다른 프로그램이 바꿔치기할 수 없는 곳에 둔다.
  static readonly string Place = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VoiceKey"), Exe = Path.Combine(Place, Task + ".exe");
  public static bool On { get { return File.Exists(Exe); } }

  static EventWaitHandle bell, knob; // GC가 거두지 않게 잡아 둔다
  public static void Listen(string name, Action pressed, Action turned) {
    bell = new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\" + name);
    ThreadPool.RegisterWaitForSingleObject(bell, delegate { pressed(); }, null, -1, false);
    knob = new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\" + name + ".Volume");
    ThreadPool.RegisterWaitForSingleObject(knob, delegate { turned(); }, null, -1, false);
  }

  // 관리자 승인을 받아 이 실행 파일을 다시 켠다. 거절하면 Win32Exception이 난다.
  public static void Turn(bool on) {
    using (var process = Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath, on ? "--headset-on" : "--headset-off") { Verb = "runas", UseShellExecute = true })) {
      process.WaitForExit();
      if (process.ExitCode != 0 || On != on) throw new Exception("헤드폰 도우미를 " + (on ? "설치" : "제거") + "하지 못했습니다 (" + process.ExitCode + ")");
    }
  }

  // 관리자 권한으로 도는 쪽. 도우미의 일이 아니면 null.
  public static int? Run(string[] args) {
    var what = args.Length == 1 ? args[0] : "";
    try {
      if (what == "--headset-on") {
        Remove();
        Directory.CreateDirectory(Place);
        File.Copy(System.Windows.Forms.Application.ExecutablePath, Exe);
        var code = Shell("$ErrorActionPreference = 'Stop'; Register-ScheduledTask " + Task + " -Force -Description 'VoiceKey: 블루투스 헤드폰 버튼을 길게 누른 것을 알린다'" +
          " -Action (New-ScheduledTaskAction -Execute '\"" + Exe.Replace("'", "''") + "\"' -Argument '--headset') -Trigger (New-ScheduledTaskTrigger -AtStartup)" +
          " -Principal (New-ScheduledTaskPrincipal -UserId SYSTEM -LogonType ServiceAccount -RunLevel Highest)" +
          " -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0 -RestartCount 99 -RestartInterval (New-TimeSpan -Minutes 1)); Start-ScheduledTask " + Task);
        if (code != 0) Remove();
        return code;
      }
      if (what == "--headset-off") { Remove(); return 0; }
      if (what == "--headset") return Watch("VoiceKey.Headset");
    } catch (Exception) { return 1; }
    return null;
  }
  static void Remove() {
    Shell("Stop-ScheduledTask " + Task + "; Unregister-ScheduledTask " + Task + " -Confirm:$false");
    for (var i = 0; ; i++) {
      try { File.Delete(Exe); return; }
      catch (DirectoryNotFoundException) { return; }
      catch (UnauthorizedAccessException) { if (i == 20) throw; Thread.Sleep(200); } // 도우미가 아직 끝나는 중이다
    }
  }
  static int Shell(string script) {
    var path = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
    using (var process = Process.Start(new ProcessStartInfo(path, "-NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(script))) { UseShellExecute = false, CreateNoWindow = true })) {
      process.WaitForExit();
      return process.ExitCode;
    }
  }

  // 기록은 메모리로만 지나가고, 찾는 글자가 아니면 버린다. 누른 채로는 신호가 한 번만 오고 뗀 것은 오지 않는다.
  // 비서가 켜져 있다고 여기는 헤드폰은 1 대신 0을 보내므로 둘 다 누른 것으로 친다.
  static readonly byte[] Call = Encoding.ASCII.GetBytes("AT+BVRA="), Volume = Encoding.ASCII.GetBytes("AT+VGS=");
  public static bool Called(byte[] data) { return Has(data, Call, '1'); }
  // 비서가 켜져 있는 동안 볼륨 버튼을 누르면 통화 음량을 알린다. 이미 끝까지 올렸거나 내렸으면 오지 않는다.
  public static bool Turned(byte[] data) { return Has(data, Volume, '9'); }
  static bool Has(byte[] data, byte[] word, char most) {
    for (var i = 0; i + word.Length < data.Length; i++) {
      var n = 0;
      while (n < word.Length && data[i + n] == word[n]) n++;
      if (n == word.Length && data[i + n] >= '0' && data[i + n] <= most) return true;
    }
    return false;
  }

  delegate void Record(IntPtr record);
  static Record each;
  // 구조체가 크고 쓰는 칸은 몇 개뿐이라, 64비트에서의 자리에 바로 적는다.
  static int Watch(string name) {
    const int Props = 120, Room = 1024, Log = 448;
    var bluetooth = new Guid("8A1F9517-3A8C-4A9E-A018-4F17A200F277"); // Microsoft-Windows-BTH-BTHPORT
    ulong session;
    var props = Marshal.AllocHGlobal(Props + Room);
    Action fill = () => {
      Marshal.Copy(new byte[Props + Room], 0, props, Props + Room);
      Marshal.WriteInt32(props, 0, Props + Room);
      Marshal.WriteInt32(props, 40, 1); // 시계: QPC
      Marshal.WriteInt32(props, 44, 0x20000); // WNODE_FLAG_TRACED_GUID
      Marshal.WriteInt32(props, 48, 64); // 버퍼 KB
      Marshal.WriteInt32(props, 64, 0x110); // 실시간, 비우는 간격은 밀리초
      Marshal.WriteInt32(props, 68, 100);
      Marshal.WriteInt32(props, 116, Props); // 이름이 들어갈 자리
    };
    fill();
    ControlTrace(0, Task, props, 1); // 지난번에 갑자기 꺼져 남은 것을 닫는다
    fill();
    var code = StartTrace(out session, Task, props);
    if (code != 0) return code;
    code = EnableTraceEx2(session, ref bluetooth, 1, 5, 0x8000000000000000, 0, 0, IntPtr.Zero); // 오간 신호 그대로(HCI)
    if (code != 0) { fill(); ControlTrace(0, Task, props, 1); return code; }
    each = record => {
      var data = new byte[(ushort)Marshal.ReadInt16(record, 86)];
      Marshal.Copy(Marshal.ReadIntPtr(record, 96), data, 0, data.Length);
      EventWaitHandle bell;
      var heard = Called(data) ? name : Turned(data) ? name + ".Volume" : null;
      if (heard != null && EventWaitHandle.TryOpenExisting(@"Global\" + heard, System.Security.AccessControl.EventWaitHandleRights.Modify, out bell)) using (bell) bell.Set(); // VoiceKey가 꺼져 있으면 없다
    };
    var log = Marshal.AllocHGlobal(Log);
    Marshal.Copy(new byte[Log], 0, log, Log);
    Marshal.WriteIntPtr(log, 8, Marshal.StringToHGlobalUni(Task));
    Marshal.WriteInt32(log, 28, 0x10000100); // 실시간, EVENT_RECORD로 받기
    Marshal.WriteIntPtr(log, 424, Marshal.GetFunctionPointerForDelegate(each));
    var trace = OpenTrace(log);
    if (trace == ulong.MaxValue) return Marshal.GetLastWin32Error();
    return ProcessTrace(new[] { trace }, 1, IntPtr.Zero, IntPtr.Zero) | 0x10000; // 끝날 일이 없다. 끝나면 실패로 알려서 다시 켜지게 한다
  }
  [DllImport("advapi32.dll", EntryPoint = "StartTraceW", CharSet = CharSet.Unicode)] static extern int StartTrace(out ulong session, string name, IntPtr props);
  [DllImport("advapi32.dll", EntryPoint = "ControlTraceW", CharSet = CharSet.Unicode)] static extern int ControlTrace(ulong session, string name, IntPtr props, int what);
  [DllImport("advapi32.dll")] static extern int EnableTraceEx2(ulong session, ref Guid provider, int what, byte level, ulong any, ulong all, int timeout, IntPtr more);
  [DllImport("advapi32.dll", EntryPoint = "OpenTraceW", SetLastError = true)] static extern ulong OpenTrace(IntPtr log);
  [DllImport("advapi32.dll")] static extern int ProcessTrace(ulong[] traces, int count, IntPtr from, IntPtr to);
}
