using System;
using UnityEngine;

namespace UH1Y
{
    // The handles and stirrups rotate on the same bearings as the authored parts.
    // Only visual children move. No collider, input filter or physics state is modified.
    internal static class ControlRig
    {
        internal static Transform[] Fit(Airframe frame,Aircraft a)
        {
            var nodes=new Transform[8];
            for(int i=0;i<2;i++)
            {
                string part=i==0?"Cabin":"NoseBay";
                var eye=i==0?Dims.PilotEye:Dims.CrewEye;
                var baseNode=frame.Owner(part,"Fixed");
                void Mount(string key,int slot,Vector3 offset)
                {
                    string tag=part+"_"+key+"_";
                    Transform pivot=null;
                    foreach(var face in baseNode.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if(!face.name.StartsWith(tag,StringComparison.Ordinal))continue;
                        if(!pivot)
                        {
                            pivot=new GameObject("UH1Y_"+part+"_"+key).transform;
                            pivot.SetParent(baseNode,false);
                            pivot.SetPositionAndRotation(frame.World(eye+offset),a.transform.rotation);
                            nodes[i*4+slot]=pivot;
                        }
                        face.transform.SetParent(pivot,true);
                    }
                    if(!pivot)throw new InvalidOperationException("Missing cockpit control "+tag);
                }
                Mount("Cyclic",0,new Vector3(0,-.929f,.353f));
                Mount("Collective",1,new Vector3(-.315f,-.738f,-.019f));
                Mount("PedalL",2,new Vector3(-.141f,-.799f,.684f));
                Mount("PedalR",3,new Vector3(.141f,-.799f,.684f));
            }
            return nodes;
        }

        internal static void Move(Transform[] nodes,ControlInputs c)
        {
            if(c==null || nodes.Length!=8)return;
            var cyclic=Quaternion.Euler(Mathf.Clamp(c.pitch,-1,1)*9,0,-Mathf.Clamp(c.roll,-1,1)*9);
            var collective=Quaternion.Euler(9-21*Mathf.Clamp01(c.throttle),0,0);
            var left=Quaternion.Euler(Mathf.Clamp(c.yaw,-1,1)*10,0,0);
            var right=Quaternion.Inverse(left);
            for(int i=0;i<8;i+=4)
            {
                if(nodes[i])nodes[i].localRotation=cyclic;
                if(nodes[i+1])nodes[i+1].localRotation=collective;
                if(nodes[i+2])nodes[i+2].localRotation=left;
                if(nodes[i+3])nodes[i+3].localRotation=right;
            }
        }
    }
}
