// TU95AIFallbackGuard (ported from PB-264 r6 in Tu-95 R1a; PB-264 r1 m-14 / lead ruling R4 / user default U3 there; Tu-95 U3 is open).
//
// The native WeaponManager.SelectAIAircraftWeapons (WeaponManager.cs:86-121) runs only when no preset qualifies for an AI aircraft
// (only caller: Hangar.SpawnAircraft:652, which assigns the result to aircraft.Networkloadout after this postfix). It builds a new
// Loadout with one pick per hardpoint set (allowEmpty false: every set with a legal option gets one), ignores the bay's mutual
// preclusion (set 0 Full vs sets 1 Fwd / 2 Aft, L3) and prefers nuclear stores when warheads exist (WeaponChecker.PreferNukesFilter).
// For a Tu-95 only, this postfix edits the returned Loadout.weapons in place (TU95AIFallbackLogic.Apply): any nuclear store is
// nulled, then a loaded Full bay nulls the Fwd / Aft picks. It never adds a store, never acts on another aircraft; on any failure
// the native pick stands.
//
// r6 (pass-1 run 2: the postfix ran but changed nothing, overlap 300 / 300 with the switch on and off): the owner lookup was
// GetComponentInParent<Aircraft>() on the WeaponManager, which sits on the cockpit part; Aircraft.SetComplexPhysics unparents every
// part (AeroPart.CreateRB, AeroPart.cs:334), so the walk returned null on every locally simulated Tu-95 and the key gate refused.
// The owner now comes from WeaponManager's own serialized `aircraft` field (the one the native method uses), then the host part's
// UnitPart.parentUnit, then the controller list, and only last the parent walk (TU95AIFallbackLogic.Resolve, TU95OwnerSource).
// Diagnostics (pass 2): the counters below (read by the QA harness through reflection) and, with [Debug] VerboseLogging, one line
// per call with the owner source and the edit.
using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace TU95Runtime
{
    public static class TU95BaySets
    {
        // Tu-95 R1a port: ONE bay set (design.json stations.hardpointSets[0] "Weapon Bay"); no Full / Forward / Aft preclusion, so all three
        // are -1 and TU95AIFallbackLogic.Apply keeps only its nuclear rule (U3 roster open: the switch [Features] AIFallbackGuard decides).
        public const int Full = -1, Forward = -1, Aft = -1;
    }

    /// <summary>State of the AI fallback guard this session (read-only for other modules and the QA harness).</summary>
    public static class TU95AIFallbackGuard
    {
        static readonly AccessTools.FieldRef<WeaponManager, Aircraft> ManagerAircraft = TU95Reflect.Field<WeaponManager, Aircraft>("aircraft");

        /// <summary>Postfix calls with the switch on and a returned loadout (any aircraft).</summary>
        public static int Calls { get; private set; }
        /// <summary>Calls whose owner resolved to an owned Tu-95 (the guard applied its rule).</summary>
        public static int OwnedCalls { get; private set; }
        /// <summary>Calls where no owner source returned an aircraft (the native pick stood).</summary>
        public static int Unresolved { get; private set; }
        /// <summary>Owned calls that changed the loadout.</summary>
        public static int EditedCalls { get; private set; }
        /// <summary>Nuclear picks nulled this session.</summary>
        public static int NuclearNulled { get; private set; }
        /// <summary>Forward / Aft picks nulled this session (Full loaded).</summary>
        public static int PrecludedNulled { get; private set; }
        /// <summary>Owner source of the last call that resolved an aircraft (TU95OwnerSource name), or null.</summary>
        public static string LastOwnerSource { get; private set; }
        /// <summary>The last owned call as "source &lt;s&gt;, picks [k0|k1|..] -> [..], nuclear n, precluded m", or null.</summary>
        public static string LastSummary { get; private set; }

        /// <summary>The aircraft that owns <paramref name="manager"/>; see TU95OwnerSource for the order.</summary>
        public static Aircraft OwnerOf(WeaponManager manager, out TU95OwnerSource source)
        {
            source = TU95OwnerSource.None;
            if (manager == null) return null;
            source = TU95AIFallbackLogic.Resolve<Aircraft>(a => a != null, out var aircraft,
                () => ManagerAircraft != null ? ManagerAircraft(manager) : null,
                () => { var part = manager.GetComponent<UnitPart>(); return part != null ? part.parentUnit as Aircraft : null; },
                () => FromControllers(manager),
                () => manager.GetComponentInParent<Aircraft>());
            return aircraft;
        }

        /// <summary>[Debug] VerboseLogging only: one line per physics-mode change of an owned Tu-95 naming what each owner source
        /// returns for its WeaponManager (r6 pass-2 proof of the run-2 root cause: in Local mode the cockpit part is unparented, so the
        /// parent walk returns null while the field and the host part return the aircraft).</summary>
        internal static void LogOwnerCheck(TU95AircraftController c)
        {
            if (TU95Plugin.VerboseLogging == null || !TU95Plugin.VerboseLogging.Value || c == null || c.Aircraft == null) return;
            var a = c.Aircraft;
            var wm = a.weaponManager;
            if (wm == null) { TU95Log.Verbose($"{c.DisplayName} ({c.Mode}): AI fallback guard owner check: no WeaponManager."); return; }
            Aircraft field = null, host = null, walk = null;
            try { field = ManagerAircraft != null ? ManagerAircraft(wm) : null; } catch (Exception) { }
            try { var part = wm.GetComponent<UnitPart>(); host = part != null ? part.parentUnit as Aircraft : null; } catch (Exception) { }
            try { walk = wm.GetComponentInParent<Aircraft>(); } catch (Exception) { }
            var owner = OwnerOf(wm, out var source);
            var parent = wm.transform.parent;
            string Who(Aircraft x) => x == null ? "null" : x == a ? "self" : "other " + x.name;
            TU95Log.Verbose($"{c.DisplayName} ({c.Mode}): AI fallback guard owner check: WeaponManager on '{wm.gameObject.name}' " +
                $"(parent '{(parent != null ? parent.name : "none")}'): field {Who(field)}, host part {Who(host)}, parent walk {Who(walk)} -> {source} ({Who(owner)}).");
        }

        static Aircraft FromControllers(WeaponManager manager)
        {
            var list = TU95AircraftController.All;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i] != null ? list[i].Aircraft : null;
                if (a != null && a.weaponManager == manager) return a;
            }
            return null;
        }

        internal static void OnSelect(WeaponManager manager, Loadout result)
        {
            if (!TU95Plugin.On(TU95Plugin.AIFallbackGuard) || result == null || result.Weapons() == null || manager == null) return;
            Calls++;
            var aircraft = OwnerOf(manager, out var source);
            if (aircraft == null) { Unresolved++; return; }
            LastOwnerSource = source.ToString();
            if (!TU95Plugin.IsOwned(aircraft)) return;
            OwnedCalls++;
            var w = result.Weapons();
            string before = Keys(w);     // the fallback runs once per AI spawn without a qualifying preset: no per-step cost
            var edit = TU95AIFallbackLogic.Apply(w, m => m != null, m => m.info != null && m.info.nuclear,
                TU95BaySets.Full, TU95BaySets.Forward, TU95BaySets.Aft);
            if (edit.Edited)          // game 0.35: w is a copy, so the changed picks go back into the load
                for (int i = 0; i < w.Count; i++)
                    if (w[i] != result.mounts[i].WeaponMount) result.mounts[i] = NuclearOption.SavedMission.Loadout.Mount.FromWeaponMountSafe(w[i]);
            NuclearNulled += edit.Nuclear;
            PrecludedNulled += edit.Precluded;
            if (edit.Edited) EditedCalls++;
            LastSummary = $"source {source}, picks [{before}] -> [{Keys(w)}], nuclear {edit.Nuclear}, precluded {edit.Precluded}";
            if (TU95Plugin.VerboseLogging == null || !TU95Plugin.VerboseLogging.Value) return;
            var controller = TU95AircraftController.Get(aircraft);
            string who = controller != null ? controller.DisplayName : "Tu-95 #" + aircraft.GetInstanceID();
            TU95Log.Verbose($"AI fallback guard on {who}: {LastSummary} (call {OwnedCalls}, edited {EditedCalls}).");
        }

        static string Keys(List<WeaponMount> w)
        {
            var parts = new string[w.Count];
            for (int i = 0; i < w.Count; i++) parts[i] = w[i] != null ? (w[i].jsonKey ?? w[i].name) : "";
            return string.Join("|", parts);
        }
    }

    [HarmonyPatch(typeof(WeaponManager), nameof(WeaponManager.SelectAIAircraftWeapons))]
    static class TU95Patch_AIFallbackGuard
    {
        static void Postfix(WeaponManager __instance, Loadout __result)
        {
            try { TU95AIFallbackGuard.OnSelect(__instance, __result); }
            catch (Exception e) { TU95Log.WarnOnce("aiguard:" + e.GetType().Name, "AI fallback guard failed; the native pick stands: " + e.Message); }
        }
    }
}
