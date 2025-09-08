using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using Photon.Pun.Demo.SlotRacer;
using UnityEngine.UI;
using System.Linq;
using TMPro;
using System.Globalization;
using System;
using Slider = UnityEngine.UI.Slider;
using Image = UnityEngine.UI.Image;
using Button = UnityEngine.UI.Button;
using Toggle = UnityEngine.UI.Toggle;
using UnityEditor;
using Photon.Realtime;
using UnityEngine.InputSystem.Layouts;

/*
InputManager
- Unity Input System 기반으로 디바이스 전환, 액션 라우팅(Player/UI), UI 내비게이션을 총괄
- 핵심 흐름: OnEnable(핸들러 등록) → OnControlsChanged(디바이스 감지/아이콘/UI 상태 반영) → PlayerMapSetting/UIMapSetting(액션맵 전환)
- 인게임 입력(OnMove/OnUse/OnUse2/OnInteract)과 로비·UI 제어(DPad/Submit/Cancel)
*/
public class InputManager : MonoBehaviour
{
    public static InputManager instance;

    [SerializeField]
    PlayerInput playerInput;

    InputAction clickAction;
    // InputAction navigateAction;
    InputAction cancelAction;
    InputAction moveAction;
    InputAction fastMoveAction;

    [SerializeField]
    EventSystem eventSystem;

    public string curDevice;

    InputAction dPadAction;
    InputAction northAction;
    InputAction westAction;
    InputAction rBAction;
    InputAction lBAction;
    InputAction socialAction;
    public InputAction attackAction;
    public InputAction skillAction;

    bool isDelayFast;
    public GraphicRaycaster raycaster;

    [Header("KeyImage")]
    public List<KeyIcon> keyIcons;

    public int CurControllerNumber { get; private set; }
    public bool IsController { get; set; }

    private void Awake()
    {
        if (instance == null)
        {
            instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            if (instance != this)
            {
                Destroy(this.gameObject);
            }
        }

        playerInput = GetComponent<PlayerInput>();
        eventSystem = GetComponentInChildren<EventSystem>();

        raycaster = GetComponent<GraphicRaycaster>();

        clickAction = playerInput.actions["UI/Click"];
        cancelAction = playerInput.actions["UI/Cancel"];
        socialAction = playerInput.actions["UI/Social"];

        moveAction = playerInput.actions["Player/Move"];
        fastMoveAction = playerInput.actions["Player/FastMove"];
        attackAction = playerInput.actions["Player/Use"];
        skillAction = playerInput.actions["Player/Use2"];

        dPadAction = playerInput.actions["DPad/DPad"];
        northAction = playerInput.actions["DPad/North"];
        westAction = playerInput.actions["DPad/West"];
        rBAction = playerInput.actions["DPad/RightButton"];
        lBAction = playerInput.actions["DPad/LeftButton"];
    }

    private void Start()
    {
        UIMapSetting();
    }

    private void Update()
    {
        // 포커스/진동 등 프레임 갱신 처리
        isPointerOverUI = EventSystem.current.IsPointerOverGameObject();

        if (vibChange)
        {
            vibChange = false;
            var gamepad = Gamepad.current;
            gamepad.SetMotorSpeeds(lowFreq, highFreq);
        }
    }

    #region Character 설정
    [SerializeField]
    PlayerController playerScript = null;
    InteractPlayer interactPlayer;

    LobbyController lobbyPlayerScript = null;

    public void CharacterSetting(GameObject playerObj)
    {
        // 인게임 캐릭터 입력 대상 연결 및 키 아이콘 갱신
        playerScript = playerObj.GetComponent<PlayerController>();
        interactPlayer = playerObj.GetComponentInChildren<InteractPlayer>();

        InGameUi.instance.SetKeyIcon();
    }

    public void RemoveCharacter()
    {
        // 캐릭터 참조 해제
        playerScript = null;
    }
    #endregion

    public void UINavSetting(GameObject obj)
    {
        // UI 탐색 시작 지점 지정
        oldSelectObj = obj;
        eventSystem.SetSelectedGameObject(obj);
    }

    // UI 켜졌을 때, 클릭 이벤트 연결
    public void UiClickSetting()
    {
        Debug.Log("UiClickSetting()");
        clickAction.performed += OnClick;
        clickAction.Enable();
    }

