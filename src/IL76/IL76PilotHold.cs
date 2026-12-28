// Two pilot-selected holds. Only supply stick commands, before the game's normal filters.
// No throttle, route, transform, target or rigidbody writes.
using System;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    public sealed partial class IL76FlightDeck
    {
        internal bool HeadingHold { get; private set; }
        internal bool AltitudeHold { get; private set; }
        internal bool AutopilotActive => HeadingHold || AltitudeHold;
        bool pickedHeading, pickedAltitude;
        float bankPrev, filteredLoad, pitchIntegral, noticeEnd;
        string notice;

        void Announce(string message)
        {
            notice=message;
            noticeEnd=Time.unscaledTime+3.2f;
            refresh=0;
            IL76Log.Info("Flight deck AP "+message);
        }
        internal void Disconnect(string why)
        {
            if (!AutopilotActive) return;
            HeadingHold=AltitudeHold=pickedHeading=pickedAltitude=false;
            if(instruments) instruments.HoldModes(0);
            Announce("AP OFF  /  "+why);
        }

        // Keep updating with the external camera selected. Display samples are suspended
        // outside the cockpit, so none of the feedback loop may depend on Values.
        bool InCommand => !faulted && isActiveAndEnabled && instruments && plane && plane.networked &&
            plane.LocalSim && !plane.simplePhysics && !plane.disabled && GameManager.IsLocalAircraft(plane) &&
            plane.cockpit && plane.cockpit.hitPoints>0 && !plane.cockpit.IsDetached() && !plane.HasEjected();
        string Inhibit()
        {
            if (!InCommand) return "NO LOCAL PILOT";
            if (plane.gearState!=LandingGear.GearState.LockedRetracted) return "RETRACT GEAR";
            if (!(plane.radarAlt>90f && plane.speed>65f)) return "LOW SPEED OR HEIGHT";
            var angles=plane.transform.eulerAngles;
            if (!(Mathf.Abs(Mathf.DeltaAngle(0,angles.z))<42 && Mathf.Abs(Mathf.DeltaAngle(0,angles.x))<24))
                return "LEVEL AIRCRAFT";
            if (!plane.rb || plane.pilots==null || plane.pilots.Length==0 || !plane.pilots[0]) return "NO FLIGHT DATA";
            return null;
        }
        void ToggleHold(string id)
        {
            bool hdg=id=="AP"?!AutopilotActive:id=="APHDG"?!HeadingHold:HeadingHold;
            bool alt=id=="AP"?!AutopilotActive:id=="APALT"?!AltitudeHold:AltitudeHold;
            if (!hdg && !alt) { Disconnect("PILOT"); return; }
            var inhibit=Inhibit();
            if (inhibit!=null) { Disconnect(inhibit); Announce("AP INHIBIT  /  "+inhibit); return; }
            if (hdg && !HeadingHold)
            {
                bankPrev=Mathf.DeltaAngle(0,-plane.transform.eulerAngles.z);
                if(!pickedHeading) heading=Mathf.RoundToInt(plane.transform.eulerAngles.y)%360;
                instruments.HeadingBug(heading);
            }
            if (alt && !AltitudeHold)
            {
                filteredLoad=1; pitchIntegral=0;
                if(!pickedAltitude) altitude=Mathf.Clamp(Mathf.RoundToInt(plane.GlobalPosition().y),0,20000);
                instruments.AltitudeBug(altitude);
            }
            HeadingHold=hdg; AltitudeHold=alt;
            instruments.HoldModes((hdg?1:0)|(alt?2:0));
            Announce("AP ON"+(hdg?"   HDG "+heading.ToString("000"):"")+(alt?"   ALT "+altitude+" M":"")+"   /   MANUAL THROTTLE");
        }
        internal void FlySelected()
        {
            if (!AutopilotActive || Time.timeScale<=0) return;
            string why=Inhibit();
            if (why!=null) { Disconnect(why); return; }
            var raw=plane.GetInputs();
            float dt=Time.fixedDeltaTime;
            if (raw==null || !(dt>0 && dt<=.2f)) { Disconnect("INPUT LOST"); return; }
            // Single-axis operation leaves the other axis completely in the pilot's hands.
            if ((HeadingHold && !(Mathf.Abs(raw.roll)<.22f)) || (AltitudeHold && !(Mathf.Abs(raw.pitch)<.22f)))
            { Disconnect("MANUAL INPUT"); return; }

            Vector3 euler=plane.transform.eulerAngles;
            float bank=Mathf.DeltaAngle(0,-euler.z);
            float roll=0, pitch=0;
            if (HeadingHold)
            {
                float error=Mathf.DeltaAngle(euler.y,heading);
                float target=Mathf.Clamp(error*Mathf.Clamp(plane.speed*.012f,1.1f,2.6f),-19f,19f);
                float rate=Mathf.DeltaAngle(bankPrev,bank)/dt;
                bankPrev=bank;
                roll=.045f*(target-bank)-.020f*rate;
            }
            if (AltitudeHold)
            {
                float load=Vector3.Dot(plane.pilots[0].GetAccel()+Vector3.up,plane.transform.up);
                filteredLoad+=(load-filteredLoad)*Mathf.Clamp01(dt/.25f);
                float climb=Mathf.Clamp(.12f*(altitude-plane.GlobalPosition().y),-6f,6f);
                float demand=Mathf.Clamp(1+.06f*(climb-plane.rb.linearVelocity.y),.55f,1.45f)/Mathf.Cos(bank*Mathf.Deg2Rad);
                float error=demand-filteredLoad;
                pitchIntegral=Mathf.Clamp(pitchIntegral+error*dt,-1.5f,1.5f);
                pitch=-(1.5f*error+.2f*pitchIntegral);
            }
            if (!IL76InstrumentMath.Finite(roll) || !IL76InstrumentMath.Finite(pitch))
            { Disconnect("INVALID FLIGHT DATA"); return; }
            if (HeadingHold) raw.roll=Mathf.Clamp(roll,-.7f,.7f);
            if (AltitudeHold) raw.pitch=Mathf.Clamp(pitch,-.8f,.8f);
        }
        void OnDisable() => Disconnect("DECK INACTIVE");
    }

    // The job copies pitchRange once in Awake. Keep the serialized design and every other
    // surface unchanged. This is a one-degree increase in the existing signed scalar.
    [HarmonyPatch(typeof(ControlSurface),"Awake")]
    static class IL76ElevatorRange
    {
        [HarmonyPriority(Priority.First)]
        static void Prefix(ControlSurface __instance, UnitPart ___attachedSurface, ref float ___pitchRange)
        {
            if (___pitchRange!=-21f || !___attachedSurface || !__instance.gameObject.scene.IsValid() ||
                !(___attachedSurface.parentUnit is Aircraft a) || a.definition==null ||
                a.definition.jsonKey!=IL76Names.DefinitionKey) return;
            string key=IL76Names.KeyOf(___attachedSurface.gameObject.name);
            if (key!="Elevator_L" && key!="Elevator_R") return;
            ___pitchRange=-22f;
            IL76Log.Verbose("Elevator travel 22 degrees: "+key);
        }
    }
}
