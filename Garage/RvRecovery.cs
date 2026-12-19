using System;
using DooDesch.Localization;
using Il2CppScheduleOne.DevUtilities;
using Il2CppScheduleOne.NPCs.CharacterClasses;
using Il2CppScheduleOne.PlayerScripts;
using Il2CppScheduleOne.Vehicles;
using MarcosBodyshop.Api;
using RVRepairVan.Base;
using RVRepairVan.Net;
using UnityEngine;

namespace RVRepairVan.Garage
{
    /// <summary>
    /// Marco's "My vehicle is stuck". The game parks the last driven vehicle rear to kerb at a point in front of his
    /// shop, sized by the vehicle's own box. The RV rides on a Veeper chassis, so that box is a Veeper's and the 12 m RV
    /// lands wedged between the shop sign, the hall and the phone booth. The RV goes to Marco's yard instead, the bay
    /// that was measured for it; with the yard taken or not there, it goes home.
    /// </summary>
    internal static class RvRecovery
    {
        /// <summary>True when the RV was handled and the game's recovery must not run.</summary>
        internal static bool Recover(LandVehicle v)
        {
            BodyshopBay yard = Yard();
            if (yard == null) return SendHome("Marco's yard bay is not registered");
            LandVehicle other = OtherIn(yard, v);
            if (other != null) return SendHome("Marco's yard holds " + other.VehicleName);
            Transform spot;
            try { spot = yard.ParkAt != null ? yard.ParkAt(v) : null; }
            catch (Exception e) { Core.Log.Error("[Garage] measuring the RV's spot in Marco's yard failed: " + e.Message); spot = null; }
            if (spot == null) return SendHome("Marco's yard has no parking spot");
            v.AlignTo(spot, EParkingAlignment.RearToKerb, true);
            Core.Log.Msg("[Garage] Marco recovered the RV into his yard at " + v.transform.position.ToString("F1") + ".");
            return true;
        }

        /// <summary>The "My RV is stuck" choice is listed once the RV is repaired.</summary>
        internal static bool ChoiceShown()
        {
            if (!RVRepairVan.Config.RVRepairVanPreferences.Enabled) return false;
            return RVRepairVan.Persistence.RepairStateStore.GetRepaired();
        }

        /// <summary>Why "My RV is stuck" is greyed out, or null when Marco can recover the RV now.</summary>
        internal static string ChoiceBlocked()
        {
            LandVehicle rv = RvMobile.Chassis;
            if (rv == null) return L10n.T("The RV is at home");
            if (RvGarage.InGarage()) return L10n.T("Already in the shop");
            if (rv.IsOccupied) return L10n.T("Someone is in the RV");
            return null;
        }

        internal static bool ChoiceVisible() => ChoiceShown() && ChoiceBlocked() == null;

        internal static void OnChoiceChosen()
        {
            try
            {
                string blocked = ChoiceBlocked();
                if (blocked != null) { Core.Log.Msg("[Garage] \"My RV is stuck\" chosen but refused: " + blocked + "."); return; }
                LandVehicle rv = RvMobile.Chassis;
                Core.Log.Msg("[Garage] \"My RV is stuck\" chosen at Marco's.");
                Recover(rv);
            }
            catch (Exception e) { Core.Log.Error("[Garage] Marco's recovery of the RV by choice failed: " + e); }
        }

        private static BodyshopBay Yard()
        {
            var garage = BodyshopApi.Garage(BodyshopApi.MarcoGarage);
            if (garage?.Bays == null) return null;
            foreach (var bay in garage.Bays) if (bay.Id == "yard") return bay;
            return null;
        }

        /// <summary>A vehicle other than the RV standing in the bay's box.</summary>
        private static LandVehicle OtherIn(BodyshopBay bay, LandVehicle rv)
        {
            var vm = NetworkSingleton<VehicleManager>.Instance;
            if (vm == null || vm.AllVehicles == null) { Core.Log.Warning("[Garage] no vehicle list - Marco's yard counts as free."); return null; }
            var inv = Quaternion.Inverse(Quaternion.Euler(0f, bay.Yaw, 0f));
            Vector3 half = bay.Size * 0.5f;
            foreach (var v in vm.AllVehicles)
            {
                if (v == null || v.Pointer == rv.Pointer) continue;
                Vector3 local = inv * (v.transform.position - bay.Center);
                if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z) return v;
            }
            return null;
        }

        private static bool SendHome(string why)
        {
            if (NetworkBus.Online && !NetworkBus.IsServer)
            {
                Core.Log.Msg("[Garage] " + why + " - asking the host to send the RV home.");
                RvMobile.AskHostToSendHome();
                return true;
            }
            return RvMobile.HostSendHome(why + ", Marco sends the RV home");
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(Marco), nameof(Marco.RecoverVehicle))]
    internal static class RvRecoveryPatch
    {
        private static bool Prefix()
        {
            try
            {
                LandVehicle v = Player.Local != null ? Player.Local.LastDrivenVehicle : null;
                if (!RvGarage.IsRv(v)) return true;
                return !RvRecovery.Recover(v);
            }
            catch (Exception e)
            {
                Core.Log.Error("[Garage] Marco's recovery of the RV failed - the game's own runs and may wedge it: " + e);
                return true;
            }
        }
    }
}
