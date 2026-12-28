using System;
using UnityEngine;
using static J35Runtime.J35ScreenPages;

namespace J35Runtime
{
    public sealed partial class J35Cockpit
    {
        const int Dark=6, Border=7, Sky=8, Earth=9;
        sealed class CanvasMesh
        {
            const int Size=1360;
            readonly Vector3[] v=new Vector3[4*Size], n=new Vector3[4*Size];
            readonly Vector2[] uv=new Vector2[4*Size];
            readonly int[] idx=new int[6*Size];
            public int count;
            public CanvasMesh()
            {
                for(int k=0;k<Size;k++)
                {
                    int j=6*k, o=4*k;
                    idx[j]=idx[j+3]=o; idx[j+1]=o+1; idx[j+2]=idx[j+4]=o+2; idx[j+5]=o+3;
                }
            }
            public void Quad(Vector3 mid, Vector3 across, Vector3 up, int colour, int glyph=-1)
            {
                J35ScreenFont.Uv(glyph<0 ? 64 : glyph,colour,out float x0,out float y0,out float x1,out float y1);
                if(glyph<0) { x0=x1=(x0+x1)*.5f; y0=y1=(y0+y1)*.5f; }
                int i=count++*4;
                v[i]=mid-across-up; v[i+1]=mid-across+up; v[i+2]=mid+across+up; v[i+3]=mid+across-up;
                n[i]=n[i+1]=n[i+2]=n[i+3]=Vector3.Cross(up.normalized,across.normalized);
                uv[i]=new Vector2(x0,y0); uv[i+1]=new Vector2(x0,y1); uv[i+2]=new Vector2(x1,y1); uv[i+3]=new Vector2(x1,y0);
            }
            public void CardRow(Vector3 center,Vector3 across,Vector3 up,float lo,float hi,int colour)
            {
                float bottom=Mathf.Sqrt(Mathf.Max(0,3600-lo*lo));
                float top=Mathf.Sqrt(Mathf.Max(0,3600-hi*hi));
                int o=4*count;
                Quad(center,across,up,colour);
                v[o]=center+up*lo-across*bottom; v[o+1]=center+up*hi-across*top;
                v[o+2]=center+up*hi+across*top; v[o+3]=center+up*lo+across*bottom;
            }
            public void Apply(Mesh target)
            {
                target.Clear();
                target.SetVertices(v,0,count*4); target.SetNormals(n,0,count*4); target.SetUVs(0,uv,0,count*4);
                target.SetTriangles(idx,0,count*6,0,false);
                target.bounds=new Bounds(new Vector3(0,-.10f,.44f),new Vector3(1,.46f,1));
            }
        }
        CanvasMesh display;
        readonly J35ScreenGrid digits=new J35ScreenGrid();
        int drawn;
        static readonly Vector3 Across=Vector3.right*.001f;
        static Vector3 Above => PanelUp*.001f;
        static Vector3 At(float x,float y,float layer) =>
            PanelBase-Origin+Across*x+Above*y+PanelOut*(.004f+.00024f*layer);

        void Box(float x,float y,float w,float h,int col,int layer=1)
        {
            if(w>0 && h>0) display.Quad(At(x,y,layer),Across*(.5f*w),Above*(.5f*h),col);
        }

        void Line(float x0,float y0,float x1,float y1,int col,float width=1.3f,int layer=3)
        {
            Vector3 a=At(x0,y0,layer), b=At(x1,y1,layer), along=(b-a)*.5f;
            if(along.sqrMagnitude<1e-9f) return;
            display.Quad((a+b)*.5f,along,Vector3.Cross(along.normalized,PanelOut)*(.0005f*width),col);
        }

        void TextAt(float x,float y,string s,int col=Green,float h=11)
        {
            float cw=h*2/3;
            for(int i=0;i<s.Length;i++) if(s[i]!=' ')
                display.Quad(At(x+(i-(s.Length-1)*.5f)*cw,y,6),Across*(cw*.5f),Above*(h*.5f),col,J35ScreenFont.IndexOf(s[i]));
        }
        void Num(float x,float y,float value,int width,int dec=0,int col=Green,float h=15,bool sign=false)
        {
            digits.PutNumber(0,0,width,value,dec,sign,col);
            int first=0;
            while(first<width && digits.Ch[first]==' ') first++;
            for(int i=first;i<width;i++)
                display.Quad(At(x+(i-(width-1+first)*.5f)*h*2/3,y,6),Across*(h/3),Above*(h*.5f),col,J35ScreenFont.IndexOf(digits.Ch[i]));
        }

