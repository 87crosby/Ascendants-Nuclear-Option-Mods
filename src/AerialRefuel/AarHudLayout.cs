using UnityEngine;

// Everything the cue panel and the boom camera overlay draw, as lines and text places. Pure: struct maths only, no native call and no game type,
// so that Tests/UiPreview draws exactly what the game draws. Units: HUD canvas units (1080 high), origin = middle of the panel, y up.
namespace AerialRefuel
{
    public enum Tone { Normal, Dim, Warn, Alert, Back }

    /// <summary>Sink for lines. AarHud fills a uGUI mesh with it, the preview writes a list.</summary>
    public abstract class LinePen
    {
        public abstract void Line(float x0,float y0,float x1,float y1,float width,Tone tone);
        public abstract void Quad(float x0,float y0,float x1,float y1,Tone tone);
        public abstract void Triangle(float x0,float y0,float x1,float y1,float x2,float y2,Tone tone);
        public void Rect(float x0,float y0,float x1,float y1,float w,Tone t) { Line(x0,y0,x1,y0,w,t); Line(x1,y0,x1,y1,w,t); Line(x1,y1,x0,y1,w,t); Line(x0,y1,x0,y0,w,t); }
    }

    /// <summary>One text place. Align -1 left, 0 centre, 1 right; x is the edge or the middle, y the middle of the line.</summary>
    public struct TextSpot { public float X,Y,Size; public int Align; public TextSpot(float x,float y,float size,int align) { X=x; Y=y; Size=size; Align=align; } }

    public enum Slot { Word,Name,Label1,Value1,Label2,Value2,Label3,Value3,Label4,Value4,Up,Down,Forward,Aft,Left,Right,FootLabel1,FootValue1,FootLabel2,FootValue2,Guide,Hint,Count }
    public enum PanelMode { Scales, Dial, Boom }

    /// <summary>What the panel shows now. One instance, reused.</summary>
    public sealed class PanelModel
    {
        public PanelMode Mode;
        /// <summary>Own place on each scale, -1..1; the box always ends at +-CuePanel.Box.</summary>
        public float Side,Height,Along;
        /// <summary>Way to go: -1, 0, 1.</summary>
        public int GoRight,GoUp,GoForward;
        public bool Contact,Flash;
        public float Dial;                          // degrees clockwise from straight ahead (Dial) or boom angle below the horizon (Boom)
        public float Steer=float.NaN;               // course to fly, degrees clockwise from straight ahead (Dial), NaN = none
        public int Climb;                           // tanker above (1), below (-1)
        public float Extension;                     // 0..1 of the telescope (Boom)
        public float Fuel=-1f;                      // 0..1, below 0 = no bar
        public readonly string[] Text=new string[(int)Slot.Count];
        public Tone WordTone,GuideTone;
        public void Wipe() { for(int i=0;i<Text.Length;i++) Text[i]=null; Side=Height=Along=0f; GoRight=GoUp=GoForward=0; Contact=Flash=false; Fuel=-1f; Climb=0; Steer=float.NaN; WordTone=GuideTone=Tone.Normal; }
    }

    public static class CuePanel
    {
        public const float Width=348f,Height=236f,Edge=1.5f,Thin=1.2f,Thick=2.6f;
        /// <summary>Place of the panel middle from the middle of the screen: right of the throttle arc, clear of the weapon list and the status picture.</summary>
        public const float PlaceX=672f,PlaceY=56f;
        /// <summary>Part of each half scale that is the capture box.</summary>
        public const float Box=.42f;
        /// <summary>Strips under the panel: the next thing to do, then the keys; in the boom picture the other way round.</summary>
        public const float GuideHeight=30f,HintHeight=24f,Below=GuideHeight+HintHeight;
        const float HX=Width*.5f,HY=Height*.5f,In=14f;
        const float RuleTop=72f,RuleFoot=-73f;
        const float ScaleX=134f,ScaleY=3f,ScaleHalf=45f;            // both vertical scales
        const float SideY=-44f,SideHalf=66f;                       // horizontal scale
        const float DialX=-107f,DialY=2f,DialR=46f;
        const float HingeX=-156f,HingeY=44f,BoomLen=66f,BoomTravel=30f;
        const float FuelX0=66f,FuelX1=110f,FootY=-95f;

        static readonly TextSpot[] scales=Spots(PanelMode.Scales),dial=Spots(PanelMode.Dial),boom=Spots(PanelMode.Boom);
        public static TextSpot Spot(PanelMode mode,Slot slot)=>(mode==PanelMode.Scales?scales:mode==PanelMode.Dial?dial:boom)[(int)slot];

