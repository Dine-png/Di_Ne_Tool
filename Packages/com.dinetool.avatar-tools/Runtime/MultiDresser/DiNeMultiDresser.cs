#if UNITY_EDITOR
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Avatars.ScriptableObjects;
using System.Collections.Generic;
using System.IO;
using System.Linq;

[AddComponentMenu("DiNe/Multi Dresser")]
public class DiNeMultiDresser : MonoBehaviour, VRC.SDKBase.IEditorOnly
{
    [System.Serializable]
    public struct ShapeKeyState { public string name; public float value; public bool everRecorded; }
    [System.Serializable]
    public class ShapeKeyList { public List<ShapeKeyState> shapeKeys = new List<ShapeKeyState>(); }
    [System.Serializable]
    public class ShapeKeyMeshList { public List<ShapeKeyList> meshShapeKeys = new List<ShapeKeyList>(); }
    [System.Serializable]
    public class MaterialSwapEntry { public Renderer renderer; public List<Material> materials = new List<Material>(); }
    [System.Serializable]
    public class MaterialSwapList   { public List<MaterialSwapEntry> entries = new List<MaterialSwapEntry>(); }
    [System.Serializable]
    public class LinkedGroup { public List<GameObject> objects = new List<GameObject>(); }
    [System.Serializable]
    public class IndependentToggle
    {
        public string displayName = "Toggle";
        public string parameterName = "";
        public bool defaultOn = true;
        public bool saved = true;
        public Texture2D icon;
        public List<GameObject> targets = new List<GameObject>();
        public string menuPath = "Multi%20Dresser~0";
        public bool generatedMenuDestination = true;
    }

    [System.Serializable]
    public class DresserLayer
    {
        public string layerName = "New Layer";
        public Texture2D layerIcon;
        public List<GameObject> targets = new List<GameObject>();
        public List<string> labels = new List<string>();
        public List<Texture2D> icons = new List<Texture2D>();
        public List<LinkedGroup> linkedObjects = new List<LinkedGroup>();
        // 이 버튼을 고르면 꺼지는 오브젝트. 목록에 넣지 않은 다른 버튼에서는 자동으로 켜진다.
        public List<LinkedGroup> hiddenObjects = new List<LinkedGroup>();
        public List<ShapeKeyMeshList>  perButtonShapeKeyStates  = new List<ShapeKeyMeshList>();
        public List<MaterialSwapList>  perButtonMaterialSwaps   = new List<MaterialSwapList>();
        // 레거시: 더 이상 생성에 쓰지 않는다. Dresser Plus 등 외부 패키지 컴파일 호환용으로만 남겨 둔다.
        [HideInInspector] public GameObject particleObject;

        public void EnsureSize(int size)
        {
            while (targets.Count < size)                targets.Add(null);
            while (labels.Count < size)                 labels.Add("");
            while (icons.Count < size)                  icons.Add(null);
            while (linkedObjects.Count < size)          linkedObjects.Add(new LinkedGroup());
            while (hiddenObjects.Count < size)          hiddenObjects.Add(new LinkedGroup());
            while (perButtonShapeKeyStates.Count < size) perButtonShapeKeyStates.Add(new ShapeKeyMeshList());
            while (perButtonMaterialSwaps.Count < size)  perButtonMaterialSwaps.Add(new MaterialSwapList());
        }

        public void RemoveAt(int index)
        {
            if (index >= targets.Count) return;
            targets.RemoveAt(index);
            labels.RemoveAt(index);
            icons.RemoveAt(index);
            if (index < linkedObjects.Count)           linkedObjects.RemoveAt(index);
            if (index < hiddenObjects.Count)           hiddenObjects.RemoveAt(index);
            if (index < perButtonShapeKeyStates.Count) perButtonShapeKeyStates.RemoveAt(index);
            if (index < perButtonMaterialSwaps.Count)  perButtonMaterialSwaps.RemoveAt(index);
        }

        /// <summary>
        /// buttonIdx 를 골랐을 때 '함께 꺼질 오브젝트'의 켜짐 상태. 의상/함께 켜질 오브젝트보다 나중에 적용한다.
        /// 지금 버튼에서 끄지 않는 오브젝트는 켜되, 의상/함께 켜질 오브젝트이기도 하면 그쪽 규칙에 맡긴다.
        /// </summary>
        public Dictionary<GameObject, bool> GetHiddenObjectStates(int buttonIdx)
        {
            var states = new Dictionary<GameObject, bool>();
            for (int j = 0; j < hiddenObjects.Count; j++)
            {
                if (hiddenObjects[j] == null) continue;
                foreach (var go in hiddenObjects[j].objects)
                {
                    if (go == null) continue;
                    if (j == buttonIdx) states[go] = false;
                    else if (!states.ContainsKey(go) && !targets.Contains(go) &&
                             !linkedObjects.Exists(group => group != null && group.objects.Contains(go)))
                        states[go] = true;
                }
            }
            return states;
        }
    }

