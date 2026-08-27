using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ValorantStretch
{
    internal sealed class MainForm : Form
    {
        private static readonly string AppVersion = typeof(MainForm).Assembly.GetName().Version.ToString(3);
        private static readonly Color Background = TacticalTheme.Background;
        private static readonly Color Card = TacticalTheme.Surface;
        private static readonly Color CardBorder = TacticalTheme.Border;
        private static readonly Color TextPrimary = TacticalTheme.Text;
        private static readonly Color TextSecondary = TacticalTheme.TextMuted;
        private static readonly Color Accent = TacticalTheme.Success;
        private static readonly Color Warning = TacticalTheme.Warning;
        private static readonly Color Danger = TacticalTheme.Danger;

        private const int BootstrapWidth = 1280;
        private const int BootstrapHeight = 882;
        private const int FinalWidth = 1440;
        private const int FinalHeight = 1080;
        private const int HotkeyId = 0x4343;
        private const int WM_HOTKEY = 0x0312;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_CONTROL = 0x0002;
        private const uint VK_R = 0x52;

        private Label compatibilityHeadline;
        private Label displayLine;
        private Label modeLine;
        private Label bootstrapLine;
        private Label finalLine;
        private Label gameLine;
        private Label monitorLine;
        private Label actionState;
        private Label osInfoValue;
        private Label cpuInfoValue;
        private Label memoryInfoValue;
        private Label driverInfoValue;
        private CheckBox preparedCheck;
        private Button applyButton;
        private Button restoreButton;
        private Button refreshButton;
        private Button nvidiaButton;
        private Button prepareConfigButton;
        private Button selectGameButton;
        private ComboBox targetModeCombo;
        private NumericUpDown delayNumeric;
        private RichTextBox logBox;
        private NvidiaSetupGuideForm nvidiaGuide;
        private StepIndicatorPanel detectionStep;
        private StepIndicatorPanel preparationStep;
        private StepIndicatorPanel executionStep;
        private WindowCaptionButton maximizeButton;

        private string deviceName;
        private DisplayMode currentMode;
        private DisplayMode bootstrapMode;
        private DisplayMode finalMode;
        private bool hasNvidia;
        private bool monitorReady;
        private bool gamePrepared;
        private bool busy;
        private bool automationEnabled;
        private bool automationTransitionBusy;
        private bool closing;
        private bool suppressExitRecovery;
        private bool desktopRecoveryGuardActive;
        private DateTime recoveryGameMissingSince = DateTime.MinValue;
        private DateTime recoveryLastAttempt = DateTime.MinValue;
        private DateTime targetDriftSince = DateTime.MinValue;
        private int targetReapplyCount;
        private MonitorDeviceInfo managedMonitor;
        private System.Windows.Forms.Timer automationTimer;
        private AutomationStateMachine automationState;

        internal MainForm()
        {
            Text = "VALORANT 4:3 — 一键拉伸  v" + AppVersion;
            Icon = BrandAssets.AppIcon;
            BackColor = Background;
            ForeColor = TextPrimary;
            Font = TacticalTheme.BodyFont(10F, FontStyle.Regular);
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(1360, 900);
            MinimumSize = new Size(1180, 780);
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(1);
            KeyPreview = true;
            DoubleBuffered = true;
            BuildInterface();

            targetModeCombo.Text = UserSettings.TargetWidth + "×" + UserSettings.TargetHeight;
            delayNumeric.Value = Math.Max(delayNumeric.Minimum, Math.Min(delayNumeric.Maximum, UserSettings.GameLaunchDelaySeconds));
            targetModeCombo.SelectionChangeCommitted += delegate { CommitTargetSelection(true); };
            targetModeCombo.Validated += delegate { CommitTargetSelection(true); };
            targetModeCombo.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.Enter) return;
                CommitTargetSelection(true);
                e.Handled = true;
                e.SuppressKeyPress = true;
            };
            delayNumeric.ValueChanged += delegate { UserSettings.GameLaunchDelaySeconds = Decimal.ToInt32(delayNumeric.Value); };

            automationTimer = new System.Windows.Forms.Timer();
            automationTimer.Interval = 500;
            automationTimer.Tick += delegate { AutomationTick(); };

            preparedCheck.Checked = UserSettings.ScalingPrepared;
            preparedCheck.CheckedChanged += delegate
            {
                UserSettings.ScalingPrepared = preparedCheck.Checked;
                UpdateActionAvailability();
            };

            Load += delegate
            {
                Log("v" + AppVersion + " 已启动。Ctrl+Alt+R 可随时停止监听并恢复桌面分辨率。", Color.LightGray);
                if (Program.DryRun) Log("当前为干运行模式，不会修改显示器或游戏配置。", Warning);
                RefreshSystemSummary();
                RefreshEnvironment();
                if (Program.AutoMonitorDisable)
                    BeginInvoke((MethodInvoker)delegate { OpenNvidiaSetupAssistant(); InitializeMonitorDevice(); });
                else if (Program.AutoMonitorEnable)
                    BeginInvoke((MethodInvoker)delegate { OpenNvidiaSetupAssistant(); EnableManagedMonitorDevice(); });
                else if (Program.AutoRestore)
                    BeginInvoke((MethodInvoker)delegate { RestoreDesktopOnly(true); });
                else if (Program.AutoApply)
                    BeginInvoke((MethodInvoker)delegate { StartAutomation(); });
                else if (Program.AutoPrepare)
                    BeginInvoke((MethodInvoker)delegate { PrepareGameConfiguration(); });
            };

            FormClosing += HandleFormClosing;
        }

        private void HandleFormClosing(object sender, FormClosingEventArgs e)
        {
            bool wasAutomationEnabled = automationEnabled;
            bool gameRunning = SafeIsShippingGameRunning();
            closing = true;
            desktopRecoveryGuardActive = false;
            if (automationTimer != null) automationTimer.Stop();
            automationEnabled = false;
            UserSettings.AutomationEnabled = false;

            if (suppressExitRecovery || Program.DryRun) return;

            BackupRecord backup = BackupStore.Load();
            bool shouldRestore = wasAutomationEnabled || gameRunning || IsCurrentFlowModeDifferentFromBackup(backup);
            if (shouldRestore && backup != null)
                RestoreDesktopOnly(false, false);

            if (gameRunning && backup != null)
                DesktopRestoreWatchdog.StartHidden();
        }

        private bool IsCurrentFlowModeDifferentFromBackup(BackupRecord backup)
        {
            if (backup == null) return false;
            try
            {
                string currentDevice = string.IsNullOrEmpty(backup.DeviceName) ? DisplayApi.GetPrimaryDeviceName() : backup.DeviceName;
                DisplayMode observed = DisplayApi.GetCurrentMode(currentDevice);
                if (DesktopRestoreWatchdog.MatchesBackup(observed, backup)) return false;
                bool isBridge = bootstrapMode != null && observed.Width == bootstrapMode.Width && observed.Height == bootstrapMode.Height;
                bool isTarget = finalMode != null && observed.Width == finalMode.Width && observed.Height == finalMode.Height;
                return isBridge || isTarget;
            }
            catch
            {
                return false;
            }
        }

        private static bool SafeIsShippingGameRunning()
        {
            try { return ValorantConfig.IsShippingGameRunning(); }
            catch { return false; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterHotKey(Handle, HotkeyId, MOD_CONTROL | MOD_ALT, VK_R);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotKey(Handle, HotkeyId);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                Log("收到 Ctrl+Alt+R 紧急恢复指令。", Warning);
                RestoreDesktopOnly(false);
                return;
            }

            const int WM_NCHITTEST = 0x0084;
            const int HTCLIENT = 1;
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                if (m.Result.ToInt32() == HTCLIENT)
                {
                    long value = m.LParam.ToInt64();
                    Point cursor = PointToClient(new Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF)));
                    const int grip = 6;
                    bool left = cursor.X <= grip;
                    bool right = cursor.X >= ClientSize.Width - grip;
                    bool top = cursor.Y <= grip;
                    bool bottom = cursor.Y >= ClientSize.Height - grip;
                    if (left && top) m.Result = (IntPtr)13;
                    else if (right && top) m.Result = (IntPtr)14;
                    else if (left && bottom) m.Result = (IntPtr)16;
                    else if (right && bottom) m.Result = (IntPtr)17;
                    else if (left) m.Result = (IntPtr)10;
                    else if (right) m.Result = (IntPtr)11;
                    else if (top) m.Result = (IntPtr)12;
                    else if (bottom) m.Result = (IntPtr)15;
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(CardBorder, 1F))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        private void BuildInterface()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.BackColor = Background;
            root.Padding = new Padding(0);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 112F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            Controls.Add(root);

            Panel titleBar = BuildTitleBar();
            root.Controls.Add(titleBar, 0, 0);

            Panel header = new Panel();
            header.Dock = DockStyle.Fill;
            header.Margin = new Padding(0);
            header.BackColor = Background;
            Panel coralBar = new Panel();
            coralBar.BackColor = TacticalTheme.Coral;
            coralBar.Location = new Point(20, 15);
            coralBar.Size = new Size(6, 62);
            header.Controls.Add(coralBar);
            Label ratioMarker = NewLabel("4:3", 12F, FontStyle.Bold, TacticalTheme.Coral);
            ratioMarker.Font = TacticalTheme.MonoFont(12F, FontStyle.Bold);
            ratioMarker.Location = new Point(42, 31);
            ratioMarker.Size = new Size(62, 25);
            ratioMarker.TextAlign = ContentAlignment.MiddleCenter;
            header.Controls.Add(ratioMarker);
            Panel headerDivider = new Panel();
            headerDivider.BackColor = CardBorder;
            headerDivider.Location = new Point(118, 15);
            headerDivider.Size = new Size(1, 76);
            header.Controls.Add(headerDivider);
            Label title = NewLabel("VALORANT 4:3 —", 29F, FontStyle.Bold, TextPrimary);
            title.Font = TacticalTheme.DisplayFont(29F, FontStyle.Bold);
            title.Location = new Point(145, 14);
            title.AutoSize = true;
            header.Controls.Add(title);
            Label chineseTitle = NewLabel("一键拉伸", 24F, FontStyle.Bold, TextPrimary);
            chineseTitle.Font = TacticalTheme.CjkDisplayFont(24F, FontStyle.Bold);
            chineseTitle.Location = new Point(title.Right + 10, 18);
            chineseTitle.AutoSize = true;
            header.Controls.Add(chineseTitle);
            Label subtitle = NewLabel("4:3 GPU 横向填充控制台", 11F, FontStyle.Regular, TextSecondary);
            subtitle.Location = new Point(150, 66);
            subtitle.AutoSize = true;
            header.Controls.Add(subtitle);
            Label buildBadge = NewLabel(Program.DryRun ? "DRY RUN" : "SYSTEM SAFE", 10F, FontStyle.Bold, Program.DryRun ? Warning : TextPrimary);
            buildBadge.AutoSize = false;
            buildBadge.Size = new Size(112, 32);
            buildBadge.TextAlign = ContentAlignment.MiddleCenter;
            buildBadge.BorderStyle = BorderStyle.FixedSingle;
            buildBadge.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            buildBadge.Location = new Point(header.ClientSize.Width - 132, 22);
            header.Controls.Add(buildBadge);
            header.Resize += delegate { buildBadge.Left = Math.Max(830, header.ClientSize.Width - buildBadge.Width - 20); };
            root.Controls.Add(header, 0, 1);

            TableLayoutPanel workspace = new TableLayoutPanel();
            workspace.Dock = DockStyle.Fill;
            workspace.Margin = new Padding(0);
            workspace.Padding = new Padding(20, 0, 20, 8);
            workspace.BackColor = Background;
            workspace.ColumnCount = 3;
            workspace.RowCount = 1;
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112F));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340F));
            workspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.Controls.Add(workspace, 0, 2);

            TableLayoutPanel stepRail = new TableLayoutPanel();
            stepRail.Dock = DockStyle.Fill;
            stepRail.Margin = new Padding(0, 0, 14, 0);
            stepRail.BackColor = Background;
            stepRail.ColumnCount = 1;
            stepRail.RowCount = 3;
            stepRail.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stepRail.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            stepRail.RowStyles.Add(new RowStyle(SizeType.Percent, 33.333F));
            stepRail.RowStyles.Add(new RowStyle(SizeType.Percent, 33.334F));
            detectionStep = NewStep("01", "检测");
            preparationStep = NewStep("02", "准备");
            executionStep = NewStep("03", "执行");
            detectionStep.Margin = new Padding(0, 0, 0, 8);
            preparationStep.Margin = new Padding(0, 0, 0, 8);
            stepRail.Controls.Add(detectionStep, 0, 0);
            stepRail.Controls.Add(preparationStep, 0, 1);
            stepRail.Controls.Add(executionStep, 0, 2);
            workspace.Controls.Add(stepRail, 0, 0);

            TableLayoutPanel mainColumn = new TableLayoutPanel();
            mainColumn.Dock = DockStyle.Fill;
            mainColumn.Margin = new Padding(0, 0, 14, 0);
            mainColumn.BackColor = Background;
            mainColumn.ColumnCount = 1;
            mainColumn.RowCount = 5;
            mainColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            mainColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 198F));
            mainColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 212F));
            mainColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 68F));
            mainColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));
            mainColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            workspace.Controls.Add(mainColumn, 1, 0);

            TacticalPanel detectionCard = NewCard("系统检测");
            detectionCard.Margin = new Padding(0, 0, 0, 8);
            TableLayoutPanel metrics = NewMetricGrid(4);
            displayLine = NewMetricValue();
            modeLine = NewMetricValue();
            bootstrapLine = NewMetricValue();
            finalLine = NewMetricValue();
            AddMetricRow(metrics, 0, "▣", "显示设备", displayLine);
            AddMetricRow(metrics, 1, "□", "当前显示", modeLine);
            AddMetricRow(metrics, 2, "◎", "游戏分辨率", bootstrapLine);
            AddMetricRow(metrics, 3, "◇", "拉伸输出", finalLine);
            detectionCard.Controls.Add(metrics);
            metrics.SendToBack();
            mainColumn.Controls.Add(detectionCard, 0, 0);

            TacticalPanel preparation = NewCard("配置状态");
            preparation.Margin = new Padding(0, 0, 0, 8);
            Label statusIcon = NewLabel("✓", 24F, FontStyle.Bold, Accent);
            statusIcon.Location = new Point(28, 55);
            statusIcon.Size = new Size(48, 48);
            statusIcon.TextAlign = ContentAlignment.MiddleCenter;
            preparation.Controls.Add(statusIcon);
            compatibilityHeadline = NewLabel("正在检测兼容性…", 15F, FontStyle.Bold, TextPrimary);
            compatibilityHeadline.Location = new Point(82, 45);
            compatibilityHeadline.AutoSize = true;
            preparation.Controls.Add(compatibilityHeadline);
            preparedCheck = new CheckBox();
            preparedCheck.Text = "已确认 NVIDIA GPU 全屏缩放";
            preparedCheck.ForeColor = TextPrimary;
            preparedCheck.BackColor = Color.Transparent;
            preparedCheck.FlatStyle = FlatStyle.Flat;
            preparedCheck.FlatAppearance.BorderColor = CardBorder;
            preparedCheck.Location = new Point(82, 89);
            preparedCheck.Size = new Size(330, 28);
            preparedCheck.AccessibleName = "确认已完成 NVIDIA 全屏 GPU 缩放设置";
            preparation.Controls.Add(preparedCheck);
            monitorLine = NewLabel("监视器设备：正在检测…", 8.5F, FontStyle.Regular, TextSecondary);
            monitorLine.Location = new Point(82, 113);
            monitorLine.Size = new Size(430, 20);
            monitorLine.AutoEllipsis = true;
            preparation.Controls.Add(monitorLine);
            gameLine = NewLabel("游戏配置：—", 8.75F, FontStyle.Regular, TextSecondary);
            gameLine.Location = new Point(82, 134);
            gameLine.Size = new Size(430, 20);
            gameLine.AutoEllipsis = true;
            preparation.Controls.Add(gameLine);
            Label targetLabel = NewLabel("目标输出", 8.5F, FontStyle.Regular, TextSecondary);
            targetLabel.Location = new Point(82, 166);
            targetLabel.AutoSize = true;
            preparation.Controls.Add(targetLabel);
            targetModeCombo = new ComboBox();
            targetModeCombo.DropDownStyle = ComboBoxStyle.DropDown;
            targetModeCombo.FlatStyle = FlatStyle.Flat;
            targetModeCombo.BackColor = Color.FromArgb(16, 25, 34);
            targetModeCombo.ForeColor = TextPrimary;
            targetModeCombo.Font = TacticalTheme.MonoFont(9F, FontStyle.Regular);
            targetModeCombo.Location = new Point(151, 160);
            targetModeCombo.Size = new Size(146, 28);
            targetModeCombo.Items.AddRange(new object[] { "1440×1080", "1280×960", "1280×1024", "1280×1080" });
            targetModeCombo.AccessibleName = "目标拉伸分辨率";
            preparation.Controls.Add(targetModeCombo);
            Label delayLabel = NewLabel("进游戏后延迟", 8.5F, FontStyle.Regular, TextSecondary);
            delayLabel.Location = new Point(319, 166);
            delayLabel.AutoSize = true;
            preparation.Controls.Add(delayLabel);
            delayNumeric = new NumericUpDown();
            delayNumeric.Minimum = 3;
            delayNumeric.Maximum = 30;
            delayNumeric.Value = 9;
            delayNumeric.BackColor = Color.FromArgb(16, 25, 34);
            delayNumeric.ForeColor = TextPrimary;
            delayNumeric.BorderStyle = BorderStyle.FixedSingle;
            delayNumeric.Font = TacticalTheme.MonoFont(9F, FontStyle.Regular);
            delayNumeric.Location = new Point(414, 160);
            delayNumeric.Size = new Size(55, 28);
            delayNumeric.TextAlign = HorizontalAlignment.Center;
            delayNumeric.AccessibleName = "进入游戏后切换目标分辨率的延迟秒数";
            preparation.Controls.Add(delayNumeric);
            Label secondsLabel = NewLabel("秒", 8.5F, FontStyle.Regular, TextSecondary);
            secondsLabel.Location = new Point(475, 166);
            secondsLabel.AutoSize = true;
            preparation.Controls.Add(secondsLabel);
            nvidiaButton = NewButton("首次初始化 / NVIDIA", false);
            nvidiaButton.Size = new Size(216, 44);
            nvidiaButton.Location = new Point(preparation.ClientSize.Width - 234, 66);
            nvidiaButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            nvidiaButton.Click += delegate { OpenNvidiaSetupAssistant(); };
            preparation.Controls.Add(nvidiaButton);
            preparation.Resize += delegate
            {
                nvidiaButton.Left = Math.Max(405, preparation.ClientSize.Width - nvidiaButton.Width - 18);
                monitorLine.Width = Math.Max(230, nvidiaButton.Left - monitorLine.Left - 16);
                gameLine.Width = Math.Max(230, preparation.ClientSize.Width - gameLine.Left - 18);
            };
            mainColumn.Controls.Add(preparation, 0, 1);

            applyButton = NewButton("启动自动拉伸监听（然后启动游戏）", true);
            applyButton.Dock = DockStyle.Fill;
            applyButton.Margin = new Padding(0, 0, 0, 8);
            applyButton.AccessibleDescription = "监听无畏契约启动：先切换 1280×882，检测到游戏进程并等待设定秒数后切换目标拉伸分辨率，退出时恢复桌面";
            applyButton.Click += delegate { ToggleAutomation(); };
            mainColumn.Controls.Add(applyButton, 0, 2);

            TableLayoutPanel secondaryActions = new TableLayoutPanel();
            secondaryActions.Dock = DockStyle.Fill;
            secondaryActions.Margin = new Padding(0, 0, 0, 8);
            secondaryActions.BackColor = Background;
            secondaryActions.ColumnCount = 4;
            secondaryActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            secondaryActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            secondaryActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            secondaryActions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
            restoreButton = NewButton("↶  恢复桌面", false);
            restoreButton.Dock = DockStyle.Fill;
            restoreButton.Margin = new Padding(0, 0, 6, 0);
            restoreButton.Click += delegate { RestoreDesktopOnly(true); };
            secondaryActions.Controls.Add(restoreButton, 0, 0);
            refreshButton = NewButton("⟳  重新检测", false);
            refreshButton.Dock = DockStyle.Fill;
            refreshButton.Margin = new Padding(0, 0, 6, 0);
            refreshButton.Click += delegate { RefreshEnvironment(); };
            secondaryActions.Controls.Add(refreshButton, 1, 0);
            nvidiaButton.TabIndex = 4;
            selectGameButton = NewButton("□  选择游戏目录", false);
            selectGameButton.Dock = DockStyle.Fill;
            selectGameButton.Margin = new Padding(0, 0, 6, 0);
            selectGameButton.AccessibleDescription = "自动发现失败时，选择包含 live 文件夹的 VALORANT 产品目录";
            selectGameButton.Click += delegate { SelectGameDirectory(); };
            secondaryActions.Controls.Add(selectGameButton, 2, 0);
            prepareConfigButton = NewButton("◇  一次性准备游戏", false);
            prepareConfigButton.Dock = DockStyle.Fill;
            prepareConfigButton.Margin = new Padding(0);
            prepareConfigButton.AccessibleDescription = "游戏关闭时按教程预置原始分辨率、全屏窗口和填充；首次准备一次即可";
            prepareConfigButton.Click += delegate { PrepareGameConfiguration(); };
            secondaryActions.Controls.Add(prepareConfigButton, 3, 0);
            mainColumn.Controls.Add(secondaryActions, 0, 3);

            TacticalPanel logCard = NewCard("操作记录");
            logCard.Margin = new Padding(0);
            Button clearLog = NewButton("清空日志", false);
            clearLog.Size = new Size(92, 30);
            clearLog.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            clearLog.Location = new Point(logCard.ClientSize.Width - 106, 8);
            clearLog.Font = TacticalTheme.BodyFont(8.5F, FontStyle.Regular);
            clearLog.Click += delegate
            {
                logBox.Clear();
                OperationLog.Append("Cleared log view");
            };
            logCard.Controls.Add(clearLog);
            logBox = new RichTextBox();
            logBox.ReadOnly = true;
            logBox.BorderStyle = BorderStyle.None;
            logBox.BackColor = Color.FromArgb(14, 22, 30);
            logBox.ForeColor = TextSecondary;
            logBox.Font = TacticalTheme.MonoFont(8.5F, FontStyle.Regular);
            logBox.Location = new Point(18, 42);
            logBox.Size = new Size(logCard.ClientSize.Width - 36, logCard.ClientSize.Height - 54);
            logBox.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            logBox.AccessibleName = "操作记录";
            logCard.Controls.Add(logBox);
            logCard.Resize += delegate { clearLog.Left = Math.Max(100, logCard.ClientSize.Width - clearLog.Width - 14); };
            mainColumn.Controls.Add(logCard, 0, 4);

            TableLayoutPanel sideColumn = new TableLayoutPanel();
            sideColumn.Dock = DockStyle.Fill;
            sideColumn.Margin = new Padding(0);
            sideColumn.BackColor = Background;
            sideColumn.ColumnCount = 1;
            sideColumn.RowCount = 2;
            sideColumn.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            sideColumn.RowStyles.Add(new RowStyle(SizeType.Absolute, 310F));
            sideColumn.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            workspace.Controls.Add(sideColumn, 2, 0);

            TacticalPanel systemCard = NewCard("系统信息");
            systemCard.Margin = new Padding(0, 0, 0, 10);
            TableLayoutPanel systemGrid = NewSystemGrid();
            osInfoValue = NewSystemValue();
            cpuInfoValue = NewSystemValue();
            memoryInfoValue = NewSystemValue();
            driverInfoValue = NewSystemValue();
            AddSystemRow(systemGrid, 0, "操作系统", osInfoValue);
            AddSystemRow(systemGrid, 1, "CPU", cpuInfoValue);
            AddSystemRow(systemGrid, 2, "内存", memoryInfoValue);
            AddSystemRow(systemGrid, 3, "驱动版本", driverInfoValue);
            systemCard.Controls.Add(systemGrid);
            systemGrid.SendToBack();
            sideColumn.Controls.Add(systemCard, 0, 0);

            TacticalPanel noticeCard = NewCard("注意事项");
            noticeCard.Margin = new Padding(0);
            Label warningIcon = NewLabel("△", 25F, FontStyle.Bold, Warning);
            warningIcon.Location = new Point(25, 53);
            warningIcon.Size = new Size(38, 40);
            warningIcon.TextAlign = ContentAlignment.MiddleCenter;
            noticeCard.Controls.Add(warningIcon);
            Label notice = NewLabel(
                "切换分辨率时屏幕会短暂黑屏。\r\n若显示异常，请按 Ctrl + Alt + R。\r\n日常恢复不会撤销首次准备。",
                9F,
                FontStyle.Regular,
                TextSecondary);
            notice.Location = new Point(68, 56);
            notice.Size = new Size(220, 78);
            noticeCard.Controls.Add(notice);
            actionState = NewLabel("等待检测", 10F, FontStyle.Bold, TextSecondary);
            actionState.Location = new Point(68, 151);
            actionState.Size = new Size(210, 28);
            noticeCard.Controls.Add(actionState);
            sideColumn.Controls.Add(noticeCard, 0, 1);

            Panel footer = new Panel();
            footer.Dock = DockStyle.Fill;
            footer.Margin = new Padding(0);
            footer.BackColor = Background;
            Panel footerLine = new Panel();
            footerLine.BackColor = CardBorder;
            footerLine.Dock = DockStyle.Top;
            footerLine.Height = 1;
            footer.Controls.Add(footerLine);
            Label recoveryIcon = NewLabel("△", 18F, FontStyle.Bold, TacticalTheme.Coral);
            recoveryIcon.Location = new Point(20, 8);
            recoveryIcon.Size = new Size(28, 28);
            recoveryIcon.TextAlign = ContentAlignment.MiddleCenter;
            footer.Controls.Add(recoveryIcon);
            Label recovery = NewLabel("紧急恢复", 9F, FontStyle.Regular, TextPrimary);
            recovery.Location = new Point(53, 12);
            recovery.AutoSize = true;
            footer.Controls.Add(recovery);
            Label shortcut = NewLabel("Ctrl + Alt + R", 9F, FontStyle.Bold, TacticalTheme.Coral);
            shortcut.Font = TacticalTheme.MonoFont(9F, FontStyle.Bold);
            shortcut.Location = new Point(122, 12);
            shortcut.AutoSize = true;
            footer.Controls.Add(shortcut);
            Label path = NewLabel("配置与日志位置：%LOCALAPPDATA%\\ValorantStretch", 8.5F, FontStyle.Regular, TextSecondary);
            path.Location = new Point(275, 13);
            path.AutoSize = true;
            footer.Controls.Add(path);
            Label stripes = NewLabel("/////", 15F, FontStyle.Bold, CardBorder);
            stripes.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            stripes.Location = new Point(1084, 8);
            stripes.AutoSize = true;
            footer.Controls.Add(stripes);
            footer.Resize += delegate { stripes.Left = Math.Max(700, footer.ClientSize.Width - stripes.Width - 22); };
            root.Controls.Add(footer, 0, 3);
        }

        private Panel BuildTitleBar()
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Fill;
            bar.Margin = new Padding(0);
            bar.BackColor = Background;
            Panel line = new Panel();
            line.BackColor = CardBorder;
            line.Dock = DockStyle.Bottom;
            line.Height = 1;
            bar.Controls.Add(line);

            PictureBox mark = new PictureBox();
            mark.Location = new Point(14, 8);
            mark.Size = new Size(24, 24);
            mark.BackColor = Color.Transparent;
            mark.Image = BrandAssets.LogoImage;
            mark.SizeMode = PictureBoxSizeMode.Zoom;
            mark.AccessibleName = "VALORANT 标志";
            bar.Controls.Add(mark);
            Label caption = NewLabel("VALORANT 4:3 — 一键拉伸", 9.5F, FontStyle.Regular, TextSecondary);
            caption.Location = new Point(48, 10);
            caption.AutoSize = true;
            bar.Controls.Add(caption);

            WindowCaptionButton minimize = NewCaptionButton("—", false);
            minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
            maximizeButton = NewCaptionButton("□", false);
            maximizeButton.Click += delegate { ToggleMaximize(); };
            WindowCaptionButton close = NewCaptionButton("×", true);
            close.Click += delegate { Close(); };
            bar.Controls.Add(minimize);
            bar.Controls.Add(maximizeButton);
            bar.Controls.Add(close);
            bar.Resize += delegate
            {
                close.Location = new Point(bar.ClientSize.Width - 46, 0);
                maximizeButton.Location = new Point(bar.ClientSize.Width - 92, 0);
                minimize.Location = new Point(bar.ClientSize.Width - 138, 0);
            };

            RegisterTitleDrag(bar);
            RegisterTitleDrag(mark);
            RegisterTitleDrag(caption);
            bar.DoubleClick += delegate { ToggleMaximize(); };
            return bar;
        }

        private WindowCaptionButton NewCaptionButton(string text, bool closeAction)
        {
            WindowCaptionButton button = new WindowCaptionButton();
            button.Text = text;
            button.CloseAction = closeAction;
            button.Size = new Size(46, 39);
            return button;
        }

        private void RegisterTitleDrag(Control control)
        {
            control.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, 0x00A1, (IntPtr)0x0002, IntPtr.Zero);
            };
        }

        private void ToggleMaximize()
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            if (maximizeButton != null)
                maximizeButton.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";
        }

        private TacticalPanel NewCard(string title)
        {
            TacticalPanel panel = new TacticalPanel();
            panel.Dock = DockStyle.Fill;
            panel.AccentCorner = true;
            Label titleLabel = NewLabel(title, 11F, FontStyle.Bold, TextPrimary);
            titleLabel.Location = new Point(42, 11);
            titleLabel.AutoSize = true;
            panel.Controls.Add(titleLabel);
            panel.ControlAdded += delegate { titleLabel.BringToFront(); };
            return panel;
        }

        private StepIndicatorPanel NewStep(string number, string caption)
        {
            StepIndicatorPanel step = new StepIndicatorPanel();
            step.Dock = DockStyle.Fill;
            step.StepNumber = number;
            step.Caption = caption;
            return step;
        }

        private Label NewLabel(string text, float size, FontStyle style, Color color)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = TacticalTheme.BodyFont(size, style);
            label.ForeColor = color;
            label.BackColor = Color.Transparent;
            return label;
        }

        private Label NewMetricValue()
        {
            Label label = NewLabel("—", 9F, FontStyle.Regular, TextSecondary);
            label.Font = TacticalTheme.MonoFont(9F, FontStyle.Regular);
            label.Dock = DockStyle.Fill;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.AutoEllipsis = true;
            return label;
        }

        private TableLayoutPanel NewMetricGrid(int rows)
        {
            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Bottom;
            grid.Height = 151;
            grid.Margin = new Padding(0);
            grid.Padding = new Padding(18, 0, 18, 8);
            grid.BackColor = Color.Transparent;
            grid.ColumnCount = 3;
            grid.RowCount = rows;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 32F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < rows; i++)
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F / rows));
            return grid;
        }

        private void AddMetricRow(TableLayoutPanel grid, int row, string icon, string name, Label value)
        {
            Label iconLabel = NewLabel(icon, 12F, FontStyle.Regular, TextSecondary);
            iconLabel.Dock = DockStyle.Fill;
            iconLabel.TextAlign = ContentAlignment.MiddleCenter;
            Label nameLabel = NewLabel(name, 9.5F, FontStyle.Regular, TextSecondary);
            nameLabel.Dock = DockStyle.Fill;
            nameLabel.TextAlign = ContentAlignment.MiddleLeft;
            grid.Controls.Add(iconLabel, 0, row);
            grid.Controls.Add(nameLabel, 1, row);
            grid.Controls.Add(value, 2, row);
        }

        private TableLayoutPanel NewSystemGrid()
        {
            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Bottom;
            grid.Height = 254;
            grid.Margin = new Padding(0);
            grid.Padding = new Padding(20, 0, 16, 10);
            grid.BackColor = Color.Transparent;
            grid.ColumnCount = 2;
            grid.RowCount = 4;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100F));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 4; i++)
                grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            return grid;
        }

        private Label NewSystemValue()
        {
            Label value = NewLabel("—", 8.25F, FontStyle.Regular, TextSecondary);
            value.Font = TacticalTheme.MonoFont(8.25F, FontStyle.Regular);
            value.Dock = DockStyle.Fill;
            value.TextAlign = ContentAlignment.MiddleLeft;
            value.AutoEllipsis = true;
            return value;
        }

        private void AddSystemRow(TableLayoutPanel grid, int row, string name, Label value)
        {
            Label nameLabel = NewLabel(name, 9F, FontStyle.Regular, TextSecondary);
            nameLabel.Dock = DockStyle.Fill;
            nameLabel.TextAlign = ContentAlignment.MiddleLeft;
            grid.Controls.Add(nameLabel, 0, row);
            grid.Controls.Add(value, 1, row);
        }

        private Button NewButton(string text, bool primary)
        {
            TacticalButton button = new TacticalButton();
            button.Text = text;
            button.PrimaryAction = primary;
            button.Font = primary
                ? TacticalTheme.CjkDisplayFont(13F, FontStyle.Bold)
                : TacticalTheme.BodyFont(9.25F, FontStyle.Bold);
            return button;
        }

        private void RefreshSystemSummary()
        {
            if (osInfoValue != null) osInfoValue.Text = HardwareInfo.GetOperatingSystemSummary();
            if (cpuInfoValue != null) cpuInfoValue.Text = HardwareInfo.GetProcessorSummary();
            if (memoryInfoValue != null) memoryInfoValue.Text = HardwareInfo.GetMemorySummary();
            if (driverInfoValue != null) driverInfoValue.Text = HardwareInfo.GetNvidiaDriverVersion();
        }

        private void RefreshEnvironment()
        {
            if (busy) return;
            try
            {
                int targetWidth;
                int targetHeight;
                string targetError;
                if (!TryReadTargetSelection(out targetWidth, out targetHeight, out targetError))
                {
                    targetWidth = UserSettings.TargetWidth;
                    targetHeight = UserSettings.TargetHeight;
                    targetModeCombo.Text = targetWidth + "×" + targetHeight;
                    Log(targetError + " 已恢复为上次保存的目标分辨率。", Warning);
                }
                deviceName = DisplayApi.GetPrimaryDeviceName();
                currentMode = DisplayApi.GetCurrentMode(deviceName);
                List<DisplayMode> modes = DisplayApi.GetSupportedModes(deviceName);
                DisplayApi.TryResolveMode(modes, BootstrapWidth, BootstrapHeight, currentMode.Frequency, out bootstrapMode);
                int targetFrequency = bootstrapMode == null ? currentMode.Frequency : bootstrapMode.Frequency;
                DisplayApi.TryResolveMode(modes, targetWidth, targetHeight, targetFrequency, out finalMode);
                string gpu = HardwareInfo.GetNvidiaGpuName();
                hasNvidia = !string.IsNullOrEmpty(gpu);
                int configs = ValorantConfig.FindConfigFiles().Count;
                string installationRoot;
                string installationSource;
                bool installationFound = ValorantConfig.TryFindGameInstallation(out installationRoot, out installationSource);

                string displayDescription = DisplayApi.GetPrimaryDeviceDescription();
                bool ready = hasNvidia && bootstrapMode != null && finalMode != null;
                displayLine.Text = hasNvidia ? gpu : displayDescription;
                if (!hasNvidia)
                    displayLine.Text = displayDescription + " / 未检测到 NVIDIA GPU";
                else if (!string.Equals(displayDescription, gpu, StringComparison.OrdinalIgnoreCase))
                    displayLine.Text = gpu + " / " + displayDescription;
                displayLine.ForeColor = hasNvidia ? TextSecondary : Danger;
                modeLine.Text = currentMode == null ? "未检测到" : currentMode.ToString();
                bootstrapLine.Text = bootstrapMode == null
                    ? "1280×882 / 未检测到"
                    : bootstrapMode.ToString();
                bootstrapLine.ForeColor = bootstrapMode == null ? Warning : TextSecondary;
                finalLine.Text = finalMode == null
                    ? targetWidth + "×" + targetHeight + " / 未检测到"
                    : finalMode.ToString();
                finalLine.ForeColor = finalMode == null ? Warning : TextSecondary;
                IntPtr runningGameWindow;
                string runningGameMessage;
                bool gameRunning = ValorantConfig.TryGetRunningGameWindow(out runningGameWindow, out runningGameMessage);
                string productName = installationFound ? Path.GetFileName(installationRoot.TrimEnd(Path.DirectorySeparatorChar)) : string.Empty;
                GameDisplayState preparedState;
                string preparedStateMessage;
                gamePrepared = ValorantConfig.TryReadActiveDisplayState(out preparedState, out preparedStateMessage) &&
                               ValorantConfig.MatchesExpectedDisplayState(
                                   preparedState,
                                   1,
                                   0,
                                   0,
                                   true);
                if (installationFound && configs > 0)
                    gameLine.Text = (gamePrepared ? "全屏窗口 + 填充已准备" : "将自动准备全屏窗口 + 填充") + "；" +
                                    (gameRunning ? "游戏运行中" : "游戏未运行") + " / " + productName;
                else if (installationFound)
                    gameLine.Text = "已定位 " + productName + "（" + installationSource + "）；请先启动一次游戏生成配置";
                else if (configs > 0)
                    gameLine.Text = "找到 " + configs + " 个配置，但未定位安装目录；可点击“选择游戏目录”";
                else
                    gameLine.Text = "未找到游戏安装；请点击“选择游戏目录”指定产品目录或 live 文件夹";

                gameLine.ForeColor = gamePrepared ? Accent : Warning;

                if (bootstrapMode == null)
                    Log("未检测到 1280×882。请先在 NVIDIA 控制面板创建这个自定义分辨率。", Warning);
                if (finalMode == null)
                    Log("未检测到 " + targetWidth + "×" + targetHeight + "。请在 NVIDIA 控制面板添加或测试该目标分辨率。", Warning);
                if (!hasNvidia)
                    Log("未检测到 NVIDIA 显卡，本工具不会对其他显卡强行应用。", Danger);
                if (installationFound)
                    Log("游戏安装定位：" + installationSource + " / " + installationRoot, TextSecondary);
                else
                    Log("未自动找到 VALORANT 安装目录；请使用“选择游戏目录”指定一次，程序会保存并复用。", Warning);
                if (configs == 0)
                    Log("未找到 VALORANT 配置；请先启动一次游戏生成配置。", Warning);
                else if (!gamePrepared)
                    Log("游戏尚未处于教程要求的“原始分辨率 + 全屏窗口 + 填充”；启动监听时会自动准备，也可先点击“一次性准备游戏”。", Warning);

                RefreshMonitorStatus(false);

                RefreshSystemSummary();
                UpdateActionAvailability();
                Log("兼容性检测完成。", ready ? Accent : TextSecondary);
            }
            catch (Exception ex)
            {
                compatibilityHeadline.Text = "●  检测失败";
                compatibilityHeadline.ForeColor = Danger;
                displayLine.Text = ex.Message;
                applyButton.Enabled = false;
                actionState.Text = "检测失败";
                actionState.ForeColor = Danger;
                Log("检测失败：" + ex.Message, Danger);
            }
        }

        private void UpdateActionAvailability()
        {
            bool compatible = hasNvidia && bootstrapMode != null && finalMode != null;
            bool ready = compatible && monitorReady && preparedCheck.Checked;
            applyButton.Enabled = !busy && (automationEnabled || Program.DryRun || ready);
            applyButton.Text = automationEnabled
                ? "停止监听并恢复桌面"
                : "启动自动拉伸监听（然后启动游戏）";
            restoreButton.Enabled = !busy && (automationEnabled || BackupStore.Exists() || Program.DryRun);
            refreshButton.Enabled = !busy && !automationEnabled;
            nvidiaButton.Enabled = !busy && !automationEnabled;
            if (selectGameButton != null) selectGameButton.Enabled = !busy && !automationEnabled;
            if (prepareConfigButton != null) prepareConfigButton.Enabled = !busy && !automationEnabled;
            if (targetModeCombo != null) targetModeCombo.Enabled = !busy && !automationEnabled;
            if (delayNumeric != null) delayNumeric.Enabled = !busy && !automationEnabled;

            if (busy)
            {
                actionState.Text = "正在执行…";
                actionState.ForeColor = Warning;
                compatibilityHeadline.Text = "正在应用显示配置";
                compatibilityHeadline.ForeColor = Warning;
            }
            else if (automationEnabled)
            {
                AutomationStage stage = automationState == null ? AutomationStage.Idle : automationState.Stage;
                if (stage == AutomationStage.TargetActive)
                {
                    actionState.Text = "拉伸运行中 / TARGET";
                    actionState.ForeColor = Accent;
                    compatibilityHeadline.Text = "目标分辨率已生效";
                    compatibilityHeadline.ForeColor = Accent;
                }
                else if (stage == AutomationStage.WaitingForTarget)
                {
                    int remaining = automationState.GetRemainingDelaySeconds(DateTime.Now);
                    actionState.Text = "检测到游戏 / " + remaining + " 秒";
                    actionState.ForeColor = Warning;
                    compatibilityHeadline.Text = "正在等待游戏稳定";
                    compatibilityHeadline.ForeColor = Warning;
                }
                else if (stage == AutomationStage.BridgeActive)
                {
                    actionState.Text = "1280×882 中转已生效";
                    actionState.ForeColor = Warning;
                    compatibilityHeadline.Text = "等待游戏主进程";
                    compatibilityHeadline.ForeColor = Warning;
                }
                else
                {
                    actionState.Text = "监听中 / 等待启动";
                    actionState.ForeColor = Accent;
                    compatibilityHeadline.Text = "自动拉伸监听已开启";
                    compatibilityHeadline.ForeColor = Accent;
                }
            }
            else if (!monitorReady)
            {
                actionState.Text = "等待禁用监视器";
                actionState.ForeColor = Warning;
                compatibilityHeadline.Text = "缺少视频第一步";
                compatibilityHeadline.ForeColor = Warning;
            }
            else if (!preparedCheck.Checked)
            {
                actionState.Text = "等待首次准备";
                actionState.ForeColor = Warning;
                compatibilityHeadline.Text = compatible ? "等待确认 GPU 缩放" : "还需要完成准备";
                compatibilityHeadline.ForeColor = Warning;
            }
            else if (!gamePrepared)
            {
                actionState.Text = "将自动准备游戏";
                actionState.ForeColor = Warning;
                compatibilityHeadline.Text = "可直接启动监听";
                compatibilityHeadline.ForeColor = Warning;
            }
            else if (compatible)
            {
                actionState.Text = "已就绪 / READY";
                actionState.ForeColor = Accent;
                compatibilityHeadline.Text = "准备完成";
                compatibilityHeadline.ForeColor = Accent;
            }
            else
            {
                actionState.Text = "模式不可用";
                actionState.ForeColor = Danger;
                compatibilityHeadline.Text = "还需要完成准备";
                compatibilityHeadline.ForeColor = Danger;
            }

            if (detectionStep != null)
            {
                detectionStep.Completed = compatible;
                preparationStep.Completed = ready && gamePrepared;
                executionStep.Completed = automationEnabled && automationState != null && automationState.Stage == AutomationStage.TargetActive;
                detectionStep.Active = !busy && !compatible;
                preparationStep.Active = !busy && !automationEnabled && (!monitorReady || !preparedCheck.Checked || !gamePrepared);
                executionStep.Active = busy || automationEnabled || ready;
            }
        }

        private bool TryReadTargetSelection(out int width, out int height, out string message)
        {
            width = 0;
            height = 0;
            string text = targetModeCombo == null ? string.Empty : (targetModeCombo.Text ?? string.Empty).Trim();
            text = text.Replace('X', '×').Replace('x', '×').Replace(" ", string.Empty);
            string[] parts = text.Split('×');
            if (parts.Length != 2 || !int.TryParse(parts[0], out width) || !int.TryParse(parts[1], out height) ||
                width < 640 || width > 7680 || height < 480 || height > 4320)
            {
                message = "目标分辨率格式无效，请输入如 1440×1080。";
                return false;
            }
            message = width + "×" + height;
            return true;
        }

        private void CommitTargetSelection(bool refresh)
        {
            int width;
            int height;
            string message;
            if (!TryReadTargetSelection(out width, out height, out message))
            {
                MessageBox.Show(message, "目标分辨率无效", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                targetModeCombo.Text = UserSettings.TargetWidth + "×" + UserSettings.TargetHeight;
                return;
            }
            UserSettings.TargetWidth = width;
            UserSettings.TargetHeight = height;
            targetModeCombo.Text = width + "×" + height;
            if (refresh && !busy && !automationEnabled) RefreshEnvironment();
        }

        private void RefreshMonitorStatus(bool writeLog)
        {
            managedMonitor = null;
            monitorReady = false;
            string message;
            string savedInstanceId = UserSettings.ManagedMonitorInstanceId;
            if (!string.IsNullOrEmpty(savedInstanceId) &&
                MonitorDeviceManager.TryGetByInstanceId(savedInstanceId, out managedMonitor, out message))
            {
                monitorReady = managedMonitor.IsDisabled;
            }
            else
            {
                MonitorDeviceInfo currentMonitor;
                if (MonitorDeviceManager.TryGetPrimaryMonitor(out currentMonitor, out message))
                    managedMonitor = currentMonitor;
            }

            if (monitorLine != null)
            {
                if (managedMonitor == null)
                {
                    monitorLine.Text = "监视器设备：未初始化 / 无法唯一识别";
                    monitorLine.ForeColor = Danger;
                }
                else
                {
                    monitorLine.Text = "监视器设备：" + (managedMonitor.IsDisabled ? "已禁用 / " : "未禁用 / ") + managedMonitor.DisplayName;
                    monitorLine.ForeColor = managedMonitor.IsDisabled ? Accent : Warning;
                }
            }

            if (nvidiaGuide != null && !nvidiaGuide.IsDisposed)
                nvidiaGuide.SetMonitorStatus(managedMonitor);
            if (writeLog)
                Log(managedMonitor == null ? message : (monitorReady ? "视频第一步已确认：监视器设备处于禁用状态。" : "监视器设备尚未禁用。"), monitorReady ? Accent : Warning);
        }

        private void SelectGameDirectory()
        {
            if (busy) return;
            using (FolderBrowserDialog dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择《无畏契约》产品目录（里面应包含 live 文件夹），也可以直接选择 live 文件夹。";
                dialog.ShowNewFolderButton = false;

                string savedRoot;
                string savedMessage;
                if (ValorantConfig.TryResolveProductRoot(UserSettings.CustomGameRoot, out savedRoot, out savedMessage))
                    dialog.SelectedPath = savedRoot;
                else
                {
                    string detectedRoot;
                    string detectedSource;
                    if (ValorantConfig.TryFindGameInstallation(out detectedRoot, out detectedSource))
                        dialog.SelectedPath = detectedRoot;
                }

                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                string productRoot;
                string validationMessage;
                if (!ValorantConfig.TryResolveProductRoot(dialog.SelectedPath, out productRoot, out validationMessage))
                {
                    MessageBox.Show(
                        validationMessage +
                        "\r\n\r\n有效示例：\r\nX:\\WeGameApps\\rail_apps\\无畏契约(2001715)\r\nX:\\WeGameApps\\rail_apps\\无畏契约(2001715)\\live",
                        "游戏目录无效",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    Log("用户选择的游戏目录无效：" + dialog.SelectedPath, Warning);
                    return;
                }

                UserSettings.CustomGameRoot = productRoot;
                Log("已保存游戏目录：" + productRoot, Accent);
                OperationLog.Append("Selected game root: " + productRoot);
                RefreshEnvironment();
                MessageBox.Show(
                    validationMessage + "\r\n\r\n以后程序会优先使用这个目录；移动或重装游戏后可重新选择。",
                    "游戏目录已保存",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }

        private void PrepareGameConfiguration()
        {
            if (busy) return;
            if (!Program.DryRun && !IsAdministrator())
            {
                try
                {
                    ProcessStartInfo elevated = new ProcessStartInfo();
                    elevated.FileName = Application.ExecutablePath;
                    elevated.Arguments = "--auto-prepare";
                    elevated.UseShellExecute = true;
                    elevated.Verb = "runas";
                    Process.Start(elevated);
                    suppressExitRecovery = true;
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "写入国服安装目录中的游戏配置需要管理员权限。\r\n\r\n" + ex.Message,
                        "未获得管理员权限",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                return;
            }

            SetBusy(true);
            try
            {
                if (Program.DryRun)
                {
                    Log("[干运行] 一次性准备会在游戏关闭时备份所有配置，并写入原始分辨率、全屏窗口和填充模式。", Accent);
                    return;
                }

                if (ValorantConfig.IsShippingGameRunning())
                    throw new InvalidOperationException("请先关闭《无畏契约》再执行一次性准备。运行中的游戏会把磁盘配置覆盖回旧状态。");

                BackupRecord displayBackup = BackupStore.Load();
                DisplayMode nativeMode = displayBackup == null ? currentMode : displayBackup.ToMode();
                if (nativeMode == null || nativeMode.Width <= 0 || nativeMode.Height <= 0)
                    throw new InvalidOperationException("无法确定原生桌面分辨率，请先点击“重新检测”。");
                bool currentLooksLikeBridge = currentMode != null && currentMode.Width == BootstrapWidth && currentMode.Height == BootstrapHeight;
                bool currentLooksLikeTarget = currentMode != null && finalMode != null &&
                                              currentMode.Width == finalMode.Width && currentMode.Height == finalMode.Height;
                if (displayBackup == null && (currentLooksLikeBridge || currentLooksLikeTarget))
                    throw new InvalidOperationException("当前桌面已经是中转/拉伸分辨率，但还没有原生桌面备份。请先在 Windows 中恢复原生分辨率，再执行一次性准备。");

                string prepareMessage;
                int updated = ValorantConfig.PrepareConfigs(nativeMode.Width, nativeMode.Height, 1, out prepareMessage);
                if (ValorantConfig.FindConfigFiles().Count == 0)
                    throw new InvalidOperationException(prepareMessage);
                Log(prepareMessage, TextSecondary);

                string verifyMessage;
                if (!ValorantConfig.TryVerifyPreparedConfigs(nativeMode.Width, nativeMode.Height, 1, out verifyMessage))
                    throw new InvalidOperationException("一次性准备复核失败：" + verifyMessage);

                Log("一次性游戏准备已复核：" + verifyMessage, Accent);
                OperationLog.Append("Prepared tutorial windowed-fullscreen + fill configs at native " +
                                    nativeMode.Width + "x" + nativeMode.Height + ": " + updated + " changed");
                MessageBox.Show(
                    "游戏已按教程准备为原始分辨率、全屏窗口和填充。\r\n\r\n这一步只需完成一次。以后先打开本工具并启动自动监听，再从 WeGame 启动游戏。",
                    "一次性准备完成",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Log("一次性准备失败：" + ex.Message, Danger);
                OperationLog.Append("Prepare failed: " + ex.Message);
                MessageBox.Show(ex.Message, "无法完成一次性准备", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshEnvironment();
            }
        }

        private void ToggleAutomation()
        {
            if (automationEnabled)
            {
                StopAutomation(true);
                return;
            }
            StartAutomation();
        }

        private void StartAutomation()
        {
            if (busy || automationEnabled) return;
            try
            {
                desktopRecoveryGuardActive = false;
                recoveryGameMissingSince = DateTime.MinValue;
                recoveryLastAttempt = DateTime.MinValue;
                int targetWidth;
                int targetHeight;
                string targetMessage;
                if (!TryReadTargetSelection(out targetWidth, out targetHeight, out targetMessage))
                    throw new InvalidOperationException(targetMessage);

                UserSettings.TargetWidth = targetWidth;
                UserSettings.TargetHeight = targetHeight;
                UserSettings.GameLaunchDelaySeconds = Decimal.ToInt32(delayNumeric.Value);
                RefreshEnvironment();

                // The tutorial's first game setting is persistent and can be
                // prepared automatically before the listener starts. Writing a
                // CN/WeGame install may require elevation, so relaunch only for
                // this one-time repair; normal daily switching remains unelevated.
                if (!Program.DryRun && !gamePrepared && !ValorantConfig.IsShippingGameRunning() && !IsAdministrator())
                {
                    ProcessStartInfo elevated = new ProcessStartInfo();
                    elevated.FileName = Application.ExecutablePath;
                    elevated.Arguments = "--auto-apply";
                    elevated.UseShellExecute = true;
                    elevated.Verb = "runas";
                    Process.Start(elevated);
                    suppressExitRecovery = true;
                    Close();
                    return;
                }

                if (!Program.DryRun)
                {
                    if (!hasNvidia)
                        throw new InvalidOperationException("未检测到 NVIDIA 显卡，已拒绝启动自动切换。");
                    if (bootstrapMode == null)
                        throw new InvalidOperationException("未检测到教程要求的 1280×882 中转分辨率。请先在 NVIDIA 控制面板创建并保存。");
                    if (finalMode == null)
                        throw new InvalidOperationException("未检测到目标分辨率 " + targetWidth + "×" + targetHeight + "。请先在 NVIDIA 控制面板创建或测试。");
                    if (!monitorReady)
                        throw new InvalidOperationException("视频教程要求的 Monitor 设备尚未禁用。请先完成“首次初始化 / NVIDIA”。");
                    if (!preparedCheck.Checked)
                        throw new InvalidOperationException("请先确认 NVIDIA 控制面板已设置：全屏、GPU 缩放、覆盖游戏和程序的缩放模式。");
                    EnsureTutorialGamePreparation();
                    EnsureDisplayBackup();
                }
                else
                {
                    Log("[干运行] 自动监听不会实际切换显示模式。", Accent);
                }

                automationState = new AutomationStateMachine(UserSettings.GameLaunchDelaySeconds);
                targetDriftSince = DateTime.MinValue;
                targetReapplyCount = 0;
                automationEnabled = true;
                UserSettings.AutomationEnabled = true;
                automationTimer.Start();
                Log("自动拉伸监听已启动：启动阶段 1280×882；检测到游戏主进程后等待 " +
                    UserSettings.GameLaunchDelaySeconds + " 秒，再切换 " + targetWidth + "×" + targetHeight + "。", Accent);
                Log("退出游戏后只恢复桌面分辨率；Monitor 禁用和 NVIDIA GPU 缩放会保留。", TextSecondary);
                OperationLog.Append("Automation started: 1280x882 -> " + targetWidth + "x" + targetHeight +
                                    ", delay=" + UserSettings.GameLaunchDelaySeconds + "s");
                UpdateActionAvailability();
                AutomationTick();
            }
            catch (Exception ex)
            {
                automationEnabled = false;
                UserSettings.AutomationEnabled = false;
                if (automationTimer != null) automationTimer.Stop();
                Log("无法启动自动监听：" + ex.Message, Danger);
                OperationLog.Append("Automation start failed: " + ex.Message);
                MessageBox.Show(ex.Message, "无法启动自动拉伸", MessageBoxButtons.OK, MessageBoxIcon.Error);
                UpdateActionAvailability();
            }
        }

        private void StopAutomation(bool restoreDesktop)
        {
            if (automationTimer != null) automationTimer.Stop();
            automationEnabled = false;
            UserSettings.AutomationEnabled = false;
            targetDriftSince = DateTime.MinValue;
            targetReapplyCount = 0;
            if (automationState != null) automationState.Reset();
            if (restoreDesktop)
                RestoreDesktopOnly(false, true);
            Log("自动拉伸监听已停止" + (restoreDesktop ? "，桌面分辨率已请求恢复。" : "。"), TextSecondary);
            OperationLog.Append("Automation stopped" + (restoreDesktop ? " and desktop restored" : string.Empty));
            UpdateActionAvailability();
        }

        private void AutomationTick()
        {
            if (automationTransitionBusy || closing || busy) return;
            if (desktopRecoveryGuardActive)
            {
                DesktopRecoveryGuardTick();
                return;
            }
            if (!automationEnabled || automationState == null) return;
            bool loginRunning = ValorantConfig.IsLoginProcessRunning();
            bool gameRunning = ValorantConfig.IsShippingGameRunning();
            DateTime now = DateTime.Now;
            AutomationDecision decision = automationState.Update(loginRunning, gameRunning, now);

            if (decision == AutomationDecision.None && gameRunning && automationState.Stage == AutomationStage.TargetActive &&
                !Program.DryRun && finalMode != null)
            {
                DisplayMode observed = DisplayApi.GetCurrentMode(deviceName);
                bool targetStillActive = observed.Width == finalMode.Width && observed.Height == finalMode.Height;
                if (targetStillActive)
                {
                    targetDriftSince = DateTime.MinValue;
                }
                else if (targetDriftSince == DateTime.MinValue)
                {
                    targetDriftSince = now;
                }
                else if ((now - targetDriftSince).TotalMilliseconds >= 1200)
                {
                    if (targetReapplyCount >= 3)
                    {
                        FailAutomation("游戏连续覆盖目标分辨率，自动纠正 3 次后仍不稳定。请检查全屏窗口 + 填充以及 NVIDIA GPU 全屏缩放。", null);
                        return;
                    }
                    targetReapplyCount++;
                    targetDriftSince = DateTime.MinValue;
                    decision = AutomationDecision.ApplyTarget;
                    Log("检测到游戏把显示切回 " + observed + "，正在自动纠正第 " + targetReapplyCount + "/3 次。", Warning);
                }
            }

            if (decision == AutomationDecision.None)
            {
                UpdateActionAvailability();
                return;
            }

            automationTransitionBusy = true;
            SetBusy(true);
            try
            {
                ExecuteAutomationDecision(decision);
            }
            catch (Exception ex)
            {
                FailAutomation("自动切换失败：" + ex.Message, ex);
            }
            finally
            {
                SetBusy(false);
                automationTransitionBusy = false;
                UpdateActionAvailability();
            }
        }

        private void DesktopRecoveryGuardTick()
        {
            BackupRecord backup = BackupStore.Load();
            if (backup == null || Program.DryRun)
            {
                StopDesktopRecoveryGuard("桌面恢复守护已停止：没有可用的原始显示备份。");
                return;
            }

            DateTime now = DateTime.Now;
            bool gameRunning = SafeIsShippingGameRunning();
            if (gameRunning)
            {
                recoveryGameMissingSince = DateTime.MinValue;
            }
            else if (recoveryGameMissingSince == DateTime.MinValue)
            {
                recoveryGameMissingSince = now;
            }

            try
            {
                string restoreDevice = string.IsNullOrEmpty(backup.DeviceName) ? DisplayApi.GetPrimaryDeviceName() : backup.DeviceName;
                DisplayMode observed = DisplayApi.GetCurrentMode(restoreDevice);
                if (!DesktopRestoreWatchdog.MatchesBackup(observed, backup) &&
                    (now - recoveryLastAttempt).TotalMilliseconds >= 900)
                {
                    recoveryLastAttempt = now;
                    Log("游戏再次提交了 " + observed + "，桌面恢复守护正在纠正。", Warning);
                    OperationLog.Append("Foreground desktop recovery guard corrected drift: " + observed + " -> " + backup.ToMode());
                    RestoreDesktopOnly(false, false);
                }
            }
            catch (Exception ex)
            {
                if ((now - recoveryLastAttempt).TotalMilliseconds >= 1500)
                {
                    recoveryLastAttempt = now;
                    OperationLog.Append("Foreground desktop recovery guard retry failed: " + ex.Message);
                }
            }

            if (!gameRunning && recoveryGameMissingSince != DateTime.MinValue &&
                (now - recoveryGameMissingSince).TotalMilliseconds >= 3000)
                StopDesktopRecoveryGuard("游戏已退出，桌面恢复守护结束。");
        }

        private void StopDesktopRecoveryGuard(string message)
        {
            desktopRecoveryGuardActive = false;
            recoveryGameMissingSince = DateTime.MinValue;
            recoveryLastAttempt = DateTime.MinValue;
            if (!automationEnabled && automationTimer != null) automationTimer.Stop();
            if (!string.IsNullOrEmpty(message))
            {
                Log(message, TextSecondary);
                OperationLog.Append(message);
            }
        }

        private void ExecuteAutomationDecision(AutomationDecision decision)
        {
            if (decision == AutomationDecision.ApplyBridge)
            {
                ApplyBridgeMode();
                return;
            }
            if (decision == AutomationDecision.ApplyTarget)
            {
                ApplyTargetMode();
                return;
            }
            if (decision == AutomationDecision.RestoreDesktop)
            {
                RestoreDesktopOnly(false, false);
                Log("检测到游戏退出，已恢复桌面分辨率；自动监听继续等待下一次启动。", Accent);
                OperationLog.Append("Game exited; desktop restored; monitor kept disabled");
            }
        }

        private void ApplyBridgeMode()
        {
            targetDriftSince = DateTime.MinValue;
            targetReapplyCount = 0;
            if (Program.DryRun)
            {
                Log("[干运行] 启动进程出现：将切换 1280×882 中转分辨率。", Accent);
                return;
            }
            string message;
            if (!DisplayApi.TestMode(deviceName, bootstrapMode, out message))
                throw new InvalidOperationException("1280×882 模式测试失败：" + message);
            if (!DisplayApi.ApplyTemporaryMode(deviceName, bootstrapMode, out message))
                throw new InvalidOperationException("1280×882 中转分辨率切换失败：" + message);
            if (!DisplayApi.WaitForMode(deviceName, bootstrapMode, 5000, 700, out message))
                throw new InvalidOperationException("1280×882 没有稳定生效：" + message);
            Log("启动桥接已生效：" + message, Accent);
            OperationLog.Append("Bridge mode active: " + bootstrapMode);
        }

        private void ApplyTargetMode()
        {
            if (Program.DryRun)
            {
                Log("[干运行] 游戏进程稳定：将切换目标拉伸分辨率 " + UserSettings.TargetWidth + "×" + UserSettings.TargetHeight + "。", Accent);
                return;
            }
            string message;

            // Exact tutorial prerequisite: the game must already be in
            // Windowed Fullscreen + Fill while the 1280x882 bridge is active.
            // If the live game overwrote the prepared file, repair it through
            // the game's own Video > General UI before switching the output.
            if (!ValorantConfig.WaitForRunningGameDisplayMode(1, 0, 0, true, 2200, 700, out message))
            {
                Log("运行时状态偏离教程，正在自动恢复“全屏窗口 + 填充”… " + message, Warning);
                if (!ValorantConfig.TryApplyVideoDisplaySettings(1, true, out message))
                    throw new InvalidOperationException("无法自动恢复教程要求的“全屏窗口 + 填充”：" + message);
                Log(message, TextSecondary);
                if (!ValorantConfig.WaitForRunningGameDisplayMode(1, 0, 0, true, 8000, 1400, out message))
                    throw new InvalidOperationException("游戏没有接受“全屏窗口 + 填充”，已停止以避免黑边：" + message);
            }
            Log("目标切换前游戏状态复核通过：" + message, Accent);

            if (!DisplayApi.TestStretchedMode(deviceName, finalMode, out message))
                throw new InvalidOperationException("目标固定输出拉伸测试失败：" + message);

            string nvidiaScalingMessage;
            if (NvidiaScalingApi.TryForceGpuFullScreen(out nvidiaScalingMessage))
                Log("NVIDIA 原生缩放已锁定：" + nvidiaScalingMessage, Accent);
            else
                Log("NVIDIA 原生缩放未能自动确认：" + nvidiaScalingMessage + " 将继续使用 Windows 拉伸与控制面板持久设置。", Warning);

            string scalingMessage;
            if (DisplayConfigApi.TrySetPrimaryScaling(DisplayConfigApi.ScalingStretched, out scalingMessage))
                Log("Windows 已接受全屏拉伸请求。", TextSecondary);
            else
                Log("Windows 未确认拉伸请求（" + scalingMessage + "）；继续使用 NVIDIA 控制面板中持久化的 GPU 全屏缩放。", Warning);

            if (!DisplayApi.ApplyTemporaryStretchedMode(deviceName, finalMode, out message))
                throw new InvalidOperationException("目标拉伸分辨率切换失败：" + message);
            if (!DisplayApi.WaitForMode(deviceName, finalMode, 5500, 1200, out message))
                throw new InvalidOperationException("目标分辨率没有稳定生效：" + message);
            Log("目标拉伸输出已生效：" + message, Accent);

            string activationMessage;
            if (!ValorantConfig.TryActivateRunningGame(2500, out activationMessage))
                Log("目标分辨率已生效，但游戏前台激活未确认：" + activationMessage, Warning);

            DisplayMode afterFocus = DisplayApi.GetCurrentMode(deviceName);
            if (afterFocus.Width != finalMode.Width || afterFocus.Height != finalMode.Height ||
                (finalMode.Frequency > 0 && afterFocus.Frequency != finalMode.Frequency))
            {
                Log("游戏取得焦点时重新提交了 " + afterFocus + "，正在完成一次焦点后目标校正。", Warning);
                if (!DisplayApi.ApplyTemporaryStretchedMode(deviceName, finalMode, out message))
                    throw new InvalidOperationException("焦点后目标分辨率校正失败：" + message);
                if (!DisplayApi.WaitForMode(deviceName, finalMode, 4500, 700, out message))
                    throw new InvalidOperationException("焦点后目标分辨率未稳定：" + message);
            }

            bool coversDisplay;
            string presentationMessage;
            if (ValorantConfig.TryGetRunningGamePresentation(out coversDisplay, out presentationMessage))
                Log(coversDisplay ? "游戏窗口已覆盖显示器：" + presentationMessage : "游戏窗口尚未覆盖显示器：" + presentationMessage,
                    coversDisplay ? Accent : Warning);

            if (!coversDisplay)
            {
                Log("目标桌面已生效，但游戏窗口仍停留在桥接尺寸；正在自动贴合目标显示器…", Warning);
                bool fitted = false;
                string fitMessage = presentationMessage;
                for (int attempt = 1; attempt <= 3 && !fitted; attempt++)
                {
                    fitted = ValorantConfig.TryFitRunningGameWindowToCurrentMonitor(out fitMessage);
                    if (!fitted && attempt < 3) Thread.Sleep(260);
                }
                if (!fitted)
                    throw new InvalidOperationException("无法把全屏窗口从 1280×882 扩展到目标显示器：" + fitMessage);
                Log("游戏全屏窗口已自动贴合目标显示器：" + fitMessage, Accent);

                // Resizing a borderless Unreal window can make the game submit
                // its bridge mode one more time. Correct the physical output,
                // then fit the window again against the restored target monitor.
                DisplayMode afterWindowFit = DisplayApi.GetCurrentMode(deviceName);
                if (afterWindowFit.Width != finalMode.Width || afterWindowFit.Height != finalMode.Height ||
                    (finalMode.Frequency > 0 && afterWindowFit.Frequency != finalMode.Frequency))
                {
                    Log("窗口贴合时游戏重新提交了 " + afterWindowFit + "，正在完成最终输出校正。", Warning);
                    if (!DisplayApi.ApplyTemporaryStretchedMode(deviceName, finalMode, out message))
                        throw new InvalidOperationException("窗口贴合后的目标分辨率校正失败：" + message);
                    if (!DisplayApi.WaitForMode(deviceName, finalMode, 4500, 700, out message))
                        throw new InvalidOperationException("窗口贴合后的目标分辨率未稳定：" + message);
                    if (!ValorantConfig.TryFitRunningGameWindowToCurrentMonitor(out fitMessage))
                        throw new InvalidOperationException("目标输出恢复后无法再次贴合游戏窗口：" + fitMessage);
                    Log("最终输出与游戏窗口已重新同步：" + fitMessage, Accent);
                }
            }

            int fixedOutput;
            string fixedOutputMessage;
            if (DisplayApi.TryGetCurrentFixedOutput(deviceName, out fixedOutput, out fixedOutputMessage))
                Log(fixedOutput == 1 ? "驱动固定输出：" + fixedOutputMessage : "驱动未报告拉伸固定输出：" + fixedOutputMessage,
                    fixedOutput == 1 ? Accent : Warning);

            if (!ValorantConfig.WaitForRunningGameDisplayMode(1, 0, 0, true, 6500, 1800, out message))
                throw new InvalidOperationException("目标输出未形成稳定的“全屏窗口 + 填充”：" + message);
            Log("最终游戏状态复核通过（全屏窗口 + 填充）：" + message, Accent);

            OperationLog.Append("Target mode active: " + finalMode + ", reapply=" + targetReapplyCount);
        }

        private void EnsureTutorialGamePreparation()
        {
            if (gamePrepared) return;

            string message;
            if (ValorantConfig.IsShippingGameRunning())
            {
                DisplayMode observed = DisplayApi.GetCurrentMode(deviceName);
                bool isBridge = bootstrapMode != null && observed.Width == bootstrapMode.Width && observed.Height == bootstrapMode.Height;
                bool isTarget = finalMode != null && observed.Width == finalMode.Width && observed.Height == finalMode.Height;
                if (isBridge || isTarget)
                    throw new InvalidOperationException("首次自动准备必须在原始桌面分辨率执行。请先点击“恢复桌面”，再重新启动监听。");

                Log("正在自动执行教程第一步：游戏“全屏窗口 + 填充”…", TextPrimary);
                if (!ValorantConfig.TryApplyVideoDisplaySettings(1, true, out message))
                    throw new InvalidOperationException("无法自动执行教程第一步：" + message);
                Log(message, TextSecondary);
                if (!ValorantConfig.WaitForRunningGameDisplayMode(1, 0, 0, true, 9000, 1500, out message))
                    throw new InvalidOperationException("游戏没有保存“全屏窗口 + 填充”：" + message);
                gamePrepared = true;
                Log("教程第一步已由 App 自动完成：" + message, Accent);
                OperationLog.Append("Live tutorial preparation completed: windowed-fullscreen + fill");
                return;
            }

            BackupRecord displayBackup = BackupStore.Load();
            DisplayMode nativeMode = displayBackup == null ? currentMode : displayBackup.ToMode();
            if (nativeMode == null || nativeMode.Width <= 0 || nativeMode.Height <= 0)
                throw new InvalidOperationException("无法确定原始桌面分辨率，不能自动准备游戏。请先点击“重新检测”。");

            bool currentLooksLikeBridge = currentMode != null && currentMode.Width == BootstrapWidth && currentMode.Height == BootstrapHeight;
            bool currentLooksLikeTarget = currentMode != null && finalMode != null &&
                                          currentMode.Width == finalMode.Width && currentMode.Height == finalMode.Height;
            if (displayBackup == null && (currentLooksLikeBridge || currentLooksLikeTarget))
                throw new InvalidOperationException("当前桌面不是原始分辨率且没有备份。请先在 Windows 中恢复原始分辨率。");

            Log("正在自动写入教程第一步：" + nativeMode.Width + "×" + nativeMode.Height + "、全屏窗口、填充…", TextPrimary);
            int updated = ValorantConfig.PrepareConfigs(nativeMode.Width, nativeMode.Height, 1, out message);
            if (ValorantConfig.FindConfigFiles().Count == 0)
                throw new InvalidOperationException(message);
            Log(message, TextSecondary);
            if (!ValorantConfig.TryVerifyPreparedConfigs(nativeMode.Width, nativeMode.Height, 1, out message))
                throw new InvalidOperationException("自动准备复核失败：" + message);
            gamePrepared = true;
            Log("教程第一步已由 App 自动写入并复核：" + message, Accent);
            OperationLog.Append("Offline tutorial preparation completed at native " +
                                nativeMode.Width + "x" + nativeMode.Height + ": " + updated + " changed");
        }

        private void EnsureDisplayBackup()
        {
            DisplayMode observed = DisplayApi.GetCurrentMode(deviceName);
            bool isBridge = bootstrapMode != null && observed.Width == bootstrapMode.Width && observed.Height == bootstrapMode.Height;
            bool isTarget = finalMode != null && observed.Width == finalMode.Width && observed.Height == finalMode.Height;
            BackupRecord existing = BackupStore.Load();
            if ((isBridge || isTarget) && existing == null)
                throw new InvalidOperationException("当前桌面已经是中转或拉伸分辨率，但没有原始显示备份。请先在 Windows 中恢复原生分辨率，再启动监听。");
            if (isBridge || isTarget)
            {
                Log("当前显示已在流程分辨率，复用原始显示备份：" + existing.ToMode() + "。", TextSecondary);
                return;
            }

            int originalScaling;
            string scalingMessage;
            if (!DisplayConfigApi.TryGetPrimaryScaling(out originalScaling, out scalingMessage))
                originalScaling = DisplayConfigApi.ScalingPreferred;
            BackupRecord backup = new BackupRecord();
            backup.DeviceName = deviceName;
            backup.Width = observed.Width;
            backup.Height = observed.Height;
            backup.BitsPerPixel = observed.BitsPerPixel;
            backup.Frequency = observed.Frequency;
            backup.Scaling = originalScaling;
            backup.CreatedAt = DateTime.Now;
            BackupStore.Save(backup);
            Log("已记录本次原始桌面：" + observed + "。", Accent);
        }

        private void FailAutomation(string message, Exception exception)
        {
            if (automationTimer != null) automationTimer.Stop();
            automationEnabled = false;
            UserSettings.AutomationEnabled = false;
            Log(message, Danger);
            OperationLog.Append("Automation failed: " + (exception == null ? message : exception.Message));
            RestoreDesktopOnly(false, true);
            if (!closing)
                MessageBox.Show(message + "\r\n\r\n已尝试恢复桌面分辨率。首次准备（Monitor 禁用和 NVIDIA 缩放）没有被撤销。",
                    "自动拉伸已停止", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private bool RestoreDesktopOnly(bool showResult)
        {
            return RestoreDesktopOnly(showResult, true);
        }

        private bool RestoreDesktopOnly(bool showResult, bool stopAutomation)
        {
            if (stopAutomation)
            {
                if (automationTimer != null) automationTimer.Stop();
                automationEnabled = false;
                UserSettings.AutomationEnabled = false;
                if (automationState != null) automationState.Reset();
                desktopRecoveryGuardActive = !closing && !Program.DryRun &&
                                             BackupStore.Exists() && SafeIsShippingGameRunning();
                recoveryGameMissingSince = DateTime.MinValue;
                recoveryLastAttempt = DateTime.MinValue;
                if (desktopRecoveryGuardActive && automationTimer != null)
                {
                    automationTimer.Start();
                    Log("游戏仍在运行，已启动桌面恢复守护；即使游戏再次提交 4:3，也会自动纠正。", Warning);
                    OperationLog.Append("Foreground desktop recovery guard started");
                }
            }

            bool wasBusy = busy;
            if (!wasBusy && !closing) SetBusy(true);
            try
            {
                if (Program.DryRun)
                {
                    Log("[干运行] 将只恢复原始桌面分辨率；不会重新启用 Monitor，也不会撤销 NVIDIA 缩放或游戏一次性准备。", Accent);
                    return true;
                }

                BackupRecord backup = BackupStore.Load();
                if (backup == null)
                {
                    Log("没有原始桌面备份，当前显示未修改。", TextSecondary);
                    return true;
                }

                string restoreDevice = string.IsNullOrEmpty(backup.DeviceName) ? deviceName : backup.DeviceName;
                string message;
                bool restored = DisplayApi.ApplyTemporaryMode(restoreDevice, backup.ToMode(), out message);
                if (!restored)
                    restored = DisplayApi.RestoreDefault(restoreDevice, out message);
                if (restored)
                {
                    string stableMessage;
                    if (!DisplayApi.WaitForMode(restoreDevice, backup.ToMode(), 5000, 700, out stableMessage))
                        Log("桌面恢复请求已接受，但稳定性复核未通过：" + stableMessage, Warning);
                    else
                        Log("原始桌面已恢复：" + stableMessage, Accent);
                }
                else
                {
                    Log("桌面恢复失败：" + message, Danger);
                }

                OperationLog.Append(restored ? "Desktop mode restored; persistent setup kept" : "Desktop restore failed: " + message);
                if (showResult && !closing)
                    MessageBox.Show(
                        restored
                            ? "桌面分辨率已恢复。\r\n\r\nMonitor 禁用、NVIDIA GPU 全屏缩放和游戏一次性准备会继续保留，下一次无需重做。"
                            : "桌面恢复请求失败：\r\n" + message,
                        "恢复桌面",
                        MessageBoxButtons.OK,
                        restored ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                return restored;
            }
            catch (Exception ex)
            {
                Log("桌面恢复失败：" + ex.Message, Danger);
                OperationLog.Append("Desktop restore exception: " + ex.Message);
                if (showResult && !closing)
                    MessageBox.Show(ex.Message, "恢复桌面失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                if (!wasBusy && !closing)
                {
                    SetBusy(false);
                    RefreshEnvironment();
                }
            }
        }

        private void ApplyStretch()
        {
            if (busy) return;
            if (!Program.DryRun && !IsAdministrator())
            {
                try
                {
                    ProcessStartInfo elevated = new ProcessStartInfo();
                    elevated.FileName = Application.ExecutablePath;
                    elevated.Arguments = "--auto-apply";
                    elevated.UseShellExecute = true;
                    elevated.Verb = "runas";
                    Process.Start(elevated);
                    suppressExitRecovery = true;
                    Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        "控制游戏显示和系统分辨率需要管理员权限。\r\n\r\n" + ex.Message,
                        "未获得管理员权限",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                return;
            }
            SetBusy(true);
            bool displayChanged = false;
            bool configsProtected = false;
            try
            {
                if (Program.DryRun)
                {
                    Log("[干运行] 将保存当前显示模式。", Accent);
                    Log("[干运行] 只接受已经进入主界面的游戏，不会启动 WeGame。", Accent);
                    Log("[干运行] 将切换 1280×882 中转分辨率。", Accent);
                    Log("[干运行] 将在游戏中先设置全屏 + 填充，再切回全屏窗口。", Accent);
                    Log("[干运行] 游戏状态稳定后，才以固定输出拉伸切换 1440×1080。", Accent);
                    Log("[干运行] 将备份并复核当前活跃的 GameUserSettings.ini。", Accent);
                    return;
                }

                string message;
                MonitorDeviceInfo verifiedMonitor;
                string monitorMessage = string.Empty;
                if (string.IsNullOrEmpty(UserSettings.ManagedMonitorInstanceId) ||
                    !MonitorDeviceManager.TryGetByInstanceId(UserSettings.ManagedMonitorInstanceId, out verifiedMonitor, out monitorMessage) ||
                    !verifiedMonitor.IsDisabled)
                    throw new InvalidOperationException("缺少视频第一步：当前监视器设备尚未确认禁用。请先打开“首次初始化 / NVIDIA”，完成“禁用当前监视器”。" +
                                                        (string.IsNullOrEmpty(monitorMessage) ? string.Empty : "\r\n\r\n" + monitorMessage));
                Log("应用前复核：监视器设备已禁用 / " + verifiedMonitor.DisplayName + "。", Accent);

                IntPtr existingGameWindow;
                string existingGameMessage;
                if (!ValorantConfig.TryGetRunningGameWindow(out existingGameWindow, out existingGameMessage))
                    throw new InvalidOperationException(existingGameMessage + " 请先在 WeGame 中启动游戏并进入主界面，再点击应用 4:3。");

                string configMessage;
                EnsureGameWindowReady();
                ValorantConfig.BackupConfigs(out configMessage);
                configsProtected = true;
                Log(configMessage, TextSecondary);

                GameDisplayState initialGameState;
                string initialGameStateMessage;
                if (ValorantConfig.TryReadActiveDisplayState(out initialGameState, out initialGameStateMessage))
                    Log("应用前检测：" + initialGameStateMessage + "。", initialGameState.FullscreenMode == 2 ? Warning : TextSecondary);
                else
                    throw new InvalidOperationException(initialGameStateMessage + " 无法可靠追踪游戏显示状态。");

                if (!DisplayApi.TestMode(deviceName, bootstrapMode, out message))
                    throw new InvalidOperationException("1280×882 模式测试失败：" + message);
                if (!DisplayApi.TestStretchedMode(deviceName, finalMode, out message))
                    throw new InvalidOperationException("1440×1080 固定输出拉伸测试失败：" + message);

                BackupRecord backup = BackupStore.Load();
                if (backup == null)
                {
                    int originalScaling;
                    string scalingMessage;
                    if (!DisplayConfigApi.TryGetPrimaryScaling(out originalScaling, out scalingMessage))
                        originalScaling = DisplayConfigApi.ScalingPreferred;
                    backup = new BackupRecord();
                    backup.DeviceName = deviceName;
                    backup.Width = currentMode.Width;
                    backup.Height = currentMode.Height;
                    backup.BitsPerPixel = currentMode.BitsPerPixel;
                    backup.Frequency = currentMode.Frequency;
                    backup.Scaling = originalScaling;
                    backup.CreatedAt = DateTime.Now;
                    BackupStore.Save(backup);
                    Log("已保存原始显示：" + currentMode + "。", Accent);
                }
                else
                {
                    Log("复用已有原始显示备份：" + backup.ToMode() + "。", TextSecondary);
                }

                Log("切换中转分辨率 " + bootstrapMode + "…", TextPrimary);
                if (!DisplayApi.ApplyTemporaryMode(deviceName, bootstrapMode, out message))
                    throw new InvalidOperationException("中转分辨率切换失败：" + message);
                displayChanged = true;
                Application.DoEvents();
                if (!DisplayApi.WaitForMode(deviceName, bootstrapMode, 4500, 600, out message))
                    throw new InvalidOperationException("中转分辨率没有稳定生效：" + message);
                Log(message, Accent);

                // The tutorial's corrected per-launch method is order-sensitive:
                // at 1280x882 choose Fullscreen + Fill first, apply it, then switch
                // back to Windowed Fullscreen. Only after both live game states are
                // confirmed may the driver output move to the final 1440x1080 mode.
                Log("教程步骤 1/4：正在游戏画面设置中选择“全屏 + 填充”…", TextPrimary);
                if (!ValorantConfig.TryApplyVideoDisplaySettings(0, true, out message))
                    throw new InvalidOperationException("无法自动选择全屏 + 填充：" + message);
                Log(message, TextSecondary);
                if (!ValorantConfig.WaitForRunningGameDisplayMode(0, BootstrapWidth, BootstrapHeight, true, 9000, 1600, out message))
                {
                    Log("第一次全屏 + 填充操作未被游戏确认，正在重新打开画面设置重试… " + message, Warning);
                    if (!ValorantConfig.TryApplyVideoDisplaySettings(0, true, out message))
                        throw new InvalidOperationException("无法重试全屏 + 填充：" + message);
                    Log(message, TextSecondary);
                    if (!ValorantConfig.WaitForRunningGameDisplayMode(0, BootstrapWidth, BootstrapHeight, true, 7000, 1600, out message))
                        throw new InvalidOperationException("游戏没有确认 1280×882 全屏 + 填充，已停止以避免错误收尾：" + message);
                }
                Log("教程步骤 1/4 复核通过：" + message, Accent);

                Log("教程步骤 2/4：正在切回“全屏窗口”并保留填充设置…", TextPrimary);
                if (!ValorantConfig.TryApplyVideoDisplaySettings(1, false, out message))
                    throw new InvalidOperationException("无法自动切回全屏窗口模式：" + message);
                Log(message, TextSecondary);
                if (!ValorantConfig.WaitForRunningGameDisplayMode(1, BootstrapWidth, BootstrapHeight, true, 8000, 1800, out message))
                {
                    Log("第一次全屏窗口操作未被游戏确认，正在重新打开画面设置重试… " + message, Warning);
                    if (!ValorantConfig.TryApplyVideoDisplaySettings(1, false, out message))
                        throw new InvalidOperationException("无法重试全屏窗口模式：" + message);
                    Log(message, TextSecondary);
                    if (!ValorantConfig.WaitForRunningGameDisplayMode(1, BootstrapWidth, BootstrapHeight, true, 7000, 1800, out message))
                        throw new InvalidOperationException("游戏没有确认教程要求的全屏窗口状态：" + message);
                }
                Log("教程步骤 2/4 复核通过：" + message, Accent);

                string stretchMessage;
                Log("教程步骤 3/4：提交全屏 GPU 拉伸路径…", TextPrimary);
                if (DisplayConfigApi.TrySetPrimaryScaling(DisplayConfigApi.ScalingStretched, out stretchMessage))
                    Log("Windows 已接受全屏拉伸请求。", Accent);
                else
                    Log("Windows 未确认拉伸请求（" + stretchMessage + "）；最终效果仍以 NVIDIA 控制面板中的全屏 GPU 缩放为准。", Warning);

                Log("教程步骤 4/4：游戏保持全屏窗口，切换最终分辨率 " + finalMode + "…", TextPrimary);
                if (!DisplayApi.ApplyTemporaryStretchedMode(deviceName, finalMode, out message))
                    throw new InvalidOperationException("最终分辨率固定输出拉伸失败：" + message);
                Application.DoEvents();
                if (!DisplayApi.WaitForMode(deviceName, finalMode, 5000, 900, out message))
                    throw new InvalidOperationException("最终分辨率没有稳定生效：" + message);
                Log("最终显示模式已生效：" + message, Accent);
                if (!ValorantConfig.TryActivateRunningGame(out message))
                    throw new InvalidOperationException("最终分辨率已切换，但无法把游戏恢复到前台：" + message);
                Log(message, TextSecondary);

                if (!DisplayApi.WaitForMode(deviceName, finalMode, 2600, 1100, out message))
                {
                    Log("游戏覆盖了最终显示模式，正在按教程状态重新提交一次 1440×1080…", Warning);
                    if (!DisplayApi.ApplyTemporaryStretchedMode(deviceName, finalMode, out message))
                        throw new InvalidOperationException("自动纠正最终分辨率失败：" + message);
                    if (!ValorantConfig.TryActivateRunningGame(out message))
                        throw new InvalidOperationException("纠正分辨率后无法重新激活游戏：" + message);
                }
                if (!DisplayApi.WaitForMode(deviceName, finalMode, 5000, 1800, out message))
                    throw new InvalidOperationException("游戏仍把显示切回了中转分辨率：" + message);
                Log("最终输出复核通过：" + message, Accent);

                int fixedOutput;
                string fixedOutputMessage;
                if (DisplayApi.TryGetCurrentFixedOutput(deviceName, out fixedOutput, out fixedOutputMessage))
                {
                    if (fixedOutput != 1)
                        throw new InvalidOperationException("显卡驱动没有保持固定输出拉伸，当前为“" + fixedOutputMessage + "”。请检查 NVIDIA 控制面板的全屏 GPU 缩放与覆盖选项。");
                    Log("驱动固定输出状态：" + fixedOutputMessage + "。", Accent);
                }
                else
                    Log("已提交固定输出拉伸；" + fixedOutputMessage + "。", TextSecondary);

                // The video's final state is Windowed Fullscreen. Its persisted
                // logical size may remain the 1280x882 bridge while the physical
                // desktop is 1440x1080, so final verification deliberately checks
                // mode, fill flag and full-monitor coverage instead of requiring
                // the INI width to equal the driver output width.
                if (!ValorantConfig.WaitForRunningGameDisplayMode(1, 0, 0, true, 6500, 2600, out message))
                    throw new InvalidOperationException("游戏没有保持视频要求的全屏窗口状态：" + message);
                Log("游戏最终状态复核通过（全屏窗口 + 填充 + 覆盖显示器）：" + message, Accent);

                string signature = bootstrapMode + " -> fullscreen-fill -> windowed-fullscreen -> " + finalMode + " [tutorial-state-machine-v3]";
                if (!string.Equals(UserSettings.ConfirmedSignature, signature, StringComparison.Ordinal))
                {
                    // Keep the game visible while the user judges whether the
                    // physical image is really stretched. Showing a modal owned by
                    // this full-size control panel used to cover the very image the
                    // user had to inspect.
                    bool restoreMainWindow = Visible;
                    Hide();
                    DialogResult result;
                    try
                    {
                        using (SafetyConfirmDialog dialog = new SafetyConfirmDialog())
                            result = dialog.ShowDialog();
                    }
                    finally
                    {
                        if (restoreMainWindow)
                        {
                            Show();
                            WindowState = FormWindowState.Normal;
                            Activate();
                        }
                    }
                    if (result != DialogResult.OK)
                    {
                        Log("未确认横向拉伸效果，正在自动恢复。", Warning);
                        RestoreAll(false);
                        return;
                    }
                    UserSettings.ConfirmedSignature = signature;
                }

                Log("视频版 4:3 拉伸流程已应用：游戏保持全屏窗口，最终输出为 1440×1080。", Accent);
                OperationLog.Append("Applied " + signature);
            }
            catch (Exception ex)
            {
                Log("应用失败：" + ex.Message, Danger);
                OperationLog.Append("Apply failed: " + ex.Message);
                if (displayChanged)
                {
                    Log("正在执行故障回滚…", Warning);
                    RestoreAll(false);
                }
                else if (configsProtected)
                {
                    string restoreMessage;
                    ValorantConfig.RestoreBackups(out restoreMessage);
                    Log(restoreMessage, TextSecondary);
                }
                MessageBox.Show(ex.Message, "无法应用 4:3 拉伸", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                RefreshEnvironment();
            }
        }

        private void EnsureGameWindowReady()
        {
            IntPtr gameWindow;
            string message;
            if (ValorantConfig.TryGetRunningGameWindow(out gameWindow, out message))
            {
                Log("已检测到运行中的游戏窗口。", Accent);
                return;
            }
            throw new InvalidOperationException(message + " 请先在 WeGame 中启动游戏并进入主界面，再点击应用 4:3。");
        }

        private static bool IsAdministrator()
        {
            try
            {
                WindowsIdentity identity = WindowsIdentity.GetCurrent();
                WindowsPrincipal principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }

        private void RestoreAll(bool showResult)
        {
            if (busy && showResult) return;
            if (!Program.DryRun && UserSettings.ManagedMonitorDisabledByTool && !IsAdministrator())
            {
                RelaunchForMonitorAction("--auto-restore", "完整恢复包含重新启用监视器设备，需要管理员权限。");
                return;
            }
            bool wasBusy = busy;
            if (!wasBusy) SetBusy(true);
            try
            {
                if (Program.DryRun)
                {
                    Log("[干运行] 将重新启用本工具禁用的监视器，并恢复原始分辨率、缩放模式和游戏配置。", Accent);
                    return;
                }

                bool monitorOk = true;
                string monitorRestoreMessage = "没有由本工具禁用的监视器设备。";
                if (UserSettings.ManagedMonitorDisabledByTool && !string.IsNullOrEmpty(UserSettings.ManagedMonitorInstanceId))
                {
                    MonitorDeviceActionResult monitorResult = MonitorDeviceManager.SetEnabled(UserSettings.ManagedMonitorInstanceId, true);
                    monitorOk = monitorResult.Success;
                    monitorRestoreMessage = monitorResult.Message;
                    if (monitorOk) UserSettings.ManagedMonitorDisabledByTool = false;
                    Log(monitorRestoreMessage, monitorOk ? Accent : Danger);
                }

                BackupRecord backup = BackupStore.Load();
                string message;
                bool displayOk;
                if (backup != null)
                {
                    displayOk = DisplayApi.ApplyTemporaryMode(backup.DeviceName, backup.ToMode(), out message);
                    if (!displayOk)
                        displayOk = DisplayApi.RestoreDefault(backup.DeviceName, out message);
                    string scalingMessage;
                    DisplayConfigApi.TrySetPrimaryScaling(backup.Scaling, out scalingMessage);
                }
                else
                {
                    displayOk = true;
                    message = "没有显示模式备份，无需修改当前显示。";
                }

                string configMessage;
                ValorantConfig.RestoreBackups(out configMessage);
                Log(configMessage, TextSecondary);
                string displayResultMessage = backup == null ? message : "原始显示已恢复。";
                Log(displayOk ? displayResultMessage : "显示恢复请求失败：" + message, displayOk ? Accent : Danger);
                bool restoreOk = displayOk && monitorOk;
                OperationLog.Append(restoreOk ? "Restored monitor device and original display" : "Restore failed: " + monitorRestoreMessage + " / " + message);
                if (showResult)
                    MessageBox.Show(
                        restoreOk
                            ? (backup == null ? "已重新启用监视器并恢复游戏配置；当前显示模式未修改。" : "已重新启用监视器，并恢复原始显示和游戏配置。")
                            : "自动恢复未完全成功：\r\n" + monitorRestoreMessage + "\r\n" + message,
                        "恢复结果",
                        MessageBoxButtons.OK,
                        restoreOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                Log("恢复失败：" + ex.Message, Danger);
                OperationLog.Append("Restore exception: " + ex.Message);
                if (showResult) MessageBox.Show(ex.Message, "恢复失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!wasBusy)
                {
                    SetBusy(false);
                    RefreshEnvironment();
                }
            }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            UseWaitCursor = value;
            UpdateActionAvailability();
            Application.DoEvents();
        }

        private MonitorDeviceActionResult InitializeMonitorDevice()
        {
            MonitorDeviceActionResult result = new MonitorDeviceActionResult();
            if (Program.DryRun)
            {
                MonitorDeviceInfo simulated = managedMonitor ?? new MonitorDeviceInfo();
                simulated.FriendlyName = string.IsNullOrEmpty(simulated.FriendlyName) ? "干运行模拟监视器" : simulated.FriendlyName;
                simulated.InstanceId = string.IsNullOrEmpty(simulated.InstanceId) ? "DRY-RUN\\MONITOR" : simulated.InstanceId;
                simulated.IsDisabled = true;
                result.Success = true;
                result.Device = simulated;
                result.Message = "[干运行] 将通过 Windows 设备接口禁用当前 Monitor 设备。";
                Log(result.Message, Accent);
                if (nvidiaGuide != null && !nvidiaGuide.IsDisposed) nvidiaGuide.SetMonitorStatus(simulated);
                return result;
            }

            if (!IsAdministrator())
                return RelaunchForMonitorAction("--auto-monitor-disable", "禁用监视器设备需要管理员权限。");

            try
            {
                MonitorDeviceInfo target = null;
                string message = string.Empty;
                bool found = !string.IsNullOrEmpty(UserSettings.ManagedMonitorInstanceId) &&
                             MonitorDeviceManager.TryGetByInstanceId(UserSettings.ManagedMonitorInstanceId, out target, out message);
                if (!found && !MonitorDeviceManager.TryGetPrimaryMonitor(out target, out message))
                    throw new InvalidOperationException(message);

                if (target.IsDisabled)
                {
                    UserSettings.ManagedMonitorInstanceId = target.InstanceId;
                    UserSettings.ManagedMonitorName = target.DisplayName;
                    result.Success = true;
                    result.Device = target;
                    result.Message = "监视器设备已经处于禁用状态：" + target.DisplayName;
                    Log(result.Message, Accent);
                    RefreshMonitorStatus(false);
                    return result;
                }

                DialogResult confirmation = MessageBox.Show(
                    "视频教程的第一步会禁用下面这台 Monitor 设备：\r\n\r\n" +
                    target.DisplayName + "\r\n" + target.InstanceId +
                    "\r\n\r\n屏幕可能短暂闪黑，设备会保持禁用直到你点击恢复。请确认这里显示的就是本地实际使用的显示器。",
                    "确认禁用当前监视器",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (confirmation != DialogResult.Yes)
                {
                    result.Device = target;
                    result.Message = "用户取消了监视器禁用操作。";
                    return result;
                }

                string nvidiaScalingMessage;
                if (NvidiaScalingApi.TryForceGpuFullScreen(out nvidiaScalingMessage))
                    Log("禁用 Monitor 前已通过 NVIDIA 官方 NVAPI 持久化“GPU + 全屏”缩放。", Accent);
                else
                    Log("禁用 Monitor 前未能自动持久化 NVIDIA 缩放：" + nvidiaScalingMessage + " 请继续在 NVIDIA Control Panel 手动确认。", Warning);

                // Persist the exact target before changing state so emergency restore
                // can still find it if the display stack refreshes immediately.
                UserSettings.ManagedMonitorInstanceId = target.InstanceId;
                UserSettings.ManagedMonitorName = target.DisplayName;
                UserSettings.ManagedMonitorDisabledByTool = true;
                result = MonitorDeviceManager.SetEnabled(target.InstanceId, false);
                if (!result.Success && result.Device != null && !result.Device.IsDisabled)
                    UserSettings.ManagedMonitorDisabledByTool = false;

                Log(result.Message, result.Success ? Accent : Danger);
                OperationLog.Append(result.Success
                    ? "Disabled monitor device: " + target.InstanceId
                    : "Monitor disable failed: " + result.Message);
                RefreshMonitorStatus(false);
                if (result.Success)
                {
                    if (nvidiaGuide != null && !nvidiaGuide.IsDisposed) nvidiaGuide.SetMonitorStatus(result.Device);
                    Thread.Sleep(900);
                    Application.DoEvents();
                    OpenNvidiaPanel();
                }
                return result;
            }
            catch (Exception ex)
            {
                result.Message = ex.Message;
                Log("监视器初始化失败：" + ex.Message, Danger);
                OperationLog.Append("Monitor initialization failed: " + ex.Message);
                MessageBox.Show(ex.Message, "无法初始化监视器", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return result;
            }
        }

        private MonitorDeviceActionResult EnableManagedMonitorDevice()
        {
            MonitorDeviceActionResult result = new MonitorDeviceActionResult();
            if (Program.DryRun)
            {
                result.Success = true;
                result.Device = managedMonitor;
                if (result.Device != null) result.Device.IsDisabled = false;
                result.Message = "[干运行] 将重新启用由本工具禁用的 Monitor 设备。";
                Log(result.Message, Accent);
                return result;
            }

            if (string.IsNullOrEmpty(UserSettings.ManagedMonitorInstanceId))
            {
                result.Message = "没有保存可恢复的监视器设备实例 ID。";
                return result;
            }
            if (!IsAdministrator())
                return RelaunchForMonitorAction("--auto-monitor-enable", "重新启用监视器设备需要管理员权限。");

            result = MonitorDeviceManager.SetEnabled(UserSettings.ManagedMonitorInstanceId, true);
            if (result.Success) UserSettings.ManagedMonitorDisabledByTool = false;
            Log(result.Message, result.Success ? Accent : Danger);
            OperationLog.Append(result.Success
                ? "Enabled monitor device: " + UserSettings.ManagedMonitorInstanceId
                : "Monitor enable failed: " + result.Message);
            RefreshMonitorStatus(false);
            if (nvidiaGuide != null && !nvidiaGuide.IsDisposed) nvidiaGuide.SetMonitorStatus(result.Device);
            return result;
        }

        private MonitorDeviceActionResult RelaunchForMonitorAction(string arguments, string reason)
        {
            MonitorDeviceActionResult result = new MonitorDeviceActionResult();
            try
            {
                ProcessStartInfo elevated = new ProcessStartInfo();
                elevated.FileName = Application.ExecutablePath;
                elevated.Arguments = arguments;
                elevated.UseShellExecute = true;
                elevated.Verb = "runas";
                Process.Start(elevated);
                result.Relaunched = true;
                result.Message = reason + " 已请求 Windows 管理员授权。";
                suppressExitRecovery = true;
                BeginInvoke((MethodInvoker)delegate { Close(); });
            }
            catch (Exception ex)
            {
                result.Message = reason + "\r\n\r\n" + ex.Message;
                MessageBox.Show(result.Message, "未获得管理员权限", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return result;
        }

        private void OpenNvidiaSetupAssistant()
        {
            if (nvidiaGuide != null && !nvidiaGuide.IsDisposed)
            {
                nvidiaGuide.Activate();
                nvidiaGuide.BringToFront();
                return;
            }

            int frequency = currentMode == null ? 60 : currentMode.Frequency;
            nvidiaGuide = new NvidiaSetupGuideForm(
                delegate { return InitializeMonitorDevice(); },
                delegate { return EnableManagedMonitorDevice(); },
                delegate { OpenNvidiaPanel(); },
                delegate
                {
                    preparedCheck.Checked = true;
                    Log("NVIDIA 首次准备已由用户确认，正在重新检测分辨率。", Accent);
                    RefreshEnvironment();
                },
                frequency,
                managedMonitor);
            nvidiaGuide.FormClosed += delegate { nvidiaGuide = null; };
            nvidiaGuide.Show(this);
            nvidiaGuide.BringToFront();
            Log("已打开首次配置助手。请先完成视频中的“禁用当前监视器”步骤。", TextSecondary);
        }

        private bool OpenNvidiaPanel()
        {
            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "Control Panel Client", "nvcplui.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NVIDIA Corporation", "Control Panel Client", "nvcplui.exe")
            };
            Exception lastError = null;

            for (int i = 0; i < candidates.Length; i++)
            {
                if (!File.Exists(candidates[i])) continue;
                try
                {
                    Process.Start(new ProcessStartInfo(candidates[i]) { UseShellExecute = true });
                    Log("已打开 NVIDIA Control Panel。", TextSecondary);
                    return true;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                }
            }

            try
            {
                const string appId = "NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel";
                ProcessStartInfo startInfo = new ProcessStartInfo("explorer.exe", "shell:AppsFolder\\" + appId);
                startInfo.UseShellExecute = true;
                Process.Start(startInfo);
                Log("已打开 Microsoft Store 版 NVIDIA Control Panel。", TextSecondary);
                return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            try
            {
                Process.Start(new ProcessStartInfo("nvcplui.exe") { UseShellExecute = true });
                Log("已打开 NVIDIA Control Panel。", TextSecondary);
                return true;
            }
            catch (Exception ex)
            {
                lastError = ex;
            }

            string detail = lastError == null ? "系统未注册 NVIDIA Control Panel。" : lastError.Message;
            MessageBox.Show(
                "无法打开 NVIDIA Control Panel。\r\n\r\n" + detail +
                "\r\n\r\n请确认已从 Microsoft Store 安装 NVIDIA Control Panel。",
                "NVIDIA Control Panel 未找到",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            Log("未找到 NVIDIA Control Panel；没有跳转到 Windows 系统控制面板。", Danger);
            return false;
        }

        private void Log(string message, Color color)
        {
            if (logBox == null) return;
            string stamp = DateTime.Now.ToString("HH:mm:ss");
            logBox.SelectionStart = logBox.TextLength;
            logBox.SelectionLength = 0;
            logBox.SelectionColor = TextSecondary;
            logBox.AppendText(stamp + "  ");
            logBox.SelectionColor = color;
            logBox.AppendText(message + Environment.NewLine);
            logBox.SelectionColor = logBox.ForeColor;
            logBox.ScrollToCaret();
            OperationLog.Append(message);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    internal sealed class SafetyConfirmDialog : Form
    {
        private int seconds = 15;
        private Label countdown;
        private System.Windows.Forms.Timer timer;

        internal SafetyConfirmDialog()
        {
            Text = "确认 4:3 拉伸效果";
            BackColor = TacticalTheme.Background;
            ForeColor = TacticalTheme.Text;
            Font = TacticalTheme.BodyFont(10F, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            ClientSize = new Size(490, 244);
            Padding = new Padding(1);
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;

            Panel accent = new Panel();
            accent.BackColor = TacticalTheme.Coral;
            accent.Location = new Point(0, 0);
            accent.Size = new Size(7, 244);
            Controls.Add(accent);

            Label title = new Label();
            title.Text = "画面已经横向填充吗？";
            title.Font = TacticalTheme.DisplayFont(19F, FontStyle.Bold);
            title.ForeColor = TacticalTheme.Text;
            title.AutoSize = true;
            title.Location = new Point(31, 25);
            Controls.Add(title);

            Label body = new Label();
            body.Text = "请查看游戏：左右应铺满屏幕且人物明显变宽。若仍是正常 16:9、居中或有黑边，请立即恢复。";
            body.ForeColor = TacticalTheme.TextMuted;
            body.Location = new Point(32, 76);
            body.Size = new Size(426, 44);
            Controls.Add(body);

            countdown = new Label();
            countdown.Text = "15 秒后自动恢复";
            countdown.ForeColor = TacticalTheme.Warning;
            countdown.Font = TacticalTheme.BodyFont(10F, FontStyle.Bold);
            countdown.AutoSize = true;
            countdown.Location = new Point(32, 126);
            Controls.Add(countdown);

            TacticalButton keep = new TacticalButton();
            keep.Text = "已横向拉伸，保留";
            keep.DialogResult = DialogResult.OK;
            keep.PrimaryAction = true;
            keep.Font = TacticalTheme.BodyFont(10F, FontStyle.Bold);
            keep.Location = new Point(256, 178);
            keep.Size = new Size(202, 44);
            Controls.Add(keep);

            TacticalButton restore = new TacticalButton();
            restore.Text = "立即恢复";
            restore.DialogResult = DialogResult.Cancel;
            restore.Font = TacticalTheme.BodyFont(10F, FontStyle.Bold);
            restore.Location = new Point(32, 178);
            restore.Size = new Size(204, 44);
            Controls.Add(restore);

            AcceptButton = keep;
            CancelButton = restore;

            timer = new System.Windows.Forms.Timer();
            timer.Interval = 1000;
            timer.Tick += delegate
            {
                seconds--;
                countdown.Text = seconds + " 秒后自动恢复";
                if (seconds <= 0)
                {
                    timer.Stop();
                    DialogResult = DialogResult.Cancel;
                    Close();
                }
            };
            Shown += delegate { timer.Start(); };
            FormClosed += delegate { timer.Stop(); timer.Dispose(); };
        }
    }
}