        static TextSpot[] Spots(PanelMode mode)
        {
            var t=new TextSpot[(int)Slot.Count];
            bool s=mode==PanelMode.Scales;
            float left=s?-98f:-44f,right=s?98f:HX-In;
            t[(int)Slot.Word]=new TextSpot(-HX+In,93f,24f,-1);
            t[(int)Slot.Name]=new TextSpot(HX-In,93f,14f,1);
            for(int i=0;i<4;i++)
            {
                float y=(s?50f:52f)-i*(s?26f:33f);
                t[(int)Slot.Label1+2*i]=new TextSpot(left,y,14f,-1);
                t[(int)Slot.Value1+2*i]=new TextSpot(right,y,20f,1);
            }
            t[(int)Slot.Up]=new TextSpot(-ScaleX,ScaleY+ScaleHalf+13f,14f,0);
            t[(int)Slot.Down]=new TextSpot(-ScaleX,ScaleY-ScaleHalf-13f,14f,0);
            t[(int)Slot.Forward]=new TextSpot(ScaleX,ScaleY+ScaleHalf+13f,14f,0);
            t[(int)Slot.Aft]=new TextSpot(ScaleX,ScaleY-ScaleHalf-13f,14f,0);
            t[(int)Slot.Left]=new TextSpot(-SideHalf-14f,SideY,14f,0);
            t[(int)Slot.Right]=new TextSpot(SideHalf+14f,SideY,14f,0);
            t[(int)Slot.FootLabel1]=new TextSpot(-HX+In,FootY,14f,-1);
            t[(int)Slot.FootValue1]=new TextSpot(-HX+In+50f,FootY,20f,-1);
            t[(int)Slot.FootLabel2]=new TextSpot(26f,FootY,14f,-1);
            t[(int)Slot.FootValue2]=new TextSpot(HX-In,FootY,20f,1);
            t[(int)Slot.Guide]=new TextSpot(0f,-HY-(mode==PanelMode.Boom?HintHeight:0f)-GuideHeight*.5f,20f,0);
            t[(int)Slot.Hint]=new TextSpot(0f,-HY-(mode==PanelMode.Boom?0f:GuideHeight)-HintHeight*.5f,14f,0);
            return t;
        }

        /// <summary>Middle of the panel from the screen centre. The left edge stays where the throttle reading ends; on narrow screens the right edge wins.</summary>
        public static Vector2 Middle(float halfScreen,float scale,float moveX,float moveY)
            =>new Vector2(Mathf.Min(PlaceX-Width*.5f*(1f-scale)+moveX,halfScreen-Width*.5f*scale-8f),Mathf.Clamp(PlaceY+moveY,-532f+(Height*.5f+Below)*scale,532f-Height*.5f*scale));
        /// <summary>Error in metres to a place on a scale: linear inside the box, squeezed outside, never beyond the end.</summary>
        public static float Place(float error,float minus,float plus)
        {
            float half=error<0f?minus:plus,e=error<0f?-error:error;
            if(!(half>.01f)) half=.01f;
            float v=e<=half?Box*e/half:Box+(1f-Box)*(1f-half/e);
            return error<0f?-v:v;
        }
        /// <summary>Command to a light: dead band, else the sign.</summary>
        public static int Way(float command)=>command>.08f?1:command<-.08f?-1:0;

        public static Tone ToneOf(PanelModel m,Slot slot)
        {
            switch(slot)
            {
                case Slot.Word: return m.WordTone; case Slot.Guide: return m.GuideTone;
                case Slot.Up: return m.GoUp>0?Tone.Normal:Tone.Dim;
                case Slot.Down: return m.GoUp<0?Tone.Normal:Tone.Dim;
                case Slot.Forward: return m.GoForward>0?Tone.Normal:Tone.Dim;
                case Slot.Aft: return m.GoForward<0?Tone.Normal:Tone.Dim;
                case Slot.Right: return m.GoRight>0?Tone.Normal:Tone.Dim;
                case Slot.Left: return m.GoRight<0?Tone.Normal:Tone.Dim;
                case Slot.Name: case Slot.Hint: case Slot.Label1: case Slot.Label2: case Slot.Label3: case Slot.Label4: case Slot.FootLabel1: case Slot.FootLabel2: return Tone.Dim;
                case Slot.FootValue2: return m.Fuel>=0f&&m.Fuel<.1f?Tone.Alert:Tone.Normal;
                default: return Tone.Normal;
            }
        }

        public static void Draw(LinePen p,PanelModel m)
        {
            p.Quad(-HX,-HY,HX,HY,Tone.Back);
            bool under=m.Mode==PanelMode.Boom,guide=!string.IsNullOrEmpty(m.Text[(int)Slot.Guide]),hint=!string.IsNullOrEmpty(m.Text[(int)Slot.Hint]);       // under: the guide hangs below the keys
            if(guide||hint) p.Quad(-HX,-HY-(guide||!under?GuideHeight:0f)-(hint||under?HintHeight:0f),HX,-HY,Tone.Back);
            var edge=m.Flash?m.WordTone:Tone.Dim;
            p.Rect(-HX,-HY,HX,HY,m.Flash?Thick:Edge,edge);
            p.Line(-HX+In,RuleTop,HX-In,RuleTop,Thin,Tone.Dim);
            p.Line(-HX+In,RuleFoot,HX-In,RuleFoot,Thin,Tone.Dim);
            if(m.Mode==PanelMode.Scales)
            {
                Upright(p,-ScaleX,m.Height,m.GoUp,m.Contact,1f);
                Upright(p,ScaleX,m.Along,m.GoForward,m.Contact,-1f);
                Level(p,m.Side,m.GoRight,m.Contact);
            }
            else if(m.Mode==PanelMode.Dial) Rose(p,m);
            else BoomSketch(p,m);
            if(m.Fuel>=0f)
            {
                var tone=m.Fuel<.1f?Tone.Alert:Tone.Normal;
                p.Rect(FuelX0,FootY-5f,FuelX1,FootY+5f,Thin,Tone.Dim);
                float full=m.Fuel>1f?1f:m.Fuel;
                if(full>.02f) p.Quad(FuelX0+2f,FootY-3f,FuelX0+2f+(FuelX1-FuelX0-4f)*full,FootY+3f,tone);
            }
        }

