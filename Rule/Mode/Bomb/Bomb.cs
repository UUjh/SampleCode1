using System.Collections;
using System.Collections.Generic;
using System.Security.Principal;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

/*
Bomb (폭탄 모드 전용)
- 폭탄 보유자 추적 및 타이머/경고/탐지/폭발을 관리
- 핵심 흐름: Init(보유자 지정) → Update(타이머·색상·경고·탐지) → SetBombMan(패스) → Explode(폭발)
- 네트워크 동기화는 Photon RPC로 수행(보유자/폭발/탐지 브로드캐스트)
*/
public class Bomb : MonoBehaviourPunCallbacks
{
    public GameObject bombObj = null;

    [Header("Bomb State")]
    public float leftTime = 90f;
    public bool isPassed = false;
    public bool isExploded = false;
    public float detectTime = 0f;
    public float warningTime = 0f;

    [Header("Colors")]
    public Color startColor;
    public Color midColor;
    public Color endColor;

    [Header("Sounds")]
    public AudioSource audioSource;
    public AudioClip boomSound;
    public AudioClip timerSound;

    public PlayerController bombMan = null;
    public PlayerController oldBombMan = null;

    public Transform bombTransform = null;

    public ParticleSystem bombParticle;    
    ParticleSystem.MainModule mainModule;

	// 초기 등록: 리스트 추가, 파티클/색상 초기화
	void Start()
	{
		GameManager.instance.bombList.Add(this);

        if (bombParticle == null) bombParticle = bombObj.GetComponent<ParticleSystem>();
        mainModule = bombParticle.main;

        mainModule.startColor = startColor;
    }

	// 프레임 갱신: 타이머/색상 진행, 보유자 추적 이동, 주기적 경고/탐지, 종료 시 폭발
	void Update()
	{
		if(GameManager.instance.allGameEnd || !GameManager.instance.isGameStarted) return;
		
		if (bombMan != null)
		{
			if (isPassed)
			{
                // 폭탄 넘기는 과정
			}
			else
			{
				transform.position = bombTransform.position;
			}
		}

        if (GameManager.instance.isGameStarted && !GameManager.instance.allGameEnd)
        {
            // 시간 흐름에 따른 폭탄 상태 관리.
        }
    }

    public void InitBombMan(int actorNum)
    {
        photonView.RPC("InitBombManRPC", RpcTarget.AllBuffered, actorNum);
    }
    [PunRPC]
    void InitBombManRPC(int actorNum)
    {
        StartCoroutine(InitBombCo(actorNum));
    }

    IEnumerator InitBombCo(int actorNum)
    {
        // 초기 폭탄 설정
    }

	// 보유자 변경(패스) 요청(버퍼드) → 동기화/보호 타임 처리
	public void SetBombMan(int actorNum)
	{
		photonView.RPC("SetBombManRPC", RpcTarget.AllBuffered, actorNum);
	}
	[PunRPC]
	void SetBombManRPC(int actorNum)
	{
		if (isPassed || setBombManCo != null) return;

		setBombManCo = StartCoroutine(SetBombManCo(actorNum));
	}

    [PunRPC]
    void SetOldBombManRPC(int actorNum)
    {
        foreach (var player in GameManager.instance.players)
        {
            PlayerController playerScript = player.Value.playerScript;

            // 이 폭탄 오브젝트를 넘겨받은 플레이어
            if (playerScript.actorNumber == actorNum)
            {
                bombMan = playerScript;
                break;
            }
        }

        bombMan.isBombMan = true;
        bombMan.bombScript = this;
        bombTransform = bombMan.hitObj.transform.Find("BombPos");
        
        if (bombMan.isMine)
        {
            bombMan.isGetBomb = true;
            bombMan.bombScript.VisibleBomb();
        }
        
        isPassed = false;

        setBombManCo = null;

        Invoke("ChkBomb", 1f);
    }

	// 다중 패스 경쟁 발생 시 보정: 각 폭탄이 가리키는 보유자 일치시키기
	void ChkBomb()
	{
		Debug.Log("ChkBomb");
		if (PhotonNetwork.IsMasterClient)
		{
			int cnt = GameManager.instance.bombList.Count;
			
			for (int i = 0; i < cnt; i++)
			{
				Bomb bombScript = GameManager.instance.bombList[i];
				bombScript.ChkBombMan(bombScript.bombMan.actorNumber);
			}
		}
	}

