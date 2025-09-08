using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Photon.Realtime;
using Steamworks;
using Steamworks.Data;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class SteamManager : MonoBehaviour
{
    public static SteamManager instance;

    public uint testAppId = 480;
    private static uint appId = 0000000; // 예시 앱 아이디
    public string UserName { get; set; }        // 사용자 스팀 이름
    public SteamId UserSteamId { get; set; }    // 사용자 스팀 아이디
    private string steamIdStr;              // 사용자 스팀 아이디 문자열 
    public string SteamIdStr { get => steamIdStr; }

    private bool isConnectedSteam = false;
    

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            DontDestroyOnLoad(gameObject);

            UserName = "";
        }
        else
        {
            if (instance != this)
                Destroy(this.gameObject);
        }

        try
        {
            SteamClient.Init(appId, true);                   //fixed

            if (!SteamClient.IsValid)
            {
                Debug.Log("Steam client not valid");
                throw new System.Exception();
            }
            
            UserName = SteamClient.Name;
            UserSteamId = SteamClient.SteamId;

            steamIdStr = UserSteamId.ToString();

            isConnectedSteam = true;
        }
        catch (System.Exception e)
        {
            isConnectedSteam = false;
            steamIdStr = "NoSteamId";
            Debug.Log("Error connecting to Steam");
            Debug.Log(e);
        }
    }

    // Update is called once per frame
    void Update()
    {
        if (isConnectedSteam)
            SteamClient.RunCallbacks();
    }

    private void OnEnable()
    {
        SteamUserStats.OnUserStatsReceived += UserStatsReceived;

        if (!SteamUserStats.RequestCurrentStats())
        {
            Debug.LogWarning("Failed to request stats from steam");
        }
    }

    private void OnDisable()
    {
        SteamUserStats.OnUserStatsReceived -= UserStatsReceived;

        if (isConnectedSteam)
            SteamClient.Shutdown();
        
    }
    public bool ChkSteam()
    {
        if (!SteamClient.IsValid)       // 스팀 클라이언트 활성화 확인
        {
            // SteamRestart();
            Debug.Log("SteamClient.IsValid == false");

            return false;
        }

        if (!SteamClient.IsLoggedOn)    // 스팀 로그인 확인
        {
            Debug.Log("IsLoggedOn == false");
            return false;
        }

        if (!SteamApps.IsSubscribed)    // 구매 확인
        {
            Debug.Log("IsSubcribed == false");
            return false;
        }

        Debug.Log($"BuildID: {SteamApps.BuildId}");

        SteamUserStats.RequestCurrentStats();   // 현재 스탯 요청

        return true;
    }

    public void Shutdown()
    {
        SteamClient.Shutdown();
        Application.Quit();
    }
    void SteamRestart()
    {
        SteamClient.RestartAppIfNecessary(appId);       // 스팀 클라이언트로 재시작하는 기능               
        Application.Quit();
    }

    #region 유저 정보 / User Info
    public async void GetSteamAvatar(SpriteRenderer img)
    {
        var avatar = Avatar();

        await Task.WhenAll(avatar);

        Texture2D avatarTex = Covert(avatarImg);

        img.sprite = Sprite.Create(avatarTex, new Rect(0, 0, avatarTex.width, avatarTex.height), new Vector2(0.5f, 0.5f));
    }

    Image avatarImg;
    private async Task Avatar()
    {
        try
        {
            var avartar = await SteamFriends.GetLargeAvatarAsync(SteamClient.SteamId);
            avatarImg = avartar.Value;
        }
        catch (System.Exception e)
        {
            Debug.Log(e);
        }
    }

    static Texture2D Covert(Image image)
    {
        var avatar = new Texture2D((int)image.Width, (int)image.Height, TextureFormat.ARGB32, false);

        avatar.filterMode = FilterMode.Trilinear;

        for (int x = 0; x < image.Width; x++)
        {
            for (int y = 0; y < image.Height; y++)
            {
                var p = image.GetPixel(x, y);
                avatar.SetPixel(x, (int)image.Height - y, new UnityEngine.Color(p.r / 255.0f, p.g / 255.0f, p.b / 255.0f, p.a / 255.0f));
            }
        }

        avatar.Apply();

        return avatar;
    }

    // 스팀 클라이언트 설정 언어 가져오기
    public int GetSteamLanguage()
    {
        string lang = SteamUtils.SteamUILanguage;
        int langNum;
        switch(lang)
        {
            case "koreana":
                langNum = 0;
                break;

            case "english":
                langNum = 1;
                break;

            case "japanese":
                langNum = 2;
                break;

            case "schinese":
                langNum = 3;
                break;

            case "tchinese":
                langNum = 4;
                break;

            case "spanish":
                langNum = 5;
                break;

            default:
                langNum = 1;
                break;
        }

        return langNum;
    }
    #endregion

    #region 업적 / Achievement

    // 스팀 업적을 딕셔너리에 저장, 게임 처음 실행했을 때 초기화. 그 후 변경사항 있을 때 dictionary에도 같이 변경사항 저장
    // 게임에서 스팀 클라이언트 최소화하기 위한 Dictionary, 이미 달성한 업적은 또다시 클라이언트에서 안 부르기 위해 사용.
    public Dictionary<string, Steamworks.Data.Achievement> achvDic = new Dictionary<string, Achievement>();

    void LoadAchvFromSteam()
    {
        achvDic.Clear();

        if (SteamUserStats.Achievements.Count() == 0)
        {
            return;
        }

        foreach (var item in SteamUserStats.Achievements)
        {
            if (!achvDic.ContainsKey(item.Identifier))
                achvDic.Add(item.Identifier, item);
            else achvDic[item.Identifier] = item;
        }

        ChkUnlockChar();
        ChkUnlockSkin();
    }
    private IEnumerator RetryLoadAchvCo()
    {
        int num = 0;
        int max = 5;
        while (num < max)
        {
            if (SteamUserStats.RequestCurrentStats())
            {
                yield return new WaitForSeconds(1); // 잠시 대기

                if (SteamUserStats.Achievements.Count() > 0)
                {
                    LoadAchvFromSteam();
                    yield break; // 성공하면 종료
                }
            }

            num++;
        }

        Debug.LogError("Failed to load achievements after multiple attempts.");
    }

    #region callback / 콜백
    private void UserStatsReceived(Steamworks.SteamId steamId, Steamworks.Result result)
    {
        Debug.Log("UserStatsReceived");
        if (steamId == SteamClient.SteamId && result == Steamworks.Result.OK)
        {
            LoadAchvFromSteam();
        }
        else
        {
            StartCoroutine(RetryLoadAchvCo());
        }
    }

    #endregion

    // 업적 해금 확인인
    public bool ChkAchievement(int achieveNo)
    {
        string achvName;
        achvName = "ACHIEVEMENT_" + achieveNo.ToString();

        if (achvDic.TryGetValue(achvName, out var achievement))
        {
            return achievement.State;
        }
        else
        {
            return false;
        }
    }

    #endregion

    #region 단일 업적 함수
    // 업적 이름 넣으면 업적 달성하도록 설정
    public void UnlockAchv(string achvName)
    {
        if (achvDic.TryGetValue(achvName, out var achievement))
        {
            if (achievement.State)
            {
                Debug.Log($"achivement {achvName} is already unlocked in achvDic");
                return;
            }

            achievement.Trigger();
            SteamUserStats.StoreStats();
            achvDic[achvName] = achievement;
            Debug.Log($"achievement {achvName} has been unlocked");
        }
        else
        {
            Debug.LogError($"Achivement {achvName} dosen't exist in achvDic");
        }
    }

    #endregion

    #region 증가 업적 함수 1씩 증가
    public void PlusAchv(string stat)
    {
        SteamUserStats.AddStat(stat, 1);

        SteamUserStats.StoreStats();
    }
    

    #endregion

    #region 캐릭터, 스킨 해금

    private bool IsUnlocked(string achvName, uint[] dlcIds)
    {
        if (dlcIds != null && dlcIds.Length > 0)
        {
            foreach (var dlc in dlcIds)
            {
                if (SteamApps.IsSubscribedToApp(dlc))
                {
                    return true;
                }
            }
        }

        if (!string.IsNullOrEmpty(achvName))
        {
            if (achvDic.TryGetValue(achvName, out var achievement))
            {
                if (achievement.State)
                {
                    return true;
                }
            }
        }

        return false;
    }

    #endregion

    #region 클라우드 데이터 저장 및 불러오기
    public bool IsCloudDataExist(string fileName)
    {
        if (SteamRemoteStorage.FileExists(fileName))
            return true;
        else
            return false;
    }
    public bool ClearCloudData(string fileName)
    {
        if (SteamRemoteStorage.FileExists(fileName))
        {
            bool result = SteamRemoteStorage.FileDelete(fileName);

            if (result)
            {
                Debug.Log($"파일 삭제 성공: {fileName}");
                return true;
            }
            else
            {
                Debug.LogError($"파일 삭제 실패: {fileName}");
                return false;
            }
        }
        else
        {
            Debug.LogWarning($"삭제하려는 파일이 존재하지 않습니다: {fileName}");
            return false;
        }
    }
    public bool SaveCloudData(byte[] encryptedFile, string fileName)
    {
        //string base64Data = Convert.ToBase64String(encryptedFile);
        if (SteamRemoteStorage.FileWrite(fileName, encryptedFile))
        {
            Debug.Log("파일 저장 성공!");
            return true;
        }
        else
        {
            Debug.LogError("파일 저장 실패!");

            // 저장 공간 확인
            ulong totalBytes = SteamRemoteStorage.QuotaBytes;
            ulong availableBytes = SteamRemoteStorage.QuotaRemainingBytes;

            Debug.Log($"Steam 클라우드 총 용량: {totalBytes} bytes");
            Debug.Log($"Steam 클라우드 사용 가능 용량: {availableBytes} bytes");

            if ((ulong)encryptedFile.Length > availableBytes)
            {
                Debug.LogError("저장 실패 이유: 클라우드 저장 공간 부족");
            }

            // 저장된 파일 목록 및 파일 크기 확인
            int fileCount = SteamRemoteStorage.FileCount;
            Debug.Log($"현재 클라우드에 저장된 파일 수: {fileCount}");

            foreach (string savedFileName in SteamRemoteStorage.Files)
            {
                int fileSize = SteamRemoteStorage.FileSize(savedFileName);
                Debug.Log($"파일 이름: {savedFileName}, 크기: {fileSize} bytes");
            }
            Debug.LogError($"파일 이름: {fileName}, 파일 크기: {encryptedFile.Length} 바이트");
            Debug.LogError("Steam 클라이언트 초기화 여부와 클라우드 설정을 확인하세요.");

            return false;
        }
    }

    public byte[] LoadCloudData(string fileName)
    {
        byte[] data = SteamRemoteStorage.FileRead(fileName);
        if (data != null)
        {
            //string base64Data = Encoding.UTF8.GetString(data);
            return data;
        }
        else
        {
            Debug.LogError("파일 불러오기 실패!");
            return null;
        }
    }
    #endregion

}