    [SerializeField] public AnimatorController animatorController;
    [SerializeField] public VRCExpressionsMenu expressionsMenu;
    // 다른 모듈이나 직접 만든 메뉴/파라미터를 생성 시 아바타 메뉴·파라미터에 함께 넣는다.
    [SerializeField] public VRCExpressionsMenu extraMenu;
    [SerializeField] public VRCExpressionParameters extraParameters;
    [SerializeField] public Transform rootTransform;
    [SerializeField] public List<GameObject> shapeKeyTargets = new List<GameObject>();
    [SerializeField] public List<DresserLayer> layers = new List<DresserLayer>();
    [SerializeField] public List<IndependentToggle> independentToggles = new List<IndependentToggle>();

    // ──────────────────────────────────────────────
    //  확장 훅 (외부 패키지용)
    // ──────────────────────────────────────────────
    // Multi Dresser 를 확장하는 별도 패키지(Random Dresser 등)가 구독하는 지점.
    // 이 파일은 확장 패키지의 존재를 몰라야 하므로, 범용 델리게이트만 노출한다.

    /// <summary>
    /// 인스펙터가 옷장(레이어) UI를 그린 뒤 호출한다. (dresser, layerIndex)
    /// 확장 패키지가 레이어별 추가 UI를 여기에 그린다.
    /// </summary>
    public static event System.Action<DiNeMultiDresser, int> DrawLayerExtensionUI;

    /// <summary>
    /// Generate() 가 FX 레이어/메뉴 생성을 마친 직후 호출한다.
    /// 임시 세션(자동 적용) 중이라면 animatorController 는 임시 FX 클론을 가리키므로,
    /// 구독자는 이 시점의 animatorController 에 쓰면 원본 FX를 건드리지 않는다.
    /// </summary>
    public static event System.Action<DiNeMultiDresser> OnGenerated;

    /// <summary>인스펙터 전용. 구독자 예외가 인스펙터를 죽이지 않게 감싼다.</summary>
    public static void InvokeDrawLayerExtensionUI(DiNeMultiDresser dresser, int layerIndex)
    {
        var handlers = DrawLayerExtensionUI;
        if (handlers == null) return;
        try { handlers(dresser, layerIndex); }
        catch (System.Exception e) { Debug.LogException(e); }
    }

    private static Material[] CloneMaterials(Material[] materials)
    {
        return materials != null ? (Material[])materials.Clone() : new Material[0];
    }

    private static Material[] BuildMaterialSwap(Material[] baseMaterials, MaterialSwapEntry entry)
    {
        var result = CloneMaterials(baseMaterials);
        if (entry == null || entry.materials == null) return result;

        for (int i = 0; i < entry.materials.Count && i < result.Length; i++)
        {
            if (entry.materials[i] != null)
                result[i] = entry.materials[i];
        }

        return result;
    }

    private static MaterialSwapEntry FindMaterialSwapEntry(DresserLayer layerData, int buttonIdx, Renderer renderer)
    {
        if (layerData == null || renderer == null) return null;
        if (buttonIdx < 0 || buttonIdx >= layerData.perButtonMaterialSwaps.Count) return null;

        var swapList = layerData.perButtonMaterialSwaps[buttonIdx];
        if (swapList == null || swapList.entries == null) return null;

        return swapList.entries.Find(entry => entry != null && entry.renderer == renderer);
    }

    private static Material[] BuildDefaultMaterials(DresserLayer layerData, Renderer renderer)
    {
        var baseMaterials = CloneMaterials(renderer != null ? renderer.sharedMaterials : null);
        return BuildMaterialSwap(baseMaterials, FindMaterialSwapEntry(layerData, 0, renderer));
    }

    private void Reset()
    {
        TryAutoAssignFXController();
    }

