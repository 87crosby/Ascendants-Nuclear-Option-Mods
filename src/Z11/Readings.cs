namespace Z11
{
    // Plain values for one drawing. The zone list belongs to the drawing until
    // it has been collected.
    internal struct Readings
    {
        internal float heading,pitch,sine,cosine,kph,agl,msl,climb,fuel,main,tail,turbine,power;
        internal int kg,camW,camH,damaged,low,lost,extra;
        internal bool running,critical;
        internal string alert;
        internal byte[] zones;
    }
}
