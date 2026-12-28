using System;
using UnityEngine;

namespace YF23
{
    // The touch panels and the standby instrument. A raised key (clipped corners, two lines) can be pressed and does exactly one native
    // action of the player's own aircraft or of these displays. A plain thin frame only tells a state.
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Glass key. state: 0 off, 1 on, 2 in transit or caution, -1 not available.</summary>
        void Key(int x,int y,int w,int h,string top,string bottom,int state,Touch touch)
        {
            bool hot=touch!=Touch.None && touch==hover;
            var tint=state==1?White:state==2?Amber:state<0?Rim:Text;
            Plate(x,y,w,h,hot?White:Ink,hot?White:state==0?Edge:tint);
            if(!hot && state>=0)Box(x+8,y+5,w-16,2,state==1?White:state==2?Amber:Rim);
            if(bottom==null)Fit(x+w/2,y+(h-caps[2])/2,top,2,hot?Ink:state==0?Green:tint,w-10,0);
            else
            {
                Fit(x+w/2,y+h-32,top,1,hot?Ink:state<0?Rim:Text,w-12,0);
                Fit(x+w/2,y+15,bottom,3,hot?Ink:state==0?Green:tint,w-12,0);
            }
            if(state>=0)Touchable(x,y,w,h,touch);
        }
        bool Hot(Touch t)=>hover==t;
        /// <summary>State without a key: thin frame, name above, word below.</summary>
        void Tell(int x,int y,int w,int h,string name,string word,Color32 tone)
        {
            Frame(x,y,w,h,2,tone.r==White.r&&tone.b==White.b?White:tone.r==Amber.r||tone.r==Fire.r?tone:Rim);
            Fit(x+w/2,y+h-32,name,1,Text,w-12,0);
            Fit(x+w/2,y+15,word,3,tone,w-12,0);
        }

        static readonly string[] ModeNames={"NAV","A/A","A/G","GUN"};
        /// <summary>Up-front panel: warnings and clock, weapon, countermeasure and radio, the four master modes.</summary>
        internal void UpFront(Readings r)
        {
            Clear(Ink);
            if(r.alert!=null){Box(4,334,328,46,r.alertLevel>1?Fire:Amber);Fit(168,342,r.alert,3,Ink,316,0);}
            else{Frame(4,334,328,46,2,Rim);Label(168,346,"NO CAUTIONS",1,Dim);}
            Label(490,338,r.clock,4,Green,1);
            bool l=(r.cautions&Readings.FireLeft)!=0,rr=(r.cautions&Readings.FireRight)!=0;
            Lamp(4,l&&rr?"FIRE L+R":l?"FIRE L":rr?"FIRE R":"FIRE",l||rr,Fire);Lamp(127,"LOW ALT",(r.cautions&Readings.LowAltitude)!=0,Amber);
            Lamp(250,"G LIM",(r.cautions&Readings.LoadLimit)!=0,Amber);Lamp(373,"FUEL",(r.cautions&Readings.LowFuel)!=0,r.fuel<.10f?Fire:Amber);

            // Weapon with a key on each side.
            string name="NO WEAPON";int left=0;var use=Readings.Use.Other;bool any=false;
            int air=0,ground=0,gun=0;
            for(int i=0;i<r.stationCount;i++)
            {
                ref var s=ref r.stations[i];
                if(s.active){name=s.name;left=s.left;use=s.use;any=true;}
                if(s.use==Readings.Use.Air)air+=s.left;else if(s.use==Readings.Use.Ground)ground+=s.left;else if(s.use==Readings.Use.Gun)gun+=s.left;
            }
            const int wy=206,wh=84;
            Key(4,wy,60,wh,"<",null,r.stationCount>1?0:-1,Touch.WeaponPrev);Key(432,wy,60,wh,">",null,r.stationCount>1?0:-1,Touch.WeaponNext);
            Frame(70,wy,356,wh,2,r.arm==2?White:Rim);
            Label(80,wy+53,"WPN",1,Text,-1);Label(142,wy+53,r.arm==2?"ARMED":r.arm==1?"SAFE":"",1,r.arm==2?White:Dim,-1);
            if(any)ValueFit(416,wy+38,left,4,left>0?Green:Dim,130,1);
            Fit(80,wy+12,name,2,left>0?Green:Dim,any?250:330);

            const int cy=112,ch=88;
            bool hc=Hot(Touch.Counter);
            Key(4,cy,300,ch,"",null,0,Touch.Counter);
            Label(16,cy+56,"CM",1,hc?Ink:Text,-1);Fit(16,cy+17,r.counter,2,hc?Ink:Green,196);
            ValueFit(292,cy+17,r.counterLeft,4,hc?Ink:r.counterLeft>0?Green:Fire,84,1);
            Key(310,cy,182,ch,"RADIO",r.comm?"OPEN":"STBY",r.comm?1:0,Touch.Comm);

            for(int i=0;i<4;i++)
            {
                int x=4+i*123,w=119,y=4,h=102;
                var touch=i==0?Touch.ModeNav:i==1?Touch.ModeAir:i==2?Touch.ModeGround:Touch.ModeGun;
                int rounds=i==1?air:i==2?ground:gun;
                bool on=r.mode==i,none=i>0&&rounds==0,hot=Hot(touch);
                Key(x,y,w,h,"",null,on?1:0,touch);
                Label(x+w/2,y+52,ModeNames[i],3,hot?Ink:on?White:none?Dim:Green);
                if(i==0)Label(x+w/2,y+18,r.home?"HOME":"---",1,hot?Ink:on?White:Text);
                else ValueFit(x+w/2,y+18,rounds,1,hot?Ink:none?Dim:on?White:Text,w-12);
            }
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            const int w=119,y=296,h=32;
            if(on)Box(x,y,w,h,c);else Frame(x,y,w,h,2,Rim);
            Fit(x+w/2,y+(on&&text.Length>7?7:5),text,1,on?Ink:Dim,w-6,0);
        }

