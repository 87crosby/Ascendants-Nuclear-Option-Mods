using System;
using UnityEngine;

namespace YF23
{
    internal sealed partial class InstrumentPanel
    {
        static Color32 Health(in Readings.Engine e)=>e.gone||e.fire?Fire:e.damaged?Amber:Green;
        static string State(Readings r,int side,out Color32 tone)
        {
            ref var e=ref r.engines[side];
            tone=e.gone||e.fire?Fire:e.off&&r.cold?Text:e.off||e.damaged?Amber:Green;
            return e.gone?"LOST":e.fire?"FIRE":e.off?"OFF":e.wet>.5f?"A/B":e.rpm<.35f?"IDLE":"DRY";
        }
        static readonly string[] EngineNames={"ENG L","ENG R"};

        /// <summary>Both engines left and right of the rear body with its ducts and exhaust troughs, the fuel below.</summary>
        internal void Engines(Readings r)
        {
            Clear(Ink);
            Rear(r);
            for(int side=0;side<2;side++)Engine(r,side,side==0?4:Width-4-EngineW);
            Box(0,276,Width,2,Edge);
            // Fuel: what is left, how fast it goes, how long and how far it lasts.
            var tone=FuelTone(r.fuel);
            Label(10,240,"FUEL",1,Text,-1);Label(86,240,r.imperial?"KLB":"TONNES",0,Dim,-1);
            ValueFit(176,186,Round(Load(r,r.fuelKg)*10),5,tone,164,1,2,1);
            Label(268,240,"%",1,Text,1);ValueFit(250,240,Round(r.fuel*100),1,tone,60,1);
            const int bx=192,bw=326;
            Frame(bx,186,bw,42,2,Rim);Box(bx+4,190,Round(Clamp(r.fuel,0,1)*(bw-8)),34,Mix(tone,Ink,120));
            for(int i=1;i<4;i++)Box(bx+bw*i/4-1,186,2,i==2?16:10,Edge);
            Box(bx+Round(bw*.2f)-1,186,2,42,Amber);
            // The tanks of the left half, the middle and the right half as three levels: a leak shows as a lopsided picture.
            Label(300,240,"L",0,Text,-1);Label(382,240,"C",0,Text,-1);Label(458,240,"R",0,Text,-1);
            Share(r,-1,318,242);Share(r,0,398,242);Share(r,1,474,242);
            const int h=92,y=84;
            Cell(4,y,168,h,r.imperial?"FLOW LB/M":"FLOW KG/M",Text,Rim);ValueFit(162,y+10,Round(r.flow*60*(r.imperial?2.2046f:1)),4,Green,150,1);
            Cell(180,y,168,h,r.leak?null:"TIME LEFT",Text,r.leak?Fire:Rim);Clock(338,y+10,r.endurance,4);
            float far=r.endurance>0?r.endurance*60*r.ground:0;
            Cell(356,y,168,h,r.imperial?"REACH NM":"REACH KM",Text,Rim);
            if(far>1000 && r.moving)ValueFit(514,y+10,Round(Range(r,far)),4,r.steer==3&&far<r.range*1.15f?Amber:Green,150,1);else Label(514,y+10,"---",4,Dim,1);
            if(r.leak){Box(184,140,160,32,Fire);Label(264,145,"FUEL LEAK",1,Ink);}
            Head("ENG",r);
            Tabs(4);
        }
        /// <summary>Hours and minutes, right edge at x. A time that makes no sense is dashes.</summary>
        void Clock(int x,int y,float minutes,int size)
        {
            if(!(minutes>0 && minutes<5999)){Label(x,y,"--:--",size,Dim,1);return;}
            int m=Round(minutes);var tone=m<15?Amber:Green;
            int one=Measure("0".AsSpan(),size)+1;
            Value(x,y,m%60,size,tone,1,2);Label(x-2*one,y,":",size,tone,1);Value(x-3*one,y,m/60,size,tone,1);
        }
        void Share(Readings r,int side,int x,int y)
        {
            float have=0,room=0;
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                string n=t.name;
                int at=n==null||n.Length<2||n[n.Length-2]!='_'?0:n[n.Length-1]=='L'?-1:n[n.Length-1]=='R'?1:0;
                if(at!=side)continue;
                have+=t.gone?0:t.level;room+=t.capacity;
            }
            float k=room>0?have/room:0;
            Meter(x,y+2,50,14,k,FuelTone(k));
        }

