# VoiceKey

키 하나로 omp나 Claude Code 에이전트에게 말하거나 타자로 일을 시키고, 진행 상황과 답변을 화면 왼쪽 위 자막으로 보는 Windows 앱.

- **길게 누르고 말하기**: 떠 있는 답변의 에이전트에게, 없으면 골라 둔 에이전트에게 보낸다. 보내기 전 2초 동안 `Esc`로 취소.
- **짧게 누르기**: 세션을 고르고 타자로 보내는 창. 답변이 떠 있으면 그 에이전트에게 이어 쓰고, 한 번 더 누르면 창과 답변을 닫는다. 기다리는 질문이 있으면 그것부터 연다.
- **추천 문장**: Tern에서 도는 omp가 답변 뒤에 제안하는 다음 말을 답변 아래에 띄운다. 누르거나 입력창에서 `→`나 `Tab`을 누르면 채워지고, 보내기는 `Enter`로 한다. omp의 `composer.predictions`가 켜져 있어야 한다(기본값).
- **답변 닫기**: 답변이 떠 있을 때 `Enter`. 답변이 뜬 뒤 다른 글자를 쳤거나 방금까지 타자를 치고 있었으면 닫지 않고 쓰던 프로그램으로 보낸다.
- 모니터가 여러 대면 마우스가 있는 모니터에 띄운다.
- 에이전트가 승인이나 답을 기다리면 화면 전체에 띄운다.
- 듣기 시작, 보냄, 답변 도착, 질문에 짧은 효과음을 낸다. 설정에서 끌 수 있다.

## 필요한 것

- Windows 10 또는 11
- **omp 또는 Claude Code**: 에이전트. 로그인까지 되어 있어야 한다. Claude Code는 `claude.exe`가 있어야 한다(npm으로 깐 `claude.cmd`는 찾지 못한다).
- **Tern**: 없어도 된다. 있으면 Tern에서 이미 도는 에이전트에게 보낼 수 있다. Tern에서 도는 Codex에는 보내기만 되고 답변은 보이지 않는다. Tern에서 새로 여는 에이전트는 omp다.
- **받아쓰기 서버**: OpenAI의 `/audio/transcriptions`와 같은 방식이면 된다. 없으면 타자로만 보낼 수 있다.

## 설치

1. [Releases](https://github.com/ik9702/voicekey/releases)에서 `VoiceKey.zip`을 받아 원하는 폴더에 푼다. 설정이 실행 파일 옆에 저장되므로 `Program Files`는 피한다.
2. `VoiceKey.exe`를 켜면 설정 창이 뜬다. 서명되지 않은 프로그램이라 Windows가 경고할 수 있다.
3. 누를 키와 받아쓰기 서버를 정하고 저장한다.

설정은 나중에 트레이 아이콘을 오른쪽 단추로 눌러 바꾼다.

- **누를 키**: Copilot 키, `F1`~`F12`, 오른쪽 `Ctrl`, `Ctrl + Alt + 글자` 등.
- **받아쓰기 서버**: 비워 두면 omp의 받아쓰기 설정(`~/.omp/agent`)을 쓴다. API 키는 이 Windows 계정만 풀 수 있게 암호화해 저장한다.
- **에이전트**: Tern에서 도는 에이전트에게 보낼지, Tern 없이 omp나 Claude Code를 직접 실행할지. 정하지 않으면 Tern, omp, Claude Code 순으로 있는 것을 쓴다. 새 에이전트의 작업 폴더도 여기서 정한다.

직접 실행하면 VoiceKey를 끌 때 하던 일도 멈춘다. 다시 켜서 같은 에이전트에게 말하면 대화가 이어진다. 에이전트는 최근에 쓴 아홉까지 목록에 남는다.

## 빌드

```bash
bash build.sh            # %LOCALAPPDATA%\VoiceKey 에 설치 (실행 중이면 먼저 종료)
bash build.sh C:/폴더    # 다른 곳에 빌드
```

Windows에 든 .NET Framework 4 컴파일러(C# 5)를 쓴다. Git Bash가 필요하다.

## 파일

| 파일 | 하는 일 |
|---|---|
| `VoiceKey.cs` | 키 입력, 녹음, 받아쓰기, Tern으로 보내기, 답변 따라가기 |
| `View.cs` | 자막, 세션 고르기, 조작 중 안내 |
| `Prompt.cs` | 전체 화면 질문과 승인 |
| `Settings.cs` | 설정 저장과 설정 창 |
| `Local.cs` | Tern 없이 omp나 Claude Code를 직접 실행 |
| `PickTest.cs`, `ReuseTest.cs` | 점검용 프로그램. `ReuseTest`는 실제로 에이전트를 연다 |
| `sounds/` | 효과음 |
| `design/` | 디자인 브리프와 시안 |

## 라이선스

[MIT](LICENSE)