        // Scale, box in the middle, pointer at the own place, open arrow at the end to fly to. side: the pointer stands on this side of the scale.
        static void Upright(LinePen p,float x,float v,int go,bool contact,float side)
        {
            float box=ScaleHalf*Box,y=ScaleY+v*ScaleHalf;
            p.Line(x,ScaleY-ScaleHalf,x,ScaleY-box,Thin,Tone.Dim); p.Line(x,ScaleY+box,x,ScaleY+ScaleHalf,Thin,Tone.Dim);
            p.Line(x-5f,ScaleY+ScaleHalf,x+5f,ScaleY+ScaleHalf,Thin,go>0?Tone.Normal:Tone.Dim); p.Line(x-5f,ScaleY-ScaleHalf,x+5f,ScaleY-ScaleHalf,Thin,go<0?Tone.Normal:Tone.Dim);
            p.Rect(x-7f,ScaleY-box,x+7f,ScaleY+box,contact?Thick:Edge,Tone.Normal);
            p.Line(x-3f,ScaleY,x+3f,ScaleY,Thin,Tone.Dim);
            var tone=v>Box||v<-Box?Tone.Warn:Tone.Normal;
            p.Triangle(x+side*2f,y,x+side*15f,y+6f,x+side*15f,y-6f,tone);
            if(go!=0) Chevron(p,x,ScaleY+go*(ScaleHalf-7f),0f,go);
        }
        static void Level(LinePen p,float v,int go,bool contact)
        {
            float box=SideHalf*Box,x=v*SideHalf;
            p.Line(-SideHalf,SideY,-box,SideY,Thin,Tone.Dim); p.Line(box,SideY,SideHalf,SideY,Thin,Tone.Dim);
            p.Line(-SideHalf,SideY-5f,-SideHalf,SideY+5f,Thin,go<0?Tone.Normal:Tone.Dim); p.Line(SideHalf,SideY-5f,SideHalf,SideY+5f,Thin,go>0?Tone.Normal:Tone.Dim);
            p.Rect(-box,SideY-7f,box,SideY+7f,contact?Thick:Edge,Tone.Normal);
            p.Line(0f,SideY-3f,0f,SideY+3f,Thin,Tone.Dim);
            var tone=v>Box||v<-Box?Tone.Warn:Tone.Normal;
            p.Triangle(x,SideY-2f,x-6f,SideY-15f,x+6f,SideY-15f,tone);
            if(go!=0) Chevron(p,go*(SideHalf-7f),SideY,go,0f);
        }
        static void Chevron(LinePen p,float x,float y,float dx,float dy)
        {
            // Tip 6 units along (dx,dy), arms 7 units wide.
            float tx=x+dx*6f,ty=y+dy*6f;
            p.Line(tx,ty,x-dx*3f-dy*7f,y-dy*3f+dx*7f,Thick,Tone.Normal);
            p.Line(tx,ty,x-dx*3f+dy*7f,y-dy*3f-dx*7f,Thick,Tone.Normal);
        }

        static void Rose(LinePen p,PanelModel m)
        {
            const int n=36;
            for(int i=0;i<n;i++) Spoke(p,i*10f,DialR,(i+1)*10f,DialR,Thin,Tone.Dim);
            for(int i=0;i<12;i++) Spoke(p,i*30f,DialR,i*30f,DialR-(i%3==0?9f:5f),Thin,Tone.Dim);
            Spoke(p,m.Dial,DialR-13f,m.Dial,0f,Edge,Tone.Normal);
            float a=m.Dial*Mathf.Deg2Rad,s=Mathf.Sin(a),c=Mathf.Cos(a);
            p.Triangle(DialX+s*(DialR-2f),DialY+c*(DialR-2f),DialX+s*(DialR-15f)+c*6f,DialY+c*(DialR-15f)-s*6f,DialX+s*(DialR-15f)-c*6f,DialY+c*(DialR-15f)+s*6f,Tone.Normal);
            // Course to fly: open wedge outside the ring. Turn until it is on top.
            if(!float.IsNaN(m.Steer)) { float b=m.Steer*Mathf.Deg2Rad,sb=Mathf.Sin(b),cb=Mathf.Cos(b); float X(float r,float w)=>DialX+sb*r+cb*w; float Y(float r,float w)=>DialY+cb*r-sb*w; p.Line(X(DialR+2f,0f),Y(DialR+2f,0f),X(DialR+13f,-8f),Y(DialR+13f,-8f),Thick,Tone.Normal); p.Line(X(DialR+2f,0f),Y(DialR+2f,0f),X(DialR+13f,8f),Y(DialR+13f,8f),Thick,Tone.Normal); }
            // Own aircraft in the middle: wings and body.
            p.Line(DialX-8f,DialY,DialX+8f,DialY,Edge,Tone.Normal); p.Line(DialX,DialY+6f,DialX,DialY-9f,Edge,Tone.Normal); p.Line(DialX-4f,DialY-8f,DialX+4f,DialY-8f,Edge,Tone.Normal);
            if(m.Climb!=0) Chevron(p,HX-In-108f,-14f,0f,m.Climb);
        }
        static void Spoke(LinePen p,float a0,float r0,float a1,float r1,float w,Tone t)
        {
            a0*=Mathf.Deg2Rad; a1*=Mathf.Deg2Rad;
            p.Line(DialX+Mathf.Sin(a0)*r0,DialY+Mathf.Cos(a0)*r0,DialX+Mathf.Sin(a1)*r1,DialY+Mathf.Cos(a1)*r1,w,t);
        }

