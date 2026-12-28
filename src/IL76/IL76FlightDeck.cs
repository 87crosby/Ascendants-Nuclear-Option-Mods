// Physical display controls and pilot-selected flight director. See IL76PilotHold for the stick inputs.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;

namespace IL76Runtime
{
    public sealed partial class IL76FlightDeck : MonoBehaviour
    {
        sealed class KeyCap
        {
            public string id, hint;
            public Vector3 normal, centre;
            public int first, last, bus, flag;
            public float release;
            public bool pressed, clock, rotary;
            public int screen=-1, choice=-1;
            public int state=-1;
        }
        sealed class Meter
        {
            public int first, count, digits, index;
            public string source;
            public int prior = int.MinValue;
        }
        sealed class Lamp
        {
            public string source;
            public int index, face, previous=-1;
        }
        // Moving pointer of a panel dial. Angles are clockwise from twelve o'clock.
        sealed class Needle
        {
            public Meter value;
            public Vector3 centre, normal;
            public Vector3[] rest;
            public int first;
            public float min, max, start, end, angle=float.NaN;
        }
        sealed class Rack
        {
            public readonly DeckMesh draw = new DeckMesh();
            public readonly List<Lamp> lamps = new List<Lamp>();
            public readonly List<Meter> meters = new List<Meter>();
            public readonly List<Needle> needles = new List<Needle>();
            public Transform parent;
            public Mesh mesh;
            public MeshRenderer renderer, gate;
        }
        // Pilot keys, navigator keys, then the dials of each station. A dial shares one mesh with its own
        // pointer, because separate renderers round differently far from the map origin.
        readonly Rack[] rack = {new Rack(), new Rack(), new Rack(), new Rack()};
        readonly List<KeyCap> controls = new List<KeyCap>();
        readonly string[] pageKeys = {"L1","L2","ENG","SYS","R1","R2","NAV 1","NAV 2"};
        readonly string[] glyphs={"#0","#1","#2","#3","#4","#5","#6","#7","#8","#9","#-","# ","#.","#:"};
        readonly string[] lampColors={"@low","@mint","@gold","@red","@cyan"};
        IL76Cockpit instruments;
        Aircraft plane;
        // Read the same filtered sample that moves the native levers. By LateUpdate the
        // input device may already have replaced the simulation step with the next poll.
        float yawInput, brakeInput, leverInput;
        internal void ObserveControls()
        {
            var value=plane.GetInputs();
            if(value==null) return;
            yawInput=Mathf.Clamp(value.yaw,-1,1);
            brakeInput=Mathf.Clamp01(value.brake);
            leverInput=Mathf.Clamp01(value.throttle);
        }
        Material paint;
        Transform anchor, footL, footR;
        Vector3 footLRest, footRRest;
        int bus, selected, heading, altitude;
        bool holding, started, running, split, initialized, faulted, keyMode;
        float brightness=1, illumination=1, elapsed, since, lap, peak, low, lampUntil, refresh, repeat;
        Rack Panel => rack[bus];
        DeckMesh D => Panel.draw;
        float Clock => elapsed+(running?Mathf.Max(0,Time.time-since):0);
        IL76ScreenData Values => instruments.Readings;
        bool Visible => instruments && plane && plane.cockpit && !plane.disabled && !plane.HasEjected() &&
            plane.cockpit.hitPoints>0 && !plane.cockpit.IsDetached() && rack[0].gate && rack[0].gate.enabled &&
            rack[0].gate.gameObject.activeInHierarchy && GameManager.IsLocalAircraft(plane);

        internal static void Connect(IL76Cockpit parent, Aircraft a)
        {
            if (a.GetComponent<IL76FlightDeck>()) return;
            var panel = a.gameObject.AddComponent<IL76FlightDeck>();
            panel.plane=a; panel.instruments=parent;
            // In complex flight the cockpit and lower station are their own physics
            // parts. The root no longer has either panel in its transform subtree.
            panel.rack[0].gate=parent.DisplayRenderer(0) as MeshRenderer;
            panel.rack[1].gate=parent.DisplayRenderer(6) as MeshRenderer;
            foreach(var t in a.cockpit.GetComponentsInChildren<Transform>(true))
            {
                if (!panel.rack[0].gate && t.name==IL76CockpitData.DialMovingRow[0]) panel.rack[0].gate=t.GetComponent<MeshRenderer>();
                if (t.name==IL76CockpitData.DialFrameGo[0]) panel.anchor=t;
                if (t.name=="CkPedals_Cockpit") {panel.footL=t; panel.footLRest=t.localPosition;}
                if (t.name=="CkPedalsRight_Cockpit") {panel.footR=t; panel.footRRest=t.localPosition;}
            }
            IL76Log.Info("Deck mount: pilot="+(bool)panel.rack[0].gate+", nav="+(bool)panel.rack[1].gate+", datum="+(bool)panel.anchor+", pedals="+(bool)panel.footL+"/"+(bool)panel.footR);
        }

        void Init()
        {
            initialized=true;
            if (!anchor) throw new InvalidOperationException("Missing left standby reference");
            paint=IL76DeckArt.Make(rack[0].gate);
            // Reference the actual ASI pivot. The aircraft root and the centre of mass can
            // move relative to the cockpit. Folding that motion into the panel would cause drift.
            rack[0].parent=anchor.parent;
            rack[1].parent=rack[1].gate ? rack[1].gate.transform : null;
            for(int i=0;i<2;i++) { rack[i+2].parent=rack[i].parent; rack[i+2].gate=rack[i].gate; }
            bus=0;
            BuildFront();
            BuildAft();
            if (rack[1].parent) { bus=1; BuildNav(); }
            int fields=0, lamps=0, dials=0;
            foreach (var r in rack)
            {
                if (!r.parent) continue;
                r.mesh=r.draw.Finish("Il-76 instruments",true);
                r.renderer=IL76DeckArt.Render(r.parent,r.gate.gameObject.layer,r.mesh,paint,
                    (r.needles.Count>0?"IL76 live dials ":"IL76 live controls ")+(r.gate==rack[0].gate?"flight deck":"navigator"));
                fields+=r.meters.Count; lamps+=r.lamps.Count; dials+=r.needles.Count;
            }
            Sync();
            IL76Log.Info("Flight deck active: "+controls.Count+" physical keys, "+fields+" readouts, "+lamps+
                " status lights, "+dials+" dials, dual pedals="+(footL && footR)+", anchor "+anchor.localPosition.ToString("F3")+".");
        }

