// PB-264 ventral-laser bay interlock, pure decision (DECISIONS L27, r3-review M-6). No UnityEngine / game types in this file:
// it is compiled into PB264.Runtime AND into the offline unit test (tools/interlock-test, `dotnet run`), so the test exercises the
// exact code the plugin runs. The Unity side (registry, native reads, Harmony postfix) is PB264LaserInterlock.cs.
//
// Rule (L27): the ventral head holds fire while ANY bay leaf of the native bomb-bay sets 0-2 is open. "Open" is read from the native
// BayDoor state (BayDoor.cs:37-76): openAmount > 0 (the leaf is off its seat; Update rotates it by openAmount x hingeAngle) or
// openTimer > 0 (OpenDoor(duration) was commanded; the leaf starts moving on its next Update). The inhibit only ever ADDS the native
// safety (WeaponStation.SafetyIsOn, the check the mount's GearSafety / GroundSafety already use): it never clears a native safety,
// never touches the dorsal head and never aims, targets or fires anything (weapon-behaviour boundary, L2).
namespace PB264Runtime
{
    public static class PB264LaserInterlockLogic
    {
        /// <summary>The head the interlock applies to: the ventral mount's hardpoint set (lasers_spec hardpoint_set_index, L3).</summary>
        public const int InterlockedSet = 4;
        /// <summary>Native bomb-bay hardpoint sets whose Hardpoint.bayDoors are read (0 Full, 1 Forward, 2 Aft; L3).</summary>
        public static readonly int[] BayDoorSets = { 0, 1, 2 };

        /// <summary>One leaf: open while it is off its seat or an open is commanded (BayDoor.openAmount / openTimer).</summary>
        public static bool LeafOpen(float openAmount, float openTimer) => openAmount > 0f || openTimer > 0f;

        /// <summary>Any of the first <paramref name="count"/> leaves open; a leaf whose component is gone (<paramref name="present"/>
        /// false: destroyed with its part) cannot be in the beam and is skipped.</summary>
        public static bool AnyLeafOpen(float[] openAmount, float[] openTimer, bool[] present, int count)
        {
            if (openAmount == null || openTimer == null || present == null) return false;
            int n = count;
            if (n > openAmount.Length) n = openAmount.Length;
            if (n > openTimer.Length) n = openTimer.Length;
            if (n > present.Length) n = present.Length;
            for (int i = 0; i < n; i++)
                if (present[i] && LeafOpen(openAmount[i], openTimer[i])) return true;
            return false;
        }

        /// <summary>Final WeaponStation.SafetyIsOn result. <paramref name="nativeSafety"/> always wins (the interlock only adds a
        /// safety); the inhibit applies only when the switch is on, the station is the registered ventral station of THIS aircraft
        /// (key-gated PB-264, identity by reference) and a bay leaf is open.</summary>
        public static bool SafetyIsOn(bool nativeSafety, bool switchOn, bool isInterlockedStation, bool anyLeafOpen)
            => nativeSafety || (switchOn && isInterlockedStation && anyLeafOpen);
    }
}