        // Boom from the side: tail line, tube, telescope, the two elevation limits.
        static void BoomSketch(LinePen p,PanelModel m)
        {
            p.Line(HingeX-4f,HingeY+8f,HingeX+60f,HingeY+18f,Edge,Tone.Dim);
            Ray(p,20f,BoomLen-16f,BoomLen+BoomTravel,Thin,Tone.Dim); Ray(p,40f,BoomLen-16f,BoomLen+BoomTravel,Thin,Tone.Dim);
            for(int i=0;i<4;i++) Arc(p,20f+5f*i,25f+5f*i,BoomLen+BoomTravel);
            Ray(p,m.Dial,0f,BoomLen,Thick,Tone.Normal);
            float x=m.Extension<0f?0f:m.Extension>1f?1f:m.Extension;
            Ray(p,m.Dial,BoomLen,BoomLen+3f+(BoomTravel-3f)*x,Thin,Tone.Normal);
            p.Quad(HingeX-3f,HingeY-3f,HingeX+3f,HingeY+3f,Tone.Normal);
        }
        static void Arc(LinePen p,float d0,float d1,float r) { d0*=Mathf.Deg2Rad; d1*=Mathf.Deg2Rad; p.Line(HingeX+Mathf.Cos(d0)*r,HingeY-Mathf.Sin(d0)*r,HingeX+Mathf.Cos(d1)*r,HingeY-Mathf.Sin(d1)*r,Thin,Tone.Dim); }
        static void Ray(LinePen p,float down,float r0,float r1,float w,Tone t)
        {
            float a=down*Mathf.Deg2Rad,c=Mathf.Cos(a),s=Mathf.Sin(a);
            p.Line(HingeX+c*r0,HingeY-s*r0,HingeX+c*r1,HingeY-s*r1,w,t);
        }
    }

    /// <summary>What a receiver close to the boom has to do next.</summary>
    public enum Go { None, Hold, Good, Slow, DropBack, Back, Forward, Left, Right, Up, Down }

