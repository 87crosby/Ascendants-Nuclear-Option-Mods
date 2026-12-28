using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B36M
{
    // Three independent internal bomb bays (Forward, Center, Aft) with native
    // curved clamshell BayDoors, borrowed native door audio, closed-bay renderer
    // culling, and section-detach weapon safety.
    internal static class StoreBay
    {
        internal readonly struct BaySpec
        {
            internal readonly string Code;
            internal readonly string Owner;
            internal readonly float HingeX, Station, HingeY;
            internal readonly float OpenAngle;
            internal BaySpec(string code, string owner, float hingeX, float station, float hingeY, float openAngle)
            {
                Code = code; Owner = owner; HingeX = hingeX; Station = station; HingeY = hingeY; OpenAngle = openAngle;
            }
        }

        internal static readonly BaySpec[] Specs =
        {
            new BaySpec("F", "fuselage_F", 1.4934f, 14.08f, -1.1254f, 94f),
            new BaySpec("C", "B36M",       1.4934f, 22.15f, -1.1254f, 94f),
            new BaySpec("R", "fuselage_R", 1.4860f, 31.09f, -1.1120f, 94f),
        };

        internal static void Install(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            AudioClip openClip = null, closeClip = null;
            AudioSource audioTemplate = null;
            void InspectDonor(GameObject root)
            {
                if (!root || (openClip && closeClip && audioTemplate)) return;
                foreach (var d in root.GetComponentsInChildren<BayDoor>(true))
                {
                    if (!openClip) openClip = Fields.Get<AudioClip>(d, "openStartSound");
                    if (!closeClip) closeClip = Fields.Get<AudioClip>(d, "closeStartSound");
                    if (!audioTemplate) audioTemplate = Fields.Get<AudioSource>(d, "doorAudioSource");
                    if (openClip && closeClip && audioTemplate) return;
                }
            }
            // Prefer heavy bomber clips when present, then fall back to the Multirole1 donor.
            if (book && book.aircraft != null)
            {
                foreach (var key in new[] { "Darkreach", "FastBomber1" })
                {
                    var def = book.aircraft.FirstOrDefault(x => x && x.jsonKey == key && x.unitPrefab);
                    if (def) InspectDonor(def.unitPrefab);
                }
            }
            InspectDonor(a.gameObject);

            // Disable donor BayDoor scripts from Multirole1 so only B-36M bay doors animate.
            foreach (var old in a.GetComponentsInChildren<BayDoor>(true))
            {
                old.enabled = false;
                UnityEngine.Object.DestroyImmediate(old);
            }

            foreach (var spec in Specs)
            {
                var owner = parts[spec.Owner];
                foreach (int d in new[] { -1, 1 })
                {
                    string side = d < 0 ? "L" : "R";
                    var hinge = new GameObject($"B36M_Bay{spec.Code}_{side}").transform;
                    hinge.SetParent(owner.transform, false);
                    hinge.SetPositionAndRotation(
                        a.transform.TransformPoint(new Vector3(d * spec.HingeX, spec.HingeY, 22f - spec.Station)),
                        a.transform.rotation);
                    var door = hinge.gameObject.AddComponent<BayDoor>();
                    Fields.Set(door, "hingeAngle", d * spec.OpenAngle);
                    Fields.Set(door, "openSpeed", 2.60f);
                    Fields.Set(door, "closeSpeed", 1.40f);
                    if (d < 0 && (openClip || closeClip))
                    {
                        var src = hinge.gameObject.AddComponent<AudioSource>();
                        src.playOnAwake = false;
                        src.loop = false;
                        src.spatialBlend = 1f;
                        src.volume = audioTemplate ? audioTemplate.volume : 0.7f;
                        src.minDistance = audioTemplate ? audioTemplate.minDistance : 8f;
                        src.maxDistance = audioTemplate ? audioTemplate.maxDistance : 180f;
                        src.rolloffMode = audioTemplate ? audioTemplate.rolloffMode : AudioRolloffMode.Logarithmic;
                        if (audioTemplate && audioTemplate.outputAudioMixerGroup)
                            src.outputAudioMixerGroup = audioTemplate.outputAudioMixerGroup;
                        Fields.Set(door, "doorAudioSource", src);
                        Fields.Set(door, "openStartSound", openClip);
                        Fields.Set(door, "closeStartSound", closeClip);
                    }
                }
            }
        }

        internal static BayDoor[] Doors(Dictionary<string, UnitPart> parts, string code)
        {
            var spec = Specs.First(s => s.Code == code);
            var owner = parts[spec.Owner].transform;
            return new[]
            {
                owner.Find($"B36M_Bay{code}_L").GetComponent<BayDoor>(),
                owner.Find($"B36M_Bay{code}_R").GetComponent<BayDoor>()
            };
        }

        internal static void AttachController(Aircraft a, Dictionary<string, UnitPart> parts, Transform[] anchors)
        {
            var ctrl = a.gameObject.AddComponent<BayController>();
            ctrl.aircraft = a;
            ctrl.doorsL = Specs.Select(s => parts[s.Owner].transform.Find($"B36M_Bay{s.Code}_L")).ToArray();
            ctrl.sections = Specs.Select(s => parts[s.Owner]).ToArray();
            ctrl.anchors = anchors;
        }
    }

    // Lightweight per-aircraft controller:
    // 1. Culls internal bay weapon MeshRenderers while that bay's doors are completely shut.
    // 2. Disables unfired weapons in Forward/Aft bays if fuselage_F or fuselage_R detaches.
    public sealed class BayController : MonoBehaviour
    {
        public Aircraft aircraft;
        public Transform[] doorsL;
        public UnitPart[] sections;
        public Transform[] anchors;

        readonly List<MeshRenderer>[] cached = { new List<MeshRenderer>(), new List<MeshRenderer>(), new List<MeshRenderer>() };
        readonly bool[] lastVisible = { true, true, true };
        readonly bool[] detached = { false, false, false };

        void Start()
        {
            if (aircraft && aircraft.weaponManager)
                aircraft.weaponManager.OnWeaponsLoaded += RebuildCache;
            if (sections != null)
            {
                for (int i = 0; i < sections.Length; i++)
                {
                    int idx = i;
                    var part = sections[idx];
                    if (part && part.name != "B36M")
                        part.OnDetach += p => { if (Game035.Broke(p)) OnSectionDetached(idx); };
                }
            }
            RebuildCache();
        }

        void OnDestroy()
        {
            if (aircraft && aircraft.weaponManager)
                aircraft.weaponManager.OnWeaponsLoaded -= RebuildCache;
        }

        void RebuildCache()
        {
            if (anchors == null) return;
            for (int i = 0; i < anchors.Length && i < cached.Length; i++)
            {
                cached[i].Clear();
                if (!anchors[i]) continue;
                anchors[i].GetComponentsInChildren(true, cached[i]);
                bool open = IsOpen(i);
                lastVisible[i] = open;
                SetVisible(i, open);
            }
        }

        bool IsOpen(int i)
        {
            if (detached[i]) return true;
            if (doorsL == null || i >= doorsL.Length || !doorsL[i]) return true;
            return Mathf.Abs(Mathf.DeltaAngle(0f, doorsL[i].localEulerAngles.z)) > 0.15f;
        }

        void SetVisible(int i, bool visible)
        {
            var list = cached[i];
            for (int k = 0; k < list.Count; k++)
                if (list[k]) list[k].enabled = visible;
        }

        void LateUpdate()
        {
            if (anchors == null) return;
            for (int i = 0; i < anchors.Length && i < cached.Length; i++)
            {
                bool open = IsOpen(i);
                if (open == lastVisible[i]) continue;
                lastVisible[i] = open;
                SetVisible(i, open);
            }
        }

        void OnSectionDetached(int i)
        {
            if (i < 0 || i >= detached.Length || detached[i]) return;
            detached[i] = true;
            SetVisible(i, true);
            if (anchors == null || i >= anchors.Length || !anchors[i]) return;
            // Prevent launching ordnance from a severed forward or aft fuselage section.
            foreach (var w in anchors[i].GetComponentsInChildren<MountedMissile>(true))
            {
                if (!w) continue;
                w.ammo = 0;
                Fields.Set(w, "fired", true);
            }
        }
    }
}
