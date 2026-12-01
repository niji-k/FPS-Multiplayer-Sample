# FPS-Multiplayer-Sample

포트폴리오용 3D 멀티플레이어 FPS 게임의 **Unity 클라이언트**입니다.
서버(C++)는 별도 저장소 [`FPS-Multiplayer-Sample-Server`](https://github.com/niji-k/FPS-Multiplayer-Sample-Server)에 있습니다.

| 관련 저장소 | 내용 |
|---|---|
| [FPS-Multiplayer-Sample-Server](https://github.com/niji-k/FPS-Multiplayer-Sample-Server) | C++ 게임 서버, 패킷 스키마(`.proto`) 원본 |
| [FPS-Multiplayer-Sample-Claude](https://github.com/niji-k/FPS-Multiplayer-Sample-Claude) | Claude Code와 함께 개발하며 사용한 운영 문서, 개발 중 문제와 해결, 주요 결정 |

클라이언트는 NetMQ(ZeroMQ의 C# 구현)로 서버에 접속하고, Google Protocol Buffers로 패킷을 주고받습니다.
로그인 → 메인 메뉴 → 로비 목록 → 방(채팅, 관전/캐릭터 선택) → 매치 플레이 흐름을 구현했습니다.

## 개발 기간

**2026-11-21 ~ 2026-12-01** (약 11일)

| 날짜 | 커밋 | 내용 |
|---|---|---|
| 2026-11-21 | `8f49974` 초기 체크인, `7233f80` Baseline | 메인 메뉴, 로비 메뉴 UI |
| 2026-11-24 | `e2faf70` Add Packet Communication | NetMQ/Protobuf 도입, 네트워크 계층, 로비 생성/입장, 방 화면 |
| 2026-11-25 | `3570389` Chatting functionality, Font addition | 방 채팅, 끊김 처리, 한글 폰트(Asta Sans) |
| 2026-11-26 | `32caa9f` Implement main gameplay, `e5bbf59` Manual respawn | 게임 씬, FPS 조작, 탄환, HUD, 관전 카메라, 결과 화면, 수동 리스폰 |
| 2026-11-27 | `43a8485` small logic change, `93c0727` Settings added + navigation tweaks | 매치 상태 비교 개선, 설정 화면, 화면 간 이동 경로 |
| 2026-12-01 | `7aff1a5` User login | 로그인/회원가입 화면, 중복 로그인 처리, 플레이어 문자열 표시 보안 |

## 구현된 기능

### 메뉴 / 계정
- **로그인·회원가입 화면**이 첫 화면입니다. ID(소문자·숫자·`_` 4–16자), 비밀번호(영문·숫자·기호 8–64자), 닉네임(1–16바이트)을 클라이언트에서도 먼저 검사합니다.
- 비밀번호 입력란은 허용되지 않는 문자(한글 등)를 막고, 포커스 중에는 IME를 꺼서 조합 중인 글자가 노출되지 않게 합니다.
- 이미 접속 중인 계정이면 "다른 세션을 끊을까요?"를 묻고, 동의하면 기존 세션을 끊고 로그인합니다.
- 강제 종료, 연결 끊김, 세션 만료 시 로그인 화면으로 돌아가 안내 문구를 보여줍니다.
- 게임 종료/Play Mode 정지 시 로그아웃(방에만 있으면 퇴장) 패킷을 보내 서버에 유령 플레이어가 남지 않게 합니다.
- 로그인 ID와 비밀번호는 저장하지 않으며, 화면에는 닉네임만 표시합니다.

### 로비 / 방
- 로비 목록(실시간 갱신), 로비 만들기, 입장(클릭 선택, 더블 클릭 입장).
- 방 화면: 멤버 목록, 관전 / 캐릭터 선택(3종), 나가기, 매치 단계와 남은 시간 표시.
- 방 채팅: 입장 시 최근 기록, 입장/퇴장 알림, 200바이트 제한과 카운터, 도배 제한 안내, 자동 스크롤.
- 닉네임·방 이름·채팅 등 플레이어가 입력한 문자열은 TextMesh Pro 리치 텍스트를 꺼서 태그가 해석되지 않게 표시합니다.

### 게임플레이
- 서버와 공유하는 텍스트 맵 파일(`arena.map`)을 읽어 런타임에 기본 도형으로 아레나를 생성합니다.
- 1인칭 이동(WASD, 점프 Space), 마우스 조준, 사격(좌클릭), 재장전(R).
- 캐릭터 3종(Capsule, Cube, Cone): 체력, 속도, 탄창, 연사 속도, 피해량이 서버 설정을 따릅니다.
- 다른 플레이어는 스냅샷 보간으로 표시하고, 탄환은 서버가 알려 준 원점·속도로 로컬에서 날립니다.
- 최소 HUD: HP 바, 탄약, 조준점, 채팅 바, 다른 플레이어 이름/HP(벽에 가려지면 숨김).
- 사망 후 Space로 리스폰, 죽인 상대를 따라가는 관전 화면.
- 관전 카메라: 자유 비행(WASD, Space/E 상승, Ctrl/Q 하강, Shift 가속) 또는 Tab/좌클릭으로 플레이어 순환 추적.
- 매치 종료 시 결과 표(킬 내림차순, 데스 오름차순), Esc로 방 오버레이 열기/닫기.

### 설정
- 마우스 감도, 마스터 볼륨, 전체 화면, 해상도. 메인 메뉴와 게임 중 오버레이에서 열 수 있습니다.
- 모든 화면에 뒤로 가기 경로(Back 버튼, Esc 한 단계씩, 메인 메뉴 Quit)가 있습니다.

### 아직 구현되지 않은 것
- 랭킹 화면("준비 중" 안내만 표시).
- 사운드(볼륨 설정만 존재).

## 기술 스택

| 항목 | 기술 | 버전 |
|---|---|---|
| 엔진 | Unity (Built-in Render Pipeline) | 6000.3.28f1 |
| 언어 | C# | .NET Standard 2.1 |
| 입력 | Input System | 1.20.1 |
| UI | uGUI + TextMesh Pro | 2.0.0 |
| 폰트 | Asta Sans (OFL), 한글 지원 | |
| 네트워크 | NetMQ (+ AsyncIO, NaCl.Net) | 4.0.1.13 |
| 직렬화 | Google.Protobuf (+ System.Runtime.CompilerServices.Unsafe) | 3.21.12 |
| 코드 생성 | protoc (서버의 vcpkg에 포함된 것을 사용) | 3.21.12 |

네트워크 DLL은 nuget.org의 netstandard2.x 빌드를 `Assets/Plugins/`에 직접 넣었습니다.

## 빌드 및 실행

### 준비물
- Unity 6000.3.28f1
- 실행 중인 서버 ([`FPS-Multiplayer-Sample-Server`](https://github.com/niji-k/FPS-Multiplayer-Sample-Server#빌드-및-실행) README 참고)
- 이 저장소는 Git LFS(폰트 파일)를 사용합니다.

### 에디터에서 실행
1. Unity Hub에서 이 폴더를 엽니다.
2. `Assets/Scenes/MainMenu.unity`를 열고 Play를 누릅니다.
3. 기본 접속 대상은 `127.0.0.1`, PUB 10000, ROUTER 10001입니다. 서버가 다른 포트에 바인드했다면 씬의 `Network` 오브젝트(`NetClient`)에서 값을 바꿉니다.

### 빌드
1. File → Build Profiles에서 Windows 플랫폼을 선택합니다.
2. 씬 목록은 `MainMenu`(0), `Game`(1)입니다.
3. Build를 누릅니다.
4. 실행 시 명령줄 인자로 접속 대상을 바꿀 수 있습니다.
   ```powershell
   & ".\My project.exe" -server-host 127.0.0.1 -server-pub-port 10000 -server-router-port 10001
   ```

### 패킷 코드 / 맵 갱신
서버 저장소가 이 저장소와 같은 폴더(`clank/`) 아래에 있어야 합니다. 서버를 한 번 빌드해 둬야 protoc가 준비됩니다.
```powershell
powershell -ExecutionPolicy Bypass -File Tools\GenerateProto.ps1   # 서버 proto/*.proto → Assets/Scripts/Generated/Proto/*.cs
powershell -ExecutionPolicy Bypass -File Tools\SyncMap.ps1         # 서버 config/arena.map → Assets/Resources/Maps/arena.map.txt
```
생성된 C# 파일은 커밋하며, 직접 수정하지 않습니다.

## 클라이언트 구조

### 디렉터리
```
FPS-Multiplayer-Sample/
├─ Assets/
│  ├─ Scenes/
│  │  ├─ MainMenu.unity            빌드 인덱스 0. 메뉴 UI와 Network 오브젝트
│  │  └─ Game.unity                빌드 인덱스 1. 게임플레이, additive 로드
│  ├─ Scripts/
│  │  ├─ Net/                      네트워크와 세션 상태
│  │  │  ├─ NetClient.cs           DEALER + SUB 소켓, 폴러 스레드, request_id, ping
│  │  │  ├─ AuthSession.cs         로그인 상태, 회원가입/로그인/로그아웃, 강제 종료
│  │  │  ├─ RoomSession.cs         로비 목록, 현재 방 상태
│  │  │  ├─ ChatSession.cs         채팅 기록, 전송, 오류
│  │  │  └─ GameSession.cs         매치 상태, 게임 설정, 게임플레이 패킷
│  │  ├─ UI/                       메뉴 화면 (MenuController, LoginScreen, LobbyScreen,
│  │  │                            RoomScreen, ChatView, SettingsScreen, MenuUi, PlayerText 등)
│  │  ├─ Game/                     게임플레이 (GameWorld, LocalPlayer, RemotePlayer, Bullets,
│  │  │                            ArenaMap, Hud, SpectatorCamera, Shapes 등)
│  │  └─ Generated/Proto/          서버 .proto에서 생성된 C# (수정 금지)
│  ├─ Prefabs/UI/                  LobbyRow, PlayerRow, ChatLine
│  ├─ Resources/Maps/              arena.map.txt (서버 맵 사본)
│  ├─ Resources/Materials/         Plain.mat (빌드에서 셰이더가 빠지지 않도록)
│  ├─ Fonts/AstaSans/              폰트와 TMP SDF 에셋
│  └─ Plugins/                     NetMQ, AsyncIO, NaCl, Google.Protobuf, Unsafe DLL
├─ Tools/
│  ├─ GenerateProto.ps1            C# 패킷 코드 생성
│  └─ SyncMap.ps1                  서버 맵 복사
└─ Packages/, ProjectSettings/
```

### 계층 구조
```
UI (MenuController, LoginScreen, LobbyScreen, RoomScreen, ChatView, Hud ...)
        │  이벤트 구독 / 요청 호출
        ▼
세션 (AuthSession, RoomSession, ChatSession, GameSession)   ← 서버 상태를 들고 있는 계층
        │  Send(Envelope, 콜백) / PushReceived 이벤트
        ▼
NetClient (NetMQ DEALER + SUB, 폴러 스레드)
        │  TCP
        ▼
서버 (ROUTER + PUB)
```
- `Network` 오브젝트는 `DontDestroyOnLoad`로 씬이 바뀌어도 유지되며, `NetClient`와 각 세션 컴포넌트를 가집니다.
- 매치가 진행되면 `Game.unity`를 additive로 로드하고, 방을 나가면 언로드합니다.
- 메뉴의 일부 패널(로그인, 설정 등)은 씬 파일 대신 코드(`MenuUi`)로 런타임에 생성합니다.

### 패킷 송수신

#### 소켓
| 클라이언트 | 서버 | 용도 |
|---|---|---|
| DEALER | ROUTER | 요청(`req_*`)을 보내고 응답(`res_*`)을 받음. 특정 연결 전용 푸시(`ResKickedPush`)도 여기로 옴 |
| SUB | PUB | 방 단위 브로드캐스트(`*_push`)를 받음 |

#### 스레드 모델
- NetMQ 소켓은 전용 `NetMQPoller` 스레드에서만 다룹니다.
- 메인 스레드의 송신·구독·구독 해제는 `NetMQQueue<Action>`에 넣어 폴러 스레드에서 실행합니다.
- 받은 메시지는 폴러 스레드에서 `Envelope`로 파싱한 뒤 큐에 넣고, 메인 스레드의 `Update`에서 꺼내 처리합니다. 따라서 Unity API는 항상 메인 스레드에서만 호출됩니다.
- `AsyncIO.ForceDotNet.Force()`를 소켓 생성 전에 호출하고, 종료 시 `Linger = 0`과 `NetMQConfig.Cleanup(false)`로 정리합니다(정리하지 않으면 에디터가 멈출 수 있음).

#### 요청 / 응답
```csharp
netClient.Send(envelope, reply => { /* reply == null 이면 타임아웃(5초) 또는 오프라인 */ });
```
1. `Send`가 0이 아닌 `request_id`를 붙이고 콜백을 등록한 뒤 DEALER로 `[Envelope]` 한 프레임을 보냅니다.
2. 서버가 같은 `request_id`로 응답하면 해당 콜백을 호출합니다.
3. 5초 안에 응답이 없거나 연결이 없으면 `null`로 콜백합니다.
4. 응답의 `error`가 `ERROR_NOT_AUTHENTICATED`이면 `NotAuthenticated` 이벤트로 세션 종료를 처리합니다.

게임플레이 입력(`ReqMove` 약 20Hz, `ReqFire`, `ReqReload`, `ReqRespawn`)은 응답이 없는 fire-and-forget 패킷입니다.

#### 푸시
- SUB 메시지는 `[topic][Envelope]` 두 프레임이며 `PushReceived(topic, envelope)` 이벤트로 전달됩니다.
- 토픽은 `"R"` + 방 ID 8자리 16진수입니다. 로비 목록 화면에서는 전역 토픽 `R00000000`을, 방 안에서는 해당 방 토픽을 구독합니다.
- **입장 전에 방 토픽을 먼저 구독**합니다. PUB/SUB는 구독 전에 보낸 메시지를 버리므로, 입장 응답과 그 사이의 푸시를 놓치지 않기 위해서입니다. 입장 응답 전에 도착한 푸시는 버퍼에 담았다가 응답 스냅샷 위에 다시 적용합니다.
- DEALER로 온 `request_id` 0 메시지(`ResKickedPush`)는 `DirectPushReceived` 이벤트로 전달됩니다.
- 매치 상태가 응답과 푸시로 동시에 들어오면 `sent_at_ms`(서버 시각) → 단계 순서 → 남은 시간 순으로 더 새로운 쪽을 택합니다.

#### 연결 상태
- 2초마다 `ReqPing`을 보내고, 마지막 ping의 응답 여부로 `IsConnected`를 판단합니다. 서버는 10초간 메시지가 없는 세션을 정리합니다.
- 에디터 일시 정지 등으로 5초 이상 프레임이 멈췄다가 돌아오면, 인증이 필요한 요청을 한 번 보내 서버에서 세션이 만료됐는지 확인합니다.

#### 예: 방 입장
```
클라이언트                                    서버
  SUB  subscribe "R0000002a"
  DEALER ReqJoinRoom{room_id=42}  ───────▶   ROUTER
                                  ◀───────   ResJoinRoom{room, your_player_id, recent_chat, match, game}
  SUB  ◀── "R0000002a" ResEnterRoomPush       (방의 다른 멤버들도 수신)
  SUB  ◀── "R00000000" ResRoomListPush        (로비 목록을 보고 있는 클라이언트들 수신)
```

## 라이선스
폰트 Asta Sans는 SIL Open Font License를 따릅니다(`Assets/Fonts/AstaSans/OFL.txt`).