    public void DPadSetting(bool isDPad)
    {
        // UI 상태/씬에 따라 D-Pad 관련 액션 활성/비활성 관리
        
        // ...
    }


    private void OnEnable()
    {
        // 입력 콜백/디바이스 변경 핸들러 등록 및 초기 상태 반영
        playerInput.onActionTriggered += HandleAction;
        playerInput.onControlsChanged += OnControlsChanged;

        SwitchController();
    }

    private void OnDisable()
    {
        // 핸들러 해제
        playerInput.onActionTriggered -= HandleAction;
        playerInput.onControlsChanged -= OnControlsChanged;
    }

    public void OnControlsChanged(PlayerInput input)
    {
        // 디바이스 전환 시 아이콘/UI 상태/맵핑 갱신
        curDevice = input.currentControlScheme;

        if (curDevice == "Gamepad")
        {
            SwitchController();
            DPadSetting(true);
            IsController = true;
            GetCurrentDevice();
            if (RoomTest.instance != null)
            {
                RoomTest.instance.EnableControllerIcon(CurControllerNumber);
            }
            if (ResultManager.instance != null)
            {
                ResultManager.instance.controllerIcon.SetActive(true);
                foreach(var icon in ResultManager.instance.controllerIcons)
                {
                    icon.SetActive(false);
                }
                ResultManager.instance.controllerIcons[CurControllerNumber].SetActive(true);
            }
            if (SettingManager.instance.control.activeInHierarchy)
            {
                SettingManager.instance.lBIconObj.SetActive(true);
                SettingManager.instance.rBIconObj.SetActive(true);
                foreach (var icon in SettingManager.instance.lBIcons)
                {
                    icon.SetActive(false);
                }
                foreach (var icon in SettingManager.instance.rBIcons)
                {
                    icon.SetActive(false);
                }
                SettingManager.instance.lBIcons[CurControllerNumber].SetActive(true);
                SettingManager.instance.rBIcons[CurControllerNumber].SetActive(true);
            }
        }
        else if (curDevice == "KeyboardMouse")
        {
            ClearSelectables();
            DPadSetting(false);
            IsController = false;
            if (curControllerIcon != null) curControllerIcon.SetActive(false);
            if (RoomTest.instance != null)
            {
                RoomTest.instance.EnableControllerIcon(-1);
            }
            if (ResultManager.instance != null)
            {
                ResultManager.instance.controllerIcon.SetActive(false);
            }
            if (SettingManager.instance != null)
            {
                if (SettingManager.instance.control.activeInHierarchy)
                {
                    SettingManager.instance.lBIconObj.SetActive(false);
                    SettingManager.instance.rBIconObj.SetActive(false);
                }
            }
        }
    
        if (InGameUi.instance != null)
            InGameUi.instance.SetKeyIcon();
    }

    void SwitchController()
    {
        // Switch Pro 연결 시 XInput 비활성화 (중복 입력 방지)
        bool isSwitchController = false;

        // 연결된 모든 디바이스 확인
        foreach (var gamepad in Gamepad.all)
        {
            if (gamepad.name.Contains("Switch"))
            {
                isSwitchController = true;
                Debug.Log("Switch Controller.");
                break;
            }
        }

        if (isSwitchController)
        {
            foreach (var gamepad in Gamepad.all)
            {
                if (gamepad.name.Contains("XInput"))
                {
                    Debug.Log($"Disabling XInput device: {gamepad.displayName}");
                    InputSystem.DisableDevice(gamepad);
                }
            }
        }
        else
        {
            Debug.Log("Switch Pro Controller not connected. XInput remains enabled.");
        }
    }

    public string[] GetKey(string action)
    {
        // 현재 디바이스 기준 바인딩 표시 문자열 반환
        Debug.Log(GetDevice());

        return playerInput.actions[action].GetBindingDisplayString(InputBinding.DisplayStringOptions.DontIncludeInteractions).Split('/');
    }

    public string GetDevice()
    {
        return playerInput.currentControlScheme;
    }

