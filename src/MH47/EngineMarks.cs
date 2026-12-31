using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

namespace MH47
{
    // Red engine and rotor marks of the damage display. The game lights a mark when its name is the message that the engine reports. The marks come with the
    // stock display this one was made from: on some stock aircraft the names differ from the messages, so that no mark ever lights, and they lie where the
    // stock aircraft has its engines. The game also listens to one engine per part only, so that some engines of large aircraft fail without a word. This listens
    // to all of them and gives every message a mark of that name, on the engine that reports it. The same file is used by all aircraft.
    public sealed class EngineMarks : MonoBehaviour
    {
        // Kept in public fields because the game copies the display for every flight.
        public string[] parts = new string[0];
        public Vector4[] boxes = new Vector4[0];          // left, bottom, right, top of each part in pixels of the drawing
        public float width, height, scale, row;           // size of the drawing, pixels per metre, pixel row of the aircraft's origin
        public bool nozzles;                              // several engines side by side on parts that lie behind each other: mark them at their nozzles

        sealed class Call { public string text; public List<Component> from = new List<Component>(); public GameObject mark; public Vector2 at, size; public bool root, copy; }

        internal static EngineMarks Add(StatusDisplay status, Dictionary<string, bool[]> masks, int w, int h, float scale, float row)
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
            return marks;
        }

        void LateUpdate()
        {
            var status = GetComponent<StatusDisplay>();
            var aircraft = status ? Read(status, "aircraft") as Aircraft : null;
            if (!aircraft) return;
            enabled = false;
            try { Arrange(status, aircraft); }
            catch (Exception e) { Debug.LogError("MH47 engine marks of the damage display: " + e); }
        }

