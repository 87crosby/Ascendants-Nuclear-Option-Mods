using System;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Player orders. Everything here is safe to call with null.</summary>
    public static class Commands
    {
        /// <summary>Tanker: boom out or in. Receiver: ask for a tanker, or break off.</summary>
        public static void Toggle(Aircraft aircraft)
        {
            try
            {
                if(aircraft==null||aircraft.disabled)return;
                if(!Tankers.Authority){AarText.Show(aircraft,Director.HostOnly);return;}
                if(Tankers.SpecOf(aircraft)!=null){Boom(aircraft);return;}
                var s=Tankers.SessionOf(aircraft);
                if(s!=null||Director.Pending(aircraft))
                {
                    bool told=s!=null;Director.Cancel(aircraft);
                    if(!told)AarText.Show(aircraft,"Tanker request cancelled");           // an ended session speaks for itself
                    return;
                }
                Director.Request(aircraft,out string text);AarText.Show(aircraft,text);
            }
            catch(Exception e){AarLog.Once("refuel order",e);}
        }
        static void Boom(Aircraft a)
        {
            var st=Tankers.Station(a);if(st==null)return;
            if(st.WantOut){st.CloseAll(EndReason.TankerBreak);st.WantOut=false;AarText.Show(a,"Boom in");return;}
            if(!st.BoomAlive){AarText.Show(a,"Boom out of service");return;}
            if(a.gearState!=LandingGear.GearState.LockedRetracted||a.radarAlt<st.Spec.MinDeployAltitude){AarText.Show(a,"Boom: gear up and above "+UnitConverter.AltitudeReading(st.Spec.MinDeployAltitude));return;}
            st.WantOut=true;AarText.Show(a,"Boom out");
        }
        public static void TrackHold(Aircraft tanker)
        {
            try{if(tanker==null)return;AerialRefuel.TrackHold.Set(tanker,!AerialRefuel.TrackHold.On(tanker),out string text);AarText.Show(tanker,text);}
            catch(Exception e){AarLog.Once("track hold order",e);}
        }
        public static bool TrackHoldOn(Aircraft tanker)=>AerialRefuel.TrackHold.On(tanker);
    }
}
