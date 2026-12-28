using UnityEngine;

namespace Z21
{
    // The one place for positions in the runtime. Values repeat Design/airframe.json in Unity
    // order (right, up, forward) with the ground at zero. validate_art.py compares the two files.
    internal static class Layout
    {
        internal const float RootHeight = 2.05f;

        // Main rotor.
        internal static readonly Vector3 Hub = new Vector3(0f, 3.78f, 0f);
        internal const float RotorRadius = 8.18f, BladeRoot = .85f, BladeChord = .55f;
        internal const float BladeLength = RotorRadius - BladeRoot;
        internal const int BladeSections = 5;

        // Tail rotor on the starboard face of the fin. Its disc clears the main blade tips by 4 cm.
        internal static readonly Vector3 TailRotor = new Vector3(.46f, 4.04f, -9.76f);
        internal const float TailRotorRadius = 1.55f;

        // Fixed gear. Right side; the left side mirrors x.
        internal static readonly Vector3 MainWheel = new Vector3(1.22f, .365f, 1.24f);
        internal static readonly Vector3 MainPivot = new Vector3(1.00f, .86f, 2.00f);
        // The strut eye stands .11 m off the hull wall, the knuckle .29 m inboard of the wheel.
        internal static readonly Vector3 MainStrutTop = new Vector3(.837f, 2.38f, 1.12f);
        internal static readonly Vector3 MainStrutFoot = new Vector3(.93f, .56f, 1.42f);
        internal static readonly Vector3 TailWheel = new Vector3(0f, .21f, -8.30f);
        internal static readonly Vector3 TailStrutFront = new Vector3(0f, 1.10f, -7.48f);
        internal static readonly Vector3 TailStrutTop = new Vector3(0f, 1.15f, -8.35f);
        internal static readonly Vector3 TailKnuckle = new Vector3(0f, .72f, -7.98f);

        // Crew. The commander flies from the rear seat, the gunner sits in front.
        internal static readonly Vector3 PilotEye = new Vector3(0f, 2.70f, 1.74f);
        internal static readonly Vector3 CrewEye = new Vector3(0f, 2.30f, 3.30f);
        internal static readonly Vector3 Screen = new Vector3(.16f, 2.40f, 2.39f);

        // Chin gun: turntable, trunnion and muzzle.
        internal static readonly Vector3 Chin = new Vector3(0f, .78f, 2.42f);
        internal static readonly Vector3 Trunnion = new Vector3(0f, .33f, 2.50f);
        internal static readonly Vector3 Muzzle = new Vector3(0f, .33f, 4.22f);
        // Degrees each way. Further round the barrel would meet the main wheels.
        internal const float GunTraverse = 110f;

        // Sensors.
        internal static readonly Vector3 SensorBall = new Vector3(0f, 1.10f, 4.89f);

        // Store contact faces, right side.
        internal static readonly Vector3 InnerPylon = new Vector3(1.50f, 1.40f, -.67f);
        internal static readonly Vector3 OuterPylon = new Vector3(2.20f, 1.27f, -.52f);
        internal static readonly Vector3 TipRail = new Vector3(3.00f, 1.42f, -.52f);

        // Flare dispenser face on the boom side, right side.
        internal static readonly Vector3 FlareDispenser = new Vector3(.43f, 1.30f, -4.75f);
        internal static readonly Vector3 LandingCamera = new Vector3(0f, .60f, -1.60f);

        // Engines.
        internal static readonly Vector3 Engine = new Vector3(.98f, 2.68f, -1.45f);
        internal static readonly Vector3 CowlHinge = new Vector3(.98f, 3.13f, -1.45f);
        internal static readonly Vector3 ExhaustLip = new Vector3(1.02f, 3.20f, -2.81f);

        // Break planes along the fuselage and across the wing.
        internal const float NoseCut = 4.30f, FrontCut = 2.57f, CabinCut = 1.05f,
            TailCut = -3.25f, TailAftCut = -5.40f, FinCut = -7.35f, WingCut = 2.45f;

        // Longest visible dimension. Every LOD group switches on this size.
        internal const float VisualSize = 16.4f;

        internal static Vector3 Side(Vector3 right, float side) => new Vector3(right.x * side, right.y, right.z);
    }
}
