using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Y20Runtime
{
    // Two native contact cylinders drive each six-wheel bogie. The middle
    // axle follows the beam between the front and rear struts. The nose is
    // a steering twin. All changes stay below the native simulation frames.
    public sealed class Y20GearVisuals : Y20Feature
    {
        readonly List<Leg> legs = new List<Leg>(5);
        readonly List<Door> doors = new List<Door>(10);
        readonly List<Transform> leaves = new List<Transform>(112);
        readonly List<Sheet> sheets = new List<Sheet>(41);
        readonly List<Renderer> muted = new List<Renderer>(12);

        public Y20GearVisuals(Y20AircraftController owner) : base(owner, "GearVisuals") { }
        public override bool Enabled => owner.Mode != Y20SimMode.None;

        static float Ease(float lo, float hi, float value)
        {
            float t = Mathf.InverseLerp(lo, hi, value);
            return t*t*(3f-2f*t);
        }

        // Only these leaf nodes carry the meshes, with identity rest transforms.
        // Write every detail level together, even if the camera is elsewhere.
        Transform[] Rows(Transform parent, string name, int count)
        {
            var result = new Transform[count];
            for (int i=0; i<count; i++)
            {
                string id = name + (i==0 ? "" : "_LOD"+i);
                Transform t = parent.Find(id);
                if (!t || t.childCount!=0 || !t.GetComponent<MeshFilter>() ||
                    t.localPosition.sqrMagnitude > 1e-7f ||
                    Quaternion.Angle(t.localRotation, Quaternion.identity) > .1f ||
                    (t.localScale-Vector3.one).sqrMagnitude > 1e-7f)
                    throw new InvalidOperationException("Unexpected landing gear mesh frame " + id);
                leaves.Add(t);
                result[i] = t;
            }
            return result;
        }

        static void Pose(Transform[] rows, Vector3 p, Quaternion r, Vector3 scale)
        {
            foreach (var t in rows)
            {
                if (!t) continue;
                t.localPosition = p;
                t.localRotation = r;
                t.localScale = scale;
            }
        }

        // The original closed leaves had open slots for deployed legs. The
        // native sequence always folds the legs fully before closing the leaves.
        // Extend just the inner edge of each slot on a per-aircraft mesh copy.
        sealed class Sheet
        {
            public MeshFilter filter;
            public Mesh original, closed;
            public Renderer renderer;
            public Material material;
        }

        // Shorten only the ends of each unsprung axle. The piston, brake
        // hoses and inner pivots keep their original cross sections.
        void TwinAxle(Transform row, bool nose)
        {
            var filter = row.GetComponent<MeshFilter>();
            var source = filter.sharedMesh;
            var copy = UnityEngine.Object.Instantiate(source);
            sheets.Add(new Sheet { filter=filter, original=source, closed=copy });
            var v = copy.vertices;
            for (int i=0; i<v.Length; ++i)
                if (Mathf.Abs(v[i].x)>.50f) v[i].x = Mathf.Sign(v[i].x)*(nose ? .335f : .395f);
            copy.vertices = v;
            copy.name = source.name + " twin";
            copy.RecalculateBounds();
            filter.sharedMesh = copy;
        }

        // Reuse the unused outer wheel renderer slots and LOD groups. One
        // complete equalizer per truck, with both pivot pins and centre shaft.
        void Beam(Leg leg)
        {
            using (var stream = typeof(Y20GearVisuals).Assembly.GetManifestResourceStream("Y20Truck.bin"))
            using (var reader = new BinaryReader(stream))
            for (int level=0; level<3; ++level)
            {
                var row = leg.tyres[0][level];
                var filter = row.GetComponent<MeshFilter>();
                var renderer = row.GetComponent<Renderer>();
                var mesh = new Mesh { name = "Y20 bogie LOD" + level };
                sheets.Add(new Sheet { filter=filter, original=filter.sharedMesh, closed=mesh,
                    renderer=renderer, material=renderer.sharedMaterial });
                int count = reader.ReadInt32();
                var faces = new int[reader.ReadInt32()];
                var pos = new Vector3[count];
                var norm = new Vector3[count];
                var tang = new Vector4[count];
                var uv = new Vector2[count];
                for (int i=0; i<count; ++i)
                {
                    pos[i] = new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    norm[i] = new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    tang[i] = new Vector4(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    uv[i] = new Vector2(reader.ReadSingle(),reader.ReadSingle());
                }
                for (int i=0; i<faces.Length; ++i) faces[i] = reader.ReadInt32();
                mesh.vertices = pos;
                mesh.normals = norm;
                mesh.tangents = tang;
                mesh.uv = uv;
                mesh.triangles = faces;
                mesh.RecalculateBounds();
                filter.sharedMesh = mesh;
                renderer.sharedMaterial = leg.lower[level].GetComponent<Renderer>().sharedMaterial;
            }
        }

        void Hide(Transform[] group)
        {
            foreach (var row in group)
            {
                if (!row) continue;
                var r = row.GetComponent<Renderer>();
                if (r.forceRenderingOff) continue;
                muted.Add(r);
                r.forceRenderingOff = true;
            }
        }
        void Seal(Transform t, bool nose, bool inner)
        {
            var filter = t.GetComponent<MeshFilter>();
            var source = filter.sharedMesh;
            float width = nose ? .792f : inner ? 1.220f : .500f;
            float notch = width - (nose ? .142f : .160f);
            var v = source.vertices;
            int count = 0;
            for (int i=0; i<v.Length; i++)
            {
                if (Mathf.Abs(Mathf.Abs(v[i].z)-notch) > .0002f) continue;
                v[i].z = Mathf.Sign(v[i].z)*width;
                count++;
            }
            if (count==0) throw new InvalidOperationException("Door profile changed on "+t.name);
            var item = new Sheet { filter=filter, original=source, closed=UnityEngine.Object.Instantiate(source) };
            sheets.Add(item);
            item.closed.name = source.name + " fitted";
            item.closed.vertices = v;
            item.closed.RecalculateBounds();
            filter.sharedMesh = item.closed;
        }

        sealed class Door
        {
            public Transform driver;
            public Transform[] mesh;
            public bool nose, inner;
            public int side;
            public void Step()
            {
                if (!driver) return;
                Quaternion native = driver.localRotation;
                float angle = Mathf.Abs(Mathf.DeltaAngle(0f, native.eulerAngles.z));
                float open = Mathf.Clamp01(angle/(nose ? 100f : inner ? 26f : 88f));
                // Swing below the wheel pack, then slide along the inside of the
                // liner. Reversing the native animation reverses both stages.
                float swing = Ease(0f, .65f, open);
                float slide = Ease(.65f, 1f, open);
                float a = (nose ? 85f : 90f)*swing;
                float edge = 1f-Mathf.Cos(a*Mathf.Deg2Rad);
                Quaternion inv = Quaternion.Inverse(native);
                // The nose rim rises 16 cm along the longitudinal hinge.
                Vector3 axis = nose ? new Vector3(1f, .043f, 0f).normalized : Vector3.right;
                var rot = Quaternion.AngleAxis((inner ? -side : side)*a, axis);
                // Pull the curved edge inward through the middle of the swing
                // so the thickness of the sheet clears the nose aperture.
                var move = nose
                    ? new Vector3(-.017f*swing, .734f*slide, side*(.044f*edge+.007f*Mathf.Sin(2f*a*Mathf.Deg2Rad)))
                    : new Vector3(0f, (inner ? 1.045f : .304f)*slide, side*(inner ? -.084f : .027f)*edge);
                var size = new Vector3(nose ? 1f-.014f*swing : 1f, 1f, 1f);
                Pose(mesh, inv*move, inv*rot, size);
            }
        }

        sealed class Leg
        {
            public Transform root, hinge, axle;
            public Transform[] upper, lower, lamp;
            public readonly Transform[][] tyres = new Transform[4][];
            public readonly float[] centres = new float[4];
            public bool nose, fore;
            public int side;
            public Leg rear;
            Vector3 hub;
            float width, radius;
            bool separated;
            bool Attached => hinge && axle && hinge.parent==root;

            // Resolve the moving bogie in root space. No world-space
            // subtraction at distant map coordinates, and no wheel-spin wobble.
            Vector3 InAxle(Vector3 p)
            {
                return Quaternion.Inverse(axle.localRotation)*
                    (Quaternion.Inverse(hinge.localRotation)*(p-hinge.localPosition)-axle.localPosition);
            }
            Quaternion ToAxle => Quaternion.Inverse(hinge.localRotation*axle.localRotation);

            public void Truck(Y20GearVisuals gear)
            {
                if (!fore || rear==null || separated) return;
                // Both native hinges can fail independently. A severed
                // equalizer must not remain spinning on a detached axle.
                if (!Attached || !rear.Attached)
                {
                    gear.Hide(tyres[0]); gear.Hide(tyres[3]); gear.Hide(rear.tyres[0]);
                    separated=true;
                    return;
                }
                Vector3 line = hub-rear.hub;
                float length = line.magnitude;
                if (length<1f) return;
                var centre = (hub+rear.hub)*.5f;
                var link = rear.tyres[0];
                if (!link[0] || !link[0].parent) return;
                var r = Quaternion.Inverse(link[0].parent.localRotation);
                Pose(link, r*rear.InAxle(centre), r*rear.ToAxle*Quaternion.LookRotation(line, Vector3.up),
                     new Vector3(1f,1f,length/2.743f));
                for (int i=0; i<=3; i+=3)
                {
                    var mesh = tyres[i];
                    if (!mesh[0] || !mesh[0].parent) continue;
                    Quaternion spin = mesh[0].parent.localRotation;
                    float dx = Mathf.Sign(centres[i])*.395f - centres[i]*width;
                    Pose(mesh, Quaternion.Inverse(spin)*InAxle(centre+Vector3.right*dx),
                         Quaternion.Inverse(spin)*ToAxle*spin, new Vector3(width,radius,radius));
                }
            }

            public void Step()
            {
                if (!hinge || !axle || hinge.parent!=root) return; // broken gear
                var fold = hinge.localRotation;
                float f = Mathf.Clamp01(Quaternion.Angle(fold, Quaternion.identity)/90f);
                // The native hinge translates while folding and the free piston
                // hangs farther than the authored pose. Keep the visible trunnion
                // in its socket and telescope before the wheels reach the rim.
                float tuck = Ease(.02f, .61f, f);
                float length = -axle.localPosition.y;
                float compressed = (nose ? 2.032f : 2.150f) - length;
                float pack = Mathf.Max(Ease(.01f, .29f, f), Ease(.38f, .49f, compressed));
                float reach = Mathf.Lerp(length, nose ? 1.845f : fore ? 1.700f : 1.870f, tuck);
                var lift = new Vector3(0f, (nose ? -.20f : -.10f)*f - (nose ? .030f : .035f)*tuck,
                                      (nose ? -.10f : .10f)*f);
                // 1.3715 m axle spacing extended. The native front and rear
                // trunnions telescope to different lengths while retracting.
                if (!nose) lift.z += (fore ? .120f : -.120f)*(1f-Ease(.55f,1f,f));
                Vector3 baseOffset = Quaternion.Inverse(fold)*lift;
                // Draw the nose drag brace in with the folding leg. Keep the
                // attached lamp in the same frame as the upper cylinder.
                var brace = new Vector3(1f, 1f, nose ? 1f-.065f*tuck : 1f);
                Pose(upper, baseOffset, Quaternion.identity, brace);
                if (lamp!=null) Pose(lamp, baseOffset, Quaternion.identity, brace);

                // Keep the unsprung and spinning hubs on the same centreline.
                // Each wheel's native spin pivot is at the common axle origin.
                // The centre axle is solved after both struts have moved.
                Quaternion steer = axle.localRotation;
                Quaternion back = Quaternion.Inverse(steer);
                Quaternion straight = Quaternion.Slerp(steer, Quaternion.identity, pack);
                Vector3 offset = back*(baseOffset + Vector3.up*(length-reach));
                Quaternion yaw = back*straight;
                float bank = Mathf.Lerp(1f, nose ? .80f : 1f, pack);
                float shift = side*(-.060f)*pack;
                var baseHub = offset+yaw*(Vector3.right*shift);
                Pose(lower, baseHub, yaw, new Vector3(bank, 1f, 1f));
                hub = hinge.localPosition + fold*(axle.localPosition+steer*baseHub);
                width = Mathf.Lerp(1f, nose ? .700f : .830f, pack);
                // Allow for the main well roof ribs at the last few degrees.
                radius = nose ? 1f : 1f-.036f*Ease(.71f, 1f, f);
                for (int i=1; i<=2; i++)
                {
                    var mesh = tyres[i];
                    if (!mesh[0] || !mesh[0].parent) continue;
                    var spin = mesh[0].parent.localRotation;
                    var inv = Quaternion.Inverse(spin);
                    float x = centres[i];
                    float packed = Mathf.Sign(x)*(nose ? .267f : .395f);
                    float dx = shift + Mathf.Lerp(x, packed, pack) - x*width;
                    Pose(mesh, inv*(offset + yaw*(Vector3.right*dx)), inv*yaw*spin,
                         new Vector3(width, radius, radius));
                }
            }
        }

        void Bind()
        {
            var root = Aircraft.transform;
            foreach (string suffix in new[] { "Main_L1", "Main_L2", "Main_R1", "Main_R2", "Nose" })
            {
                string id = "Gear_"+suffix;
                string frame = "Y20_"+id;
                bool nose = suffix=="Nose";
                var hinge = root.Find(frame);
                if (!hinge) continue;
                var axle = hinge.Find((nose ? frame+"_Steer/" : "")+frame+"_Unsprung");
                var leg = new Leg {
                    root=root, hinge=hinge, axle=axle, nose=nose, fore=suffix.EndsWith("1", StringComparison.Ordinal),
                    side=nose ? 0 : suffix.Contains("_L") ? -1 : 1,
                    upper=Rows(hinge, "GrLeg_"+id, 3), lower=Rows(axle, "GrUnsprung_"+id, 3),
                    lamp=nose ? Rows(hinge, "GrTaxiLens_"+id, 2) : null
                };
                for (int i=0; i<4; i++)
                {
                    char wheel = (char)('A'+i);
                    var group = Rows(axle.Find(frame+"_Wheel_"+wheel), "GrTyre_"+id+"_"+wheel, 3);
                    leg.tyres[i] = group;
                    leg.centres[i] = group[0].GetComponent<MeshFilter>().sharedMesh.bounds.center.x;
                }
                legs.Add(leg);
                foreach (string leaf in nose ? new[] { "L", "R" } : new[] { "In", "Out" })
                {
                    string name = frame+"_Door_"+leaf;
                    var driver = root.Find(name+"_HingeBase/"+name);
                    var mesh = Rows(driver, "GrDoor_"+id+"_"+leaf, 2);
                    foreach (var t in mesh) Seal(t, nose, leaf=="In");
                    doors.Add(new Door { driver=driver, mesh=mesh, nose=nose, inner=leaf=="In",
                                         side=nose ? (leaf=="L" ? -1 : 1) : leg.side });
                }
            }
            foreach (var leg in legs)
            {
                foreach (var t in leg.lower) TwinAxle(t, leg.nose);
                if (leg.fore) leg.rear = legs.Find(x => x.side==leg.side && !x.fore);
                bool hasBeam = !leg.nose && !leg.fore && legs.Exists(x => x.side==leg.side && x.fore);
                if (hasBeam) Beam(leg);
                if (leg.rear==null)
                {
                    if (!hasBeam) Hide(leg.tyres[0]);
                    Hide(leg.tyres[3]);
                }
            }
            if (legs.Count==0) throw new InvalidOperationException("No Y-20 gear frames found");
            Y20Log.Verbose($"Gear visuals bound to {legs.Count} legs, {doors.Count} leaves, {leaves.Count} meshes.");
        }

        protected override void FrameStep(float dt)
        {
            if (legs.Count==0) Bind();
            foreach (var door in doors) door.Step();
            foreach (var leg in legs) leg.Step();
            foreach (var leg in legs) leg.Truck(this);
        }

        void Clear(bool restore)
        {
            if (restore)
                foreach (var t in leaves)
                    if (t)
                    {
                        t.localPosition = Vector3.zero;
                        t.localRotation = Quaternion.identity;
                        t.localScale = Vector3.one;
                    }
            foreach (var s in sheets)
            {
                if (restore && s.filter && s.filter.sharedMesh==s.closed) s.filter.sharedMesh = s.original;
                if (restore && s.renderer) s.renderer.sharedMaterial = s.material;
                if (s.closed) UnityEngine.Object.Destroy(s.closed);
            }
            if (restore) foreach (var r in muted) if (r) r.forceRenderingOff=false;
            leaves.Clear(); sheets.Clear(); legs.Clear(); doors.Clear(); muted.Clear();
        }
        protected internal override void OnModeChanged(Y20SimMode previous, Y20SimMode current)
        {
            if (!Enabled && leaves.Count!=0) Clear(true);
        }
        protected override void RestoreNative() => Clear(true);
        protected override void ReleaseOnTeardown() => Clear(false);
    }
}
