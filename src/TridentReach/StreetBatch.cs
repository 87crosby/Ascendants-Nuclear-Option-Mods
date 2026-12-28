using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    // The near set contains each individually destructible renderer. The far
    // set uses the very same skyline meshes as the individual distance LODs,
    // combined around a local origin to avoid precision loss on distant islands.
    internal sealed class StreetBatch : MonoBehaviour
    {
        [SerializeField] private Transform[] owners;
        [SerializeField] private Mesh[] models;
        [SerializeField] private MeshFilter surface;
        private Mesh changed;

        internal static void Create(Transform parent,List<CityInfill.Address> addresses,int start,int end)
        {
            int count=end-start;
            var go=new GameObject("Street block");
            var origin=go.transform;
            origin.SetParent(parent,false);
            var first=addresses[start];
            var lo=first.owner.localPosition;
            var hi=lo;
            for(int i=start+1;i<end;i++)
            {
                var pos=addresses[i].owner.localPosition;
                lo=Vector3.Min(lo,pos);
                hi=Vector3.Max(hi,pos);
            }
            var center=(hi+lo)*.5f;
            origin.localPosition=center;
            var batch=go.AddComponent<StreetBatch>();
            batch.enabled=false;
            batch.surface=go.AddComponent<MeshFilter>();
            batch.owners=new Transform[count];
            batch.models=new Mesh[count];
            var nearby=new Renderer[count];
            for(int j=0;j<count;j++)
            {
                var a=addresses[start+j];
                batch.owners[j]=a.owner;
                batch.models[j]=a.silhouette;
                nearby[j]=a.close;
                var pos=a.owner.localPosition;
                a.owner.SetParent(origin,false);
                a.owner.localPosition=pos-center;
            }
            batch.surface.sharedMesh=batch.Assemble();
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=first.close.sharedMaterial;
            r.shadowCastingMode=ShadowCastingMode.Off;
            r.lightProbeUsage=LightProbeUsage.Off;
            r.reflectionProbeUsage=ReflectionProbeUsage.Off;
            var group=go.AddComponent<LODGroup>();
            const float span=432f;
            group.SetLODs(new[]{
                new LOD(.8660254f*span/640f,nearby),
                new LOD(.8660254f*span/5200f,new Renderer[]{r})
            });
            group.localReferencePoint=Vector3.up*14f;
            group.size=span;
        }

        private Mesh Assemble()
        {
            int count=0;
            foreach(var t in owners) if(t) count++;
            if(count==0) return null;
            var pieces=new CombineInstance[count];
            int cursor=0;
            for(int i=0;i<owners.Length;i++)
            {
                var t=owners[i];
                if(!t) continue;
                pieces[cursor++]=new CombineInstance {
                    mesh=models[i],
                    transform=Matrix4x4.TRS(t.localPosition,t.localRotation,t.GetChild(0).localScale)
                };
            }
            var result=new Mesh{name="Street block silhouettes"};
            result.CombineMeshes(pieces,true,true);
            result.UploadMeshData(true);
            return result;
        }

        internal void Forget(Transform owner)
        {
            int i=System.Array.IndexOf(owners,owner);
            if(i<0) return;
            owners[i]=null;
            enabled=true;
        }

        // Multiple removals during one simulation tick generate a single mesh.
        // The intact template is shared with future missions and never edited.
        private void LateUpdate()
        {
            enabled=false;
            var replacement=Assemble();
            surface.sharedMesh=replacement;
            if(changed) Destroy(changed);
            changed=replacement;
        }

        private void OnDestroy()
        {
            if(changed) Destroy(changed);
        }
    }

    // Native replication calls Destruct on both the host and joining clients.
    [HarmonyPatch(typeof(MapBuilding),"Destruct")]
    internal static class StreetBatchRemoval
    {
        private static void Prefix(MapBuilding __instance)
        {
            var t=__instance.transform;
            if(t.parent && t.parent.TryGetComponent<StreetBatch>(out var block)) block.Forget(t);
        }
    }
}
