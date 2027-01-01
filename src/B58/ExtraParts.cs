using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace B58
{
    /// <summary>
    /// The number of parts, and the two the donor has too many: its stabilators, taken off by Donor.Prepare on the inactive prefab before
    /// anything else. Each stands at the end of its branch and carries nothing. Part ids are bytes given out in Awake order, so this is
    /// always done: no switch, no setting. QA/donor_graph.py reads Spare: keep it a plain literal.
    /// </summary>
    internal static class ExtraParts
    {
        internal const int DonorCount=34,Count=32;
        static readonly string[] Spare={"elevator_L","elevator_R"};

        internal static void Drop(Aircraft a)
        {
            if(a.gameObject.activeInHierarchy)throw new InvalidOperationException("B58 parts: change the inactive prefab only");
            var known=a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(known.Count!=DonorCount)throw new InvalidDataException($"B58 parts: {known.Count} parts on the donor, {DonorCount} expected");
            foreach(var name in Spare)
            {
                if(!known.TryGetValue(name,out var part))throw new InvalidDataException("B58 parts: no part "+name);
                if(part.GetComponentsInChildren<UnitPart>(true).Length!=1)throw new InvalidDataException("B58 parts: "+name+" carries another part");
                Object.DestroyImmediate(part.gameObject);
            }
        }

        /// <summary>
        /// Index (= order of the ids), carrier, link, mass and hull of every part, once after the build. A fault goes out as an error.
        /// The first test flight compares it with Registered on the live aircraft.
        /// </summary>
        internal static void ReadBack(Aircraft a)
        {
            var parts=a.GetComponentsInChildren<UnitPart>(true);
            var names=new HashSet<string>();
            int faults=parts.Length==Count?0:1;
            var text=new StringBuilder("parts ").Append(parts.Length).Append('/').Append(Count);
            for(int i=0;i<parts.Length;i++)
            {
                var p=parts[i];
                bool hub=p.gameObject==a.gameObject;
                var carrier=!hub && p.transform.parent?p.transform.parent.GetComponent<UnitPart>():null;
                var links=p is AeroPart aero?aero.Joints:null;
                var hull=Array.Find(p.GetComponents<Collider>(),c=>c.enabled && !c.isTrigger);
                string fault=names.Add(p.name)?"":"NAME TWICE ";
                if(p.parentUnit!=a)fault+="WRONG UNIT ";
                if(!hub && !carrier)fault+="NO CARRIER ";               // UnitPart.Awake looks at the direct parent only
                if(links==null || links.Length!=(hub?0:1))fault+="LINKS ";
                else if(!hub && (links[0].connectedPart!=carrier || links[0].breakForce<=0f))fault+="LOOSE LINK ";
                if(!hull)fault+="NO HULL ";
                if(fault.Length>0)faults++;
                text.Append('\n').Append(i).Append(' ').Append(p.name).Append(" on ").Append(carrier?carrier.name:"-");
                if(!hub && links!=null && links.Length>0)text.Append(", link ").Append(links[0].breakForce.ToString("0"));
                text.Append(", ").Append(p.mass.ToString("0")).Append(" kg, ").Append(hull?hull.GetType().Name:"-");
                if(fault.Length>0)text.Append(" <<< ").Append(fault);
            }
            if(faults>0)Log.Error(text.Append('\n').Append(faults).Append(" faults").ToString());
            else Log.Info(text.ToString());
        }

        /// <summary>For the tests, on a spawned aircraft: ids and carriers as the game has registered them. Good = "32/32 ..., 0 ..., 0 ...".</summary>
        internal static string Registered(Aircraft a)
        {
            var record=AccessTools.Field(typeof(UnitPart),"attachInfo")??throw new MissingFieldException("UnitPart","attachInfo");
            var ids=new HashSet<DamageableIndex>();
            int twice=0,loose=0;
            foreach(var p in a.partLookup)
            {
                if(!p)continue;
                if(!ids.Add(p.id))twice++;
                if(p.gameObject!=a.gameObject && !Fields.Get<bool>(record.GetValue(p),"Valid"))loose++;
            }
            return $"{a.partLookup.Count}/{Count} parts registered, {twice} ids twice, {loose} without a carrier";
        }
    }
}
