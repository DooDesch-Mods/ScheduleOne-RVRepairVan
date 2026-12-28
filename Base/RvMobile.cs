using System.Collections;
using DooDesch.Localization;
using MelonLoader;
using Il2CppScheduleOne.Interaction;
using Il2CppScheduleOne.UI;
using Il2CppScheduleOne.Vehicles;
using RVRepairVan.Config;
using RVRepairVan.Managers;
using RVRepairVan.Net;
using RVRepairVan.Persistence;

namespace RVRepairVan.Base
{
    /// <summary>
    /// The Engine upgrade: the RV can be driven. Vanilla has no drivable RV - the property is scene-placed without
    /// physics - so a stock vehicle is spawned as a hidden chassis and the RV model, its placed items, the property
    /// bounds and the map icon are parented onto it. The property root itself never moves, so its NavMesh, idle
    /// points and loading dock stay home; <see cref="RvAway"/> makes the crew and deliveries wait for the return.
    ///
    /// The chassis is a networked vehicle: whoever sits at the wheel owns and simulates it, everyone else sees it
    /// through its NetworkTransform. The host spawns and despawns it and tells the clients which one it is
    /// (<see cref="RvOp.MobileSync"/>); each side parents its own copy of the model onto it.
    ///
    /// Two states. Parked: the chassis body is off and frozen. Driving (someone in the driver seat): the chassis body
    /// plus a hull box carry the collisions with the world. In both the RV's own colliders stay on, each part on its
    /// own kinematic body that ignores the chassis' colliders, so the RV stays walkable while it moves and
    /// <see cref="RvRide"/> carries whoever stands in it.
    /// </summary>
    internal static class RvMobile
    {
        private const string ChassisCode = "veeper";
        // Leaving the wheel this close to the spot, lined up either way round, puts the RV back home.
        private const float HomeRadius = 8f, HomeMaxAngle = 35f, HomeMaxSpeedKmh = 3f;
        // The host waits this long after a spawn or after the last occupant before it snaps home, so a client that
        // asked for the chassis has time to get in, and the driver who just left has been placed inside.
        private const float SpawnGrace = 8f, ExitGrace = 1.5f;

        private static LandVehicle _chassis;
        private static int _chassisId = -1;   // NetworkObject.ObjectId - a handle within this server session only
        private static InteractableObject _wheel, _seat;
        private static Transform _model;
        private static Vector3 _homePos;
        private static Quaternion _homeRot = Quaternion.identity;
        private static bool _homeKnown, _homeLevelled;

        private static bool _driving, _localWasIn, _pendingEnter, _pendingPassenger, _restored;
        private static float _pendingSince, _spawnedAt, _lastOccupiedAt, _lastSaveAt, _lastDockAt;
        private static int _attachFrame;
        private static object _loop, _hitLoop;
        private static PropertyContentsContainer _contents;
        // Client: the chassis the host named last (-1 = home), and the search that waits for it to spawn here.
        private static int _wantedId = -1;
        private static object _find;

        /// <summary>True while the RV is on its chassis, wherever that is - including parked right at home.</summary>
        internal static bool Away => _chassis != null;
        internal static LandVehicle Chassis => _chassis;

        /// <summary>True while someone sits at the RV's wheel.</summary>
        internal static bool Driving => _chassis != null && _driving;

        /// <summary>How the RV is turned and tilted against its pose at home. Identity at home.</summary>
        internal static Quaternion AwayRotation => _chassis != null ? _chassis.transform.rotation * Quaternion.Inverse(_homeRot) : Quaternion.identity;
        internal static BoxCollider Hull => _hull;
        internal static BoxCollider HitBox => _hitBox;

        // --- upgrade hook ---------------------------------------------------------------------------------

        /// <summary>Engine owned: put the drive point at the wheel and, on the host after a load, restore a parked pose.</summary>
        internal static void Apply()
        {
            Transform root = RVManager.Root;
            if (root == null) { Core.Log.Warning("[Mobile] apply: RV not found."); return; }
            if (RVManager.IsDestroyed()) { Core.Log.Msg("[Mobile] apply: the RV is wrecked - no engine to start."); return; }
            Transform model = RVManager.Model;
            if (model == null) { Core.Log.Warning("[Mobile] apply: RV model not found."); return; }
            _model = model;

            if (_wheel == null) _wheel = MakeWheel(model);
            if (_seat == null) _seat = MakeSeat(model);
            if (_loop == null) _loop = MelonCoroutines.Start(Loop());
            if (_hitLoop == null) _hitLoop = MelonCoroutines.Start(HitLoop());

            if (!_restored && _chassis == null && (!NetworkBus.Online || NetworkBus.IsServer))
            {
                _restored = true;
                if (RepairStateStore.TryGetAwayPose(out Vector3 pos, out Quaternion rot))
                {
                    Core.Log.Msg("[Mobile] the RV was parked away at " + pos + " - restoring it there.");
                    HostSpawn(pos, rot);
                }
            }
        }

        internal static void Reset()
        {
            if (_loop != null) { MelonCoroutines.Stop(_loop); _loop = null; }
            if (_hitLoop != null) { MelonCoroutines.Stop(_hitLoop); _hitLoop = null; }
            if (_find != null) { MelonCoroutines.Stop(_find); _find = null; }
            _wantedId = -1;
            _provisional = null;
            _chassis = null;
            _chassisId = -1;
            _wheel = null;
            _seat = null;
            _model = null;
            _homeKnown = _homeLevelled = false;
            _driving = _localWasIn = _pendingEnter = _pendingPassenger = _restored = false;
            Carried.Clear();
            _bodies.Clear();
            _ignored.Clear();
            _chassisColliders.Clear();
            _wheelColliders.Clear();
            _static.Clear();
            if (_draw != null) { MelonCoroutines.Stop(_draw); _draw = null; }
            _hull = null;
            _hitBox = null;
            _contents = null;
            RvWheels.Reset();
            RvSteps.Reset();
            RvLights.Reset();
            RvAway.Reset();
            RvRide.Reset();
            RvRiders.Reset();
            RvChassis.Reset();
            RvHatch.Reset();
            RvNavWalls.Reset();
        }

        // --- the wheel ------------------------------------------------------------------------------------

        // Model-local fallback when the cab has no object named like a steering wheel.
        private static readonly Vector3 WheelFallbackLocal = new Vector3(-4.74f, 1.92f, -0.84f);

        /// <summary>
        /// A repaired RV gets its wheel before the engine is bought, so looking at it says the engine is missing and
        /// points the player to Marco. Without build-outs there is no engine to buy, so there is no wheel either.
        /// </summary>
        internal static void EnsureWheel()
        {
            RvHatch.Ensure(_chassis == null);
            RvNavWalls.Ensure();
            if (_wheel != null) return;
            if (!RVRepairVanPreferences.UpgradesEnabled) return;
            if (RVManager.IsDestroyed()) return;
            Transform model = RVManager.Model;
            if (model == null) { Core.LogDebug("[Mobile] wheel: RV model not found yet - retrying on the next apply."); return; }
            _wheel = MakeWheel(model);
        }

        private const string WheelName = "RVRepairVan_SteeringWheel";

        private static InteractableObject MakeWheel(Transform model)
        {
            try
            {
                // A scene reset forgets the reference, not the object: a wheel already on this model is reused.
                Transform existing = model.Find(WheelName);
                if (existing != null)
                {
                    var old = existing.GetComponent<InteractableObject>();
                    if (old != null) { Core.Log.Msg("[Mobile] drive point already on the model - reusing it."); return old; }
                    Core.Log.Warning("[Mobile] drive point object without its interactable - building a new one.");
                    UnityEngine.Object.Destroy(existing.gameObject);
                }

                Vector3 local = WheelFallbackLocal;
                Transform found = null;
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "SteeringWheel") { found = t; break; }
                    if (found == null && t.name.IndexOf("Steering", StringComparison.OrdinalIgnoreCase) >= 0) found = t;
                }
                if (found != null) local = model.InverseTransformPoint(found.position);
                Core.Log.Msg("[Mobile] drive point at model-local " + local + (found != null ? " (" + found.name + ")" : " (fallback)") + ".");

