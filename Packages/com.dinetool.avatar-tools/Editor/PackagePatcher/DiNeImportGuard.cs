using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

/// <summary>
/// Package Patcher 를 거치지 않은 일반 임포트(unitypackage 더블클릭·드래그, 폴더 복사 등)도 감시한다.
/// 새 스크립트·DLL 은 컴파일 뒤 도메인 리로드 때 처음 실행되므로, 위험 파일이 보이면 리로드를 잠그고
/// Assets 밖(Library/DiNeQuarantine)으로 격리해 깨끗한 상태로 다시 컴파일한 다음에만 잠금을 푼다.
/// </summary>
[InitializeOnLoad]
internal class DiNeImportGuard : AssetPostprocessor
{
    [Serializable]
    public class Entry
    {
        public string OriginalPath;
        public string QuarantinePath;
        public string Hash;
        public string Time;
        public bool   Reviewed;
        public List<DiNePackageScanner.Finding> Findings = new List<DiNePackageScanner.Finding>();
    }

    [Serializable]
    private class Manifest { public List<Entry> Entries = new List<Entry>(); }

    public  const string QuarantineRoot = "Library/DiNeQuarantine";
    private const string ManifestPath   = QuarantineRoot + "/manifest.json";
    private const string TrustedPath    = "UserSettings/DiNeSecurityTrusted.txt";

    private static readonly List<KeyValuePair<string, DiNePackageScanner.Result>> s_pending =
        new List<KeyValuePair<string, DiNePackageScanner.Result>>();
    private static bool   s_locked;
    private static bool   s_awaitStart, s_awaitFinish;
    private static double s_unlockFallbackAt;

    /// <summary>격리에 실패해 아직 Assets 안에 남아 있는 위험 파일 수 (리로드 잠금 유지 중).</summary>
    public static int FailedCount => s_pending.Count;

    static DiNeImportGuard()
    {
        // 확인하지 않은 격리 기록이 있으면 리로드·재시작 뒤에도 경고 창을 다시 띄운다.
        EditorApplication.delayCall += () =>
        {
            if (LoadEntries().Any(e => !e.Reviewed)) DiNeSecurityAlertWindow.Open();
        };
    }

    static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
    {
        HashSet<string> trusted = null;
        foreach (var path in imported)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || AssetDatabase.IsValidFolder(path)) continue;

            var res = DiNePackageScanner.ScanFile(path, path);
            if (res.Level < DiNePackageScanner.LevelDanger) continue;

            if (trusted == null) trusted = LoadTrusted();
            string hash = res.Findings.Select(f => f.Hash).FirstOrDefault(h => !string.IsNullOrEmpty(h));
            if (hash != null && trusted.Contains(hash)) continue;
            if (s_pending.Any(p => p.Key == path)) continue;

