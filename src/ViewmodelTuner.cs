using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace ViewmodelTuner
{
    public class Main : IModApi
    {
        public const string HarmonyId = "c4m3lion.viewmodeltuner";
        public static string Version = "?";   // from ModInfo.xml

        public void InitMod(Mod _modInstance)
        {
            Version = _modInstance.VersionString;
            if (GameManager.IsDedicatedServer)
            {
                Log.Out("[ViewmodelTuner] client-side only mod");
                return;
            }
            Cfg.Init();
            // Patch one class at a time, so a game update that breaks one part leaves the rest working.
            var harmony = new Harmony(HarmonyId);
            foreach (var t in new[] { typeof(Patch_Update), typeof(Patch_DefaultPosition), typeof(Patch_AdsFov), typeof(Patch_ParticleScale), typeof(Patch_ArrowJoint),
                typeof(Patch_Zoom), typeof(Patch_ZoomLook), typeof(Patch_OptionsMenu) })
            {
                try { harmony.CreateClassProcessor(t).Patch(); }
                catch (Exception e) { Log.Error("[ViewmodelTuner] " + t.Name + " failed (game version not supported?): " + e.Message); }
            }
            Log.Out("[ViewmodelTuner] loaded: " + Cfg.Describe(null) + ", " + Cfg.Weapons.Count + " weapon(s) with their own settings");
        }
    }

    // The values Viewmodel Tuner changes. Ads 0 means the game's own aiming view.
    public enum K { Fov, Ads, X, Y, Z }

    // One set of values. Global has all of them; a weapon only has the ones that differ from global.
    public sealed class Vals
    {
        readonly float?[] v = new float?[5];
        public float? this[K k] { get { return v[(int)k]; } set { v[(int)k] = value; } }
        public Vals Clone() { var c = new Vals(); Array.Copy(v, c.v, v.Length); return c; }
        public bool Same(Vals o) { for (int i = 0; i < v.Length; i++) if (v[i] != o.v[i]) return false; return true; }
        public bool Empty { get { foreach (var x in v) if (x.HasValue) return false; return true; } }
    }

    public static class Cfg
    {
        public static readonly K[] Keys = { K.Fov, K.Ads, K.X, K.Y, K.Z };
        public static readonly string[] Names = { "fov", "ads", "x", "y", "z" };
        public const int DefFov = 60, DefAds = 45;
        public const float DefY = -0.03f;

        public static bool Enabled = true;
        public static bool FovOn = true;   // false = never touch the weapon FOV, only the position
        public static bool ArrowFix;       // put a bow's loaded arrow back on the bow; off because game 3.5 fixes it itself

        // Zoom (see Zoom): a Unity key name ("None" = off), hold or toggle, and the camera FOV while zoomed.
        public const string DefZoomKey = "Z";
        public const int DefZoomFov = 25, MinZoomFov = 10, MaxZoomFov = 60;
        public static string ZoomKey = DefZoomKey;
        public static bool ZoomToggle;
        public static int ZoomFov = DefZoomFov;
        static string parsedKey;
        static KeyCode parsedCode;

        public static KeyCode ZoomKeyCode
        {
            get
            {
                if (parsedKey != ZoomKey) { parsedKey = ZoomKey; parsedCode = ParseKey(ZoomKey); }
                return parsedCode;
            }
        }

        // Any Unity KeyCode name, case ignored; off and none turn zoom off. Returns false for an unknown key.
        public static bool SetZoomKey(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length == 0 || s.Equals("off", StringComparison.OrdinalIgnoreCase) || s.Equals("none", StringComparison.OrdinalIgnoreCase)) { ZoomKey = "None"; return true; }
            var kc = ParseKey(s);
            if (kc == KeyCode.None) return false;
            ZoomKey = kc.ToString();
            return true;
        }

        static KeyCode ParseKey(string s)
        {
            int dummy;
            if (string.IsNullOrEmpty(s) || int.TryParse(s, out dummy)) return KeyCode.None;   // a bare number is not a key name
            try { return (KeyCode)Enum.Parse(typeof(KeyCode), s, true); }
            catch { return KeyCode.None; }
        }

        public static int ClampZoomFov(float f) { return Mathf.RoundToInt(Mathf.Clamp(f, MinZoomFov, MaxZoomFov)); }
        public static Vals Global = Defaults();
        public static Dictionary<string, Vals> Weapons = new Dictionary<string, Vals>(StringComparer.Ordinal);
        public static int Version = 1;     // goes up on every change, so the weapon gets updated

        static string settingsPath, weaponsPath;

        public static Vals Defaults()
        {
            var d = new Vals();
            foreach (var k in Keys) d[k] = Default(k);
            return d;
        }

        public static float Default(K k)
        {
            switch (k)
            {
                case K.Fov: return DefFov;
                case K.Y: return DefY;
                default: return 0f;   // Ads 0 = game's aiming view, X and Z 0
            }
        }

        public static void Reset()
        {
            Enabled = true; FovOn = true; ArrowFix = false;
            ZoomKey = DefZoomKey; ZoomToggle = false; ZoomFov = DefZoomFov;
            Global = Defaults();
            Version++;
        }

        public static float Clamp(K k, float f)
        {
            switch (k)
            {
                case K.Fov: return Mathf.Round(Mathf.Clamp(f, 40f, 100f));   // the game parses FOV as an integer
                case K.Ads: return f > 0f ? Mathf.Round(Mathf.Clamp(f, 40f, 100f)) : 0f;
                default: return (float)Math.Round(Mathf.Clamp(f, -0.15f, 0.15f), 3);
            }
        }

        public static bool TryKey(string name, out K k)
        {
            int i = Array.IndexOf(Names, name);
            k = i >= 0 ? Keys[i] : K.Fov;
            return i >= 0;
        }

        public static bool TryValue(K k, string s, out float f)
        {
            if (!float.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return false;
            f = Clamp(k, f);
            return true;
        }

        public static bool Own(string item, K k)
        {
            Vals w;
            return item != null && Weapons.TryGetValue(item, out w) && w[k].HasValue;
        }

        // The value in use for an item: its own value if it has one, otherwise the global one.
        public static float Get(string item, K k)
        {
            Vals w;
            if (item != null && Weapons.TryGetValue(item, out w) && w[k].HasValue) return w[k].Value;
            return Global[k] ?? Default(k);
        }

        public static float[] Effective(string item)
        {
            var r = new float[Keys.Length];
            foreach (var k in Keys) r[(int)k] = Get(item, k);
            return r;
        }

        public static void SetGlobal(K k, float f) { Global[k] = Clamp(k, f); Version++; }

        // A weapon value equal to the global one is not kept, so the weapon follows global for it.
        public static void SetWeapon(string item, K k, float f)
        {
            f = Clamp(k, f);
            Vals w;
            if (!Weapons.TryGetValue(item, out w)) Weapons[item] = w = new Vals();
            w[k] = Mathf.Abs(f - Get(null, k)) < 0.0004f ? (float?)null : f;
            if (w.Empty) Weapons.Remove(item);
            Version++;
        }

        public static void ClearWeapon(string item) { if (Weapons.Remove(item)) Version++; }

        static string F(float f) { return f.ToString(CultureInfo.InvariantCulture); }

        static string Show(K k, float f)
        {
            if (k == K.Ads && f <= 0f) return "game";
            return F(f);
        }

        // item null = the global settings.
        public static string Describe(string item)
        {
            var sb = new StringBuilder();
            if (item == null)
            {
                sb.Append(Enabled ? "on" : "off").Append(", weapon FOV ");
                if (!FovOn) sb.Append("off");
                else if (Applier.ConflictKnown && Applier.FovConflict) sb.Append("left to another mod (").Append(Applier.ConflictOwners).Append(")");
                else sb.Append("on");
                if (ArrowFix) sb.Append(", arrow fix on");
                sb.Append(", zoom ");
                if (ZoomKeyCode == KeyCode.None) sb.Append("off");
                else sb.Append(ZoomKey).Append(ZoomToggle ? " toggle " : " hold ").Append(ZoomFov);
            }
            else sb.Append(item);
            foreach (var k in Keys)
            {
                sb.Append(", ").Append(Names[(int)k]).Append(' ').Append(Show(k, Get(item, k)));
                if (item != null && Own(item, k)) sb.Append('*');
            }
            return sb.ToString();
        }

        // Kept in the user data folder, so mod managers and mod updates do not wipe it.
        public static void Init()
        {
            try
            {
                var dir = Path.Combine(GameIO.GetUserGameDataDir(), "ViewmodelTuner");
                settingsPath = Path.Combine(dir, "settings.txt");
                weaponsPath = Path.Combine(dir, "weapons.txt");
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] no settings folder: " + e.Message); }
            Load();
        }

        static IEnumerable<KeyValuePair<string, string>> Lines(string path, Action<string> onSection)
        {
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("[") && line.EndsWith("]")) { onSection(line.Substring(1, line.Length - 2).Trim()); continue; }
                int i = line.IndexOf('=');
                if (i < 1) continue;
                yield return new KeyValuePair<string, string>(line.Substring(0, i).Trim().ToLowerInvariant(), line.Substring(i + 1).Trim().ToLowerInvariant());
            }
        }

        static bool Bool(string s) { return s == "1" || s == "true" || s == "on"; }

        public static void Load()
        {
            try
            {
                if (settingsPath != null && File.Exists(settingsPath))
                {
                    foreach (var kv in Lines(settingsPath, _ => { }))
                    {
                        K k; float f;
                        if (kv.Key == "enabled") Enabled = Bool(kv.Value);
                        else if (kv.Key == "fovcontrol") FovOn = Bool(kv.Value);
                        else if (kv.Key == "arrowfix") ArrowFix = Bool(kv.Value);
                        else if (kv.Key == "zoomkey") { if (!SetZoomKey(kv.Value)) Log.Warning("[ViewmodelTuner] unknown zoomkey '" + kv.Value + "', keeping " + ZoomKey); }
                        else if (kv.Key == "zoommode") ZoomToggle = kv.Value == "toggle";
                        else if (kv.Key == "zoomfov") { float zf; if (float.TryParse(kv.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out zf)) ZoomFov = ClampZoomFov(zf); }
                        else if (TryKey(kv.Key, out k) && TryValue(k, kv.Value, out f)) Global[k] = f;
                    }
                }
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not read settings.txt: " + e.Message); }

            try
            {
                if (weaponsPath != null && File.Exists(weaponsPath))
                {
                    string item = null;
                    foreach (var kv in Lines(weaponsPath, s => item = s.Length > 0 ? s : null))
                    {
                        K k; float f;
                        if (item == null || !TryKey(kv.Key, out k) || !TryValue(k, kv.Value, out f)) continue;
                        Vals w;
                        if (!Weapons.TryGetValue(item, out w)) Weapons[item] = w = new Vals();
                        w[k] = f;
                    }
                }
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not read weapons.txt: " + e.Message); }
            Version++;
        }

        public static void Save()
        {
            if (settingsPath == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath));
                var sb = new StringBuilder();
                sb.Append("# Viewmodel Tuner settings for all weapons. Change them in game with the 'vm' console command (F1) or Options > Video > Viewmodel.\n");
                sb.Append("# fovcontrol=0 leaves the weapon FOV to the game or to another mod. ads=0 keeps the game's own view while aiming.\n");
                sb.Append("enabled=").Append(Enabled ? "1" : "0").Append('\n');
                sb.Append("fovcontrol=").Append(FovOn ? "1" : "0").Append('\n');
                sb.Append("# arrowfix=1 puts a bow's loaded arrow back on the bow when the game leaves it on the hand (fixed by the game in 3.5).\n");
                sb.Append("arrowfix=").Append(ArrowFix ? "1" : "0").Append('\n');
                sb.Append("# zoomkey is a Unity key name: Z, X, C, LeftAlt, Mouse2 (middle button), Mouse3 and Mouse4 (side buttons), None turns zoom off.\n");
                sb.Append("# zoommode is hold or toggle. zoomfov is the field of view while zoomed, ").Append(MinZoomFov).Append(" to ").Append(MaxZoomFov).Append(", lower is closer.\n");
                sb.Append("zoomkey=").Append(ZoomKey).Append('\n');
                sb.Append("zoommode=").Append(ZoomToggle ? "toggle" : "hold").Append('\n');
                sb.Append("zoomfov=").Append(ZoomFov.ToString(CultureInfo.InvariantCulture)).Append('\n');
                foreach (var k in Keys) sb.Append(Names[(int)k]).Append('=').Append(F(Get(null, k))).Append('\n');
                File.WriteAllText(settingsPath, sb.ToString());

                sb.Length = 0;
                sb.Append("# Viewmodel Tuner settings for single weapons, by item name. A weapon lists only what differs from settings.txt;\n");
                sb.Append("# everything else follows settings.txt. Remove a weapon's section to put it back on the global settings.\n");
                sb.Append("# Easiest to change in game: hold the weapon, then Options > Video > Viewmodel > Apply To, or 'vm weapon' in the F1 console.\n");
                var items = new List<string>(Weapons.Keys);
                items.Sort(StringComparer.Ordinal);
                foreach (var item in items)
                {
                    sb.Append('\n').Append('[').Append(item).Append("]\n");
                    var w = Weapons[item];
                    foreach (var k in Keys) if (w[k].HasValue) sb.Append(Names[(int)k]).Append('=').Append(F(w[k].Value)).Append('\n');
                }
                File.WriteAllText(weaponsPath, sb.ToString());
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not save settings: " + e.Message); }
        }
    }

    // A copy of all settings, so the options window can tell what changed and put it back on Discard.
    public sealed class Snapshot
    {
        bool enabled, fovOn, arrowFix, zoomToggle;
        string zoomKey;
        int zoomFov;
        Vals global;
        Dictionary<string, Vals> weapons;

        public static Snapshot Take()
        {
            var s = new Snapshot { enabled = Cfg.Enabled, fovOn = Cfg.FovOn, arrowFix = Cfg.ArrowFix,
                zoomKey = Cfg.ZoomKey, zoomToggle = Cfg.ZoomToggle, zoomFov = Cfg.ZoomFov, global = Cfg.Global.Clone(), weapons = new Dictionary<string, Vals>(StringComparer.Ordinal) };
            foreach (var kv in Cfg.Weapons) s.weapons[kv.Key] = kv.Value.Clone();
            return s;
        }

        public bool Matches()
        {
            if (enabled != Cfg.Enabled || fovOn != Cfg.FovOn || arrowFix != Cfg.ArrowFix
                || zoomKey != Cfg.ZoomKey || zoomToggle != Cfg.ZoomToggle || zoomFov != Cfg.ZoomFov || !global.Same(Cfg.Global) || weapons.Count != Cfg.Weapons.Count) return false;
            foreach (var kv in weapons)
            {
                Vals w;
                if (!Cfg.Weapons.TryGetValue(kv.Key, out w) || !w.Same(kv.Value)) return false;
            }
            return true;
        }

        public void Restore()
        {
            if (Matches()) return;
            Cfg.Enabled = enabled;
            Cfg.FovOn = fovOn;
            Cfg.ArrowFix = arrowFix;
            Cfg.ZoomKey = zoomKey;
            Cfg.ZoomToggle = zoomToggle;
            Cfg.ZoomFov = zoomFov;
            Cfg.Global = global.Clone();
            Cfg.Weapons = new Dictionary<string, Vals>(StringComparer.Ordinal);
            foreach (var kv in weapons) Cfg.Weapons[kv.Key] = kv.Value.Clone();
            Cfg.Version++;
        }
    }

    public static class Applier
    {
        static vp_FPWeapon current;
        static float vanillaFov = -1f;
        static int appliedVersion;
        static string appliedItem;
        static bool fovTouched;   // we changed the FOV, so it has to be put back once FOV control is switched off
        static float nextTry;

        static string profItem;
        static int profVersion = -1;
        static float[] prof;

        static bool? conflict;
        public static string ConflictOwners = "";

        public static bool AdsOurs;   // the item in hand has no aiming FOV of its own (no scope), so the aiming FOV is ours or vanilla

        public static float VanillaFov { get { return vanillaFov; } }
        public static vp_FPWeapon Weapon { get { return current; } }

        public static bool ConflictKnown { get { return conflict.HasValue; } }

        // Another mod that patches how the weapon FOV is applied (for example Custom FPV FOV) owns the FOV then.
        public static bool FovConflict
        {
            get
            {
                if (!conflict.HasValue) DetectConflict();
                return conflict.Value;
            }
        }

        public static bool FovActive { get { return Cfg.Enabled && Cfg.FovOn && !FovConflict; } }

        static void DetectConflict()
        {
            var owners = new List<string>();
            try
            {
                foreach (var name in new[] { "UpdateZoom", "SnapZoom" })
                {
                    var m = AccessTools.Method(typeof(vp_FPWeapon), name);
                    var info = m != null ? Harmony.GetPatchInfo(m) : null;
                    if (info == null) continue;
                    foreach (var o in info.Owners)
                        if (o != Main.HarmonyId && !owners.Contains(o)) owners.Add(o);
                }
            }
            catch (Exception e) { Log.Warning("[ViewmodelTuner] could not check for other FOV mods: " + e.Message); }
            ConflictOwners = string.Join(", ", owners.ToArray());
            conflict = owners.Count > 0;
            if (conflict.Value) Log.Out("[ViewmodelTuner] another mod changes the weapon FOV (" + ConflictOwners + "), so Viewmodel Tuner leaves the FOV alone and only moves the weapon");
        }

        public static EntityPlayerLocal Player()
        {
            var gm = GameManager.Instance;
            var world = gm != null ? gm.World : null;
            return world != null ? world.GetPrimaryPlayer() : null;
        }

        public static ItemClass HeldItem()
        {
            var p = Player();
            var inv = p != null ? p.inventory : null;
            return inv != null ? inv.holdingItem : null;
        }

        public static string HeldName()
        {
            var ic = HeldItem();
            return ic != null ? ic.Name : null;
        }

        // The item's name in the player's language; the internal name when items are not loaded (main menu).
        public static string ItemLabel(string item)
        {
            var ic = ItemClass.GetItemClass(item);
            var name = ic != null ? ic.GetLocalizedItemName() : null;
            return string.IsNullOrEmpty(name) ? item : name;
        }

        public static bool Aiming()
        {
            var p = Player();
            return p != null && p.AimingGun;
        }

        // Values for the item in hand, recalculated when the item or the settings change.
        public static float[] Current
        {
            get
            {
                var item = HeldName();
                if (prof == null || profVersion != Cfg.Version || !string.Equals(item, profItem, StringComparison.Ordinal))
                {
                    prof = Cfg.Effective(item);
                    profItem = item;
                    profVersion = Cfg.Version;
                }
                return prof;
            }
        }

        public static Vector3 Offset
        {
            get { var p = Current; return new Vector3(p[(int)K.X], p[(int)K.Y], p[(int)K.Z]); }
        }

        public static string AdsFovString
        {
            get
            {
                float ads = Current[(int)K.Ads];
                if (ads > 0f) return Mathf.RoundToInt(ads).ToString(CultureInfo.InvariantCulture);
                return vanillaFov > 0f ? Mathf.RoundToInt(vanillaFov).ToString(CultureInfo.InvariantCulture) : null;
            }
        }

        public static void Tick(vp_FPWeapon w)
        {
            if (!ReferenceEquals(w, current))
            {
                if (w.originalRenderingFieldOfView <= 0f) return;
                current = w;
                vanillaFov = w.originalRenderingFieldOfView;
                appliedVersion = 0;
                fovTouched = false;
                Log.Out("[ViewmodelTuner] vanilla weapon fov " + vanillaFov.ToString(CultureInfo.InvariantCulture));
            }
            var p = Current;
            var item = profItem;
            bool fovOn = FovActive;
            bool doFov = fovOn || fovTouched;
            float want = fovOn ? p[(int)K.Fov] : vanillaFov;
            bool changed = appliedVersion != Cfg.Version || !string.Equals(appliedItem, item, StringComparison.Ordinal);
            if (!changed && (!doFov || Mathf.Abs(w.RenderingFieldOfView - want) < 0.01f)) return;
            if (!changed && Time.unscaledTime < nextTry) return;
            bool aiming = Aiming();
            if (!changed && aiming) return;
            nextTry = Time.unscaledTime + 0.25f;
            appliedVersion = Cfg.Version;
            appliedItem = item;

            if (doFov)
            {
                w.originalRenderingFieldOfView = want;
                var st = w.DefaultState;
                if (st != null && st.Preset != null) st.Preset.SetFieldValue("RenderingFieldOfView", want);
                if (!aiming) w.RenderingFieldOfView = want;
                fovTouched = fovOn;
            }
            if (!aiming && w.m_Wielded) w.PositionOffset = w.DefaultPosition + w.AimingPositionOffset;
            w.Refresh();
            if (!aiming && doFov) w.SnapZoom();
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
            if (Cfg.Enabled && !Applier.Aiming()) __result += Applier.Offset;
        }
    }

    // Aiming FOV: only when the item has no WeaponCameraFOV of its own (scopes keep theirs).
    [HarmonyPatch(typeof(ItemValue), "GetPropertyOverride")]
    public static class Patch_AdsFov
    {
        public static void Postfix(string _propertyName, string _originalValue, ref string __result)
        {
            if (_propertyName != "WeaponCameraFOV") return;
            Applier.AdsOurs = __result == _originalValue;
            if (!Applier.AdsOurs || !Applier.FovActive) return;
            var s = Applier.AdsFovString;
            if (s != null) __result = s;
        }
    }

    // Screen-space particles on the weapon (muzzle flash and similar) are made for the vanilla weapon FOV.
    // The game resets their scale every frame, so scale them here to keep their on-screen size at other FOVs.
    [HarmonyPatch(typeof(CameraMatrixOverride), "UpdateRendererList")]
    public static class Patch_ParticleScale
    {
        static readonly List<ScreenSpaceParticleAspectScaler> found = new List<ScreenSpaceParticleAspectScaler>();

        public static void Postfix(CameraMatrixOverride __instance)
        {
            var w = Applier.Weapon;
            if (w == null || !ReferenceEquals(__instance, w.CameraMatrixOverride) || !Applier.FovActive || Applier.VanillaFov <= 0f) return;
            if (Applier.Aiming() && !Applier.AdsOurs) return;   // a scope's own aiming FOV is vanilla behaviour, leave it
            float r = Mathf.Tan(__instance.fov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(Applier.VanillaFov * 0.5f * Mathf.Deg2Rad);
            if (Mathf.Abs(r - 1f) < 0.001f) return;
            __instance.GetComponentsInChildren(found);
            foreach (var s in found)
                if (s != null && s.isActiveAndEnabled) s.transform.localScale *= r;
            found.Clear();
        }
    }

    // Zoom key, like OptiFine's zoom: narrows the camera FOV while the key is held (or after a press, in toggle mode).
    // The game sets the camera FOV every LateUpdate when not aiming, so narrowing it right after never adds up.
    // Aiming has its own zoom and the game does not reset the FOV then, so zoom stays out of the way while aiming.
    // The weapon keeps its own FOV, so only the world zooms.
    public static class Zoom
    {
        const float EaseTime = 0.12f;   // seconds to zoom fully in or out

        public static float Amount;            // 0 = normal view, 1 = fully zoomed
        public static float LookScale = 1f;    // look speed factor while zoomed, used by Patch_ZoomLook
        static bool toggled;
        static float lastSet = -1f, lastBase;  // what we set and what the game had, in case the game did not reset it

        public static void Tick(EntityPlayerLocal p)
        {
            var key = Cfg.ZoomKeyCode;
            bool dead = p.IsDead();
            bool free = key != KeyCode.None && !dead && !p.AimingGun && !UiOpen(p);
            bool want;
            if (Cfg.ZoomToggle)
            {
                if (key == KeyCode.None || dead) toggled = false;
                else if (free && Input.GetKeyDown(key)) toggled = !toggled;
                want = toggled && !p.AimingGun;
            }
            else
            {
                toggled = false;
                want = free && Input.GetKey(key);
            }
            Amount = Mathf.MoveTowards(Amount, want ? 1f : 0f, Time.unscaledDeltaTime / EaseTime);
            LookScale = 1f;

            var cam = p.playerCamera;
            if (cam == null) return;
            bool untouched = lastSet > 0f && Mathf.Abs(cam.fieldOfView - lastSet) < 0.001f;   // the game did not set it this frame
            if (Amount <= 0f || p.AimingGun)
            {
                if (untouched && !p.AimingGun) cam.fieldOfView = lastBase;   // put the game's value back
                lastSet = -1f;
                return;
            }
            float baseFov = untouched ? lastBase : cam.fieldOfView;
            float fov = Mathf.Lerp(baseFov, Mathf.Min(baseFov, Cfg.ZoomFov), Mathf.SmoothStep(0f, 1f, Amount));
            cam.fieldOfView = fov;
            lastBase = baseFov;
            lastSet = fov;
            LookScale = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / Mathf.Tan(baseFov * 0.5f * Mathf.Deg2Rad);
        }

        static bool UiOpen(EntityPlayerLocal p)
        {
            var ui = p.PlayerUI;
            var wm = ui != null ? ui.windowManager : null;
            return wm != null && (wm.IsInputActive() || wm.IsModalWindowOpen() || wm.IsCursorWindowOpen());
        }
    }

    [HarmonyPatch(typeof(EntityPlayerLocal), "LateUpdate")]
    public static class Patch_Zoom
    {
        static bool failed;

        public static void Postfix(EntityPlayerLocal __instance)
        {
            if (failed) return;
            try { Zoom.Tick(__instance); }
            catch (Exception e) { failed = true; Log.Error("[ViewmodelTuner] zoom turned off after an error: " + e); }
        }
    }

    // Slower look while zoomed, so the view turns as fast on screen as without zoom (the game does the same while aiming).
    // The look speed is swapped in only for the game's look code and put back right after.
    [HarmonyPatch(typeof(PlayerMoveController), "Update")]
    public static class Patch_ZoomLook
    {
        static bool scaled;
        static Vector2 mouse, mouseSet, pad, padSet;

        public static void Prefix(PlayerMoveController __instance)
        {
            scaled = Zoom.LookScale < 0.999f;
            if (!scaled) return;
            mouse = __instance.mouseLookSensitivity;
            pad = __instance.controllerLookSensitivity;
            __instance.mouseLookSensitivity = mouseSet = mouse * Zoom.LookScale;
            __instance.controllerLookSensitivity = padSet = pad * Zoom.LookScale;
        }

        public static void Postfix(PlayerMoveController __instance)
        {
            if (!scaled) return;
            scaled = false;
            // Only put back what is still ours: the options may have changed the sensitivity in between.
            if (__instance.mouseLookSensitivity == mouseSet) __instance.mouseLookSensitivity = mouse;
            if (__instance.controllerLookSensitivity == padSet) __instance.controllerLookSensitivity = pad;
        }
    }

    // Game bug fix, only when arrowfix is on (off by default: game 3.5 fixes it), and then also with the mod itself off.
    // A loaded arrow can end up on the hand instead of the bow and float next to it, for example after starting the game
    // with a bow equipped. The launcher remembers the bow's ProjectileJoint when its action data is made; if the held model
    // was rebuilt since, that joint is gone and the game falls back to the right hand with no offset.
    // Put the arrow on the joint of the model in hand instead, the way the game does when the joint is found.
    [HarmonyPatch(typeof(ItemActionLauncher), "instantiateProjectile")]
    public static class Patch_ArrowJoint
    {
        static bool logged;

        public static void Postfix(ItemActionData __0, Vector3 __1, Transform __result)
        {
            if (!Cfg.ArrowFix) return;
            var d = __0 as ItemActionLauncher.ItemActionDataLauncher;
            if (d == null || __result == null || d.invData == null) return;
            var model = d.invData.model;
            if (model == null) return;
            var joint = d.projectileJointT;
            if (joint != null && joint.IsChildOf(model)) return;   // the game found the right joint
            joint = model.FindInChilds("ProjectileJoint", false);
            if (joint == null) return;
            d.projectileJointT = joint;
            __result.SetParent(joint, false);
            __result.SetLocalPositionAndRotation(__1, Quaternion.identity);
            __result.localScale = Vector3.one;
            Utils.SetLayerRecursively(__result.gameObject, joint.gameObject.layer);
            if (!logged)
            {
                logged = true;
                Log.Out("[ViewmodelTuner] put a loaded arrow back on " + model.name + " (the game had it on the hand)");
            }
        }
    }

    // Video options > Viewmodel tab. Uses the game's own custom option entries.
    [HarmonyPatch(typeof(XUiC_OptionsVideo), "Init")]
    public static class Patch_OptionsMenu
    {
        // Shared by the rows of one options window.
        sealed class Page
        {
            public readonly List<Action> Refresh = new List<Action>();
            public Snapshot Saved = Snapshot.Take();
            public string Item;        // weapon being edited, null = all weapons
            public string HeldItem;
            public int LastAds = Cfg.DefAds;

            public void RefreshAll() { foreach (var r in Refresh) r(); }
        }

        public static void Postfix(XUiC_OptionsVideo __instance)
        {
            try
            {
                var pg = new Page();
                var w = __instance;
                // These two are for all weapons; Defaults while editing one weapon leaves them as they are.
                Bool(pg, w, "VmTunerEnabled", () => Cfg.Enabled, v => { Cfg.Enabled = v; Cfg.Version++; }, () => pg.Item == null || Cfg.Enabled);
                Bool(pg, w, "VmTunerFovOn", () => Cfg.FovOn, v => { Cfg.FovOn = v; Cfg.Version++; }, () => pg.Item == null || Cfg.FovOn);
                Scope(pg, w);
                Int(pg, w, "VmTunerFov", () => Mathf.RoundToInt(Live(pg, K.Fov)), v => SetLive(pg, K.Fov, v), () => Mathf.RoundToInt(Def(pg, K.Fov)));
                Cm(pg, w, "VmTunerHeight", K.Y);
                Cm(pg, w, "VmTunerSide", K.X);
                Cm(pg, w, "VmTunerDepth", K.Z);
                Bool(pg, w, "VmTunerAdsOn", () => Live(pg, K.Ads) > 0f, v => SetLive(pg, K.Ads, v ? pg.LastAds : 0f), () => Def(pg, K.Ads) > 0f);
                // LastAds is the number in the Aiming Weapon FOV row; turning Change FOV When Aiming on uses it.
                Int(pg, w, "VmTunerAds",
                    () => { float a = Live(pg, K.Ads); if (a > 0f) pg.LastAds = Mathf.RoundToInt(a); return pg.LastAds; },
                    v => { pg.LastAds = v; if (Live(pg, K.Ads) > 0f) SetLive(pg, K.Ads, v); },
                    () => Def(pg, K.Ads) > 0f ? Mathf.RoundToInt(Def(pg, K.Ads)) : Cfg.DefAds);
                // Zoom rows are for all weapons too, so Defaults while editing one weapon leaves them alone.
                Bool(pg, w, "VmTunerZoomMode", () => Cfg.ZoomToggle, v => { Cfg.ZoomToggle = v; Cfg.Version++; }, () => pg.Item == null ? false : Cfg.ZoomToggle);
                Int(pg, w, "VmTunerZoomFov", () => Cfg.ZoomFov, v => { Cfg.ZoomFov = Cfg.ClampZoomFov(v); Cfg.Version++; }, () => pg.Item == null ? Cfg.DefZoomFov : Cfg.ZoomFov);
                var zm = Entry(w, "VmTunerZoomMode");
                var zmc = zm != null ? zm.comboGeneric as XUiC_ComboBoxBool : null;
                if (zmc != null) zmc.CustomValueFormatter = v => Localization.Get(v ? "xuiVmTunerZoomToggle" : "xuiVmTunerZoomHold");
                // The Zoom Key row is not an option entry, so Defaults puts the key back through the Zoom Mode row.
                if (zm != null)
                {
                    var reset = zm.ResetDefaults;
                    zm.ResetDefaults = () => { reset(); if (pg.Item == null && Cfg.ZoomKey != Cfg.DefZoomKey) { Cfg.ZoomKey = Cfg.DefZoomKey; Cfg.Version++; } };
                }
                // A key set on the Zoom Key row is a change like any other: Apply keeps it, Discard puts the old one back.
                var bind = w.GetChildByType<XUiC_VmKeyBind>();
                // The window only rechecks unsaved changes when an option row reports a change, so ask it directly.
                if (bind != null) bind.Changed = () => { w.updateUnsavedState(); w.RefreshBindingsSelfAndChildren(); };
                else Log.Warning("[ViewmodelTuner] Zoom Key row not found in menu");
                // For all weapons, like the two switches at the top. Takes effect on the next arrow the game loads.
                Bool(pg, w, "VmTunerArrowFix", () => Cfg.ArrowFix, v => { Cfg.ArrowFix = v; Cfg.Version++; }, () => pg.Item == null ? false : Cfg.ArrowFix);

                var fovOn = Entry(w, "VmTunerFovOn");
                var fc = fovOn != null ? fovOn.comboGeneric as XUiC_ComboBoxBool : null;
                if (fc != null && Applier.FovConflict) fc.CustomValueFormatter = _ => Localization.Get("xuiVmTunerFovOtherMod");

                // A reset on the Weapons tab changes what the Viewmodel rows show, so they must not keep old values.
                var list = w.GetChildByType<XUiC_VmWeapons>();
                if (list != null) list.Changed = pg.RefreshAll;
                else Log.Warning("[ViewmodelTuner] Weapons tab not found in menu");
            }
            catch (Exception e) { Log.Error("[ViewmodelTuner] could not set up the options tab: " + e); }
        }

        static float Live(Page pg, K k) { return Cfg.Get(pg.Item, k); }
        static float Def(Page pg, K k) { return pg.Item == null ? Cfg.Default(k) : Cfg.Get(null, k); }   // a weapon's default is the global value

        static void SetLive(Page pg, K k, float f)
        {
            if (pg.Item == null) Cfg.SetGlobal(k, f);
            else Cfg.SetWeapon(pg.Item, k, f);
        }

        // Runs when the window opens: remember the settings for Discard and pick what to edit.
        static void Begin(Page pg)
        {
            pg.Saved = Snapshot.Take();
            pg.HeldItem = Applier.HeldName();
            // Open on the weapon in hand if it has its own settings, so the menu shows what is in use.
            pg.Item = pg.HeldItem != null && Cfg.Weapons.ContainsKey(pg.HeldItem) ? pg.HeldItem : null;
        }

        static XUiC_OptionEntryCustom Entry(XUiC_OptionsVideo w, string name)
        {
            var c = w.GetChildById("Option" + name) as XUiC_OptionEntryCustom;
            if (c == null) Log.Warning("[ViewmodelTuner] option not found in menu: " + name);
            return c;
        }

        // getLive/setLive talk to the settings being edited (all weapons or one weapon).
        static void Bind<T>(Page pg, XUiC_OptionEntryCustom e, Func<T> getLive, Action<T> setLive, Func<T> getUi, Action<T> setUi, Func<T> getDef, Func<T, T, bool> same)
        {
            Action refresh = () => setUi(getLive());
            pg.Refresh.Add(refresh);
            e.GetSettingValue = () => { Begin(pg); refresh(); };
            // Refresh every row, so none is left showing a discarded value that a later Apply would save again.
            e.DiscardChanges = () => { pg.Saved.Restore(); pg.RefreshAll(); };
            e.IsChangedDelegate = () => !pg.Saved.Matches();
            e.IsDefaultDelegate = () => same(getUi(), getDef());
            e.ResetDefaults = () => setUi(getDef());
            e.ApplyChanges = immediate =>
            {
                T v = getUi();
                if (!same(v, getLive())) setLive(v);
                if (!immediate && !pg.Saved.Matches()) { Cfg.Save(); pg.Saved = Snapshot.Take(); }
            };
        }

        static void Bool(Page pg, XUiC_OptionsVideo w, string name, Func<bool> get, Action<bool> set, Func<bool> def)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxBool; if (c == null) return;
            Bind(pg, e, get, set, () => c.Value, v => c.Value = v, def, (a, b) => a == b);
        }

        static void Int(Page pg, XUiC_OptionsVideo w, string name, Func<int> get, Action<int> set, Func<int> def)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxInt; if (c == null) return;
            Bind(pg, e, get, set, () => (int)c.Value, v => c.Value = v, def, (a, b) => a == b);
        }

        // The menu shows centimetres, the game uses metres.
        static void Cm(Page pg, XUiC_OptionsVideo w, string name, K k)
        {
            var e = Entry(w, name); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxFloat; if (c == null) return;
            Bind(pg, e, () => Live(pg, k), v => SetLive(pg, k, v), () => (float)Math.Round(c.Value / 100.0, 3), v => c.Value = Math.Round(v * 100.0, 1),
                () => Def(pg, k), (a, b) => Math.Abs(a - b) < 0.0004f);
        }

        // Apply To: All Weapons, or only the weapon in hand. Not a setting itself, so it never counts as a change.
        static void Scope(Page pg, XUiC_OptionsVideo w)
        {
            var e = Entry(w, "VmTunerScope"); if (e == null) return;
            var c = e.comboGeneric as XUiC_ComboBoxBool; if (c == null) return;
            c.CustomValueFormatter = v => v && pg.HeldItem != null
                ? string.Format(Localization.Get("xuiVmTunerThisWeapon"), Applier.ItemLabel(pg.HeldItem))
                : Localization.Get("xuiVmTunerAllWeapons");
            // UpdateLabel too, so the name is right even when only the weapon in hand changed.
            e.GetSettingValue = () => { Begin(pg); c.Value = pg.Item != null; c.UpdateLabel(); };
            e.DiscardChanges = () => { };
            e.IsChangedDelegate = () => false;
            e.IsDefaultDelegate = () => true;
            e.ResetDefaults = () => { };
            e.ApplyChanges = immediate =>
            {
                if (c.Value && pg.HeldItem == null) c.Value = false;   // nothing in hand, for example in the main menu
                string want = c.Value ? pg.HeldItem : null;
                if (string.Equals(want, pg.Item, StringComparison.Ordinal)) return;
                pg.Item = want;
                pg.RefreshAll();
            };
        }
    }

    // Video options > Weapons tab: the values for all weapons, then every weapon with its own settings, each with Reset.
    // White values are the weapon's own, grey ones follow All Weapons. Resets wait for Apply like any other change.
    // Found by the XUi as controller="ViewmodelTuner.VmWeapons, ViewmodelTuner".
    [UnityEngine.Scripting.Preserve]
    public class XUiC_VmWeapons : XUiController
    {
        public const int Rows = 40;
        static readonly Color32 Own = new Color32(255, 255, 255, 255), Inherited = new Color32(128, 128, 128, 255);
        static readonly string[] Ids = { "Fov", "Ads", "X", "Y", "Z" };   // label ids per value, same order as K

        sealed class Row
        {
            public XUiController Root, Reset;
            public XUiV_Label Name;
            public readonly XUiV_Label[] Vals = new XUiV_Label[5];
            public string Item;
        }

        readonly List<Row> rows = new List<Row>();
        Row all;
        XUiController empty;
        int shownVersion = -1;

        public Action Changed = () => { };   // set by the Viewmodel tab, so its rows follow a reset made here

        public override void Init()
        {
            base.Init();
            all = MakeRow("VmTunerWAll");
            if (all != null && all.Reset != null) all.Reset.ViewComponent.IsVisible = false;
            for (int i = 0; i < Rows; i++)
            {
                var r = MakeRow("VmTunerW" + i);
                if (r == null) break;
                if (r.Reset != null) r.Reset.OnPress += (_s, _b) => ResetOne(r.Item);
                rows.Add(r);
            }
            empty = GetChildById("VmTunerWEmpty");
            var resetAll = GetChildById("VmTunerWResetAll");
            if (resetAll != null) resetAll.OnPress += (_s, _b) => ResetAll();
        }

        Row MakeRow(string id)
        {
            var root = GetChildById(id);
            if (root == null) return null;
            var r = new Row { Root = root, Reset = root.GetChildById(id + "Reset"), Name = LabelIn(root, id + "Name") };
            for (int i = 0; i < Ids.Length; i++) r.Vals[i] = LabelIn(root, id + Ids[i]);
            return r;
        }

        static XUiV_Label LabelIn(XUiController root, string id)
        {
            var c = root.GetChildById(id);
            return c != null ? c.ViewComponent as XUiV_Label : null;
        }

        public override void OnOpen()
        {
            base.OnOpen();
            Fill();
        }

        public override void Update(float _dt)
        {
            base.Update(_dt);
            if (shownVersion != Cfg.Version) Fill();
        }

        void ResetOne(string item)
        {
            if (item == null || !Cfg.Weapons.ContainsKey(item)) return;
            Cfg.ClearWeapon(item);
            Changed();
        }

        void ResetAll()
        {
            if (Cfg.Weapons.Count == 0) return;
            Cfg.Weapons.Clear();
            Cfg.Version++;
            Changed();
        }

        static string Show(K k, float f)
        {
            if (k == K.Ads) return f > 0f ? Mathf.RoundToInt(f).ToString(CultureInfo.InvariantCulture) : Localization.Get("xuiVmTunerAdsGame");
            if (k == K.Fov) return Mathf.RoundToInt(f).ToString(CultureInfo.InvariantCulture);
            return (f * 100f).ToString("0.0", CultureInfo.InvariantCulture);   // centimetres, like the Viewmodel tab
        }

        void Fill()
        {
            shownVersion = Cfg.Version;
            SetRow(all, null);
            var items = new List<string>(Cfg.Weapons.Keys);
            items.Sort((a, b) => string.Compare(Applier.ItemLabel(a), Applier.ItemLabel(b), StringComparison.CurrentCultureIgnoreCase));
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                bool overflow = i == rows.Count - 1 && items.Count > rows.Count;
                if (overflow)
                {
                    // More weapons than rows: the last row points to the console list instead.
                    r.Item = null;
                    r.Root.ViewComponent.IsVisible = true;
                    if (r.Name != null) r.Name.Text = string.Format(Localization.Get("xuiVmTunerMore"), items.Count - rows.Count + 1);
                    foreach (var l in r.Vals) if (l != null) l.Text = "";
                    if (r.Reset != null) r.Reset.ViewComponent.IsVisible = false;
                }
                else if (i < items.Count) SetRow(r, items[i]);
                else { r.Item = null; r.Root.ViewComponent.IsVisible = false; }
            }
            if (empty != null) empty.ViewComponent.IsVisible = items.Count == 0;
        }

        static void SetRow(Row r, string item)
        {
            if (r == null) return;
            r.Item = item;
            r.Root.ViewComponent.IsVisible = true;
            if (r.Reset != null && item != null) r.Reset.ViewComponent.IsVisible = true;
            if (r.Name != null) r.Name.Text = item == null ? Localization.Get("xuiVmTunerAllWeapons") : Applier.ItemLabel(item);
            foreach (var k in Cfg.Keys)
            {
                var l = r.Vals[(int)k];
                if (l == null) continue;
                l.Text = Show(k, Cfg.Get(item, k));
                l.Color = item == null || Cfg.Own(item, k) ? Own : Inherited;
            }
        }
    }

    // Viewmodel tab > Zoom Key: click the button, then press the key to use (mouse buttons too, except left and right click).
    // Backspace or Delete turns zoom off; Esc or a second click cancels. Found by the XUi as controller="ViewmodelTuner.VmKeyBind, ViewmodelTuner".
    [UnityEngine.Scripting.Preserve]
    public class XUiC_VmKeyBind : XUiController
    {
        static KeyCode[] keys;
        XUiV_Label label;
        bool capturing;
        int startFrame;
        string shown;

        public Action Changed = () => { };   // set by the Viewmodel tab, so Apply lights up

        public override void Init()
        {
            base.Init();
            var button = GetChildById("VmTunerZoomKeyBtn");
            if (button == null) { Log.Warning("[ViewmodelTuner] Zoom Key button not found in menu"); return; }
            var l = button.GetChildById("label");
            label = l != null ? l.ViewComponent as XUiV_Label : null;
            button.OnPress += (_s, _b) => { capturing = !capturing; startFrame = Time.frameCount; };
        }

        public override void OnOpen() { base.OnOpen(); capturing = false; shown = null; }
        public override void OnClose() { base.OnClose(); capturing = false; }

        public override void Update(float _dt)
        {
            base.Update(_dt);
            if (capturing && Time.frameCount > startFrame + 1) Capture();   // skip the click that started it
            string text = capturing ? Localization.Get("xuiVmTunerPressKey") : KeyLabel(Cfg.ZoomKey);
            if (label != null && text != shown) { label.Text = text; shown = text; }
        }

        void Capture()
        {
            if (keys == null)
            {
                var all = new List<KeyCode>();
                foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
                    if (k != KeyCode.None && k != KeyCode.Mouse0 && k != KeyCode.Mouse1) all.Add(k);   // left and right click stay for the menu and aiming
                keys = all.ToArray();
            }
            foreach (var k in keys)
            {
                if (!Input.GetKeyDown(k)) continue;
                capturing = false;
                if (k == KeyCode.Escape) return;
                string before = Cfg.ZoomKey;
                Cfg.SetZoomKey(k == KeyCode.Backspace || k == KeyCode.Delete ? "None" : k.ToString());
                if (Cfg.ZoomKey != before) { Cfg.Version++; Changed(); }
                return;
            }
        }

        // Readable key names: Mouse2 is the middle button, Mouse3 and up are side buttons; LeftAlt becomes Left Alt.
        public static string KeyLabel(string k)
        {
            if (string.IsNullOrEmpty(k) || k == "None") return Localization.Get("xuiVmTunerKeyOff");
            if (k == "Mouse2") return "Middle Mouse";
            int n;
            if (k.StartsWith("Mouse") && int.TryParse(k.Substring(5), out n)) return "Mouse " + (n + 1);
            if (k.StartsWith("Alpha") && k.Length == 6) return k.Substring(5);
            if (k.StartsWith("Keypad")) k = "Num" + k.Substring(6);
            var sb = new StringBuilder();
            for (int i = 0; i < k.Length; i++)
            {
                if (i > 0 && (char.IsUpper(k[i]) || (char.IsDigit(k[i]) && char.IsLower(k[i - 1])))) sb.Append(' ');   // F1 stays F1
                sb.Append(k[i]);
            }
            return sb.ToString();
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
            return "Settings for all weapons:\n" +
                   "vm                   settings\n" +
                   "vm fov 60            hip weapon FOV, higher = further away (vanilla 45)\n" +
                   "vm fov on | off      off leaves the weapon FOV to the game or another mod\n" +
                   "vm y -0.03           height, negative = lower\n" +
                   "vm x 0.01            sideways, positive = right\n" +
                   "vm z 0.02            depth, positive = further\n" +
                   "vm ads 50            aiming FOV, 0 = game default\n" +
                   "vm on | off | reset\n" +
                   "vm arrowfix on | off put a bow's floating arrow back on the bow (game bug fixed in 3.5)\n" +
                   "Zoom:\n" +
                   "vm zoom key Z       zoom key, any Unity key name (Mouse2 = middle mouse), off = no zoom\n" +
                   "vm zoom hold | toggle\n" +
                   "vm zoom fov 25      field of view while zoomed, 10 to 60, lower is closer\n" +
                   "Settings for the weapon in your hands (the rest follows the settings above):\n" +
                   "vm weapon            its settings, * = its own value\n" +
                   "vm weapon fov 55     same names as above: fov, ads, x, y, z\n" +
                   "vm weapon clear      back to the settings for all weapons\n" +
                   "vm weapon clear all  every weapon back to the settings for all weapons\n" +
                   "vm weapon list       all weapons with their own settings\n" +
                   "vm debug             write weapon and arrow details to the log, for bug reports";
        }

        public override void Execute(List<string> _params, CommandSenderInfo _senderInfo)
        {
            var o = SingletonMonoBehaviour<SdtdConsole>.Instance;
            var a = new List<string>();
            foreach (var s in _params) a.Add(s.ToLowerInvariant());
            if (a.Count == 0) { Show(o); return; }
            if (a[0] == "weapon" || a[0] == "w") { Weapon(o, _params, a); return; }
            if (a[0] == "debug") { DebugDump(o); return; }
            if (a[0] == "zoom") { ZoomCmd(o, _params, a); return; }

            K k; float f;
            if (a[0] == "on") Cfg.Enabled = true;
            else if (a[0] == "off") Cfg.Enabled = false;
            else if (a[0] == "reset") Cfg.Reset();
            else if (a.Count >= 2 && a[0] == "fov" && (a[1] == "on" || a[1] == "off")) Cfg.FovOn = a[1] == "on";
            else if (a.Count >= 2 && a[0] == "arrowfix" && (a[1] == "on" || a[1] == "off")) Cfg.ArrowFix = a[1] == "on";
            else if (a.Count >= 2 && Cfg.TryKey(a[0], out k) && Cfg.TryValue(k, a[1], out f)) Cfg.SetGlobal(k, f);
            else { o.Output(getHelp()); return; }
            Cfg.Version++;
            Cfg.Save();
            Show(o);
        }

        static string PathOf(Transform t)
        {
            if (t == null) return "none";
            var s = t.name;
            for (var p = t.parent; p != null; p = p.parent) s = p.name + "/" + s;
            return s;
        }

        static string LayerOf(GameObject g) { return g == null ? "-" : g.layer + " (" + LayerMask.LayerToName(g.layer) + ")"; }

        static bool Under(Transform t, Component parent) { return t != null && parent != null && t.IsChildOf(parent.transform); }

        static string Describe(Renderer r, CameraMatrixOverride cmo)
        {
            var sb = new StringBuilder(r.name);
            sb.Append(": enabled ").Append(r.enabled).Append(", visible ").Append(r.isVisible).Append(", shadows ").Append(r.shadowCastingMode)
              .Append(", layer ").Append(LayerOf(r.gameObject)).Append(", weapon fov applied ").Append(cmo != null && cmo.overriddenRenderers.Contains(r)).Append(", shaders");
            foreach (var m in r.sharedMaterials) sb.Append(' ').Append(m != null && m.shader != null ? m.shader.name : "none");
            return sb.ToString();
        }

        // 'vm debug': where the weapon, its camera and the arrows on the bow are, and how they are drawn. Written to the log.
        static void DebugDump(SdtdConsole o)
        {
            var p = Applier.Player();
            if (p == null) { o.Output("[ViewmodelTuner] in game only"); return; }
            Action<string> say = s => Log.Out("[ViewmodelTuner] debug: " + s);
            var w = Applier.Weapon;
            var cmo = w != null ? w.CameraMatrixOverride : null;
            var cam = cmo != null ? cmo.referenceCamera : null;
            say("version " + Main.Version + ", " + (p.bFirstPersonView ? "first person" : "third person") + ", aiming " + p.AimingGun + ", held " + Applier.HeldName() + ", settings " + Cfg.Describe(null));
            say("fp weapon " + PathOf(w != null ? w.transform : null) + ", layer " + LayerOf(w != null ? w.gameObject : null)
                + ", weapon fov " + (w != null ? w.RenderingFieldOfView : 0f) + ", offset " + (w != null ? w.PositionOffset.ToString("F3") : "-"));
            if (cmo != null)
                say("weapon fov override on " + PathOf(cmo.transform) + ", fov " + cmo.fov + ", " + cmo.overriddenRenderers.Count + " renderers, camera "
                    + (cam != null ? cam.name + " fov " + cam.fieldOfView + " mask " + cam.cullingMask.ToString("X8") : "none"));
            var d = p.inventory != null ? p.inventory.holdingItemData : null;
            var model = d != null ? d.model : null;
            say("item model " + PathOf(model) + ", layer " + LayerOf(model != null ? model.gameObject : null)
                + ", under fp weapon " + Under(model, w) + ", under fov override " + Under(model, cmo));
            if (model != null)
            {
                int n = 0;
                foreach (var r in model.GetComponentsInChildren<Renderer>(true)) { if (n++ >= 4) break; say("  item renderer " + Describe(r, cmo)); }
            }
            var hand = p.emodel != null ? p.emodel.GetRightHandTransform() : null;
            say("right hand " + PathOf(hand) + ", under fp weapon " + Under(hand, w));
            // Every bow joint on the player (third person) and under the camera (first person), to see where the arrow belongs.
            var seen = new HashSet<Transform>();
            foreach (var root in new[] { p.transform, cam != null ? cam.transform : null, w != null ? w.transform : null })
            {
                if (root == null) continue;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name != "ProjectileJoint" || !seen.Add(t)) continue;
                    say("joint " + PathOf(t) + ", layer " + LayerOf(t.gameObject) + ", active " + t.gameObject.activeInHierarchy
                        + ", under fp weapon " + Under(t, w) + ", under fov override " + Under(t, cmo)
                        + ", camera-local " + (cam != null ? cam.transform.InverseTransformPoint(t.position).ToString("F3") : "-"));
                }
            }
            Func<Vector3, string> local = v => cam != null ? cam.transform.InverseTransformPoint(v).ToString("F3") : "-";

            // Arrows made for a launcher, inactive ones too. Shot arrows lying in the world are skipped.
            int arrows = 0;
            foreach (var pm in UnityEngine.Object.FindObjectsOfType<ProjectileMoveScript>(true))
            {
                var t = pm.transform;
                if (t.parent == null || t.parent.name == "WorldProjectileContainer") continue;
                arrows++;
                say("arrow " + PathOf(t) + ", layer " + LayerOf(t.gameObject) + ", active " + t.gameObject.activeInHierarchy + ", script enabled " + pm.enabled
                    + ", under fp weapon " + Under(t, w) + ", under fov override " + Under(t, cmo) + ", under item model " + (model != null && t.IsChildOf(model))
                    + ", layer drawn by camera " + (cam != null && (cam.cullingMask & (1 << t.gameObject.layer)) != 0) + ", camera-local " + local(t.position));
                foreach (var r in t.GetComponentsInChildren<Renderer>(true)) say("  arrow renderer " + Describe(r, cmo));
            }
            if (arrows == 0) say("no launcher arrow found");

            // Everything drawn under the camera, so a mesh that moves with the view shows up whatever it is called.
            var listed = new HashSet<Renderer>();
            if (cam != null)
            {
                foreach (var r in cam.GetComponentsInChildren<Renderer>(true))
                {
                    listed.Add(r);
                    say("camera renderer " + PathOf(r.transform) + ", mesh " + MeshName(r) + ", active " + r.gameObject.activeInHierarchy + ", "
                        + Describe(r, cmo) + ", camera-local " + local(r.bounds.center));
                }
            }
            // Anything else named like an arrow, for example on the third-person body or loose under the player.
            int odd = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>(true))
            {
                if (listed.Contains(r)) continue;
                var parent = r.transform.parent;
                if (parent != null && parent.parent != null && parent.parent.name == "WorldProjectileContainer") continue;
                if (parent != null && parent.name == "WorldProjectileContainer") continue;
                string names = r.name + " " + (parent != null ? parent.name : "") + " " + MeshName(r);
                if (names.IndexOf("arrow", StringComparison.OrdinalIgnoreCase) < 0 && names.IndexOf("projectile", StringComparison.OrdinalIgnoreCase) < 0
                    && names.IndexOf("ammo", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (++odd > 40) { say("more arrow-like renderers not listed"); break; }
                say("arrow-like renderer " + PathOf(r.transform) + ", mesh " + MeshName(r) + ", active " + r.gameObject.activeInHierarchy + ", "
                    + Describe(r, cmo) + ", camera-local " + local(r.bounds.center));
            }
            o.Output("[ViewmodelTuner] debug info written to the log (" + arrows + " launcher arrow(s), " + listed.Count + " camera renderer(s), " + odd + " arrow-like)");
        }

        static string MeshName(Renderer r)
        {
            Mesh m = null;
            var sk = r as SkinnedMeshRenderer;
            if (sk != null) m = sk.sharedMesh;
            else { var mf = r.GetComponent<MeshFilter>(); if (mf != null) m = mf.sharedMesh; }
            return m != null ? m.name : "-";
        }

        void ZoomCmd(SdtdConsole o, List<string> raw, List<string> a)
        {
            float f;
            if (a.Count == 1) { }
            else if (a[1] == "hold" || a[1] == "toggle") Cfg.ZoomToggle = a[1] == "toggle";
            else if (a[1] == "off") Cfg.SetZoomKey("None");
            else if (a.Count >= 3 && a[1] == "key")
            {
                if (!Cfg.SetZoomKey(raw[2])) { o.Output("[ViewmodelTuner] unknown key '" + raw[2] + "': use a Unity key name such as Z, F, LeftAlt, Mouse2"); return; }
            }
            else if (a.Count >= 3 && a[1] == "fov" && float.TryParse(a[2].Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) Cfg.ZoomFov = Cfg.ClampZoomFov(f);
            else { o.Output(getHelp()); return; }
            if (a.Count > 1) { Cfg.Version++; Cfg.Save(); }
            o.Output("[ViewmodelTuner] " + (Cfg.ZoomKeyCode == KeyCode.None ? "zoom off"
                : "zoom key " + Cfg.ZoomKey + ", " + (Cfg.ZoomToggle ? "toggle" : "hold") + ", fov " + Cfg.ZoomFov));
        }

        static void Show(SdtdConsole o)
        {
            o.Output("[ViewmodelTuner] all weapons: " + Cfg.Describe(null));
            var item = Applier.HeldName();
            if (item != null && Cfg.Weapons.ContainsKey(item)) o.Output("[ViewmodelTuner] in hand: " + Cfg.Describe(item));
        }

        void Weapon(SdtdConsole o, List<string> raw, List<string> a)
        {
            if (a.Count >= 2 && a[1] == "list")
            {
                if (Cfg.Weapons.Count == 0) { o.Output("[ViewmodelTuner] no weapon has its own settings"); return; }
                var items = new List<string>(Cfg.Weapons.Keys);
                items.Sort(StringComparer.Ordinal);
                foreach (var it in items) o.Output("[ViewmodelTuner] " + Cfg.Describe(it));
                return;
            }
            if (a.Count >= 3 && a[1] == "clear" && a[2] == "all")
            {
                int n = Cfg.Weapons.Count;
                Cfg.Weapons.Clear();
                Cfg.Version++;
                Cfg.Save();
                o.Output("[ViewmodelTuner] cleared " + n + " weapon(s); all weapons use the same settings again");
                return;
            }
            // 'vm weapon clear <item>' also works for a weapon that is not in hand, for example one from the list.
            if (a.Count >= 3 && a[1] == "clear")
            {
                string name = raw[2];
                if (!Cfg.Weapons.ContainsKey(name)) { o.Output("[ViewmodelTuner] no own settings for " + name + " (names are case-sensitive, see 'vm weapon list')"); return; }
                Cfg.ClearWeapon(name);
                Cfg.Save();
                o.Output("[ViewmodelTuner] " + name + " uses the settings for all weapons again");
                return;
            }

            var item = Applier.HeldName();
            if (item == null) { o.Output("[ViewmodelTuner] hold a weapon in game first"); return; }
            K k; float f;
            if (a.Count == 1) { o.Output("[ViewmodelTuner] " + Cfg.Describe(item)); return; }
            if (a[1] == "clear") Cfg.ClearWeapon(item);
            else if (a.Count >= 3 && Cfg.TryKey(a[1], out k) && Cfg.TryValue(k, a[2], out f)) Cfg.SetWeapon(item, k, f);
            else { o.Output(getHelp()); return; }
            Cfg.Save();
            o.Output("[ViewmodelTuner] " + Cfg.Describe(item));
        }
    }
}
