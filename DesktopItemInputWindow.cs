using System;
using System.Drawing;
using System.Windows.Forms;

namespace DeskMadeline
{
    /// <summary>
    /// Input-only window following a desktop level item (or its draggable route endpoint);
    /// rendering stays on DirectComposition. Supports pixel-shaped hit-testing, rectangular
    /// hit regions, and 6 px edge-resize handles on Dream and Cassette blocks.
    /// </summary>
    internal sealed class DesktopItemInputWindow : Form
    {
        public const float ResizeBand = 6f;
        const byte ItemMinAlpha = 180;

        readonly PetWindow ownerWindow;
        readonly object syncLock = new object();
        internal readonly int ItemId;
        internal IntPtr CachedHandle { get; private set; }
        internal ItemHitMode HitMode = ItemHitMode.Alpha;
        internal RectangleF EditBounds;
        internal Rectangle LastBounds;
        internal byte[] HitMask;
        internal ItemBitmap LastSource;
        internal int LastVersion;
        internal Rectangle LastSourceArea;
        internal int LastScale;

        volatile bool dragging;
        ResizeEdge dragResize;

        public DesktopItemInputWindow(PetWindow ownerWindow, int itemId)
        {
            this.ownerWindow = ownerWindow;
            ItemId = itemId;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            Opacity = PetWindow.HitTestOpacity;
            Size = new Size(1, 1);
            Location = new Point(-10000, -10000);
            KeyPreview = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOOLWINDOW;
                if (ownerWindow?.AlwaysOnTop ?? true) cp.ExStyle |= WS_EX_TOPMOST;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            CachedHandle = Handle;
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            CachedHandle = IntPtr.Zero;
            base.OnHandleDestroyed(e);
        }

        public void Sync(DesktopLayer layer, int scale)
        {
            IntPtr hwnd = CachedHandle;
            if (hwnd == IntPtr.Zero) return;

            lock (syncLock)
            {
                HitMode = layer.HitMode;
                EditBounds = layer.HitMode != ItemHitMode.Alpha ? layer.HitBounds : RectangleF.Empty;
            }

            RectangleF target = layer.HitMode switch
            {
                ItemHitMode.Resize => RectangleF.Inflate(layer.HitBounds, ResizeBand, ResizeBand),
                ItemHitMode.Region => layer.HitBounds,
                _ => layer.DestPhysical,
            };

            int x = (int)Math.Floor(target.X);
            int y = (int)Math.Floor(target.Y);
            int w = Math.Max(1, (int)Math.Ceiling(target.Right) - x);
            int h = Math.Max(1, (int)Math.Ceiling(target.Bottom) - y);
            var bounds = new Rectangle(x, y, w, h);

            if (!dragging && bounds != LastBounds)
            {
                LastBounds = bounds;
                Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h,
                    Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_ASYNCWINDOWPOS);
            }

            if (layer.HitMode == ItemHitMode.Alpha && layer.ItemBitmap != null)
            {
                HitRegion.Apply(hwnd, layer.ItemBitmap, layer.SourceArea, scale, ItemMinAlpha,
                    ref HitMask, ref LastSource, ref LastVersion, ref LastSourceArea, ref LastScale);
            }
            else
            {
                LastSource = null;
                LastVersion = 0;
                LastSourceArea = Rectangle.Empty;
                LastScale = 0;
                HitRegion.Clear(hwnd, ref HitMask);
            }
        }

        internal static ResizeEdge ResizeAt(PointF point, RectangleF rect)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return ResizeEdge.None;
            RectangleF inflated = RectangleF.Inflate(rect, ResizeBand, ResizeBand);
            if (!inflated.Contains(point)) return ResizeEdge.None;
            ResizeEdge edges = ResizeEdge.None;
            if (Math.Abs(point.X - rect.Left) <= ResizeBand) edges |= ResizeEdge.Left;
            else if (Math.Abs(point.X - rect.Right) <= ResizeBand) edges |= ResizeEdge.Right;
            if (Math.Abs(point.Y - rect.Top) <= ResizeBand) edges |= ResizeEdge.Top;
            else if (Math.Abs(point.Y - rect.Bottom) <= ResizeBand) edges |= ResizeEdge.Bottom;
            return edges;
        }

        static Cursor CursorFor(ItemHitMode mode, ResizeEdge edges)
        {
            if (mode == ItemHitMode.Resize && edges != ResizeEdge.None)
            {
                bool left = (edges & ResizeEdge.Left) != 0, right = (edges & ResizeEdge.Right) != 0;
                bool top = (edges & ResizeEdge.Top) != 0, bottom = (edges & ResizeEdge.Bottom) != 0;
                if ((left && top) || (right && bottom)) return Cursors.SizeNWSE;
                if ((right && top) || (left && bottom)) return Cursors.SizeNESW;
                if (left || right) return Cursors.SizeWE;
                if (top || bottom) return Cursors.SizeNS;
            }
            return mode == ItemHitMode.Region || mode == ItemHitMode.Resize ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Point screen = Cursor.Position;
            ItemHitMode mode;
            RectangleF edit;
            lock (syncLock) { mode = HitMode; edit = EditBounds; }
            dragResize = mode == ItemHitMode.Resize ? ResizeAt(screen, edit) : ResizeEdge.None;
            Cursor = CursorFor(mode, dragResize);
            dragging = true;
            Capture = true;
            ownerWindow.BeginDesktopItemDrag(ItemId, screen, dragResize);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point screen = Cursor.Position;
            if (dragging && (e.Button & MouseButtons.Left) != 0)
            {
                ownerWindow.ContinueDesktopItemDrag(ItemId, screen);
                return;
            }
            ItemHitMode mode;
            RectangleF edit;
            lock (syncLock) { mode = HitMode; edit = EditBounds; }
            ResizeEdge hover = mode == ItemHitMode.Resize ? ResizeAt(screen, edit) : ResizeEdge.None;
            Cursor next = CursorFor(mode, hover);
            if (Cursor != next) Cursor = next;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && dragging)
            {
                dragging = false;
                Capture = false;
                dragResize = ResizeEdge.None;
                ownerWindow.EndDesktopItemDrag(ItemId, Cursor.Position, cancel: false);
            }
            else if (e.Button == MouseButtons.Right && !dragging)
            {
                new FlyoutMenu().Item("\uE74D", ownerWindow.Localize("Common.Remove"),
                    () => ownerWindow.RequestDesktopItemDelete(ItemId)).ShowAt(Cursor.Position);
            }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (dragging && !Capture)
            {
                dragging = false;
                dragResize = ResizeEdge.None;
                ownerWindow.EndDesktopItemDrag(ItemId, Cursor.Position, cancel: true);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && dragging)
            {
                e.Handled = true;
                dragging = false;
                Capture = false;
                dragResize = ResizeEdge.None;
                ownerWindow.EndDesktopItemDrag(ItemId, Cursor.Position, cancel: true);
            }
        }
    }
}
