using System;
using System.Collections.Generic;
using UnityEngine;
using Zone=Z21.InstrumentPanel.Zone;

namespace Z21
{
    // Tracks every hit-bearing Z-21 subsystem for the dual cockpit MFDs.
    // Left MFD follows the titanium Cabin tub (cockpit_R); Right MFD also requires
    // the forward avionics NoseBay (cockpit_F) and one of the two cheek bays to stay online.
    internal sealed class CockpitCondition
    {
        internal enum Severity { Clear, Damaged, Low, Offline, Lost }

        enum Group
        {
            Cabin, Canopy, Nose, Avionics, Chin,
            FuelL, FuelR, EngineL, EngineR, IntakeL, IntakeR,
            Rotor, AntiTorque, WingL, WingR, Tail, Fin, Airframe
        }

        static readonly string[] Labels =
        {
            "CABIN", "CANOPY", "NOSE", "AVIONICS", "CHIN",
            "CHEEK L", "CHEEK R", "ENGINE L", "ENGINE R", "INTAKE L", "INTAKE R",
            "ROTOR", "TAIL RPM", "WING L", "WING R", "TAIL", "FIN", "AIRFRAME"
        };

        // The part of the plan view each group colours.
        static readonly Zone[] Plan =
        {
            Zone.Cabin, Zone.Cabin, Zone.Nose, Zone.Nose, Zone.Nose,
            Zone.SideL, Zone.SideR, Zone.EngineL, Zone.EngineR, Zone.EngineL,
            Zone.EngineR, Zone.Rotor, Zone.Fin, Zone.SideL, Zone.SideR,
            Zone.Tail, Zone.Fin, Zone.Body
        };
        static readonly string[] Suffix = { "", " DMG", " LOW", " OFF", " LOST" };
        const float DamageAt = 88f, LowAt = 30f;

        readonly UnitPart[] parts;
        readonly Group[] groups;
        readonly Severity[] levels = new Severity[Labels.Length];
        readonly float[] lowest = new float[Labels.Length];
        readonly int[] ordered = new int[Labels.Length];
        readonly UnitPart cabinPart, avionicsPart, cheekL, cheekR;
        readonly List<(SwashRotor[] blades, float fullLength)> disks = new List<(SwashRotor[], float)>(2);

        internal int Count { get; private set; }
        internal bool LeftOnline { get; private set; }
        internal bool RightOnline { get; private set; }

        internal CockpitCondition(Aircraft aircraft, List<UnitPart> nativeParts, RotorShaft[] shafts)
        {
            cabinPart = aircraft.cockpit;
            var unique = new HashSet<UnitPart>();
            var tracked = new List<UnitPart>(nativeParts.Count);
            foreach (var part in nativeParts)
            {
                if (!part || !unique.Add(part)) continue;
                // Skip retired donor placeholder parts (zero visual footprint)
                if (part.name == "shoulder_L" || part.name == "shoulder_R") continue;
                if (part.name == "cockpit_F") avionicsPart = part;
                if (part.name == "weaponbay_L") cheekL = part;
                if (part.name == "weaponbay_R") cheekR = part;
                tracked.Add(part);
            }
            parts = tracked.ToArray();
            groups = new Group[parts.Length];
            for (int i = 0; i < parts.Length; i++) groups[i] = FindGroup(parts[i]);
            if (shafts != null)
            {
                foreach (var shaft in shafts)
                {
                    if (!shaft) continue;
                    disks.Add((Fields.Get<SwashRotor[]>(shaft, "rotors"), Fields.Get<float>(shaft, "bladeLength")));
                }
            }
        }

        Group FindGroup(UnitPart part)
        {
            if (part == cabinPart) return Group.Cabin;
            switch (part.name)
            {
                case "canopyframe": return Group.Canopy;
                case "nose": return Group.Nose;
                case "cockpit_F": return Group.Avionics;
                case "turretMount": return Group.Chin;
                case "weaponbay_L": return Group.FuelL;
                case "weaponbay_R": return Group.FuelR;
                case "engine_L": case "exhaust_L": return Group.EngineL;
                case "engine_R": case "exhaust_R": return Group.EngineR;
                case "intake_L": return Group.IntakeL;
                case "intake_R": return Group.IntakeR;
                case "tailrotor": return Group.AntiTorque;
                case "rotorhub": return Group.Rotor;
                case "wing_L": case "wingtip_L": return Group.WingL;
                case "wing_R": case "wingtip_R": return Group.WingR;
                case "tail_F": case "tail_R": case "elevator_L": case "elevator_R": return Group.Tail;
                case "tailfin": return Group.Fin;
                default: return Group.Airframe;
            }
        }

        static bool Online(UnitPart station) => station && !station.IsDetached() && station.hitPoints > LowAt;

        internal void Read()
        {
            LeftOnline = Online(cabinPart);
            // Each cheek fairing carries fuel and half of the mission computers. One half is enough.
            RightOnline = LeftOnline && (!avionicsPart || Online(avionicsPart)) &&
                (!cheekL && !cheekR || Online(cheekL) || Online(cheekR));
            Array.Clear(levels, 0, levels.Length);
            Array.Fill(lowest, 100f);
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                int g = (int)groups[i];
                float hp = part ? part.hitPoints : 0f;
                Severity severity = Severity.Clear;
                if (!part || part.IsDetached()) severity = Severity.Lost;
                else if (hp <= LowAt)
                    severity = (groups[i] == Group.Cabin || groups[i] == Group.Avionics || groups[i] == Group.Chin)
                        ? Severity.Offline : Severity.Low;
                else if (hp <= DamageAt) severity = Severity.Damaged;
                if (severity > levels[g] || (severity == levels[g] && hp < lowest[g]))
                {
                    levels[g] = severity;
                    lowest[g] = hp;
                }
            }

            // Blade strikes shorten SwashRotor spans without necessarily damaging rotorhub.
            int rotor = (int)Group.Rotor;
            foreach (var disk in disks)
            {
                if (disk.fullLength <= 0 || levels[rotor] >= Severity.Low) continue;
                foreach (var blade in disk.blades)
                {
                    float span = blade ? blade.GetLength() : 0f;
                    if (span >= disk.fullLength - .01f) continue;
                    levels[rotor] = Severity.Damaged;
                    lowest[rotor] = Mathf.Min(lowest[rotor], 100f * span / disk.fullLength);
                }
            }

            Count = 0;
            for (int g = 0; g < levels.Length; g++)
            {
                if (levels[g] == Severity.Clear) continue;
                int at = Count++;
                while (at > 0)
                {
                    int previous = ordered[at - 1];
                    if (levels[previous] > levels[g] ||
                        (levels[previous] == levels[g] && lowest[previous] <= lowest[g])) break;
                    ordered[at] = previous;
                    at--;
                }
                ordered[at] = g;
            }
        }

        internal void Survey(ref Readings a)
        {
            Array.Clear(a.zones, 0, a.zones.Length);
            a.damaged = a.low = a.lost = 0;
            for (int g = 0; g < levels.Length; g++)
            {
                var level = levels[g];
                if (level == Severity.Clear) continue;
                if (level == Severity.Damaged) a.damaged++;
                else if (level == Severity.Low) a.low++;
                else a.lost++;
                int zone = (int)Plan[g];
                a.zones[zone] = Math.Max(a.zones[zone], (byte)(level == Severity.Damaged ? 1 : 2));
            }
        }

        internal bool Critical(int index) => levels[ordered[index]] >= Severity.Low;
        internal string Legend(int index) => Labels[ordered[index]] + Suffix[(int)levels[ordered[index]]];
    }
}
