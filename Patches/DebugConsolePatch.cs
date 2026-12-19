#if DEBUG
using Hash.Api;
using System;
using HarmonyLib;
using Il2CppScheduleOne.Product.Packaging;            // PackagingDefinition

namespace RVRepairVan.Patches
{
    /// <summary>
    /// DEBUG-only test helper. Typing <c>rvtest</c> in the dev console drops a set of pre-packaged products at every
    /// quality into the inventory, so the Marco sample / quality-multiplier flow can be tested without manually
    /// equipping + setquality + packageproduct each one (packageproduct only works on the equipped-in-hand item).
    /// Usage: <c>rvtest</c> (jar OG Kush) or <c>rvtest &lt;packaging&gt; &lt;productId&gt;</c>. Compiled out of Release.
    ///
    /// Both Console.SubmitCommand overloads are patched (string + List&lt;string&gt;): the real console UI and
    /// scripted submitters call the string overload, but depending on build/config either overload may be the
    /// one whose managed prefix actually fires, so catching both is the reliable path (mirrors the Litterally /
    /// Siesta / Snitch / Hotline console patches). Dispatch dedupes per frame so a command with side effects
    /// (rvstage / rvtest) is never applied twice when both prefixes fire for a single submission.
    /// </summary>
    internal static class DebugConsolePatch
    {
        private static readonly EQuality[] Qualities =
            { EQuality.Trash, EQuality.Poor, EQuality.Standard, EQuality.Premium, EQuality.Heavenly };

