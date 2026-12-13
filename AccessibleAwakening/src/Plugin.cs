using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using DG.Tweening;
using HarmonyLib;
using UnityEngine;

namespace AccessibleAwakening
{
    // Keeps the Partial Awakening eye visible around the crosshair for as long as
    // the player has the perk. 
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "jimspilker.whiteknuckle.accessibleawakening";
        public const string PluginName = "AccessibleAwakening";
        public const string PluginVersion = "0.1.1";

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            var harmony = new Harmony(PluginGuid);

            TryPatch(harmony, AccessTools.Method("PerkModule_HoldDrop_Teleport:Update"),
                postfix: new HarmonyMethod(typeof(EyePatches), nameof(EyePatches.UpdatePostfix)));

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
        }

        // Logs a warning instead of throwing, so a game update that renames the
        // target disables this mod instead of breaking the game.
        internal static void TryPatch(Harmony harmony, MethodBase target,
            HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (target == null)
            {
                Log.LogWarning("Patch target not found; the eye will behave normally. The game may have updated.");
                return;
            }
            try { harmony.Patch(target, prefix: prefix, postfix: postfix); }
            catch (Exception e) { Log.LogWarning($"Could not patch {target}: {e.Message}"); }
        }
    }

    internal static class EyePatches
    {
        // Runs after the module's Update, which (through base.Update) also runs
        // HoldDrop/ReleaseDrop, so this is the last word on the eye each frame.
        //
        // During cooldown the game's own animation is left alone. Once the cooldown
        // is over, the game would fade the eye out (DeactivateCrosshair) and squash
        // it while aiming (ActivateCrosshair); instead it is held in its fully open
        // "ready" state, the same look as the last frame of the cooldown.
        public static void UpdatePostfix(
            PerkModule_HoldDrop_Teleport __instance,
            float ___currentRecoveryTime,
            UI_CrosshairController.Crosshair ___activeCrosshair)
        {
            if (!__instance.useCustomCrosshair || ___currentRecoveryTime > 0f) return;

            var image = ___activeCrosshair.crosshairImage;
            if (image == null) return;

            // Stop the fade-to-clear / fade-in colour tweens and show it fully.
            DOTween.Kill(image);
            image.color = __instance.crosshair.color;

            var sprites = __instance.crosshairSprites;
            if (sprites != null && sprites.Length > 0) image.sprite = sprites[sprites.Length - 1];

            // Let the game's "ready" punch animation play out, then hold full size.
            var t = image.transform;
            if (!DOTween.IsTweening(t))
            {
                var size = __instance.crosshair.size;
                t.localScale = new Vector3(size, size, size);
            }
        }
    }
}
