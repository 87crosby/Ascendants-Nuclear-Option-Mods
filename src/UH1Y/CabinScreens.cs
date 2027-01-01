using UnityEngine;

namespace UH1Y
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

    }
}
