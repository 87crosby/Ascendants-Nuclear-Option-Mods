using System;
using UnityEngine;

namespace B47M
{
    // A catalog entry may replace the donor's complete silhouette, fins included.
    // Its bounding-box centre does not put the new body against the retained
    // adapter. Fit just the WestArt display object on the spawned copy. The
    // shared mesh, mount, game physics and all weapon transforms stay untouched.
    public sealed class BayContact : MonoBehaviour
    {
        // Wait until Instantiate has finished naming and parenting the copy.
        void OnTransformChildrenChanged()=>enabled=true;
        void LateUpdate(){enabled=false;Align();}

        // Undersides of the retained game rack meshes, in station space. Small
        // overlap accounts for their bevel. Singles without an adapter sit
        // directly against the common fairing. All rails are parallel to local Z.
        static float Support(string name)
        {
            if(name.Contains("STORMBREAKER_x4"))return -.279f;
            if(name.Contains("SEAWRAITH_x2"))return -.122f;
            if(name.Contains("PHANTOM_x2"))return -.329f;
            if(name.Contains("PHANTOM") || name.Contains("SHRIKE"))return -.153f;
            if(name.Contains("GLIDEDART_x2"))return -.265f;
            if(name.Contains("GLIDEDART"))return -.114f;
            return .005f;
        }

        void Align()
        {
            for(int i=0;i<transform.childCount;i++)
            {
                var copy=transform.GetChild(i);
                if(!copy.name.StartsWith("ARMORY_WEST_",StringComparison.Ordinal))continue;
                var target=Support(copy.name);
                foreach(var mf in copy.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh=mf.sharedMesh;
                    if(!mesh || !mesh.isReadable || !mf.name.StartsWith("WestArt_",StringComparison.Ordinal))continue;
                    // Armory 2.1.3 joins the mount and the visible model
                    // itself. Keep that authored pose on the spawned copy.
                    if(mesh.name.EndsWith("_Mounted",StringComparison.Ordinal))
                    {
                        RestoreDisplayScale(mf);
                        continue;
                    }
                    var art=mf.transform;
                    var matrix=transform.worldToLocalMatrix*art.localToWorldMatrix;
                    var centre=matrix.MultiplyPoint3x4(mesh.bounds.center);
                    float x=centre.x;
                    float z=copy.name.Contains("STORMBREAKER")?centre.z:0;
                    bool split=copy.name.Contains("SEAWRAITH_x2");
                    var vertices=mesh.vertices;var tris=mesh.triangles;
                    for(int j=0;j<vertices.Length;j++)vertices[j]=matrix.MultiplyPoint3x4(vertices[j]);
                    // Intersect the actual display triangles with the vertical
                    // lines through the two contact pads. This also works for a
                    // long smooth cylinder whose vertices are all at its ends.
                    float Height(float at)
                    {
                        float peak=float.NegativeInfinity;
                        for(int j=0;j<tris.Length;j+=3)
                        {
                            var a=vertices[tris[j]];
                            var b=vertices[tris[j+1]]-a;
                            var c=vertices[tris[j+2]]-a;
                            float det=b.x*c.z-c.x*b.z;
                            if(Mathf.Abs(det)<1e-9f)continue;
                            float u=((x-a.x)*c.z-(at-a.z)*c.x)/det;
                            float v=((at-a.z)*b.x-(x-a.x)*b.z)/det;
                            if(u>=-.0001f && v>=-.0001f && u+v<=1.0001f)
                                peak=Mathf.Max(peak,a.y+b.y*u+c.y*v);
                        }
                        return peak;
                    }
                    float aft=split?-.57f:z-.18f, fore=split?.63f:z+.18f;
                    float back=Height(aft),front=Height(fore);
                    float slope=(front-back)/(fore-aft);
                    float angle=Mathf.Atan(slope)*Mathf.Rad2Deg;
                    if(Mathf.Abs(angle)>2f)angle=0;
                    float top=Mathf.Max(back,front);
                    if(Mathf.Abs(angle)>.05f && Mathf.Abs(target-top)<.38f)
                    {
                        var pivot=new Vector3(x,(front+back)*.5f,(aft+fore)*.5f);
                        art.RotateAround(transform.TransformPoint(pivot),transform.right,angle);
                        top=pivot.y;
                    }
                    float shift=target-top;
                    if(Mathf.Abs(shift)>.001f && Mathf.Abs(shift)<.38f)
                        art.position+=transform.TransformVector(new Vector3(0,shift,0));
                }
            }
        }

        // Armory 2.1.4 changed the scale of a WestArt overlay. Restore
        // the earlier longitudinal art span on the two indoor views only.
        // The local display is a leaf MeshRenderer. No shared meshes, physics
        // objects, parents or catalog entries are modified.
        void RestoreDisplayScale(MeshFilter view)
        {
            if(name!="B47M_Station_6" && name!="B47M_Station_7")return;
            if(view.sharedMesh.name!="West_STORMBREAKER_Mounted")return;
            var display=view.transform;
            var scale=display.localScale;
            if(Mathf.Abs(scale.z-2.209978f)>.0001f || display.childCount!=0 ||
               !view.GetComponent<MeshRenderer>() || view.GetComponent<Collider>() || view.GetComponent<Rigidbody>())return;
            // Match the prior render about the graphic set's visual centre.
            // The new scale also serves as a guard against duplicate events.
            const float ratio=.805925f;
            var centre=transform.InverseTransformPoint(display.position);
            centre.z=Mathf.Lerp(-.12965f,centre.z,ratio);
            display.position=transform.TransformPoint(centre);
            scale.z*=ratio;
            display.localScale=scale;
        }
    }
}