            s_pending.Add(new KeyValuePair<string, DiNePackageScanner.Result>(path, res));
        }
        if (s_pending.Count == 0) return;

        // 컴파일이 끝나도 새 코드가 로드되지 않도록 격리가 끝날 때까지 리로드를 막는다.
        if (!s_locked) { EditorApplication.LockReloadAssemblies(); s_locked = true; }
        EditorApplication.delayCall -= QuarantinePending;
        EditorApplication.delayCall += QuarantinePending;
    }

    public static void QuarantinePending()
    {
        var items = s_pending.ToList();
        s_pending.Clear();
        if (items.Count == 0) return;

        var manifest = LoadManifest();
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        foreach (var pair in items)
        {
            string src = pair.Key;
            try
            {
                if (!File.Exists(src)) continue;
                string dst = $"{QuarantineRoot}/{stamp}/{src}";
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(src, dst);
                if (File.Exists(src + ".meta"))
                {
                    if (File.Exists(dst + ".meta")) File.Delete(dst + ".meta");
                    File.Move(src + ".meta", dst + ".meta");
                }

                manifest.Entries.Add(new Entry
                {
                    OriginalPath   = src,
                    QuarantinePath = dst,
                    Hash           = pair.Value.Findings.Select(f => f.Hash).FirstOrDefault(h => !string.IsNullOrEmpty(h)),
                    Time           = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    Findings       = pair.Value.Findings,
                });
                Debug.LogError($"[DiNe] Security: {src} → {dst}\n" +
                    string.Join("\n", pair.Value.Findings.Select(f => DiNePackageScanner.Describe(f, 1))));
            }
            catch (Exception e)
            {
                // 옮기지 못한 파일이 남아 있으면 리로드 잠금을 풀지 않는다.
                s_pending.Add(pair);
                Debug.LogError($"[DiNe] Security: quarantine failed {src}\n{e.Message}");
            }
        }

        SaveManifest(manifest);
        AssetDatabase.Refresh();
        DiNeSecurityAlertWindow.Open();
        if (s_pending.Count == 0) WaitCleanCompileThenUnlock();
    }

    /// <summary>
    /// 위험 파일을 빼고 다시 컴파일한 결과가 나온 뒤에만 리로드 잠금을 푼다.
    /// 바로 풀면 이미 컴파일된(위험 코드가 든) 어셈블리가 먼저 로드될 수 있다.
    /// </summary>
    private static void WaitCleanCompileThenUnlock()
    {
        if (!s_locked) return;
        s_awaitStart  = true;
        s_awaitFinish = false;
        s_unlockFallbackAt = EditorApplication.timeSinceStartup + 5.0;
        CompilationPipeline.compilationStarted  -= OnCompileStarted;
        CompilationPipeline.compilationStarted  += OnCompileStarted;
        CompilationPipeline.compilationFinished -= OnCompileFinished;
        CompilationPipeline.compilationFinished += OnCompileFinished;
        EditorApplication.update -= UnlockFallback;
        EditorApplication.update += UnlockFallback;
        CompilationPipeline.RequestScriptCompilation();
    }

    private static void OnCompileStarted(object _)
    {
        if (!s_awaitStart) return;
        s_awaitStart  = false;
        s_awaitFinish = true;
    }

    private static void OnCompileFinished(object _)
    {
        if (s_awaitFinish) Unlock();
    }

    // 다시 컴파일할 것이 없으면(.exe 만 격리한 경우 등) 컴파일 이벤트가 오지 않는다.
    private static void UnlockFallback()
    {
        if (s_awaitFinish || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.timeSinceStartup < s_unlockFallbackAt) return;
        Unlock();
    }

    private static void Unlock()
    {
        s_awaitStart = s_awaitFinish = false;
        CompilationPipeline.compilationStarted  -= OnCompileStarted;
        CompilationPipeline.compilationFinished -= OnCompileFinished;
        EditorApplication.update -= UnlockFallback;
        if (!s_locked) return;
        s_locked = false;
        EditorApplication.UnlockReloadAssemblies();
    }

    // ── 격리 기록 ──

    public static List<Entry> LoadEntries() => LoadManifest().Entries;

    private static Manifest LoadManifest()
    {
        try
        {
            if (File.Exists(ManifestPath))
                return JsonUtility.FromJson<Manifest>(File.ReadAllText(ManifestPath)) ?? new Manifest();
        }
        catch (Exception e) { Debug.LogWarning($"[DiNe] Security: manifest read failed\n{e.Message}"); }
        return new Manifest();
    }

    private static void SaveManifest(Manifest m)
    {
        Directory.CreateDirectory(QuarantineRoot);
        File.WriteAllText(ManifestPath, JsonUtility.ToJson(m, true));
    }

    public static void MarkAllReviewed()
    {
        var m = LoadManifest();
        foreach (var e in m.Entries) e.Reviewed = true;
        SaveManifest(m);
    }

    /// <summary>격리한 파일을 원래 자리로 되돌리고 같은 내용은 다시 막지 않도록 신뢰 목록에 넣는다.</summary>
    public static bool Restore(Entry entry, out string error)
    {
        error = null;
        try
        {
            if (File.Exists(entry.OriginalPath)) { error = "exists"; return false; }
            if (!File.Exists(entry.QuarantinePath)) { error = "missing"; return false; }

            Trust(new[] { entry.Hash });
            Directory.CreateDirectory(Path.GetDirectoryName(entry.OriginalPath));
            File.Move(entry.QuarantinePath, entry.OriginalPath);
            if (File.Exists(entry.QuarantinePath + ".meta") && !File.Exists(entry.OriginalPath + ".meta"))
                File.Move(entry.QuarantinePath + ".meta", entry.OriginalPath + ".meta");

            var m = LoadManifest();
            m.Entries.RemoveAll(e => e.QuarantinePath == entry.QuarantinePath);
            SaveManifest(m);
            Debug.LogWarning($"[DiNe] Security: restored {entry.OriginalPath}");
            return true;
        }
        catch (Exception e) { error = e.Message; return false; }
    }

    // ── 신뢰 목록 (프로젝트별, UserSettings) ──

    private static HashSet<string> LoadTrusted()
    {
        try
        {
            if (File.Exists(TrustedPath))
                return new HashSet<string>(File.ReadAllLines(TrustedPath).Select(l => l.Trim()).Where(l => l.Length > 0),
                                           StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception) { }
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>사용자가 위험을 알고 허용한 파일 내용(SHA1)을 다시 격리하지 않도록 기록한다.</summary>
    public static void Trust(IEnumerable<string> hashes)
    {
        var set = LoadTrusted();
        bool changed = false;
        foreach (var h in hashes) if (!string.IsNullOrEmpty(h) && set.Add(h)) changed = true;
        if (!changed) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TrustedPath));
            File.WriteAllLines(TrustedPath, set);
        }
        catch (Exception e) { Debug.LogWarning($"[DiNe] Security: trust list write failed\n{e.Message}"); }
    }
}
