// Front-seat, read-only auxiliary instrument. It never changes the game's screen atlas.
using System;
using UnityEngine;
using UnityEngine.Rendering;
#if !MIG31_DISPLAY_PREVIEW
using HarmonyLib;
#endif

namespace MIG31.Runtime
{
    internal sealed class FlightDisplayModel : IDisposable
    {
        internal const string ScreenName="BM_F_AuxFlight_Display";
        internal GameObject Root;
        internal Mesh Frame,Glass;
        internal Material Panel;
        internal Texture2D Image;
        internal MeshRenderer Surface;
        PagePress press;
        FlightState state;
        Action<InstrumentPanel> page;
        bool blank=true;
        // Anchored to the existing pilot MFD centre, in the local cockpit frame.
        internal static readonly Vector3 FromNative=new Vector3(-.049f,-.278f,-.03958f);
        internal void Build(Transform visual)
        {
            var primary=visual.Find("BM_F_MFD_Display");
            var gauges=visual.Find("Cockpit085_Instruments");
            if(!primary||!gauges)throw new InvalidOperationException("Missing pilot panel");
            var mf=primary.GetComponent<MeshFilter>();
            var original=gauges.GetComponent<MeshRenderer>();
            if(!mf||!mf.sharedMesh||!original||!original.sharedMaterial||
               !original.sharedMaterial.HasProperty("_EmissionStrength")||
               !original.sharedMaterial.HasProperty("_EmissionMap")||
               (mf.sharedMesh.bounds.size-new Vector3(.181f,.178f,0)).sqrMagnitude>.000004f)
                throw new InvalidOperationException("Incompatible pilot panel");
            Root=new GameObject("BM_F_AuxFlight");
            Root.SetActive(false);
            Root.transform.SetParent(visual,false);
            Root.transform.localPosition=visual.InverseTransformPoint(primary.TransformPoint(mf.sharedMesh.bounds.center))+FromNative;
            Root.layer=gauges.gameObject.layer;
            Frame=DisplayBezel.Build();
            Glass=DisplayBezel.Glass();
            press=new PagePress(new InstrumentPanel(InstrumentPanel.PageSize,InstrumentPanel.PageSize));
            page=p=>p.Flight(state);
            Image=press.Sheet("MIG31BM_FlightPage");
            Panel=new Material(original.sharedMaterial){name="MIG31BM_AuxFlightGlass"};
            Panel.SetTexture("_BaseMap",Texture2D.whiteTexture);
            Panel.SetColor("_BaseColor",new Color(.003f,.005f,.007f,1));
            Panel.SetTexture("_EmissionMap",Image);
            Panel.SetColor("_EmissionColor",Color.white);
            // Black metal reflects nothing, so sunlight cannot grey the page.
            Panel.SetTexture("_MetalMap",Texture2D.whiteTexture);
            Panel.SetTexture("_BumpMap",null);
            Panel.SetFloat("_BumpScale",0);
            Panel.SetFloat("_MetallicScale",1);
            Panel.SetFloat("_SmoothnessScale",.10f);
            Panel.SetFloat("_EmissionStrength",1.12f);
            Add("BM_F_AuxFlight_Bezel",Frame,original.sharedMaterial);
            Surface=Add(ScreenName,Glass,Panel);
            Surface.enabled=false;
        }
        MeshRenderer Add(string name,Mesh mesh,Material material)
        {
            var obj=new GameObject(name){layer=Root.layer};
            obj.transform.SetParent(Root.transform,false);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var mr=obj.AddComponent<MeshRenderer>();
            mr.sharedMaterial=material;
            mr.shadowCastingMode=ShadowCastingMode.Off;
            mr.receiveShadows=true;
            mr.allowOcclusionWhenDynamic=false;
            return mr;
        }
        // The page is drawn away from the main thread and shown one frame or more later.
        internal bool Ready=>press.Ready;
        internal void Collect()
        {
            if(!press.Collect()||blank)return;
            Surface.enabled=true;
            if(!Root.activeSelf)Root.SetActive(true);
        }
        internal void Present(in FlightState value)
        {
            blank=false;
            if(!press.Ready)return;
            state=value;
            press.Start(Image,page);
        }
        internal void Blank()
        {
            blank=true;
            if(Surface)Surface.enabled=false;
            if(Root&&!Root.activeSelf)Root.SetActive(true);
        }
        static void Release(UnityEngine.Object obj)
        {
            if(!obj)return;
            if(Application.isPlaying)UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
        public void Dispose()
        {
            Release(Root);Release(Frame);Release(Glass);Release(Panel);Release(Image);
        }
    }
#if !MIG31_DISPLAY_PREVIEW
    [HarmonyPatch(typeof(Unit),"InitializeUnit")]
    internal static class FlightDisplayInitialize
    {
        static void Postfix(Unit __instance)
        {
            var a=__instance as Aircraft;
            if(!a||a.definition==null||a.definition.jsonKey!="MIG31BM"||!a.cockpit||
               !a.gameObject.scene.IsValid()||a.cockpit.GetComponent<FlightDisplay>())return;
            var t=a.cockpit.transform.Find("MIG31_Visual_cockpit");
            if(!t||!t.Find("Cockpit085_Instruments")||!t.Find("BM_F_MFD_Display"))return;
            a.cockpit.gameObject.AddComponent<FlightDisplay>().Bind(a,t);
        }
    }
    public sealed class FlightDisplay:MonoBehaviour
    {
        Aircraft aircraft;
        Transform visual;
        FlightDisplayModel model;
        float next;
        bool ready;
        internal void Bind(Aircraft a,Transform panel)
        {
            aircraft=a;visual=panel;ready=true;
        }
        void LateUpdate()
        {
            if(!ready)return;
            try
            {
                model?.Collect();
                if(Time.unscaledTime<next||model!=null&&!model.Ready)return;
                next=Time.unscaledTime+.015f;
                if(!aircraft||!visual||!aircraft.cockpit||aircraft.cockpit.transform!=transform||
                   aircraft.cockpit.parentUnit!=aircraft||aircraft.cockpit.IsDetached()||
                   aircraft.disabled||aircraft.HasEjected())
                {
                    model?.Blank();return;
                }
                var mgr=SceneSingleton<CameraStateManager>.i;
                if(!mgr)return;
                bool pilot=mgr.followingUnit==aircraft&&mgr.currentState==mgr.cockpitState;
                var cam=mgr.mainCamera;
                if(!pilot&&(!cam||(cam.transform.position-transform.position).sqrMagnitude>144f)){
                    if(model!=null&&model.Root&&model.Root.activeSelf)model.Root.SetActive(false);
                    return;
                }
                var rb=aircraft.CockpitRB();
                if(!rb){model?.Blank();return;}
                if(model==null){
                    model=new FlightDisplayModel();
                    model.Build(visual);
                    Plugin.Log?.LogInfo("MiG-31BM auxiliary flight display mounted on the front instrument panel.");
                }
                // Native state in SI units. Extract pitch and bank from the aircraft axes,
                // avoiding the Euler representation change at +/-90 degrees.
                var pose=aircraft.transform;
                float height=(float)aircraft.GlobalPosition().y;
                float sound=LevelInfo.GetSpeedOfSound(height);
                float speed=aircraft.speed;
                var f=pose.forward;
                float heading=Mathf.Atan2(f.x,f.z)*Mathf.Rad2Deg;
                model.Present(new FlightState {
                    heading=heading<0?heading+360:heading,
                    pitch=Mathf.Asin(Mathf.Clamp(f.y,-1f,1f))*Mathf.Rad2Deg,
                    bank=Mathf.Atan2(-pose.right.y,pose.up.y)*Mathf.Rad2Deg,
                    altitude=height,kmh=speed*3.6f,climb=rb.linearVelocity.y,
                    fuel=aircraft.GetFuelLevel(),mach=sound>0?speed/sound:float.NaN
                });
                next=Time.unscaledTime+(pilot?.015f:.1f);
            }
            catch(Exception e){
                Plugin.Log?.LogWarning("MiG-31BM auxiliary display disabled for this instance: "+e);
                ready=false;Release();
            }
        }
        void Release(){model?.Dispose();model=null;}
        void OnDisable(){if(model!=null&&model.Root)model.Root.SetActive(false);}
        void OnDestroy(){Release();}
    }
#endif
}
