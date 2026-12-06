using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal sealed class InstallOptions
{
    public string Destination;
    public bool DownloadModel;
    public string ModelUrl;
    public string ModelSha256;
    public string ModelProfile;
    public bool DownloadEngine;
    public string EngineUrl;
    public string EngineSha256;
    public string EngineProfile;
    public bool CreateDesktopShortcut;
    public bool LaunchAfterInstall;
    public bool ShortcutCreated;
    public string ShortcutWarning;
}

internal static class PSLMInstaller
{
    private static readonly string[] FilesToInstall = new string[]
    {
        "PSLM.exe"
    };

    private static TextBox destinationBox;
    private static CheckBox downloadModelBox;
    private static CheckBox downloadEngineBox;
    private static TextBox modelUrlBox;
    private static TextBox sha256Box;
    private static TextBox engineUrlBox;
    private static TextBox engineSha256Box;
    private static ComboBox profileBox;
    private static Label hardwareLabel;
    private static Label statusLabel;
    private static Button installButton;
    private static ProgressBar progressBar;
    private static CheckBox createShortcutBox;
    private static CheckBox launchAfterInstallBox;
    private static Button browseButton;
    private static Button cancelButton;
    private static BackgroundWorker installWorker;
    private static bool installationRunning;
    private static string hardwareWarning;

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        Application.Run(CreateInstallerForm());
    }

    private static Form CreateInstallerForm()
    {
        Form form = new Form();
        form.Text = "PSLM installer";
        form.StartPosition = FormStartPosition.CenterScreen;
        form.FormBorderStyle = FormBorderStyle.FixedDialog;
        form.MaximizeBox = false;
        form.MinimizeBox = true;
        form.ClientSize = new System.Drawing.Size(660, 660);
        form.FormClosing += delegate(object sender, FormClosingEventArgs e)
        {
            if (installationRunning)
            {
                e.Cancel = true;
                statusLabel.Text = "Wait for installation to finish or use Cancel.";
            }
        };

        Label intro = new Label();
        intro.Text = "Choose where to install PSLM. Hardware is detected automatically; review or change the suggested profile.";
        intro.SetBounds(18, 16, 620, 38);
        form.Controls.Add(intro);

        hardwareLabel = new Label();
        hardwareLabel.Text = DetectHardware();
        hardwareLabel.SetBounds(18, 58, 620, 54);
        form.Controls.Add(hardwareLabel);

        Label routeLabel = new Label();
        routeLabel.Text = "Installation folder:";
        routeLabel.SetBounds(18, 123, 140, 24);
        form.Controls.Add(routeLabel);

        destinationBox = new TextBox();
        destinationBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "PSLM");
        destinationBox.SetBounds(18, 148, 510, 26);
        form.Controls.Add(destinationBox);

        browseButton = new Button();
        browseButton.Text = "Browse...";
        browseButton.SetBounds(538, 146, 100, 30);
        browseButton.Click += delegate
        {
            using (FolderBrowserDialog picker = new FolderBrowserDialog())
            {
                picker.Description = "Choose the final PSLM installation folder.";
                picker.ShowNewFolderButton = true;
                string current = destinationBox.Text.Trim();
                if (Directory.Exists(current))
                    picker.SelectedPath = current;
                else if (Directory.Exists(Path.GetDirectoryName(current)))
                    picker.SelectedPath = Path.GetDirectoryName(current);

                if (picker.ShowDialog(form) == DialogResult.OK)
                    destinationBox.Text = picker.SelectedPath;
            }
        };
        form.Controls.Add(browseButton);

        downloadModelBox = new CheckBox();
        downloadModelBox.Text = "Pre-download a GGUF model during installation (optional; large download)";
        downloadModelBox.SetBounds(18, 190, 620, 26);
        downloadModelBox.CheckedChanged += delegate { SetDownloadFieldsEnabled(); };
        form.Controls.Add(downloadModelBox);

        downloadEngineBox = new CheckBox();
        downloadEngineBox.Text = "Download llama.cpp inference engine during installation (optional)";
        downloadEngineBox.SetBounds(18, 218, 620, 26);
        downloadEngineBox.CheckedChanged += delegate { SetDownloadFieldsEnabled(); };
        form.Controls.Add(downloadEngineBox);

        Label profileLabel = new Label();
        profileLabel.Text = "Asset profile:";
        profileLabel.SetBounds(18, 250, 120, 24);
        form.Controls.Add(profileLabel);

        profileBox = new ComboBox();
        profileBox.DropDownStyle = ComboBoxStyle.DropDownList;
        profileBox.Items.Add("CPU");
        profileBox.Items.Add("CUDA");
        profileBox.SelectedIndex = DetectNvidiaGpu() ? 1 : 0;
        profileBox.SetBounds(142, 246, 100, 26);
        form.Controls.Add(profileBox);

        Label urlLabel = new Label();
        urlLabel.Text = "Model: direct HTTPS URL to a .gguf file (not a model page):";
        urlLabel.SetBounds(18, 278, 620, 22);
        form.Controls.Add(urlLabel);

        modelUrlBox = new TextBox();
        modelUrlBox.Text = "https://huggingface.co/<owner>/<repo>/resolve/main/<model-file>.gguf";
        modelUrlBox.ForeColor = System.Drawing.Color.Gray;
        modelUrlBox.GotFocus += delegate
        {
            if (modelUrlBox.ForeColor == System.Drawing.Color.Gray)
            {
                modelUrlBox.Text = "";
                modelUrlBox.ForeColor = System.Drawing.SystemColors.WindowText;
            }
        };
        modelUrlBox.LostFocus += delegate
        {
            if (String.IsNullOrWhiteSpace(modelUrlBox.Text))
            {
                modelUrlBox.Text = "https://huggingface.co/<owner>/<repo>/resolve/main/<model-file>.gguf";
                modelUrlBox.ForeColor = System.Drawing.Color.Gray;
            }
        };
        modelUrlBox.SetBounds(18, 302, 620, 26);
        form.Controls.Add(modelUrlBox);

        Label hashLabel = new Label();
        hashLabel.Text = "Model SHA-256 checksum (optional, 64 hexadecimal characters):";
        hashLabel.SetBounds(18, 336, 620, 22);
        form.Controls.Add(hashLabel);

        sha256Box = new TextBox();
        sha256Box.SetBounds(18, 360, 620, 26);
        form.Controls.Add(sha256Box);

        Label engineUrlLabel = new Label();
        engineUrlLabel.Text = "Engine: direct HTTPS URL to a GitHub-hosted llama.cpp Windows ZIP:";
        engineUrlLabel.SetBounds(18, 394, 620, 22);
        form.Controls.Add(engineUrlLabel);

        engineUrlBox = new TextBox();
        engineUrlBox.Text = "https://github.com/<owner>/<repo>/releases/download/<tag>/<windows-release>.zip";
        engineUrlBox.ForeColor = System.Drawing.Color.Gray;
        engineUrlBox.GotFocus += delegate
        {
            if (engineUrlBox.ForeColor == System.Drawing.Color.Gray)
            {
                engineUrlBox.Text = "";
                engineUrlBox.ForeColor = System.Drawing.SystemColors.WindowText;
            }
        };
        engineUrlBox.LostFocus += delegate
        {
            if (String.IsNullOrWhiteSpace(engineUrlBox.Text))
            {
                engineUrlBox.Text = "https://github.com/<owner>/<repo>/releases/download/<tag>/<windows-release>.zip";
                engineUrlBox.ForeColor = System.Drawing.Color.Gray;
            }
        };
        engineUrlBox.SetBounds(18, 418, 620, 26);
        form.Controls.Add(engineUrlBox);

        Label engineHashLabel = new Label();
        engineHashLabel.Text = "Engine SHA-256 checksum (required, 64 hexadecimal characters):";
        engineHashLabel.SetBounds(18, 452, 620, 22);
        form.Controls.Add(engineHashLabel);

        engineSha256Box = new TextBox();
        engineSha256Box.SetBounds(18, 476, 620, 26);
        form.Controls.Add(engineSha256Box);

        Label note = new Label();
        note.Text = "Public HTTPS assets only. Model redirects are checked and GGUF headers are verified. The engine ZIP is checksum-verified and may contain only llama-server.exe and DLLs. Existing user files are not deleted.";
        note.SetBounds(18, 510, 620, 42);
        form.Controls.Add(note);

        createShortcutBox = new CheckBox();
        createShortcutBox.Text = "Desktop shortcut (Ctrl+Alt+F starts /start.pslm)";
        createShortcutBox.SetBounds(18, 558, 370, 24);
        createShortcutBox.Checked = true;
        form.Controls.Add(createShortcutBox);

        launchAfterInstallBox = new CheckBox();
        launchAfterInstallBox.Text = "Launch TerminalUI after install";
        launchAfterInstallBox.SetBounds(398, 558, 242, 24);
        form.Controls.Add(launchAfterInstallBox);

        statusLabel = new Label();
        statusLabel.Text = "Ready";
        statusLabel.SetBounds(18, 588, 620, 22);
        form.Controls.Add(statusLabel);

        progressBar = new ProgressBar();
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.MarqueeAnimationSpeed = 25;
        progressBar.SetBounds(18, 622, 360, 18);
        progressBar.Visible = false;
        form.Controls.Add(progressBar);

        installButton = new Button();
        installButton.Text = "Install PSLM";
        installButton.DialogResult = DialogResult.None;
        installButton.SetBounds(518, 616, 120, 34);
        installButton.Click += delegate { BeginInstall(form); };
        form.Controls.Add(installButton);
        cancelButton = new Button();
        cancelButton.Text = "Cancel";
        cancelButton.Enabled = false;
        cancelButton.SetBounds(390, 616, 110, 34);
        cancelButton.Click += delegate
        {
            if (!installationRunning || installWorker == null || installWorker.CancellationPending)
                return;
            DialogResult decision = MessageBox.Show(form,
                "Cancel the current installation? Any files already copied will be left in the destination; partial model or engine downloads will be removed.",
                "Cancel installation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (decision == DialogResult.Yes)
            {
                cancelButton.Enabled = false;
                statusLabel.Text = "Cancelling safely...";
                installWorker.CancelAsync();
            }
        };
        form.Controls.Add(cancelButton);
        form.AcceptButton = installButton;

        SetDownloadFieldsEnabled();
        return form;
    }

    private static void SetDownloadFieldsEnabled()
    {
        bool downloadModel = downloadModelBox.Checked;
        bool downloadEngine = downloadEngineBox.Checked;
        profileBox.Enabled = downloadModel || downloadEngine;
        modelUrlBox.Enabled = downloadModel;
        sha256Box.Enabled = downloadModel;
        engineUrlBox.Enabled = downloadEngine;
        engineSha256Box.Enabled = downloadEngine;
    }

    private static bool DetectNvidiaGpu()
    {
        return !String.IsNullOrEmpty(GetNvidiaGpuName());
    }

    private static string GetNvidiaGpuName()
    {
        try
        {
            ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                "SELECT Name FROM Win32_VideoController");
            using (searcher)
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject item in results)
                {
                    string name = Convert.ToString(item["Name"]);
                    if (!String.IsNullOrEmpty(name) &&
                        name.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return name;
                    }
                }
            }
        }
        catch
        {
            hardwareWarning = "GPU detection unavailable; CUDA selection requires manual verification.";
        }
        return null;
    }

    private static string DetectHardware()
    {
        string architecture = Environment.Is64BitOperatingSystem ? "64-bit Windows" : "32-bit Windows";
        int cores = Environment.ProcessorCount;
        string memory = "RAM: unavailable";
        string gpuName = GetNvidiaGpuName();
        string graphics = String.IsNullOrEmpty(gpuName) ? "GPU: no NVIDIA adapter detected" : "GPU: " + gpuName;
        try
        {
            using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(
                "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem"))
            using (ManagementObjectCollection results = searcher.Get())
            {
                foreach (ManagementObject item in results)
                {
                    ulong bytes = Convert.ToUInt64(item["TotalPhysicalMemory"]);
                    memory = "RAM: " + (bytes / (1024UL * 1024UL * 1024UL)) + " GB";
                    break;
                }
            }
        }
        catch
        {
            hardwareWarning = String.IsNullOrEmpty(hardwareWarning)
                ? "RAM detection unavailable."
                : hardwareWarning + " RAM detection unavailable.";
        }

        return String.Format(
            "Detected: {0}, {1} logical CPU cores, {2}, {3}. Suggested profile: {4}.{5}",
            architecture,
            cores,
            memory,
            graphics,
            !String.IsNullOrEmpty(gpuName) ? "CUDA (you can change this)" : "CPU",
            String.IsNullOrEmpty(hardwareWarning) ? "" : " " + hardwareWarning);
    }

    private static void BeginInstall(Form form)
    {
        if (String.IsNullOrWhiteSpace(destinationBox.Text))
        {
            MessageBox.Show(form, "Choose an installation folder first.", "PSLM installer",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string destination;
        try
        {
            destination = Path.GetFullPath(destinationBox.Text.Trim());
        }
        catch (Exception ex)
        {
            MessageBox.Show(form, "The installation folder is invalid:\r\n" + ex.Message,
                "PSLM installer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string volumeRoot = Path.GetPathRoot(destination);
        if (String.Equals(destination.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            volumeRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(form, "Choose a folder below the drive root, not the drive root itself.", "PSLM installer",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool download = downloadModelBox.Checked;
        bool downloadEngine = downloadEngineBox.Checked;
        string modelUrl = modelUrlBox.ForeColor == System.Drawing.Color.Gray ? "" : modelUrlBox.Text.Trim();
        string checksum = sha256Box.Text.Trim();
        string modelProfile = profileBox.SelectedIndex == 1 ? "cuda" : "cpu";
        string engineUrl = engineUrlBox.ForeColor == System.Drawing.Color.Gray ? "" : engineUrlBox.Text.Trim();
        string engineChecksum = engineSha256Box.Text.Trim();
        string engineProfile = modelProfile;
        if (download && !ValidateModelUrl(modelUrl, checksum))
        {
            MessageBox.Show(form,
                "Enter a direct HTTPS .gguf URL from Hugging Face or its approved CDN. The optional SHA-256 must contain exactly 64 hexadecimal characters.",
                "Invalid model download",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        if (downloadEngine && !ValidateEngineUrl(engineUrl, engineChecksum))
        {
            MessageBox.Show(form,
                "Enter a direct HTTPS llama.cpp Windows ZIP URL from GitHub and its matching 64-character SHA-256 checksum.",
                "Invalid engine download",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        string runtimeDirectory = Path.Combine(destination, "PSLM_Runtime");
        if (download && File.Exists(Path.Combine(runtimeDirectory, "models", ModelFileName(modelProfile))))
        {
            MessageBox.Show(form,
                "A model already exists at the selected profile path. The installer will not overwrite it; choose another installation folder or disable model download.",
                "Model already exists",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        string engineDirectory = Path.Combine(
            runtimeDirectory, engineProfile == "cuda" ? "bin_cuda" : "bin_cpu");
        if (downloadEngine && File.Exists(Path.Combine(engineDirectory, "llama-server.exe")))
        {
            MessageBox.Show(form,
                "A llama-server.exe already exists in the selected profile folder. The installer will not overwrite it; choose another installation folder or disable the engine download.",
                "Engine already exists",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }
        if (download || downloadEngine)
        {
            DialogResult downloadConsent = MessageBox.Show(
                form,
                (download
                    ? "The installer will download a potentially very large GGUF model from this URL:\r\n\r\n" +
                        modelUrl + "\r\n\r\n"
                    : "") +
                (downloadEngine
                    ? "The installer will download and extract this llama.cpp engine ZIP:\r\n\r\n" +
                        engineUrl + "\r\n\r\n"
                    : "") +
                "Confirm the asset license and URL before continuing." +
                (downloadEngine ? " The engine ZIP requires a matching SHA-256." : ""),
                "Confirm asset download",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (downloadConsent != DialogResult.Yes)
                return;
        }

        if (Directory.Exists(destination))
        {
            DialogResult overwrite = MessageBox.Show(
                form,
                "The destination already exists. PSLM will overwrite only its listed application files. It will not delete files, models, logs, or folders.",
                "Confirm installation",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);
            if (overwrite != DialogResult.Yes)
                return;
        }

        try
        {
            foreach (string file in FilesToInstall)
                if (!HasEmbeddedResource("PSLM.Payload." + file))
                    throw new FileNotFoundException("The installer package is missing an embedded application file.", file);
        }
        catch (Exception ex)
        {
            MessageBox.Show(form, ex.Message, "PSLM installer", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        InstallOptions options = new InstallOptions();
        options.Destination = destination;
        options.DownloadModel = download;
        options.ModelUrl = modelUrl;
        options.ModelSha256 = checksum;
        options.ModelProfile = modelProfile;
        options.DownloadEngine = downloadEngine;
        options.EngineUrl = engineUrl;
        options.EngineSha256 = engineChecksum;
        options.EngineProfile = engineProfile;
        options.CreateDesktopShortcut = createShortcutBox.Checked;
        options.LaunchAfterInstall = launchAfterInstallBox.Checked;

        installButton.Enabled = false;
        cancelButton.Enabled = true;
        installationRunning = true;
        destinationBox.Enabled = false;
        downloadModelBox.Enabled = false;
        downloadEngineBox.Enabled = false;
        profileBox.Enabled = false;
        modelUrlBox.Enabled = false;
        sha256Box.Enabled = false;
        engineUrlBox.Enabled = false;
        engineSha256Box.Enabled = false;
        browseControlsEnabled(false);
        createShortcutBox.Enabled = false;
        launchAfterInstallBox.Enabled = false;
        progressBar.Visible = true;
        progressBar.Style = ProgressBarStyle.Marquee;
        statusLabel.Text = "Preparing installation...";

        installWorker = new BackgroundWorker();
        installWorker.WorkerReportsProgress = true;
        installWorker.WorkerSupportsCancellation = true;
        installWorker.DoWork += delegate(object sender, DoWorkEventArgs e)
        {
            InstallOptions install = (InstallOptions)e.Argument;
            BackgroundWorker activeWorker = (BackgroundWorker)sender;
            try
            {
                InstallFiles(install, activeWorker);
                if (activeWorker.CancellationPending)
                {
                    e.Cancel = true;
                    return;
                }
                if (install.DownloadEngine)
                    DownloadEngine(install, activeWorker);
                if (activeWorker.CancellationPending)
                {
                    e.Cancel = true;
                    return;
                }
                if (install.DownloadModel)
                    DownloadModel(install, activeWorker);
                if (activeWorker.CancellationPending)
                {
                    e.Cancel = true;
                    return;
                }
                if (install.CreateDesktopShortcut)
                {
                    try
                    {
                        install.ShortcutCreated = CreateDesktopShortcut(install.Destination);
                    }
                    catch (Exception ex)
                    {
                        install.ShortcutWarning = ex.Message;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                e.Cancel = true;
            }
        };
        installWorker.ProgressChanged += delegate(object sender, ProgressChangedEventArgs e)
        {
            statusLabel.Text = Convert.ToString(e.UserState);
        };
        installWorker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
        {
            installationRunning = false;
            installWorker = null;
            cancelButton.Enabled = false;
            progressBar.Visible = false;
            if (e.Cancelled)
            {
                statusLabel.Text = "Installation cancelled; partial files may remain. Existing files were not deleted.";
                installButton.Enabled = true;
                destinationBox.Enabled = true;
                downloadModelBox.Enabled = true;
                downloadEngineBox.Enabled = true;
                SetDownloadFieldsEnabled();
                browseControlsEnabled(true);
                createShortcutBox.Enabled = true;
                launchAfterInstallBox.Enabled = true;
                return;
            }
            if (e.Error != null)
            {
                statusLabel.Text = "Installation failed.";
                MessageBox.Show(form, "Installation did not complete:\r\n" + e.Error.Message,
                    "PSLM installer", MessageBoxButtons.OK, MessageBoxIcon.Error);
                installButton.Enabled = true;
                destinationBox.Enabled = true;
                downloadModelBox.Enabled = true;
                downloadEngineBox.Enabled = true;
                SetDownloadFieldsEnabled();
                browseControlsEnabled(true);
                createShortcutBox.Enabled = true;
                launchAfterInstallBox.Enabled = true;
                return;
            }

            statusLabel.Text = "Installation complete.";
            DialogResult result = MessageBox.Show(form,
                "PSLM was installed to:\r\n" + options.Destination +
                (options.DownloadModel
                    ? "\r\nThe model is in PSLM_Runtime\\models\\" + ModelFileName(options.ModelProfile)
                    : "") +
                (options.DownloadEngine
                    ? "\r\nThe llama.cpp inference engine is in PSLM_Runtime\\" +
                        (options.EngineProfile == "cuda" ? "bin_cuda\\" : "bin_cpu\\")
                    : "\r\nThe inference engine was not installed.") +
                (options.ShortcutCreated ? "\r\nA desktop shortcut was created. Ctrl+Alt+F starts /start.pslm." :
                    options.CreateDesktopShortcut && String.IsNullOrEmpty(options.ShortcutWarning)
                        ? "\r\nAn existing desktop shortcut was left unchanged; the hotkey was not installed."
                        : "") +
                (String.IsNullOrEmpty(options.ShortcutWarning) ? "" :
                    "\r\nDesktop shortcut was not created: " + options.ShortcutWarning),
                "PSLM installer",
                options.LaunchAfterInstall ? MessageBoxButtons.OKCancel : MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            if (options.LaunchAfterInstall && result == DialogResult.OK)
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = Path.Combine(options.Destination, "PSLM.exe"),
                        Arguments = "/start.pslm",
                        WorkingDirectory = options.Destination,
                        UseShellExecute = false
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(form, "PSLM was installed, but could not be started:\r\n" + ex.Message,
                        "PSLM installer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            form.Close();
        };
        installWorker.RunWorkerAsync(options);
    }

    private static void browseControlsEnabled(bool enabled)
    {
        browseButton.Enabled = enabled;
    }

    private static bool CreateDesktopShortcut(string destination)
    {
        if (Environment.OSVersion.Platform != PlatformID.Win32NT)
            throw new InvalidOperationException("Desktop shortcuts are only supported on Windows.");

        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string shortcutPath = Path.Combine(desktop, "PSLM.lnk");
        if (File.Exists(shortcutPath))
            return false;

        Type shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
            throw new InvalidOperationException("Windows Script Host is unavailable; disable desktop shortcut creation or enable Windows Script Host.");

        object shell = Activator.CreateInstance(shellType);
        object shortcut = null;
        try
        {
            shortcut = shellType.InvokeMember(
                "CreateShortcut",
                System.Reflection.BindingFlags.InvokeMethod,
                null,
                shell,
                new object[] { shortcutPath });
            Type shortcutType = shortcut.GetType();
            shortcutType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                new object[] { Path.Combine(destination, "PSLM.exe") });
            shortcutType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                new object[] { destination });
            shortcutType.InvokeMember("Arguments", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                new object[] { "/start.pslm" });
            shortcutType.InvokeMember("Hotkey", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                new object[] { "CTRL+ALT+F" });
            shortcutType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, shortcut,
                new object[] { "Start PSLM TerminalUI" });
            shortcutType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, shortcut, null);
            return true;
        }
        finally
        {
            if (shortcut != null && System.Runtime.InteropServices.Marshal.IsComObject(shortcut))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shortcut);
            if (shell != null && System.Runtime.InteropServices.Marshal.IsComObject(shell))
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
        }
    }

    private static void InstallFiles(InstallOptions options, BackgroundWorker worker)
    {
        Directory.CreateDirectory(options.Destination);
        foreach (string directory in new string[] { "bin_cpu", "bin_cuda", "models", "knowledge", "rag" })
            Directory.CreateDirectory(Path.Combine(options.Destination, directory));

        foreach (string file in FilesToInstall)
        {
            if (worker.CancellationPending)
                throw new OperationCanceledException();
            worker.ReportProgress(0, "Installing " + file + "...");
            string installedFile = Path.Combine(options.Destination, file);
            ExtractEmbeddedFile("PSLM.Payload." + file, installedFile);
        }
    }

    private static bool HasEmbeddedResource(string name)
    {
        return typeof(PSLMInstaller).Assembly.GetManifestResourceInfo(name) != null;
    }

    private static void ExtractEmbeddedFile(string resourceName, string destination)
    {
        if (File.Exists(destination) &&
            (File.GetAttributes(destination) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Refusing to overwrite a linked install file: " + Path.GetFileName(destination));

        string temporary = Path.Combine(
            Path.GetDirectoryName(destination),
            "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (Stream input = typeof(PSLMInstaller).Assembly.GetManifestResourceStream(resourceName))
            {
                if (input == null)
                    throw new FileNotFoundException("Embedded installer resource is missing.", resourceName);
                using (FileStream output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    input.CopyTo(output);
            }

            if (File.Exists(destination))
                File.Replace(temporary, destination, null);
            else
                File.Move(temporary, destination);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static bool ValidateEngineUrl(string value, string checksum)
    {
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !String.IsNullOrEmpty(uri.UserInfo) ||
            !uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            !IsApprovedEngineHost(uri.Host) ||
            checksum.Length != 64)
        {
            return false;
        }

        foreach (char character in checksum)
        {
            if (!Uri.IsHexDigit(character))
                return false;
        }
        return true;
    }

    private static bool IsApprovedEngineHost(string host)
    {
        return String.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    private static void DownloadEngine(InstallOptions options, BackgroundWorker worker)
    {
        string runtimeDirectory = Path.Combine(options.Destination, "PSLM_Runtime");
        Directory.CreateDirectory(runtimeDirectory);
        if ((File.GetAttributes(runtimeDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The PSLM_Runtime directory cannot be a symbolic link.");
        string engineDirectory = Path.Combine(
            runtimeDirectory, options.EngineProfile == "cuda" ? "bin_cuda" : "bin_cpu");
        Directory.CreateDirectory(engineDirectory);
        if ((File.GetAttributes(engineDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The engine destination cannot be a symbolic link.");

        string finalEnginePath = Path.Combine(engineDirectory, "llama-server.exe");
        if (File.Exists(finalEnginePath))
            throw new IOException("llama-server.exe already exists and will not be overwritten.");

        string temporaryArchive = Path.Combine(
            options.Destination, ".pslm-engine-" + Guid.NewGuid().ToString("N") + ".tmp.zip");
        string stageDirectory = Path.Combine(
            engineDirectory, ".pslm-engine-stage-" + Guid.NewGuid().ToString("N"));
        List<string> installedFiles = new List<string>();
        try
        {
            worker.ReportProgress(0, "Connecting to the llama.cpp release host...");
            long downloadedBytes = 0;
            using (Stream output = new FileStream(
                temporaryArchive, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (HttpWebResponse response = OpenApprovedEngineResponse(new Uri(options.EngineUrl)))
            using (Stream input = response.GetResponseStream())
            {
                if (response.ContentLength > 2L * 1024L * 1024L * 1024L)
                    throw new InvalidDataException("The engine archive exceeds the 2 GiB download limit.");
                if (response.ContentLength > 0)
                {
                    DriveInfo drive = new DriveInfo(Path.GetPathRoot(options.Destination));
                    if (!drive.IsReady || drive.AvailableFreeSpace < response.ContentLength)
                        throw new IOException("There is not enough free disk space for the engine download.");
                }

                byte[] buffer = new byte[81920];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (worker.CancellationPending)
                        throw new OperationCanceledException();
                    downloadedBytes += count;
                    if (downloadedBytes > 2L * 1024L * 1024L * 1024L)
                        throw new InvalidDataException("The engine archive exceeds the 2 GiB download limit.");
                    output.Write(buffer, 0, count);
                    if (downloadedBytes % (32L * 1024L * 1024L) < buffer.Length)
                        worker.ReportProgress(0, "Downloaded " + (downloadedBytes / (1024L * 1024L)) + " MB of engine...");
                }
            }

            string actualHash;
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(temporaryArchive))
                actualHash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!String.Equals(actualHash, options.EngineSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Engine SHA-256 mismatch; the temporary download will be removed.");

            worker.ReportProgress(0, "Verifying the llama.cpp engine archive...");
            System.IO.Compression.ZipArchive archive =
                System.IO.Compression.ZipFile.OpenRead(temporaryArchive);
            try
            {
                Dictionary<string, System.IO.Compression.ZipArchiveEntry> entries =
                    new Dictionary<string, System.IO.Compression.ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                long expandedBytes = 0;
                foreach (System.IO.Compression.ZipArchiveEntry entry in archive.Entries)
                {
                    string name = Path.GetFileName(entry.FullName);
                    if (String.IsNullOrEmpty(name))
                        continue;
                    string extension = Path.GetExtension(name);
                    if (!String.Equals(name, "llama-server.exe", StringComparison.OrdinalIgnoreCase) &&
                        !String.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new InvalidDataException("The engine archive contains an invalid file name.");
                    if (entries.ContainsKey(name))
                        throw new InvalidDataException("The engine archive contains duplicate engine file names: " + name);
                    entries.Add(name, entry);
                    expandedBytes += entry.Length;
                    if (expandedBytes > 8L * 1024L * 1024L * 1024L)
                        throw new InvalidDataException("The engine archive exceeds the 8 GiB expanded size limit.");
                }
                if (!entries.ContainsKey("llama-server.exe"))
                    throw new InvalidDataException("The engine archive does not contain llama-server.exe.");

                DriveInfo destinationDrive = new DriveInfo(Path.GetPathRoot(engineDirectory));
                if (!destinationDrive.IsReady || destinationDrive.AvailableFreeSpace < expandedBytes)
                    throw new IOException("There is not enough free disk space to extract the engine.");

                Directory.CreateDirectory(stageDirectory);
                long extractedBytes = 0;
                foreach (KeyValuePair<string, System.IO.Compression.ZipArchiveEntry> item in entries)
                {
                    if (worker.CancellationPending)
                        throw new OperationCanceledException();
                    string stagedPath = Path.Combine(stageDirectory, item.Key);
                    using (Stream input = item.Value.Open())
                    using (FileStream output = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        byte[] buffer = new byte[81920];
                        int count;
                        while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            extractedBytes += count;
                            if (extractedBytes > 8L * 1024L * 1024L * 1024L)
                                throw new InvalidDataException("The engine archive exceeds the 8 GiB expanded size limit.");
                            output.Write(buffer, 0, count);
                        }
                    }
                }
            }
            finally
            {
                archive.Dispose();
            }

            string[] stagedFiles = Directory.GetFiles(stageDirectory);
            foreach (string stagedPath in stagedFiles)
            {
                string finalPath = Path.Combine(engineDirectory, Path.GetFileName(stagedPath));
                if (File.Exists(finalPath))
                    throw new IOException("An engine file appeared at the destination and was not overwritten: " + Path.GetFileName(finalPath));
            }
            try
            {
                foreach (string stagedPath in stagedFiles)
                {
                    string finalPath = Path.Combine(engineDirectory, Path.GetFileName(stagedPath));
                    File.Move(stagedPath, finalPath);
                    installedFiles.Add(finalPath);
                }
            }
            catch
            {
                foreach (string installedPath in installedFiles)
                    File.Delete(installedPath);
                throw;
            }
        }
        finally
        {
            if (Directory.Exists(stageDirectory))
                Directory.Delete(stageDirectory, true);
            if (File.Exists(temporaryArchive))
                File.Delete(temporaryArchive);
        }

        worker.ReportProgress(0, "llama.cpp engine installed to " + Path.GetFileName(engineDirectory) + ".");
    }

    private static HttpWebResponse OpenApprovedEngineResponse(Uri initialUri)
    {
        Uri current = initialUri;
        for (int redirect = 0; redirect <= 5; redirect++)
        {
            if (current.Scheme != Uri.UriSchemeHttps ||
                !String.IsNullOrEmpty(current.UserInfo) ||
                !IsApprovedEngineHost(current.Host))
                throw new WebException("Refusing engine URL or redirect to an unapproved HTTPS host: " + current.Host);

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(current);
            request.AllowAutoRedirect = false;
            request.UserAgent = "PSLM-Installer";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 120000;
            request.Proxy = WebRequest.DefaultWebProxy;

            HttpWebResponse response;
            try
            {
                response = (HttpWebResponse)request.GetResponse();
            }
            catch (WebException ex)
            {
                response = ex.Response as HttpWebResponse;
                if (response == null)
                    throw;
            }

            int status = (int)response.StatusCode;
            if (status >= 300 && status < 400)
            {
                string location = response.Headers[HttpResponseHeader.Location];
                response.Close();
                if (String.IsNullOrEmpty(location) || redirect == 5)
                    throw new WebException("The engine download exceeded the allowed redirect limit.");
                current = new Uri(current, location);
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
            {
                response.Close();
                throw new WebException("Engine download failed with HTTP status " + status + ".");
            }
            return response;
        }
        throw new WebException("The engine download exceeded the allowed redirect limit.");
    }

    private static bool ValidateModelUrl(string value, string checksum)
    {
        Uri uri;
        if (!Uri.TryCreate(value, UriKind.Absolute, out uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !String.IsNullOrEmpty(uri.UserInfo) ||
            !uri.AbsolutePath.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) ||
            !IsApprovedModelHost(uri.Host))
        {
            return false;
        }

        if (checksum.Length == 0)
            return true;
        if (checksum.Length != 64)
            return false;
        foreach (char character in checksum)
        {
            if (!Uri.IsHexDigit(character))
                return false;
        }
        return true;
    }

    private static bool IsApprovedModelHost(string host)
    {
        return String.Equals(host, "huggingface.co", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(host, "cdn-lfs.hf.co", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(host, "cdn-lfs.huggingface.co", StringComparison.OrdinalIgnoreCase) ||
            String.Equals(host, "cas-bridge.xethub.hf.co", StringComparison.OrdinalIgnoreCase);
    }

    private static string ModelFileName(string profile)
    {
        return profile == "cuda" ? "cuda-model.gguf" : "cpu-model.gguf";
    }

    private static void DownloadModel(InstallOptions options, BackgroundWorker worker)
    {
        string runtimeDirectory = Path.Combine(options.Destination, "PSLM_Runtime");
        Directory.CreateDirectory(runtimeDirectory);
        if ((File.GetAttributes(runtimeDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The PSLM_Runtime directory cannot be a symbolic link.");
        string modelsDirectory = Path.Combine(runtimeDirectory, "models");
        Directory.CreateDirectory(modelsDirectory);
        if ((File.GetAttributes(modelsDirectory) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The PSLM_Runtime model directory cannot be a symbolic link.");
        string finalPath = Path.Combine(modelsDirectory, ModelFileName(options.ModelProfile));
        if (File.Exists(finalPath))
            throw new IOException("The target model already exists. Rename or move it before downloading; the installer will not overwrite model files.");

        Uri current = new Uri(options.ModelUrl);
        string tempPath = Path.Combine(modelsDirectory, ".pslm-model-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            worker.ReportProgress(0, "Connecting to the model host...");
            using (Stream output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (HttpWebResponse response = OpenApprovedModelResponse(current))
                using (Stream input = response.GetResponseStream())
                {
                    if (response.ContentLength > 0)
                    {
                        string volume = Path.GetPathRoot(modelsDirectory);
                        DriveInfo drive = new DriveInfo(volume);
                        if (!drive.IsReady || drive.AvailableFreeSpace < response.ContentLength)
                            throw new IOException("There is not enough free disk space for this model download.");
                    }
                    byte[] buffer = new byte[1024 * 1024];
                    int count;
                    long total = 0;
                    while ((count = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, count);
                        total += count;
                        if (total % (64L * 1024L * 1024L) < buffer.Length)
                            worker.ReportProgress(0, "Downloaded " + (total / (1024L * 1024L)) + " MB...");
                    }
                }
            }

            if (!String.IsNullOrEmpty(options.ModelSha256))
            {
                string actual;
                using (SHA256 sha = SHA256.Create())
                using (FileStream stream = File.OpenRead(tempPath))
                {
                    actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                }
                if (!String.Equals(actual, options.ModelSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Model SHA-256 mismatch; the temporary download will be removed.");
            }

            byte[] magic = new byte[4];
            using (FileStream stream = File.OpenRead(tempPath))
            {
                if (stream.Read(magic, 0, magic.Length) != magic.Length ||
                    Encoding.ASCII.GetString(magic) != "GGUF")
                    throw new InvalidDataException("The downloaded file is not a GGUF model.");
            }

            if (File.Exists(finalPath))
                throw new IOException("A model appeared at the destination during download; it was not overwritten.");
            File.Move(tempPath, finalPath);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    private static HttpWebResponse OpenApprovedModelResponse(Uri initialUri)
    {
        Uri current = initialUri;
        for (int redirect = 0; redirect <= 5; redirect++)
        {
            if (current.Scheme != Uri.UriSchemeHttps ||
                !String.IsNullOrEmpty(current.UserInfo) ||
                !IsApprovedModelHost(current.Host))
                throw new WebException("Refusing model URL or redirect to an unapproved HTTPS host: " + current.Host);

            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(current);
            request.AllowAutoRedirect = false;
            request.UserAgent = "PSLM-Installer";
            request.Timeout = 30000;
            request.ReadWriteTimeout = 120000;
            request.Proxy = WebRequest.DefaultWebProxy;

            HttpWebResponse response;
            try
            {
                response = (HttpWebResponse)request.GetResponse();
            }
            catch (WebException ex)
            {
                response = ex.Response as HttpWebResponse;
                if (response == null)
                    throw;
            }

            int status = (int)response.StatusCode;
            if (status >= 300 && status < 400)
            {
                string location = response.Headers[HttpResponseHeader.Location];
                response.Close();
                if (String.IsNullOrEmpty(location) || redirect == 5)
                    throw new WebException("The model download exceeded the allowed redirect limit.");
                current = new Uri(current, location);
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
            {
                status = (int)response.StatusCode;
                response.Close();
                throw new WebException("Model download failed with HTTP status " + status + ".");
            }
            return response;
        }
        throw new WebException("The model download exceeded the allowed redirect limit.");
    }

}
