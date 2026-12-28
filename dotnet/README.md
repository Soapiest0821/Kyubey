# Kyubey — C# (WPF) 판

Java(JavaFX) 판을 WPF 로 옮긴 것. Java 판과 **같은 데이터 파일**
(`src\main\resources\json\*`, `.env`)을 그대로 읽고 쓴다. 두 판을 번갈아 켜도 기록이 안 갈라진다.

> 둘을 동시에 켜면 `Win+Alt+Space` 를 먼저 잡은 쪽만 불린다. 하나만 켜서 쓴다.

## 빌드 · 실행

.NET 10 SDK 가 있어야 한다.

```
dotnet run --project dotnet\Kyubey
```

데이터 폴더는 실행 위치나 exe 위치에서 위로 올라가며 `src\main\resources\json` 이 있는 곳을 찾는다.
딴 데서 띄우려면 `KYUBEY_HOME` 에 Java 프로젝트 뿌리를 넣는다.

위젯 안에서 `restart` 를 치면 `dotnet build` 를 다시 돌리고 새로 켠다 (로그: `dotnet\restart.log`).

## 진행 상황

Java 판의 기능은 전부 옮겼다.

| 단계 | 내용 | 상태 |
| ---- | ---- | ---- |
| 1 | 뼈대 — 투명 창, 끌어 옮기기, `Win+Alt+Space`, 테마 · 투명도 · Pretendard, 상대 그림 | ✅ |
| 1 | 런처 — 앱 · 폴더 · 사이트 · 명령 · 에디터 조합 · 설치된 앱 · 구글(`Alt+→`) · `Tab` 자동완성 · 그림 붙여넣기 → 렌즈 | ✅ |
| 1 | 기록 — 빈 입력칸 `↑`, `/top`, `scan`, `exit`, `restart` | ✅ |
| 2 | 설정 창 · 등록 창(`new` / `edit`) · `keys` · 패치 노트 | ✅ |
| 3 | 할 일 (입력칸 밑 목록 · 한 주 보기) · 오로라 · 전체화면(F11) | ✅ |
| 4 | 수다(`→`) — 호감도 · 기억 접기 · 프로필 · 비밀 쪽지 · 사진 · 반응 · 답장 · 지난 대화 · 윈도우 알림 · 전체화면 상대 목록 | ✅ |
| 5 | 목표 쪼개기 맵(`←`) · 메모장(`↓`) | ✅ |
| 6 | 화면 캡쳐(`Win+Alt+Z`) · 구글 렌즈 · 폰이랑 파일 주고받기(QR) | ✅ |

## Java 판과 다른 점

- `/top` 은 Java 판처럼 랭킹 창으로 뜬다.
- 폰 공유 서버는 관리자 권한 없이 같은 와이파이 기기를 받으려고 `HttpListener` 대신 `TcpListener` 위에 HTTP 를 최소한만 짰다. 처음 열 때 윈도우 방화벽이 물어보면 허용해줘.
- QR 은 [QRCoder](https://github.com/codebude/QRCoder) (MIT) 로 그린다.
- 화면 하나가 예외로 엎어져도 위젯은 안 꺼지고 `dotnet\crash.log` 에 남긴다.

## 개발용

```
Kyubey.exe --render <png> [chat|goal|notepad]   # 화면 하나를 창 없이 그려 PNG 로 (LLM 은 안 부른다)
Kyubey.exe --selftest <보고서>                   # CSS 엔진 · 데이터 읽기 확인
```
