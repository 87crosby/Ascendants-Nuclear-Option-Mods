using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// Follows the health of every part and shows one of four shared finishes on its hardware, lettering and glass
    /// (clean, under 82, 55, 24 hp). Outside skin on the native route is driven by the game through damageMaterial; here
    /// it only gets its clean shared material back after a repair, because Repair does not write _HitPoints.
    /// Where a section has left the aircraft, skin and hardware of it and of its carrier show at least the first stage: a torn edge
    /// is never clean. Glass, lettering and lamps keep to the health of their part, so a lost nose does not crack a window.
    /// Unity remaps the flat reference arrays on each clone. Physics may unlink a part before Start; its renderers stay listed.
    /// </summary>
    public sealed class Weathering:MonoBehaviour
    {
        public UnitPart[] regions;
        public Renderer[] renderers;        // sorted by region
        public int[] first,kind;            // renderers of region i are first[i] .. first[i+1]-1
        public int[] carrier;               // region that carries region i, -1 for none
        public Material skin;               // set on the native route only
        public Material[] paint,mech,palette,glass,lamps;
        const int NativeSkin=0,LitSkin=1,Hardware=2,Lettering=3,Pane=4,Lens=5,Lining=6,Both=7;   // Both = hardware and lettering in one renderer
        readonly Material[][] panes=new Material[4][];                                          // cracks, with the clean face and its reflection drawn under them
        readonly Material[][] pairs=new Material[16][];                                         // for Both, by worn*4+own; made when first needed
        int[] stage;
        bool[] hit,open,edge;
        const float EdgeHp=78f;             // health that the native skin shows beside a tear: loss .22, the first stage of DamageFinishes
        static readonly int HitPoints=Shader.PropertyToID("_HitPoints");

        internal static void Install(Aircraft a,Paintwork look,Dictionary<UnitPart,List<Renderer>> worn)
        {
            var w=a.gameObject.AddComponent<Weathering>();
            w.skin=look.Native?look.Skin:null;
            w.paint=look.Paint;w.mech=look.Mech;w.palette=look.Palette;w.glass=look.Glass;w.lamps=look.Lamps;
            w.regions=worn.Keys.ToArray();
            w.first=new int[w.regions.Length+1];
            var all=new List<Renderer>();
            for(int i=0;i<w.regions.Length;i++){all.AddRange(worn[w.regions[i]]);w.first[i+1]=all.Count;}
            w.renderers=all.ToArray();
            // The link, not the transform parent: Flight.Configure has run by now and physics takes the parts out of the hierarchy later.
            w.carrier=w.regions.Select(p=>p is AeroPart q && q.Joints!=null && q.Joints.Length>0?System.Array.IndexOf(w.regions,q.Joints[0].connectedPart):-1).ToArray();
            w.kind=all.Select(r=>r.sharedMaterials.Length==2?Both:r.sharedMaterial==look.Skin?look.Native?NativeSkin:LitSkin:
                r.sharedMaterial==look.Mech[0]?Hardware:r.sharedMaterial==look.Palette[0]?Lettering:r.sharedMaterial==look.Lamps[0]?Lens:r.sharedMaterial==look.Lining?Lining:Pane).ToArray();
        }

        // Emission of the lettering by day and by night. Night is the value measured in game on the sibling aircraft
        // (104 of 255 on the switch captions); the old fixed .41 gave about half of that.
        internal const float Day=.3f,Night=1.6f;
        static Material lettered;static float shown;
        /// <summary>The crew turns the panel lamps up as the light goes. One shared material set, so any seated F-15EX may call it.</summary>
        internal void Backlight(float hour)
        {
            float dark=Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour)),level=Mathf.Lerp(Day,Night,dark);
            if(palette==null || !palette[0] || lettered==palette[0] && Mathf.Abs(level-shown)<.004f)return;
            lettered=palette[0];shown=level;
            for(int i=0;i<palette.Length;i++)palette[i].SetColor("_EmissionColor",Color.white*(level*DamageFinishes.Backlight[i]));
        }

        internal static int Stage(float hp,bool detached)=>hp<24f?3:hp<55f?2:hp<82f||detached?1:0;

        void Start()
        {
            stage=new int[regions.Length];hit=new bool[regions.Length];open=new bool[regions.Length];edge=new bool[regions.Length];
            InvokeRepeating(nameof(Refresh),Random.Range(.05f,.30f),.25f);
        }
        void Refresh()
        {
            // Nothing in the game puts a torn-off section back, so the mark stays.
            for(int i=0;i<regions.Length;i++)
                if(carrier[i]>=0 && regions[i] && regions[i].IsDetached() && regions[carrier[i]] && !regions[carrier[i]].IsDetached())edge[i]=edge[carrier[i]]=true;
            for(int i=0;i<regions.Length;i++)
            {
                var part=regions[i];
                if(!part)continue;
                float hp=part.hitPoints;
                bool hurt=hp<99.99f;
                int own=Stage(hp,part.IsDetached()),worn=edge[i]?Mathf.Max(own,1):own;
                if(own*4+worn!=stage[i]){stage[i]=own*4+worn;Show(i,own,worn);}
                // The first cells tear at 96.1 hp: lerp(.52, 0, d) = .5.
                bool torn=hp<97f || part.IsDetached() || edge[i];
                if(torn!=open[i]){open[i]=torn;Line(i,torn);}
                if(hit[i] && !hurt && !edge[i])Clean(i);
                hit[i]=hurt || edge[i];
                if(edge[i] && hp>EdgeHp)Scorch(i);
            }
        }
        // ApplyDamage writes the true health to the same private copy, so the value is set again whenever it differs.
        void Scorch(int region)
        {
            if(!skin)return;
            for(int k=first[region];k<first[region+1];k++)
                if(renderers[k] && kind[k]==NativeSkin && renderers[k].sharedMaterial.GetFloat(HitPoints)!=EdgeHp)renderers[k].material.SetFloat(HitPoints,EdgeHp);
        }
        void Line(int region,bool on)
        {
            for(int k=first[region];k<first[region+1];k++)if(renderers[k] && kind[k]==Lining)renderers[k].enabled=on;
        }
        void Show(int region,int own,int worn)
        {
            for(int k=first[region];k<first[region+1];k++)
            {
                if(!renderers[k] || kind[k]==NativeSkin || kind[k]==Lining)continue;
                if(kind[k]==Both)
                {
                    renderers[k].sharedMaterials=pairs[worn*4+own]??(pairs[worn*4+own]=new[]{mech[worn],palette[own]});
                    continue;
                }
                if(kind[k]==Pane)
                {
                    renderers[k].sharedMaterials=panes[own]??(panes[own]=own==0?new[]{glass[0]}:new[]{glass[Mathf.Min(own,glass.Length-1)],glass[0]});
                    continue;
                }
                var set=kind[k]==LitSkin?paint:kind[k]==Hardware?mech:kind[k]==Lettering?palette:lamps;
                renderers[k].sharedMaterial=set[Mathf.Min(kind[k]==LitSkin || kind[k]==Hardware?worn:own,set.Length-1)];
            }
        }
        void OnDestroy()
        {
            if(hit!=null)for(int i=0;i<regions.Length;i++)if(hit[i])Clean(i);
        }
        void Clean(int region)
        {
            if(!skin)return;
            for(int k=first[region];k<first[region+1];k++)
            {
                if(!renderers[k] || kind[k]!=NativeSkin)continue;
                var own=renderers[k].sharedMaterial;
                if(own==skin)continue;
                renderers[k].sharedMaterial=skin;
                Destroy(own);               // the private copy that ApplyDamage made
            }
        }
    }
}
