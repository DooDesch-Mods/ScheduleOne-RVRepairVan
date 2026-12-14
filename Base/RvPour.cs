using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using Il2CppScheduleOne.StationFramework;
using Il2CppScheduleOne.Tools;
using Il2CppScheduleOne.Vehicles;
using UnityEngine;
#if DEBUG
using Il2CppScheduleOne.ObjectScripts;
using MelonLoader;
using RVRepairVan.Managers;
#endif

namespace RVRepairVan.Base
{
    /// <summary>
    /// Pouring at a station in an RV that stands tilted. A pourable (the beaker of a chemistry station, the bottles of a
    /// cauldron or lab oven) tips only as far as its joint lets it against the station, but the game starts the pour once
    /// the spout points far enough away from world up (<c>PourableModule.UpdatePouring</c>). On a level floor the
    /// beaker's joint limit lands within a degree of the pour angle. A station that leans with the parked RV moves that
    /// limit by the floor's tilt, and leaning the wrong way the beaker stops just short of pouring, so no cook can start.
    /// Here the pour angle is measured against the RV's up, as it would be with the RV at home.
    /// </summary>
    internal static class RvPour
    {
#if DEBUG
        /// <summary>rvpour vanilla: leave the game's pour angle alone, to show the pour it allows.</summary>
        internal static bool DebugVanilla;
#endif

        // Modules already reported, so the per-step path logs once per pourable.
        private static readonly HashSet<IntPtr> _noted = new HashSet<IntPtr>();
        private static bool _noPourPointNoted, _failedNoted;

        /// <summary>
        /// Before the game checks the pour: shift its pour angle by how much the RV's tilt changes the spout's angle from
        /// up, so the check reads as at home. Returns the angle to put back afterwards, or NaN when nothing was changed.
        /// </summary>
        internal static float Shift(PourableModule m)
        {
#if DEBUG
            if (DebugVanilla) return float.NaN;
#endif
            if (m == null) return float.NaN;
            // At home, off the RV, or with the RV standing as it does at home, the game's own check is right.
            if (!RvItemTilt.AwayFrame(m.transform, out Quaternion away)) return float.NaN;
            Transform pp = m.PourPoint;
            if (pp == null)
            {
                if (!_noPourPointNoted) { _noPourPointNoted = true; Core.Log.Warning("[Pour] '" + m.name + "' has no pour point - it pours as the game measures it."); }
                return float.NaN;
            }
            Vector3 f = pp.forward, rvUp = away * Vector3.up;
            float delta = Vector3.Angle(Vector3.up, f) - Vector3.Angle(rvUp, f);
            float original = m.AngleFromUpToPour;
            m.AngleFromUpToPour = original + delta;
            if (_noted.Add(m.Pointer))
                Core.Log.Msg("[Pour] '" + m.name + "' pours as at home on the tilted RV floor (floor tilt "
                    + Vector3.Angle(rvUp, Vector3.up).ToString("F1") + " deg, pour angle " + original.ToString("F1") + " deg against the RV).");
            return original;
        }

        internal static void Restore(PourableModule m, float original)
        {
            if (m != null && !float.IsNaN(original)) m.AngleFromUpToPour = original;
        }

        internal static void Failed(string what, Exception e)
        {
            if (_failedNoted) return;
            _failedNoted = true;
            Core.Log.Error("[Pour] " + what + " failed - a pour in the tilted RV may not start: " + e);
        }