    /// <summary>The way in, drawn on the HUD over the tanker's tail: gates behind it, then a frame as large as the capture box and a cross for the own place in it.
    /// Everything hangs on the tanker's axes seen by the camera, with the pilot's eye in the place of the receptacle: cross in the frame = receptacle in the box.</summary>
    public sealed class GuideModel
    {
        public Vector3 Right,Up,Forward;            // axes of the tanker in the camera frame
        public Vector3 Error;                       // receptacle minus contact point, tanker frame
        public Vector2 Half;                        // half the canvas
        public float Fov,Side,Rise;                 // vertical, deg; half box in metres
        public bool Contact,HeldOff,Gates;
        public int Letters;                         // length of the order under the frame, for its plate; 0 = none
        public Go Order;
    }
    public static class PathGuide
    {
        public const float GatesFrom=320f,FrameFrom=70f,Ahead=20f,Lift=3.6f,LabelSize=20f;
        static readonly float[] gates={ 250f,190f,140f,100f,70f,45f };
        /// <summary>Height of the way in at this distance behind the contact point: the same way the AI flies.</summary>
        public static float Rail(float behind)=>behind<=0f?0f:behind<18f?-4f*behind/18f:behind<150f?-4f-21f*(behind-18f)/132f:-25f;
        static bool At(GuideModel m,float x,float y,float z,out Vector2 at)
        {
            // Own place = Error, so the camera sees a point of the tanker frame at that point minus Error.
            Vector3 c=m.Right*(x-m.Error.x)+m.Up*(y-m.Error.y)+m.Forward*(z-m.Error.z); at=Vector2.zero; if(!(c.z>1f)) return false;
            float k=m.Half.y/Mathf.Tan(Mathf.Clamp(m.Fov,1f,170f)*.5f*Mathf.Deg2Rad); at=new Vector2(c.x/c.z*k,c.y/c.z*k); return Mathf.Abs(at.x)<m.Half.x+400f&&Mathf.Abs(at.y)<m.Half.y+400f;
        }
        static void Corners(LinePen p,GuideModel m,float y,float z,float side,float rise,float part,float w,Tone t)
        {
            for(int i=0;i<4;i++)
            {
                float sx=(i&1)==0?-1f:1f,sy=i<2?-1f:1f;
                if(!At(m,sx*side,y+sy*rise,z,out var a)) continue;
                if(At(m,sx*side*(1f-part),y+sy*rise,z,out var b)) p.Line(a.x,a.y,b.x,b.y,w,t); if(At(m,sx*side,y+sy*rise*(1f-part),z,out var c)) p.Line(a.x,a.y,c.x,c.y,w,t);
            }
        }
        /// <summary>Lower middle of the frame on the screen, where the order stands. false = no frame.</summary>
        public static bool Label(GuideModel m,out Vector2 at) { at=Vector2.zero; if(!Framed(m)) return false; float y=Rail(-m.Error.z); if(!At(m,0f,y+Lift-m.Rise,m.Error.z+Ahead,out at)) return false; at.y-=20f; return true; }
        static bool Framed(GuideModel m)=>!m.HeldOff&&m.Error.z>-FrameFrom&&m.Error.z<8f&&Mathf.Abs(m.Error.x)<40f&&Mathf.Abs(m.Error.y)<40f;
        public static void Draw(LinePen p,GuideModel m)
        {
            float behind=-m.Error.z;
            if(m.Gates&&!m.Contact)
            {
                // The next three gates; the nearest one is bright.
                int shown=0; for(int i=0;i<gates.Length&&shown<3;i++) { float d=gates[i]; if(behind<d+25f) continue; Corners(p,m,Rail(d),-d,m.Side+.05f*d,m.Rise+.035f*d,.35f,shown==0?2.2f:1.4f,shown==0?Tone.Normal:Tone.Dim); shown++; }
            }
            if(!Framed(m)) return;
            // The frame rides 20 m in front of the pilot's eye and follows the way in up to the contact point. Frame and cross are lifted alike by 10 deg: there the
            // pilot sees the tanker's belly and its lights, and no cockpit coaming hides them.
            float y=Rail(behind)+Lift,z=m.Error.z+Ahead; bool inside=Mathf.Abs(m.Error.x)<=m.Side&&Mathf.Abs(m.Error.y+Lift-y)<=m.Rise; bool ready=m.Order==Go.Hold||m.Order==Go.Good;
            Corners(p,m,y,z,m.Side,m.Rise,ready?1f:.45f,ready?2.6f:1.8f,Tone.Normal);
            if(m.Letters>0&&Label(m,out var word)) { float w=m.Letters*LabelSize*.26f+8f; p.Quad(word.x-w,word.y-13f,word.x+w,word.y+13f,Tone.Back); }
            if(At(m,0f,y,z,out var mid)) p.Quad(mid.x-3f,mid.y-3f,mid.x+3f,mid.y+3f,Tone.Normal);
            if(At(m,m.Error.x,m.Error.y+Lift,z,out var own)) { var t=inside?Tone.Normal:Tone.Warn; p.Line(own.x-20f,own.y,own.x-7f,own.y,3f,t); p.Line(own.x+7f,own.y,own.x+20f,own.y,3f,t); p.Line(own.x,own.y-20f,own.x,own.y-7f,3f,t); p.Line(own.x,own.y+7f,own.x,own.y+20f,3f,t); }
        }

        /// <summary>One order for the pilot near the boom. e: receptacle minus contact point, v: its rate, tanker frame. metres: how far, 0 = no figure.</summary>
        public static Go Next(Vector3 e,Vector3 v,bool inBox,bool contact,bool heldOff,float up,float side,float fore,float aft,Go last,out float metres)
        {
            metres=0f; float behind=-e.z,speed=Mathf.Sqrt(v.x*v.x+v.y*v.y+v.z*v.z);
            if(heldOff) { metres=Mathf.Max(0f,20f-behind); return Go.DropBack; }
            // Tolerated closure: 1 m/s in the box, 1.6 at 20 m, 4 at 60 m, 20 at 300 m.
            float limit=behind<8f?1.1f:behind<30f?1.1f+.04f*(behind-8f):2f+.067f*(behind-30f); if(last==Go.Slow) limit*=.85f; if(contact) limit=.9f;
            if(v.z>limit) return Go.Slow;
            float part=last>=Go.Back?.55f:contact?.95f:.85f,dy=e.y-(contact?0f:Rail(behind));
            // In contact the box is the comfortable part of the envelope. Order: the direction that is nearest to its limit.
            float x=Mathf.Abs(e.x)/side,y=Mathf.Abs(dy)/up,room=behind>25f&&!contact?1f+.06f*(behind-25f):1f; x/=room; y/=room;
            if(e.z>fore*part) { metres=e.z; return Go.Back; }
            if(x>part&&x>=y) { metres=Mathf.Abs(e.x); return e.x>0f?Go.Left:Go.Right; }
            if(y>part) { metres=Mathf.Abs(dy); return dy>0f?Go.Down:Go.Up; }
            if(behind>aft*part) { metres=behind; return Go.Forward; }
            return contact?Go.Good:inBox&&speed>1.5f?Go.Slow:Go.Hold;
        }
    }

