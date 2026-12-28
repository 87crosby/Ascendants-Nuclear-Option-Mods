using System;
using System.Collections.Generic;
using UnityEngine;

namespace IL76Runtime
{
    // The 018 bundle's LandingGear drives its doors on local Z. The longitudinal
    // axis in the saved HingeBase is local X. Correct only the renderer children
    // after native animation. Leave the gear, wheels, steering and cast frames alone.
    public sealed class IL76GearVisuals : IL76Feature
    {
        readonly List<Leg> legs = new List<Leg>(5);
        readonly List<Door> doors = new List<Door>(10);
        readonly List<Transform> leaves = new List<Transform>(112);
        readonly List<Sheet> sheets = new List<Sheet>(20);

        public IL76GearVisuals(IL76AircraftController owner) : base(owner, "GearVisuals") { }
        public override bool Enabled => owner.Mode == IL76SimMode.Local || owner.Mode == IL76SimMode.Remote;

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
        }
        void Seal(Transform t, bool nose, bool inner)
        {
            var filter = t.GetComponent<MeshFilter>();
            var source = filter.sharedMesh;
            float width = nose ? .792f : inner ? 1.220f : 1.280f;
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
                    : new Vector3(0f, 1.045f*slide, side*(inner ? -.084f : .027f)*edge);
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
                Vector3 baseOffset = Quaternion.Inverse(fold)*lift;
                // Draw the nose drag brace in with the folding leg. Keep the
                // attached lamp in the same frame as the upper cylinder.
                var brace = new Vector3(1f, 1f, nose ? 1f-.065f*tuck : 1f);
                Pose(upper, baseOffset, Quaternion.identity, brace);
                if (lamp!=null) Pose(lamp, baseOffset, Quaternion.identity, brace);

                // Keep the unsprung and spinning hubs on the same centreline.
                // Each wheel's native spin pivot is at the common axle origin.
                // The four hubs move inward independently, retaining their order.
                Quaternion steer = axle.localRotation;
                Quaternion back = Quaternion.Inverse(steer);
                Quaternion straight = Quaternion.Slerp(steer, Quaternion.identity, pack);
                Vector3 offset = back*(baseOffset + Vector3.up*(length-reach));
                Quaternion yaw = back*straight;
                float bank = Mathf.Lerp(1f, nose ? .678f : .870f, pack);
                float shift = side*.020f*pack;
                Pose(lower, offset + yaw*(Vector3.right*shift), yaw, new Vector3(bank, 1f, 1f));
                float width = Mathf.Lerp(1f, nose ? .700f : .830f, pack);
                // Allow for the main well roof ribs at the last few degrees.
                float radius = nose ? 1f : 1f-.036f*Ease(.71f, 1f, f);
                for (int i=0; i<tyres.Length; i++)
                {
                    var mesh = tyres[i];
                    if (!mesh[0] || !mesh[0].parent) continue;
                    var spin = mesh[0].parent.localRotation;
                    var inv = Quaternion.Inverse(spin);
                    float x = centres[i];
                    float packed = Mathf.Sign(x)*(nose ? (Mathf.Abs(x)>.5f ? .544f : .267f)
                                                        : (Mathf.Abs(x)>.7f ? .910f : .445f));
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
                string frame = "IL76_"+id;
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
            if (legs.Count==0) throw new InvalidOperationException("No Il-76 gear frames found");
            IL76Log.Verbose($"Gear visuals bound to {legs.Count} legs, {doors.Count} leaves, {leaves.Count} meshes.");
        }

        protected override void FrameStep(float dt)
        {
            if (legs.Count==0) Bind();
            foreach (var door in doors) door.Step();
            foreach (var leg in legs) leg.Step();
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
                if (s.closed) UnityEngine.Object.Destroy(s.closed);
            }
            leaves.Clear(); sheets.Clear(); legs.Clear(); doors.Clear();
        }
        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (!Enabled && leaves.Count!=0) Clear(true);
        }
        protected override void RestoreNative() => Clear(true);
        protected override void ReleaseOnTeardown() => Clear(false);
    }
}
