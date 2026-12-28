using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace AH64E
{
    // The installed close mesh retains its formed bezels. This single combined
    // face renderer follows the cabin part and is drawn for the local cockpit.
    public sealed class AnalogInstruments : MonoBehaviour
    {
        const int Cell=256, Columns=4, Width=Columns*Cell, Height=Cell*2;
        const int Segments=32;
        const float Centre=(Cell-1)*.5f;

        // Centres and radii come from the table the panel art is built with.
        static readonly Vector3[] Places=CabinDims.Dials;
        // The standby instruments keep the units printed on them.
        static readonly InstrumentPanel.Dial[] Scales={
            new InstrumentPanel.Dial{title="SPEED",unit="KNOTS",min=0,max=240,low=.1f,high=197},
            new InstrumentPanel.Dial{title="ALT",unit="FEET",min=0,max=1000,drum=true},
            new InstrumentPanel.Dial{title="CLOCK",min=0,max=1440,clock=true},
            new InstrumentPanel.Dial{title="HDG",compass=true},
            new InstrumentPanel.Dial{title="ATTITUDE",min=-90,max=90,ball=true},
        };
        readonly InstrumentPanel.UpFront front=new InstrumentPanel.UpFront();

        public MeshRenderer faces;
        Aircraft aircraft;
        FlightDisplays displays;
        PagePress press;
        Texture2D texture;
        Material faceMaterial;
        readonly float[] values=new float[Scales.Length];
        Action<InstrumentPanel> draw;
        float nextUpdate;

        internal static void Install(Airframe frame,Aircraft plane)
        {
            var anchor=frame.Owner("Cabin","Fixed");
            var obj=new GameObject("AH64E_AnalogFaces");
            obj.transform.SetParent(anchor,false);
            obj.layer=plane.gameObject.layer;
            var vertices=new List<Vector3>(); var uv=new List<Vector2>(); var triangles=new List<int>();
            for(int g=0;g<Places.Length;g++)
            {
                int first=vertices.Count;
                float radius=CabinDims.DialRadius[g];
                AddPoint(0,0);
                for(int i=0;i<Segments;i++)
                {
                    float a=i*2*Mathf.PI/Segments;
                    AddPoint(Mathf.Cos(a),Mathf.Sin(a));
                    triangles.Add(first); triangles.Add(first+1+(i+1)%Segments); triangles.Add(first+1+i);
                }
                void AddPoint(float x,float y)
                {
                    var art=Places[g]+new Vector3(x,y,0)*radius;
                    vertices.Add(anchor.InverseTransformPoint(frame.World(art)));
                    uv.Add(new Vector2(((g%Columns+.5f)*Cell+x*Centre)/Width,
                                       ((g/Columns+.5f)*Cell+y*Centre)/Height));
                }
            }
            // The up-front display fills the three free cells of the sheet.
            int corner=vertices.Count;
            for(int i=0;i<4;i++)
            {
                float x=i==0 || i==3?-.5f:.5f,y=i<2?-.5f:.5f;
                vertices.Add(anchor.InverseTransformPoint(frame.World(CabinDims.UpFront+new Vector3(x*CabinDims.UpFrontWidth,y*CabinDims.UpFrontHeight,0))));
                uv.Add(new Vector2((2.5f*Cell+x*(3*Cell-1))/Width,(1.5f*Cell+y*(Cell-1))/Height));
            }
            triangles.AddRange(new[]{corner,corner+2,corner+1,corner,corner+3,corner+2});
            var mesh=new Mesh {name="AH64E_FiveInstrumentFaces"};
            mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.SetTriangles(triangles,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            obj.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=obj.AddComponent<MeshRenderer>();
            var template=anchor.GetComponentsInChildren<Renderer>(true)
                .First(r=>r.name=="Cabin_Fixed_AH64E_ScreenL_0");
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
            if(displays)displays.Describe(front);
            CabinScreens.Attitude(aircraft.transform,out front.pitch,out front.sine,out front.cosine);
            press.Start(texture,draw);
        }

        float Reading(int i)
        {
            switch(i)
            {
                case 0:return aircraft.speed*1.943844f;
                case 1:return Mathf.Max(0,aircraft.transform.GlobalPosition().y*3.28084f);
                case 2:return displays?displays.Minutes:0;
                case 3:return aircraft.transform.eulerAngles.y;
                default:return 0;
            }
        }

        void CreateAtlas()
        {
            press=new PagePress(new InstrumentPanel(Width,Height));
            draw=p=>p.Dials(Scales,values,Columns,front);
            texture=press.Sheet("AH64E_AnalogAtlas");
            faceMaterial=CabinScreens.Material(faces,texture,.34f);
            faceMaterial.name="AH64E_AnalogLegends";
        }

        void OnDestroy()
        {
            if(texture)Destroy(texture);
            if(faceMaterial)Destroy(faceMaterial);
        }
    }
}
