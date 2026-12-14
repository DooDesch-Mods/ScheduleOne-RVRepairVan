using HarmonyLib;
using Il2CppScheduleOne.Map;
using Il2CppScheduleOne.Vehicles;
using Il2CppScheduleOne.Vehicles.AI;
using RVRepairVan.Base;

namespace RVRepairVan.Patches
{
    /// <summary>
    /// Names whatever the game uses to put the RV's chassis somewhere else while it drives: the water warp, the pause
    /// menu's stuck button, Marco's recovery, the out-of-bounds rule and the AI stuck rule. Each call on the chassis is
    /// logged with its position, and the next "RV jumped" line of the cargo watch names it, so a report of an RV that
    /// "warped" says who moved it or that nothing in the game did.
    /// </summary>
    internal static class RvWarpProbe
    {
        private const float RecentSeconds = 3f;
        private static string _last;
        private static float _lastAt = float.NegativeInfinity;

        internal static bool IsRv(LandVehicle v) => v != null && RvMobile.ChassisPtr != IntPtr.Zero && v.Pointer == RvMobile.ChassisPtr;

        internal static void Report(string what, LandVehicle v, string detail = "")
        {
            try
            {
                if (!IsRv(v)) return;
                _last = what;
                _lastAt = Time.unscaledTime;
                Core.Log.Warning("[Warp] " + what + " moves the RV chassis from " + v.transform.position.ToString("F1") + " at "
                    + v.Speed_Kmh.ToString("0") + " km/h" + (detail.Length > 0 ? ", " + detail : "") + ".");
            }
            catch (Exception e) { Core.Log.Error("[Warp] naming the relocation of the RV failed: " + e.Message); }
        }

        /// <summary>The relocation the game ran on the RV in the last seconds, for the line that reports a jump.</summary>
        internal static string Recent() =>
            Time.unscaledTime - _lastAt <= RecentSeconds ? " after " + _last : " with no relocation call of the game on the chassis";
    }

    [HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.TeleportToNavMesh))]
    internal static class WarpTeleportToNavMesh
    {
        private static void Prefix(LandVehicle __instance) => RvWarpProbe.Report("TeleportToNavMesh (stuck button or water warp)", __instance);
    }

    [HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.RecoverVehicle))]
    internal static class WarpRecoverVehicle
    {
        private static void Prefix(LandVehicle __instance) => RvWarpProbe.Report("RecoverVehicle", __instance);
    }

    [HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.SetTransform))]
    internal static class WarpSetTransform
    {
        private static void Prefix(LandVehicle __instance, UnityEngine.Vector3 pos) => RvWarpProbe.Report("SetTransform (out-of-bounds rule or a mod)", __instance, "to " + pos.ToString("F1"));
    }

    [HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.AlignTo))]
    internal static class WarpAlignTo
    {
        private static void Prefix(LandVehicle __instance) => RvWarpProbe.Report("AlignTo", __instance);
    }

    [HarmonyPatch(typeof(VehicleTeleporter), nameof(VehicleTeleporter.MoveToGraph))]
    internal static class WarpMoveToGraph
    {
        private static void Prefix(VehicleTeleporter __instance) => RvWarpProbe.Report("MoveToGraph (AI stuck rule)", __instance.GetComponent<LandVehicle>());
    }

    [HarmonyPatch(typeof(VehicleTeleporter), nameof(VehicleTeleporter.MoveToRoadNetwork))]
    internal static class WarpMoveToRoadNetwork
    {
        private static void Prefix(VehicleTeleporter __instance) => RvWarpProbe.Report("MoveToRoadNetwork (AI stuck rule)", __instance.GetComponent<LandVehicle>());
    }

    [HarmonyPatch(typeof(WaterCollider), "OnTriggerEnter")]
    internal static class WarpWater
    {
        private static void Prefix(WaterCollider __instance, UnityEngine.Collider other)
        {
            if (other == null) return;
            LandVehicle v = other.GetComponentInParent<LandVehicle>();
            if (v == null) return;
            RvWarpProbe.Report("water volume '" + __instance.name + "' (" + __instance.transform.root.name + ") entered by '" + other.name + "'", v);
        }
    }
}
