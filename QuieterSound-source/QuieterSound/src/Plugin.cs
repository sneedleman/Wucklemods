using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace QuieterSound
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "jimspilker.whiteknuckle.quietersound";
        public const string PluginName = "QuieterSound";
        public const string PluginVersion = "1.0.0";

        internal static ManualLogSource Log;

        private ConfigEntry<string> _targetClips;
        private ConfigEntry<float> _volume;
        private ConfigEntry<bool> _logClips;

        private void Awake()
        {
            Log = Logger;

            _targetClips = Config.Bind("General", "SoundName", "",
                "Name of the sound clip to turn down (case-insensitive). " +
                "Several names can be separated by commas. " +
                "Turn on LogSoundNames to find the name of a sound.");

            _volume = Config.Bind("General", "Volume", 0.3f,
                new ConfigDescription(
                    "Volume of that sound, as a fraction of its normal volume. 0 = silent, 1 = unchanged.",
                    new AcceptableValueRange<float>(0f, 1f)));

            _logClips = Config.Bind("Debug", "LogSoundNames", false,
                "Writes the name of each sound to the BepInEx log/console as it plays. " +
                "Use it once to find the sound's name, then turn it off.");

            SoundVolume.SetTargets(_targetClips.Value);
            SoundVolume.SetMultiplier(_volume.Value);
            SoundVolume.LogClips = _logClips.Value;
            _targetClips.SettingChanged += (_, __) => SoundVolume.SetTargets(_targetClips.Value);
            _volume.SettingChanged += (_, __) => SoundVolume.SetMultiplier(_volume.Value);
            _logClips.SettingChanged += (_, __) => SoundVolume.LogClips = _logClips.Value;

            PatchAudioSource(new Harmony(PluginGuid));

            // Own runner object, so the per-frame work survives scene loads in every case.
            var go = new GameObject("QuieterSound_Runner");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<SoundVolumeRunner>();

            Log.LogInfo($"{PluginName} {PluginVersion} loaded. Target: \"{_targetClips.Value}\" at {_volume.Value:0.##}x");
        }

        private static void PatchAudioSource(Harmony harmony)
        {
            var playPrefix = new HarmonyMethod(typeof(AudioSourcePatches), nameof(AudioSourcePatches.PlayPrefix));
            var oneShotPrefix = new HarmonyMethod(typeof(AudioSourcePatches), nameof(AudioSourcePatches.PlayOneShotPrefix));

            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "Play", Type.EmptyTypes), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "Play", new[] { typeof(ulong) }), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "PlayDelayed", new[] { typeof(float) }), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "PlayScheduled", new[] { typeof(double) }), playPrefix);
            // PlayOneShot(clip) forwards to PlayOneShot(clip, volumeScale), so only the latter is patched.
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "PlayOneShot", new[] { typeof(AudioClip), typeof(float) }), oneShotPrefix);
        }

        private static void TryPatch(Harmony harmony, System.Reflection.MethodInfo target, HarmonyMethod prefix)
        {
            if (target == null) return;
            try { harmony.Patch(target, prefix: prefix); }
            catch (Exception e) { Log.LogWarning($"Could not patch {target}: {e.Message}"); }
        }
    }

    internal static class AudioSourcePatches
    {
        // Play(), Play(ulong), PlayDelayed, PlayScheduled: the source plays its own .clip at .volume.
        public static void PlayPrefix(AudioSource __instance)
        {
            if (__instance == null) return;
            if (SoundVolume.LogClips) SoundVolume.LogClip(__instance.clip, __instance, "Play");
            SoundVolume.Track(__instance);
        }

        // PlayOneShot(clip, volumeScale): scale the one-shot without touching the source's own volume.
        public static void PlayOneShotPrefix(AudioSource __instance, AudioClip __0, ref float __1)
        {
            if (SoundVolume.LogClips) SoundVolume.LogClip(__0, __instance, "PlayOneShot");
            if (!SoundVolume.IsTarget(__0)) return;
            // The source's own volume is already turned down for this clip: don't do it twice.
            if (SoundVolume.IsTracked(__instance)) return;
            __1 *= SoundVolume.Multiplier;
        }
    }

    internal static class SoundVolume
    {
        private sealed class Tracked
        {
            public float BaseVolume; // the volume the game wanted
            public float Applied;    // the volume we set
        }

        private static readonly HashSet<string> Targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<AudioSource, Tracked> TrackedSources = new Dictionary<AudioSource, Tracked>();
        private static readonly List<AudioSource> ToRemove = new List<AudioSource>();
        private static readonly Dictionary<string, float> LastLogged = new Dictionary<string, float>();

        internal static float Multiplier = 0.3f;
        internal static bool LogClips;

        internal static bool HasTargets => Targets.Count > 0;

        internal static void SetTargets(string csv)
        {
            RestoreAll();
            Targets.Clear();
            if (string.IsNullOrEmpty(csv)) return;
            foreach (var part in csv.Split(','))
            {
                var name = part.Trim();
                if (name.Length > 0) Targets.Add(name);
            }
        }

        internal static void SetMultiplier(float value)
        {
            Multiplier = Mathf.Clamp01(value);
            foreach (var kv in TrackedSources)
            {
                var src = kv.Key;
                var t = kv.Value;
                if (src == null) continue;
                if (Mathf.Approximately(src.volume, t.Applied))
                {
                    t.Applied = t.BaseVolume * Multiplier;
                    src.volume = t.Applied;
                }
            }
        }

        internal static bool IsTarget(AudioClip clip)
        {
            return clip != null && Targets.Count > 0 && Targets.Contains(clip.name);
        }

        internal static bool IsTracked(AudioSource src)
        {
            return src != null && TrackedSources.ContainsKey(src);
        }

        // Turns the source down if it holds the target clip. Safe to call repeatedly: never compounds.
        internal static void Track(AudioSource src)
        {
            if (src == null || !IsTarget(src.clip)) return;

            if (TrackedSources.TryGetValue(src, out var t))
            {
                Reapply(src, t);
                return;
            }

            t = new Tracked { BaseVolume = src.volume };
            t.Applied = t.BaseVolume * Multiplier;
            src.volume = t.Applied;
            TrackedSources[src] = t;
        }

        // If the game changed the volume since we last set it, take that as its new intended volume.
        private static void Reapply(AudioSource src, Tracked t)
        {
            if (Mathf.Approximately(src.volume, t.Applied)) return;
            t.BaseVolume = src.volume;
            t.Applied = t.BaseVolume * Multiplier;
            src.volume = t.Applied;
        }

        // Runs every frame after the game's own scripts.
        internal static void LateUpdate()
        {
            if (TrackedSources.Count == 0) return;

            ToRemove.Clear();
            foreach (var kv in TrackedSources)
            {
                var src = kv.Key;
                var t = kv.Value;
                if (src == null)
                {
                    ToRemove.Add(src);
                    continue;
                }
                if (!IsTarget(src.clip))
                {
                    // The game reused this source for a different sound: hand back its normal volume.
                    if (Mathf.Approximately(src.volume, t.Applied)) src.volume = t.BaseVolume;
                    ToRemove.Add(src);
                    continue;
                }
                Reapply(src, t);
            }
            foreach (var src in ToRemove) TrackedSources.Remove(src);
        }

        // Catches sources that start by themselves (Play On Awake) and never call Play() from code.
        internal static void Scan()
        {
            if (!HasTargets && !LogClips) return;

            foreach (var src in UnityEngine.Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (src.clip == null) continue;
                if (LogClips && src.isPlaying && !LastLogged.ContainsKey(src.clip.name))
                    LogClip(src.clip, src, "already playing");
                Track(src);
            }
        }

        private static void RestoreAll()
        {
            foreach (var kv in TrackedSources)
            {
                var src = kv.Key;
                if (src != null && Mathf.Approximately(src.volume, kv.Value.Applied))
                    src.volume = kv.Value.BaseVolume;
            }
            TrackedSources.Clear();
        }

        internal static void LogClip(AudioClip clip, AudioSource src, string how)
        {
            if (clip == null) return;
            float now = Time.realtimeSinceStartup;
            // Throttle repeats of the same sound so the log stays readable.
            if (LastLogged.TryGetValue(clip.name, out var last) && now - last < 2f) return;
            LastLogged[clip.name] = now;

            string where = src != null ? src.gameObject.name : "?";
            string mark = IsTarget(clip) ? "  <-- turned down" : "";
            Plugin.Log.LogInfo($"[sound] \"{clip.name}\"  ({how} on \"{where}\"){mark}");
        }
    }

    internal sealed class SoundVolumeRunner : MonoBehaviour
    {
        private float _scanTimer;

        private void LateUpdate()
        {
            SoundVolume.LateUpdate();

            _scanTimer -= Time.unscaledDeltaTime;
            if (_scanTimer <= 0f)
            {
                _scanTimer = 0.5f;
                SoundVolume.Scan();
            }
        }
    }
}
