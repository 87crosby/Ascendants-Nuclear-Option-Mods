using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TridentReach.Runtime
{
    // These tiles contain only MeshFilters, MeshRenderers and their native LODGroup.
    // No gameplay object, terrain-height input, grass mask or collider is ever parked.
    // Runtime-combined meshes are stored once as their exact vertex/index streams.
    // This avoids committing the expanded buffers of every city to the GPU at once.
    internal sealed class SceneryResidency : MonoBehaviour
    {
        private sealed class Page
        {
            readonly string name;
            readonly int count;
            readonly VertexAttributeDescriptor[] attributes;
            readonly byte[][] streams;
            readonly ushort[] indices16;
            readonly uint[] indices32;
            readonly Bounds bounds;
            readonly SubMeshDescriptor sub;
            internal long Bytes;

            internal Page(Mesh mesh)
            {
                name=mesh.name;
                count=mesh.vertexCount;
                bounds=mesh.bounds;
                attributes=mesh.GetVertexAttributes();
                sub=mesh.GetSubMesh(0);
                using (var view=Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var data=view[0];
                    streams=new byte[data.vertexBufferCount][];
                    for (int i=0;i<streams.Length;i++)
                    {
                        streams[i]=data.GetVertexData<byte>(i).ToArray();
                        Bytes+=streams[i].Length;
                    }
                    if (mesh.indexFormat==IndexFormat.UInt16)
                    {
                        indices16=data.GetIndexData<ushort>().ToArray();
                        Bytes+=2L*indices16.Length;
                    }
                    else
                    {
                        indices32=data.GetIndexData<uint>().ToArray();
                        Bytes+=4L*indices32.Length;
                    }
                }
            }

            private Mesh Assemble()
            {
                const MeshUpdateFlags flags=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices;
                var mesh=new Mesh{name=name};
                mesh.SetVertexBufferParams(count,attributes);
                for (int i=0;i<streams.Length;i++)
                    mesh.SetVertexBufferData(streams[i],0,0,streams[i].Length,i,flags);
                if (indices16!=null)
                {
                    mesh.SetIndexBufferParams(indices16.Length,IndexFormat.UInt16);
                    mesh.SetIndexBufferData(indices16,0,0,indices16.Length,flags);
                }
                else
                {
                    mesh.SetIndexBufferParams(indices32.Length,IndexFormat.UInt32);
                    mesh.SetIndexBufferData(indices32,0,0,indices32.Length,flags);
                }
                mesh.subMeshCount=1;
                mesh.SetSubMesh(0,sub,flags);
                mesh.bounds=bounds;
                return mesh;
            }

            internal Mesh Restore()
            {
                var mesh=Assemble();
                mesh.UploadMeshData(true);
                return mesh;
            }
        }

        // MapFixups prepares one inactive template per session. Unity remaps the
        // serialized component references onto each live clone; the byte store is
        // shared and has no references to the scene or to any live graphics buffer.
        private static readonly List<Page[]> archive=new List<Page[]>();
        [SerializeField] private List<LODGroup> groups=new List<LODGroup>();
        [SerializeField] private List<int> ids=new List<int>();
        [SerializeField] private List<MeshFilter> parts=new List<MeshFilter>();

        internal static void Register(Transform root,bool combined)
        {
            var map=root.GetComponentInParent<MapSettings>(true);
            var lod=root.GetComponent<LODGroup>();
            if (!map || !lod || map.gameObject.activeSelf) return;
            var owner=map.GetComponent<SceneryResidency>();
            if (!owner) owner=map.gameObject.AddComponent<SceneryResidency>();
            int id=-1;
            if (combined)
            {
                // Only called on the fresh, unique two-level batches assembled
                // for this tile. The shared source meshes are never modified.
                var filters=root.GetComponentsInChildren<MeshFilter>(true);
                if (filters.Length!=2) return;
                foreach (var filter in filters)
                {
                    var mesh=filter.sharedMesh;
                    if (!mesh || !mesh.isReadable || mesh.subMeshCount!=1) return;
                }
                var pages=new Page[filters.Length];
                for (int j=0;j<pages.Length;j++) pages[j]=new Page(filters[j].sharedMesh);
                id=archive.Count;
                archive.Add(pages);
                foreach (var filter in filters)
                {
                    var mesh=filter.sharedMesh;
                    filter.sharedMesh=null;
                    Destroy(mesh);
                    owner.parts.Add(filter);
                }
            }
            owner.groups.Add(lod);
            owner.ids.Add(id);
            root.gameObject.SetActive(false);
        }

        private sealed class Tile
        {
            internal GameObject root;
            internal Vector3 center;
            internal float size,extent;
            internal int start,last;
            internal Page[] pages;
            internal bool live;
        }

        private Tile[] tiles;
        private Mesh[] uploaded;
        private readonly Plane[] planes=new Plane[6];
        private long residentBytes,capacityBytes;
        private int liveTiles;

        private void Awake()
        {
            uploaded=new Mesh[parts.Count];
            tiles=new Tile[groups.Count];
            int part=0;
            for(int i=0;i<tiles.Length;i++)
            {
                var lod=groups[i];
                var levels=lod.GetLODs();
                var scale=lod.transform.lossyScale;
                float worldSize=lod.size*Mathf.Max(Mathf.Abs(scale.x),Mathf.Max(Mathf.Abs(scale.y),Mathf.Abs(scale.z)));
                float threshold=levels[levels.Length-1].screenRelativeTransitionHeight;
                var tile=tiles[i]=new Tile{
                    root=lod.gameObject,
                    center=transform.InverseTransformPoint(lod.transform.TransformPoint(lod.localReferencePoint)),
                    size=worldSize,extent=threshold>0?worldSize/threshold:float.PositiveInfinity,
                    start=part,pages=ids[i]<0?null:archive[ids[i]]
                };
                if (tile.pages!=null) foreach (var page in tile.pages) {part++;capacityBytes+=page.Bytes;}
            }
            Debug.Log("[Trident Reach] Visual residency: "+tiles.Length+" clusters, "+part+" combined buffers, "+capacityBytes+" bytes.");
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering+=BeforeCamera;
            Camera.onPreCull+=Prepare;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering-=BeforeCamera;
            Camera.onPreCull-=Prepare;
        }

        private void OnDestroy()
        {
            if (uploaded!=null) foreach (var mesh in uploaded) if (mesh) Destroy(mesh);
        }

        private void Load(Tile tile)
        {
            if (tile.pages!=null)
                for(int j=0;j<tile.pages.Length;j++)
                {
                    int slot=tile.start+j;
                    uploaded[slot]=tile.pages[j].Restore();
                    parts[slot].sharedMesh=uploaded[slot];
                    residentBytes+=tile.pages[j].Bytes;
                }
            tile.root.SetActive(true);
            tile.live=true;
            liveTiles++;
        }

        private void Release(Tile tile)
        {
            if (tile.root) tile.root.SetActive(false);
            if (tile.pages!=null)
                for (int j=0;j<tile.pages.Length;j++)
                {
                    int slot=tile.start+j;
                    parts[slot].sharedMesh=null;
                    Destroy(uploaded[slot]);
                    uploaded[slot]=null;
                    residentBytes-=tile.pages[j].Bytes;
                }
            tile.live=false;
            liveTiles--;
        }

        private void BeforeCamera(ScriptableRenderContext context,Camera camera) => Prepare(camera);

        private void Prepare(Camera camera)
        {
            if (tiles==null || !camera || (camera.cullingMask&1)==0) return;
            // Include every rendering camera (also manual renders, map views and
            // zoom). Test distance to the LOD reference, not the frustum or a
            // screen-resolution heuristic. Only Unity chooses which LOD to draw.
            var eye=transform.InverseTransformPoint(camera.transform.position);
            bool ortho=camera.orthographic;
            float half=Mathf.Min(1f,Mathf.Tan(.5f*camera.fieldOfView*Mathf.Deg2Rad));
            float bias=1.25f*Mathf.Max(1f,QualitySettings.lodBias);
            float k=.5f*bias*Mathf.Max(1f/Mathf.Max(.000001f,half),Mathf.Abs(camera.projectionMatrix.m11));
            float height=2f*camera.orthographicSize;
            var localToWorld=transform.localToWorldMatrix;
            bool zoom=!ortho && k>5f;
            if (ortho || zoom) GeometryUtility.CalculateFrustumPlanes(camera,planes);
            float guard=650f+QualitySettings.shadowDistance;
            int frame=Time.frameCount;
            for (int i=0;i<tiles.Length;i++)
            {
                var tile=tiles[i];
                float range=tile.extent*k+guard+tile.size+(tile.live?800f:0);
                bool warm;
                if (ortho)
                {
                    var b=new Bounds(localToWorld.MultiplyPoint3x4(tile.center),
                        Vector3.one*(2f*(guard+tile.size+(tile.live?800f:0))));
                    warm=height<=tile.extent*bias && GeometryUtility.TestPlanesAABB(planes,b);
                }
                else
                {
                    float distanceSquared=(tile.center-eye).sqrMagnitude;
                    warm=distanceSquared<=range*range;
                    // A narrow scope must not page in every island behind the
                    // camera. Keep a generous apron even for a fast pan and
                    // retain all close tiles irrespective of view direction.
                    if (warm && zoom && distanceSquared>10000f*10000f)
                    {
                        var b=new Bounds(localToWorld.MultiplyPoint3x4(tile.center),
                            Vector3.one*(2f*(guard+tile.size+(tile.live?8000f:6000f))));
                        warm=GeometryUtility.TestPlanesAABB(planes,b);
                    }
                }
                if (warm)
                {
                    tile.last=frame;
                    if (!tile.live) Load(tile);
                }
                // Retain the union across cameras. The distance band and the
                // grace period prevent rapid flips along a boundary or in zoom.
                else if (tile.live && unchecked(frame-tile.last)>120) Release(tile);
            }
        }
    }
}
