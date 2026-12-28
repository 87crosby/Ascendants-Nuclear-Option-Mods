// HC77LoadoutLogic: pure offer rule of the loadout guard (patch #17, HardpointSet.SpawnMounts, HardpointSet.cs:35; lane runtime-A2,
// R3; MC-36 lead ruling L4) and the Armory-pending classification (ruling R2-L2).
//
// Offer rule (unchanged from MC36LoadoutGuard): a mount is offered by a set when it is one of the set's non-null weaponOptions
// (HardpointSet.cs:25): the same object, or the same non-empty jsonKey. An empty mount (null) is always allowed.
// R2-L2: pallet sets 6-9 and the long set 10 are built with 0 native options; their only options are Armory 1.3.0 keys
// (pallet mounts = the 9 rapid_dragon.module_classes[*].mount_key_prefix + "B1".."B4" bay suffix; the cargo mounts of
// armory.keys.hc77_cargo_mounts). A refused mount whose key is Armory-owned is logged as "Armory-pending" (the Armory ops add it to
// the set), never as a contract failure. Armory-owned = a pallet prefix + "B" + digits (whole-token match, S2-34), or any key in the
// aircraft's own namespace "<aircraft_key>_" (every custom HC-77 mount is an Armory item; the bundle ships none) [I]. No owned-name
// literal here (R3-rt code rule): the namespace comes from the config's aircraft_key.
using System;
using System.Collections.Generic;

namespace HC77Runtime.Logic
{
    public static class HC77LoadoutLogic
    {
        public enum Verdict { Allowed, Refused, RefusedArmoryPending }

        /// <summary>HC-77 R2a (lane S, review RV-10): the Armory mount-key namespace HC-77 flies, explicit (the HC-74 pallet / cargo mounts
        /// of Armory 1.3.x are shared, never renamed; = HC77Names.ArmoryMountPrefix). No fallback to the own namespace.</summary>
        public const string ArmoryNamespace = "HC74_";

        public sealed class Settings
        {
            /// <summary>Pallet mount key prefixes (config rapid_dragon.module_classes[*].mount_key_prefix; 9 in dc-1.7).</summary>
            public readonly List<string> PalletPrefixes = new List<string>();
            /// <summary>"&lt;aircraft_key&gt;_" (config aircraft_key), or null.</summary>
            public string OwnNamespace;
            /// <summary>HC-77 R1 (lane B): namespace of the Armory-owned mount keys = the common "&lt;KEY&gt;_" head of the
            /// rapid_dragon module_classes prefixes (HC74_ on both HC-74 and HC-77), else OwnNamespace.</summary>
            public string ArmoryNamespace = HC77LoadoutLogic.ArmoryNamespace;
            /// <summary>HC-77 R2a (RV-10): the common "&lt;KEY&gt;_" head of the config prefixes (null when none / mixed); must equal ArmoryNamespace.</summary>
            public string ArmoryNamespaceFromConfig;

            public static Settings From(HC77RuntimeConfig c)
            {
                var s = new Settings();
                if (c?.Raw == null) return s;
                if (!string.IsNullOrEmpty(c.AircraftKey)) s.OwnNamespace = c.AircraftKey + "_";
                foreach (var o in HC77A2Json.Objects(c.Raw, "rapid_dragon.module_classes"))
                    if (o.TryGetValue("mount_key_prefix", out var p) && p is string ps && ps.Length > 0 && !s.PalletPrefixes.Contains(ps))
                        s.PalletPrefixes.Add(ps);
                string head = null;
                foreach (var p in s.PalletPrefixes)
                {
                    int u = p.IndexOf('_');
                    string h = u > 0 ? p.Substring(0, u + 1) : null;
                    if (h == null || (head != null && head != h)) { head = null; break; }
                    head = h;
                }
                s.ArmoryNamespaceFromConfig = head;   // RV-10: recorded and tested; the namespace itself is the explicit constant
                return s;
            }
        }

        /// <summary>Offered: null mount, the same option object, or an option with the same non-empty key.</summary>
        public static bool IsOffered<T>(IList<T> options, T mount, Func<T, string> keyOf) where T : class
        {
            if (mount == null) return true;
            if (options == null) return false;
            string key = keyOf(mount);
            for (int i = 0; i < options.Count; i++)
            {
                var o = options[i];
                if (o == null) continue;
                if (ReferenceEquals(o, mount)) return true;
                if (!string.IsNullOrEmpty(key) && string.Equals(keyOf(o), key, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>True for an Armory-owned mount key (pallet prefix + B&lt;digits&gt;, or the own key namespace).</summary>
        public static bool IsArmoryPending(Settings s, string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (s.ArmoryNamespace != null && key.Length > s.ArmoryNamespace.Length && key.StartsWith(s.ArmoryNamespace, StringComparison.Ordinal)) return true;
            foreach (var p in s.PalletPrefixes)
            {
                if (!key.StartsWith(p, StringComparison.Ordinal)) continue;
                string rest = key.Substring(p.Length);
                if (rest.Length < 2 || rest[0] != 'B') continue;
                bool digits = true;
                for (int k = 1; k < rest.Length; k++) if (rest[k] < '0' || rest[k] > '9') { digits = false; break; }
                if (digits) return true;
            }
            return false;
        }

        /// <summary>Guard decision. <paramref name="runOriginal"/> false (an earlier prefix skipped): no action (Allowed).</summary>
        public static Verdict Decide<T>(Settings s, bool switchOn, bool owned, bool runOriginal, IList<T> options, T mount, Func<T, string> keyOf)
            where T : class
        {
            if (!runOriginal || !switchOn || !owned || mount == null) return Verdict.Allowed;
            if (IsOffered(options, mount, keyOf)) return Verdict.Allowed;
            return IsArmoryPending(s, keyOf(mount)) ? Verdict.RefusedArmoryPending : Verdict.Refused;
        }
    }
}
