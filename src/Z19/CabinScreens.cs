using UnityEngine;

namespace Z19
{
    internal static class CabinScreens
    {
        // The player strips unlit variants, so a copy of the material already
        // on the face is given the two keywords the native displays use.
        internal static Material Material(Renderer face,Texture2D texture,float glow)
        {
            var mat=new Material(face.sharedMaterial);
            // A low-reflectance base retains contrast against a bright sky.
            var tint=glow>.5f?new Color(.28f,.28f,.28f):Color.white;
            mat.color=tint;mat.mainTexture=texture;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",texture);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(mat.HasProperty("_EmissionMap") && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                if(mat.HasProperty("_SpecularHighlights"))
                {
                    mat.SetFloat("_SpecularHighlights",0);
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                mat.SetTexture("_EmissionMap",texture);
                mat.SetColor("_EmissionColor",new Color(glow,glow,glow));
            }
            face.sharedMaterial=mat;
            return mat;
        }

        // Attitude and the values every page shares, read on the main thread.
        internal static void Read(Aircraft aircraft,ref Readings a)
        {
            var frame=aircraft.transform;
            float x=frame.right.y,y=frame.up.y,h=Mathf.Sqrt(x*x+y*y);
            a.sine=h>.0001f?x/h:0;a.cosine=h>.0001f?y/h:1;
            a.pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
            a.heading=frame.eulerAngles.y;
            a.kph=aircraft.speed*3.6f;
            a.agl=aircraft.radarAlt;
            a.msl=frame.GlobalPosition().y;
            a.climb=aircraft.rb?aircraft.rb.linearVelocity.y:0;
            a.fuel=Mathf.Clamp01(aircraft.GetFuelLevel());
            a.kg=Mathf.RoundToInt(aircraft.GetFuelQuantity());
        }
        internal static void Read(RotorShaft[] shafts,TurbineEngine[] turbines,ref Readings a)
        {
            a.main=shafts!=null && shafts.Length>0 && shafts[0]?Mathf.Max(0,shafts[0].GetRPM()):0;
            var first=turbines!=null && turbines.Length>0?turbines[0]:null;
            var second=turbines!=null && turbines.Length>1?turbines[1]:null;
            a.run1=first && first.IsOperable();a.run2=second && second.IsOperable();
            a.e1=first?Mathf.Clamp01(first.GetRPMRatio()):0;
            a.e2=second?Mathf.Clamp01(second.GetRPMRatio()):0;
        }
    }
}
