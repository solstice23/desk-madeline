using System;
using System.Collections.Generic;
using System.Drawing;

namespace DeskMadeline
{
    internal static class DesktopActorSounds
    {
        internal static void Drain(Queue<PlayerSoundEvent> events, DesktopItemFrame frame, SoundEffects audio)
        {
            while (events.TryDequeue(out PlayerSoundEvent sound))
            {
                if (audio == null) frame.Play(sound.Path);
                else audio.Play(sound.Path, sound.Parameter, sound.Value);
            }
        }
    }

    internal sealed class DesktopBumper : DesktopItemWithEffects
    {
        readonly SpriteBloom bloom;
        readonly SoundEffects audio;
        readonly Bumper actor;
        static readonly PType Ambient = new PType
        {
            Tex = new[] { "rect" }, Color = Color.FromArgb(0x47, 0xb5, 0xcc),
            Color2 = Color.FromArgb(0xc4, 0xf4, 0xff), BlinkColor = true, FadeInAndOut = true,
            Size = .5f, SizeRange = .1f, TextureScale = true, RotateAlongDirection = true,
            LifeMin = .2f, LifeMax = .4f, SpeedMin = 10f, SpeedMax = 20f,
        };
        static readonly PType Launch = new PType
        {
            Tex = new[] { "rect" }, Color = Color.FromArgb(0x47, 0xb5, 0xcc),
            Color2 = Color.FromArgb(0xc4, 0xf4, 0xff), BlinkColor = true, LateFade = true,
            Size = .5f, SizeRange = .1f, TextureScale = true, RandomRotation = true,
            LifeMin = .6f, LifeMax = 1.2f, SpeedMin = 40f, SpeedMax = 140f,
            SpeedMultiplier = .1f, GravY = 10f,
        };

        public DesktopBumper(int id, DesktopItemPlacement placement, SpriteBloom bloom, SoundEffects audio)
            : base(id, placement, 80)
        {
            this.bloom = bloom;
            this.audio = audio;
            actor = new Bumper(PointF.Empty, (placement.X * .11f + placement.Y * .07f) % (2f * MathF.Tau));
        }

        public override bool Available => Art("bumper/idle00") != null && Art("rect") != null;
        internal int ParticleCount => Particles.Count;
        protected override PointF Position => Held ? Anchor : actor.Pos;

        public override void Prepare(DesktopWorld world, int scale) => actor.Anchor = Anchor;

        public override bool Advance(DesktopItemFrame frame)
        {
            int before = actor.Hits;
            PointF previous = actor.Pos;
            actor.Update(frame.Dt, frame.Player);
            DesktopActorSounds.Drain(actor.SoundEvents, frame, audio);
            float x = previous.X - Anchor.X, y = previous.Y - Anchor.Y;
            for (int i = 0; i < actor.AmbientPuffs; i++)
            {
                float angle = Random.Shared.NextSingle() * MathF.Tau;
                Particles.Emit(Ambient, x + MathF.Cos(angle) * 8f, y + MathF.Sin(angle) * 8f, angle, MathF.PI / 12f, 1);
            }
            if (actor.Hits != before)
            {
                var dir = actor.LaunchDirection;
                Particles.Emit(Launch, actor.HitPosition.X - Anchor.X + dir.X * 12f, actor.HitPosition.Y - Anchor.Y + dir.Y * 12f,
                    MathF.Atan2(dir.Y, dir.X), .6981317f / 2f, 12, 3f, 3f);
            }
            return false;
        }

        protected override Rectangle Paint()
        {
            Rectangle area;
            using (var g = new ItemCanvas(Body))
            {
                g.Clear();
                DrawCentered(g, Art(actor.FrameId), Center, Center);
                area = g.Dirty;
            }
            return bloom.Apply(Body, area, Center, Center, actor.Ready ? 1f : 0f, radius: 16, opacity: .5f, ambient: .2f);
        }
    }