        void Gauge(float x,float y,float width,float fraction,int colour,bool centered=false)
        {
            float amount=width*(centered ? Mathf.Clamp(fraction,-1,1)*.5f : Mathf.Clamp01(fraction));
            Box(x,y,width,6,Border);
            Box(x+(centered ? 0 : -width*.5f)+amount*.5f,y,Mathf.Abs(amount),5,colour,2);
            for(int i=-2;i<=2;i++) Box(x+width*i*.25f,y,1.2f,i==0 ? 10 : 8,Grey,3);
        }

        void DrawSide(J35ScreenGrid g,int mode,string name)
        {
            var d=data; var c=aircraft.GetInputs();
            g.Clear(); Title(g,KeyNames[8+mode],name);
            void Row(int row,string label,float value,int dec,string unit,int colour=Green)
            {
                g.Put(row,0,label,Grey); g.PutNumber(row,7,8,value,dec,false,colour); g.Put(row,16,unit,Cyan);
            }
            if(mode==2)
            {
                Row(2,"LEFT",d.RpmL*100,1,"%",d.EngFailL?Red:Green); g.PutBar(3,0,22,d.RpmL,Green,Grey);
                Row(4,"RIGHT",d.RpmR*100,1,"%",d.EngFailR?Red:Green); g.PutBar(5,0,22,d.RpmR,Green,Grey);
                Row(6,"POWER",c.throttle*100,0,"%"); Row(7,"THRUST",d.Throttle*100,1,"%");
                Row(8,"FUEL",d.FuelKg,0,"KG"); g.PutBar(9,0,22,d.FuelFraction,d.FuelFraction<.2f?Amber:Cyan,Grey);
            }
            else if(mode==3)
            {
                Row(2,"PITCH",100*c.pitch,0,"%"); Row(3,"ROLL",100*c.roll,0,"%"); Row(4,"YAW",100*c.yaw,0,"%");
                Row(5,"BRAKE",100*c.brake,0,"%"); Row(6,"POWER",100*c.throttle,0,"%");
                Row(7,"BANK",d.BankDeg,1,"DEG"); Row(8,"AOA",d.AoaDeg,1,"DEG");
                g.Put(9,0,d.Gear==1?"GEAR DOWN":d.Gear==2?"GEAR TRANSIT":"GEAR UP",d.Gear==2?Amber:Green);
            }
            else if(mode==4)
            {
                g.Put(2,0,timer?"RUNNING":"HELD",timer?Green:Amber);
                Row(3,"TIME",Elapsed,1,"SEC"); Row(4,"FLT",Time.time-initializedAt,0,"SEC");
                Row(6,"REF",reference*altScale,0,imperial?"FT":"M");
                Row(7,"DELTA",(data.AltM-reference)*altScale,0,imperial?"FT":"M");
                Row(8,"PEAK",d.GMax,2,"G"); Row(9,"LOAD",d.G,2,"G");
            }
            else
            {
                Row(2,"SPD",d.SpeedKmh*speedScale,0,imperial?"KT":"KM/H");
                Row(3,"MACH",d.Mach,2,""); Row(4,"ALT",d.AltM*altScale,0,imperial?"FT":"M");
                Row(5,"CLIMB",d.ClimbMs*vsScale,0,imperial?"FT/M":"M/S"); Row(6,"PITCH",d.PitchDeg,1,"DEG");
                Row(7,"BANK",d.BankDeg,1,"DEG"); Row(8,"HDG",d.HeadingDeg,0,"DEG"); Row(9,"AOA",d.AoaDeg,1,"DEG");
            }
        }

        // The glass reflects the sky through the space between glyphs. Give
        // the lit page one dark face in the same local frame as its live text.
        void Backing(Screen s)
        {
            var normal=Vector3.Cross(s.up,s.right);
            display.Quad(s.centre-normal*.0008f,s.right*(s.w*.5f+.0017f),s.up*(s.h*.5f+.0017f),Dark);
        }

