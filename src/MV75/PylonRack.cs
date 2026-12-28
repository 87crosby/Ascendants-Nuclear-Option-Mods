using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// The removable fittings, drawn only while something is loaded on them: stub wing, pylon and rack MV75_Stub_L / _R in the parts stub_L / _R,
    /// the adapter of the nose turret MV75_TurretKit, the launch tubes MV75_Tubes_L / _R in the aft fuselage and the posts of the door guns MV75_StubGun_L / _R.
    /// Below: the parts of the mounts that move or switch with their weapon.
    /// </summary>
    internal static class PylonRack
    {
        internal static readonly string[] Sides = { "L", "R" };

        /// <summary>
        /// The aircraft a store hangs on. The sections of the player's own aircraft are free bodies without a parent before its stores are made, so a search
        /// upwards ends at the section. Every section knows its unit, and Turret of the game asks it the same way.
        /// </summary>
        internal static Aircraft Carrier(Component store)
        {
            var part = store.GetComponentInParent<UnitPart>();
            return part ? part.parentUnit as Aircraft : store.GetComponentInParent<Aircraft>();
        }

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var kit = a.gameObject.AddComponent<StubKit>();
            kit.manager = a.weaponManager;
            var drawn = new List<Renderer>();
            var sets = new List<int>();
            void Show(int set, Transform node)
            {
                foreach (var r in node.GetComponentsInChildren<Renderer>(true)) { drawn.Add(r); sets.Add(set); }
            }
            for (int i = 0; i < 2; i++)
            {
                Show(Fit.StubL + i, Stub(a, parts["stub_" + Sides[i]].transform, i == 0 ? -1 : 1, "MV75_Stub_" + Sides[i]));
                Kit(Fit.Tubes, "MV75_Tubes_" + Sides[i]);
                Kit(Fit.DoorGuns, "MV75_StubGun_" + Sides[i]);
            }
            Kit(Fit.Nose, "MV75_TurretKit");
            void Kit(int set, string name) { var node = Rigging.Find(name); if (node) Show(set, node); }
            kit.drawn = drawn.ToArray();
            kit.sets = sets.ToArray();
            kit.Refresh();
        }

        /// <summary>The node of the art. Without art on it a plain box wing and pylon stand in.</summary>
        static Transform Stub(Aircraft a, Transform part, int side, string name)
        {
            var node = Rigging.Find(name);
            if (node && node.GetComponentsInChildren<Renderer>(true).Length > 0) return node;
            Log.Warn(name + " has no art: plain stub wing used");
            var stand = new GameObject(name + "_Plain").transform;
            stand.SetParent(part, false);
            stand.SetPositionAndRotation(a.transform.position, a.transform.rotation);
            var at = PayloadCatalog.Stub;
            const float Root = 1.05f, RootH = .86f, Foot = .16f;            // metres: inside the skin, height there, pylon depth
            float z = Rig.Datum - at.S, top = at.H + Foot, drop = Mathf.Atan2(RootH - top, at.X - Root) * Mathf.Rad2Deg;
            var paint = part.GetComponentsInChildren<Renderer>(true).Concat(a.GetComponentsInChildren<Renderer>(true)).Select(r => r.sharedMaterial).FirstOrDefault(m => m);
            Box(stand, "wing", new Vector3(side * (at.X + Root) / 2, (RootH + top) / 2, z), new Vector3(Mathf.Sqrt((at.X - Root) * (at.X - Root) + (RootH - top) * (RootH - top)) + .06f, .09f, .85f), -side * drop, paint);
            Box(stand, "pylon", new Vector3(side * at.X, at.H + Foot / 2, z), new Vector3(.09f, Foot, .80f), 0, paint);
            return stand;
        }
        static void Box(Transform parent, string name, Vector3 at, Vector3 size, float roll, Material paint)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = parent.name + "_" + name;
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.layer = parent.gameObject.layer;
            g.transform.SetParent(parent, false);
            g.transform.SetLocalPositionAndRotation(at, Quaternion.Euler(0, 0, roll));
            g.transform.localScale = size;
            if (paint) g.GetComponent<Renderer>().sharedMaterial = paint;
        }
    }

    /// <summary>Shows the fittings of a hardpoint set while the set has a store. Runs only when the game has loaded weapons.</summary>
    public sealed class StubKit : MonoBehaviour
    {
        // Two lists of one length: Unity copies no class of a plug-in into the clones of a prefab, plain arrays it does.
        public WeaponManager manager;
        public Renderer[] drawn;
        public int[] sets;
        void Awake() { if (manager) manager.OnWeaponsLoaded += Refresh; Refresh(); }
        void OnDestroy() { if (manager) manager.OnWeaponsLoaded -= Refresh; }
        internal void Refresh()
        {
            if (!manager || drawn == null) return;
            for (int i = 0; i < drawn.Length; i++)
                if (drawn[i]) drawn[i].enabled = manager.hardpointSets[sets[i]].mount.WeaponMount;
        }
    }

    /// <summary>
    /// A winged missile on the stub pylon points a little outward and may stand ahead of the pylon middle, so that the full-size missile that takes the place of the drawn one moves away
    /// from the body. The side is that of the station it hangs on.
    /// </summary>
    public sealed class ToeOut : MonoBehaviour
    {
        public float degrees, ahead;
        void Awake()
        {
            var station = transform.parent;
            if (station) transform.SetLocalPositionAndRotation(new Vector3(0, 0, ahead), Quaternion.Euler(0, station.name.EndsWith("_L") ? -degrees : degrees, 0));
        }
    }

    /// <summary>Close to the ground the nose gun is not lowered below the line at which its barrels would touch it, and a lowered gun is raised.</summary>
    public sealed class TurretGuard : MonoBehaviour
    {
        const float Low = 5f, Raise = 60f;                          // metres above the ground; degrees a second
        static readonly AccessTools.FieldRef<Turret, float> Lowest = AccessTools.FieldRefAccess<Turret, float>("minElevation"), Angle = AccessTools.FieldRefAccess<Turret, float>("elevationAngle");
        static readonly AccessTools.FieldRef<Turret, Transform> Barrels = AccessTools.FieldRefAccess<Turret, Transform>("elevationTransform");
        public Turret turret;
        Aircraft aircraft;
        void Start() => aircraft = PylonRack.Carrier(this);
        void FixedUpdate()
        {
            if (!aircraft || aircraft.disabled || !turret) return;
            // The limit itself moves: a turret that is aiming clamps to it in one step, so a jump of the limit would be a jump of the gun.
            float limit = Lowest(turret) = Mathf.MoveTowards(Lowest(turret), aircraft.radarAlt < Low ? PayloadCatalog.TurretGround : PayloadCatalog.TurretLow, Raise * Time.fixedDeltaTime);
            var barrels = Barrels(turret);
            // The angle of the game counts downwards. A turret without a target does not move by itself.
            if (!barrels || Angle(turret) <= -limit) return;
            Angle(turret) = -limit;
            barrels.localEulerAngles = new Vector3(-limit, 0, 0);
        }
    }

    /// <summary>
    /// The door gun is taken inside while its door is not fully open: not drawn, turned outward and safe. The doors open for it below 150 kt (Doors.cs).
    /// It also points outward and is safe, but stays drawn, while the rotors stand so far forward that a line of fire could meet a disc
    /// (Source/pack_payloads.py: from 40 degrees above level down).
    /// Without the cabin door component it stays ready.
    /// </summary>
    public sealed class DoorGunStow : MonoBehaviour
    {
        public Turret turret;
        public Gun gun;
        public MeshRenderer[] drawn;
        const float DiscFree = 42f;                                 // degrees the pylons may stand forward of upright
        Doors doors;
        Rotors rotors;
        int side;
        const float Again = 40f;                                    // and back below this one before the gun is ready again
        bool ready = true, shown = true;
        void Start()
        {
            var aircraft = PylonRack.Carrier(this);
            doors = Doors.Of(aircraft);
            rotors = aircraft ? aircraft.GetComponent<Rotors>() : null;
            side = transform.parent && transform.parent.name.EndsWith("_L") ? 0 : 1;
            Update();
        }
        void Update()
        {
            if (!turret || !gun) return;
            bool open = !doors || doors.Clear(side);
            if (open != shown)
            {
                shown = open;
                foreach (var r in drawn) if (r) r.enabled = shown;
            }
            // Gun.Safety alone does not hold: a turret that is not stowed writes it in every physics step. A stowed one leaves it alone.
            bool free = open && (!rotors || rotors.Angle <= (ready ? DiscFree : Again));
            if (free == ready) return;
            ready = free;
            turret.SetStowed(!ready);
            gun.Safety = !ready;
        }
    }

    /// <summary>Covers of the launch tubes: a cover falls open when its round is fired and shuts again when the tube is loaded.</summary>
    public sealed class TubeCovers : MonoBehaviour
    {
        internal const float Travel = .30f, Speed = 14f;            // seconds to open, the round waits for it; metres a second in the tube
        public MountedMissile[] rounds;
        readonly Transform[] covers = new Transform[2];
        readonly RigRow[] rows = new RigRow[2];
        readonly float[] open = new float[2];
        void Start()
        {
            var part = GetComponentInParent<UnitPart>();                // tubes and covers sit on the same section
            if (!part || !transform.parent) { enabled = false; return; }
            string side = transform.parent.name.EndsWith("_L") ? "L" : "R";
            foreach (var t in part.GetComponentsInChildren<Transform>(true))
                for (int i = 0; i < 2; i++)
                    if (t.name == "MV75_TubeDoor_" + side + (i + 1)) { covers[i] = t; rows[i] = RigFrames.Row(t.name); }
            if (!covers[0] || !covers[1]) { Log.Warn("launch tube covers " + side + " are missing"); enabled = false; }
        }
        void Update()
        {
            for (int i = 0; i < 2; i++)
            {
                float want = rounds[i] && rounds[i].GetAmmoLoaded() > 0 ? 0f : 1f;
                if (open[i] == want || !covers[i]) continue;
                open[i] = Mathf.MoveTowards(open[i], want, Time.deltaTime / Travel);
                RigFrames.Set(covers[i], rows[i], Vector3.zero, open[i]);
            }
        }
        void OnDestroy()
        {
            // Another loadout: the tubes are shut again.
            for (int i = 0; i < 2; i++) if (covers[i] && open[i] > 0) RigFrames.Set(covers[i], rows[i], Vector3.zero, 0f);
        }
    }
}