    internal sealed class DesktopPuffer : DesktopItemWithEffects
    {
        readonly SpriteBloom bloom;
        readonly SoundEffects audio;
        Puffer actor = new Puffer(PointF.Empty);
        PointF home;
        bool initialized;
        float worldBottom;
        readonly PointF[] arcAt = new PointF[28], arcIn = new PointF[28];
        readonly float[] arcAlpha = new float[28];
        static readonly PType Blast = new PType
        {
            Tex = new[] { "refillParticle" }, Color = Color.FromArgb(0xff, 0x72, 0x66),
            Color2 = Color.FromArgb(0xff, 0xcd, 0x82), BlinkColor = true, LateFade = true,
            LifeMin = .3f, LifeMax = .55f, SpeedMin = 20f, SpeedMax = 40f, SpeedMultiplier = .2f, TextureScale = true,
        };

        public DesktopPuffer(int id, DesktopItemPlacement placement, SpriteBloom bloom, SoundEffects audio)
            : base(id, placement, 128)
        {
            this.bloom = bloom;
            this.audio = audio;
        }

        public Puffer Actor => actor;
        public override bool Available => Art("puffer/idle00") != null;
        protected override PointF Position => Held ? Anchor : actor.Pos;
        protected override PointF EffectView => actor.Pos;

        public override void Prepare(DesktopWorld world, int scale)
        {
            if (!initialized || (home != Anchor && !Held && !actor.BeingDragged))
            {
                actor = new Puffer(Anchor);
                home = Anchor;
                initialized = true;
            }
            if (Held)
            {
                actor.DragTo(Anchor);
                home = Anchor;
            }
            else if (actor.BeingDragged) actor.EndDrag();
            var monitor = world.NearestMonitor(Anchor);
            worldBottom = monitor.IsEmpty ? float.PositiveInfinity : monitor.Bottom;
        }

        public override void OnGrabbed() => actor.BeginDrag();
        public override DesktopItemPlacement PlacementWhileHeld(int scale) =>
            Placement with { X = actor.Pos.X * scale, Y = actor.Pos.Y * scale };

        public override bool Advance(DesktopItemFrame frame)
        {
            actor.Update(frame.Dt, frame.Player, frame.Player.Solids,
                frame.Theos ?? Array.Empty<TheoCrystal>(), worldBottom);
            DesktopActorSounds.Drain(actor.SoundEvents, frame, audio);
            if (actor.Explosions > 0)
            {
                for (float angle = 0f; angle < MathF.Tau; angle += .17453292f)
                {
                    float away = 12f + Random.Shared.NextSingle() * 6f;
                    Particles.Emit(Blast, actor.Pos.X - Anchor.X + MathF.Cos(angle) * away,
                        actor.Pos.Y - Anchor.Y + MathF.Sin(angle) * away, angle, .03490659f, 1);
                }
            }
            if (actor.Removed) actor = new Puffer(Anchor);
            return false;
        }

        protected override Rectangle Paint()
        {
            Rectangle area;
            using (var g = new ItemCanvas(Body))
            {
                g.Clear();
                Bitmap image = Art(actor.FrameId);
                if (image != null)
                {
                    var state = g.Save();
                    g.TranslateTransform(Center, Center);
                    if (actor.Rotation != 0f) g.RotateTransform(actor.Rotation * 180f / MathF.PI);
                    if (actor.Facing != 1) g.ScaleTransform(actor.Facing, 1f);
                    if (actor.Outlined) DrawOutline(g, image, 0, 0, actor.Scale.X, actor.Scale.Y);
                    DrawCentered(g, image, 0, 0, actor.Scale.X, actor.Scale.Y);
                    g.Restore(state);
                }
                if (!Held)
                {
                    int marks = actor.AggroArc(arcAt, arcIn, arcAlpha);
                    int x = (int)MathF.Round(actor.Pos.X), y = (int)MathF.Round(actor.Pos.Y);
                    for (int i = 0; i < marks; i++)
                    {
                        int alpha = (int)MathF.Round(Math.Clamp(arcAlpha[i], 0f, 1f) * 255f);
                        if (alpha <= 0) continue;
                        Color color = Color.FromArgb(alpha, Color.White);
                        float ax = Center + MathF.Floor(arcAt[i].X) - x;
                        float ay = Center + MathF.Floor(arcAt[i].Y) - y;
                        g.FillRectangle(color, ax, ay, 1f, 1f);
                        if (!arcIn[i].IsEmpty)
                            g.FillRectangle(color, MathF.Round(ax - arcIn[i].X), MathF.Round(ay - arcIn[i].Y), 1f, 1f);
                    }
                    if (actor.HasEye)
                        g.FillRectangle(Color.Black, Center + MathF.Floor(actor.Eye.X) - x, Center + MathF.Floor(actor.Eye.Y) - y, 1f, 1f);
                }
                area = g.Dirty;
            }
            return bloom.Apply(Body, area, Center, Center, 0f, ambient: .5f);
        }
    }