        void Arrange(StatusDisplay status, Aircraft aircraft)
        {
            var list = (List<GameObject>)Read(status, "failureIndicators");
            var lookup = (Dictionary<string, GameObject>)Read(status, "failureIndicatorsLookup");
            var stock = list.Where(g => g && g.transform is RectTransform).ToList();
            if (stock.Count == 0) return;
            var reporters = (List<IReportDamage>)Read(status, "damageReporters");
            var hear = (Action<OnReportDamage>)Delegate.CreateDelegate(typeof(Action<OnReportDamage>), status,
                typeof(StatusDisplay).GetMethod("StatusDisplay_OnReportDamage", BindingFlags.Instance | BindingFlags.NonPublic));
            foreach (var part in aircraft.partLookup.Where(p => p).ToArray())
                foreach (var r in part.GetComponentsInChildren<IReportDamage>(true))
                    if (!reporters.Contains(r) && !string.IsNullOrEmpty(Read(r, "failureMessage") as string) && ((Component)r).GetComponentInParent<UnitPart>(true) is UnitPart owner && aircraft.partLookup.Contains(owner))
                    { r.onReportDamage += hear; reporters.Add(r); }        // the display itself lets go of them when it closes
            Apart(reporters.OfType<Component>().Where(c => c).Distinct(), aircraft.transform);
            var calls = new List<Call>();
            foreach (var c in reporters.OfType<Component>().Where(c => c).Distinct().ToArray())
            {
                var text = Read(c, "failureMessage") as string;
                if (string.IsNullOrEmpty(text) || Kind(text) == "" && !lookup.ContainsKey(text)) continue;
                var call = calls.Find(k => k.text == text);
                if (call == null) calls.Add(call = new Call { text = text });
                call.from.Add(c);
            }
            calls.RemoveAll(k => Kind(k.text) == "TAIL" && k.from.All(c => c is Behaviour b && !b.enabled));      // coaxial helicopters: the tail rotor of the stock one is switched off
            if (calls.Count == 0) return;

            // Where each one is, in pixels of the drawing.
            var home = (RectTransform)status.transform;
            float fit = Mathf.Min(home.rect.width / width, home.rect.height / height);
            var where = new Dictionary<Call, Vector3>();
            foreach (var k in calls)
            {
                k.root = k.from.All(c => c.gameObject == aircraft.gameObject);
                var sum = Vector3.zero;
                foreach (var c in k.from) sum += aircraft.transform.InverseTransformPoint((nozzles ? Nozzle(c) : c.transform).position);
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
                    var part = k.from[0].GetComponentInParent<UnitPart>(true); int n = part && !nozzles ? Array.IndexOf(parts, part.name) : -1;
                    if (nozzles) p.y += k.size.y * .5f / fit;                // ahead of the exhaust
                    if (n >= 0)
                    {
                        var b = boxes[n]; bool alone = !calls.Any(o => o != k && o.from[0].GetComponentInParent<UnitPart>(true) == part);
                        if (b.z - b.x <= .2f * width)                     // the engine or its nacelle, not a piece of fuselage with an engine in it
                        {
                            float wide = b.z - b.x, tall = b.w - b.y, inset = alone ? .3f * wide : 0f, y = (b.y + b.w) * .5f;
                            k.size.x = Mathf.Min(k.size.x, Mathf.Max(5f, wide * (alone ? .8f : .4f) * fit));
                            if (tall >= 4f * scale) k.size.y = Mathf.Min(k.size.y, tall * .85f * fit);      // the whole nacelle
                            else                                                                             // only the end of an engine that lies inside the fuselage
                            {
                                k.size.y = Mathf.Min(k.size.y, Mathf.Max(10f, 5f * scale * fit));
                                y = Mathf.Max(y, b.y + k.size.y * .5f / fit);
                            }
                            p = new Vector2(Mathf.Clamp(p.x, b.x + inset, b.z - inset), y);
                        }
                        else p = new Vector2(Mathf.Clamp(p.x, b.x, b.z), Mathf.Clamp(p.y, b.y, b.w));
                    }
                }
                if (kind == "TAIL")                       // beside the fin, and still on the tail
                {
                    k.size = Vector2.Min(k.size, new Vector2(12f, 34f)); var half = k.size * .5f / fit;
                    p.x = Mathf.Clamp(p.x, width * .5f - half.x, width * .5f + half.x);
                    if (boxes.Length > 0) p.y = Mathf.Max(p.y, boxes.Min(b => b.y) + half.y);
                }
                k.at = new Vector2(p.x - width * .5f, p.y - height * .5f) * fit;
            }
            var rows = calls.Where(k => !k.root && Kind(k.text) == "ENGINE").Select(k => (k, same: calls.Where(o => !o.root && Kind(o.text) == "ENGINE" && Mathf.Abs(where[o].z - where[k].z) < .3f).ToList()))
                .Select(t => (t.k, y: t.same.Average(o => o.at.y), tall: t.same.Min(o => o.size.y))).ToList();
            foreach (var t in rows) { t.k.at.y = t.y; t.k.size.y = t.tall; }                                 // engines side by side: marks side by side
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
                    {
                        if (Kind(k.text) == "ENGINE" && calls.Count(o => Kind(o.text) == "ENGINE") == 1) words.text = Regex.Replace(words.text, @"^(L|R)\s+", "");      // there is only one engine
                        float drop = 0f;
                        if (k.copy && Kind(k.text) == "ROTOR" && Mathf.Abs(k.at.x) < 2f)            // the mark of a rear rotor lies beside its own label: two short lines
                        { words.text = words.text.Replace(" ROTOR", "\nROTOR"); words.verticalOverflow = VerticalWrapMode.Overflow; drop = 9f; }
                        words.alignment = TextAnchor.MiddleCenter; words.horizontalOverflow = HorizontalWrapMode.Overflow; words.rectTransform.pivot = new Vector2(.5f, .5f);
                        float half = words.preferredWidth * .5f * Mathf.Abs(words.transform.lossyScale.x / home.lossyScale.x), x = home.rect.width * .5f - half - 3f;      // inside the box: its right edge is that of the screen
                        words.transform.position = home.TransformPoint(home.rect.center + new Vector2(port ? -x : x, y - drop));
                    }
                }
            }
            Debug.Log("MH47 damage display: " + string.Join(", ", calls.Select(k => $"{k.text} at {k.at.x:F0} {k.at.y:F0}{(k.copy ? " (added)" : "")}")));
        }

        // Two rotors that lie apart and report with the same words: each one gets words, and so a mark, of its own.
        static void Apart(IEnumerable<Component> all, Transform aircraft)
        {
            foreach (var same in all.GroupBy(c => Read(c, "failureMessage") as string).Where(g => !string.IsNullOrEmpty(g.Key) && Kind(g.Key) == "ROTOR").ToArray())
            {
                var at = same.ToDictionary(c => c, c => aircraft.InverseTransformPoint(c.transform.position));
                float wide = at.Values.Max(p => p.x) - at.Values.Min(p => p.x), tall = at.Values.Max(p => p.z) - at.Values.Min(p => p.z);
                if (Mathf.Max(wide, tall) < 3f) continue;                    // one rotor, or two on one shaft
                float x = at.Values.Average(p => p.x), z = at.Values.Average(p => p.z);
                foreach (var one in at)
                    Field(one.Key, "failureMessage").SetValue(one.Key, (wide > tall ? one.Value.x < x ? "LEFT" : "RIGHT" : one.Value.z > z ? "FRONT" : "REAR") + " ROTOR DAMAGE");
            }
        }

        static Transform Nozzle(Component engine)
        {
            var all = Read(engine, "nozzles") as Array;
            return all != null && all.Length > 0 && all.GetValue(0) is Component first && first && Read(first, "thrustTransform") is Transform at && at ? at : engine.transform;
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
        static string Short(string s) => Regex.Replace(s.ToUpperInvariant(), "DAMAGED?$", "DMG").Replace("LEFT", "L").Replace("RIGHT", "R").Replace("CENTER", "C").Replace("ENGINE", "ENG").Replace("FAILURE", "FAIL");
        static object Read(object o, string name) => Field(o, name)?.GetValue(o);
        static FieldInfo Field(object o, string name)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var f = t.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (f != null) return f;
            }
            return null;
        }
    }
}
