using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace SU35.Runtime
{
    // The damage icon of the bundle was drawn when the aircraft had 24 damage zones. It has 49 now, so 27 of them never coloured anything and the
    // wings and strakes showed regions that belong to several parts. This one has a region for every part, cut from the damage surfaces themselves
    // (Source/Icon/damage_diagram.py). The regions and the outline come from the same map, so they lie exactly on each other.
    [HarmonyPatch(typeof(StatusDisplay),"Initialize")]
    internal static class DamageDiagram
    {
        sealed class Piece{public string name;public Sprite sprite;public Vector2 lo,hi;}
        static Piece[] pieces;static Sprite outline;static bool failed;

        static Sprite Cut(string name,Color32[] pixels,int w,int h)
        {
            var t=new Texture2D(w,h,TextureFormat.RGBA32,false){name="SU35_"+name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear,hideFlags=HideFlags.DontUnloadUnusedAsset};
            t.SetPixels32(pixels);t.Apply(false,true);
            var s=Sprite.Create(t,new Rect(0,0,w,h),new Vector2(.5f,.5f),100f,0,SpriteMeshType.FullRect);
            s.name=t.name;s.hideFlags=HideFlags.DontUnloadUnusedAsset;return s;
        }

        static void Load()
        {
            var map=new Texture2D(2,2,TextureFormat.RGBA32,false);
            if(!ImageConversion.LoadImage(map,Convert.FromBase64String(DiagramMap.Png),false))throw new InvalidOperationException("Su-35 damage map");
            int w=map.width,h=map.height;var id=map.GetPixels32().Select(c=>c.r).ToArray();UnityEngine.Object.Destroy(map);
            var list=new List<Piece>();
            for(int k=1;k<=DiagramMap.Parts.Length;k++)
            {
                int x0=w,x1=-1,y0=h,y1=-1;
                for(int i=0;i<id.Length;i++)if(id[i]==k){int x=i%w,y=i/w;x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);}
                if(x1<0)throw new InvalidOperationException("Su-35 damage map without "+DiagramMap.Parts[k-1]);
                x0--;y0--;x1++;y1++;                               // one clear pixel all round, for soft edges
                int n=x1-x0+1,m=y1-y0+1;var p=new Color32[n*m];
                for(int y=1;y<m-1;y++)for(int x=1;x<n-1;x++)
                {
                    int i=(y0+y)*w+x0+x;if(id[i]!=k)continue;
                    bool edge=id[i-1]!=k||id[i+1]!=k||id[i-w]!=k||id[i+w]!=k;
                    p[y*n+x]=new Color32(255,255,255,(byte)(edge?170:255));
                }
                list.Add(new Piece{name=DiagramMap.Parts[k-1],sprite=Cut("Damage_"+DiagramMap.Parts[k-1],p,n,m),lo=new Vector2((float)x0/w,(float)y0/h),hi=new Vector2((x1+1f)/w,(y1+1f)/h)});
            }
            var all=new Color32[w*h];
            for(int i=0;i<id.Length;i++)
            {
                if(id[i]==0)continue;
                bool edge=id[i-1]==0||id[i+1]==0||id[i-w]==0||id[i+w]==0||id[i-2]==0||id[i+2]==0||id[i-2*w]==0||id[i+2*w]==0;
                all[i]=new Color32(255,255,255,(byte)(edge?235:46));
            }
            outline=Cut("Damage_outline",all,w,h);pieces=list.ToArray();
        }

        static void Prefix(StatusDisplay __instance,Aircraft aircraft)
        {
            if(failed||!Plugin.Owned(aircraft))return;
            try
            {
                if(pieces==null)Load();
                var rows=AccessTools.Field(typeof(StatusDisplay),"statusDisplays");
                var old=(List<PartStatusDisplay>)rows.GetValue(__instance);
                var background=(Image)AccessTools.Field(typeof(StatusDisplay),"aircraftBackground").GetValue(__instance);
                var model=old.First(d=>d!=null&&d.partImage);
                var fresh=new List<PartStatusDisplay>();
                foreach(var piece in pieces)
                {
                    var image=new GameObject(piece.name,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image)).GetComponent<Image>();
                    image.gameObject.layer=background.gameObject.layer;
                    var box=image.rectTransform;box.SetParent(background.transform,false);
                    box.anchorMin=piece.lo;box.anchorMax=piece.hi;box.offsetMin=box.offsetMax=Vector2.zero;
                    image.sprite=piece.sprite;image.material=model.partImage.material;image.color=new Color(1f,1f,1f,0f);image.raycastTarget=false;
                    box.SetSiblingIndex(fresh.Count);                 // below the engine fire mark
                    fresh.Add(new PartStatusDisplay{partImage=image,redStatusThreshold=model.redStatusThreshold});
                }
                foreach(var row in old)if(row!=null&&row.partImage)row.partImage.gameObject.SetActive(false);
                background.sprite=outline;background.preserveAspect=false;
                rows.SetValue(__instance,fresh);
                EngineMarks.Add(__instance,null,384,384,17.116f,189f);
                Plugin.Log.LogInfo("Su-35 damage icon: "+fresh.Count+" regions.");
            }
            catch(Exception e){failed=true;Plugin.Log.LogError("Su-35 damage icon not replaced: "+e);}
        }
    }
}
