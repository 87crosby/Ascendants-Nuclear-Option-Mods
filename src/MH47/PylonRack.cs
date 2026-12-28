using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// The removable fittings, drawn only while something is loaded on them: stub wing and pylon MH47_Stub_L / _R in the parts stub_L / _R, and what belongs to a
    /// mounted gun (post socket, feed chute, case hose), MH47_Mount_FL / _FR / _AL / _AR / _Ramp.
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
                Show(Fit.StubL + i, Stub(a, parts["stub_" + Sides[i]].transform, i == 0 ? -1 : 1, "MH47_Stub_" + Sides[i]));
                Kit(Fit.FwdGuns, "MH47_Mount_F" + Sides[i]);
                Kit(Fit.AftGuns, "MH47_Mount_A" + Sides[i]);
            }
            Kit(Fit.RampGun, "MH47_Mount_Ramp");
            void Kit(int set, string name) { var node = Rigging.Find(name); if (node) Show(set, node); else Log.Warn("gun mount " + name + " is missing in the rig"); }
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
            var at = PayloadCatalog.StubR;
            const float Root = 1.25f, RootH = .98f, Foot = .16f;            // metres: inside the skin, height there, pylon depth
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
    /// A door gun knows its station by the name of the node it hangs on: field of fire and blind cones come from PayloadCatalog.Guns, those behind the stub pylon
    /// count only while something hangs there. While its window, door or ramp is not fully open the gun is inside: not drawn, turned to the middle and safe (Doors.cs opens
    /// for it below 150 kt). Without the door component it stays ready.
    /// </summary>
    public sealed class DoorGunStow : MonoBehaviour
    {
        const string Prefix = "MH47_Station_";
        public Turret turret;
        public Gun gun;
        public MeshRenderer[] drawn;
        public Transform[] axes;                                    // of the firing cones: the permitted one first
        Doors doors;
        Aircraft aircraft;
        int port = -1, stub = -1, field = -1;
        bool ready = true, shown = true;

        void Start()
        {
            aircraft = PylonRack.Carrier(this);
            doors = Doors.Of(aircraft);
            string at = transform.parent ? transform.parent.name : "";
            at = at.StartsWith(Prefix, System.StringComparison.Ordinal) ? at.Substring(Prefix.Length) : "";
            field = System.Array.FindIndex(PayloadCatalog.Guns, g => g.Station == at);
            if (field < 0 || !turret) { Log.Error("door gun on an unknown station: " + at); enabled = false; return; }
            port = Doors.Port(at);
            stub = at == "GunFL" ? Fit.StubL : at == "GunFR" ? Fit.StubR : -1;
            var limits = PayloadCatalog.Guns[field];
            Fields.Set(turret, "traverseRange", limits.Arc);
            Fields.Set(turret, "minElevation", limits.Low);
            Fields.Set(turret, "maxElevation", limits.Top);
            if (aircraft && aircraft.weaponManager) aircraft.weaponManager.OnWeaponsLoaded += Blind;
            Blind();
            Update();
        }
        void OnDestroy() { if (aircraft && aircraft.weaponManager) aircraft.weaponManager.OnWeaponsLoaded -= Blind; }

        void Blind()
        {
            if (!turret || field < 0) return;
            var limits = PayloadCatalog.Guns[field];
            var cones = Fields.Get<FiringCone[]>(turret, "firingCones");
            bool store = stub >= 0 && aircraft && aircraft.weaponManager.hardpointSets[stub].mount.WeaponMount;
            Fields.Set(cones[0], "coneAngle", limits.Arc);
            int n = 1;
            foreach (var c in limits.Blind) Turn(c);
            if (store) foreach (var c in limits.BlindWithStub) Turn(c);
            for (; n < cones.Length; n++) Fields.Set(cones[n], "coneAngle", 0f);
            void Turn(Vector4 c)
            {
                axes[n].localRotation = Quaternion.LookRotation(new Vector3(c.x, c.y, c.z), Mathf.Abs(c.y) > .9f ? Vector3.forward : Vector3.up);
                Fields.Set(cones[n++], "coneAngle", c.w);
            }
        }

        void Update()
        {
            if (!turret || !gun) return;
            bool open = !doors || doors.Clear(port);
            if (open != shown)
            {
                shown = open;
                foreach (var r in drawn) if (r) r.enabled = shown;
            }
            // Gun.Safety alone does not hold: a turret that is not stowed writes it in every physics step. A stowed one leaves it alone.
            if (open == ready) return;
            ready = open;
            turret.SetStowed(!ready);
            gun.Safety = !ready;
        }
    }
}
