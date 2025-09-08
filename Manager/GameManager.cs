using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine.AI;
using RootMotion.FinalIK;
using UnityEditor;
using System.Linq;
using UnityEditor.Rendering;
using ExitGames.Client.Photon.StructWrapping;
using System.Diagnostics;
using UnityEngine.UI;
using TMPro;
using System;

/*
GameManager
- 게임의 수명주기를 관리: 시작(카운트다운/타이머 동기화) → 진행(타이머/이벤트) → 종료(결과 산출/연출/전환)
- 모드 전환(일반/폭탄/선물/무궁화)과 팀/플레이어 카운트, 로그/랭크 표시 등 상위 orchestration을 담당
- Photon RPC를 통해 주요 상태를 전체 클라이언트에 동기화
*/
public class GameManager : MonoBehaviourPunCallbacks
{
    public static GameManager instance;

    [Tooltip("The prefab to use for representing the player")]
    public GameObject playerPrefab;
    public GameObject npcPrefab;
    public GameObject ghostPrefab;
    public GameObject bombPrefab;


    [Header("Game Status")]
    public bool isGameStarted;
    public bool isGameEnd = false;
    public bool allGameEnd = false;
    public bool myGameEnd = false;
    public bool isWaitStart = false;
    public GameStatus gameStatus;

    // 타이머 동기화/표시 관련
    private double startTime;
    public double remainingTime = 300f;
    public double limitTime = 300f;
    public bool isTimerRunning = false;
    private bool overTime = false;
    bool isWarned = false;
    public int mySkillCnt = 0;

    [Header("DeathMatch")]
    public GameObject deathMatchObj;
    public GameObject redZone;
    
    [Header("Team")]
    public int[] teamCnt = new int[2];

    [SerializeField]
    PlayerController myPlayerScript;

    // 플레이어/팀/폭탄 상태 컨테이너
    public Dictionary<int, PlayerState> players { get; private set; } = new Dictionary<int, PlayerState>();
    public List<Player>[] teamPlayers = null;
    public List<Bomb> bombList = new List<Bomb>();