        const int EngineW=170;
        void Engine(Readings r,int side,int x)
        {
            const int W=EngineW,top=692,low=284;
            ref var e=ref r.engines[side];
            var tone=Health(e);
            string state=State(r,side,out var light);
            bool dead=e.gone;
            Frame(x,low,W,top-low,2,dead||e.fire?Fire:e.off&&!r.cold||e.damaged?Amber:Rim);
            Label(x+10,top-30,EngineNames[side],1,Text,-1);
            Fit(x+W-9,top-30,state,1,light,74,1);
            // Thrust. The white mark on the scale is full dry power.
            int cx=x+W/2,cy=580;
            Dial(cx,cy,56,e.total,1.1f,tone,dead);
            Radial(cx,cy,-135+270*Clamp(r.military,0,1),60,76,4,White);
            ValueFit(cx,cy-14,Round(e.dry+e.wet),3,dead?Dim:Green,84);
            Label(cx,cy-62,"KN",1,Text);
            void Line(int row,string label,int number,Color32 c,float bar,float red)
            {
                int y=458-row*56;
                Box(x+8,y+45,W-16,1,Rim);
                Label(x+10,y+18,label,0,Text,-1);
                if(dead)Label(x+W-10,y+14,"---",2,Fire,1);else ValueFit(x+W-10,y+14,number,2,c,W-26-Measure(label.AsSpan(),0),1);
                Meter(x+10,y+3,W-20,6,dead?0:bar,c);
                if(red<1)Box(x+10+Round((W-20)*red),y+1,2,10,Fire);
            }
            Line(0,"RPM %",Round(e.rpm*100),e.rpm>1.06f?Amber:Green,e.rpm/1.1f,.965f);
            Line(1,"EGT EST",Round(e.egt),e.egt>1060?Fire:Green,e.egt/1200f,.88f);
            Line(2,r.imperial?"LB/MIN":"KG/MIN",Round(e.flow*60*(r.imperial?2.2046f:1)),Green,e.flow/8f,1);
            Line(3,"FLAP %",Round(e.nozzle*100),Green,e.nozzle,1);
        }

