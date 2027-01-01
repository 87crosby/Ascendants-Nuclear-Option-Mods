using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// Three men on three seats in a row, each under his own hatch. The game does the ejection: Aircraft calls every Canopy, .25 s later the last man of
    /// Aircraft.pilots goes, then the others half a second apart, the pilot at the end. Each new body (PilotDismounted) with the stock seat runs 1.5 m up a rail,
    /// then flies free, drops the seat and opens the parachute. This component makes the stock parts fit: each hatch flies off as one body around
    /// its own mass centre, our seats ride on the native ones along the modelled rails, and neither a hatch nor a man pushes against our own hulls.
    /// It sits on both parts with a crew, cockpit (pilot) and fuselage_F (the other two); these can already have left the aircraft when they go.
    /// </summary>
    public sealed class PilotSeat : MonoBehaviour
    {
        /// <summary>In the order of Aircraft.pilots: pilot, offensive systems, defensive systems.</summary>
        internal static readonly string[] HatchNodes = { "B58_Hatch_0", "B58_Hatch_1", "B58_Hatch_2" }, SeatNodes = { "B58_Seat_0", "B58_Seat_1", "B58_Seat_2" };
        // Canopy.cs pushes the flying hatch at its origin, along its up axis. This far ahead of the mass centre the front rises a little first. A hatch is
        // under a metre long and turns seven times as easily as the long canopy of the F-15EX, where 30 mm gave 90 degrees a second.
        const float Ahead = .005f;
        /// <summary>From the seat reference point, axes right, up, ahead: hip joints, right ankle (the left one mirrored), left wrist, right wrist; how far the knees point outwards.
        /// Lengths of the figure: thigh .403, shin .436, upper arm .245, forearm .210; shoulders .156 out, .496 above and .153 behind the hip joints. Pilot: boots at the
        /// hanging pedals, hands at throttles and stick (cabin_rig.py). The others sit at a desk whose edge is .47 ahead and .165 up (cabin.py): knees spread
        /// under it, hands at its edge; the keyboard itself is out of reach for this figure.</summary>
        static readonly Vector3[] Pilot_ = { new Vector3(0f, .060f, .200f), new Vector3(.150f, -.240f, .850f), new Vector3(-.327f, .316f, .372f), new Vector3(.052f, .270f, .372f), new Vector3(.15f, 0f, 0f) },
            Desk_ = { new Vector3(0f, .060f, .200f), new Vector3(.100f, -.260f, .760f), new Vector3(-.175f, .235f, .345f), new Vector3(.175f, .235f, .345f), new Vector3(.95f, 0f, 0f) };

        public Aircraft aircraft;
        public UnitPart cabin;                  // the part that this component sits on
        public Pilot[] crew;                    // all three
        // One entry for each man; empty for those who sit on the other part.
        public Canopy[] lids;
        public Transform[] seats;
        public Vector3[] rails;                 // travel per metre of rise, cabin axes
        static bool hooked;

        internal static PilotSeat[] Configure(Aircraft a, UnitPart cockpit, UnitPart rear)
        {
            Vector3[] places = { Cockpit.PilotSeat, Cockpit.RearSeat, Cockpit.ThirdSeat };
            UnitPart[] homes = { cockpit, rear, rear };
            if (a.pilots.Length != places.Length) throw new InvalidOperationException("Three crew expected, the aircraft has " + a.pilots.Length);
            if (!a.cockpitViewPoint.IsChildOf(a.pilots[0].transform)) throw new InvalidOperationException("The cockpit camera is not on the pilot");
            for (int i = 0; i < places.Length; i++)
            {
                var man = a.pilots[i];
                if (man.GetUnitPart() != homes[i] || !man.HasEjectionSeat()) throw new InvalidOperationException(man.name + " is not on an ejection seat in " + homes[i].name);
                var stock = man.transform.Find("EjectionSeat");
                if (!stock) throw new InvalidOperationException("The donor seat of " + man.name + " is missing");
                stock.gameObject.SetActive(false);
                man.exitDirection = Pilot.ExitDirection.Left;
                var place = places[i]; var pose = i == 0 ? Pilot_ : Desk_;
                SeatedPose.Install(man, p => a.transform.TransformPoint(place + p), pose[0], pose[1], pose[2], pose[3], pose[4].x);
            }
            // The camera point rides on the head of the pilot. The panel is drawn for this eye; the head itself stays with the body.
            float off = Vector3.Distance(a.cockpitViewPoint.position, a.transform.TransformPoint(Cockpit.PilotEye));
            if (off > .15f) Log.Warn($"the head of the pilot is {off:0.00} m away from the design eye");
            a.cockpitViewPoint.position = a.transform.TransformPoint(Cockpit.PilotEye);

            // The donor has one canopy. Copies of it, taken before our hatch hangs under it, serve the other two.
            var all = a.GetComponentsInChildren<Canopy>(true);
            if (all.Length != 1) throw new InvalidOperationException("One canopy expected, donor has " + all.Length);
            var lids = new Canopy[places.Length];
            for (int i = places.Length - 1; i >= 0; i--) lids[i] = i == 0 ? all[0] : Instantiate(all[0].gameObject, homes[i].transform, false).GetComponent<Canopy>();
            for (int i = 0; i < lids.Length; i++) Hang(a, lids[i], homes[i], i);
            Fields.Set(a, "canopies", lids);

            var rigs = homes.Distinct().Select(home =>
            {
                var rig = home.gameObject.AddComponent<PilotSeat>();
                rig.aircraft = a; rig.cabin = home; rig.crew = a.pilots.ToArray();
                rig.lids = lids.Select((l, i) => homes[i] == home ? l : null).ToArray();
                rig.seats = SeatNodes.Select((n, i) => homes[i] == home ? Rigging.Node(n) : null).ToArray();
                rig.rails = SeatNodes.Select((name, i) =>
                {
                    if (homes[i] != home) return Vector3.up;
                    var run = home.transform.InverseTransformDirection(a.transform.TransformDirection(RigFrames.Row(name).slide));
                    if (run.y < .5f) throw new InvalidOperationException("The rails of " + name + " do not point up");
                    return run / run.y;
                }).ToArray();
                return rig;
            }).ToArray();
            if (!hooked) { Hook(new Harmony("local.b58.seat")); hooked = true; }
            return rigs;
        }

        // Native carrier (Canopy, its collider) = the body that flies off, a child of the crew part in aircraft axes.
        // The hinge frame and its node with the art hang under it. Canopy.cs writes only the local angle of the node.
        static void Hang(Aircraft a, Canopy lid, UnitPart home, int i)
        {
            string name = HatchNodes[i];
            var row = RigFrames.Row(name);
            if (row.full >= 0f) throw new InvalidOperationException("The rear-hinged " + name + " opens with a negative angle, the rig has " + row.full);
            var node = Rigging.Node(name);
            var hinges = Fields.Get<Array>(lid, "canopyHinges");
            if (hinges.Length != 1) throw new InvalidOperationException("One canopy hinge expected, donor has " + hinges.Length);
            var body = lid.transform;
            lid.name = "B58_Lid_" + i;
            body.SetParent(home.transform, false);
            body.localScale = Vector3.one;
            body.SetPositionAndRotation(node.position, a.transform.rotation);       // Shape brings it to the mass centre
            node.parent.SetParent(body, true);
            var hinge = hinges.GetValue(0);
            Fields.Set(hinge, "transform", node);
            Fields.Set(hinge, "hingeAngle", row.full);
            hinges.SetValue(hinge, 0);
            Fields.Set(lid, "glassRenderers", Array.Empty<Renderer>());     // Weathering shows the cracks, for every aircraft and not only the own one
            Fields.Set(lid, "forcePosition", Vector3.zero);
            lid.ejectionTransform = body;
            lid.attachedPart = (AeroPart)home;
        }

        /// <summary>The native release collider in the shape of our hatch, off until the hatch flies, and the origin of the flying body at its mass
        /// centre. corners = aircraft axes, one list for each hatch. Hatches of the other part are left out.</summary>
        internal void Shape(Vector3[][] corners)
        {
            for (int i = 0; i < lids.Length; i++) if (lids[i]) Shape(lids[i], corners[i], "B58_Collision_hatch" + i);
        }
        void Shape(Canopy lid, Vector3[] corners, string name)
        {
            if (!(lid.ejectionCollider is MeshCollider shell) || shell.transform != lid.transform) throw new InvalidOperationException("The donor canopy has no mesh collider of its own");
            var body = lid.transform;
            var riders = Enumerable.Range(0, body.childCount).Select(body.GetChild).ToArray();
            var places = riders.Select(r => r.position).ToArray();
            body.position = aircraft.transform.TransformPoint(Middle(corners) + Vector3.forward * Ahead);
            for (int i = 0; i < riders.Length; i++) riders[i].position = places[i];
            // Only the points count for a convex collider; the triangles just have to use all of them.
            var mesh = new Mesh { name = name, vertices = corners.Select(c => body.InverseTransformPoint(aircraft.transform.TransformPoint(c))).ToArray() };
            mesh.triangles = Enumerable.Range(0, corners.Length - 2).SelectMany(i => new[] { i, i + 1, i + 2 }).ToArray();
            mesh.RecalculateBounds();
            shell.enabled = false;
            shell.sharedMesh = null; shell.convex = true; shell.isTrigger = false;
            shell.sharedMesh = mesh;
        }

        // Volume centre of the convex body around at most some 60 corners: every triple with all others on one side is a face.
        // The corners are moved by up to .1 mm, so that no four of them lie in one plane and no face counts twice.
        internal static Vector3 Middle(Vector3[] corners)
        {
            var at = corners.Distinct().Select((c, i) => c + new Vector3((i * 7919 % 101 - 50) * 2e-6f, (i * 104729 % 103 - 51) * 2e-6f, (i * 1299709 % 107 - 53) * 2e-6f)).ToArray();
            Vector3 heart = Vector3.zero, sum = Vector3.zero;
            foreach (var c in at) heart += c / at.Length;
            float volume = 0f;
            for (int i = 0; i < at.Length; i++)
                for (int j = i + 1; j < at.Length; j++)
                    for (int k = j + 1; k < at.Length; k++)
                    {
                        var normal = Vector3.Cross(at[j] - at[i], at[k] - at[i]);
                        bool above = false, below = false;
                        for (int n = 0; n < at.Length && !(above && below); n++)
                        {
                            if (n == i || n == j || n == k) continue;
                            if (Vector3.Dot(at[n] - at[i], normal) > 0f) above = true; else below = true;
                        }
                        if (above && below) continue;
                        float part = Mathf.Abs(Vector3.Dot(at[i] - heart, normal));
                        volume += part; sum += part * (at[i] + at[j] + at[k] + heart) / 4f;
                    }
            if (!(volume > 0f)) throw new InvalidOperationException("The hull of the lid has no volume");
            return sum / volume;
        }

        void Awake()
        {
            enabled = false;
            if (aircraft) aircraft.onEject += Arm;
        }
        void OnDestroy()
        {
            if (aircraft) aircraft.onEject -= Arm;
        }

        // Airborne only, on every client, in the same call that releases the hatches. The native code switches the collider on at the
        // start of the next physics step; the pairs are taken out in the same step, before the solver sees them.
        void Arm() => enabled = true;
        void FixedUpdate()
        {
            foreach (var lid in lids) if (lid && lid.ejectionCollider && !lid.ejectionCollider.enabled) return;
            enabled = false;
            foreach (var lid in lids) if (lid) PassOwnHulls(lid.ejectionCollider);
        }

        void PassOwnHulls(Collider released)
        {
            if (!aircraft || !released || !released.enabled || !released.gameObject.activeInHierarchy || !aircraft.TryGetComponent<HullContacts>(out var hulls)) return;
            foreach (var hull in hulls.shapes)
                if (hull && hull != released && hull.enabled && hull.gameObject.activeInHierarchy &&
                    (hull is MeshCollider || hull is BoxCollider || hull is CapsuleCollider || hull is SphereCollider))
                    Physics.IgnoreCollision(released, hull);
        }

        static void Hook(Harmony harmony)
        {
            HarmonyMethod Own(string name) => new HarmonyMethod(typeof(PilotSeat), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.Fire)), prefix: Own(nameof(Launch)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EjectionSeat), nameof(EjectionSeat.BailOut)), prefix: Own(nameof(StepOut)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PilotDismounted), nameof(PilotDismounted.SetCollidable)), postfix: Own(nameof(LeaveRail)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), nameof(Aircraft.SetCockpitRenderers)), postfix: Own(nameof(CabinView)));
        }

        static void HideStockShell(EjectionSeat native)
        {
            if (native.TryGetComponent<MeshRenderer>(out var renderer)) renderer.forceRenderingOff = true;
        }

        static void Launch(EjectionSeat __instance, UnitPart __0)
        {
            if (!__0 || !__0.TryGetComponent<PilotSeat>(out var rig)) return;
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (!pilot) return;
            int i = pilot.pilotNumber.Index;
            if (i < 0 || i >= rig.seats.Length) { Log.Error("no seat for crew number " + i); return; }
            HideStockShell(__instance);
            // The gate: never through a closed hatch, also where the call for it came late. One that already flies ignores this.
            var lid = rig.lids[i];
            if (lid && lid.transform.IsChildOf(rig.transform)) lid.Eject();
            var own = rig.seats[i];
            if (!own) return;
            // The new body stands exactly where the seated figure was. Our seat joins the native one, which keeps the particles,
            // the sound, the rail motion, the separation, the parachute and the clean-up. The guide beams stay on the bulkhead.
            rig.seats[i] = null;
            own.SetParent(__instance.transform, true);
            Fields.Get<Transform>(__instance, "nozzle").localRotation = Quaternion.FromToRotation(Vector3.up, rig.rails[i]);
            if (pilot.rb && !pilot.rb.isKinematic && __0.rb) pilot.rb.velocity = __0.rb.GetPointVelocity(pilot.transform.position);
        }

        // The game hides every figure in the cockpit view. The men behind the pilot stay.
        static void CabinView(Aircraft __instance, bool __0)
        {
            if (!__0 || !__instance.cockpit || !__instance.cockpit.TryGetComponent<PilotSeat>(out var rig)) return;
            for (int i = 1; i < rig.crew.Length; i++)
                if (rig.crew[i] && !rig.crew[i].ejected && !rig.crew[i].dead) rig.crew[i].TogglePilotVisibility(true);
        }

        // A pilot who climbs out on the ground leaves the native seat in the cabin, where ours already stands.
        static void StepOut(EjectionSeat __instance)
        {
            var pilot = __instance.GetComponentInParent<PilotDismounted>();
            if (pilot && pilot.cockpitPart && pilot.cockpitPart.TryGetComponent<PilotSeat>(out _)) HideStockShell(__instance);
        }

        // At the end of the rail the native code turns on the body and seat colliders, inside our convex cabin hull.
        static void LeaveRail(PilotDismounted __instance, bool __0)
        {
            var part = __instance.cockpitPart;
            if (!__0 || !part || !part.TryGetComponent<PilotSeat>(out var rig)) return;
            foreach (var collider in __instance.GetComponentsInChildren<Collider>()) rig.PassOwnHulls(collider);
        }
    }

    /// <summary>
    /// Hands on stick and thrust lever, boots at the pedals. Knees and elbows are bent once at build time; the Animator writes its own seated
    /// pose every frame, so the twelve local rotations are put back after it.
    /// </summary>
    public sealed class SeatedPose : MonoBehaviour
    {
        public Pilot pilot;
        public Renderer figure;
        public Transform[] bones;                                   // legs first
        public Quaternion[] turns;
        public int legs;

        internal static void Install(Pilot man,Func<Vector3,Vector3> at,Vector3 hip,Vector3 ankle,Vector3 left,Vector3 right,float knee)
        {
            var all=man.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name)=>all.Single(t=>t.name==name);
            var pose=man.gameObject.AddComponent<SeatedPose>();
            pose.pilot=man;pose.figure=man.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            pose.bones=new[]{"thigh_L","shin_L","foot_L","thigh_R","shin_R","foot_R","upperarm_L","forearm_L","hand_L","upperarm_R","forearm_R","hand_R"}.Select(Bone).ToArray();
            pose.legs=6;
            // An Animator that rests while nobody sees the figure writes its own pose at the moment it comes into view, after this component has run.
            foreach(var mover in man.GetComponentsInChildren<Animator>(true))mover.cullingMode=AnimatorCullingMode.AlwaysAnimate;
            man.transform.position+=at(hip)-(pose.bones[0].position+pose.bones[3].position)*.5f;
            Vector3 Way(float x,float y,float z)=>at(new Vector3(x,y,z))-at(Vector3.zero);
            for(int side=-1;side<=1;side+=2)
            {
                int k=side<0?0:3;
                Bend(man,pose.bones,k,at(new Vector3(side*ankle.x,ankle.y,ankle.z)),Way(side*knee,1f,.2f));
                Bend(man,pose.bones,6+k,at(side<0?left:right),Way(side*.35f,-1f,-.5f));
            }
            pose.turns=pose.bones.Select(b=>b.localRotation).ToArray();
        }

        // Two bones, one target: the end keeps its direction in space, the joint moves towards the pole.
        static void Bend(Pilot man,Transform[] chain,int i,Vector3 target,Vector3 pole)
        {
            Transform root=chain[i],mid=chain[i+1],end=chain[i+2];
            var keep=end.rotation;
            float upper=Vector3.Distance(root.position,mid.position),lower=Vector3.Distance(mid.position,end.position);
            var way=target-root.position;
            float reach=way.magnitude,most=upper+lower-.002f,least=Mathf.Abs(upper-lower)+.002f;
            way/=reach;
            if(reach>most || reach<least)
            {
                // A limb that stops short is a flaw to repair, not a reason to lose the aircraft.
                Log.Error($"{man.name} cannot reach with {root.name}: {reach:0.000} m, bones {upper:0.000} + {lower:0.000}");
                reach=Mathf.Clamp(reach,least,most);target=root.position+way*reach;
            }
            pole=(pole-way*Vector3.Dot(pole,way)).normalized;
            float along=(upper*upper+reach*reach-lower*lower)/(2f*reach);
            var joint=root.position+way*along+pole*Mathf.Sqrt(Mathf.Max(0f,upper*upper-along*along));
            root.rotation=Quaternion.FromToRotation(mid.position-root.position,joint-root.position)*root.rotation;
            mid.rotation=Quaternion.FromToRotation(end.position-mid.position,target-mid.position)*mid.rotation;
            end.rotation=keep;
        }

        void LateUpdate()
        {
            // Not asked by isVisible: in a hidden window no camera of the game has drawn the figure yet, and pictures would show the donor's pose.
            if(!figure || !figure.enabled)return;
            int n=pilot.dead?legs:bones.Length;                     // the arms of a dead man fall as the game wants
            for(int i=0;i<n;i++)bones[i].localRotation=turns[i];
        }
    }
}
