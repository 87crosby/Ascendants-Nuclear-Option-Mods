using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

namespace AH1Z
{
    // Red engine and rotor marks of the damage display. The game lights a mark when its name is the message that the engine reports. The marks come with the
    // stock display this one was made from: on some stock aircraft the names differ from the messages, so that no mark ever lights, and they lie where the
    // stock aircraft has its engines. This gives every message a mark of that name, on the engine that reports it. The same file is used by all aircraft.
    public sealed class EngineMarks : MonoBehaviour
    {
        // Kept in public fields because the game copies the display for every flight.
        public string[] parts = new string[0];
        public Vector4[] boxes = new Vector4[0];          // left, bottom, right, top of each part in pixels of the drawing
        public float width, height, scale, row;           // size of the drawing, pixels per metre, pixel row of the aircraft's origin

        sealed class Call { public string text; public List<Component> from = new List<Component>(); public GameObject mark; public Vector2 at, size; public bool root, copy, small; }

        internal static void Add(StatusDisplay status, Dictionary<string, bool[]> masks, int w, int h, float scale, float row)
        {
            var marks = status.gameObject.AddComponent<EngineMarks>();
            marks.width = w; marks.height = h; marks.scale = scale; marks.row = row;
            var names = new List<string>(); var found = new List<Vector4>();
            if (masks != null) foreach (var part in masks)
            {
                int x0 = w, x1 = -1, y0 = h, y1 = -1;
                for (int i = 0; i < part.Value.Length; i++)
                    if (part.Value[i]) { int x = i % w, y = i / w; if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
                if (x1 >= 0) { names.Add(part.Key); found.Add(new Vector4(x0, y0, x1 + 1, y1 + 1)); }
            }
            marks.parts = names.ToArray(); marks.boxes = found.ToArray();
        }

        void LateUpdate()
        {
            var status = GetComponent<StatusDisplay>();
            var aircraft = status ? Read(status, "aircraft") as Aircraft : null;
            if (!aircraft) return;
            enabled = false;
            try { Arrange(status, aircraft); }
            catch (Exception e) { Debug.LogError("AH1Z engine marks of the damage display: " + e); }
        }

        void Arrange(StatusDisplay status, Aircraft aircraft)
        {
            var list = (List<GameObject>)Read(status, "failureIndicators");
            var lookup = (Dictionary<string, GameObject>)Read(status, "failureIndicatorsLookup");
            var stock = list.Where(g => g && g.transform is RectTransform).ToList();
            if (stock.Count == 0) return;
            var calls = new List<Call>();
            foreach (var c in ((List<IReportDamage>)Read(status, "damageReporters")).OfType<Component>().Where(c => c).Distinct())
            {
                var text = Read(c, "failureMessage") as string;
                if (string.IsNullOrEmpty(text) || Kind(text) == "" && !lookup.ContainsKey(text)) continue;
                var call = calls.Find(k => k.text == text);
                if (call == null) calls.Add(call = new Call { text = text });
                call.from.Add(c);
            }
            if (calls.Count == 0) return;

            // Where each one is, in pixels of the drawing.
            var home = (RectTransform)status.transform;
            float fit = Mathf.Min(home.rect.width / width, home.rect.height / height);
            var where = new Dictionary<Call, Vector3>();
            foreach (var k in calls)
            {
                k.root = k.from.All(c => c.gameObject == aircraft.gameObject);
                var sum = Vector3.zero;
                foreach (var c in k.from) sum += aircraft.transform.InverseTransformPoint(c.transform.position);
                where[k] = sum / k.from.Count;
            }
            foreach (var k in calls.Where(k => k.root))
            {
                // The left engine of some aircraft is a component of the aircraft itself: it lies opposite the right one.
                var other = calls.Find(o => !o.root && Kind(o.text) == Kind(k.text) && Side(o.text) != "" && Side(k.text) != "" && Side(o.text) != Side(k.text));
                if (other != null) { var q = where[other]; where[k] = new Vector3(-q.x, q.y, q.z); k.root = false; }
            }

            // Which mark each one gets: its own name, the same meaning, a spare one of the same kind and side, or a copy.
            var used = new HashSet<GameObject>();
            foreach (var k in calls) if (lookup.TryGetValue(k.text, out var g) && g) { k.mark = g; used.Add(g); }
            foreach (var k in calls.Where(k => !k.mark)) Take(k, stock.Find(g => !used.Contains(g) && Key(g.name) == Key(k.text)), used);
            foreach (var k in calls.Where(k => !k.mark && !k.root))
                Take(k, stock.Find(g => !used.Contains(g) && Kind(g.name) == Kind(k.text) && Sign(((RectTransform)g.transform).anchoredPosition.x, 4f) == Sign(where[k].x, .3f)), used);
            foreach (var k in calls.Where(k => !k.mark))
            {
                var model = stock.Find(g => Kind(g.name) == Kind(k.text)) ?? stock.Find(g => Kind(g.name) == "ENGINE") ?? stock[0];
                k.mark = Instantiate(model, home, false); k.copy = true; list.Add(k.mark);
            }

            // Place and size.
            foreach (var k in calls)
            {
                var rt = (RectTransform)k.mark.transform; var kind = Kind(k.text);
                k.size = new Vector2(Mathf.Abs(rt.sizeDelta.x * rt.localScale.x), Mathf.Abs(rt.sizeDelta.y * rt.localScale.y));
                if (k.root) { k.at = rt.anchoredPosition; continue; }
                var q = where[k]; var p = new Vector2(width * .5f + q.x * scale, row + q.z * scale);
                if (kind == "ENGINE" || kind == "FAN")
                {
                    k.size = Vector2.Min(k.size, new Vector2(Mathf.Max(5f, 1.4f * scale * fit), Mathf.Max(10f, 6f * scale * fit)));
                    var part = k.from[0].GetComponentInParent<UnitPart>(true); int n = part ? Array.IndexOf(parts, part.name) : -1;
                    if (n >= 0)
                    {
                        var b = boxes[n]; bool alone = !calls.Any(o => o != k && o.from[0].GetComponentInParent<UnitPart>(true) == part);
                        if (b.z - b.x <= .2f * width)                     // the engine or its nacelle, not a piece of fuselage with an engine in it
                        {
                            k.small = true; p = new Vector2(alone ? (b.x + b.z) * .5f : Mathf.Clamp(p.x, b.x, b.z), (b.y + b.w) * .5f);
                            k.size = Vector2.Min(k.size, new Vector2(Mathf.Max(5f, (b.z - b.x) * (alone ? .8f : .4f) * fit), Mathf.Max(10f, (b.w - b.y) * .85f * fit)));
                        }
                        else p = new Vector2(Mathf.Clamp(p.x, b.x, b.z), Mathf.Clamp(p.y, b.y, b.w));
                    }
                }
                k.at = new Vector2(p.x - width * .5f, p.y - height * .5f) * fit;
            }
            foreach (var k in calls.Where(k => Kind(k.text) == "ENGINE"))
                foreach (var o in calls.Where(o => o != k && Kind(o.text) == "ENGINE" && Mathf.Abs(o.at.y - k.at.y) < k.size.y))
                    k.size.x = Mathf.Min(k.size.x, Mathf.Max(4f, Mathf.Abs(o.at.x - k.at.x) * .75f));

            // Labels stay where the stock display has them, unless the number of engines is a different one.
            bool relabel = calls.Any(k => k.copy) || stock.Any(g => Kind(g.name) == "ENGINE" && !used.Contains(g));
            var labels = new Dictionary<Transform, Vector3>();
            foreach (var k in calls) foreach (Transform t in k.mark.transform) labels[t] = t.position;
            foreach (var k in calls)
            {
                var rt = (RectTransform)k.mark.transform;
                if (rt.parent != home) rt.SetParent(home, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(.5f, .5f);
                rt.anchoredPosition = k.at;
                rt.sizeDelta = new Vector2(k.size.x / Mathf.Abs(rt.localScale.x), k.size.y / Mathf.Abs(rt.localScale.y));
                foreach (Transform t in rt) if (labels.TryGetValue(t, out var stay)) t.position = stay;
                if (k.mark.name != k.text) { lookup.Remove(k.mark.name); k.mark.name = k.text; }
                lookup[k.text] = k.mark;
                k.mark.transform.SetAsLastSibling();
                if (k.copy) k.mark.SetActive(false);
                foreach (var words in k.mark.GetComponentsInChildren<Text>(true)) if (Key(words.text) != Key(k.text)) words.text = Short(k.text);
            }
            if (relabel)
            {
                int left = 0, right = 0;
                foreach (var k in calls.Where(k => !k.root && (Kind(k.text) == "ENGINE" || k.copy)).OrderByDescending(k => k.at.y).ThenBy(k => Mathf.Abs(k.at.x)))
                {
                    bool port = k.at.x < -2f; float y = -76f - 16f * (port ? left++ : right++);
                    foreach (var words in k.mark.GetComponentsInChildren<Text>(true))
                        words.transform.position = home.TransformPoint(home.rect.center + new Vector2(port ? -106f : 106f, y));
                }
            }
            Debug.Log("AH1Z damage display: " + string.Join(", ", calls.Select(k => $"{k.text} at {k.at.x:F0} {k.at.y:F0}{(k.copy ? " (added)" : "")}")));
        }

        static void Take(Call k, GameObject mark, HashSet<GameObject> used) { if (mark) { k.mark = mark; used.Add(mark); } }
        static int Sign(float x, float dead) => x < -dead ? -1 : x > dead ? 1 : 0;
        static string Kind(string s)
        {
            s = s.ToUpperInvariant();
            return s.Contains("ROTOR") ? (s.Contains("TAIL") ? "TAIL" : "ROTOR") : s.Contains("FAN") ? "FAN" : s.Contains("ENG") ? "ENGINE" : "";
        }
        static string Side(string s) => Regex.IsMatch(s, @"\b(LEFT|L|FL|RL)\b", RegexOptions.IgnoreCase) ? "L" : Regex.IsMatch(s, @"\b(RIGHT|R|FR|RR)\b", RegexOptions.IgnoreCase) ? "R" : "";
        static string Key(string s) => Kind(s) + Side(s) + (Regex.IsMatch(s, @"\b(FRONT|FL|FR)\b", RegexOptions.IgnoreCase) ? "F" : Regex.IsMatch(s, @"\b(REAR|RL|RR)\b", RegexOptions.IgnoreCase) ? "A" : "") + Regex.Match(s, @"\d+").Value;
        static string Short(string s) => s.ToUpperInvariant().Replace("LEFT", "L").Replace("RIGHT", "R").Replace("CENTER", "C").Replace("ENGINE", "ENG").Replace("FAILURE", "FAIL");
        static object Read(object o, string name)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f.GetValue(o);
            }
            return null;
        }
    }
}
