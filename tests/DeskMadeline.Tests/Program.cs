using System;

/// <summary>
/// Runs every check and exits non-zero if any of them failed.
/// </summary>
/// <remarks>
/// There is no test framework here on purpose. These drive the real Player at a fixed 60Hz
/// over synthetic Solids and assert vanilla's numbers, which is what AGENTS.md asks for;
/// a framework would add a dependency without adding an assertion. Run it with
///   dotnet run --project tests\DeskMadeline.Tests -c Release
/// Set SFXCHECK=1 as well to play every sound event once against an installed Celeste,
/// which needs speakers and so stays opt-in.
/// </remarks>
static class Program
{
    static int Main()
    {
        int failed = 0;
        failed += GridChecks.Run();       // whole-pixel grid: climbing, borders, landing, respawn
        failed += DreamChecks.Run();      // dream blocks: death position, display edge, being held
        failed += MoonChecks.Run();      // windows as FloatySpaceBlocks
        failed += KevinChecks.Run();     // windows as CrushBlocks
        failed += BumperChecks.Run();
        failed += PufferChecks.Run();    // the pufferfish, and the crystal it throws    // the pinball bumper, and what it ignores
        failed += PushChecks.Run();      // what a window moving into her does
        failed += LiftChecks.Run();      // and what a window moving under her hands her
        failed += WaterChecks.Run();     // swimming, when the windows are water
        failed += SoundChecks.Run();      // super and hyper, at the timings people play them
        failed += DreamHyperChecks.Run(); // the dream hyper, and the crouch that decides it
        failed += SuperDashChecks.Run();  // the Super Dashing variant, and the plain dash beside it
        failed += TheoChecks.Run();       // how the Theo crystal breaks
        failed += EntityDreamChecks.Run();// crystal, jelly and seeker dropped inside a block
        failed += InputChecks.Run();     // bindings: three keys on an action, and what a press is
        failed += GrabModeChecks.Run();  // hold, invert, toggle, and the glove over her head
        failed += MoveChecks.Run();     // the move library, rehearsed on ghosts
        failed += IdleChecks.Run();     // the director that plays her when nobody is
        failed += UpdateChecks.Run();    // whether the build server has a newer build
        failed += SettingsChecks.Run();   // settings defaults, and snapping back onto the displays
        failed += DesktopBackportChecks.Run(); // boosters, feather, JumpThru, click escape, rumble, items, persistence
        failed += FmodChecks.Run();       // which FMOD each build of Celeste has, and where
        failed += HairChecks.Run();      // the hair table, read from the game rather than copied
        failed += AtlasChecks.Run();      // sprites read out of an installed Celeste
        failed += SpriteBankChecks.Run(); // Sprites.xml read as Monocle reads it, and Sprite playing it
        failed += AnimationChecks.Run();  // UpdateSprite and its callbacks, UpdateHair's colour
        failed += SkinModHelperChecks.Run(); // skins as SkinModHelper dresses her
        failed += SoundBankChecks.Run();
        failed += AtlasIndexTool.Run();   // opt-in: regenerate docs/celeste-atlas-index.tsv
        failed += GraphicsDumpTool.Run(); // opt-in: unpack the atlases, see tools/dump-graphics.ps1  // opt-in: every event resolves in Celeste's banks

        Console.WriteLine();
        Console.WriteLine(new string('=', 74));
        Console.WriteLine(failed == 0 ? "ALL CHECKS PASS" : $"{failed} CHECK(S) FAILED");
        return failed == 0 ? 0 : 1;
    }
}
