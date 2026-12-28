using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace C17
{
    /// <summary>
    /// Way of a load out of the hold. The native code decides when a unit goes and what is left; on the C-17 it leaves from its own
    /// place on the floor, over the ramp, and becomes a real unit only behind the ramp end: tipped over the edge in the air, standing on
    /// the ground behind the toes when parked. Release limits hold for players only, the AI needs the native "open, wait, drop".
    /// </summary>
    internal static class Airdrop
    {
        internal const float MinSpeed = 60f, MaxSpeed = 130f, MinHeight = 90f;      // m/s, m over the ground
        internal const float MaxBankSin = .4226f, MinPitch = -6f, MaxPitch = 14f;   // 25 degrees of bank
        internal const float GroundSpeed = 2f;
        const float AirPull = 8f, AirTop = 10f, GroundPull = 3f, GroundTop = 4f;    // m/s2 and m/s along the floor
        const float Tip = 14f;                                                      // degrees tail down when the middle passes the ramp end
        const float TipFrom = 2.2f;                                                 // m before the ramp end
        const float DropLimit = 100f;                                               // impact tolerance of the game's own droppable cargo; 50 is the value of a unit without one

        internal static bool Own(Unit u) => u && Plugin.Definition && u.definition == Plugin.Definition;

        internal static void InstallPatches(Harmony h)
        {
            HarmonyMethod M(string name) => new HarmonyMethod(typeof(Airdrop), name);
            // A hook that finds no target costs one function, not the aircraft.
            void Try(string what, Action patch) { try { patch(); } catch (Exception e) { Debug.LogError("[C-17] " + what + " not patched: " + e); } }
            // The number behind the name of a remote call changes with the game version.
            System.Reflection.MethodInfo Call(Type type) => AccessTools.GetDeclaredMethods(type).Single(m => m.Name.StartsWith("UserCode_RpcAirdrop_", StringComparison.Ordinal));
            Try("way out", () => h.Patch(AccessTools.DeclaredMethod(typeof(CarriedUnit), nameof(CarriedUnit.Deploy)), prefix: M(nameof(Leave))));
            Try("release", () => h.Patch(AccessTools.DeclaredMethod(typeof(UnitCargo), nameof(UnitCargo.Fire)), prefix: M(nameof(Guard))));
            Try("release without tail", () => h.Patch(AccessTools.DeclaredMethod(typeof(UnitCargo), nameof(UnitCargo.ServerCargoDrop)), prefix: M(nameof(NoTail))));
            Try("vehicle parachutes", () => h.Patch(Call(typeof(GroundVehicle)), prefix: M(nameof(VehicleChutes))));
            Try("container parachutes", () => h.Patch(Call(typeof(Container)), prefix: M(nameof(ContainerChutes))));
            Try("joint release", () => h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart), nameof(AeroPart.ApplyDamage)), prefix: M(nameof(RememberRelease)), postfix: M(nameof(PreserveRelease))));
            Try("pallets", () => Pallets.InstallPatches(h));
            Try("load menu", () => LoadMenu.InstallPatches(h));
        }

        // Damage rescales the joints of a part. A joint that was let go in the same step because its carrier broke would hold again.
        static void RememberRelease(AeroPart __instance, out Joint __state)
        {
            __state = null;
            if (!(__instance.parentUnit is Aircraft a) || !Own(a) || !a.LocalSim) return;
            var links = __instance.Joints;
            if (links == null || links.Length != 1 || !links[0].tensor || links[0].tensor.parentUnit != a) return;
            var link = links[0].joint;
            if (link && link.breakForce == 0f && link.breakTorque == 0f) __state = link;
        }
        static void PreserveRelease(Joint __state) { if (__state) __state.breakForce = __state.breakTorque = 0f; }

        // ---- release

        static bool Guard(Unit owner)
        {
            if (!Own(owner)) return true;
            var a = (Aircraft)owner;
            var hold = Hold.Of(a);
            if (!hold) return true;
            if (hold.door.Lost) { hold.Tell("RELEASE: RAMP LOST"); return false; }
            if (a.Player == null || !a.LocalSim) return true;
            hold.Refresh();
            if (hold.Refusal == null) return true;
            hold.Tell("RELEASE: " + hold.Refusal);
            return false;
        }
        static bool NoTail(UnitCargo __instance)
        {
            var hold = Hold.Of(__instance.GetAircraft());
            return !hold || !hold.door.Lost;
        }

        static bool Leave(CarriedUnit __instance, UnitPart ___part, Unit ___attachedUnit, UnitDefinition ___definition, ref UniTask __result)
        {
            if (!(___attachedUnit is Aircraft a) || !Own(a)) return true;
            var door = a.GetComponent<RampDoor>();
            if (!door) return true;
            __result = Slide(__instance, ___part, a, ___definition, door);
            return false;
        }

        /// <summary>Height and pitch of a load on its way out. behind = metres from the ramp hinge to its middle, positive aft; the result is
        /// the floor line under the middle, over the hold floor, and the pitch in degrees, positive tail down.</summary>
        internal static void Path(float behind, float length, float down, bool ground, out float height, out float pitch)
        {
            if (ground)
            {
                // Two points of support at .35 of the length: over the crest at the hinge, down the ramp, off its end.
                float a = Line(behind - length * .35f, down), b = Line(behind + length * .35f, down);
                height = (a + b) * .5f;
                pitch = Mathf.Atan2(a - b, length * .7f) * Mathf.Rad2Deg;
                return;
            }
            float past = behind - Rig.RampLength;
            float t = Mathf.Clamp01((past + TipFrom) / TipFrom);
            pitch = Tip * t * t;
            height = Mathf.Max(0f, -past) * Mathf.Sin(pitch * Mathf.Deg2Rad);      // turns about the ramp end
        }
        static float Line(float behind, float down)
        {
            if (behind <= 0f || down <= 0f) return 0f;
            const float reach = Rig.RampLength + Rig.RampToe;
            float r = down * Mathf.Deg2Rad;
            return behind < reach * Mathf.Cos(r) ? -behind * Mathf.Tan(r) : -reach * Mathf.Sin(r);
        }

        static async UniTask Slide(CarriedUnit load, UnitPart part, Aircraft a, UnitDefinition def, RampDoor door)
        {
            CancellationToken stop = load.destroyCancellationToken;
            var t = load.transform;
            var floor = t.parent;
            bool drop = a.radarAlt > 5f;
            // The hinge in the frame of the hold mount.
            float sill = floor.InverseTransformPoint(a.transform.TransformPoint(new Vector3(0f, Rig.HoldFloor, RampDoor.Sill))).z;
            float seat = t.localPosition.y, half = def.length * .5f, speed = 0f;
            float end = drop ? Rig.RampLength : Rig.RampLength + Rig.RampToe + half + .4f;
            float spread = 2f * TargetCalc.SignedSqrt(2f * UnityEngine.Random.value - 1f);
            while (sill - t.localPosition.z < end)
            {
                door.OpenDoor(3f);
                speed = Mathf.MoveTowards(speed, drop ? AirTop : GroundTop, (drop ? AirPull : GroundPull) * Time.deltaTime);
                float z = t.localPosition.z - speed * Time.deltaTime;
                Path(sill - z, def.length, door.Down, !drop, out float height, out float pitch);
                t.localPosition = new Vector3(t.localPosition.x, seat + height, z);
                t.localRotation = Quaternion.Euler(-pitch, 0f, 0f);
                await UniTask.Yield();
                if (stop.IsCancellationRequested) return;
            }
            await UniTask.WaitForFixedUpdate();
            if (stop.IsCancellationRequested) return;

            var back = Vector3.ProjectOnPlane(t.forward, a.transform.up).normalized;
            var velocity = part.rb.GetPointVelocity(t.position) - back * speed;
            if (a.IsServer)
            {
                load.gameObject.SetActive(false);
                Player player = a.GetPlayer();
                var unit = NetworkSceneSingleton<Spawner>.i.SpawnUnit(def, t.position, t.rotation, velocity, a, player);
                if (unit)
                {
                    var hulls = Apart(a, unit);
                    if (unit.TryGetComponent<Rigidbody>(out var body)) body.linearVelocity = velocity;
                    if (unit is GroundVehicle vehicle) { if (drop) vehicle.RpcAirdrop(a); else vehicle.DeployFromRamp(a); }
                    if (unit is Container box) { if (drop) box.RpcAirdrop(a); else box.DeployFromRamp(a); }
                    unit.gameObject.AddComponent<ImpactDetector>().Initialize(Mathf.Max(def.impactTolerance, DropLimit), removeWhenSlow: true);
                    await Clear(stop, t, a, part, unit, body, drop, spread);
                    foreach (var (x, y) in hulls) if (x && y) Physics.IgnoreCollision(x, y, false);
                    if (stop.IsCancellationRequested) return;
                }
            }
            UnityEngine.Object.Destroy(load.gameObject);
        }

        // The hulls are convex and closed: the unit is spawned inside the outline of the open tail. A container keeps its colliders in the native code.
        static List<(Collider, Collider)> Apart(Aircraft a, Unit unit)
        {
            var pairs = new List<(Collider, Collider)>();
            var contacts = a.GetComponent<HullContacts>();
            if (!contacts) return pairs;
            foreach (var y in unit.GetComponentsInChildren<Collider>(true))
            {
                if (y.isTrigger) continue;
                foreach (var x in contacts.shapes)
                    if (x) { Physics.IgnoreCollision(x, y, true); pairs.Add((x, y)); }
            }
            return pairs;
        }

        // Until the unit is well clear. On the ground it is pushed aft as the native code does it, in the air it falls.
        static async UniTask Clear(CancellationToken stop, Transform from, Aircraft a, UnitPart part, Unit unit, Rigidbody body, bool drop, float spread)
        {
            float way = 0f;
            while (!stop.IsCancellationRequested && way < 10f + a.maxRadius && body && a)
            {
                way = Vector3.Distance(from.position, unit.transform.position);
                if (!drop)
                {
                    var ahead = a.transform.forward;
                    if (way > 10f)
                    {
                        ahead += a.transform.right * spread;
                        if (a.radarAlt > 1f || a.speed > 10f) break;
                    }
                    var u = unit.transform;
                    float turn = TargetCalc.GetAngleOnAxis(u.forward, ahead, u.up);
                    body.AddRelativeTorque(0f, Mathf.Clamp(turn, -6f, 6f), 0f, ForceMode.Acceleration);
                    var push = -u.forward * Mathf.Min(700f / Mathf.Max(way, 1f), 25f);
                    push.y = 0f;
                    var brake = -(body.linearVelocity - part.rb.GetPointVelocity(u.position - u.forward * 3f)) * 3f;
                    brake.y = 0f;
                    body.AddForce(push + brake, ForceMode.Acceleration);
                }
                await UniTask.WaitForFixedUpdate();
            }
        }

        // ---- parachutes
        // The game gives a parachute frame to units up to 20 t only, and sets the drag of a canopy from the mass of the load. Above about 3,300
        // per canopy the canopies of 40 kg swing up. A heavier unit, or one without a frame, gets a copy of the frame with six canopies in which
        // canopy mass, line stiffness and the push between the canopies grow with the drag: all accelerations stay those of a 20 t vehicle.
        // The frame goes on the unit that left a C-17, never on the shared prefab. The RPC runs on every machine, so all see it.

        const float MostDrag = 20000f / 6f;
        static readonly AccessTools.FieldRef<Container, GameObject> BoxFrame = AccessTools.FieldRefAccess<Container, GameObject>("parachuteSystem");
        static readonly AccessTools.FieldRef<GroundVehicle, GameObject> VehicleFrame = AccessTools.FieldRefAccess<GroundVehicle, GameObject>("parachuteSystem");
        static readonly AccessTools.FieldRef<CargoDeploymentSystem, List<Parachute>> Canopies = AccessTools.FieldRefAccess<CargoDeploymentSystem, List<Parachute>>("listParachutes");
        static readonly AccessTools.FieldRef<CargoDeploymentSystem, float> DescentRate = AccessTools.FieldRefAccess<CargoDeploymentSystem, float>("relativeDescentRate"),
            Apartness = AccessTools.FieldRefAccess<CargoDeploymentSystem, float>("radialStiffness");
        static readonly AccessTools.FieldRef<Parachute, float> CanopyMass = AccessTools.FieldRefAccess<Parachute, float>("canopyMass"),
            LineSpring = AccessTools.FieldRefAccess<Parachute, float>("lineSpring");
        static readonly Dictionary<UnitDefinition, GameObject> frames = new Dictionary<UnitDefinition, GameObject>();
        static Transform shelf;

        static void VehicleChutes(GroundVehicle __instance, Unit ownerUnit)
        {
            if (Own(ownerUnit)) Strengthen(__instance, ref VehicleFrame(__instance));
        }
        static void ContainerChutes(Container __instance, [HarmonyArgument("parentUnit")] Unit ownerUnit)
        {
            if (Own(ownerUnit)) Strengthen(__instance, ref BoxFrame(__instance));
        }
        static void Strengthen(Unit unit, ref GameObject frame)
        {
            try
            {
                var strong = Frame(unit.definition, frame);
                if (strong) frame = strong;
            }
            catch (Exception e) { Debug.LogError("[C-17] parachutes of " + unit.unitName + ": " + e); }
        }
        internal static float Drag(GameObject frame, UnitDefinition def)
        {
            var system = frame.GetComponent<CargoDeploymentSystem>();
            return def.mass / (DescentRate(system) * Canopies(system).Count);
        }
        internal static GameObject Frame(UnitDefinition def, GameObject own)
        {
            if (frames.TryGetValue(def, out var known) && known) return known;
            if (own && Drag(own, def) <= MostDrag * 1.01f) return null;
            if (own && shelf && own.transform.parent == shelf) return null;
            if (!Encyclopedia.Lookup.TryGetValue("6x6_1_AA", out var model) || !model.unitPrefab.TryGetComponent<GroundVehicle>(out var donor)) return null;
            var six = VehicleFrame(donor);
            if (!six) return null;
            if (!shelf)
            {
                var holder = new GameObject("C17 parachute frames");
                holder.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(holder);
                shelf = holder.transform;
            }
            var copy = UnityEngine.Object.Instantiate(six, shelf);
            copy.name = six.name + " " + def.jsonKey;
            float more = Mathf.Max(1f, Drag(copy, def) / MostDrag);
            var system = copy.GetComponent<CargoDeploymentSystem>();
            Apartness(system) *= more;
            foreach (var chute in Canopies(system)) { CanopyMass(chute) *= more; LineSpring(chute) *= more; }
            frames[def] = copy;
            Rigging.Log("parachutes for " + def.jsonKey + ": " + def.mass.ToString("F0") + " kg on " + Canopies(system).Count + " canopies, factor " + more.ToString("F2"));
            return copy;
        }

        // ---- estimate for the drop page: throw ahead of the release point and time to the ground, still air.
        // One second of free fall, three to four until the canopies are full, then a steady sink rate. The drag of a canopy of the game grows with speed, not with its square.

        internal static void Estimate(Aircraft a, out float ahead, out float seconds)
        {
            ahead = seconds = 0f;
            float height = a.radarAlt;
            if (height < 5f || !a.rb) return;
            var v = a.rb.linearVelocity;
            Ballistic(height, new Vector2(v.x, v.z).magnitude - AirTop, v.y, a.GetAirDensity(), out ahead, out seconds, out _);
        }
        internal static void Ballistic(float height, float along, float up, float density, out float ahead, out float seconds, out float sink)
        {
            ahead = seconds = 0f;
            const float dt = .1f;
            float open = 0f, y = height, full = Mathf.Max(.2f, density);
            for (int i = 0; i < 80 && y > 0f; i++)
            {
                if (seconds > 1f) open = Mathf.Min(1f, open + .333f * dt);
                float k = seconds > 1f ? full * (.1f + open * (.064f + open * (1.332f - open * .496f))) : 0f;      // drag curve of the canopies: .1 folded, 1 full
                along -= along * Mathf.Min(1f, k * dt);
                up -= (9.81f + up * k) * dt;
                ahead += along * dt; y += up * dt; seconds += dt;
            }
            sink = -up;
            if (y > 0f) { sink = 9.81f / full; seconds += y * full / 9.81f; ahead += along / full; }
        }
    }
}
