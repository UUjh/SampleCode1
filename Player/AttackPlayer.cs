using Photon.Pun;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/*

- 플레이어의 공격 영역(AttackZone)과 피격 영역(HitZone)에서 충돌을 감지해 "공격 판정"을 수행
- 팀전/개인전, NPC/플레이어 여부, 플레이어 상태(기절/사망/대시 등)에 따른 예외 처리를 포함합니다.
- 스킬 대상 선택 시 아웃라인 표시를 On/Off로 전환합니다.

핵심 흐름(Core flow)
- OnEnable: 자신의 역할(AttackZone/HitZone)에 맞게 참조 연결 및 초기화(hitSet 초기화, 렌더러 캐싱 등)
- OnTriggerEnter: AttackZone ↔ HitZone 충돌 시 중복 가드 → 규칙 판단 → 피격 처리(Die/Pass 등) → 후처리(사운드/로그)
- SelectSkillObj/SkillOutline: 선택/해제에 따라 렌더링 레이어 전환(하이라이트)

안전장치(Guards)
- hitSet으로 동일 대상의 연속 피격을 일정 시간 차단(쿨다운)해 다중 트리거 방지
- 내 오브젝트/사망/기절/대시 상태, 팀전 아군 여부 등 공격 불가 조건을 선반영
*/
public class AttackPlayer : MonoBehaviour
{
    public PlayerController playerScript;

    public AttackObjType attackObjType;

    private HashSet<PlayerController> hitSet = new HashSet<PlayerController>();
    bool isTeamMode = false;

    public GameObject meshObj = null;

    bool isAlreadyPass;


    // 초기화: 자신의 역할(Attack/Hit)에 맞게 참조를 연결, 중복 피격 캐시(hitSet)와 렌더러 상태를 정리
    private void OnEnable()
    {
        if (GameManager.instance == null) return;

        if (playerScript == null) playerScript = transform.GetComponentInParent<PlayerController>();

        if (!playerScript) return;

        if (this.attackObjType == AttackObjType.AttackZone)
        {
            // 내 공격 영역 세팅, 중복 피격 캐시 초기화
            playerScript.attackObj = this.gameObject;
            if(!playerScript.isMine) playerScript.attackObj.SetActive(false);

            if (hitSet != null) hitSet.Clear();
            if (isAlreadyPass) isAlreadyPass = false;
        }

        if(this.attackObjType == AttackObjType.HitZone)
        {
            // 내 피격 영역 세팅, 외부 이펙트 부착 위치 초기화
            playerScript.hitObj = this.gameObject;
            playerScript.bombTransform = transform.Find("BombPos");

            meshObj = playerScript.charPrefObj;
            OnRendererChanged();
        } 
    }


    WaitForSeconds removeTime = new WaitForSeconds(1f);

    // 피격 쿨다운 해제: 일정 시간 후 중복 피격 캐시에서 제거
    IEnumerator RemoveHitSetCo(PlayerController otherPlayer)
    {
        yield return removeTime;
        hitSet.Remove(otherPlayer);
        if (isAlreadyPass) isAlreadyPass = false;
    }