    public string GetKey(string action, string curDevice)
    {
        // 액션명/디바이스 기준으로 바인딩 키 이름만 추출
        InputAction playerAction = playerInput.actions[action];
        if (playerAction == null)
        {
            Debug.LogError($"Action '{action}' not found.");
            return null;
        }

        InputBinding binding = playerAction.bindings
            .FirstOrDefault(b => b.groups.Contains(curDevice) && !b.isComposite && !b.isPartOfComposite);

        if (binding == null)
        {
            Debug.LogError($"No valid binding found for action '{action}' on scheme '{curDevice}'.");
            return null;
        }

        string controlPath = binding.effectivePath;
        if (string.IsNullOrEmpty(controlPath))
        {
            Debug.LogError($"Control path for action '{action}' on scheme '{curDevice}' is empty or null.");
            return null;
        }

        return controlPath.Contains("/") ? controlPath.Split('/').Last() : controlPath;
    }
    public void PlayerMapSetting()
    {
        // 인게임 액션 맵으로 전환
        playerInput.SwitchCurrentActionMap("Player");
        playerInput.uiInputModule.enabled = false;
        playerInput.uiInputModule.enabled = true;

        // cancelAction.started -= OnCancel;
    }

    public void UIMapSetting()
    {
        // UI 액션 맵으로 전환
        playerInput.SwitchCurrentActionMap("UI");
        playerInput.uiInputModule.enabled = false;
        playerInput.uiInputModule.enabled = true;
        // cancelAction.started += OnCancel;

        // LobbyDPad(true);
    }


    public void OnPause(InputAction.CallbackContext context)
    {
        // 일시정지/설정/뒤로가기 

        if (isRebinding) return;
        // ...
    }
    
    #region InGame Input
    
    #endregion


    #region UI Control
    [Header("UI Control")]
    
    // ...

    // --- UI 관련 끝 ---

    // 키보드 Enter, 컨트롤러 같이 작용.
    public void OnSubmit(InputAction.CallbackContext context)
    {
        // Submit(엔터/컨펌) 입력: 화면별 동작으로 라우팅
        if (isRebinding) return;

        // ...
    }

    // 컨트롤러 오른쪽 버튼.
    public void OnCancel(InputAction.CallbackContext context)
    {
        // ...
    }

    // --- 컨트롤러만 기능 ---
    
    // ...
    
    // --- 컨트롤러 기능 끝 ---
    #endregion

    #region 키 설정
    
    public InputActionAsset inputAction;
    private InputActionRebindingExtensions.RebindingOperation rebindingOperation;
    [SerializeField]
    string originKey;
    // [SerializeField]
    // Sprite originSprite;
    public bool isRebinding = false;
    private readonly HashSet<string> excludedKeys = new HashSet<string>
    {
        "escape",
        "f1", "f2", "f3", "f4", "f5", "f6", "f7", "f8", "f9", "f10",
        "f11", "f12", "delete", "home", "end", 
        "numpaddivide", "numpadmultiply", "numpadplus", "numpadminus",
        "numpadperiod", "numpadenter", "numpad0", "numpad1", "numpad2", "numpad3",
        "numpad4", "numpad5", "numpad6", "numpad7", "numpad8", "numpad9",
        "pageUp", "pageDown", "pageup", "pagedown",
        "numLock", "numlock", "capsLock", "capslock", "tab",
        "windows", "fn", "anyKey", "anykey", "start", "meta", 
        "leftmeta", "rightmeta"
    };
    public void StartRebinding(string name, string compositePart = null, Button button = null, string curDev = "KeyboardMouse")
    {
        // 인터랙티브 리바인딩: 표시/적용/취소를 일괄 관리
        if (curDev != curDevice) return;

        bool isKeyboard = curDev == "KeyboardMouse";
        
        isRebinding = true;
        InputAction action = inputAction.FindAction(name);
        if (action == null)
        {
            Debug.Log("action == null");
            return;
        }
        
        int bindingIndex;
        // if (curDevice == "KeyboardMouse")
        if (isKeyboard)
        {
            bindingIndex = compositePart != null
                                ? action.bindings.ToList().FindIndex(x => x.isPartOfComposite && x.name == compositePart)
                                : action.bindings.ToList().FindIndex(x => !x.isComposite && !x.isPartOfComposite);
        }
        else
        {
            bindingIndex = action.bindings.ToList().FindIndex(x => !x.isComposite && x.groups.Contains("Gamepad"));
        }

        if (bindingIndex == -1)
        {
            Debug.Log("Binding not Found");
            return;
        }

        action.Disable();

        originKey = null;

        if (button != null)
        {
            string originPath = action.bindings[bindingIndex].effectivePath;
            Debug.Log($"Original Path Before Rebinding: {originPath}");
            originKey = InputControlPath.ToHumanReadableString(originPath, InputControlPath.HumanReadableStringOptions.OmitDevice);

            foreach (var tmp in button.GetComponentsInChildren<TextMeshProUGUI>())
            {
                tmp.text = "";
                if (tmp.GetComponentInChildren<Image>())
                {
                    // originSprite = tmp.GetComponentInChildren<Image>().sprite;
                    tmp.GetComponentInChildren<Image>().sprite = null;
                }
            }
        }

        rebindingOperation = action.PerformInteractiveRebinding(bindingIndex);

        rebindingOperation.OnComplete(operation => 
                                {
                                    string shortPath = operation.selectedControl.name.ToLower();

                                    if (excludedKeys.Contains(shortPath))
                                    {
                                        Debug.Log($"Excluded Key: {shortPath}, Cancel Rebinding");
                                        action.RemoveBindingOverride(bindingIndex);
                                        operation.Dispose();
                                        SetButtonDisplay(button, originKey);
                                        action.Enable();
                                        isRebinding = false;
                                        return;
                                    }

                                    string newBindingPath = operation.selectedControl.path;

                                    string standardizedPath = isKeyboard ? 
                                        NormalizeKeyboardPath(newBindingPath) : NormalizeGamepadPath(newBindingPath);
                                    string displayName = InputControlPath.ToHumanReadableString(newBindingPath, InputControlPath.HumanReadableStringOptions.OmitDevice);
                                    

                                    action.ApplyBindingOverride(bindingIndex, standardizedPath);
                                    Debug.Log($"Rebinding {name} completed. New binding: {operation.selectedControl.path}");

                                    if (button != null)
                                    {
                                        SetButtonDisplay(button, displayName);
                                    }
                                    operation.Dispose();

                                    action.Enable();
                                    // DataManager.instance.settingData.keyBindings = GetAllKeyBinding();
                                    DataManager.instance.playerKeys = GetAllKeyBinding();
                                
                                    WaitFrame();
                                })
                                .OnCancel(operation =>
                                {
                                    action.RemoveBindingOverride(bindingIndex);

                                    SetButtonDisplay(button, originKey);

                                    operation.Dispose();
                                    Debug.Log($"Rebinding {name} canceled");
                                    action.Enable();

                                    WaitFrame();
                                })
                                .Start();

    }

