using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace HC87
{
    // Rasterize the same convex shells loaded for collision, in plan view, once
    // at registration. Each PartStatusDisplay is named for the actual UnitPart.
    internal sealed class StatusPanel
    {
        const int W = 256, H = 320;
        readonly Dictionary<string, bool[]> masks = new Dictionary<string, bool[]>();
        static float Edge(Vector2 a, Vector2 b, Vector2 p) =>
            (p.x-a.x)*(b.y-a.y)-(p.y-a.y)*(b.x-a.x);

        internal void Add(string key, Vector2[] xy, int[] triangles)
        {
            if (!masks.TryGetValue(key, out var mask)) masks[key] = mask = new bool[W*H];
            for (int i = 0; i < xy.Length; i++) xy[i] = xy[i]*2.32f + new Vector2(W*.5f,160f);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                var a = xy[triangles[i]];
                var b = xy[triangles[i+1]];
                var c = xy[triangles[i+2]];
                float area = Edge(a,b,c);
                if (Mathf.Abs(area)<.01f) continue;
                var lo = Vector2.Min(a,Vector2.Min(b,c));
                var hi = Vector2.Max(a,Vector2.Max(b,c));
                for (int y = Mathf.Max((int)lo.y,1); y <= hi.y && y < H-1; y++)
                    for (int x = Mathf.Max((int)lo.x,1); x <= hi.x && x < W-1; x++)
                    {
                        if (mask[y*W+x]) continue;
                        var p = new Vector2(x+.5f,y+.5f);
                        if (Edge(a,b,p)*area >= 0f && Edge(b,c,p)*area >= 0f && Edge(c,a,p)*area >= 0f)
                            mask[y*W+x] = true;
                    }
            }
        }

        // The game's own outline sits in the lower right corner of its box, because a picture kept in proportion is placed by its pivot and the game puts
        // that pivot on the screen anchor. The part pictures and the engine fire marks sit in the middle of the box, so on a narrow aircraft the colours
        // stood beside the outline. Draw the outline on a layer of its own in the middle of the same box; everything then lies on top of each other.
        static Image CentredOutline(StatusDisplay status, Image donor)
        {
            if (!donor) return donor;
            var image = new GameObject("outline", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
            image.gameObject.layer = donor.gameObject.layer;
            var rt = image.rectTransform;
            rt.SetParent(donor.transform, false);
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.SetAsFirstSibling();                       // below the fire marks
            image.sprite = donor.sprite; image.material = donor.material; image.color = donor.color;
            image.preserveAspect = true; image.raycastTarget = false;
            donor.enabled = false;
            Fields.Set(status, "aircraftBackground", image);
            return image;
        }

        static Sprite Create(string key, bool[] mask, bool outline)
        {
            var pixels = new Color32[W*H];
            for (int i = W+1; i < pixels.Length-W-1; i++)
            {
                if (!mask[i]) continue;
                bool edge = !mask[i-1] || !mask[i+1] || !mask[i-W] || !mask[i+W];
                byte alpha = (byte)(outline ? (edge ? 255 : 46) : (edge ? 150 : 237));
                pixels[i] = new Color32(255,255,255,alpha);
            }
            var tex = new Texture2D(W,H,TextureFormat.RGBA32,false)
            { name = "HC87_status_"+key, wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear };
            tex.SetPixels32(pixels);
            tex.Apply(false,true);
            var sprite = Sprite.Create(tex,new Rect(0,0,W,H),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
            sprite.name = tex.name;
            return sprite;
        }

        internal Sprite Icon { get; private set; }
        internal void Install(AircraftParameters parameters, GameObject holder)
        {
            if (!parameters || !parameters.StatusDisplay) return;
            var clone = Object.Instantiate(parameters.StatusDisplay,holder.transform,false);
            clone.name = "StatusDisplay_HC87";
            foreach (var t in clone.GetComponentsInChildren<Transform>(true))
                if (t.name == "Multirole1") t.name = "HC87";
            parameters.StatusDisplay = clone;
            var status = clone.GetComponent<StatusDisplay>();
            if (!status || masks.Count == 0) return;
            // The deck between the fins consists of the ramp leaves only, which move and have no fixed hull.
            Add("tail", new[] { new Vector2(-12.5f,-29.9f), new Vector2(12.5f,-29.9f), new Vector2(12.5f,-21.9f), new Vector2(-12.5f,-21.9f) }, new[] { 0,1,2, 0,2,3 });
            var old = Fields.Get<List<PartStatusDisplay>>(status,"statusDisplays");
            var background = CentredOutline(status, Fields.Get<Image>(status,"aircraftBackground"));
            var template = old?.FirstOrDefault(d=> d != null && d.partImage);
            if (!background || template == null) return;

            var live = new List<PartStatusDisplay>();
            var outline = new bool[W*H];
            foreach (var row in masks)
            {
                for (int i=0; i<outline.Length; i++) outline[i] |= row.Value[i];
                var image = new GameObject(row.Key,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image)).GetComponent<Image>();
                var rt = image.rectTransform;
                rt.SetParent(background.transform,false);
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                image.sprite = Create(row.Key,row.Value,false);
                image.material = template.partImage.material;
                image.color = template.partImage.color;
                image.preserveAspect = true;
                image.raycastTarget = false;
                var match = old.FirstOrDefault(d => d != null && d.partImage && d.partImage.name == row.Key);
                live.Add(new PartStatusDisplay { partImage=image, redStatusThreshold=(match ?? template).redStatusThreshold });
            }
            foreach (var s in old) if (s != null && s.partImage) s.partImage.gameObject.SetActive(false);
            Icon=Create("map",outline,false);
            background.sprite = Create("outline",outline,true);
            background.preserveAspect = true;
            Fields.Set(status,"statusDisplays",live);
            EngineMarks.Add(status,masks,W,H,2.32f,160f);
        }
    }
}
