using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace AccessibleAutoAwakening
{
    // Keeps the Autotomous Awakening eye visible around the crosshair for as long
    // as the player has the perk. Visual only: the perk's behaviour and cooldown
    // are not touched.
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "jimspilker.whiteknuckle.accessibleautoawakening";
        public const string PluginName = "AccessibleAutoAwakening";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log;

        private void Awake()
        {
            Log = Logger;
            var harmony = new Harmony(PluginGuid);

            // TODO: patch target. Fill in once the HUD class that shows/hides the eye is
            // known from the decompiled Assembly-CSharp, e.g.:
            // TryPatch(harmony, AccessTools.Method("SomeHudClass:Update"),
            //     postfix: new HarmonyMethod(typeof(EyePatches), nameof(EyePatches.UpdatePostfix)));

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
}