        // Fit axes: aft, right, up. Deck components use metres on the local mounting face.
        void Frame(float aft,float right,float up,Vector3 u,Vector3 v)
        {
            Vector3 offset=new Vector3(right+.56f,up-5.17f,2.6735f-aft);
            Vector3 centre=anchor.localPosition + offset;
            if (bus==1)
            {
                // Parent to the forward navigator display's carrier in its own frame.
                // Use the authored surface centre, independent of a flexing cockpit joint.
                var filter=rack[1].gate.GetComponent<MeshFilter>();
                centre=filter.sharedMesh.bounds.center+new Vector3(right+.13f,up-4.13f,1.3015f-aft);
            }
            D.Frame(centre,u.normalized,v.normalized);
        }
        void Base(float width,float height)
        {
            D.Key(0,0,-.0018f,width+.004f,height+.004f,.002f,.0012f,"@black");
            D.Key(0,0,.0003f,width,height,.0022f,.002f,"@plate");
            for(int s=-1;s<=1;s+=2)
            for(int q=-1;q<=1;q+=2)
                D.Stud((width*.5f-.007f)*s,(height*.5f-.007f)*q,.0028f,.0035f);
        }
        void Legend(float x,float y,float w,string text,float h=.017f)
            => D.Face(x,y,.003f,w,h,text);
        void Rule(float x,float y,float width) => D.Face(x,y,.003f,width,.0012f,"@alloy");
        void Button(float x,float y,float w,string id,string label,string hint,float h=.035f)
        {
            D.Key(x,y,.0027f,w+.004f,h+.004f,.0026f,.0014f,"@black");
            int k=D.Points.Count;
            bool ap=id=="AP"||id=="APHDG"||id=="APALT";
            D.Key(x,y,.0055f,w,h,.007f,.002f,ap?"@olive":"@dark");
            D.Key(x,y,.01255f,w-.004f,h-.004f,.00095f,.001f,label);
            float width=w*(ap?.74f:.52f), top=y+h*.5f-.0048f;
            D.Face(x,top,.0137f,width+.002f,ap?.0052f:.0032f,"@deep");
            var cap = new KeyCap {id=id, hint=hint, bus=bus, normal=D.N, centre=D.At(x,y,.014f),
                first=k, flag=D.Face(x,top,.0139f,width,ap?.0039f:.0022f,"@low"), last=D.Points.Count};
            controls.Add(cap);
        }
        void Light(float x,float y,float w,string label,string source,int index=0)
        {
            D.Key(x,y,.0026f,w,.030f,.0022f,.0018f,"@black");
            D.Face(x,y+.004f,.005f,w-.005f,.017f,label);
            int k=D.Face(x,y-.0085f,.005f,w-.010f,.0055f,"@low");
            Panel.lamps.Add(new Lamp{face=k,source=source,index=index});
        }
        void Field(float x,float y,float w,string title,string source,int count,int decimals=0,int idx=0)
        {
            Legend(x,y+.022f,Mathf.Min(w,.107f),title,.0164f);
            float step=Mathf.Min(.018f,(w-.010f)/count);
            D.Key(x,y,.00265f,w,.029f,.0022f,.00135f,"@alloy");
            D.Face(x,y,.005f,w-.004f,.025f,"@deep");
            int k=D.Points.Count;
            for(int j=0;j<count;j++)
                D.Face(x+step*(j-(count-1)*.5f),y,.0052f,step,.023f,"# ");
            Panel.meters.Add(new Meter{first=k,count=count,digits=decimals,source=source,index=idx});
        }
        void Dial(float x,float y,float radius,string face,string source,float min,float max,float start=-150,float end=150,int idx=0)
        {
            var g=rack[bus+2].draw;
            g.Frame(D.O,D.R,D.U);
            g.Disc(x,y,.0012f,radius*.93f,face,28);
            const int sides=28;
            for(int j=0;j<sides;j++)
            {
                float a=2*Mathf.PI*j/sides,b=2*Mathf.PI*(j+1)/sides;
                Vector3 Edge(float v,float z,float r) => g.At(x+r*Mathf.Sin(v),y+r*Mathf.Cos(v),z);
                g.Quad(Edge(a,.0002f,radius*1.03f),Edge(b,.0002f,radius*1.03f),Edge(b,.0046f,radius),Edge(a,.0046f,radius),"@black");
                g.Quad(Edge(a,.0046f,radius),Edge(b,.0046f,radius),Edge(b,.0040f,radius*.95f),Edge(a,.0040f,radius*.95f),"@alloy");
                g.Quad(Edge(a,.0040f,radius*.95f),Edge(b,.0040f,radius*.95f),Edge(b,.0012f,radius*.90f),Edge(a,.0012f,radius*.90f),"@body");
            }
            int k=g.Points.Count;
            float w=radius*.045f;
            g.Quad(g.At(x-w,y-radius*.26f,.0026f),g.At(x-w*.8f,y+radius*.55f,.0026f),
                g.At(x+w*.8f,y+radius*.55f,.0026f),g.At(x+w,y-radius*.26f,.0026f),"@white");
            g.Quad(g.At(x-w*.8f,y+radius*.55f,.0026f),g.At(x-w*.15f,y+radius*.80f,.0026f),
                g.At(x+w*.15f,y+radius*.80f,.0026f),g.At(x+w*.8f,y+radius*.55f,.0026f),"@white");
            g.Disc(x,y,.0030f,radius*.13f,"@alloy",12);
            g.Disc(x,y,.0033f,radius*.09f,"@black",12);
            rack[bus+2].needles.Add(new Needle{value=new Meter{source=source,index=idx},centre=g.At(x,y,0),normal=g.N,first=k,
                rest=g.Points.GetRange(k,g.Points.Count-k).ToArray(),min=min,max=max,start=start,end=end});
        }
        void DisplayButton(int screen,float x,float y,float w)
            => Button(x,y,w,pageKeys[screen],pageKeys[screen],"Cycle display "+(screen+1)+"  /  "+pageKeys[screen]);
        // Eight detents on a knurled selector, with four direct select keys per display.
        // Detents follow the physical display order, even when a page is chosen from the keyboard.
        void Selector(int screen,float centre,int side)
        {
            Frame(2.6605f,centre,4.950f,Vector3.right,Vector3.up);
            Base(.157f,.088f);
            int[] pages={side<0?0:5,side<0?1:4,2,3};
            string[] labels={"PFD","HDG","ENG","SYS"};
            for(int n=0;n<4;n++)
            {
                float x=-side*.028f+(n%2==0?-.0205f:.0205f);
                Button(x,n<2?.018f:-.018f,.035f,"SHOW"+screen+pages[n],labels[n],
                    "Display "+(screen+1)+"   /   "+new[]{"Flight instruments","Compass","Engine gauges","Fuel and systems"}[n],.029f);
                var cap=controls[controls.Count-1];cap.screen=screen;cap.choice=pages[n];
            }
            float cx=side*.043f,cy=.010f;
            D.Disc(cx,cy,.0031f,.027f,"@alloy",32);
            D.Disc(cx,cy,.0032f,.026f,"@black",32);
            for(int n=0;n<8;n++)
            {
                float a=(n-3.5f)*36f*Mathf.Deg2Rad;
                D.Disc(cx+.023f*Mathf.Sin(a),cy+.023f*Mathf.Cos(a),.00355f,.00145f,n==screen?"@gold":"@screw",10);
            }
            const int sides=32;
            for(int j=0;j<sides;j++)
            {
                float a=2*Mathf.PI*j/sides,b=2*Mathf.PI*(j+1)/sides;
                Vector3 Edge(float v,float z,float r) => D.At(cx+r*Mathf.Sin(v),cy+r*Mathf.Cos(v),z);
                D.Quad(Edge(a,.0036f,.018f),Edge(b,.0036f,.018f),Edge(b,.012f,.016f),Edge(a,.012f,.016f),j%2==0?"@edge":"@body");
                D.Quad(Edge(a,.012f,.016f),Edge(b,.012f,.016f),Edge(b,.014f,.014f),Edge(a,.014f,.014f),"@screw");
            }
            D.Disc(cx,cy,.014f,.014f,"@body",sides);
            D.Disc(cx,cy,.0141f,.0105f,"@black",sides);
            D.Disc(cx,cy,.0142f,.009f,"@edge",sides);
            D.Face(cx,-.028f,.0034f,.039f,.014f,"PAGE");
            int start=D.Points.Count;
            D.Face(cx,cy+.007f,.0143f,.0035f,.013f,"@gold");
            controls.Add(new KeyCap{id=pageKeys[screen],hint="Turn page selector on display "+(screen+1),
                bus=bus,normal=D.N,centre=D.At(cx,cy,.0143f),first=start,last=start+4,rotary=true,screen=screen,flag=-1});
        }


