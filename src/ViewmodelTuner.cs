using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using HarmonyLib;
using UnityEngine;

namespace ViewmodelTuner
{
    public class Main : IModApi
    {
        public void InitMod(Mod _modInstance)
        {
            if (GameManager.IsDedicatedServer)
            {
                Log.Out("[ViewmodelTuner] client-side only mod");
                return;
            }
            Cfg.Init();
            // Patch one class at a time, so a game update that breaks one part leaves the rest working.
            var harmony = new Harmony("c4m3lion.viewmodeltuner");
            foreach (var t in new[] { typeof(Patch_Update), typeof(Patch_DefaultPosition), typeof(Patch_AdsFov), typeof(Patch_OptionsMenu) })
            {
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Log.Error("[ViewmodelTuner] " + t.Name + " failed (game version not supported?): " + e.Message); }
            }
            Log.Out("[ViewmodelTuner] loaded: " + Cfg.Describe());
        }
    }

    public static class Cfg
    {
        public static string FilePath;
        public static bool Enabled = true;
        public static int Fov = 60;      // hip view; the game parses this as an integer
        public static bool AdsOn = false;  // false = vanilla while aiming
        public static int AdsFov = 45;
        public static float X = 0f, Y = -0.03f, Z = 0f;
        public static int Version = 1;

        public static Vector3 Offset { get { return new Vector3(X, Y, Z); } }

        public const int DefFov = 60, DefAds = 45;
        public const float DefY = -0.03f;
        public static void Reset() { Enabled = true; Fov = DefFov; AdsOn = false; AdsFov = DefAds; X = 0f; Y = DefY; Z = 0f; }

        public static string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}, fov {1}, ads {2}, x {3}, y {4}, z {5}",
                Enabled ? "on" : "off", Fov, AdsOn ? AdsFov.ToString(CultureInfo.InvariantCulture) : "vanilla", X, Y, Z);
        }

        public static bool Set(string key, string val)
        {
            var ci = CultureInfo.InvariantCulture;
            float f;
            switch (key)
            {
                case "enabled": Enabled = val == "1" || val == "true" || val == "on"; return true;
                case "fov": if (!float.TryParse(val, NumberStyles.Float, ci, out f)) return false; Fov = Mathf.RoundToInt(Mathf.Clamp(f, 40f, 100f)); return true;
                case "ads": if (!float.TryParse(val, NumberStyles.Float, ci, out f)) return false; AdsOn = f > 0f; if (AdsOn) AdsFov = Mathf.RoundToInt(Mathf.Clamp(f, 40f, 100f)); return true;
                case "x": if (!float.TryParse(val, NumberStyles.Float, ci, out f)) return false; X = (float)Math.Round(Mathf.Clamp(f, -0.15f, 0.15f), 3); return true;
                case "y": if (!float.TryParse(val, NumberStyles.Float, ci, out f)) return false; Y = (float)Math.Round(Mathf.Clamp(f, -0.15f, 0.15f), 3); return true;
                case "z": if (!float.TryParse(val, NumberStyles.Float, ci, out f)) return false; Z = (float)Math.Round(Mathf.Clamp(f, -0.15f, 0.15f), 3); return true;
            }
            return false;
        }

        // Kept in the user data folder, so mod managers and mod updates do not wipe it.
        public static void Init()
        {
            try { FilePath = Path.Combine(Path.Combine(GameIO.GetUserGameDataDir(), "ViewmodelTuner"), "settings.txt"); }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] no settings folder: " + e.Message); }
            Load();
        }

        public static void Load()
        {
            try
            {
                if (FilePath == null || !File.Exists(FilePath)) return;
                foreach (var raw in File.ReadAllLines(FilePath))
                {
                    var line = raw.Trim();
                    int i = line.IndexOf('=');
                    if (line.StartsWith("#") || i < 1) continue;
                    Set(line.Substring(0, i).Trim().ToLowerInvariant(), line.Substring(i + 1).Trim().ToLowerInvariant());
                }
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not read settings: " + e.Message); }
        }

        public static void Save()
        {
            try
            {
                if (FilePath == null) return;
                var ci = CultureInfo.InvariantCulture;
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath,
                    "# Viewmodel Tuner settings. Change them in game with the 'vm' console command (F1) or Options > Video > Viewmodel.\n" +
                    "enabled=" + (Enabled ? "1" : "0") + "\nfov=" + Fov.ToString(ci) + "\nads=" + (AdsOn ? AdsFov : 0).ToString(ci) +
                    "\nx=" + X.ToString(ci) + "\ny=" + Y.ToString(ci) + "\nz=" + Z.ToString(ci) + "\n");
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not save settings: " + e.Message); }
        }
    }

    public static class Applier
    {
        static vp_FPWeapon current;
        static float vanillaFov = -1f;
        static int appliedVersion;
        static float nextTry;

        public static string AdsFovString
        {
            get
            {
                if (Cfg.AdsOn) return Cfg.AdsFov.ToString(CultureInfo.InvariantCulture);
                return vanillaFov > 0f ? Mathf.RoundToInt(vanillaFov).ToString(CultureInfo.InvariantCulture) : null;
            }
        }

        public static bool Aiming()
        {
            var gm = GameManager.Instance;
            var world = gm != null ? gm.World : null;
            var p = world != null ? world.GetPrimaryPlayer() : null;
            return p != null && p.AimingGun;
        }

        public static void Tick(vp_FPWeapon w)
        {
            if (!ReferenceEquals(w, current))
            {
                if (w.originalRenderingFieldOfView <= 0f) return;
                current = w;
                vanillaFov = w.originalRenderingFieldOfView;
                appliedVersion = 0;
                Log.Out("[ViewmodelTuner] vanilla weapon fov " + vanillaFov.ToString(CultureInfo.InvariantCulture));
            }
            float want = Cfg.Enabled ? Cfg.Fov : vanillaFov;
            bool changed = appliedVersion != Cfg.Version;
            if (!changed && Mathf.Abs(w.RenderingFieldOfView - want) < 0.01f) return;
            if (!changed && Time.unscaledTime < nextTry) return;
            bool aiming = Aiming();
            if (!changed && aiming) return;
            nextTry = Time.unscaledTime + 0.25f;
            appliedVersion = Cfg.Version;

            w.originalRenderingFieldOfView = want;
            var st = w.DefaultState;
            if (st != null && st.Preset != null) st.Preset.SetFieldValue("RenderingFieldOfView", want);
            if (!aiming)
            {
                w.RenderingFieldOfView = want;
                if (w.m_Wielded) w.PositionOffset = w.DefaultPosition + w.AimingPositionOffset;
            }
            w.Refresh();
            if (!aiming) w.SnapZoom();
        }
    }

    [HarmonyPatch(typeof(vp_FPWeapon), "Update")]
    public static class Patch_Update
    {
        public static void Postfix(vp_FPWeapon __instance) { Applier.Tick(__instance); }
    }

    // Hip position only: aiming keeps the vanilla position so sights stay aligned.
    [HarmonyPatch(typeof(vp_FPWeapon), "DefaultPosition", MethodType.Getter)]
    public static class Patch_DefaultPosition
    {
        public static void Postfix(ref Vector3 __result)
        {
            if (Cfg.Enabled && !Applier.Aiming()) __result += Cfg.Offset;
        }
    }

    // Aiming FOV: only when the item has no WeaponCameraFOV of its own (scopes keep theirs).
    [HarmonyPatch(typeof(ItemValue), "GetPropertyOverride")]
    public static class Patch_AdsFov
    {
        public static void Postfix(string _propertyName, string _originalValue, ref string __result)
        {
            if (!Cfg.Enabled || _propertyName != "WeaponCameraFOV" || __result != _originalValue) return;
            var s = Applier.AdsFovString;
            if (s != null) __result = s;
        }
    }

    // Video options > Viewmodel tab. Uses the game's own custom option entries.
    [HarmonyPatch(typeof(XUiC_OptionsVideo), "Init")]
    public static class Patch_OptionsMenu
    {
        public static void Postfix(XUiC_OptionsVideo __instance)
        {
            try
            {
                Bool(__instance, "VmTunerEnabled", () => Cfg.Enabled, v => Cfg.Enabled = v, true);
                Int(__instance, "VmTunerFov", () => Cfg.Fov, v => Cfg.Fov = v, Cfg.DefFov);
                Cm(__instance, "VmTunerHeight", () => Cfg.Y, v => Cfg.Y = v, Cfg.DefY);
                Cm(__instance, "VmTunerSide", () => Cfg.X, v => Cfg.X = v, 0f);
                Cm(__instance, "VmTunerDepth", () => Cfg.Z, v => Cfg.Z = v, 0f);
                Bool(__instance, "VmTunerAdsOn", () => Cfg.AdsOn, v => Cfg.AdsOn = v, false);
                Int(__instance, "VmTunerAds", () => Cfg.AdsFov, v => Cfg.AdsFov = v, Cfg.DefAds);
            }
            catch (Exception e) { Log.Error("[ViewmodelTuner] could not set up the options tab: " + e); }
        }

        static XUiC_OptionEntryCustom Entry(XUiC_OptionsVideo w, string name)
        {
            var c = w.GetChildById("Option" + name) as XUiC_OptionEntryCustom;
            if (c == null) Log.Warning("[ViewmodelTuner] option not found in menu: " + name);
            return c;
        }

        // get/set talk to the live settings; 'saved' is what Discard goes back to.
        static void Bind<T>(XUiC_OptionEntryCustom e, Func<T> getLive, Action<T> setLive, Func<T> getUi, Action<T> setUi, T def, Func<T, T, bool> same)
        {
            T saved = getLive();
            e.GetSettingValue = () => { saved = getLive(); setUi(saved); };
            e.DiscardChanges = () => setUi(saved);
            e.IsChangedDelegate = () => !same(getUi(), saved);
            e.IsDefaultDelegate = () => same(getUi(), def);
            e.ResetDefaults = () => setUi(def);
            e.ApplyChanges = immediate =>
            {
                T v = getUi();
                if (!same(v, getLive())) { setLive(v); Cfg.Version++; }
                if (!immediate) { saved = v; Cfg.Save(); }
            };
        }

        static void Bool(XUiC_OptionsVideo w, string name, Func<bool> get, Action<bool> set, bool def)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxBool; if (c == null) return;
            Bind(e, get, set, () => c.Value, v => c.Value = v, def, (a, b) => a == b);
        }

        static void Int(XUiC_OptionsVideo w, string name, Func<int> get, Action<int> set, int def)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxInt; if (c == null) return;
            Bind(e, get, set, () => (int)c.Value, v => c.Value = v, def, (a, b) => a == b);
        }

        // The menu shows centimetres, the game uses metres.
        static void Cm(XUiC_OptionsVideo w, string name, Func<float> get, Action<float> set, float def)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxFloat; if (c == null) return;
            Bind(e, get, set, () => (float)Math.Round(c.Value / 100.0, 3), v => c.Value = Math.Round(v * 100.0, 1), def, (a, b) => Math.Abs(a - b) < 0.0004f);
        }
    }

    public class ConsoleCmdViewmodel : ConsoleCmdAbstract
    {
        public override bool IsExecuteOnClient { get { return true; } }
        public override int DefaultPermissionLevel { get { return 1000; } }
        public override bool AllowedInMainMenu { get { return true; } }
        public override string[] getCommands() { return new[] { "vm", "viewmodel" }; }
        public override string getDescription() { return "Viewmodel Tuner: weapon FOV and position"; }
        public override string getHelp()
        {
            return "vm                settings\n" +
                   "vm fov 60         hip weapon FOV, higher = further away (vanilla 45)\n" +
                   "vm y -0.03        height, negative = lower\n" +
                   "vm x 0.01         sideways, positive = right\n" +
                   "vm z 0.02         depth, positive = further\n" +
                   "vm ads 0          aiming FOV, 0 = vanilla\n" +
                   "vm on | off | reset";
        }
        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var o = SingletonMonoBehaviour<SdtdConsole>.Instance;
            if (_params.Count == 0) { o.Output("[ViewmodelTuner] " + Cfg.Describe()); return; }
            var k = _params[0].ToLowerInvariant();
            bool ok = true;
            if (k == "on") Cfg.Enabled = true;
            else if (k == "off") Cfg.Enabled = false;
            else if (k == "reset") Cfg.Reset();
            else ok = _params.Count >= 2 && k != "enabled" && Cfg.Set(k, _params[1].Replace(',', '.').ToLowerInvariant());
            if (!ok) { o.Output(getHelp()); return; }
            Cfg.Version++;
            Cfg.Save();
            o.Output("[ViewmodelTuner] " + Cfg.Describe());
        }
    }
}