        // --- the stream's hit ----------------------------------------------------------------------------------------
        //
        // A pour fills a vessel only while its particles hit a collider below a Fillable (PourableModule.ParticleCollision
        // through ParticleCollisionDetector.OnParticleCollision). Unity names the hit by the rigidbody the collider belongs
        // to. At home no rigidbody sits above a station's flask or bowl, so the hit names the vessel itself. Away the RV
        // rides on the chassis, and its contents ride as kinematic bodies of their own (RvMobile.OwnBody) or in the
        // chassis' body: the hit names that body ('RV Contents Container' or the chassis), no Fillable is found above it,
        // and the stream pours into nothing. Here such a hit is handed on as a hit on the Fillable the stream falls into.

#if DEBUG
        /// <summary>rvpour hit vanilla: leave the stream's hit as the game reports it.</summary>
        internal static bool DebugHitVanilla;
        /// <summary>Names the stream hit during a fill probe, with the vessel each was credited to.</summary>
        internal static readonly List<string> DebugHits = new List<string>();
#endif
        private const float StreamReach = 1.5f;     // how far below the spout a vessel still catches the stream
        private const float StreamMargin = 0.08f;   // sideways slack: the stream leaves the spout with some speed
        private static readonly HashSet<IntPtr> _hitNoted = new HashSet<IntPtr>();
        private static bool _missNoted;
        private static int _fillablesFrame = -1;
        private static List<Fillable> _fillables;

        /// <summary>
        /// The object a stream hit should name, or null to keep the game's. Only a hit that names a body the RV carries
        /// away from home, with no Fillable above it, is changed: it goes to the Fillable on the RV whose colliders lie
        /// under the spout, nearest first.
        /// </summary>
        internal static GameObject ResolveHit(Component detector, GameObject other)
        {
            if (detector == null || other == null) return null;
            LandVehicle chassis = RvMobile.Chassis;
            if (chassis == null || !other.transform.IsChildOf(chassis.transform) || other.GetComponent<Rigidbody>() == null
                || other.GetComponentInParent<Fillable>() != null)
            {
#if DEBUG
                Note("'" + (other.transform.parent != null ? other.transform.parent.name + "/" : "") + other.name + "' (kept"
                    + (other.GetComponentInParent<Fillable>() is Fillable kf ? ", fills '" + kf.name + "'" : ", no vessel") + ")");
#endif
                return null;
            }
#if DEBUG
            if (DebugHitVanilla) { Note("'" + other.name + "' (fix off, kept)"); return null; }
#endif
            Fillable f = FillableUnder(detector.transform, chassis.transform);
            if (f == null)
            {
                if (!_missNoted) { _missNoted = true; Core.Log.Msg("[Pour] a stream hit the RV at '" + other.name + "' with no vessel under the spout - nothing fills, as at home."); }
#if DEBUG
                Note("'" + other.name + "' (no vessel under the spout)");
#endif
                return null;
            }
            if (_hitNoted.Add(f.Pointer))
                Core.Log.Msg("[Pour] a stream hit the RV's body '" + other.name + "' - credited to '" + f.name + "' under the spout, as at home.");
#if DEBUG
            Note("'" + other.name + "' -> '" + f.name + "'");
#endif
            return f.gameObject;
        }

#if DEBUG
        private static void Note(string s)
        {
            if (_fillBeaker != null && !DebugHits.Contains(s)) DebugHits.Add(s);
        }
#endif

        // The Fillable on the RV that the spout's stream falls into: its colliders' bounds, widened by the margin, cover the
        // spout seen from above and lie below it within reach. The pourable's own Fillable (a beaker is both) is skipped.
        private static Fillable FillableUnder(Transform spout, Transform rv)
        {
            if (Time.frameCount != _fillablesFrame || _fillables == null)
            {
                _fillables = new List<Fillable>(rv.GetComponentsInChildren<Fillable>());
                _fillablesFrame = Time.frameCount;
            }
            PourableModule own = spout.GetComponentInParent<PourableModule>();
            Transform ownItem = own != null ? (own.GetComponentInParent<StationItem>() is StationItem si ? si.transform : own.transform) : null;
            Vector3 p = spout.position;
            Fillable best = null;
            float bestDrop = float.MaxValue;
            foreach (Fillable f in _fillables)
            {
                if (f == null || !f.isActiveAndEnabled) continue;
                if (ownItem != null && f.transform.IsChildOf(ownItem)) continue;
                if (spout.IsChildOf(f.transform)) continue;
                foreach (Collider c in f.GetComponentsInChildren<Collider>())
                {
                    if (c == null || !c.enabled) continue;
                    Bounds b = c.bounds;
                    if (p.x < b.min.x - StreamMargin || p.x > b.max.x + StreamMargin || p.z < b.min.z - StreamMargin || p.z > b.max.z + StreamMargin) continue;
                    float drop = p.y - b.max.y;
                    if (drop < -StreamMargin || drop > StreamReach) continue;
                    if (drop < bestDrop) { bestDrop = drop; best = f; }
                }
            }
            return best;
        }

#if DEBUG
        // --- rvpour tip: tips a chemistry station's beaker against its joint and records whether the game pours ---------