    public void Generate(
        string generatedRootFolder = "Assets/Di Ne/MultiDresser",
        bool clearExistingGeneratedData = true,
        bool mergeIntoExistingMenu = false)
    {
        Debug.Log("🚀 [DiNe] 생성 프로세스 시작...");
        TryAutoAssignFXController();

        // 대상이 비어있는(None) 버튼이 남아 있으면 메뉴/스테이트 인덱스가 어긋나
        // 드레서가 정상적으로 적용되지 않는다. 생성 직전에 자동으로 정리한다.
        int removedEmptyButtons = RemoveEmptyButtons();
        if (removedEmptyButtons > 0)
            Debug.LogWarning($"⚠ [DiNe] 대상 오브젝트가 비어있는(None) 메뉴 버튼 {removedEmptyButtons}개를 자동으로 제거했습니다.");

        // 1. 기존 데이터 말소 (Clean Up)
        if (clearExistingGeneratedData)
            DeleteAllGeneratedData();

        // 2. 데이터 재생성
        TryAddExpressionParameters();
        TryCreateAnimationLayers(generatedRootFolder);         // 내부에서 AssetDatabase.Refresh() 호출됨
        DiNeMultiMenuGenerator.TryCreateExpressionMenu(this, generatedRootFolder);

        // 3. Refresh() 이후에 다시 실행해야 씬 오브젝트 참조가 재임포트로 null이 되는 것을 방지
        TryAddExpressionParameters();
        DiNeMultiMenuGenerator.TryCreateExpressionMenu(this, generatedRootFolder, mergeIntoExistingMenu);
        MergeExtraMenuAndParameters();

        // 확장 패키지(Random Dresser 등)가 생성된 FX 위에 자기 레이어를 얹는 지점.
        // 구독자 예외가 드레서 생성 자체를 실패시키지 않도록 감싼다.
        var generatedHandlers = OnGenerated;
        if (generatedHandlers != null)
        {
            try { generatedHandlers(this); }
            catch (System.Exception e) { Debug.LogException(e); }
        }

        Debug.Log("✨ [DiNe] 모든 작업 완료! (기존 데이터 삭제 후 재생성됨)");
    }

    public void DeleteAllGeneratedData()
    {
        if (animatorController != null)
        {
            var acLayers = animatorController.layers.ToList();
            bool layerRemoved = false;
            for (int i = acLayers.Count - 1; i >= 0; i--)
            {
                if (acLayers[i].name.StartsWith("DiNe"))
                {
                    animatorController.RemoveLayer(i);
                    layerRemoved = true;
                }
            }
            if (layerRemoved) Debug.Log("🧹 [Clean] 기존 FX 레이어 삭제 완료");

            var acParams = animatorController.parameters.ToList();
            bool paramRemoved = false;
            for (int i = acParams.Count - 1; i >= 0; i--)
            {
                if (acParams[i].name.StartsWith("DiNe"))
                {
                    animatorController.RemoveParameter(acParams[i]);
                    paramRemoved = true;
                }
            }
            if (paramRemoved) Debug.Log("🧹 [Clean] 기존 FX 파라미터 삭제 완료");
        }

        if (rootTransform != null)
        {
            var descriptor = rootTransform.GetComponent<VRCAvatarDescriptor>();
            if (descriptor != null && descriptor.expressionParameters != null)
            {
                var vrcParams = descriptor.expressionParameters.parameters.ToList();
                int removedCount = vrcParams.RemoveAll(p => p.name.StartsWith("DiNe"));

                if (removedCount > 0)
                {
                    descriptor.expressionParameters.parameters = vrcParams.ToArray();
                    EditorUtility.SetDirty(descriptor.expressionParameters);
                    Debug.Log($"🧹 [Clean] VRC 파라미터 {removedCount}개 삭제 완료");
                }
            }

            if (descriptor != null && descriptor.expressionsMenu != null)
            {
                var controls = descriptor.expressionsMenu.controls;
                var target = controls.Find(c => c.name == "Multi Dresser");
                if (target != null)
                {
                    controls.Remove(target);
                    EditorUtility.SetDirty(descriptor.expressionsMenu);
                    Debug.Log("🧹 [Clean] 메인 메뉴 연결 해제 완료");
                }
            }
        }

        AssetDatabase.SaveAssets();
    }

    public void ClearAllData(bool clearGeneratedData = true)
    {
        if (clearGeneratedData)
            DeleteAllGeneratedData();

        layers.Clear();
        independentToggles.Clear();
        shapeKeyTargets.Clear();

        EditorUtility.SetDirty(this);
    }

    /// <summary>
    /// 대상 오브젝트가 비어있는(None) 메뉴 버튼을 모든 레이어에서 제거한다.
    /// 0번(기본 상태)은 원래 비어있을 수 있는 슬롯이므로 유지한다.
    /// </summary>
    /// <returns>제거된 버튼 수.</returns>
    public int RemoveEmptyButtons()
    {
        if (layers == null) return 0;

        int removed = 0;
        foreach (var layer in layers)
        {
            if (layer?.targets == null) continue;

            for (int i = layer.targets.Count - 1; i >= 1; i--)
            {
                if (layer.targets[i] != null) continue;
                layer.RemoveAt(i);
                removed++;
            }
        }

        if (removed > 0)
            EditorUtility.SetDirty(this);

        return removed;
    }

    /// <summary>대상이 비어있는(None) 버튼이 하나라도 있으면 true.</summary>
    public bool HasEmptyButtons()
    {
        if (layers == null) return false;

        foreach (var layer in layers)
        {
            if (layer?.targets == null) continue;
            for (int i = 1; i < layer.targets.Count; i++)
                if (layer.targets[i] == null) return true;
        }

        return false;
    }