    // 게임 패드의 종류에 따라 키 바인딩 경로가 <Gamepad>/... 가 아닌 <Xinput...>/... 이런식으로 저장돼 다른 패드를 연결했을 때는 그 키가 작동을 안하는 문제 때문에 추가
    string NormalizeGamepadPath(string path)
    {
        if (path.Contains("Gamepad") || path.Contains("Controller"))
        {
            string controlPart = path.Split('/').Last();
            return $"<Gamepad>/{controlPart}";
        }

        return path;
    }

    // Left, Right Shift, Ctrl을 무조건 Shift 또는 Ctrl 하나로 통합하기 위해 추가
    string NormalizeKeyboardPath(string path)
    {
        // Debug.Log($"NormalizeKeyboardPath: {path}");
        if (path.Contains("Shift"))
        {
            return "<Keyboard>/shift";
        }
        else if (path.Contains("Ctrl"))
        {
            return "<Keyboard>/ctrl";
        }
        else if (path.Contains("Alt"))
        {
            return "<Keyboard>/alt";
        }
        return path;
    }

    public void ApplyBindings(KeyBinding[] keyBindings, string group, string actionMapName)
    {
        // 외부 저장된 바인딩을 액션맵에 일괄 적용
        InputActionMap actionMap = inputAction.FindActionMap(actionMapName);
        if (actionMap == null)
        {
            Debug.LogError("Action Map not found.");
            return;
        }

        foreach (var binding in keyBindings.Where(b => b.groups.Contains(group)))
        {
            InputAction action = actionMap.FindAction(binding.actionName);
            if (action != null)
            {
                int bindingIndex;

                // 복합 바인딩
                if (!string.IsNullOrEmpty(binding.compositePart))
                {
                    bindingIndex = action.bindings.ToList().FindIndex(x =>
                        x.isPartOfComposite &&
                        x.name == binding.compositePart &&
                        x.groups.Contains(group));
                }
                else // 단일 바인딩
                {
                    bindingIndex = action.bindings.ToList().FindIndex(x =>
                        !x.isComposite && !x.isPartOfComposite &&
                        x.groups.Contains(group));
                }

                if (bindingIndex >= 0)
                {
                    // string normalizedPath = curDevice == "KeyboardMouse" ? NormalizeKeyboardPath(binding.bindingPath) : NormalizeGamepadPath(binding.bindingPath);
                    string normalizedPath = group == "KeyboardMouse" ? NormalizeKeyboardPath(binding.bindingPath) : NormalizeGamepadPath(binding.bindingPath);

                    action.ApplyBindingOverride(bindingIndex, normalizedPath);
                }
            }
        }
    }

