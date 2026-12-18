using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

/// <summary>
/// unitypackage 를 Unity 에 넣기 전에 tar 를 메모리에서만 풀어 위험한 코드 패턴을 찾는다.
/// Editor 스크립트·DLL 은 임포트 후 컴파일되는 순간([InitializeOnLoad] 등) 바로 실행되므로
/// 반드시 ImportPackage 이전에 검사해야 한다. 패턴 기반이라 모든 악성 코드를 잡지는 못한다.
/// </summary>
public static class DiNePackageScanner
{
    public const int LevelInfo = 1, LevelWarning = 2, LevelDanger = 3;

    [Serializable]
    public class Finding
    {
        public int    Level;
        public int    Rule;
        public string Path;
        public string Match;
        public string Hash; // 위험 판정된 파일 내용의 SHA1 (신뢰 목록용, 알 수 없으면 비어 있음)
    }

    public class Result
    {
        public int Level;
        public List<Finding> Findings = new List<Finding>();
    }

    // ── 규칙 ID ──
    private const int R_SHELL = 0, R_WEBHOOK = 1, R_CREDENTIAL = 2, R_INJECT = 3, R_PERSIST = 4, R_DEFENDER = 5,
                      R_EXEC = 6, R_LOADER = 7, R_NETWORK = 8, R_REGISTRY = 9, R_BASE64 = 10, R_NATIVE = 11,
                      R_COMBO_LOAD = 12, R_COMBO_EXEC = 13, R_COMBO_AUTORUN = 14, R_COMBO_AUTONET = 15,
                      R_EXECUTABLE = 16, R_SCRIPT_HOST = 17, R_DISGUISED = 18, R_OUTSIDE = 19, R_SETTINGS = 20,
                      R_DLL = 21, R_NATIVE_PLUGIN = 22, R_RSP = 23, R_PARSE = 24, R_UNITYWEB = 25;

    // [rule] = { English, 한국어, 日本語 }
    private static readonly string[][] RuleText =
    {
        /* 0  */ new[] { "Contains Windows command-line tool names", "Windows 명령어 실행 문자열 포함", "Windowsコマンド実行の文字列を含む" },
        /* 1  */ new[] { "Contains a webhook address that can send data out", "외부로 정보를 보내는 웹훅 주소 포함", "外部へ情報を送るWebhookアドレスを含む" },
        /* 2  */ new[] { "Accesses browser, Discord or crypto-wallet data", "브라우저·디스코드·암호화폐 지갑 정보에 접근", "ブラウザ・Discord・暗号資産ウォレットの情報にアクセス" },
        /* 3  */ new[] { "Injects and runs code in memory", "메모리에 코드를 주입해 실행", "メモリにコードを注入して実行" },
        /* 4  */ new[] { "Registers itself to run at Windows startup", "Windows 시작 시 자동 실행되도록 등록", "Windows起動時に自動実行されるよう登録" },
        /* 5  */ new[] { "Tries to change antivirus (Defender) settings", "백신(Defender) 설정 변경 시도", "ウイルス対策(Defender)の設定変更を試みる" },
        /* 6  */ new[] { "Launches external programs", "외부 프로그램 실행", "外部プログラムを実行" },
        /* 7  */ new[] { "Loads code dynamically (Assembly.Load)", "코드를 동적으로 불러옴 (Assembly.Load)", "コードを動的に読み込む (Assembly.Load)" },
        /* 8  */ new[] { "Downloads files or communicates over the internet", "인터넷에서 파일 다운로드·통신", "インターネットからダウンロード・通信" },
        /* 9  */ new[] { "Accesses the Windows registry", "Windows 레지스트리 접근", "Windowsレジストリにアクセス" },
        /* 10 */ new[] { "Contains a long Base64 string (possible hidden data)", "긴 Base64 문자열 포함 (숨겨진 데이터 가능성)", "長いBase64文字列を含む (隠しデータの可能性)" },
        /* 11 */ new[] { "Calls native Windows APIs (DllImport)", "Windows API 직접 호출 (DllImport)", "Windows APIを直接呼び出す (DllImport)" },
        /* 12 */ new[] { "Loads hidden or downloaded data as code", "숨기거나 내려받은 데이터를 코드로 불러와 실행", "隠した・ダウンロードしたデータをコードとして読み込む" },
        /* 13 */ new[] { "Runs a program using downloaded or hidden data", "내려받거나 숨긴 데이터로 외부 프로그램 실행", "ダウンロード・隠しデータで外部プログラムを実行" },
        /* 14 */ new[] { "Runs programs or loads code automatically when Unity opens", "Unity를 열기만 해도 외부 프로그램·코드를 자동 실행", "Unityを開くだけで外部プログラム・コードを自動実行" },
        /* 15 */ new[] { "Connects to the internet automatically when Unity opens (e.g. update check)", "Unity를 열면 자동으로 인터넷 접속 (업데이트 확인 등)", "Unityを開くと自動でインターネット接続 (更新確認など)" },
        /* 16 */ new[] { "Contains an executable file", "실행 파일 포함", "実行ファイルを含む" },
        /* 17 */ new[] { "Contains a Windows script file", "Windows 스크립트 파일 포함", "Windowsスクリプトファイルを含む" },
        /* 18 */ new[] { "Executable disguised with another file extension", "다른 확장자로 위장한 실행 파일", "別の拡張子に偽装した実行ファイル" },
        /* 19 */ new[] { "Writes files outside the project folder", "프로젝트 폴더 밖으로 파일을 씀", "プロジェクトフォルダー外へファイルを書き込む" },
        /* 20 */ new[] { "Overwrites project settings", "프로젝트 설정 덮어쓰기", "プロジェクト設定を上書き" },
        /* 21 */ new[] { "Contains a compiled DLL (contents cannot be fully inspected)", "컴파일된 DLL 포함 (내부를 완전히 확인할 수 없음)", "コンパイル済みDLLを含む (中身を完全には確認できない)" },
        /* 22 */ new[] { "Contains a native plugin", "네이티브 플러그인 포함", "ネイティブプラグインを含む" },
        /* 23 */ new[] { "Contains a compiler options file", "컴파일러 옵션 파일 포함", "コンパイラーオプションファイルを含む" },
        /* 24 */ new[] { "The package could not be read completely", "패키지를 끝까지 읽지 못함", "パッケージを最後まで読めない" },
        /* 25 */ new[] { "Connects to the internet (UnityWebRequest)", "인터넷 접속 (UnityWebRequest)", "インターネット接続 (UnityWebRequest)" },
    };