    public bool HasConfiguredContent()
    {
        if (independentToggles != null && independentToggles.Any(toggle => toggle != null && toggle.targets.Any(go => go != null)))
            return true;
        if (shapeKeyTargets != null && shapeKeyTargets.Count > 0)
            return true;
        if (extraMenu != null || extraParameters != null)
            return true;

        if (layers == null)
            return false;

        foreach (var layer in layers)
        {
            if (layer == null) continue;
            if (layer.targets != null && layer.targets.Count > 0)
                return true;
        }

        return false;
    }

    // 빌드 시 임시 데이터가 저장되는 폴더. 이 경로의 에셋이 아바타/드레서에 남아있으면
    // 이전 빌드의 복원이 실패한 것이므로 경고 대상이다.
    private const string TempAssetFolderHint = "/MultiDresser/__Temp";

    /// <summary>이 드레서가 속한 아바타의 VRCAvatarDescriptor를 찾는다.</summary>
    public VRCAvatarDescriptor GetAvatarDescriptor()
    {
        var descriptor = GetComponentInParent<VRCAvatarDescriptor>(true);
        if (descriptor == null) descriptor = GetComponentInChildren<VRCAvatarDescriptor>(true);
        return descriptor;
    }

    /// <summary>아바타 디스크립터의 FX 레이어에 실제로 할당된 컨트롤러를 반환한다(없으면 null).</summary>
    public static RuntimeAnimatorController GetAvatarFxController(VRCAvatarDescriptor descriptor)
    {
        if (descriptor == null) return null;

        if (descriptor.baseAnimationLayers != null)
        {
            foreach (var layer in descriptor.baseAnimationLayers)
                if (layer.type == VRCAvatarDescriptor.AnimLayerType.FX)
                    return layer.animatorController;
        }
        if (descriptor.specialAnimationLayers != null)
        {
            foreach (var layer in descriptor.specialAnimationLayers)
                if (layer.type == VRCAvatarDescriptor.AnimLayerType.FX)
                    return layer.animatorController;
        }
        return null;
    }

    // 비어있는 슬롯만 보충하는 기존 동작(빌드/리셋 내부에서 사용).
    public void TryAutoAssignFXController()
    {
        var descriptor = GetAvatarDescriptor();
        if (descriptor == null) return;

        rootTransform = descriptor.transform;

        if (animatorController == null)
        {
            var fx = GetAvatarFxController(descriptor) as AnimatorController;
            if (fx != null) animatorController = fx;
        }

        if (expressionsMenu == null && descriptor.expressionsMenu != null)
            expressionsMenu = descriptor.expressionsMenu;
    }

    /// <summary>
    /// 새로고침(↺) 버튼용: 루트/FX/메뉴를 아바타의 현재 값으로 강제로 다시 가져온다.
    /// stale/다른 아바타의 FX·메뉴를 덮어쓴다. 파라미터는 빌드/플레이 때 임시 세션에만 추가하므로
    /// 여기서 원본 Expression Parameters 에셋을 건드리지 않는다.
    /// </summary>
    public void ReassignFromAvatar()
    {
        var descriptor = GetAvatarDescriptor();
        if (descriptor == null)
        {
            Debug.LogWarning("[DiNe] Multi Dresser: 아바타(VRCAvatarDescriptor)를 찾지 못해 재배정을 건너뜁니다.");
            return;
        }

        rootTransform = descriptor.transform;

        var fx = GetAvatarFxController(descriptor) as AnimatorController;
        if (fx != null) animatorController = fx;   // 강제 재배정

        if (descriptor.expressionsMenu != null)
            expressionsMenu = descriptor.expressionsMenu;   // 강제 재배정

        EditorUtility.SetDirty(this);
    }

