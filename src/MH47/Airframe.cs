using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Names of the inactive prefab while it is being built: donor transforms, rows of Rig.g.cs, nodes made by a lane.
    /// Node(name) returns the existing transform or creates the rig row (its parents first), so the order of the
    /// lanes does not matter. Valid only inside Airframe.Build. Components keep their own public references for the clones.
    ///
    /// Frames, outside in: aircraft, part, spinning node or hinge, blade. Two parts do not stand level or still: hub_F and hub_A lean with their masts for good
    /// (RigFrames.Lean), and the game turns the PART ramp itself (CargoRamp). The rig row MH47_Pivot_ramp therefore names that part and makes no node of its own; it
    /// exists for the offline posing and as the measured place of the hinge. A row that hangs on a row of another part sits on its own part here, because
    /// the link between two parts is a joint of the game, not a transform.
    /// </summary>
    internal static class Rigging
    {
        /// <summary>The row stands for the part itself: the game turns the whole body about it.</summary>
        static bool IsPart(RigRow row)=>row.name=="MH47_Pivot_"+row.owner;
        static Aircraft plane;
        static Dictionary<string,UnitPart> regions;
        static readonly Dictionary<string,Transform> nodes=new Dictionary<string,Transform>();
        internal static void Begin(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            plane=a;regions=parts;nodes.Clear();Scan();
        }
        static void Scan()
        {
            foreach(var t in plane.GetComponentsInChildren<Transform>(true))
                if(!nodes.TryGetValue(t.name,out var known) || !known)nodes[t.name]=t;
        }
        internal static Transform Root=>plane.transform;
        internal static void Log(string text)=>MH47.Log.Info(text);
        internal static Dictionary<string,Transform> All{get{Scan();return nodes;}}
        internal static UnitPart Part(string name)=>regions.TryGetValue(name,out var p)?p:throw new KeyNotFoundException("MH-47 has no part "+name);
        internal static bool IsRow(string name)=>Array.Exists(Rig.Rows,r=>r.name==name);
        /// <summary>Existing transform or null. Never creates.</summary>
        internal static Transform Find(string name)
        {
            if(nodes.TryGetValue(name,out var t) && t)return t;
            Scan();
            return nodes.TryGetValue(name,out t) && t?t:null;
        }
        /// <summary>Existing transform, else the rig row of that name built on its parent node or owner part.</summary>
        internal static Transform Node(string name)
        {
            var t=Find(name);
            if(t)return t;
            var row=RigFrames.Row(name);
            if(IsPart(row))return nodes[name]=Part(row.owner).transform;
            bool own=!string.IsNullOrEmpty(row.parent) && RigFrames.Row(row.parent).owner==row.owner;
            t=RigFrames.Build(Root,own?Node(row.parent):Part(row.owner).transform,name);
            nodes[name]=t;nodes[t.parent.name]=t.parent;
            return t;
        }
        /// <summary>Rows whose name starts with the prefix, in table order. Use it where the count can change.</summary>
        internal static IEnumerable<RigRow> Rows(string prefix)=>Rig.Rows.Where(r=>r.name.StartsWith(prefix,StringComparison.Ordinal));
        /// <summary>Make a hand-built or cloned transform the one that art and other lanes get under this name.</summary>
        internal static Transform Adopt(string name,Transform t){t.name=name;nodes[name]=t;return t;}
        /// <summary>Create every row that no lane asked for.</summary>
        internal static void Complete(){foreach(var row in Rig.Rows)Node(row.name);}

        /// <summary>
        /// Art, hulls and lamps are bound to the parts as Flight.Configure leaves them: every part level, the hubs leaning with their masts, each at the middle of its
        /// rotor, the ramp shut on its hinge. More than 5 mm or .1 degree off is an error, because the art would stay out of place by that much.
        /// </summary>
        internal static void CheckRest()
        {
            foreach(var part in regions)
            {
                float turned=Quaternion.Angle(part.Value.transform.rotation,Root.rotation*RigFrames.Lean(part.Key));
                if(turned>.1f)MH47.Log.Error($"part {part.Key} stands {turned:0.0} degrees off its rest attitude");
            }
            void Stands(Transform t,string row)
            {
                float off=(Root.InverseTransformPoint(t.position)-RigFrames.Row(row).pivot).magnitude;
                if(off>.005f)MH47.Log.Error($"{t.name} stands {off:0.000} m beside {row}");
            }
            Stands(Part("hub_F").transform,"MH47_Spin_F");Stands(Part("hub_A").transform,"MH47_Spin_A");
            Stands(Find("rampHinge1")??throw new InvalidDataException("MH-47: the ramp has no hinge"),"MH47_Pivot_ramp");
        }
    }

    internal sealed class Airframe
    {
        readonly Aircraft a;
        internal readonly Dictionary<string,UnitPart> parts;
        internal readonly StatusPanel panel=new StatusPanel();
        internal Airframe(Aircraft aircraft)
        {
            a=aircraft;
            parts=a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
        }
        internal Vector3 World(Vector3 p)=>a.transform.TransformPoint(p);
        internal Transform ColliderOwner(string key)=>parts[key].transform;
        // A mesh rides its rig node, else the part. An unknown motion name is an art error.
        internal Transform Owner(string key,string motion)=>
            motion!="Fixed" ? Rigging.Node(motion) :
            ColliderOwner(key);
        internal void Build(AircraftDefinition def)
        {
            Rigging.Begin(a,parts);
            var donorSkin=Paintwork.FindDonorSkin(a);
            foreach(var group in a.GetComponentsInChildren<LODGroup>(true))group.enabled=false;
            foreach(var r in a.GetComponentsInChildren<Renderer>(true))
            {
                if(!(r is MeshRenderer || r is SkinnedMeshRenderer) || r.GetComponentInParent<Pilot>(true))continue;
                r.forceRenderingOff=true;
                if(r.TryGetComponent<MeshFilter>(out var mf)) mf.sharedMesh=null;
                if(r is SkinnedMeshRenderer skin)skin.sharedMesh=null;
            }
            // Ejection seats of the donor hang under the pilots and are kept out above; ours are part of the cabin art. forceRenderingOff is not
            // serialized: Instantiate loses it. Without a mesh nothing can be drawn.
            foreach(var p in a.pilots)
                foreach(var r in p.GetComponentsInChildren<MeshRenderer>(true))
                {
                    r.forceRenderingOff=true;r.enabled=false;
                    if(r.TryGetComponent<MeshFilter>(out var mf))mf.sharedMesh=null;
                }
            Fields.Set(a,"cockpitRenderers",Array.Empty<Renderer>());
            Fields.Set(a,"exteriorRenderers",Array.Empty<Renderer>());
            RotorModel.Name(a);                         // the spinning nodes of the native rotors get their rig names
            Flight.Configure(a,def,parts);
            Rigging.CheckRest();
            Crew.Seat(a,parts);                         // before the model: it takes the figures into the groups of their parts
            PilotControls.Install(a,parts["cockpit"]);
            StandbyInstruments.Install(a,parts["cockpit"]);
            Rigging.Complete();
            Lamps.Mount(a,parts);
            var model=new Model(this,a,donorSkin);
            model.Attach(a.pilots.SelectMany(Figure));
            model.BindColliders();
            Rotors.Park(a);
        }
        static IEnumerable<Renderer> Figure(Pilot p)=>p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
    }

    /// <summary>
    /// The two stock figures on the seats of this aircraft. Flight.Configure leaves everything that hangs on a part where the UH-90 had it. The hip joint is the
    /// fixed point, .71 m under the eye. Lengths of the figure: thigh .403, shin .436, upper arm .245, forearm .210, wrist to finger tips .165. Its arms are
    /// short for this cockpit, so both men lean into their belts and a little to the left: the right hand closes round the cyclic stick between the knees, the
    /// left one hangs down to the thrust lever as it stands in a hover (half way, 12 of 24 degrees). The boots stand on the pedal pads, heels clear of the floor.
    /// Places from Source/Art/cabin_rig.py (STICK, POWER, PEDAL); tried offline with the bones of the prefab against the meshes of the cockpit: 2 cm are left in each
    /// arm, 14 in each leg. The game hides the figures while somebody looks out of this cockpit.
    /// </summary>
    internal static class Crew
    {
        sealed class Place
        {
            internal string part;internal Pilot.ExitDirection exit;
            internal Vector3 seat;internal float yaw,lean,side,knee;     // seat reference point; way he faces; body forward and to the left; how far the knees fall outwards
            // From the seat, in the axes of the sitter: right, up, ahead. Ankle and toe are those of the right foot, the left ones mirrored.
            internal Vector3 hip,ankle,toe,left,right;              // left, right: what the hand holds
            internal Vector3 leftWay,rightWay;                      // way from wrist to finger tips
            internal float leftPalm,rightPalm;                      // wrist to the thing it holds
        }
        static Place AtControls(Vector3 seat,Pilot.ExitDirection exit)=>new Place{part="cockpit",exit=exit,seat=seat,lean=16,side=6,knee=.15f,
            hip=new Vector3(0,.075f,.100f),ankle=new Vector3(.110f,-.300f,.690f),toe=new Vector3(0,.34f,.94f),
            left=new Vector3(-.291f,.046f,.196f),leftWay=new Vector3(.05f,-.90f,.40f),leftPalm=.115f,
            right=new Vector3(.015f,.255f,.460f),rightWay=new Vector3(-.35f,-.15f,.92f),rightPalm=.085f};
        // In the order of Aircraft.pilots: in command on the right, copilot on the left. Each leaves on his own side.
        static readonly Place[] Places={
            AtControls(Cockpit.PilotSeat,Pilot.ExitDirection.Right),
            AtControls(Cockpit.CopilotSeat,Pilot.ExitDirection.Left),
        };

        internal static void Seat(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            if(a.pilots.Length!=Places.Length)throw new InvalidDataException($"MH-47 has {a.pilots.Length} crew figures, {Places.Length} expected");
            for(int i=0;i<Places.Length;i++)
            {
                var man=a.pilots[i];var place=Places[i];
                if(man.GetUnitPart()!=parts[place.part] || !man.transform.IsChildOf(parts[place.part].transform))throw new InvalidDataException("MH-47: "+man.name+" does not sit in "+place.part);
                man.exitDirection=place.exit;
                man.transform.rotation=a.transform.rotation*Quaternion.Euler(0,place.yaw,0);
                man.GetComponentInChildren<SkinnedMeshRenderer>(true).transform.parent.localRotation=Quaternion.Euler(place.lean,0,place.side);
                Vector3 At(Vector3 p)=>a.transform.TransformPoint(place.seat+Quaternion.Euler(0,place.yaw,0)*p);
                Vector3 Wrist(Vector3 held,Vector3 way,float palm)=>held-way.normalized*palm;
                SeatedPose.Install(man,At,place.hip,place.ankle,place.toe,Wrist(place.left,place.leftWay,place.leftPalm),place.leftWay,
                    Wrist(place.right,place.rightWay,place.rightPalm),place.rightWay,place.knee);
            }
            // The camera point rides on the head of the pilot. The panel is drawn for this eye; the head itself stays with the body.
            if(!a.cockpitViewPoint || !a.cockpitViewPoint.IsChildOf(a.pilots[0].transform))throw new InvalidDataException("MH-47: the cockpit camera is not on the pilot");
            a.cockpitViewPoint.position=a.transform.TransformPoint(Cockpit.PilotEye);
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

        internal static void Install(Pilot man,Func<Vector3,Vector3> at,Vector3 hip,Vector3 ankle,Vector3 toe,Vector3 left,Vector3 leftWay,Vector3 right,Vector3 rightWay,float knee)
        {
            var all=man.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name)=>all.Single(t=>t.name==name);
            var pose=man.gameObject.AddComponent<SeatedPose>();
            pose.pilot=man;pose.figure=man.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            pose.bones=new[]{"thigh_L","shin_L","foot_L","thigh_R","shin_R","foot_R","upperarm_L","forearm_L","hand_L","upperarm_R","forearm_R","hand_R"}.Select(Bone).ToArray();
            pose.legs=6;
            man.transform.position+=at(hip)-(pose.bones[0].position+pose.bones[3].position)*.5f;
            Vector3 Way(float x,float y,float z)=>at(new Vector3(x,y,z))-at(Vector3.zero);
            for(int side=-1;side<=1;side+=2)
            {
                int k=side<0?0:3;
                Bend(man,pose.bones,k,at(new Vector3(side*ankle.x,ankle.y,ankle.z)),Way(side*knee,1f,.2f));
                Point(pose.bones[k+2],Bone(pose.bones[k+2].name+"_end"),Way(side*toe.x,toe.y,toe.z));
                Bend(man,pose.bones,6+k,at(side<0?left:right),Way(side*.35f,-1f,-.5f));
                var hand=side<0?leftWay:rightWay;
                Point(pose.bones[k+8],Bone(pose.bones[k+8].name+"_end"),Way(hand.x,hand.y,hand.z));
            }
            pose.turns=pose.bones.Select(b=>b.localRotation).ToArray();
        }

        static void Point(Transform bone,Transform tip,Vector3 way)=>
            bone.rotation=Quaternion.FromToRotation(tip.position-bone.position,way)*bone.rotation;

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
