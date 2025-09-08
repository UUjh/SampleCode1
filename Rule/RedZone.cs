using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DG.Tweening;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine.ProBuilder;

/*
RedZone
- 맵 내 임의 위치에 생성되어 일정 시간에 걸쳐 축소되며, 영역 밖 플레이어를 탈락 처리
- 핵심 흐름: OnEnable(마스터만 초기화) → InitRedZone(RPC로 위치/스케일 애니메이션 시작) → 남은 시간 임계 시 최종 수축 → 트리거/Overlap 체크로 아웃 판정
*/
public class RedZone : MonoBehaviour
{
    public bool startRedZone;

    PhotonView photonView;
    
    [SerializeField]
    Vector3 maxSize;
    [SerializeField]
    Vector3 minSize;
    [SerializeField]
    Vector3 zeroSize;
    
    [SerializeField]
    float leftTime = 100;
    bool isLastTime;

    public Transform[] randomPos;

    [SerializeField]
    MeshCollider col;
    public float curMaxScale;

    // 활성화 시 마스터가 레드존 초기화 트리거
    private void OnEnable() 
    {
        if (PhotonNetwork.IsMasterClient)
        {
            InitRedZone();
        }
    }
    // 최종 20초 구간에서 막판 수축 명령
    private void Update() 
    {
        if(GameManager.instance.remainingTime <= 20 && !isLastTime)
        {
            if (PhotonNetwork.IsMasterClient)
            {
                SetRedZoneSize(zeroSize, 17f);
            }
        }    
    }


    // 초기 위치/스케일 애니메이션 시작 (마스터 → 전체 브로드캐스트)
    public void InitRedZone()
    {
        photonView.RPC("InitRedZoneRPC", RpcTarget.All, Random.Range(0, randomPos.Length));
    }

    [PunRPC]
    void InitRedZoneRPC(int no)
    {
        startRedZone = true;
        Debug.Log("RedZoneInit");

        InGameUi.instance.WarningLog(0);
        transform.position = randomPos[no].position;

        transform.DOScale(minSize, leftTime).SetEase(Ease.Linear);
        
        redzoneSfx = SoundManager.instance.RedzoneAudio(transform.position);
    }

    // 레드존 크기/기간 재설정 (예: 라스트 서클)
    public void SetRedZoneSize(Vector3 size, float time)
    {
        photonView.RPC("SetRedZoneSizeRPC", RpcTarget.All, size, time);
    }
    [PunRPC]
    void SetRedZoneSizeRPC(Vector3 size, float time)
    {
        isLastTime = true;
        transform.DOScale(size, time).SetEase(Ease.Linear);
    }


    // 트리거를 벗어나는 순간 즉시 아웃 판정(마스터만)
    private void OnTriggerExit(Collider other)
    {
        if(GameManager.instance.allGameEnd) return;
        if (PhotonNetwork.IsMasterClient)
        {
            if (other.gameObject.GetComponent<AttackPlayer>())
            {
                other.gameObject.GetComponent<AttackPlayer>().playerScript.OverLine();
            }
        }
    }

    // 로컬 히트존 기준 레드존 외부 여부를 주기적으로 확인
    public bool ChkOut()
    {
        Collider[] cols = Physics.OverlapSphere(transform.position, transform.localScale.x, 1 << LayerMask.NameToLayer("HitZone"));

        if(cols.Length == 0)
        {
            PlayerController.insLocalScript.OverLine();
        }

        return false;
    }

    // 로컬 어택존 기준 확인(상태에 따라 대체 체크용)
    public bool AttackZoneChkOut()
    {
        Collider[] cols = Physics.OverlapSphere(transform.position, transform.localScale.x, 1 << LayerMask.NameToLayer("AttackZone"));

        if(cols.Length == 0)
        {
            PlayerController.insLocalScript.OverLine();
        }

        return false;
    }
}