        private static Beaker _beaker;
        private static ChemistryStation _station;
        private static float _until, _flipAt, _level;
        private static float _maxWorld, _maxHome, _needHome, _limit;
        private static float _tiltMin, _tiltMax, _maxSpin, _minWorld, _minHome;
        private static int _steps, _pouring, _kinematic;

        /// <summary>
        /// rvpour tip [level] [seconds]: makes a beaker on the first chemistry station in the RV, fills it to the level
        /// (0..1), holds it lifted and tips it with a steady torque, half the time each way, the way a player pulls it
        /// against its joint. The game's own pour check runs on it; the result line says whether it poured.
        /// </summary>
        internal static void Tip(float level, float seconds)
        {
            Transform root = RVManager.Root;
            RV rv = root != null ? root.GetComponent<RV>() : null;
            if (rv == null || rv.Container == null) { Core.Log.Warning("[Pour] tip: RV contents not found."); return; }
            ChemistryStation st = rv.Container.GetComponentInChildren<ChemistryStation>();
            if (st == null) { Core.Log.Warning("[Pour] tip: no chemistry station in the RV - 'rvplace chemistrystation' first."); return; }
            if (_beaker != null) { UnityEngine.Object.Destroy(_beaker.gameObject); _beaker = null; Core.Log.Msg("[Pour] tip: the last test beaker removed."); }
            _station = st;
            _level = Mathf.Clamp01(level);
            Beaker b = st.CreateBeaker();
            if (b == null) { Core.Log.Warning("[Pour] tip: the station made no beaker."); return; }
            st.StaticBeaker.gameObject.SetActive(false);
            MelonCoroutines.Start(StartTip(b, seconds));
        }

        // The beaker's joint and constraint connect in Start, one frame after it is made.
        private static IEnumerator StartTip(Beaker b, float seconds)
        {
            yield return null;
            yield return null;
            if (b == null || b.WasCollected) { Core.Log.Warning("[Pour] tip: the beaker was gone before the tip."); yield break; }
            PourableModule p = b.Pourable;
            if (p == null) { Core.Log.Warning("[Pour] tip: the beaker has no pourable module."); yield break; }
            // What the cook's pour step does to the beaker.
            b.SetStatic(false);
            p.ActivateModule(b);
            b.Fillable.enabled = false;
            p.SetLiquidLevel(p.LiquidCapacity_L * _level);
            b.Draggable.Rb.useGravity = false;
            // The station's own colliders stop a beaker tipped in place; the measure is the joint against the pour angle.
            b.Draggable.Rb.detectCollisions = false;
            _beaker = b;
            _steps = _pouring = 0;
            _maxWorld = _maxHome = _maxSpin = 0f;
            _tiltMin = float.MaxValue; _tiltMax = float.MinValue; _kinematic = 0;
            _minWorld = _minHome = 180f;
            _until = Time.time + seconds;
            _flipAt = Time.time + seconds * 0.5f;
            Rigidbody rb = b.Draggable.Rb;
            ConfigurableJoint j = b.Joint;
            Core.Log.Msg("[Pour] tip: beaker on '" + _station.name + "' at level " + _level.ToString("F2") + ", tipping for " + seconds.ToString("F1") + " s. Body kinematic "
                + rb.isKinematic + ", constraints " + rb.constraints + ", angular drag " + rb.angularDrag.ToString("F1") + ", max spin " + rb.maxAngularVelocity.ToString("F1")
                + "; joint to '" + (j.connectedBody != null ? j.connectedBody.name : "<world>") + "', angular motion " + j.angularXMotion + "/" + j.angularYMotion + "/" + j.angularZMotion + ".");
        }

