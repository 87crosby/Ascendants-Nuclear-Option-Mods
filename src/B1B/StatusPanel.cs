using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace B1B
{
    /// <summary>
    /// Plan view of the aircraft for the damage display and the map, drawn once at registration from the LOD1 meshes.
    /// Each image is named after its UnitPart, which is how the game finds the part. The wing images turn with the real wing.
    /// </summary>
    internal sealed class StatusPanel
    {
        const int W = 256, H = 320, Row0 = 147;      // Row0 = pixel row of aircraft z = 0
        const float Scale = 6f;                      // pixels per metre
        const int IconSize = 512; const float IconScale = 11.2f, IconSweep = 30f;   // drawn at twice the size, wings at 45 degrees
        // A pixel seen by several fixed parts belongs to the first of these, so nacelles show through the glove.
        static readonly string[] Front = { "tail_R", "tail_L", "elevator_L", "elevator_R", "nozzle_L", "nozzle_R", "engine_L", "engine_R",
            "gearbay_L", "gearbay_R", "intake_L", "intake_R", "nose", "cockpit", "tail", "fuselage_F", "fuselage_R", "B1B", "wingRoot_L", "wingRoot_R" };
        static readonly string[] FrontWing = { "wing1_F", "wing2_F", "flap_", "aileron_", "wingtip_", "wing2_", "wing1_" };
        readonly Dictionary<string, bool[]> masks = new Dictionary<string, bool[]>();
        readonly bool[] icon = new bool[IconSize * IconSize];

        internal static int SideOf(string part)
        {
            foreach (var name in Rig.Swept) { if (part == name + "L") return -1; if (part == name + "R") return 1; }
            return 0;
        }

        /// <summary>vertices = 8 floats per vertex, position first, in the aircraft frame.</summary>
        internal void Add(string part, float[] vertices, int[] triangles)
        {
            if (!masks.TryGetValue(part, out var mask)) masks[part] = mask = new bool[W * H];
            int side = SideOf(part);
            var hinge = new Vector2(side * Rig.SweepPivot.x, Rig.SweepPivot.z);
            float t = -side * IconSweep * Mathf.Deg2Rad, cos = Mathf.Cos(t), sin = Mathf.Sin(t);
            Vector2 Plan(int i) => new Vector2(vertices[i * 8], vertices[i * 8 + 2]);
            Vector2 Cell(Vector2 p) => p * Scale + new Vector2(W * .5f, Row0);
            Vector2 Badge(Vector2 p)
            {
                if (side != 0) { p -= hinge; p = new Vector2(p.x * cos - p.y * sin, p.x * sin + p.y * cos) + hinge; }
                return p * IconScale + new Vector2(IconSize * .5f, IconSize * .5f - 2.15f * IconScale);
            }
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
            return Sprite("B1B_status_" + key, pixels, W, H);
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

        // Square, nose up, white with coverage in alpha, long axis about 98 % of the side.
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
            return Sprite("B1B_map", pixels, n, n);
        }

        internal Sprite Icon { get; private set; }
        internal void Install(AircraftParameters parameters, GameObject holder)
        {
            var listed = Front.Concat(FrontWing.SelectMany(n => new[] { n + "L", n + "R" })).ToArray();
            var strange = masks.Keys.Except(listed).ToArray();
            if (masks.Count == 0 || strange.Length > 0) throw new InvalidOperationException("B-1B status silhouette does not know the parts " + string.Join(", ", strange));
            foreach (var name in listed.Where(n => !masks.ContainsKey(n)))
            {
                Rigging.Log("status display: " + name + " has no meshes");
                masks[name] = new bool[W * H];
            }
            Icon = Badge(icon);
            if (!parameters || !parameters.StatusDisplay) throw new InvalidOperationException("B-1B donor has no status display");
            var clone = Object.Instantiate(parameters.StatusDisplay, holder.transform, false);
            clone.name = "StatusDisplay_B1B";
            parameters.StatusDisplay = clone;
            var status = clone.GetComponent<StatusDisplay>();
            var old = Fields.Get<List<PartStatusDisplay>>(status, "statusDisplays");
            var background = CentredOutline(status, Fields.Get<Image>(status, "aircraftBackground"));
            var template = old.First(d => d != null && d.partImage);

            Image Layer(string name, bool[] mask, bool outline, Color color, Material material)
            {
                var image = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
                image.gameObject.layer = background.gameObject.layer;
                var rt = image.rectTransform;
                rt.SetParent(background.transform, false);
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
                image.sprite = Create(name, mask, outline);
                image.material = material; image.color = color;
                image.preserveAspect = true; image.raycastTarget = false;
                return image;
            }
            // Every pixel of the fixed airframe, and of each wing, belongs to one part only.
            void Share(IEnumerable<string> order)
            {
                var taken = new bool[W * H];
                foreach (var name in order)
                    for (int i = 0; i < taken.Length; i++)
                        if (masks[name][i]) { if (taken[i]) masks[name][i] = false; else taken[i] = true; }
            }
            bool[] Union(IEnumerable<string> names)
            {
                var all = new bool[W * H];
                foreach (var name in names) for (int i = 0; i < all.Length; i++) all[i] |= masks[name][i];
                return all;
            }

            var wings = clone.AddComponent<WingMarks>();
            wings.background = background;
            var live = new List<PartStatusDisplay>();
            var turning = new List<RectTransform>(); var sides = new List<int>(); var rims = new List<Image>();
            void Show(string name)
            {
                var match = old.FirstOrDefault(d => d != null && d.partImage && (d.partImage.name == name || name == "B1B" && d.partImage.name == "Multirole1"));
                var image = Layer(name, masks[name], false, template.partImage.color, template.partImage.material);
                live.Add(new PartStatusDisplay { partImage = image, redStatusThreshold = (match ?? template).redStatusThreshold });
                if (SideOf(name) == 0) return;
                turning.Add(image.rectTransform); sides.Add(SideOf(name));
            }
            foreach (var s in old) if (s != null && s.partImage) s.partImage.gameObject.SetActive(false);
            // Wings first, so that they slide under the glove. Their outlines cannot be part of the fixed background.
            foreach (var side in new[] { "L", "R" })
            {
                var names = FrontWing.Select(n => n + side).ToArray();
                var rim = Layer("WingOutline_" + side, Union(names), true, background.color, background.material);
                rims.Add(rim); turning.Add(rim.rectTransform); sides.Add(side == "L" ? -1 : 1);
                Share(names);
                foreach (var name in names.Reverse()) Show(name);
            }
            background.sprite = Create("outline", Union(Front), true);
            background.preserveAspect = true;
            Share(Front);
            foreach (var name in Front.Reverse()) Show(name);
            if (live.Count != masks.Count) throw new InvalidOperationException($"B-1B status display shows {live.Count} of {masks.Count} parts");
            Fields.Set(status, "statusDisplays", live);
            EngineMarks.Add(status, masks, W, H, Scale, Row0);
            wings.status = status; wings.turning = turning.ToArray(); wings.sides = sides.ToArray(); wings.rims = rims.ToArray();
        }

        /// <summary>Hinge of one wing on the drawing, in pixels from the centre of the sprite.</summary>
        internal static Vector2 HingePixel(int side) => new Vector2(side * Rig.SweepPivot.x * Scale, Row0 + Rig.SweepPivot.z * Scale - H * .5f);
        internal static float Fit(Rect r) => Mathf.Min(r.width / W, r.height / H);
    }

    /// <summary>Turns the wing images of the damage display with the wing bodies. Works only while the display is lit.</summary>
    public sealed class WingMarks : MonoBehaviour
    {
        public StatusDisplay status;
        public Image background;
        public RectTransform[] turning;
        public int[] sides;
        public Image[] rims;
        Aircraft aircraft;
        UnitPart left, right;
        float shownLeft, shownRight, size;

        void LateUpdate()
        {
            if (!status || !background) return;
            var ink = background.color;
            foreach (var rim in rims) if (rim.color.a != ink.a) rim.color = ink;
            if (ink.a <= 0f) return;
            if (!aircraft)
            {
                aircraft = Fields.Get<Aircraft>(status, "aircraft");
                if (!aircraft) return;
                left = Find("wing1_L"); right = Find("wing1_R");
            }
            float a = Angle(left, shownLeft), b = Angle(right, shownRight), fit = StatusPanel.Fit(background.rectTransform.rect);
            if (Mathf.Abs(a - shownLeft) < .25f && Mathf.Abs(b - shownRight) < .25f && fit == size) return;
            shownLeft = a; shownRight = b; size = fit;
            for (int i = 0; i < turning.Length; i++)
            {
                // Seen from above the left wing goes back anticlockwise. Turn about the hinge although the image pivots at its centre.
                var turn = Quaternion.Euler(0f, 0f, sides[i] < 0 ? a : -b);
                Vector3 hinge = StatusPanel.HingePixel(sides[i]) * fit;
                turning[i].localRotation = turn;
                turning[i].anchoredPosition = hinge - turn * hinge;
            }
        }
        UnitPart Find(string name) => aircraft.partLookup.Find(p => p && p.name == name);
        // The wing parts are level and square with the aircraft when built, at the forward sweep stop.
        float Angle(UnitPart wing, float last) => wing && !wing.IsDetached()
            ? Vector3.Angle(aircraft.transform.forward, wing.transform.forward) : last;
    }
}
