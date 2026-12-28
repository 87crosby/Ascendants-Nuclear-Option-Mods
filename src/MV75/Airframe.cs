using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Names of the inactive prefab while it is being built: donor transforms, rows of Rig.g.cs, nodes made by a lane.
    /// Node(name) returns the existing transform or creates the rig row (its parents first), so the order of the
    /// lanes does not matter. Valid only inside Airframe.Build. Components keep their own public references for the clones.
    ///
    /// Frames on a tiltrotor, outside in: aircraft, pylon part (tilts), hub part (carried by the pylon part), spinning node, blade.
    /// The game turns the PART pylon_L/R itself. A rig row with the control "tilt" therefore names the part and makes no node of
    /// its own; it exists for the offline posing and as the measured place of the joint. A row that hangs on a row of another
    /// part (hub on pylon) sits on its own part here, because the link between two parts is a joint of the game, not a transform.
    /// </summary>
    internal static class Rigging
    {
        internal const string PartJoint="tilt";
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
        internal static void Log(string text)=>MV75.Log.Info(text);
        internal static Dictionary<string,Transform> All{get{Scan();return nodes;}}
        internal static UnitPart Part(string name)=>regions.TryGetValue(name,out var p)?p:throw new KeyNotFoundException("MV-75 has no part "+name);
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
            if(row.control==PartJoint)return nodes[name]=Part(row.owner).transform;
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
        /// Art, hulls, rotors and lamps are placed in cruise: Flight.Configure has levelled every part, Rotors.Park raises the pylons
        /// again when all is bound. A tilting part has to sit level on its joint; more than 5 mm or .1 degree off is an error.
        /// </summary>
        internal static void CheckLevel()
        {
            foreach(var row in Rig.Rows)
            {
                if(row.control!=PartJoint)continue;
                var t=Part(row.owner).transform;
                float off=(Root.InverseTransformPoint(t.position)-row.pivot).magnitude,turned=Quaternion.Angle(t.rotation,Root.rotation);
                if(off>.005f || turned>.1f)MV75.Log.Error($"part {row.owner} stands {off:0.000} m beside its tilt joint {row.name} and {turned:0.0} degrees off level");
            }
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
        // A mesh rides its rig node, else the hinge of its part, else the part. An unknown motion name is an art error.
        internal Transform Owner(string key,string motion)=>
            motion!="Fixed" ? Rigging.Node(motion) :
            Rigging.Find("MV75_Pivot_"+key) is Transform pivot && pivot ? pivot : ColliderOwner(key);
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
            // serialized: Instantiate loses it, and the black seat stood beside the crew chief in game. Without a mesh nothing can be drawn.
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
            Rigging.CheckLevel();
            Dispensers(a);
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
        // Faces of the four drawn flare dispensers (Source/Art/body.py: magazines, sponsons), 30 mm outside the skin, right side. The VL-49 had two at its
        // wing tips and two under the nose, and Flight.Configure leaves their nodes where they were.
        static void Dispensers(Aircraft a)
        {
            foreach(var (node,at,way) in new[]{("flareEjector_F",new Vector3(1.63f,-.81f,2.05f),new Vector3(.155f,-.957f,-.245f)),("flareEjector_R",new Vector3(1.02f,.42f,-3.76f),new Vector3(.95f,.29f,-.12f))})
                foreach(int side in new[]{-1,1})
                {
                    var port=Rigging.Find(node+(side<0?"L":"R"));
                    if(!port)throw new InvalidDataException("MV-75 flare port missing: "+node+(side<0?"L":"R"));
                    port.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(side*at.x,at.y,at.z)),a.transform.rotation*Quaternion.LookRotation(new Vector3(side*way.x,way.y,way.z),Vector3.forward));
                }
        }
        static IEnumerable<Renderer> Figure(Pilot p)=>p.GetComponentsInChildren<SkinnedMeshRenderer>(true);
    }

    /// <summary>
    /// The stock figures on the seats of this aircraft. Flight.Configure leaves everything that hangs on a part where the VL-49 had it, which
    /// for the crew is ten metres in front of our cockpit. The hip joint is the fixed point; the figure sits .75 m under and .07 m ahead of its eye.
    /// Lengths of the figure: thigh .403, shin .436, upper arm .245, forearm .210. Fitted to the drawn seats with the skinned stock mesh.
    /// </summary>
    internal static class Crew
    {
        sealed class Place
        {
            internal string part;internal Pilot.ExitDirection exit;
            internal Vector3 seat;internal float yaw,lean,knee;     // seat reference point; way he faces; body forward; how far the knees fall outwards
            internal Vector3 hip,ankle,left,right;                  // from the seat, in the axes of the sitter: right, up, ahead. The other ankle mirrored
        }
        static Place AtControls(Vector3 seat,Pilot.ExitDirection exit)=>new Place{part="cockpit",exit=exit,seat=seat,knee=.15f,
            hip=new Vector3(0,.105f,.200f),ankle=new Vector3(.105f,-.270f,.738f),left=new Vector3(-.330f,.360f,.208f),right=new Vector3(.315f,.370f,.253f)};
        // In the order of Aircraft.pilots: in command on the right, copilot, crew chief at the left cabin window (shape.CHIEFS). Each leaves on his own side.
        static readonly Place[] Places={
            AtControls(Cockpit.PilotSeat,Pilot.ExitDirection.Right),
            AtControls(Cockpit.CopilotSeat,Pilot.ExitDirection.Left),
            new Place{part="cabin_F",exit=Pilot.ExitDirection.Left,seat=Flight.Point(-.50f,5.11f,-.36f),yaw=-90,lean=16,knee=.5f,
                hip=new Vector3(0,.160f,.125f),ankle=new Vector3(.180f,-.325f,.325f),left=new Vector3(-.170f,.305f,.365f),right=new Vector3(.170f,.305f,.365f)},
        };

        internal static void Seat(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            if(a.pilots.Length!=Places.Length)throw new InvalidDataException($"MV-75 has {a.pilots.Length} crew figures, {Places.Length} expected");
            for(int i=0;i<Places.Length;i++)
            {
                var man=a.pilots[i];var place=Places[i];
                if(man.GetUnitPart()!=parts[place.part] || !man.transform.IsChildOf(parts[place.part].transform))throw new InvalidDataException("MV-75: "+man.name+" does not sit in "+place.part);
                man.exitDirection=place.exit;
                man.transform.rotation=a.transform.rotation*Quaternion.Euler(0,place.yaw,0);
                man.GetComponentInChildren<SkinnedMeshRenderer>(true).transform.parent.localRotation=Quaternion.Euler(place.lean,0,0);
                Vector3 At(Vector3 p)=>a.transform.TransformPoint(place.seat+Quaternion.Euler(0,place.yaw,0)*p);
                SeatedPose.Install(man,At,place.hip,place.ankle,place.left,place.right,place.knee);
            }
            // The camera point rides on the head of the pilot. The panel is drawn for this eye; the head itself stays with the body.
            if(!a.cockpitViewPoint || !a.cockpitViewPoint.IsChildOf(a.pilots[0].transform))throw new InvalidDataException("MV-75: the cockpit camera is not on the pilot");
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

        internal static void Install(Pilot man,Func<Vector3,Vector3> at,Vector3 hip,Vector3 ankle,Vector3 left,Vector3 right,float knee)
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
