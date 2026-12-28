using System;
using System.Collections.Generic;
using UnityEngine;

namespace FS72
{
    // A heading-up repeater of the local map's published air picture. Use
    // the displayed icons themselves, including the game's display offsets.
    // Never read another aircraft's transform, search the scene or create a track.
    internal sealed class RadarScope
    {
        internal enum Affiliation { Friend, Other, Neutral }
        internal struct Mark
        {
            internal float right, ahead;
            internal Affiliation group;
        }

        internal readonly List<Mark> marks = new List<Mark>(24);
        internal int friends, others, neutral, outside, range;
        internal float heading;
        internal bool linked, waiting;
        float sin, cos;

        internal void Sample(Aircraft player,bool cameraPending)
        {
            var map=SceneSingleton<DynamicMap>.i;
            bool ready=map && map.HQ && map.HQ==player.NetworkHQ && map.mapDisplayFactor>0 &&
                GameManager.GetLocalHQ(out var local) && local==map.HQ;
            Begin(player.cockpit.transform.eulerAngles.y,ready,cameraPending);
            if(!ready)return;
            var origin=player.transform.GlobalPosition();
            float metres=1f/map.mapDisplayFactor;
            foreach(var item in map.mapIcons)
            {
                if(!(item is UnitMapIcon icon) || !icon || !icon.gameObject.activeSelf ||
                    !icon.iconImage || !icon.iconImage.enabled || !(icon.unit is Aircraft contact) ||
                    !contact || contact==player)continue;
                var relation=DynamicMap.GetFactionMode(contact.NetworkHQ,true);
                if(relation==FactionMode.Spectator)continue;
                // Friendly icons belong to the local roster. Stale last-known
                // map positions of other factions are not live air contacts.
                if(relation!=FactionMode.Friendly &&
                    map.HQ.GetTrackingData(contact.persistentID)?.Observed()!=true)continue;
                var point=icon.iconImage.transform.localPosition;
                if(point.x==0 && point.y==0)continue; // waiting for the icon's first map update
                Add(point.x*metres-origin.x,point.y*metres-origin.z,
                    relation==FactionMode.Friendly ? Affiliation.Friend :
                    relation==FactionMode.Enemy ? Affiliation.Other : Affiliation.Neutral);
            }
        }

        internal void Begin(float degrees,bool live,bool cameraPending)
        {
            marks.Clear();
            friends=others=neutral=outside=0;
            range=10;
            heading=degrees;
            linked=live;
            waiting=cameraPending;
            float angle=degrees*(MathF.PI/180f);
            sin=MathF.Sin(angle);
            cos=MathF.Cos(angle);
        }

        internal void Add(float east,float north,Affiliation group)
        {
            if(!linked)return;
            float km2=(east*east+north*north)*.000001f;
            if(float.IsNaN(km2) || float.IsInfinity(km2))return;
            if(km2>80*80) { outside++; return; }
            while(range<80 && km2>range*range)range*=2;
            marks.Add(new Mark{right=east*cos-north*sin,ahead=east*sin+north*cos,group=group});
            if(group==Affiliation.Friend)friends++;
            else if(group==Affiliation.Other)others++;
            else neutral++;
        }
    }
}
