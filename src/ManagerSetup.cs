using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

internal static class ManagerSetup
{
    private const string ManagerName = "RClone Manager";
    private const string ManagerExe = "rclone-manager.exe";

    public static bool IsInstalled(string version)
    {
        return FindInstalled(version) != null;
    }

    public static string ConfigureAndInstall(
        ReleaseAsset release, string installerPath, string rcloneExe, string configPath,
        Action<string> progress)
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string settingsDirectory = Path.Combine(appData, "com.rclone.manager");
        string defaultConfig = Path.Combine(appData, "rclone", "rclone.conf");
        string managerExe = FindInstalled(release.Version);
        var files = PrepareSettings(settingsDirectory, rcloneExe, configPath, defaultConfig);

        if (managerExe == null)
        {
            RequireManagerClosed();
            if (String.IsNullOrWhiteSpace(installerPath) || !File.Exists(installerPath))
                throw new SetupException("Rclone Manager 설치 파일이 없습니다.");

            progress("Rclone Manager " + release.Version + " 설치 중");
            InstallMsi(installerPath);
            managerExe = FindInstalled(release.Version);
            if (managerExe == null)
                throw new SetupException("설치 후 Rclone Manager 실행 파일을 찾지 못했습니다.");

            // Read again in case an upgrade migrated settings.
            files = PrepareSettings(settingsDirectory, rcloneExe, configPath, defaultConfig);
        }
        else
        {
            progress("설치된 Rclone Manager를 사용합니다.");
        }

        if (files.Any(file => file.Changed))
        {
            RequireManagerClosed();
            progress("Rclone Manager에 rclone과 전송 옵션을 연결하는 중");
            SaveSettings(files);
        }

        if (PrepareSettings(settingsDirectory, rcloneExe, configPath, defaultConfig)
            .Any(file => file.Changed))
            throw new SetupException("Rclone Manager 설정 저장을 확인하지 못했습니다.");

