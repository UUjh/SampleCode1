using Cinemachine;
using Photon.Pun;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using DG.Tweening;
using TMPro;
using System.Collections;
using Photon.Realtime;
using Hashtable = ExitGames.Client.Photon.Hashtable;
using RootMotion.FinalIK;
using System.Collections.Generic;
using UnityEditor;
using static RootMotion.FinalIK.Finger;
using UnityEngine.EventSystems;
using Photon.Pun.UtilityScripts;
using System.Linq;
using JetBrains.Annotations;
using UnityEngine.UI;
using RootMotion;
using Quaternion = UnityEngine.Quaternion;
using Vector2 = UnityEngine.Vector2;
using System;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;
using Unity.Mathematics;
using System.Numerics;
using Vector3 = UnityEngine.Vector3;
using static RootMotion.FinalIK.HitReaction;
using Unity.VisualScripting;

/*
PlayerController
- 로컬/원격/ NPC 캐릭터의 이동, 상태, 스킬, 상호작용, 네트워크 동기화를 총괄
- 핵심 흐름: Awake/Start(초기화) → Update(입력/상태 갱신) → OnMove/OnUse/스킬들(행동) → Die/Revive(상태 전환)
- Photon RPC로 주요 상태와 애니메이션/위치/행동을 동기화
*/
public class PlayerController : MonoBehaviourPunCallbacks, IPunObservable
{
    private void Awake()
    {
        if (photonView.IsMine && !isNpc)
        {
            insLocalObj = this.gameObject;
            insLocalScript = this;
        }

        if (!this.isNpc)
        {
            this.Init_NameObj();
        }

        DontDestroyOnLoad(this.gameObject);
    }

    // Start is called before the first frame update
    void Start()
    {
        if (GameManager.instance == null)
        {
            Destroy(this.gameObject);
            return;
        }

        agent.updateRotation = false;
        if (!isNpc)
        {
            PlayerSetting();
        }
    }

    Quaternion endRotation;
    public Quaternion tempQuater;
    // Update is called once per frame
    void Update()
    {
        if (isMine)
        {
            // ...
        }

        if (isNpc && PhotonNetwork.IsMasterClient) // 마스터클라이언트 NPC
        {
            if (isTalk || isScold || isInteract || isDie || isStun || isDieDelay)
            {
                if (!agent.enabled) agent.enabled = true;
                if (!agent.isStopped) agent.isStopped = true;
            }
            else
            {
                if (!agent.enabled) agent.enabled = true;
                if (agent.isStopped) agent.isStopped = false;
            }

            if (agent.velocity.magnitude < 0.5f)
            {
                anim.SetFloat("Speed", 0);
            }
            else if (agent.velocity.magnitude < 3f)
            {
                anim.SetFloat("Speed", 1);
            }
            else
            {
                anim.SetFloat("Speed", 2);
            }

            if (agent.velocity.magnitude > 0)
            {
                endRotation = Quaternion.LookRotation(agent.velocity.normalized);
                transform.rotation = Quaternion.Lerp(transform.rotation, endRotation, Time.deltaTime * 5);
            }

            return;
        }

        // 캐릭터 위치 보간
        if ((transform.position - curPos).sqrMagnitude >= 10.0f * 10.0f)
        {
            transform.position = curPos;
            transform.rotation = curRot;
        }
        else
        {
            transform.position = Vector3.Lerp(transform.position, curPos, Time.deltaTime * 10.0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, curRot, Time.deltaTime * 10.0f);
        }
    }

    #region 게임 시작 세팅