    public KeyBinding[] GetAllKeyBinding()
    {
        // 현재 Player 액션맵 바인딩을 직렬화해 저장용으로 반환
        List<KeyBinding> keyBindings = new List<KeyBinding>();
        InputActionMap playerActionMap = inputAction.FindActionMap("Player");

        if (playerActionMap == null)
        {
            Debug.Log("playeractionMap == null");
            return keyBindings.ToArray();
        }

        foreach (var action in playerActionMap.actions)
        {
            foreach (var binding in action.bindings)
            {
                string bindingPath = binding.overridePath ?? binding.path;

                if (binding.isComposite)
                {
                    foreach (var partBinding in action.bindings.Where(x => x.isPartOfComposite))
                    {
                        keyBindings.Add(new KeyBinding
                        {
                            actionName = action.name,
                            bindingPath = partBinding.overridePath ?? partBinding.path,
                            compositePart = partBinding.name,
                            groups = partBinding.groups
                        });
                    }
                }
                else if (!binding.isComposite && !binding.isPartOfComposite)
                {
                    keyBindings.Add(new KeyBinding
                    {
                        actionName = action.name,
                        bindingPath = bindingPath,
                        compositePart = null,
                        groups = binding.groups
                    });
                }
            }
        }

        return keyBindings.ToArray();
    }

    public void SetKeyBindingText(string name, string compositePart, Button button, string group)
    {
        // 특정 액션의 바인딩 표시 텍스트/아이콘 갱신
        InputActionMap playerActionMap = inputAction.FindActionMap("Player");
        if (playerActionMap == null)
        {
            Debug.Log("playerActionMap == null");
            return;
        }

        InputAction action = playerActionMap.FindAction(name);
        if (action != null)
        {
            int bindingIndex;

            if (!string.IsNullOrEmpty(compositePart))
            {
                bindingIndex = action.bindings.ToList().FindIndex(x => x.isPartOfComposite && x.name == compositePart
                                                                    && x.groups.Contains(group));
            }
            else
            {
                // compositePart가 없는 단일 바인딩.
                bindingIndex = action.bindings.ToList().FindIndex(x => !x.isComposite && !x.isPartOfComposite && x.groups.Contains(group));
            }

            if (bindingIndex != -1)
            {
                string bindingPath = action.bindings[bindingIndex].effectivePath;
                string displayName = InputControlPath.ToHumanReadableString(bindingPath, InputControlPath.HumanReadableStringOptions.OmitDevice);
                
                SetButtonDisplay(button, displayName);
            }
        }
    }

    public void ResetBinding(string actionName, string compositePart = null, Button button = null, string curDev = "KeyboardMouse")
    {
        // 액션별 바인딩을 기본값으로 복구
        // string curDevice = GetActiveControlDevice();

        // var defaultBinding = DataManager.instance.settingData.defaultKeyBindings
        //                                     .Where(b => b.actionName == actionName
        //                                     && b.groups.Contains(curDev) && (b.compositePart == compositePart || compositePart == null)).ToArray();
        var defaultBinding = DataManager.instance.defKeys
                                            .Where(b => b.actionName == actionName
                                            && b.groups.Contains(curDev) && (b.compositePart == compositePart || compositePart == null)).ToArray();


        if (defaultBinding == null || defaultBinding.Length == 0)
        {
            Debug.LogWarning($"Default binding not found for Action: {actionName}, CompositePart: {compositePart}, Group: {curDev}");
            return;
        }

        ApplyBindings(defaultBinding, curDev, "Player");

        SetKeyBindingText(actionName, compositePart, button, curDev);

        // DataManager.instance.settingData.keyBindings = GetAllKeyBinding();
        DataManager.instance.playerKeys = GetAllKeyBinding();
        Debug.Log($"Reset {actionName}, {curDev}");
    }


