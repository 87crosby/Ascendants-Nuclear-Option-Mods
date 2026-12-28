// IL76LeafGateLogic (fix013, door-diag wf_99dc13cf-7ee "Runtime leaf-collider gate" + verifier corrections a-d): pure decisions of the
// leaf-collider gate. No Unity or game types: compiled into the DLL and tools/logic-test.
//
// Why: the native BayDoor of Clamshell_L / Clamshell_R / CentreDoor sits on the visual frame IL76_Visual_<key> and BayDoor.Update
// (BayDoor.cs:69) writes only that transform; the leaf part's own convex hull (IL76Topology.cs:390, on the PART GameObject) never moves.
// In 0.1.2 every tall cargo exit hit the closed hulls (runs 15/16: 25-44 kN s per leaf, leaf joints broken, run 16 lost the tail).
// Rule: while a leaf door is open or opening (openAmount > 0 or openTimer > 0) its own non-trigger hulls are disabled; when the door is
// fully shut (openAmount 0, timer run out) they come back. A detached leaf, a gate that is off (switch, mode, Fail, restore) or a
// non-finite native value always means hulls ON (the native state).
using System;
using System.Globalization;

namespace IL76Runtime
{
    public enum IL76LeafGateAction { None, Disable, Enable }

    public static class IL76LeafGateLogic
    {
        /// <summary>openAmount at or below this counts as shut (native BayDoor clamps to exactly 0 when it shuts).</summary>
        public const float ShutEpsilon = 1e-4f;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>True while the leaf is open, opening or still closing (any value that is not a finite, fully shut door).
        /// openTimer &gt; 0 = OpenDoor was called (BayDoor.cs:39): the hull goes before the art starts to move.</summary>
        public static bool DoorOpenOrMoving(float openAmount, float openTimer)
        {
            if (!Finite(openAmount) || !Finite(openTimer)) return false;   // unreadable: native (hull on)
            return openAmount > ShutEpsilon || openTimer > 0f;
        }

        /// <summary>Wanted hull state: ON unless the gate is active, the leaf is attached and its door is open or moving.</summary>
        public static bool WantHullsOn(bool gateActive, bool attached, float openAmount, float openTimer)
        {
            if (!gateActive || !attached) return true;
            return !DoorOpenOrMoving(openAmount, openTimer);
        }

        /// <summary>Transition from the current state (hullsOn) to the wanted one.</summary>
        public static IL76LeafGateAction Step(bool hullsOn, bool wantOn)
        {
            if (hullsOn == wantOn) return IL76LeafGateAction.None;
            return wantOn ? IL76LeafGateAction.Enable : IL76LeafGateAction.Disable;
        }

        /// <summary>fix013 repair (review: the native Hardpoint.SpringOpenBayDoors timer shuts the leaves 6 s after the last re-spring
        /// wherever the cargo is): a due re-enable (Step = Enable) waits while a foreign, non-kinematic body overlaps the leaf's closed-pose
        /// hull volume (foreignOverlaps &gt; 0), so a hull never switches on inside a vehicle (PhysX depenetration would shove the leaf on its
        /// FixedJoint). Detach / restore / switch-off paths never defer (native state wins).</summary>
        public static bool DeferEnable(IL76LeafGateAction action, int foreignOverlaps) => action == IL76LeafGateAction.Enable && foreignOverlaps > 0;

        /// <summary>One 'leaf-collider-deferred' log row (no enabled= field: the QA cycle count ignores it).</summary>
        public static string DeferredRow(string key, int overlaps, string other)
        {
            var c = CultureInfo.InvariantCulture;
            return "leaf-collider-deferred key=" + (key ?? "?") + " overlaps=" + overlaps.ToString(c) + " other=" + (string.IsNullOrEmpty(other) ? "?" : other.Replace(' ', '_'));
        }

        /// <summary>A cached inertia tensor is re-applied only when every axis is finite and positive (Unity rejects others).</summary>
        public static bool InertiaUsable(float x, float y, float z) => Finite(x) && Finite(y) && Finite(z) && x > 0f && y > 0f && z > 0f;

        /// <summary>One 'leaf-collider' log row (QA greps the BepInEx log for "leaf-collider").</summary>
        public static string Row(string key, bool enabled, float openAmount, float openTimer, int hulls, int pairs, string reason)
        {
            var c = CultureInfo.InvariantCulture;
            return "leaf-collider key=" + (key ?? "?") + " enabled=" + (enabled ? "1" : "0") +
                " open=" + (Finite(openAmount) ? openAmount.ToString("0.000", c) : "nan") +
                " timer=" + (Finite(openTimer) ? (openTimer > 1e5f ? "hold" : openTimer.ToString("0.00", c)) : "nan") +
                " hulls=" + hulls.ToString(c) + " pairs=" + pairs.ToString(c) + " reason=" + (reason ?? "");
        }
    }
}
