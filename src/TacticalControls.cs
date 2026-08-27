using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ValorantStretch
{
    internal static class TacticalTheme
    {
        internal static readonly Color Background = Color.FromArgb(11, 17, 24);
        internal static readonly Color Surface = Color.FromArgb(18, 27, 37);
        internal static readonly Color SurfaceRaised = Color.FromArgb(22, 32, 43);
        internal static readonly Color Border = Color.FromArgb(59, 74, 88);
        internal static readonly Color BorderSoft = Color.FromArgb(43, 56, 69);
        internal static readonly Color Text = Color.FromArgb(236, 232, 225);
        internal static readonly Color TextMuted = Color.FromArgb(145, 158, 172);
        internal static readonly Color Coral = Color.FromArgb(255, 70, 85);
        internal static readonly Color CoralHover = Color.FromArgb(255, 89, 103);
        internal static readonly Color Success = Color.FromArgb(78, 210, 170);
        internal static readonly Color Warning = Color.FromArgb(243, 177, 48);
        internal static readonly Color Danger = Color.FromArgb(255, 91, 101);

        internal static Font DisplayFont(float size, FontStyle style)
        {
            return new Font("Bahnschrift SemiCondensed", size, style, GraphicsUnit.Point);
        }

        internal static Font BodyFont(float size, FontStyle style)
        {
            return new Font("Segoe UI", size, style, GraphicsUnit.Point);
        }

        internal static Font CjkDisplayFont(float size, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", size, style, GraphicsUnit.Point);
        }

        internal static Font MonoFont(float size, FontStyle style)
        {
            return new Font("Consolas", size, style, GraphicsUnit.Point);
        }
    }

    internal sealed class TacticalPanel : Panel
    {
        internal bool AccentCorner { get; set; }

        internal TacticalPanel()
        {
            BackColor = TacticalTheme.Surface;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle border = new Rectangle(0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
            using (Pen pen = new Pen(TacticalTheme.Border, 1F))
                e.Graphics.DrawRectangle(pen, border);

            if (AccentCorner)
            {
                Point[] marker = new Point[]
                {
                    new Point(13, 20), new Point(27, 20), new Point(20, 31)
                };
                using (SolidBrush brush = new SolidBrush(TacticalTheme.Coral))
                    e.Graphics.FillPolygon(brush, marker);
            }
        }
    }

    internal sealed class TacticalButton : Button
    {
        private bool hovered;
        internal bool PrimaryAction { get; set; }

        internal TacticalButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = TacticalTheme.Text;
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rect = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Point[] shape;
            if (PrimaryAction)
            {
                int cut = Math.Min(14, Math.Max(0, Width / 8));
                shape = new Point[]
                {
                    new Point(0, 0),
                    new Point(Width - cut, 0),
                    new Point(Width - 1, cut),
                    new Point(Width - 1, Height - 1),
                    new Point(0, Height - 1)
                };
                Color fill = Enabled
                    ? (hovered ? TacticalTheme.CoralHover : TacticalTheme.Coral)
                    : Color.FromArgb(74, 48, 55);
                using (SolidBrush brush = new SolidBrush(fill))
                    e.Graphics.FillPolygon(brush, shape);
                if (Enabled)
                {
                    using (Pen topLine = new Pen(Color.FromArgb(255, 124, 134), 1F))
                        e.Graphics.DrawLine(topLine, 1, 1, Width - cut - 1, 1);
                }
            }
            else
            {
                Color fill = Enabled
                    ? (hovered ? TacticalTheme.SurfaceRaised : TacticalTheme.Surface)
                    : Color.FromArgb(15, 22, 30);
                using (SolidBrush brush = new SolidBrush(fill))
                    e.Graphics.FillRectangle(brush, rect);
                using (Pen pen = new Pen(hovered && Enabled ? TacticalTheme.TextMuted : TacticalTheme.Border, 1F))
                    e.Graphics.DrawRectangle(pen, rect);
            }

            Color textColor = Enabled
                ? TacticalTheme.Text
                : Color.FromArgb(105, 113, 122);
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                ClientRectangle,
                textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);

            if (PrimaryAction && Enabled && Width > 90)
            {
                Rectangle arrowRect = new Rectangle(Width - 48, 0, 30, Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    "→",
                    TacticalTheme.DisplayFont(16F, FontStyle.Regular),
                    arrowRect,
                    TacticalTheme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            if (Focused && ShowFocusCues)
            {
                Rectangle focus = new Rectangle(4, 4, Math.Max(1, Width - 9), Math.Max(1, Height - 9));
                ControlPaint.DrawFocusRectangle(e.Graphics, focus, TacticalTheme.Text, Color.Transparent);
            }
        }
    }

    internal sealed class StepIndicatorPanel : Panel
    {
        private bool active;
        private bool completed;
        internal string StepNumber { get; set; }
        internal string Caption { get; set; }

        internal bool Active
        {
            get { return active; }
            set { active = value; Invalidate(); }
        }

        internal bool Completed
        {
            get { return completed; }
            set { completed = value; Invalidate(); }
        }

        internal StepIndicatorPanel()
        {
            BackColor = TacticalTheme.Background;
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Color stateColor = active
                ? TacticalTheme.Coral
                : (completed ? TacticalTheme.Success : Color.FromArgb(121, 137, 153));
            Rectangle border = new Rectangle(0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));

            if (active)
            {
                int cut = 13;
                Point[] shape = new Point[]
                {
                    new Point(0, 0), new Point(Width - cut - 1, 0),
                    new Point(Width - 1, cut), new Point(Width - 1, Height - cut - 1),
                    new Point(Width - cut - 1, Height - 1), new Point(0, Height - 1)
                };
                using (Pen pen = new Pen(TacticalTheme.Coral, 2F))
                    e.Graphics.DrawPolygon(pen, shape);
                using (SolidBrush brush = new SolidBrush(TacticalTheme.Coral))
                    e.Graphics.FillPolygon(brush, new Point[]
                    {
                        new Point(Width - 15, Height - 1),
                        new Point(Width - 1, Height - 15),
                        new Point(Width - 1, Height - 1)
                    });
            }
            else
            {
                using (Pen pen = new Pen(TacticalTheme.BorderSoft, 1F))
                    e.Graphics.DrawRectangle(pen, border);
            }

            Rectangle numberRect = new Rectangle(0, 24, Width, 44);
            TextRenderer.DrawText(
                e.Graphics,
                string.IsNullOrEmpty(StepNumber) ? "--" : StepNumber,
                TacticalTheme.DisplayFont(27F, FontStyle.Bold),
                numberRect,
                stateColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            Rectangle captionRect = new Rectangle(0, 68, Width, 38);
            TextRenderer.DrawText(
                e.Graphics,
                Caption ?? string.Empty,
                TacticalTheme.BodyFont(12F, FontStyle.Bold),
                captionRect,
                active ? TacticalTheme.Text : TacticalTheme.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            if (completed && !active)
            {
                Rectangle tickRect = new Rectangle(Width - 30, 10, 18, 18);
                TextRenderer.DrawText(
                    e.Graphics,
                    "✓",
                    TacticalTheme.BodyFont(9F, FontStyle.Bold),
                    tickRect,
                    TacticalTheme.Success,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }
    }

    internal sealed class WindowCaptionButton : Button
    {
        private bool hovered;
        internal bool CloseAction { get; set; }

        internal WindowCaptionButton()
        {
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = TacticalTheme.Background;
            ForeColor = TacticalTheme.TextMuted;
            Font = TacticalTheme.BodyFont(12F, FontStyle.Regular);
            TabStop = false;
            SetStyle(ControlStyles.UserPaint |
                     ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hovered = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hovered = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill = hovered
                ? (CloseAction ? TacticalTheme.Danger : TacticalTheme.SurfaceRaised)
                : TacticalTheme.Background;
            e.Graphics.Clear(fill);
            TextRenderer.DrawText(
                e.Graphics,
                Text,
                Font,
                ClientRectangle,
                hovered ? TacticalTheme.Text : TacticalTheme.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
