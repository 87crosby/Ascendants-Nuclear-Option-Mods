namespace MH60X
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
    }
}