    /// <summary>
    /// 현재 할당된 FX/메뉴가 아바타 내부의 것과 일치하는지 검사한다.
    /// 불일치하면 false와 사용자용 메시지를 반환한다. (인스펙터에서 수시로 호출)
    /// </summary>
    public bool ValidateAssignment(out string message)
    {
        message = null;

        var descriptor = GetAvatarDescriptor();
        if (descriptor == null)
        {
            message = "아바타(VRCAvatarDescriptor)를 찾을 수 없습니다. 멀티 드레서가 아바타 하위에 있는지 확인하세요.";
            return false;
        }

        var avatarFx = GetAvatarFxController(descriptor) as AnimatorController;
        if (avatarFx == null)
        {
            message = "아바타의 FX 레이어에 Animator Controller가 비어 있습니다. 아바타에 FX 컨트롤러를 먼저 설정하세요.";
            return false;
        }

        if (animatorController == null)
        {
            message = "할당된 FX Controller가 없습니다. 새로고침(↺) 버튼을 눌러 아바타의 FX를 다시 가져오세요.";
            return false;
        }

        if (animatorController != avatarFx)
        {
            message = "할당된 FX Controller가 아바타 내부의 FX와 다릅니다.\n이대로 업로드하면 잘못된 FX를 덮어쓸 수 있으니, 새로고침(↺) 버튼을 눌러 재배정하세요.";
            return false;
        }

        // 이전 빌드의 임시 FX가 복원되지 않고 남아있는 경우
        string fxPath = AssetDatabase.GetAssetPath(animatorController);
        if (!EditorApplication.isPlaying && !string.IsNullOrEmpty(fxPath) && fxPath.Replace('\\', '/').Contains(TempAssetFolderHint))
        {
            message = "임시 빌드용 FX가 아바타에 남아 있습니다(복원 실패).\n원본 FX로 교체한 뒤 새로고침(↺) 버튼을 눌러 재배정하세요.";
            return false;
        }

        if (descriptor.expressionsMenu != null && expressionsMenu != null &&
            expressionsMenu != descriptor.expressionsMenu)
        {
            message = "할당된 Expression Menu가 아바타 내부의 메뉴와 다릅니다.\n새로고침(↺) 버튼을 눌러 재배정하세요.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// 파일명으로 안전한 문자열로 변환 (경로에 쓸 수 없는 문자 치환).
    /// </summary>
    private string GetSafeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return "Unknown";
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name;
    }

    private static string GetSafeAnimatorName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "State";

        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (char.IsLetterOrDigit(c) || c == ' ' || c == '_' || c == '-' || c == '(' || c == ')' || c == '[' || c == ']')
                continue;

            chars[i] = '_';
        }

