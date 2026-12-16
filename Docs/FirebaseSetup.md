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
    }
  }
}
```

테스트: 게스트 로그인 → 전투 → 보상형 광고 → 더미 결제 → 캠프의 플레이 기록 → 브라우저 새로 고침 → 동일 UID와 골드/인장/도감 복원. Firebase 콘솔의 `players/{uid}`에서 프로필 및 `events` 배열의 기록 확인. 사용자별 접근 제한은 되어 있으나 클라이언트가 직접 프로필을 작성하는 수업용 구조이며 실제 서비스에서는 서버 권위 경제, 이벤트 수집, 요청 검증이 필요하다.

설정 파일이 없으면 로컬 체험 모드로 동작하며 화면에 그 상태가 표시된다. 서버 설정 후 실제 로그인/저장이 성공하는지 반드시 따로 검증한다.
