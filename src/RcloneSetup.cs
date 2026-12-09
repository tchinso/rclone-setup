using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal sealed class SetupException : Exception
{
    public SetupException(string message) : base(message) { }
}

internal static class RcloneSetup
{
    // The remote and bucket are the ones used by rclone설정법.html.
    private const string Remote = "b2game";
    private const string Bucket = "sophieneuenmuller04403";
    private static readonly Regex KeyCharacters = new Regex(@"\A[A-Za-z0-9_+/=.-]+\z");

    internal static bool ValidCredential(string value)
    {
        return value.Length > 0 && value.Length <= 256 && KeyCharacters.IsMatch(value);
    }

    internal static void CheckBinary(string exe, string tag)
    {
        Result result = Run(exe, new[] { "version" }, null, false, false, null);
        string firstLine = result.Output.Split('\n')[0].Trim();
        if (result.ExitCode != 0 || firstLine != "rclone " + tag)
            throw new SetupException("다운로드한 rclone의 버전을 확인하지 못했습니다.");
    }

    internal static string FindConfig(string exe)
    {
        Result result = Run(exe, new[] { "config", "paths" }, null, true, false, null);
        const string label = "Config file:";
        string line = result.Output.Split('\n').FirstOrDefault(s => s.StartsWith(label, StringComparison.Ordinal));
        if (result.ExitCode != 0 || line == null)
            throw new SetupException("rclone 설정 파일 위치를 확인하지 못했습니다.");

        string path = line.Substring(label.Length).Trim();
        if (!Path.IsPathRooted(path) || string.Equals(Path.GetFileName(path), "NUL", StringComparison.OrdinalIgnoreCase))
            throw new SetupException("저장 가능한 rclone 설정 파일 경로가 필요합니다. RCLONE_CONFIG 값을 확인하세요.");
        return Path.GetFullPath(path);
    }

