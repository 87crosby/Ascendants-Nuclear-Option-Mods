using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

namespace FS72
{
    // Private state allocated only while this aircraft is the local seated view.
    // The physical labels run left to right as the number row, minus and equals.
    // Deliberately no edits to game bindings, joystick state, cursor or camera.
    internal sealed class FlightDeck
    {
        internal enum Page { Auto, Forward, North, Track }
        internal Page page;
        internal bool knots, feet;
        internal float brightness=1;
        internal readonly Vector2[] trail=new Vector2[160];
        internal int count, cursor;
        internal Vector2 here;
        internal float track, heading, groundspeed;
        float nextPoint, lastPoint;
        internal bool Plot => page==Page.North || page==Page.Track;

        internal void Select(int index)
        {
            switch(index)
            {
                case 0: page=Page.Auto; break;
                case 1: page=Page.Forward; break;
                case 2: page=Page.North; break;
                case 3: page=Page.Track; break;
                case 4: count=cursor=0; nextPoint=0; break;
                case 5: knots=!knots; break;
                case 6: feet=!feet; break;
                case 7: brightness=1; break;
                case 8: brightness=.36f; break;
                case 9: page=Page.Auto; count=cursor=0; nextPoint=0; knots=feet=false; brightness=1; break;
                case 10: brightness=Math.Max(.18f,brightness-.10f); break;
                case 11: brightness=Math.Min(1.5f,brightness+.10f); break;
            }
        }

        internal bool Input(Aircraft aircraft)
        {
            var k=Keyboard.current;
            if(k==null || !k.rightCtrlKey.isPressed || !Application.isFocused ||
               Time.timeScale<=0 || GameplayUI.GameIsPaused || !GameManager.flightControlsEnabled ||
               DynamicMap.mapMaximized || RadialMenuMain.IsInUse() || CursorManager.GetFlags()!=CursorFlags.None)
                return false;
            var states=SceneSingleton<CameraStateManager>.i;
            if(!states || states.currentState!=states.cockpitState || states.followingUnit!=aircraft) return false;
            var ev=EventSystem.current;
            if(ev && ev.currentSelectedGameObject)
            {
                var selected=ev.currentSelectedGameObject;
                if(selected.GetComponentInParent<TMPro.TMP_InputField>() ||
                   selected.GetComponentInParent<UnityEngine.UI.InputField>()) return false;
            }
            for(int i=0;i<12;i++)
            {
                Key id=i<9?(Key)((int)Key.Digit1+i):i==9?Key.Digit0:i==10?Key.Minus:Key.Equals;
                if(k[id].wasPressedThisFrame) { Select(i); return true; }
            }
            return false;
        }

        // Newest fix first, measured from the aircraft.
        internal void Copy(InstrumentPanel.Plot plot)
        {
            plot.turning=page==Page.Track;
            plot.knots=knots;
            plot.heading=heading;plot.track=track;plot.speed=groundspeed;
            plot.count=count;
            for(int i=0;i<count;i++)
            {
                var d=trail[(cursor+trail.Length-i-1)%trail.Length]-here;
                plot.east[i]=d.x;plot.north[i]=d.y;
            }
        }

        internal void Sample(Aircraft aircraft)
        {
            var where=aircraft.transform.GlobalPosition();
            here=new Vector2(where.x,where.z);
            heading=aircraft.cockpit.transform.eulerAngles.y;
            var velocity=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
            groundspeed=Mathf.Sqrt(velocity.x*velocity.x+velocity.z*velocity.z);
            track=groundspeed>2?Mathf.Repeat(Mathf.Atan2(velocity.x,velocity.z)*Mathf.Rad2Deg,360):heading;
            float now=Time.time;
            if(now<nextPoint)return;
            // Start a fresh trace after a long camera absence or position jump.
            if(count>0 && (now-lastPoint>2 || (here-trail[(cursor+trail.Length-1)%trail.Length]).sqrMagnitude>2250000))
                count=cursor=0;
            trail[cursor]=here;
            cursor=(cursor+1)%trail.Length;
            count=Math.Min(trail.Length,count+1);
            nextPoint=now+.75f;
            lastPoint=now;
        }
    }

}
