// HC77ConfigSchema: validates a parsed HC77.runtime.json against the JSON schema the design ships
// (design.json functional.runtime.config_schema, $id hc77.runtime/config.schema.json, embedded as Config/hc77.runtime.schema.json
// by tools/export_config.py). Supports exactly the keywords that schema uses: type (string or list), properties, required,
// additionalProperties (bool), items, minItems, maxItems, minimum, enum, const, pattern, if / then (properties + const).
// No Unity or game types (tested offline, rounds/R2/runtime/config-test).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace HC77Runtime
{
    public static class HC77ConfigSchema
    {
        /// <summary>Validate <paramref name="value"/> against <paramref name="schema"/>; returns the list of problems (empty = valid).</summary>
        public static List<string> Validate(object schema, object value)
        {
            var errors = new List<string>();
            Check(schema as Dictionary<string, object>, value, "$", errors);
            return errors;
        }

        /// <summary>True when <paramref name="value"/> passes <paramref name="schema"/> without collecting messages.</summary>
        static bool Passes(Dictionary<string, object> schema, object value)
        {
            var e = new List<string>();
            Check(schema, value, "$", e);
            return e.Count == 0;
        }

        static void Check(Dictionary<string, object> s, object v, string path, List<string> errors)
        {
            if (s == null) return;

            if (s.TryGetValue("type", out var t))
            {
                bool ok = false;
                if (t is string ts) ok = IsType(v, ts);
                else if (t is List<object> tl) foreach (var x in tl) if (x is string xs && IsType(v, xs)) { ok = true; break; }
                if (!ok) { errors.Add($"{path}: expected {Describe(t)}, got {TypeName(v)}"); return; }
            }

            if (s.TryGetValue("const", out var c) && !JsonEquals(c, v))
                errors.Add($"{path}: must equal {Show(c)}");

            if (s.TryGetValue("enum", out var en) && en is List<object> el)
            {
                bool hit = false;
                foreach (var x in el) if (JsonEquals(x, v)) { hit = true; break; }
                if (!hit) errors.Add($"{path}: {Show(v)} not in enum");
            }

            if (v is double num && s.TryGetValue("minimum", out var mn) && mn is double min && num < min)
                errors.Add($"{path}: {num.ToString(CultureInfo.InvariantCulture)} < minimum {min.ToString(CultureInfo.InvariantCulture)}");

            if (v is string str && s.TryGetValue("pattern", out var pt) && pt is string pat)
            {
                try { if (!Regex.IsMatch(str, pat)) errors.Add($"{path}: '{str}' does not match {pat}"); }
                catch (ArgumentException) { errors.Add($"{path}: schema pattern {pat} invalid"); }
            }

            if (v is List<object> arr)
            {
                if (s.TryGetValue("minItems", out var mi) && mi is double minI && arr.Count < minI) errors.Add($"{path}: {arr.Count} items < minItems {minI}");
                if (s.TryGetValue("maxItems", out var ma) && ma is double maxI && arr.Count > maxI) errors.Add($"{path}: {arr.Count} items > maxItems {maxI}");
                if (s.TryGetValue("items", out var it) && it is Dictionary<string, object> its)
                    for (int k = 0; k < arr.Count; k++) Check(its, arr[k], path + "[" + k + "]", errors);
            }

            if (v is Dictionary<string, object> obj)
            {
                var props = s.TryGetValue("properties", out var p) ? p as Dictionary<string, object> : null;
                if (s.TryGetValue("required", out var rq) && rq is List<object> req)
                    foreach (var r in req) if (r is string rs && !obj.ContainsKey(rs)) errors.Add($"{path}: missing required '{rs}'");
                if (props != null)
                    foreach (var kv in obj)
                        if (props.TryGetValue(kv.Key, out var ps)) Check(ps as Dictionary<string, object>, kv.Value, path + "." + kv.Key, errors);
                if (s.TryGetValue("additionalProperties", out var ap) && ap is bool apb && !apb)
                    foreach (var k in obj.Keys) if (props == null || !props.ContainsKey(k)) errors.Add($"{path}: unknown key '{k}'");
            }

            if (s.TryGetValue("if", out var iff) && iff is Dictionary<string, object> ifs && s.TryGetValue("then", out var th)
                && th is Dictionary<string, object> ths && Passes(ifs, v))
                Check(ths, v, path, errors);
        }

        static bool IsType(object v, string t)
        {
            switch (t)
            {
                case "object": return v is Dictionary<string, object>;
                case "array": return v is List<object>;
                case "string": return v is string;
                case "boolean": return v is bool;
                case "null": return v == null;
                case "number": return v is double;
                case "integer": return v is double d && Math.Abs(d - Math.Round(d)) < 1e-9;
                default: return false;
            }
        }

        static bool JsonEquals(object a, object b)
        {
            if (a == null || b == null) return a == null && b == null;
            if (a is double da && b is double db) return da == db;
            if (a is string || a is bool) return a.Equals(b);
            return false; // the schema compares scalars only
        }

        static string TypeName(object v) =>
            v == null ? "null" : v is Dictionary<string, object> ? "object" : v is List<object> ? "array" : v is string ? "string"
            : v is bool ? "boolean" : v is double ? "number" : v.GetType().Name;

        static string Describe(object t) => t is List<object> l ? string.Join("|", l) : Convert.ToString(t, CultureInfo.InvariantCulture);
        static string Show(object v) => v is string s ? "'" + s + "'" : v is double d ? d.ToString(CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "null";
    }
}
