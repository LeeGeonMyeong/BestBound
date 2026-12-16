# BEASTBOUND Firebase 연결

무료 Spark 프로젝트에서 Authentication의 익명 로그인을 사용하고 Realtime Database를 잠금 모드로 생성한다. Firebase 웹 앱 등록 후 `apiKey`, Realtime Database 화면에서 `databaseURL` 값을 확인한다.

`Assets/BEASTBOUND/Resources/FirebaseConfig.json` 파일을 아래 형태로 저장한다. 웹 API 키만 사용하며 서비스 계정 비밀키는 넣지 않는다.

```json
{"apiKey":"YOUR_WEB_API_KEY","databaseUrl":"YOUR_DATABASE_URL"}
```

Realtime Database Rules:

```json
{
  "rules": {
    ".read": false,
    ".write": false,
    "players": {
      "$uid": {
        ".read": "auth != null && auth.uid === $uid",
        ".write": "auth != null && auth.uid === $uid"
      }
    },
    "duels": {
      "$code": {
        ".read": "auth != null",
        ".write": "auth != null && ((!data.exists() && newData.child('host').val() === auth.uid) || (data.child('host').val() === auth.uid && !data.child('join').exists() && !newData.exists()))",
        "join": {
          ".write": "auth != null && !data.exists() && newData.child('uid').val() === auth.uid && data.parent().child('host').val() !== auth.uid"
        },
        "moves": {
          "$n": {
            ".write": "auth != null && !data.exists() && newData.child('uid').val() === auth.uid && (auth.uid === data.parent().parent().child('host').val() || auth.uid === data.parent().parent().child('join/uid').val())"
          }
        }
      }
    }
  }
}
```

### 친선전 (방 코드 대전) 규칙 설명

- `duels/{코드}`: 방장만 새로 만들 수 있고, 참가자가 없을 때만 방장이 지울 수 있다.
- `duels/{코드}/join`: 방장이 아닌 사람 한 명만, 비어 있을 때 한 번 쓸 수 있다.
- `duels/{코드}/moves/{n}`: 두 참가자만, 비어 있는 번호에 자기 uid로만 쓸 수 있다. 이미 쓴 수는 바꿀 수 없다.
- 턴 순서 검증은 양쪽 클라이언트가 한다. 받은 수가 현재 턴의 주인이 보낸 것이 아니거나 적용할 수 없으면 대전을 중단하고, 수마다 함께 보낸 전투 상태 체크섬이 다르면 화면에 경고를 띄운다.
- 테스트: 브라우저 두 개(일반 창 + 시크릿 창)에서 각각 게스트 로그인 → 한쪽에서 친선전 → 방 만들기 → 다른 쪽에서 코드 입력 → 참가하기.

테스트: 게스트 로그인 → 전투 → 보상형 광고 → 더미 결제 → 캠프의 플레이 기록 → 브라우저 새로 고침 → 동일 UID와 골드/인장/도감 복원. Firebase 콘솔의 `players/{uid}`에서 프로필 및 `events` 배열의 기록 확인. 사용자별 접근 제한은 되어 있으나 클라이언트가 직접 프로필을 작성하는 수업용 구조이며 실제 서비스에서는 서버 권위 경제, 이벤트 수집, 요청 검증이 필요하다.

설정 파일이 없으면 로컬 체험 모드로 동작하며 화면에 그 상태가 표시된다. 서버 설정 후 실제 로그인/저장이 성공하는지 반드시 따로 검증한다.