    [Header("Achivement")]
    public bool isFirstKill = true;

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            DontDestroyOnLoad(this.gameObject);
        }
    }

    private void Update()
    {
        // 오버타임 종료 처리
        if (isGameStarted && !allGameEnd && overTime)
        {
            EndGame();
        }

        // 매 프레임 타이머 표시 갱신
        if (isTimerRunning)
        {
            UpdateTimerDisplay();
        }
    }
    
    // 로컬 플레이어 생성(Photon Instantiate) 후 입력/참조 연결
    public PlayerController CharacterCreate()
    {
        GameObject playerObj = PhotonNetwork.Instantiate("Prefabs/MyCharacter/" + this.playerPrefab.name, RoomManager.instance.RandomPoint(), Quaternion.identity, 0);

        PlayerController playerScript = playerObj.GetComponent<PlayerController>();
        myPlayerScript = playerScript;
        myPlayerScript.isMine = true;

        InputManager.instance.CharacterSetting(playerObj);

        return playerScript;
    }

    #region 일반 모드 Game Start End

    public int initHitTime;

    /// <summary>
    /// 일반 모드 시작 진입점
    /// - 타이머 초기화, 플레이어 상태 준비, 입력/카메라/UI 전환 등 게임 시작 준비 흐름을 담당
    /// </summary>
    public void StartGame(int time)
    {
        initHitTime = time + ((int)limitTime * 1000);
        foreach (var player in players.Values)
        {
            if (player == null || player.playerScript == null) continue;
            player.playerScript.SetHitTime(initHitTime);
        }

        Debug.Log("StartGame");
        DataManager.instance.roomResult = RoomResult.None;
        InputManager.instance.PlayerMapSetting();

        isWaitStart = false;
        isGameStarted = true;

        InGameUi.instance.waitGameObj.SetActive(false);
        InGameUi.instance.OpenTimer(true);

        Cursor.lockState = CursorLockMode.Locked;
        if (PhotonNetwork.IsMasterClient)
        {
            startTime = PhotonNetwork.Time;
            photonView.RPC("SetTimerRPC", RpcTarget.All, startTime);
        }

        CameraManager.instance.LockCamera(false);
    }

    /// <summary>
    /// 게임 종료 
    /// - 결과 산출, 종료 연출, 결과 씬 전환 등 종료 흐름을 담당
    /// </summary>
    public void EndGame()
    {
        if (allGameEnd) return;
        
        if (PhotonNetwork.IsMasterClient) photonView.RPC("EndGameRPC", RpcTarget.All);
    }
    [PunRPC]
    void EndGameRPC()
    {
        StartCoroutine(EndGameCo());
    }
    public IEnumerator EndGameCo()
    {
        Debug.Log("EndGame");
        allGameEnd = true;

        yield return new WaitForSeconds(2f);

        RoomManager.instance.StopNpcMove();

        yield return new WaitForSeconds(3f);

        if (GameManager.instance)
        {
            DestroyCharacter();
        }

        yield return null;

        GameSceneManager.instance.GoResult();

        if (RedZone.instance != null)
            RedZone.instance.redzoneSfx.SetActive(false);
    }

    #endregion

    #region 폭탄 모드, Bomb Mode
    /// <summary>
    /// 폭탄 모드 시작 진입점
    /// - 폭탄 UI/카메라/입력 전환 등 모드별 시작 준비를 수행합니다.
    /// </summary>
    public void StartBombMode()
    {
        Debug.Log("StartBombMode");
        DataManager.instance.roomResult = RoomResult.None;
        InputManager.instance.PlayerMapSetting();

        isWaitStart = false;
        isGameStarted = true;

        InGameUi.instance.waitGameObj.SetActive(false);
        InGameUi.instance.bombCounterObj.SetActive(true);
        InGameUi.instance.counterObj.SetActive(false);

        // 폭탄을 들고 있으면 공격 아이콘 활성화
        if (myPlayerScript.isBombMan)
        {
            InGameUi.instance.attack_Img.fillAmount = 1;
            if (SkillManager.instance.skillNumber == 0 || SkillManager.instance.skillNumber == 2 || SkillManager.instance.skillNumber == 9 || SkillManager.instance.skillNumber == 12 || SkillManager.instance.skillNumber == 14 || SkillManager.instance.skillNumber == 15)
            {
                InGameUi.instance.skill_Img.fillAmount = 1;
            }
        }

        Cursor.lockState = CursorLockMode.Locked;

        CameraManager.instance.LockCamera(false);
    }

    /// <summary>
    /// 초기 폭탄 보유자 무작위 배정
    /// - 플레이어 수에 비례해 폭탄 개수 산정 후 배치합니다.
    /// </summary>
    public void SetBombMan()
    {
        if (PhotonNetwork.IsMasterClient)
        {
            List<PlayerController> randomPlayers = new List<PlayerController>();

            int leftBombMan = 1;
            if (players.Count >= 4)
                leftBombMan = 2;
            if (players.Count >= 7)
                leftBombMan = 3;
            if (players.Count >= 10)
                leftBombMan = 4;
            
            foreach (var player in players)
            {
                randomPlayers.Add(player.Value.playerScript);
            }

            while (leftBombMan > 0)
            {
                int rand = Random.Range(0, randomPlayers.Count);

                GameObject bombObj = PhotonNetwork.InstantiateRoomObject("Prefabs/Mode/Bomb/" + bombPrefab.name, randomPlayers[rand].bombTransform.position, Quaternion.identity, 0);
                bombObj.GetComponent<Bomb>().InitBombMan(randomPlayers[rand].actorNumber);
                
                SetBombCount(1);

                leftBombMan--;

                randomPlayers.RemoveAt(rand);
            }
        }
    }
    int bombCount = 0;
    /// <summary>
    /// 폭탄 개수 증감 브로드캐스트
    /// - 모든 클라이언트 UI 동기화 및 종료 조건 체크에 사용합니다.
    /// </summary>
    public void SetBombCount(int count)
    {
        photonView.RPC("SetBombCountRPC", RpcTarget.AllBuffered, count);
    }

    [PunRPC]
    void SetBombCountRPC(int count)
    {
        bombCount += count;

        InGameUi.instance.SetBombCount(bombCount);

        if(bombCount == 0)
        {
            EndGame();
        }
    }
    #endregion

    #region 선물 모드, Gift Mode

    #endregion


    #region 무궁화 모드. Mugunghwa Mode

    #endregion

    // NPC/플레이어/유령 정리 유틸
    public void DestroyCharacter()
    {
        if (RoomManager.instance != null && RoomManager.instance.npcList != null)
        {
            foreach (var npc in RoomManager.instance.npcList)
            {
                try
                {
                    if (PhotonNetwork.IsMasterClient)
                        PhotonNetwork.Destroy(npc.gameObject);
                }
                catch (System.Exception)
                {

                }
            }
        }
    }

    public void DestroyPlayer()
    {
        foreach (var player in players)
        {
            if (player.Value.playerScript.GetComponent<PhotonView>())
            {
                try
                {
                    PhotonNetwork.Destroy(player.Value.playerScript.gameObject);
                }
                catch (System.Exception)
                {

                }
            }
        }
    }


    #region Timer

    /// <summary>
    /// 시작 카운트다운 트리거
    /// - 마스터 시간 기준 동기화 후, 모든 클라이언트에서 카운트다운 연출을 시작합니다.
    /// </summary>
    public void StartCountDown()
    {
        if (PhotonNetwork.IsMasterClient)
        {
            startTime = PhotonNetwork.Time;
            photonView.RPC("CountDownRPC", RpcTarget.All, startTime);
        }
    }

    [PunRPC]
    void CountDownRPC(double receiveTime)
    {
        if (countDownCo != null)
        {
            StopCoroutine(countDownCo);
        }

        countDownCo = StartCoroutine(CountDownCo(receiveTime));
    }
    WaitForSeconds oneSec = new WaitForSeconds(1f);
    WaitForSeconds threeSec = new WaitForSeconds(3f);

    Coroutine countDownCo;
    IEnumerator CountDownCo(double receiveTime)
    {
        isWaitStart = true;

        CameraManager.instance.SetTopCamera();

        foreach (var player in players.Values)
        {
            if (player == null || player.playerScript == null) continue;
            CameraManager.instance.SetPlayerCanvas(player.playerScript.actorNumber, player.playerScript.canvasObj);
        }

        // yield return oneSec;

        yield return threeSec;
        
        if (DataManager.instance.GetMapNumber() == 99)
            SteamManager.instance.UnlockBackroom();

        float CountDown = 5.9f;

        while (isWaitStart)
        {
            float curTime = (float)PhotonNetwork.Time - (float)receiveTime;
            float leftTime = CountDown - curTime;
            
            if (leftTime > 0)
            {
                int count = Mathf.FloorToInt(leftTime + 1);
                if (count < 4)
                    InGameUi.instance.startTimer.text = count.ToString();
            }
            else
            {
                if (PhotonNetwork.IsMasterClient) photonView.RPC("EndCountDownRPC", RpcTarget.All, PhotonNetwork.ServerTimestamp);
                break;
            }

            yield return null;
        }
    }

    [PunRPC]
    void EndCountDownRPC(int startTime)
    {
        InGameUi.instance.startTimer.text = "1";
        if (countDownCo != null)
        {
            StopCoroutine(countDownCo);
            countDownCo = null;
        }

        switch (DataManager.instance.curRuleData.roomRule)
        {
            case RoomRule.Bomb:
                StartBombMode();
                break;

            case RoomRule.Gift:
                StartGiftMode(startTime);
                break;

            case RoomRule.Mugunghwa:
                StartMugunghwa(startTime);
                break;
            
            default:
                StartGame(startTime);
                break;
        }

        ChatManager.instance.SetRoomVisible();
    }

    [PunRPC]
    public void SetTimerRPC(double MasterStartTime)
    {
        startTime = MasterStartTime;

        if (DataManager.instance.curRuleData.roomRule != RoomRule.Gift && DataManager.instance.curRuleData.roomRule != RoomRule.Mugunghwa)
            deathMatchObj.SetActive(true);

        isTimerRunning = true;
        overTime = false;
    }

    private void UpdateTimerDisplay()
    {
        double elapsed = PhotonNetwork.Time - startTime;
        remainingTime = limitTime - elapsed;

        if (remainingTime <= 0)
        {
            remainingTime = 0;
            isTimerRunning = false;
            overTime = true;
        }

        System.TimeSpan timeSpan = System.TimeSpan.FromSeconds(remainingTime);

        int minutes = timeSpan.Minutes;
        int seconds = timeSpan.Seconds;
        int milliseconds = timeSpan.Milliseconds / 100; // First digit of milliseconds

        if (PhotonNetwork.IsMasterClient && redZone != null && !redZone.activeSelf && remainingTime <= 180 && DataManager.instance.curRuleData.roomRule != RoomRule.Gift)
        {
            photonView.RPC("InitRedZone", RpcTarget.All);
        }

        if (DataManager.instance.curRuleData.roomRule == RoomRule.Mugunghwa)
        {
            if (remainingTime > 115f && remainingTime <= 120f && !isWarned && isGameStarted)
            {
                if (MugunghwaManager.instance != null)
                {
                    MugunghwaManager.instance.isSkillActive = true;
                    isWarned = true;
                    SkillManager.instance.skill_Img.fillAmount = 1;
                    InGameUi.instance.WarningLog(5);
                }
            }

            if (remainingTime <= 60f && isWarned && isGameStarted)
            {
                myPlayerScript.OneMinuteLeft();
                isWarned = false;
                InGameUi.instance.WarningLog(6);
            }
        }
        else if (remainingTime <= 60f && !isWarned && isGameStarted)
        {
            isWarned = true;
            InGameUi.instance.WarningLog(1);
        }

        if (remainingTime < 20)
        {
            InGameUi.instance.timerTxt.color = Color.red;
            InGameUi.instance.timerTxt.text = string.Format("{0:D2} : {1:D1}", seconds, milliseconds);
        }
        else
        {
            InGameUi.instance.timerTxt.color = Color.white;
            InGameUi.instance.timerTxt.text = string.Format("{0:D2} : {1:D2}", minutes, seconds);
        }
    }
    #endregion

    #region Redzone

    [PunRPC]
    void InitRedZone()
    {
        redZone.SetActive(true);
        Invoke("ChkRedZone", 0.5f);
    }

    void ChkRedZone()
    {
        myPlayerScript.HitZoneRedzoneChk();
    }

    #endregion


    #region RandomTeam 랜덤 팀, Team setting
    public override void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged)
    {
        Debug.Log("OnRoomPropertiesUpdate");
        base.OnRoomPropertiesUpdate(propertiesThatChanged);

        if (propertiesThatChanged.ContainsKey("teamPlayer"))
        {
            TeamSetting();
        }
    }

    public void TeamSetting()
    {
        teamPlayers = new List<Player>[2];

        for (int i = 0; i < teamPlayers.Length; i++)
        {
            if (PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey("teamPlayer"))
            {
                teamPlayers[i] = ((Player[][])PhotonNetwork.CurrentRoom.CustomProperties["teamPlayer"])[i].ToList();
            }
        }
    }


    public void SetTeamNumber()
    {
        if (PhotonNetwork.IsMasterClient)
        {
            int index = 0;
            int playerCnt = players.Count;
            Debug.Log($"playerCnt: {playerCnt}");
            foreach(var player in players)
            {
                int teamNo = index % 2; // 0번 또는 1번
                Debug.Log($"teamNo: {teamNo}");

                SetTeamCount(teamNo, 1);

                photonView.RPC("SetTeamNumberRPC", RpcTarget.All, player.Key, teamNo);

                index++;
            }
            photonView.RPC("TeamLoadEndRPC", RpcTarget.All);
        }
    }
    [PunRPC]
    void TeamLoadEndRPC()
    {
        gameStatus = GameStatus.TeamLoadEnd;
    }
    [PunRPC]
    void SetTeamNumberRPC(int actorNumber, int teamNo)
    {
        if (players.TryGetValue(actorNumber, out var player))
        {
            if (player.teamNo != teamNo || player.playerScript.teamNo != teamNo)
            {
                // 기존 팀 번호와 새로운 팀 번호가 다를 경우 업데이트
                player.teamNo = teamNo;
                player.playerScript.teamNo = teamNo;

                player.playerScript.faintObj.GetComponent<InteractObject>().teamNo = teamNo;
                player.playerScript.interactObj.GetComponent<InteractObject>().teamNo = teamNo;

                Debug.Log($"Player {actorNumber} teamNo changed to {teamNo}");
            }
            else
            {
                // 기존 팀 번호와 새로운 팀 번호가 동일할 경우
                Debug.Log($"Player {actorNumber} already has teamNo {player.teamNo}, no change needed.");
            }
        }
        else
        {
            Debug.LogWarning($"Player with actorNumber {actorNumber} not found.");
        }
    }


    #endregion

    #region Player Count
    int curPlayerCount;
    public int CurPlayerCount
    {
        get { return curPlayerCount; }
    }

    public void SetStartPlayerCount()
    {
        if (DataManager.instance.GetTeamMode())
        {
            foreach (var player in players.Values)
            {
                player.playerScript.teamNo = player.teamNo;

                if (player.playerScript.isMine)
                {
                    int myTeamNo = player.teamNo;
                    Debug.Log($"MyTeamNo: {myTeamNo}");
                    int otherTeamCount = myTeamNo == 0 ? teamCnt[1] : teamCnt[0];
                    InGameUi.instance.SetStartPlayerCount(otherTeamCount, true);
                }
            }
        }
        else
        {
            curPlayerCount = players.Count;
            InGameUi.instance.SetStartPlayerCount(curPlayerCount, false);

            if (DataManager.instance.curRuleData.roomRule == RoomRule.Mugunghwa)
            {
                MugunghwaManager.instance.SetRemainingPlayer(curPlayerCount);
            }
        }
    }
    public void SetPlayerCount(int count)
    {
        photonView.RPC("SetPlayerCountRPC", RpcTarget.All, count);
    }

    [PunRPC]
    void SetPlayerCountRPC(int count)
    {
        curPlayerCount += count;

        InGameUi.instance.SetPlayerCount(curPlayerCount);

        if (curPlayerCount == 2)
        {
            if (DataManager.instance.GetCharacterNumber() == 4 && mySkillCnt == 1 && !myPlayerScript.isDie && SkillManager.instance.isChanged)
            {
                var alivePlayer = players.Values.FirstOrDefault(player => !player.playerScript.isMine && !player.playerScript.isDie);

                if (alivePlayer != null)
                {
                    if (alivePlayer.playerScript.charPrefNo == SkillManager.instance.changedPrefNo)
                        SteamManager.instance.UnlockDoppelganger();
                }
            }
        }
        if (curPlayerCount == 1)
        {
            EndGame();
        }

    }
    #endregion

    #region Team Count

    public void SetTeamCount(int teamNum, int cnt)
    {
        photonView.RPC("SetTeamCountRPC", RpcTarget.All, teamNum, cnt);
    }
    public int loseTeamNo;
    [PunRPC]
    public void SetTeamCountRPC(int teamNo, int cnt)
    {
        teamCnt[teamNo] += cnt;

        if (myPlayerScript.teamNo != teamNo)
        {
            InGameUi.instance.SetPlayerCount(teamCnt[teamNo]);
            if (teamCnt[teamNo] == 1)
            {
                if (DataManager.instance.GetCharacterNumber() == 4 && mySkillCnt == 1 && !myPlayerScript.isFaint && SkillManager.instance.isChanged)
                {
                    var alivePlayer = players.Values
                    .FirstOrDefault(player => player.teamNo != myPlayerScript.teamNo
                                            && !player.playerScript.isDie
                                            && !player.playerScript.isFaint && !player.playerScript.isFaintDelay);

                    if (alivePlayer != null)
                    {
                        if (alivePlayer.playerScript.charPrefNo == SkillManager.instance.changedPrefNo)
                            SteamManager.instance.UnlockDoppelganger();
                    }
                }
            }
        }

        if (teamCnt[teamNo] == 0)
        {
            if (!allGameEnd)
            {
                if (PhotonNetwork.IsMasterClient)
                    photonView.RPC("SetLoseTeamNo", RpcTarget.All, teamNo);
            }

            EndGame();
        }
    }

    public void ChkTeamCount()
    {
        int aTeam = 0;
        int bTeam = 0;

        foreach (var player in players.Values)
        {
            if (!player.playerScript.isDie)
            {
                if (player.playerScript.teamNo == 0)
                    aTeam++;
                else bTeam++;
            }
        }

        teamCnt[0] = aTeam;
        teamCnt[1] = bTeam;

        if (myPlayerScript.teamNo == 0)
            InGameUi.instance.SetPlayerCount(teamCnt[1]);
        else
            InGameUi.instance.SetPlayerCount(teamCnt[0]);
    }

    [PunRPC]
    void SetLoseTeamNo(int loseTeam)
    {
        loseTeamNo = loseTeam;
    }

    #endregion

    #region Log
    // 로그 표시는 InGameUi에 위임하고, 값만 브로드캐스트
    public void SetLog(int first, int second, int logNum = 0)
    {
        // first - -9: Disconnect, -8 : Redzone, - 7: Bomb, -6: NPC
        // logNum - 0: kill, 1: revive, 2: Disconnect, 3: redzone, 4: Bomb
        if (InGameUi.instance != null)
            photonView.RPC("SetLogRPC", RpcTarget.All, first, second, logNum);
    }
    [PunRPC]
    void SetLogRPC(int first, int second, int logNum)
    {
        if (DataManager.instance.GetTeamMode())
        {
            int myTeamNo = myPlayerScript.teamNo;
            InGameUi.instance.SetLog(first, second, logNum, myTeamNo);
        }
        else
        {
            InGameUi.instance.SetLog(first, second, logNum);
        }
    }

    #endregion

    #region Rank

    int bestKillerActorNo = -1;
    int bestHealerActorNo = -1;
    public void SetPlayerRank()
    {
        if (DataManager.instance.curRuleData.roomRule == RoomRule.Gift)
        {
            SetGiftRankRPC();
        }
        else
        {
            SetPlayerRankRPC();
        }
    }
    
    void SetPlayerRankRPC()
    {
        var sortPlayers = players.OrderBy(p => p.Value.playerScript.actorNumber);

        var alivePlayers = sortPlayers.Where(p => !p.Value.playerScript.isDie)
                                    .OrderByDescending(p => p.Value.kill)
                                    .ThenByDescending(p => p.Value.revive)
                                    .ThenBy(p => p.Value.dieTime);

        var deadPlayers = sortPlayers.Where(p => p.Value.playerScript.isDie)
                                    .OrderByDescending(p => p.Value.dieTime);
                                    
        int rank = 1;

        foreach (var player in alivePlayers)
        {
            player.Value.die_rank = rank;
            rank++;
            Debug.Log($"Alive Player DieRank: {player.Value.die_rank}, ActorNumber: {player.Value.playerScript.actorNumber}, dieTime: {player.Value.dieTime}");
        }

        foreach (var player in deadPlayers)
        {
            player.Value.die_rank = rank;
            rank++;
            Debug.Log($"Dead Player DieRank: {player.Value.die_rank}, ActorNumber: {player.Value.playerScript.actorNumber}, dieTime: {player.Value.dieTime}");
        }


        // 베스트 킬러
        var bestKiller = players.Values.Where(player => player.kill > 0)
                            .OrderByDescending(player => player.kill)
                            .ThenBy(player => player.die_rank)
                            .FirstOrDefault();

        if (bestKiller != null)
        {
            bestKillerActorNo = bestKiller.player.ActorNumber;
            Debug.Log($"BestKiller: {bestKillerActorNo}");
        }
        else
        {
            Debug.Log("BestKiller == null");
        }

        // 베스트 힐러
        var bestHealer = players.Values.Where(player => player.revive > 0)
                            .OrderByDescending(player => player.revive)
                            .ThenBy(player => player.die_rank)
                            .FirstOrDefault();

        if (bestHealer != null)
        {
            bestHealerActorNo = bestHealer.player.ActorNumber;
            Debug.Log($"BestHealer: {bestHealerActorNo}");
        }
        else
        {
            Debug.Log("BestHealer == null");
        }

        foreach (var player in players.Values)
        {
            if (player.playerScript.isMine)
            {
                Debug.Log($"My Rank: {player.die_rank}");
                if (player.playerScript.actorNumber == bestKillerActorNo)
                {
                    Debug.Log("I AM THE BEST KILLER!");
                    
                    SteamManager.instance.UnlockMvp();
                }

                if (player.playerScript.actorNumber == bestHealerActorNo)
                {
                    Debug.Log("I AM THE BEST HEALER");
                }
            }
        }

    }


    public void SetRankScene()
    {
        StartCoroutine(SetRankSceneCo());
    }

    IEnumerator SetRankSceneCo()
    {
        yield return new WaitUntil(() => ResultManager.instance != null);

        yield return null;

         if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)    // 폭탄모드 랭크
        {
            SetBombRank();
        }
        else
        {
            if (DataManager.instance.GetTeamMode())
            {
                SetTeamRank();
            }
            else
            {
                SetIndividualRank();
            }
        }
    }

    void SetTeamRank()
    {
        Debug.Log($"loseTeam: {loseTeamNo}");

        var winPlayers = players.Values.Where(player => player.teamNo != loseTeamNo)
                                        .OrderBy(player => player.die_rank)
                                        .OrderByDescending(player => player.kill);

        var losePlayers = players.Values.Where(player => player.teamNo == loseTeamNo)
                                        .OrderBy(player => player.dieTime)
                                        .OrderByDescending(player => player.kill);

        int winRank = 0;
        int loseRank = 0;
        int losePos = winPlayers.Count();

        foreach (var player in winPlayers)
        {
            SetTeamPosition(player, ResultManager.instance.winTeamPos[winRank], 1, winRank, true);
            winRank++;
        }
        foreach (var player in losePlayers)
        {
            SetTeamPosition(player, ResultManager.instance.loseTeamPos[loseRank], 2, loseRank, false);
            loseRank++;
        }
    }

    void SetIndividualRank()
    {
        foreach (var player in players.Values)
        {
            int rank = player.die_rank - 1;
            int endNo = rank == 0 ? 1 : 2;

            SetIndividualPosition(player, ResultManager.instance.rankPos[rank], endNo, rank);
        }
    }

    void SetBombRank()
    {
        foreach (var player in players.Values)
        {
            int rank = player.die_rank - 1;
            bool isWin = player.playerScript.isDie ? false : true;

            SetBombModePosition(player, ResultManager.instance.rankPos[rank], isWin, rank);
        }
    }


    void SetIndividualPosition(PlayerState player, Transform rankTransform, int endNo, int rank)
    {
        PlayerController playerScript = player.playerScript;

        if (playerScript == null) return;
        playerScript.anim.SetInteger("End", endNo);

        playerScript.transform.position = rankTransform.position;
        playerScript.transform.eulerAngles = rankTransform.eulerAngles;

        ResultManager.instance.rankBoardObjs[rank].SetActive(true);
        ResultManager.instance.playerNameTxts[rank].text = player.name;

        StartCoroutine(ChkRank(player, rankTransform, endNo));


        if (playerScript.actorNumber == bestKillerActorNo)
        {
            ResultManager.instance.mvpObjs[rank].SetActive(true);
        }
    }

    void SetTeamPosition(PlayerState player, Transform rankTransform, int endNo, int rank, bool isWin)
    {
        PlayerController playerScript = player.playerScript;

        if (playerScript == null) return;
        playerScript.anim.SetInteger("End", endNo);
        
        playerScript.transform.position = rankTransform.position;
        playerScript.transform.eulerAngles = rankTransform.eulerAngles;

        if (isWin)
        {
            ResultManager.instance.winRankBoardObjs[rank].SetActive(true);
            ResultManager.instance.winNameTxts[rank].text = player.name;
        }
        else
        {
            ResultManager.instance.loseRankBoardObjs[rank].SetActive(true);
            ResultManager.instance.loseNameTxts[rank].text = player.name;
        }

        StartCoroutine(ChkRank(player, rankTransform, endNo));

        if (playerScript.actorNumber == bestKillerActorNo)
        {
            // ResultManager.instance.teamNameTxts[rank].text += " <color=#FFD700> MVP ";
            if (isWin)
                ResultManager.instance.winMvpObjs[rank].SetActive(true);
            else ResultManager.instance.loseMvpObjs[rank].SetActive(true);
        }

        if (playerScript.actorNumber == bestHealerActorNo)
        {
            // ResultManager.instance.teamNameTxts[rank].text += " <color=#C0C0C0> B.H ";
        }

        if (playerScript.faintObj.activeSelf)
        {
            playerScript.faintObj.SetActive(false);
        }
    }
    
    void SetBombModePosition(PlayerState player, Transform rankTransform, bool isWin, int rank)
    {
        PlayerController playerScript = player.playerScript;

        playerScript.transform.position = rankTransform.position;
        playerScript.transform.eulerAngles = rankTransform.eulerAngles;

        if (isWin)
        {
            if (playerScript == null) return;
            playerScript.anim.SetInteger("End", 1);

            ResultManager.instance.winBoardObjs[rank].SetActive(true);
            ResultManager.instance.winerNameTxts[rank].text = player.name;

            if (playerScript.actorNumber == bestKillerActorNo)
                ResultManager.instance.winerMvpObjs[rank].SetActive(true);
            
            StartCoroutine(ChkRank(player, rankTransform, 1));

        }
        else
        {
            if (playerScript == null) return;
            playerScript.anim.SetInteger("End", 2);

            ResultManager.instance.loseBoardObjs[rank].SetActive(true);
            ResultManager.instance.loserNameTxts[rank].text = player.name;
            
            if (playerScript.actorNumber == bestKillerActorNo)
                ResultManager.instance.loserMvpObjs[rank].SetActive(true);
            
            StartCoroutine(ChkRank(player, rankTransform, 2));
        }
    }
    WaitForSeconds chkTime = new WaitForSeconds(0.1f);
    IEnumerator ChkRank(PlayerState player, Transform rankTransform, int endNo)
    {
        PlayerController playerScript = player.playerScript;
        if (playerScript == null) yield break;

        while (GameSceneManager.instance.nowLoadScene == SceneName.Result)
        {
            if (playerScript.transform.position != rankTransform.position)
            {
                playerScript.transform.position = rankTransform.position;
            }
            if (playerScript.transform.eulerAngles != rankTransform.eulerAngles)
            {
                playerScript.transform.eulerAngles = rankTransform.eulerAngles;
            }
            if(playerScript.anim.GetInteger("End") != endNo)
            {
                playerScript.anim.SetInteger("End", endNo);
            }

            yield return chkTime;
        }
        yield return null;

    }

    #endregion

    #region Pun

    // 게임 중간에 나갈 경우, 플레이어 카운트
    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        Debug.Log($"OnPlayerLeftRoom, {otherPlayer.ActorNumber}");
        if (!allGameEnd)
        {
            StartCoroutine(LeftPlayerCo(otherPlayer.ActorNumber));
        }
    }
    IEnumerator LeftPlayerCo(int actorNo)
    {
        yield return new WaitUntil(() => isGameStarted == true);

        yield return null;

        Debug.Log($"LeftPlayer, {actorNo}");
        if (PhotonNetwork.IsMasterClient)
        {
            if (DataManager.instance.curRuleData.roomRule == RoomRule.DeathMatch || DataManager.instance.curRuleData.roomRule == RoomRule.NoneSkill)
            {
                if (DataManager.instance.GetTeamMode())
                {
                    if (players.TryGetValue(actorNo, out var player))
                    {
                        int playerTeamNo = player.teamNo;
                        if (player.playerScript.isDie || player.playerScript.isFaint)
                        {
                            if (player.playerScript.isFaint) SetLog(-9, actorNo, 2);
                        }
                        else
                        {
                            SetTeamCount(playerTeamNo, -1);
                            SetLog(-9, actorNo, 2);
                        }
                    }
                    else
                    {
                        Debug.Log("!players.TryGetValue(actorNo, out var player)");
                    }
                }
                else
                {
                    if (players.TryGetValue(actorNo, out var player))
                    {
                        if (!player.playerScript.isDie)
                        {
                            SetPlayerCount(-1);
                            SetLog(-9, actorNo, 2);
                        }
                    }
                }
                if (PhotonNetwork.CurrentRoom.PlayerCount == 1) EndGame();
            }
            else if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)
            {
                if (players.TryGetValue(actorNo, out var player))
                {
                    if (!player.playerScript.isDie)
                    {
                        if (player.playerScript.isBombMan)
                        {
                            SetBombCount(-1);
                            PhotonNetwork.Destroy(player.playerScript.bombScript.gameObject);
                        }
                        SetLog(-9, actorNo, 2);
                        SetPlayerCount(-1);

                        if (PhotonNetwork.CurrentRoom.PlayerCount == 1)
                            EndGame();
                    }
                }
            }
        }

        foreach (var item in players)
        {
            if (item.Key == actorNo)
            {
                item.Value.dieTime = PhotonNetwork.Time;

                item.Value.playerScript.Die();

                if (PhotonNetwork.IsMasterClient && ghosts.ContainsKey(actorNo))
                {
                    PhotonNetwork.Destroy(ghosts[actorNo]);
                }
            }
        }
    }
    #endregion

    private void OnDestroy()
    {
        try
        {
            foreach (var player in players)
            {
                if (player.Value.playerTransform.GetComponent<PhotonView>())
                {
                    Destroy(player.Value.playerScript.gameObject);
                }
            }
            GameObject[] notDestroyPlayers = GameObject.FindGameObjectsWithTag("Player");
            if (notDestroyPlayers.Length > 0)
            {
                foreach (var player in notDestroyPlayers)
                {
                    Destroy(player);
                }
            }
            foreach (var ghost in ghosts)
            {
                if (ghost.Value)
                {
                    if (ghost.Value.GetComponent<PhotonView>())
                    {
                        PhotonNetwork.Destroy(ghost.Value);
                    }
                    else
                        Destroy(ghost.Value);
                }
            }
            foreach (var npc in RoomManager.instance.npcList)
            {
                Destroy(npc.gameObject);
            }
        }
        catch (System.Exception)
        {

        }
    }
}
public class PlayerState
{
    public int no;
    public string name;
    public int hp;
    // life is 0 : die / 1 : live / 2 : Freeze / 3 : faint
    public int life;
    public Player player;
    public Transform playerTransform;
    public PlayerController playerScript;
    public int kill;
    public int revive;
    public int gift;
    public int useObj;
    public int hintObtained;
    public int elapsedTimeUntilCertainTime;
    public double dieTime;
    public int totalScore;
    public int teamNo;
    public bool isMaster;

    // :: Add
    public int die_rank = -1;
    public int total_rank = -1;
    public int arrested = 0;
    public bool win = false;
    public int character_number = -1;
    public bool character_special = false;
}

public enum GameStatus
{
    Ready,
    SceneLoadEnd,
    PropLoadEnd,
    TeamLoadEnd,
    CharacterLoadEnd,
    NPCLoadEnd,
    AllLoadEnd,
    GameStart,
    MyGameEnd,
    AllGameEnd
}