    public static string Describe(Finding f, int lang)
    {
        if (f == null || f.Rule < 0 || f.Rule >= RuleText.Length) return "";
        string text = RuleText[f.Rule][Math.Max(0, Math.Min(2, lang))];
        return string.IsNullOrEmpty(f.Match) || text.Contains(f.Match) ? text : $"{text} ({f.Match})";
    }

    // ── 내용 규칙 ──
    private const int F_EXEC = 1, F_NETWORK = 2;

    // 대상: S = .cs 소스, B = DLL 에서 꺼낸 문자열
    private const int T_SOURCE = 1, T_BINARY = 2, T_BOTH = 3;

    private class ContentRule
    {
        public int Id, Level, BinaryLevel, Flag, Target;
        public Regex Re;
        public ContentRule(int id, int level, int binaryLevel, int flag, int target, string pattern, bool ignoreCase = false)
        {
            Id = id; Level = level; BinaryLevel = binaryLevel; Flag = flag; Target = target;
            var opt = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
            Re = new Regex(pattern, opt, TimeSpan.FromSeconds(2));
        }
    }

    // 정상 툴(VRChat SDK, Poiyomi, VRCFury, Harmony 등)에서도 쓰이는 API 는 '주의' 로만 두고,
    // 정상 아바타 패키지에 있을 이유가 없는 지표·조합만 '위험' 으로 판정한다.
    // DLL 은 한 파일에 클래스가 많아 조합 판정이 무의미하므로 강한 지표만 위험으로 본다.
    private const string HiddenBytes = @"(FromBase64String|DownloadData|GetByteArrayAsync|ReadAllBytes)";
    private static readonly ContentRule[] ContentRules =
    {
        new ContentRule(R_SHELL,      LevelDanger,  LevelDanger,  F_EXEC,    T_BOTH,   @"\b(powershell(\.exe)?|pwsh(\.exe)?|cmd\.exe|mshta|rundll32|regsvr32|certutil|bitsadmin|wscript|cscript|schtasks|vssadmin)\b", true),
        new ContentRule(R_WEBHOOK,    LevelDanger,  LevelDanger,  0,         T_BOTH,   @"discord(app)?\.com/api/webhooks|api\.telegram\.org/bot", true),
        new ContentRule(R_CREDENTIAL, LevelDanger,  LevelDanger,  0,         T_BOTH,   @"Local Storage[\\/]+leveldb|Login Data|wallet\.dat|Exodus[\\/]|MetaMask", true),
        new ContentRule(R_PERSIST,    LevelDanger,  LevelDanger,  0,         T_BOTH,   @"SpecialFolder\.Startup|Start Menu[\\/]+Programs[\\/]+Startup|CurrentVersion[\\/]+Run(Once)?\b", true),
        new ContentRule(R_DEFENDER,   LevelDanger,  LevelDanger,  0,         T_BOTH,   @"Add-MpPreference|Set-MpPreference|DisableRealtimeMonitoring|ExclusionPath", true),
        new ContentRule(R_INJECT,     LevelDanger,  LevelWarning, 0,         T_BOTH,   @"\b(VirtualAlloc(Ex)?|CreateRemoteThread|WriteProcessMemory|NtUnmapViewOfSection)\b"),
        new ContentRule(R_COMBO_LOAD, LevelDanger,  0,            0,         T_SOURCE, HiddenBytes + @"[\s\S]{0,600}?\bAssembly\.Load\w*\s*\(|\bAssembly\.Load\w*\s*\([^;]{0,200}?" + HiddenBytes),
        new ContentRule(R_COMBO_EXEC, LevelDanger,  0,            0,         T_SOURCE, @"(DownloadFile|DownloadData|GetByteArrayAsync|WriteAllBytes|FromBase64String)[\s\S]{0,600}?\bProcess\.Start\b"),
        new ContentRule(R_EXEC,       LevelWarning, LevelWarning, F_EXEC,    T_BOTH,   @"\bProcess\.Start\b|\bProcessStartInfo\b"),
        new ContentRule(R_LOADER,     LevelWarning, 0,            0,         T_SOURCE, @"\bAssembly\.(Load|LoadFrom|LoadFile|UnsafeLoadFrom)\s*\("),
        new ContentRule(R_NETWORK,    LevelWarning, LevelWarning, F_NETWORK, T_BOTH,   @"\b(WebClient|HttpClient|HttpWebRequest|TcpClient|DownloadFile(Async|TaskAsync)?|DownloadData(Async)?|DownloadString(Async)?)\b"),
        new ContentRule(R_UNITYWEB,   LevelInfo,    0,            F_NETWORK, T_SOURCE, @"\bUnityWebRequest\b"),
        new ContentRule(R_REGISTRY,   LevelWarning, LevelWarning, 0,         T_BOTH,   @"\bRegistry(Key)?\.|\bMicrosoft\.Win32\.Registry"),
        new ContentRule(R_BASE64,     LevelWarning, 0,            0,         T_SOURCE, @"[A-Za-z0-9+/]{400,}={0,2}"),
        new ContentRule(R_NATIVE,     LevelInfo,    0,            0,         T_SOURCE, @"\bDllImport\b"),
    };

