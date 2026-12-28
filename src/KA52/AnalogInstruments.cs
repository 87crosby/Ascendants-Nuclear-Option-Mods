using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Ka52
{
    // The installed close mesh retains its formed bezels. This single combined
    // face renderer follows the cabin part and is drawn for the local cockpit.
    public sealed class AnalogInstruments : MonoBehaviour
    {
        const int Cell=256, Columns=4, Width=Columns*Cell, Height=Cell*2;
        const int Segments=48, GearCell=7;
        const float Centre=(Cell-1)*.5f;

        // Centre of the four-screen glass plane in Unity art coordinates.
        static readonly Vector3 PanelCentre=new Vector3(0,1.984f,3.408f);
        static readonly Vector3 PanelUp=new Vector3(0,.9329523f,.36f);
        static readonly Vector3 PanelNormal=new Vector3(0,.36f,-.9329523f);
        static Vector3 PanelPoint(float x,float height,float depth) =>
            PanelCentre+Vector3.right*x+PanelUp*height+PanelNormal*depth;

        // Horizontal position and radius of each face, then its scale.
        static readonly Vector2[] Places={
            new Vector2(-.620f,.042f),new Vector2(-.443f,.031f),new Vector2(-.298f,.031f),new Vector2(0,.033f),
            new Vector2(.620f,.042f),new Vector2(.443f,.031f),new Vector2(.298f,.031f)
        };
        readonly InstrumentPanel.Dial[] scales={
            new InstrumentPanel.Dial{title="SPEED",unit="km/h",min=0,max=360},
            new InstrumentPanel.Dial{title="AGL",unit="m",min=0,max=600},
            new InstrumentPanel.Dial{title="VSI",unit="m/s",min=-20,max=20,steps=4,small=true},
            new InstrumentPanel.Dial{title="HDG",compass=true,small=true},
            new InstrumentPanel.Dial{title="ROTOR",unit="RPM",min=0,max=360},
            new InstrumentPanel.Dial{title="PITCH",unit="DEG",min=-60,max=60},
            new InstrumentPanel.Dial{title="BANK",unit="DEG",min=-80,max=80,steps=8}
        };

        public MeshRenderer faces;
        Aircraft aircraft;
        FlightDisplays displays;
        RotorShaft[] shafts;
        PagePress press;
        Texture2D texture;
        Material faceMaterial;
        readonly float[] values=new float[Places.Length];
        float nextUpdate, appliedBrightness=-1f;

        internal static void Install(Airframe frame,Aircraft plane)
        {
            var anchor=frame.Owner("Cabin","Fixed");
            var obj=new GameObject("Ka52_AnalogFaces");
            obj.transform.SetParent(anchor,false);
            obj.layer=plane.gameObject.layer;
            var vertices=new List<Vector3>(); var uv=new List<Vector2>(); var triangles=new List<int>();
            for(int g=0;g<Places.Length;g++)
            {
                var gauge=Places[g];
                int first=vertices.Count;
                AddPoint(0,0);
                for(int i=0;i<Segments;i++)
                {
                    float a=i*2*Mathf.PI/Segments;
                    AddPoint(Mathf.Cos(a),Mathf.Sin(a));
                    triangles.Add(first); triangles.Add(first+1+(i+1)%Segments); triangles.Add(first+1+i);
                }
                void AddPoint(float x,float y)
                {
                    var art=PanelPoint(gauge.x+gauge.y*x,-.197f+gauge.y*y,.002f);
                    vertices.Add(anchor.InverseTransformPoint(frame.World(art)));
                    uv.Add(new Vector2(((g%Columns+.5f)*Cell+x*Centre)/Width,
                                       ((g/Columns+.5f)*Cell+y*Centre)/Height));
                }
            }
            AddGearLamp(.099f,InstrumentPanel.LampTitle);
            AddGearLamp(.154f,InstrumentPanel.LampState);
            void AddGearLamp(float x,float atlasY)
            {
                int first=vertices.Count;
                for(int i=0;i<4;i++)
                {
                    bool high=i>=2, east=i==1 || i==2;
                    var point=PanelPoint(x+(east?.023f:-.023f),-.197f+(high?.0095f:-.0095f),.003f);
                    vertices.Add(anchor.InverseTransformPoint(frame.World(point)));
                    const float unit=Cell/InstrumentPanel.DialSize;
                    float px=(InstrumentPanel.LampX+(east?InstrumentPanel.LampWidth:0))*unit;
                    float py=(atlasY+(high?InstrumentPanel.LampHeight:0))*unit;
                    uv.Add(new Vector2((GearCell%Columns*Cell+px)/Width,(GearCell/Columns*Cell+py)/Height));
                }
                triangles.AddRange(new[]{first,first+2,first+1,first,first+3,first+2});
            }
            var mesh=new Mesh {name="Ka52_SevenInstrumentFaces"};
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            var template=anchor.GetComponentsInChildren<Renderer>(true)
                .First(r=>r.name=="Cabin_Fixed_Ka52_ScreenL_0");
            renderer.sharedMaterial=template.sharedMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.enabled=false;
            plane.gameObject.AddComponent<AnalogInstruments>().faces=renderer;
        }

        void Start()
        {
            aircraft=GetComponent<Aircraft>();
            displays=GetComponent<FlightDisplays>();
            shafts=aircraft.engines.OfType<RotorShaft>().ToArray();
            // Green band around the nominal speed of this rotor.
            float nominal=shafts.Length>0?Fields.Get<float>(shafts[0],"nominalRPM"):0;
            scales[4].low=nominal*.8f;
            scales[4].high=Mathf.Min(nominal*1.1f,358);
        }

        void Update()
        {
            if(!faces) return;
            bool visible=CameraStateManager.cameraMode==CameraMode.cockpit &&
                         GameManager.GetLocalAircraft(out var local) && local==aircraft;
            if(!visible) { faces.enabled=false; return; }
            if(press==null) CreateAtlas();
            // The faces appear with their first finished drawing.
            if(press.Collect() || (nextUpdate>0 && press.Ready)) faces.enabled=true;
            ApplyBrightness(displays ? displays.InstrumentBrightness : 1f);
            if(Time.unscaledTime<nextUpdate || !press.Ready) return;
            nextUpdate=Time.unscaledTime+.066f;
            for(int i=0;i<values.Length;i++) values[i]=Reading(i);
            var state=aircraft.gearState;
            var gear=state==LandingGear.GearState.LockedExtended?"DOWN":state==LandingGear.GearState.LockedRetracted?"UP":
                state==LandingGear.GearState.Extending || state==LandingGear.GearState.Retracting?"MOVE":"---";
            press.Start(texture,p=>p.DialsAndGear(scales,values,Columns,GearCell,gear));
        }

        float Reading(int i)
        {
            switch(i)
            {
                case 0:return aircraft.speed*3.6f;
                case 1:return Mathf.Max(0,aircraft.radarAlt);
                case 2:return aircraft.rb?aircraft.rb.velocity.y:0;
                case 3:return aircraft.transform.eulerAngles.y;
                case 4:return shafts.Length>0 ? shafts[0].GetRPM() : 0;
                case 5:return -Mathf.DeltaAngle(0,aircraft.transform.eulerAngles.x);
                default:return -Mathf.DeltaAngle(0,aircraft.transform.eulerAngles.z);
            }
        }

        void CreateAtlas()
        {
            press=new PagePress(new InstrumentPanel(Width,Height));
            texture=press.Sheet("Ka52_AnalogAtlas");
            faceMaterial=CabinScreens.Material(faces,texture,.34f);
            faceMaterial.name="Ka52_AnalogLegends";
        }

        void ApplyBrightness(float level)
        {
            level=Mathf.Clamp01(level);
            if(Mathf.Abs(appliedBrightness-level)<.002f) return;
            appliedBrightness=level;
            float paper=Mathf.Lerp(.22f,1f,level);
            var albedo=new Color(paper,paper,paper,1);
            if(faceMaterial.HasProperty("_BaseColor")) faceMaterial.SetColor("_BaseColor",albedo);
            if(faceMaterial.HasProperty("_Color")) faceMaterial.SetColor("_Color",albedo);
            if(faceMaterial.HasProperty("_EmissionColor"))
            {
                float light=.006f+.38f*level*level;
                faceMaterial.SetColor("_EmissionColor",new Color(light*.94f,light,light*.94f,1));
            }
        }

        void OnDestroy()
        {
            if(texture)Destroy(texture);
            if(faceMaterial)Destroy(faceMaterial);
        }
    }
}