    public void SetButtonDisplay(Button btn, string keyName)
    {
        // 버튼에 키 아이콘(가능 시) 또는 텍스트로 표시
        string curPlatform = GetCurrentDevice();
        // Debug.Log($"curPlatform: {curPlatform}");

        Sprite keyIcon = GetKeyIcon(keyName, curPlatform);

        if (keyIcon != null)
        {
            int cnt = 0;

            foreach (var text in btn.GetComponentsInChildren<TextMeshProUGUI>())
            {
                text.enabled = false;

                Transform oldIcon = text.transform.Find("IconImg");
                Image iconImg;

                if (oldIcon != null)
                {
                    iconImg = oldIcon.GetComponent<Image>(); 
                    if (iconImg == null) continue;
                }
                else
                {
                    GameObject imgObj = new GameObject("IconImg");
                    imgObj.transform.SetParent(text.transform, false);

                    iconImg = imgObj.AddComponent<Image>();
                }

                iconImg.sprite = keyIcon;
                iconImg.rectTransform.sizeDelta = new Vector2(50, 50);

                if (cnt > 0) iconImg.color = Color.black;
                cnt++;
            }
        }
        else
        {
            foreach (var text in btn.GetComponentsInChildren<TextMeshProUGUI>())
            {
                text.enabled = true;
                
                Transform iconTransform = text.transform.Find("IconImg");
                if (iconTransform != null) Destroy(iconTransform.gameObject);

                // 각 단어의 첫 글자만 대문자로 변환
                keyName = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(keyName.ToLower());

                text.text = keyName;
            }
        }
    }

    public string GetCurrentDevice()
    {
        // 연결된 컨트롤러 유형 판별(Xbox/PS/Switch)
        foreach (var gamepad in Gamepad.all)
        {
            if (gamepad.enabled)
            {
                if (gamepad.name.Contains("Switch") || gamepad.name.Contains("Nintendo"))
                {
                    CurControllerNumber = 2;
                    return "Switch";
                }

                // PlayStation 컨트롤러 처리
                if (gamepad.name.Contains("DualSense") || gamepad.name.Contains("DualShock"))
                {
                    CurControllerNumber = 1;
                    return "PS";
                }

                // Xbox 컨트롤러 처리
                if (gamepad.name.Contains("XInput"))
                {
                    CurControllerNumber = 0;
                    return "Xbox";
                }

                CurControllerNumber = 0;
                return "Gamepad";
            }

        }

        if (Keyboard.current != null && Mouse.current != null)
            return "KM";

        if (Keyboard.current != null)
            return "KM";

        if (Mouse.current != null)
            return "KM";

        return "Unknown";
    }

    public Sprite GetKeyIcon(string keyName, string platform)
    {
        // 키명/플랫폼 기준 아이콘 매핑 찾기
        string trimmedName = keyName.Replace(" ", string.Empty);
        
        var matchIcon = keyIcons.Find(icon => icon.name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase)
                                && icon.platform.Equals(platform, StringComparison.OrdinalIgnoreCase));

        if (matchIcon != null) return matchIcon.sprite;

        var nameMatchIcon = keyIcons.Find(icon => icon.name.Equals(trimmedName, StringComparison.OrdinalIgnoreCase));

        if (nameMatchIcon != null) return nameMatchIcon.sprite;

        return null;
    }

    public void WaitFrame()
    {
        StartCoroutine(WaitFrameco());
    }
    IEnumerator WaitFrameco()
    {
        yield return null;
        isRebinding = false;
    }

  
    #endregion

    #region 진동, Vib

    #endregion
    public bool lostFocus = false;

    private void OnApplicationFocus(bool focusStatus)
    {
        // 포커스 변화에 따른 일시정지(인게임) 처리
        if (focusStatus)
        {
            if (GameSceneManager.instance.nowLoadScene == SceneName.InGame && !SettingManager.instance.isOpenSetting)
            {
                SettingManager.instance.OpenSetting();
            }
            lostFocus = false;
        }
        else
        {
            lostFocus = true;

            if (GameSceneManager.instance != null)
            {
                if (!lostFocus && GameSceneManager.instance.nowLoadScene == SceneName.InGame)
                {
                    SettingManager.instance.OpenSetting();
                }
            }
        }
    }
}

[Serializable]
public class KeyIcon
{
    public string name;
    public string platform;
    public Sprite sprite;
}