    private static readonly Regex AutoRunRe = new Regex(@"\b(InitializeOnLoad|InitializeOnLoadMethod|DidReloadScripts)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    private static readonly HashSet<string> ExecutableExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".scr", ".com", ".pif", ".msi", ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".hta", ".lnk", ".jar", ".reg", ".wsf", ".cpl" };
    private static readonly HashSet<string> ScriptHostExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".js", ".jse", ".py", ".sh" };
    private static readonly HashSet<string> NativePluginExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".so", ".dylib", ".bundle" };
    private static readonly HashSet<string> RspFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "csc.rsp", "mcs.rsp", "smcs.rsp", "gmcs.rsp" };

    private const int MaxContentBytes = 16 * 1024 * 1024;
    private const int HeaderBytes     = 64;

    private class AssetData { public byte[] Bytes; public bool Truncated; }

    // ════════════════════════════════════════════════════════════

    public static Result Scan(string packagePath)
    {
        var result      = new Result();
        var assets      = new Dictionary<string, AssetData>(StringComparer.OrdinalIgnoreCase);
        var pathnames   = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using (var fs = File.OpenRead(packagePath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            {
                var hdr = new byte[512];
                var tmp = new byte[64 * 1024];

                while (ReadExact(gz, hdr, 512) == 512)
                {
                    bool allZero = true;
                    for (int i = 0; i < 8; i++) if (hdr[i] != 0) { allZero = false; break; }
                    if (allZero) break;

                    string name = Encoding.UTF8.GetString(hdr, 0, 100).TrimEnd('\0').Replace('\\', '/');
                    string sizeOctal = Encoding.ASCII.GetString(hdr, 124, 12).TrimEnd('\0').Trim();
                    long size = 0;
                    if (!string.IsNullOrEmpty(sizeOctal)) size = Convert.ToInt64(sizeOctal, 8);
                    if (size < 0) throw new InvalidDataException("bad tar size");
                    long padded = (size + 511L) / 512 * 512;

                    while (name.StartsWith("./")) name = name.Substring(2);
                    int slash = name.IndexOf('/');
                    string guid = slash > 0 ? name.Substring(0, slash) : name;
                    string leaf = slash > 0 ? name.Substring(slash + 1) : "";

                    if (leaf == "pathname" && size <= 64 * 1024)
                    {
                        var buf = new byte[size];
                        if (ReadExact(gz, buf, (int)size) != size) throw new EndOfStreamException();
                        Skip(gz, padded - size, tmp);
                        string path = Encoding.UTF8.GetString(buf).Split('\n')[0].Trim('\0', '\r', '\n', ' ');
                        if (assets.TryGetValue(guid, out var data)) { Analyze(path, data, result); assets.Remove(guid); }
                        else pathnames[guid] = path;
                    }
                    else if (leaf == "asset")
                    {
                        var data = new AssetData();
                        if (size <= MaxContentBytes)
                        {
                            data.Bytes = new byte[size];
                            if (ReadExact(gz, data.Bytes, (int)size) != size) throw new EndOfStreamException();
                            Skip(gz, padded - size, tmp);
                        }
                        else
                        {
                            data.Bytes = new byte[HeaderBytes];
                            if (ReadExact(gz, data.Bytes, HeaderBytes) != HeaderBytes) throw new EndOfStreamException();
                            data.Truncated = true;
                            Skip(gz, padded - HeaderBytes, tmp);
                        }
                        if (pathnames.TryGetValue(guid, out var path)) { Analyze(path, data, result); pathnames.Remove(guid); }
                        else assets[guid] = data;
                    }
                    else
                    {
                        Skip(gz, padded, tmp);
                    }
                }
            }

            // asset 없이 pathname 만 있는 항목(폴더 등)도 경로 검사는 한다.
            foreach (var p in pathnames.Values) CheckPath(p, result);
        }
        catch (Exception e)
        {
            Add(result, LevelWarning, R_PARSE, Path.GetFileName(packagePath), e.GetType().Name);
        }
        return result;
    }

    private static void Analyze(string path, AssetData data, Result r)
    {
        CheckPath(path, r);

        string ext  = Path.GetExtension(path);
        string file = Path.GetFileName(path);
        byte[] b    = data.Bytes;
        bool isPe   = b.Length >= 2 && b[0] == 'M' && b[1] == 'Z';

        if (ExecutableExt.Contains(ext))       Add(r, LevelDanger,  R_EXECUTABLE,    path, ext);
        else if (ScriptHostExt.Contains(ext))  Add(r, LevelWarning, R_SCRIPT_HOST,   path, ext);
        else if (NativePluginExt.Contains(ext)) Add(r, LevelWarning, R_NATIVE_PLUGIN, path, ext);
        else if (ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            Add(r, LevelWarning, R_DLL, path, null);
            if (!data.Truncated) ScanContent(BinaryText(b), path, r, true);
        }
        else if (isPe)                          Add(r, LevelDanger,  R_DISGUISED,     path, ext);
        else if (ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) && !data.Truncated)
            ScanContent(Encoding.UTF8.GetString(b), path, r, false);

        if (RspFiles.Contains(file)) Add(r, LevelWarning, R_RSP, path, null);

        if (!data.Truncated)
        {
            string hash = null;
            foreach (var f in r.Findings)
                if (f.Path == path && f.Level >= LevelDanger) f.Hash = hash ?? (hash = HashOf(b));
        }
    }

    /// <summary>
    /// 이미 디스크에 있는 파일 하나를 검사한다 (일반 임포트 감시용).
    /// .cs·.dll 만 내용을 읽고, 나머지는 확장자와 실행 파일 헤더만 본다.
    /// </summary>
    public static Result ScanFile(string assetPath, string fullPath)
    {
        var r = new Result();
        try
        {
            var info = new FileInfo(fullPath);
            if (!info.Exists) return r;
            string ext = Path.GetExtension(assetPath);
            bool content = ext.Equals(".cs", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase);
            var data = new AssetData();
            if (content && info.Length <= MaxContentBytes)
            {
                data.Bytes = File.ReadAllBytes(fullPath);
            }
            else
            {
                using (var fs = File.OpenRead(fullPath))
                {
                    data.Bytes = new byte[Math.Min(HeaderBytes, info.Length)];
                    ReadExact(fs, data.Bytes, data.Bytes.Length);
                }
                data.Truncated = true;
            }
            Analyze(assetPath, data, r);
            if (data.Truncated && r.Level >= LevelDanger)
            {
                string hash = HashOfFile(fullPath);
                foreach (var f in r.Findings) if (f.Level >= LevelDanger) f.Hash = hash;
            }
        }
        catch (Exception) { }
        return r;
    }

    public static string HashOfFile(string fullPath)
    {
        try
        {
            using (var sha = System.Security.Cryptography.SHA1.Create())
            using (var fs = File.OpenRead(fullPath))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }
        catch (Exception) { return null; }
    }

    private static string HashOf(byte[] bytes)
    {
        using (var sha = System.Security.Cryptography.SHA1.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    private static void CheckPath(string path, Result r)
    {
        string p = path.Replace('\\', '/');
        bool traversal = p.StartsWith("/") || (p.Length > 1 && p[1] == ':') || ("/" + p + "/").Contains("/../");
        if (traversal) { Add(r, LevelDanger, R_OUTSIDE, path, null); return; }
        if (!p.StartsWith("Assets/") && p != "Assets" && !p.StartsWith("Packages/") && p != "Packages")
            Add(r, LevelWarning, R_SETTINGS, path, null);
    }

    private static void ScanContent(string text, string path, Result r, bool binary)
    {
        int flags = 0;
        foreach (var rule in ContentRules)
        {
            if ((rule.Target & (binary ? T_BINARY : T_SOURCE)) == 0) continue;
            Match m;
            try { m = rule.Re.Match(text); } catch (RegexMatchTimeoutException) { continue; }
            if (!m.Success) continue;
            flags |= rule.Flag;
            bool combo = rule.Id == R_COMBO_LOAD || rule.Id == R_COMBO_EXEC || rule.Id == R_LOADER;
            string shown = rule.Id == R_BASE64 ? $"{m.Length} chars" : combo ? null : m.Value;
            Add(r, binary ? rule.BinaryLevel : rule.Level, rule.Id, path, shown);
        }
        if (binary) return;

        bool autoRun;
        try { autoRun = AutoRunRe.IsMatch(text); } catch (RegexMatchTimeoutException) { autoRun = false; }
        if (autoRun && (flags & F_EXEC) != 0)         Add(r, LevelDanger, R_COMBO_AUTORUN, path, null);
        else if (autoRun && (flags & F_NETWORK) != 0) Add(r, LevelInfo,   R_COMBO_AUTONET, path, null);
    }

    /// <summary>DLL 안의 식별자(ASCII)와 문자열 상수(UTF-16, 홀짝 정렬 둘 다)를 검사용 텍스트로 꺼낸다.</summary>
    private static string BinaryText(byte[] b)
    {
        var sb = new StringBuilder(b.Length + b.Length);
        foreach (byte x in b) sb.Append(x >= 0x20 && x < 0x7F ? (char)x : '\n');
        for (int start = 0; start < 2; start++)
        {
            sb.Append('\n');
            for (int i = start; i + 1 < b.Length; i += 2)
            {
                char c = (char)(b[i] | (b[i + 1] << 8));
                sb.Append(c >= 0x20 && c < 0x7F ? c : '\n');
            }
        }
        return sb.ToString();
    }

    private static void Add(Result r, int level, int rule, string path, string match)
    {
        foreach (var f in r.Findings) if (f.Rule == rule && f.Path == path) return;
        r.Findings.Add(new Finding { Level = level, Rule = rule, Path = path, Match = match });
        if (level > r.Level) r.Level = level;
    }

    private static int ReadExact(Stream s, byte[] buf, int count)
    {
        int total = 0;
        while (total < count)
        {
            int n = s.Read(buf, total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    private static void Skip(Stream s, long count, byte[] tmp)
    {
        while (count > 0)
        {
            int n = s.Read(tmp, 0, (int)Math.Min(count, tmp.Length));
            if (n <= 0) throw new EndOfStreamException();
            count -= n;
        }
    }
}
