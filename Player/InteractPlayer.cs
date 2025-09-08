using Photon.Pun;
using RootMotion.FinalIK;
using StylizedWater2;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;


/*
팀원/오브젝트 상호작용 관리 (Overview)
- 근접 상호작용 전반을 담당: 팀원 부활, 오브젝트/아이템(양말 등) 상호작용, NPC 대화 트리거 등
- 카메라 중앙선/구면 탐색, 가림체크, 거리 비교를 통해 상호작용 대상을 선택/유지/해제

핵심 흐름 (Core flow)
- OnEnable → PlayerInit → NearInteractObjSearch 코루틴 시작: 주기적으로 후보를 탐색/선정
- ReviveTeam/InteractObject: 선택 대상의 타입/상태를 확인 후 상호작용 시도
- OnTriggerEnter/Exit: 범위 진입/이탈에 따라 후보 컬렉션 관리 및 하이라이트 토글

안전장치 (Guards)
- 팀전 아군 여부, 기절/부활 중/가림체크 등 상호작용 불가 조건을 선반영
- 선택 대상 변경 시 이전 대상의 시각적 상태(하이라이트/아이콘)를 원복
*/ 
[RequireComponent(typeof(SphereCollider))]
public class InteractPlayer : MonoBehaviour
{
    public PlayerController playerScript;
    public LayerMask myPlayerLayer;
    public LayerMask otherPlayerLayer;
    public LayerMask objectLayer;
    public LayerMask itemLayer;

    private void OnEnable()
    {
        playerScript = transform.parent.GetComponent<PlayerController>();

        // 내 캐릭터가 아니면 탐색 루틴을 돌리지 않음
        if (!playerScript.isNpc && playerScript.photonView.IsMine)
        {
            PlayerInit();
            StartCoroutine(NearInteractObjSearch());
        }
    }

    // 플레이어 세팅, Player Setting
    void PlayerInit()
    {
        gameObject.layer = LayerMask.NameToLayer("MyPlayer");
    }

    #region 팀원 살리기, Revive
    public int reviveActorNo;
    public void ReviveTeam()
    {
        if(selectInteractObj)
        {
            Debug.Log($"ReviveTeam, selectInteractObj: {selectInteractObj.name}");

            InteractObject interactObject = selectInteractObj.GetComponent<InteractObject>();

            // 같은 팀의 기절 상태이며 아직 부활 중이 아닐 때만 시도
            if(interactObject.objType == InteractObjType.Faint && playerScript.teamNo == interactObject.teamNo && !selectInteractObj.GetComponentInParent<PlayerController>().isReviving)
            {
                playerScript.ReviveTeam(selectInteractObj.transform.parent.position);
                selectInteractObj.GetComponentInParent<PlayerController>().Reviving(true);
            }
        }
    }


    public void CancelRevive()
    {
        // 부활 취소: 대상의 부활 플래그/내 상태를 원상복구
        if (selectInteractObj != null) selectInteractObj.GetComponentInParent<PlayerController>().Reviving(false);
        playerScript.CancelRevive();
    }

    public void SucceedRevive()
    {
        // 부활 성공: 부활 대상 깨어나게 처리
        selectInteractObj.GetComponentInParent<PlayerController>().WakeUp(playerScript.actorNumber);
    }

    #endregion

    #region 물건 상호작용 
    public void InteractObject()
    {
        if(selectInteractObj)
        {
            InteractObject interactObject = selectInteractObj.GetComponent<InteractObject>();

            // 양말 상호작용: 아이템 좌표를 내 높이에 맞춰 보정하여 연출/획득 처리
            if(interactObject.objType == InteractObjType.Sock)
            {
                Sock sockScript = interactObject.GetComponent<Sock>();
                
                sockNum = sockScript.sockNum;
                isBigSock = sockScript.isBig;

                Vector3 itemPos = new Vector3(selectInteractObj.transform.position.x, playerScript.transform.position.y, selectInteractObj.transform.position.z);

                playerScript.GetSock(itemPos, sockNum, isBigSock);

                if(SkillManager.instance.skillNumber == 1)
                {
                    playerScript.EndTransparent();
                }               
            }
        }
    }

    public void CancelInteract(bool isLost = false, bool isBig = false)
    {
        // 선물 모드: 양말 상호작용 취소 시 수량/상태 원상복구구
        if (DataManager.instance.curRuleData.roomRule == RoomRule.Gift)
        {
            playerScript.CancelGetSock(sockNum, isLost, isBig);
            sockNum = -1;
        }
    }

    #endregion

    public float range = 3f;
    public GameObject selectInteractRay = null;

    // 화면 중앙선 레이캐스트에 의한 후보 찾기(주기적으로 갱신)
    IEnumerator CenterCastCo()
    {
        WaitForSeconds delay = new WaitForSeconds(0.2f);
        Ray ray = Camera.main.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
        int layerMask = otherPlayerLayer | objectLayer | itemLayer;
        RaycastHit hit;
        bool searchObj = false;

        while (true)
        {
            searchObj = false;

            ray = Camera.main.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));