    private void PlayerSetting()
    {
        actorNumber = photonView.OwnerActorNr;

        this.iNameText.text = photonView.Owner.NickName;

        if (!photonView.IsMine) isMine = false;

        isNpc = false;

        if (photonView.OwnerActorNr == photonView.CreatorActorNr)
        {
            if (photonView.IsMine)
            {
                cameraScript = CameraManager.instance.followCameraScript;
                this.ShowName();

                CameraManager.instance.SetCamera(cameraTarget);

                playerInfo = PhotonNetwork.LocalPlayer;

                Hashtable playerInitInfo = new Hashtable();
                playerInitInfo.Add("no", actorNumber);
                playerInitInfo.Add("playerTransform", this.transform.position);

                playerInitInfo.Add(Whos.PLAYER_CHARACTER, DataManager.instance.GetCharacterNumber());
                playerInitInfo.Add(Whos.PLAYER_SKIN, DataManager.instance.GetSkinNumber());
                playerInitInfo.Add(Whos.PLAYER_REVIVE, (int)0);
                playerInitInfo.Add(Whos.PLAYER_KILL, (int)0);
                playerInitInfo.Add(Whos.PLAYER_DIETIME, (double)0);

                if (DataManager.instance.curRuleData.roomRule == RoomRule.Gift)
                {
                    playerInitInfo.Add(Whos.PLAYER_GIFTS, (int)0);
                    socksObj.SetActive(true);
                }

                if (!canvasObj.activeInHierarchy) canvasObj.SetActive(true);

                playerInfo.SetCustomProperties(playerInitInfo);

                SkillManager.instance.SkillSetting(this);
                InGameUi.instance.UiSetting(this);

                // 사운드 리스너가 플레이어를 따라다니도록 설정
                SoundManager.instance.ListenerFollowPlayer(transform);

                agent.enabled = true;
            }
            else
            {
                StartCoroutine(OldPlayerSettingCo());
            }
        }
        else
        {
            photonView.RPC("SetLeftPlayerRPC", RpcTarget.All, photonView.CreatorActorNr);
        }

        agent.speed = defWalkSpeed;

        isReady = true;
        OffisStart();

        if (gameStartCo != null)
        {
            StopCoroutine(gameStartCo);
        }
        gameStartCo = StartCoroutine(GameStartCo());
    }

    // 인게임 들어와서 플레이어 캐릭터 생성된 순간에 그 플레이어가 나갔을 경우
    [PunRPC]
    void SetLeftPlayerRPC(int actorNum)
    {
        StartCoroutine(SetLeftPlayerCo(actorNum));
    }

    IEnumerator SetLeftPlayerCo(int actorNum)
    {
        if (GameManager.instance.players.Count != PhotonNetwork.CurrentRoom.PlayerCount)
        {
            yield return new WaitUntil(() => RoomManager.instance.isInitPlayer == true);

            var curPlayers = PhotonNetwork.CurrentRoom.Players;

            var missingKeys = new List<int>();

            foreach (var key in GameManager.instance.players.Keys)
            {
                if (!curPlayers.ContainsKey(key))
                {
                    missingKeys.Add(key);
                }
            }

            foreach (var key in missingKeys)
            {
                GameManager.instance.players.Remove(key);
            }

            if (DataManager.instance.GetTeamMode())
            {
                while (GameManager.instance.gameStatus != GameStatus.TeamLoadEnd)
                {
                    yield return null;
                }

                int aTeam = 0;
                int bTeam = 0;

                foreach (var p in GameManager.instance.players)
                {
                    int teamNo = p.Value.teamNo;
                    if (teamNo == 0) aTeam++;
                    else bTeam++;
                }

                GameManager.instance.teamCnt[0] = aTeam;
                GameManager.instance.teamCnt[1] = bTeam;
            }

            GameManager.instance.SetStartPlayerCount();
        }
        else
        {
            yield return new WaitUntil(() => RoomManager.instance.isInitPlayer == true);

            GameManager.instance.players.Remove(actorNum);

            if (DataManager.instance.GetTeamMode())
            {
                while (GameManager.instance.gameStatus != GameStatus.TeamLoadEnd)
                {
                    yield return null;
                }

                int aTeam = 0;
                int bTeam = 0;

                foreach (var p in GameManager.instance.players)
                {
                    int teamNo = p.Value.teamNo;
                    if (teamNo == 0) aTeam++;
                    else bTeam++;
                }

                GameManager.instance.teamCnt[0] = aTeam;
                GameManager.instance.teamCnt[1] = bTeam;
            }

            GameManager.instance.SetStartPlayerCount();
        }
        if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)
        {
            if (this.isBombMan)
            {
                GameManager.instance.SetBombCount(-1);
                PhotonNetwork.Destroy(this.bombScript.gameObject);
            }
        }

