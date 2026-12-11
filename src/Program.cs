using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace ValorantStretch
{
    internal static class Program
    {
        internal static bool DryRun;
        internal static bool AutoApply;
        internal static bool AutoPrepare;
        internal static bool AutoMonitorDisable;
        internal static bool AutoMonitorEnable;
        internal static bool AutoRestore;

        [STAThread]
        private static void Main(string[] args)
        {
            bool selfTest = HasArg(args, "--self-test");
            bool restoreWatchdog = HasArg(args, "--restore-watchdog");
            string previewPath = GetArgValue(args, "--render-preview");
            string guidePreviewPath = GetArgValue(args, "--render-guide-preview");
            DryRun = HasArg(args, "--dry-run");
            AutoApply = HasArg(args, "--auto-apply");
            AutoPrepare = HasArg(args, "--auto-prepare");
            AutoMonitorDisable = HasArg(args, "--auto-monitor-disable");
            AutoMonitorEnable = HasArg(args, "--auto-monitor-enable");
            AutoRestore = HasArg(args, "--auto-restore");

            if (restoreWatchdog)
            {
                Environment.Exit(DesktopRestoreWatchdog.Run());
                return;
            }

            if (selfTest)
            {
                Environment.Exit(SelfTest.Run());
                return;
            }

            DesktopRestoreWatchdog.CancelExisting();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (!string.IsNullOrEmpty(guidePreviewPath))
            {
                DryRun = true;
                MonitorDeviceInfo sampleMonitor = new MonitorDeviceInfo();
                sampleMonitor.FriendlyName = "Generic Monitor (P275MV PLUS)";
                sampleMonitor.InstanceId = "DISPLAY\\LHC907D\\SAMPLE";
                sampleMonitor.IsDisabled = false;
                Func<MonitorDeviceActionResult> noAction = delegate
                {
                    MonitorDeviceActionResult action = new MonitorDeviceActionResult();
                    action.Device = sampleMonitor;
                    action.Message = "预览模式";
                    return action;
                };
                using (NvidiaSetupGuideForm guide = new NvidiaSetupGuideForm(noAction, noAction, delegate { }, delegate { }, 320, sampleMonitor))
                {
                    guide.Show();
                    Application.DoEvents();
                    Thread.Sleep(300);
                    using (Bitmap bitmap = new Bitmap(guide.Width, guide.Height))
                    {
                        guide.DrawToBitmap(bitmap, new Rectangle(0, 0, guide.Width, guide.Height));
                        string directory = Path.GetDirectoryName(Path.GetFullPath(guidePreviewPath));
                        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                        bitmap.Save(guidePreviewPath, ImageFormat.Png);
                    }
                    guide.Close();
                }
                return;
            }

            if (!string.IsNullOrEmpty(previewPath))
            {
                DryRun = true;
                using (MainForm preview = new MainForm())
                {
                    preview.Show();
                    Application.DoEvents();
                    Thread.Sleep(600);
                    Application.DoEvents();
                    using (Bitmap bitmap = new Bitmap(preview.Width, preview.Height))
                    {
                        preview.DrawToBitmap(bitmap, new Rectangle(0, 0, preview.Width, preview.Height));
                        string directory = Path.GetDirectoryName(Path.GetFullPath(previewPath));
                        if (!Directory.Exists(directory)) Directory.CreateDirectory(directory);
                        bitmap.Save(previewPath, ImageFormat.Png);
                    }
                    preview.Close();
                }
                return;
            }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show(
                    "程序遇到未处理错误：\r\n\r\n" + e.Exception.Message + "\r\n\r\n请点击“恢复原始显示”或按 Ctrl+Alt+R。",
                    "VALORANT 4:3 一键拉伸",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            };

            Application.Run(new MainForm());
        }

        private static bool HasArg(string[] args, string expected)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], expected, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static string GetArgValue(string[] args, string name)
        {
            if (args == null) return string.Empty;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return string.Empty;
        }
    }

    internal static class SelfTest
    {
        internal static int Run()
        {
            List<string> lines = new List<string>();
            bool ok = true;
            lines.Add("VALORANT Stretch self-test");
            lines.Add("Generated: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            lines.Add("OS: " + Environment.OSVersion);
            lines.Add("64-bit process: " + Environment.Is64BitProcess);

            try
            {
                string device = DisplayApi.GetPrimaryDeviceName();
                DisplayMode current = DisplayApi.GetCurrentMode(device);
                List<DisplayMode> modes = DisplayApi.GetSupportedModes(device);
                int preferredFrequency = current.Frequency;
                DisplayMode resolved;
                lines.Add("Primary device: " + device);
                lines.Add("Primary adapter: " + DisplayApi.GetPrimaryDeviceDescription());
                lines.Add("Current mode: " + current);
                lines.Add("Advertised modes: " + modes.Count);
                lines.Add("1280x882 supported: " + DisplayApi.TryResolveMode(modes, 1280, 882, preferredFrequency, out resolved));
                bool finalSupported = DisplayApi.TryResolveMode(modes, 1440, 1080, preferredFrequency, out resolved);
                lines.Add("1440x1080 supported: " + finalSupported);
                int fixedOutput;
                string fixedOutputMessage;
                bool fixedOutputReported = DisplayApi.TryGetCurrentFixedOutput(device, out fixedOutput, out fixedOutputMessage);
                if (finalSupported)
                {
                    if (current.Width == 1440 && current.Height == 1080 && fixedOutputReported && fixedOutput == 1)
                    {
                        lines.Add("1440x1080 fixed-output stretch test: OK (already active)");
                    }
                    else
                    {
                        string stretchMessage;
                        bool stretchTest = DisplayApi.TestStretchedMode(device, resolved, out stretchMessage);
                        lines.Add("1440x1080 fixed-output stretch test: " + (stretchTest ? "OK" : "WARN - " + stretchMessage));
                    }
                }
                lines.Add("Current fixed output: " + fixedOutputMessage + (fixedOutputReported ? "" : " [unconfirmed]"));
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Display API: FAIL - " + ex.Message);
            }

            try
            {
                int scaling;
                string message;
                bool queried = DisplayConfigApi.TryGetPrimaryScaling(out scaling, out message);
                lines.Add("CCD query: " + (queried ? "OK, scaling=" + scaling : "WARN - " + message));
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("CCD query: FAIL - " + ex.Message);
            }

            try
            {
                string layoutMessage;
                bool layoutOk = NvidiaScalingApi.ValidateInteropLayout(out layoutMessage);
                lines.Add("NVAPI interop layout: " + (layoutOk ? "OK - " : "FAIL - ") + layoutMessage);
                if (!layoutOk) ok = false;
                int nvScaling;
                string nvMessage;
                bool nvReported = NvidiaScalingApi.TryGetPrimaryScaling(out nvScaling, out nvMessage);
                lines.Add("NVIDIA scaling query: " + (nvReported ? "OK - " + NvidiaScalingApi.DescribeScaling(nvScaling) : "WARN - " + nvMessage));
                lines.Add("NVIDIA scaling mutation: NOT RUN (read-only self-test)");
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("NVIDIA scaling query: FAIL - " + ex.Message);
                lines.Add("NVIDIA scaling mutation: NOT RUN (read-only self-test)");
            }

            try
            {
                MonitorDeviceInfo monitor;
                string monitorMessage;
                bool monitorFound = MonitorDeviceManager.TryGetPrimaryMonitor(out monitor, out monitorMessage);
                lines.Add(monitorFound
                    ? "Primary monitor mapping: OK - " + monitor.DisplayName + " / " + monitor.InstanceId + " / disabled=" + monitor.IsDisabled
                    : "Primary monitor mapping: WARN - " + monitorMessage);
                lines.Add("Monitor state mutation: NOT RUN (read-only self-test)");
            }
            catch (Exception ex)
            {
                lines.Add("Primary monitor mapping: WARN - " + ex.Message);
                lines.Add("Monitor state mutation: NOT RUN (read-only self-test)");
            }

            try
            {
                string sample = "[/Script/ShooterGame.ShooterGameUserSettings]\r\nResolutionSizeX=1280\r\nResolutionSizeY=882\r\nFullscreenMode=0\r\n";
                string updated = ValorantConfig.UpdateSettingsText(sample, 1920, 1080, 1);
                bool parserOk = updated.IndexOf("\r\nResolutionSizeX=1920\r\nResolutionSizeY=1080\r\nFullscreenMode=1\r\n", StringComparison.Ordinal) >= 0 &&
                                updated.IndexOf("PreferredFullscreenMode=1", StringComparison.Ordinal) >= 0 &&
                                updated.IndexOf("bUseDesktopResolutionForFullscreen=True", StringComparison.Ordinal) >= 0 &&
                                updated.IndexOf("bShouldLetterbox=False", StringComparison.Ordinal) >= 0;
                lines.Add("Tutorial windowed-fullscreen + fill config parser: " + (parserOk ? "OK" : "FAIL"));
                if (!parserOk) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Tutorial windowed-fullscreen + fill config parser: FAIL - " + ex.Message);
            }

            try
            {
                GameDisplayState fullscreenFill = new GameDisplayState();
                fullscreenFill.FullscreenMode = 1;
                fullscreenFill.PreferredFullscreenMode = 1;
                fullscreenFill.Width = 1920;
                fullscreenFill.Height = 1080;
                fullscreenFill.HasLetterbox = true;
                fullscreenFill.Letterbox = false;
                bool fullscreenFillOk = ValorantConfig.MatchesExpectedDisplayState(
                    fullscreenFill, 1, 0, 0, true);
                fullscreenFill.Letterbox = true;
                bool letterboxRejected = !ValorantConfig.MatchesExpectedDisplayState(
                    fullscreenFill, 1, 0, 0, true);
                lines.Add("Windowed-fullscreen + fill preparation state: " +
                          (fullscreenFillOk && letterboxRejected ? "OK" : "FAIL"));
                if (!fullscreenFillOk || !letterboxRejected) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Windowed-fullscreen + fill preparation state: FAIL - " + ex.Message);
            }

            try
            {
                AutomationStateMachine machine = new AutomationStateMachine(9);
                AutomationStateMachine handoffMachine = new AutomationStateMachine(9);
                DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
                bool automationOk = machine.Update(true, false, t0) == AutomationDecision.ApplyBridge &&
                                    machine.Stage == AutomationStage.BridgeActive &&
                                    machine.Update(true, true, t0.AddSeconds(1)) == AutomationDecision.None &&
                                    machine.Stage == AutomationStage.WaitingForTarget &&
                                    machine.Update(true, true, t0.AddSeconds(9)) == AutomationDecision.None &&
                                    machine.Update(true, true, t0.AddSeconds(10)) == AutomationDecision.ApplyTarget &&
                                    machine.Stage == AutomationStage.TargetActive &&
                                    machine.Update(true, false, t0.AddSeconds(11)) == AutomationDecision.None &&
                                    machine.Update(true, false, t0.AddSeconds(15)) == AutomationDecision.RestoreDesktop &&
                                    machine.Stage == AutomationStage.RestoredWaitingForExit &&
                                    machine.Update(true, false, t0.AddSeconds(16)) == AutomationDecision.None &&
                                    machine.Update(false, false, t0.AddSeconds(17)) == AutomationDecision.None &&
                                    machine.Stage == AutomationStage.Idle &&
                                    machine.Update(false, true, t0.AddSeconds(18)) == AutomationDecision.ApplyBridge &&
                                    handoffMachine.Update(true, false, t0) == AutomationDecision.ApplyBridge &&
                                    handoffMachine.Update(false, false, t0.AddSeconds(2)) == AutomationDecision.None &&
                                    handoffMachine.Stage == AutomationStage.BridgeActive &&
                                    handoffMachine.Update(false, true, t0.AddSeconds(3)) == AutomationDecision.None &&
                                    handoffMachine.Stage == AutomationStage.WaitingForTarget;
                lines.Add("Process automation state machine: " + (automationOk ? "OK" : "FAIL"));
                if (!automationOk) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Process automation state machine: FAIL - " + ex.Message);
            }

            try
            {
                BackupRecord backup = new BackupRecord();
                backup.Width = 1920;
                backup.Height = 1080;
                backup.Frequency = 320;
                DisplayMode matchingMode = new DisplayMode();
                matchingMode.Width = 1920;
                matchingMode.Height = 1080;
                matchingMode.Frequency = 320;
                DisplayMode wrongFrequency = new DisplayMode();
                wrongFrequency.Width = 1920;
                wrongFrequency.Height = 1080;
                wrongFrequency.Frequency = 60;
                bool recoveryMatchOk = DesktopRestoreWatchdog.MatchesBackup(matchingMode, backup) &&
                                       !DesktopRestoreWatchdog.MatchesBackup(wrongFrequency, backup);
                lines.Add("Desktop restore watchdog mode matching: " + (recoveryMatchOk ? "OK" : "FAIL"));
                if (!recoveryMatchOk) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Desktop restore watchdog mode matching: FAIL - " + ex.Message);
            }

            string configSelectionProbeRoot = Path.Combine(AppPaths.DataDirectory, "self-test-config-selection");
            try
            {
                if (Directory.Exists(configSelectionProbeRoot)) Directory.Delete(configSelectionProbeRoot, true);
                Directory.CreateDirectory(configSelectionProbeRoot);
                string genericPath = Path.Combine(configSelectionProbeRoot, "generic.ini");
                string accountPath = Path.Combine(configSelectionProbeRoot, "account.ini");
                File.WriteAllText(
                    genericPath,
                    "[/Script/ShooterGame.ShooterGameUserSettings]\r\nResolutionSizeX=1440\r\nResolutionSizeY=1080\r\nLastConfirmedFullscreenMode=0\r\nPreferredFullscreenMode=0\r\nbShouldLetterbox=True\r\n",
                    Encoding.UTF8);
                File.WriteAllText(
                    accountPath,
                    "[/Script/ShooterGame.ShooterGameUserSettings]\r\nResolutionSizeX=1280\r\nResolutionSizeY=882\r\nFullscreenMode=1\r\nPreferredFullscreenMode=1\r\nbShouldLetterbox=False\r\n",
                    Encoding.UTF8);
                List<string> candidates = new List<string>();
                candidates.Add(genericPath);
                candidates.Add(accountPath);
                GameDisplayState selectedState;
                string selectionMessage;
                bool selectionOk = ValorantConfig.TrySelectActiveDisplayState(candidates, out selectedState, out selectionMessage) &&
                                   selectedState != null &&
                                   string.Equals(selectedState.ConfigPath, genericPath, StringComparison.OrdinalIgnoreCase) &&
                                   selectedState.FullscreenMode == 0 && selectedState.HasLetterbox && selectedState.Letterbox;
                lines.Add("VALORANT active config selection: " + (selectionOk ? "OK" : "FAIL - " + selectionMessage));
                if (!selectionOk) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("VALORANT active config selection: FAIL - " + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(configSelectionProbeRoot)) Directory.Delete(configSelectionProbeRoot, true); }
                catch { }
            }

            string installProbeRoot = Path.Combine(AppPaths.DataDirectory, "self-test-game-root");
            try
            {
                if (Directory.Exists(installProbeRoot)) Directory.Delete(installProbeRoot, true);
                string liveProbe = Path.Combine(installProbeRoot, "live");
                Directory.CreateDirectory(liveProbe);
                string executableProbe = Path.Combine(liveProbe, "VALORANT.exe");
                File.WriteAllText(executableProbe, string.Empty);
                string resolvedRoot;
                string resolveMessage;
                bool rootResolved = ValorantConfig.TryResolveProductRoot(installProbeRoot, out resolvedRoot, out resolveMessage) &&
                                    string.Equals(resolvedRoot, installProbeRoot, StringComparison.OrdinalIgnoreCase);
                bool liveResolved = ValorantConfig.TryResolveProductRoot(liveProbe, out resolvedRoot, out resolveMessage) &&
                                    string.Equals(resolvedRoot, installProbeRoot, StringComparison.OrdinalIgnoreCase);
                bool exeResolved = ValorantConfig.TryResolveProductRoot(executableProbe, out resolvedRoot, out resolveMessage) &&
                                   string.Equals(resolvedRoot, installProbeRoot, StringComparison.OrdinalIgnoreCase);
                lines.Add("Game root resolver: " + (rootResolved && liveResolved && exeResolved ? "OK" : "FAIL"));
                if (!rootResolved || !liveResolved || !exeResolved) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Game root resolver: FAIL - " + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(installProbeRoot)) Directory.Delete(installProbeRoot, true); }
                catch { }
            }

            try
            {
                bool nvidiaDetected = DisplayApi.IsNvidiaDisplayAdapter("NVIDIA GeForce RTX 5070") &&
                                      !DisplayApi.IsNvidiaDisplayAdapter("GameViewer Virtual Display Adapter");
                lines.Add("NVIDIA adapter identification: " + (nvidiaDetected ? "OK" : "FAIL"));
                lines.Add("Remote/virtual display blocking: DISABLED");
                if (!nvidiaDetected) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("NVIDIA adapter identification: FAIL - " + ex.Message);
            }

            string probe = Path.Combine(AppPaths.DataDirectory, "write-test-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                Dictionary<string, string> values = new Dictionary<string, string>();
                values["Mode"] = "original";
                KeyValueStore.Write(probe, values);
                bool created = KeyValueStore.Read(probe)["Mode"] == "original";
                values["Mode"] = "updated";
                KeyValueStore.Write(probe, values);
                bool replaced = KeyValueStore.Read(probe)["Mode"] == "updated";
                lines.Add("Local app data write: " + (created && replaced ? "OK" : "FAIL"));
                if (!created || !replaced) ok = false;
            }
            catch (Exception ex)
            {
                ok = false;
                lines.Add("Local app data write: FAIL - " + ex.Message);
            }
            finally
            {
                try { File.Delete(probe); }
                catch { }
            }

            try
            {
                lines.Add("NVIDIA GPU: " + HardwareInfo.GetNvidiaGpuName());
                lines.Add("VALORANT configs found: " + ValorantConfig.FindConfigFiles().Count);
                GameDisplayState liveDisplayState;
                string liveDisplayMessage;
                lines.Add("Current VALORANT display state: " +
                          (ValorantConfig.TryReadActiveDisplayState(out liveDisplayState, out liveDisplayMessage)
                              ? liveDisplayMessage
                              : "NOT READABLE - " + liveDisplayMessage));
                string gameRoot;
                string gameRootSource;
                lines.Add("Game installation: " + (ValorantConfig.TryFindGameInstallation(out gameRoot, out gameRootSource) ? gameRootSource + " - " + gameRoot : "NOT FOUND - " + gameRootSource));
                GameLaunchInfo launchInfo;
                string launchMessage;
                lines.Add("Game launcher: " + (ValorantConfig.TryFindGameLauncher(out launchInfo, out launchMessage) ? launchInfo.FileName : "NOT FOUND - " + launchMessage));
            }
            catch (Exception ex)
            {
                lines.Add("Environment discovery: WARN - " + ex.Message);
            }

            lines.Add("RESULT: " + (ok ? "PASS" : "FAIL"));
            string reportPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "self-test-report.txt");
            File.WriteAllLines(reportPath, lines.ToArray(), new UTF8Encoding(false));
            return ok ? 0 : 1;
        }
    }
}
