// PB-264 AI fallback-loadout guard, pure logic (r1 m-14, DISPOSITIONS-1.1; lead ruling R4; user default U3; r6 RT fix of the pass-1
// run 2 finding). No UnityEngine / game types in this file: it is compiled into PB264.Runtime AND into the offline unit test
// (tools/runtime-logic-test, `dotnet run`), so the test exercises the exact code the plugin runs. The Unity side (owner lookup,
// counters, Harmony postfix on WeaponManager.SelectAIAircraftWeapons) is PB264AIFallbackGuard.cs.
//
// r6 root cause (pass 1, run 2: overlap 300 / 300 with the guard on and off): the postfix found its aircraft with
// WeaponManager.GetComponentInParent<Aircraft>(). The PB-264's single WeaponManager sits on the AB-4 root's cockpit part (native
// FastBomber1/fuselage_F/fuselage_FF/cockpit), and Aircraft.SetComplexPhysics -> AeroPart.CreateRB (AeroPart.cs:334) unparents every
// part (xform.SetParent(null)), so on a locally simulated aircraft the parent walk never reaches the Aircraft: IsOwned(null) = false and
// the postfix returned before editing anything, on every call. The owner is now taken from the sources below in order (first present
// wins); the parent walk is only the last one.
using System;
using System.Collections.Generic;

namespace PB264Runtime
{
    /// <summary>Which owner source resolved the aircraft of a WeaponManager (PB264AIFallbackGuard diagnostics).</summary>
    public enum PB264OwnerSource
    {
        /// <summary>No source returned an aircraft: the guard leaves the native pick alone.</summary>
        None = -1,
        /// <summary>WeaponManager's own serialized `aircraft` field (the field the native SelectAIAircraftWeapons reads).</summary>
        ManagerField = 0,
        /// <summary>UnitPart.parentUnit of the part the WeaponManager sits on (public; survives the complex-physics unparenting).</summary>
        HostPart = 1,
        /// <summary>A live PB264AircraftController whose Aircraft.weaponManager is this WeaponManager.</summary>
        Controller = 2,
        /// <summary>GetComponentInParent&lt;Aircraft&gt;() (the pre-r6 lookup; null on an unparented part).</summary>
        ParentWalk = 3,
    }

    /// <summary>Counts of one guard edit.</summary>
    public struct PB264AIFallbackEdit
    {
        /// <summary>Picks nulled because the store is nuclear (U3: conventional only).</summary>
        public int Nuclear;
        /// <summary>Forward / Aft picks nulled because the Full bay is loaded (L3 mutual preclusion).</summary>
        public int Precluded;
        public bool Edited => Nuclear + Precluded > 0;
    }

    public static class PB264AIFallbackLogic
    {
        /// <summary>Edits the per-set picks of one native AI fallback draw IN PLACE (the list is the returned Loadout.weapons, one entry
        /// per hardpoint set in WeaponManager.hardpointSets order). First every nuclear pick is nulled (any set); then, when the Full
        /// set still holds a pick, the Forward and Aft picks are nulled. Nothing is ever added, no other set is touched, and a list too
        /// short to hold the three bay sets is left as it is apart from the nuclear rule.</summary>
        /// <param name="present">true for a real pick (the plugin passes the Unity-aware null test).</param>
        /// <param name="nuclear">true for a nuclear store (WeaponMount.info.nuclear); only asked for present picks.</param>
        public static PB264AIFallbackEdit Apply<T>(IList<T> picks, Func<T, bool> present, Func<T, bool> nuclear, int full, int forward, int aft)
            where T : class
        {
            var r = new PB264AIFallbackEdit();
            if (picks == null || present == null || nuclear == null) return r;
            for (int i = 0; i < picks.Count; i++)
                if (present(picks[i]) && nuclear(picks[i])) { picks[i] = null; r.Nuclear++; }
            int top = Math.Max(full, Math.Max(forward, aft));
            if (full < 0 || forward < 0 || aft < 0 || picks.Count <= top) return r;
            if (!present(picks[full])) return r;
            if (present(picks[forward])) { picks[forward] = null; r.Precluded++; }
            if (present(picks[aft])) { picks[aft] = null; r.Precluded++; }
            return r;
        }

        /// <summary>True when the picks load the Full set together with Forward or Aft (the overlap the in-game census counts).</summary>
        public static bool Overlaps<T>(IList<T> picks, Func<T, bool> present, int full, int forward, int aft) where T : class
        {
            if (picks == null || present == null) return false;
            int top = Math.Max(full, Math.Max(forward, aft));
            if (full < 0 || forward < 0 || aft < 0 || picks.Count <= top) return false;
            return present(picks[full]) && (present(picks[forward]) || present(picks[aft]));
        }

        /// <summary>First present value of <paramref name="sources"/> (in order, index = PB264OwnerSource). A source that throws or
        /// is null counts as absent, so a missing private member never stops the later sources.</summary>
        public static PB264OwnerSource Resolve<T>(Func<T, bool> present, out T value, params Func<T>[] sources) where T : class
        {
            value = null;
            if (present == null || sources == null) return PB264OwnerSource.None;
            for (int i = 0; i < sources.Length; i++)
            {
                if (sources[i] == null) continue;
                T v;
                try { v = sources[i](); }
                catch (Exception) { continue; }
                if (v != null && present(v)) { value = v; return (PB264OwnerSource)i; }
            }
            return PB264OwnerSource.None;
        }
    }
}