    internal sealed class DesktopJellyfish : DesktopItem
    {
        readonly SpriteBloom bloom;
        readonly SoundEffects audio;
        public Glider Actor { get; } = new Glider(PointF.Empty);
        PointF home;
        bool initialized;
        RectangleF monitor;

        public DesktopJellyfish(int id, DesktopItemPlacement placement, SpriteBloom bloom, SoundEffects audio)
            : base(id, placement, 72)
        {
            this.bloom = bloom;
            this.audio = audio;
        }

        public override bool Available => Art("glider/idle0") != null;
        protected override PointF Position => Held ? Anchor : Actor.Pos;

        public override void Prepare(DesktopWorld world, int scale)
        {
            monitor = world.NearestMonitor(Anchor);
            if (!initialized || home != Anchor)
            {
                if (!Actor.IsHeld)
                {
                    if (Held) Actor.DragTo(Anchor);
                    else Actor.SnapIntoView(Anchor);
                }
                home = Anchor;
                initialized = true;
            }
            if (!Held && Actor.BeingDragged) Actor.EndDrag(PointF.Empty);
        }

        public override void OnGrabbed()
        {
            Actor.BeginDrag(Actor.Holder);
            audio?.StopLoop(Actor);
        }

        public override DesktopItemPlacement PlacementWhileHeld(int scale) =>
            Placement with { X = Actor.Pos.X * scale, Y = Actor.Pos.Y * scale };

        public override bool Advance(DesktopItemFrame frame)
        {
            var player = frame.Player;
            Actor.Update(frame.Dt, frame.Input, player.Solids, player.MinX, player.MaxX);
            DesktopActorSounds.Drain(Actor.SoundEvents, frame, audio);
            if (Actor.MovementSoundActive)
            {
                audio?.StartLoop(Actor, "event:/new_content/game/10_farewell/glider_movement");
                audio?.SetLoopParameter(Actor, "glider_speed", Actor.MovementSoundSpeed);
            }
            else audio?.StopLoop(Actor);
            if (!Actor.IsHeld && !monitor.IsEmpty && Actor.Pos.Y > monitor.Bottom + 16f)
                Actor.SnapIntoView(Anchor);
            return false;
        }

        protected override Rectangle Paint()
        {
            Rectangle area;
            using (var g = new ItemCanvas(Body))
            {
                g.Clear();
                Bitmap image = Art(Actor.FrameId);
                var state = g.Save();
                g.TranslateTransform(Center, Center);
                if (Actor.Rotation != 0f) g.RotateTransform(Actor.Rotation * 180f / MathF.PI);
                DrawOutline(g, image, 0f, -3.84f * Actor.ScaleY, Actor.ScaleX, Actor.ScaleY);
                DrawCentered(g, image, 0f, -3.84f * Actor.ScaleY, Actor.ScaleX, Actor.ScaleY);
                g.Restore(state);
                area = g.Dirty;
            }
            return bloom.Apply(Body, area, Center, Center, 0f, ambient: .5f);
        }

