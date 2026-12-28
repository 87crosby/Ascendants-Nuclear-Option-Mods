using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mi26
{
    // Tracks every hit-bearing Mi-26T2 subsystem for the EICAS annunciators (groups by GameObject name:
    // native names for repurposed parts, art names for clones). Left screens follow FlightDeck (cockpit_R);
    // right screens also require the NoseBay avionics (cockpit_F).
    internal sealed class CockpitCondition
    {
        internal enum Severity { Clear, Damaged, Low, Offline, Lost }

        enum Group
        {
            Cabin, Canopy, NoseEO, Avionics, Vitebsk,
            FuelL, FuelR, EngineL, EngineR, IntakeL, IntakeR,
            Rotor, ClamL, ClamR, Tail, Fin, Airframe, Ramp, TailRotor, Gear
        }

        static readonly string[] Labels =
        {
            "CABIN", "GLAZING", "RADAR/EO", "AVIONICS", "VITEBSK",
            "FUEL L", "FUEL R", "ENGINE L", "ENGINE R", "INTAKE L", "INTAKE R",
            "ROTOR", "CLAM L", "CLAM R", "BOOM", "FIN", "AIRFRAME", "RAMP", "TAIL ROT", "GEAR"
        };

        static readonly string[] Suffix = { "", " DMG", " LOW", " OFF", " LOST" };
        const float DamageAt = 88f, LowAt = 30f;

        readonly UnitPart[] parts;
        readonly Group[] groups;
        readonly Severity[] levels = new Severity[Labels.Length];
        readonly float[] lowest = new float[Labels.Length];
        readonly int[] ordered = new int[Labels.Length];
        readonly UnitPart cabinPart, avionicsPart;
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
                if (part.name == "cockpit_F") avionicsPart = part;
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
                case "nose": case "Radome": return Group.NoseEO;
                case "cockpit_F": return Group.Avionics;
                case "wingtip_L": case "wingtip_R": return Group.Vitebsk;
                case "weaponbay_L": return Group.FuelL;
                case "weaponbay_R": return Group.FuelR;
                case "engine_L": case "exhaust_L": return Group.EngineL;
                case "engine_R": case "exhaust_R": return Group.EngineR;
                case "intake_L": return Group.IntakeL;
                case "intake_R": return Group.IntakeR;
                case "rotorhub": case "GearboxFairing": return Group.Rotor;
                case "wing_L": return Group.ClamL;
                case "wing_R": return Group.ClamR;
                case "Ramp": return Group.Ramp;
                case "tail_F": case "TailBoomMid": case "tail_R": case "elevator_L": case "elevator_R": case "TailSkid": return Group.Tail;
                case "tailfin": case "FinTip": return Group.Fin;
                case "tailrotor": return Group.TailRotor;
                case "shoulder_L": case "shoulder_R": case "NoseGear": return Group.Gear;
                default: return Group.Airframe;
            }
        }

        static bool Online(UnitPart station) => station && !station.IsDetached() && station.hitPoints > LowAt;

        internal void Read()
        {
            LeftOnline = Online(cabinPart);
            RightOnline = LeftOnline && (!avionicsPart || Online(avionicsPart));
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
                    severity = (groups[i] == Group.Cabin || groups[i] == Group.Avionics || groups[i] == Group.Vitebsk)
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

        internal bool Critical(int index) => levels[ordered[index]] >= Severity.Low;
        internal string Legend(int index) => Labels[ordered[index]] + Suffix[(int)levels[ordered[index]]];
    }
}
