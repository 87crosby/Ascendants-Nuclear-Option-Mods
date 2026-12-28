using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace J35Runtime
{
    public sealed partial class J35Cockpit
    {
        // Display the game-owned texture. No duplicate camera, scene render,
        // shared material edits or writes to camera controls.
        static readonly AccessTools.FieldRef<TargetCam,Camera> VideoCamera=J35Reflect.Field<TargetCam,Camera>("cam");
        static readonly AccessTools.FieldRef<TargetCam,TargetCam.CamMode> VideoMode=J35Reflect.Field<TargetCam,TargetCam.CamMode>("currentMode");
        MeshRenderer video;
        Mesh videoMesh;
        Material videoInk;
        RenderTexture liveSource;
        Camera liveCamera;
        bool pageOverVideo;
        void VideoSelection(int key)
        {
            if(!liveCamera) return;
            if(key<6) pageOverVideo=key!=page || !pageOverVideo;
            if(key>=20) pageOverVideo=true;
        }
        bool ShowingFeed => video && video.enabled;
        string VideoTitle => VideoMode!=null && aircraft.targetCam &&
            VideoMode(aircraft.targetCam)==TargetCam.CamMode.landingMode ? "LANDING CAM" : "TARGET CAM";

        void RefreshVideo(bool visible)
        {
            var owner=aircraft ? aircraft.targetCam : null;
            var cam=visible && owner && VideoCamera!=null && GameManager.IsLocalAircraft(aircraft)
                ? VideoCamera(owner) : null;
            var frame=cam && cam.isActiveAndEnabled ? cam.targetTexture : null;
            // The game can assign its texture before allocating the GPU
            // resource. Bind the reference in time for the first camera pass.
            bool on=frame && frame.width>0 && frame.height>0;
            if(!on)
            {
                if(video && video.enabled) { video.enabled=false; nextTick=0; }
                liveCamera=null;pageOverVideo=false;
                return;
            }
            if(!liveCamera) nativePage=false;
            if(pageOverVideo && cam==liveCamera)
            {
                if(video && video.enabled) { video.enabled=false; nextTick=0; }
                return;
            }
            if (!video)
            {
                var node=new GameObject("J35_LiveVideo");
                node.layer=deck.gameObject.layer;
                node.transform.SetParent(deck.transform,false);
                videoMesh=new Mesh { name="J35_VideoFace" };
                node.AddComponent<MeshFilter>().sharedMesh=videoMesh;
                video=node.AddComponent<MeshRenderer>();
                video.enabled=false;
                video.shadowCastingMode=ShadowCastingMode.Off;
                video.receiveShadows=false;
                videoInk=new Material(ink){ name="J35_VideoMaterial" };
                videoInk.shaderKeywords=ink.shaderKeywords;
                video.sharedMaterial=videoInk;
            }
            if(liveSource!=frame || liveCamera!=cam)
            {
                liveSource=frame; liveCamera=cam;
                float aspect=frame.width/(float)Mathf.Max(1,frame.height);
                float w=Mathf.Min(152f,89f*aspect), h=w/aspect;
                videoMesh.Clear();
                videoMesh.vertices=new[]{At(-w,-10-h,4),At(-w,-10+h,4),At(w,-10+h,4),At(w,-10-h,4)};
                videoMesh.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
                videoMesh.triangles=new[]{0,1,2,0,2,3};
                videoMesh.RecalculateNormals();
                videoMesh.RecalculateBounds();
                videoInk.mainTexture=frame;
                foreach(var prop in new[]{"_BaseMap","_MainTex","_EmissionMap"})
                    if(videoInk.HasProperty(prop)) videoInk.SetTexture(prop,frame);
                VideoLight();
                J35Log.InfoOnce("j35:liveDisplay","Live native cockpit video bound at "+frame.width+" x "+frame.height);
            }
            if(!video.enabled) {video.enabled=true;nextTick=0;}
        }

        void VideoLight()
        {
            if(!videoInk) return;
            var col=new Color(emission,emission,emission,1);
            if(videoInk.HasProperty("_EmissionColor")) videoInk.SetColor("_EmissionColor",col);
            else videoInk.color=col;
        }

        void ReleaseVideo()
        {
            if(video) Destroy(video.gameObject);
            if(videoInk) Destroy(videoInk);
            if(videoMesh) Destroy(videoMesh);
            liveSource=null;liveCamera=null;
        }
    }
}