    /// <summary>Tanker marker, origin on the aircraft. The arrow points along +x and is turned by its transform.</summary>
    public static class MarkerShape
    {
        /// <summary>The arrow stands this far from the screen edge, so that the distance under it stays readable.</summary>
        public const float InsetX=74f,InsetY=52f;
        public static readonly TextSpot Label=new TextSpot(0f,-32f,17f,0);
        /// <summary>Marker place from the screen centre for a point in the camera frame; true = out of view, place on the edge and arrow angle in degrees (0 = right).
        /// Own geometry: HUDFunctions.PinToScreenEdge projects points behind the camera mirrored, and a called tanker comes from behind.</summary>
        public static bool Pin(Vector3 local,float fov,Vector2 half,float scale,out Vector2 place,out float angle)
        {
            float k=half.y/Mathf.Tan(Mathf.Clamp(fov,1f,170f)*.5f*Mathf.Deg2Rad); angle=0f; place=Vector2.zero;
            if(local.z>.1f) { place=new Vector2(local.x/local.z*k,local.y/local.z*k); if(Mathf.Abs(place.x)<=half.x-20f&&Mathf.Abs(place.y)<=half.y-20f) return false; }
            float x=local.x,y=local.y,l=Mathf.Sqrt(x*x+y*y); if(!(l>1e-4f)) { x=0f; y=-1f; } else { x/=l; y/=l; }
            float w=Mathf.Max(half.x-InsetX*scale,10f),h=Mathf.Max(half.y-InsetY*scale,10f),t=Mathf.Min(w/Mathf.Max(Mathf.Abs(x),1e-4f),h/Mathf.Max(Mathf.Abs(y),1e-4f));
            place=new Vector2(x*t,y*t); angle=Mathf.Atan2(y,x)*Mathf.Rad2Deg; return true;
        }
        public static void Draw(LinePen p,bool edge)
        {
            if(edge) { p.Triangle(22f,0f,4f,9f,4f,-9f,Tone.Normal); p.Line(-10f,0f,4f,0f,2f,Tone.Normal); return; }
            const float r=17f,c=6f;
            for(int i=0;i<4;i++) { float x=(i&1)==0?-r:r,y=i<2?-r:r,dx=x<0f?c:-c,dy=y<0f?c:-c; p.Line(x,y,x+dx,y,1.5f,Tone.Normal); p.Line(x,y,x,y+dy,1.5f,Tone.Normal); }
        }
    }

    /// <summary>Overlay of the boom camera. Points come projected, in canvas units from the middle of the screen.</summary>
    public sealed class OperatorModel
    {
        public const int Steps=6;                                   // points per side of a frame
        public readonly Vector2[] Hard=new Vector2[Steps*4],Capture=new Vector2[Steps*4];
        /// <summary>Half the canvas width: 960 at 16:9.</summary>
        public float Half=960f;
        public bool FrameSeen;
        public Vector2 Nominal,Target; public bool NominalSeen,TargetSeen,Contact,Flash;
        public float Extension;                                     // metres
        public float MinExtension,MaxExtension,CaptureMin,CaptureMax,Travel;
        public readonly string[] Text=new string[(int)OperatorSlot.Count];
        public Tone WordTone;
    }
    public enum OperatorSlot { Title,Word,Name,Elevation,Azimuth,Range,Closure,Fuel,Extension,ExtensionLabel,Hint,Count }

    public static class OperatorView
    {
        const float ScaleY=0f,ScaleHalf=210f;
        static float LeftX(float half)=>Mathf.Max(-half+40f,-880f);
        static float ScaleX(float half)=>Mathf.Min(half-80f,840f);
        /// <summary>Direction of rim point i of a limit box, tanker root frame, once around.</summary>
        public static Vector3 Rim(in BoomBox b,int i)
        {
            const int n=OperatorModel.Steps; float t=(i%n)/(float)n,el,az;
            switch(i/n)
            {
                case 0: el=b.MinElevation; az=-b.MaxAzimuth+2f*b.MaxAzimuth*t; break;
                case 1: el=b.MinElevation+(b.MaxElevation-b.MinElevation)*t; az=b.MaxAzimuth; break;
                case 2: el=b.MaxElevation; az=b.MaxAzimuth-2f*b.MaxAzimuth*t; break;
                default: el=b.MaxElevation-(b.MaxElevation-b.MinElevation)*t; az=-b.MaxAzimuth; break;
            }
            return BoomMath.Direction(el,az);
        }
        /// <summary>Text places for a screen of this half width, by OperatorSlot.</summary>
        public static TextSpot[] Spots(float half)
        {
            float left=LeftX(half),scale=ScaleX(half);
            var t=new TextSpot[(int)OperatorSlot.Count];
            t[(int)OperatorSlot.Title]=new TextSpot(left,232f,16f,-1);
            t[(int)OperatorSlot.Word]=new TextSpot(left,200f,28f,-1);
            t[(int)OperatorSlot.Name]=new TextSpot(left,168f,18f,-1);
            t[(int)OperatorSlot.Elevation]=new TextSpot(left,120f,20f,-1);
            t[(int)OperatorSlot.Azimuth]=new TextSpot(left,94f,20f,-1);
            t[(int)OperatorSlot.Range]=new TextSpot(left,52f,20f,-1);
            t[(int)OperatorSlot.Closure]=new TextSpot(left,26f,20f,-1);
            t[(int)OperatorSlot.Fuel]=new TextSpot(left,-16f,20f,-1);
            t[(int)OperatorSlot.ExtensionLabel]=new TextSpot(scale,ScaleY+ScaleHalf+22f,16f,0);
            t[(int)OperatorSlot.Extension]=new TextSpot(scale,ScaleY-ScaleHalf-24f,20f,0);
            t[(int)OperatorSlot.Hint]=new TextSpot(0f,-470f,16f,0);
            return t;
        }
        public static Tone ToneOf(OperatorModel m,OperatorSlot s)=>s==OperatorSlot.Word?m.WordTone:s==OperatorSlot.Title||s==OperatorSlot.Hint||s==OperatorSlot.ExtensionLabel?Tone.Dim:Tone.Normal;

