using UnityEngine;

namespace AN225
{
    // Stand-ins for cargo files that are not there yet, so that the rest compiles. AN225.Runtime.csproj leaves each one out as soon as the
    // real file of that name is in this folder. They hold nothing and move nothing.
#if NO_HOLD
    public sealed class Hold : MonoBehaviour
    {
        internal enum Load { Empty, Cargo, Pallets }
        internal struct Item { public string name; public char kind; public float x, station, width, length, mass; public bool gone; }
        internal Load Kind;
        internal readonly Item[] Items = new Item[24];
        internal int Count, Left, Next = -1;
        internal float Mass, MassLimit = 250000f, Ramp, Door, Throw, Fall;
        internal string State = "SHUT", Refusal = "NO LOAD";
        internal bool Selected, Parked;
        internal void ToggleRamp() { }
        internal static void Install(Aircraft a) => a.gameObject.AddComponent<Hold>();
    }
#endif
#if NO_AIRDROP
    internal static class Airdrop
    {
        internal const float MaxSpeed = 110f, MinSpeed = 60f, MinHeight = 150f, MaxBankSin = .17f;
    }
#endif
#if NO_PALLETS
    internal static class Pallets
    {
        internal const float MinHeight = 600f;
        internal static bool NextRound(WeaponStation s) => false;
    }
#endif
}
