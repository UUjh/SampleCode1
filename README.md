# SampleCode1

간단한 Unity C# 샘플입니다. 멀티플레이(Photon, PUN2) 기반으로 플레이어 컨트롤/상호작용, 스킬/룰 처리, Steam 연동을 가볍게 묶어두었습니다. 포트폴리오 공개용이라 민감한 값은 비워두거나 예시 값으로 바꿔두었습니다.

## 폴더 구조
```
Manager/
  GameManager.cs        // 게임 상태/모드, 타이머/랭킹, 시작·종료 관리
  RoomManager.cs        // 초기화(플레이어 생성 대기, NPC 스폰/이동, 팀 배치), 카운트다운
  InputManager.cs       // 입력(Action) 처리, 디바이스 전환, UI/공격/스킬 라우팅
  SkillManager.cs       // 스킬 쿨타임/이펙트/개별 스킬 로직
  SteamManager.cs       // 스팀 업적/통계/클라우드 연동

Player/
  PlayerController.cs   // 이동/상태/공격·스킬 호출, 사운드, 팀/랭크 연계
  AttackPlayer.cs       // 충돌 기반 공격 판정(AttackZone↔HitZone), 모드/팀 규칙 반영
  InteractPlayer.cs     // 팀원 부활, 아이템(양말) 줍기, 상호작용 대상 탐색/표시
  SkillRange.cs         // 스킬 대상 탐색·선정(하이라이트), 범위 반경 관리

Rule/
  Mode/Bomb/Bomb.cs     // 폭탄 오브젝트/전달 로직
  RedZone.cs            // 레드존(위험 구역) 처리
```

## 사용 기술
- Unity(C#), Photon(PUN2), Steamworks(업적/클라우드)

## 주의사항
- 공개용 코드로, 일부 로직은 축약 또는 비활성화되어 있습니다.