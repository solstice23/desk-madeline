using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskMadeline
{
    /// <summary>Small human-readable persistent settings file stored beside the executable.</summary>
    internal sealed class PetSettings
    {
        public int Scale = 6;
        public bool InputEnabled = true;
        public bool PadInputEnabled = true;
        public bool InputWhenUnfocused;
        public bool IdleAutonomy;
        public bool ShowExpressions = true;
        public int BadelineCount;
        /// <summary>Controller rumble strength: 0 off, 1 half, 2 on.</summary>
        public int RumbleMode = 2;
        public bool AlwaysOnTop = true;
        public bool ParticlesEnabled = true;
        public bool FreezeFramesEnabled = true;
        public bool InfiniteStamina;
        public bool Invincible;
        public bool SuperDashing;
        public int DashMode = 1;
        /// <summary>Celeste's <c>GrabModes</c>: 0 hold, 1 invert, 2 toggle.</summary>
        public int GrabMode;
        /// <summary>The flyout tab last shown, and its fold-outs left open (comma-separated keys).</summary>
        public int FlyoutTab;
        /// <summary>0 follows Windows' app theme, 1 light, 2 dark.</summary>
        public int Theme;
        public string FlyoutOpen = "";
        public string Language;
        public string Skin = "default";
        public bool CatTailEnabled;
        public bool CatBangsEnabled;
        public bool CustomHairColorsEnabled;
        public int HairColor0 = 0x44B7FF;
        public int HairColor1 = 0xAC3232;
        public int HairColor2 = 0xFF6DEF;
        public int SpeedometerMode;
        public bool HitboxesEnabled;
        /// <summary>What the windows are: 0 solid, 1 dream blocks, 2 water, 3 moon blocks.</summary>
        public int WindowMode;
        public bool IgnoreMaximizedWindows = true;
        /// <summary>Drop behind a window that fills a monitor -- a game, a video -- while it is up.</summary>
        public bool AvoidFullscreen = true;
        public bool RespawnReversalEnabled = true;
        public int EdgeWrapMode;
        /// <summary>With wrapping on, wrap around the monitor she is on rather than all of them.</summary>
        public bool EdgeWrapOneMonitor;
        public bool ElytraEnabled;
        public int SfxMode = 1;          // 0 off, 1 only when focused, 2 always
        public int SfxVolume = 100;
        public int SurfaceSoundIndex = 8;
        /// <summary>Whether the offer to fetch the 64-bit FMOD has been made once already.</summary>
        /// <remarks>
        /// Asked at startup, and only ever once: a copy of Celeste with no runtime the pet can
        /// load will have none tomorrow either, and a dialog every launch about a thing the user
        /// has already declined is nagging. The tray menu keeps the offer for whenever they want
        /// it. Written whichever way they answer, since the asking is what was done.
        /// </remarks>
        public bool SfxRuntimeAsked;
        /// <summary>Where Celeste is, once it has been found or chosen. Empty means look again.</summary>
        public string CelestePath = "";

        static readonly JsonSerializerOptions ItemJsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() },
        };

        readonly string path;

        PetSettings(string path) { this.path = path; }

        public static PetSettings Load(string path)
        {
            var result = new PetSettings(path);
            try
            {
                if (!File.Exists(path)) return result;
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int equals = line.IndexOf('=');
                    if (equals > 0) values[line.Substring(0, equals).Trim()] = line.Substring(equals + 1).Trim();
                }
                if (values.TryGetValue("Scale", out string scale) && int.TryParse(scale, out int scaleValue))
                    result.Scale = Math.Max(2, Math.Min(8, scaleValue));
                ReadBool(values, "InputEnabled", ref result.InputEnabled);
                ReadBool(values, "PadInputEnabled", ref result.PadInputEnabled);
                ReadBool(values, "InputWhenUnfocused", ref result.InputWhenUnfocused);
                ReadBool(values, "IdleAutonomy", ref result.IdleAutonomy);
                ReadBool(values, "ShowExpressions", ref result.ShowExpressions);
                if (values.TryGetValue("BadelineCount", out string badeline) && int.TryParse(badeline, out int badelineValue))
                    result.BadelineCount = Math.Max(0, Math.Min(DesktopBadeline.MaxCount, badelineValue));
                if (values.TryGetValue("RumbleMode", out string rumble) && int.TryParse(rumble, out int rumbleValue))
                    result.RumbleMode = Math.Max(0, Math.Min(2, rumbleValue));
                ReadBool(values, "AlwaysOnTop", ref result.AlwaysOnTop);
                ReadBool(values, "ParticlesEnabled", ref result.ParticlesEnabled);
                ReadBool(values, "FreezeFramesEnabled", ref result.FreezeFramesEnabled);
                ReadBool(values, "InfiniteStamina", ref result.InfiniteStamina);
                ReadBool(values, "Invincible", ref result.Invincible);
                ReadBool(values, "SuperDashing", ref result.SuperDashing);
                if (values.TryGetValue("DashMode", out string dash) && int.TryParse(dash, out int dashValue))
                    result.DashMode = dashValue < 0 ? -1 : Math.Max(0, Math.Min(2, dashValue));
                if (values.TryGetValue("GrabMode", out string grab) && int.TryParse(grab, out int grabValue))
                    result.GrabMode = Math.Max(0, Math.Min(2, grabValue));
                if (values.TryGetValue("FlyoutTab", out string tab) && int.TryParse(tab, out int tabValue))
                    result.FlyoutTab = Math.Max(0, tabValue);
                if (values.TryGetValue("FlyoutOpen", out string flyoutOpen)) result.FlyoutOpen = flyoutOpen;
                if (values.TryGetValue("Theme", out string theme) && int.TryParse(theme, out int themeValue))
                    result.Theme = Math.Max(0, Math.Min(2, themeValue));
                if (values.TryGetValue("Language", out string language) && language.Length > 0)
                    result.Language = language.Trim();
                if (values.TryGetValue("Skin", out string skin) && skin.Length > 0) result.Skin = skin;
                ReadBool(values, "CatTailEnabled", ref result.CatTailEnabled);
                ReadBool(values, "CatBangsEnabled", ref result.CatBangsEnabled);
                ReadBool(values, "CustomHairColorsEnabled", ref result.CustomHairColorsEnabled);
                ReadColor(values, "HairColor0", ref result.HairColor0);
                ReadColor(values, "HairColor1", ref result.HairColor1);
                ReadColor(values, "HairColor2", ref result.HairColor2);
                if (values.TryGetValue("SpeedometerMode", out string speedometer) &&
                    int.TryParse(speedometer, out int speedometerValue))
                    result.SpeedometerMode = Math.Max(0, Math.Min(3, speedometerValue));
                ReadBool(values, "HitboxesEnabled", ref result.HitboxesEnabled);
                // DreamBlockMode was the same choice as a yes/no, before water was one of
                // the answers. Read it when the newer key is absent, so nobody's dream desktop
                // turns back to ordinary windows on upgrade.
                if (values.TryGetValue("WindowMode", out string windowMode) &&
                    int.TryParse(windowMode, out int windowModeValue))
                    result.WindowMode = Math.Max(0, Math.Min(4, windowModeValue));
                else if (values.TryGetValue("DreamBlockMode", out string dreamBlocks) &&
                    bool.TryParse(dreamBlocks, out bool dreamBlocksValue) && dreamBlocksValue)
                    result.WindowMode = 1;
                ReadBool(values, "IgnoreMaximizedWindows", ref result.IgnoreMaximizedWindows);
                ReadBool(values, "AvoidFullscreen", ref result.AvoidFullscreen);
                ReadBool(values, "RespawnReversalEnabled", ref result.RespawnReversalEnabled);
                if (values.TryGetValue("EdgeWrapMode", out string edgeWrap) &&
                    int.TryParse(edgeWrap, out int edgeWrapValue))
                    result.EdgeWrapMode = Math.Max(0, Math.Min(3, edgeWrapValue));
                ReadBool(values, "EdgeWrapOneMonitor", ref result.EdgeWrapOneMonitor);
                ReadBool(values, "ElytraEnabled", ref result.ElytraEnabled);
                if (values.TryGetValue("SfxMode", out string sfxMode) &&
                    int.TryParse(sfxMode, out int sfxModeValue))
                    result.SfxMode = Math.Max(0, Math.Min(2, sfxModeValue));
                if (values.TryGetValue("SfxVolume", out string sfxVolume) &&
                    int.TryParse(sfxVolume, out int sfxVolumeValue))
                    result.SfxVolume = Math.Max(0, Math.Min(100, sfxVolumeValue));
                if (values.TryGetValue("SurfaceSoundIndex", out string surfaceSound) &&
                    int.TryParse(surfaceSound, out int surfaceSoundValue))
                    result.SurfaceSoundIndex = Math.Max(0, Math.Min(44, surfaceSoundValue));
                ReadBool(values, "SfxRuntimeAsked", ref result.SfxRuntimeAsked);
                if (values.TryGetValue("CelestePath", out string celestePath))
                    result.CelestePath = celestePath.Trim();
            }
            catch { }
            return result;
        }

        static void ReadBool(Dictionary<string, string> values, string key, ref bool target)
        {
            if (values.TryGetValue(key, out string text) && bool.TryParse(text, out bool value)) target = value;
        }

        static void ReadColor(Dictionary<string, string> values, string key, ref int target)
        {
            if (!values.TryGetValue(key, out string text)) return;
            text = text.Trim().TrimStart('#');
            if (text.Length == 6 && int.TryParse(text, NumberStyles.HexNumber,
                CultureInfo.InvariantCulture, out int value)) target = value;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(path, new[]
                {
                    "# DeskMadeline settings",
                    "Scale=" + Scale,
                    "InputEnabled=" + InputEnabled,
                    "PadInputEnabled=" + PadInputEnabled,
                    "InputWhenUnfocused=" + InputWhenUnfocused,
                    "IdleAutonomy=" + IdleAutonomy,
                    "ShowExpressions=" + ShowExpressions,
                    "BadelineCount=" + Math.Max(0, Math.Min(DesktopBadeline.MaxCount, BadelineCount)),
                    "RumbleMode=" + Math.Max(0, Math.Min(2, RumbleMode)),
                    "AlwaysOnTop=" + AlwaysOnTop,
                    "ParticlesEnabled=" + ParticlesEnabled,
                    "FreezeFramesEnabled=" + FreezeFramesEnabled,
                    "InfiniteStamina=" + InfiniteStamina,
                    "Invincible=" + Invincible,
                    "SuperDashing=" + SuperDashing,
                    "DashMode=" + DashMode,
                    "GrabMode=" + GrabMode,
                    "FlyoutTab=" + FlyoutTab,
                    "FlyoutOpen=" + FlyoutOpen,
                    "Theme=" + Theme,
                    "Language=" + (Language ?? ""),
                    "Skin=" + (Skin ?? "default"),
                    "CatTailEnabled=" + CatTailEnabled,
                    "CatBangsEnabled=" + CatBangsEnabled,
                    "CustomHairColorsEnabled=" + CustomHairColorsEnabled,
                    "HairColor0=#" + HairColor0.ToString("X6", CultureInfo.InvariantCulture),
                    "HairColor1=#" + HairColor1.ToString("X6", CultureInfo.InvariantCulture),
                    "HairColor2=#" + HairColor2.ToString("X6", CultureInfo.InvariantCulture),
                    "SpeedometerMode=" + SpeedometerMode,
                    "HitboxesEnabled=" + HitboxesEnabled,
                    "WindowMode=" + WindowMode,
                    "IgnoreMaximizedWindows=" + IgnoreMaximizedWindows,
                    "AvoidFullscreen=" + AvoidFullscreen,
                    "RespawnReversalEnabled=" + RespawnReversalEnabled,
                    "EdgeWrapMode=" + EdgeWrapMode,
                    "EdgeWrapOneMonitor=" + EdgeWrapOneMonitor,
                    "ElytraEnabled=" + ElytraEnabled,
                    "SfxMode=" + SfxMode,
                    "SfxVolume=" + SfxVolume,
                    "SurfaceSoundIndex=" + SurfaceSoundIndex,
                    "SfxRuntimeAsked=" + SfxRuntimeAsked,
                    "CelestePath=" + (CelestePath ?? "")
                });
            }
            catch { }
        }

        public static List<DesktopItemPlacement> LoadDesktopItems(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    return new List<DesktopItemPlacement>();
                var list = JsonSerializer.Deserialize<List<DesktopItemPlacement>>(
                    File.ReadAllText(path), ItemJsonOptions);
                return list == null
                    ? new List<DesktopItemPlacement>()
                    : list.Where(item => item.IsValid).ToList();
            }
            catch
            {
                return new List<DesktopItemPlacement>();
            }
        }

        public static void SaveDesktopItems(string path, IEnumerable<DesktopItemPlacement> items)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var valid = (items ?? Enumerable.Empty<DesktopItemPlacement>())
                    .Where(item => item.IsValid).ToList();
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(valid, ItemJsonOptions));
                File.Move(tmp, path, overwrite: true);
            }
            catch { }
        }
    }
}