        if (PhotonNetwork.IsMasterClient)
        {
            PhotonNetwork.Destroy(this.gameObject);
        }
    }

    #endregion

    #region 코스튬 설정


    #endregion

    #region NPC 설정

    public void NpcSetting(int no, int skinNum)
    {
        photonView.RPC("RPCNpcSetting", RpcTarget.All, no, skinNum);
    }

    [PunRPC]
    public void RPCNpcSetting(int no, int skinNum)
    {
        isNpc = true;

        RoomManager.instance.npcList.Add(this);
        actorNumber = RoomManager.instance.npcList.IndexOf(this);

        PlayerCostumeSettingRPC(no, skinNum);

        GetComponentInChildren<InteractObject>().meshObj = charPrefObj;
        GetComponentInChildren<InteractObject>().OnRendererChanged();

        if (GetComponentInChildren<AttackPlayer>().attackObjType == AttackObjType.HitZone)
        {
            GetComponentInChildren<AttackPlayer>().meshObj = charPrefObj;
            GetComponentInChildren<AttackPlayer>().OnRendererChanged();
        }

        isReady = true;
    }

    #endregion

    #region 이동

    // randompoint 이동
    public void MovePosition(Vector3 targetPos)
    {
        photonView.RPC("MovePositionRPC", RpcTarget.All, targetPos);
    }

    [PunRPC]
    void MovePositionRPC(Vector3 targetPosition)
    {
        agent.enabled = false;

        transform.position = targetPosition;

        charPrefObj.transform.localPosition = Vector3.zero;
        charPrefObj.transform.localRotation = Quaternion.identity;

        if (photonView.IsMine || isNpc)
        {
            agent.enabled = true;
        }
    }


    // 클론이 받는 변수
    private Vector3 curPos;
    private Quaternion curRot;

    public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
    {
        // 로컬 값을 네트워크로 보냄.
        if (stream.IsWriting)
        {
            short sx = (short)((transform.position.x + 100) * 100);
            short sy = (short)((transform.position.y + 100) * 100);
            short sz = (short)((transform.position.z + 100) * 100);

            stream.SendNext(sx);
            stream.SendNext(sy);
            stream.SendNext(sz);

            var y = transform.eulerAngles.y;
            var qy = (byte)((y * 255) / 360);

            stream.SendNext(qy);
        }
        // 네트워크 값을 로컬에 적용.
        else
        {
            short sx = (short)stream.ReceiveNext();
            short sy = (short)stream.ReceiveNext();
            short sz = (short)stream.ReceiveNext();
            curPos = new Vector3((sx * 0.01f) - 100f, (sy * 0.01f) - 100f, (sz * 0.01f) - 100f);

            var qy = (byte)stream.ReceiveNext();
            var y = (qy * 360) / 255f;
            curRot = Quaternion.AngleAxis(y, Vector3.up);
        }
    }

    #endregion

    #region NPC 이동
    public void MoveNpcPosition(Vector3 targetPosition)
    {
        if (isInteractDelay)
        {
            return;
        }

        agent.enabled = true;
        agent.speed = defWalkSpeed;

        agent.SetDestination(targetPosition);

        if (isInteract)
        {
            agent.isStopped = false;
            agent.speed = defWalkSpeed;
        }

        ForceStopInteract();
    }

    #endregion
    #region NPC 상호작용


    #endregion

    #region 사망, Die
    // 연결 끊겨서 사망.
    public void Die(bool disconnect = true)
    {
        try
        {
            agent.enabled = true;
            agent.baseOffset = 0f;
            agent.enabled = false;

            isDie = true;
            hasDied = true;

            SetState(Whos.PLAYER_DIETIME, PhotonNetwork.Time);

            anim.SetInteger("Mod", 0);

            anim.SetBool("isDie", true);
            anim.SetTrigger("Down");
            if (agent.enabled)
            {
                agent.isStopped = true;
            }

            interactObj.SetActive(false);
            faintObj.SetActive(false);
            transform.DOMove(transform.position + transform.forward * -0.5f, 0.7f);

            SoundManager.instance.DownAudio(this.transform.position, false);
        }
        catch (System.Exception)
        {
            isDie = true;
            hasDied = true;
        }
    }

    // 레드존
    bool isOverline = false;
    public bool IsOverline
    {
        get { return isOverline; }
        set { isOverline = value; }
    }
    public void OverLine(bool isMugunghwa = false)
    {
        Debug.Log("OverLine");

        photonView.RPC("OnForceDie", RpcTarget.All, isMugunghwa);
    }

    [PunRPC]
    void OnForceDie(bool isMugunghwa)
    {
        // 러브샷 판정 중에 레드존 맞으면 일단 리턴. loveshot, winshot에 레드존 판정 넣어놓음.
        if (isDieDelay) return;

        isDieDelay = true;
        if (isOverline) return;
        isOverline = true;

        // 개인전일 때 이미 죽어있는데 또 overline인 경우.
        if (!DataManager.instance.GetTeamMode() && isDie) return;

        if (isNpc) isDie = true;

        if (agent.enabled)
        {
            agent.isStopped = true;
        }

        if (lookAtIK.enabled)
            lookAtIK.enabled = false;

        interactObj.SetActive(false);

        StartCoroutine(Die(-1));

        if (isMine)
            GameManager.instance.myGameEnd = true;
        
    }

    // 죽는 방향 계산
    Vector3 DieDirection(int getActorNum)
    {
        Vector3 direction;

        if (getActorNum == -1)
        {
            direction = transform.forward * -1;
        }
        else
        {
            if (DataManager.instance.curRuleData.roomRule == RoomRule.Mugunghwa)
                direction = RoomManager.instance.npcList[getActorNum].transform.position - transform.position;

            else
                direction = GameManager.instance.players[getActorNum].playerScript.transform.position - transform.position;
        }

        direction = new Vector3(direction.x, 0, direction.z).normalized;

        return direction;
    }

    // 죽는 애니메이션
    void DieAnimation(Vector3 direction, bool getBullet)
    {
        blnFront = Vector3.Dot(transform.forward, direction) > 0 ? true : false;

        anim.SetBool("Front", blnFront);
        anim.SetBool("isDie", true);
        anim.SetTrigger("Down");

        anim.SetInteger("Mod", 0);

        if (isOverline)
        {
            SoundManager.instance.HitRedzoneAudio(this.transform.position);
        }
        else SoundManager.instance.DownAudio(this.transform.position, getBullet);

        Vector3 diePos = transform.position - (direction * 2);
        RaycastHit hit;

        Debug.DrawRay(transform.position, -direction * 2f, Color.red, 1.0f);

        if (Physics.Raycast(transform.position, -direction, out hit, 2f, obstacleLayer))
        {
            diePos = hit.point;
        }

        NavMeshHit navHit;
        if (NavMesh.SamplePosition(diePos, out navHit, 2f, NavMesh.AllAreas))
        {
            diePos = navHit.position;
        }
        else
        {
            if (NavMesh.SamplePosition(transform.position, out navHit, 2f, NavMesh.AllAreas))
            {
                diePos = navHit.position;
            }
        }
        if (!isFaint)
        {
            if (isNpc)
            {
                if (PhotonNetwork.IsMasterClient)
                    transform.DOMove(diePos, 0.4f).OnComplete(() => agent.Warp(diePos));
            }
            else
                transform.DOMove(diePos, 0.4f).OnComplete(() => agent.Warp(diePos));

        }

        if (blnFront)
        {
            if (PhotonNetwork.IsMasterClient)
                transform.DOLookAt(transform.position + direction, 0.3f);
        }
        else
        {
            if (PhotonNetwork.IsMasterClient)
                transform.DOLookAt(transform.position - direction, 0.3f);
        }
    }

    Vector3 direction;
    IEnumerator Die(int getActorNum, bool getBullet = false)
    {
        if (isNpc)
        {
            ForceStopInteract();
        }
        if (isApology)
        {
            StopApology();
        }

        if (isChanged)
        {
            if (isMine)
            {
                SkillManager.instance.EndChange();
            }
            LocalChange();
        }

        if (stick != null)
        {
            if (stick.activeInHierarchy) stick.SetActive(false);
        }

        if (isMine)
        {
            if (isDash) StopDash(isOverline);
            if (blinkCo != null)
            {
                StopCoroutine(blinkCo);
                anim.SetBool("isSkill", false);
                photonView.RPC("BlinkCharOff", RpcTarget.All, true);
            }
            if (jetKickCo != null)
            {
                StopCoroutine(jetKickCo);
                jetTween.Kill();

                anim.SetBool("jetKick", false);
                agent.baseOffset = 0f;

                passedWater = false;
                isJetKick = false;
            }
            if (isDive)
            {
                SkillManager.instance.EndDive();
            }
            if (arrowCo != null)
            {
                StopCoroutine(arrowCo);
                arrowTwwen.Kill();
                anim.SetBool("isSkill", false);
            }
            if (electricOrbCo != null)
            {
                StopCoroutine(arrowCo);
                anim.SetBool("isSkill", false);
            }
            if (isEmotion) EndEmotion();

            if (isTransparent)
            {
                EndTransparent();
                if (!isOverline)
                    GameManager.instance.players[getActorNum].playerScript.SixthSense();
            }

            if (isAiming) SkillManager.instance.Aiming();

            // sockNum을 서로 주고받지 않아서 내 캐릭터일 때 캔슬 뜨게 하고, 죽는 모션 나오게 해야 함.
            if (isObjectInteract) interactPlayer.CancelInteract(false, interactPlayer.isBigSock);
            if (isRevive) interactPlayer.CancelRevive();
            if (SkillManager.instance.spawnGhost) SkillManager.instance.EndSpawnGhost();
            if (SkillManager.instance.isInUse) SkillManager.instance.isInUse = false;

            InputManager.instance.DownVib();

        }

        direction = DieDirection(getActorNum);

        yield return new WaitForSeconds(0.3f);

        DieAnimation(direction, getBullet);

        if (isMine)
        {

            attackObj.SetActive(false);

            if (skillRangeObj.activeInHierarchy) skillRangeObj.SetActive(false);


            yield return oneSec;
            yield return oneSec;

            if (cameraTarget.localPosition != new Vector3(0f, 1.6f, 0f))
                cameraTarget.localPosition = new Vector3(0f, 1.6f, 0f);


            if (DataManager.instance.curRuleData.roomRule == RoomRule.DeathMatch || DataManager.instance.curRuleData.roomRule == RoomRule.NoneSkill
                || DataManager.instance.curRuleData.roomRule == RoomRule.CharacterLab)
            {
                interactPlayer.gameObject.SetActive(false);

                // 팀전
                if (DataManager.instance.GetTeamMode())
                {
                    if (isOverline)
                    {
                        GameManager.instance.SetLog(-8, actorNumber, 3);

                        LoseShot();

                        Debug.Log("isOverline");
                        CreateGhost();

                        if (isFaint)
                        {
                            isFaint = false;
                            isFaintDelay = false;
                            faintObj.SetActive(false);
                        }
                        else
                        {
                            SetState(Whos.PLAYER_DIETIME, PhotonNetwork.Time);
                            GameManager.instance.SetTeamCount(teamNo, -1);
                        }
                    }

                    else
                    {
                        // 럽샷, 피격시 럽샷 계산을 위해 서로의 hitTime 계산 맞은 타이밍 계산.
                        if (GameManager.instance.players[getActorNum].playerScript.hitTime >= hitTime || getBullet)
                        {
                            LoseShot();

                            GameManager.instance.SetLog(getActorNum, actorNumber);
                            GameManager.instance.players[getActorNum].playerScript.SetKickCount(1);

                            SetState(Whos.PLAYER_DIETIME, PhotonNetwork.Time);
                            GameManager.instance.SetTeamCount(teamNo, -1);

                            this.Faint();

                            SteamManager.instance.PlusDie();
                        }
                        else
                        {
                            WinShot();
                        }
                    }

                }
                // 개인전
                else
                {
                    if (isOverline)
                    {
                        LoseShot();

                        SetState(Whos.PLAYER_DIETIME, PhotonNetwork.Time);

                        CreateGhost();
                        GameManager.instance.SetPlayerCount(-1);
                        GameManager.instance.SetLog(-8, actorNumber, 3);
                    }
                    else
                    {
                        if (GameManager.instance.players[getActorNum].playerScript.hitTime >= hitTime || getBullet)
                        {
                            LoseShot();

                            CreateGhost();

                            SetState(Whos.PLAYER_DIETIME, PhotonNetwork.Time);

                            GameManager.instance.SetPlayerCount(-1);

                            GameManager.instance.SetLog(getActorNum, actorNumber);
                            GameManager.instance.players[getActorNum].playerScript.SetKickCount(1);

                            // 제출 빌드 주석
                            SteamManager.instance.PlusDie();
                        }
                        else
                        {
                            WinShot();
                        }
                    }
                }
            }
            // 폭탄 안 갖고 있는 유저의 공격 받았을 때.
            else if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)
            {
                BombWakeUp();
            }
        }

        dieCo = null;
    }


    #endregion

    #region Scold / Apology 화 / 사과

    #endregion

    #region 기절 / 부활


    #endregion

    #region 공격, Attack

    #endregion

    #region 사망

    public void Die(Transform userTransform, bool getBullet = false)
    {
        if (isDie || isDieDelay)
        {
            return;
        }

        photonView.RPC("OnDie", RpcTarget.All, userTransform.GetComponent<PlayerController>().actorNumber, getBullet);
    }

    Coroutine dieCo = null;

    [PunRPC]
    void OnDie(int getActorNum, bool getBullet)
    {
        if (agent.enabled)
        {
            agent.isStopped = true;
        }

        if (!isNpc)
        {
            isDieDelay = true;

            // 02.14 두번 죽는 이슈.
            if (dieCo != null) StopCoroutine(dieCo);
            dieCo = StartCoroutine(Die(getActorNum, getBullet));
        }
        else
        {
            scoldCo = Scold(getActorNum, getBullet);
            StartCoroutine(scoldCo);
        }
    }
    #endregion

    #region 걷기 / 달리기

    #endregion

    #region 스킬, Skill

    #endregion  // Skill Region


    #region Emotion, 감정표현
   
    #endregion



    #region 소리 / Sound

    #endregion


    #region Player Counter


    #endregion

    #region F Key, 상호작용 키 이미지
    #endregion

}
