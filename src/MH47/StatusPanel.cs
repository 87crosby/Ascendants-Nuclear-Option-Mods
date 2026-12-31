using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace MH47
{
    /// <summary>
    /// Plan view of the aircraft for the damage display and the map, drawn once at registration from the LOD1 meshes.
    /// Each image is named after its UnitPart, which is how the game finds the part.
    /// </summary>
    internal sealed class StatusPanel
    {
        // Frame of the stock display: 128 x 256 units, two pixels each. Row0 = pixel row of aircraft z = 0. The refuelling probe ends 12.8 m ahead of it and the aft
        // pylon 7.8 m behind: rows 9 .. 504. Scale = pixels per metre.
        const int W = 256, H = 512, Row0 = 196;
        const float Scale = 24f;
        const int IconSize = 512; const float IconScale = 16.4f;  // drawn at twice the size: 30.2 m from tip to tip of both rotors
        // As on the stock helicopters the display shows the rotor heads without their blades, which would hide half of the body.
        const float Head = 1.15f;
        // A pixel seen by several parts belongs to the first of these. Tanks, floor and ramp are drawn although they lie underneath, or damage there would show nowhere.
        static readonly string[] Front = { "hub_F", "hub_A", "radar", "probe", "stub_L", "stub_R", "engine_L", "engine_R", "intake_L", "intake_R", "exhaust_L", "exhaust_R",
            "fin_A", "pylon_F", "pylon_A", "nose", "cockpit", "cabin_F", "ramp", "floor", "floor_R", "MH47", "fuselage_R", "wall_L", "wall_R", "gunbay_L", "gunbay_R",
            "tail", "tank_L", "tank_R", "sponson_L", "sponson_R" };
        // Half breadth in metres that these keep. The roof lies over the whole cabin: what it gives up goes to the side walls, and the floor is a strip in the middle.
        static readonly (string part, float half, string sides)[] Slim = { ("floor", .30f, null), ("floor_R", .30f, null), ("MH47", .78f, "wall_"), ("fuselage_R", .78f, "gunbay_") };
        const int Least = 40;                       // pixels: less could not be seen changing colour
        readonly Dictionary<string, bool[]> masks = new Dictionary<string, bool[]>();
        readonly bool[] icon = new bool[IconSize * IconSize];

        /// <summary>vertices = 8 floats per vertex, position first, in the aircraft frame.</summary>
        internal void Add(string part, float[] vertices, int[] triangles)
        {
            if (!masks.TryGetValue(part, out var mask)) masks[part] = mask = new bool[W * H];
            Vector2 Plan(int i) => new Vector2(vertices[i * 8], vertices[i * 8 + 2]);
            Vector2 Cell(Vector2 p) => p * Scale + new Vector2(W * .5f, Row0);
            Vector2 Badge(Vector2 p) => p * IconScale + new Vector2(IconSize * .5f, IconSize * .5f);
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
            return Sprite("MH47_status_" + key, pixels, W, H);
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
            return Sprite("MH47_map", pixels, n, n);
        }

        // Texts that light up with a failure (name = message of the component): both engines and the rotor stay, the two pusher fans are not on board. They stand
        // in front of the new pictures.
        static void Failures(StatusDisplay status)
        {
            var texts = Fields.Get<List<GameObject>>(status, "failureIndicators");
            var kept = texts.Where(g => g && g.name.IndexOf("FAN", StringComparison.Ordinal) < 0).ToList();
            if (texts.Count != 5 || kept.Count != 3) throw new InvalidOperationException($"MH-47 status display: {kept.Count} of {texts.Count} failure texts are left, 3 of 5 expected");
            foreach (var gone in texts.Except(kept)) Object.DestroyImmediate(gone);
            foreach (var g in kept) g.transform.SetAsLastSibling();
            Fields.Set(status, "failureIndicators", kept);
        }

        internal Sprite Icon { get; private set; }
        internal void Install(AircraftParameters parameters, GameObject holder)
        {
            var listed = Front;
            var strange = masks.Keys.Except(listed).ToArray();
            if (masks.Count == 0 || strange.Length > 0) throw new InvalidOperationException("MH-47 status silhouette does not know the parts " + string.Join(", ", strange));
            foreach (var name in listed.Where(n => !masks.ContainsKey(n)))
            {
                Log.Error("status display: " + name + " has no meshes");
                masks[name] = new bool[W * H];
            }
            Icon = Badge(icon);
            if (!parameters || !parameters.StatusDisplay) throw new InvalidOperationException("MH-47 donor has no status display");
            var clone = Object.Instantiate(parameters.StatusDisplay, holder.transform, false);
            clone.name = "StatusDisplay_MH47";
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
            // Every pixel belongs to one part only.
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

            var live = new List<PartStatusDisplay>();
            void Show(string name)
            {
                string native = Donor.Native(name);
                var match = old.FirstOrDefault(d => d != null && d.partImage && d.partImage.name == native);
                var image = Layer(name, masks[name], false, template.partImage.color, template.partImage.material);
                live.Add(new PartStatusDisplay { partImage = image, redStatusThreshold = (match ?? template).redStatusThreshold });
            }
            foreach (var s in old) if (s != null && s.partImage) s.partImage.gameObject.SetActive(false);
            foreach (var hub in new[] { "hub_F", "hub_A" })
            {
                var centre = RigFrames.Row("MH47_Spin_" + hub[4]).pivot;
                float cx = centre.x * Scale + W * .5f, cy = centre.z * Scale + Row0;
                for (int i = 0; i < W * H; i++)
                    if ((new Vector2(i % W + .5f, i / W + .5f) - new Vector2(cx, cy)).sqrMagnitude > Head * Head * Scale * Scale) masks[hub][i] = false;
            }
            background.sprite = Create("outline", Union(Front), true);
            background.preserveAspect = true;
            foreach (var (part, half, sides) in Slim)
                for (int i = 0; i < W * H; i++)
                {
                    float x = i % W + .5f - W * .5f;
                    if (!masks[part][i] || Mathf.Abs(x) <= half * Scale) continue;
                    masks[part][i] = false;
                    if (sides != null) masks[sides + (x < 0f ? "L" : "R")][i] = true;
                }
            Share(Front);
            foreach (var name in Front)
            {
                int own = masks[name].Count(x => x);
                if (own < Least) Log.Error($"status display: {name} shows {own} pixels, {Least} needed");
            }
            foreach (var name in Front.Reverse()) Show(name);
            if (live.Count != masks.Count) throw new InvalidOperationException($"MH-47 status display shows {live.Count} of {masks.Count} parts");
            Fields.Set(status, "statusDisplays", live);
            EngineMarks.Add(status, masks, W, H, Scale, Row0);
            Failures(status);
        }
    }
}
