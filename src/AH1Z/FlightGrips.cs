using System;
using System.Collections.Generic;
using UnityEngine;

namespace AH1Z
{
    // Pivots in aircraft axes. The mesh remains with its own cockpit section after separation.
    public sealed class FlightGrips : MonoBehaviour
    {
        public Transform[] rods;
        Aircraft aircraft;
        static readonly string[] Motions = { "DriveCyclic","DriveCollective","DriveLeft","DriveRight" };

        internal static void Install(Aircraft plane, Airframe frame)
        {
            var links = new List<Transform>(8);
            foreach (var key in new[] { "Cabin","NoseBay" })
            {
                var anchor = frame.Owner(key,"Fixed");
                var eye = key=="Cabin" ? Dims.PilotEye : Dims.CrewEye;
                const float pin = .590f;
                var pivots = new[] { new Vector3(.292f,-.667f,.244f),new Vector3(-.297f,-.815f,-.100f),
                                     new Vector3(-.165f,-.665f,pin),new Vector3(.165f,-.665f,pin) };
                var meshes = anchor.GetComponentsInChildren<MeshRenderer>(true);
                for(int i=0;i<4;i++)
                {
                    string prefix=key+"_"+Motions[i]+"_";
                    var mount=new GameObject("AH1Z_"+key+"_"+Motions[i]).transform;
                    mount.gameObject.layer=anchor.gameObject.layer;
                    mount.SetParent(anchor,false);
                    mount.SetPositionAndRotation(frame.World(eye+pivots[i]),plane.transform.rotation);
                    var axis=new GameObject("Joint").transform;
                    axis.gameObject.layer=anchor.gameObject.layer;
                    axis.SetParent(mount,false);
                    foreach(var mesh in meshes)
                        if(mesh.name.StartsWith(prefix,StringComparison.Ordinal)) mesh.transform.SetParent(axis,true);
                    if(axis.childCount==0) Debug.LogError("[AH-1Z] Missing cockpit linkage "+prefix);
                    links.Add(axis);
                }
            }
            plane.gameObject.AddComponent<FlightGrips>().rods=links.ToArray();
        }
        void Start() => aircraft=GetComponent<Aircraft>();
        void LateUpdate()
        {
            if(!aircraft || rods==null || !GameManager.GetLocalAircraft(out var local) || aircraft!=local)return;
            var c=aircraft.GetInputs();
            if(c==null)return;
            var cyclic=Quaternion.Euler(Mathf.Clamp(c.pitch,-1,1)*6f,0,-Mathf.Clamp(c.roll,-1,1)*5f);
            var collective=Quaternion.Euler(4f-14f*Mathf.Clamp01(c.throttle),0,0);
            float yaw=Mathf.Clamp(c.yaw,-1,1)*6.5f;
            var left=Quaternion.Euler(yaw,0,0);
            var right=Quaternion.Euler(-yaw,0,0);
            for(int i=0;i<rods.Length;i+=4)
            {
                if(rods[i])rods[i].localRotation=cyclic;
                if(rods[i+1])rods[i+1].localRotation=collective;
                if(rods[i+2])rods[i+2].localRotation=left;
                if(rods[i+3])rods[i+3].localRotation=right;
            }
        }
    }
}