        void DrawDeck()
        {
            if(display==null) display=new CanvasMesh();
            display.count=0;
            if(data.Valid) { Backing(leftPage); Backing(rightPage); }
            if(!nativePage) DrawCenter();
            Legends();
            drawn=display.count;
            display.Apply(deckMesh);
        }
        // Twin tachometers, each swept from eight to four o'clock. White
        // pointers remain legible against the scale at all brightness levels.
        void Tach(float x,float y,float rpm,bool valid,bool failed,string side)
        {
            int ink=failed?Red:Green;
            float lastX=0,lastY=0;
            for(int i=0;i<=32;i++)
            {
                float a=(i/32f-.5f)*240*Mathf.Deg2Rad, u=Mathf.Sin(a),v=Mathf.Cos(a);
                if(i>0) Line(lastX,lastY,x+23*u,y+23*v,ink,1.45f);
                if(i%4==0) Line(x+23*u,y+23*v,x+18*u,y+18*v,ink);
                lastX=x+23*u; lastY=y+23*v;
            }
            if(valid && !failed)
            {
                float a=(Mathf.Clamp01(rpm)-.5f)*240*Mathf.Deg2Rad;
                Line(x,y,x+20*Mathf.Sin(a),y+20*Mathf.Cos(a),White,2,4);
                Box(x,y,4,4,White,4);
                Num(x,y-17,100*rpm,5,1,Green,11);
            }
            else TextAt(x,y,failed?"FAIL":"OFF",failed?Red:Grey,10);
            TextAt(x,y-29,side,Grey,11);
        }

        void Tape(float x,float fill,int ink)
        {
            const float bottom=-61, span=61;
            float h=span*Mathf.Clamp01(fill);
            Box(x,bottom+span*.5f,10,span,Border);
            Box(x,bottom+h*.5f,7,h,ink,2);
            for(int i=0;i<=4;i++) Box(x,bottom+span*i/4,13,1.2f,Grey,3);
            Box(x,bottom+h,14,2,White,4);
        }

        void DrawCenter()
        {
            Box(0,0,594,225,Dark,0);
            Box(0,81,562,1.5f,Grey);
            for(int side=-1;side<=1;side+=2)
            {
                Box(side*156,-1,1.5f,203,Grey);
                Box(side*219,-72,117,1.4f,Grey);
            }
            bool feed=ShowingFeed;
            TextAt(-219,92,"FLIGHT",Green,14);
            TextAt(0,92,feed?VideoTitle:Titles[page],Green,14);
            TextAt(219,92,"ENGINES",Green,14);
            var d=data;
            TextAt(-255,63,imperial?"KT":"KM/H",Grey,12); Num(-202,63,d.SpeedKmh*speedScale,5,0,Green,21);
            TextAt(-255,40,"MACH",Grey,12); Num(-202,40,d.Mach,5,2,Green,16);
            Box(-219,29,114,1,Border);
            TextAt(-255,15,imperial?"FT":"M",Grey,12); Num(-202,15,d.AltM*altScale,6,0,Green,19);
            TextAt(-255,-7,"REF",Grey,12); Num(-202,-7,reference*altScale,6,0,Cyan,15);
            TextAt(-255,-28,imperial?"FT/M":"M/S",Grey,12); Num(-202,-28,d.ClimbMs*vsScale,7,0,Green,14,true);
            Box(-219,-39,114,1,Border);
            TextAt(-254,-48,"G",Grey,10); TextAt(-193,-48,"PEAK",Grey,10);
            Num(-254,-61,d.G,5,1,d.G>9 || d.G< -3?Red:Green,14); Num(-193,-61,d.GMax,4,1,Green,14);
            TextAt(-219,-87,d.Gear==1?"GEAR DOWN":d.Gear==2?"GEAR TRANSIT":"GEAR UP",d.Gear==2?Amber:Green,13);

            Tach(189,50,d.RpmL,d.EngValidL,d.EngFailL,"L RPM");
            Tach(249,50,d.RpmR,d.EngValidR,d.EngFailR,"R RPM");
            Box(219,11,114,1,Border);
            int fuel=d.FuelFraction<.1f?Red:d.FuelFraction<.2f?Amber:Green;
            float power=aircraft.GetInputs().throttle;
            Tape(171,d.FuelFraction,fuel); Tape(267,power,Green);
            TextAt(219,-2,"FUEL KG",Grey,11); Num(219,-17,d.FuelKg,5,0,fuel,16);
            TextAt(219,-37,"PWR %",Grey,11); Num(219,-53,100*power,3,0,Green,16);
            TextAt(219,-87,d.PartsCritical+d.PartsGone>0?"CHECK SYS":d.PartsDamaged>0?"DAMAGE":"SYS OK",
                d.PartsCritical+d.PartsGone>0?Red:d.PartsDamaged>0?Amber:Green,13);
            if(feed) return;
            switch(page)
            {
                case 0: Horizon(); break;
                case 1:
                    for(int i=0;i<2;i++)
                    {
                        int x=i==0?-73:73;
                        TextAt(x,58,i==0?"LEFT":"RIGHT",Grey,13);
                        float f=i==0?d.RpmL:d.RpmR;
                        bool failed=i==0?d.EngFailL:d.EngFailR;
                        Num(x,29,f*100,5,1,failed?Red:Green,28); Gauge(x,6,116,f,failed?Red:Green);
                        TextAt(x,-13,failed?"OFFLINE":"RPM %",failed?Red:Cyan,13);
                    }
                    TextAt(-73,-43,"THRUST %",Grey); TextAt(73,-43,"FUEL %",Grey);
                    Num(-73,-68,d.Throttle*100,5,1,Green,20); Num(73,-68,d.FuelFraction*100,5,1,Green,20);
                    break;
                case 2:
                    var c=aircraft.GetInputs();
                    Axis(58,"PITCH",c.pitch); Axis(27,"ROLL",c.roll); Axis(-4,"YAW",c.yaw);
                    Axis(-35,"POWER",c.throttle,false); Axis(-66,"BRAKE",c.brake,false); break;
                case 3:
                    Status(56,"INTACT",d.PartsTotal-d.PartsDamaged-d.PartsCritical-d.PartsGone,Green);
                    Status(25,"DAMAGED",d.PartsDamaged,Amber); Status(-6,"CRITICAL",d.PartsCritical,Red);
                    Status(-37,"DETACHED",d.PartsGone,Red);
                    TextAt(0,-72,d.WorstPartState>0?d.WorstPartKey:"ALL PARTS NOMINAL",d.WorstPartState>0?Amber:Cyan,13); break;
                case 4:
                    TextAt(0,56,timer?"TIMER RUNNING":"TIMER HELD",timer?Green:Amber,14);
                    Num(0,18,Elapsed,8,1,Green,37); TextAt(0,-12,"SECONDS",Cyan);
                    TextAt(-76,-43,"FLIGHT MIN",Grey); TextAt(75,-43,"PEAK G",Grey);
                    Num(-76,-68,(Time.time-initializedAt)/60,6,1,Green,18); Num(75,-68,gMax,5,2,Green,18); break;
                case 5: Plot(); break;
            }
        }
        static readonly string[] Titles={"ATTITUDE","ENGINES","CONTROL INPUTS","AIRFRAME","CHRONOMETER","TRACK   /   NORTH UP"};

