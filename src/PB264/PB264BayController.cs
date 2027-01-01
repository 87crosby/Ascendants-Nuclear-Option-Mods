// PB264BayController: per-aircraft closed-bay store culling (Armory ArtView-compatible forceRenderingOff),
// automatic legacy BayRacks hide/restore when PB264_* topological cassettes are mounted, PB264BayAlign (-80 mm Z
// alignment on PB264_HP_BayFwd so both Half Bays sit symmetrically inside the 12.84 m interior), and PB264DoorHold
// (guarantees bay doors reach >= 99.9% open before any topologically packed round starts RailLaunch).
using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    /// <summary>Attached to Half-Bay (Zone 1) mount prefabs: shifts Forward bay mounts by -80 mm Z so Forward &amp; Aft
    /// cassettes clear both end bulkheads by &gt;= 30 mm with 100 mm mid-bay separation.</summary>
    public sealed class PB264BayAlign : MonoBehaviour
    {
        bool applied;

        void Awake()
        {
            if (applied) return;
            var p = transform.parent;
            if (p != null && string.Equals(p.name, PB264Names.HardpointTransforms[PB264Names.SetFwd][0], StringComparison.Ordinal))
            {
                transform.localPosition += new Vector3(0f, 0f, PB264PayloadCatalog.FwdAlignDz);
                applied = true;
            }
        }
    }

    /// <summary>Attached to every topologically packed MountedMissile: holds RailLaunch until every active BayDoor
    /// on the parent Hardpoint reaches &gt;= 99.9% open (keeping them sprung open while waiting), then runs native RailLaunch.</summary>
    public sealed class PB264DoorHold : MonoBehaviour
    {
        internal const float OpenThreshold = 0.999f;
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenAmount = PB264Reflect.Field<BayDoor, float>("openAmount");
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> WeaponHardpoint = PB264Reflect.Field<Weapon, Hardpoint>("hardpoint");
        static readonly MethodInfo RailLaunchMethod = AccessTools.DeclaredMethod(typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) });
        static bool passThrough;

        MountedMissile round;
        Unit launchOwner, launchTarget;

        internal static bool Intercept(MountedMissile instance, Unit owner, Unit target, ref UniTask result)
        {
            if (passThrough || instance == null || !instance.TryGetComponent<PB264DoorHold>(out var hold))
                return true;

            if (AreDoorsOpen(instance))
                return true;

            hold.round = instance;
            hold.launchOwner = owner;
            hold.launchTarget = target;
            hold.enabled = true;
            result = UniTask.CompletedTask;
            return false;
        }

        static bool AreDoorsOpen(MountedMissile mm)
        {
            if (DoorOpenAmount == null || WeaponHardpoint == null) return true;
            var hp = WeaponHardpoint(mm);
            if (hp == null || hp.bayDoors == null || hp.bayDoors.Length == 0) return true;
            for (int i = 0; i < hp.bayDoors.Length; i++)
            {
                var d = hp.bayDoors[i];
                if (d != null && d.gameObject.activeInHierarchy && DoorOpenAmount(d) < OpenThreshold)
                    return false;
            }
            return true;
        }

        void OnDisable()
        {
            enabled = false;
            launchOwner = null;
            launchTarget = null;
        }

        void Update()
        {
            if (round == null || launchOwner == null || round.ammo > 0)
            {
                enabled = false;
                return;
            }

            var hp = WeaponHardpoint != null ? WeaponHardpoint(round) : null;
            bool open = AreDoorsOpen(round);
            if (hp != null)
                hp.SpringOpenBayDoors();
            if (!open) return;

            var by = launchOwner;
            var at = launchTarget;
            enabled = false;
            if (RailLaunchMethod == null) return;

            passThrough = true;
            try { ((UniTask)RailLaunchMethod.Invoke(round, new object[] { by, at })).Forget(); }
            finally { passThrough = false; }
        }
    }

    [HarmonyPatch]
    static class PB264Patch_DoorHold
    {
        static MethodBase TargetMethod() =>
            AccessTools.DeclaredMethod(typeof(MountedMissile), "RailLaunch", new[] { typeof(Unit), typeof(Unit) });

        static bool Prepare() => TargetMethod() != null;

        static bool Prefix(MountedMissile __instance, Unit owner, Unit target, ref UniTask __result)
        {
            try { return PB264DoorHold.Intercept(__instance, owner, target, ref __result); }
            catch (Exception e)
            {
                PB264Log.WarnOnce("doorhold:prefix", "DoorHold failed; using native launch timing: " + e.Message);
                return true;
            }
        }
    }

    /// <summary>Per-aircraft bay visibility controller: uses forceRenderingOff so Armory ArtView respects closed doors,
    /// and hides legacy BayRacks meshes whenever a topologically packed cassette is mounted in Sets 0-2.</summary>
    public sealed class PB264BayController : PB264Feature
    {
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenAmount = PB264Reflect.Field<BayDoor, float>("openAmount");

        readonly List<Renderer>[] setStores = { new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        readonly bool[] setShown = new bool[3];
        readonly List<MeshRenderer> legacyRackRenderers = new List<MeshRenderer>(4);
        bool legacyRacksScanned;
        bool legacyRacksHidden;
        bool dirty = true;

        public PB264BayController(PB264AircraftController owner) : base(owner, "BayController") { }

        // Active in Preview (hangar loadout menu), Local, and Remote so stores cull cleanly in every view!
        public override bool Enabled => owner.Mode != PB264SimMode.None && Aircraft != null;

        internal void MarkDirty() => dirty = true;

        protected internal override void OnModeChanged(PB264SimMode previous, PB264SimMode current)
        {
            dirty = true;
            RefreshAll();
        }

        protected override void FrameStep(float dt)
        {
            if (dirty)
            {
                RefreshAll();
                return;
            }
            UpdateVisibility(force: false);
        }

        protected override void RestoreNative()
        {
            for (int s = 0; s < setStores.Length; s++)
            {
                var list = setStores[s];
                for (int i = 0; i < list.Count; i++)
                    if (list[i] != null) list[i].forceRenderingOff = false;
            }
            SetLegacyRacksHidden(false);
        }

        void RefreshAll()
        {
            dirty = false;
            var wm = Aircraft?.weaponManager;
            var sets = wm?.hardpointSets;
            if (sets == null || sets.Length < 3) return;

            bool anyPacked = false;
            for (int s = 0; s < 3; s++)
            {
                var list = setStores[s];
                list.Clear();
                var hs = sets[s];
                if (hs != null)
                {
                    var wmMount = hs.mount.WeaponMount;
                    if (wmMount != null && PB264PayloadBuilder.IsPackedKey(wmMount.jsonKey))
                        anyPacked = true;
                    if (hs.hardpoints != null)
                    {
                        for (int h = 0; h < hs.hardpoints.Count; h++)
                        {
                            var tf = hs.hardpoints[h]?.transform;
                            if (tf != null) list.AddRange(tf.GetComponentsInChildren<Renderer>(true));
                        }
                    }
                }
            }

            SetLegacyRacksHidden(anyPacked);
            UpdateVisibility(force: true);
        }

        void UpdateVisibility(bool force)
        {
            var sets = Aircraft?.weaponManager?.hardpointSets;
            if (sets == null || sets.Length < 3) return;

            for (int s = 0; s < 3; s++)
            {
                var list = setStores[s];
                if (list.Count == 0) continue;
                bool visible = IsSetOpen(sets[s]);
                if (!force && visible == setShown[s]) continue;
                setShown[s] = visible;
                for (int i = 0; i < list.Count; i++)
                {
                    var r = list[i];
                    if (r != null) r.forceRenderingOff = !visible;
                }
            }
        }

        static bool IsSetOpen(HardpointSet set)
        {
            if (set == null || set.hardpoints == null || DoorOpenAmount == null) return true;
            bool sawDoor = false;
            for (int h = 0; h < set.hardpoints.Count; h++)
            {
                var doors = set.hardpoints[h]?.bayDoors;
                if (doors == null) continue;
                for (int i = 0; i < doors.Length; i++)
                {
                    var d = doors[i];
                    if (d == null) continue;
                    sawDoor = true;
                    if (DoorOpenAmount(d) > 0.002f) return true;
                }
            }
            return !sawDoor;
        }

        void EnsureLegacyRacks()
        {
            if (legacyRacksScanned) return;
            legacyRacksScanned = true;
            legacyRackRenderers.Clear();
            var rootPart = owner.Parts?.Find(PB264Names.Root);
            Transform rootTf = rootPart != null ? rootPart.transform : Aircraft.transform;
            if (rootTf == null) return;
            foreach (var mr in rootTf.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (mr != null && mr.gameObject.name.StartsWith("BayRacks", StringComparison.Ordinal))
                    legacyRackRenderers.Add(mr);
            }
        }

        void SetLegacyRacksHidden(bool hide)
        {
            EnsureLegacyRacks();
            if (legacyRacksHidden == hide && legacyRackRenderers.Count > 0)
            {
                // Still assert on refresh in case LODs or repair touched renderers.
            }
            legacyRacksHidden = hide;
            for (int i = 0; i < legacyRackRenderers.Count; i++)
            {
                var mr = legacyRackRenderers[i];
                if (mr != null) mr.forceRenderingOff = hide;
            }
        }
    }
}