                return MakePoint(model, WheelName, local, new Vector3(0.7f, 0.6f, 0.7f), L10n.T("Drive"), OnWheelHovered, OnWheel);
            }
            catch (Exception e) { Core.Log.Error("[Mobile] drive point failed: " + e); return null; }
        }

        private const string SeatName = "RVRepairVan_PassengerSeat";

        // The cab has two chairs beside the steering column; the passenger's is the one further from the wheel.
        private static InteractableObject MakeSeat(Transform model)
        {
            try
            {
                Transform existing = model.Find(SeatName);
                if (existing != null)
                {
                    var old = existing.GetComponent<InteractableObject>();
                    if (old != null) { Core.Log.Msg("[Mobile] passenger seat already on the model - reusing it."); return old; }
                    Core.Log.Warning("[Mobile] passenger seat object without its interactable - building a new one.");
                    UnityEngine.Object.Destroy(existing.gameObject);
                }
                Transform interior = model.Find("rv/Main/Interior");
                Transform a = interior != null ? interior.Find("Chair") : null, b = interior != null ? interior.Find("Chair (1)") : null;
                if (a == null || b == null) { Core.Log.Warning("[Mobile] cab chairs not found under rv/Main/Interior - no passenger seat."); return null; }
                Vector3 wheel = _wheel != null ? _wheel.transform.position : model.TransformPoint(WheelFallbackLocal);
                Transform chair = Vector3.Distance(Centre(a), wheel) >= Vector3.Distance(Centre(b), wheel) ? a : b;
                Vector3 local = model.InverseTransformPoint(Centre(chair));
                Core.Log.Msg("[Mobile] passenger seat at model-local " + local + " (" + chair.name + ").");
                return MakePoint(model, SeatName, local, new Vector3(0.7f, 0.9f, 0.7f), L10n.T("Sit"), OnSeatHovered, OnSeat);
            }
            catch (Exception e) { Core.Log.Error("[Mobile] passenger seat failed: " + e); return null; }
        }

        private static Vector3 Centre(Transform t)
        {
            Renderer r = t.GetComponent<Renderer>();
            return r != null ? r.bounds.center : t.position;
        }

        private static InteractableObject MakePoint(Transform model, string name, Vector3 local, Vector3 size, string message,
            Action hovered, Action used)
        {
            var go = new GameObject(name);
            go.transform.SetParent(model, false);
            go.transform.localPosition = local;
            go.layer = InteractionLayer();
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = size;
            var io = go.AddInteraction();
            io.SetMessage(message);
            io.MaxInteractionRange = 2.5f;
            io.RequiresUniqueClick = true;
            io.onHovered.AddListener(hovered);
            io.onInteractStart.AddListener(used);
            return io;
        }

        internal static int InteractionLayer()
        {
            var im = Singleton<InteractionManager>.Instance;
            int mask = im != null ? DooDesch.Compat.GameCompat.Get<LayerMask>(im, "InteractionMask", "Interaction_SearchMask").value : 1;
            for (int i = 0; i < 32; i++)
                if ((mask & (1 << i)) != 0) return i;
            return 0;
        }

        private static void OnWheelHovered()
        {
            if (_wheel == null) return;
            bool engine = RvUpgrades.Owned(RvUpgrade.Engine);
            bool full = _chassis != null && FreeSeat(_chassis, false) == null;
            if (engine && RvBattery.Dead)
            {
                bool battery = RvBattery.HoldsBattery(out _);
                _wheel.SetMessage(battery ? L10n.T("Swap battery") : L10n.T("Battery dead"));
                _wheel.SetInteractableState(battery ? InteractableObject.EInteractableState.Default : InteractableObject.EInteractableState.Invalid);
                return;
            }
            _wheel.SetMessage(!engine ? L10n.T("Missing engine") : full ? L10n.T("Seat taken") : L10n.T("Drive"));
            _wheel.SetInteractableState(!engine || full ? InteractableObject.EInteractableState.Invalid : InteractableObject.EInteractableState.Default);
        }

        private static void OnSeatHovered()
        {
            if (_seat == null) return;
            bool full = _chassis != null && FreeSeat(_chassis, true) == null;
            _seat.SetMessage(full ? L10n.T("Seat taken") : L10n.T("Sit"));
            _seat.SetInteractableState(full ? InteractableObject.EInteractableState.Invalid : InteractableObject.EInteractableState.Default);
        }

        private static void OnWheel() => UseSeat(false);
        private static void OnSeat() => UseSeat(true);

        private static void UseSeat(bool passenger)
        {
            try
            {
                if (!RvUpgrades.Owned(RvUpgrade.Engine)) { Core.Log.Msg("[Mobile] wheel used without the engine upgrade - it shows Missing engine."); return; }
                if (!passenger && RvBattery.Dead && !RvBattery.TrySwap()) return;
                if (_chassis != null) { EnterChassis(passenger); return; }
                // A passenger alone puts the RV on its chassis too; it stays parked until someone takes the wheel.
                if (RvBattery.HostBlocksStart()) { RvBattery.TellLocalPlayer(); OnWheelHovered(); return; }
                _pendingEnter = true;
                _pendingPassenger = passenger;
                _pendingSince = Time.time;
                if (NetworkBus.Online && !NetworkBus.IsServer)
                {
                    NetworkBus.SendToHost(RvOp.DriveRequest);
                    Core.Log.Msg("[Mobile] asked the host for the chassis.");
                    return;
                }
                if (!HostStartAtHome()) _pendingEnter = false;
            }
            catch (Exception e) { Core.Log.Error("[Mobile] " + (passenger ? "passenger seat" : "wheel") + " failed: " + e); }
        }

        /// <summary>Host: a client wants to drive the RV from its spot.</summary>
        internal static void HostOnDriveRequest()
        {
            if (!RvUpgrades.Owned(RvUpgrade.Engine)) { Core.Log.Warning("[Mobile] drive request refused - the engine upgrade is not owned."); return; }
            if (_chassis != null) { Core.Log.Msg("[Mobile] drive request - chassis already out, re-sending it."); Broadcast(); return; }
            if (RvBattery.HostBlocksStart()) { Core.Log.Msg("[Mobile] drive request refused - flat battery."); return; }
            HostStartAtHome();
        }

        // An arrest takes the arrested player's last driven vehicle to the police impound, with no check that it fits
        // there. The RV does not and ends up stuck in the fence, so it goes home instead. The arrest notice runs on the
        // arrested player's own machine, so a client asks the host.
        internal static void OnArrestImpound(ArrestNoticeScreen screen)
        {
            LandVehicle v = screen.vehicle;
            if (v == null || ChassisPtr == IntPtr.Zero || v.Pointer != ChassisPtr) return;
            screen.vehicle = null;
            if (NetworkBus.Online && !NetworkBus.IsServer)
            {
                Core.Log.Msg("[Mobile] arrested: the RV stays out of the impound - asking the host to send it home.");
                NetworkBus.SendToHost(RvOp.ArrestHome, _chassisId);
                return;
            }
            SendHomeAfterArrest("the local player");
        }

        /// <summary>Host: a client was arrested after driving the RV.</summary>
        internal static void HostOnArrestHome(int id)
        {
            if (_chassis != null && id != _chassisId)
            {
                Core.Log.Warning("[Mobile] a client was arrested after driving chassis " + id + ", the RV rides on " + _chassisId + " - it stays.");
                return;
            }
            SendHomeAfterArrest("a client");
        }

        /// <summary>Client: Marco could not put the RV in his yard, so the host sends it home.</summary>
        internal static void AskHostToSendHome() => NetworkBus.SendToHost(RvOp.RecoverHome, _chassisId);

        /// <summary>Host: Marco recovered the RV for a client and his yard was taken.</summary>
        internal static void HostOnRecoverHome(int id)
        {
            if (_chassis != null && id != _chassisId)
            {
                Core.Log.Warning("[Mobile] a client asked Marco to recover chassis " + id + ", the RV rides on " + _chassisId + " - it stays.");
                return;
            }
            if (_chassis != null && _chassis.IsOccupied) { Core.Log.Msg("[Mobile] Marco's recovery for a client: someone sits in the RV, it stays."); return; }
            HostSendHome("a client asked Marco and his yard was taken");
        }

        private static void SendHomeAfterArrest(string who)
        {
            if (_chassis == null) { Core.Log.Msg("[Mobile] " + who + " was arrested after driving the RV - it is home already."); return; }
            // Vanilla leaves an occupied vehicle where it is, and so does the RV: someone else may be driving it.
            if (_chassis.IsOccupied) { Core.Log.Msg("[Mobile] " + who + " was arrested after driving the RV - someone sits in it, it stays."); return; }
            Core.Log.Msg("[Mobile] " + who + " was arrested after driving the RV - it goes home instead of to the impound.");
            Detach();
        }

        /// <summary>Client: the host refused the start, so stop waiting for the chassis. True if a start was pending.</summary>
        internal static bool CancelPendingEnter()
        {
            bool was = _pendingEnter;
            _pendingEnter = false;
            return was;
        }

        private static bool HostStartAtHome()
        {
            Transform root = RVManager.Root;
            if (root == null || _model == null) { Core.Log.Warning("[Mobile] start: RV not ready."); return false; }
            if (RVManager.IsDestroyed()) { Core.Log.Warning("[Mobile] start: the RV is wrecked."); return false; }
            ComputeHome(root, _model);
            // Levelled from the stock vehicle before the spawn, so the chassis appears at its final height instead of
            // being moved there after it spawned.
            VehicleManager vm = NetworkSingleton<VehicleManager>.Instance;
            LandVehicle prefab = vm != null ? vm.GetVehiclePrefab(ChassisCode) : null;
            if (prefab != null) LevelHome(prefab);
            else Core.Log.Warning("[Mobile] no '" + ChassisCode + "' prefab - the chassis is levelled after it spawns.");
            return HostSpawn(_homePos, _homeRot);
        }

        private static void EnterChassis(bool passenger)
        {
            if (_chassis == null) { Core.Log.Warning("[Mobile] enter: no chassis."); return; }
            if (_chassis.LocalPlayerIsInVehicle) { Core.Log.Msg("[Mobile] enter: already inside."); return; }
            VehicleSeat want = FreeSeat(_chassis, passenger);
            if (want == null) { Core.Log.Msg("[Mobile] enter: the " + (passenger ? "passenger" : "driver") + " seat is taken."); return; }
            // The game seats a player in the first free seat. Every other free seat is marked taken by the local player
            // for the length of the call, so the first free one is the one asked for. Entering is synchronous: the
            // vehicle's state is pushed and its enter handler picks the seat inside this call.
            var held = new List<VehicleSeat>();
            Player local = Player.Local;
            try
            {
                foreach (VehicleSeat s in _chassis.Seats)
                    if (s != null && s.Pointer != want.Pointer && !s.isOccupied) { s.Occupant = local; held.Add(s); }
                _chassis.EnterVehicle();
            }
            finally
            {
                foreach (VehicleSeat s in held) if (s.Occupant != null && s.Occupant.Pointer == local.Pointer) s.Occupant = null;
            }
            MelonCoroutines.Start(ResetReverseCamera(_chassis));
            bool gotDriver = _chassis.LocalPlayerIsDriver;
            if (!_chassis.LocalPlayerIsInVehicle) Core.Log.Error("[Mobile] entering the RV as " + (passenger ? "passenger" : "driver") + " did not seat the player.");
            else if (passenger == gotDriver) Core.Log.Error("[Mobile] asked for the " + (passenger ? "passenger" : "driver") + " seat, got the " + (gotDriver ? "driver" : "passenger") + " seat.");
            else Core.Log.Msg("[Mobile] entering the RV as " + (passenger ? "passenger" : "driver") + ".");
        }

        private static VehicleSeat FreeSeat(LandVehicle chassis, bool passenger)
        {
            if (chassis.Seats == null) return null;
            foreach (VehicleSeat s in chassis.Seats)
                if (s != null && s.isDriverSeat != passenger && !s.isOccupied) return s;
            return null;
        }

        // The driver seat as the network knows it, or the local driver whose seat claim is still on its way to the host.
        private static bool HasDriver(LandVehicle chassis)
        {
            if (chassis.LocalPlayerIsDriver) return true;
            if (chassis.Seats == null) return false;
            foreach (VehicleSeat s in chassis.Seats) if (s != null && s.isDriverSeat && s.isOccupied) return true;
            return false;
        }

        // The spawn teleport reads as a big negative speed for a few frames, and VehicleCamera then flips to the
        // reverse view and stays there until the vehicle goes forward faster than 2 km/h.
        private static IEnumerator ResetReverseCamera(LandVehicle chassis)
        {
            int resets = 0;
            for (int i = 0; i < 10 && chassis != null; i++)
            {
                yield return null;
                VehicleCamera vc = chassis != null ? chassis.GetComponentInChildren<VehicleCamera>(true) : null;
                if (vc != null && vc.cameraReversed) { vc.cameraReversed = false; resets++; }
            }
            if (resets > 0) Core.LogDebug("[Mobile] camera reverse view reset " + resets + "x after entering.");
        }

        // --- spawn, attach, detach ------------------------------------------------------------------------

        // The chassis sits under the model's middle, turned to face the cab: the RV's front is -root.forward.
        private static void ComputeHome(Transform root, Transform model)
        {
            if (_homeKnown) return;
            Bounds b = BodyBounds(model);
            _homePos = new Vector3(b.center.x, root.position.y + 0.3f, b.center.z);
            _homeRot = root.rotation * Quaternion.Euler(0f, 180f, 0f);
            _homeKnown = true;
            Core.Log.Msg("[Mobile] home chassis pose " + _homePos + " fwd=" + (_homeRot * Vector3.forward) + ".");
        }

        // The guessed home height leaves the RV's tyres in the air once the chassis rests on its own suspension. The
        // home pose is lifted or lowered once, so the RV's tyres sit where the chassis wheels meet the road.
        private static void LevelHome(LandVehicle chassis)
        {
            if (_homeLevelled || chassis == null) return;
            _homeLevelled = true;
            float bottom = float.MaxValue;
            int wheels = 0;
            Transform body = _model.Find("rv") ?? _model;
            foreach (Renderer r in body.GetComponentsInChildren<Renderer>(false))
            {
                string n = r.name;
                if (!n.StartsWith("Wheel", StringComparison.OrdinalIgnoreCase) || n.StartsWith("WheelBracket", StringComparison.OrdinalIgnoreCase)) continue;
                bottom = Mathf.Min(bottom, r.bounds.min.y);
                wheels++;
            }
            if (wheels == 0) { Core.Log.Warning("[Mobile] no RV wheel renderers - home height left at " + _homePos.y.ToString("0.00") + "."); return; }
            float y = bottom - WheelGroundY(chassis);
            bool atOldHome = Vector3.Distance(chassis.transform.position, _homePos) < 0.5f;
            Core.Log.Msg("[Mobile] home chassis height " + _homePos.y.ToString("0.00") + " -> " + y.ToString("0.00") + " (" + wheels
                + " RV tyre(s), lowest at " + bottom.ToString("0.00") + ")" + (atOldHome ? ", chassis moved with it." : "."));
            _homePos.y = y;
            if (atOldHome)
            {
                chassis.transform.position = _homePos;
                Rigidbody rb = chassis.Rb;
                if (rb != null) rb.position = _homePos;
                Physics.SyncTransforms();
            }
        }

        private static bool HostSpawn(Vector3 pos, Quaternion rot)
        {
            try
            {
                VehicleManager vm = NetworkSingleton<VehicleManager>.Instance;
                if (vm == null) { Core.Log.Error("[Mobile] no VehicleManager - cannot spawn the chassis."); return false; }
                // Not player-owned: that keeps it out of the vehicle save, the net worth, the map, Marco's
                // recovery list and the trunk prompt. Entering goes through our wheel, which needs none of that.
                LandVehicle chassis = vm.SpawnAndReturnVehicle(ChassisCode, pos, rot, false);
                if (chassis == null) { Core.Log.Error("[Mobile] spawn of '" + ChassisCode + "' returned null."); return false; }
                if (vm.PlayerOwnedVehicles.Contains(chassis)) vm.PlayerOwnedVehicles.Remove(chassis);
                _spawnedAt = Time.time;
                if (!TryAttach(chassis)) { chassis.DestroyVehicle(); return false; }
                Broadcast();
                return true;
            }
            catch (Exception e) { Core.Log.Error("[Mobile] spawn failed: " + e); return false; }
        }

        /// <summary>A transform that rides on the chassis, with where it belongs at home.</summary>
        private sealed class CarriedPart
        {
            public Transform T, Parent;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
        }

        private static readonly List<CarriedPart> Carried = new List<CarriedPart>();

        private static bool Attach(LandVehicle chassis)
        {
            Transform root = RVManager.Root;
            if (root == null || _model == null) { Core.Log.Error("[Mobile] attach: RV not ready."); return false; }
            ComputeHome(root, _model);

            _chassis = chassis;
            ChassisPtr = chassis.Pointer;
            _chassisId = chassis.NetworkObject != null ? chassis.NetworkObject.ObjectId : -1;
            _attachFrame = Time.frameCount;
            _lastOccupiedAt = Time.time;

            // The stock vehicle's own parts, before the RV is parented on and would be counted with them.
            int hidden = HideChassisRenderers(chassis);
            _provisional = null;
            HideChassisExtras(chassis);
            RvLights.MuteChassis(chassis);
            CollectChassisColliders(chassis);
            LevelHome(chassis);

            // Captured at home, before anything moves: the static-batch redraw measures the drive offset from here.
            // The hatch takes its own batched mesh first, so the redraw below leaves it out.
            RvHatch.Ensure(true);
            _modelHomeInverse = _model.worldToLocalMatrix;
            Bounds homeBounds = BodyBounds(_model);
            RvWheels.Capture(_model, chassis, _homePos, _homeRot);
            RvSteps.Capture(_model, _homeRot);
            RvChassis.Prepare(_model);

            Carried.Clear();
            Carry(_model);
            RV rv = root.GetComponent<RV>();
            if (rv != null && rv.Container != null) Carry(rv.Container.transform);
            else Core.Log.Warning("[Mobile] no contents container - placed items stay home.");
            Transform bounds = root.Find("BoundingBox");
            if (bounds != null) Carry(bounds); else Core.Log.Warning("[Mobile] no BoundingBox - the RV counts as a property only at home.");
            Transform poi = root.Find("PoI");
            if (poi != null) Carry(poi);
            RvMapMarker.Bind(poi);

            // Place each part relative to the chassis exactly as it sits relative to the home chassis pose. On the
            // host at spawn that changes nothing; on a client or after a load the chassis is elsewhere already.
            _lastBodyScan = Time.time;
            StopInterpolation();
            Quaternion invHome = Quaternion.Inverse(_homeRot);
            foreach (CarriedPart p in Carried)
            {
                Vector3 worldPos = p.T.position;
                Quaternion worldRot = p.T.rotation;
                p.T.SetParent(chassis.transform, false);
                p.T.localPosition = invHome * (worldPos - _homePos);
                p.T.localRotation = invHome * worldRot;
                OwnBody(p.T);
            }

            RaiseCamera(chassis);
            BuildHull(chassis, homeBounds);
            int baked = TakeStaticParts(_model);
            RvLights.Bind(_model);

            RvChassis.Attach(chassis, _model);
            RvPaint.OnAttach(chassis);
            RvTuning.OnAttach(chassis);
            // Whoever names the chassis (the bodyshop's menu, the owned-vehicle marker) means the RV.
            // The chassis is a stock Veeper: name only this one, so the other Veepers keep their name.
            try { DooDesch.Compat.GameCompat.SetThisVehicleName(chassis, () => L10n.T("RV")); }
            catch (System.Exception e) { Core.Log.Warning("[Mobile] naming the chassis failed - menus call the RV 'Veeper': " + e.Message); }

            _driving = true;   // force the first SetDriving to run in full
            SetDriving(HasDriver(chassis));

            Property prop = root.GetComponent<Property>();
            // Placing an item looks up its property through the parents of the grid it goes on. The grids ride on
            // the chassis now, out from under the property root, and the lookup came back empty: the build threw
            // and the item was lost. A contents container on the chassis answers that lookup with the RV.
            if (prop != null)
            {
                _contents = chassis.gameObject.AddComponent<PropertyContentsContainer>();
                _contents.SetProperty(prop);
            }
            else Core.Log.Warning("[Mobile] no RV property - items placed away from home will fail.");
            RvAway.Begin(prop, chassis);
            Core.Log.Msg("[Mobile] RV on the chassis (id " + _chassisId + "): " + Carried.Count + " part(s) carried, "
                + hidden + " chassis renderer(s) hidden, " + baked + " static part(s) redrawn, " + _chassisColliders.Count
                + " chassis collider(s).");
            return true;
        }

        // An exception halfway through Attach leaves the chassis hidden and the RV half on it. Take the RV back off, so
        // it stands whole at home and the stock vehicle shows instead of an invisible one.
        private static bool TryAttach(LandVehicle chassis)
        {
            try { return Attach(chassis); }
            catch (Exception e)
            {
                Core.Log.Error("[Mobile] putting the RV on the chassis failed: " + e);
                try
                {
                    PutBack();
                    foreach (Renderer r in chassis.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = false;
                }
                catch (Exception e2) { Core.Log.Error("[Mobile] taking the RV back off the chassis failed: " + e2); }
                return false;
            }
        }

        /// <summary>
        /// World to the RV root's frame as it stands at home. At home that is the root's own frame. Away the root stays
        /// home while the RV drives, so the frame is taken from a part the chassis carries and where it sits at home.
        /// </summary>
        internal static Matrix4x4 WorldToHomeRoot(Transform root)
        {
            if (_chassis != null)
                foreach (CarriedPart p in Carried)
                    if (p.T != null && p.Parent != null && p.Parent.Pointer == root.Pointer)
                        return Matrix4x4.TRS(p.LocalPos, p.LocalRot, p.T.localScale) * p.T.worldToLocalMatrix;
            if (_chassis != null) Core.Log.Warning("[Mobile] no carried part hangs on the RV root - measuring from the root, which stays home.");
            return root.worldToLocalMatrix;
        }

        private static void Carry(Transform t)
        {
            Carried.Add(new CarriedPart { T = t, Parent = t.parent, LocalPos = t.localPosition, LocalRot = t.localRotation });
        }

        // A carried part rides as its own kinematic body. Without one its colliders join the chassis' dynamic body, and
        // there a non-convex mesh collider collides with nothing: the soil in a pot is one, and a seed fell through it.
        private static readonly List<Rigidbody> _bodies = new List<Rigidbody>();

        private static void OwnBody(Transform t)
        {
            if (t.GetComponent<Rigidbody>() != null) return;
            Rigidbody rb = t.gameObject.AddComponent<Rigidbody>();
            if (rb == null) { Core.Log.Error("[Mobile] could not give '" + t.name + "' its own body - its mesh colliders stay dead away from home."); return; }
            rb.isKinematic = true;
            rb.useGravity = false;
            _bodies.Add(rb);
        }

        // A station shows its bags and buds as clones with their own kinematic, interpolated body. An interpolated body
        // writes its own pose back to its transform every frame, so those clones stay where they were while the RV drives
        // off and float in the air outside it. Without interpolation a kinematic body follows its parent. Placed items
        // never move on their own, so it stays off; a station makes new clones as its contents change, hence the rescan.
        private const float BodyScanInterval = 1f;
        private static float _lastBodyScan;

        private static void StopInterpolation()
        {
            int n = 0;
            try
            {
                foreach (CarriedPart p in Carried)
                {
                    if (p.T == null) continue;
                    foreach (Rigidbody b in p.T.GetComponentsInChildren<Rigidbody>(true))
                    {
                        if (b == null || !b.isKinematic || b.interpolation == RigidbodyInterpolation.None) continue;
                        b.interpolation = RigidbodyInterpolation.None;
                        n++;
                    }
                }
            }
            catch (Exception e) { Core.Log.Error("[Mobile] stopping interpolation failed - station items may stay behind: " + e.Message); return; }
            if (n > 0) Core.Log.Msg("[Mobile] " + n + " placed item body(ies) no longer interpolated, so they ride along.");
        }

        private static void DropBodies()
        {
            foreach (Rigidbody rb in _bodies) if (rb != null) UnityEngine.Object.Destroy(rb);
            _bodies.Clear();
        }

        /// <summary>
        /// Host: put the RV back on its spot now, wherever it is. A driver at the wheel is taken out first. False on a
        /// client, where the host owns the chassis.
        /// </summary>
        internal static bool HostSendHome(string why)
        {
            if (NetworkBus.Online && !NetworkBus.IsServer) { Core.Log.Warning("[Mobile] send home (" + why + "): host only."); return false; }
            if (_chassis == null) { Core.Log.Msg("[Mobile] send home (" + why + "): the RV is home already."); return true; }
            if (_chassis.LocalPlayerIsInVehicle) _chassis.ExitVehicle();
            Core.Log.Msg("[Mobile] send home (" + why + "): the RV goes back to its spot.");
            Detach();
            return true;
        }

        /// <summary>Put everything back on its spot. Host: then despawn the chassis.</summary>
        private static void Detach()
        {
            LandVehicle chassis = PutBack();
            if (chassis == null) return;
            MelonCoroutines.Start(KeepHidden(chassis));
            if (!NetworkBus.Online || NetworkBus.IsServer)
            {
                Broadcast();
                MelonCoroutines.Start(DespawnLater(chassis));
            }
        }

        /// <summary>Put everything back on its spot and let go of the chassis. Returns that chassis, null if there was none.</summary>
        private static LandVehicle PutBack()
        {
            if (_chassis == null) return null;
            LandVehicle chassis = _chassis;
            Transform root = RVManager.Root;

            // Where the local player stands in the RV, so a snap home takes them along instead of leaving them in the air.
            bool carryPlayer = false;
            Vector3 playerInModel = Vector3.zero;
            Transform player = LocalPlayerTransform();
            if (player != null && _model != null && !chassis.LocalPlayerIsInVehicle && Inside(player.position, 0.3f))
            {
                carryPlayer = true;
                playerInModel = _model.InverseTransformPoint(player.position);
            }

            SetDriving(false);
            // A station camera hangs on the chassis, and the despawn would take it along.
            RvRide.ReleaseCamera(chassis.transform);
            Rigidbody rb = chassis.Rb;
            if (rb != null) rb.constraints = RigidbodyConstraints.None;
            foreach (CarriedPart p in Carried)
            {
                if (p.T == null) { Core.Log.Warning("[Mobile] a carried part is gone before the return."); continue; }
                p.T.SetParent(p.Parent, false);
                p.T.localPosition = p.LocalPos;
                p.T.localRotation = p.LocalRot;
            }
            Carried.Clear();
            RvMapMarker.Release(chassis);
            _ignored.Clear();
            DropBodies();
            if (_contents != null) { UnityEngine.Object.Destroy(_contents); _contents = null; }
            RvWheels.Release();
            RvSteps.Release();
            RvLights.Unbind();
            RvChassis.Detach(chassis);
            ReleaseStaticParts();
            RvPaint.Show();
            if (_hull != null) { UnityEngine.Object.Destroy(_hull.gameObject); _hull = null; }
            if (_hitBox != null) { UnityEngine.Object.Destroy(_hitBox.gameObject); _hitBox = null; }
            _chassisColliders.Clear();
            _wheelColliders.Clear();
            _chassis = null;
            _chassisId = -1;

            // The player's transform is the body's middle, not the feet, so it goes back exactly where it was. Placed by
            // the feet it rose by half the body height, into the roof, and the game pushed it off sideways.
            if (carryPlayer && _model != null) TeleportLocalPlayer(_model.TransformPoint(playerInModel), "home with the RV", byFeet: false);
            RvAway.End(root != null ? root.GetComponent<Property>() : null);
            RepairStateStore.ClearAwayPose();
            Core.Log.Msg("[Mobile] RV back on its spot.");
            return chassis;
        }

        // The clients must have put the model back before the chassis despawns: on a client the model is a child of
        // its copy of the chassis, and a despawn would take the whole RV with it.
        // The weather manager works through a copy of its entity list spread over half a second, and a vehicle
        // destroyed inside that window throws there. So the chassis leaves the list first and is destroyed only
        // after any copy that still holds it is done.
        private static IEnumerator DespawnLater(LandVehicle chassis)
        {
            yield return new WaitForSeconds(2f);
            try
            {
                if (chassis == null) { Core.Log.Warning("[Mobile] chassis already gone before the despawn."); yield break; }
                Il2CppScheduleOne.Core.Weather.EnvironmentHandler.UnregisterWeatherEntity(
                    new Il2CppScheduleOne.Core.Weather.IWeatherEntity(chassis.Pointer));
            }
            catch (Exception e) { Core.Log.Warning("[Mobile] could not take the chassis off the weather list: " + e.Message); }
            yield return new WaitForSeconds(1f);
            try
            {
                if (chassis == null) { Core.Log.Warning("[Mobile] chassis already gone before the despawn."); yield break; }
                chassis.DestroyVehicle();
                Core.Log.Msg("[Mobile] chassis despawned.");
            }
            catch (Exception e) { Core.Log.Error("[Mobile] chassis despawn failed: " + e.Message); }
        }

        // The released chassis still stands on the RV's spot until the host despawns it. Chassis treats it as a plain
        // Veeper again once the RV profile is gone and builds its interior kit, dashboard and mirrors on it, and those
        // showed inside the RV for a few seconds. Every renderer on it stays off until it is gone, also the ones that
        // appear meanwhile. Riders' avatars are left alone, as when the RV went on it.
        private const float HiddenPatience = 15f;

        private static IEnumerator KeepHidden(LandVehicle chassis)
        {
            float started = Time.time;
            int switchedOff = 0;
            var avatars = new List<Transform>();
            while (true)
            {
                bool gone;
                try
                {
                    gone = chassis == null;
                    if (!gone)
                    {
                        avatars.Clear();
                        var players = Player.PlayerList;
                        if (players != null)
                            foreach (Player p in players)
                                if (p != null && p.Avatar != null) avatars.Add(p.Avatar.transform);
                        foreach (Renderer r in chassis.GetComponentsInChildren<Renderer>(true))
                        {
                            if (r == null || r.forceRenderingOff) continue;
                            bool rider = false;
                            foreach (Transform a in avatars) if (r.transform.IsChildOf(a)) { rider = true; break; }
                            if (rider) continue;
                            r.forceRenderingOff = true;
                            switchedOff++;
                        }
                    }
                }
                catch (Exception e)
                {
                    Core.Log.Error("[Mobile] keeping the old chassis hidden failed - the stock Veeper may show in the RV until it despawns: " + e.Message);
                    yield break;
                }
                if (gone)
                {
                    Core.Log.Msg("[Mobile] the old chassis stayed hidden until its despawn (" + switchedOff + " renderer(s) switched off after the RV left it).");
                    yield break;
                }
                if (Time.time - started > HiddenPatience)
                {
                    Core.Log.Warning("[Mobile] the old chassis is still here " + HiddenPatience + " s after the RV left it - it stays hidden ("
                        + switchedOff + " renderer(s) switched off).");
                    yield break;
                }
                yield return null;
            }
        }

        // --- network --------------------------------------------------------------------------------------

        private static void Broadcast()
        {
            if (!NetworkBus.Online || !NetworkBus.IsServer) return;
            NetworkBus.BroadcastToAll(RvOp.MobileSync, _chassis != null ? _chassisId : -1);
        }

        /// <summary>Host: part of the join snapshot, after the upgrades.</summary>
        internal static void HostSnapshot() => Broadcast();

        /// <summary>Client: the host names the chassis the RV rides on, or -1 when it is home.</summary>
        internal static void ApplySync(int id)
        {
            if (NetworkBus.IsServer) return;
            _wantedId = id;
            if (id < 0)
            {
                if (_chassis != null) { Core.Log.Msg("[Mobile] host: the RV is home."); Detach(); }
                _pendingEnter = false;
                return;
            }
            if (_chassis != null && _chassisId == id) return;
            if (_chassis != null) { Core.Log.Warning("[Mobile] host names chassis " + id + ", we ride on " + _chassisId + " - switching."); Detach(); }
            if (_find == null) _find = MelonCoroutines.Start(FindAndAttach());
            else Core.Log.Msg("[Mobile] host names chassis " + id + " - the search for it is running already.");
        }

        private const float FindPatience = 10f;   // after this the search slows down and the host hears about it
        private const int MaxAttachFailures = 5;

        // The sync can arrive before FishNet has spawned the vehicle on this client. The search runs until the RV rides
        // on the named chassis or the host says the RV is home, and the host hears how it went, so its log shows both
        // sides.
        private static IEnumerator FindAndAttach()
        {
            float started = Time.time;
            bool reported = false;
            int failures = 0;
            Core.Log.Msg("[Mobile] host names chassis " + _wantedId + " - looking for it here.");
            while (_wantedId >= 0 && _chassis == null)
            {
                bool found = false, done;
                try { done = FindStep(_wantedId, started, ref failures, ref reported, out found); }
                catch (Exception e)
                {
                    Core.Log.Error("[Mobile] looking for chassis " + _wantedId + " failed: " + e);
                    done = ++failures >= MaxAttachFailures;
                }
                if (done) break;
                yield return new WaitForSeconds(found || Time.time - started > FindPatience ? 1f : 0.25f);
            }
            if (_wantedId < 0 && _chassis == null) Core.Log.Msg("[Mobile] the RV went home before its chassis showed up here.");
            _find = null;
        }

        // One look for the chassis. True when the search is over, either way.
        private static bool FindStep(int id, float started, ref int failures, ref bool reported, out bool found)
        {
            LandVehicle v = FindVehicle(id, Time.time - started > FindPatience);
            found = v != null;
            if (v == null)
            {
                if (!reported && Time.time - started > FindPatience)
                {
                    reported = true;
                    Core.Log.Warning("[Mobile] chassis " + id + " is not on this client after " + FindPatience + " s - still looking. " + DescribeVehicles());
                    NetworkBus.SendToHost(RvOp.MobileReport, -2, id);
                }
                return false;
            }
            if (_model == null) Apply();
            if (_model == null) Core.Log.Warning("[Mobile] chassis " + id + " found, but the RV model is not ready - trying again.");
            else if (TryAttach(v))
            {
                Core.Log.Msg("[Mobile] riding on the host's chassis " + id + " after " + (Time.time - started).ToString("0.0") + " s.");
                NetworkBus.SendToHost(RvOp.MobileReport, id);
                return true;
            }
            if (++failures < MaxAttachFailures) return false;
            Core.Log.Error("[Mobile] the RV could not be put on chassis " + id + " - this player sees the stock vehicle drive.");
            NetworkBus.SendToHost(RvOp.MobileReport, -1, id);
            return true;
        }

        // The vehicle list fills in each vehicle's Start. If the chassis is in the scene but missing from the list, the
        // scene search still finds it; that costs a full object search, so it only runs in the slow phase of the search.
        private static LandVehicle FindVehicle(int id, bool searchScene = false)
        {
            VehicleManager vm = NetworkSingleton<VehicleManager>.Instance;
            if (vm != null && vm.AllVehicles != null)
            {
                for (int i = 0; i < vm.AllVehicles.Count; i++)
                {
                    LandVehicle v = vm.AllVehicles[i];
                    if (v != null && v.NetworkObject != null && v.NetworkObject.ObjectId == id) return v;
                }
            }
            if (!searchScene) return null;
            foreach (LandVehicle v in UnityEngine.Object.FindObjectsOfType<LandVehicle>())
            {
                if (v == null || v.NetworkObject == null || v.NetworkObject.ObjectId != id) continue;
                Core.Log.Warning("[Mobile] chassis " + id + " is in the scene but not in the vehicle list.");
                return v;
            }
            return null;
        }

        private static string DescribeVehicles()
        {
            VehicleManager vm = NetworkSingleton<VehicleManager>.Instance;
            if (vm == null || vm.AllVehicles == null) return "No vehicle list.";
            var sb = new System.Text.StringBuilder(vm.AllVehicles.Count + " vehicle(s) here:");
            for (int i = 0; i < vm.AllVehicles.Count; i++)
            {
                LandVehicle v = vm.AllVehicles[i];
                if (v == null) continue;
                sb.Append(' ').Append(v.VehicleCode).Append('#').Append(v.NetworkObject != null ? v.NetworkObject.ObjectId.ToString() : "?");
            }
            return sb.ToString();
        }

        /// <summary>Host: a client says whether the RV rides on the chassis there. Logged, so the host log shows both sides.</summary>
        internal static void HostOnClientReport(int state, int id)
        {
            if (state >= 0) Core.Log.Msg("[Mobile] a client rides the RV on chassis " + state + ".");
            else if (state == -2) Core.Log.Warning("[Mobile] a client has no chassis " + id + " after " + FindPatience + " s - the RV stands at home there.");
            else Core.Log.Error("[Mobile] a client could not put the RV on chassis " + id + " - it sees the stock vehicle. Its own log has the cause.");
        }

        // --- the watch loop -------------------------------------------------------------------------------

        private static IEnumerator Loop()
        {
            int failures = 0;
            while (true)
            {
                yield return new WaitForSeconds(0.1f);
                try { Tick(); failures = 0; }
                catch (Exception e)
                {
                    if (failures++ == 0) Core.Log.Error("[Mobile] watch failed: " + e);
                }
            }
        }

        // Every frame: at speed the RV covers more than a metre between two watch ticks and would hit the person first.
        private static IEnumerator HitLoop()
        {
            while (true)
            {
                yield return null;
                if (_driving && _chassis != null) HitPeople();
            }
        }

        private static void Tick()
        {
            CheckProvisional();
            if (_pendingEnter)
            {
                if (_chassis != null && Time.frameCount - _attachFrame >= 2) { _pendingEnter = false; EnterChassis(_pendingPassenger); }
                else if (Time.time - _pendingSince > 10f) { _pendingEnter = false; Core.Log.Warning("[Mobile] no chassis 10 s after the wheel was used - gave up."); }
            }
            if (_chassis == null) { ChassisPtr = IntPtr.Zero; return; }
            ChassisPtr = _chassis.Pointer;

            bool alive;
            try { alive = _chassis.transform != null; } catch (Exception e) { Core.Log.Warning("[Mobile] chassis check: " + e.Message); alive = false; }
            if (!alive)
            {
                Core.Log.Error("[Mobile] the chassis vanished under the RV - putting the RV back on its spot.");
                _chassis = null;
                return;
            }

            bool localIn = _chassis.LocalPlayerIsInVehicle;
            bool occupied = localIn || _chassis.CurrentPlayerOccupancy > 0;
            if (occupied) { _lastOccupiedAt = Time.time; RvBattery.HostStamp(); }
            bool driven = HasDriver(_chassis);
            if (driven != _driving) SetDriving(driven);
            RvMapMarker.Update(_chassis, _driving);
            if (_driving) { IgnoreChassis(false); ReIgnoreOnWheelSwap(); }
            RvRide.KeepClear();
            if (Time.time - _lastBodyScan > BodyScanInterval) { _lastBodyScan = Time.time; StopInterpolation(); }
            if (_localWasIn && !localIn) MelonCoroutines.Start(PlaceInCabin());
            _localWasIn = localIn;
            RvLights.Update();
            // Against a wall the body still falls asleep with a zero threshold, and the driven wheels spin up unloaded
            // under it. Kept awake, they stay in contact with the road and cannot grip all at once later.
            if (_driving && _chassis.LocalPlayerIsDriver)
            {
                Rigidbody rb = _chassis.Rb;
                if (rb != null && rb.IsSleeping()) rb.WakeUp();
                RvSteering.Apply(_chassis);
            }

            if (NetworkBus.Online && !NetworkBus.IsServer) return;

            if (Time.time - _lastSaveAt > 1f)
            {
                _lastSaveAt = Time.time;
                RepairStateStore.SetAwayPose(_chassis.transform.position, _chassis.transform.rotation);
            }
            if (Time.time - _lastDockAt > 5f)
            {
                _lastDockAt = Time.time;
                Transform root = RVManager.Root;
                if (root != null) RvAway.KeepDockHeld(root.GetComponent<Property>(), _chassis);
            }
            if (!occupied && !_pendingEnter && Time.time - _spawnedAt > SpawnGrace && Time.time - _lastOccupiedAt > ExitGrace && AtHome())
            {
                Core.Log.Msg("[Mobile] parked on its spot - the RV goes home.");
                Detach();
            }
        }

        private static bool AtHome() => OnSpot && Mathf.Abs(_chassis.Speed_Kmh) < HomeMaxSpeedKmh;

        /// <summary>The chassis stands where leaving it snaps the RV home, once it has stopped. The hazards show it.</summary>
        internal static bool OnSpot
        {
            get
            {
                if (!_homeKnown || _chassis == null) return false;
                float d = Vector3.Distance(_chassis.transform.position, _homePos);
                // Either way round: a driver who left forwards comes back nose-first, and the RV snaps to its own pose anyway.
                float a = Vector3.Angle(_chassis.transform.forward, _homeRot * Vector3.forward);
                return d <= HomeRadius && (a <= HomeMaxAngle || a >= 180f - HomeMaxAngle);
            }
        }

        // --- parked / driving -----------------------------------------------------------------------------

        private static readonly List<Collider> _chassisColliders = new List<Collider>();
        private static readonly List<Collider> _wheelColliders = new List<Collider>();
        // RV colliders already set to ignore the chassis' colliders, by pointer.
        private static readonly HashSet<IntPtr> _ignored = new HashSet<IntPtr>();
        private static BoxCollider _hull;
        private static BoxCollider _hitBox;
        private const float HitBoxClearance = 0.2f;   // its bottom above the road
        private const float HitBoxReach = 1.0f;       // past the hull's front and back, so a person counts as hit before the hull stops at them
        private const float HitBoxSide = 0.3f;        // past the hull's sides
        private const float HullHalfWidth = 1.5f, HullClearance = 1.0f, HullTop = 3.4f;

        private static float _sleepThreshold = -1f;   // the chassis' own, read before driving overrides it

        private static void SetDriving(bool driving)
        {
            if (_chassis == null || driving == _driving) return;
            _driving = driving;
            RvSteps.SetIn(driving);
            Rigidbody rb = _chassis.Rb;
            if (driving)
            {
                RvHatch.OnDriveStart();
                // The ignores first, then free the body: an RV collider overlapping the chassis' box would shove it.
                // Switching a collider off can drop its ignores, so they are set again each time.
                SetChassisColliders(true);
                _ignored.Clear();
                int ignored = IgnoreChassis(true);
                _wheelsOn = WheelCollidersOn();
                RvRide.KeepClear(true);
#if DEBUG
                DebugOverlap("before the body goes free");
#endif
                // A body that was frozen falls asleep, and wheel torque does not wake it: the wheels spin up with no
                // load, then grip all at once when something nudges the body, and the RV flips. So it never sleeps
                // while someone drives.
                if (rb != null)
                {
                    if (_sleepThreshold < 0f) _sleepThreshold = rb.sleepThreshold;
                    rb.sleepThreshold = 0f;
                    rb.constraints = RigidbodyConstraints.None;
                    rb.WakeUp();
                }
                Core.Log.Msg("[Mobile] driving: " + ignored + " RV collider(s) ignore the chassis, chassis body on.");
            }
            else
            {
                if (rb != null && !rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
                if (rb != null)
                {
                    rb.constraints = RigidbodyConstraints.FreezeAll;
                    if (_sleepThreshold >= 0f) rb.sleepThreshold = _sleepThreshold;
                }
                SetChassisColliders(false);
                Core.Log.Msg("[Mobile] parked: chassis body off and frozen.");
                RvHatch.OnDriveStop();
            }
        }

        /// <summary>
        /// The local player leaves the chassis. The game puts them at the stock car's exit point, which lies inside the
        /// wider RV, a frame before the tick below freezes the body; the player's capsule then shoved the free chassis
        /// about 0.7 m sideways on every exit. The body is held still before the game moves the player.
        /// </summary>
        internal static void BeforeLocalExit(LandVehicle v)
        {
            if (_chassis == null || v == null || v.Pointer != _chassis.Pointer) return;
            Rigidbody rb = _chassis.Rb;
            if (rb == null) { Core.Log.Warning("[Mobile] exit: the chassis has no body to hold still."); return; }
            if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }
            rb.constraints = RigidbodyConstraints.FreezeAll;
            Core.Log.Msg("[Mobile] exit: chassis held still before the player is set down.");
        }

        private static int _ignoreFailures;

        /// <summary>The chassis' native pointer, for the physics patch that runs on every vehicle each physics step.</summary>
        internal static IntPtr ChassisPtr;

        // On a client the chassis is kinematic until that client drives it. When it turns dynamic, the game starts it at
        // the average speed it measured over the last 20 physics steps - from how far its transform moved, and the
        // chassis is placed under the RV with a jump. A fresh chassis then shoots off on its own.
        internal static void OnTurnedDynamic(LandVehicle v)
        {
            Rigidbody rb = v.Rb;
            if (rb == null || rb.isKinematic) return;
            float was = rb.velocity.magnitude;
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            Core.Log.Msg("[Mobile] the chassis turned dynamic here - its inherited " + (was * 3.6f).ToString("0.0") + " km/h set to rest.");
            // The wheel colliders came on in this same call, after the last ignore pass. The next watch tick is several
            // physics steps away, and one step with a suspension ray on the RV's floor already throws the RV.
            _ignored.Clear();
            int n = IgnoreChassis(true);
            _wheelsOn = WheelCollidersOn();
            RvRide.KeepClear(true);
            Core.Log.Msg("[Mobile] " + _wheelsOn + " wheel collider(s) on - " + n + " RV collider(s) ignore the chassis in the same step.");
        }

        private static int _wheelsOn;

        private static int WheelCollidersOn()
        {
            int n = 0;
            foreach (Collider c in _wheelColliders) if (c != null && c.enabled && c.gameObject.activeInHierarchy) n++;
            return n;
        }

        // Ignores set while a wheel collider was off do not hold once the vehicle switches it on: on a client that is when
        // it takes over the chassis. A wheel whose suspension ray meets the RV's floor lifts the body off the road.
        private static void ReIgnoreOnWheelSwap()
        {
            int on = WheelCollidersOn();
            if (on == _wheelsOn) return;
            _wheelsOn = on;
            _ignored.Clear();
            int n = IgnoreChassis(true);
            RvRide.KeepClear(true);
            Core.Log.Msg("[Mobile] " + on + " wheel collider(s) on now - " + n + " RV collider(s) ignore the chassis again.");
        }

        /// <summary>
        /// Every RV collider ignores the chassis' colliders, its wheels and the hull. Runs on each watch tick while
        /// driving and picks up what was switched on or placed since: an item built in the RV on the way, a door.
        /// Returns how many RV colliders were newly set.
        /// </summary>
        private static int IgnoreChassis(bool first)
        {
            int added = 0;
            try
            {
                foreach (CarriedPart p in Carried)
                {
                    if (p.T == null) continue;
                    foreach (Collider c in p.T.GetComponentsInChildren<Collider>(false))
                    {
                        if (c.isTrigger) continue;
                        if (!c.enabled) { _ignored.Remove(c.Pointer); continue; }
                        if (!_ignored.Add(c.Pointer)) continue;
                        foreach (Collider k in SolidChassisColliders())
                            if (k != null && k.enabled && k.gameObject.activeInHierarchy) Physics.IgnoreCollision(c, k, true);
                        added++;
                    }
                }
                _ignoreFailures = 0;
                if (added > 0 && !first) Core.Log.Msg("[Mobile] " + added + " more RV collider(s) ignore the chassis.");
            }
            catch (Exception e) { if (_ignoreFailures++ == 0) Core.Log.Error("[Mobile] RV colliders ignoring the chassis failed: " + e); }
            return added;
        }

        /// <summary>The chassis' solid colliders, its wheels and the hull: what the RV and its riders must not touch.</summary>
        internal static IEnumerable<Collider> SolidChassisColliders()
        {
            foreach (Collider c in _chassisColliders) yield return c;
            foreach (Collider c in _wheelColliders) yield return c;
            if (_hull != null) yield return _hull;
        }

        // The veeper's body and its bounding box sit inside the RV; parked, they are the invisible wall in the cabin.
        // Only the colliders the vehicle itself has switched on: the wheel meshes carry disabled colliders that reach
        // the road, and with them on the body rests on four blocks instead of its suspension.
        private static void CollectChassisColliders(LandVehicle chassis)
        {
            _chassisColliders.Clear();
            _wheelColliders.Clear();
            // A wheel's static collider stands in for its suspension while the body is kinematic, and the vehicle swaps
            // the two over when it starts simulating. On a client the chassis is kinematic when the RV attaches, so the
            // static ones are on then; collected, driving would switch them on under the live suspension.
            var wheelStatics = new HashSet<IntPtr>();
            // The components, not the vehicle's list: 0.4.7 calls that list wheels, later versions Wheels.
            foreach (Wheel w in chassis.GetComponentsInChildren<Wheel>(true))
                if (w.staticCollider != null) wheelStatics.Add(w.staticCollider.Pointer);
            int skipped = 0, statics = 0;
            foreach (Collider c in chassis.GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                if (c.TryCast<WheelCollider>() != null) { _wheelColliders.Add(c); continue; }
                if (wheelStatics.Contains(c.Pointer)) { statics++; continue; }
                if (!c.enabled || !c.gameObject.activeInHierarchy) { skipped++; continue; }
                _chassisColliders.Add(c);
            }
            Core.Log.Msg("[Mobile] chassis colliders: " + _chassisColliders.Count + " solid, " + skipped + " switched off by the vehicle and left off, "
                + statics + " wheel stand-in(s) left to the vehicle.");
        }

        private static void SetChassisColliders(bool on)
        {
            foreach (Collider c in _chassisColliders) if (c != null) c.enabled = on;
            if (_hull != null) _hull.enabled = on;
            if (_hitBox != null) _hitBox.enabled = on;
        }

        // The veeper is half the RV's size. While driving, a box the size of the RV body (lifted off the ground so it
        // does not drag) keeps the RV's front and sides out of walls and other cars.
        private static void BuildHull(LandVehicle chassis, Bounds homeBounds)
        {
            try
            {
                Quaternion invHome = Quaternion.Inverse(_homeRot);
                Vector3 min = Vector3.one * float.MaxValue, max = Vector3.one * float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = homeBounds.center + Vector3.Scale(homeBounds.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 local = invHome * (corner - _homePos);
                    min = Vector3.Min(min, local);
                    max = Vector3.Max(max, local);
                }
                // Keep the box well off the road. The RV is four times as long as the chassis, so a bottom close to the
                // ground scrapes at the slightest pitch or body roll: it brakes the RV and, in a turn, levers it over.
                float ground = WheelGroundY(chassis);
                min.y = Mathf.Max(min.y + 0.7f, ground + HullClearance);
                // The roof with its AC unit stands 4.4 m tall, and the town's traffic light arms hang at about 4 m; a full
                // height box stops dead under every crossing. The box ends below them, so the roof clips the arm instead.
                max.y = Mathf.Min(max.y, ground + HullTop);
                // The side steps and the awning reach past the body; the box keeps to the body's 3 m.
                float cx = (min.x + max.x) * 0.5f;
                min.x = Mathf.Max(min.x, cx - HullHalfWidth);
                max.x = Mathf.Min(max.x, cx + HullHalfWidth);
                var go = new GameObject("RVRepairVan_Hull");
                go.layer = chassis.gameObject.layer;
                go.transform.SetParent(chassis.transform, false);
                _hull = go.AddComponent<BoxCollider>();
                _hull.center = (min + max) * 0.5f;
                _hull.size = max - min;
                _hull.enabled = false;
                // Sound zones carry solid colliders on TransparentFX at about 3.5 m, out of reach of a normal car but
                // not of the RV's roof. They would stop it dead in the open.
                int fx = LayerMask.NameToLayer("TransparentFX");
                if (fx >= 0) _hull.excludeLayers = 1 << fx;
                else Core.Log.Warning("[Mobile] no TransparentFX layer - the RV may snag on sound zones.");
                Core.Log.Msg("[Mobile] hull " + _hull.size + " at " + _hull.center + ", " + (min.y - ground).ToString("0.00")
                    + " to " + (max.y - ground).ToString("0.00") + " m above the road.");
                BuildHitBox(chassis, new Vector3(min.x - HitBoxSide, ground + HitBoxClearance, min.z - HitBoxReach),
                    new Vector3(max.x + HitBoxSide, max.y, max.z + HitBoxReach));
            }
            catch (Exception e) { Core.Log.Warning("[Mobile] hull failed - the RV body can clip while driving: " + e.Message); }
        }

        // NPCs fall over through NPCMovement.CheckHit: a collider on the Ignore Raycast layer that names a LandVehicle,
        // above 10 km/h. The physics never delivers that call for the RV - the NPC layer ignores both Ignore Raycast and
        // Vehicle, and the NPC root carries no rigidbody - so HitPeople asks the physics who stands inside this box and
        // hands each one to CheckHit itself. The box covers the whole body down to just above the road, reaches a metre
        // past the hull's ends so it finds a person before the hull stops at them, and follows the chassis through the
        // vanilla VehicleHumanoidCollider, which also names the chassis as the vehicle.
        private static void BuildHitBox(LandVehicle chassis, Vector3 min, Vector3 max)
        {
            try
            {
                var go = new GameObject("RVRepairVan_HitBox");
                go.transform.SetPositionAndRotation(chassis.transform.position, chassis.transform.rotation);
                go.layer = LayerMask.NameToLayer("Ignore Raycast");
                _hitBox = go.AddComponent<BoxCollider>();
                _hitBox.isTrigger = true;
                _hitBox.center = (min + max) * 0.5f;
                _hitBox.size = max - min;
                _hitBox.enabled = false;
                if (DooDesch.Compat.GameCompat.Is048)
                {
                    // 0.4.8 has no VehicleHumanoidCollider: CheckHit finds the vehicle through GetComponentInParent, so the box
                    // rides on the chassis itself.
                    go.transform.SetParent(chassis.transform, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                }
#if !GAMEREFS048
                else AttachHumanoidCollider(go, chassis);
#endif
                Core.Log.Msg("[Mobile] hit box " + _hitBox.size + " at " + _hitBox.center + " knocks people over while driving.");
            }
            catch (Exception e) { Core.Log.Warning("[Mobile] hit box failed - the RV cannot knock people over: " + e.Message); }
        }

#if !GAMEREFS048
        // 0.4.7 only: the vanilla component follows the chassis and names it as the vehicle for CheckHit.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void AttachHumanoidCollider(GameObject go, LandVehicle chassis)
        {
            go.AddComponent<VehicleHumanoidCollider>().Vehicle = chassis;
        }
#endif

        private const float HitMinKmh = 10f;   // CheckHit's own threshold; below it the call does nothing
        private static int _npcMask = -1;
        private static readonly HashSet<IntPtr> _hitThisTick = new HashSet<IntPtr>();
        private static int _hitFailures;

        private static void HitPeople()
        {
            if (_hitBox == null || !_hitBox.enabled || Mathf.Abs(_chassis.Speed_Kmh) <= HitMinKmh) return;
            if (_npcMask < 0)
            {
                int npc = LayerMask.NameToLayer("NPC");
                if (npc < 0) { Core.Log.Warning("[Mobile] no NPC layer - the RV cannot knock people over."); _npcMask = 0; return; }
                _npcMask = 1 << npc;
            }
            if (_npcMask == 0) return;
            try
            {
                Transform t = _hitBox.transform;
                _hitThisTick.Clear();
                foreach (Collider c in Physics.OverlapBox(t.TransformPoint(_hitBox.center), _hitBox.size * 0.5f, t.rotation, _npcMask, QueryTriggerInteraction.Ignore))
                {
                    var npc = c.GetComponentInParent<Il2CppScheduleOne.NPCs.NPC>();
                    if (npc == null || npc.Movement == null || !_hitThisTick.Add(npc.Pointer)) continue;
                    if (npc.Avatar.Ragdolled) continue;
                    npc.Movement.CheckHit(_hitBox, c, false, t.position);
                    // CheckHit stamps the hit time when it counts a hit; a bump too slow to count only knocks the person down.
                    if (npc.Movement.TimeSinceHitByCar < 0.01f)
                        Core.Log.Msg("[Mobile] knocked over " + npc.ID + " at " + Mathf.Abs(_chassis.Speed_Kmh).ToString("0") + " km/h.");
                }
                _hitFailures = 0;
            }
            catch (Exception e) { if (_hitFailures++ == 0) Core.Log.Error("[Mobile] knocking people over failed: " + e); }
        }

        // Chassis-local height of the road under the wheels at rest.
        private static float WheelGroundY(LandVehicle chassis)
        {
            float ground = float.MaxValue;
            foreach (WheelCollider w in chassis.GetComponentsInChildren<WheelCollider>(true))
            {
                float s = RvWheels.Scale(w, chassis.transform);
                float y = chassis.transform.InverseTransformPoint(w.transform.TransformPoint(w.center)).y
                    - (w.suspensionDistance * w.suspensionSpring.targetPosition + w.radius) * s;
                ground = Mathf.Min(ground, y);
            }
            if (ground == float.MaxValue) { Core.Log.Warning("[Mobile] chassis has no wheels - hull height taken from the RV body only."); return 0f; }
            return ground;
        }

        // Player.EnterVehicle hangs a seated player's avatar under the vehicle's root, on every peer. Hiding the chassis
        // while someone sits in it would hide that body too, and it stays hidden after they get out.
        private static int HideChassisRenderers(LandVehicle chassis)
        {
            var avatars = new List<Transform>();
            var players = Player.PlayerList;
            if (players != null)
                foreach (Player p in players)
                    if (p != null && p.Avatar != null) avatars.Add(p.Avatar.transform);
            int hidden = 0, riders = 0;
            foreach (Renderer r in chassis.GetComponentsInChildren<Renderer>(true))
            {
                bool rider = false;
                foreach (Transform a in avatars) if (r.transform.IsChildOf(a)) { rider = true; break; }
                if (rider) { riders++; continue; }
                r.forceRenderingOff = true;
                hidden++;
            }
            if (riders > 0) Core.Log.Msg("[Mobile] " + riders + " renderer(s) of a seated player left visible on the chassis.");
            return hidden;
        }

        // --- the stock vehicle before the RV is on it (client) ------------------------------------------------

        // A client hears which vehicle is the chassis only after FishNet has spawned it, and finds it a few frames
        // later still. Until then the stock vehicle stands in the RV for everyone to see. A veeper that spawns on the
        // RV's spot is hidden right away; if the host never names it, it shows again.
        private const float ProvisionalSpotRadius = 3f, ProvisionalPatience = 10f;
        private static LandVehicle _provisional;
        private static float _provisionalAt;

        internal static void OnVehicleStartClient(LandVehicle v)
        {
            if (!NetworkBus.Online || NetworkBus.IsServer) return;   // the host puts the RV on in the call that spawns it
            if (v == null || _chassis != null) return;
            if (v.VehicleCode != ChassisCode || !RvUpgrades.Owned(RvUpgrade.Engine)) return;
            bool named = v.NetworkObject != null && v.NetworkObject.ObjectId == _wantedId;
            if (_model == null) Apply();
            Transform root = RVManager.Root;
            if (root == null || _model == null)
            {
                Core.Log.Warning("[Mobile] a veeper spawned, but the RV is not ready - it stays visible until the RV is on it.");
                return;
            }
            ComputeHome(root, _model);
            Vector3 d = v.transform.position - _homePos;
            d.y = 0f;
            if (!named && d.magnitude > ProvisionalSpotRadius) return;   // somebody's own van
            int hidden = HideChassisRenderers(v);
            _provisional = v;
            _provisionalAt = Time.time;
            Core.Log.Msg("[Mobile] a veeper spawned " + (named ? "as the named chassis" : "on the RV's spot") + " - " + hidden
                + " renderer(s) hidden until the RV is on it (frame " + Time.frameCount + ").");
        }

        // Watch tick: a hidden veeper the host has not named in time was not the chassis.
        private static void CheckProvisional()
        {
            if (_provisional == null || Time.time - _provisionalAt < ProvisionalPatience) return;
            LandVehicle v = _provisional;
            _provisional = null;
            try
            {
                if (v == null || v.transform == null) { Core.Log.Msg("[Mobile] the hidden veeper on the RV's spot is gone."); return; }
                if (v.NetworkObject != null && v.NetworkObject.ObjectId == _wantedId)
                {
                    Core.Log.Warning("[Mobile] the named chassis is still not under the RV after " + ProvisionalPatience + " s - it stays hidden.");
                    return;
                }
                foreach (Renderer r in v.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = false;
                Core.Log.Warning("[Mobile] the veeper on the RV's spot was not the chassis - shown again.");
            }
            catch (Exception e) { Core.Log.Error("[Mobile] showing a veeper again failed: " + e); }
        }

        private static void HideChassisExtras(LandVehicle chassis)
        {
            try
            {
                if (chassis.intObj != null) chassis.intObj.gameObject.SetActive(false);
                else Core.Log.Warning("[Mobile] chassis has no enter prompt to hide.");
                // 0.4.7 only: 0.4.8 has no humanoid collider container on the vehicle.
                var humanoid = DooDesch.Compat.GameCompat.Get<Component>(chassis, "HumanoidColliderContainer");
                if (humanoid != null) humanoid.gameObject.SetActive(false);
            }
            catch (Exception e) { Core.Log.Warning("[Mobile] hiding the chassis prompt failed: " + e.Message); }
        }

        // --- the local player -----------------------------------------------------------------------------

        private static Transform LocalPlayerTransform()
        {
            var pm = PlayerSingleton<PlayerMovement>.Instance;
            return pm != null ? pm.transform : null;
        }

        /// <summary>A point in the RV body, or within <paramref name="margin"/> metres of its sides, at standing height.</summary>
        internal static bool Inside(Vector3 world, float margin)
        {
            if (_chassis == null || _hull == null) return false;
            Vector3 local = _chassis.transform.InverseTransformPoint(world);
            Vector3 c = _hull.center, h = _hull.size * 0.5f;
            return Mathf.Abs(local.x - c.x) <= h.x + margin && Mathf.Abs(local.z - c.z) <= h.z + margin
                && local.y >= c.y - h.y - 1.2f && local.y <= c.y + h.y;
        }

        // Model-local spot in the cab, between the two chairs.
        private static readonly Vector3 CabStandLocal = new Vector3(-3.7f, 1.8f, -0.3f);

        // Vanilla drops a leaving player at the stock vehicle's door, which is inside the RV's wall. Stand them up in
        // the cab instead, between the chairs.
        private static IEnumerator PlaceInCabin()
        {
            yield return null;
            yield return null;
            if (_chassis == null || _model == null) yield break;
            Vector3 at = Ground(_model.TransformPoint(CabStandLocal));
            TeleportLocalPlayer(at, "into the cab");
            RvRide.KeepClear(true);
        }

        private static Vector3 Ground(Vector3 from)
        {
            int mask = ~(1 << LayerMask.NameToLayer("Player"));
            if (Physics.Raycast(from, Vector3.down, out RaycastHit hit, 4f, mask, QueryTriggerInteraction.Ignore))
                return hit.point + Vector3.up * 0.05f;
            Core.Log.Warning("[Mobile] no floor under " + from + " - placing the player there anyway.");
            return from;
        }

        // byFeet: 'at' is a floor point and the game lifts the body by half its height onto it. Otherwise 'at' is where
        // the player's transform goes.
        private static void TeleportLocalPlayer(Vector3 at, string why, bool byFeet = true)
        {
            var pm = PlayerSingleton<PlayerMovement>.Instance;
            if (pm == null) { Core.Log.Warning("[Mobile] no PlayerMovement - cannot move the player " + why + "."); return; }
            Vector3 from = pm.transform.position;
            pm.Teleport(at, byFeet);
            Core.Log.Msg("[Mobile] player moved " + why + " (" + at + (byFeet ? " at the feet" : "") + ", from " + from + " to " + pm.transform.position + ").");
        }

        // --- camera ---------------------------------------------------------------------------------------

        // The vehicle camera orbits the stock van's cameraOrigin and pulls in wherever a ray from there hits a wall,
        // which inside the RV body is right away. Lift the origin above the roof and back the camera off.
        private const float CameraLift = 3.5f, CameraLateral = 11f, CameraAboveOrigin = 3f;

        private static void RaiseCamera(LandVehicle chassis)
        {
            try
            {
                VehicleCamera cam = chassis.GetComponentInChildren<VehicleCamera>(true);
                if (cam == null) { Core.Log.Warning("[Mobile] chassis has no VehicleCamera - the camera stays inside the RV."); return; }
                if (cam.cameraOrigin != null) cam.cameraOrigin.localPosition += Vector3.up * CameraLift;
                // The camera sits at -forward of the VehicleCamera's own transform, which can face the other way than
                // the chassis. Flip the offset so the camera always trails the cab.
                cam.lateralOffset = Vector3.Dot(cam.transform.forward, chassis.transform.forward) >= 0f ? CameraLateral : -CameraLateral;
                // The camera must sit above the point it looks at. Looking up, its pitch reads as 350 degrees, and the
                // right-click orbit clamps that to 89 - straight above the roof.
                float originAbove = cam.cameraOrigin != null ? cam.cameraOrigin.position.y - cam.transform.position.y : 0f;
                cam.verticalOffset = Mathf.Max(0f, originAbove) + CameraAboveOrigin;
                Core.Log.Msg("[Mobile] camera " + Mathf.Abs(cam.lateralOffset) + " m behind, " + CameraAboveOrigin
                    + " m above its look point (origin " + originAbove.ToString("0.00") + " m over the camera mount).");
            }
            catch (Exception e) { Core.Log.Warning("[Mobile] camera adjust failed: " + e.Message); }
        }

        // --- static-batched parts -------------------------------------------------------------------------

        // 77 of the RV's renderers (wheels, windows, side panels) are static-batched: they draw from one combined
        // mesh baked in world space at the home spot, so moving their transform moves nothing. While the RV is on
        // the chassis, the originals are hidden and their slice of the combined mesh is drawn each frame with the
        // offset from home.
        private sealed class StaticPart
        {
            public Renderer Renderer;
            public Mesh Mesh;
            public Material[] Materials;
            public int FirstSubMesh, Layer;
            public Matrix4x4 HomeBase;
        }

        private static readonly List<StaticPart> _static = new List<StaticPart>();
        private static Matrix4x4 _modelHomeInverse;
        private static object _draw;

        private static int TakeStaticParts(Transform model)
        {
            _static.Clear();
            int skipped = 0, waiting = 0;
            // Hidden parts are taken too: a piece of furniture that is out now (the sink of the kitchen bench) is put back
            // later, and the redraw shows it once its renderer is on and its object active again.
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.forceRenderingOff || !r.isPartOfStaticBatch) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) waiting++;
                MeshRenderer mr = r.TryCast<MeshRenderer>();
                MeshFilter mf = r.GetComponent<MeshFilter>();
                Mesh mesh = mf != null ? mf.sharedMesh : null;
                if (mr == null || mesh == null) { skipped++; continue; }
                Transform batchRoot = r.staticBatchRootTransform;
                var mats = r.sharedMaterials;
                var part = new StaticPart
                {
                    Renderer = r,
                    Mesh = mesh,
                    Materials = new Material[mats.Length],
                    FirstSubMesh = mr.subMeshStartIndex,
                    Layer = r.gameObject.layer,
                    HomeBase = batchRoot != null ? batchRoot.localToWorldMatrix : Matrix4x4.identity,
                };
                for (int i = 0; i < mats.Length; i++) part.Materials[i] = mats[i];
                r.forceRenderingOff = true;
                _static.Add(part);
            }
            if (skipped > 0) Core.Log.Warning("[Mobile] " + skipped + " static part(s) without a MeshRenderer or mesh stay at home.");
            if (waiting > 0) Core.LogDebug("[Mobile] " + waiting + " of " + _static.Count + " static part(s) hidden for now; they show in the redraw once fitted.");
            if (_draw != null) MelonCoroutines.Stop(_draw);
            _draw = _static.Count > 0 ? MelonCoroutines.Start(DrawStaticParts()) : null;
            return _static.Count;
        }

        internal static bool Redrawn(Renderer r)
        {
            foreach (StaticPart p in _static)
                if (p.Renderer != null && p.Renderer.Pointer == r.Pointer) return true;
            return false;
        }

        private static IEnumerator DrawStaticParts()
        {
            int failures = 0, frame = 0;
            while (_static.Count > 0 && _model != null)
            {
                Matrix4x4 delta = _model.localToWorldMatrix * _modelHomeInverse;
                // The bodyshop paints the body through Chassis, which swaps the renderers' materials: the redraw
                // re-reads the painted parts' materials a few times a second, so a paint or its preview shows.
                bool repaint = ++frame % RepaintFrames == 0;
                foreach (StaticPart p in _static)
                {
                    // A part the interior took out or the garage camera opened up stays hidden in the redraw too.
                    if (p.Renderer == null || !p.Renderer.enabled || !p.Renderer.gameObject.activeInHierarchy) continue;
                    if (repaint && RvPaint.IsTarget(p.Renderer)) Reread(p);
                    Matrix4x4 m = delta * RvSteps.Offset(p.Renderer) * RvWheels.Spin(p.Renderer) * RvChassis.Offset(p.Renderer) * p.HomeBase;
                    for (int i = 0; i < p.Materials.Length; i++)
                    {
                        int sub = p.FirstSubMesh + i;
                        if (p.Materials[i] == null || sub >= p.Mesh.subMeshCount) continue;
                        try { Graphics.DrawMesh(p.Mesh, m, p.Materials[i], p.Layer, null, sub); }
                        catch (Exception e)
                        {
                            if (failures++ == 0) Core.Log.Error("[Mobile] drawing a static part failed: " + e.Message);
                        }
                    }
                }
                yield return null;
            }
            _draw = null;
        }

        private const int RepaintFrames = 10;