        /// <summary>Rear body from above, nose up: ducts, both engines with live rotors and heat, the upper nozzle flaps and the troughs behind them.</summary>
        void Rear(Readings r)
        {
            const float k=32f,cx=264,top=688+7.95f*k;
            float X(float x)=>cx+x*k;
            float Y(float s)=>top-s*k;
            // Skin: hub, saw-tooth end, wing roots.
            for(int d=-1;d<=1;d+=2)
            {
                void L(float x,float s,float ex,float es,float w,Color32 c)=>Stroke(X(d*x),Y(s),X(d*ex),Y(es),w,c);
                ref var e=ref r.engines[d<0?0:1];
                var line=e.gone?Fire:Text;var tone=Health(e);
                L(2.42f,8.0f,2.45f,16.14f,1.6f,Edge);L(2.45f,16.14f,2.42f,19.86f,1.6f,Edge);L(2.42f,19.86f,2.05f,20.17f,1.6f,Edge);
                L(2.05f,20.17f,1.19f,19.45f,1.6f,Edge);L(1.19f,19.45f,0,20.45f,1.6f,Edge);
                // Duct from the inlet lip to the engine face.
                L(1.62f,8.99f,2.21f,9.49f,2.4f,line);
                L(1.62f,8.99f,1.36f,10.6f,1.8f,Dim);L(1.36f,10.6f,.92f,12.2f,1.8f,Dim);L(.92f,12.2f,.69f,13f,1.8f,Dim);
                L(2.21f,9.49f,2.14f,10.8f,1.8f,Dim);L(2.14f,10.8f,1.86f,12f,1.8f,Dim);L(1.86f,12f,1.69f,13f,1.8f,Dim);
                if(e.gone)
                {
                    L(.69f,13f,1.69f,16.6f,3,Fire);L(1.69f,13f,.69f,16.6f,3,Fire);
                    continue;
                }
                bool run=!e.off && e.rpm>.05f;
                for(int i=0;i<3 && run;i++)
                {
                    // Air on its way in: three marks along the duct, closer together at high speed.
                    float s=9.75f+i*.95f,x=s<10.6f?1.86f:s<11.2f?1.76f:1.52f;
                    Arrow(X(d*x),Y(s+.24f),180+(i>0?d*18:0),5,8,tone);
                }
                // Case and rotors.
                L(.65f,13f,.62f,14f,2.2f,line);L(.62f,14f,.70f,14.6f,2.2f,line);L(.70f,14.6f,.68f,16.7f,2.2f,line);
                L(1.73f,13f,1.76f,14f,2.2f,line);L(1.76f,14f,1.68f,14.6f,2.2f,line);L(1.68f,14.6f,1.70f,16.7f,2.2f,line);
                var blade=e.fire?Fire:e.off?Rim:tone;
                for(int i=0;i<3;i++)L(.72f,13.1f+i*.2f,1.66f,13.1f+i*.2f,3,blade);
                for(int i=0;i<4;i++)L(.80f+.02f*i,13.85f+i*.15f,1.58f-.02f*i,13.85f+i*.15f,2,blade);
                for(int i=0;i<2;i++)L(.84f,14.85f+i*.17f,1.54f,14.85f+i*.17f,2.4f,blade);
                L(1.19f,13f,1.19f,15.1f,1.6f,line);
                // Heat: the burner cans glow while the engine runs, the reheat fills the pipe and the trough.
                if(run)for(int i=0;i<4;i++)Disc(X(d*(.90f+.193f*i)),Y(14.55f),2.6f,e.fire?Fire:Lime);
                float hot=Clamp(e.wet/52f,0,1);
                if(e.wet>.5f)
                {
                    for(int i=0;i<4;i++)L(.86f+.22f*i,15.3f,.86f+.22f*i,15.4f+1.2f*hot,3,Lime);
                    float tail=17.9f+1.9f*hot;
                    Point(X(d*.86f),Y(17.6f));Point(X(d*1.19f),Y(tail));Point(X(d*1.52f),Y(17.6f));Fill(Mix(Lime,Ink,95));
                    L(.90f,17.7f,1.19f,tail,2,Lime);L(1.48f,17.7f,1.19f,tail,2,Lime);
                }
                // Upper nozzle flap: a V that moves aft as it closes. Trough rails to the tail edge.
                float open=Clamp(e.nozzle,0,1),at=17.62f-.34f*open;
                L(.75f,16.84f,.75f,at,2.4f,line);L(1.63f,16.84f,1.63f,at,2.4f,line);
                L(.75f,at,1.19f,at+.30f,3.2f,White);L(1.63f,at,1.19f,at+.30f,3.2f,White);L(.75f,16.84f,1.63f,16.84f,1.8f,line);
                L(.62f,17f,.62f,19.7f,1.8f,Dim);L(1.76f,17f,1.76f,19.7f,1.8f,Dim);
                for(int i=0;i<3;i++)L(.62f,18.3f+.4f*i,1.76f,18.3f+.4f*i,1.1f,Rim);
            }
            Stroke(X(-.5f),Y(12.42f),X(-.5f),Y(20f),1.4f,Rim);Stroke(X(.5f),Y(12.42f),X(.5f),Y(20f),1.4f,Rim);
        }
    }
}
