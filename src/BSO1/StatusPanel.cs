using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BSO1
{
    /// <summary>
    /// Plan view of the aircraft for the damage display and the map, drawn once at registration from the LOD1 meshes.
    /// Each image is named after its UnitPart, which is how the game finds the part.
    /// </summary>
    internal sealed class StatusPanel
    {
        const float Length = 61.26f;                 // nose tip to tail cone, metres; the span is 32.31
        const int W = 176, H = 320;                  // a long, narrow aircraft: the picture keeps its proportions, so a wide one would only make it smaller
        const float Scale = 5.05f, Row0 = H * .5f - Middle * Scale;                     // pixels per metre; pixel row of aircraft z = 0
        const float Middle = Rig.Datum - Length * .5f;                                  // z of the middle of the aircraft
        const int IconSize = 512; const float IconScale = 7.85f;                        // drawn at twice the size
        // A pixel seen by several parts belongs to the first of these: the fin stands on the tail body, nacelles and main legs show through the wing above them.
        static readonly string[] Front = new[] { "rudder", "fin", "elevator_L", "elevator_R", "tail_L", "tail_R" }
            .Concat(new[] { "nozzle_", "engine_", "intake_", "nozzleO_", "engineO_", "intakeO_", "wing1_F", "wing2_F", "flap_", "aileron_", "gearbay_", "wingtip_", "wing2_", "wing1_" }
                .SelectMany(n => new[] { n + "L", n + "R" }))
            .Concat(new[] { "nose", "cockpit", "tail", "fuselage_F", "fuselage_R", "BSO1", "wingRoot_L", "wingRoot_R" }).ToArray();
        readonly Dictionary<string, bool[]> masks = new Dictionary<string, bool[]>();
        readonly bool[] icon = new bool[IconSize * IconSize];

        /// <summary>vertices = 8 floats per vertex, position first, in the aircraft frame.</summary>
        internal void Add(string part, float[] vertices, int[] triangles)
        {
            if (part.StartsWith("radarfin", StringComparison.OrdinalIgnoreCase)) return;          // a load, not a part of the aircraft
            if (!masks.TryGetValue(part, out var mask)) masks[part] = mask = new bool[W * H];
            Vector2 Plan(int i) => new Vector2(vertices[i * 8], vertices[i * 8 + 2]);
            Vector2 Cell(Vector2 p) => p * Scale + new Vector2(W * .5f, Row0);
            Vector2 Badge(Vector2 p) => p * IconScale + new Vector2(IconSize * .5f, IconSize * .5f - Middle * IconScale);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                Vector2 a = Plan(triangles[i]), b = Plan(triangles[i + 1]), c = Plan(triangles[i + 2]);
                Fill(mask, W, H, Cell(a), Cell(b), Cell(c));
                Fill(icon, IconSize, IconSize, Badge(a), Badge(b), Badge(c));
            }
        }

        static float Edge(Vector2 a, Vector2 b, float x, float y) => (x - a.x) * (b.y - a.y) - (y - a.y) * (b.x - a.x);
        static void Fill(bool[] mask, int width, int height, Vector2 a, Vector2 b, Vector2 c)
        {
            float area = Edge(a, b, c.x, c.y);
            if (Mathf.Abs(area) < .01f) return;
            int y0 = Mathf.Max((int)Mathf.Min(a.y, Mathf.Min(b.y, c.y)), 1), y1 = Mathf.Min((int)Mathf.Max(a.y, Mathf.Max(b.y, c.y)), height - 2);
            int x0 = Mathf.Max((int)Mathf.Min(a.x, Mathf.Min(b.x, c.x)), 1), x1 = Mathf.Min((int)Mathf.Max(a.x, Mathf.Max(b.x, c.x)), width - 2);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    if (mask[y * width + x]) continue;
                    float px = x + .5f, py = y + .5f;
                    if (Edge(a, b, px, py) * area >= 0f && Edge(b, c, px, py) * area >= 0f && Edge(c, a, px, py) * area >= 0f) mask[y * width + x] = true;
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
            var pixels = new Color32[W * H];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte alpha = 0;
                if (mask[i])        // the outermost row and column are never filled
                {
                    bool edge = !mask[i - 1] || !mask[i + 1] || !mask[i - W] || !mask[i + W];
                    alpha = (byte)(outline ? edge ? 255 : 46 : edge ? 150 : 237);
                }
                pixels[i] = new Color32(255, 255, 255, alpha);
            }
            return Sprite("BSO1_status_" + key, pixels, W, H);
        }

        static Sprite Sprite(string name, Color32[] pixels, int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            var sprite = UnityEngine.Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(.5f, .5f), 100, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        }

        // Square, nose up, white with coverage in alpha, long axis about 94 % of the side.
        static Sprite Badge(bool[] mask)
        {
            const int n = IconSize / 2;
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = y * 2 * IconSize + x * 2;
                    int sum = (mask[i] ? 1 : 0) + (mask[i + 1] ? 1 : 0) + (mask[i + IconSize] ? 1 : 0) + (mask[i + IconSize + 1] ? 1 : 0);
                    pixels[y * n + x] = new Color32(255, 255, 255, (byte)(sum * 255 / 4));
                }
            return Sprite("BSO1_map", pixels, n, n);
        }

        internal Sprite Icon { get; private set; }
        internal void Install(AircraftParameters parameters, GameObject holder)
        {
            var strange = masks.Keys.Except(Front).ToArray();
            if (masks.Count == 0 || strange.Length > 0) throw new InvalidOperationException("BSO-1 status silhouette does not know the parts " + string.Join(", ", strange));
            foreach (var name in Front.Where(n => !masks.ContainsKey(n)))
            {
                Rigging.Log("status display: " + name + " has no meshes");
                masks[name] = new bool[W * H];
            }
            Icon = Badge(icon);
            if (!parameters || !parameters.StatusDisplay) throw new InvalidOperationException("BSO-1 donor has no status display");
            var clone = Object.Instantiate(parameters.StatusDisplay, holder.transform, false);
            clone.name = "StatusDisplay_BSO1";
            parameters.StatusDisplay = clone;
            var status = clone.GetComponent<StatusDisplay>();
            var old = Fields.Get<List<PartStatusDisplay>>(status, "statusDisplays");
            var background = CentredOutline(status, Fields.Get<Image>(status, "aircraftBackground"));
            var template = old.First(d => d != null && d.partImage);

            Image Layer(string name, bool[] mask, Color color, Material material)
            {
                var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
                image.gameObject.layer = background.gameObject.layer;
                var rt = image.rectTransform;
                rt.SetParent(background.transform, false);
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                image.sprite = Create(name, mask, false);
                image.material = material; image.color = color;
                image.preserveAspect = true; image.raycastTarget = false;
                return image;
            }
            var live = new List<PartStatusDisplay>();
            void Show(string name)
            {
                var match = old.FirstOrDefault(d => d != null && d.partImage && (d.partImage.name == name || name == "BSO1" && d.partImage.name == "Multirole1"));
                var image = Layer(name, masks[name], template.partImage.color, template.partImage.material);
                live.Add(new PartStatusDisplay { partImage = image, redStatusThreshold = (match ?? template).redStatusThreshold });
            }
            foreach (var s in old) if (s != null && s.partImage) s.partImage.gameObject.SetActive(false);
            // The outline of everything together, then every pixel to one part only.
            var all = new bool[W * H];
            foreach (var name in Front) for (int i = 0; i < all.Length; i++) all[i] |= masks[name][i];
            background.sprite = Create("outline", all, true);
            background.preserveAspect = true;
            var taken = new bool[W * H];
            foreach (var name in Front)
                for (int i = 0; i < taken.Length; i++)
                    if (masks[name][i]) { if (taken[i]) masks[name][i] = false; else taken[i] = true; }
            foreach (var name in Front.Reverse()) Show(name);
            if (live.Count != masks.Count) throw new InvalidOperationException($"BSO-1 status display shows {live.Count} of {masks.Count} parts");
            Fields.Set(status, "statusDisplays", live);
            EngineMarks.Add(status, masks, W, H, Scale, Row0);
        }
    }
}