    public void ChkBombMan(int actorNum)
    {
        photonView.RPC("ChkBombRPC", RpcTarget.All, actorNum);
    }

    [PunRPC]
    void ChkBombRPC(int actorNum)
    {
        if (this.bombMan.actorNumber != actorNum)
        {
            bombMan.isBombMan = false;
            bombMan.bombScript.OffBomb();
            bombMan.bombScript = null;

            foreach (var player in GameManager.instance.players)
            {
                PlayerController playerScript = player.Value.playerScript;
                if (playerScript.actorNumber == actorNum)
                {
                    this.bombMan = playerScript;
                    
                }
            }

            bombTransform = bombMan.hitObj.transform.Find("BombPos");
            bombMan.isBombMan = true;
            bombMan.bombScript = this;

            if (bombMan.isMine)
            {
                bombMan.isGetBomb = true;
                bombMan.bombScript.VisibleBomb();
            }
        }
    }

	// 폭탄 넘기기 절차: 시간 보정(+감소), 로컬 표시/해제, 보호 타임 처리
	public float plusTime = 20f;
	Coroutine setBombManCo = null;
	WaitForSeconds passTime = new WaitForSeconds(3f);
	IEnumerator SetBombManCo(int actorNum)
	{
		isPassed = true;

        if(bombMan != null)
        {
            oldBombMan = bombMan;
            SetBombTime(plusTime);
            if(plusTime > 9f)
                plusTime -= 5f;
        }

        oldBombMan.isBombMan = false;
        if (oldBombMan.isMine) 
        {
            OffBomb();
            oldBombMan.bombScript.bombObj.SetActive(true);
        }

        foreach (var player in GameManager.instance.players)
        {
            PlayerController playerScript = player.Value.playerScript;

			// 이 폭탄 오브젝트를 넘겨받은 플레이어
			if (playerScript.actorNumber == actorNum)
			{
				if (playerScript.isBombMan)
				{
					// 두 명에게 동시에 폭탄 받을 경우.
					Debug.Log($"이미 폭탄 받음, oldBombMan: {oldBombMan.actorNumber}");
					if (PhotonNetwork.IsMasterClient) 
					{
						photonView.RPC("SetOldBombManRPC", RpcTarget.AllBuffered, oldBombMan.actorNumber);
						yield break;
					}
				}
				else bombMan = playerScript;
				
				break;
			}
		}

        bombMan.isBombMan = true;
        bombMan.bombScript = this;
        bombTransform = bombMan.hitObj.transform.Find("BombPos");
        if (bombMan.isMine)
        {
            bombMan.isGetBomb = true;
            bombMan.bombScript.VisibleBomb();
        }

        yield return passTime;

        if (oldBombMan.isMine && !bombMan.isMine)
        {
            oldBombMan.bombScript.OffBomb();
            oldBombMan.bombScript = null;
        }

        isPassed = false;

        setBombManCo = null;
    }

	// 남은 시간 조정 유틸(패스 시 +N초 등)
	public void SetBombTime(float time)
	{
		leftTime += time;
	}

	// 모든 클라이언트에 탐지 UI/효과 브로드캐스트
	public void DetectPlayer()
	{
		photonView.RPC("DetectPlayerRPC", RpcTarget.All);
	}
	[PunRPC]
	void DetectPlayerRPC()
	{
		detectTime = 0f;
		foreach (var player in GameManager.instance.players)
		{
			PlayerController playerScript = player.Value.playerScript;
			if (playerScript.isMine)
			{
				if (playerScript.isBombMan)
				{
					playerScript.DetectPlayer(true);
					InGameUi.instance.WarningLog(2);
				}
				else
				{
					playerScript.DetectPlayer(false);
					InGameUi.instance.WarningLog(3);
				}
			}
		}
	}

	// 보유자 사망 시 폭발 처리 및 파괴 브로드캐스트
	public void Explode()
	{
		photonView.RPC("ExplodeRPC", RpcTarget.All);
	}

    [PunRPC]
    void ExplodeRPC()
    {
        // 폭탄 폭발 처리
    }

	// 마스터에서 폭탄 오브젝트 제거
	void DestroyBomb()
	{
		PhotonNetwork.Destroy(this.gameObject);
	}
}
