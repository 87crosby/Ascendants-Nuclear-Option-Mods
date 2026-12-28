namespace Z10
{
    // Plain values for one drawing. The zone list belongs to the drawing until
    // it has been collected.
    internal struct Readings
    {
        internal float heading,pitch,sine,cosine,kph,agl,msl,climb,fuel,main,tail,e1,e2;
        internal int kg,camW,camH,damaged,low,lost,extra;
        internal bool run1,run2,critical;
        internal string alert;
        internal byte[] zones;
        // Pylons from port to starboard with the gun in the middle. Rounds are -1
        // for an empty station and -2 for one that has left the aircraft.
        internal string[] stores;
        internal int[] rounds;
        internal int selected;
    }
}
