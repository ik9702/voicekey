# bash build.sh [출력 폴더]   기본: %LOCALAPPDATA%\VoiceKey (실행 중이면 먼저 종료)
cd "$(dirname "$0")" || exit 1
out="${1:-$LOCALAPPDATA/VoiceKey}"
mkdir -p "$out"
net=/c/Windows/Microsoft.NET/Framework64/v4.0.30319
$net/csc.exe -nologo -codepage:65001 -optimize -target:winexe "-out:$out/VoiceKey.exe" -win32icon:icon.ico "-lib:C:/Windows/Microsoft.NET/Framework64/v4.0.30319/WPF" \
  -r:System.Net.Http.dll -r:System.IO.Compression.dll -r:System.Web.Extensions.dll -r:System.Management.dll -r:System.Security.dll -r:System.Speech.dll \
  -r:lib/WpfMath.dll -r:lib/XamlMath.Shared.dll -resource:lib/WpfMath.dll,WpfMath.dll -resource:lib/XamlMath.Shared.dll,XamlMath.Shared.dll \
  -r:WindowsBase.dll -r:PresentationCore.dll -r:PresentationFramework.dll -r:System.Xaml.dll \
  -resource:sounds/start.wav,start.wav -resource:sounds/sent.wav,sent.wav -resource:sounds/done.wav,done.wav -resource:sounds/ask.wav,ask.wav VoiceKey.cs View.cs Prompt.cs Settings.cs Local.cs Headset.cs