        public override void Dispose()
        {
            Actor.Holder?.ReleaseHoldableForDrag(Actor);
            audio?.StopLoop(Actor);
            base.Dispose();
        }
    }

    internal static class DesktopDeathBurst
    {
        internal const float Duration = 0.834f; // Celeste DeathEffect.Duration

        internal static void Draw(ItemCanvas g, float centerX, float centerY, Color color, float percent)
        {
            float clamped = Math.Clamp(percent, 0f, 1f);
            float inv = 1f - clamped;
            float ease = 1f - inv * inv * inv; // Ease.CubeOut
            float radius = ease * 24f;
            float scale = 1.5f * inv;
            if (scale <= 0.02f) return;

            Bitmap blob = Sprites.Get("hair00", false);
            if (blob == null)
            {
                float d = Math.Max(1f, 8f * scale);
                for (int i = 0; i < 8; i++)
                {
                    float angle = (i / 8f + ease * 0.25f) * MathF.Tau;
                    float x = MathF.Round(centerX + MathF.Cos(angle) * radius);
                    float y = MathF.Round(centerY + MathF.Sin(angle) * radius);
                    g.FillRectangle(Color.Black, x - d / 2f - 1f, y - d / 2f - 1f, d + 2f, d + 2f);
                }
                for (int i = 0; i < 8; i++)
                {
                    float angle = (i / 8f + ease * 0.25f) * MathF.Tau;
                    float x = MathF.Round(centerX + MathF.Cos(angle) * radius);
                    float y = MathF.Round(centerY + MathF.Sin(angle) * radius);
                    g.FillRectangle(color, x - d / 2f, y - d / 2f, d, d);
                }
                return;
            }

            float w = Math.Max(2f, MathF.Round(blob.Width * scale / 2f) * 2f);
            float h = Math.Max(2f, MathF.Round(blob.Height * scale / 2f) * 2f);
            for (int i = 0; i < 8; i++)
            {
                float angle = (i / 8f + ease * 0.25f) * MathF.Tau;
                float x = MathF.Round(centerX + MathF.Cos(angle) * radius);
                float y = MathF.Round(centerY + MathF.Sin(angle) * radius);
                g.DrawImage(blob, x - w / 2f - 1f, y - h / 2f, w, h, tint: Color.Black, silhouette: true);
                g.DrawImage(blob, x - w / 2f + 1f, y - h / 2f, w, h, tint: Color.Black, silhouette: true);
                g.DrawImage(blob, x - w / 2f, y - h / 2f - 1f, w, h, tint: Color.Black, silhouette: true);
                g.DrawImage(blob, x - w / 2f, y - h / 2f + 1f, w, h, tint: Color.Black, silhouette: true);
            }
            for (int i = 0; i < 8; i++)
            {
                float angle = (i / 8f + ease * 0.25f) * MathF.Tau;
                float x = MathF.Round(centerX + MathF.Cos(angle) * radius);
                float y = MathF.Round(centerY + MathF.Sin(angle) * radius);
                g.DrawImage(blob, x - w / 2f, y - h / 2f, w, h, tint: color);
            }
        }
    }

    internal sealed class DesktopTheo : DesktopItemWithEffects
    {
        readonly SoundEffects audio;
        public TheoCrystal Actor { get; private set; } = new TheoCrystal(PointF.Empty);
        PointF home;
        bool initialized;
        RectangleF worldBounds;

        static readonly PType Impact = new PType
        {
            Tex = new[] { "dashParticle" }, Color = Color.FromArgb(0xCB, 0xDB, 0xFC),
            LifeMin = .3f, LifeMax = .8f, Size = 1f,
            SpeedMin = 10f, SpeedMax = 20f, SpeedMultiplier = .1f, LateFade = true,
        };

        public DesktopTheo(int id, DesktopItemPlacement placement, SoundEffects audio)
            : base(id, placement, 96)
        {
            this.audio = audio;
        }

