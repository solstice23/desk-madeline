using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace DeskMadeline
{
    /// <summary>
    /// Non-activating, click-through status banner shown briefly at the top of the active monitor
    /// when a desktop course is generated, completed, or cannot find space.
    /// </summary>
    internal sealed class CourseToastWindow : Form
    {
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2, DWMWA_BORDER_COLOR = 34;
        const int CS_DROPSHADOW = 0x20000;

        readonly Timer hideTimer;
        readonly Font toastFont;
        FlyoutPalette palette;
        string message = "";

        public CourseToastWindow()
        {
            palette = FlyoutPalette.Current();
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            toastFont = new Font(SystemFonts.MessageBoxFont, FontStyle.Bold);
            Font = toastFont;
            BackColor = palette.Back;
            ForeColor = palette.Text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            hideTimer = new Timer { Interval = 2800 };
            hideTimer.Tick += (_, _) =>
            {
                hideTimer.Stop();
                Hide();
            };
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= CS_DROPSHADOW;
                cp.ExStyle |= Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE |
                    Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyFrameStyle();
        }

        void ApplyFrameStyle()
        {
            if (!IsHandleCreated) return;
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            int border = palette.Border.R | (palette.Border.G << 8) | (palette.Border.B << 16);
            DwmSetWindowAttribute(Handle, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }

        public void ShowMessage(string text, Point screenAnchor)
        {
            if (string.IsNullOrEmpty(text)) return;
            palette = FlyoutPalette.Current();
            BackColor = palette.Back;
            ForeColor = palette.Text;
            message = text;
            ApplyFrameStyle();

            Screen screen = Screen.FromPoint(screenAnchor);
            Rectangle area = screen.WorkingArea;
            Size measured = TextRenderer.MeasureText(text, Font, new Size(Math.Max(200, area.Width - 64), 0),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int width = Math.Clamp(measured.Width + 32, 220, Math.Max(220, Math.Min(480, area.Width - 24)));
            int height = Math.Max(38, Font.Height + 18);

            Size = new Size(width, height);
            Location = new Point(area.Left + (area.Width - width) / 2, area.Top + 14);
            Invalidate();
            if (!Visible) Show();
            Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, Left, Top, Width, Height,
                Win32.SWP_NOACTIVATE);
            hideTimer.Stop();
            hideTimer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            TextRenderer.DrawText(e.Graphics, message, Font, ClientRectangle, palette.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                hideTimer.Stop();
                hideTimer.Dispose();
                toastFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
