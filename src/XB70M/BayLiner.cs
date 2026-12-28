using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace XB70M
{
    // Decorative ceiling insert. The copy belongs entirely to the centre
    // body and has no interaction components or references to gameplay data.
    public sealed class BayLiner : MonoBehaviour
    {
        public Transform door, contents, body;
        public MeshRenderer panel;
        bool showing;
        List<MeshRenderer> visibleMeshes;
        const float Ceiling = -.407f;

        internal static void Install(Aircraft aircraft)
        {
            var root = aircraft.transform;
            var door = root.Find("XB70M_Bay_L");
            var contents = root.Find("XB70M_Station_0");
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (!door || !contents || !shader || root.Find("XB70M_CofferedCeiling")) return;
            var node = new GameObject("XB70M_CofferedCeiling");
            node.layer = aircraft.gameObject.layer;
            node.transform.SetParent(root, false);
            node.transform.localPosition = new Vector3(0, Ceiling, 5.1f);
            node.transform.localScale = new Vector3(1, .145f, 1);
            node.AddComponent<MeshFilter>().sharedMesh = BuildPanel();
            var visual = node.AddComponent<MeshRenderer>();
            visual.enabled = false;
            visual.shadowCastingMode = ShadowCastingMode.Off;
            Material Finish(string name, Color color)
            {
                var result = new Material(shader) { name = "XB70M_" + name, color = color };
                if (result.HasProperty("_Metallic")) result.SetFloat("_Metallic", .18f);
                if (result.HasProperty("_Smoothness")) result.SetFloat("_Smoothness", .28f);
                return result;
            }
            visual.sharedMaterials = new[] {
                Finish("Recess",new Color(.205f,.241f,.28f)),
                Finish("PressedAlloy",new Color(.405f,.451f,.479f))
            };
            var liner = node.AddComponent<BayLiner>();
            liner.door = door;
            liner.body = root;
            liner.contents = contents;
            liner.panel = visual;
        }

        void LateUpdate()
        {
            // Only the door pose is checked when closed. Resolve the visual
            // depth once per opening, including when preview objects change.
            bool open = door && Mathf.Abs(door.localRotation.z) > .001f;
            if (open == showing || !panel) return;
            showing = open;
            if (!open) { panel.enabled = false; return; }
            float depth = .145f;
            if (body && contents && contents.childCount != 0)
            {
                if (visibleMeshes == null) visibleMeshes = new List<MeshRenderer>(12);
                contents.GetComponentsInChildren(false, visibleMeshes);
                float highest = float.NegativeInfinity;
                var toBody = body.worldToLocalMatrix;
                foreach (var r in visibleMeshes)
                {
                    if (!r || !r.enabled || r.forceRenderingOff) continue;
                    var local = r.localBounds;
                    var m = toBody * r.transform.localToWorldMatrix;
                    var e = local.extents;
                    float top = m.MultiplyPoint3x4(local.center).y + Mathf.Abs(m.m10)*e.x
                              + Mathf.Abs(m.m11)*e.y + Mathf.Abs(m.m12)*e.z;
                    if (top < Ceiling && top > -2.2f) highest = Mathf.Max(highest,top);
                }
                visibleMeshes.Clear();
                if (highest > -2.2f) depth = Mathf.Clamp(Ceiling - highest + .018f, .07f, 1.15f);
            }
            transform.localScale = new Vector3(1,depth,1);
            panel.enabled = true;
        }

        // One shared two-finish mesh. Tapered edges meet the upper liner,
        // pressed panels have inset ends and a narrow reveal around each seam.
        static Mesh BuildPanel()
        {
            var vertices = new List<Vector3>(1152);
            var coords = new List<Vector2>(1152);
            var faces = new[] { new List<int>(), new List<int>() };
            void Quad(int mat, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
            {
                int i = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                coords.Add(Vector2.zero); coords.Add(Vector2.right);
                coords.Add(Vector2.one); coords.Add(Vector2.up);
                var f = faces[mat];
                f.Add(i); f.Add(i+1); f.Add(i+2); f.Add(i); f.Add(i+2); f.Add(i+3);
            }
            // X then Z winds towards -Y, the visible underside of the ceiling.
            Vector3[] Outline(float x,float y,float z,float w,float l,float cut)
            {
                return new[] {
                    new Vector3(x-w+cut,y,z-l),new Vector3(x+w-cut,y,z-l),
                    new Vector3(x+w,y,z-l+cut),new Vector3(x+w,y,z+l-cut),
                    new Vector3(x+w-cut,y,z+l),new Vector3(x-w+cut,y,z+l),
                    new Vector3(x-w,y,z+l-cut),new Vector3(x-w,y,z-l+cut)
                };
            }
            void Wall(Vector3[] upper,Vector3[] lower,int mat)
            {
                for(int i=0;i<8;i++)
                {
                    int j=(i+1)%8;
                    Quad(mat,upper[i],upper[j],lower[j],lower[i]);
                }
            }
            void Face(Vector3[] rim,int mat)
            {
                Quad(mat,rim[0],rim[1],rim[2],rim[3]);
                Quad(mat,rim[0],rim[3],rim[4],rim[7]);
                Quad(mat,rim[7],rim[4],rim[5],rim[6]);
            }
            var lip = Outline(0,0,0,.97f,3.54f,.22f);
            var body = Outline(0,-.84f,0,.889f,3.29f,.18f);
            var face = Outline(0,-.987f,0,.793f,3.17f,.11f);
            Wall(lip,body,0); Wall(body,face,1); Face(face,0);
            for (int i=0;i<8;i++)
            {
                float z=(i-3.5f)*.763f;
                var rim = Outline(0,-.98f,z,.746f,.365f,.076f);
                var bevel = Outline(0,-1.003f,z,.709f,.326f,.066f);
                Wall(rim,bevel,1); Face(bevel,1);
                // Recessed dark panel inserts and contrasting edge flags.
                foreach(int sign in new[]{-1,1})
                {
                    Face(Outline(.34f*sign,-1.006f,z,.316f,.291f,.055f),0);
                    Face(Outline(.595f*sign,-1.009f,z+.207f,.043f,.017f,.006f),1);
                    float x=.94f*sign;
                    var side = Outline(x,-.27f,z,.021f,.247f,.012f);
                    var bottom = Outline(x-.045f*sign,-.752f,z,.012f,.217f,.009f);
                    Wall(side,bottom,1); Face(bottom,1);
                }
            }
            var mesh = new Mesh {name="XB70M_PressedCeiling"};
            mesh.SetVertices(vertices);
            mesh.SetUVs(0,coords);
            mesh.subMeshCount=2;
            for(int i=0;i<2;i++)mesh.SetTriangles(faces[i],i);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