        /// <summary>Each physics step of a tip: hold the beaker lifted, push it over, record the game's pour state.</summary>
        internal static void FixedStep()
        {
            FillStep();
            Beaker b = _beaker;
            if (b == null) return;
            if (b.WasCollected || _station == null) { _beaker = null; Core.Log.Warning("[Pour] tip: beaker or station gone mid-tip."); return; }
            Rigidbody rb = b.Draggable.Rb;
            PourableModule p = b.Pourable;
            Vector3 rvUp = RvMobile.AwayRotation * Vector3.up;
            Vector3 hold = _station.BeakerAlignmentTransform.position + rvUp * 0.3f;
            rb.velocity = (hold - rb.position) * 10f;
            float sign = Time.time < _flipAt ? 1f : -1f;
            rb.AddTorque(b.transform.forward * (40f * sign), ForceMode.Acceleration);
            Vector3 f = p.PourPoint.forward;
            _maxWorld = Mathf.Max(_maxWorld, Vector3.Angle(Vector3.up, f));
            _maxHome = Mathf.Max(_maxHome, Vector3.Angle(rvUp, f));
            _minWorld = Mathf.Min(_minWorld, Vector3.Angle(Vector3.up, f));
            _minHome = Mathf.Min(_minHome, Vector3.Angle(rvUp, f));
            _needHome = p.AngleFromUpToPour;
            _limit = b.Joint.angularZLimit.limit;
            // Tilt of the beaker against its station, about the axis the joint lets it tip around.
            float tilt = Vector3.SignedAngle(_station.ItemContainer.up, Vector3.ProjectOnPlane(b.transform.up, b.transform.forward), b.transform.forward);
            _tiltMin = Mathf.Min(_tiltMin, tilt);
            _tiltMax = Mathf.Max(_tiltMax, tilt);
            _maxSpin = Mathf.Max(_maxSpin, rb.angularVelocity.magnitude);
            if (rb.isKinematic) _kinematic++;
            _steps++;
            if (p.IsPouring) _pouring++;
            if (Time.time < _until) return;

            Vector3 axis = b.transform.forward;
            // How far world up stands from the station's up within the plane the beaker tips in: the part of the
            // floor's slope that moves the pour.
            float lean = Vector3.SignedAngle(rvUp, Vector3.ProjectOnPlane(Vector3.up, axis), axis);
            Core.Log.Msg("[Pour] tip result: " + (_pouring > 0 ? "POURED" : "NO POUR") + " in " + _pouring + " of " + _steps + " step(s). Level "
                + _level.ToString("F2") + ", joint limit " + _limit.ToString("F1") + " deg, pour angle " + _needHome.ToString("F1")
                + " deg. Spout reached " + _maxWorld.ToString("F1") + " deg from world up, " + _maxHome.ToString("F1") + " deg from the RV's up. Floor tilt "
                + Vector3.Angle(rvUp, Vector3.up).ToString("F1") + " deg, " + lean.ToString("F1") + " deg of it in the beaker's tip plane. Fix "
                + (DebugVanilla ? "off" : "on") + ", chassis " + (RvMobile.Chassis != null ? "out" : "home") + ". Beaker tilted "
                + _tiltMin.ToString("F1") + ".." + _tiltMax.ToString("F1") + " deg against the station, spin up to " + _maxSpin.ToString("F1")
                + " rad/s, kinematic in " + _kinematic + " step(s). Spout low " + _minWorld.ToString("F1") + " deg from world up, "
                + _minHome.ToString("F1") + " deg from the RV's up. Station up " + Vector3.Angle(Vector3.up, _station.ItemContainer.up).ToString("F1")
                + " deg from world up, " + Vector3.Angle(rvUp, _station.ItemContainer.up).ToString("F1") + " from the RV's; anchor up "
                + (b.Joint.connectedBody != null ? Vector3.Angle(Vector3.up, b.Joint.connectedBody.transform.up).ToString("F1") + "/" + Vector3.Angle(rvUp, b.Joint.connectedBody.transform.up).ToString("F1") : "-")
                + "; chassis up " + (RvMobile.Chassis != null ? Vector3.Angle(Vector3.up, RvMobile.Chassis.transform.up).ToString("F1") : "-") + " deg.");
            UnityEngine.Object.Destroy(b.gameObject);
            _beaker = null;
            _station.StaticBeaker.gameObject.SetActive(true);
        }