        /// <summary>Touch panel on the right: gear, arm, radar, lights, flaps, brake, bays, limiter, engines, brightness.</summary>
        internal void Keys(Readings r)
        {
            Clear(Ink);
            const int W=217,H=87;
            int X(int c)=>4+c*223;
            int Y(int row)=>469-row*93;
            Key(X(0),Y(0),W,H,"GEAR",r.gear,r.gear=="DOWN"?1:r.gear=="UP"?0:2,Touch.Gear);
            for(int i=0;i<3;i++)
            {
                int x=X(0)+(i==1?26:i==0?16:36),y=Y(0)+(i==1?34:20);
                var c=Hot(Touch.Gear)?Ink:r.gear=="DOWN"?Green:r.gear=="UP"?Rim:Amber;
                if(r.gear=="DOWN")Disc(x,y,6,c);else Arc(x,y,5,0,360,2,c);
            }
            if(r.legDoors)Label(X(0)+W-9,Y(0)+18,"DOOR",0,Hot(Touch.Gear)?Ink:White,1);       // a gear door stands open
            Tell(X(1),Y(0),W,H,"MASTER ARM",r.arm==2?"ARMED":r.arm==1?"SAFE":"NO WPN",r.arm==2?White:r.arm==1?Green:Dim);

            Key(X(0),Y(1),W,H,"RADAR",r.radarFitted?r.radar?r.jammed?"JAMMED":"ON":"OFF":"LOST",r.radarFitted?r.radar?r.jammed?2:1:0:-1,Touch.Radar);
            Key(X(1),Y(1),W,H,"NAV LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);

            Schedule(X(0),Y(2),W,H,"FLAPS",r.wingLost?-1:r.flaps);
            if(r.brake>.02f){Tell(X(1),Y(2),W,H,"BRAKE","OUT",White);Meter(X(1)+12,Y(2)+7,W-24,5,r.brake,White);}else Tell(X(1),Y(2),W,H,"BRAKE","IN",Green);

            Tell(X(0),Y(3),W,H,"FRONT BAY",Door(r.doors[0],out var front),front);
            {
                int x=X(1),y=Y(3);string left=Door(r.doors[1],out var a),right=Door(r.doors[2],out var b);
                Frame(x,y,W,H,2,a.r==Fire.r||b.r==Fire.r?Fire:a.r==White.r||b.r==White.r?White:Rim);
                Label(x+W/2,y+H-32,"MAIN BAY",1,Text);
                Label(x+W/4,y+16,left,2,a);Label(x+W*3/4,y+16,right,2,b);Box(x+W/2-1,y+12,2,34,Rim);
            }

            Key(X(0),Y(4),W,H,"LIMITER",r.assist?"ON":"OFF",r.assist?1:2,Touch.Assist);
            bool armed=r.ignitionArmed>0;
            Key(X(1),Y(4),W,H,armed?r.ignition?"STOP BOTH":"START BOTH":"ENGINES",armed?"CONFIRM":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
            if(armed)Meter(X(1)+12,Y(4)+8,W-24,5,r.ignitionArmed/3,Amber);

            Key(X(0),Y(5),66,H,"-",null,r.dimmer>0?0:-1,Touch.Dimmer);Key(X(0)+W-66,Y(5),66,H,"+",null,r.dimmer<4?0:-1,Touch.Brighter);
            Label(X(0)+W/2,Y(5)+H-32,"BRT",1,Text);
            for(int i=0;i<5;i++)Box(X(0)+72+i*15,Y(5)+12,11,8+i*7,i<=r.dimmer?White:Well);
            Key(X(1),Y(5),W,H,"PAGES","RESET",0,Touch.Reset);
        }
        /// <summary>Surface that the flight control system moves by itself with the speed. No key: the game has none.</summary>
        void Schedule(int x,int y,int w,int h,string name,float v)
        {
            Frame(x,y,w,h,2,v<0?Fire:Rim);
            Fit(x+w/2,y+h-32,name,1,Text,w-12,0);
            if(v<0){Label(x+w/2,y+15,"LOST",3,Fire);return;}
            Label(x+12,y+18,"AUTO",1,Green,-1);
            Label(x+w-10,y+18,"%",1,Text,1);ValueFit(x+w-14-Measure("%".AsSpan(),1),y+16,Round(v*100),2,Green,70,1);
            Meter(x+12,y+7,w-24,5,v,Green);
        }

        /// <summary>Standby flight display: attitude, speed, height, heading, on its own.</summary>
        internal void Standby(Readings r)
        {
            Clear(Ink);
            const int c=176,y0=174;const float k=5f;
            Horizon(r,c,y0,k,80,104,0);
            for(int j=-9;j<=9;j++)
            {
                if(j==0)continue;
                float rise=(j*10-r.pitch)*k;
                if(!(MathF.Abs(rise)<82))continue;
                float x=c+r.sine*rise,y=y0+r.cosine*rise;
                Stroke(x-26*r.cosine,y+26*r.sine,x+26*r.cosine,y-26*r.sine,2.6f,White);
            }
            Frame(c-82,y0-106,164,212,2,Edge);
            float bank=MathF.Atan2(-r.sine,r.cosine)/Rad;
            if(MathF.Abs(bank)<50)Arrow(c+98*MathF.Sin(-bank*Rad),y0+98*MathF.Cos(-bank*Rad),-bank,10,15,White);
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?10:6;var tone=pass==0?Ink:White;
                Stroke(c-62,y0,c-26,y0,w,tone);Stroke(c+26,y0,c+62,y0,w,tone);Stroke(c-26,y0,c-26,y0-11,w,tone);Stroke(c+26,y0,c+26,y0-11,w,tone);
                Box(c-(pass==0?5:3),y0-(pass==0?5:3),pass==0?11:7,pass==0?11:7,tone);
            }
            Frame(2,y0-25,90,50,2,Green);ValueFit(87,y0-15,Math.Max(0,Round(Speed(r,r.speed))),3,Green,82,1);Label(47,y0-56,r.imperial?"KT":"KM/H",1,Text);
            Frame(260,y0-25,90,50,2,Green);ValueFit(345,y0-15,Round(Height_(r,r.msl)),3,Green,82,1);Label(305,y0-56,HeightUnit(r),1,Text);
            Plate(c-52,294,104,48,Ink,White);Value(c,303,Round(r.heading)%360,3,Green,0,3,0,false,true);
            Label(8,306,"M",1,Text,-1);ValueFit(116,304,Round(r.mach*100),2,r.mach>r.machLimit+.02f?Fire:Green,84,1,3,2);
            Label(238,306,"G",1,Text,-1);ValueFit(344,304,Round(r.g*10),2,r.g>r.loadLimit?Fire:Green,84,1,2,1);
            Label(8,20,"V/S",1,Text,-1);ValueFit(166,18,r.imperial?Round(r.climb*19.685f)*10:Round(r.climb),2,Green,100,1,1,0,true);
            Label(186,20,"RALT",1,Text,-1);if(r.agl>3000)Label(344,18,"---",2,Dim,1);else ValueFit(344,18,Round(Height_(r,r.agl)),2,Green,90,1);
        }
    }
}