        public override bool Available => Sprites.Get("theoCrystal/idle00", true) != null;
        protected override int Depth => Actor.IsHeld ? 1 : -1;
        protected override PointF Position => Held ? Anchor : Actor.Pos;
        protected override PointF EffectView => Actor.Pos;

        public override void Prepare(DesktopWorld world, int scale)
        {
            worldBounds = world.ActorWorldBounds(Anchor);
            if (!initialized || home != Anchor)
            {
                if (!Actor.IsHeld)
                {
                    if (Held) Actor.DragTo(Anchor);
                    else Actor.SnapIntoView(Anchor);
                }
                home = Anchor;
                initialized = true;
            }
            if (!Held && Actor.BeingDragged) Actor.EndDrag(PointF.Empty);
        }

        public override void OnGrabbed() => Actor.BeginDrag(Actor.Holder);

        public override DesktopItemPlacement PlacementWhileHeld(int scale) =>
            Placement with { X = Actor.Pos.X * scale, Y = Actor.Pos.Y * scale };

        public override bool Advance(DesktopItemFrame frame)
        {
            Actor.Update(frame.Dt, frame.Player, frame.Player.Solids, worldBounds);
            DesktopActorSounds.Drain(Actor.SoundEvents, frame, audio);
            while (Actor.ImpactEvents.TryDequeue(out TheoImpactEvent effect))
            {
                Particles.Emit(Impact,
                    effect.Position.X - Anchor.X,
                    effect.Position.Y - Anchor.Y,
                    effect.Direction, .87266465f, 12, effect.RangeX, effect.RangeY);
            }
            if (Actor.Removed)
            {
                Actor = new TheoCrystal(Anchor);
            }
            return false;
        }

        protected override Rectangle Paint()
        {
            using var g = new ItemCanvas(Body);
            g.Clear();
            if (Actor.IsDying)
            {
                DesktopDeathBurst.Draw(g, Center, Center - TheoCrystal.ColliderHeight / 2f,
                    Color.ForestGreen, Actor.DeathPercent);
                return g.Dirty;
            }
            // TheoCrystal.orig_ctor sets sprite.Scale.X = -1, Origin=(32,42) on 64x64 frame.
            Bitmap image = Sprites.Get(Actor.FrameId, true);
            DrawCentered(g, image, Center, Center - 10f);
            return g.Dirty;
        }

        public override void Dispose()
        {
            Actor.Holder?.ReleaseHoldableForDrag(Actor);
            base.Dispose();
        }
    }

    internal sealed class DesktopSeeker : DesktopItemWithEffects
    {
        readonly SoundEffects audio;
        public Seeker Actor { get; private set; } = new Seeker(PointF.Empty);
        PointF home;
        bool initialized;
        RectangleF worldBounds;
        float deathBurstTimer;
        PointF deathPos;
        ItemBitmap trailCanvas;
        const int TrailRadius = 160;

        static readonly PType AttackParticle = new PType
        {
            Tex = new[] { "dashParticle" }, Color = Color.FromArgb(0x99, 0xE5, 0x50),
            Color2 = Color.FromArgb(0xDD, 0xFF, 0xBC), BlinkColor = true,
            LifeMin = .6f, LifeMax = 1.2f, Size = 1f,
            SpeedMin = 20f, SpeedMax = 40f, SpeedMultiplier = .4f, LateFade = true,
        };
        static readonly PType HitWallParticle = new PType
        {
            Tex = new[] { "dashParticle" }, Color = Color.FromArgb(0x99, 0xE5, 0x50),
            Color2 = Color.FromArgb(0xDD, 0xFF, 0xBC), BlinkColor = true,
            LifeMin = .6f, LifeMax = 1.2f, Size = 1f,
            SpeedMin = 30f, SpeedMax = 60f, SpeedMultiplier = .4f, LateFade = true,
        };
        static readonly PType RegenParticle = new PType
        {
            Tex = new[] { "dashParticle" }, Color = Color.FromArgb(0xCB, 0xDB, 0xFC),
            Color2 = Color.FromArgb(0x57, 0x5F, 0xD9), BlinkColor = true,
            LifeMin = .4f, LifeMax = 1.2f, Size = 1f,
            SpeedMin = 20f, SpeedMax = 100f, SpeedMultiplier = .4f, LateFade = true,
        };

