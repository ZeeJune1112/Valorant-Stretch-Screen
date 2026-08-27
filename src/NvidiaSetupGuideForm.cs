using System;
using System.Drawing;
using System.Windows.Forms;

namespace ValorantStretch
{
    internal sealed class NvidiaSetupGuideForm : Form
    {
        private readonly Action relaunchAction;
        private readonly Action completedAction;
        private readonly Func<MonitorDeviceActionResult> disableMonitorAction;
        private readonly Func<MonitorDeviceActionResult> enableMonitorAction;
        private readonly CheckBox resolutionDone;
        private readonly CheckBox scalingDone;
        private readonly CheckBox overrideDone;
        private readonly Button finishButton;
        private readonly Button openNvidiaButton;
        private readonly Label monitorStatus;
        private bool monitorDisabled;

        internal NvidiaSetupGuideForm(
            Func<MonitorDeviceActionResult> disableMonitor,
            Func<MonitorDeviceActionResult> enableMonitor,
            Action relaunch,
            Action completed,
            int frequency,
            MonitorDeviceInfo initialMonitor)
        {
            disableMonitorAction = disableMonitor;
            enableMonitorAction = enableMonitor;
            relaunchAction = relaunch;
            completedAction = completed;

            Text = "NVIDIA 首次配置助手";
            Icon = BrandAssets.AppIcon;
            BackColor = TacticalTheme.Background;
            ForeColor = TacticalTheme.Text;
            Font = TacticalTheme.BodyFont(9.5F, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(448, 760);
            MinimumSize = ClientSize;
            MaximumSize = ClientSize;
            Padding = new Padding(1);
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            AutoScaleMode = AutoScaleMode.Dpi;
            DoubleBuffered = true;

            Panel titleBar = new Panel();
            titleBar.Dock = DockStyle.Top;
            titleBar.Height = 40;
            titleBar.BackColor = TacticalTheme.Background;
            Controls.Add(titleBar);
            Panel titleLine = new Panel();
            titleLine.BackColor = TacticalTheme.Border;
            titleLine.Dock = DockStyle.Bottom;
            titleLine.Height = 1;
            titleBar.Controls.Add(titleLine);
            Label windowTitle = NewLabel("NVIDIA / 首次配置助手", 9.5F, FontStyle.Regular, TacticalTheme.TextMuted);
            windowTitle.Location = new Point(16, 10);
            windowTitle.AutoSize = true;
            titleBar.Controls.Add(windowTitle);
            WindowCaptionButton closeButton = new WindowCaptionButton();
            closeButton.Text = "×";
            closeButton.CloseAction = true;
            closeButton.Size = new Size(44, 39);
            closeButton.Location = new Point(ClientSize.Width - 44, 0);
            closeButton.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            closeButton.Click += delegate { Close(); };
            titleBar.Controls.Add(closeButton);
            RegisterDrag(titleBar);
            RegisterDrag(windowTitle);

            Panel accent = new Panel();
            accent.BackColor = TacticalTheme.Coral;
            accent.Location = new Point(18, 56);
            accent.Size = new Size(5, 42);
            Controls.Add(accent);
            Label heading = NewLabel("按顺序完成三组设置", 19F, FontStyle.Bold, TacticalTheme.Text);
            heading.Font = TacticalTheme.CjkDisplayFont(19F, FontStyle.Bold);
            heading.Location = new Point(36, 49);
            heading.AutoSize = true;
            Controls.Add(heading);
            Label subtitle = NewLabel("先禁用当前监视器，再进入 NVIDIA 设置。", 9F, FontStyle.Regular, TacticalTheme.TextMuted);
            subtitle.Location = new Point(38, 82);
            subtitle.AutoSize = true;
            Controls.Add(subtitle);

            TacticalPanel monitorCard = NewCard("01  /  禁用当前监视器（视频必需步骤）", 112, 138);
            monitorStatus = NewLabel("正在识别当前监视器…", 8.75F, FontStyle.Regular, TacticalTheme.TextMuted);
            monitorStatus.Location = new Point(20, 41);
            monitorStatus.Size = new Size(370, 28);
            monitorStatus.AutoEllipsis = true;
            monitorCard.Controls.Add(monitorStatus);
            TacticalButton disableButton = NewButton("禁用当前监视器", true);
            disableButton.Location = new Point(20, 78);
            disableButton.Size = new Size(180, 40);
            disableButton.Click += delegate { RunMonitorAction(disableMonitorAction, true); };
            monitorCard.Controls.Add(disableButton);
            TacticalButton enableButton = NewButton("完整撤销：重新启用", false);
            enableButton.Location = new Point(212, 78);
            enableButton.Size = new Size(180, 40);
            enableButton.Click += delegate { RunMonitorAction(enableMonitorAction, false); };
            monitorCard.Controls.Add(enableButton);
            Controls.Add(monitorCard);

            TacticalPanel resolutionCard = NewCard("02  /  创建自定义分辨率", 258, 196);
            Label resolutionPath = NewLabel(
                "显示  →  更改分辨率  →  自定义  →  创建自定义分辨率",
                8.5F,
                FontStyle.Regular,
                TacticalTheme.TextMuted);
            resolutionPath.Location = new Point(20, 42);
            resolutionPath.Size = new Size(372, 22);
            resolutionCard.Controls.Add(resolutionPath);
            AddValueCell(resolutionCard, 20, "水平像素", "1280");
            AddValueCell(resolutionCard, 144, "垂直扫描线", "882");
            AddValueCell(resolutionCard, 268, "刷新率", frequency + " Hz");
            Label resolutionHint = NewLabel(
                "时序保持“自动”，点击“测试”；画面正常后保存。另请确认主界面选择的目标输出也在可用列表中。",
                8.5F,
                FontStyle.Regular,
                TacticalTheme.TextMuted);
            resolutionHint.Location = new Point(20, 120);
            resolutionHint.Size = new Size(370, 42);
            resolutionCard.Controls.Add(resolutionHint);
            resolutionDone = NewCheckBox("1280×882 已测试并保存", 20, 163);
            resolutionCard.Controls.Add(resolutionDone);
            Controls.Add(resolutionCard);

            TacticalPanel scalingCard = NewCard("03  /  设置全屏 GPU 缩放", 462, 194);
            Label scalingPath = NewLabel(
                "显示  →  调整桌面尺寸和位置",
                8.5F,
                FontStyle.Regular,
                TacticalTheme.TextMuted);
            scalingPath.Location = new Point(20, 42);
            scalingPath.AutoSize = true;
            scalingCard.Controls.Add(scalingPath);
            Label settings = NewLabel(
                "缩放模式：全屏\r\n对以下项目执行缩放：GPU",
                9.25F,
                FontStyle.Regular,
                TacticalTheme.Text);
            settings.Location = new Point(20, 70);
            settings.Size = new Size(370, 48);
            scalingCard.Controls.Add(settings);
            scalingDone = NewCheckBox("已选择“全屏”并将缩放设为 GPU", 20, 120);
            overrideDone = NewCheckBox("已勾选“覆盖由游戏和程序设置的缩放模式”", 20, 151);
            scalingCard.Controls.Add(scalingDone);
            scalingCard.Controls.Add(overrideDone);
            Controls.Add(scalingCard);

            openNvidiaButton = NewButton("打开 NVIDIA Control Panel", false);
            openNvidiaButton.Location = new Point(18, 668);
            openNvidiaButton.Size = new Size(194, 44);
            openNvidiaButton.Click += delegate
            {
                if (relaunchAction != null) relaunchAction();
            };
            Controls.Add(openNvidiaButton);

            finishButton = NewButton("完成设置并重新检测", true);
            finishButton.Location = new Point(220, 668);
            finishButton.Size = new Size(210, 44);
            finishButton.Enabled = false;
            finishButton.Click += delegate
            {
                if (completedAction != null) completedAction();
                Close();
            };
            Controls.Add(finishButton);

            Label safety = NewLabel(
                "禁用时屏幕可能短暂闪黑。日常“恢复桌面”和 Ctrl+Alt+R 不会重新启用；仅上方“完整撤销”会启用设备。",
                8.25F,
                FontStyle.Regular,
                TacticalTheme.Warning);
            safety.Location = new Point(20, 716);
            safety.Size = new Size(408, 34);
            safety.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(safety);

            EventHandler checkedChanged = delegate { UpdateFinishAvailability(); };
            resolutionDone.CheckedChanged += checkedChanged;
            scalingDone.CheckedChanged += checkedChanged;
            overrideDone.CheckedChanged += checkedChanged;

            SetMonitorStatus(initialMonitor);

            Shown += delegate
            {
                Screen target = Owner == null ? Screen.PrimaryScreen : Screen.FromControl(Owner);
                Rectangle work = target.WorkingArea;
                Location = new Point(work.Right - Width - 18, work.Top + 54);
                Activate();
            };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen pen = new Pen(TacticalTheme.Border, 1F))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }

