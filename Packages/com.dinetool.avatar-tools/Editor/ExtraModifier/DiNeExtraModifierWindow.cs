using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace DiNeTool.ExtraModifier.Editor
{
    internal sealed partial class DiNeExtraModifierWindow : EditorWindow
    {
        private enum Language
        {
            English,
            Korean,
            Japanese
        }

        private const string LanguagePrefKey = "DiNeLang";

        private static Color AccentColor => DiNeEditorUI.Mint;
        private static readonly Color DangerColor = new Color(0.72f, 0.32f, 0.32f);

        private static readonly string[][] UiText =
        {
            new[] { "Small avatar improvements, made simple.", "작지만 해두면 좋은 아바타 설정을 간단하게 적용합니다.", "小さいけれど便利なアバター設定を簡単に適用します。" },
            new[] { "Target Avatar", "대상 아바타", "対象アバター" },
            new[] { "Avatar", "아바타", "アバター" },
            new[] { "Select an avatar or one of its children in the Hierarchy.", "Hierarchy에서 아바타 또는 아바타의 자식을 선택하세요.", "Hierarchyでアバターまたはその子オブジェクトを選択してください。" },
            new[] { "Focus Settings", "포커스 설정", "フォーカス設定" },
            new[] { "Automatically fixes focus blur caused by excessive render queues on outfit materials during build. Body, transparent, and cutout materials are safely excluded.", "의상 머티리얼의 과도한 렌더 큐로 발생하는 포커스 블러 문제를 빌드할 때 자동 보정합니다. Body와 투명·컷아웃 계열은 안전하게 제외됩니다.", "衣装マテリアルの高すぎるレンダーキューによるフォーカスブラーをビルド時に自動補正します。Body、透明、カットアウト系は安全のため除外します。" },
            new[] { "Not Applied", "미적용", "未適用" },
            new[] { "Applied", "적용됨", "適用済み" },
            new[] { "Apply Focus", "포커스 적용", "フォーカスを適用" },
            new[] { "Focus Applied ✓", "포커스 적용 완료 ✓", "フォーカス適用済み ✓" },
            new[] { "Advanced Settings", "고급 설정", "詳細設定" },
            new[] { "Force correction (all materials above Queue 2400, including transparent materials)", "강제 보정 (투명 계열을 포함한 Queue 2400 초과 머티리얼 전체)", "強制補正（透明系を含むQueue 2400超過の全マテリアル）" },
            new[] { "Remove Focus", "포커스 제거", "フォーカスを削除" },
            new[] { "Focus is active. It will be applied automatically during play mode and avatar builds.", "포커스가 활성화되어 있습니다. 플레이 모드와 아바타 빌드 시 자동 적용됩니다.", "フォーカスは有効です。プレイモードとアバタービルド時に自動適用されます。" },
            new[] { "Focus is not applied to this avatar yet.", "이 아바타에는 아직 포커스가 적용되지 않았습니다.", "このアバターにはまだフォーカスが適用されていません。" },
            new[] { "Extra Modifier's Focus is active. No additional setup is required; it runs automatically when the avatar is built.", "Extra Modifier의 포커스가 활성화되어 있습니다. 별도 작업 없이 아바타 빌드 시 자동 적용됩니다.", "Extra Modifierのフォーカスは有効です。追加設定なしでアバタービルド時に自動適用されます。" },
            new[] { "Force Correction", "강제 보정", "強制補正" },
            new[] { "Focus", "포커스", "フォーカス" },
            new[] { "Focus is temporarily sealed and does not run during play mode or avatar builds.", "포커스 기능은 임시 봉인되어 플레이 모드와 아바타 빌드에서 동작하지 않습니다.", "フォーカス機能は一時的に封印され、プレイモードとアバタービルドでは動作しません。" },
        };

        private Language language;
        private VRCAvatarDescriptor avatar;
        private bool advanced;
        private Vector2 scroll;
        private Texture2D tabIcon;

        private int L => (int)language;
        private string T(int index) => UiText[index][L];

        [MenuItem("DiNe/EX/Extra Modifier", false, 103)]
        private static void Open()
        {
            var window = GetWindow<DiNeExtraModifierWindow>();
            window.minSize = new Vector2(400f, 480f);
            window.position = new Rect(window.position.x, window.position.y, 440f, 620f);
            window.Show();
            window.Focus();
        }

        private static void ApplyFromHierarchy()
        {
            var selectedAvatar = FindAvatar(Selection.activeGameObject);
            if (selectedAvatar != null)
                EnableFocus(selectedAvatar);
        }

        private static bool ValidateApplyFromHierarchy()
        {
            return FindAvatar(Selection.activeGameObject) != null;
        }

        private void OnEnable()
        {
            // Migrate the window's former preference only when no shared choice exists.
            if (!EditorPrefs.HasKey(LanguagePrefKey) && EditorPrefs.HasKey("DiNeExtraModifier_Language"))
                EditorPrefs.SetInt(LanguagePrefKey, Mathf.Clamp(EditorPrefs.GetInt("DiNeExtraModifier_Language"), 0, 2));
            tabIcon = DiNePackageAssets.LoadAsset<Texture2D>("Assets/DiNe_Icon.png");
            titleContent = new GUIContent("Modifier", tabIcon);
            language = (Language)CurrentLanguage;
            if (!EditorPrefs.HasKey(LanguagePrefKey)) EditorPrefs.SetInt(LanguagePrefKey, (int)language);
            TryUseSelection();
            Selection.selectionChanged += OnSelectionChanged;
            Undo.undoRedoPerformed += OnTransplantUndoRedo;
        }

        private void OnDisable()
        {
            guidedTutorial?.Suspend();
            CancelQueuedTransplant();
            Selection.selectionChanged -= OnSelectionChanged;
            Undo.undoRedoPerformed -= OnTransplantUndoRedo;
        }

        private void OnSelectionChanged()
        {
            TryUseSelection();
            Repaint();
        }

        private void TryUseSelection()
        {
            var selectedAvatar = FindAvatar(Selection.activeGameObject);
            if (selectedAvatar != null)
            {
                avatar = selectedAvatar;
            }
        }

        private void DrawToolGUI()
        {
            language = (Language)CurrentLanguage;

            DrawHeader();
            GUILayout.Space(5f);
            DrawLanguageToolbar();
            GUILayout.Space(15f);
            ConfigureTutorial();
            guidedTutorial.DrawControls();
            GUILayout.Space(DiNeEditorUI.CardSpacing);

            guidedTutorial.BeginScrollScope();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            DrawTransplantTab();
            EditorGUILayout.EndScrollView();
            guidedTutorial.EndScrollScope(GUILayoutUtility.GetLastRect());
        }

        private void DrawHeader()
        {
            DiNeEditorUI.DrawHeader("Extra Modifier", T(0));
        }

        private void DrawLanguageToolbar()
        {
            var next = DiNeEditorUI.DrawLanguageToolbar((int)language);
            if (next == (int)language)
                return;

            language = (Language)next;
            EditorPrefs.SetInt(LanguagePrefKey, next);
            Repaint();
        }

        private void DrawAvatarSection()
        {
            SectionLabel(T(1));
            GUILayout.Space(4f);

            EditorGUILayout.BeginVertical(DiNeEditorUI.CardStyle);
            avatar = (VRCAvatarDescriptor)EditorGUILayout.ObjectField(T(2), avatar, typeof(VRCAvatarDescriptor), true);
            if (avatar == null)
                EditorGUILayout.HelpBox(T(3), MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        private void DrawFocusSection()
        {
            SectionLabel(T(4));
            GUILayout.Space(4f);

            EditorGUILayout.BeginVertical(DiNeEditorUI.CardStyle);
            GUILayout.Label(T(17), new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 16,
                normal = { textColor = AccentColor }
            });
            GUILayout.Label(T(5), EditorStyles.wordWrappedLabel);
            HLine();

            var focus = avatar != null ? DiNeFocusProcessor.FindSettings(avatar) : null;
            DrawStatus(focus != null);
            GUILayout.Space(6f);

            using (new EditorGUI.DisabledScope(avatar == null || focus != null))
            {
                var previousColor = GUI.backgroundColor;
                GUI.backgroundColor = AccentColor;
                if (DiNeEditorUI.Button(focus == null ? T(8) : T(9)))
                    focus = EnableFocus(avatar);
                GUI.backgroundColor = previousColor;
            }

            if (focus != null)
                DrawAdvancedSettings(focus);

            EditorGUILayout.EndVertical();
        }

        private void DrawStatus(bool enabled)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(enabled ? T(13) : T(14), EditorStyles.wordWrappedMiniLabel);
            GUILayout.FlexibleSpace();
            GUILayout.Label(enabled ? T(7) : T(6), new GUIStyle(EditorStyles.miniLabel)
            {
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleRight,
                normal = { textColor = enabled ? AccentColor : new Color(0.75f, 0.55f, 0.4f) }
            }, GUILayout.Width(70f));
            EditorGUILayout.EndHorizontal();
        }

        private void DrawAdvancedSettings(DiNeFocus focus)
        {
            GUILayout.Space(5f);
            advanced = EditorGUILayout.Foldout(advanced, T(10), true);
            if (!advanced)
                return;

            EditorGUI.indentLevel++;
            EditorGUI.BeginChangeCheck();
            var forceAll = EditorGUILayout.ToggleLeft(T(11), focus.ForceAll);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(focus, "Change Focus mode");
                focus.SetForceAll(forceAll);
                EditorUtility.SetDirty(focus);
            }
            EditorGUI.indentLevel--;

            GUILayout.Space(5f);
            var previousColor = GUI.backgroundColor;
            GUI.backgroundColor = DangerColor;
            if (GUILayout.Button(T(12), GUILayout.Height(DiNeEditorUI.CompactButtonHeight)))
            {
                Undo.DestroyObjectImmediate(focus);
                GUIUtility.ExitGUI();
            }
            GUI.backgroundColor = previousColor;
        }

        private static void SectionLabel(string text)
        {
            GUILayout.Label(text, EditorStyles.boldLabel);
        }

        private static void HLine()
        {
            GUILayout.Space(5f);
            var rect = EditorGUILayout.GetControlRect(false, 1f);
            EditorGUI.DrawRect(rect, new Color(0.5f, 0.5f, 0.5f, 0.5f));
            GUILayout.Space(5f);
        }

        private static DiNeFocus EnableFocus(VRCAvatarDescriptor targetAvatar)
        {
            if (targetAvatar == null)
                return null;

            var existing = DiNeFocusProcessor.FindSettings(targetAvatar);
            if (existing != null)
                return existing;

            var component = Undo.AddComponent<DiNeFocus>(targetAvatar.gameObject);
            EditorUtility.SetDirty(targetAvatar.gameObject);
            Selection.activeGameObject = targetAvatar.gameObject;
            Debug.Log($"[DiNe Extra Modifier] Applied Focus to '{targetAvatar.name}'.", component);
            return component;
        }

        private static VRCAvatarDescriptor FindAvatar(GameObject selected)
        {
            return selected != null ? selected.GetComponentInParent<VRCAvatarDescriptor>(true) : null;
        }

        internal static int CurrentLanguage => Mathf.Clamp(EditorPrefs.GetInt(LanguagePrefKey, (int)Language.Korean), 0, 2);
        internal static string InspectorInfo => UiText[18][CurrentLanguage];
    }

    [CustomEditor(typeof(DiNeFocus))]
    internal sealed partial class DiNeFocusEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            ConfigureTutorial();
            guidedTutorial.BeginFrame();
            try
            {
                int language = DiNeExtraModifierWindow.CurrentLanguage;
                DiNeEditorUI.DrawHeader("Focus", language == 1
                    ? "기존 Focus 컴포넌트의 현재 상태를 확인합니다."
                    : language == 2 ? "従来のFocusコンポーネントの現在の状態を確認します。"
                    : "Review the current status of the legacy Focus component.");
                GUILayout.Space(5f);
                DiNeEditorUI.DrawLanguageToolbar(language);
                GUILayout.Space(15f);
                guidedTutorial.DrawControls();
                EditorGUILayout.HelpBox(DiNeExtraModifierWindow.InspectorInfo, MessageType.Warning);
                var infoRect = GUILayoutUtility.GetLastRect();
                guidedTutorial.Draw("Info", infoRect);
                guidedTutorial.Draw("Build", infoRect);
                guidedTutorial.Draw("Removal", infoRect);
                guidedTutorial.Validate();
            }
            finally { guidedTutorial.EndFrame(); }
        }
    }
}