            if (Physics.Raycast(ray, out hit, 50, layerMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform.GetComponent<InteractObject>())
                {
                    Debug.Log($"{hit.transform.parent.name} Obj Found! {Vector3.Distance(hit.transform.position, transform.position)}");

                    if (Vector3.Distance(hit.transform.position, transform.position) < range)
                    {
                        searchObj = true;
                        selectInteractRay = hit.transform.gameObject;
                    }
                }
                else if (hit.transform.GetComponent<InteractPlayer>())
                {
                    Debug.Log($"{hit.transform.parent.name} Player Found! {Vector3.Distance(hit.transform.position, transform.position)}");
                    if (Vector3.Distance(hit.transform.position, transform.position) < range)
                    {
                        searchObj = true;
                        selectInteractRay = hit.transform.gameObject;
                    }
                }
            }

            if (!searchObj)
            {
                selectInteractRay = null;
            }

            yield return delay;
        }
    }

    // 화면 중앙선에 상호작용 후보가 존재하는지 빠르게 체크
    bool CenterCast()
    {
        try
        {
            Ray ray = Camera.main.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0));
            int layerMask = otherPlayerLayer | objectLayer;
            RaycastHit hit;

            if(Physics.Raycast(ray, out hit, 50, layerMask, QueryTriggerInteraction.Ignore))
            {
                if(hit.transform.GetComponent<InteractObject>() || hit.transform.GetComponent<InteractPlayer>())
                {
                    if (IgnoreInteractChk(hit.transform.gameObject))
                    {
                        return false;
                    }
                    else {return true;}
                }
            }
        }
        catch (Exception)
        {
            return false;
        }
        
        return false;
    }

    public List<GameObject> interactObj = new List<GameObject>();

    // 범위 진입 시 후보 컬렉션에 추가(필요 시 가림체크/무시조건 선반영)
    private void OnTriggerEnter(Collider other)
    {
        if (GameManager.instance == null) return;
        if (!GameManager.instance.isGameStarted || GameManager.instance.allGameEnd)
        {
            return;
        }
        if (!playerScript)
        {
            return;
        }
        if (!playerScript.isMine && !playerScript.isNpc)
        {
            return;
        }
        if (other.tag == null)
        {
            return;
        }

        if (other.CompareTag("Object") || other.CompareTag("Player"))
        {
            if (!interactObj.Contains(other.gameObject))
            {
                if (other.GetComponent<InteractObject>())
                {
                    // 기절한 아군이면 interactObj에 추가
                    if (DataManager.instance.GetTeamMode() && other.gameObject.name == "Faint" && other.GetComponent<InteractObject>().teamNo == playerScript.teamNo 
                    && !other.gameObject.GetComponent<Faint>().playerScript.isMine && !playerScript.isRevive)
                    {
                        interactObj.Add(other.gameObject);
                    }

                    // 선물 모드에서 양말 상호작용
                    if (DataManager.instance.curRuleData.roomRule == RoomRule.Gift && other.gameObject.name.Contains("Sock"))
                    {
                        interactObj.Add(other.gameObject);
                    }
                }
                else
                {
                    // NPC 간 대화 트리거(특정 모드 조건)
                    if (other.CompareTag("Player") && playerScript.isNpc)
                    {
                        if (other.GetComponent<InteractPlayer>().playerScript.isNpc)
                        {
                            SetTalk(other.GetComponent<InteractPlayer>());
                        }
                    }
                }

            }
        }
    }

    // 범위 이탈 시 후보/표시 정리
    private void OnTriggerExit(Collider other)
    {
        if (!playerScript) return;
        if (!playerScript.isMine && !playerScript.isNpc) return;

        if (other.CompareTag("Object") || other.CompareTag("Player"))
        {
            RemoveObj(other.gameObject);
        }
    }

    public GameObject selectInteractObj;
    GameObject oldSelectInteractObj;

    void RemoveObj(GameObject otherObj)
    {
        if (interactObj.Contains(otherObj))
        {
            interactObj.Remove(otherObj);

            if(interactObj.Count == 0)
            {
                playerScript.agent.obstacleAvoidanceType = UnityEngine.AI.ObstacleAvoidanceType.NoObstacleAvoidance;
            }
        }

    }


    // 오브젝트 거리 측정
    public float GetDistance(GameObject obj, bool isFast = true)
    {
        // 캐릭터 기준 앞 방향 1미터 거리
        Vector3 orgPosition = transform.position + (playerScript.tempQuater * Vector3.forward);

        Debug.DrawLine(orgPosition, obj.transform.position, Color.red, 0.5f);

        if (obj == null) return -1;
        else if (isFast) return (obj.transform.position - orgPosition).sqrMagnitude;
        else return Vector3.Distance(obj.transform.position, orgPosition);
    }

    // 상호작용 무시 조건: 상태/팀/타입 조합으로 필터링
    bool IgnoreInteractChk(GameObject obj)
    {
        InteractObject interactObject = obj.GetComponent<InteractObject>();

        if (interactObject == null) return true;

        if (interactObject.objType == InteractObjType.Player)
        {
            if (!obj.transform.GetComponent<InteractPlayer>().playerScript.GetActiveReady())
            {
                if (obj.transform.GetComponent<InteractPlayer>().playerScript.isFaint)
                    return false;
                
                else
                    return true;
            }
        }

        if (interactObject.objType == InteractObjType.Faint)
        {
           if (playerScript.teamNo != interactObject.teamNo)
           {
               return true;
           }
        }

        if (interactObject.objType == InteractObjType.Sock)
        {
            return false;
        }

        if (interactObject.objType == InteractObjType.ZombieBox)
        {
            return false;
        }
        return false;
    }

    // 근접 후보 탐색 루틴: 가려짐 체크/거리 최솟값으로 가장 가까운 대상을 선택
    IEnumerator NearInteractObjSearch()
    {
        WaitForSeconds delay = new WaitForSeconds(0.2f);
        RaycastHit rayHit;
        RaycastHit[] rayHits;
        bool isBlock = false;

        yield return new WaitUntil(() => GameManager.instance.isGameStarted);

        while (!GameManager.instance.isGameEnd)
        {
            if (CenterCast())
            {
                yield return delay;
                continue;
            }

            float shortDistance = 10;
            float distance = 10;
            int no = -1;

            for (int i = 0; i < interactObj.Count; i++)
            {
                if (i > interactObj.Count) break;

                if (!interactObj[i])
                {
                    continue;
                }
                if (!interactObj[i].activeSelf)
                {
                    interactObj.Remove(interactObj[i]);
                    i -= 1;
                    continue;
                }
                if (IgnoreInteractChk(interactObj[i]))
                {
                    continue;
                }

                distance = GetDistance(interactObj[i], false);

                if (distance < 0)
                {
                    continue;
                }

                int layerMask;
                if (DataManager.instance.curRuleData.roomRule == RoomRule.Gift /*|| DataManager.instance.curRuleData.roomRule == RoomRule.Zombie*/)
                {
                    layerMask = (1 << LayerMask.NameToLayer("Interact"));
                }
                else
                {
                    layerMask = (1 << LayerMask.NameToLayer("OtherPlayer"));
                }
                layerMask = ~layerMask;

                rayHits = Physics.RaycastAll(
                    transform.position + Vector3.up * 0.5f, interactObj[i].transform.position - transform.position, distance, layerMask, QueryTriggerInteraction.Ignore);

                isBlock = false;

                foreach (RaycastHit item in rayHits)
                {
                    if (item.transform != interactObj[i].transform)
                    {
                        isBlock = true;
                        break;
                    }
                }

                if (isBlock)
                {
                    continue;
                }

                if (shortDistance > distance)
                {
                    shortDistance = distance;
                    no = i;
                }
            }

            if (no >= 0)
            {
                // 부활 중에는 다른 오브젝트가 끼어들지 않도록 보호
                if (!playerScript.isRevive) 
                    SetSelectInteractObj(interactObj[no]);
            }
            else
            {
                SetSelectInteractObj(null);
            }
            yield return delay;

        }
    }

    // 선택 대상 설정 및 하이라이트/아이콘 관리
    void SetSelectInteractObj(GameObject obj)
    {
        if (oldSelectInteractObj != null)
        {
            oldSelectInteractObj.GetComponent<InteractObject>().SelectObj(false);
            if (oldSelectInteractObj.GetComponentInParent<PlayerController>())
            {
                oldSelectInteractObj.GetComponentInParent<PlayerController>().SetInteractImg(false);
            }

            if (oldSelectInteractObj.GetComponent<Sock>())
                oldSelectInteractObj.GetComponent<Sock>().SetInteractImg(false);

        }

        if (obj != null)
        {
            selectInteractObj = obj;
            selectInteractObj.GetComponent<InteractObject>().SelectObj(true);

            if (selectInteractObj.GetComponentInParent<PlayerController>())
                selectInteractObj.GetComponentInParent<PlayerController>().SetInteractImg(true);

            if (selectInteractObj.GetComponent<Sock>())
                selectInteractObj.GetComponent<Sock>().SetInteractImg(true);
            
            oldSelectInteractObj = selectInteractObj;
        }
        else
        {
            selectInteractObj = null;
            oldSelectInteractObj = null;
        }
    }


    private void OnDisable()
    {
        // 선택/하이라이트 정리 및 탐색 코루틴 종료
        if (oldSelectInteractObj != null)
        {
            oldSelectInteractObj.GetComponent<InteractObject>().SelectObj(false);

            // interact Key Icon 끄는 기능.
            if (oldSelectInteractObj.GetComponentInParent<PlayerController>())
                oldSelectInteractObj.GetComponentInParent<PlayerController>().SetInteractImg(false);
            
            if (oldSelectInteractObj.GetComponent<Sock>())
                oldSelectInteractObj.GetComponent<Sock>().SetInteractImg(false);

            if (oldSelectInteractObj.GetComponent<ZombieBox>())
                oldSelectInteractObj.GetComponent<ZombieBox>().SetInteractImg(false);
        }

        selectInteractObj = null;
        oldSelectInteractObj = null;

        if (interactObj.Count > 0)
        {
            interactObj.Clear();
            interactObj.Clear();
        }

        StopAllCoroutines();
    }
}