        internal static bool TryHandle(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return Dispatch(raw.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        }

        internal static bool TryHandle(Il2CppSystem.Collections.Generic.List<string> args)
        {
            if (args == null || args.Count == 0) return false;
            string[] parts = new string[args.Count];
            for (int i = 0; i < args.Count; i++) parts[i] = args[i];
            return Dispatch(parts);
        }

        private static int _lastFrame = -1;
        private static string _lastSig = "";

        /// <summary>Returns true if the command was one of ours (and should be swallowed), false to let the game handle it.</summary>
        /// <summary>
        /// Put these words into the game's command list, so a terminal or an autocomplete can offer them.
        ///
        /// The prefix below answers them and nothing registers them, so no list can learn they exist. hash being
        /// absent makes every call a no-op, and the entry never dispatches - the prefix still runs the line.
        /// </summary>
        internal static void DeclareForTools()
        {
            foreach (string[] one in Listing) HashCommands.Add(one[0], one[1], one[2]);
        }

        private static readonly string[][] Listing =
        {
            new[] { "rvtest", "drop pre-packaged products at every dead drop", "rvtest jar ogkush" },
            new[] { "rvstage", "skip errands while testing - run on the host", "rvstage 3" },
            new[] { "rvdrops", "dump every dead drop: name, position, empty", "rvdrops" },
            new[] { "rvclear", "clear the staged test state", "rvclear" },
            new[] { "rvgiveclient", "hand the client its half of a co-op errand", "rvgiveclient" },
            new[] { "rvdiag", "what the questline thinks is going on", "rvdiag" },
            new[] { "rvquest", "both journal quests: every step with its state, title and marker", "rvquest" },
            new[] { "rvpref", "set a mod setting for this session, it is not saved", "rvpref RepairTakesADay true" },
            new[] { "rvjob", "finish Marco's day-long repair job now", "rvjob" },
            new[] { "rvcash", "change this player's cash, also on a co-op client where changecash does nothing", "rvcash 50000" },
            new[] { "rvgive", "put an item in this player's inventory, also on a co-op client where give does nothing", "rvgive rv_marco_package" },
            new[] { "rvpick", "fire one dialogue choice by its rvdiag index; 'open' starts the dialogue", "rvpick marco 3" },
            new[] { "rvghost", "aim at a floor point in the RV, then log why each build tile is red; 'pickup' lifts what stands on the second grid", "rvghost aim 0.5 -1" },
            new[] { "rvhold", "equip a hotbar slot, 'talk' locks equipping the way a conversation does", "rvhold 2 talk" },
            new[] { "rvreinject", "rebuild the quest objects after a reload", "rvreinject" },
            new[] { "rvprobe", "poke one step of the questline", "rvprobe" },
            new[] { "rvdeliver", "send a vanilla delivery to the RV dock (item, minutes until arrival)", "rvdeliver soil 5" },
            new[] { "rvupg", "the van's upgrades and what they cost", "rvupg" },
            new[] { "rvrepair", "repair the van right now", "rvrepair" },
            new[] { "rvbuy", "buy an upgrade without the money", "rvbuy" },
            new[] { "rvcam", "park the camera at a fixed view of the RV, 'rvcam off' to return", "rvcam side_n" },
            new[] { "rvwreck", "wreck the RV again and restart the questline", "rvwreck" },
            new[] { "rvparts", "list the children of an RV model node with their position", "rvparts rv/Main/Interior" },
            new[] { "rvtoggle", "switch one RV model node on or off", "rvtoggle rv/Main/Interior/Dash on" },
            new[] { "rvplace", "build an item on the RV floor", "rvplace plasticpot 0" },
            new[] { "rvcrew", "every RV employee: position, locker, pay, work issues", "rvcrew" },
            new[] { "rvassign", "give RV botanists a free RV locker and the RV pots", "rvassign" },
            new[] { "rvgrid", "extent of every RV build grid in the RV's frame; 'plan' shows where a floor fill would lay tiles now and how many behind a wall, 'tiles <item>' runs the build ghost's check on every tile", "rvgrid" },
            new[] { "rvstock", "fill the first RV storage rack with soil and seeds", "rvstock" },
            new[] { "rvreach", "for every RV pot and rack: is each access point in bounds and reachable by the crew", "rvreach" },
            new[] { "rvhands", "where the seated driver's hand bones sit against the steering wheel rim", "rvhands" },
            new[] { "rvmap", "the RV's map markers: which one shows, its text and icon; 'open' takes the phone out on the map, 'close' puts it away", "rvmap open" },
            new[] { "rvseat", "the cab chairs' cushion height along the seat and where the seated body's hips, knees and feet sit against it", "rvseat" },
            new[] { "rvpay", "put cash in every RV locker, the way a player pays the crew", "rvpay 500" },
            new[] { "rvpayrepair", "pay Marco for the repair the way his dialogue choice does", "rvpayrepair" },
            new[] { "rvdoor", "list the door scripts on and near the RV with the access a player gets; 'open' presses the handle", "rvdoor" },
            new[] { "rvbed", "list the RV bed's parts, colliders and every Bed script in the scene; 'use' presses it", "rvbed" },
            new[] { "rvsow","drop a seed into the first RV pot and log where it lands; 'elsewhere' uses a pot of another property", "rvsow" },
            new[] { "rvsave","where the RV's save intercom hangs; 'rvsave at x y z' moves it, 'rvsave use' presses it, 'rvsave probe' measures the wall gap, 'rvsave look [into along | off]' views it", "rvsave" },
            new[] { "rvegg", "the easter-egg props; 'look <prop>' parks the camera, 'at <prop> x y z' moves one, 'pizza x z' drops the pizza, 'wall' measures the wall gaps, 'garages' lists roofs", "rvegg look Book" },
            new[] { "rvbattery", "the RV's flat battery; 'dead' / 'fix' set it, 'age 4' makes the RV stand 4 days", "rvbattery age 4" },
            new[] { "rvthanks", "the line Marco says for the product in hand", "rvthanks" },
            new[] { "rvdrive", "use the RV's wheel (needs the engine upgrade); 'seat' the passenger chair, 'creator' skips the character creator, 'board' stands you in the RV, 'station pack|mix|fill|task|close|drift' uses, fills or measures a station, 'ride 10' logs the ride, 'arrest' arrests you, 'sleep' starts the night (host), 'marco' runs Marco's vehicle recovery, 'home' snaps it back, 'info' dumps state, 'gas 1 0' drives", "rvdrive" },
            new[] { "rvtilt", "how far each placed item in the RV leans against it; 'redo' sets every pose again, 'vanilla' toggles the fix, 'lean 8' rolls and 'pitch 8' pitches the parked RV", "rvtilt redo" },
            new[] { "rvpour", "tip a beaker on the RV's chemistry station against its joint and log whether the game pours; 'vanilla' toggles the fix; 'fill chem|mix 3' pours a beaker into the boiling flask or mixing bowl and logs what arrives, 'hit vanilla' toggles the stream fix", "rvpour fill chem 3" },
            new[] { "rvcook", "begin a cook on the RV's chemistry station and tip its pourable with played-in keys; logs tilt, contacts and pose writes", "rvcook tilt 1 4" },
            new[] { "rvcargo", "how the first loose body in the driving RV moves against it, per physics step and per frame; 'vanilla' toggles the fix, 'pin' holds it like a poured bag", "rvcargo probe 4" },
            new[] { "rvinterior", "the RV's furniture: unlocked, out, box and refit block per part; 'rvinterior bed' takes a part out or puts it back, 'all out|in' every part, 'renderers' lists whether each piece draws", "rvinterior bed" },
            new[] { "rvtuning", "the bodyshop tuning of the RV: what its save holds and what its chassis carries", "rvtuning" },
            new[] { "rvpaint", "the RV's outside paint: 'rvpaint' dumps every renderer and its materials, 'rvpaint FF0000,metallic' paints (host), 'rvpaint stock' takes it off, a trailing '2' means the trim", "rvpaint 2E6B3A,metallic" },
            new[] { "rvhatch", "the roof hatch; 'open' / 'close' set it, 'use' presses its prompt, 'look' stands you under it looking up", "rvhatch look" },
            new[] { "rvnav", "the RV's shell, floor and ground, and how the NavMesh and a police chase reach into it", "rvnav" },
            new[] { "rvharmony", "every method this mod patches; warns for a patch that is applied more than once", "rvharmony" },
        };

        // Host: switch furniture without the bodyshop. A part switched here counts as paid for.
        private static void Interior(string[] parts)
        {
            if (parts.Length < 2) { Base.RvInterior.DebugDump(); return; }
            if (RVRepairVan.Net.NetworkBus.Online && !RVRepairVan.Net.NetworkBus.IsServer) { Core.Log.Warning("[Debug] rvinterior: run it on the host."); return; }
            string what = parts[1].ToLowerInvariant();
            if (what == "renderers") { Base.RvInterior.DebugRenderers(); return; }
            if (what == "all")
            {
                bool outAll = parts.Length > 2 && parts[2].ToLowerInvariant() == "out";
                Base.RvInterior.HostSet(Base.RvInterior.AllParts, (outAll ? Base.RvInterior.AllParts : 0) | (Base.RvInterior.Removed & Base.RvInterior.GearOut),
                    "rvinterior all " + (outAll ? "out" : "in"));
                return;
            }
            foreach (var p in Base.RvInterior.Parts)
            {
                if (p.ToString().ToLowerInvariant() != what) continue;
                string blocked = Base.RvBuildGrid.RefitBlocked(p);
                if (blocked != null) { Core.Log.Warning("[Debug] rvinterior: " + p + " cannot go back - " + blocked); return; }
                Base.RvInterior.HostSet(Base.RvInterior.Unlocked | (int)p, Base.RvInterior.Removed ^ (int)p, "rvinterior " + what);
                return;
            }
            Core.Log.Warning("[Debug] rvinterior <" + string.Join("|", Array.ConvertAll(Base.RvInterior.Parts, x => x.ToString().ToLowerInvariant())) + "|all out|all in>");
        }

        private static bool Dispatch(string[] parts)
        {
            if (parts.Length == 0) return false;
            string cmd = parts[0].ToLower();
            if (cmd != "rvtest" && cmd != "rvstage" && cmd != "rvdrops" && cmd != "rvclear"
                && cmd != "rvgiveclient" && cmd != "rvdiag" && cmd != "rvquest" && cmd != "rvpref" && cmd != "rvjob" && cmd != "rvcash" && cmd != "rvgive" && cmd != "rvreinject" && cmd != "rvprobe"
                && cmd != "rvupg" && cmd != "rvrepair" && cmd != "rvbuy" && cmd != "rvcam" && cmd != "rvwreck"
                && cmd != "rvparts" && cmd != "rvtoggle" && cmd != "rvplace" && cmd != "rvcrew" && cmd != "rvassign" && cmd != "rvgrid" && cmd != "rvpay" && cmd != "rvstock" && cmd != "rvreach" && cmd != "rvhands" && cmd != "rvseat"
                && cmd != "rvpayrepair" && cmd != "rvpick" && cmd != "rvhold" && cmd != "rvdrive" && cmd != "rvmap" && cmd != "rvsave" && cmd != "rvsow" && cmd != "rvbed" && cmd != "rvdoor" && cmd != "rvghost" && cmd != "rvtilt" && cmd != "rvcargo" && cmd != "rvpour" && cmd != "rvcook"
                && cmd != "rvegg" && cmd != "rvbattery" && cmd != "rvthanks" && cmd != "rvharmony" && cmd != "rvinterior" && cmd != "rvpaint" && cmd != "rvtuning" && cmd != "rvdeliver" && cmd != "rvhatch" && cmd != "rvnav")
                return false;   // not ours - let the game handle it

            // Both overloads can fire for a single submission (the string body calls the List body), so run the
            // side effects once per identical command+frame and swallow the duplicate.
            string sig = string.Join(" ", parts);
            int frame = Time.frameCount;
            if (frame == _lastFrame && sig == _lastSig) return true;   // already handled this frame
            _lastFrame = frame; _lastSig = sig;

            try
            {
                switch (cmd)
                {
                    case "rvtest":
                        GiveTestProducts(parts.Length > 1 ? parts[1] : "jar", parts.Length > 2 ? parts[2] : "ogkush");
                        break;
                    case "rvstage":   // skip errands while testing - run ON THE HOST (it broadcasts to clients)
                        if (parts.Length > 1 && int.TryParse(parts[1], out int st)) RVRepairVan.Quests.Questline.DebugSetStage(st);
                        else Core.Log.Warning("[Debug] rvstage <n>  (1=Start 5=Referred 6=MarcoMet 7=ReadyToPay 8=Trusted 9=Paid). Run on the HOST.");
                        break;
                    case "rvdrops":   // dump every dead drop: name, position, empty? - to diagnose the pickup drop
                        DumpDrops();
                        break;
                    case "rvclear":   // wipe accumulated test crates/packages from ALL drops + re-reserve a fresh one
                        ClearErrandItems();
                        RVRepairVan.Quests.Questline.DebugResetErrandDrop();
                        break;
                    case "rvquest":   // dump both journal quests step by step
                        RVRepairVan.Quests.Questline.DebugQuests();
                        break;
                    case "rvpref":    // 'rvpref RepairTakesADay true' - a mod setting for this session
                        if (parts.Length > 2) RVRepairVan.Config.RVRepairVanPreferences.DebugSet(parts[1], parts[2]);
                        else Core.Log.Warning("[Debug] rvpref <entry> <value>");
                        break;
                    case "rvjob":     // Marco's day-long job is due at the next look at the clock
                        if (Base.RvRepairJob.JobRunning)
                        {
                            RVRepairVan.Persistence.RepairStateStore.SetRepairStartedAt(Math.Max(1, Base.RvRepairJob.NowMinutes() - Base.RvRepairJob.JobMinutes));
                            Core.Log.Msg("[Debug] rvjob: the job is due.");
                        }
                        else Core.Log.Warning("[Debug] rvjob: no job is running.");
                        break;
                    case "rvcash":    // the vanilla cash and item commands only run on the host
                        if (parts.Length > 1 && float.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cash))
                        {
                            S1API.Money.Money.ChangeCashBalance(cash, true, true);
                            Core.Log.Msg("[Debug] rvcash: changed by " + cash + ", now " + S1API.Money.Money.GetCashBalance() + ".");
                        }
                        else Core.Log.Warning("[Debug] rvcash <amount>");
                        break;
                    case "rvgive":
                        if (parts.Length > 1) GiveItem(parts[1]);
                        else Core.Log.Warning("[Debug] rvgive <item id>");
                        break;
                    case "rvdiag":    // dump the quest gate + every injected dialogue choice
                        RVRepairVan.Quests.Questline.DebugDiag();
                        break;
                    case "rvhold":    // equip hotbar slot n; 'rvhold n talk' then locks equipping like a conversation does
                        if (parts.Length > 1 && int.TryParse(parts[1], out int holdSlot)) Hold(holdSlot, parts.Length > 2 && parts[2] == "talk");
                        else Core.Log.Warning("[Debug] rvhold <slot 0-8> [talk]");
                        break;
                    case "rvpick":    // fire one dialogue choice by its rvdiag index: rvpick marco 3
                        if (parts.Length > 2 && parts[2].Equals("open", StringComparison.OrdinalIgnoreCase))
                            RVRepairVan.Quests.Questline.DebugOpen(parts[1].ToLowerInvariant());
                        else if (parts.Length > 2 && int.TryParse(parts[2], out int pick))
                            RVRepairVan.Quests.Questline.DebugPick(parts[1].ToLowerInvariant(), pick);
                        else Core.Log.Warning("[Debug] rvpick <donna|ming|marco> <index|open>  (index from rvdiag)");
                        break;
                    case "rvprobe":   // measure the RV property: idle points, capacity, docks, grids, NavMesh
                        RvProbe.Run();
                        break;
                    case "rvrepair":  // put the RV back together without paying Marco, so the build-outs are testable
                        if (RVRepairVan.Managers.RVManager.Repair())
                        {
                            RVRepairVan.Persistence.RepairStateStore.SetRepaired(true);
                            RVRepairVan.Persistence.RepairStateStore.SetRepairStartedAt(0);
                            Core.Log.Msg("[Debug] rvrepair: RV repaired and marked as paid for.");
                        }
                        else Core.Log.Warning("[Debug] rvrepair: repair call failed (is the RV loaded?).");
                        break;
                    case "rvbuy":     // exercise the REAL purchase path (money + cinematic), as Marco's choice does
                        if (parts.Length > 1 && int.TryParse(parts[1], out int bit))
                        {
                            float before = S1API.Money.Money.GetCashBalance();
                            RVRepairVan.Base.RvUpgrades.Buy((RVRepairVan.Base.RvUpgrade)bit);
                            Core.Log.Msg("[Debug] rvbuy " + bit + ": cash " + before + " -> " + S1API.Money.Money.GetCashBalance()
                                + ", mask=" + RVRepairVan.Base.RvUpgrades.Mask);
                        }
                        else Core.Log.Warning("[Debug] rvbuy <bit>  (2=WorkshopFloor 4=CrewQuarters 8=LoadingDock 16=Engine)");
                        break;
                    case "rvdeliver": // 'rvdeliver [item] [minutes]' - a vanilla delivery to the RV dock, as the phone app would send it
                        if (parts.Length > 2 && parts[1] == "guard") { Base.RvDeliveryDock.DebugGuardOff = parts[2] == "off"; Core.Log.Msg("[Debug] rvdeliver guard " + parts[2]); break; }
                        DeliverToRv(parts.Length > 1 ? parts[1] : "soil", parts.Length > 2 && int.TryParse(parts[2], out int dm) ? dm : 5);
                        break;
                    case "rvupg":     // 'rvupg' dumps the build-out state; 'rvupg <mask>' grants/revokes (host)
                        if (parts.Length > 1 && int.TryParse(parts[1], out int mask))
                            RVRepairVan.Base.RvUpgrades.DebugSetMask(mask);
                        else
                            RVRepairVan.Base.RvUpgrades.DebugDump();
                        break;
                    case "rvreinject":   // 'rvreinject degraded' exercises the no-container fallback (adds duplicates)
                        RVRepairVan.Quests.Questline.DebugReinject(parts.Length > 1 && parts[1].ToLower() == "degraded");
                        break;
                    case "rvdrive":   // 'rvdrive' = use the wheel, 'home' snaps back, 'info' dumps, 'look', 'exit', 'gas', 'wheel', 'hovered'
                        if (parts.Length > 1 && parts[1].ToLower() == "home") Base.RvMobile.DebugHome();
                        else if (parts.Length > 1 && parts[1].ToLower() == "info") Base.RvDrive.Info();
                        else if (parts.Length > 1 && parts[1].ToLower() == "lights") Base.RvDrive.Lights();
                        else if (parts.Length > 1 && parts[1].ToLower() == "rec") Base.RvDrive.Rec(parts.Length > 2 ? parts[2..] : Array.Empty<string>());
                        else if (parts.Length > 1 && parts[1].ToLower() == "exitwatch") Base.RvDrive.ExitWatch(parts.Length > 2 ? parts[2] : "");
                        else if (parts.Length > 1 && parts[1].ToLower() == "tp") Base.RvDrive.Tp(parts.Length > 2 ? parts[2..] : Array.Empty<string>());
                        else if (parts.Length > 1 && parts[1].ToLower() == "hull") Base.RvDrive.HullToggle(parts.Length > 2 ? parts[2].ToLower() : "");
                        else if (parts.Length > 1 && parts[1].ToLower() == "stat") { Base.RvDrive.Stat(parts.Length > 2 ? parts[2] : "-"); Base.RvWheels.Report(); }
                        else if (parts.Length > 1 && parts[1].ToLower() == "probe") Base.RvDrive.Probe();
                        else if (parts.Length > 1 && parts[1].ToLower() == "overlap") Base.RvMobile.DebugOverlap("now");
                        else if (parts.Length > 1 && parts[1].ToLower() == "look") Base.RvDrive.Look(parts.Length > 2 && parts[2].ToLower() == "off", parts.Length > 2 && parts[2].ToLower() == "rear");
                        else if (parts.Length > 3 && parts[1].ToLower() == "lamps" && parts[2].ToLower() == "inside") Base.RvLights.SwitchInside(parts[3].ToLower() == "on");
                        else if (parts.Length > 2 && parts[1].ToLower() == "lamps") Base.RvLights.Force(parts[2].ToLower());
                        else if (parts.Length > 2 && parts[1].ToLower() == "cam") Base.RvCamera.Debug(parts[2].ToLower());
                        else if (parts.Length > 1 && parts[1].ToLower() == "exit") Base.RvDrive.Exit();
                        else if (parts.Length > 1 && parts[1].ToLower() == "wheel") Base.RvMobile.DebugWheelView();
                        else if (parts.Length > 1 && parts[1].ToLower() == "hovered") Base.RvMobile.DebugHovered();
                        else if (parts.Length > 1 && parts[1].ToLower() == "seat") Base.RvMobile.DebugSeat();
                        else if (parts.Length > 1 && parts[1].ToLower() == "arrest")
                        {
                            // The police arrest, without a chase: the arrest notice then takes the last driven vehicle to the impound.
                            var me = Il2CppScheduleOne.PlayerScripts.Player.Local;
                            if (me == null) Core.Log.Warning("[Debug] arrest: no local player.");
                            else { me.Arrest_Server(); Core.Log.Msg("[Debug] arrest: the local player is arrested."); }
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "sleep")
                        {
                            // The night as the game runs it once every player is ready, wherever they are: a driver who
                            // pressed Sleep earlier and walked off stays ready, so the night can start at the wheel.
                            var sc = Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.GameTime.SleepController>.Instance;
                            if (sc == null) Core.Log.Warning("[Debug] sleep: no SleepController.");
                            else if (!Il2CppFishNet.InstanceFinder.IsServer) Core.Log.Warning("[Debug] sleep: host only.");
                            else { sc.StartSleep(); Core.Log.Msg("[Debug] sleep: the night starts now."); }
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "marco")
                        {
                            // Marco's "My vehicle is stuck" choice, without the conversation.
                            var marco = UnityEngine.Object.FindObjectOfType<Il2CppScheduleOne.NPCs.CharacterClasses.Marco>();
                            var me = Il2CppScheduleOne.PlayerScripts.Player.Local;
                            if (marco == null) Core.Log.Warning("[Debug] marco: Marco is not in the scene.");
                            else if (me == null || me.LastDrivenVehicle == null) Core.Log.Warning("[Debug] marco: no last driven vehicle.");
                            else
                            {
                                Core.Log.Msg("[Debug] marco: recovering " + me.LastDrivenVehicle.name + " from " + me.LastDrivenVehicle.transform.position.ToString("F1") + ".");
                                marco.RecoverVehicle();
                                Core.Log.Msg("[Debug] marco: the vehicle now stands at " + me.LastDrivenVehicle.transform.position.ToString("F1") + ".");
                            }
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "choices")
                        {
                            // Marco's shown choices as the dialogue canvas asks for them: valid, or greyed out with the reason.
                            var marco = UnityEngine.Object.FindObjectOfType<Il2CppScheduleOne.NPCs.CharacterClasses.Marco>();
                            var dc = marco != null ? marco.GetComponentInChildren<Il2CppScheduleOne.Dialogue.DialogueController>() : null;
                            var shown = dc != null ? dc._shownChoices : null;
                            if (shown == null || shown.Count == 0) Core.Log.Warning("[Debug] choices: no Marco conversation with choices is open.");
                            else
                                for (int i = 0; i < shown.Count; i++)
                                {
                                    bool ok = dc.CheckChoice("GENERIC_CHOICE_" + i, out string reason);
                                    Core.Log.Msg("[Debug] choices: '" + shown[i].ChoiceText + "' valid=" + ok + (ok ? "" : " reason='" + reason + "'"));
                                }
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "marcorv")
                        {
                            // Marco's "My RV is stuck" choice, without the conversation.
                            var rv = Base.RvMobile.Chassis;
                            Core.Log.Msg("[Debug] marcorv: choice visible=" + Garage.RvRecovery.ChoiceVisible() + ", RV at " + (rv != null ? rv.transform.position.ToString("F1") : "none") + ".");
                            Garage.RvRecovery.OnChoiceChosen();
                            Core.Log.Msg("[Debug] marcorv: the RV now stands at " + (rv != null ? rv.transform.position.ToString("F1") : "none") + ".");
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "glass")
                        {
                            // The redrawn see-through parts: their mesh, bounds and material.
                            Base.RvMobile.DebugGlass(parts.Length > 2 ? parts[2].ToLower() : "");
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "creator")
                        {
                            // A joining test client without saved looks starts in the character creator; finish it with the defaults.
                            var cc = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.CharacterCreator.CharacterCreator>.Instance;
                            if (cc == null || !cc.IsOpen) Core.Log.Msg("[Debug] creator: not open.");
                            else { cc.Done(); Core.Log.Msg("[Debug] creator: done with the default looks."); }
                        }
                        else if (parts.Length > 1 && parts[1].ToLower() == "board") Base.RvMobile.DebugBoard(parts.Length > 2 ? parts[2..] : Array.Empty<string>());
                        else if (parts.Length > 1 && parts[1].ToLower() == "station") Base.RvMobile.DebugStation(parts.Length > 2 ? parts[2].ToLower() : "pack");
                        else if (parts.Length > 1 && parts[1].ToLower() == "ride") Base.RvRide.DebugWatch(parts.Length > 2 ? parts[2] : "");
                        else if (parts.Length > 1 && parts[1].ToLower() == "pose") Base.RvRide.DebugPose();
                        else if (parts.Length > 1 && parts[1].ToLower() == "npc") Base.RvDrive.Npc(parts.Length > 2 ? parts[2].ToLower() : "");
                        else if (parts.Length > 2 && parts[1].ToLower() == "steps") Base.RvSteps.SetIn(parts[2].ToLower() == "in");
                        else if (parts.Length > 2 && parts[1].ToLower() == "gas") Base.RvDrive.Gas(parts[2].ToLower(), parts.Length > 3 ? parts[3] : "0");
                        else Base.RvMobile.DebugDrive();
                        break;
                    case "rvthanks":  // the line Marco says for the product in hand
                        RVRepairVan.Quests.Questline.DebugThanks();
                        break;
                    case "rvbattery": // flat battery: report; 'dead' / 'fix'; 'age N' = the RV stood N days
                        Base.RvBattery.DebugCmd(parts.Length > 1 ? parts[1..] : Array.Empty<string>());
                        break;
                    case "rvegg":     // the easter-egg props: report; 'at <prop> x y z [ox oy oz ux uy uz]'; 'pizza x z [yaw]'; 'probe'; 'rebuild'
                        Base.RvEasterEggs.DebugCmd(parts.Length > 1 ? parts[1..] : Array.Empty<string>());
                        break;
                    case "rvsave":    // report the save intercom; 'rvsave at x y z [fx fy fz]' moves it (rv/Main space)
                        Base.RvSavePoint.DebugCmd(parts.Length > 1 ? parts[1..] : Array.Empty<string>());
                        break;
                    case "rvcam":     // fixed camera views around and inside the RV, for screenshot rounds
                        if (parts.Length > 7 && parts[1].ToLower() == "at") RvCamAt(parts);
                        else RvCam(parts.Length > 1 ? parts[1].ToLower() : "");
                        break;
                    case "rvwreck":   // back to a wrecked RV and quest stage Started, to replay the questline
                        // 'rvwreck game' wrecks it the way the tutorial quest does while a save loads, and keeps the
                        // paid repair, so the restore watcher has to bring it back.
                        if (parts.Length > 1 && parts[1].ToLower() == "game")
                        {
                            if (RVRepairVan.Managers.RVManager.Destroy()) Core.Log.Msg("[Debug] rvwreck game: RV wrecked, the paid repair is kept.");
                            else Core.Log.Warning("[Debug] rvwreck game: destroy call failed (is the RV loaded?).");
                            break;
                        }
                        if (RVRepairVan.Managers.RVManager.Destroy())
                        {
                            RVRepairVan.Persistence.RepairStateStore.SetRepaired(false);
                            RVRepairVan.Quests.Questline.DebugSetStage(1);
                            Core.Log.Msg("[Debug] rvwreck: RV wrecked, stage -> Started.");
                        }
                        else Core.Log.Warning("[Debug] rvwreck: destroy call failed (is the RV loaded?).");
                        break;
                    case "rvinterior": Interior(parts); break;
                    case "rvpaint":
                        if (parts.Length < 2) Base.RvPaint.DebugDump();
                        else if (parts[1] == "dump") Base.RvStripes.DebugDumpTexture(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "rv_main.ppm"));
                        else if (parts[1] == "stripes" && parts.Length > 2 && int.TryParse(parts[2], out int threshold)) { Base.RvStripes.DebugRebuild(threshold); Base.RvPaint.Show(); }
                        else if (RVRepairVan.Net.NetworkBus.Online && !RVRepairVan.Net.NetworkBus.IsServer) Core.Log.Warning("[Debug] rvpaint: run it on the host.");
                        else Base.RvPaint.HostSet(Base.RvPaint.Normalize(parts[1]), "rvpaint", parts.Length > 2 && parts[2] == "2");
                        break;
                    case "rvtuning": Base.RvTuning.DebugDump(); break;
                    case "rvparts":  RvDevTools.Parts(string.Join(" ", parts, 1, parts.Length - 1)); break;
                    case "rvtoggle":
                        // Node names carry spaces ("Chair (1)"), so the path is every word after the command and only a
                        // trailing on/off is read as the switch.
                        if (parts.Length > 1)
                        {
                            string last = parts[parts.Length - 1].ToLower();
                            bool hasState = parts.Length > 2 && (last == "on" || last == "off");
                            RvDevTools.Toggle(string.Join(" ", parts, 1, parts.Length - (hasState ? 2 : 1)), hasState ? last : "");
                        }
                        else Core.Log.Warning("[Debug] rvtoggle <path under the RV model> [on|off]");
                        break;
                    case "rvplace":
                        if (parts.Length > 1) RvDevTools.Place(parts[1].ToLower(), parts.Length > 2 && int.TryParse(parts[2], out int rot) ? rot : 0,
                            parts.Length > 3 && int.TryParse(parts[3], out int onGrid) ? onGrid : -1);
                        else Core.Log.Warning("[Debug] rvplace <itemId> [rotation] [grid index]");
                        break;
                    case "rvcrew":   RvDevTools.Crew(); break;
                    case "rvassign": RvDevTools.Assign(); break;
                    case "rvgrid":   if (parts.Length > 1 && parts[1] == "tiles") RvDevTools.TileCheck(parts.Length > 2 ? parts[2] : "plasticpot"); else if (parts.Length > 1 && parts[1] == "scan") RvDevTools.ScanCabin(); else if (parts.Length > 1 && parts[1] == "plan") Base.RvBuildGrid.DebugPlan(); else RvDevTools.GridExtent(); break;
                    case "rvtilt":   // how far placed items lean against the RV floor; 'redo' sets every pose again, 'vanilla' toggles the fix
                        if (parts.Length > 1 && parts[1] == "vanilla")
                        {
                            Base.RvItemTilt.DebugVanilla = !Base.RvItemTilt.DebugVanilla;
                            Core.Log.Msg("[Tilt] fix " + (Base.RvItemTilt.DebugVanilla ? "off - the game's own pose stays" : "on") + ".");
                        }
                        else if (parts.Length > 2 && (parts[1] == "lean" || parts[1] == "pitch") && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float deg))
                            Base.RvItemTilt.Lean(deg, parts[1] == "pitch");
                        else Base.RvItemTilt.Report(parts.Length > 1 && parts[1] == "redo");
                        break;
                    case "rvpour":   // 'rvpour tip [level] [seconds]' tips the RV chemistry station's beaker, 'vanilla' toggles the fix
                        if (parts.Length > 1 && parts[1] == "vanilla") { Base.RvPour.SetVanilla(!Base.RvPour.DebugVanilla); break; }
                        if (parts.Length > 2 && parts[1] == "hit" && parts[2] == "vanilla") { Base.RvPour.SetHitVanilla(!Base.RvPour.DebugHitVanilla); break; }
                        if (parts.Length > 1 && parts[1] == "fill")
                        {
                            Base.RvPour.Fill(parts.Length > 2 ? parts[2].ToLower() : "chem",
                                parts.Length > 3 && float.TryParse(parts[3], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fs) ? fs : 3f);
                            break;
                        }
                        {
                            var inv = System.Globalization.CultureInfo.InvariantCulture;
                            var num = System.Globalization.NumberStyles.Float;
                            float lv = parts.Length > 2 && float.TryParse(parts[2], num, inv, out float l) ? l : 0.9f;
                            float secs = parts.Length > 3 && float.TryParse(parts[3], num, inv, out float s) ? s : 3f;
                            if (parts.Length > 1 && parts[1] == "tip") Base.RvPour.Tip(lv, secs);
                            else Core.Log.Warning("[Debug] rvpour tip [level 0..1] [seconds] | rvpour vanilla");
                        }
                        break;
                    case "rvcook":   // 'rvcook start' begins a cook on the RV station, 'rvcook tilt [1|-1] [seconds]' tips its pourable, 'rvcook stop'
                        {
                            var inv = System.Globalization.CultureInfo.InvariantCulture;
                            var num = System.Globalization.NumberStyles.Float;
                            string sub = parts.Length > 1 ? parts[1] : "";
                            if (sub == "start") Base.RvCookProbe.Start();
                            else if (sub == "tilt")
                                Base.RvCookProbe.Tilt(parts.Length > 2 && float.TryParse(parts[2], num, inv, out float dir) ? dir : 1f,
                                    parts.Length > 3 && float.TryParse(parts[3], num, inv, out float s) ? s : 4f,
                                    parts.Length > 4 && parts[4] == "nointerp");
                            else if (sub == "stop") Base.RvCookProbe.Stop();
                            else Core.Log.Warning("[Debug] rvcook start | rvcook tilt [1|-1] [seconds] [nointerp] | rvcook stop");
                        }
                        break;
                    case "rvcargo":  // how a loose body in the driving RV moves against it; 'rvcargo probe 4'
                        if (parts.Length > 1 && parts[1] == "vanilla") { Base.RvCargo.SetVanilla(!Base.RvCargo.DebugVanilla); break; }
                        if (parts.Length > 1 && parts[1] == "pin") { Base.RvCargo.Pin(); break; }
                        Base.RvCargo.Probe(parts.Length > 2 && float.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float cs) ? cs : 4f);
                        break;
                    case "rvghost":  RvDevTools.Ghost(parts); break;   // 'rvghost aim <x> <z>' looks at a floor point, 'rvghost' explains the build ghost
                    case "rvstock":  RvDevTools.Stock(); break;
                    case "rvdoor":   RvDevTools.DoorInfo(parts.Length > 1 ? parts[1] : ""); break;
                    case "rvbed":    RvDevTools.BedInfo(parts.Length > 1 ? parts[1] : ""); break;
                    case "rvsow":   RvDevTools.Sow(parts.Length > 1 && parts[1] == "elsewhere"); break;
                    case "rvreach":  RvDevTools.Reach(); break;
                    case "rvhands":  Base.RvChassis.HandsReport(); break;   // hand bones against the steering wheel rim
                    case "rvmap":    Base.RvMapMarker.Debug(parts.Length > 1 ? parts[1].ToLower() : ""); break;
                    case "rvseat":   Base.RvChassis.SeatReport(); break;    // cushion height against hips, knees and feet
                    case "rvpayrepair":
                        Core.Log.Msg("[Debug] rvpayrepair: HostPayRepair returned "
                            + RVRepairVan.Quests.Questline.HostPayRepair(true) + ".");
                        break;
                    case "rvpay":    RvDevTools.Pay(parts.Length > 1 && float.TryParse(parts[1], out float amount) ? amount : 500f); break;
                    case "rvgiveclient":   // host: tell every CLIENT to spawn packaged test products (jar OG Kush)
                        RVRepairVan.Net.NetworkBus.BroadcastToAll(RVRepairVan.Net.RvOp.DebugGiveItems);
                        Core.Log.Msg("[Debug] rvgiveclient: broadcast DebugGiveItems to clients (run this on the HOST).");
                        break;
                    case "rvharmony": HarmonyReport(); break;
                    case "rvhatch": Base.RvHatch.DebugCmd(parts.Length > 1 ? parts[1..] : Array.Empty<string>()); break;
                    case "rvnav": Base.RvNavWalls.DebugCmd(parts.Length > 1 ? parts[1..] : Array.Empty<string>()); break;
                }
            }
            catch (Exception e) { Core.Log.Warning("[Debug] console cmd failed: " + e.Message); }
            return true;   // ours - swallow it either way
        }

        // A patch method listed twice on one target runs twice per call: MelonLoader applies the mod's patch classes
        // itself, and any further PatchAll applies them again without Harmony noticing.
        private static void HarmonyReport()
        {
            System.Reflection.Assembly ours = typeof(DebugConsolePatch).Assembly;
            int methods = 0, twice = 0;
            foreach (System.Reflection.MethodBase target in HarmonyLib.Harmony.GetAllPatchedMethods())
            {
                var info = HarmonyLib.Harmony.GetPatchInfo(target);
                if (info == null) continue;
                var count = new System.Collections.Generic.Dictionary<System.Reflection.MethodInfo, int>();
                foreach (var list in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                    foreach (HarmonyLib.Patch p in list)
                        if (p.PatchMethod != null && p.PatchMethod.DeclaringType?.Assembly == ours)
                            count[p.PatchMethod] = count.TryGetValue(p.PatchMethod, out int n) ? n + 1 : 1;
                if (count.Count == 0) continue;
                methods++;
                foreach (var kv in count)
                {
                    if (kv.Value < 2) continue;
                    twice++;
                    Core.Log.Warning("[Debug] rvharmony: " + kv.Key.DeclaringType?.Name + "." + kv.Key.Name + " runs " + kv.Value
                        + "x on " + target.DeclaringType?.Name + "." + target.Name + ".");
                }
            }
            Core.Log.Msg("[Debug] rvharmony: " + methods + " method(s) patched by RVRepairVan, " + twice + " patch(es) applied more than once.");
        }

        // Camera offsets from the RV root (world axes; the RV is static and lies along X). Eye height inside is the
        // cabin floor (y 1.08) plus a standing player's eye line.
        // The model sits 0.2 m above the root; the offsets above are from the root.
        private static readonly Vector3 ModelLift = new Vector3(0f, 0.2f, 0f);

        private static readonly (string name, Vector3 eye, Vector3 target)[] CamViews =
        {
            ("side_n",  new Vector3(0f, 2.0f, 7.0f),    new Vector3(0f, 1.4f, 0f)),
            ("side_s",  new Vector3(0f, 2.0f, -7.0f),   new Vector3(0f, 1.4f, 0f)),
            ("end_e",   new Vector3(8.5f, 2.2f, 0.5f),  new Vector3(0f, 1.4f, 0f)),
            ("end_w",   new Vector3(-8.5f, 2.2f, 0.5f), new Vector3(0f, 1.4f, 0f)),
            ("corner",  new Vector3(6.5f, 3.5f, 6.5f),  new Vector3(0f, 1.2f, 0f)),
            ("top",     new Vector3(0.5f, 14f, 0.5f),   new Vector3(0f, 0f, 0f)),
            ("in_e",    new Vector3(2.8f, 2.6f, 0.2f),  new Vector3(-3.0f, 1.6f, -0.6f)),
            ("in_w",    new Vector3(-2.6f, 2.6f, -0.6f), new Vector3(3.0f, 1.6f, 0.4f)),
            ("in_floor", new Vector3(0.2f, 3.4f, -0.4f), new Vector3(0.2f, 1.08f, -0.5f)),
        };

        private static void RvCam(string view)
        {
            var cam = PlayerSingleton<PlayerCamera>.Instance;
            if (cam == null) { Core.Log.Warning("[Debug] rvcam: no PlayerCamera."); return; }
            if (view == "off")
            {
                cam.StopTransformOverride(0f, true, true);
                Core.Log.Msg("[Debug] rvcam: camera back on the player.");
                return;
            }
            Transform root = RVRepairVan.Managers.RVManager.Root;
            if (root == null) { Core.Log.Warning("[Debug] rvcam: RV root not found."); return; }
            foreach (var v in CamViews)
            {
                if (v.name != view) continue;
                // Relative to the model, so the views follow the RV when it is driven off its spot.
                Transform model = RVRepairVan.Managers.RVManager.Model;
                Vector3 eye = model != null ? model.TransformPoint(v.eye - ModelLift) : root.position + v.eye;
                Vector3 at = model != null ? model.TransformPoint(v.target - ModelLift) : root.position + v.target;
                cam.OverrideTransform(eye, Quaternion.LookRotation(at - eye), 0f, false);
                Core.Log.Msg("[Debug] rvcam " + view + ": eye=" + eye + " looking at " + at);
                return;
            }
            string names = "";
            foreach (var v in CamViews) names += " " + v.name;
            Core.Log.Warning("[Debug] rvcam <view|off>, views:" + names);
        }

        // rvcam at ex ey ez tx ty tz - a free view in the same frame as the named views.
        private static void RvCamAt(string[] parts)
        {
            var cam = PlayerSingleton<PlayerCamera>.Instance;
            Transform model = RVRepairVan.Managers.RVManager.Model;
            if (cam == null || model == null) { Core.Log.Warning("[Debug] rvcam at: no camera or RV model."); return; }
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            float F(int i) => float.Parse(parts[i], ci);
            Vector3 eye = model.TransformPoint(new Vector3(F(2), F(3), F(4)) - ModelLift);
            Vector3 at = model.TransformPoint(new Vector3(F(5), F(6), F(7)) - ModelLift);
            cam.OverrideTransform(eye, Quaternion.LookRotation(at - eye), 0f, false);
            Core.Log.Msg("[Debug] rvcam at: eye=" + eye + " looking at " + at);
        }

        internal static void ClearErrandItems()
        {
            try
            {
                var all = S1API.DeadDrops.DeadDropManager.All;
                if (all == null) { Core.Log.Msg("[Debug] rvclear: no drops."); return; }
                int n = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null) continue;
                    n += all[i].Storage.RemoveAllOfDefinition("rv_ming_crate");
                    n += all[i].Storage.RemoveAllOfDefinition("rv_marco_package");
                }
                Core.Log.Msg("[Debug] rvclear: removed " + n + " quest item(s) from all drops.");
            }
            catch (Exception e) { Core.Log.Warning("[Debug] rvclear failed: " + e.Message); }
        }

        // Equip a hotbar slot without a key press. 'talk' then disables equipping, which is what the dialogue state
        // does: the hand empties and the slot index moves to PriorEquippedSlotIndex.
        private static void Hold(int slot, bool talk)
        {
            PlayerInventory inv = PlayerSingleton<PlayerInventory>.Instance;
            if (inv == null) { Core.Log.Warning("[Debug] rvhold: no PlayerInventory."); return; }
            inv.SetEquippingEnabled(true);
            inv.Equip(inv.IndexAllSlots(slot));
            if (talk) inv.SetEquippingEnabled(false);
            Core.Log.Msg("[Debug] rvhold: equipped=" + inv.EquippedSlotIndex + " prior=" + inv.PriorEquippedSlotIndex
                + " item=" + (inv.IndexAllSlots(slot)?.ItemInstance?.Name ?? "<empty>") + (talk ? " (talking)" : ""));
        }

        private static string RegionUnlocked(S1API.DeadDrops.DeadDropInstance drop)
        {
            var map = Il2CppScheduleOne.DevUtilities.Singleton<Il2CppScheduleOne.Map.Map>.Instance;
            var data = map != null ? map.GetRegionData((Il2CppScheduleOne.Map.EMapRegion)(int)drop.Region) : null;
            return data != null ? data.IsUnlocked.ToString() : "unknown";
        }

        internal static void DumpDrops()
        {
            try
            {
                var all = S1API.DeadDrops.DeadDropManager.All;
                if (all == null) { Core.Log.Msg("[Debug] rvdrops: DeadDropManager.All is null."); return; }
                Core.Log.Msg("[Debug] rvdrops: " + all.Length + " dead drops (empty=no items):");
                for (int i = 0; i < all.Length; i++)
                {
                    var d = all[i];
                    if (d == null) continue;
                    Core.Log.Msg("  [" + i + "] '" + d.Name + "' pos=(" + Mathf.RoundToInt(d.Position.x)
                        + "," + Mathf.RoundToInt(d.Position.z) + ") y=" + d.Position.y.ToString("F1") + " empty=" + d.IsEmpty
                        + " region=" + d.Region + " unlocked=" + RegionUnlocked(d));
                }
            }
            catch (Exception e) { Core.Log.Warning("[Debug] rvdrops failed: " + e.Message); }
        }

        private static void DeliverToRv(string itemId, int minutes)
        {
            var rvRoot = RVRepairVan.Managers.RVManager.Root;
            var rv = rvRoot != null ? rvRoot.GetComponent<Il2CppScheduleOne.Property.Property>() : null;
            if (rv == null) { Core.Log.Warning("[Debug] rvdeliver: the RV property is not loaded."); return; }
            if (Il2CppScheduleOne.Registry.GetItem(itemId.ToLower()) == null) { Core.Log.Warning("[Debug] rvdeliver: unknown item '" + itemId + "'."); return; }
            var shops = Resources.FindObjectsOfTypeAll<Il2CppScheduleOne.UI.Phone.Delivery.DeliveryShop>();
            if (shops == null || shops.Length == 0) { Core.Log.Warning("[Debug] rvdeliver: no delivery shop found."); return; }
            string shop = shops[0].MatchingShopInterfaceName;
            var items = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppScheduleOne.DevUtilities.StringIntPair>(1);
            items[0] = new Il2CppScheduleOne.DevUtilities.StringIntPair(itemId.ToLower(), 1);
            var inst = new Il2CppScheduleOne.Delivery.DeliveryInstance(Il2Cpp.GUIDManager.GenerateUniqueGUID().ToString(), shop, rv.PropertyCode, 0, items, Il2CppScheduleOne.Delivery.EDeliveryStatus.InTransit, minutes);
            Il2CppScheduleOne.DevUtilities.NetworkSingleton<Il2CppScheduleOne.Delivery.DeliveryManager>.Instance.SendDelivery(inst);
            Core.Log.Msg("[Debug] rvdeliver: " + itemId + " from " + shop + " to the RV in " + minutes + " min (dock " + rv.LoadingDockCount + ").");
        }

        private static void GiveItem(string id)
        {
            PlayerInventory inv = PlayerSingleton<PlayerInventory>.Instance;
            if (inv == null) { Core.Log.Warning("[Debug] rvgive: no PlayerInventory."); return; }
            var def = Il2CppScheduleOne.Registry.GetItem(id.ToLower());
            if (def == null) { Core.Log.Warning("[Debug] rvgive: unknown item '" + id + "'."); return; }
            inv.AddItemToInventory(def.GetDefaultInstance(1));
            Core.Log.Msg("[Debug] rvgive: gave one " + def.Name + ".");
        }

        internal static void GiveTestProducts(string packagingId, string productId)
        {
            PlayerInventory inv = PlayerSingleton<PlayerInventory>.Instance;
            if (inv == null) { Core.Log.Warning("[Debug] rvtest: no PlayerInventory."); return; }

            ProductDefinition def = Il2CppScheduleOne.Registry.GetItem(productId.ToLower())?.TryCast<ProductDefinition>();
            PackagingDefinition pkg = Il2CppScheduleOne.Registry.GetItem(packagingId.ToLower())?.TryCast<PackagingDefinition>();
            if (def == null) { Core.Log.Warning("[Debug] rvtest: unknown product '" + productId + "'."); return; }
            if (pkg == null) { Core.Log.Warning("[Debug] rvtest: unknown packaging '" + packagingId + "'."); return; }

            int given = 0;
            foreach (EQuality q in Qualities)
            {
                ProductItemInstance inst = def.GetDefaultInstance(1)?.TryCast<ProductItemInstance>();
                if (inst == null) continue;
                inst.Quality = q;
                inst.SetPackaging(pkg);   // the exact call the 'packageproduct' console command uses
                if (!inv.CanItemFitInInventory(inst)) { Core.Log.Warning("[Debug] rvtest: inventory full at " + q + "."); break; }
                inv.AddItemToInventory(inst);
                given++;
            }
            Core.Log.Msg("[Debug] rvtest: gave " + given + " packaged " + def.Name + " (" + pkg.Name + ") - one per quality.");
        }
    }

    [HarmonyPatch(typeof(Il2CppScheduleOne.Console), nameof(Il2CppScheduleOne.Console.SubmitCommand), new Type[] { typeof(string) })]
    internal static class Rv_Console_SubmitCommand_String_Patch
    {
        private static bool Prefix(string args)
        {
            try { return !DebugConsolePatch.TryHandle(args); } catch (Exception e) { Core.Swallowed("DebugConsolePatch.SubmitCommand(string)", e); return true; }
        }
    }

    [HarmonyPatch(typeof(Il2CppScheduleOne.Console), nameof(Il2CppScheduleOne.Console.SubmitCommand), new Type[] { typeof(Il2CppSystem.Collections.Generic.List<string>) })]
    internal static class Rv_Console_SubmitCommand_List_Patch
    {
        private static bool Prefix(Il2CppSystem.Collections.Generic.List<string> args)
        {
            try { return !DebugConsolePatch.TryHandle(args); } catch (Exception e) { Core.Swallowed("DebugConsolePatch.SubmitCommand(List)", e); return true; }
        }
    }
}
#endif