        public static void Draw(LinePen p,OperatorModel m)
        {
            float left=LeftX(m.Half),scale=ScaleX(m.Half);
            // Plates under the texts and the scale: the picture behind can be white cloud.
            p.Quad(left-16f,-38f,left+240f,252f,Tone.Back);
            p.Quad(scale-52f,ScaleY-ScaleHalf-42f,scale+52f,ScaleY+ScaleHalf+38f,Tone.Back);
            if(m.FrameSeen) { Ring(p,m.Hard,1.5f,Tone.Dim); Ring(p,m.Capture,m.Contact?2.6f:1.8f,m.Flash?m.WordTone:Tone.Normal); }
            if(m.NominalSeen) { var c=m.Nominal; p.Line(c.x-12f,c.y,c.x-4f,c.y,1.5f,Tone.Normal); p.Line(c.x+4f,c.y,c.x+12f,c.y,1.5f,Tone.Normal); p.Line(c.x,c.y-12f,c.x,c.y-4f,1.5f,Tone.Normal); p.Line(c.x,c.y+4f,c.x,c.y+12f,1.5f,Tone.Normal); }
            if(m.TargetSeen) { var c=m.Target; var t=m.Contact?Tone.Normal:Tone.Warn; p.Line(c.x-13f,c.y,c.x,c.y+13f,1.8f,t); p.Line(c.x,c.y+13f,c.x+13f,c.y,1.8f,t); p.Line(c.x+13f,c.y,c.x,c.y-13f,1.8f,t); p.Line(c.x,c.y-13f,c.x-13f,c.y,1.8f,t); }
            // Telescope: top = in, bottom = out.
            float travel=m.Travel>.1f?m.Travel:.1f;
            float At(float metres) { float v=metres/travel; v=v<0f?0f:v>1f?1f:v; return ScaleY+ScaleHalf-2f*ScaleHalf*v; }
            p.Line(scale,At(0f),scale,At(travel),1.5f,Tone.Dim);
            for(int i=0;i<=6;i++) { float y=At(i); p.Line(scale-6f,y,scale+6f,y,1.2f,Tone.Dim); }
            p.Line(scale-16f,At(m.MinExtension),scale+16f,At(m.MinExtension),2f,Tone.Warn); p.Line(scale-16f,At(m.MaxExtension),scale+16f,At(m.MaxExtension),2f,Tone.Warn);
            p.Rect(scale-10f,At(m.CaptureMax),scale+10f,At(m.CaptureMin),1.8f,Tone.Normal);
            float e=At(m.Extension); p.Triangle(scale+4f,e,scale+24f,e+8f,scale+24f,e-8f,Tone.Normal);
        }
        static void Ring(LinePen p,Vector2[] pts,float w,Tone t) { for(int i=0;i<pts.Length;i++) { var a=pts[i]; var b=pts[(i+1)%pts.Length]; p.Line(a.x,a.y,b.x,b.y,w,t); } }
    }