#if DEBUG
        /// <summary>Logs every redrawn see-through part with its mesh, bounds and material; 'occl' and 'queueN' switch occlusion culling and the glass render queue.</summary>
        internal static void DebugGlass(string mode)
        {
            Camera cam = Camera.main;
            Vector3 eye = cam != null ? cam.transform.position : Vector3.zero;
            if (mode == "occl" && cam != null)
            {
                cam.useOcclusionCulling = !cam.useOcclusionCulling;
                Core.Log.Msg("[Debug] glass: occlusion culling of " + cam.name + " now " + cam.useOcclusionCulling + ".");
                return;
            }
            if (mode == "flash" || mode == "flashoff")
            {
                // The phone's flashlight is switched by an input action; the console flips the same state.
                var phone = Il2CppScheduleOne.DevUtilities.PlayerSingleton<Il2CppScheduleOne.UI.Phone.Phone>.Instance;
                if (phone == null) { Core.Log.Warning("[Debug] glass: no phone."); return; }
                var prop = typeof(Il2CppScheduleOne.UI.Phone.Phone).GetProperty("FlashlightOn", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                var setter = prop != null ? prop.GetSetMethod(true) : null;
                if (setter == null) { Core.Log.Warning("[Debug] glass: Phone.FlashlightOn has no setter to call."); return; }
                setter.Invoke(phone, new object[] { mode == "flash" });
                Core.Log.Msg("[Debug] glass: phone flashlight " + (mode == "flash" ? "on" : "off") + ".");
                return;
            }
            if (mode == "lights")
            {
                // Every enabled light within 12 m of the camera: what shines on the glass.
                foreach (Light l in UnityEngine.Object.FindObjectsOfType<Light>())
                {
                    if (l == null || !l.isActiveAndEnabled || Vector3.Distance(l.transform.position, eye) > 12f) continue;
                    Core.Log.Msg("[Debug] glass: light '" + l.name + "' (" + PathOf(l.transform) + ") " + l.type + " range " + l.range.ToString("0.0") + " intensity " + l.intensity.ToString("0.00")
                        + " shadows " + l.shadows + " mask " + l.cullingMask + " at " + l.transform.position.ToString("F2") + " dist " + Vector3.Distance(l.transform.position, eye).ToString("0.0"));
                }
                return;
            }
            if (mode.StartsWith("queue"))
            {
                int q = int.TryParse(mode.Substring(5), out int v) ? v : 3000;
                foreach (StaticPart p in _static)
                    foreach (Material mat in p.Materials)
                        if (mat != null && mat.name.StartsWith("Rv glass")) mat.renderQueue = q;
                Core.Log.Msg("[Debug] glass: Rv glass render queue now " + q + ".");
                return;
            }
            if (_static.Count == 0 || _model == null) { Core.Log.Warning("[Debug] glass: no redrawn parts (RV at home or not spawned)."); return; }
            Matrix4x4 delta = _model.localToWorldMatrix * _modelHomeInverse;
            int shown = 0;
            foreach (StaticPart p in _static)
            {
                if (p.Renderer == null) continue;
                for (int i = 0; i < p.Materials.Length; i++)
                {
                    Material mat = p.Materials[i];
                    if (mat == null || mat.renderQueue < 2500) continue;
                    int sub = p.FirstSubMesh + i;
                    Matrix4x4 m = delta * RvSteps.Offset(p.Renderer) * RvWheels.Spin(p.Renderer) * RvChassis.Offset(p.Renderer) * p.HomeBase;
                    Bounds lb = p.Mesh.bounds;
                    Bounds wb = Transformed(lb, m);
                    Bounds sb = sub < p.Mesh.subMeshCount ? Transformed(p.Mesh.GetSubMesh(sub).bounds, m) : default;
                    Core.Log.Msg("[Debug] glass: " + p.Renderer.name + " mesh '" + p.Mesh.name + "' readable=" + p.Mesh.isReadable + " sub " + sub + "/" + p.Mesh.subMeshCount
                        + " mat '" + mat.name + "' shader '" + (mat.shader != null ? mat.shader.name : "-") + "' queue " + mat.renderQueue + " layer " + p.Layer);
                    Core.Log.Msg("[Debug] glass:   mesh bounds world " + wb.min.ToString("F2") + ".." + wb.max.ToString("F2") + " eye inside=" + wb.Contains(eye)
                        + " | submesh bounds world " + sb.min.ToString("F2") + ".." + sb.max.ToString("F2") + " | renderer bounds " + p.Renderer.bounds.min.ToString("F2") + ".." + p.Renderer.bounds.max.ToString("F2"));
                    shown++;
                }
            }
            Core.Log.Msg("[Debug] glass: " + shown + " see-through slice(s), eye " + eye.ToString("F2") + ", camera near " + (cam != null ? cam.nearClipPlane.ToString("F3") : "-") + ".");
        }

        private static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform up = t.parent; up != null; up = up.parent) p = up.name + "/" + p;
            return p;
        }

        private static Bounds Transformed(Bounds b, Matrix4x4 m)
        {
            Bounds r = default;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector3(b.center.x + ((i & 1) == 0 ? -b.extents.x : b.extents.x), b.center.y + ((i & 2) == 0 ? -b.extents.y : b.extents.y), b.center.z + ((i & 4) == 0 ? -b.extents.z : b.extents.z));
                Vector3 p = m.MultiplyPoint3x4(c);
                if (i == 0) r = new Bounds(p, Vector3.zero); else r.Encapsulate(p);
            }
            return r;
        }
