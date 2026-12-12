using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace DeskMadeline
{
    // Desktop level elements, Badeline chasers, procedural courses, portrait expressions,
    // click escape, and controller rumble wired into PetWindow's game loop and DirectComposition presenter.
    public partial class PetWindow
    {
        readonly object pendingDesktopLock = new object();
        readonly Queue<Action> pendingDesktopActions = new Queue<Action>();
        readonly DesktopWorld desktopWorld = new DesktopWorld();
        readonly ClickEscape clickEscape = new ClickEscape(Random.Shared);
        readonly DesktopDrag desktopDrag = new DesktopDrag();
        readonly Stopwatch desktopClock = Stopwatch.StartNew();

        DesktopItems desktopItems;
        DesktopBadeline desktopBadeline;
        PetExpressions petExpressions;
        ControllerRumble controllerRumble;

        readonly object iconCacheLock = new object();
        readonly Dictionary<DesktopItemKind, Bitmap> desktopItemIcons = new Dictionary<DesktopItemKind, Bitmap>();
        readonly HashSet<DesktopItemKind> desktopItemCatalog = new HashSet<DesktopItemKind>();

        readonly object desktopItemWindowLock = new object();
        readonly Dictionary<int, DesktopItemInputWindow> desktopItemWindows = new Dictionary<int, DesktopItemInputWindow>();
        readonly Dictionary<int, DesktopLayer> interactiveLayerScratch = new Dictionary<int, DesktopLayer>();
        readonly List<DesktopLayer> renderDesktopLayers = new List<DesktopLayer>();
        int desktopWindowSyncPending;

        readonly object previewLock = new object();
        Bitmap pendingPreviewBitmap;
        Bitmap activePreviewBitmap;
        Bitmap retiredPreviewBitmap;
        bool previewDirty;
        bool previewActive;
        Point previewScreenPoint;

        DesktopItemPaletteWindow itemPalette;
        CourseToastWindow courseToast;

        float sceneTime;
        bool showExpressions = true;
        int badelineCount;
        int rumbleMode = 2;
        bool announcedCourse;
        bool desktopDragActive;

        static string DesktopItemsPath =>
            System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "desktop_items.json");

        void InitDesktopFeatures()
        {
            showExpressions = settings.ShowExpressions;
            badelineCount = Math.Clamp(settings.BadelineCount, 0, DesktopBadeline.MaxCount);
            rumbleMode = Math.Clamp(settings.RumbleMode, 0, 2);

            controllerRumble = new ControllerRumble(XInputPad.SetVibration);
            controllerRumble.SetAmount((RumbleAmount)rumbleMode);
            player.OnRumble = controllerRumble.Request;
            player.OnStarFlyParticles = EmitStarFlyParticles;
            player.HasDashCollision = id =>
                (desktopItems != null && desktopItems.HasDashSolid(id)) ||
                ((moonMode || kevinMode) && id != FloorId && (desktopItems == null || !desktopItems.IsDesktopSolid(id)));
            player.OnDash = dir => desktopItems?.OnDash(dir);

            desktopItems = new DesktopItems(path => soundEffects.Play(path), controllerRumble.Request, soundEffects);
            desktopItems.Restore(PetSettings.LoadDesktopItems(DesktopItemsPath));
            RebuildDesktopItemIcons();

            desktopBadeline = spriteBank != null ? new DesktopBadeline(spriteBank, soundEffects) : null;
            if (desktopBadeline != null)
            {
                desktopBadeline.SetCount(badelineCount);
                soundEffects.SetChaseMusic(desktopBadeline.Count > 0);
            }

            petExpressions = PetExpressions.Load();
            petExpressions?.SetEnabled(showExpressions);
        }

        void RebuildDesktopItemIcons()
        {
            var fresh = new Dictionary<DesktopItemKind, Bitmap>();
            foreach (DesktopItemKind kind in Enum.GetValues<DesktopItemKind>())
            {
                Bitmap icon = desktopItems?.CreateIcon(kind);
                if (icon != null) fresh[kind] = icon;
            }
            lock (iconCacheLock)
            {
                foreach (Bitmap old in desktopItemIcons.Values) old.Dispose();
                desktopItemIcons.Clear();
                desktopItemCatalog.Clear();
                foreach (var pair in fresh)
                {
                    desktopItemIcons[pair.Key] = pair.Value;
                    desktopItemCatalog.Add(pair.Key);
                }
            }
        }

        void ReloadDesktopBankResources()
        {
            int count = badelineCount;
            desktopBadeline?.Dispose();
            desktopBadeline = spriteBank != null ? new DesktopBadeline(spriteBank, soundEffects) : null;
            if (desktopBadeline != null)
            {
                desktopBadeline.SetCount(count);
                soundEffects.SetChaseMusic(desktopBadeline.Count > 0);
            }
            else soundEffects.SetChaseMusic(false);

            RebuildDesktopItemIcons();
            if (IsHandleCreated) BeginInvoke(new Action(RebuildItemPaletteIfOpen));
        }

        void EnqueueDesktopAction(Action action)
        {
            if (action == null) return;
            lock (pendingDesktopLock) pendingDesktopActions.Enqueue(action);
        }

        void DrainPendingDesktopActions()
        {
            while (true)
            {
                Action next;
                lock (pendingDesktopLock)
                {
                    if (pendingDesktopActions.Count == 0) break;
                    next = pendingDesktopActions.Dequeue();
                }
                next();
            }
        }

        void SaveDesktopItems()
        {
            if (desktopItems == null) return;
            PetSettings.SaveDesktopItems(DesktopItemsPath, desktopItems.SavePlacements());
        }

        internal void SetShowExpressions(bool on)
        {
            showExpressions = on;
            EnqueueDesktopAction(() =>
            {
                petExpressions?.SetEnabled(on);
                if (!on) clickEscape.Cancel();
            });
            SaveSettings();
        }

        internal void SetBadelineCount(int count)
        {
            int clamped = Math.Clamp(count, 0, DesktopBadeline.MaxCount);
            badelineCount = clamped;
            EnqueueDesktopAction(() =>
            {
                if (desktopBadeline == null) return;
                desktopBadeline.SetCount(clamped);
                badelineCount = desktopBadeline.Count;
                soundEffects.SetChaseMusic(desktopBadeline.Count > 0);
            });
            SaveSettings();
        }

        internal void SetRumbleMode(int mode)
        {
            rumbleMode = Math.Clamp(mode, 0, 2);
            EnqueueDesktopAction(() => controllerRumble?.SetAmount((RumbleAmount)rumbleMode));
            SaveSettings();
        }

        internal bool HasBadelineSupport => desktopBadeline?.Available == true;
        internal bool HasDesktopCourse => desktopItems?.Course != null;
        internal bool HasDesktopItemsAvailable
        {
            get { lock (iconCacheLock) return desktopItemCatalog.Count > 0; }
        }

        Bitmap CloneCachedIcon(DesktopItemKind kind)
        {
            lock (iconCacheLock)
            {
                if (!desktopItemIcons.TryGetValue(kind, out Bitmap src) || src == null) return null;
                return new Bitmap(src);
            }
        }

        internal void OpenItemPalette()
        {
            if (InvokeRequired) { BeginInvoke(new Action(OpenItemPalette)); return; }
            if (!HasDesktopItemsAvailable) return;
            if (itemPalette != null && !itemPalette.IsDisposed)
            {
                itemPalette.Close();
                return;
            }
            Point anchor = flyout != null && !flyout.IsDisposed
                ? new Point(flyout.Right, flyout.Top)
                : Cursor.Position;
            var palette = new DesktopItemPaletteWindow(this, CloneCachedIcon, anchor);
            itemPalette = palette;
            palette.FormClosed += (_, _) => { if (itemPalette == palette) itemPalette = null; };
            palette.Activated += (_, _) => BeginInvoke(new Action(RaisePetWindows));
            palette.Show();
            RaisePetWindows();
        }

        internal void RebuildItemPaletteIfOpen()
        {
            if (itemPalette == null || itemPalette.IsDisposed) return;
            Point loc = itemPalette.Location;
            itemPalette.Close();
            if (!HasDesktopItemsAvailable) return;
            var palette = new DesktopItemPaletteWindow(this, CloneCachedIcon, loc);
            palette.Location = loc;
            itemPalette = palette;
            palette.FormClosed += (_, _) => { if (itemPalette == palette) itemPalette = null; };
            palette.Activated += (_, _) => BeginInvoke(new Action(RaisePetWindows));
            palette.Show();
            RaisePetWindows();
        }

        internal void UpdatePalettePreview(DesktopItemKind kind, Bitmap icon, Point screenPoint)
        {
            if (icon == null) return;
            Bitmap copy = new Bitmap(icon);
            lock (previewLock)
            {
                pendingPreviewBitmap?.Dispose();
                pendingPreviewBitmap = copy;
                previewDirty = true;
                previewActive = true;
                previewScreenPoint = screenPoint;
            }
        }

        internal void ClearPalettePreview()
        {
            lock (previewLock)
            {
                pendingPreviewBitmap?.Dispose();
                pendingPreviewBitmap = null;
                previewDirty = true;
                previewActive = false;
            }
        }

        internal void PlaceDesktopItem(DesktopItemKind kind, Point screenPoint)
        {
            EnqueueDesktopAction(() =>
            {
                if (desktopItems == null) return;
                if (desktopItems.Place(kind, screenPoint, desktopWorld, GameScale))
                    SaveDesktopItems();
            });
        }

        internal void BeginDesktopItemDrag(int itemId, Point screenPoint, ResizeEdge resize)
        {
            EnqueueDesktopAction(() =>
            {
                desktopItems?.BeginDrag(itemId, screenPoint, GameScale, resize);
            });
        }

        internal void ContinueDesktopItemDrag(int itemId, Point screenPoint)
        {
            EnqueueDesktopAction(() =>
            {
                desktopItems?.Drag(itemId, screenPoint);
            });
        }

        internal void EndDesktopItemDrag(int itemId, Point screenPoint, bool cancel)
        {
            EnqueueDesktopAction(() =>
            {
                if (desktopItems == null) return;
                bool wasResizing = desktopItems.IsDragging;
                if (desktopItems.EndDrag(itemId, screenPoint, cancel))
                {
                    if (wasResizing)
                    {
                        PrepareDesktopItems();
                        if (!player.IsDead && !player.IsRespawning && !player.BeingDragged && player.CollidesHere)
                            player.DisplaceOutOfSolids();
                    }
                    SaveDesktopItems();
                }
            });
        }

        internal void RequestDesktopItemDelete(int itemId)
        {
            EnqueueDesktopAction(() =>
            {
                if (desktopItems != null && desktopItems.Delete(itemId))
                    SaveDesktopItems();
            });
        }

        internal void ClearAllDesktopItems()
        {
            EnqueueDesktopAction(() =>
            {
                ClearDesktopCourseCore();
                desktopItems?.Clear();
                SaveDesktopItems();
            });
        }

        internal void GenerateDesktopCourse()
        {
            EnqueueDesktopAction(() =>
            {
                if (desktopItems == null) return;
                HashSet<DesktopItemKind> catalog;
                lock (iconCacheLock) catalog = new HashSet<DesktopItemKind>(desktopItemCatalog);
                DesktopCourse next = DesktopCourse.Generate(desktopWorld, GameScale, player.Pos, Random.Shared,
                    desktopItems.SavePlacements(), catalog.Contains);
                if (next != null && StartDesktopCourseCore(next, focus: true, announce: true)) return;
                ShowCourseToast(Loc.T("Course.NoSpace"));
            });
        }

        internal void ReplayDesktopCourse()
        {
            EnqueueDesktopAction(() =>
            {
                if (desktopItems?.Course != null)
                    StartDesktopCourseCore(desktopItems.Course, focus: true, announce: true);
            });
        }

        internal void ClearDesktopCourse()
        {
            EnqueueDesktopAction(ClearDesktopCourseCore);
        }

        bool StartDesktopCourseCore(DesktopCourse course, bool focus, bool announce)
        {
            if (desktopItems == null || !desktopItems.ReplaceCourse(course)) return false;
            desktopWorld.CourseArena = course.Arena;
            windowsChanged = true;
            RebuildSolids((float)FixedDt);
            PrepareDesktopItems();
            ResetDesktopFeaturesForReset();
            player.ResetTo(course.Start);
            player.Facing = course.Direction;
            player.SoundEvents.Clear();
            dragging = false;
            desktopDragActive = false;
            if (introWakeUp)
            {
                introWakeUp = false;
                player.PlaySprite("idle", true);
            }
            announcedCourse = false;
            if (focus && IsHandleCreated)
            {
                BeginInvoke(new Action(() =>
                {
                    if (itemPalette != null && !itemPalette.IsDisposed) itemPalette.Close();
                    flyout?.Dismiss();
                    Activate();
                }));
            }
            if (announce) ShowCourseToast(Loc.T("Course.Ready"));
            return true;
        }

        void ClearDesktopCourseCore()
        {
            if (desktopItems?.Course == null) return;
            desktopItems.ClearCourse();
            desktopWorld.CourseArena = RectangleF.Empty;
            windowsChanged = true;
            RebuildSolids((float)FixedDt);
            PrepareDesktopItems();
            if (!player.IsDead && !player.IsRespawning && !player.BeingDragged)
                player.DisplaceOutOfSolids();
        }

        void AdvanceDesktopCourse()
        {
            DesktopCourse course = desktopItems?.Course;
            if (course == null) return;
            if (desktopItems.CourseComplete)
            {
                if (!announcedCourse && !desktopItems.HeartPickupActive)
                {
                    announcedCourse = true;
                    ShowCourseToast(Loc.T("Course.Complete"));
                }
                return;
            }
            if (player.BeingDragged) return;
            if (player.IsRespawning || (!player.IsDead && player.Pos.X >= course.Arena.Left &&
                player.Pos.X <= course.Arena.Right && player.Pos.Y > course.Arena.Bottom))
                StartDesktopCourseCore(course, focus: false, announce: false);
        }

        void ShowCourseToast(string message)
        {
            if (string.IsNullOrEmpty(message) || !IsHandleCreated) return;
            Point anchor = new Point((int)Math.Round(player.Pos.X * GameScale), (int)Math.Round(player.Pos.Y * GameScale));
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                if (courseToast == null || courseToast.IsDisposed)
                    courseToast = new CourseToastWindow();
                courseToast.ShowMessage(message, anchor);
            }));
        }

        void SyncDesktopWorld(List<Solid> baseSolids)
        {
            desktopWorld.BaseSolids.Clear();
            desktopWorld.BaseSolids.AddRange(baseSolids);
            desktopWorld.Monitors.Clear();
            desktopWorld.DisplayFrames.Clear();
            desktopWorld.VirtualBounds = new RectangleF(
                virtualDesktop.Left / (float)GameScale,
                virtualDesktop.Top / (float)GameScale,
                virtualDesktop.Width / (float)GameScale,
                virtualDesktop.Height / (float)GameScale);
            foreach (Screen screen in Screen.AllScreens)
            {
                Rectangle wa = screen.WorkingArea;
                Rectangle bounds = screen.Bounds;
                desktopWorld.Monitors.Add(RectangleF.FromLTRB(
                    ToGamePixels(wa.Left), ToGamePixels(wa.Top),
                    ToGamePixels(wa.Right), ToGamePixels(wa.Bottom)));
                desktopWorld.DisplayFrames.Add(RectangleF.FromLTRB(
                    ToGamePixels(bounds.Left), ToGamePixels(bounds.Top),
                    ToGamePixels(bounds.Right), ToGamePixels(bounds.Bottom)));
            }
        }

        void AddOutsideCourse(List<Solid> destination, Solid solid)
        {
            RectangleF arena = desktopWorld.CourseArena;
            if (arena.IsEmpty)
            {
                destination.Add(solid);
                return;
            }
            RectangleF source = RectangleF.FromLTRB(solid.L, solid.T, solid.R, solid.B);
            RectangleF cut = RectangleF.Intersect(arena, source);
            if (cut.IsEmpty)
            {
                destination.Add(solid);
                return;
            }
            AddPiece(solid.L, solid.T, solid.R, cut.Top);
            AddPiece(solid.L, cut.Bottom, solid.R, solid.B);
            AddPiece(solid.L, cut.Top, cut.Left, cut.Bottom);
            AddPiece(cut.Right, cut.Top, solid.R, cut.Bottom);

            void AddPiece(float left, float top, float right, float bottom)
            {
                if (left >= right || top >= bottom) return;
                Solid piece = solid;
                (piece.L, piece.T, piece.R, piece.B) = (left, top, right, bottom);
                destination.Add(piece);
            }
        }

        void PrepareDesktopItems()
        {
            desktopItems?.Prepare(player, desktopWorld, GameScale, externalHoldables: null, bindPlayerCallbacks: false);
        }

        float AdvanceDesktopHeartPickup(float dt)
        {
            if (desktopItems == null) return 1f;
            float rate = desktopItems.AdvanceHeartPickup(player, desktopWorld, dt);
            if (!showExpressions || desktopItems.HeartPickupActive) clickEscape.Cancel();
            if (desktopItems.HeartPickupActive) desktopBadeline?.Reset();
            return rate;
        }

        void CheckDesktopCollisions(Player p)
        {
            desktopItems?.CheckCollisions(p);
            if (desktopItems == null || !desktopItems.HeartPickupActive)
                desktopBadeline?.CheckCollision(p);
        }

        void AfterDesktopItemsOnly(bool frozen, PetInput input, float step)
        {
            if (!frozen && desktopItems != null && desktopItems.AfterPlayer(player, step, sceneTime, input))
                player.ApplyFreeze(DesktopRefill.PickupFreeze);
        }

        void AfterDesktopPlayer(bool frozen, PetInput input, float step, PetExpressions.PlayerFrame before, bool controlled)
        {
            AfterDesktopItemsOnly(frozen, input, step);
            petExpressions?.Update(step, player, before, controlled);
            if (!frozen && !introWakeUp && (desktopItems == null || !desktopItems.HeartPickupActive) &&
                desktopBadeline is { Count: > 0 })
                desktopBadeline.Advance(player, desktopWorld.NearestMonitor(player.Pos), step);
            AdvanceDesktopCourse();
        }

        void EmitStarFlyParticles(StarFlyParticle kind, PointF origin, float direction)
        {
            if (!ParticlesEnabled) return;
            if (kind == StarFlyParticle.Boost)
                particles.Emit(DesktopFeather.Boost, origin.X, origin.Y, direction, 1.3962634f / 2f, 12, 4f, 4f);
            else
                particles.Emit(DesktopFeather.Flying, origin.X, origin.Y, direction, (float)Math.PI / 6f, 1, 2f, 2f);
        }

        void ResetDesktopFeaturesForReset()
        {
            clickEscape.Cancel();
            desktopDrag.Cancel();
            desktopBadeline?.Reset();
            desktopItems?.CancelHeartPickup();
            controllerRumble?.Stop();
            petExpressions?.Reset();
            soundEffects.StopLoop();
            soundEffects.StopLoop("wallslide");
            soundEffects.StopLoop("swim");
            soundEffects.StopLoop(Player.StarFlyLoop);
            soundEffects.StopLoop(Player.StarFlyWarning);
            soundDucking = false;
        }

        void HandleDesktopScaleChange(int oldScale, int newScale)
        {
            bool hadCourse = desktopItems?.Course != null;
            ClearDesktopCourseCore();
            float ratio = oldScale / (float)newScale;
            ResetDesktopFeaturesForReset();
            player.ResetTo(new PointF((float)Math.Round(player.Pos.X * ratio), (float)Math.Round(player.Pos.Y * ratio)));
            windowsChanged = true;
            RebuildSolids((float)FixedDt);
            PrepareDesktopItems();
            if (!player.IsDead && !player.IsRespawning && !player.BeingDragged)
                player.DisplaceOutOfSolids();
            if (hadCourse) GenerateDesktopCourse();
        }

        void BuildDesktopLayers(int scale)
        {
            renderDesktopLayers.Clear();
            if (desktopItems != null)
            {
                IReadOnlyList<DesktopLayer> placed = desktopItems.Render(scale, desktopBadeline);
                for (int i = 0; i < placed.Count; i++) renderDesktopLayers.Add(placed[i]);
            }

            if (!introWakeUp && !player.IsDead && !player.IsPreDeath && !player.IsRespawning &&
                (desktopItems == null || !desktopItems.HeartPickupForeground) &&
                petExpressions?.Current != null)
            {
                RectangleF monitor = desktopWorld.NearestMonitor(player.Pos);
                if (!monitor.IsEmpty)
                {
                    int ax = (int)Math.Round(player.Pos.X) - 6;
                    int ay = (int)Math.Round(player.Pos.Y) - (player.Ducking ? 12 : 16);
                    var actorBox = new Rectangle(ax, ay, 12, player.Ducking ? 12 : 16);
                    petExpressions.AppendLayers(renderDesktopLayers, actorBox, monitor, player.Facing > 0, scale);
                }
            }

            bool showPreview;
            Point cursor;
            lock (previewLock)
            {
                if (previewDirty)
                {
                    retiredPreviewBitmap = activePreviewBitmap;
                    activePreviewBitmap = pendingPreviewBitmap;
                    pendingPreviewBitmap = null;
                    previewDirty = false;
                }
                showPreview = previewActive && activePreviewBitmap != null;
                cursor = previewScreenPoint;
            }
            if (showPreview)
            {
                float w = activePreviewBitmap.Width * scale;
                float h = activePreviewBitmap.Height * scale;
                var dest = new RectangleF(cursor.X - w * 0.5f, cursor.Y - h * 0.5f, w, h);
                renderDesktopLayers.Add(new DesktopLayer(activePreviewBitmap, dest, depth: 9, opacity: 0.85f));
            }
        }

        void FinalizeDesktopRenderFrame()
        {
            if (retiredPreviewBitmap != null)
            {
                retiredPreviewBitmap.Dispose();
                retiredPreviewBitmap = null;
            }
        }

        void SyncDesktopItemWindows(int scale)
        {
            interactiveLayerScratch.Clear();
            for (int i = 0; i < renderDesktopLayers.Count; i++)
            {
                DesktopLayer layer = renderDesktopLayers[i];
                if (layer.ItemId == 0) continue;
                if (!interactiveLayerScratch.TryGetValue(layer.ItemId, out DesktopLayer existing) ||
                    layer.Depth >= existing.Depth)
                    interactiveLayerScratch[layer.ItemId] = layer;
            }

            bool needsReconcile = false;
            lock (desktopItemWindowLock)
            {
                if (desktopItemWindows.Count != interactiveLayerScratch.Count)
                    needsReconcile = true;
                else
                {
                    foreach (int id in interactiveLayerScratch.Keys)
                        if (!desktopItemWindows.ContainsKey(id)) { needsReconcile = true; break; }
                }

                foreach (var pair in interactiveLayerScratch)
                    if (desktopItemWindows.TryGetValue(pair.Key, out DesktopItemInputWindow win))
                        win.Sync(pair.Value, scale);
            }

            if (needsReconcile && IsHandleCreated && Interlocked.Exchange(ref desktopWindowSyncPending, 1) == 0)
            {
                var snapshotIds = interactiveLayerScratch.Keys.ToArray();
                try
                {
                    BeginInvoke(new Action(() => ReconcileDesktopItemWindows(snapshotIds)));
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Exchange(ref desktopWindowSyncPending, 0);
                }
            }
        }

        void ReconcileDesktopItemWindows(int[] wantedIds)
        {
            Interlocked.Exchange(ref desktopWindowSyncPending, 0);
            if (IsDisposed) return;

            var wanted = new HashSet<int>(wantedIds);
            var toDispose = new List<DesktopItemInputWindow>();
            bool changed = false;

            lock (desktopItemWindowLock)
            {
                foreach (int id in desktopItemWindows.Keys.ToList())
                {
                    if (wanted.Contains(id)) continue;
                    toDispose.Add(desktopItemWindows[id]);
                    desktopItemWindows.Remove(id);
                    changed = true;
                }
                foreach (int id in wantedIds)
                {
                    if (desktopItemWindows.ContainsKey(id)) continue;
                    var win = new DesktopItemInputWindow(this, id);
                    desktopItemWindows[id] = win;
                    win.Show();
                    changed = true;
                }
            }

            foreach (DesktopItemInputWindow stale in toDispose)
            {
                stale.Close();
                stale.Dispose();
            }

            if (changed) RaisePetWindows();
        }

        bool HasDesktopItemWindow(IntPtr hwnd)
        {
            if (itemPalette != null && !itemPalette.IsDisposed && itemPalette.IsHandleCreated && itemPalette.Handle == hwnd)
                return true;
            lock (desktopItemWindowLock)
                return desktopItemWindows.Values.Any(w => w.CachedHandle == hwnd);
        }

        void CollectDesktopItemWindowHandles(List<IntPtr> handles)
        {
            lock (desktopItemWindowLock)
                foreach (DesktopItemInputWindow win in desktopItemWindows.Values)
                    if (win.CachedHandle != IntPtr.Zero) handles.Add(win.CachedHandle);
        }

        void UpdateDesktopWindowsTopMost(bool on)
        {
            if (itemPalette != null && !itemPalette.IsDisposed) itemPalette.TopMost = on;
            IntPtr band = on ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST;
            const uint flags = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
            lock (desktopItemWindowLock)
                foreach (DesktopItemInputWindow win in desktopItemWindows.Values)
                    if (win.CachedHandle != IntPtr.Zero)
                        Win32.SetWindowPos(win.CachedHandle, band, 0, 0, 0, 0, flags);
        }

        void HandleMadelineMouseDown()
        {
            Activate();
            double now = desktopClock.Elapsed.TotalSeconds;
            Point cursor = Cursor.Position;
            EnqueueDesktopAction(() =>
            {
                if (introWakeUp)
                {
                    introWakeUp = false;
                    player.PlaySprite("idle", true);
                }
                desktopDrag.Begin(player, cursor, now, GameScale, allowDrag: !clickEscape.Active);
                desktopDragActive = desktopDrag.IsDragging;
                dragging = desktopDragActive;
            });
        }

        void HandleMadelineMouseMove()
        {
            if ((Control.MouseButtons & MouseButtons.Left) == 0) return;
            double now = desktopClock.Elapsed.TotalSeconds;
            Point cursor = Cursor.Position;
            EnqueueDesktopAction(() =>
            {
                if (desktopDrag.Move(player, cursor, now, GameScale))
                {
                    controllerRumble?.Stop();
                    petExpressions?.PickedUp();
                }
                desktopDragActive = desktopDrag.IsDragging;
                dragging = desktopDragActive;
            });
        }

        void HandleMadelineMouseUp(bool cancel)
        {
            double now = desktopClock.Elapsed.TotalSeconds;
            Point cursor = Cursor.Position;
            EnqueueDesktopAction(() =>
            {
                if (!cancel && desktopDrag.Move(player, cursor, now, GameScale))
                {
                    controllerRumble?.Stop();
                    petExpressions?.PickedUp();
                }
                bool clicked = desktopDrag.Finish(player, desktopWorld.NearestMonitor(player.Pos), now, GameScale, cancel);
                desktopDragActive = false;
                dragging = false;
                if (clicked)
                {
                    if (petExpressions?.Clicked(now) == true)
                        clickEscape.Request(cursor.X / (float)GameScale);
                }
                else
                {
                    petExpressions?.CancelClicks();
                }
            });
        }

        void DisposeDesktopFeatures()
        {
            controllerRumble?.Stop();
            XInputPad.SetVibration(0f);
            soundEffects.SetChaseMusic(false);
            soundEffects.StopLoop(Player.StarFlyLoop);
            soundEffects.StopLoop(Player.StarFlyWarning);

            if (itemPalette != null && !itemPalette.IsDisposed)
            {
                itemPalette.Close();
                itemPalette.Dispose();
                itemPalette = null;
            }
            if (courseToast != null && !courseToast.IsDisposed)
            {
                courseToast.Close();
                courseToast.Dispose();
                courseToast = null;
            }
            lock (desktopItemWindowLock)
            {
                foreach (DesktopItemInputWindow win in desktopItemWindows.Values) win.Dispose();
                desktopItemWindows.Clear();
            }
            lock (previewLock)
            {
                pendingPreviewBitmap?.Dispose();
                pendingPreviewBitmap = null;
                activePreviewBitmap?.Dispose();
                activePreviewBitmap = null;
                retiredPreviewBitmap?.Dispose();
                retiredPreviewBitmap = null;
                previewActive = false;
            }
            lock (iconCacheLock)
            {
                foreach (Bitmap icon in desktopItemIcons.Values) icon.Dispose();
                desktopItemIcons.Clear();
                desktopItemCatalog.Clear();
            }
            desktopItems?.Dispose();
            desktopItems = null;
            desktopBadeline?.Dispose();
            desktopBadeline = null;
            petExpressions?.Dispose();
            petExpressions = null;
        }
    }
}