    internal static bool Configure(string exe, string config, string account, string key, Action<string> progress)
    {
        progress("입력한 키로 B2 인증과 대상 버킷 접근을 확인합니다.");
        var credentials = new Dictionary<string, string>
        {
            { "RCLONE_CONFIG_B2GAME_TYPE", "b2" },
            { "RCLONE_CONFIG_B2GAME_ACCOUNT", account },
            { "RCLONE_CONFIG_B2GAME_KEY", key }
        };
        bool listBucketDirectly = VerifyBucket(exe, "NUL", credentials);

        progress("기존 rclone 설정을 확인하고 필요한 경우 새 키를 저장합니다.");
        string parent = Path.GetDirectoryName(config);
        Directory.CreateDirectory(parent);
        string stageDirectory = Path.Combine(parent, ".rclone-setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stageDirectory);
        string stage = Path.Combine(stageDirectory, "rclone.conf");

        try
        {
            bool exists = File.Exists(config);
            string originalHash = null;
            if (exists)
            {
                File.Copy(config, stage);
                originalHash = HashFile(stage);
            }

            Dictionary<string, object> remotes = LoadRemotes(exe, stage);
            var remote = GetRemote(remotes);
            if (remote != null && ReadOption(remote, "type") != "b2")
                throw new SetupException("이미 b2game이라는 이름의 다른 종류의 원격이 있습니다. 기존 원격의 이름을 변경한 뒤 다시 실행하세요.");
            if (remote == null && remotes.Keys.Any(name => name.Equals(Remote, StringComparison.OrdinalIgnoreCase)))
                throw new SetupException("b2game과 대소문자만 다른 기존 원격이 있습니다. 기존 원격의 이름을 확인하세요.");

            string currentHardDelete = ReadOption(remote, "hard_delete");
            if (ReadOption(remote, "account") == account && ReadOption(remote, "key") == key &&
                string.IsNullOrEmpty(ReadOption(remote, "endpoint")) &&
                (string.IsNullOrEmpty(currentHardDelete) || currentHardDelete == "false"))
            {
                VerifySavedBucket(exe, config, listBucketDirectly);
                progress("저장된 b2game 설정이 입력값과 일치합니다.");
                return false;
            }

            string[] inputs = remote == null
                ? new[] { "n", Remote, "b2", account, key, "false", "n", "y", "q" }
                : new[] { "e", Remote, account, key, "false", "n", "y", "q" };
            Result edit = Run(exe, new[] { "--config", stage, "--ask-password=false", "config" },
                string.Join("\n", inputs) + "\n", false, true, null);
            if (edit.ExitCode != 0)
                throw new SetupException("rclone이 키 입력을 완료하지 못했습니다. 기존 설정 파일은 유지됐습니다.");

            Result reset = Run(exe, new[] { "--config", stage, "--ask-password=false", "config", "update",
                Remote, "endpoint=", "hard_delete=false", "--no-output" }, null, false, true, null);
            var updated = GetRemote(LoadRemotes(exe, stage));
            if (reset.ExitCode != 0 || ReadOption(updated, "type") != "b2" ||
                ReadOption(updated, "account") != account || ReadOption(updated, "key") != key ||
                !string.IsNullOrEmpty(ReadOption(updated, "endpoint")) || ReadOption(updated, "hard_delete") != "false")
                throw new SetupException("rclone이 키와 기본 옵션을 저장했는지 확인할 수 없습니다. 기존 설정 파일은 유지됐습니다.");

            // The effective staged config also includes any pre-existing advanced options.
            VerifySavedBucket(exe, stage, listBucketDirectly);
            CommitConfig(config, stage, exists, originalHash);
            return true;
        }
        finally
        {
            try { Directory.Delete(stageDirectory, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void VerifySavedBucket(string exe, string config, bool listBucketDirectly)
    {
        if (listBucketDirectly)
            VerifyDirectBucket(exe, config, null);
        else
            VerifyBucket(exe, config, null);
    }

    private static void CommitConfig(string path, string stage, bool existed, string originalHash)
    {
        if (!existed)
        {
            if (File.Exists(path))
                throw new SetupException("다른 프로그램이 rclone 설정을 만들었습니다. 다시 실행해 현재 설정을 불러오세요.");
            File.Move(stage, path);
            return;
        }

        try
        {
            // Exclude in-place writes while verifying and replacing the original.
            using (FileStream original = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                using (SHA256 sha = SHA256.Create())
                {
                    if (Convert.ToBase64String(sha.ComputeHash(original)) != originalHash)
                        throw new SetupException("다른 프로그램이 rclone 설정을 수정했습니다. 다시 실행해 현재 설정을 불러오세요.");
                }
                File.Replace(stage, path, null);
            }
        }
        catch (IOException)
        {
            throw new SetupException("rclone 설정 파일이 변경됐거나 사용 중입니다. 설정을 편집 중인 창을 닫고 다시 시도하세요.");
        }
    }

    private static string HashFile(string path)
    {
        using (var stream = File.OpenRead(path))
        using (SHA256 sha = SHA256.Create())
            return Convert.ToBase64String(sha.ComputeHash(stream));
    }

    private static Dictionary<string, object> LoadRemotes(string exe, string path)
    {
        var result = Run(exe, new[] { "--config", path, "--ask-password=false", "config", "dump" },
            null, false, true, null);
        if (result.ExitCode != 0)
            throw new SetupException("기존 rclone 설정을 읽을 수 없습니다. 암호화된 설정은 RCLONE_CONFIG_PASS가 제공된 환경에서 실행하세요.");
        try
        {
            return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                .Deserialize<Dictionary<string, object>>(result.Output);
        }
        catch (ArgumentException)
        {
            throw new SetupException("기존 rclone 설정을 읽을 수 없습니다.");
        }
    }

    private static IDictionary<string, object> GetRemote(IDictionary<string, object> remotes)
    {
        object value;
        return remotes.TryGetValue(Remote, out value) ? value as IDictionary<string, object> : null;
    }

    private static string ReadOption(IDictionary<string, object> remote, string name)
    {
        object value;
        return remote != null && remote.TryGetValue(name, out value) ? value as string : null;
    }

    // True means verification used a direct bucket lookup because the key could not list the account root.
    private static bool VerifyBucket(string exe, string config, IDictionary<string, string> env)
    {
        Result root = List(exe, config, Remote + ":", true, env);
        if (root.ExitCode == 0 && root.Output.Split('\n').Any(s => s.TrimEnd('\r') == Bucket + "/"))
            return false;
        CheckAuthError(root);
        VerifyDirectBucket(exe, config, env);
        return true;
    }

    private static void VerifyDirectBucket(string exe, string config, IDictionary<string, string> env)
    {
        // An empty bucket is valid too.
        Result result = List(exe, config, Remote + ":" + Bucket, false, env);
        if (result.ExitCode == 0)
            return;
        CheckAuthError(result);
        if (ContainsAny(result.Error, "denied", "unauthorized", "forbidden", "403", "not found", "404", "directory not found"))
            throw new SetupException("대상 B2 버킷을 조회할 권한이 없습니다. 키가 안내서의 버킷에 접근하고 파일을 나열할 수 있는지 확인하세요.");
        throw new SetupException("B2 버킷을 조회하지 못했습니다. 네트워크 연결과 B2 서비스 상태를 확인한 뒤 다시 시도하세요.");
    }

    private static void CheckAuthError(Result result)
    {
        if (result.ExitCode != 0 && ContainsAny(result.Error, "bad_auth_token", "401", "failed to authenticate"))
            throw new SetupException("Backblaze에서 키 인증을 거부했습니다 (401). 같은 쌍의 유효한 키 ID와 시크릿을 확인하고 다시 입력하세요.");
    }

    private static bool ContainsAny(string value, params string[] terms)
    {
        return terms.Any(term => value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    private static Result List(string exe, string config, string remote, bool dirsOnly, IDictionary<string, string> env)
    {
        var args = new List<string> { "--config", config, "--ask-password=false", "lsf", remote,
            "--contimeout", "10s", "--timeout", "20s", "--retries", "1", "--low-level-retries", "1", "--max-depth", "1" };
        if (dirsOnly)
            args.Add("--dirs-only");
        return Run(exe, args, null, false, env == null, env);
    }

    internal static string QuoteArgument(string value)
    {
        var escaped = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            escaped.Append('\\', c == '"' ? (slashes * 2) + 1 : slashes).Append(c);
            slashes = 0;
        }
        return escaped.Append('\\', slashes * 2).Append('"').ToString();
    }

    private static Result Run(string exe, IEnumerable<string> args, string input, bool allowConfigPath,
        bool allowConfigPassword, IDictionary<string, string> env)
    {
        var start = new ProcessStartInfo(exe, string.Join(" ", args.Select(QuoteArgument)))
        {
            WorkingDirectory = Path.GetDirectoryName(exe),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // Inherit proxy settings, but no rclone override may redirect a credential probe or expose its output.
        foreach (string name in start.EnvironmentVariables.Keys.Cast<string>().ToArray())
        {
            if (!name.StartsWith("RCLONE_", StringComparison.OrdinalIgnoreCase))
                continue;
            if ((allowConfigPath && name.Equals("RCLONE_CONFIG", StringComparison.OrdinalIgnoreCase)) ||
                (allowConfigPassword && name.Equals("RCLONE_CONFIG_PASS", StringComparison.OrdinalIgnoreCase)))
                continue;
            start.EnvironmentVariables.Remove(name);
        }
        if (env != null)
            foreach (var pair in env)
                start.EnvironmentVariables[pair.Key] = pair.Value;

        using (var process = Process.Start(start))
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            try
            {
                if (input != null)
                    process.StandardInput.Write(input);
                process.StandardInput.Close();
            }
            catch (IOException) { }

            if (!process.WaitForExit(60000))
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
                throw new SetupException("rclone의 응답 시간이 초과됐습니다. 네트워크 연결을 확인한 뒤 다시 시도하세요.");
            }
            return new Result { ExitCode = process.ExitCode, Output = output.Result, Error = error.Result };
        }
    }

    private sealed class Result
    {
        internal int ExitCode;
        internal string Output;
        internal string Error;
    }
}