        var safeName = new string(chars).Trim();
        return string.IsNullOrEmpty(safeName) ? "State" : safeName;
    }

    private static void ClearAnimatorStateMachine(AnimatorStateMachine stateMachine)
    {
        if (stateMachine == null)
            return;

        stateMachine.defaultState = null;

        foreach (var transition in stateMachine.entryTransitions.ToArray())
        {
            if (transition != null)
                stateMachine.RemoveEntryTransition(transition);
        }

        foreach (var transition in stateMachine.anyStateTransitions.ToArray())
        {
            if (transition != null)
                stateMachine.RemoveAnyStateTransition(transition);
        }

        foreach (var childState in stateMachine.states.ToArray())
        {
            if (childState.state != null)
                stateMachine.RemoveState(childState.state);
        }
    }

    public static void PreserveLayerInMmd(AnimatorStateMachine stateMachine)
    {
        // Face-tracking setup can remove the original FX layers before MA takes its
        // MMD snapshot, moving our clothing/accessory layers into slots 1 and 2.
        // Declare the layer's intent explicitly; padding alone cannot survive that.
        // Discover MA optionally so projects without it keep working as before.
        var controlType = TypeCache.GetTypesDerivedFrom<StateMachineBehaviour>()
            .FirstOrDefault(type => type.FullName == "nadena.dev.modular_avatar.core.ModularAvatarMMDLayerControl");
        var disableProperty = controlType?.GetProperty("DisableInMMDMode");
        if (disableProperty == null || disableProperty.PropertyType != typeof(bool) || !disableProperty.CanWrite)
            return;

        var control = stateMachine.behaviours.FirstOrDefault(behaviour =>
            behaviour != null && behaviour.GetType() == controlType);
        if (control == null)
            control = stateMachine.AddStateMachineBehaviour(controlType);
        disableProperty.SetValue(control, false);
        EditorUtility.SetDirty(control);
    }


    // 추가 메뉴는 아바타 메인 메뉴에 서브메뉴 버튼으로, 추가 파라미터는 이름이 겹치지 않는 것만 넣는다.
    private void MergeExtraMenuAndParameters()
    {
        var descriptor = rootTransform != null ? rootTransform.GetComponent<VRCAvatarDescriptor>() : null;
        if (descriptor == null) return;

        if (extraParameters != null && extraParameters.parameters != null && descriptor.expressionParameters != null
            && extraParameters != descriptor.expressionParameters)
        {
            var list = new List<VRCExpressionParameters.Parameter>(descriptor.expressionParameters.parameters);
            int before = list.Count;
            foreach (var p in extraParameters.parameters)
            {
                if (p == null || string.IsNullOrEmpty(p.name) || list.Exists(e => e.name == p.name)) continue;
                list.Add(new VRCExpressionParameters.Parameter
                {
                    name = p.name, valueType = p.valueType, defaultValue = p.defaultValue,
                    saved = p.saved, networkSynced = p.networkSynced
                });
            }
            if (list.Count != before)
            {
                descriptor.expressionParameters.parameters = list.ToArray();
                EditorUtility.SetDirty(descriptor.expressionParameters);
            }
        }

        var mainMenu = expressionsMenu != null ? expressionsMenu : descriptor.expressionsMenu;
        if (extraMenu != null && mainMenu != null && extraMenu != mainMenu
            && !mainMenu.controls.Exists(c => c.subMenu == extraMenu))
        {
            // 루트가 가득 찼으면 멀티 드레서가 만든 "Next ▶" 페이지에 넣는다.
            var host = mainMenu;
            if (host.controls.Count >= 8 && host.controls[7].name == "Next ▶" && host.controls[7].subMenu != null)
                host = host.controls[7].subMenu;

            if (host.controls.Count >= 8 || host.controls.Exists(c => c.subMenu == extraMenu))
            {
                if (host.controls.Count >= 8)
                    Debug.LogWarning($"⚠ [DiNe] 아바타 메인 메뉴가 가득 차 추가 메뉴 '{extraMenu.name}'를 넣지 못했습니다.");
            }
            else
            {
                host.controls.Add(new VRCExpressionsMenu.Control
                {
                    name = extraMenu.name,
                    type = VRCExpressionsMenu.Control.ControlType.SubMenu,
                    subMenu = extraMenu
                });
                EditorUtility.SetDirty(host);
            }
        }

        AssetDatabase.SaveAssets();
    }

    public void TryAddExpressionParameters()
    {
        if (rootTransform == null) return;
        var descriptor = rootTransform.GetComponent<VRCAvatarDescriptor>();
        if (descriptor == null || descriptor.expressionParameters == null) return;

        var list = new List<VRCExpressionParameters.Parameter>(descriptor.expressionParameters.parameters);
        bool modified = false;

        foreach (var layer in layers)
        {
            if (layer.targets == null || layer.targets.Count <= 1) continue;

            string safeLayerName = string.IsNullOrEmpty(layer.layerName) ? "Layer" : layer.layerName;
            string paramName = $"DiNe/MultiDresser/{safeLayerName}";

            if (!list.Exists(p => p.name == paramName))
            {
                list.Add(new VRCExpressionParameters.Parameter { name = paramName, valueType = VRCExpressionParameters.ValueType.Int, saved = true });
                modified = true;
            }
        }

        if (modified)
        {
            descriptor.expressionParameters.parameters = list.ToArray();
            EditorUtility.SetDirty(descriptor.expressionParameters);
            AssetDatabase.SaveAssets();
        }
    }

    // ──────────────────────────────────────────────
    //  애니메이션 레이어 생성
    // ──────────────────────────────────────────────

    private void TryCreateAnimationLayers(string generatedRootFolder)
    {
        if (rootTransform == null || animatorController == null)
        {
            Debug.LogError("❌ RootTransform 또는 AnimatorController가 비어있습니다!");
            return;
        }

        string baseFolder = $"{generatedRootFolder}/Animations";
        if (!Directory.Exists(baseFolder)) { Directory.CreateDirectory(baseFolder); AssetDatabase.Refresh(); }

        var controllerLayers = animatorController.layers;
        var materialOwners = new Dictionary<Renderer, List<string>>();

        foreach (var layerData in layers)
        {
            if (layerData?.perButtonMaterialSwaps == null) continue;

            foreach (var swapList in layerData.perButtonMaterialSwaps)
            {
                if (swapList?.entries == null) continue;

                foreach (var entry in swapList.entries)
                {
                    if (entry?.renderer == null) continue;

                    if (!materialOwners.TryGetValue(entry.renderer, out var ownerLayers))
                    {
                        ownerLayers = new List<string>();
                        materialOwners.Add(entry.renderer, ownerLayers);
                    }

                    string ownerName = string.IsNullOrEmpty(layerData.layerName) ? "Layer" : layerData.layerName;
                    if (!ownerLayers.Contains(ownerName))
                        ownerLayers.Add(ownerName);
                }
            }
        }

        foreach (var pair in materialOwners)
        {
            if (pair.Value.Count > 1)
            {
                Debug.LogWarning($"[DiNe] Renderer '{pair.Key.name}' material swap is controlled by multiple layers: {string.Join(", ", pair.Value)}");
            }
        }

        foreach (var layerData in layers)
        {
            if (layerData.targets == null || layerData.targets.Count <= 1) continue;

            string safeLayerName = string.IsNullOrEmpty(layerData.layerName) ? "Layer" : layerData.layerName;
            string safeAnimatorLayerName = GetSafeAnimatorName(safeLayerName);
            string paramName = $"DiNe/MultiDresser/{safeLayerName}";
            string animLayerName = $"DiNe {safeAnimatorLayerName}";
            string layerFolder = $"{baseFolder}/{GetSafeName(safeLayerName)}";

            if (!Directory.Exists(layerFolder)) Directory.CreateDirectory(layerFolder);

            bool paramExists = false;
            foreach(var p in animatorController.parameters) if(p.name == paramName) paramExists = true;
            if(!paramExists) animatorController.AddParameter(paramName, AnimatorControllerParameterType.Int);

            int layerIndex = -1;
            for(int i=0; i<controllerLayers.Length; i++) {
                if(controllerLayers[i].name == animLayerName) {
                    layerIndex = i;
                    break;
                }
            }

            if (layerIndex == -1)
            {
                // Some MMD worlds disable FX indices 1 and 2 for facial expressions.
                // Fill only missing slots: inserting before existing layers would change
                // expression indices and break Animator Layer Control references.
                // Run before MA/NDMF so its MMD compatibility pass sees these slots,
                // rather than our clothing layers, as the original FX layers 1 and 2.
                while (animatorController.layers.Length < 3)
                {
                    int reservedIndex = animatorController.layers.Length;
                    animatorController.AddLayer($"DiNe MMD Reserved {reservedIndex}");
                    // Intentionally empty: no states, motions, parameters or bindings.
                    // The DiNe prefix lets the normal regeneration cleanup remove it.
                }

                animatorController.AddLayer(animLayerName);
                controllerLayers = animatorController.layers;
                layerIndex = controllerLayers.Length - 1;
            }

            controllerLayers[layerIndex].defaultWeight = 1f;

            var sm = controllerLayers[layerIndex].stateMachine;
            if (sm == null)
            {
                sm = new AnimatorStateMachine { name = animLayerName + "_SM" };
                AssetDatabase.AddObjectToAsset(sm, animatorController);
                controllerLayers[layerIndex].stateMachine = sm;
            }

            ClearAnimatorStateMachine(sm);
            PreserveLayerInMmd(sm);

            CreateStatesForLayer(layerData, sm, layerFolder, paramName);
        }

        animatorController.layers = controllerLayers;

        // 레이어 웨이트 강제 고정
        var finalLayers = animatorController.layers;
        bool needDoubleSave = false;

        for (int i = 0; i < finalLayers.Length; i++)
        {
            if (finalLayers[i].name.StartsWith("DiNe"))
            {
                if (finalLayers[i].defaultWeight != 1f)
                {
                    finalLayers[i].defaultWeight = 1f;
                    needDoubleSave = true;
                }
            }
        }

        if (needDoubleSave)
        {
            animatorController.layers = finalLayers;
            EditorUtility.SetDirty(animatorController);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private void CreateStatesForLayer(DresserLayer layerData, AnimatorStateMachine sm, string folderPath, string paramName)
    {
        AnimatorState[] states = new AnimatorState[layerData.targets.Count];

        List<HashSet<string>> layerActiveKeys = new List<HashSet<string>>();
        for (int m = 0; m < shapeKeyTargets.Count; m++) layerActiveKeys.Add(new HashSet<string>());

        foreach (var btnState in layerData.perButtonShapeKeyStates)
        {
            for (int m = 0; m < shapeKeyTargets.Count; m++)
            {
                if (m >= btnState.meshShapeKeys.Count) continue;
                foreach (var sk in btnState.meshShapeKeys[m].shapeKeys)
                {
                    if (sk.everRecorded) layerActiveKeys[m].Add(sk.name);
                }
            }
        }

        // 마테리얼 교체: 사용된 모든 Renderer 수집 + 기본 마테리얼 결정
        var allSwapRenderers = new List<Renderer>();
        var rendSet = new HashSet<Renderer>();
        foreach (var swapList in layerData.perButtonMaterialSwaps)
            foreach (var entry in swapList.entries)
                if (entry.renderer != null && rendSet.Add(entry.renderer))
                    allSwapRenderers.Add(entry.renderer);

        var defaultMaterials = new Dictionary<Renderer, Material[]>();
        foreach (var rend in allSwapRenderers)
            defaultMaterials[rend] = BuildDefaultMaterials(layerData, rend);

        for (int i = 0; i < layerData.targets.Count; i++)
        {
            AnimationClip clip = new AnimationClip();
            // A destroyed Unity object still has a managed reference, so ?. would
            // call GetName on it. Preserve the default Off slot using Unity's null check.
            var target = layerData.targets[i];
            string targetName = target != null ? target.name : "Null";
            string rawStateName = $"Changer_{layerData.layerName}_{i}_{targetName}";
            string clipName = GetSafeAnimatorName(rawStateName);
            string clipFileName = GetSafeName(rawStateName);
            string clipPath = $"{folderPath}/{clipFileName}.anim";

            // (1) Main Targets — the same object may appear in several buttons; ON wins.
            var targetMap = new Dictionary<GameObject, float>();
            for (int j = 0; j < layerData.targets.Count; j++)
            {
                var t = layerData.targets[j];
                if (t == null) continue;
                if (i == j) targetMap[t] = 1f;
                else if (!targetMap.ContainsKey(t)) targetMap[t] = 0f;
            }
            foreach (var kvp in targetMap)
            {
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(kvp.Key.transform, rootTransform), typeof(GameObject), "m_IsActive"),
                    new AnimationCurve(new Keyframe(0, kvp.Value)));
            }

            // (2) Linked Objects — collect all linked objects across all buttons,
            //     then determine on/off: if the object is linked to the CURRENT state (i), it's ON.
            var linkedMap = new Dictionary<GameObject, float>();
            for (int j = 0; j < layerData.linkedObjects.Count; j++)
            {
                if (layerData.linkedObjects[j] == null) continue;
                foreach (var linkObj in layerData.linkedObjects[j].objects)
                {
                    if (linkObj == null) continue;
                    if (i == j)
                        linkedMap[linkObj] = 1f;              // this button is active → ON
                    else if (!linkedMap.ContainsKey(linkObj))
                        linkedMap[linkObj] = 0f;              // not yet set → OFF (may be overridden later)
                }
            }
            foreach (var kvp in linkedMap)
            {
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(kvp.Key.transform, rootTransform), typeof(GameObject), "m_IsActive"),
                    new AnimationCurve(new Keyframe(0, kvp.Value)));
            }

            foreach (var kvp in layerData.GetHiddenObjectStates(i))
            {
                AnimationUtility.SetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(kvp.Key.transform, rootTransform), typeof(GameObject), "m_IsActive"),
                    new AnimationCurve(new Keyframe(0, kvp.Value ? 1f : 0f)));
            }

            // (3) ShapeKeys
            for (int m = 0; m < shapeKeyTargets.Count; m++)
            {
                var meshObj = shapeKeyTargets[m];
                if (meshObj == null) continue;

                // 메시에 실제로 존재하는 셰이프키만 처리
                var smr = meshObj.GetComponent<SkinnedMeshRenderer>();
                HashSet<string> existingKeys = new HashSet<string>();
                if (smr != null && smr.sharedMesh != null)
                {
                    for (int sk = 0; sk < smr.sharedMesh.blendShapeCount; sk++)
                        existingKeys.Add(smr.sharedMesh.GetBlendShapeName(sk));
                }

                foreach (var skName in layerActiveKeys[m])
                {
                    // 실제 메시에 해당 셰이프키가 있는지 확인
                    if (!existingKeys.Contains(skName)) continue;

                    float targetValue = 0f;

                    if (i < layerData.perButtonShapeKeyStates.Count &&
                        m < layerData.perButtonShapeKeyStates[i].meshShapeKeys.Count)
                    {
                        var currentKeys = layerData.perButtonShapeKeyStates[i].meshShapeKeys[m].shapeKeys;
                        var foundKey = currentKeys.Find(k => k.name == skName);

                        if (foundKey.name != null && foundKey.everRecorded)
                        {
                            targetValue = foundKey.value;
                        }
                    }

                    AnimationUtility.SetEditorCurve(clip,
                        EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(meshObj.transform, rootTransform), typeof(SkinnedMeshRenderer), "blendShape." + skName),
                        new AnimationCurve(new Keyframe(0, targetValue)));
                }
            }

            // (4) Material Swaps
            foreach (var rend in allSwapRenderers)
            {
                var defaultEntry = FindMaterialSwapEntry(layerData, 0, rend);
                var currentEntry = FindMaterialSwapEntry(layerData, i, rend);

                // Only animate this renderer when the current state explicitly owns it,
                // or when state 0 defines the layer-wide default for it.
                if (currentEntry == null && defaultEntry == null)
                    continue;

                var mats = defaultMaterials.ContainsKey(rend)
                    ? CloneMaterials(defaultMaterials[rend])
                    : CloneMaterials(rend.sharedMaterials);

                if (i == 0)
                {
                    mats = BuildMaterialSwap(CloneMaterials(rend.sharedMaterials), defaultEntry);
                }
                else if (currentEntry != null && currentEntry.materials.Count > 0)
                {
                    mats = BuildMaterialSwap(mats, currentEntry);
                }
                string rPath = AnimationUtility.CalculateTransformPath(rend.transform, rootTransform);
                System.Type rType = rend.GetType();
                for (int mi = 0; mi < mats.Length; mi++)
                {
                    if (mats[mi] == null) continue;
                    AnimationUtility.SetObjectReferenceCurve(clip,
                        EditorCurveBinding.PPtrCurve(rPath, rType, $"m_Materials.Array.data[{mi}]"),
                        new ObjectReferenceKeyframe[]
                        {
                            new ObjectReferenceKeyframe { time = 0f, value = mats[mi] },
                            new ObjectReferenceKeyframe { time = 1f, value = mats[mi] }
                        });
                }
            }

            AssetDatabase.CreateAsset(clip, clipPath);

            var state = sm.AddState(clipName);
            state.motion = clip;
            states[i] = state;
        }

        for (int i = 0; i < states.Length; i++)
        {
            if (states[i] == null) continue;
            var tr = sm.AddAnyStateTransition(states[i]);
            tr.duration = 0;
            tr.hasExitTime = false;
            tr.canTransitionToSelf = false;
            tr.conditions = new AnimatorCondition[] {
                new AnimatorCondition { mode = AnimatorConditionMode.Equals, parameter = paramName, threshold = i }
            };
        }
    }
}
#endif
