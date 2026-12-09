using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class ReleaseAsset
{
    public string Version { get; private set; }
    public string Tag { get; private set; }
    public string FileName { get; private set; }
    public string Sha256 { get; private set; }
    public Uri DownloadUrl { get; private set; }

    public ReleaseAsset(string tag, string fileName, string sha256, Uri downloadUrl)
    {
        Version = tag.Substring(1);
        Tag = tag;
        FileName = fileName;
        Sha256 = sha256;
        DownloadUrl = downloadUrl;
    }
}

internal static class Releases
{
    private const string RcloneRepository = "rclone/rclone";
    private const string ManagerRepository = "Zarestia-Dev/rclone-manager";
    private const int MaximumMetadataBytes = 8 * 1024 * 1024;
    private const int MaximumAssetBytes = 256 * 1024 * 1024;

    public static string NativeArchitecture()
    {
        try
        {
            ushort processMachine;
            ushort nativeMachine;
            if (IsWow64Process2(GetCurrentProcess(), out processMachine, out nativeMachine))
            {
                return MapArchitecture(nativeMachine == 0x8664, nativeMachine == 0xaa64);
            }
        }
        catch (EntryPointNotFoundException)
        {
            // GetNativeSystemInfo supports older Windows versions.
        }

        SystemInfo info;
        GetNativeSystemInfo(out info);
        return MapArchitecture(info.ProcessorArchitecture == 9, info.ProcessorArchitecture == 12);
    }

    public static ReleaseAsset LatestRclone(string architecture)
    {
        string assetArchitecture = architecture == "x64" ? "amd64" : architecture;
        return FindLatestAsset(RcloneRepository, tag => "rclone-" + tag + "-windows-" + assetArchitecture + ".zip");
    }

    public static ReleaseAsset LatestManager(string architecture)
    {
        return FindLatestAsset(ManagerRepository, tag => "rclone-manager-" + tag.Substring(1) + "-windows-" + architecture + ".msi");
    }

    public static string InstallRclone(ReleaseAsset release, string tempDirectory)
    {
        string zipPath = DownloadAsset(release, tempDirectory);
        string folderName = Path.GetFileNameWithoutExtension(release.FileName);
        string installDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "rclone", folderName);
        Directory.CreateDirectory(installDirectory);
        string executable = Path.Combine(installDirectory, "rclone.exe");