        private TacticalPanel NewCard(string title, int top, int height)
        {
            TacticalPanel card = new TacticalPanel();
            card.AccentCorner = true;
            card.Location = new Point(18, top);
            card.Size = new Size(412, height);
            Label titleLabel = NewLabel(title, 10.5F, FontStyle.Bold, TacticalTheme.Text);
            titleLabel.Location = new Point(42, 11);
            titleLabel.AutoSize = true;
            card.Controls.Add(titleLabel);
            return card;
        }

        private void AddValueCell(Control parent, int left, string caption, string value)
        {
            TacticalPanel cell = new TacticalPanel();
            cell.Location = new Point(left, 68);
            cell.Size = new Size(116, 48);
            Label captionLabel = NewLabel(caption, 7.5F, FontStyle.Regular, TacticalTheme.TextMuted);
            captionLabel.Location = new Point(8, 5);
            captionLabel.AutoSize = true;
            cell.Controls.Add(captionLabel);
            Label valueLabel = NewLabel(value, 10F, FontStyle.Bold, TacticalTheme.Coral);
            valueLabel.Font = TacticalTheme.MonoFont(10F, FontStyle.Bold);
            valueLabel.Location = new Point(8, 23);
            valueLabel.AutoSize = true;
            cell.Controls.Add(valueLabel);
            parent.Controls.Add(cell);
        }

