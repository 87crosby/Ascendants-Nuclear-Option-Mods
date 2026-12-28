using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace F15EX
{
    /// <summary>
    /// The two tail booms, which the donor does not have (R6): clones of its outer leading-edge parts, made by Donor.Prepare on the
    /// inactive prefab before wing2_F becomes the rudder. A leading edge carries no fuel, engine or gear. Mass, area, link and
    /// carrier come from the tables of Donor and Flight like those of every other part.
    /// Part ids are bytes given out in Awake order, so the clones are always made: no switch, no setting.
    /// QA/donor_graph.py reads Table: keep it a plain literal.
    /// </summary>
    internal static class ExtraParts
    {
        internal const int DonorCount=34,Count=36;
        static readonly string[,] Table={{"boom_L","wing2_FL"},{"boom_R","wing2_FR"}};      // new part, donor part it is cloned from

        internal static void Add(Aircraft a)
        {
            if(a.gameObject.activeInHierarchy)throw new InvalidOperationException("F15EX parts: clone on the inactive prefab only");
            var known=a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(known.Count!=DonorCount)throw new InvalidDataException($"F15EX parts: {known.Count} parts on the donor, {DonorCount} expected");
            for(int i=0;i<Table.GetLength(0);i++)
            {
                string name=Table[i,0],source=Table[i,1];
                if(!known.TryGetValue(source,out var basis) || !(basis is AeroPart) || known.ContainsKey(name) || a.transform.Find(name))
                    throw new InvalidDataException("F15EX parts: cannot make "+name+" from "+source);
                var copy=Object.Instantiate((AeroPart)basis,a.transform,true);
                copy.name=name;
                copy.transform.rotation=a.transform.rotation;           // Region refuses axes that are not level
                Clean(a,copy);
            }
        }

        // The clone keeps armour, sounds and damage effects by value, and nothing that still points at the leading edge.
        static void Clean(Aircraft a,AeroPart part)
        {
            if(part.GetComponentsInChildren<UnitPart>(true).Length!=1)throw new InvalidDataException("F15EX parts: "+part.name+" was cloned with a part of its own");
            foreach(var c in part.GetComponentsInChildren<MonoBehaviour>(true))
                if(c!=part)throw new InvalidDataException("F15EX parts: "+part.name+" was cloned with a "+c.GetType().Name);
            for(int i=part.transform.childCount-1;i>=0;i--)Object.DestroyImmediate(part.transform.GetChild(i).gameObject);
            part.parentUnit=a;
            foreach(var field in new[]{"centerOfMass","liftNormal","connectedAnchor"})Fields.Set(part,field,null);     // Flight makes the real ones
            var look=Fields.Get<DamageMaterial>(part,"damageMaterial")??throw new InvalidDataException("F15EX parts: "+part.name+" has no damage material");
            look.renderers=new List<Renderer>();                        // UnitPart.Awake puts the renderer of the part itself into an empty list
            if(part.Joints==null || part.Joints.Length==0)throw new InvalidDataException("F15EX parts: no link to copy for "+part.name);
            var link=part.Joints[0];
            link.connectedPart=null;link.tensor=null;link.anchor=null;  // Donor.Join closes it on the carrier
            part.Joints=new[]{link};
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

        /// <summary>For the tests, on a spawned aircraft: ids and carriers as the game has registered them. Good = "36/36 ..., 0 ..., 0 ...".</summary>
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
