using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace QuieterPumpAJump
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "quieterpumpajump";
        public const string PluginName = "QuieterPumpAJump";
        public const string PluginVersion = "1.1.0";

        internal static ManualLogSource Log;

        private ConfigEntry<float> _volume;

        private void Awake()
        {
            Log = Logger;

            _volume = Config.Bind("General", "Volume", 0.3f,
                new ConfigDescription(
                    "Volume of the PumpAJump charge sound, as a multiple of its normal volume. 0 = silent, 1 = unchanged, above 1 = louder (up to " + SoundVolume.MaxMultiplier + "x).",
                    new AcceptableValueRange<float>(0f, SoundVolume.MaxMultiplier)));

            SoundVolume.SetMultiplier(_volume.Value);
            _volume.SettingChanged += (_, __) => SoundVolume.SetMultiplier(_volume.Value);

            PatchAudioSource(new Harmony(PluginGuid));

            var go = new GameObject("QuieterPumpAJump_Runner");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            go.AddComponent<SoundVolumeRunner>();

            Log.LogInfo($"{PluginName} {PluginVersion} loaded. Charge sound at {_volume.Value:0.##}x");
        }

        private static void PatchAudioSource(Harmony harmony)
        {
            var playPrefix = new HarmonyMethod(typeof(AudioSourcePatches), nameof(AudioSourcePatches.PlayPrefix));
            var oneShotPrefix = new HarmonyMethod(typeof(AudioSourcePatches), nameof(AudioSourcePatches.PlayOneShotPrefix));

            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "Play", Type.EmptyTypes), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "Play", new[] { typeof(ulong) }), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "PlayDelayed", new[] { typeof(float) }), playPrefix);
            TryPatch(harmony, AccessTools.Method(typeof(AudioSource), "PlayScheduled", new[] { typeof(double) }), playPrefix);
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
        public static void PlayPrefix(AudioSource __instance)
        {
            SoundVolume.Track(__instance);
        }

        public static void PlayOneShotPrefix(AudioSource __instance, AudioClip __0, ref float __1)
        {
            if (!SoundVolume.IsTarget(__0)) return;
            if (SoundVolume.IsTracked(__instance)) return;
            __1 *= SoundVolume.Multiplier;
        }
    }

    internal static class SoundVolume
    {
        private const string TargetClip = "item_trinket_jump_charge";

        private sealed class Tracked
        {
            public float BaseVolume;
            public float Applied;
            public SoundBoost Boost;
        }

        internal const float MaxMultiplier = 5f;

        private static readonly Dictionary<AudioSource, Tracked> TrackedSources = new Dictionary<AudioSource, Tracked>();
        private static readonly List<AudioSource> ToRemove = new List<AudioSource>();

        internal static float Multiplier = 0.3f;

        // AudioSource.volume is clamped to [0, 1] by Unity, so the part of the
        // multiplier above 1 is applied as gain by a SoundBoost audio filter.
        private static float VolumeFactor => Mathf.Min(Multiplier, 1f);
        private static float Gain => Mathf.Max(Multiplier, 1f);

        internal static bool IsTarget(AudioClip clip)
        {
            return clip != null && string.Equals(clip.name, TargetClip, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsTracked(AudioSource src)
        {
            return src != null && TrackedSources.ContainsKey(src);
        }

        internal static void SetMultiplier(float value)
        {
            Multiplier = Mathf.Clamp(value, 0f, MaxMultiplier);
            foreach (var kv in TrackedSources)
            {
                var src = kv.Key;
                var t = kv.Value;
                if (src == null) continue;
                if (Mathf.Approximately(src.volume, t.Applied))
                {
                    t.Applied = t.BaseVolume * VolumeFactor;
                    src.volume = t.Applied;
                }
                SetGain(src, t);
            }
        }

        internal static void Track(AudioSource src)
        {
            if (src == null) return;

            if (!IsTarget(src.clip))
            {

                if (TrackedSources.TryGetValue(src, out var old))
                {
                    Untrack(src, old);
                    TrackedSources.Remove(src);
                }
                return;
            }

            if (TrackedSources.TryGetValue(src, out var t))
            {
                Reapply(src, t);
                return;
            }

            t = new Tracked { BaseVolume = src.volume };
            t.Applied = t.BaseVolume * VolumeFactor;
            src.volume = t.Applied;
            TrackedSources[src] = t;
            SetGain(src, t);
        }

        private static void Reapply(AudioSource src, Tracked t)
        {
            SetGain(src, t);
            if (Mathf.Approximately(src.volume, t.Applied)) return;
            t.BaseVolume = src.volume;
            t.Applied = t.BaseVolume * VolumeFactor;
            src.volume = t.Applied;
        }

        private static void SetGain(AudioSource src, Tracked t)
        {
            var gain = Gain;
            if (t.Boost == null)
            {
                if (gain <= 1f) return;
                t.Boost = src.GetComponent<SoundBoost>();
                if (t.Boost == null) t.Boost = src.gameObject.AddComponent<SoundBoost>();
            }
            t.Boost.Gain = gain;
        }

        private static void Untrack(AudioSource src, Tracked t)
        {
            if (Mathf.Approximately(src.volume, t.Applied)) src.volume = t.BaseVolume;
            if (t.Boost != null) t.Boost.Gain = 1f;
        }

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
                    Untrack(src, t);
                    ToRemove.Add(src);
                    continue;
                }
                Reapply(src, t);
            }
            foreach (var src in ToRemove) TrackedSources.Remove(src);
        }
    }

    // Amplifies the audio of the AudioSource on the same GameObject.
    // Runs on the audio thread; Gain is written from the main thread.
    internal sealed class SoundBoost : MonoBehaviour
    {
        public volatile float Gain = 1f;

        private void OnAudioFilterRead(float[] data, int channels)
        {
            var g = Gain;
            if (g == 1f) return;
            for (int i = 0; i < data.Length; i++) data[i] *= g;
        }
    }

    internal sealed class SoundVolumeRunner : MonoBehaviour
    {
        private void LateUpdate()
        {
            SoundVolume.LateUpdate();
        }
    }
}