        public DesktopSeeker(int id, DesktopItemPlacement placement, SoundEffects audio)
            : base(id, placement, 128, effectRadius: 128)
        {
            this.audio = audio;
        }

        public override bool Available => Art("seeker/predator00") != null;
        protected override int Depth => 2;
        protected override int EffectDepth => 2;
        protected override PointF Position =>
            deathBurstTimer > 0f ? deathPos :
            Held ? Anchor :
            new PointF(Actor.Pos.X + Actor.Shake.X, Actor.Pos.Y + Actor.Shake.Y);
        protected override PointF EffectView => Actor.Pos;

        public void ResetForRespawn(PointF playerCenter)
        {
            audio?.StopLoop(Actor);
            Actor.ResetForRoomReload(playerCenter);
        }

        public override void Prepare(DesktopWorld world, int scale)
        {
            worldBounds = world.ActorWorldBounds(Anchor);
            if (!initialized || (home != Anchor && !Held && !Actor.BeingDragged))
            {
                audio?.StopLoop(Actor);
                Actor = new Seeker(FindFreeSpawn(Anchor, world.BaseSolids, worldBounds));
                home = Anchor;
                deathBurstTimer = 0f;
                initialized = true;
            }
            if (Held)
            {
                Actor.DragTo(Anchor);
                home = Anchor;
            }
            else if (Actor.BeingDragged) Actor.EndDrag(PointF.Empty);
        }

        static PointF FindFreeSpawn(PointF desired, IList<Solid> solids, RectangleF bounds)
        {
            bool Free(PointF p)
            {
                if (!bounds.IsEmpty && (p.X - Seeker.HalfSize < bounds.Left || p.X + Seeker.HalfSize > bounds.Right ||
                    p.Y - Seeker.HalfSize < bounds.Top || p.Y + Seeker.HalfSize > bounds.Bottom))
                    return false;
                if (solids != null)
                {
                    foreach (Solid s in solids)
                        if (p.X - Seeker.HalfSize < s.R && p.X + Seeker.HalfSize > s.L &&
                            p.Y - Seeker.HalfSize < s.B && p.Y + Seeker.HalfSize > s.T)
                            return false;
                }
                return true;
            }
            if (Free(desired)) return desired;
            for (int r = 8; r <= 48; r += 8)
            {
                PointF[] candidates =
                {
                    new PointF(desired.X, desired.Y - r),
                    new PointF(desired.X + r, desired.Y),
                    new PointF(desired.X - r, desired.Y),
                    new PointF(desired.X, desired.Y + r),
                    new PointF(desired.X + r, desired.Y - r),
                    new PointF(desired.X - r, desired.Y - r),
                };
                foreach (PointF c in candidates)
                    if (Free(c)) return c;
            }
            return desired;
        }

        public override void OnGrabbed()
        {
            audio?.StopLoop(Actor);
            deathBurstTimer = 0f;
            Actor.BeginDrag();
        }

        public override DesktopItemPlacement PlacementWhileHeld(int scale) =>
            Placement with { X = Actor.Pos.X * scale, Y = Actor.Pos.Y * scale };

