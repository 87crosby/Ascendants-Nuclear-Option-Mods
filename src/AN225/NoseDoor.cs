using UnityEngine;

namespace AN225
{
    /// <summary>What the part that moves the lifting nose tells the crew. A component on the aircraft root implements it.</summary>
    internal interface INoseDoor
    {
        /// <summary>LOCKED, OPENING, OPEN, CLOSING or LOST.</summary>
        string State { get; }
        /// <summary>Lifting nose, 0 locked .. 1 fully up.</summary>
        float Open { get; }
        /// <summary>Front ramp, 0 folded .. 1 on the ground.</summary>
        float Ramp { get; }
        /// <summary>null = the crew switch works now, else the reason in a few words, such as NOT PARKED or GEAR UP.</summary>
        string Refusal { get; }
        /// <summary>Crew switch: opens nose and ramp, or shuts both.</summary>
        void Toggle();
    }

    /// <summary>The lifting nose of the local player's aircraft, for the displays and the crew key. Without a component that moves it the nose
    /// is locked and the switch is dead.</summary>
    internal static class NoseDoor
    {
        static INoseDoor unit;
        /// <summary>Called by Displays when the player's aircraft gets its glass.</summary>
        internal static void Bind(Aircraft a) => unit = a ? a.GetComponent<INoseDoor>() : null;
        static bool Live => unit is Object o ? o : unit != null;      // a destroyed component is not null by itself
        internal static string State => Live ? unit.State : "LOCKED";
        internal static float Open => Live ? unit.Open : 0f;
        internal static float Ramp => Live ? unit.Ramp : 0f;
        internal static string Refusal => Live ? unit.Refusal : "NOT FITTED";
        internal static void Toggle() { if (Live) unit.Toggle(); }
    }
}
