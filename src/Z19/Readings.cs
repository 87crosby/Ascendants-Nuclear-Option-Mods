namespace Z19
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
        // Four pylons from port to starboard: outer left, inner left, inner right,
        // outer right. Rounds are -1 for an empty station and -2 for a lost one.
        internal string[] stores;
        internal int[] rounds;
        internal int selected;
    }
}
