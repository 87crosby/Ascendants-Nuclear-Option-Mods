using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace UH1Y
{
    // The installed close mesh retains its formed bezels. This single combined
    // face renderer follows the cabin part and is drawn for the local cockpit.
    public sealed class AnalogInstruments : MonoBehaviour
    {
        const int Cell=256, Columns=4, Width=Columns*Cell, Height=Cell*2;
        const int Segments=32;
        const float Centre=(Cell-1)*.5f;

        // Centres sampled on the final saved instrument panel. Units and
        // orientation match the rest of the Unity art.
        const float Radius=.0475f*.92f;
        static readonly Vector3[] Places={
            new Vector3(-.106f,1.518f,3.427f),
            new Vector3(0f,1.518f,3.427f),
            new Vector3(.106f,1.518f,3.427f),
            new Vector3(-.053f,1.416f,3.427f),
            new Vector3(.053f,1.416f,3.427f)
        };
        static readonly InstrumentPanel.Dial[] Scales={
            new InstrumentPanel.Dial{title="SPEED",unit="km/h",min=0,max=360},
            new InstrumentPanel.Dial{title="HDG",compass=true},
            new InstrumentPanel.Dial{title="AGL",unit="m",min=0,max=600},
            new InstrumentPanel.Dial{title="VSI",unit="m/s",min=-24,max=24},
            new InstrumentPanel.Dial{title="ROTOR",unit="RPM",min=0,max=330,low=Airframe.MainRpm*.8f,high=Airframe.MainRpm*1.1f},
        };

        public MeshRenderer faces;
        Aircraft aircraft;
        RotorShaft[] shafts;
        PagePress press;
        Texture2D texture;
        Material faceMaterial;
        readonly float[] values=new float[Scales.Length];
        Action<InstrumentPanel> draw;
        float nextUpdate;

        internal static void Install(Airframe frame,Aircraft plane)
        {
            plane.GetComponent<FlightDisplays>().Install(frame,plane);
            var anchor=frame.Owner("Cabin","Fixed");
            var obj=new GameObject("UH1Y_AnalogFaces");
            obj.transform.SetParent(anchor,false);
            obj.layer=plane.gameObject.layer;
            var vertices=new List<Vector3>(); var uv=new List<Vector2>(); var triangles=new List<int>();
            for(int g=0;g<Places.Length;g++)
            {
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
                    var art=Places[g]+new Vector3(x,y,0)*Radius;
                    vertices.Add(anchor.InverseTransformPoint(frame.World(art)));
                    uv.Add(new Vector2(((g%Columns+.5f)*Cell+x*Centre)/Width,
                                       ((g/Columns+.5f)*Cell+y*Centre)/Height));
                }
            }
            var mesh=new Mesh {name="UH1Y_FiveInstrumentFaces"};
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            var template=anchor.GetComponentsInChildren<Renderer>(true)
                .First(r=>r.name=="Cabin_Fixed_UH1Y_ScreenL_0");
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
            for(int i=0;i<values.Length;i++)values[i]=Reading(i);
            press.Start(texture,draw);
        }

        float Reading(int i)
        {
            switch(i)
            {
                case 0:return aircraft.speed*3.6f;
                case 1:return aircraft.transform.eulerAngles.y;
                case 2:return Mathf.Max(0,aircraft.radarAlt);
                case 3:return aircraft.rb?aircraft.rb.linearVelocity.y:0;
                default:return shafts.Length>0 && shafts[0] ? shafts[0].GetRPM() : 0;
            }
        }

        void CreateAtlas()
        {
            press=new PagePress(new InstrumentPanel(Width,Height));
            draw=p=>p.Dials(Scales,values,Columns);
            texture=press.Sheet("UH1Y_AnalogAtlas");
            faceMaterial=CabinScreens.Material(faces,texture,.34f);
            faceMaterial.name="UH1Y_AnalogLegends";
        }

        void OnDestroy()
        {
            if(texture)Destroy(texture);
            if(faceMaterial)Destroy(faceMaterial);
        }
    }
}
