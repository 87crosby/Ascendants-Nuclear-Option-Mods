using System.Collections.Generic;
using UnityEngine;

namespace AH64E
{
    // Rounds left on the gun and on each of the six stations, for the systems page.
    // Reads the game's own weapon objects on the main thread. A slow refresh finds
    // new objects after rearming, the counts themselves are read every time.
    internal sealed class PylonCount
    {
        const int Places = 7, Gun = 3;
        // Airframe numbers the points gun, inner left, inner right, outer left, outer right, tip left, tip right.
        // The page counts them from port to starboard.
        static readonly int[] Order = { 3, 2, 4, 1, 5, 0, 6 };
        readonly Aircraft aircraft;
        readonly List<Weapon>[] weapons = new List<Weapon>[Places];
        readonly Hardpoint[] points = new Hardpoint[Places];
        readonly string[] names = new string[Places];
        readonly int[] rounds = new int[Places];
        float refresh;

        internal PylonCount(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            for (int i = 0; i < Places; i++) weapons[i] = new List<Weapon>();
        }

        void Find()
        {
            for (int i = 0; i < Places; i++) { weapons[i].Clear(); points[i] = null; names[i] = null; }
            var sets = aircraft.weaponManager ? aircraft.weaponManager.hardpointSets : null;
            if (sets == null) return;
            foreach (var set in sets)
            {
                if (set?.hardpoints == null) continue;
                foreach (var point in set.hardpoints)
                {
                    if (point == null || !point.transform) continue;
                    int index = point.HardpointIndex;
                    if (index < 0 || index >= Order.Length) continue;
                    int at = Order[index];
                    points[at] = point;
                    if (point.BuiltInWeapons != null)
                        foreach (var w in point.BuiltInWeapons) if (w) weapons[at].Add(w);
                    foreach (var w in point.transform.GetComponentsInChildren<Weapon>(true))
                        if (!weapons[at].Contains(w)) weapons[at].Add(w);
                    names[at] = at == Gun ? "GUN" : Clean(set.mount.WeaponMount);
                }
            }
        }

        // The page alphabet holds plain capitals and figures only.
        static string Clean(WeaponMount mount)
        {
            if (!mount) return null;
            string text = mount.info ? mount.info.shortName : null;
            if (string.IsNullOrEmpty(text)) text = mount.info ? mount.info.weaponName : mount.mountName;
            if (string.IsNullOrEmpty(text)) return null;
            var kept = new System.Text.StringBuilder(8);
            foreach (char c in text.ToUpperInvariant())
            {
                if (kept.Length == 8) break;
                if (c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '-' || c == ' ' && kept.Length > 0) kept.Append(c);
            }
            return kept.ToString().TrimEnd();
        }

        internal void Read(ref Readings a)
        {
            if (Time.unscaledTime >= refresh)
            {
                refresh = Time.unscaledTime + 1.5f;
                Find();
            }
            var active = aircraft.weaponManager ? aircraft.weaponManager.currentWeaponStation : null;
            a.selected = 0;
            for (int i = 0; i < Places; i++)
            {
                var point = points[i];
                if (point == null || !point.part || point.part.IsDetached()) { rounds[i] = -2; continue; }
                int total = 0, found = 0;
                foreach (var w in weapons[i])
                {
                    if (!w) continue;
                    found++;
                    total += Mathf.Max(0, w.GetAmmoTotal());
                    if (active?.Weapons != null && active.Weapons.Contains(w)) a.selected |= 1 << i;
                }
                rounds[i] = found == 0 && (i == Gun || names[i] == null) ? -1 : total;
            }
            a.stores = names;
            a.rounds = rounds;
        }
    }
}