        internal static void SetVanilla(bool on)
        {
            DebugVanilla = on;
            Core.Log.Msg("[Pour] fix " + (on ? "off - pours are measured against world up as in the unmodded game." : "on."));
        }

        internal static void SetHitVanilla(bool on)
        {
            DebugHitVanilla = on;
            Core.Log.Msg("[Pour] hit fix " + (on ? "off - a stream hit is kept as the game reports it." : "on."));
        }

        // --- rvpour fill: pours a beaker into a station vessel on the RV and measures what arrives ----------------------

        private static Beaker _fillBeaker;
        private static ChemistryStation _fillStation;
        private static Fillable _fillTarget;
        private static string _fillWhich;
        private static float _fillUntil, _fillBefore, _fillLevelBefore;
        private static bool _fillTargetWasEnabled, _fillFunnelWas, _fillLogged;
        private static float _fillStandPos = 1f;
        private static Quaternion _fillTilt;
        private static int _fillSteps, _fillPouring;

        /// <summary>
        /// rvpour fill [chem|mix] [seconds]: a beaker from the RV's chemistry station, filled, held tipped with its spout
        /// above the boiling flask (chem) or the mixing station's bowl (mix), for the given time. The game pours it; the
        /// result line says how much liquid the vessel received and what the stream hit.
        /// </summary>
        internal static void Fill(string which, float seconds)
        {
            Transform root = RVManager.Root;
            RV rv = root != null ? root.GetComponent<RV>() : null;
            if (rv == null || rv.Container == null) { Core.Log.Warning("[Pour] fill: RV contents not found."); return; }
            ChemistryStation st = rv.Container.GetComponentInChildren<ChemistryStation>();
            if (st == null) { Core.Log.Warning("[Pour] fill: no chemistry station in the RV - 'rvplace chemistrystation 90' first."); return; }
            Fillable target;
            if (which == "mix")
            {
                MixingStation ms = rv.Container.GetComponentInChildren<MixingStation>();
                if (ms == null) { Core.Log.Warning("[Pour] fill: no mixing station in the RV - 'rvplace mixingstation 90' first."); return; }
                target = ms.BowlFillable;
            }
            else { which = "chem"; target = st.BoilingFlask; }
            if (target == null) { Core.Log.Warning("[Pour] fill: the " + which + " station has no vessel to fill."); return; }
            if (_fillBeaker != null) { Core.Log.Warning("[Pour] fill: a fill already runs."); return; }
            Beaker b = st.CreateBeaker();
            if (b == null) { Core.Log.Warning("[Pour] fill: the station made no beaker."); return; }
            st.StaticBeaker.gameObject.SetActive(false);
            _fillStation = st; _fillTarget = target; _fillWhich = which;
            _fillTargetWasEnabled = target.FillableEnabled;
            target.FillableEnabled = true;
            if (which == "chem" && st.LabStand != null)
            {
                // The cook pours through the funnel with the flask lowered under it.
                _fillStandPos = st.LabStand.CurrentPosition;
                _fillFunnelWas = st.LabStand.FunnelEnabled;
                st.LabStand.FunnelEnabled = true;
                st.LabStand.SetPosition(0f);
            }
            _fillBefore = target.GetTotalLiquidVolume();
            DebugHits.Clear();
            MelonCoroutines.Start(StartFill(b, seconds));
        }