    /// <summary>State words, one place for panel, overlay and tests.</summary>
    public static class AarWords
    {
        /// <summary>Receiver side.</summary>
        public static string Receiver(ReceiverPhase phase,bool contact,EndReason ended,bool flash,int place,bool boomOut,out Tone tone,bool heldOff=false)
        {
            tone=Tone.Normal;
            if(ended==EndReason.Breakaway||heldOff&&ended==EndReason.None&&!contact) { tone=Tone.Alert; return "BREAKAWAY"; }
            if(ended!=EndReason.None) { tone=ended==EndReason.PilotBreak||ended==EndReason.Full?Tone.Normal:Tone.Warn; return "DISCONNECT"; }
            if(contact) { if(flash) tone=Tone.Warn; return "CONTACT"; }
            if(place>0) return place==1?"WAIT, NEXT":"WAIT";
            switch(phase)
            {
                case ReceiverPhase.Called: return "TANKER CALLED";
                case ReceiverPhase.Join: return "JOIN TANKER";
                case ReceiverPhase.Wait: return "WAIT";
                case ReceiverPhase.PreContact: return boomOut?"READY":"STAND BY";
                case ReceiverPhase.Close: case ReceiverPhase.Contact: if(!boomOut) return "STAND BY"; if(flash) tone=Tone.Warn; return "CLEARED CONTACT";
                case ReceiverPhase.Leave: return "DISCONNECT";
                default: return "TANKER";
            }
        }
        /// <summary>Order near the boom, ASCII, at most 11 letters without the figure.</summary>
        public static string Of(Go order)
        {
            switch(order)
            {
                case Go.Hold: return "HOLD STEADY"; case Go.Good: return "GOOD, HOLD IT"; case Go.Slow: return "SLOW DOWN"; case Go.DropBack: return "DROP BACK"; case Go.Back: return "BACK";
                case Go.Forward: return "FORWARD"; case Go.Left: return "LEFT"; case Go.Right: return "RIGHT"; case Go.Up: return "UP"; case Go.Down: return "DOWN"; default: return "";
            }
        }
        /// <summary>Order on the way to the tanker. figure: course, height, speed or time, already with its unit.</summary>
        public static string Of(JoinOrder order,string figure)
        {
            switch(order)
            {
                case JoinOrder.Left: return "TURN LEFT TO "+figure; case JoinOrder.Right: return "TURN RIGHT TO "+figure; case JoinOrder.Climb: return "CLIMB "+figure; case JoinOrder.Descend: return "DESCEND "+figure;
                case JoinOrder.Slower: return "SLOW TO "+figure; case JoinOrder.Faster: return "SPEED UP TO "+figure; case JoinOrder.Course: return string.IsNullOrEmpty(figure)?"ON COURSE":"ON COURSE, "+figure+" TO GO"; default: return "";
            }
        }
        public const string WaitThere="WAIT RIGHT OF THE TANKER",HoldYours="HOLD SPEED AND HEIGHT";
        /// <summary>After a disconnect that one press can mend, for the guide line. null = nothing.</summary>
        public static string AskAgain(EndReason why)=>why==EndReason.Breakaway?"DROP BACK, THEN ASK AGAIN":why==EndReason.Limit?"ASK AGAIN FOR MORE FUEL":null;
        public static string Of(TurnNotice turn)=>turn==TurnNotice.Left?"TANKER TURNS LEFT":turn==TurnNotice.Right?"TANKER TURNS RIGHT":turn==TurnNotice.LevelOut?"TANKER LEVELS OUT":null;
        /// <summary>Tanker's pilot: why nobody comes. block: Director.ServiceBlock; the limits come with their units.</summary>
        public static string NobodyComes(string block,string height,string slow,string fast)
            =>block==CallRules.Climb?"NO RECEIVER COMES BELOW "+height:block==CallRules.SlowDown?"NO RECEIVER COMES ABOVE "+fast:block==CallRules.SpeedUp?"NO RECEIVER COMES BELOW "+slow:"TOO LOW, NO RECEIVER COMES";
        public static Tone ToneOf(Go order)=>order==Go.DropBack?Tone.Alert:order==Go.Slow||order==Go.Back?Tone.Warn:Tone.Normal;
        /// <summary>Orders with a distance behind them.</summary>
        public static bool Measured(Go order)=>order>=Go.DropBack;
        /// <summary>Tanker side. ended = last session, only while it is fresh.</summary>
        public static string Boom(BoomState state,EndReason ended,out Tone tone)
        {
            tone=Tone.Normal;
            if(state==BoomState.Broken) { tone=Tone.Alert; return "BOOM LOST"; }
            if(ended==EndReason.Breakaway) { tone=Tone.Alert; return "BREAKAWAY"; }
            switch(state)
            {
                case BoomState.Lowering: return "BOOM LOWERING";
                case BoomState.Trail: return "BOOM READY";
                case BoomState.Track: return "BOOM TRACKING";
                case BoomState.Contact: return "CONTACT";
                case BoomState.Release: return "DISCONNECT";
                case BoomState.Raising: return "BOOM RAISING";
                default: return "BOOM STOWED";
            }
        }
        /// <summary>Why it ended, short enough for the name place. null = nothing to add.</summary>
        public static string Why(EndReason why)
        {
            switch(why)
            {
                case EndReason.Full: return "TANKS FULL";
                case EndReason.Reserve: return "TANKER EMPTY";
                case EndReason.Limit: return "BOOM LIMIT";
                case EndReason.Breakaway: return "TOO FAST";
                case EndReason.TankerLost: return "TANKER LOST";
                case EndReason.ReceiverLost: return "RECEIVER LOST";
                case EndReason.BoomLost: return "BOOM LOST";
                case EndReason.Leak: return "FUEL LEAK";
                case EndReason.Track: return "TANKER LEAVING";
                case EndReason.TankerBreak: return "BY TANKER";
                case EndReason.Ineligible: return "NOT POSSIBLE";
                default: return null;
            }
        }
    }
}