        void Axis(int y,string label,float f,bool signed=true)
        {
            TextAt(-110,y,label,Grey,13); Gauge(0,y,138,f,Cyan,signed); Num(110,y,100*f,4,0,Green,14,signed);
        }
        void Status(int y,string label,int value,int colour)
        {
            TextAt(-97,y,label,Grey,13); Gauge(12,y,108,value/Mathf.Max(1f,data.PartsTotal),colour);
            Num(110,y,value,3,0,value>0?colour:Green);
        }

        void Horizon()
        {
            var d=data;
            float a=d.BankDeg*Mathf.Deg2Rad, cs=Mathf.Cos(a), sn=Mathf.Sin(a);
            // Split a circular card at the exact pitch line. Each row shares
            // both endpoints with the next one so the perimeter stays continuous.
            var center=At(-3,-7,1);
            var across=Across*cs+Above*sn;
            var up=Above*cs-Across*sn;
            float cut=-d.PitchDeg*2, lo=-59.999f;
            for(int j=1;j<=48;j++)
            {
                float hi=-59.999f*Mathf.Cos(Mathf.PI*j/48);
                if(cut>lo+.001f && cut<hi-.001f)
                {
                    display.CardRow(center,across,up,lo,cut,Earth);
                    display.CardRow(center,across,up,cut,hi,Sky);
                }
                else display.CardRow(center,across,up,lo,hi,(lo+hi)*.5f<=cut?Earth:Sky);
                lo=hi;
            }
            // Fixed bank scale with a moving horizon index.
            for(int i=-6;i<=6;i++)
            {
                float r=i*10*Mathf.Deg2Rad,x=Mathf.Sin(r),y=Mathf.Cos(r);
                float tip=i%3==0?71:67;
                Line(-3+x*63,-7+y*63,-3+x*tip,-7+y*tip,i==0?White:Grey,1.6f);
            }
            Line(-3-sn*53,-7+cs*53,-3-sn*62,-7+cs*62,White,2.2f);
            for(int i=-8;i<=8;i++)
            {
                float y=(i*10-d.PitchDeg)*2;
                if(Mathf.Abs(y)>54) continue;
                float w=i==0?Mathf.Sqrt(3600-y*y):i%2==0?22:12;
                Line(-3-y*sn-w*cs,-7+y*cs-w*sn,-3-y*sn+w*cs,-7+y*cs+w*sn,White,i==0?2:1);
            }
            for(int side=-1;side<=1;side+=2)
            {
                float tip=-3+side*12;
                Line(-3+side*38,-7,tip,-7,Dark,6,4);
                Line(tip,-7,tip,-14,Dark,6,4);
                Line(-3+side*37,-7,tip,-7,White,3,5);
                Line(tip,-7,tip,-13,White,3,5);
            }
            Box(-3,-7,8,8,Dark,4); Box(-3,-7,5,5,White,5);
            TextAt(-105,45,"PITCH",Grey); Num(-105,22,d.PitchDeg,5,1,Green,15,true);
            TextAt(103,45,"BANK",Grey); Num(103,22,d.BankDeg,6,1,Green,15,true);
            TextAt(-105,-30,"AOA",Grey); Num(-105,-53,d.AoaDeg,5,1,Cyan,15,true);
            TextAt(103,-30,"HDG",Grey); Num(103,-53,Mathf.Round(d.HeadingDeg)%360,3,0,Cyan,16);
            TextAt(-49,-87,imperial?"AGL FT":"AGL M",Grey); Num(20,-87,d.RadarAltM*altScale,6,0,Green,14);
        }

