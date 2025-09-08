using Photon.Pun;
using Photon.Pun.Demo.SlotRacer;
using Photon.Realtime;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UIElements;
using Color = UnityEngine.Color;
using Random = UnityEngine.Random;

/*
RoomManager
- 룸(씬) 초기화 전체 흐름을 조율: 네브메시 준비 → 로컬 플레이어 생성 → 모든 플레이어 준비 대기 → NPC 스폰 → 팀/배치/카운트 세팅 → 카운트다운 시작
- 모드에 따라 NPC 생성 방식/배치를 달리하고, 게임 중 NPC 이동 코루틴 시작/정지를 관리
- 유틸: 네브메시 기반 랜덤 지점 샘플링
*/
public class RoomManager : MonoBehaviour
{
    public static RoomManager instance = null;

    public List<PlayerController> npcList = new List<PlayerController>();
    public List<Coroutine> npcMoveCoList = new List<Coroutine>();

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
        }
        else
        {
            Destroy(this.gameObject);
        }
    }


    void Start()
    {
        StartCoroutine(RoomInit());
    }

    int actorNum;
    public bool isInitPlayer = false;
    public bool isInitNpc = false;

	#region 방 설정 / 플레이어, npc 생성, 팀 번호 부여. 
	WaitForSeconds navDelay = new WaitForSeconds(0.1f);
	// 룸 초기화: 네브메시 준비 → 로컬 플레이어 생성 → 모든 참가자 준비 확인 → 모드별 NPC 스폰 → 팀/카운트 설정 → 카운트다운 시작
	IEnumerator RoomInit()
	{
		Debug.Log("RoomInit()");

        while (true)
        {
            NavMeshTriangulation navMeshData = NavMesh.CalculateTriangulation();

            if (navMeshData.vertices.Length > 0)
                break;

            yield return navDelay;
        }

        PlayerController localController = GameManager.instance.CharacterCreate();

        yield return new WaitUntil(() => GameManager.instance.players.Count >= PhotonNetwork.CurrentRoom.PlayerCount);

        yield return new WaitUntil(() => GameManager.instance.players.Values.All(player => player.playerScript.isReady));

        isInitPlayer = true;
        Debug.Log("플레이어 생성 완료 / Player Create Complete");

        yield return null;

        List<int> characterList = new List<int>();
        List<int> skinList = new List<int>();

        object characterNo;
        object skinNo;

        foreach (var item in PhotonNetwork.PlayerList)
        {
            item.CustomProperties.TryGetValue(Whos.PLAYER_CHARACTER, out characterNo);

            characterList.Add((int)characterNo);

            item.CustomProperties.TryGetValue(Whos.PLAYER_SKIN, out skinNo);

            skinList.Add((int)skinNo);
        }

        int totalNpcCnt = spawnNpc.Sum(x => x.count);

        while (npcList.Count < totalNpcCnt)
        {
            if (PhotonNetwork.IsMasterClient)
            {
                int created = npcList.Count;

                // 중간에 마스터 클라이언트 교체될 경우를 이어서 생성하기 위한 변수.
                int accumulated = 0;

                for (int i = 0; i < spawnNpc.Count; i++)
                {
                    int cnt = spawnNpc[i].count;
                    int chaIndex = spawnNpc[i].charIndex;
                    Transform[] trans = spawnNpc[i].transforms;

                    if (created < accumulated + cnt)
                    {
                        int indexInGroup = created - accumulated;

                        Vector3 spawnPos = (trans != null && indexInGroup < trans.Length)
                                            ? trans[indexInGroup].position : RandomPoint();

                        Quaternion spawnRot = (trans != null && indexInGroup < trans.Length) ?
                                            trans[indexInGroup].rotation : Quaternion.identity;

                        GameObject npcObj = PhotonNetwork.InstantiateRoomObject("Prefabs/MyCharacter/" + GameManager.instance.npcPrefab.name, spawnPos, spawnRot, 0);

                        npcObj.GetComponent<PlayerController>().NpcSetting(chaIndex, 0);
                        break;
                    }

                    accumulated += cnt;
                }
            }

            yield return null;
        }
        else
        {
            int npcCount = DataManager.instance.curRoomData.npcCount;

            int characterCount = characterList.Count;

            // npc 외형을 플레이어 수에 비례하도록 생성.  
            int baseCharacterCount = npcCount / characterCount;
            int extraCharacterCount = npcCount % characterCount;


            while (npcList.Count < baseCharacterCount * characterCount)
            {
                if (PhotonNetwork.IsMasterClient)
                {
                    GameObject npcObj = PhotonNetwork.InstantiateRoomObject("Prefabs/MyCharacter/" + GameManager.instance.npcPrefab.name, RandomPoint(), Quaternion.identity, 0);

                    if (skinList.Count > 0 && skinList != null)
                        npcObj.GetComponent<PlayerController>().NpcSetting(characterList[npcList.Count % characterCount], skinList[npcList.Count % characterCount]);
                    else
                        npcObj.GetComponent<PlayerController>().NpcSetting(characterList[npcList.Count % characterCount], 0);

                }

                yield return null;
            }

            List<int> extraCharacterList = new List<int>(characterList);
            List<int> extraSkinList = new List<int>(skinList);

            while (npcList.Count < npcCount)
            {
                if (PhotonNetwork.IsMasterClient)
                {
                    int rand = Random.Range(0, extraCharacterList.Count);
                    GameObject npcObj = PhotonNetwork.InstantiateRoomObject("Prefabs/MyCharacter/" + GameManager.instance.npcPrefab.name, RandomPoint(), Quaternion.identity, 0);

                    if (skinList.Count > 0 && skinList != null)
                        npcObj.GetComponent<PlayerController>().NpcSetting(characterList[rand], skinList[rand]);
                    else
                        npcObj.GetComponent<PlayerController>().NpcSetting(characterList[rand], 0);

                    extraCharacterList.RemoveAt(rand);
                    extraSkinList.RemoveAt(rand);
                }

                yield return null;
            }
        }

		if (DataManager.instance.curRuleData.roomRule == RoomRule.Bomb)
		{
			GameManager.instance.SetBombMan();
		}
		yield return null;

        yield return new WaitUntil(() => npcList.Count >= DataManager.instance.curRoomData.npcCount);
        Debug.Log("모든 npc 생성 완료");
        isInitNpc = true;

        yield return null;

		// 팀 설정, Team Setting, 플레이어 수 측정, 선물모드 설정
		if (DataManager.instance.curRuleData.roomRule != RoomRule.Bomb)
		{
			if (DataManager.instance.GetTeamMode())
			{
				while (GameManager.instance.gameStatus != GameStatus.TeamLoadEnd)
				{
					GameManager.instance.SetTeamNumber();
					yield return null;
				}

                yield return new WaitUntil(() => GameManager.instance.gameStatus == GameStatus.TeamLoadEnd);
            }

            // ...

            yield return null;

			GameManager.instance.SetStartPlayerCount();

            yield return null;
        }

        GameManager.instance.StartCountDown();

		if (npcList.Count() > 0)
		{
			foreach (PlayerController npc in npcList)
			{
                npcMoveCo = StartCoroutine(NpcRandomMoveCo(npc));
				
				npcMoveCoList.Add(npcMoveCo);
			}

		}
	}

	#endregion 

	#region 일반 NPC 이동
	public void NpcRandomMove(PlayerController npc)
	{
        StartCoroutine(NpcRandomMoveCo(npc));
	}

	WaitForSeconds npcRandomMoveTime = new WaitForSeconds(0.15f);
	WaitForSeconds npcRandomMoveTime1 = new WaitForSeconds(0.05f);

	// 일반 모드에서의 NPC 랜덤 이동 루프(마스터 전용 경로 계산/브로드캐스트)
	IEnumerator NpcRandomMoveCo(PlayerController npc)
	{
		Vector3 targetPos;

		yield return new WaitUntil(() => GameManager.instance.isGameStarted);

		if (PhotonNetwork.IsMasterClient)
		{
			if (npc != null && !npc.isDie)
			{
				float rand = Random.Range(0.3f, 1f);
				yield return new WaitForSeconds(rand);

                npc.MoveNpcPosition(RandomPoint(npc));
            }

            yield return new WaitForSeconds(0.3f);
        }

        while (!GameManager.instance.allGameEnd)
        {
            if (PhotonNetwork.IsMasterClient)
            {
                if (npc == null || npc.isDie) break;

                if (!npc.agent) continue;

                if (!npc.agent.enabled) npc.agent.enabled = true;

                if (npc.agent.remainingDistance <= npc.agent.stoppingDistance || npc.agent.pathStatus != NavMeshPathStatus.PathComplete)
                {
                    targetPos = RandomPoint(npc);
                    npc.agent.SetDestination(targetPos);

                    float moveTime = Random.Range(5f, 10f);
                    npc.MoveNpcPosition(targetPos);
                    // DrawMovePoint(targetPos, 3, moveTime);
                    yield return new WaitForSeconds(moveTime);

                }
                else if (npc.isInteract)
                {
                    if (Random.Range(0, 10) != 0)
                    {
                        targetPos = RandomPoint(npc);

                        if (!npc.agent.SetDestination(targetPos))
                        {
                            npc.agent.SetDestination(targetPos);
                        }

                        float moveTime = Random.Range(5f, 10f);
                        // DrawMovePoint(targetPos, 3, moveTime);
                        npc.MoveNpcPosition(targetPos);
                        yield return new WaitForSeconds(moveTime);
                    }
                }
                else if (npc.agent.pathStatus == NavMeshPathStatus.PathComplete)
                {

                    switch (Random.Range(0, 6))
                    {
                        case 0:
                            npc.SetLookAround();

                            float waitTime = Random.Range(2f, 6f);
                            yield return new WaitForSeconds(waitTime);
                            break;
                        case 1:
                            npc.SetLookPicture();

                            float waitTime1 = Random.Range(2f, 6f);
                            yield return new WaitForSeconds(waitTime1);
                            break;

                        default:
                            float waitTime2 = Random.Range(1f, 3f);
                            yield return new WaitForSeconds(waitTime2);
                            break;
                    }

                    if (npc != null && npc.agent != null && npc.agent.isActiveAndEnabled)
                    {

                        targetPos = RandomPoint(npc);
                        npc.agent.SetDestination(targetPos);
                        npc.MoveNpcPosition(targetPos);
                    }
                    float moveTime = Random.Range(5f, 10f);
                    // DrawMovePoint(targetPos, 3, moveTime);
                    yield return new WaitForSeconds(moveTime);
                }


                yield return npcRandomMoveTime;

            }

            yield return npcRandomMoveTime1;
        }

        yield return new WaitUntil(() => isNpcRemoved);
    }

	bool isNpcRemoved;
	// 모든 NPC 이동 코루틴 정지 및 정리 플래그 설정
	public void StopNpcMove()
	{
		foreach (Coroutine npcMoveCo in npcMoveCoList)
		{
			if (npcMoveCo != null)
			{
				StopCoroutine(npcMoveCo);
			}
		}
		npcMoveCoList.Clear();
		isNpcRemoved = true;
	}

	// 네브메시 전체에서 유효한 임의 지점 샘플링(맵 전역용)
	public Vector3 RandomPoint()
	{
		NavMeshTriangulation navMeshData = NavMesh.CalculateTriangulation();

		int maxIndices = navMeshData.indices.Length - 3;

		int firstVertexSelected = UnityEngine.Random.Range(0, maxIndices);
		int secondVertexSelected = UnityEngine.Random.Range(0, maxIndices);

		Vector3 point = navMeshData.vertices[navMeshData.indices[firstVertexSelected]];

        Vector3 firstVertexPosition = navMeshData.vertices[navMeshData.indices[firstVertexSelected]];
        Vector3 secondVertexPosition = navMeshData.vertices[navMeshData.indices[secondVertexSelected]];

        NavMeshHit hit;

        if ((int)firstVertexPosition.x == (int)secondVertexPosition.x || (int)firstVertexPosition.z == (int)secondVertexPosition.z)
        {
            point = RandomPoint();
        }
        else
        {
            point = Vector3.Lerp(firstVertexPosition, secondVertexPosition, UnityEngine.Random.Range(0.1f, 0.9f));

            Vector3 sphereRandomPoint = point + Random.insideUnitSphere * 2;

            if (NavMesh.SamplePosition(sphereRandomPoint, out hit, 4.0f, NavMesh.AllAreas))
            {
                return hit.position;
            }
            else
            {
                point = RandomPoint();
            }
        }

        return point;
    }

	// 특정 NPC 기준 반경 내 유효한 임의 지점 샘플링(이동 목적지용)
	public Vector3 RandomPoint(PlayerController npc)
	{
		if (npc == null) return Vector3.zero;

        Vector3 npcPos = npc.transform.position;

        float minDistance = 9.0f;
        float maxDistance = 22.5f;

        for (int i = 0; i < 30; i++)
        {
            Vector2 randomCircle = Random.insideUnitCircle.normalized;
            Vector3 randomDirection = new Vector3(randomCircle.x, 0f, randomCircle.y);

            float randomDistance = Random.Range(minDistance, maxDistance);

            Vector3 randomPoint = npcPos + randomDirection * randomDistance;

			if (NavMesh.SamplePosition(randomPoint, out NavMeshHit hit, 4f, NavMesh.AllAreas))
			{
				float distance = Vector3.Distance(hit.position, npcPos);
				if (distance >= minDistance && distance <= maxDistance)
					return hit.position;
			}
		}

		return npcPos;
    }
	
    #endregion
}
    