#endif

        /// <summary>
        /// The matrix that takes a renderer's world bounds into the model's frame. A static-batched part keeps its bounds
        /// at the home spot while it is redrawn elsewhere, so its bounds go through the model's home matrix.
        /// </summary>
        internal static Matrix4x4 WorldToModel(Renderer r, Transform model)
        {
            if (r != null && _static.Count > 0 && r.isPartOfStaticBatch) return _modelHomeInverse;
            return model.worldToLocalMatrix;
        }

        /// <summary>
        /// A renderer's box in the model's frame. A world box of a turned RV is the box around the turned piece, so a thin
        /// wall measures metres thick when the RV stands at an angle; the mesh's own box through the piece's matrix keeps
        /// it thin. A static-batched piece has only the batch mesh, so its home-spot world box is used instead.
        /// </summary>
        internal static bool ModelBox(Renderer r, Transform model, out Bounds box)
        {
            box = default;
            if (r == null || model == null) return false;
            Matrix4x4 m;
            Vector3 c, e;
            var mf = r.isPartOfStaticBatch ? null : r.GetComponent<MeshFilter>();
            Mesh mesh = mf != null ? mf.sharedMesh : null;
            if (mesh != null)
            {
                Bounds lb = mesh.bounds;
                c = lb.center;
                e = lb.extents;
                m = model.worldToLocalMatrix * r.transform.localToWorldMatrix;
            }
            else
            {
                Bounds w = r.bounds;
                // A renderer without a mesh reports an empty box at the world origin.
                if (w.size.sqrMagnitude < 1e-6f) return false;
                c = w.center;
                e = w.extents;
                m = WorldToModel(r, model);
            }
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(c.x + ((i & 1) == 0 ? -e.x : e.x), c.y + ((i & 2) == 0 ? -e.y : e.y), c.z + ((i & 4) == 0 ? -e.z : e.z));
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (i == 0) box = new Bounds(p, Vector3.zero); else box.Encapsulate(p);
            }
            return true;
        }

        /// <summary>A redrawn static part picks up the materials its renderer has now (a lamp switched on or off).</summary>
        internal static void RefreshStatic(Renderer r)
        {
            if (r == null) return;
            foreach (StaticPart p in _static)
            {
                if (p.Renderer == null || p.Renderer.Pointer != r.Pointer) continue;
                Reread(p);
                return;
            }
        }

        private static void Reread(StaticPart p)
        {
            if (p.Renderer == null) return;
            var mats = p.Renderer.sharedMaterials;
            for (int i = 0; i < p.Materials.Length && i < mats.Length; i++) p.Materials[i] = mats[i];
        }

        private static void ReleaseStaticParts()
        {
            if (_draw != null) { MelonCoroutines.Stop(_draw); _draw = null; }
            int back = 0;
            foreach (StaticPart p in _static) if (p.Renderer != null) { p.Renderer.forceRenderingOff = false; back++; }
            if (back != _static.Count) Core.Log.Warning("[Mobile] " + (_static.Count - back) + " static part(s) gone before restore.");
            _static.Clear();
        }

        // The body from its solid colliders: the renderer bounds take in light volumes and LOD helpers and come out
        // twice the size of the RV.
        private static Bounds BodyBounds(Transform model)
        {
            bool any = false;
            Bounds b = new Bounds(model.position, Vector3.zero);
            Transform body = model.Find("rv") ?? model;
            foreach (Collider c in body.GetComponentsInChildren<Collider>(false))
            {
                if (!c.enabled || c.isTrigger) continue;
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
            if (!any) Core.Log.Warning("[Mobile] RV model has no solid collider - using its pivot.");
            return b;
        }

#if DEBUG
        // --- console --------------------------------------------------------------------------------------

        /// <summary>rvdrive: the same as using the wheel.</summary>
        internal static void DebugDrive() => OnWheel();

        /// <summary>rvdrive seat: the same as using the passenger chair.</summary>
        internal static void DebugSeat() => OnSeat();

        /// <summary>rvdrive board [x z]: stand the player on the RV floor at model-local x/z (default: the middle of the living area).</summary>
        internal static void DebugBoard(string[] args)
        {
            Transform model = _model != null ? _model : RVManager.Model;
            if (model == null) { Core.Log.Warning("[Mobile] board: RV model not found."); return; }
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var num = System.Globalization.NumberStyles.Float;
            float x = args.Length > 0 && float.TryParse(args[0], num, inv, out float a) ? a : 0f;
            float z = args.Length > 1 && float.TryParse(args[1], num, inv, out float b) ? b : -0.3f;
            TeleportLocalPlayer(Ground(model.TransformPoint(new Vector3(x, 1.8f, z))), "onto the RV floor at model-local x=" + x + " z=" + z);
        }

        /// <summary>rvdrive station [mix|pack]: use the first mixing or packaging station placed in the RV.</summary>
        internal static void DebugStation(string kind)
        {
            Transform root = RVManager.Root;
            RV rv = root != null ? root.GetComponent<RV>() : null;
            if (rv == null || rv.Container == null) { Core.Log.Warning("[Mobile] station: RV contents not found."); return; }
            if (kind == "mix")
            {
                var m = rv.Container.GetComponentInChildren<Il2CppScheduleOne.ObjectScripts.MixingStation>();
                if (m == null) { Core.Log.Warning("[Mobile] station: no mixing station in the RV - 'rvplace mixingstation' first."); return; }
                m.Interacted();
                Core.Log.Msg("[Mobile] station: using the mixing station at " + m.transform.position + ".");
                return;
            }
            var p = rv.Container.GetComponentInChildren<Il2CppScheduleOne.ObjectScripts.PackagingStation>();
            if (p == null) { Core.Log.Warning("[Mobile] station: no packaging station in the RV - 'rvplace packagingstation' first."); return; }
            if (kind == "fill")
            {
                var bags = Il2CppScheduleOne.Registry.GetItem("baggie")?.GetDefaultInstance(20);
                var weed = Il2CppScheduleOne.Registry.GetItem("ogkush")?.GetDefaultInstance(20);
                if (bags == null || weed == null) { Core.Log.Warning("[Mobile] station: baggie or ogkush not in the registry."); return; }
                p.PackagingSlot.SetStoredItem(bags);
                p.ProductSlot.SetStoredItem(weed);
                Core.Log.Msg("[Mobile] station: filled with 20 baggies and 20 OG Kush.");
                return;
            }
            if (kind == "task" || kind == "close")
            {
                var canvas = Singleton<Il2CppScheduleOne.UI.Stations.PackagingStationCanvas>.Instance;
                var tasks = Singleton<Il2CppScheduleOne.PlayerTasks.TaskManager>.Instance;
                if (canvas == null || tasks == null) { Core.Log.Warning("[Mobile] station: packaging canvas or task manager missing."); return; }
                if (kind == "task") { canvas.BeginButtonPressed(); Core.Log.Msg("[Mobile] station: begin pressed, task active=" + tasks.IsTaskActive + "."); return; }
                if (tasks.CurrentTask != null) tasks.CurrentTask.CancelTask();
                else if (canvas.IsOpen) canvas.Close();
                Core.Log.Msg("[Mobile] station: closed, task active=" + tasks.IsTaskActive + " canvas open=" + canvas.IsOpen + ".");
                return;
            }
            if (kind == "drift")
            {
                // How far each shown bag and bud sits from the spot the station puts it on, in metres.
                float worst = 0f;
                int n = 0;
                foreach (Transform a in p.PackagingAlignments) worst = Mathf.Max(worst, Drift(a, ref n));
                foreach (Transform a in p.ProductAlignments) worst = Mathf.Max(worst, Drift(a, ref n));
                Core.Log.Msg("[Mobile] station drift: " + n + " visual(s), worst " + worst.ToString("F3") + " m off its alignment.");
                return;
            }
            p.Interacted();
            Core.Log.Msg("[Mobile] station: using the packaging station at " + p.transform.position + ".");
        }

        private static float Drift(Transform alignment, ref int count)
        {
            float worst = 0f;
            if (alignment == null) return 0f;
            for (int i = 0; i < alignment.childCount; i++)
            {
                Transform c = alignment.GetChild(i);
                Rigidbody rb = c.GetComponent<Rigidbody>();
                float d = Vector3.Distance(c.position, alignment.position);
                float dRb = rb != null ? Vector3.Distance(rb.position, alignment.position) : 0f;
                worst = Mathf.Max(worst, Mathf.Max(d, dRb));
                if (count++ < 3)
                    Core.Log.Msg("[Mobile]   " + c.name + " transform " + d.ToString("F3") + " m, body " + dRb.ToString("F3") + " m"
                        + (rb != null ? " (kinematic=" + rb.isKinematic + " interpolation=" + rb.interpolation + ")" : " (no body)"));
            }
            return worst;
        }

        /// <summary>rvdrive wheel: stand the player in the cab and look at the wheel, so the real hover prompt shows.</summary>
        internal static void DebugWheelView()
        {
            var pc = PlayerSingleton<PlayerCamera>.Instance;
            var pm = PlayerSingleton<PlayerMovement>.Instance;
            if (pc == null || pm == null) { Core.Log.Warning("[Mobile] wheel view: no local player."); return; }
            Transform model = _model != null ? _model : RVManager.Model;
            if (_wheel == null || model == null) { Core.Log.Warning("[Mobile] wheel view: no wheel on the RV."); return; }
            pm.Teleport(model.TransformPoint(CabStandLocal), true);
            MelonCoroutines.Start(LookAtWheelLater(pc));
        }

        // The look direction is taken from the player's position, which the teleport only moves on a later frame.
        private static IEnumerator LookAtWheelLater(PlayerCamera pc)
        {
            yield return new WaitForSeconds(0.5f);
            if (_wheel == null || pc == null) { Core.Log.Warning("[Mobile] wheel view: wheel or camera gone before the look."); yield break; }
            Vector3 at = _wheel.transform.position;
            pc.LookAt(at, 0.1f);
            OnWheelHovered();
            Core.Log.Msg("[Mobile] wheel view: player in the cab, looking at " + at + " engine=" + RvUpgrades.Owned(RvUpgrade.Engine)
                + " message='" + _wheel.message + "' state=" + _wheel.interactionState);
        }

        /// <summary>rvdrive hovered: what the game's interaction manager is hovering right now.</summary>
        internal static void DebugHovered()
        {
            var im = Singleton<InteractionManager>.Instance;
            InteractableObject h = im != null ? im.HoveredInteractableObject : null;
            Core.Log.Msg("[Mobile] hovered: " + (h == null ? "nothing" : "'" + h.gameObject.name + "' message='" + h.message + "' state=" + h.interactionState));
        }

        /// <summary>rvdrive home: put the RV back on its spot now, wherever it is. Host only.</summary>
        internal static void DebugHome()
        {
            if (NetworkBus.Online && !NetworkBus.IsServer) { Core.Log.Warning("[Mobile] rvdrive home: host only."); return; }
            if (_chassis == null) { Core.Log.Msg("[Mobile] rvdrive home: the RV is home."); return; }
            if (_chassis.LocalPlayerIsInVehicle) _chassis.ExitVehicle();
            Detach();
        }

        /// <summary>rvdrive overlap: every collider on the chassis' body that touches an RV collider, and whether the pair is ignored.</summary>
        internal static void DebugOverlap(string tag)
        {
            if (_chassis == null) { Core.Log.Msg("[Mobile] overlap " + tag + ": no chassis."); return; }
            Rigidbody own = _chassis.Rb;
            var body = new List<Collider>();
            foreach (Collider c in _chassis.GetComponentsInChildren<Collider>(true))
                if (c.attachedRigidbody == own && c.enabled && c.gameObject.activeInHierarchy && !c.isTrigger && c.TryCast<WheelCollider>() == null) body.Add(c);
            int pairs = 0, live = 0;
            foreach (CarriedPart p in Carried)
            {
                if (p.T == null) continue;
                foreach (Collider r in p.T.GetComponentsInChildren<Collider>(false))
                {
                    if (!r.enabled || r.isTrigger) continue;
                    foreach (Collider b in body)
                    {
                        if (!Physics.ComputePenetration(r, r.transform.position, r.transform.rotation, b, b.transform.position, b.transform.rotation, out Vector3 dir, out float depth)) continue;
                        pairs++;
                        bool ignored = Physics.GetIgnoreCollision(r, b);
                        if (!ignored) live++;
                        if (!ignored || pairs <= 5)
                            Core.Log.Msg("[Mobile]   overlap '" + r.name + "' x '" + b.name + "' depth " + depth.ToString("F2") + " ignored=" + ignored);
                    }
                }
            }
            Core.Log.Msg("[Mobile] overlap " + tag + ": " + body.Count + " body collider(s), " + pairs + " overlapping pair(s), " + live + " not ignored.");
        }

        internal static string DebugState() =>
            "away=" + Away + " id=" + _chassisId + " driving=" + _driving + " homeKnown=" + _homeKnown
            + (_chassis != null ? " pos=" + _chassis.transform.position + " fromHome=" + Vector3.Distance(_chassis.transform.position, _homePos).ToString("0.0")
                + " angleToHome=" + Vector3.Angle(_chassis.transform.forward, _homeRot * Vector3.forward).ToString("0")
                + " occupants=" + _chassis.CurrentPlayerOccupancy + " driver=" + HasDriver(_chassis) + " localDriver=" + _chassis.LocalPlayerIsDriver
                + " localIn=" + _chassis.LocalPlayerIsInVehicle + " speed=" + _chassis.Speed_Kmh.ToString("0.0")
                + " constraints=" + (_chassis.Rb != null ? _chassis.Rb.constraints.ToString() : "no rb") : "")
            + (_wheel != null ? " wheel=" + _wheel.transform.position : " no wheel")
            + (_seat != null ? " seat=" + _seat.transform.position : " no seat")
            + " | " + RvRide.DebugState();
#endif
    }

    [HarmonyLib.HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.OnStartClient))]
    internal static class RvMobileSpawnPatch
    {
        private static void Postfix(LandVehicle __instance)
        {
            try { RvMobile.OnVehicleStartClient(__instance); }
            catch (Exception e) { Core.Log.Error("[Mobile] hiding a freshly spawned veeper failed: " + e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(LandVehicle), nameof(LandVehicle.OnLocalPlayerExit))]
    internal static class RvMobileExitPatch
    {
        private static void Prefix(LandVehicle __instance)
        {
            try { RvMobile.BeforeLocalExit(__instance); }
            catch (Exception e) { Core.Log.Error("[Mobile] holding the RV still for the exit failed - leaving it may shove it aside: " + e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ArrestNoticeScreen), nameof(ArrestNoticeScreen.Open))]
    internal static class RvArrestImpoundPatch
    {
        private static void Prefix(ArrestNoticeScreen __instance)
        {
            try { RvMobile.OnArrestImpound(__instance); }
            catch (Exception e) { Core.Log.Error("[Mobile] keeping the RV out of the impound failed - it may get stuck there: " + e); }
        }
    }
}
