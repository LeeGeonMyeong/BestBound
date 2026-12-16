# BEASTBOUND 전투 조작 UI 원본

사용자가 제작한 battle-demo.html, battle-ui.svg/png, actions.svg, claw.svg, ember.svg를 보존한다. 실제 게임에서는 스크린샷 전체를 덮어쓰지 않고 Unity UGUI로 디자인과 동작을 재구성한다.

- 우측 하단 455×96 명령 패널: 현재 행동 몬스터, 기술 이름, 일반 공격/스킬 2개 버튼
- 좌측 하단 268×63 전투 기록: 최근 기록 1개
- 1/2 키와 마우스 클릭으로 기술을 선택하고 전장 내 대상을 클릭하여 실행
- 선택한 버튼은 금빛 테두리, 스킬 대기 중에는 비활성화 및 남은 턴 표시
- 제공된 claw.svg/ember.svg는 192×192 투명 PNG로 래스터화하여 `Assets/BEASTBOUND/Resources/BattleUI/`에서 사용. 다른 스킬은 실제 효과 이름을 표시한다.
