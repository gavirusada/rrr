using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace GaviruCamSetup
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool silent = false;
            foreach (string a in args)
            {
                string l = a.ToLowerInvariant();
                if (l == "--silent" || l == "/s" || l == "-s" || l == "--install")
                {
                    silent = true;
                }
            }

            if (silent)
            {
                RunInstallation(null, null, null);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }

        public static string GetInstallDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "Programs", "GaviruCamStudio");
        }

        public static bool RunInstallation(
            Action<int, string> onProgress,
            Action<string> onLog,
            Action<string> onError)
        {
            string installDir = GetInstallDir();
            try
            {
                if (onProgress != null) onProgress(10, "Step 1/5: Stopping old Gaviru Cam instances...");
                if (onLog != null) onLog("[1/5] Preparing directory: " + installDir);
                Directory.CreateDirectory(installDir);

                RunQuiet("taskkill.exe", "/F /IM GaviruCamStudio.exe");
                Thread.Sleep(500);

                if (onProgress != null) onProgress(30, "Step 2/5: Extracting Gaviru E400D Cam Studio App...");
                if (onLog != null) onLog("[2/5] Extracting application files...");

                string tempZip = Path.Combine(Path.GetTempPath(), "GaviruCamPayload_" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    using (Stream resStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
                    {
                        if (resStream == null)
                        {
                            throw new Exception("Embedded application payload not found.");
                        }
                        using (FileStream fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write))
                        {
                            resStream.CopyTo(fs);
                        }
                    }

                    using (ZipArchive archive = ZipFile.OpenRead(tempZip))
                    {
                        foreach (ZipArchiveEntry entry in archive.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string destPath = Path.Combine(installDir, entry.Name);
                            entry.ExtractToFile(destPath, true);
                        }
                    }
                }
                finally
                {
                    try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                }

                string exePath = Path.Combine(installDir, "GaviruCamStudio.exe");
                string icoPath = Path.Combine(installDir, "gaviru-cam.ico");
                string configPath = Path.Combine(installDir, "camera-config.json");

                if (!File.Exists(configPath))
                {
                    string defaultJson =
                        "{\n" +
                        "  \"cameraIp\": \"192.168.1.1\",\n" +
                        "  \"cameraPort\": 15740,\n" +
                        "  \"listenHost\": \"0.0.0.0\",\n" +
                        "  \"listenPort\": 8787,\n" +
                        "  \"autoDiscover\": true\n" +
                        "}\n";
                    File.WriteAllText(configPath, defaultJson, Encoding.UTF8);
                }

                if (onLog != null) onLog("[OK] App installed to " + installDir);

                if (onProgress != null) onProgress(60, "Step 3/5: Configuring Windows Firewall (Ports 8787 & 15740)...");
                if (onLog != null) onLog("[3/5] Allowing Canon PTP/IP (15740) & Studio Port (8787) in Firewall...");
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"Gaviru E400D Cam Studio\"");
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"Gaviru E400D Cam Studio Out\"");
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"Gaviru E400D Cam Studio HTTP\"");
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"Gaviru E400D Cam Studio PTP\"");
                RunQuiet("netsh.exe", "advfirewall firewall delete rule name=\"Gaviru E400D Cam Studio PTP UDP\"");

                RunQuiet("netsh.exe", "advfirewall firewall add rule name=\"Gaviru E400D Cam Studio\" dir=in action=allow program=\"" + exePath + "\" enable=yes profile=any");
                RunQuiet("netsh.exe", "advfirewall firewall add rule name=\"Gaviru E400D Cam Studio Out\" dir=out action=allow program=\"" + exePath + "\" enable=yes profile=any");
                RunQuiet("netsh.exe", "advfirewall firewall add rule name=\"Gaviru E400D Cam Studio HTTP\" dir=in action=allow protocol=TCP localport=8787 profile=any");
                RunQuiet("netsh.exe", "advfirewall firewall add rule name=\"Gaviru E400D Cam Studio PTP\" dir=in action=allow protocol=TCP localport=15740 profile=any");
                RunQuiet("netsh.exe", "advfirewall firewall add rule name=\"Gaviru E400D Cam Studio PTP UDP\" dir=in action=allow protocol=UDP localport=15740,1900 profile=any");
                if (onLog != null) onLog("[OK] Windows Firewall configured cleanly.");

                if (onProgress != null) onProgress(80, "Step 4/5: Creating Desktop & Start Menu App Shortcuts...");
                if (onLog != null) onLog("[4/5] Creating Desktop & Start Menu shortcuts...");
                CreateShortcuts(exePath, installDir, icoPath);
                if (onLog != null) onLog("[OK] Desktop shortcut 'Gaviru E400D Cam Studio' created!");

                if (onProgress != null) onProgress(92, "Step 5/5: Checking Canon Wi-Fi & Launching App...");
                if (onLog != null) onLog("[5/5] Launching Gaviru E400D Cam Studio...");
                TryAutoConnectCanonWifi(onLog);

                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    WorkingDirectory = installDir,
                    UseShellExecute = true
                });

                if (onProgress != null) onProgress(100, "Installation Complete! Gaviru E400D Cam Studio is running.");
                if (onLog != null) onLog("[DONE] Setup completed successfully!");
                return true;
            }
            catch (Exception ex)
            {
                if (onLog != null) onLog("[ERROR] " + ex.Message);
                if (onError != null) onError(ex.Message);
                return false;
            }
        }

        static void TryAutoConnectCanonWifi(Action<string> onLog)
        {
            try
            {
                Process p = new Process();
                p.StartInfo.FileName = "netsh.exe";
                p.StartInfo.Arguments = "wlan show networks";
                p.StartInfo.UseShellExecute = false;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.CreateNoWindow = true;
                p.Start();
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);

                foreach (string rawLine in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = rawLine.Trim();
                    if (line.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) && line.Contains(":"))
                    {
                        string ssid = line.Substring(line.IndexOf(':') + 1).Trim();
                        if (ssid.IndexOf("CANON", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            ssid.IndexOf("EOS", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (onLog != null) onLog("[WIFI] Found Canon Wi-Fi: " + ssid + " — connecting...");
                            RunQuiet("netsh.exe", "wlan connect name=\"" + ssid + "\"");
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        static void CreateShortcuts(string exePath, string workDir, string icoPath)
        {
            string iconLoc = File.Exists(icoPath) ? icoPath + ",0" : "shell32.dll,16";
            string psScript =
                "$ws = New-Object -ComObject WScript.Shell; " +
                "$desk = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Gaviru E400D Cam Studio.lnk'; " +
                "$s1 = $ws.CreateShortcut($desk); " +
                "$s1.TargetPath = '" + EscapePs(exePath) + "'; " +
                "$s1.WorkingDirectory = '" + EscapePs(workDir) + "'; " +
                "$s1.Description = 'Gaviru E400D Cam Studio Pro — Owned by Gaviru Sandeeptha'; " +
                "$s1.IconLocation = '" + EscapePs(iconLoc) + "'; " +
                "$s1.Save(); " +
                "$prog = Join-Path ([Environment]::GetFolderPath('Programs')) 'Gaviru E400D Cam Studio.lnk'; " +
                "$s2 = $ws.CreateShortcut($prog); " +
                "$s2.TargetPath = '" + EscapePs(exePath) + "'; " +
                "$s2.WorkingDirectory = '" + EscapePs(workDir) + "'; " +
                "$s2.Description = 'Gaviru E400D Cam Studio Pro — Owned by Gaviru Sandeeptha'; " +
                "$s2.IconLocation = '" + EscapePs(iconLoc) + "'; " +
                "$s2.Save();";

            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
            RunQuiet("powershell.exe", "-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -EncodedCommand " + encoded);
        }

        static string EscapePs(string input)
        {
            return input.Replace("'", "''");
        }

        static void RunQuiet(string fileName, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using (Process proc = Process.Start(psi))
                {
                    if (proc != null) proc.WaitForExit(8000);
                }
            }
            catch { }
        }
    }

    public class SetupForm : Form
    {
        private ProgressBar progressBar;
        private Label lblStatus;
        private TextBox txtLog;
        private Button btnInstall;
        private Button btnClose;
        private bool installed = false;
        private bool installing = false;

        public SetupForm()
        {
            this.Text = "Gaviru E400D Cam Studio Pro — Setup";
            this.Size = new Size(640, 480);
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(15, 23, 42);
            this.ForeColor = Color.FromArgb(241, 245, 249);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Label lblTitle = new Label
            {
                Text = "Gaviru E400D Cam Studio Pro",
                Font = new Font("Segoe UI", 18, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(28, 22),
                AutoSize = true
            };

            Label lblSub = new Label
            {
                Text = "Canon EOS 4000D Wi-Fi Live View & OBS Studio Suite  •  By Gaviru Sandeeptha",
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(30, 58),
                AutoSize = true
            };

            Label lblPath = new Label
            {
                Text = "Install Location: " + Program.GetInstallDir(),
                Font = new Font("Consolas", 8.5f),
                ForeColor = Color.FromArgb(96, 165, 250),
                Location = new Point(30, 88),
                Size = new Size(570, 20)
            };

            lblStatus = new Label
            {
                Text = "Ready to install Gaviru E400D Cam Studio on this PC.",
                Font = new Font("Segoe UI", 10, FontStyle.Bold),
                ForeColor = Color.FromArgb(110, 231, 183),
                Location = new Point(30, 120),
                Size = new Size(570, 24)
            };

            progressBar = new ProgressBar
            {
                Location = new Point(30, 150),
                Size = new Size(565, 22),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };

            txtLog = new TextBox
            {
                Location = new Point(30, 185),
                Size = new Size(565, 175),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(9, 13, 22),
                ForeColor = Color.FromArgb(203, 213, 225),
                Font = new Font("Consolas", 9f),
                BorderStyle = BorderStyle.FixedSingle
            };
            txtLog.AppendText("Welcome to Gaviru E400D Cam Studio Pro Installer!\r\n");
            txtLog.AppendText("Includes: Standalone Desktop App, Firewall Auto-Fix (8787 & 15740),\r\n");
            txtLog.AppendText("Canon Wi-Fi Auto-Discovery, and Desktop/Start Menu Shortcuts.\r\n\r\n");
            txtLog.AppendText("Click 'Install & Launch App' to begin...\r\n");

            btnInstall = new Button
            {
                Text = "Install & Launch App",
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Location = new Point(30, 378),
                Size = new Size(220, 40),
                Cursor = Cursors.Hand
            };
            btnInstall.FlatAppearance.BorderSize = 0;
            btnInstall.Click += BtnInstall_Click;

            btnClose = new Button
            {
                Text = "Close",
                Font = new Font("Segoe UI", 10f),
                BackColor = Color.FromArgb(30, 41, 59),
                ForeColor = Color.FromArgb(226, 232, 240),
                FlatStyle = FlatStyle.Flat,
                Location = new Point(485, 378),
                Size = new Size(110, 40),
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) => this.Close();

            this.Controls.Add(lblTitle);
            this.Controls.Add(lblSub);
            this.Controls.Add(lblPath);
            this.Controls.Add(lblStatus);
            this.Controls.Add(progressBar);
            this.Controls.Add(txtLog);
            this.Controls.Add(btnInstall);
            this.Controls.Add(btnClose);
        }

        private void BtnInstall_Click(object sender, EventArgs e)
        {
            if (installing) return;
            if (installed)
            {
                this.Close();
                return;
            }

            installing = true;
            btnInstall.Enabled = false;
            btnInstall.Text = "Installing...";

            Thread t = new Thread(() =>
            {
                bool ok = Program.RunInstallation(
                    (pct, msg) =>
                    {
                        if (this.IsHandleCreated)
                        {
                            this.BeginInvoke((Action)(() =>
                            {
                                progressBar.Value = Math.Max(0, Math.Min(100, pct));
                                lblStatus.Text = msg;
                            }));
                        }
                    },
                    (logLine) =>
                    {
                        if (this.IsHandleCreated)
                        {
                            this.BeginInvoke((Action)(() =>
                            {
                                txtLog.AppendText(logLine + "\r\n");
                            }));
                        }
                    },
                    (errMsg) =>
                    {
                        if (this.IsHandleCreated)
                        {
                            this.BeginInvoke((Action)(() =>
                            {
                                lblStatus.ForeColor = Color.FromArgb(248, 113, 113);
                                lblStatus.Text = "Error: " + errMsg;
                            }));
                        }
                    }
                );

                if (this.IsHandleCreated)
                {
                    this.BeginInvoke((Action)(() =>
                    {
                        installing = false;
                        if (ok)
                        {
                            installed = true;
                            btnInstall.Enabled = true;
                            btnInstall.BackColor = Color.FromArgb(16, 185, 129);
                            btnInstall.Text = "Done (Finish)";
                        }
                        else
                        {
                            btnInstall.Enabled = true;
                            btnInstall.Text = "Retry Install";
                        }
                    }));
                }
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
