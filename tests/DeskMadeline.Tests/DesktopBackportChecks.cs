using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using DeskMadeline;

// Regression checks for features backported from desk-madline-for-macOS:
// boosters, golden feather (StarFly), JumpThru one-way platforms, SideBounce/BounceBlockLaunch/
// UseRefill/DieFromDust/Hurtbox, ClickEscape, ControllerRumble, DesktopDrag, resizable block
// tile snapping, desktop item JSON persistence, and palette/localization coverage.
static class DesktopBackportChecks
{
    const float Dt = 1f / 60f;
    static int failed;

    static void Check(string what, bool ok)
    {
        Console.WriteLine($"    {(ok ? "ok  " : "FAIL")}  {what}");
        if (!ok) failed++;
    }

    static bool Near(float a, float b, float eps = 1f) => Math.Abs(a - b) <= eps;

    public static int Run()
    {
        failed = 0;
        Console.WriteLine("  Backported gameplay physics & desktop systems");

        CheckBoosters();
        CheckStarFlyAndSuperBounce();
        CheckJumpThru();
        CheckPlayerHelpers();
        CheckClickEscape();
        CheckControllerRumble();
        CheckDesktopDrag();
        CheckResizableSnapping();
        CheckSettingsAndPersistence();
        CheckPaletteOrderAndLocalization();

        return failed;
    }

    static Player MakePlayer(float x, float y, params Solid[] solids)
    {
        var p = new Player
        {
            FreezeFramesEnabled = false,
            Solids = new List<Solid>(solids),
            JumpThrus = new List<Solid>(),
        };
        p.ResetTo(new PointF(x, y));
        return p;
    }

    sealed class TestBooster : IBooster
    {
        public PointF Center { get; }
        public bool Red { get; }
        public int Launches { get; private set; }
        public int Releases { get; private set; }
        public PointF LastDirection { get; private set; }

        public TestBooster(PointF center, bool red) { Center = center; Red = red; }
        public void Launch(Player player, PointF direction) { Launches++; LastDirection = direction; }
        public void Release(Player player) { Releases++; }
    }

    static void CheckBoosters()
    {
        // Green booster: holds in StBoost, snaps to center, refills dashes, launches into StDash without spending dash.
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 200, R = 400, B = 220 };
        var p = MakePlayer(100, 120, floor);
        p.Dashes = 0;
        var green = new TestBooster(new PointF(104, 114), red: false);
        bool entered = p.EnterBooster(green);
        Check("green booster enters StBoost and refills dashes",
            entered && p.State == Player.StBoost && p.Dashes == 1 && p.Stamina == 110f);

        for (int i = 0; i < 20 && p.State == Player.StBoost; i++)
            p.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
        // Aim resolves on the first frame of StDash and invokes IBooster.Launch.
        p.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
        Check("green booster launches into StDash and notifies IBooster",
            p.State == Player.StDash && green.Launches == 1);
        int dashesAfterLaunch = p.Dashes;
        for (int i = 0; i < 6; i++) p.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
        Check("green booster dash preserves refilled dash and flies right",
            dashesAfterLaunch == 1 && p.Speed.X > 200f && p.Pos.X > 110f);

