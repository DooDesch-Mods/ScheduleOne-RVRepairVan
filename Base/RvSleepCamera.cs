using System;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.GameTime;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Vehicles;

namespace RVRepairVan.Base
{
    /// <summary>
    /// The night can start while someone sits at the RV's wheel: a player who pressed Sleep earlier stays ready after
    /// closing the menu, and the night begins once the co-op partner goes to bed. When the night ends the game calls
    /// <c>PlayerCamera.StopTransformOverride</c>, which hands the camera back to the player body. A seated body stays
    /// where the player got in, so the view stuck at that spot until the driver got out and back in. The vehicle camera
    /// only takes the camera when a player enters, so it is set up again here as on entry.
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.StopTransformOverride))]
    internal static class RvSleepCameraPatch
    {
        private static void Postfix()
        {
            try
            {
                LandVehicle chassis = RvMobile.Chassis;
                if (chassis == null || !chassis.LocalPlayerIsInVehicle) return;
                var sleep = NetworkSingleton<SleepController>.Instance;
                if (sleep == null || !sleep.IsSleepInProgress) return;
                VehicleCamera vc = chassis.GetComponentInChildren<VehicleCamera>(true);
                if (vc == null) { Core.Log.Warning("[Mobile] the night ended at the RV's wheel, but the chassis has no vehicle camera - the view stays with the body until the driver gets out."); return; }
                vc.PlayerEnteredVehicle(chassis);
                if (PlayerSingleton<PlayerMovement>.InstanceExists && PlayerSingleton<PlayerMovement>.Instance.Controller != null)
                    PlayerSingleton<PlayerMovement>.Instance.Controller.enabled = false;
                Core.Log.Msg("[Mobile] the night ended at the RV's wheel - the vehicle camera is back.");
            }
            catch (Exception e)
            {
                Core.Log.Error("[Mobile] restoring the RV's camera after the night failed - getting out and back in fixes the view: " + e);
            }
        }
    }
}
