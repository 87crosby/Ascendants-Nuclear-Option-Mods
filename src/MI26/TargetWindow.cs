using System.Reflection;
using UnityEngine;

namespace Mi26
{
    // Lays the picture of the game's own target camera into a page of a cockpit
    // display. The camera belongs to the game and runs while a target is selected
    // or the landing camera is on, so the scene is never drawn a second time.
    // Everything here stays on the graphics card.
    internal sealed class TargetWindow
    {
        const float Beat=.015f;                             // seconds between two pictures on the display
        const BindingFlags Any=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static readonly FieldInfo Native=typeof(TargetCam).GetField("cam",Any),Mode=typeof(TargetCam).GetField("currentMode",Any);
        static readonly int BaseMap=Shader.PropertyToID("_BaseMap"),Emission=Shader.PropertyToID("_EmissionMap");
        TargetCam owner;
        Camera cam;
        RenderTexture sheet,window;
        float next;

        // The running picture, or null while the game shows none.
        internal RenderTexture Feed(Aircraft aircraft)
        {
            var source=aircraft?aircraft.targetCam:null;
            if(!source){owner=null;cam=null;return null;}
            if(source!=owner || !cam){owner=source;cam=Native?.GetValue(source) as Camera;}
            var picture=cam && cam.isActiveAndEnabled?cam.targetTexture:null;
            return picture && picture.IsCreated() && picture.width>0 && picture.height>0?picture:null;
        }
        internal bool Landing=>owner && Mode?.GetValue(owner) is TargetCam.CamMode.landingMode;

        // Puts page and picture together and shows them on the display. The place is in
        // pixels of the page from its lower left corner. The page must have the frame already.
        internal void Show(Material display,Texture2D page,RenderTexture feed,RectInt at)
        {
            if(Time.unscaledTime<next && display.mainTexture==sheet && sheet)return;
            next=Time.unscaledTime+Beat;
            if(!sheet)
            {
                sheet=new RenderTexture(page.width,page.height,0,page.graphicsFormat,page.mipmapCount)
                {
                    name=page.name+"_Target",useMipMap=true,autoGenerateMips=false,filterMode=page.filterMode,
                    anisoLevel=page.anisoLevel,mipMapBias=page.mipMapBias,wrapMode=TextureWrapMode.Clamp
                };
                sheet.Create();
            }
            if(!window || window.width!=at.width || window.height!=at.height)
            {
                if(window){window.Release();Object.Destroy(window);}
                window=new RenderTexture(at.width,at.height,0,page.graphicsFormat){name=page.name+"_Window",wrapMode=TextureWrapMode.Clamp};
                window.Create();
            }
            var old=RenderTexture.active;
            Graphics.Blit(feed,window);
            RenderTexture.active=old;
            Graphics.CopyTexture(page,0,0,sheet,0,0);
            Graphics.CopyTexture(window,0,0,0,0,at.width,at.height,sheet,0,0,at.x,at.y);
            sheet.GenerateMips();
            if(display.mainTexture!=sheet)Put(display,sheet);
        }

        // Back to the display's own page.
        internal void Hide(Material display,Texture2D page)
        {
            if(sheet && display && display.mainTexture==sheet)Put(display,page);
        }

        static void Put(Material display,Texture picture)
        {
            display.mainTexture=picture;
            if(display.HasProperty(BaseMap))display.SetTexture(BaseMap,picture);
            if(display.HasProperty(Emission))display.SetTexture(Emission,picture);
        }

        internal void Release()
        {
            foreach(var t in new[]{sheet,window})if(t){t.Release();Object.Destroy(t);}
            sheet=window=null;
        }
    }
}