        // North-up local trace from the aircraft's global coordinates. The stock
        // display texture remains untouched for native camera and HUD consumers.
        readonly Vector2[] trail=new Vector2[96];
        float trailNext;
        int atTrail,trailCount;
        void RecordTrack()
        {
            if(Time.time<trailNext) return;
            var p=aircraft.GlobalPosition();
            trail[atTrail]=new Vector2(p.x,p.z);
            atTrail=(atTrail+1)%trail.Length;
            trailCount=Math.Min(trailCount+1,trail.Length);
            trailNext=Time.time+1;
        }
        void Plot()
        {
            for(int i=-4;i<=4;i++) Box(32*i,-9,1,152,Border);
            for(int i=-2;i<=2;i++) Box(0,32*i-9,258,1,Border);
            var p=aircraft.GlobalPosition(); var pos=new Vector2(p.x,p.z);
            Vector2 last=Vector2.zero;
            for(int i=0;i<trailCount;i++)
            {
                Vector2 delta=(trail[(atTrail-1-i+trail.Length)%trail.Length]-pos)*.016f;
                if(Mathf.Abs(delta.x)>128 || Mathf.Abs(delta.y)>76) break;
                Line(last.x,last.y-9,delta.x,delta.y-9,Cyan,2); last=delta;
            }
            float a=data.HeadingDeg*Mathf.Deg2Rad;
            float x=Mathf.Sin(a), y=Mathf.Cos(a);
            for(int i=-1;i<=1;i+=2) Line(-x*9+i*7*y,-9-y*9-i*7*x,x*14,-9+y*14,Amber,2,4);
            TextAt(-96,67,"2 KM / DIV",Grey); TextAt(0,67,"N",White);
            TextAt(-87,-88,"E KM",Grey); Num(-34,-88,p.x*.001f,7,1,Green,12,true);
            TextAt(39,-88,"N KM",Grey); Num(95,-88,p.z*.001f,7,1,Green,12,true);
        }

        // Names are cut into the key mesh by the art build. The live layer only
        // marks the page in use, the key being pressed and the one selected.
        void Legends()
        {
            for(int i=0;i<KeyPoints.Length;i++)
            {
                bool main=i<8;
                bool active=i<6?page==i:i<8?false:i<14?leftPage.page==i-8:i<20?rightPage.page==i-14:i==20?timer:i==23&&imperial;
                bool chosen=i==selected && selecting;
                if(!chosen && !active && pressed!=i) continue;
                Vector3 up=main?PanelUp:Vector3.forward, n=main?PanelOut:Vector3.up;
                Vector3 p=KeyPoints[i]-Origin-(pressed==i?n*.002f:Vector3.zero);
                display.Quad(p-up*(main?.0061f:.013f),Vector3.right*.014f,up*.0008f,chosen || pressed==i?Amber:Green);
            }
        }
    }
}