        private static IEnumerator StartFill(Beaker b, float seconds)
        {
            yield return null;
            yield return null;
            if (_fillWhich == "chem") yield return new WaitForSeconds(1.5f);   // the lab stand lowers the flask
            if (b == null || b.WasCollected) { Core.Log.Warning("[Pour] fill: the beaker was gone before the pour."); EndFill(); yield break; }
            PourableModule p = b.Pourable;
            if (p == null || p.PourPoint == null) { Core.Log.Warning("[Pour] fill: the beaker has no pourable module or spout."); UnityEngine.Object.Destroy(b.gameObject); EndFill(); yield break; }
            b.SetStatic(false);
            p.ActivateModule(b);
            b.Fillable.enabled = false;
            p.SetLiquidLevel(p.LiquidCapacity_L * 0.8f);
            Rigidbody rb = b.Draggable.Rb;
            rb.isKinematic = true;
            rb.detectCollisions = false;
            // Tip it about its own forward axis to the side that turns the spout furthest from up.
            Quaternion r0 = b.transform.rotation;
            Vector3 lf = Quaternion.Inverse(r0) * p.PourPoint.forward;
            Quaternion a = Quaternion.AngleAxis(125f, r0 * Vector3.forward), c = Quaternion.AngleAxis(-125f, r0 * Vector3.forward);
            _fillTilt = Vector3.Angle(Vector3.up, a * r0 * lf) >= Vector3.Angle(Vector3.up, c * r0 * lf) ? a : c;
            _fillTilt = Quaternion.Inverse(_fillStation.ItemContainer.rotation) * _fillTilt * r0;   // kept in the station's frame
            _fillLevelBefore = p.LiquidLevel;
            _fillSteps = _fillPouring = 0;
            _fillUntil = Time.time + seconds;
            _fillBeaker = b;
            Core.Log.Msg("[Pour] fill: beaker over '" + _fillTarget.name + "' (" + _fillWhich + ") for " + seconds.ToString("F1") + " s, vessel holds "
                + _fillBefore.ToString("F3") + " L, chassis " + (RvMobile.Chassis != null ? "out" : "home") + ", hit fix " + (DebugHitVanilla ? "off" : "on") + ".");
            string cols = "";
            foreach (Collider col in _fillTarget.GetComponentsInChildren<Collider>(true))
                cols += (cols.Length > 0 ? "; " : "") + "'" + col.name + "' " + (col.enabled && col.gameObject.activeInHierarchy ? "on" : "off") + (col.isTrigger ? " trigger" : "")
                    + " top " + col.bounds.max.y.ToString("F2") + " centre " + col.bounds.center.ToString("F2");
            LabStand ls = _fillStation.LabStand;
            Core.Log.Msg("[Pour] fill: vessel colliders " + (cols.Length > 0 ? cols : "none") + ". Lab stand at " + (ls != null ? ls.CurrentPosition.ToString("F2") : "-")
                + ", funnel " + (ls != null && ls.Funnel != null ? (ls.Funnel.gameObject.activeInHierarchy ? "out at " + ls.Funnel.position.ToString("F2") : "hidden") : "-")
                + ", spout forward " + p.PourPoint.forward.ToString("F2") + " before the tip.");
            _fillLogged = false;
        }