        public override bool Advance(DesktopItemFrame frame)
        {
            if (deathBurstTimer > 0f)
            {
                deathBurstTimer += frame.Dt;
                if (deathBurstTimer >= DesktopDeathBurst.Duration)
                {
                    deathBurstTimer = 0f;
                    Actor = new Seeker(Anchor);
                }
                return false;
            }

            if (Actor.Removed)
            {
                DesktopActorSounds.Drain(Actor.SoundEvents, frame, audio);
                audio?.StopLoop(Actor);
                deathPos = Actor.Pos;
                deathBurstTimer = 0.0001f;
                return false;
            }

            if (frame.SeekersDormant)
                Actor.UpdateDormant(frame.Dt, frame.Player.Solids, worldBounds);
            else
            {
                var camera = new RectangleF(
                    frame.Player.Pos.X - 160f, frame.Player.Pos.Y - 90f, 320f, 180f);
                Actor.Update(frame.Dt, frame.Player, frame.Player.Solids, worldBounds,
                    camera, frame.Theos);
            }

            DesktopActorSounds.Drain(Actor.SoundEvents, frame, audio);
            if (Actor.BoopedLoopActive)
                audio?.StartLoop(Actor, "event:/game/05_mirror_temple/seeker_booped");
            else
                audio?.StopLoop(Actor);

            while (Actor.ParticleEvents.TryDequeue(out SeekerParticleEvent effect))
            {
                PType type = effect.Kind == SeekerParticleKind.HitWall ? HitWallParticle :
                    effect.Kind == SeekerParticleKind.Regen ? RegenParticle : AttackParticle;
                float dirRange = effect.Kind == SeekerParticleKind.Regen
                    ? MathF.PI / 6f : .87266465f;
                Particles.Emit(type,
                    effect.Position.X - Anchor.X,
                    effect.Position.Y - Anchor.Y,
                    effect.Direction, dirRange, effect.Count, effect.RangeX, effect.RangeY);
            }

            if (Actor.Removed)
            {
                audio?.StopLoop(Actor);
                deathPos = Actor.Pos;
                deathBurstTimer = 0.0001f;
            }
            return false;
        }

        protected override Rectangle Paint()
        {
            using var g = new ItemCanvas(Body);
            g.Clear();
            if (deathBurstTimer > 0f)
            {
                DesktopDeathBurst.Draw(g, Center, Center, Color.HotPink,
                    deathBurstTimer / DesktopDeathBurst.Duration);
                return g.Dirty;
            }
            if (Actor.ShockwaveFrameId != null)
                DrawCentered(g, Art(Actor.ShockwaveFrameId), Center, Center);
            Bitmap image = Sprites.Get(Actor.FrameId, Actor.SpriteFacing < 0);
            DrawCentered(g, image, Center, Center, Actor.RenderScaleX, Actor.RenderScaleY);
            return g.Dirty;
        }

        public override void Render(List<DesktopLayer> layers, int scale)
        {
            if (deathBurstTimer <= 0f && Actor.Trails.Count > 0)
            {
                trailCanvas ??= new ItemBitmap(TrailRadius * 2, TrailRadius * 2);
                using var g = new ItemCanvas(trailCanvas);
                g.Clear();
                foreach (SeekerTrail trail in Actor.Trails)
                {
                    Bitmap frame = Sprites.Get(trail.FrameId, trail.Facing < 0);
                    if (frame == null) continue;
                    float remain = Math.Clamp(1f - trail.Age / .5f, 0f, 1f);
                    float alpha = .75f * remain * remain * remain;
                    float w = frame.Width * trail.ScaleX;
                    float h = frame.Height * trail.ScaleY;
                    float cx = TrailRadius + (trail.Position.X - Actor.Pos.X);
                    float cy = TrailRadius + (trail.Position.Y - Actor.Pos.Y);
                    g.DrawImage(frame, cx - w / 2f, cy - h / 2f, w, h,
                        alpha: alpha, tint: Seeker.TrailColor, silhouette: true);
                }
                AddLayer(layers, trailCanvas, g.Dirty, Actor.Pos, TrailRadius, TrailRadius, scale, Depth - 1);
            }
            base.Render(layers, scale);
        }

        public override void Dispose()
        {
            audio?.StopLoop(Actor);
            foreach (SeekerTrail trail in Actor.Trails) trail.Stamp?.Dispose();
            trailCanvas?.Dispose();
            base.Dispose();
        }
    }
}
