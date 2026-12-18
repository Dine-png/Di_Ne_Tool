using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// DiNeImportGuard 가 위험 파일을 격리했을 때 뜨는 경고 창.
/// 격리 기록(Library/DiNeQuarantine)을 보여 주고, 확인·폴더 열기·신뢰 후 복원을 고르게 한다.
/// </summary>
internal class DiNeSecurityAlertWindow : EditorWindow
{
    private static readonly Color ColFail = new Color(0.90f, 0.40f, 0.40f);
    private static readonly Color ColWarn = new Color(0.95f, 0.75f, 0.30f);
    private static readonly Color ColSub  = new Color(0.60f, 0.60f, 0.60f);

    private Vector2 scroll;

    private static int Lang => Mathf.Clamp(EditorPrefs.GetInt("DiNeLang", 0), 0, 2);
    private static string T(string en, string ko, string ja) => new[] { en, ko, ja }[Lang];

    [MenuItem("DiNe/EX/Security Quarantine", false, 101)]
    public static void Open()
    {
        var w = GetWindow<DiNeSecurityAlertWindow>();
        w.titleContent = new GUIContent("Security Alert", DiNePackageAssets.LoadAsset<Texture2D>("Assets/DiNe_Icon.png"));
        w.minSize = new Vector2(460f, 520f);
        w.Show();
        w.Focus();
    }

