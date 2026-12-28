using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace AN225
{
    /// <summary>One spawned pallet mount of the Armory on its rail: the cradles, their rounds and the mass of the empty frames.</summary>
    public sealed class PalletRack : MonoBehaviour
    {
        internal sealed class Cradle
        {
            internal Transform frame;
            internal int rank;
            internal MountedMissile[] rounds;
            internal Vector3 middle;            // of the floor area, mount frame
            internal Vector3 place;             // the same, aircraft frame
            internal float width, length;
            internal bool away;                 // the frame has left and its mass is off the aircraft
        }
        internal Hardpoint point;
        internal Cradle[] cradles = Array.Empty<Cradle>();
        internal string label = "";
        internal float share;                   // kg of one empty cradle
        internal Vector3 middle;                // of the whole mount, mount frame
        internal float width, length;
        Transform[] extras = Array.Empty<Transform>();      // racks drawn apart from the cradles: they go with the last one

        internal void Read(Hardpoint hardpoint, WeaponMount mount)
        {
            point = hardpoint;
            label = mount.info ? mount.info.weaponName : mount.mountName;
            var rounds = GetComponentsInChildren<MountedMissile>(true);
            var list = new List<Cradle>();
            Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
            foreach (var (frame, a, b) in Pallets.Frames(transform))
            {
                int rank = Pallets.Rank(frame);
                list.Add(new Cradle { frame = frame, rank = rank, rounds = rounds.Where(r => Pallets.Rank(r.transform) == rank).ToArray(),
                                      middle = new Vector3((a.x + b.x) * .5f, a.y, (a.z + b.z) * .5f), width = b.x - a.x, length = b.z - a.z });
                low = Vector3.Min(low, a); high = Vector3.Max(high, b);
            }
            cradles = list.OrderBy(c => c.middle.z).ToArray();
            if (cradles.Length == 0) return;
            share = mount.emptyMass / cradles.Length;
            extras = transform.Cast<Transform>().Where(t => Pallets.Rank(t) < 0 && t.GetComponentInChildren<MeshRenderer>(true)).ToArray();
            middle = new Vector3((low.x + high.x) * .5f, low.y, (low.z + high.z) * .5f);
            width = high.x - low.x; length = high.z - low.z;
        }
        internal int RoundsLeft(int k) { int n = 0; foreach (var r in cradles[k].rounds) if (r && r.ammo > 0) n++; return n; }
        internal float MassOf(int k)
        {
            float kg = cradles[k].away ? 0f : share;
            foreach (var r in cradles[k].rounds) if (r && r.ammo > 0) kg += r.info.massPerRound;
            return kg;
        }
        internal bool Holds(int k, Weapon round) => Array.IndexOf(cradles[k].rounds, round) >= 0;
        internal int IndexOf(Weapon round) { for (int k = 0; k < cradles.Length; k++) if (Holds(k, round)) return k; return -1; }

        /// <summary>Mass of a frame that leaves, or comes back with a rearm.</summary>
        internal void SetAway(int k, bool away)
        {
            if (cradles[k].away == away) return;
            cradles[k].away = away;
            if (point != null && point.part) point.ModifyMass(away ? -share : share);
        }
        /// <summary>The native rearm brings back the rounds, not the frame under them.</summary>
        internal void Follow(int k)
        {
            var c = cradles[k];
            if (!c.away || !c.frame || c.frame.parent != transform || RoundsLeft(k) == 0) return;
            c.frame.gameObject.SetActive(true);
            foreach (var t in extras) if (t) t.gameObject.SetActive(true);
            SetAway(k, false);
        }
        internal IEnumerable<Transform> LastOut() => cradles.All(c => c.away) ? extras : Array.Empty<Transform>();
        /// <summary>Before the native code takes the empty mass of the whole mount off the aircraft.</summary>
        internal void Settle() { for (int k = 0; k < cradles.Length; k++) SetAway(k, false); }
    }

    /// <summary>
    /// Air launch from pallets. Only the Armory owns the weapons; the An-225 has twelve rails for its pallet mounts *_PalletB1..B4 and puts them
    /// on its own floor: row by row, two abreast where they fit, their mass centre at Fit.Balance as far as the floor allows. One trigger pull drops one cradle: it runs over the ramp with
    /// all its rounds, opens a drogue and lets them go one after another. Hold and rails exclude each other.
    /// </summary>
    internal static class Pallets
    {
        internal const float MinHeight = 200f;                      // m over the ground, for players: the last round leaves 5 s after the ramp end and falls before it flies
        internal const float FirstRound = 1.48f, Between = .155f;   // s after the ramp end
        const float Pull = 8f, Top = 12f, Tall = 2f;                // m/s2, m/s along the floor; m, the tallest pallet
        static readonly string[] Known = { "HC74_ALMC450", "HC74_AGM99", "HC74_GBM500LR", "HC74_PAB250", "HC74_DEMOLITION", "HC74_MATTOCK",
                                           "HC74_HATCHET", "HC74_CHISEL", "HC74_GK1500", "ARMORY_WEST_RUSTY_DAGGER", "ARMORY_WEST_BARRACUDA" };
        static readonly AccessTools.FieldRef<Weapon, Hardpoint> Point = AccessTools.FieldRefAccess<Weapon, Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<WeaponStation, int> Following = AccessTools.FieldRefAccess<WeaponStation, int>("weaponIndex");

        internal static bool IsPallet(WeaponMount m) => m && m.jsonKey != null && m.jsonKey.IndexOf("_PalletB", StringComparison.Ordinal) > 0;
        static bool OnRail(Weapon w) => w && Point(w) is Hardpoint hp && IsPallet(hp.mount.WeaponMount);
        internal static int Rank(Transform t)
        {
            var p = t.name.Split('_');
            return p.Length >= 2 && int.TryParse(p[1], out int x) ? x : -1;
        }
        internal static MountedMissile NextRound(WeaponStation st)
        {
            if (st == null || st.Weapons == null) return null;
            int i = Following(st);
            return i >= 0 && i < st.Weapons.Count && st.Weapons[i] is MountedMissile m && OnRail(m) ? m : null;
        }
        /// <summary>Cradle frames under a mount with the corners of their floor area in the frame of the mount.</summary>
        internal static IEnumerable<(Transform frame, Vector3 low, Vector3 high)> Frames(Transform mount)
        {
            foreach (var f in mount.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!f.name.StartsWith("cradle_", StringComparison.Ordinal) || !f.sharedMesh) continue;
                var box = f.sharedMesh.bounds;
                Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
                for (int c = 0; c < 8; c++)
                {
                    var corner = box.center + Vector3.Scale(box.extents, new Vector3((c & 1) * 2 - 1, (c >> 1 & 1) * 2 - 1, (c >> 2 & 1) * 2 - 1));
                    corner = mount.InverseTransformPoint(f.transform.TransformPoint(corner));
                    low = Vector3.Min(low, corner); high = Vector3.Max(high, corner);
                }
                yield return (f.transform, low, high);
            }
        }

        // ---- rails and presets

        internal static void AddRails(Aircraft a, List<HardpointSet> sets, UnitPart owner, Transform floor, Transform camera, BayDoor door)
        {
            for (int r = 0; r < PalletPlan.Rails; r++)
            {
                sets[0].precludingHardpointSets.Add((byte)(1 + r));
                var at = Fit.Node(owner.transform, "AN225_Rail_" + (r + 1), a, a.transform.InverseTransformPoint(floor.position));
                var set = new HardpointSet { name = "Pallet " + (r + 1), precludingHardpointSets = new List<byte> { 0 }, weaponOptions = new List<WeaponMount> { null } };
                set.hardpoints.Add(Fit.Point(owner, at, camera, door, -1));
                sets.Add(set);
            }
        }

        /// <summary>After the Armory: offers every pallet family that is there and adds one full preset per family.</summary>
        internal static void Bind(AircraftDefinition def, IEnumerable<WeaponMount> mounts)
        {
            var sets = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            if (sets.Length != Fit.Sets || sets[1].weaponOptions.Count > 1) return;
            var book = new Dictionary<string, WeaponMount[]>();
            foreach (var m in mounts)
            {
                if (!IsPallet(m) || !m.prefab || !m.IsAllowed(false)) continue;
                int cut = m.jsonKey.LastIndexOf("_PalletB", StringComparison.Ordinal);
                if (!int.TryParse(m.jsonKey.Substring(cut + 8), out int row) || row < 1 || row > 4) continue;
                string family = m.jsonKey.Substring(0, cut);
                if (!book.TryGetValue(family, out var four)) book[family] = four = new WeaponMount[4];
                four[row - 1] = m;
            }
            var ap = def.aircraftParameters;
            var rows = ap.StandardLoadouts.ToList();
            int offered = 0;
            foreach (string family in Known.Where(book.ContainsKey).Concat(book.Keys.Where(k => Array.IndexOf(Known, k) < 0).OrderBy(k => k, StringComparer.Ordinal)).ToArray())
            {
                var four = book[family];
                var size = four.All(m => m) ? Size(four[0].prefab.transform) : default;
                float kg = four.All(m => m) ? four.Max(Full) : 0f;
                int n = size.y > 0f ? PalletPlan.Most(size.x, size.y, kg, Fit.Width, Fit.Length, Fit.PalletKg) : 0;
                if (n == 0) { Rigging.Log("pallets " + family + " not offered: " + (size.y > 0f ? size.x.ToString("F2") + " x " + size.y.ToString("F2") + " m, " + kg.ToString("F0") + " kg" : "incomplete")); continue; }
                var load = new WeaponMount[sets.Length];
                int rounds = 0;
                for (int r = 0; r < PalletPlan.Rails; r++)
                {
                    var m = four[r % 4];
                    if (!sets[1 + r].weaponOptions.Contains(m)) sets[1 + r].weaponOptions.Add(m);
                    if (r < n) { load[1 + r] = m; rounds += m.ammo; }
                }
                string title = "Rapid Dragon - " + (four[0].info ? four[0].info.weaponName : family) + " x" + rounds;
                rows.Add(new StandardLoadout { Name = title, FuelRatio = Presets.Fuel(kg * n), loadout = Presets.Row(load) });
                offered++;
                Rigging.Log(title + " | " + n + " pallets " + size.x.ToString("F2") + " x " + size.y.ToString("F2") + " m | " + (kg * n).ToString("F0") + " kg");
            }
            ap.StandardLoadouts = rows.ToArray();
            Rigging.Log("pallet families offered: " + offered + ", " + rows.Count + " presets");
        }
        static Vector2 Size(Transform mount)
        {
            Vector3 low = Vector3.positiveInfinity, high = Vector3.negativeInfinity;
            foreach (var (_, a, b) in Frames(mount)) { low = Vector3.Min(low, a); high = Vector3.Max(high, b); }
            return float.IsInfinity(low.x) ? Vector2.zero : new Vector2(high.x - low.x, high.z - low.z);
        }
        // WeaponMount.mass is filled by the game in its own order; the parts of the sum are always there.
        internal static float Full(WeaponMount m) => Mathf.Max(m.mass, m.emptyMass + (m.info ? m.info.massPerRound * m.ammo : 0f));

        // ---- mounting

        internal static void InstallPatches(Harmony h)
        {
            HarmonyMethod M(string name) => new HarmonyMethod(typeof(Pallets), name);
            h.Patch(AccessTools.DeclaredMethod(typeof(HardpointSet), nameof(HardpointSet.SpawnMounts)), prefix: M(nameof(Room)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)), postfix: M(nameof(Stand)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Hardpoint), nameof(Hardpoint.RemoveMount)), prefix: M(nameof(Settle)));
            h.Patch(AccessTools.DeclaredMethod(typeof(WeaponManager), "SalvoFire"), prefix: M(nameof(OnePerPull)));
            h.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation), nameof(WeaponStation.LaunchMount)), prefix: M(nameof(Launch)));
            h.Patch(AccessTools.DeclaredMethod(typeof(MountedMissile), "RailLaunch"), prefix: M(nameof(Intercept)));
        }

        static IEnumerable<PalletRack> Aboard(Aircraft a)
        {
            var sets = a.weaponManager.hardpointSets;
            for (int i = 1; i < sets.Length; i++)
            {
                var spawned = sets[i].hardpoints[0].GetSpawnedPrefab();
                if (spawned && spawned.TryGetComponent<PalletRack>(out var rack) && rack.cradles.Length > 0) yield return rack;
            }
        }
        static PalletPlan.Pad PadOf(PalletRack r) => new PalletPlan.Pad { width = r.width, length = r.length, mass = Full(r.point.mount.WeaponMount) };

        // A hand-made mix can be longer or heavier than the hold: the pallet that does not fit any more is left out, the same on every machine.
        // Its rail is emptied as WeaponManager.LoadHardpointSet does it for an empty choice: SpawnMounts itself throws on an empty mount.
        static bool Room(HardpointSet __instance, Aircraft aircraft, Loadout.Mount mount)
        {
            if (!Airdrop.Own(aircraft) || !IsPallet(mount.WeaponMount)) return true;
            var size = Size(mount.WeaponMount.prefab.transform);
            var own = new PalletPlan.Pad { width = size.x, length = size.y, mass = Full(mount.WeaponMount) };
            var pads = new List<PalletPlan.Pad>();
            var sets = aircraft.weaponManager.hardpointSets;
            for (int i = 1; i < sets.Length; i++)
            {
                if (sets[i] == __instance) { pads.Add(own); continue; }
                var spawned = sets[i].hardpoints[0].GetSpawnedPrefab();
                if (spawned && spawned.TryGetComponent<PalletRack>(out var rack) && rack.cradles.Length > 0) pads.Add(PadOf(rack));
            }
            if (PalletPlan.Pack(pads, Fit.Width, Fit.Length, Fit.PalletKg)) return true;
            Rigging.Log(__instance.name + ": no room for " + mount.WeaponMount.jsonKey + ", left out");
            __instance.RemoveMounts();
            return false;
        }

        static void Stand(Hardpoint __instance, Aircraft aircraft, Loadout.Mount mount, GameObject __result)
        {
            if (!__result || !Airdrop.Own(aircraft) || !IsPallet(mount.WeaponMount)) return;
            var fresh = __result.AddComponent<PalletRack>();
            fresh.Read(__instance, mount.WeaponMount);
            if (fresh.cradles.Length == 0) { Rigging.Log(mount.WeaponMount.jsonKey + " has no cradle, it stays where the game put it"); return; }
            // The place of a pallet depends on those behind it, so all of them are set again.
            var racks = Aboard(aircraft).ToList();
            var pads = racks.Select(PadOf).ToList();
            PalletPlan.Pack(pads, Fit.Width, Fit.Length, Fit.PalletKg);
            float rear = Rig.Datum - Fit.Rear + PalletPlan.Forward(pads, Fit.Length, Fit.Rear - Fit.Balance);
            var root = aircraft.transform;
            for (int i = 0; i < racks.Count; i++)
            {
                var rack = racks[i];
                var rail = rack.transform.parent;
                var place = new Vector3(pads[i].x, Rig.HoldFloor, rear + pads[i].aft + rack.length * .5f);
                rack.transform.localPosition = rail.InverseTransformPoint(root.TransformPoint(place)) - rack.transform.localRotation * rack.middle;
                foreach (var c in rack.cradles) c.place = root.InverseTransformPoint(rack.transform.TransformPoint(c.middle));
            }
            // Release order: rearmost cradle first, port before starboard. The native sort is not stable, so every round gets a number of its own.
            int n = 0;
            foreach (var c in racks.SelectMany(r => r.cradles).OrderBy(c => Mathf.Round(c.place.z * 10f)).ThenBy(c => c.place.x))
            {
                int k = 0;
                foreach (var round in c.rounds.OrderBy(r => r.priority % 100).ThenBy(r => r.transform.GetSiblingIndex())) round.priority = n * 100 + k++;
                n++;
            }
        }
        static void Settle(Hardpoint __instance)
        {
            var spawned = __instance.GetSpawnedPrefab();
            if (spawned && spawned.TryGetComponent<PalletRack>(out var rack)) rack.Settle();
        }

        // ---- release

        [ThreadStatic] static bool dispatch;
        static readonly HashSet<PalletRack> busy = new HashSet<PalletRack>();

        // Salvo fire pulls the trigger once per target. A pallet shares the targets between its rounds: one pull, one cradle.
        static bool OnePerPull(WeaponManager __instance, Aircraft ___aircraft, List<Unit> targets, ref UniTask __result)
        {
            if (!Airdrop.Own(___aircraft) || ___aircraft.remoteSim) return true;
            var st = __instance.currentWeaponStation;
            if (!NextRound(st)) return true;
            st.SalvoInProgress = false;
            st.LaunchMount(___aircraft, targets.FirstOrDefault(), default(GlobalPosition));
            __result = default;
            return false;
        }
        static bool Intercept(MountedMissile __instance, Unit owner, ref UniTask __result)
        {
            if (!dispatch || !Airdrop.Own(owner) || !OnRail(__instance)) return true;
            __result = default;
            return false;
        }
        static bool Launch(WeaponStation __instance, Unit owner, Unit target, GlobalPosition aimpoint)
        {
            if (dispatch || !Airdrop.Own(owner) || !(owner is Aircraft a) || a.remoteSim) return true;
            var first = NextRound(__instance);
            if (!first) return true;
            var rack = first.GetComponentInParent<PalletRack>();
            var hold = Hold.Of(a);
            if (!rack || !hold) return true;
            int k = rack.IndexOf(first);
            if (k < 0 || busy.Contains(rack) || !rack.point.part || rack.point.part.IsDetached() || !first.IsAttached()) return false;
            if (hold.door.Lost) { hold.Tell("RELEASE: RAMP LOST"); return false; }
            if (a.Player != null)
            {
                hold.Refresh();
                if (hold.Refusal != null) { hold.Tell("RELEASE: " + hold.Refusal); return false; }
            }
            if (Blocked(a, rack.cradles[k])) { hold.Tell("RELEASE: PALLET BEHIND IT"); return false; }
            busy.Add(rack);
            rack.point.SpringOpenBayDoors();
            var targets = a.weaponManager.GetTargetList().Where(u => u && !u.disabled).ToArray();
            Plugin.Instance.StartCoroutine(Drop(a, __instance, Following(__instance), rack, k, hold.door, targets.Length > 1 ? targets : new[] { target }, aimpoint));
            return false;
        }
        // Another family of a mixed load can stand between this cradle and the ramp.
        static bool Blocked(Aircraft a, PalletRack.Cradle own)
        {
            foreach (var rack in Aboard(a))
                for (int k = 0; k < rack.cradles.Length; k++)
                {
                    var c = rack.cradles[k];
                    if (c == own || c.away || rack.RoundsLeft(k) == 0) continue;
                    if (c.place.z < own.place.z - .5f && Mathf.Abs(c.place.x - own.place.x) < (c.width + own.width) * .5f) return true;
                }
            return false;
        }

        // One native debit per round. The mount owns all transforms before and after the drop, even if the aircraft is lost on the way.
        static IEnumerator Drop(Aircraft a, WeaponStation st, int start, PalletRack rack, int k, RampDoor door, Unit[] targets, GlobalPosition aim)
        {
            var saved = new List<(Transform t, Transform parent, Vector3 pos, Quaternion rot)>();
            var rounds = new List<MountedMissile>();
            GameObject module = null;
            bool own = true;
            try
            {
                for (float wait = 0; wait < RampDoor.Seconds + 3f && a && door && !door.Lost && !door.IsOpen(); wait += Time.deltaTime) { door.OpenDoor(3f); yield return null; }
                if (!a || a.disabled || !door || !door.IsOpen() || !rack || Following(st) != start) yield break;
                var c = rack.cradles[k];
                if (!c.frame || !rack.point.part || rack.point.part.IsDetached()) yield break;
                module = new GameObject("AN225_Pallet");
                var m = module.transform;
                m.SetPositionAndRotation(rack.transform.TransformPoint(c.middle), a.transform.rotation);
                void Move(Transform t) { saved.Add((t, t.parent, t.localPosition, t.localRotation)); t.SetParent(m, true); }
                dispatch = true;
                try
                {
                    for (int i = start; i < st.Weapons.Count; i++)
                    {
                        if (!(st.Weapons[i] is MountedMissile w) || !w || !rack.Holds(k, w) || !w.IsAttached()) break;
                        st.LaunchMount(a, targets[rounds.Count % targets.Length], aim);
                        if (Following(st) <= i) break;
                        rounds.Add(w); Move(w.transform);
                    }
                }
                finally { dispatch = false; }
                if (rounds.Count == 0) yield break;
                Move(c.frame);
                rack.SetAway(k, true);
                foreach (var t in rack.LastOut()) if (t) Move(t);
                m.SetParent(a.transform, true);
                float speed = 0f, behind = RampDoor.Sill - m.localPosition.z;
                float x = m.localPosition.x;
                while (m && a && !a.disabled && door && !door.Lost && behind < Rig.RampLength)
                {
                    door.OpenDoor(3f);
                    speed = Mathf.MoveTowards(speed, Top, Time.deltaTime * Pull);
                    behind += speed * Time.deltaTime;
                    Airdrop.Path(behind, c.length, Tall, 0f, 0f, false, out float height, out float pitch);
                    m.localPosition = new Vector3(x, Rig.HoldFloor + height, RampDoor.Sill - behind);
                    m.localRotation = Quaternion.Euler(-pitch, 0f, 0f);
                    yield return null;
                }
                if (!m || !a || a.disabled || behind < Rig.RampLength) yield break;
                busy.Remove(rack);
                own = false;
                m.SetParent(null, true);
                var pos = m.position.ToGlobalPosition();
                var vel = a.rb.GetPointVelocity(m.position) - a.transform.forward * speed;
                var canopy = Drogue(m);
                int gone = 0;
                float mass = rounds.Sum(w => w.info.massPerRound) + rack.share;
                for (float t = 0; t < 12f && a && m; t += Time.deltaTime)
                {
                    float dt = Mathf.Min(Time.deltaTime, .06f);
                    var x0 = pos.ToLocalPosition();
                    float u = Mathf.SmoothStep(0, 1, Mathf.Clamp01((t - .35f) / .95f));
                    canopy.localScale = new Vector3(u, u, 1f);
                    var rel = vel - a.GetWindVelocity();
                    vel += dt * (Physics.gravity - .5f * LevelInfo.GetAirDensity(x0.GlobalY()) * (3f + 54f * u * u) * rel.magnitude * rel / mass);
                    pos += vel * dt;
                    m.position = pos.ToLocalPosition();
                    if (rel.sqrMagnitude > 1f) m.rotation = Quaternion.Slerp(m.rotation, Quaternion.LookRotation(rel, Vector3.up), dt * 2f);
                    if (Physics.Linecast(x0, m.position, PhysicsLayers.StaticsMask | PhysicsLayers.ShipsMask)) break;
                    if (gone < rounds.Count && t > FirstRound + gone * Between)
                    {
                        var target = targets[gone % targets.Length];
                        var round = rounds[gone++];
                        if (!round) continue;
                        var info = round.info;
                        if (a.IsServer && info && info.weaponPrefab)
                        {
                            NetworkSceneSingleton<Spawner>.i.SpawnMissile(info.weaponPrefab, round.transform.position, m.rotation, vel - m.up * 2f, target && !target.disabled ? target : null, a);
                            if (a.NetworkHQ) a.NetworkHQ.missionStatsTracker.MunitionCost(a, info.costPerRound);
                        }
                        round.gameObject.SetActive(false);
                        Released?.Invoke(a, rack.label);
                        if (gone == rounds.Count) Rigging.Log("pallet of " + rack.label + ": " + gone + " rounds away");
                    }
                    yield return null;
                }
            }
            finally
            {
                if (own) busy.Remove(rack);
                foreach (var s in saved) if (s.t && s.parent)
                {
                    s.t.gameObject.SetActive(false);
                    s.t.SetParent(s.parent, false);
                    s.t.SetLocalPositionAndRotation(s.pos, s.rot);
                }
                if (module) UnityEngine.Object.Destroy(module);
            }
        }
        /// <summary>For tests: one round left a pallet.</summary>
        internal static event Action<Aircraft, string> Released;

        // ---- drogue: ribbed canopy ten metres behind the pallet, two cloth colours, lines as thin quads. Both faces have normals of their own.

        static Mesh canopyMesh;
        static Material[] cloth;
        static Transform Drogue(Transform body)
        {
            var go = new GameObject("AN225_Drogue");
            go.transform.SetParent(body, false);
            if (!canopyMesh)
            {
                var v = new List<Vector3>(); var fabric = new List<int>(); var trim = new List<int>();
                void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool dark)
                {
                    int i = v.Count;
                    v.AddRange(new[] { a, b, c, d, a, b, c, d });
                    (dark ? trim : fabric).AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3, i + 4, i + 6, i + 5, i + 4, i + 7, i + 6 });
                }
                Vector3 At(int j, float t)
                {
                    float phi = j * Mathf.PI / 24, r = (.32f + 3.46f * Mathf.Cos(t * 1.57f)) * (j % 2 == 0 ? .98f : 1.02f);
                    return new Vector3(r * Mathf.Cos(phi), 1 + r * Mathf.Sin(phi), -10 - 3.3f * Mathf.Sin(t * 1.57f));
                }
                for (int j = 0; j < 48; j++)
                {
                    for (int i = 0; i < 8; i++) Quad(At(j, i / 8f), At(j + 1, i / 8f), At(j + 1, (i + 1) / 8f), At(j, (i + 1) / 8f), i == 0 || i == 7 || j % 12 < 2);
                    if (j % 3 == 0) foreach (var edge in new[] { Vector3.up * .03f, Vector3.right * .03f }) Quad(Vector3.zero, edge, At(j, 0) + edge, At(j, 0), true);
                }
                canopyMesh = new Mesh { name = "AN225_Drogue", vertices = v.ToArray(), subMeshCount = 2 };
                canopyMesh.SetTriangles(fabric, 0); canopyMesh.SetTriangles(trim, 1);
                canopyMesh.RecalculateNormals(); canopyMesh.RecalculateBounds();
                var lit = Shader.Find("Universal Render Pipeline/Lit");
                cloth = new[] { new Material(lit) { color = new Color(.47f, .46f, .34f) }, new Material(lit) { color = new Color(.105f, .14f, .12f) } };
            }
            go.AddComponent<MeshFilter>().sharedMesh = canopyMesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = cloth;
            return go.transform;
        }
    }
}
