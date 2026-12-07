using System;
using System.Collections.Generic;
using Chassis.Api;
using Il2CppScheduleOne.Vehicles;
using RVRepairVan.Garage;
using RVRepairVan.Net;
using RVRepairVan.Persistence;

namespace RVRepairVan.Base
{
    /// <summary>
    /// The bodyshop tuning of the RV: performance parts, the nitrous kit, suspension, horn and every other Chassis
    /// tuning key except the paint, which <see cref="RvPaint"/> owns. Chassis keeps tuning per vehicle and saves it only
    /// for player-owned cars. The RV's chassis is neither: a new one is spawned for each drive and despawned when the RV
    /// goes home, and its tuning went with it. So the host mirrors every change on the chassis into the RV's save and
    /// puts the saved keys on each new chassis. Chassis replicates them to the clients from there.
    /// </summary>
    internal static class RvTuning
    {
        private static bool _hooked;
        private static bool _restoring;

        private static bool IsPaintKey(string key) =>
            string.Equals(key, "paint", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "paint2", StringComparison.OrdinalIgnoreCase);

        private static bool IsHost => !NetworkBus.Online || NetworkBus.IsServer;

        internal static void Init()
        {
            if (_hooked) return;
            _hooked = true;
            ChassisApi.TuningChanged += OnTuningChanged;
            Core.Log.Msg("[Tuning] listening for bodyshop parts on the RV's chassis.");
        }

        /// <summary>Host: a new chassis carries the RV. The saved tuning goes on it.</summary>
        internal static void OnAttach(LandVehicle chassis)
        {
            if (!IsHost) return;
            try
            {
                var saved = RepairStateStore.GetTuning();
                if (saved == null) { Core.Log.Warning("[Tuning] no RV save loaded - the chassis stays stock."); return; }
                if (saved.Count == 0) { Core.Log.Msg("[Tuning] no bodyshop parts saved for the RV - the chassis stays stock."); return; }
                int put = 0, same = 0, refused = 0;
                _restoring = true;
                try
                {
                    foreach (var kv in new List<KeyValuePair<string, string>>(saved))
                    {
                        if (IsPaintKey(kv.Key)) continue;
                        if (string.Equals(ChassisApi.GetTuning(chassis, kv.Key), kv.Value, StringComparison.Ordinal)) { same++; continue; }
                        if (ChassisApi.SetTuning(chassis, kv.Key, kv.Value)) put++;
                        else
                        {
                            refused++;
                            Core.Log.Warning("[Tuning] the RV's " + kv.Key + " = '" + kv.Value + "' did not go on its chassis - it stays in the save.");
                        }
                    }
                }
                finally { _restoring = false; }
                Core.Log.Msg("[Tuning] the RV's bodyshop tuning put on its chassis: " + put + " key(s) set, " + same + " already there, "
                    + refused + " refused (" + Describe(saved) + ").");
            }
            catch (Exception e) { Core.Log.Error("[Tuning] putting the RV's tuning on its chassis failed - it drives stock this trip: " + e); }
        }

        // A key changed on the RV's chassis (the bodyshop sold or removed a part). The host keeps the save in step.
        private static void OnTuningChanged(LandVehicle v, string key)
        {
            try
            {
                if (_restoring || !IsHost || !RvGarage.IsRv(v) || IsPaintKey(key)) return;
                var saved = RepairStateStore.GetTuning();
                if (saved == null) { Core.Log.Warning("[Tuning] " + key + " changed on the RV's chassis, but no RV save is loaded - not stored."); return; }
                if (key == "*")
                {
                    saved.Clear();
                    foreach (var kv in ChassisApi.Tuning(v))
                        if (!IsPaintKey(kv.Key) && !string.IsNullOrEmpty(kv.Value)) saved[kv.Key] = kv.Value;
                    Core.Log.Msg("[Tuning] the RV's chassis was retuned as a whole - stored " + saved.Count + " key(s) (" + Describe(saved) + ").");
                    return;
                }
                string value = ChassisApi.GetTuning(v, key);
                if (string.IsNullOrEmpty(value))
                {
                    if (saved.Remove(key)) Core.Log.Msg("[Tuning] the RV's " + key + " is back to stock - removed from the save.");
                    return;
                }
                if (saved.TryGetValue(key, out string was) && was == value) return;
                saved[key] = value;
                Core.Log.Msg("[Tuning] the RV's " + key + " = '" + value + "' stored with the RV.");
            }
            catch (Exception e) { Core.Log.Error("[Tuning] storing the RV's " + key + " failed - it is lost after the trip home: " + e); }
        }

        private static string Describe(Dictionary<string, string> tuning)
        {
            var parts = new List<string>();
            foreach (var kv in tuning) parts.Add(kv.Key + "=" + kv.Value);
            return parts.Count == 0 ? "stock" : string.Join(", ", parts);
        }

#if DEBUG
        internal static void DebugDump()
        {
            var saved = RepairStateStore.GetTuning();
            Core.Log.Msg("[Debug] RV tuning in the save: " + (saved == null ? "no save" : Describe(saved)));
            LandVehicle chassis = RvMobile.Chassis;
            Core.Log.Msg("[Debug] RV tuning on the chassis: " + (chassis == null ? "no chassis (RV at home)" : Describe(ChassisApi.Tuning(chassis))));
        }
#endif
    }
}
