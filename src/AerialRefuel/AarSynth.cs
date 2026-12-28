using System;

// Pure: no engine type, so that Tests/UiPreview can write the clips to WAV files.
namespace AerialRefuel
{
    /// <summary>Wave tables, made once when first needed. Pure.</summary>
    public static class Synth
    {
        public const int Rate=32000;
        const float Tau=6.2831853f;
        static readonly float[] latch={ .115f,.150f };
        static float[] Room(float seconds)=>new float[(int)(seconds*Rate)];
        static uint Next(ref uint s) { s^=s<<13; s^=s>>17; s^=s<<5; return s; }
        static float Noise(ref uint s)=>Next(ref s)/2147483648f-1f;
        static float[] Level(float[] d,float peak) { float m=1e-6f; foreach(float v in d) m=Math.Max(m,Math.Abs(v)); for(int i=0;i<d.Length;i++) d[i]*=peak/m; return d; }

        /// <summary>Nozzle seats in the receptacle: dull thud through the airframe, then the latches.</summary>
        public static float[] Contact()
        {
            var d=Room(.62f); uint s=0x2545F491; float low=0f;
            for(int i=0;i<d.Length;i++)
            {
                float t=(float)i/Rate,n=Noise(ref s); low+=(n-low)*.09f;
                float v=(float)(Math.Sin(Tau*(62f*t)+4.2*(1-Math.Exp(-t*22)))*Math.Exp(-t*13)+Math.Sin(Tau*138f*t+.6f)*Math.Exp(-t*20)*.45+Math.Sin(Tau*311f*t)*Math.Exp(-t*34)*.16)+low*(float)Math.Exp(-t*30)*2.2f;
                foreach(float at in latch) { float u=t-at; if(u>0f) v+=(float)((Math.Sin(Tau*690f*u)*.20+Math.Sin(Tau*1130f*u)*.10)*Math.Exp(-u*75)+n*.10*Math.Exp(-u*160)); }
                d[i]=v*Math.Min(1f,t*900f)*Math.Min(1f,(d.Length-1-i)/800f);
            }
            return Level(d,.85f);
        }
        /// <summary>Latches open, nozzle leaves.</summary>
        public static float[] Release()
        {
            var d=Room(.38f); uint s=0x1B873593; float low=0f;
            for(int i=0;i<d.Length;i++)
            {
                float t=(float)i/Rate,n=Noise(ref s); low+=(n-low)*.16f; float u=t-.05f;
                float v=(float)((Math.Sin(Tau*640f*t)*.22+Math.Sin(Tau*1040f*t)*.12)*Math.Exp(-t*70))+n*.08f*(float)Math.Exp(-t*140);
                if(u>0f) v+=(float)(Math.Sin(Tau*84f*u)*Math.Exp(-u*19)*.75)+low*(float)Math.Exp(-u*26)*1.6f;
                d[i]=v*Math.Min(1f,t*1500f)*Math.Min(1f,(d.Length-1-i)/800f);
            }
            return Level(d,.7f);
        }
        /// <summary>Two falling notes.</summary>
        public static float[] Disconnect() { var d=Room(.40f); Note(d,0f,.15f,880f); Note(d,.18f,.20f,660f); return Level(d,.5f); }
        /// <summary>Four quick pairs, cannot be taken for the disconnect.</summary>
        public static float[] Breakaway() { var d=Room(1.28f); for(int i=0;i<4;i++) { Note(d,i*.32f,.13f,1180f); Note(d,i*.32f+.15f,.13f,930f); } return Level(d,.6f); }
        static void Note(float[] d,float at,float length,float hertz)
        {
            int a=(int)(at*Rate),n=(int)(length*Rate);
            for(int i=0;i<n&&a+i<d.Length;i++) { float t=(float)i/Rate,e=Math.Min(1f,Math.Min(i/160f,(n-i)/400f)); d[a+i]+=(float)(Math.Sin(Tau*hertz*t)+.22*Math.Sin(Tau*hertz*2*t)+.10*Math.Sin(Tau*hertz*3*t))*e; }
        }
        /// <summary>Fuel in the pipe: band noise with a slow swell, two seconds, joined to itself without a step.</summary>
        public static float[] Hiss()
        {
            int n=2*Rate,over=Rate/4; var raw=new float[n+over]; uint s=0x9E3779B9; float a=0f,b=0f;
            for(int i=0;i<raw.Length;i++) { float w=Noise(ref s); a+=(w-a)*.32f; b+=(a-b)*.035f; raw[i]=(a-b)*(1f+.12f*(float)Math.Sin(Tau*3f*i/n)); }
            var d=new float[n]; for(int i=0;i<n;i++) { if(i<over) { float k=(float)i/over; d[i]=raw[i]*(float)Math.Sqrt(k)+raw[n+i]*(float)Math.Sqrt(1f-k); } else d[i]=raw[i]; }
            return Level(d,.6f);
        }
    }
}