        // Keep these rails outside the visible aperture, including oblique sightlines
        // to the central pair. The dark gasket and retaining clips sit on the old lip.
        void DisplayRim(float aft,float right,float height,float width,float tall)
        {
            Frame(aft,right,height,Vector3.right,Vector3.up);
            float x=width*.5f+.0095f, y=tall*.5f+.0095f;
            for(int s=-1;s<=1;s+=2)
            {
                D.Key(0,s*y,0,width+.009f,.0052f,.0013f,.0006f,"@dark");
                D.Key(s*x,0,0,.0052f,tall+.009f,.0013f,.0006f,"@dark");
                D.Face(0,s*(y+.0011f),.0014f,width-.014f,.0009f,"@alloy");
                for(int t=-1;t<=1;t+=2)
                {
                    D.Key(s*x,t*y,0,.009f,.009f,.0024f,.0013f,"@edge");
                    D.Stud(s*x,t*y,.00255f,.0028f);
                    D.Key(s*x,t*tall*.29f,.00145f,.0062f,.016f,.0012f,.0007f,"@body");
                    D.Face(s*x,t*tall*.29f,.0028f,.0036f,.0016f,"@screw");
                }
            }
        }
        // Two bar graphs flanking the four moving levers. Each segment is tied to
        // the filtered native lever/brake sample, with index marks every quarter.
        void Quadrant()
        {
            for (int side=-1; side<=1; side+=2)
            {
                Frame(2.969f,side*.139f,4.815f,Vector3.back,Vector3.right);
                D.Key(0,0,-.020f,.295f,.047f,.022f,.003f,"@body");
                Base(.287f,.042f);
                D.Face(.104f,0,.0031f,.050f,.019f,side<0?"THR":"BRAKE");
                D.Key(-.030f,0,.0027f,.211f,.018f,.0017f,.0012f,"@deep");
                for (int j=0;j<20;j++)
                {
                    int k=D.Face(.065f-j*.010f,0,.00465f,.0079f,.012f,"@low");
                    Panel.lamps.Add(new Lamp{face=k,source=side<0?"LEVER":"PEDAL",index=j});
                }
                for(int j=0;j<=20;j++)
                {
                    float w=j%5==0?.0062f:.0028f;
                    D.Face(.070f-j*.010f,.010f+w*.5f,.0032f,.0014f,w,j%5==0?"@white":"@alloy");
                }
            }
        }
        void BuildFront()
        {
            Quadrant();
            for(int i=0;i<6;i++)
                DisplayRim(2.6642f,new[]{-.4f,-.21f,0f,0f,.21f,.4f}[i],i==2?5.135f:i==3?4.965f:5.11f,
                    IL76CockpitData.PageWidthMm[i]*.001f,IL76CockpitData.PageHeightMm[i]*.001f);
            // Primary crew. High-priority buttons above the yokes, cross-checks below.
            for(int i=0;i<2;i++)
            {
                int side=i==0?-1:1;
                Frame(2.664f,side*.750f,5.060f,Vector3.right,Vector3.up);
                Base(.258f,.328f);
                Legend(0,.144f,.138f,"AUTO FLIGHT",.021f);
                // Raised master key guards and two live capture indicators.
                for(int s=-1;s<=1;s+=2)
                {
                    D.Key(-.080f+s*.037f,.103f,.0027f,.006f,.046f,.014f,.0015f,"@alloy");
                    D.Face(-.080f+s*.037f,.103f,.017f,.0023f,.031f,"@gold");
                    Light(.094f*s,.144f,.044f,s<0?"HDG":"ALT",s<0?"APHDG":"APALT");
                }
                Rule(0,.130f,.230f);
                Button(-.080f,.103f,.065f,"AP","AP","Autopilot on or off   /   HDG + ALT   /   manual throttle");
                Button(0,.103f,.065f,"APHDG","HDG","Toggle heading hold");
                Button(.080f,.103f,.065f,"APALT","ALT","Toggle altitude hold");
                Field(-.060f,.040f,.109f,"SET   DEG","HDG",3);
                Field(.060f,.040f,.109f,"SET   M","ALT",5);
                Button(-.09f,.002f,.051f,"HDG-","HDG -","Heading reference  -5 deg",.031f);
                Button(-.03f,.002f,.051f,"HDG+","HDG +","Heading reference  +5 deg",.031f);
                Button(.03f,.002f,.051f,"ALT-","ALT -","Altitude reference  -100 m",.031f);
                Button(.09f,.002f,.051f,"ALT+","ALT +","Altitude reference  +100 m",.031f);
                Button(-.09f,-.038f,.051f,"SYNC","SYNC","Set references to current heading and altitude",.031f);
                Button(-.03f,-.038f,.051f,"BRI-","DIM","Decrease screen brightness",.031f);
                Button(.03f,-.038f,.051f,"BRI+","BRT","Increase screen brightness",.031f);
                Button(.09f,-.038f,.051f,"TEST","TEST","Check annunciator lamps for two seconds",.031f);
                Rule(0,-.058f,.23f);
                float row=side*.024f;
                DisplayButton(i==0?0:4,row-.063f,-.079f,.054f);
                DisplayButton(i==0?1:5,row,-.079f,.054f);
                Button(row+.063f,-.079f,.054f,"HOME"+i,"HOME","Restore this pair of displays");
                Field(-.0475f+side*.024f,-.134f,.088f,"RAD ALT   M","AGL",5);
                Field(.0475f+side*.024f,-.134f,.088f,"V/S   M/S","VS",5,1);
            }
            // Engine and flight cross-checks on the black plates of the lower crew panels
            for(int s=-1;s<=1;s+=2)
            {
                Frame(2.6685f,s*.365f,4.820f,Vector3.right,Vector3.up);
                for(int j=0;j<4;j++) Dial((j-1.5f)*.066f,0,.0300f,":N1","RPM",0,100,-150,150,j);
                Frame(2.6675f,s*.683f,4.805f,Vector3.right,Vector3.up);
                Dial(-.104f,0,.0470f,":VS","VS",-20,20,-240,60);
                Dial(0,0,.0470f,":G","G",-1,3);
                Dial(.104f,0,.0470f,":FUEL","FUELPCT",0,100);
            }
            Selector(0,-.400f,-1); Selector(1,-.210f,-1);
            Selector(4,.210f,1); Selector(5,.400f,1);
            // Thin eyebrow annunciator rail: no part protrudes into the screen apertures.
            Frame(2.700f,0,5.300f,Vector3.right,Vector3.up);
            Base(1,.048f);
            string[] glare = {"DOWN","MOVE","UP","BRAKE","RAMP","REV","RUN 1","RUN 2","RUN 3","RUN 4","FUEL","OPEN","SHUT","UP","MOVE","DOWN"};
            for(int j=0;j<glare.Length;j++)
                Light((j-7.5f)*.060f,0,.056f,glare[j],j>=6&&j<10?"RUN":glare[j],j-6);
            // The console is behind and to the captain's right. Read towards the
            // other seat, with the top of the legends on the right-hand edge.
            Frame(3.356f,0,4.810f,Vector3.back,Vector3.right);
            Base(.368f,.280f);
            Legend(0,.121f,.169f,"DISPLAY SELECT",.020f);
            DisplayButton(2,-.113f,.088f,.092f);
            DisplayButton(3,0,.088f,.092f);
            Button(.113f,.088f,.092f,"RESET","RESET","Restore all display pages, references and lighting");
            Rule(0,.064f,.33f);
            Field(-.083f,.028f,.150f,"TIMER   M : S","TIME",5);
            Field(.083f,.028f,.150f,"LAP   M : S","LAP",5);
            Button(-.113f,-.011f,.092f,"CLOCK","START","Start or pause flight timer");
            Button(0,-.011f,.092f,"LAP","LAP","Record a split time");
            Button(.113f,-.011f,.092f,"ZERO","ZERO","Clear timer and split");
            Rule(0,-.036f,.33f);
            Field(-.083f,-.072f,.15f,"MAX   G","MAX",5,2);
            Field(.083f,-.072f,.15f,"MIN   G","MIN",5,2);
            Button(-.113f,-.111f,.092f,"G","CLEAR","Reset the peak and minimum load record");
            Button(0,-.111f,.092f,"PNL-","DIM","Decrease panel lighting");
            Button(.113f,-.111f,.092f,"PNL+","BRT","Increase panel lighting");
        }

