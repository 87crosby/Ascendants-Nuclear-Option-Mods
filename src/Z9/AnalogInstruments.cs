using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Z9
{
    // The modelled panel keeps its formed bezels and dark wells. One combined renderer adds the live faces from a shared
    // sheet and is drawn for the local cockpit only.
    public sealed class AnalogInstruments : MonoBehaviour
    {
        const int Cell=256, Columns=4, Width=Columns*Cell, Height=Cell*3;
        const int Segments=32;

        // Large faces, one per cell in this order. The last cell holds the small engine gauges three by three.
        static readonly string[] Keys={"ROTOR","SPEED","CLOCK","ALT","VSI","AGL","HDG","PITCH","NG1","NG2","FUEL"};
        static readonly InstrumentPanel.Dial[] Scales={
            new InstrumentPanel.Dial{title="ROTOR",unit="RPM",min=0,max=420,low=Airframe.MainRpm*.8f,high=Airframe.MainRpm*1.1f},
            new InstrumentPanel.Dial{title="SPEED",unit="km/h",min=0,max=360},
            new InstrumentPanel.Dial{title="TIME",clock=true},
            new InstrumentPanel.Dial{title="ALT",unit="100 m",min=0,max=6000,per=100},
            new InstrumentPanel.Dial{title="VSI",unit="m/s",min=-24,max=24},
            new InstrumentPanel.Dial{title="AGL",unit="m",min=0,max=600},
            new InstrumentPanel.Dial{title="HDG",compass=true},
            new InstrumentPanel.Dial{title="PITCH",unit="%",min=0,max=120,low=10,high=100,small=true},
            new InstrumentPanel.Dial{title="NG 1",unit="%",min=0,max=120,low=60,high=105,small=true},
            new InstrumentPanel.Dial{title="NG 2",unit="%",min=0,max=120,low=60,high=105,small=true},
            new InstrumentPanel.Dial{title="FUEL",unit="%",min=0,max=100,steps=5,low=20,high=100,small=true},
        };
        static readonly string[] SmallKeys={"OILP","OILT","T4","HYD"};
        static readonly InstrumentPanel.Dial[] Small={
            new InstrumentPanel.Dial{title="OIL P",min=0,max=8,low=2.5f,high=6f},
            new InstrumentPanel.Dial{title="OIL T",min=0,max=150,low=30f,high=110f},
            new InstrumentPanel.Dial{title="T4",min=0,max=900,low=300f,high=780f},
            new InstrumentPanel.Dial{title="HYD",min=0,max=100,low=45f,high=75f},
        };

        public MeshRenderer faces;
        Aircraft aircraft;
        RotorShaft[] shafts;
        TurbineEngine[] turbines;
        PagePress press;
        Texture2D texture;
        Material faceMaterial;
        readonly float[] values=new float[Scales.Length], small=new float[Small.Length*2], heat=new float[2];
        Action<InstrumentPanel> draw;
        float nextUpdate;

        // Centre and radius of a face on the sheet, in pixels.
        static void Spot(string key,int engine,out float x,out float y,out float r)
        {
            int i=Array.IndexOf(Keys,key);
            if(i>=0){x=(i%Columns+.5f)*Cell;y=(i/Columns+.5f)*Cell;r=(Cell-1)*.5f;return;}
            int j=Array.IndexOf(SmallKeys,key)*2+engine-1;
            const float third=Cell/3f;
            x=(Columns-1)*Cell+(j%3+.5f)*third;y=2*Cell+(j/3+.5f)*third;r=third*.5f-1f;
        }

        internal static void Install(Airframe frame,Aircraft plane)
        {
            var anchor=frame.Owner("Cabin","Fixed");
            var obj=new GameObject("Z9_AnalogFaces");
            obj.transform.SetParent(anchor,false);
            obj.layer=plane.gameObject.layer;
            var vertices=new List<Vector3>(); var uv=new List<Vector2>(); var triangles=new List<int>();
            foreach(var (key,at,radius,engine) in Dims.Dials)
            {
                Spot(key,engine,out float u,out float v,out float r);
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
                    vertices.Add(anchor.InverseTransformPoint(frame.World(at+new Vector3(x,y,0)*radius)));
                    uv.Add(new Vector2((u+x*r)/Width,(v+y*r)/Height));
                }
            }
            var mesh=new Mesh {name="Z9_InstrumentFaces"};
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            var template=anchor.GetComponentsInChildren<Renderer>(true)
                .First(r=>r.name=="Cabin_Fixed_Z9_ScreenL_0");
            renderer.sharedMaterial=template.sharedMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.enabled=false;
            plane.gameObject.AddComponent<AnalogInstruments>().faces=renderer;
        }

        void Start()
        {
            aircraft=GetComponent<Aircraft>();
            shafts=GetComponent<FlightDisplays>().shafts;
            turbines=GetComponent<FlightDisplays>().turbines;
        }

        void Update()
        {
            if(!faces)return;
            bool visible=CameraStateManager.cameraMode==CameraMode.cockpit &&
                         GameManager.GetLocalAircraft(out var local) && local==aircraft;
            if(!visible){ faces.enabled=false; return; }
            if(press==null)CreateAtlas();
            // The faces appear with their first finished drawing.
            if(press.Collect())faces.enabled=true;
            else if(nextUpdate>0 && press.Ready && !faces.enabled)faces.enabled=true;
            if(Time.unscaledTime<nextUpdate || !press.Ready)return;
            nextUpdate=Time.unscaledTime+.066f;
            Read();
            press.Start(texture,draw);
        }

        void Read()
        {
            float rotor=shafts!=null && shafts.Length>0 && shafts[0]?Mathf.Max(0,shafts[0].GetRPM()):0;
            var level=NetworkSceneSingleton<LevelInfo>.i;
            values[0]=rotor;
            values[1]=aircraft.speed*3.6f;
            values[2]=level?level.timeOfDay:12f;
            values[3]=Mathf.Max(0,aircraft.transform.GlobalPosition().y);
            values[4]=aircraft.rb?aircraft.rb.velocity.y:0;
            values[5]=Mathf.Max(0,aircraft.radarAlt);
            values[6]=aircraft.transform.eulerAngles.y;
            values[7]=Mathf.Clamp01(aircraft.GetInputs().throttle)*100f;
            values[10]=Mathf.Clamp01(aircraft.GetFuelLevel())*100f;
            // The game models neither oil nor hydraulics. These gauges follow the turbine, its load and the gearbox pumps.
            for(int i=0;i<2;i++)
            {
                var engine=turbines!=null && i<turbines.Length?turbines[i]:null;
                bool run=engine && engine.IsOperable();
                float turn=engine?Mathf.Clamp01(engine.GetRPMRatio()):0;
                float load=run?Mathf.Clamp01(engine.GetPower()/Mathf.Max(1f,engine.GetMaxPower())):0;
                values[8+i]=turn*100f;
                heat[i]=Mathf.Lerp(heat[i],run?340f+400f*load:60f,.04f);
                small[i]=turn*(3.4f+1.2f*load);
                small[2+i]=22f+heat[i]*.085f;
                small[4+i]=heat[i];
                small[6+i]=60f*Mathf.Clamp01(rotor/(Airframe.MainRpm*.6f));
            }
        }

        void CreateAtlas()
        {
            press=new PagePress(new InstrumentPanel(Width,Height));
            draw=p=>p.Dials(Scales,values,Small,small,Columns);
            texture=press.Sheet("Z9_AnalogAtlas");
            faceMaterial=CabinScreens.Material(faces,texture,.34f);
            faceMaterial.name="Z9_AnalogLegends";
        }

        void OnDestroy()
        {
            if(texture)Destroy(texture);
            if(faceMaterial)Destroy(faceMaterial);
        }
    }
}