        // Red booster: enters StRedDash, keeps 240 speed, hits wall -> StHitSquash.
        var wall = new Solid { Id = (IntPtr)2, L = 180, T = 40, R = 200, B = 220 };
        var r = MakePlayer(100, 120, floor, wall);
        r.Dashes = 0;
        var red = new TestBooster(new PointF(100, 114), red: true);
        r.EnterBooster(red);
        for (int i = 0; i < 20 && r.State == Player.StBoost; i++)
            r.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
        r.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
        Check("red booster enters StRedDash and notifies IBooster",
            r.State == Player.StRedDash && red.Launches == 1);
        bool reachedConstantSpeed = false;
        bool hitSquash = false;
        for (int i = 0; i < 45; i++)
        {
            r.Update(Dt, new PetInput { AimX = 1, MoveX = 1 });
            if (r.State == Player.StRedDash && Near(r.Speed.X, 240f, 5f)) reachedConstantSpeed = true;
            if (r.State == Player.StHitSquash) { hitSquash = true; break; }
        }
        Check("red booster flies at 240px/s and enters StHitSquash on wall impact",
            reachedConstantSpeed && hitSquash && red.Releases >= 1);
    }

    sealed class TestAtlas : IFrameAtlas
    {
        readonly HashSet<string> keys;
        public TestAtlas(params string[] paths) => keys = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        public bool Has(string path) => keys.Contains(path);
    }

    static void CheckStarFlyAndSuperBounce()
    {
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 260, R = 500, B = 280 };
        var p = MakePlayer(100, 180, floor);
        // Synthetic Sprites.xml with startStarFly -> starFly animations so the feather coroutine runs.
        var doc = System.Xml.Linq.XDocument.Parse(@"
            <Sprites>
              <player path='characters/player/'>
                <Loop id='idle' path='idle' delay='0.1' frames='0' />
                <Anim id='startStarFly' path='startStarFly' delay='0.05' frames='0,1' goto='starFly' />
                <Loop id='starFly' path='starFly' delay='0.08' frames='0' />
              </player>
            </Sprites>");
        var atlas = new TestAtlas(
            "characters/player/idle00",
            "characters/player/startStarFly00",
            "characters/player/startStarFly01",
            "characters/player/starFly00");
        var bank = SpriteBank.Load(atlas, doc, Array.Empty<System.Xml.Linq.XDocument>());
        p.ResetSprite(bank, "player", Player.ModeMadeline, null);

        var particles = new List<StarFlyParticle>();
        p.OnStarFlyParticles = (kind, _, _) => particles.Add(kind);

        bool started = p.StartStarFly();
        Check("StartStarFly enters StStarFly", started && p.State == Player.StStarFly);
        float t = 0f;
        for (int i = 0; i < 40; i++)
        {
            t += Dt;
            p.Sprite.Update(Dt);
            p.Update(Dt, new PetInput { FeatherX = 0.8f, FeatherY = -0.6f, AimX = 1 }, t);
        }
        Check("golden feather accelerates along analog stick and emits boost/flying particles",
            p.State == Player.StStarFly && p.Pos.X > 120f && p.Pos.Y < 165f &&
            particles.Contains(StarFlyParticle.Boost) && particles.Contains(StarFlyParticle.Flying));

        // Dashing mid-flight exits StStarFly into StDash cleanly.
        p.BufferDash();
        t += Dt;
        p.Update(Dt, new PetInput { DashPressed = true, AimX = 1 }, t);
        Check("dashing exits StStarFly into StDash", p.State == Player.StDash);

        // SuperBounce (spring/cloud bounce)
        var b = MakePlayer(100, 150, floor);
        b.Dashes = 0;
        b.Stamina = 20f;
        b.SuperBounce(150f);
        Check("SuperBounce sets upward launch speed and restores dashes/stamina",
            Near(b.Speed.Y, -185f, 1f) && b.Dashes == 1 && b.Stamina == 110f);
    }

    static void CheckJumpThru()
    {
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 220, R = 300, B = 240 };
        var platform = new Solid { Id = (IntPtr)10, L = 80, T = 160, R = 160, B = 165, SurfaceSoundIndex = 5 };
        var p = MakePlayer(120, 190, floor);
        p.JumpThrus.Add(platform);

        // Rising from below passes through the one-way platform (-280 px/s reaches ~146.5).
        p.Speed = new PointF(0, -280f);
        float minY = p.Pos.Y;
        for (int i = 0; i < 20; i++)
        {
            p.Update(Dt, default);
            if (p.Pos.Y < minY) minY = p.Pos.Y;
        }
        Check("rising player passes upward through JumpThru unobstructed", minY < 155f);

        // Falling from above lands squarely on the JumpThru top edge.
        for (int i = 0; i < 45; i++) p.Update(Dt, default);
        Check("falling player lands on JumpThru and rides it",
            Near(p.Pos.Y, 160f, 0.5f) && p.onGround && p.IsRidingJumpThru(platform));
    }

    static void CheckPlayerHelpers()
    {
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 200, R = 400, B = 220 };
        var p = MakePlayer(120, 140, floor);

        // UseRefill
        p.Dashes = 0;
        bool used1 = p.UseRefill(twoDashes: false);
        bool usedAgain = p.UseRefill(twoDashes: false);
        bool used2 = p.UseRefill(twoDashes: true);
        Check("UseRefill refills 1 dash, rejects when full, and 2-dash refill grants 2 dashes",
            used1 && !usedAgain && used2 && p.Dashes == 2);

        // SideBounce
        p.Dashes = 0;
        bool bounced = p.SideBounce(1, 116f, 134f);
        Check("SideBounce launches horizontally/vertically and refills dash",
            bounced && Near(p.Speed.X, 240f) && Near(p.Speed.Y, -140f) && p.Dashes == 1);

        // BounceBlockLaunch
        p.BounceBlockLaunch(new PointF(40f, -240f));
        Check("BounceBlockLaunch sets normal state and imparts launch velocity",
            p.State == Player.StNormal && Near(p.Speed.X, 40f) && Near(p.Speed.Y, -240f));

        // HurtboxOverlaps: standing hurtbox is [X-3, X+3] x [Y-9, Y]
        p.ResetTo(new PointF(100, 100));
        Check("HurtboxOverlaps matches standing inset bounds",
            p.HurtboxOverlaps(101f, 93f, 105f, 97f) &&
            !p.HurtboxOverlaps(104f, 93f, 108f, 97f));

        // DieFromDust respects Invincible
        p.Invincible = true;
        p.DieFromDust(new PointF(100, 95));
        bool survived = !p.IsDead;
        p.Invincible = false;
        p.DieFromDust(new PointF(100, 95));
        Check("DieFromDust respects Invincible and kills when vulnerable",
            survived && p.IsDead && p.IsPreDeath);
    }

    static void CheckClickEscape()
    {
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 200, R = 400, B = 220 };
        var p = MakePlayer(200, 200, floor);
        p.Update(Dt, default);
        var escape = new ClickEscape(new Random(42));
        escape.Request(cursorX: 185f);
        Check("ClickEscape activates on request", escape.Active);

        float startX = p.Pos.X;
        for (int i = 0; i < 45 && escape.Active; i++)
        {
            PetInput input = escape.Sample(p, Dt);
            p.Update(Dt, input);
        }
        Check("ClickEscape drives Madeline away from the cursor to the right",
            p.Pos.X > startX + 20f);

        // Wall right next to Madeline on the escape side causes reversal to the open side.
        var wallRight = new Solid { Id = (IntPtr)2, L = 212, T = 100, R = 230, B = 220 };
        var walled = MakePlayer(200, 200, floor, wallRight);
        walled.Update(Dt, default);
        var escape2 = new ClickEscape(new Random(7));
        escape2.Request(cursorX: 195f); // cursor slightly left -> would go right, but wall blocks right
        for (int i = 0; i < 45 && escape2.Active; i++)
        {
            PetInput input = escape2.Sample(walled, Dt);
            walled.Update(Dt, input);
        }
        Check("ClickEscape reverses away from a blocking wall", walled.Pos.X < 185f);
    }

    static void CheckControllerRumble()
    {
        float lastMotor = -1f;
        var rumble = new ControllerRumble(v => lastMotor = v);
        rumble.SetAmount(RumbleAmount.On);
        rumble.Advance(Dt, currentDevice: 1, hasControl: true);
        rumble.Request(RumbleStrength.Strong, RumbleLength.Short);
        float strong = lastMotor;

        // Weaker request must not downgrade an active stronger rumble.
        rumble.Request(RumbleStrength.Light, RumbleLength.Long);
        bool keptStrong = Near(lastMotor, strong, 0.001f);

        // Half mode scales new requests by 0.5.
        rumble.Stop();
        rumble.SetAmount(RumbleAmount.Half);
        rumble.Advance(Dt, currentDevice: 1, hasControl: true);
        rumble.Request(RumbleStrength.Strong, RumbleLength.Short);
        bool halved = Near(lastMotor, strong * 0.5f, 0.001f);

        // Losing control silences motor immediately.
        rumble.Advance(Dt, currentDevice: 1, hasControl: false);
        bool silencedWhenDisabled = lastMotor == 0f;

        // Expiry returns motor to 0.
        rumble.SetAmount(RumbleAmount.On);
        rumble.Advance(Dt, currentDevice: 1, hasControl: true);
        rumble.Request(RumbleStrength.Medium, RumbleLength.Short);
        for (int i = 0; i < 30; i++) rumble.Advance(Dt, currentDevice: 1, hasControl: true);
        Check("ControllerRumble scales Off/Half/On, keeps stronger rumble, silences when gated, and expires",
            strong > 0.5f && keptStrong && halved && silencedWhenDisabled && lastMotor == 0f);
    }

    static void CheckDesktopDrag()
    {
        var floor = new Solid { Id = (IntPtr)1, L = 0, T = 200, R = 400, B = 220 };
        var monitor = new RectangleF(0, 0, 400, 220);
        var p = MakePlayer(150, 200, floor);
        var drag = new DesktopDrag();

        // Short tap (< 4px, <= 0.3s) is recognized as a click and never drags.
        drag.Begin(p, new PointF(900, 1200), timestamp: 1.0, scale: 6);
        bool started = drag.Move(p, new PointF(902, 1201), timestamp: 1.05, scale: 6);
        bool clicked = drag.Finish(p, monitor, timestamp: 1.1, scale: 6, cancel: false);
        Check("short pointer press within threshold counts as a click without dragging",
            !started && clicked && !p.BeingDragged);

        // Moving >= 4px initiates drag, moves player, and release does not count as click.
        drag.Begin(p, new PointF(900, 1200), timestamp: 2.0, scale: 6);
        bool dragStarted = drag.Move(p, new PointF(930, 1140), timestamp: 2.05, scale: 6);
        bool wasDragging = p.BeingDragged;
        bool dragClicked = drag.Finish(p, monitor, timestamp: 2.1, scale: 6, cancel: false);
        Check("pointer move past threshold drags Madeline and release ends drag without click",
            dragStarted && wasDragging && !dragClicked && !p.BeingDragged && p.Pos.Y < 198f);
    }

    static void CheckResizableSnapping()
    {
        const int scale = 3;
        var initial = new DesktopItemPlacement(DesktopItemKind.DreamBlock, 200, 150, Width: 40, Height: 32);
        var size = new Size(40, 32);
        bool allFixed = true;
        foreach (ResizeEdge edges in new[]
        {
            ResizeEdge.Top, ResizeEdge.Right, ResizeEdge.Bottom, ResizeEdge.Left,
            ResizeEdge.Top | ResizeEdge.Right, ResizeEdge.Top | ResizeEdge.Left,
            ResizeEdge.Bottom | ResizeEdge.Left, ResizeEdge.Bottom | ResizeEdge.Right,
        })
        {
            var result = DesktopResizableBlock.Resize(initial, size, edges, scale,
                (edges & ResizeEdge.Left) != 0 ? -24f : 24f,
                (edges & ResizeEdge.Top) != 0 ? -48f : 48f);
            bool horiz = (edges & (ResizeEdge.Left | ResizeEdge.Right)) != 0;
            bool vert = (edges & (ResizeEdge.Top | ResizeEdge.Bottom)) != 0;
            int h = (edges & ResizeEdge.Left) != 0 ? 1 : -1;
            int v = (edges & ResizeEdge.Top) != 0 ? 1 : -1;
            allFixed &= result.Width == (horiz ? 48 : 40) && result.Height == (vert ? 48 : 32) &&
                Near(result.X + h * result.Width * scale / 2f, initial.X + h * size.Width * scale / 2f, 0.01f) &&
                Near(result.Y + v * result.Height * scale / 2f, initial.Y + v * size.Height * scale / 2f, 0.01f);
        }
        Check("DesktopResizableBlock.Resize snaps all 8 handles to 8px tiles with fixed opposite edges", allFixed);

        var rect = new RectangleF(100, 100, 120, 80);
        Check("DesktopItemInputWindow.ResizeAt detects edges and corners within 6px band",
            DesktopItemInputWindow.ResizeAt(new PointF(100, 100), rect) == (ResizeEdge.Left | ResizeEdge.Top) &&
            DesktopItemInputWindow.ResizeAt(new PointF(224, 140), rect) == ResizeEdge.Right &&
            DesktopItemInputWindow.ResizeAt(new PointF(160, 140), rect) == ResizeEdge.None);
    }

    static void CheckSettingsAndPersistence()
    {
        string dir = Path.Combine(Path.GetTempPath(), "deskmadeline-backport-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string settingsPath = Path.Combine(dir, "settings.txt");
            var fresh = PetSettings.Load(settingsPath);
            Check("new settings defaults: ShowExpressions=true, BadelineCount=0, RumbleMode=2",
                fresh.ShowExpressions && fresh.BadelineCount == 0 && fresh.RumbleMode == 2);

            fresh.ShowExpressions = false;
            fresh.BadelineCount = 4;
            fresh.RumbleMode = 1;
            fresh.Save();
            var reloaded = PetSettings.Load(settingsPath);
            Check("new settings survive Save/Load round-trip",
                !reloaded.ShowExpressions && reloaded.BadelineCount == 4 && reloaded.RumbleMode == 1);

            string itemsPath = Path.Combine(dir, "desktop_items.json");
            var placements = new List<DesktopItemPlacement>
            {
                new DesktopItemPlacement(DesktopItemKind.Heart, 420f, 260f),
                new DesktopItemPlacement(DesktopItemKind.SwapBlock, 300f, 500f, RouteX: 180f, RouteY: 0f),
                new DesktopItemPlacement(DesktopItemKind.DreamBlock, 640f, 360f, Width: 72, Height: 48),
                new DesktopItemPlacement(DesktopItemKind.Refill, float.NaN, 100f), // invalid, should be filtered out
            };
            PetSettings.SaveDesktopItems(itemsPath, placements);
            var loaded = PetSettings.LoadDesktopItems(itemsPath);
            Check("desktop_items.json round-trips valid placements and filters invalid entries",
                loaded.Count == 3 &&
                loaded[0] == placements[0] &&
                loaded[1] == placements[1] &&
                loaded[2] == placements[2]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    static void CheckPaletteOrderAndLocalization()
    {
        var allKinds = Enum.GetValues<DesktopItemKind>();
        Check("palette order covers all 37 DesktopItemKind values exactly once",
            allKinds.Length == 37 &&
            DesktopItemPaletteWindow.Order.Length == allKinds.Length &&
            DesktopItemPaletteWindow.Order.Distinct().Count() == allKinds.Length);
        Check("palette order includes Theo Crystal and Seeker",
            DesktopItemPaletteWindow.Order.Contains(DesktopItemKind.Theo) &&
            DesktopItemPaletteWindow.Order.Contains(DesktopItemKind.Seeker));

        bool closeOk = true;
        foreach (int w in new[] { 260, 320, 420 })
        {
            Rectangle b = DesktopItemPaletteWindow.CloseButtonBounds(w, 46);
            closeOk &= b.Width == DesktopItemPaletteWindow.CloseButtonSize &&
                b.Height == DesktopItemPaletteWindow.CloseButtonSize &&
                b.Left >= 0 && b.Top >= 0 && b.Right <= w && b.Bottom <= 46;
        }
        Check("palette close button bounds stay visible inside the header", closeOk);

        string prevLang = Loc.CurrentCode;
        try
        {
            bool enOk = true, zhOk = true;
            foreach (DesktopItemKind kind in allKinds)
            {
                string key = "Item." + kind;
                Loc.SetLanguage("en");
                enOk &= Loc.T(key) != key;
                Loc.SetLanguage("zh");
                zhOk &= Loc.T(key) != key;
            }
            Check("all 37 desktop items have both English and Chinese localized names", enOk && zhOk);
        }
        finally
        {
            Loc.SetLanguage(prevLang);
        }
    }
}