        void BuildAft()
        {
            // Look up and right from the captain's seat. The reader's right
            // still points aft, but the top edge of the roof panel is inboard.
            Frame(3.410f,0,6.015f,Vector3.back,Vector3.left);
            Base(.386f,.580f);
            Legend(0,.256f,.235f,"ENGINE STATUS",.031f);
            Rule(0,.228f,.350f);
            for(int j=0;j<4;j++)
            {
                float x=(j-1.5f)*.090f;
                Field(x,.176f,.084f,"N1   %","RPM",5,1,j);
                Light(x,.133f,.081f,"RUN "+(j+1),"RUN",j);
                Light(x,.096f,.081f,"REV","REVENG",j);
            }
            Rule(0,.063f,.35f);
            Field(-.088f,.017f,.161f,"SCREEN LIGHT","BRIGHT",3);
            Field(.088f,.017f,.161f,"PANEL LIGHT","PNL",3);
            Field(-.088f,-.049f,.161f,"THROTTLE   %","THR",3);
            Field(.088f,-.049f,.161f,"BRAKE   %","BRAKE",3);
            Rule(0,-.080f,.35f);
            Button(-.140f,-.118f,.062f,"DAY","DAY","Day illumination preset");
            Button(-.070f,-.118f,.062f,"NIGHT","NGT","Night illumination preset");
            Button(0,-.118f,.062f,"STD","STD","Standard illumination preset");
            Button(.070f,-.118f,.062f,"TEST","TEST","Check annunciators");
            Button(.140f,-.118f,.062f,"RESET","RESET","Restore display settings");
            Rule(0,-.156f,.35f);
            for (int j=0;j<6;j++)
            {
                string status=new[]{"DOWN","MOVE","UP","BRAKE","OPEN","SHUT"}[j];
                Light((j%3-1)*.112f,-.194f-(j/3)*.049f,.100f,status,status);
            }
            for(int s=-1;s<=1;s+=2)
            {
                // Both side consoles face their respective seated reader.
                Frame(3.185f,s*1.075f,5.03f,Vector3.back*s,Vector3.right*s);
                Base(.540f,.266f);
                Legend(0,.111f,.163f,"FLIGHT DATA",.023f);
                Rule(0,.091f,.505f);
                Field(-.206f,.051f,.096f,"AIR   KM/H","SPD",4);
                Field(-.206f,-.013f,.096f,"GROUND KM/H","GROUND",4);
                Field(-.103f,.051f,.096f,"HDG   DEG","HEAD",3);
                Field(-.103f,-.013f,.096f,"TRACK   DEG","TRACK",3);
                Field(0,.051f,.096f,"PITCH   DEG","PITCH",5,1);
                Field(0,-.013f,.096f,"ROLL   DEG","BANK",6,1);
                Field(.103f,.051f,.096f,"RUDDER   %","YAW",4);
                Field(.103f,-.013f,.096f,"BRAKE   %","BRAKE",3);
                Field(.206f,.051f,.096f,"FUEL   KG","FUEL",6);
                Field(.206f,-.013f,.096f,"FF   KG/H","FLOW",6);
                Rule(0,-.046f,.505f);
                Light(-.101f,-.072f,.090f,"RAMP","RAMP");
                Light(0,-.072f,.090f,"BRAKE","BRAKE");
                Light(.101f,-.072f,.090f,"REV","REV");
                Legend(0,-.109f,.141f,"HOLD R CTRL",.020f);

                Frame(4.875f,s*1.38545f,5.435f,Vector3.back*s,Vector3.up);
                Base(.75f,.386f);
                Legend(0,.165f,.174f,"ENGINE DATA",.027f);
                Rule(0,.14f,.70f);
                for(int j=0;j<4;j++)
                {
                    float x=(j-1.5f)*.176f;
                    Field(x,.095f,.16f,"N1   %","RPM",5,1,j);
                    Field(x,.027f,.16f,"THRUST   %","POWER",5,1,j);
                    Light(x-.038f,-.023f,.07f,"RUN "+(j+1),"RUN",j);
                    Light(x+.038f,-.023f,.07f,"REV","REVENG",j);
                }
                Rule(0,-.056f,.70f);
                Field(-.262f,-.11f,.154f,"TOTAL   KG","FUEL",6);
                Field(-.087f,-.11f,.154f,"FF   KG/H","FLOW",6);
                Field(.087f,-.11f,.154f,"FUEL   %","FUELPCT",3);
                Field(.262f,-.11f,.154f,"ENDUR   MIN","ENDUR",5);
                Legend(0,-.164f,.188f,"SYSTEMS",.020f);
            }
        }
        void BuildNav()
        {
            for(int i=0;i<2;i++)
            {
                DisplayRim(1.3038f,(2*i-1)*.13f,4.13f,.155f,.2f);
                Frame(1.300f,(2*i-1)*.340f,4.120f,Vector3.right,Vector3.up);
                Base(.190f,.236f);
                Legend(0,.094f,.150f,"NAV DISPLAYS",.022f);
                DisplayButton(6+i,-.042f,.049f,.074f);
                Button(.042f,.049f,.074f,"HOME2","HOME","Restore both navigator displays");
                Field(0,-.012f,.142f,i==0?"TRACK   DEG":"MSL   M",i==0?"TRACK":"MSL",5);
                Field(0,-.082f,.142f,i==0?"GROUND KM/H":"V/S   M/S",i==0?"GROUND":"VS",5);
                Frame(1.304f,(2*i-1)*.552f,4.176f,Vector3.right,Vector3.up);
                Dial(-.0485f,0,.0440f,":ASI","SPD",0,1000);
                Dial(.0485f,0,.0440f,":ALT","MSL",0,15000);
            }
        }
        int LampState(Lamp l,IL76ScreenData d)
        {
            if(Time.time<lampUntil) return 1;
            switch(l.source)
            {
                case "DOWN":return d.Gear==1?1:0;
                case "MOVE":return d.Gear==2?2:0;
                case "UP":return d.Gear==0?4:0;
                case "LEVER":return leverInput*20>=l.index+.5f?4:0;
                case "PEDAL":return brakeInput*20>=l.index+.5f?2:0;
                case "APHDG":return !HeadingHold?0:Mathf.Abs(Mathf.DeltaAngle(d.HeadingDeg,heading))<1f?1:2;
                case "APALT":return !AltitudeHold?0:Mathf.Abs(d.AltM-altitude)<10f?1:2;
                case "RUN":return d.EngFail[l.index]?3:d.EngValid[l.index]&&d.DiscRpm[2*l.index]>.05f?1:0;
                case "REVENG":return d.Reversed[l.index]?2:0;
                case "REV":return d.BayRounds>0?2:0;
                case "BRAKE":return brakeInput>.02f?2:0;
                case "FUEL":return d.FuelFraction<.10f?2:1;
                default:
                    string ramp=IL76AircraftController.Get(plane)?.Doors?.StatusText;
                    if (l.source=="SHUT") return ramp=="SHUT"?1:0;
                    if (l.source=="OPEN") return ramp=="OPEN"?2:0;
                    return ramp=="OPNG"||ramp=="CLSG"?2:0;
            }
        }
        float Read(Meter m,IL76ScreenData d)
        {
            switch(m.source)
            {
                case "MSL":return d.AltM;
                case "AGL":return d.RadarAltM;
                case "RPM":return d.DiscValid[m.index*2]?d.DiscRpm[m.index*2]*100:float.NaN;
                case "POWER":return d.EngPower[m.index]*100;
                case "VS":return d.ClimbMs;
                case "G":return d.G;
                case "TIME":return Clock;
                case "LAP":return split?lap:float.NaN;
                case "BRIGHT":return brightness*100;
                case "PNL":return illumination*100;
                case "MAX":return peak;
                case "MIN":return low;
                case "HEAD":return Mathf.Round(d.HeadingDeg)%360;
                case "TRACK":return Mathf.Round(d.TrackDeg)%360;
                case "GROUND":return d.GroundKmh;
                case "SPD":return d.SpeedKmh;
                case "BANK":return d.RollDeg;
                case "PITCH":return d.PitchDeg;
                case "THR":return leverInput*100;
                case "BRAKE":return brakeInput*100;
                case "YAW":return yawInput*100;
                case "FUEL":return d.FuelKg;
                case "FUELPCT":return d.FuelFraction*100;
                case "FLOW":return d.FuelFlowKgH;
                case "ENDUR":return d.FuelFlowKgH>1?60*d.FuelKg/d.FuelFlowKgH:float.NaN;
                case "HDG":return heading;
                case "ALT":return altitude;
                default:return float.NaN;
            }
        }
        bool Write(Rack r,Meter m,IL76ScreenData d)
        {
            float value=Read(m,d);
            bool clock=m.source=="TIME"||m.source=="LAP";
            int raw=!IL76InstrumentMath.Finite(value)?int.MaxValue:clock?Mathf.FloorToInt(value)%6000:
                Mathf.RoundToInt(value*(m.digits==2?100:m.digits==1?10:1));
            if (raw==m.prior) return false;
            m.prior=raw;
            bool negative=raw<0;
            bool showZeros=clock||m.source=="HEAD"||m.source=="HDG"||m.source=="TRACK";
            int n=Math.Abs(raw);
            if (clock&&raw!=int.MaxValue) n=(n/60)*100+n%60;
            int possible=m.count-(negative?1:0)-(m.digits>0?1:0);
            bool invalid=raw==int.MaxValue||n>=Mathf.Pow(10,possible);
            for(int j=0;j<m.count;j++)
            {
                int symbol;
                if (invalid) symbol=10;
                else if(clock&&j==2) symbol=13;
                else if(m.digits>0&&j==m.digits) symbol=12;
                else if(showZeros||n>0||j==0||m.digits>0&&j<=m.digits+1){symbol=n%10;n/=10;}
                else if(negative) {symbol=10; negative=false;}
                else symbol=11;
                r.draw.Map(m.first+4*(m.count-1-j),glyphs[symbol]);
            }
            return true;
        }
        void Refresh()
        {
            var d=Values;
            if(!d.Valid) return;
            if (!started) {low=peak=d.G; started=true; Sync();}
            low=Mathf.Min(d.G,low); peak=Mathf.Max(d.G,peak);
            for(int b=0;b<rack.Length;b++)
            {
                var r=rack[b]; if(!r.mesh) continue;
                bool dirty=false, moved=false;
                foreach (var m in r.meters) dirty |= Write(r,m,d);
                foreach (var n in r.needles)
                {
                    float value=Read(n.value,d);
                    if (!IL76InstrumentMath.Finite(value)) value=n.min;
                    float angle=Mathf.Lerp(n.start,n.end,Mathf.InverseLerp(n.min,n.max,value));
                    if (Mathf.Abs(angle-n.angle)<.4f) continue;
                    n.angle=angle; moved=true;
                    var turn=Quaternion.AngleAxis(angle,n.normal);
                    for(int j=0;j<n.rest.Length;j++) r.draw.Points[n.first+j]=n.centre+turn*(n.rest[j]-n.centre);
                }
                foreach (var l in r.lamps)
                {
                    int state=LampState(l,d);
                    if(state!=l.previous) {r.draw.Map(l.face,lampColors[state]);l.previous=state;dirty=true;}
                }
                foreach(var k in controls)
                {
                    if(k.bus!=b) continue;
                    if (k.rotary)
                    {
                        int detent=instruments.CurrentPage(k.screen);
                        if (detent>=0 && detent!=k.state)
                        {
                            float delta=((k.state<0?3.5f:k.state)-detent)*36;
                            var rotation=Quaternion.AngleAxis(delta,-k.normal);
                            for(int j=k.first;j<k.last;j++)
                                r.draw.Points[j]=k.centre+rotation*(r.draw.Points[j]-k.centre);
                            moved=true; k.state=detent;
                        }
                        continue;
                    }
                    bool down=k.release>Time.time;
                    if (down!=k.pressed)
                    {
                        Vector3 step=k.normal*(down?-.0025f:.0025f);
                        for(int j=k.first;j<k.last;j++) r.draw.Points[j]+=step;
                        k.pressed=down; moved=true;
                    }
                    bool lampTest=Time.time<lampUntil;
                    int page=Array.IndexOf(pageKeys,k.id);
                    int mode=lampTest?1:k.id=="AP"?(AutopilotActive?1:0):k.id=="APHDG"?(HeadingHold?1:0):
                        k.id=="APALT"?(AltitudeHold?1:0):down?1:k.choice>=0?(instruments.CurrentPage(k.screen)==k.choice?4:0):(page>=0&&instruments.CurrentPage(page)!=page)?2:
                        k.id=="CLOCK"&&running||k.id=="LAP"&&split?1:0;
                    if(k.state!=mode || k.id=="CLOCK"&&k.clock!=running)
                    {
                        k.state=mode;
                        r.draw.Map(k.flag,lampColors[mode]);
                        if (k.id=="CLOCK"){k.clock=running; r.draw.Map(k.flag-8,running?"STOP":"START");}
                        dirty=true;
                    }
                }
                if (dirty) r.mesh.SetUVs(0,r.draw.UV);
                if (moved) r.mesh.SetVertices(r.draw.Points);
            }
        }
        void Sync()
        {
            heading=(Mathf.RoundToInt(Values.HeadingDeg)+360)%360;
            altitude=Mathf.Clamp(Mathf.RoundToInt(Values.AltM),0,20000);
            instruments.HeadingBug(heading); instruments.AltitudeBug(altitude);
        }
        void Home(int screen)
        {
            int n=instruments.CurrentPage(screen);
            if(n>=0) instruments.SelectPage(screen,screen-n);
        }
        internal void Operate(string id)
        {
            if (!initialized || !Visible || !Values.Valid) return;
            int page=Array.IndexOf(pageKeys,id);
            if(page>=0) instruments.SelectPage(page,1);
            else if(id.Length==6 && id.StartsWith("SHOW",StringComparison.Ordinal))
            {
                int screen=id[4]-'0', target=id[5]-'0';
                int current=instruments.CurrentPage(screen);
                if(current>=0 && target>=0 && target<8) instruments.SelectPage(screen,target-current);
            }
            else switch(id)
            {
                case "AP":case "APHDG":case "APALT":ToggleHold(id);break;
                case "HOME0":Home(0);Home(1);break;
                case "HOME1":Home(4);Home(5);break;
                case "HOME2":Home(6);Home(7);break;
                case "HDG-":case "HDG+":
                    pickedHeading=true;
                    heading=(heading+(id=="HDG+"?5:355))%360;
                    instruments.HeadingBug(heading);break;
                case "ALT-":case "ALT+":
                    pickedAltitude=true;
                    altitude=Mathf.Clamp(altitude+(id=="ALT+"?100:-100),0,20000);
                    instruments.AltitudeBug(altitude);break;
                case "SYNC":Sync();pickedHeading=pickedAltitude=true;break;
                case "BRI-":brightness=Mathf.Max(.25f,brightness-.125f);break;
                case "BRI+":brightness=Mathf.Min(1.25f,brightness+.125f);break;
                case "PNL-":illumination=Mathf.Max(.25f,illumination-.125f);break;
                case "PNL+":illumination=Mathf.Min(1.25f,illumination+.125f);break;
                case "DAY":illumination=brightness=1.25f;break;
                case "NIGHT":illumination=.375f;brightness=.50f;break;
                case "STD":illumination=brightness=1;break;
                case "TEST":lampUntil=Time.time+2f;break;
                case "CLOCK":
                    if(running) elapsed=Clock;
                    else since=Time.time;
                    running=!running;break;
                case "LAP":lap=Clock; split=true;break;
                case "ZERO":elapsed=0; lap=0; since=Time.time; split=false; break;
                case "G":low=peak=Values.G;break;
                case "RESET":
                    Disconnect("RESET");
                    pickedHeading=pickedAltitude=false;
                    for(int j=0;j<pageKeys.Length;j++) Home(j);
                    illumination=brightness=1;
                    Sync(); break;
                default:return;
            }
            foreach(var k in controls) if(k.id==id) k.release=Time.time+.16f;
            instruments.DisplayGain(brightness);
            instruments.SetFaceGain(illumination);
            IL76DeckArt.Gain(paint,illumination);
            refresh=0;
        }
        // Free-look reticle for locked-cursor mode. No cursor state changes, menu interception,
        // raycast colliders, synthetic clicks, control remapping or camera overrides.
        Vector2 pointer;
        string status;
        int priorSelection=-2;
        void InputStep()
        {
            var key=Keyboard.current;
            if(key==null||!key.rightCtrlKey.isPressed||Time.timeScale<=0||DynamicMap.mapMaximized||RadialMenuMain.IsInUse()) {holding=false; keyMode=false; return;}
            bool first=!holding;
            holding=true;
            var mouse=Mouse.current;
            pointer=mouse!=null&&Cursor.lockState!=CursorLockMode.Locked&&Cursor.visible?
                mouse.position.ReadValue():new Vector2(Screen.width*.5f,Screen.height*.5f);
            if (first) {keyMode=false; selected=-1;priorSelection=-2;repeat=float.PositiveInfinity;}
            if(key.leftBracketKey.wasPressedThisFrame||key.rightBracketKey.wasPressedThisFrame)
            {
                keyMode=true;repeat=float.PositiveInfinity;
                selected=(Mathf.Max(selected,key.rightBracketKey.wasPressedThisFrame?-1:0)+
                    (key.rightBracketKey.wasPressedThisFrame?1:-1)+controls.Count)%controls.Count;
            }
            if (!keyMode)
            {
                selected=-1;
                var cam=Camera.main;
                if(cam)
                {
                    float best=Mathf.Max(25,Screen.height*.036f);
                    for(int j=0;j<controls.Count;j++)
                    {
                        var cap=controls[j];var r=rack[cap.bus];
                        if(!r.renderer.enabled) continue;
                        Vector3 world=r.parent.TransformPoint(cap.centre);
                        if(Vector3.Dot(r.parent.TransformDirection(cap.normal),cam.transform.position-world)<=0) continue;
                        var p=cam.WorldToScreenPoint(world); if(p.z<=0) continue;
                        float dist=Vector2.Distance(pointer,new Vector2(p.x,p.y));
                        if(dist<best){best=dist;selected=j;}
                    }
                }
            }
            for(int i=0;i<8;i++)
                if(key[(Key)((int)Key.Digit1+i)].wasPressedThisFrame) { Operate(pageKeys[i]); break; }
            if (selected>=0)
            {
                var cap=controls[selected];
                bool press=key.enterKey.wasPressedThisFrame || (mouse!=null && (mouse.middleButton.wasPressedThisFrame||mouse.leftButton.wasPressedThisFrame));
                if(press) { Operate(cap.id);repeat=Time.unscaledTime+.45f; }
                else if (key.enterKey.isPressed&&Time.unscaledTime>repeat&&(cap.id.EndsWith("+",StringComparison.Ordinal)||cap.id.EndsWith("-",StringComparison.Ordinal)))
                { Operate(cap.id);repeat=Time.unscaledTime+.11f; }
            }
            if (priorSelection!=selected)
            {
                priorSelection=selected;
                status=selected<0?"Point at a key or use [ and ] to select":"CLICK  /  ENTER     "+controls[selected].hint;
            }
        }
        void OnGUI()
        {
            if (Event.current.type!=EventType.Repaint || (!holding && Time.unscaledTime>=noticeEnd) || !Visible) return;
            float w=Mathf.Min(Screen.width-16,540);
            if (Time.unscaledTime<noticeEnd) GUI.Box(new Rect((Screen.width-w)*.5f,Screen.height-147,w,31),notice);
            if (!holding) return;
            if(!keyMode) GUI.Box(new Rect(pointer.x-5,Screen.height-pointer.y-5,10,10),GUIContent.none);
            GUI.Box(new Rect((Screen.width-w)*.5f,Screen.height-113,w,52),
                "IL-76     [  ]   SELECT       1 - 8   CYCLE DISPLAY       RELEASE R CTRL   EXIT\n"+status);
        }
        void LateUpdate()
        {
            if (faulted) return;
            try
            {
                if (AutopilotActive && !InCommand) Disconnect("LOCAL CONTROL LOST");
                bool visible=Visible;
                if (visible&&!initialized) Init();
                if(!initialized) return;
                foreach(var r in rack)
                    if(r.renderer) r.renderer.enabled=visible&&r.gate&&r.gate.enabled&&r.gate.gameObject.activeInHierarchy;
                if(!visible){holding=false;return;}
                if(footL&&footR)
                {
                    float delta=yawInput*.025f;
                    footL.localPosition=footLRest-Vector3.forward*delta;
                    footR.localPosition=footRRest+Vector3.forward*delta;
                }
                InputStep();
                if(Time.time>=refresh){ refresh=Time.time+.05f; Refresh(); }
            }
            catch(Exception e)
            {
                faulted=true; holding=false; Disconnect("DECK FAULT");
                IL76Log.Error("Flight deck stopped, main instruments remain independent: "+e);
                foreach(var r in rack) if(r.renderer) r.renderer.enabled=false;
            }
        }
        void OnDestroy()
        {
            if(footL) footL.localPosition=footLRest;
            if(footR) footR.localPosition=footRRest;
            foreach(var r in rack)
            {
                if(r.renderer) Destroy(r.renderer.gameObject);
                if(r.mesh) Destroy(r.mesh);
            }
            if(paint) Destroy(paint);
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class IL76DeckControlSampler
    {
        [HarmonyPriority(Priority.Last)]
        static void Prefix(Aircraft __instance)
        {
            if (!__instance || __instance.definition==null || __instance.definition.jsonKey!=IL76Names.DefinitionKey) return;
            var deck=__instance.GetComponent<IL76FlightDeck>();
            if (!deck || !deck.AutopilotActive) return;
            try { deck.FlySelected(); }
            catch(Exception e) { deck.Disconnect("INPUT ERROR"); IL76Log.WarnOnce("deck:ap",e.Message); }
        }
        [HarmonyPriority(Priority.Last)]
        static void Postfix(Aircraft __instance)
        {
            if (!__instance || __instance.definition==null || __instance.definition.jsonKey!=IL76Names.DefinitionKey) return;
            try
            {
                if(GameManager.IsLocalAircraft(__instance))
                    __instance.GetComponent<IL76FlightDeck>()?.ObserveControls();
            }
            catch(Exception e) { IL76Log.WarnOnce("deck:controls", "Flight deck input tracking unavailable: "+e.Message); }
        }
    }
}

