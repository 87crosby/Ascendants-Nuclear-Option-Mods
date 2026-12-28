using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using NuclearOption.Networking;
using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Way of a load out of the hold. The native code decides when a unit goes and what is left; on the An-225 it leaves from its own
    /// place on the floor, over the ramp, and becomes a real unit only behind the ramp end: tipped over the edge in the air, standing on
    /// the ground behind the toes when parked. Release limits hold for players only, the AI needs the native "open, wait, drop".
    /// </summary>
    internal static class Airdrop
    {
        // Slowest: flaps down it stalls at 54 m/s with 400 t and 69 m/s with 640 t (Flight). Fastest: what the canopies of the C-17 were
        // tried at, the same frames are used here. Height: the canopies need 3 to 4 s and 60 m, and 88 m of wing need room to pull up.
        internal const float MinSpeed = 75f, MaxSpeed = 130f, MinHeight = 120f;     // m/s, m over the ground
        // Bank: a load slides 43 m along the floor; at 15 degrees it is pushed aside with a quarter of its weight. Pitch: uphill it does not roll out.
        internal const float MaxBankSin = .2588f, MinPitch = -4f, MaxPitch = 10f;
        internal const float GroundSpeed = 1f;
        const float AirPull = 8f, AirTop = 12f, GroundPull = 3f, GroundTop = 4f;    // m/s2 and m/s along the floor
        const float Heavy = 45000f, HeavyPull = .8f, HeavyTop = 2.5f;               // kg; the same for a load over this on the ground
        const float Tip = 14f;                                                      // degrees tail down when the middle passes the ramp end, less for a tall load
        const float Lintel = 4.25f;                                                 // m over the floor: lower face of the lifted pressure door, less 4 cm
        const float Roof = 6.9f;                                                    // m over the floor: inside of the crown over the rear half of the hold
        const float TipFrom = 2.2f;                                                 // m before the ramp end
        const float DropLimit = 100f;                                               // impact tolerance of the game's own droppable cargo; 50 is the value of a unit without one

        internal static bool Own(Unit u) => u && Plugin.Definition && u.definition == Plugin.Definition;
        /// <summary>Oversize loads have no parachutes, and what is taller than the frames behind the ramp leaves on the ground only.</summary>
        internal static bool GroundOnly(UnitDefinition d) => d && (Loads.GroundOnly(d) || d.height > Fit.AirHeight + .001f);

        internal static void InstallPatches(Harmony h)
        {
            HarmonyMethod M(string name) => new HarmonyMethod(typeof(Airdrop), name);
            // A hook that finds no target costs one function, not the aircraft.
            void Try(string what, Action patch) { try { patch(); } catch (Exception e) { Debug.LogError("[An-225] " + what + " not patched: " + e); } }
            // The number behind the name of a remote call changes with the game version.
            System.Reflection.MethodInfo Call(Type type) => AccessTools.GetDeclaredMethods(type).Single(m => m.Name.StartsWith("UserCode_RpcAirdrop_", StringComparison.Ordinal));
            Try("place in the hold", () => h.Patch(AccessTools.DeclaredMethod(typeof(UnitCargo), "RecalcCentering"), postfix: M(nameof(Centre))));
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

        // ---- place in the hold
        // The game packs from the ramp end forward and then puts the middle of the whole load on the middle of the floor. Here the mass centre of the
        // load goes to Fit.Balance, as far as the floor allows. The native code sets all places anew before this runs, so nothing adds up.
        static readonly AccessTools.FieldRef<UnitCargo, List<CarriedUnit>> Carried = AccessTools.FieldRefAccess<UnitCargo, List<CarriedUnit>>("carriedUnits");
        static readonly AccessTools.FieldRef<UnitCargo, CarriedUnit> Leaving = AccessTools.FieldRefAccess<UnitCargo, CarriedUnit>("currentlyDeployingUnit");
        static void Centre(UnitCargo __instance)
        {
            var units = Carried(__instance);
            if (units == null || units.Count == 0 || !Own(__instance.GetAircraft())) return;
            float rear = float.MaxValue, front = float.MinValue, mass = 0f, moment = 0f;
            foreach (var unit in units)
            {
                var def = unit.GetDefinition();
                float z = unit.transform.localPosition.z;
                rear = Mathf.Min(rear, z - def.length * .5f); front = Mathf.Max(front, z + def.length * .5f);
                mass += def.mass; moment += def.mass * z;
            }
            if (mass <= 0f) return;
            float ahead = PalletPlan.Forward(moment / mass - rear, front - rear, Fit.Length, Fit.Rear - Fit.Balance);
            float shift = -Fit.Length * .5f + ahead - rear;
            foreach (var unit in units) unit.transform.localPosition += new Vector3(0f, 0f, shift);
        }

        // ---- release

        static bool Guard(Unit owner)
        {
            if (!Own(owner)) return true;
            var a = (Aircraft)owner;
            var hold = Hold.Of(a);
            if (!hold) return true;
            if (hold.door.Lost) { hold.Tell("RELEASE: RAMP LOST"); return false; }
            // The game would drop an oversize load without a parachute. That holds for the AI too.
            if (a.Player == null || !a.LocalSim) return a.radarAlt < 1.5f || !hold.NextIsGroundOnly();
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
        /// the height of its underside at the middle over the hold floor, and the pitch in degrees, positive tail down.
        /// On the ground the load is a stiff body: its underside of 2 x half metres never goes below the floor line of hold, ramp and apron.</summary>
        internal static void Path(float behind, float length, float height, float half, float down, bool ground, out float rise, out float pitch)
        {
            if (ground)
            {
                // Over the crest at the hinge it tips within a few metres, not at once. Before the front end is out it may not go through the crown.
                const int looks = 40;
                float window = Mathf.Max(Mathf.Min(3f, half * .7f), half * .3f), slope = 0f;
                window = Mathf.Clamp(RampReach(down) + half + .35f - behind, .001f, window);        // and it stands level when it is out
                for (int i = -looks; i <= looks; i++) slope += Lean(behind + window * i / looks, half, down);
                slope /= 2 * looks + 1;
                // The power plant is 1 cm taller than the room under the pressure door: a quarter of a degree before its rear edge gets there.
                if (height > Fit.AirHeight && behind < 0f) slope = Mathf.Max(slope, .004f * Mathf.Clamp01((behind + half - 4f) / 4f));
                for (int i = 0; i < 40 && slope > 0f && half > behind; i++)
                {
                    float top = Under(behind, half, slope, down) + slope * half + height;
                    if (top <= Roof) break;
                    slope = Mathf.Max(0f, slope - .006f);
                }
                rise = Under(behind, half, slope, down);
                pitch = Mathf.Atan(slope) * Mathf.Rad2Deg;
                return;
            }
            float past = behind - Rig.RampLength;
            float t = Mathf.Clamp01((past + TipFrom) / TipFrom);
            pitch = Tips(length, height) ? TipOf(length, height) * t * t : 0f;
            rise = Mathf.Max(0f, -past) * Mathf.Sin(pitch * Mathf.Deg2Rad);      // turns about the ramp end
        }
        /// <summary>Most tail-down pitch with which the front upper edge still passes under the lifted pressure door.</summary>
        internal static float TipOf(float length, float height)
        {
            for (float tip = Tip; tip > 0f; tip -= .25f)
                if (length * .5f * Mathf.Sin(tip * Mathf.Deg2Rad) + height * Mathf.Cos(tip * Mathf.Deg2Rad) <= Lintel) return tip;
            return 0f;
        }
        // The front half is still over the ramp when the middle is past its end, and a free load falls. It has to be tipped far enough to clear the
        // ramp in that time. A tall load has no room for that under the pressure door: it is drawn out level until its front end is off the ramp.
        static bool Tips(float length, float height)
        {
            float half = length * .5f, time = half / AirTop;
            return half * Mathf.Sin(TipOf(length, height) * Mathf.Deg2Rad) >= .5f * 9.81f * time * time + .02f;
        }
        /// <summary>Metres behind the hinge at which a load in the air is let go.</summary>
        internal static float AirEnd(float length, float height) => Rig.RampLength + (Tips(length, height) ? 0f : length * .5f);
        internal static float RampReach(float down) => (Rig.RampLength + Rig.RampToe) * Mathf.Cos(down * Mathf.Deg2Rad);
        static float Line(float behind, float down) => behind <= 0f || down <= 0f ? 0f : -Mathf.Min(behind, RampReach(down)) * Mathf.Tan(down * Mathf.Deg2Rad);
        // Height at the middle of a straight underside with this slope that touches the floor line from above. The line has two bends.
        static float Under(float behind, float half, float slope, float down)
        {
            float best = Mathf.Max(Line(behind - half, down) - slope * half, Line(behind + half, down) + slope * half);
            foreach (float bend in new[] { -behind, RampReach(down) - behind })
                if (Mathf.Abs(bend) < half) best = Mathf.Max(best, Line(behind + bend, down) + slope * bend);
            return best;
        }
        // Slope at which the body rests with its middle here: level while the middle is in the hold, then on the hinge and its rear end, then on both ends.
        static float Lean(float behind, float half, float down)
        {
            if (behind <= 0f) return 0f;
            float rear = Line(behind + half, down);
            return behind < half ? -rear / (behind + half) : (Line(behind - half, down) - rear) / (2f * half);
        }

        /// <summary>Half of the length that touches the floor: the wheels of a vehicle, the whole underside of a container or an oversize load.</summary>
        internal static float HalfOf(UnitDefinition d) => HalfOf(d.length, d is VehicleDefinition && !Loads.IsOwn(d));
        internal static float HalfOf(float length, bool wheels) => length * (wheels ? .36f : .5f);
        /// <summary>Metres behind the hinge at which the front end is clear of the toes.</summary>
        internal static float GroundEnd(float length, float down) => RampReach(down) + length * .5f + .4f;

        // Loads on their way over the ramp on the ground. One that has to come back is put into the hold again.
        static async UniTask Slide(CarriedUnit load, UnitPart part, Aircraft a, UnitDefinition def, RampDoor door)
        {
            CancellationToken stop = load.destroyCancellationToken;
            var t = load.transform;
            var floor = t.parent;
            var cargo = floor.GetComponent<UnitCargo>();
            bool drop = a.radarAlt > 5f, back = false, handed = false;
            // The hinge in the frame of the hold mount.
            float sill = floor.InverseTransformPoint(a.transform.TransformPoint(new Vector3(0f, Rig.HoldFloor, RampDoor.Sill))).z;
            var seat = t.localPosition;
            float half = HalfOf(def), speed = 0f, top = def.mass > Heavy ? HeavyTop : GroundTop, pull = def.mass > Heavy ? HeavyPull : GroundPull;
            float spread = 2f * TargetCalc.SignedSqrt(2f * UnityEngine.Random.value - 1f);
            // The native code takes the load off its list after this call has returned. Nothing may go back into the list before that.
            await UniTask.Yield();
            if (stop.IsCancellationRequested) return;
            // Ordered on the ground, but the doors were still opening at lift-off.
            if (drop && GroundOnly(def)) { Hold.Of(a)?.Tell("RELEASE: GROUND ONLY"); Restore(cargo, load, def); return; }
            while (sill - t.localPosition.z < (drop ? AirEnd(def.length, def.height) : GroundEnd(def.length, door.Down)))
            {
                door.OpenDoor(3f);
                float z = t.localPosition.z;
                // The aircraft rolls off, or the tail is gone: the load goes back to its place and stays aboard.
                if (!drop && !back && (a.speed > Aboard || a.radarAlt > 1.5f || door.Lost))
                {
                    back = true;
                    Hold.Of(a)?.Tell("UNLOADING STOPPED: " + (door.Lost ? "RAMP LOST" : "MOVING"));
                }
                float want = back ? -top : drop ? AirTop : top;
                speed = Mathf.MoveTowards(speed, want, (back ? 2f * pull : drop ? AirPull : pull) * Time.deltaTime);
                z -= speed * Time.deltaTime;
                if (back && z >= seat.z) { t.localPosition = seat; t.localRotation = Quaternion.identity; Restore(cargo, load, def); return; }
                Path(sill - z, def.length, def.height, half, door.Down, !drop, out float rise, out float pitch);
                t.localPosition = new Vector3(seat.x, 0f, z) + Quaternion.Euler(-pitch, 0f, 0f) * new Vector3(0f, seat.y, 0f) + Vector3.up * rise;
                t.localRotation = Quaternion.Euler(-pitch, 0f, 0f);
                // In the air the next one may follow as soon as this one is on the ramp. 14 containers would else take a minute.
                if (drop && !handed && sill - z > def.length * .5f + .5f) { handed = true; if (cargo && ReferenceEquals(Leaving(cargo), load)) Leaving(cargo) = null; }
                await UniTask.Yield();
                if (stop.IsCancellationRequested) return;
            }
            await UniTask.WaitForFixedUpdate();
            if (stop.IsCancellationRequested) return;

            var aft = Vector3.ProjectOnPlane(t.forward, a.transform.up).normalized;
            var velocity = part.rb.GetPointVelocity(t.position) - aft * speed;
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
                    // The mass of a load leaves the aircraft with its CarriedUnit, so an oversize load that stays near is watched by itself.
                    if (!drop && Loads.GroundOnly(def)) Stand(a, unit, body, hulls).Forget();
                    else
                    {
                        await Clear(stop, t, a, part, unit, body, drop, spread);
                        foreach (var (x, y) in hulls) if (x && y) Physics.IgnoreCollision(x, y, false);
                        if (stop.IsCancellationRequested) return;
                    }
                }
            }
            UnityEngine.Object.Destroy(load.gameObject);
        }

        const float Aboard = 1.5f;      // m/s: from here on the aircraft counts as rolling
        static readonly System.Reflection.MethodInfo Count = AccessTools.DeclaredMethod(typeof(UnitCargo), "UpdateAmmo"),
            Mass = AccessTools.PropertySetter(typeof(UnitCargo), nameof(UnitCargo.currentMass));
        // Undoes what UnitCargo.DeployNext has booked. The mass itself never left the aircraft: the game takes it off when the CarriedUnit goes.
        static void Restore(UnitCargo cargo, CarriedUnit load, UnitDefinition def)
        {
            if (!cargo) return;
            var units = Carried(cargo);
            if (units.Contains(load)) return;
            var list = cargo.GetCargoDefinitions();
            int at = 0;
            while (at < units.Count && at < list.Count && units[at].GetDefinition() == list[at]) at++;     // its old number, if nothing else has left
            units.Insert(at, load);
            Mass.Invoke(cargo, new object[] { cargo.currentMass + def.mass });
            if (ReferenceEquals(Leaving(cargo), load)) Leaving(cargo) = null;
            Count.Invoke(cargo, null);
            var a = cargo.GetAircraft();
            foreach (var station in a.weaponStations)
            {
                int index = station.Weapons.IndexOf(cargo);
                if (index < 0) continue;
                station.AccountAmmo();
                station.Updated();
                if (a.IsServer) a.AddDroppedCargo(station, (byte)index, -1);
                break;
            }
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

        static readonly Collider[] near = new Collider[48];
        /// <summary>A vehicle, container or aircraft in the box behind the open ramp that the next load needs. Only for a parked aircraft.</summary>
        internal static bool Blocked(Aircraft a, float down, float x, float length, float width)
        {
            if (down < 1f) down = Rig.RampGround;       // still shut: where it is going to lie
            var root = a.transform;
            float half = length * .5f + .4f, sin = Mathf.Sin(down * Mathf.Deg2Rad);
            var place = root.TransformPoint(new Vector3(x, Rig.HoldFloor - (Rig.RampLength + Rig.RampToe) * sin + 1.9f, RampDoor.Sill - RampReach(down) - half));
            return Other(a, null, Physics.OverlapBoxNonAlloc(place, new Vector3(width * .5f, 1.4f, half), near, root.rotation, ~0, QueryTriggerInteraction.Ignore));
        }
        // Whether one of the colliders just found belongs to a unit other than these two. Buildings and the ground do not count.
        static bool Other(Aircraft a, Unit own, int found)
        {
            for (int i = 0; i < found; i++)
            {
                var part = near[i].GetComponentInParent<UnitPart>();
                var unit = part ? part.parentUnit : near[i].GetComponentInParent<Unit>();
                if (unit && unit != a && unit != own && !(unit is Building) && !(unit is Scenery)) return true;
            }
            return false;
        }

        // Until the unit is well clear. On the ground it is pushed aft as the native code does it, in the air it falls.
        static async UniTask Clear(CancellationToken stop, Transform from, Aircraft a, UnitPart part, Unit unit, Rigidbody body, bool drop, float spread)
        {
            float way = 0f, look = 0f, stood = 0f;
            bool wall = false;
            // Something in its way: it stops short of it, and after 2 s the next release decides for itself whether there is room.
            for (float t = 0f; !stop.IsCancellationRequested && way < 10f + a.maxRadius && body && a && stood < 2f && (drop || t < 25f); t += Time.fixedDeltaTime)
            {
                way = Vector3.Distance(from.position, unit.transform.position);
                if (!drop && t >= look)
                {
                    look = t + .2f;
                    var u = unit.transform;
                    float reach = 1.5f + body.linearVelocity.magnitude * .6f;
                    var place = u.position - u.forward * (unit.definition.length * .5f + reach * .5f) + u.up * .8f;
                    wall = Other(a, unit, Physics.OverlapBoxNonAlloc(place, new Vector3(unit.definition.width * .5f, .5f, reach * .5f), near, u.rotation, ~0, QueryTriggerInteraction.Ignore));
                }
                if (wall)
                {
                    stood += Time.fixedDeltaTime;
                    var halt = -body.linearVelocity * 4f;
                    halt.y = 0f;
                    body.AddForce(halt, ForceMode.Acceleration);
                }
                else if (!drop)
                {
                    stood = 0f;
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

        // An oversize load is not shot across the apron like a car. It rolls on at walking pace until the longest load that is still aboard has
        // room between it and the ramp, stops, and stays without contact with the aircraft until one of the two has gone away.
        static async UniTask Stand(Aircraft a, Unit unit, Rigidbody body, List<(Collider, Collider)> hulls)
        {
            CancellationToken stop = unit.destroyCancellationToken;
            const float pace = 2f;
            var hold = Hold.Of(a);
            float room = 2f;
            if (hold)
            {
                hold.Refresh();
                for (int i = 0; i < hold.Count; i++) if (!hold.Items[i].gone) room = Mathf.Max(room, hold.Items[i].length + 4f);
            }
            var start = unit.transform.position.ToGlobalPosition();
            for (float t = 0f; t < room / pace + 8f && !stop.IsCancellationRequested && body && a; t += Time.fixedDeltaTime)
            {
                float way = Vector3.ProjectOnPlane(unit.transform.position - start.ToLocalPosition(), Vector3.up).magnitude;
                if (way >= room) break;
                var aft = Vector3.ProjectOnPlane(-unit.transform.forward, Vector3.up).normalized * Mathf.Min(pace, .4f + 2f * (room - way));
                body.linearVelocity = new Vector3(aft.x, body.linearVelocity.y, aft.z);
                body.angularVelocity = Vector3.zero;
                await UniTask.WaitForFixedUpdate();
            }
            while (!stop.IsCancellationRequested && unit && a && Vector3.Distance(a.transform.position, unit.transform.position) < 45f + unit.definition.length * .5f)
                await UniTask.Delay(250);
            foreach (var (x, y) in hulls) if (x && y) Physics.IgnoreCollision(x, y, false);
        }

        // ---- parachutes
        // The game gives a parachute frame to units up to 20 t only, and sets the drag of a canopy from the mass of the load. Above about 3,300
        // per canopy the canopies of 40 kg swing up. A heavier unit, or one without a frame, gets a copy of the frame with six canopies in which
        // canopy mass, line stiffness and the push between the canopies grow with the drag: all accelerations stay those of a 20 t vehicle.
        // The frame goes on the unit that left a An-225, never on the shared prefab. The RPC runs on every machine, so all see it.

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
            catch (Exception e) { Debug.LogError("[An-225] parachutes of " + unit.unitName + ": " + e); }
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
                var holder = new GameObject("AN225 parachute frames");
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
