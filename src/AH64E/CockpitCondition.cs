using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Zone=AH64E.InstrumentPanel.Zone;

namespace AH64E
{
    // Tracks every hit-bearing AH-64E subsystem for the pilot's displays.
    // Left MFD follows the titanium Cabin tub (cockpit_R); Right MFD also requires
    // the forward avionics NoseBay (cockpit_F) to stay online.
    internal sealed class CockpitCondition
    {
        // Critical, Offline and Out name parts that are still there: shot to pieces, a dead station, a stopped machine.
        internal enum Severity { Clear, Damaged, Critical, Offline, Out, Lost }

        enum Group
        {
            Cabin, Canopy, Nose, Avionics, Chin,
            FuelL, FuelR, EngineL, EngineR, IntakeL, IntakeR, BayL, BayR,
            Rotor, AntiTorque, WingL, WingR, Tail, Fin, Airframe
        }

        static readonly string[] Labels =
        {
            "PILOT STA", "CANOPY", "SENSORS", "GUNNER STA", "GUN",
            "AFT BAY L", "AFT BAY R", "ENGINE 1", "ENGINE 2", "INTAKE 1", "INTAKE 2", "AVN BAY L", "AVN BAY R",
            "MAIN ROTOR", "TAIL ROTOR", "WING L", "WING R", "TAIL BOOM", "FIN", "AIRFRAME"
        };
        // Groups that the pages ask for by name.
        internal const int Groups = 20, Sensors = (int)Group.Nose, Gun = (int)Group.Chin, AftBayR = (int)Group.FuelR, Engine1 = (int)Group.EngineL, Engine2 = (int)Group.EngineR, AvionicsL = (int)Group.BayL,
            AvionicsR = (int)Group.BayR, MainRotor = (int)Group.Rotor, TailRotor = (int)Group.AntiTorque, TailBoom = (int)Group.Tail, Structure = (int)Group.Airframe;

        // The part of the plan view each group colours.
        static readonly Zone[] Plan =
        {
            Zone.Cabin, Zone.Cabin, Zone.Nose, Zone.Nose, Zone.Nose,
            Zone.SideL, Zone.SideR, Zone.EngineL, Zone.EngineR, Zone.EngineL,
            Zone.EngineR, Zone.SideL, Zone.SideR, Zone.Rotor, Zone.Fin, Zone.SideL, Zone.SideR,
            Zone.Tail, Zone.Fin, Zone.Body
        };
        static readonly string[] Suffix = { "", " DMG", " CRIT", " OFF", " OUT", " LOST" };
        const float DamageAt = 88f, CriticalAt = 30f;

        // The game stops these for good when one of their parts falls below half its points. IsOperable also asks for fuel.
        static readonly FieldInfo Operable = typeof(TurbineEngine).GetField("operable", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo Inoperable = typeof(DuctedFan).GetField("inoperable", BindingFlags.NonPublic | BindingFlags.Instance);

        readonly UnitPart[] parts;
        readonly Group[] groups;
        readonly Severity[] levels = new Severity[Labels.Length];
        readonly float[] lowest = new float[Labels.Length];
        readonly int[] ordered = new int[Labels.Length];
        readonly UnitPart cabinPart, avionicsPart;
        readonly TurbineEngine engineL, engineR;
        readonly DuctedFan tailRotor;
        readonly List<(SwashRotor[] blades, float fullLength)> disks = new List<(SwashRotor[], float)>(2);

        internal int Count { get; private set; }
        internal bool LeftOnline { get; private set; }
        internal bool RightOnline { get; private set; }

        internal CockpitCondition(Aircraft aircraft, List<UnitPart> nativeParts, RotorShaft[] shafts, TurbineEngine[] turbines, DuctedFan tail)
        {
            engineL = Array.Find(turbines, t => t && t.name == "engine_L");
            engineR = Array.Find(turbines, t => t && t.name == "engine_R");
            tailRotor = tail;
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
                case "nose": return Group.Nose;
                case "cockpit_F": return Group.Avionics;
                case "turretMount": return Group.Chin;
                case "weaponbay_L": return Group.FuelL;
                case "weaponbay_R": return Group.FuelR;
                case "engine_L": case "exhaust_L": return Group.EngineL;
                case "engine_R": case "exhaust_R": return Group.EngineR;
                case "intake_L": return Group.IntakeL;
                case "intake_R": return Group.IntakeR;
                case "shoulder_L": return Group.BayL;
                case "shoulder_R": return Group.BayR;
                case "tailrotor": return Group.AntiTorque;
                case "rotorhub": return Group.Rotor;
                case "wing_L": case "wingtip_L": return Group.WingL;
                case "wing_R": case "wingtip_R": return Group.WingR;
                case "tail_F": case "tail_R": case "elevator_L": case "elevator_R": return Group.Tail;
                case "tailfin": return Group.Fin;
                default: return Group.Airframe;
            }
        }

        static bool Online(UnitPart station) => station && !station.IsDetached() && station.hitPoints > CriticalAt;

        static Severity Grade(Group group, float hp, bool lost)
        {
            if (lost) return Severity.Lost;
            if (hp > DamageAt) return Severity.Clear;
            if (hp > CriticalAt) return Severity.Damaged;
            return group == Group.Cabin || group == Group.Avionics || group == Group.Chin ? Severity.Offline : Severity.Critical;
        }

        // A machine that no longer runs is worse than its own parts look. A lost one stays lost.
        void Stop(Group group)
        {
            int g = (int)group;
            if (levels[g] >= Severity.Out) return;
            levels[g] = Severity.Out;
            lowest[g] = 0f;
        }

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
                var severity = Grade(groups[i], hp, !part || part.IsDetached());
                if (severity > levels[g] || (severity == levels[g] && hp < lowest[g]))
                {
                    levels[g] = severity;
                    lowest[g] = hp;
                }
            }

            if (engineL && Operable?.GetValue(engineL) is false) Stop(Group.EngineL);
            if (engineR && Operable?.GetValue(engineR) is false) Stop(Group.EngineR);
            if (tailRotor && Inoperable?.GetValue(tailRotor) is true) Stop(Group.AntiTorque);

            // Blade strikes shorten SwashRotor spans without necessarily damaging rotorhub.
            int rotor = (int)Group.Rotor;
            foreach (var disk in disks)
            {
                if (disk.fullLength <= 0 || levels[rotor] >= Severity.Critical) continue;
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

        // Levels, plan view colours and the worst faults, first the most severe.
        internal void Survey(Readings a)
        {
            Array.Clear(a.zones, 0, a.zones.Length);
            for (int g = 0; g < levels.Length; g++)
            {
                var level = levels[g];
                a.levels[g] = (byte)level;
                if (level == Severity.Clear) continue;
                int zone = (int)Plan[g];
                a.zones[zone] = Math.Max(a.zones[zone], (byte)(level == Severity.Damaged ? 1 : 2));
            }
            a.faultCount = Math.Min(Count, a.faults.Length);
            for (int i = 0; i < a.faultCount; i++) { a.faults[i] = Legend(i); a.severe[i] = Critical(i); }
        }

        internal bool Critical(int index) => levels[ordered[index]] >= Severity.Critical;
        internal string Legend(int index) => Labels[ordered[index]] + Suffix[(int)levels[ordered[index]]];
    }
}
