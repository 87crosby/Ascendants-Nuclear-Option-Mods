using System;
using System.Linq;
using UnityEngine;

namespace FS72
{
    // A one-piece bridge under each wing. The game owns the removable
    // rack, so remove its bridge on clean presets and live preview swaps.
    public sealed class WingTrim : MonoBehaviour
    {
        public Aircraft plane;
        public MeshRenderer[] fairings;
        public int[] columns;
        internal static void Install(Aircraft a)
        {
            var trim=a.gameObject.AddComponent<WingTrim>();
            trim.plane=a;
            trim.fairings=a.GetComponentsInChildren<MeshRenderer>(true)
              .Where(r=>r.name.Contains("_Saddle")).ToArray();
            trim.columns=trim.fairings.Select(r=>r.name[r.name.IndexOf("_Saddle",StringComparison.Ordinal)+7]-'0').ToArray();
            for(int i=1;i<=4;++i)
                if(trim.columns.Count(n=>n==i)!=6)throw new InvalidOperationException("Missing FS72 wing fairing "+i);
            foreach(var r in trim.fairings)r.forceRenderingOff=true;
        }
        void OnEnable()=>LateUpdate();
        void LateUpdate()
        {
            if(!plane || !plane.weaponManager || fairings==null)return;
            var sets=plane.weaponManager.hardpointSets;
            if(sets==null || sets.Length!=6)return;
            for(int i=0;i<fairings.Length;i++){
                var r=fairings[i];
                if(!r)continue;
                bool hide=!sets[columns[i]].mount.WeaponMount;
                if(r.forceRenderingOff!=hide)r.forceRenderingOff=hide;
            }
        }
    }
}
