using System;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>One receiver at one tanker, from the request to the end. Opened by BoomStation.Open only.</summary>
    public sealed class RefuelSession
    {
        /// <summary>State changes only. First word is the state: JOINING, NEXT, READY, CLEARED CONTACT, CONTACT, DISCONNECT, BREAKAWAY.</summary>
        public static event Action<RefuelSession,string> Message;

        public BoomStation Station { get; internal set; }
        public Aircraft Receiver { get; internal set; }
        public ReceiverSpec Spec { get; internal set; }
        /// <summary>AI receivers: written by the control lane; contact is only allowed in PreContact, Close and Contact. Player receivers: written by the station from range.
        /// The station itself sets Contact, and Leave at the end. Writing Leave breaks off.</summary>
        public ReceiverPhase Phase { get; set; }
        /// <summary>Receptacle minus nominal contact point, tanker root frame, metres. Physics poses, new in every FixedTick.</summary>
        public Vector3 Error { get; internal set; }
        /// <summary>m/s in the turning tanker frame, smoothed over .1 s. z + = closing.</summary>
        public Vector3 ErrorRate { get; internal set; }
        public DirectorCue Cue { get; internal set; }
        public bool Contact { get; internal set; }
        /// <summary>kg received.</summary>
        public float Taken { get; internal set; }
        public EndReason Ended { get; internal set; }
        public bool PlayerFlown { get; internal set; }
        /// <summary>0 = served by the boom, 1.. = place in the queue.</summary>
        public int Place { get; internal set; }
        /// <summary>True once Error holds a measured value.</summary>
        public bool Measured { get; internal set; }
        public bool Alive=>Ended==EndReason.None;
        internal readonly ReceptaclePoint Point=new ReceptaclePoint();
        internal bool SaidReady,SaidCleared;
        /// <summary>Broke away before contact: the boom waits until the player is back behind the contact point (D15).</summary>
        public bool HeldOff { get; internal set; }

        /// <summary>Seconds a player's aircraft has stood on the ground (Director.Landed).</summary>
        internal float Parked;

        /// <summary>Ends the session; the station takes the boom off in its next physics step. Safe at any time, the first reason counts.</summary>
        public void End(EndReason why){ if(Ended==EndReason.None&&why!=EndReason.None) Ended=why; }
        /// <summary>May the boom latch on in this phase?</summary>
        public static bool MayLatch(ReceiverPhase phase,int place,bool player)=>place==0&&(player?phase!=ReceiverPhase.Leave&&phase!=ReceiverPhase.None:phase==ReceiverPhase.PreContact||phase==ReceiverPhase.Close||phase==ReceiverPhase.Contact);
        /// <summary>Phase of a player's session, from range.</summary>
        public static ReceiverPhase PlayerPhase(int place,bool contact,bool inBox,float range)
            =>contact?ReceiverPhase.Contact:place>0?ReceiverPhase.Wait:inBox||range<BoomLaw.BreakawayRange?ReceiverPhase.Close:range<60f?ReceiverPhase.PreContact:range<3000f?ReceiverPhase.Join:ReceiverPhase.Called;
        internal const string Joining="JOINING",TryAgain="BREAKAWAY: drop back 20 m, then come in slowly";
        /// <summary>Told when the queue moves up.</summary>
        internal static string Queue(int place)=>place==0?"NEXT: the boom is free for you, move behind the tanker":$"NEXT: number {place+1} now, wait to the right of the tanker";
        /// <summary>The same news for the player who flies the tanker (D19). name = receiver type. null = nothing to tell.</summary>
        public static string ForTanker(string name,string text,EndReason why,float given,bool served)
        {
            if(string.IsNullOrEmpty(text)) return null; if(string.IsNullOrEmpty(name)) name="Receiver"; string kg=given>=1f?$", {given:N0} kg given":"";
            if(why==EndReason.None)
            {
                if(text.StartsWith("JOINING")) return served?name+" asks for fuel":name+" waits for the boom";
                if(text.StartsWith("NEXT")) return served?name+" is next":null;
                if(text.StartsWith("READY")) return name+" is behind you, hold speed and height";
                if(text.StartsWith("CLEARED")) return name+" is in the box, boom is tracking";
                if(text.StartsWith("CONTACT")) return "CONTACT: "+name+" takes fuel";
                return text.StartsWith("BREAKAWAY")?"BREAKAWAY: "+name+" came in too fast and tries again":null;
            }
            switch(why)
            {
                case EndReason.Breakaway: return "BREAKAWAY: "+name+" is too close, climb gently"+kg;
                case EndReason.Full: return "DISCONNECT: "+name+" is full"+kg;
                case EndReason.Reserve: return "DISCONNECT: you are at your reserve"+kg;
                case EndReason.Limit: return "DISCONNECT: "+name+" left the boom limits"+kg;
                case EndReason.PilotBreak: return "DISCONNECT: "+name+" leaves"+kg;
                case EndReason.TankerBreak: return "DISCONNECT: boom goes in"+kg;
                case EndReason.BoomLost: return "DISCONNECT: boom lost"+kg;
                case EndReason.Leak: return "DISCONNECT: "+name+" has a fuel leak"+kg;
                case EndReason.Track: return "DISCONNECT: too low or gear down"+kg;
                case EndReason.Ineligible: return "DISCONNECT: receptacle of "+name+" damaged"+kg;
                case EndReason.ReceiverLost: return "DISCONNECT: "+name+" lost"+kg;
                case EndReason.TankerLost: return null;
                default: return "DISCONNECT: "+name+kg;
            }
        }
        /// <summary>The boom let go because of the flying, both can go on: one press of the refuel key asks again.</summary>
        public static bool Again(EndReason why)=>why==EndReason.Limit||why==EndReason.Breakaway;
        static string Repeat=>AarSettings.RefuelKey.Main==KeyCode.None?"":", press "+AarSettings.RefuelKey+" to ask again";
        /// <summary>Player text of an end reason.</summary>
        public static string Text(EndReason why,float taken)
        {
            string kg=taken>=1f?$", {taken:N0} kg taken":"";
            switch(why)
            {
                case EndReason.Breakaway: return "BREAKAWAY: descend and drop back"+kg+Repeat;
                case EndReason.Full: return "DISCONNECT: tanks full"+kg;
                case EndReason.Reserve: return "DISCONNECT: tanker is at its reserve"+kg;
                case EndReason.Limit: return "DISCONNECT: boom limit"+kg+Repeat;
                case EndReason.PilotBreak: return "DISCONNECT"+kg;
                case EndReason.TankerBreak: return "DISCONNECT: tanker stows the boom"+kg;
                case EndReason.TankerLost: return "DISCONNECT: tanker lost"+kg;
                case EndReason.BoomLost: return "DISCONNECT: boom lost"+kg;
                case EndReason.Leak: return "DISCONNECT: fuel leak detected, no tank can take fuel"+kg;
                case EndReason.Track: return "DISCONNECT: tanker leaves the track"+kg;
                case EndReason.Ineligible: return "DISCONNECT: receptacle damaged"+kg;
                default: return "DISCONNECT"+kg;
            }
        }
        internal void Say(string text)
        {
            var m=Message; if(m==null) return;
            try{ m(this,text); }catch(Exception e){ AarLog.Once("session message",e); }
        }
    }
}
