namespace AH1Z
{
    internal enum Page : byte { Flight, Engine, Map, Target, Weapons, Systems, Comm, Video, Hover, Controls, Auxiliary }

    // What a key on the frame, or the label beside it on the glass, does.
    internal enum Touch : byte
    {
        None, Flight, Engine, Map, Target, Weapons, Systems, Comm, Video, Hover, Controls,
        Dimmer, Brighter, RangeDown, RangeUp, WeaponPrev, WeaponNext, Counter, Reset, Hold, NavLights, Standby
    }

    // Plain values for the pages. One object is filled on the main thread and then
    // belongs to the drawing until that has been collected.
    internal sealed class Readings
    {
        internal struct Engine { internal bool gone, failed, off, damaged; internal float gas, torque, tgt, flow; }
        internal struct Mark
        {
            internal float x, z, heading, weapon;
            internal Kind kind;
            internal bool stale, selected;
            internal string name;
        }
        internal enum Kind : byte { Base, Field, Waypoint, Friend, Air, Missile, Ship, Ground }
        internal struct Target { internal string name; internal float bearing, range; internal bool fresh; }
        internal struct Counter { internal string name; internal int left; internal bool active; }

        internal bool imperial;
        internal string clock = "--:--";
        internal float heading, pitch, sine, cosine = 1, speed, agl, msl, climb, ground, ahead, right, wind, windFrom, track, g = 1;
        internal float main, tail, nr;
        internal readonly Engine[] engines = new Engine[2];
        internal float fuel, fuelKg, fuelMax, flow, endurance;
        internal bool leak;
        internal readonly float[] cells = new float[3], capacity = new float[3];
        internal readonly bool[] leaking = new bool[3];
        internal bool standby, hoverHold, navLights, armed, landing;
        internal float collective, cyclicX, cyclicY, pedal;
        internal int camW, camH;
        internal float mapRange = 10000;
        internal Page page;
        internal Touch hot;

        // Damage: one level for each group of CockpitCondition, one state for each zone of the plan view.
        internal readonly byte[] levels = new byte[CockpitCondition.Groups];
        internal readonly byte[] zones = new byte[10];
        internal readonly string[] faults = new string[8];
        internal readonly bool[] severe = new bool[8];
        internal int faultCount;

        // Pylons from port to starboard with the gun in the middle. Rounds are -1
        // for an empty station and -2 for one that has left the aircraft.
        internal string[] stores;
        internal int[] rounds;
        internal int selected;
        internal string weapon;
        internal int weaponLeft;
        internal float weaponRange;
        internal readonly Counter[] counters = new Counter[3];
        internal int counterCount;

        internal bool radarFitted, radarOn, jammed;
        internal readonly Target[] targets = new Target[6];
        internal int targetCount, targetTotal;
        internal readonly Mark[] marks = new Mark[160];
        internal int markCount, friends, hostiles;
        internal readonly float[] threat = new float[6], threatRange = new float[6];
        internal int threats, missiles;
    }
}