    // 외부에서 메쉬가 바뀐 경우(스킨/변신 등) 호출하여 Renderer 캐시를 갱신
    public void OnRendererChanged()
    {
        if (meshObj == null)
        {
            meshObj = GetComponentInParent<PlayerController>().charPrefObj;
            tempRenderer = GetComponentsInParent<Renderer>();
        }
        else
        {
            tempRenderer = meshObj.GetComponentsInChildren<Renderer>();
        }

    }
    /// <summary>
    /// 공격 판정의 핵심 진입점.
    /// - AttackZone ↔ HitZone 충돌 시 상태/팀/모드 규칙을 확인하고 처리합니다.
    /// - 중복 피격 가드를 적용해 과도한 트리거를 방지
    /// </summary>
    private void OnTriggerEnter(Collider other)
    {
        if (GameManager.instance == null) return;

        if (!other.GetComponent<AttackPlayer>()) return;

        if (!playerScript) return;
        
        if (playerScript.isMine && playerScript.isAttack)
        {
            if(other.GetComponent<AttackPlayer>().attackObjType != AttackObjType.HitZone)
            {
                Debug.Log("Not HitZone return");
                return;
            }

            PlayerController otherPlayerScript = other.gameObject.GetComponent<AttackPlayer>().playerScript;

            // 중복 충돌 방지 + 상태 가드(사망/지연/내 캐릭 등)
            if (otherPlayerScript == null || hitSet.Contains(otherPlayerScript) || otherPlayerScript.isDie || otherPlayerScript.isMine || otherPlayerScript.isDieDelay || otherPlayerScript.isDash)
            {
                Debug.Log($"AttackPaleyr otherPlayerScript == null {otherPlayerScript == null} || hitSet.Contains(otherPlayerScript) {hitSet.Contains(otherPlayerScript)} || otherPlayerScript.isDie {otherPlayerScript.isDie} || otherPlayerScript.isDieDelay {otherPlayerScript.isDie}");
                return;
            }

            hitSet.Add(otherPlayerScript);


            // Npc 공격
            if (otherPlayerScript.isNpc)
            {
                if (otherPlayerScript.isScold)
                {
                    otherPlayerScript.StopScold(otherPlayerScript.scoldActorNum);
                }
                if (otherPlayerScript.isInteract)
                {
                    otherPlayerScript.ForceStopInteract();
                }
                otherPlayerScript.Die(playerScript.gameObject.transform);

                playerScript.Apology(otherPlayerScript.actorNumber, playerScript.isDash);

                if (playerScript.isDash)
                {
                    playerScript.dashNpcCnt++;

                    if (playerScript.dashNpcCnt >= 7)
                    {
                        SteamManager.instance.UnlockDash7Npc();
                    }
                }
            }
            // NPC가 아닌 경우
            else
            {
                // 상대가 dieDelay일 때 공격 안 되게 수정.
                if (otherPlayerScript.isDieDelay) return;

                if (DataManager.instance.curRuleData.roomRule == RoomRule.DeathMatch || DataManager.instance.curRuleData.roomRule == RoomRule.NoneSkill || DataManager.instance.curRuleData.roomRule == RoomRule.CharacterLab)
                {
                    // 팀전 공격
                    if (isTeamMode)
                    {
                        // 같은 팀 공격 X
                        if (otherPlayerScript.teamNo == playerScript.teamNo) return;
                        // 다른 팀 공격
                        else
                        {
                            Debug.Log("Attack Player");
                            // 기절 상태면 무시
                            if (otherPlayerScript.isFaint) return;

                            // 러브샷
                            otherPlayerScript.SetHitTime(PhotonNetwork.ServerTimestamp);

                            // 다른 팀원이 남아 있을 때, 기절
                            otherPlayerScript.Die(playerScript.gameObject.transform);

                            if (playerScript.isJetKick)
                            {
                                if (playerScript.passedWater) SteamManager.instance.UnlockDynamicEntry();

                                playerScript.jetKickCnt++;
                                if (playerScript.jetKickCnt >= 3) SteamManager.instance.Unlock3JetKick();
                            }

                            if (playerScript.isDash)
                            {
                                playerScript.dashPlayerCnt++;

                                if (playerScript.dashPlayerCnt >= 3) SteamManager.instance.UnlockDash3Players();
                            }
                        }
                    }
                    // 개인전
                    else
                    {
                        Debug.Log("PlayerAttack");

                        otherPlayerScript.SetHitTime(PhotonNetwork.ServerTimestamp);

                        Debug.Log($"Other Player HitTime: {otherPlayerScript.hitTime}, My HitTime: {playerScript.hitTime}");

                        otherPlayerScript.Die(playerScript.gameObject.transform);

                        if (playerScript.isJetKick)
                        {
                            if (playerScript.passedWater) SteamManager.instance.UnlockDynamicEntry();

                            playerScript.jetKickCnt++;
                            if (playerScript.jetKickCnt >= 3) SteamManager.instance.Unlock3JetKick();
                        }

                        if (playerScript.isDash)
                        {
                            playerScript.dashPlayerCnt++;

                            if (playerScript.dashPlayerCnt >= 3) SteamManager.instance.UnlockDash3Players();
                        }
                    }
                }
                // 폭탄 모드
                else if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)
                {
                    if (playerScript.isBombMan && !otherPlayerScript.isBombMan)
                    {
                        if (!isAlreadyPass)
                        {
                            isAlreadyPass = true;

                            playerScript.bombScript.SetBombMan(otherPlayerScript.actorNumber);
                            otherPlayerScript.PassBomb();

                            if (SkillManager.instance.skillNumber == 0 || SkillManager.instance.skillNumber == 2 || SkillManager.instance.skillNumber == 9 || SkillManager.instance.skillNumber == 12 || SkillManager.instance.skillNumber == 14 || SkillManager.instance.skillNumber == 15)
                                SkillManager.instance.skill_Img.fillAmount = 0;

                        }
                        else
                        {
                            Debug.Log("isAleadyPass");
                            otherPlayerScript.Die(playerScript.gameObject.transform);
                        }

                        if (playerScript.isJetKick)
                        {
                            if (playerScript.passedWater) SteamManager.instance.UnlockDynamicEntry();

                            playerScript.jetKickCnt++;
                            if (playerScript.jetKickCnt >= 3) SteamManager.instance.Unlock3JetKick();
                        }

                        if (playerScript.isDash)
                        {
                            playerScript.dashPlayerCnt++;

                            if (playerScript.dashPlayerCnt >= 3) SteamManager.instance.UnlockDash3Players();
                        }
                    }
                    else
                    {
                        otherPlayerScript.Die(playerScript.gameObject.transform);
                    }
                }
            }

            playerScript.AttackAudio();

            StartCoroutine(RemoveHitSetCo(otherPlayerScript));
        }
    }

}
public enum AttackObjType
{
    AttackZone,
    HitZone,
}
