using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Rclone 원클릭 설정")]
[assembly: AssemblyDescription("Windows용 rclone 및 Rclone Manager 설정 도구")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;

        using (var singleInstance = new Mutex(false, @"Local\RcloneSetup"))
        {
            try
            {
                if (!singleInstance.WaitOne(0))
                {
                    MessageBox.Show("설치 프로그램이 이미 실행 중입니다.", "Rclone 원클릭 설정",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            catch (AbandonedMutexException) { }

            try { Application.Run(new SetupForm()); }
            finally { singleInstance.ReleaseMutex(); }
        }
    }
}

internal sealed class SetupForm : Form
{
    private readonly TextBox keyId = new TextBox();
    private readonly TextBox secret = new TextBox();
    private readonly TextBox log = new TextBox();
    private readonly Button start = new Button();
    private readonly Button openManager = new Button();
    private readonly ProgressBar indicator = new ProgressBar();
    private readonly Label status = new Label();
    private bool running;
    private string managerExe;

    internal SetupForm()
    {
        Text = "Rclone 원클릭 설정";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(688, 584);
        MinimumSize = new Size(600, 620);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("맑은 고딕", 10F);
        BackColor = Color.FromArgb(247, 249, 252);
        ForeColor = Color.FromArgb(23, 35, 55);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, Padding = new Padding(26, 19, 26, 20),
            ColumnCount = 1, RowCount = 11
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < layout.RowCount; row++)
            layout.RowStyles.Add(new RowStyle(row == 9 ? SizeType.Percent : SizeType.AutoSize, row == 9 ? 100 : 0));

        var title = LabelOf("Rclone 원클릭 설정", 22, FontStyle.Bold);
        title.Margin = new Padding(0, 0, 0, 7);
        layout.Controls.Add(title, 0, 0);

        var intro = LabelOf("이 PC에 맞는 최신 안정 버전을 설치하고 b2game을 연결합니다.", 10);
        intro.Margin = new Padding(0, 0, 0, 18);
        layout.Controls.Add(intro, 0, 1);

        layout.Controls.Add(LabelOf("Backblaze Application Key ID", 10, FontStyle.Bold), 0, 2);
        SetupField(keyId, "Backblaze Application Key ID");
        layout.Controls.Add(keyId, 0, 3);

        layout.Controls.Add(LabelOf("Backblaze Application Key (시크릿)", 10, FontStyle.Bold), 0, 4);
        SetupField(secret, "Backblaze Application Key");
        layout.Controls.Add(secret, 0, 5);

        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 12) };
        start.Text = "설치 및 연결";
        start.AutoSize = true;
        start.Padding = new Padding(13, 4, 13, 4);
        start.FlatStyle = FlatStyle.Flat;
        start.FlatAppearance.BorderSize = 0;
        start.BackColor = Color.FromArgb(31, 91, 190);
        start.ForeColor = Color.White;
        start.Margin = new Padding(0, 0, 10, 0);
        start.Click += StartClick;
        buttons.Controls.Add(start);

        openManager.Text = "Rclone Manager 열기";
        openManager.Enabled = false;
        openManager.AutoSize = true;
        openManager.Padding = new Padding(10, 4, 10, 4);
        openManager.Margin = new Padding(0);
        openManager.Click += delegate { LaunchManager(); };
        buttons.Controls.Add(openManager);
        layout.Controls.Add(buttons, 0, 6);

        indicator.Height = 8;
        indicator.Dock = DockStyle.Top;
        indicator.Margin = new Padding(0, 0, 0, 12);
        layout.Controls.Add(indicator, 0, 7);

        var logTitle = LabelOf("진행 기록", 10, FontStyle.Bold);
        logTitle.Margin = new Padding(0, 0, 0, 5);
        layout.Controls.Add(logTitle, 0, 8);

        log.Multiline = true;
        log.ReadOnly = true;
        log.ScrollBars = ScrollBars.Vertical;
        log.BackColor = Color.White;
        log.Dock = DockStyle.Fill;
        log.Margin = new Padding(0, 0, 0, 9);
        log.AccessibleName = "진행 기록";
        layout.Controls.Add(log, 0, 9);

        status.AutoSize = true;
        status.Text = "Backblaze에서 발급한 같은 쌍의 키 두 값을 입력하세요.";
        status.Margin = new Padding(0);
        layout.Controls.Add(status, 0, 10);

        Controls.Add(layout);
        AcceptButton = start;
        ActiveControl = keyId;
        Resize += delegate { status.MaximumSize = new Size(Math.Max(160, ClientSize.Width - 54), 0); };
        status.MaximumSize = new Size(ClientSize.Width - 54, 0);
        FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (running && e.CloseReason == CloseReason.UserClosing)
            {
                status.Text = "설치 또는 확인이 끝난 뒤 창을 닫을 수 있습니다.";
                e.Cancel = true;
            }
        };
    }

    private static Label LabelOf(string value, float size, FontStyle style = FontStyle.Regular)
    {
        return new Label
        {
            AutoSize = true, Text = value, Font = new Font("맑은 고딕", size, style), Margin = new Padding(0, 0, 0, 4)
        };
    }

    private static void SetupField(TextBox field, string label)
    {
        field.Dock = DockStyle.Top;
        field.UseSystemPasswordChar = true;
        field.AccessibleName = label;
        field.MaxLength = 256;
        field.Margin = new Padding(0, 0, 0, 12);
    }

    private async void StartClick(object sender, EventArgs e)
    {
        string account = keyId.Text.Trim();
        string key = secret.Text.Trim();
        if (!RcloneSetup.ValidCredential(account) || !RcloneSetup.ValidCredential(key))
        {
            status.Text = "키 ID와 시크릿 입력을 확인하세요. 따옴표, 줄바꿈, 마스킹 기호 없이 값만 입력하세요.";
            return;
        }

        running = true;
        managerExe = null;
        keyId.Enabled = secret.Enabled = start.Enabled = openManager.Enabled = false;
        secret.Clear();
        indicator.Style = ProgressBarStyle.Marquee;
        status.ForeColor = ForeColor;
        status.Text = "설정 중";
        log.Clear();
        Log("설치 및 연결 시작");
        IProgress<string> progress = new Progress<string>(Log);

        try
        {
            managerExe = await Task.Run(() => Install(account, key, progress.Report));
            keyId.Clear();
            status.Text = "B2 연결과 Manager 설정을 확인했습니다.";
            indicator.Style = ProgressBarStyle.Blocks;
            indicator.Value = 100;
            Log("완료 · rclone 및 Rclone Manager 설정 검증에 성공했습니다.");
            openManager.Enabled = true;
            LaunchManager();
        }
        catch (SetupException ex) { Fail(ex.Message); }
        catch (PlatformNotSupportedException ex) { Fail(ex.Message); }
        catch (InvalidDataException ex) { Fail(ex.Message); }
        catch (UnauthorizedAccessException) { Fail("설정 또는 설치 경로에 쓸 권한이 없습니다. Windows 계정의 권한을 확인하세요."); }
        catch (WebException) { Fail("공식 배포 서버에 연결하지 못했습니다. 네트워크 연결을 확인한 뒤 다시 시도하세요."); }
        catch (IOException) { Fail("파일을 읽거나 저장할 수 없습니다. 사용 중인 설정 파일이나 디스크 공간을 확인하세요."); }
        catch (Win32Exception ex)
        {
            Fail(ex.NativeErrorCode == 1223
                ? "Windows 설치 승인이 취소됐습니다. 다시 시도하고 설치 승인을 완료하세요."
                : "Windows가 설치 프로그램을 실행하지 못했습니다 (오류 " + ex.NativeErrorCode + ").");
        }
        catch (Exception ex) { Fail("설정 도중 문제가 발생했습니다 (" + ex.GetType().Name + "). 위 진행 기록에서 단계를 확인하세요."); }
        finally
        {
            account = key = null;
            running = false;
            keyId.Enabled = secret.Enabled = start.Enabled = true;
            if (managerExe == null)
                secret.Focus();
        }
    }

    private static string Install(string account, string key, Action<string> progress)
    {
        string architecture = Releases.NativeArchitecture();
        progress("Windows " + architecture + "용 공식 릴리스를 확인합니다.");
        string temp = Path.Combine(Path.GetTempPath(), "RcloneSetup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            ReleaseAsset rclone = Releases.LatestRclone(architecture);
            progress("rclone " + rclone.Version + " 내려받기 및 SHA-256 확인");
            string exe = Releases.InstallRclone(rclone, temp);
            RcloneSetup.CheckBinary(exe, rclone.Tag);
            string config = RcloneSetup.FindConfig(exe);
            bool remoteChanged = RcloneSetup.Configure(exe, config, account, key, progress);
            progress("b2game 연결 확인 완료");

            ReleaseAsset manager = Releases.LatestManager(architecture);
            string installer = null;
            if (!ManagerSetup.IsInstalled(manager.Version))
            {
                progress("Rclone Manager " + manager.Version + " 내려받기 및 SHA-256 확인");
                installer = Releases.DownloadManager(manager, temp);
            }
            progress("Rclone Manager에 rclone과 전송 옵션을 연결합니다.");
            string managerPath = ManagerSetup.ConfigureAndInstall(manager, installer, exe, config, progress);
            if (remoteChanged && ManagerSetup.IsRunning())
                progress("Manager가 이미 실행 중이면 진행 중인 전송을 마친 뒤 트레이에서 Quit을 선택하고 다시 열어 새 키를 반영하세요.");
            return managerPath;
        }
        finally
        {
            try { Directory.Delete(temp, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void LaunchManager()
    {
        try
        {
            if (managerExe != null)
                Process.Start(new ProcessStartInfo(managerExe) { UseShellExecute = false });
        }
        catch (Win32Exception)
        {
            Log("Manager를 자동으로 열지 못했습니다. 이 창의 열기 버튼으로 다시 시도할 수 있습니다.");
        }
    }

    private void Fail(string message)
    {
        indicator.Style = ProgressBarStyle.Blocks;
        indicator.Value = 0;
        status.ForeColor = Color.FromArgb(158, 41, 42);
        status.Text = message;
        Log("실패 · " + message);
    }

    private void Log(string message)
    {
        DateTimeOffset time = DateTimeOffset.Now;
        log.AppendText(time.ToString("HH:mm:ss") + "  " + message + Environment.NewLine);

        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RcloneSetup");
        try
        {
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "setup.log"),
                time.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  " + message + Environment.NewLine, Encoding.UTF8);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