        /// <summary>Each physics step of a fill: hold the spout above the vessel, tipped.</summary>
        private static void FillStep()
        {
            Beaker b = _fillBeaker;
            if (b == null) return;
            if (b.WasCollected || _fillTarget == null || _fillStation == null) { _fillBeaker = null; Core.Log.Warning("[Pour] fill: beaker or vessel gone mid-pour."); EndFill(); return; }
            PourableModule p = b.Pourable;
            Bounds top = default;
            bool any = false;
            foreach (Collider col in _fillTarget.GetComponentsInChildren<Collider>())
            {
                if (col == null || !col.enabled) continue;
                if (!any) { top = col.bounds; any = true; } else top.Encapsulate(col.bounds);
            }
            Vector3 aim = any ? new Vector3(top.center.x, top.max.y + 0.15f, top.center.z) : _fillTarget.transform.position + Vector3.up * 0.3f;
            Transform funnel = _fillWhich == "chem" && _fillStation.LabStand != null ? _fillStation.LabStand.Funnel : null;
            if (funnel != null && funnel.gameObject.activeInHierarchy) aim = funnel.position + Vector3.up * 0.15f;
            b.transform.rotation = _fillStation.ItemContainer.rotation * _fillTilt;
            b.transform.position += aim - p.PourPoint.position;
            if (!_fillLogged)
            {
                _fillLogged = true;
                Core.Log.Msg("[Pour] fill: spout held at " + p.PourPoint.position.ToString("F2") + ", pointing " + p.PourPoint.forward.ToString("F2") + " ("
                    + Vector3.Angle(Vector3.up, p.PourPoint.forward).ToString("F0") + " deg from up), aimed " + (funnel != null && funnel.gameObject.activeInHierarchy ? "over the funnel" : "over the vessel") + ".");
            }
            _fillSteps++;
            if (p.IsPouring) _fillPouring++;
            if (Time.time < _fillUntil) return;
            float after = _fillTarget.GetTotalLiquidVolume();
            float got = after - _fillBefore;
            Core.Log.Msg("[Pour] fill result: " + (got > 0.0001f ? "FILLED" : "NOT FILLED") + " '" + _fillTarget.name + "' (" + _fillWhich + ") got "
                + got.ToString("F3") + " L, beaker " + _fillLevelBefore.ToString("F3") + " -> " + p.LiquidLevel.ToString("F3") + " L, pouring in " + _fillPouring + " of "
                + _fillSteps + " step(s). Hit fix " + (DebugHitVanilla ? "off" : "on") + ", chassis " + (RvMobile.Chassis != null ? "out" : "home")
                + ". Stream hits: " + (DebugHits.Count > 0 ? string.Join(", ", DebugHits) : "none") + ".");
            UnityEngine.Object.Destroy(b.gameObject);
            _fillBeaker = null;
            EndFill();
        }

        private static void EndFill()
        {
            if (_fillTarget != null) { _fillTarget.ResetContents(); _fillTarget.FillableEnabled = _fillTargetWasEnabled; }
            if (_fillStation != null)
            {
                _fillStation.StaticBeaker.gameObject.SetActive(true);
                if (_fillWhich == "chem" && _fillStation.LabStand != null) { _fillStation.LabStand.SetPosition(_fillStandPos); _fillStation.LabStand.FunnelEnabled = _fillFunnelWas; }
            }
            _fillTarget = null; _fillStation = null;
        }
#endif
    }

    [HarmonyPatch(typeof(ParticleCollisionDetector), nameof(ParticleCollisionDetector.OnParticleCollision))]
    internal static class RvPourHitPatch
    {
        private static bool Prefix(ParticleCollisionDetector __instance, GameObject other)
        {
            GameObject to;
            try { to = RvPour.ResolveHit(__instance, other); }
            catch (Exception e) { RvPour.Failed("finding the vessel under a stream in the RV", e); return true; }
            if (to == null) return true;
            if (__instance.onCollision != null) __instance.onCollision.Invoke(to);
            return false;
        }
    }

    [HarmonyPatch(typeof(PourableModule), "UpdatePouring")]
    internal static class RvPourPatch
    {
        private static void Prefix(PourableModule __instance, out float __state)
        {
            __state = float.NaN;
            try { __state = RvPour.Shift(__instance); }
            catch (Exception e) { RvPour.Failed("measuring a pour against the RV floor", e); }
        }

        private static void Postfix(PourableModule __instance, float __state)
        {
            try { RvPour.Restore(__instance, __state); }
            catch (Exception e) { RvPour.Failed("putting back a pour angle", e); }
        }
    }
}