        private CheckBox NewCheckBox(string text, int left, int top)
        {
            CheckBox check = new CheckBox();
            check.Text = text;
            check.ForeColor = TacticalTheme.Text;
            check.BackColor = Color.Transparent;
            check.FlatStyle = FlatStyle.Flat;
            check.FlatAppearance.BorderColor = TacticalTheme.Border;
            check.Location = new Point(left, top);
            check.Size = new Size(372, 28);
            check.Cursor = Cursors.Hand;
            return check;
        }

        private TacticalButton NewButton(string text, bool primary)
        {
            TacticalButton button = new TacticalButton();
            button.Text = text;
            button.PrimaryAction = primary;
            button.Font = primary
                ? TacticalTheme.CjkDisplayFont(10F, FontStyle.Bold)
                : TacticalTheme.BodyFont(8.75F, FontStyle.Bold);
            return button;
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

        private void UpdateFinishAvailability()
        {
            finishButton.Enabled = monitorDisabled && resolutionDone.Checked && scalingDone.Checked && overrideDone.Checked;
            openNvidiaButton.Enabled = monitorDisabled;
        }

        private void RunMonitorAction(Func<MonitorDeviceActionResult> action, bool expectedDisabled)
        {
            if (action == null) return;
            MonitorDeviceActionResult result = action();
            if (result == null) return;
            if (result.Relaunched)
            {
                monitorStatus.Text = result.Message;
                monitorStatus.ForeColor = TacticalTheme.Warning;
                return;
            }

            if (result.Device != null) SetMonitorStatus(result.Device);
            if (!result.Success)
            {
                monitorStatus.Text = string.IsNullOrEmpty(result.Message) ? "监视器状态变更失败。" : result.Message;
                monitorStatus.ForeColor = TacticalTheme.Danger;
                MessageBox.Show(
                    monitorStatus.Text,
                    expectedDisabled ? "无法禁用监视器" : "无法重新启用监视器",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                UpdateFinishAvailability();
                return;
            }

            monitorStatus.Text = result.Message;
            monitorStatus.ForeColor = result.Device != null && result.Device.IsDisabled
                ? TacticalTheme.Success
                : TacticalTheme.TextMuted;
            UpdateFinishAvailability();
        }

        internal void SetMonitorStatus(MonitorDeviceInfo monitor)
        {
            monitorDisabled = monitor != null && monitor.IsDisabled;
            if (monitor == null)
            {
                monitorStatus.Text = "未初始化；点击下方按钮识别并禁用当前监视器。";
                monitorStatus.ForeColor = TacticalTheme.Warning;
            }
            else
            {
                monitorStatus.Text = (monitor.IsDisabled ? "已禁用  /  " : "未禁用  /  ") + monitor.DisplayName;
                monitorStatus.ForeColor = monitor.IsDisabled ? TacticalTheme.Success : TacticalTheme.Warning;
            }
            UpdateFinishAvailability();
        }

        private void RegisterDrag(Control control)
        {
            control.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, 0x00A1, (IntPtr)0x0002, IntPtr.Zero);
            };
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    }
}