        progress("Rclone Manager 설정 확인 완료 · 동시 전송 2, 동시 검사 4, 진행률 표시 켜짐");
        return managerExe;
    }

    private static List<SettingsFile> PrepareSettings(
        string directory, string rcloneExe, string configPath, string defaultConfig)
    {
        if (File.Exists(Path.Combine(directory, ".rcman-vault.json")))
            throw new SetupException("Rclone Manager Vault가 활성화되어 있습니다. "
                + "Manager에서 Vault를 열고 전송 옵션을 설정해 주세요.");

        var settings = new SettingsFile(Path.Combine(directory, "settings.json"));
        var flags = new SettingsFile(Path.Combine(directory, "backend", "profiles", "default", "backend.json"));
        var connections = new SettingsFile(Path.Combine(directory, "connections.json"));

        var core = settings.GetSection(settings.Data, "core", true);
        object completed;
        if (!core.TryGetValue("completed_onboarding", out completed) || !Object.Equals(completed, true))
            settings.Set(core, "skip_mount_plugin_check", true);
        settings.Set(core, "completed_onboarding", true);
        settings.Set(core, "rclone_binary", Path.GetFullPath(rcloneExe));

        var main = flags.GetSection(flags.Data, "main", true);
        flags.Set(main, "Transfers", 2);
        flags.Set(main, "Checkers", 4);
        flags.Set(main, "Progress", true);

        var local = connections.GetSection(connections.Data, "Local", false);
        bool hasConfigOverride = local != null && local.ContainsKey("config_path");
        if (hasConfigOverride || !String.Equals(Path.GetFullPath(configPath),
            Path.GetFullPath(defaultConfig), StringComparison.OrdinalIgnoreCase))
        {
            if (local == null)
            {
                local = connections.GetSection(connections.Data, "Local", true);
                connections.Set(local, "is_local", true);
                connections.Set(local, "host", "127.0.0.1");
                connections.Set(local, "port", 51900);
            }
            connections.Set(local, "config_path", Path.GetFullPath(configPath));
        }

        return new List<SettingsFile> { flags, connections, settings };
    }

    private static void SaveSettings(IEnumerable<SettingsFile> files)
    {
        var saved = new List<SettingsFile>();
        try
        {
            foreach (var file in files.Where(file => file.Changed))
            {
                file.Save();
                saved.Add(file);
            }
        }
        catch
        {
            bool restored = true;
            for (int index = saved.Count - 1; index >= 0; index--)
            {
                try { saved[index].Restore(); }
                catch (IOException) { restored = false; }
                catch (UnauthorizedAccessException) { restored = false; }
                catch (SetupException) { restored = false; }
            }
            if (!restored)
                throw new SetupException("Rclone Manager 설정 일부를 복구하지 못했습니다. "
                    + "앱을 종료한 뒤 설정 도구를 다시 실행해 주세요.");
            throw;
        }
    }

    private static string FindInstalled(string version)
    {
        Version minimum;
        if (!Version.TryParse(version.TrimStart('v', 'V'), out minimum))
            throw new SetupException("Rclone Manager 릴리스 버전을 확인하지 못했습니다.");
        ushort nativeMachine = Releases.NativeArchitecture() == "arm64" ? (ushort)0xaa64 : (ushort)0x8664;

        var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
        })
        {
            if (!String.IsNullOrEmpty(path))
                candidates.Add(Path.Combine(path, ManagerName, ManagerExe));
        }

        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using (var root = RegistryKey.OpenBaseKey(hive, view))
            using (var uninstall = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
            {
                if (uninstall == null)
                    continue;
                foreach (string keyName in uninstall.GetSubKeyNames())
                using (var key = uninstall.OpenSubKey(keyName))
                {
                    if (key == null || !String.Equals(key.GetValue("DisplayName") as string,
                        ManagerName, StringComparison.OrdinalIgnoreCase))
                        continue;
                    string directory = key.GetValue("InstallLocation") as string;
                    if (!String.IsNullOrWhiteSpace(directory) && Path.IsPathRooted(directory))
                        candidates.Add(Path.Combine(directory, ManagerExe));
                }
            }
        }

        string selected = null;
        Version selectedVersion = minimum;
        foreach (string candidate in candidates)
        {
            if (!File.Exists(candidate) || !HasMachineType(candidate, nativeMachine))
                continue;
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(candidate);
            Version fileVersion;
            if (String.Equals(info.ProductName, ManagerName, StringComparison.OrdinalIgnoreCase)
                && Version.TryParse(info.ProductVersion, out fileVersion) && fileVersion >= minimum
                && (selected == null || fileVersion > selectedVersion))
            {
                selected = candidate;
                selectedVersion = fileVersion;
            }
        }
        return selected;
    }

    private static bool HasMachineType(string executable, ushort machine)
    {
        try
        {
            using (var reader = new BinaryReader(File.Open(executable, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete)))
            {
                if (reader.BaseStream.Length < 64 || reader.ReadUInt16() != 0x5a4d)
                    return false;
                reader.BaseStream.Position = 60;
                int header = reader.ReadInt32();
                if (header < 64 || header > reader.BaseStream.Length - 6)
                    return false;
                reader.BaseStream.Position = header;
                return reader.ReadUInt32() == 0x00004550 && reader.ReadUInt16() == machine;
            }
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static void RequireManagerClosed()
    {
        if (IsRunning())
            throw new SetupException("Rclone Manager에서 진행 중인 작업을 확인한 뒤 트레이 메뉴의 Quit으로 종료하고 다시 시도해 주세요.");
    }

    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName("rclone-manager");
        try
        {
            return processes.Any(process => !process.HasExited);
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static void InstallMsi(string installerPath)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "msiexec.exe"),
            Arguments = "/i \"" + Path.GetFullPath(installerPath) + "\" /quiet /norestart",
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
                start.Verb = "runas";
        }
        try
        {
            using (var process = Process.Start(start))
            {
                if (process == null)
                    throw new SetupException("Windows Installer를 시작하지 못했습니다.");
                process.WaitForExit();
                if (process.ExitCode != 0 && process.ExitCode != 3010)
                    throw new SetupException("Rclone Manager 설치 실패 (Windows Installer 코드 "
                        + process.ExitCode + ").");
            }
        }
        catch (Win32Exception error)
        {
            if (error.NativeErrorCode == 1223)
                throw new SetupException("Windows 설치 권한 요청이 취소됐습니다.");
            throw;
        }
    }

    private sealed class SettingsFile
    {
        private readonly string path;
        private readonly byte[] original;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private byte[] written;

        public readonly Dictionary<string, object> Data;
        public bool Changed { get; private set; }

        public SettingsFile(string filePath)
        {
            path = filePath;
            original = ReadBytes(path);
            if (original == null)
            {
                Data = new Dictionary<string, object>();
                return;
            }

            serializer.MaxJsonLength = Int32.MaxValue;
            try
            {
                string json = Encoding.UTF8.GetString(original).TrimStart('\uFEFF');
                Data = serializer.DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (Exception error)
            {
                if (!(error is ArgumentException) && !(error is InvalidOperationException))
                    throw;
                throw UnreadableSettings();
            }
            if (Data == null)
                throw UnreadableSettings();
        }

        public Dictionary<string, object> GetSection(
            Dictionary<string, object> parent, string key, bool create)
        {
            object existing;
            if (parent.TryGetValue(key, out existing))
            {
                var section = existing as Dictionary<string, object>;
                if (section == null)
                    throw UnreadableSettings();
                return section;
            }
            if (!create)
                return null;
            var newSection = new Dictionary<string, object>();
            Set(parent, key, newSection);
            return newSection;
        }

        public void Set(Dictionary<string, object> section, string key, object value)
        {
            object previous;
            if (section.TryGetValue(key, out previous) && Object.Equals(previous, value))
                return;
            section[key] = value;
            Changed = true;
        }

        public void Save()
        {
            written = new UTF8Encoding(false).GetBytes(serializer.Serialize(Data) + Environment.NewLine);
            Write(original, written);
        }

        public void Restore()
        {
            Write(written, original);
        }

        private void Write(byte[] expected, byte[] contents)
        {
            byte[] actual = ReadBytes(path);
            if (expected == null ? actual != null : actual == null || !expected.SequenceEqual(actual))
                throw new SetupException("Rclone Manager 설정이 실행 중에 변경됐습니다. 앱을 종료한 뒤 다시 시도해 주세요.");

            if (contents == null)
            {
                File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, contents);
                if (expected == null)
                    File.Move(temporary, path);
                else
                    File.Replace(temporary, path, null);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }

        private static byte[] ReadBytes(string file)
        {
            try { return File.ReadAllBytes(file); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static SetupException UnreadableSettings()
        {
            return new SetupException(
                "기존 Rclone Manager 설정 구조를 읽지 못했습니다. 설정 파일을 덮어쓰지 않았습니다.");
        }
    }
}
