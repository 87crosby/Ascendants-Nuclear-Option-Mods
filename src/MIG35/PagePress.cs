using System;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;

namespace MIG35.Runtime
{
    // Draws one display page at a time away from the game's main thread. The
    // owner reads the aircraft, hands over plain values and collects the
    // finished picture in a later frame. No engine call is made in between.
    internal sealed class PagePress
    {
        const int Idle=0, Busy=1, Done=2;
        static readonly WaitCallback Run=o=>((PagePress)o).Work();
        readonly InstrumentPanel panel;
        readonly Color32[][] reduced;
        Action<InstrumentPanel> page;
        Texture2D target;
        Exception fault;
        bool reported;
        int state;

        internal PagePress(InstrumentPanel panel)
        {
            this.panel=panel;
            reduced=Levels(panel.Width,panel.Height);
        }

        // A dark page of the right size, complete before its first drawing.
        internal Texture2D Sheet(string name)
        {
            var sheet=new Texture2D(panel.Width,panel.Height,TextureFormat.RGBA32,true)
            {
                name=name,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,anisoLevel=4,mipMapBias=-.45f
            };
            sheet.SetPixelData(new Color32[panel.Pixels.Length],0);
            sheet.Apply(true);
            return sheet;
        }

        static Color32[][] Levels(int w,int h)
        {
            int count=0;
            for(int side=Math.Max(w,h);side>1;side>>=1)count++;
            var levels=new Color32[count][];
            for(int i=0;i<count;i++)
            {
                w=Math.Max(1,w>>1);h=Math.Max(1,h>>1);
                levels[i]=new Color32[w*h];
            }
            return levels;
        }

        internal bool Ready=>Volatile.Read(ref state)==Idle;

        // Main thread, and only while ready. Arrays captured by the page
        // belong to the drawing until it has been collected.
        internal void Start(Texture2D texture,Action<InstrumentPanel> draw)
        {
            target=texture;page=draw;
            Volatile.Write(ref state,Busy);
            ThreadPool.UnsafeQueueUserWorkItem(Run,this);
        }

        void Work()
        {
            try
            {
                page(panel);
                var from=panel.Pixels;
                int w=panel.Width,h=panel.Height;
                foreach(var to in reduced)
                {
                    Halve(from,w,h,to);
                    w=Math.Max(1,w>>1);h=Math.Max(1,h>>1);from=to;
                }
            }
            catch(Exception ex){fault=ex;}
            Volatile.Write(ref state,Done);
        }

        // Average of each two by two block, two channels at a time.
        internal static void Halve(Color32[] source,int w,int h,Color32[] result)
        {
            var from=MemoryMarshal.Cast<Color32,uint>(source);
            var to=MemoryMarshal.Cast<Color32,uint>(result);
            int nw=Math.Max(1,w>>1),nh=Math.Max(1,h>>1),right=w>1?1:0,up=h>1?w:0;
            const uint mask=0x00ff00ff,half=0x00020002;
            for(int y=0;y<nh;y++)
            {
                int i=2*y*w,o=y*nw;
                for(int x=0;x<nw;x++,i+=2)
                {
                    uint a=from[i],b=from[i+right],c=from[i+up],d=from[i+up+right];
                    uint low=(((a&mask)+(b&mask)+(c&mask)+(d&mask)+half)>>2)&mask;
                    uint high=((((a>>8)&mask)+((b>>8)&mask)+((c>>8)&mask)+((d>>8)&mask)+half)>>2)&mask;
                    to[o+x]=low|(high<<8);
                }
            }
        }

        // Main thread. Copies a finished picture, if there is one.
        internal bool Collect()
        {
            if(Volatile.Read(ref state)!=Done)return false;
            bool good=fault==null;
            if(fault!=null)
            {
                if(!reported){reported=true;Debug.LogException(fault);}
                fault=null;
            }
            else if(target)
            {
                target.SetPixelData(panel.Pixels,0);
                for(int i=0;i<reduced.Length;i++)target.SetPixelData(reduced[i],i+1);
                target.Apply(false);
            }
            target=null;page=null;
            Volatile.Write(ref state,Idle);
            return good;
        }
    }
}
