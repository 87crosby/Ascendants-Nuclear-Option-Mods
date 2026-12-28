using System.Linq;
using UnityEngine;

namespace Mi8
{
    // Cosmetic debris uses shared artwork and has no collision or damage channels.
    public sealed class Breakup : MonoBehaviour
    {
        UnitPart owner;
        Renderer[] skins;
        bool released, cowl;

        internal void Bind(UnitPart part)
        {
            if (owner) return;
            owner = part;
            cowl = part.name.StartsWith("engine_");
            skins = part.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.GetComponentInParent<UnitPart>(true)==part &&
                    r.name.Contains(cowl ? "_CowlCover_" : "_Panel")).Cast<Renderer>().ToArray();
            owner.OnDetach += OnBreak;
        }
        void OnDestroy() { if (owner) owner.OnDetach -= OnBreak; }
        void OnBreak(UnitPart part) { if (Game035.Broke(part)) Release(); }
        void LateUpdate()
        {
            if (!owner) return;
            bool shed = owner.IsDetached() || owner.hitPoints <= (cowl ? 48 : 0);
            if (shed && !released) Release();
            if (!shed && released)
            {
                released = false;
                foreach (var r in skins) if (r) r.forceRenderingOff = false;
            }
        }
        void Release()
        {
            if (released) return;
            released = true;
            var carrier = owner.GetComponentInParent<Rigidbody>();
            foreach (var r in skins)
            {
                if (!r) continue;
                r.forceRenderingOff = true;
                if (!r.name.EndsWith("_0") || (cowl && !r.name.Contains("_Paint_"))) continue;
                var source = r.GetComponent<MeshFilter>().sharedMesh;
                var center = r.transform.TransformPoint(source.bounds.center);
                var piece = new GameObject("MI8_Debris_"+r.name) {layer=r.gameObject.layer};
                piece.transform.SetPositionAndRotation(center,r.transform.rotation);
                var panel = new GameObject("Skin") {layer=r.gameObject.layer};
                panel.transform.SetParent(piece.transform,false);
                panel.transform.localScale = r.transform.lossyScale;
                panel.transform.localPosition = -Vector3.Scale(source.bounds.center,r.transform.lossyScale);
                panel.AddComponent<MeshFilter>().sharedMesh = source;
                panel.AddComponent<MeshRenderer>().sharedMaterial = r.sharedMaterial;
                var body = piece.AddComponent<Rigidbody>();
                var outwards = (center-owner.transform.position).normalized;
                body.velocity = (carrier ? carrier.GetPointVelocity(center) : Vector3.zero) + outwards*3f;
                body.angularVelocity = Vector3.Cross(outwards,transform.forward)*4f+transform.forward;
                Destroy(piece,7f);
            }
        }
    }
}