    private void OnGUI()
    {
        var entries = DiNeImportGuard.LoadEntries();
        int unreviewed = entries.Count(e => !e.Reviewed);

        DiNeEditorUI.DrawHeader("Security Alert", T(
            "Dangerous files found in imported assets are moved out of the project before their code loads.",
            "임포트된 에셋에서 찾은 위험 파일을 코드가 로드되기 전에 프로젝트 밖으로 격리합니다.",
            "インポートされたアセットで見つかった危険なファイルを、コードが読み込まれる前にプロジェクト外へ隔離します。"));
        GUILayout.Space(5f);
        DiNeEditorUI.DrawLanguageToolbar(Lang);
        GUILayout.Space(15f);

        // ── 격리 실패 (리로드 잠금 유지 중) ──
        if (DiNeImportGuard.FailedCount > 0)
        {
            EditorGUILayout.HelpBox(string.Format(T(
                "{0} dangerous file(s) could not be moved. Script reloading stays locked until they are quarantined.",
                "위험 파일 {0}개를 옮기지 못했습니다. 격리될 때까지 스크립트 리로드를 잠가 둡니다.",
                "危険なファイル {0} 個を移動できませんでした。隔離されるまでスクリプトのリロードをロックします。"),
                DiNeImportGuard.FailedCount), MessageType.Error);
            if (GUILayout.Button(T("Retry Quarantine", "격리 다시 시도", "隔離を再試行"), GUILayout.Height(DiNeEditorUI.CompactButtonHeight)))
                EditorApplication.delayCall += DiNeImportGuard.QuarantinePending;
            GUILayout.Space(DiNeEditorUI.CardSpacing);
        }

        // ── 격리 목록 ──
        EditorGUILayout.BeginVertical(DiNeEditorUI.CardStyle);
        EditorGUILayout.LabelField(unreviewed > 0
            ? string.Format(T("⛔ {0} dangerous file(s) quarantined", "⛔ 위험 파일 {0}개를 격리했습니다", "⛔ 危険なファイル {0} 個を隔離しました"), unreviewed)
            : T("🛡 Quarantined Files", "🛡 격리된 파일", "🛡 隔離されたファイル"),
            new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = unreviewed > 0 ? ColFail : EditorStyles.boldLabel.normal.textColor } });
        GUILayout.Space(3);
        EditorGUILayout.LabelField(T(
            "These files were imported without Package Patcher (for example by opening a unitypackage directly). Unity reloaded scripts only after they were removed, so their code was not loaded into the editor.",
            "패키지 패쳐를 거치지 않고(예: unitypackage를 직접 열어서) 들어온 파일입니다. 이 파일들을 뺀 뒤에 스크립트를 다시 불러왔으므로 해당 코드는 에디터에 로드되지 않았습니다.",
            "Package Patcherを通さずに（unitypackageを直接開くなど）入ったファイルです。これらを取り除いてからスクリプトを再読み込みしたため、そのコードはエディターに読み込まれていません。"),
            EditorStyles.wordWrappedMiniLabel);
        GUILayout.Space(4);

        if (entries.Count == 0)
        {
            GUILayout.Space(10f);
            EditorGUILayout.LabelField(T("No quarantined files.", "격리된 파일이 없습니다.", "隔離されたファイルはありません。"), EditorStyles.centeredGreyMiniLabel);
            GUILayout.Space(10f);
        }
        else
        {
            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            DiNeImportGuard.Entry toRestore = null;
            foreach (var e in entries.OrderBy(x => x.Reviewed).ThenByDescending(x => x.Time))
            {
                var prevBg = GUI.backgroundColor;
                GUI.backgroundColor = e.Reviewed ? new Color(0.20f, 0.20f, 0.20f) : new Color(0.32f, 0.18f, 0.18f);
                EditorGUILayout.BeginVertical("box");
                GUI.backgroundColor = prevBg;

                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent(Path.GetFileName(e.OriginalPath), e.OriginalPath),
                    new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = e.Reviewed ? ColSub : ColFail }, clipping = TextClipping.Clip },
                    GUILayout.ExpandWidth(true));
                GUILayout.Label(e.Time, EditorStyles.miniLabel, GUILayout.Width(118));
                if (GUILayout.Button(new GUIContent(T("Restore", "복원", "復元"),
                        T("Trust this file and move it back to its original path.", "이 파일을 신뢰하고 원래 경로로 되돌립니다.", "このファイルを信頼して元のパスへ戻します。")),
                        EditorStyles.miniButton, GUILayout.Width(52)))
                    toRestore = e;
                EditorGUILayout.EndHorizontal();

                GUILayout.Label(e.OriginalPath, new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = ColSub }, clipping = TextClipping.Clip });
                foreach (var f in e.Findings.OrderByDescending(x => x.Level))
                    GUILayout.Label($"  • {DiNePackageScanner.Describe(f, Lang)}",
                        new GUIStyle(EditorStyles.miniLabel) { wordWrap = true,
                            normal = { textColor = f.Level >= DiNePackageScanner.LevelDanger ? ColFail : f.Level >= DiNePackageScanner.LevelWarning ? ColWarn : ColSub } });
                EditorGUILayout.EndVertical();
                GUILayout.Space(2);
            }
            EditorGUILayout.EndScrollView();

            if (toRestore != null) ConfirmRestore(toRestore);
        }
        EditorGUILayout.EndVertical();

        GUILayout.Space(DiNeEditorUI.CardSpacing);
        EditorGUILayout.LabelField(T(
            "Restore only if you are sure the file is safe, e.g. it came from the official store and the author confirms it. Otherwise contact the seller or download the package again.",
            "공식 판매처에서 받았고 제작자가 정상 파일이라고 확인해 주는 등 안전하다고 확신할 때만 복원하세요. 그렇지 않으면 판매처에 문의하거나 패키지를 다시 받으세요.",
            "公式の販売元から入手し、制作者が正常なファイルだと確認しているなど、安全だと確信できる場合のみ復元してください。そうでなければ販売元に問い合わせるか、パッケージを再ダウンロードしてください。"),
            EditorStyles.wordWrappedMiniLabel);
        GUILayout.Space(5);

        EditorGUILayout.BeginHorizontal();
        if (GUILayout.Button(T("📁 Open Quarantine Folder", "📁 격리 폴더 열기", "📁 隔離フォルダーを開く"), GUILayout.Height(DiNeEditorUI.ButtonHeight)))
        {
            Directory.CreateDirectory(DiNeImportGuard.QuarantineRoot);
            EditorUtility.RevealInFinder(DiNeImportGuard.QuarantineRoot);
        }
        var prev = GUI.backgroundColor;
        GUI.backgroundColor = DiNeEditorUI.Mint;
        if (GUILayout.Button(T("OK (Keep Quarantined)", "확인 (격리 유지)", "確認 (隔離を維持)"), GUILayout.Height(DiNeEditorUI.ButtonHeight)))
        {
            DiNeImportGuard.MarkAllReviewed();
            Close();
        }
        GUI.backgroundColor = prev;
        EditorGUILayout.EndHorizontal();
        GUILayout.Space(4);
    }

    private void ConfirmRestore(DiNeImportGuard.Entry e)
    {
        bool ok = EditorUtility.DisplayDialog(
            T("Restore Dangerous File?", "위험 파일을 복원할까요?", "危険なファイルを復元しますか？"),
            string.Format(T(
                "{0}\n\nThis file matched malware patterns. After restoring, Unity will compile and run it, and this exact file will not be blocked again.",
                "{0}\n\n이 파일은 악성 코드 패턴과 일치했습니다. 복원하면 Unity가 컴파일해서 실행하며, 같은 내용의 파일은 다시 막지 않습니다.",
                "{0}\n\nこのファイルはマルウェアのパターンに一致しました。復元するとUnityがコンパイルして実行し、同じ内容のファイルは今後ブロックされません。"), e.OriginalPath),
            T("Restore", "복원", "復元"), T("Cancel", "취소", "キャンセル"));
        if (!ok) return;

        if (DiNeImportGuard.Restore(e, out string error)) AssetDatabase.Refresh();
        else EditorUtility.DisplayDialog("Security Alert", error == "exists"
            ? T("A file already exists at the original path.", "원래 경로에 이미 파일이 있습니다.", "元のパスに既にファイルがあります。")
            : error == "missing"
                ? T("The quarantined file no longer exists.", "격리된 파일이 더 이상 없습니다.", "隔離されたファイルが見つかりません。")
                : error, "OK");
        GUIUtility.ExitGUI();
    }

}
