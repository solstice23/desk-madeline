using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DeskMadeline
{
    internal enum ItemHitMode { Alpha, Region, Resize }

    [Flags]
    internal enum ResizeEdge { None = 0, Top = 1, Left = 2, Bottom = 4, Right = 8 }

    /// <summary>One rendered layer of a desktop prop, chaser, heart pickup, or portrait expression.</summary>
    internal readonly struct DesktopLayer
    {
        public readonly ItemBitmap ItemBitmap;
        public readonly Bitmap RawBitmap;
        public readonly Color FillColor;
        public readonly Rectangle SourceArea;
        public readonly RectangleF DestPhysical;
        public readonly int Depth;
        public readonly int ItemId;
        public readonly RectangleF HitBounds;
        public readonly ItemHitMode HitMode;
        public readonly float Opacity;
        public readonly bool SmoothScale;

        public DesktopLayer(ItemBitmap bitmap, Rectangle sourceArea, RectangleF destPhysical,
            int depth, int itemId = 0, RectangleF hitBounds = default,
            ItemHitMode hitMode = ItemHitMode.Alpha, float opacity = 1f, bool smoothScale = false)
        {
            ItemBitmap = bitmap;
            RawBitmap = null;
            FillColor = default;
            SourceArea = sourceArea;
            DestPhysical = destPhysical;
            Depth = depth;
            ItemId = itemId;
            HitBounds = hitBounds;
            HitMode = hitMode;
            Opacity = opacity;
            SmoothScale = smoothScale;
        }

        public DesktopLayer(Bitmap rawBitmap, RectangleF destPhysical, int depth, float opacity = 1f, bool smoothScale = false)
        {
            ItemBitmap = null;
            RawBitmap = rawBitmap;
            FillColor = default;
            SourceArea = rawBitmap != null ? new Rectangle(0, 0, rawBitmap.Width, rawBitmap.Height) : Rectangle.Empty;
            DestPhysical = destPhysical;
            Depth = depth;
            ItemId = 0;
            HitBounds = default;
            HitMode = ItemHitMode.Alpha;
            Opacity = opacity;
            SmoothScale = smoothScale;
        }

        public static DesktopLayer SolidFill(Color color, RectangleF destPhysical, int depth, float opacity = 1f)
            => new DesktopLayer(color, destPhysical, depth, opacity);

        DesktopLayer(Color fillColor, RectangleF destPhysical, int depth, float opacity)
        {
            ItemBitmap = null;
            RawBitmap = null;
            FillColor = fillColor;
            SourceArea = Rectangle.Empty;
            DestPhysical = destPhysical;
            Depth = depth;
            ItemId = 0;
            HitBounds = default;
            HitMode = ItemHitMode.Alpha;
            Opacity = opacity;
            SmoothScale = false;
        }

        public DesktopLayer WithItemId(int itemId) =>
            ItemBitmap != null
                ? new DesktopLayer(ItemBitmap, SourceArea, DestPhysical, Depth, itemId, HitBounds, HitMode, Opacity, SmoothScale)
                : this;
    }

    /// <summary>
    /// 1x premultiplied BGRA pixel surface backed by pinned memory, exposed simultaneously to
    /// GDI+ drawing, direct Span pixel manipulation (bloom, dust fringe), and Direct2D uploads.
    /// </summary>
    internal sealed class ItemBitmap : IDisposable
    {
        readonly byte[] buffer;
        GCHandle pin;
        bool disposed;

        public int Width { get; }
        public int Height { get; }
        public int RowBytes { get; }
        public IntPtr Address { get; }
        public Bitmap GdiBitmap { get; }
        public int Version { get; private set; } = 1;
        public Span<byte> Pixels => buffer;

        public ItemBitmap(int width, int height)
        {
            Width = Math.Max(1, width);
            Height = Math.Max(1, height);
            RowBytes = Width * 4;
            buffer = new byte[RowBytes * Height];
            pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            Address = pin.AddrOfPinnedObject();
            GdiBitmap = new Bitmap(Width, Height, RowBytes, PixelFormat.Format32bppPArgb, Address);
        }

        public void Touch() => Version++;

        public void Clear()
        {
            Array.Clear(buffer);
            Touch();
        }

        public void Clear(Rectangle area)
        {
            Rectangle clipped = Rectangle.Intersect(area, new Rectangle(0, 0, Width, Height));
            if (clipped.IsEmpty) return;
            int rowSpan = clipped.Width * 4;
            for (int y = clipped.Top; y < clipped.Bottom; y++)
                Array.Clear(buffer, y * RowBytes + clipped.Left * 4, rowSpan);
            Touch();
        }

        public void SetPixel(int x, int y, Color color)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
            int offset = y * RowBytes + x * 4;
            int a = color.A;
            buffer[offset] = (byte)((color.B * a + 127) / 255);
            buffer[offset + 1] = (byte)((color.G * a + 127) / 255);
            buffer[offset + 2] = (byte)((color.R * a + 127) / 255);
            buffer[offset + 3] = (byte)a;
            Touch();
        }

        public Rectangle OpaqueBounds(Rectangle area)
        {
            Rectangle clipped = Rectangle.Intersect(area, new Rectangle(0, 0, Width, Height));
            if (clipped.IsEmpty) return Rectangle.Empty;
            int left = clipped.Right, top = clipped.Bottom, right = clipped.Left, bottom = clipped.Top;
            ReadOnlySpan<byte> pixels = buffer;
            int stride = RowBytes;
            for (int y = clipped.Top; y < clipped.Bottom; y++)
            {
                int row = y * stride;
                for (int x = clipped.Left; x < clipped.Right; x++)
                {
                    if (pixels[row + x * 4 + 3] == 0) continue;
                    if (x < left) left = x;
                    if (y < top) top = y;
                    if (x + 1 > right) right = x + 1;
                    if (y + 1 > bottom) bottom = y + 1;
                }
            }
            return right > left && bottom > top ? Rectangle.FromLTRB(left, top, right, bottom) : Rectangle.Empty;
        }

        public ItemBitmap Extract(Rectangle region, Size size, Point offset)
        {
            var result = new ItemBitmap(size.Width, size.Height);
            var target = Rectangle.Intersect(new Rectangle(offset, region.Size), new Rectangle(Point.Empty, size));
            if (target.IsEmpty) return result;
            int sourceX = region.X + target.X - offset.X;
            int sourceY = region.Y + target.Y - offset.Y;
            if (sourceX < 0) { target.X -= sourceX; target.Width += sourceX; sourceX = 0; }
            if (sourceY < 0) { target.Y -= sourceY; target.Height += sourceY; sourceY = 0; }
            if (sourceX + target.Width > Width) target.Width = Width - sourceX;
            if (sourceY + target.Height > Height) target.Height = Height - sourceY;
            if (target.Width <= 0 || target.Height <= 0) return result;

            int rowWidth = target.Width * 4;
            ReadOnlySpan<byte> source = buffer;
            Span<byte> output = result.buffer;
            for (int y = 0; y < target.Height; y++)
                source.Slice((sourceY + y) * RowBytes + sourceX * 4, rowWidth)
                    .CopyTo(output.Slice((target.Y + y) * result.RowBytes + target.X * 4, rowWidth));
            result.Touch();
            return result;
        }

        public ItemBitmap Mirror()
        {
            var result = new ItemBitmap(Width, Height);
            int sourceStride = RowBytes / 4, targetStride = result.RowBytes / 4;
            ReadOnlySpan<uint> source = MemoryMarshal.Cast<byte, uint>(buffer.AsSpan());
            Span<uint> target = MemoryMarshal.Cast<byte, uint>(result.buffer.AsSpan());
            for (int y = 0; y < Height; y++)
            {
                ReadOnlySpan<uint> row = source.Slice(y * sourceStride, Width);
                Span<uint> mirrored = target.Slice(y * targetStride, Width);
                for (int x = 0; x < Width; x++) mirrored[Width - 1 - x] = row[x];
            }
            result.Touch();
            return result;
        }

        /// <summary>Creates an independent GDI+ Bitmap copy suitable for WinForms UI controls.</summary>
        public Bitmap ToGdiBitmapClone()
        {
            var clone = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            BitmapData data = clone.LockBits(new Rectangle(0, 0, Width, Height),
                ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            try
            {
                for (int y = 0; y < Height; y++)
                    Marshal.Copy(buffer, y * RowBytes, data.Scan0 + y * data.Stride, RowBytes);
            }
            finally { clone.UnlockBits(data); }
            return clone;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            GdiBitmap.Dispose();
            if (pin.IsAllocated) pin.Free();
        }
    }

    /// <summary>
    /// 1x pixel-art drawing canvas over an <see cref="ItemBitmap"/>, tracking exact dirty bounds
    /// and supporting nearest-neighbor sub-regions, tinting, silhouettes, and transforms.
    /// </summary>
    internal sealed class ItemCanvas : IDisposable
    {
        readonly ItemBitmap target;
        readonly Graphics graphics;
        readonly Rectangle bounds;
        readonly Action<Rectangle> recordDraw;
        readonly PointF[] destPoints = new PointF[3];
        readonly PointF[] markPoints = new PointF[4];
        readonly ColorMatrix colorMatrix = new ColorMatrix();
        readonly ImageAttributes imageAttributes = new ImageAttributes();
        readonly SolidBrush solidBrush = new SolidBrush(Color.Transparent);
        readonly Pen strokePen = new Pen(Color.White, 1f);
        bool touched;

        public Rectangle Dirty { get; private set; }
        public Graphics GdiGraphics => graphics;

        public ItemCanvas(ItemBitmap target, Action<Rectangle> recordDraw = null)
        {
            this.target = target;
            this.recordDraw = recordDraw;
            bounds = new Rectangle(0, 0, target.Width, target.Height);
            graphics = Graphics.FromImage(target.GdiBitmap);
            graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
            graphics.PixelOffsetMode = PixelOffsetMode.Half;
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.CompositingQuality = CompositingQuality.HighSpeed;
        }

        public void Clear()
        {
            graphics.Clear(Color.Transparent);
            Dirty = Rectangle.Empty;
            touched = true;
        }

        public void BeginFrame(Rectangle area)
        {
            Dirty = Rectangle.Empty;
            Clear(area);
        }

        public void Clear(Rectangle area)
        {
            Rectangle clipped = Rectangle.Intersect(area, bounds);
            if (clipped.IsEmpty) return;
            CompositingMode previous = graphics.CompositingMode;
            graphics.CompositingMode = CompositingMode.SourceCopy;
            solidBrush.Color = Color.Transparent;
            graphics.FillRectangle(solidBrush, clipped);
            graphics.CompositingMode = previous;
            touched = true;
        }

        public GraphicsState Save() => graphics.Save();
        public void Restore(GraphicsState state) => graphics.Restore(state);
        public void TranslateTransform(float x, float y) => graphics.TranslateTransform(x, y);
        public void RotateTransform(float degrees) => graphics.RotateTransform(degrees);
        public void ScaleTransform(float x, float y) => graphics.ScaleTransform(x, y);

        bool Mark(float x, float y, float width, float height)
        {
            if (width <= 0f || height <= 0f) return false;
            markPoints[0] = new PointF(x, y);
            markPoints[1] = new PointF(x + width, y);
            markPoints[2] = new PointF(x + width, y + height);
            markPoints[3] = new PointF(x, y + height);
            using Matrix transform = graphics.Transform;
            if (!transform.IsIdentity) transform.TransformPoints(markPoints);
            float minX = markPoints[0].X, maxX = minX;
            float minY = markPoints[0].Y, maxY = minY;
            for (int i = 1; i < 4; i++)
            {
                if (markPoints[i].X < minX) minX = markPoints[i].X;
                if (markPoints[i].X > maxX) maxX = markPoints[i].X;
                if (markPoints[i].Y < minY) minY = markPoints[i].Y;
                if (markPoints[i].Y > maxY) maxY = markPoints[i].Y;
            }
            var rounded = Rectangle.FromLTRB(
                (int)Math.Floor(minX), (int)Math.Floor(minY),
                (int)Math.Ceiling(maxX), (int)Math.Ceiling(maxY));
            rounded = Rectangle.Intersect(rounded, bounds);
            if (rounded.Width <= 0 || rounded.Height <= 0) return false;
            Dirty = Dirty.IsEmpty ? rounded : Rectangle.Union(Dirty, rounded);
            recordDraw?.Invoke(rounded);
            touched = true;
            return true;
        }

        public void DrawImage(Bitmap bitmap, float x, float y, float width, float height,
            float alpha = 1f, Color? tint = null, bool silhouette = false)
        {
            if (bitmap == null || width <= 0f || height <= 0f || alpha <= 0f) return;
            if (!Mark(x, y, width, height)) return;
            DrawCore(bitmap, new RectangleF(0f, 0f, bitmap.Width, bitmap.Height),
                x, y, width, height, alpha, tint, silhouette);
        }

        public void DrawImage(ItemBitmap bitmap, float x, float y, float width, float height,
            float alpha = 1f, Color? tint = null, bool silhouette = false)
            => DrawImage(bitmap?.GdiBitmap, x, y, width, height, alpha, tint, silhouette);

        public void DrawRegion(Bitmap bitmap, Rectangle source, float x, float y, float alpha = 1f,
            Color? tint = null, bool silhouette = false)
        {
            if (bitmap == null || source.Width <= 0 || source.Height <= 0 || alpha <= 0f) return;
            if (!Mark(x, y, source.Width, source.Height)) return;
            DrawCore(bitmap, new RectangleF(source.X, source.Y, source.Width, source.Height),
                x, y, source.Width, source.Height, alpha, tint, silhouette);
        }

        public void DrawRegion(ItemBitmap bitmap, Rectangle source, float x, float y, float alpha = 1f,
            Color? tint = null, bool silhouette = false)
            => DrawRegion(bitmap?.GdiBitmap, source, x, y, alpha, tint, silhouette);

        void DrawCore(Bitmap bitmap, RectangleF source, float x, float y, float width, float height,
            float alpha, Color? tint, bool silhouette)
        {
            alpha = Math.Clamp(alpha, 0f, 1f);
            bool plain = !silhouette && alpha >= 0.9999f &&
                (tint == null || (tint.Value.A == 255 && tint.Value.R == 255 && tint.Value.G == 255 && tint.Value.B == 255));
            if (plain)
            {
                graphics.DrawImage(bitmap, new RectangleF(x, y, width, height), source, GraphicsUnit.Pixel);
                return;
            }

            Color c = tint ?? Color.White;
            float totalAlpha = alpha * (c.A / 255f);
            if (silhouette)
            {
                colorMatrix.Matrix00 = 0f;
                colorMatrix.Matrix11 = 0f;
                colorMatrix.Matrix22 = 0f;
                colorMatrix.Matrix33 = totalAlpha;
                colorMatrix.Matrix40 = c.R / 255f;
                colorMatrix.Matrix41 = c.G / 255f;
                colorMatrix.Matrix42 = c.B / 255f;
                colorMatrix.Matrix43 = 0f;
                colorMatrix.Matrix44 = 1f;
            }
            else
            {
                colorMatrix.Matrix00 = c.R / 255f;
                colorMatrix.Matrix11 = c.G / 255f;
                colorMatrix.Matrix22 = c.B / 255f;
                colorMatrix.Matrix33 = totalAlpha;
                colorMatrix.Matrix40 = 0f;
                colorMatrix.Matrix41 = 0f;
                colorMatrix.Matrix42 = 0f;
                colorMatrix.Matrix43 = 0f;
                colorMatrix.Matrix44 = 1f;
            }
            imageAttributes.SetColorMatrix(colorMatrix);
            destPoints[0] = new PointF(x, y);
            destPoints[1] = new PointF(x + width, y);
            destPoints[2] = new PointF(x, y + height);
            graphics.DrawImage(bitmap, destPoints, source, GraphicsUnit.Pixel, imageAttributes);
        }

        public void FillRectangle(Color color, float x, float y, float width, float height)
        {
            if (width <= 0f || height <= 0f || color.A == 0) return;
            if (!Mark(x, y, width, height)) return;
            solidBrush.Color = color;
            graphics.FillRectangle(solidBrush, x, y, width, height);
        }

        public void DrawPolygon(Color color, PointF[] points)
        {
            if (points == null || points.Length < 2 || color.A == 0) return;
            float minX = points[0].X, maxX = minX, minY = points[0].Y, maxY = minY;
            for (int i = 1; i < points.Length; i++)
            {
                if (points[i].X < minX) minX = points[i].X;
                if (points[i].X > maxX) maxX = points[i].X;
                if (points[i].Y < minY) minY = points[i].Y;
                if (points[i].Y > maxY) maxY = points[i].Y;
            }
            if (!Mark(minX - 1f, minY - 1f, maxX - minX + 2f, maxY - minY + 2f)) return;
            strokePen.Color = color;
            graphics.DrawPolygon(strokePen, points);
        }

        public void Dispose()
        {
            solidBrush.Dispose();
            strokePen.Dispose();
            imageAttributes.Dispose();
            graphics.Dispose();
            if (touched) target.Touch();
        }
    }
}