        // Only extract the executable from the expected archive member into a fully specified path.
        using (ZipArchive archive = ZipFile.OpenRead(zipPath))
        {
            ZipArchiveEntry entry = archive.GetEntry(folderName + "/rclone.exe");
            if (entry == null || entry.Length <= 0 || entry.Length > MaximumAssetBytes)
            {
                throw new InvalidDataException("공식 ZIP에서 rclone.exe를 찾을 수 없습니다.");
            }

            string packagedHash;
            using (Stream input = entry.Open())
            {
                packagedHash = ComputeHash(input);
            }
            if (File.Exists(executable) && HashesEqual(FileHash(executable), packagedHash))
            {
                return executable;
            }

            string stagingFile = Path.Combine(installDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                entry.ExtractToFile(stagingFile);
                if (File.Exists(executable))
                {
                    File.Replace(stagingFile, executable, null);
                }
                else
                {
                    File.Move(stagingFile, executable);
                }
            }
            finally
            {
                if (File.Exists(stagingFile))
                {
                    File.Delete(stagingFile);
                }
            }
        }
        return executable;
    }

    public static string DownloadManager(ReleaseAsset release, string tempDirectory)
    {
        return DownloadAsset(release, tempDirectory);
    }

    private static ReleaseAsset FindLatestAsset(string repository, Func<string, string> getFileName)
    {
        Uri releaseUri = new Uri("https://api.github.com/repos/" + repository + "/releases/latest");
        JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = MaximumMetadataBytes };
        Dictionary<string, object> json = serializer.Deserialize<Dictionary<string, object>>(DownloadText(releaseUri));
        string tag = GetString(json, "tag_name");
        if (!Regex.IsMatch(tag, @"\Av\d+\.\d+\.\d+\z", RegexOptions.CultureInvariant))
        {
            throw new InvalidDataException("공식 최신 릴리스 버전을 확인할 수 없습니다. " + repository);
        }

        string fileName = getFileName(tag);
        string url = "https://github.com/" + repository + "/releases/download/" + tag + "/" + fileName;
        object values;
        if (!json.TryGetValue("assets", out values) || !(values is IList))
        {
            throw new InvalidDataException("공식 릴리스의 다운로드 목록을 읽을 수 없습니다. " + repository);
        }

        foreach (object value in (IList)values)
        {
            Dictionary<string, object> asset = value as Dictionary<string, object>;
            if (asset == null || GetString(asset, "name") != fileName)
            {
                continue;
            }
            if (!string.Equals(GetString(asset, "browser_download_url"), url, StringComparison.Ordinal))
            {
                throw new InvalidDataException("공식 릴리스의 다운로드 주소가 예상과 다릅니다. " + fileName);
            }
            string sha256 = GetAssetHash(asset);
            if (sha256 == null && repository == RcloneRepository)
            {
                sha256 = GetRcloneChecksum(tag, fileName);
            }
            if (sha256 == null)
            {
                throw new InvalidDataException("공식 SHA-256 값을 찾을 수 없습니다. " + fileName);
            }
            return new ReleaseAsset(tag, fileName, sha256, new Uri(url));
        }
        throw new InvalidDataException("이 PC에 맞는 공식 릴리스 파일이 없습니다. " + fileName);
    }

    private static string GetAssetHash(Dictionary<string, object> asset)
    {
        Match match = Regex.Match(GetString(asset, "digest"), @"\Asha256:([a-fA-F0-9]{64})\z", RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string GetRcloneChecksum(string tag, string fileName)
    {
        string checksum = DownloadText(new Uri("https://downloads.rclone.org/" + tag + "/SHA256SUMS"));
        Match match = Regex.Match(
            checksum,
            "^([a-fA-F0-9]{64})[ \t]+\\*?" + Regex.Escape(fileName) + "\\r?$",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);
        return match.Success ? match.Groups[1].Value : null;
    }

    private static string GetString(Dictionary<string, object> json, string key)
    {
        object value;
        return json.TryGetValue(key, out value) ? (value as string ?? string.Empty) : string.Empty;
    }

    private static string DownloadText(Uri uri)
    {
        using (MemoryStream result = new MemoryStream())
        {
            Download(uri, result, MaximumMetadataBytes);
            return Encoding.UTF8.GetString(result.ToArray());
        }
    }

    private static string DownloadAsset(ReleaseAsset release, string tempDirectory)
    {
        Directory.CreateDirectory(tempDirectory);
        string localFile = Path.Combine(tempDirectory, release.FileName);
        using (FileStream output = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Download(release.DownloadUrl, output, MaximumAssetBytes);
        }
        if (!HashesEqual(FileHash(localFile), release.Sha256))
        {
            File.Delete(localFile);
            throw new InvalidDataException("다운로드 파일의 SHA-256이 공식 릴리스와 일치하지 않습니다. " + release.FileName);
        }
        return localFile;
    }

    private static void Download(Uri uri, Stream destination, int maximumBytes)
    {
        // The built-in .NET Framework compiler targets older defaults on some Windows installations.
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Stopwatch duration = Stopwatch.StartNew();
        for (int redirect = 0; redirect < 5; redirect++)
        {
            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new InvalidDataException("HTTPS 다운로드 주소만 사용할 수 있습니다.");
            }
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(uri);
            request.UserAgent = "RcloneSetup/1.0";
            request.AllowAutoRedirect = false;
            request.Timeout = 30000;
            request.ReadWriteTimeout = 30000;
            if (uri.Host == "api.github.com")
            {
                request.Accept = "application/vnd.github+json";
            }

            using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
            {
                int status = (int)response.StatusCode;
                if (status >= 300 && status < 400 && !string.IsNullOrEmpty(response.Headers["Location"]))
                {
                    uri = new Uri(uri, response.Headers["Location"]);
                    continue;
                }
                if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > maximumBytes)
                {
                    throw new InvalidDataException("다운로드 응답이 예상과 다릅니다.");
                }
                using (Stream source = response.GetResponseStream())
                {
                    byte[] buffer = new byte[65536];
                    int total = 0;
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        total += read;
                        if (total > maximumBytes)
                        {
                            throw new InvalidDataException("다운로드 파일의 크기가 허용 범위를 초과했습니다.");
                        }
                        if (duration.Elapsed > TimeSpan.FromMinutes(5))
                        {
                            throw new TimeoutException("다운로드 시간이 제한을 초과했습니다.");
                        }
                        destination.Write(buffer, 0, read);
                    }
                }
                return;
            }
        }
        throw new InvalidDataException("다운로드 주소가 여러 번 바뀌어 요청을 중단했습니다.");
    }

    private static string FileHash(string path)
    {
        using (FileStream stream = File.OpenRead(path))
        {
            return ComputeHash(stream);
        }
    }

    private static string ComputeHash(Stream stream)
    {
        using (SHA256 sha256 = SHA256.Create())
        {
            return BitConverter.ToString(sha256.ComputeHash(stream)).Replace("-", string.Empty);
        }
    }

    private static bool HashesEqual(string actual, string expected)
    {
        return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
    }

    private static string MapArchitecture(bool isX64, bool isArm64)
    {
        if (isX64)
        {
            return "x64";
        }
        if (isArm64)
        {
            return "arm64";
        }
        throw new PlatformNotSupportedException("Rclone Manager가 제공되는 x64 또는 ARM64 Windows가 필요합니다.");
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

    [DllImport("kernel32.dll")]
    private static extern void GetNativeSystemInfo(out SystemInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemInfo
    {
        public ushort ProcessorArchitecture;
        public ushort Reserved;
        public uint PageSize;
        public IntPtr MinimumApplicationAddress;
        public IntPtr MaximumApplicationAddress;
        public UIntPtr ActiveProcessorMask;
        public uint NumberOfProcessors;
        public uint ProcessorType;
        public uint AllocationGranularity;
        public ushort ProcessorLevel;
        public ushort ProcessorRevision;
    }
}
